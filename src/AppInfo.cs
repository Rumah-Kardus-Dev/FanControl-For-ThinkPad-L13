using System;
using System.IO;
using System.Text;

namespace Zedepe.FanControl
{
    internal static class AppInfo
    {
        public const string Name = "Fan Control";
        public const string Version = "3.2.8";
        public const string Developer = "Rumah Kardus Dev";
        public const string Publisher = "ZEDEPE";
        public const string SupportedModel = "ThinkPad L13";
        public const string ScheduledTaskName = "Fan Control";
        public const string TestedEcFirmware = "R15HT33W(1.13)";
        public const string EcFirmwarePrefix = "R15H";
        public const string DegreeC = "\u00B0C";

        public const string InstanceMutexName = "Local\\ZEDEPE Fan Control ThinkPad L13";
        public const string ShowEventName = "Local\\ZEDEPE Fan Control Show Window";
        public const string ExitEventName = "Local\\ZEDEPE Fan Control Exit";
    }

    internal static class AppPaths
    {
        public static string DataDirectory
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    "ZEDEPE", "Fan Control");
            }
        }

        public static string SettingsFile { get { return Path.Combine(DataDirectory, "settings.ini"); } }

        public static string LogFile { get { return Path.Combine(DataDirectory, "fan-control.log"); } }
    }

    // Register map found by diffing EC dumps against the Lenovo Vantage fan test.
    // 0x93 bit 4 plus 0x94 = 0 forces the fan to full speed; clearing 0x93 hands control back to the EC.
    internal static class EcRegisters
    {
        public const int ModeFlag = 0x93;
        public const int FanTarget = 0x94;
        public const int FanMeasured = 0x95;
        public const int CpuTemperature = 0xA8;
        public const int FirmwareId = 0xF0;

        public const byte ManualBit = 0x10;
        public const int ModeManual = 20;
        public const int ModeAuto = 4;
        public const int TargetMaxSpeed = 0;

        // 0x95 settles at 0x3C-0x3D when the fan is at full speed; it is a period, so a larger value means a slower fan.
        public const int MeasuredAtMaxSpeed = 61;

        public static string ParseFirmware(byte[] registers)
        {
            StringBuilder text = new StringBuilder();
            for (int i = 0; i < 16; i++)
            {
                byte b = registers[FirmwareId + i];
                if (b < 0x20 || b > 0x7E) break;
                text.Append((char)b);
            }
            return text.ToString().Trim();
        }
    }
}
