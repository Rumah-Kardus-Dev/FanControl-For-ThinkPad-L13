using System;
using System.IO;
using System.Threading;

namespace Zedepe.FanControl
{
    // Polls the EC on a worker thread and decides when the app owns the fan.
    internal sealed class EcController
    {
        private const int FirmwareRecheckTicks = 30;
        private static readonly TimeSpan NativeRetryDelay = TimeSpan.FromMinutes(10);

        private readonly Thread worker;
        private readonly ManualResetEvent stopEvent = new ManualResetEvent(false);
        private readonly AutoResetEvent wakeEvent = new AutoResetEvent(false);
        private readonly object stopGate = new object();

        private bool stopped;
        private IEcAccess access;
        private DateTime nativeRetryAtUtc = DateTime.MinValue;
        private string cachedFirmware = string.Empty;
        private int ticksSinceFirmware;
        private bool forced;
        private bool startupChecked;
        private bool lastControlAllowed;
        private int readFailures;
        private int releaseVerifyTicks;
        private DateTime lastSafetyAttemptUtc = DateTime.MinValue;
        private DateTime lastReassertLogUtc = DateTime.MinValue;

        internal Func<IEcAccess> NativeOpener = null;

        public event Action<FanStatus> StatusChanged;
        public event Action<string, string> NoticeRaised;

        public EcController()
        {
            worker = new Thread(Run);
            worker.IsBackground = true;
            worker.Name = "Fan Control EC worker";
        }

        public void Start()
        {
            worker.Start();
        }

        public void RefreshNow()
        {
            wakeEvent.Set();
        }

        public void Stop()
        {
            lock (stopGate)
            {
                if (stopped) return;
                stopped = true;

                stopEvent.Set();
                if (worker.IsAlive && Thread.CurrentThread != worker) worker.Join(15000);
                ReleaseOnExit();
                CloseAccess();
            }
        }

        private void Run()
        {
            Logger.Write("Controller started.");
            WaitHandle[] handles = new WaitHandle[] { stopEvent, wakeEvent };

            while (!stopEvent.WaitOne(0))
            {
                AppSettings settings = AppSettings.Current;
                try
                {
                    Tick(settings);
                }
                catch (Exception ex)
                {
                    Logger.Write("Controller error: " + ex.Message);
                    Publish(NewStatus(settings, LinkState.ReadError, "Unexpected error: " + ex.Message));
                }
                WaitHandle.WaitAny(handles, Math.Max(1, settings.PollSeconds) * 1000);
            }
            Logger.Write("Controller stopped.");
        }

        private void Tick(AppSettings settings)
        {
            string problem;
            if (!EnsureAccess(settings, out problem))
            {
                lastControlAllowed = false;
                Publish(NewStatus(settings, LinkState.ProbeMissing, problem));
                return;
            }

            bool includeFirmware = cachedFirmware.Length == 0 || ticksSinceFirmware >= FirmwareRecheckTicks;
            byte[] regs;
            string error;
            if (!access.TryReadSnapshot(includeFirmware, out regs, out error))
            {
                HandleReadFailure(settings, error);
                return;
            }
            readFailures = 0;

            string seen = EcRegisters.ParseFirmware(regs);
            if (seen.Length > 0)
            {
                cachedFirmware = seen;
                ticksSinceFirmware = 0;
            }
            else
            {
                ticksSinceFirmware++;
            }
            string firmware = cachedFirmware;

            bool recognized = firmware.StartsWith(AppInfo.EcFirmwarePrefix, StringComparison.OrdinalIgnoreCase);
            if (!recognized && !settings.AllowUnrecognizedEc)
            {
                lastControlAllowed = false;
                FanStatus blocked = NewStatus(settings, LinkState.UnsupportedEc,
                    "Unsupported EC firmware (" + (firmware.Length == 0 ? "unknown" : firmware) +
                    "). Fan Control only supports the ThinkPad L13, so monitoring and fan control are disabled.");
                blocked.FirmwareId = firmware;
                Publish(blocked);
                return;
            }
            lastControlAllowed = true;

            int temperature = regs[EcRegisters.CpuTemperature];
            bool overrideBit = (regs[EcRegisters.ModeFlag] & EcRegisters.ManualBit) != 0;
            bool valid = temperature >= 1 && temperature <= 119;

            if (valid) Regulate(settings, temperature, overrideBit);
            else SafetyForce("the temperature sensor returned an invalid value");

            string message = string.Empty;
            if (!valid)
            {
                message = forced
                    ? "The temperature sensor returned an invalid value. The fan is held at maximum speed for safety."
                    : "The temperature sensor returned an invalid value.";
            }

            FanStatus status = NewStatus(settings, LinkState.Online, message);
            status.FirmwareId = firmware;
            status.HasTemperature = valid;
            status.TemperatureC = temperature;
            status.ForcedByApp = forced;
            status.OverrideBitSet = overrideBit;
            status.ModeFlag = regs[EcRegisters.ModeFlag];
            status.FanTarget = regs[EcRegisters.FanTarget];
            status.FanMeasured = regs[EcRegisters.FanMeasured];
            status.FanPercentEstimate = EstimateFanPercent(regs[EcRegisters.FanMeasured]);
            Publish(status);
        }

        // Direct access first; ec-probe is the fallback when the driver cannot be used on this PC.
        private bool EnsureAccess(AppSettings settings, out string problem)
        {
            problem = null;
            bool nativeAllowed = !settings.PreferEcProbe && DateTime.UtcNow >= nativeRetryAtUtc;

            if (access is NativeEcAccess && settings.PreferEcProbe)
            {
                CloseAccess();
            }
            else if (access != null && !(access is NativeEcAccess) && nativeAllowed)
            {
                IEcAccess upgraded = TryOpenNative();
                if (upgraded != null)
                {
                    CloseAccess();
                    access = upgraded;
                }
            }

            if (access == null && nativeAllowed) access = TryOpenNative();

            if (access == null)
            {
                string probe = EcClient.FindProbe(settings.EcProbePath);
                if (probe == null)
                {
                    problem = "No way to reach the EC was found: the built-in driver failed and ec-probe.exe is missing. " +
                        "Reinstall Fan Control or set an ec-probe.exe location under Settings > Advanced.";
                    return false;
                }
                access = new EcClient(probe);
                Logger.Write("Using ec-probe: " + probe);
            }
            return true;
        }

        private IEcAccess TryOpenNative()
        {
            if (NativeOpener != null) return NativeOpener();

            string error;
            string driver = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ec", "WinRing0x64.sys");
            if (!File.Exists(driver)) driver = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "WinRing0x64.sys");

            NativeEcAccess native = NativeEcAccess.TryCreate(driver, out error);
            if (native != null)
            {
                Logger.Write("Direct EC access is active.");
                return native;
            }

            Logger.Write("Direct EC access is not available: " + error);
            nativeRetryAtUtc = DateTime.UtcNow + NativeRetryDelay;
            return null;
        }

        private void CloseAccess()
        {
            if (access == null) return;
            try
            {
                access.Dispose();
            }
            catch (Exception ex)
            {
                Logger.Write("Closing EC access failed: " + ex.Message);
            }
            access = null;
        }

        private void Regulate(AppSettings settings, int temperature, bool overrideBit)
        {
            if (!startupChecked)
            {
                startupChecked = true;
                if (overrideBit)
                {
                    if (temperature <= settings.ReleaseTemp)
                    {
                        if (Release("cleared a manual override left over from before start-up"))
                            releaseVerifyTicks = 3;
                    }
                    else if (Engage("adopted a manual override found at start-up", false))
                    {
                        forced = true;
                    }
                }
            }

            if (!forced)
            {
                if (temperature >= settings.TakeoverTemp)
                {
                    if (Engage("CPU reached " + temperature + " C", false))
                    {
                        forced = true;
                        RaiseNotice("Fan control taken over",
                            "The CPU reached " + temperature + " " + AppInfo.DegreeC + ". The fan is running at maximum speed.");
                    }
                }
                else if (releaseVerifyTicks > 0)
                {
                    releaseVerifyTicks--;
                    if (overrideBit) Release("release was not confirmed, retrying");
                }
            }
            else if (temperature <= settings.ReleaseTemp)
            {
                if (Release("CPU cooled to " + temperature + " C"))
                {
                    forced = false;
                    releaseVerifyTicks = 3;
                    RaiseNotice("Fan control returned",
                        "The CPU cooled to " + temperature + " " + AppInfo.DegreeC + ". The EC is controlling the fan again.");
                }
            }
            else if (!overrideBit)
            {
                Engage("the EC cleared the override flag, applying it again", true);
            }
        }

        private void HandleReadFailure(AppSettings settings, string error)
        {
            readFailures++;
            if (readFailures == 1 || readFailures % 30 == 0)
                Logger.Write("EC read failed (" + readFailures + " in a row): " + error);

            if (readFailures >= 3 && lastControlAllowed)
                SafetyForce("the EC could not be read");

            if (readFailures >= 3 && access is NativeEcAccess)
            {
                Logger.Write("Direct EC access keeps failing, switching to ec-probe for now.");
                CloseAccess();
                nativeRetryAtUtc = DateTime.UtcNow + NativeRetryDelay;
                readFailures = 0;
            }

            Publish(NewStatus(settings, LinkState.ReadError, "Could not read the EC: " + error));
        }

        private void SafetyForce(string reason)
        {
            if (forced || access == null) return;
            if ((DateTime.UtcNow - lastSafetyAttemptUtc).TotalSeconds < 10) return;
            lastSafetyAttemptUtc = DateTime.UtcNow;

            if (Engage("safety: " + reason, false))
            {
                forced = true;
                RaiseNotice("Fan control taken over", "The fan was set to maximum speed because " + reason + ".");
            }
        }

        private bool Engage(string reason, bool throttleLog)
        {
            if (access == null) return false;

            string error;
            if (!access.Write(EcRegisters.ModeFlag, EcRegisters.ModeManual, out error) ||
                !access.Write(EcRegisters.FanTarget, EcRegisters.TargetMaxSpeed, out error))
            {
                Logger.Write("Could not take over the fan (" + reason + "): " + error);
                return false;
            }

            bool logIt = !throttleLog || (DateTime.UtcNow - lastReassertLogUtc).TotalSeconds >= 60;
            if (logIt)
            {
                if (throttleLog) lastReassertLogUtc = DateTime.UtcNow;
                Logger.Write("Fan taken over: " + reason + ".");
            }
            return true;
        }

        private bool Release(string reason)
        {
            if (access == null) return false;

            string error;
            if (!access.Write(EcRegisters.ModeFlag, EcRegisters.ModeAuto, out error))
            {
                Logger.Write("Could not return fan control to the EC (" + reason + "): " + error);
                return false;
            }
            Logger.Write("Fan control returned to the EC: " + reason + ".");
            return true;
        }

        private void ReleaseOnExit()
        {
            if (!forced || access == null) return;

            for (int attempt = 0; attempt < 3; attempt++)
            {
                string error;
                access.Write(EcRegisters.ModeFlag, EcRegisters.ModeAuto, out error);

                byte[] regs;
                if (access.TryReadSnapshot(false, out regs, out error) && (regs[EcRegisters.ModeFlag] & EcRegisters.ManualBit) == 0)
                {
                    forced = false;
                    Logger.Write("Fan control returned to the EC on exit.");
                    return;
                }
            }
            Logger.Write("Could not confirm that fan control was returned to the EC on exit.");
        }

        private static int EstimateFanPercent(byte measured)
        {
            if (measured == 0) return -1;
            int percent = (int)Math.Round(100.0 * EcRegisters.MeasuredAtMaxSpeed / measured);
            return Math.Max(0, Math.Min(100, percent));
        }

        private FanStatus NewStatus(AppSettings settings, LinkState link, string message)
        {
            FanStatus status = new FanStatus();
            status.Link = link;
            status.Message = message;
            status.TakeoverC = settings.TakeoverTemp;
            status.ReleaseC = settings.ReleaseTemp;
            status.AccessMode = access != null ? access.Description : string.Empty;
            return status;
        }

        private void Publish(FanStatus status)
        {
            Action<FanStatus> handler = StatusChanged;
            if (handler != null) handler(status);
        }

        private void RaiseNotice(string title, string text)
        {
            Action<string, string> handler = NoticeRaised;
            if (handler != null) handler(title, text);
        }
    }
}
