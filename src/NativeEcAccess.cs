using System;
using System.Threading;

namespace Zedepe.FanControl
{
    // Reads and writes the EC in-process, so no helper program is started on every poll.
    internal sealed class NativeEcAccess : IEcAccess
    {
        private const string BusMutexName = "Global\\Access_ISABUS.HTP.Method";
        private const int LockTimeoutMs = 500;

        private static readonly int[] PollRegisters = new int[]
        {
            EcRegisters.ModeFlag, EcRegisters.FanTarget, EcRegisters.FanMeasured, EcRegisters.CpuTemperature
        };

        private readonly IDisposable owner;
        private readonly EcProtocol protocol;
        private readonly Mutex busMutex;

        internal NativeEcAccess(IPortIo io, IDisposable owner, Mutex busMutex)
        {
            this.owner = owner;
            this.busMutex = busMutex;
            protocol = new EcProtocol(io);
        }

        public string Description { get { return "Direct (built-in driver)"; } }

        public static NativeEcAccess TryCreate(string driverPath, out string error)
        {
            error = null;
            if (!Environment.Is64BitOperatingSystem)
            {
                error = "Direct EC access needs 64-bit Windows.";
                return null;
            }

            Ring0Driver driver = Ring0Driver.TryOpen(driverPath, out error);
            if (driver == null) return null;

            NativeEcAccess access = new NativeEcAccess(driver, driver, OpenBusMutex());
            if (!access.SelfTest(out error))
            {
                access.Dispose();
                return null;
            }
            return access;
        }

        public bool TryReadSnapshot(bool includeFirmware, out byte[] registers, out string error)
        {
            registers = null;
            error = null;
            if (!Lock())
            {
                error = "Another program is holding the EC bus.";
                return false;
            }

            try
            {
                byte[] result = new byte[256];
                foreach (int register in PollRegisters)
                {
                    if (!ReadInto(result, register, out error)) return false;
                }
                if (includeFirmware)
                {
                    for (int i = 0; i < 16; i++)
                    {
                        if (!ReadInto(result, EcRegisters.FirmwareId + i, out error)) return false;
                    }
                }
                registers = result;
                return true;
            }
            finally
            {
                Unlock();
            }
        }

        public bool Write(int register, int value, out string error)
        {
            error = null;
            if (register != EcRegisters.ModeFlag && register != EcRegisters.FanTarget)
            {
                error = "Refusing to write EC register 0x" + register.ToString("X2") + ".";
                return false;
            }
            if (!Lock())
            {
                error = "Another program is holding the EC bus.";
                return false;
            }

            try
            {
                if (!protocol.TryWriteRegister((byte)register, (byte)value))
                {
                    error = "The EC did not accept the write to register 0x" + register.ToString("X2") + ".";
                    return false;
                }
                return true;
            }
            finally
            {
                Unlock();
            }
        }

        public void Dispose()
        {
            if (busMutex != null) busMutex.Close();
            if (owner != null) owner.Dispose();
        }

        // The firmware id must read back as plain text, otherwise the port access is not talking to the EC.
        private bool SelfTest(out string error)
        {
            byte[] registers;
            if (!TryReadSnapshot(true, out registers, out error)) return false;
            if (EcRegisters.ParseFirmware(registers).Length < 4)
            {
                error = "The EC did not return a readable firmware id.";
                return false;
            }
            return true;
        }

        private bool ReadInto(byte[] target, int register, out string error)
        {
            error = null;
            byte value;
            if (!protocol.TryReadRegister((byte)register, out value))
            {
                error = "Reading EC register 0x" + register.ToString("X2") + " timed out.";
                return false;
            }
            target[register] = value;
            return true;
        }

        private bool Lock()
        {
            if (busMutex == null) return true;
            try
            {
                return busMutex.WaitOne(LockTimeoutMs);
            }
            catch (AbandonedMutexException)
            {
                return true;
            }
        }

        private void Unlock()
        {
            if (busMutex == null) return;
            try
            {
                busMutex.ReleaseMutex();
            }
            catch (Exception)
            {
            }
        }

        // The same named mutex HWiNFO, NBFC and OpenHardwareMonitor use to share the EC.
        private static Mutex OpenBusMutex()
        {
            try
            {
                return new Mutex(false, BusMutexName);
            }
            catch (UnauthorizedAccessException)
            {
                return Mutex.OpenExisting(BusMutexName, System.Security.AccessControl.MutexRights.Synchronize);
            }
            catch (Exception ex)
            {
                Logger.Write("EC bus mutex unavailable, continuing without it: " + ex.Message);
                return null;
            }
        }
    }
}
