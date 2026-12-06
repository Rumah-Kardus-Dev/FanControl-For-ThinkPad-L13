using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Zedepe.FanControl
{
    internal sealed class AppSettings
    {
        public const int DefaultTakeoverTemp = 90;
        public const int DefaultReleaseTemp = 75;
        public const int DefaultPollSeconds = 1;

        private static readonly object Gate = new object();
        private static AppSettings current = new AppSettings();

        public int TakeoverTemp = DefaultTakeoverTemp;
        public int ReleaseTemp = DefaultReleaseTemp;
        public int PollSeconds = DefaultPollSeconds;
        public bool StartWithWindows;
        public bool StartHiddenInTray = true;
        public bool KeepRunningInTray;
        public bool ShowTemperatureOnTrayIcon = true;
        public bool ShowNotifications;
        public bool AllowUnrecognizedEc;
        public bool PreferEcProbe;
        public bool AutoStartSuspended;
        public string EcProbePath = string.Empty;

        public static AppSettings Current
        {
            get { lock (Gate) { return current; } }
            set { lock (Gate) { current = value; } }
        }

        public AppSettings Clone()
        {
            return (AppSettings)MemberwiseClone();
        }

        public static string Validate(AppSettings s)
        {
            if (s.TakeoverTemp < 1 || s.TakeoverTemp > 100)
                return "The take-over temperature must be between 1 and 100.";
            if (s.ReleaseTemp < 1 || s.ReleaseTemp > 100)
                return "The return temperature must be between 1 and 100.";
            if (s.ReleaseTemp >= s.TakeoverTemp)
                return "The return temperature must be lower than the take-over temperature.";
            if (s.PollSeconds < 1 || s.PollSeconds > 10)
                return "The update interval must be between 1 and 10 seconds.";
            return null;
        }

        public static AppSettings Load()
        {
            AppSettings s = new AppSettings();
            try
            {
                if (File.Exists(AppPaths.SettingsFile))
                {
                    foreach (string raw in File.ReadAllLines(AppPaths.SettingsFile))
                    {
                        string line = raw.Trim();
                        int separator = line.IndexOf('=');
                        if (line.Length == 0 || line[0] == '#' || separator <= 0) continue;
                        s.Apply(line.Substring(0, separator).Trim(), line.Substring(separator + 1).Trim());
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Write("Could not read settings, using defaults: " + ex.Message);
            }

            if (Validate(s) != null)
            {
                Logger.Write("Stored settings were invalid, thresholds reset to defaults.");
                s.TakeoverTemp = DefaultTakeoverTemp;
                s.ReleaseTemp = DefaultReleaseTemp;
                s.PollSeconds = DefaultPollSeconds;
            }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(AppPaths.DataDirectory);
                List<string> lines = new List<string>();
                lines.Add("TakeoverTemp=" + TakeoverTemp.ToString(CultureInfo.InvariantCulture));
                lines.Add("ReleaseTemp=" + ReleaseTemp.ToString(CultureInfo.InvariantCulture));
                lines.Add("PollSeconds=" + PollSeconds.ToString(CultureInfo.InvariantCulture));
                lines.Add("StartWithWindows=" + StartWithWindows);
                lines.Add("StartHiddenInTray=" + StartHiddenInTray);
                lines.Add("KeepRunningInTray=" + KeepRunningInTray);
                lines.Add("ShowTemperatureOnTrayIcon=" + ShowTemperatureOnTrayIcon);
                lines.Add("ShowNotifications=" + ShowNotifications);
                lines.Add("AllowUnrecognizedEc=" + AllowUnrecognizedEc);
                lines.Add("PreferEcProbe=" + PreferEcProbe);
                lines.Add("AutoStartSuspended=" + AutoStartSuspended);
                lines.Add("EcProbePath=" + (EcProbePath ?? string.Empty));
                File.WriteAllLines(AppPaths.SettingsFile, lines.ToArray(), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Logger.Write("Could not save settings: " + ex.Message);
            }
        }

        private void Apply(string key, string value)
        {
            int number;
            switch (key.ToLowerInvariant())
            {
                case "takeovertemp": if (TryInt(value, out number)) TakeoverTemp = number; break;
                case "releasetemp": if (TryInt(value, out number)) ReleaseTemp = number; break;
                case "pollseconds": if (TryInt(value, out number)) PollSeconds = number; break;
                case "startwithwindows": StartWithWindows = ParseBool(value, StartWithWindows); break;
                case "starthiddenintray": StartHiddenInTray = ParseBool(value, StartHiddenInTray); break;
                case "keeprunningintray": KeepRunningInTray = ParseBool(value, KeepRunningInTray); break;
                case "showtemperatureontrayicon": ShowTemperatureOnTrayIcon = ParseBool(value, ShowTemperatureOnTrayIcon); break;
                case "shownotifications": ShowNotifications = ParseBool(value, ShowNotifications); break;
                case "allowunrecognizedec": AllowUnrecognizedEc = ParseBool(value, AllowUnrecognizedEc); break;
                case "preferecprobe": PreferEcProbe = ParseBool(value, PreferEcProbe); break;
                case "autostartsuspended": AutoStartSuspended = ParseBool(value, AutoStartSuspended); break;
                case "ecprobepath": EcProbePath = value; break;
            }
        }

        private static bool TryInt(string value, out int number)
        {
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out number);
        }

        private static bool ParseBool(string value, bool fallback)
        {
            bool parsed;
            return bool.TryParse(value, out parsed) ? parsed : fallback;
        }
    }
}
