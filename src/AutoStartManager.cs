using System;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;

namespace Zedepe.FanControl
{
    // Starts the app at sign-in through a scheduled task. A Run-key entry cannot start an
    // app that needs administrator rights without a UAC prompt, a task set to "highest" can.
    internal static class AutoStartManager
    {
        // Registers or removes the task to match the settings. Returns null on success, otherwise a message.
        public static string Sync(AppSettings settings)
        {
            bool wanted = settings.StartWithWindows && !settings.AutoStartSuspended;
            return wanted ? Register() : Unregister();
        }

        public static bool IsRegistered()
        {
            int exitCode;
            string output;
            return RunSchtasks("/Query /TN \"" + AppInfo.ScheduledTaskName + "\"", out exitCode, out output) && exitCode == 0;
        }

        private static string Register()
        {
            string xmlPath = Path.Combine(Path.GetTempPath(), "fan-control-task-" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                File.WriteAllText(xmlPath, BuildTaskXml(), Encoding.Unicode);

                int exitCode;
                string output;
                string arguments = "/Create /TN \"" + AppInfo.ScheduledTaskName + "\" /XML \"" + xmlPath + "\" /F";
                if (!RunSchtasks(arguments, out exitCode, out output) || exitCode != 0)
                {
                    string detail = output.Trim();
                    Logger.Write("Creating the startup task failed (code " + exitCode + "): " + detail);
                    return detail.Length > 0 ? detail : "schtasks failed with code " + exitCode + ".";
                }
                return null;
            }
            catch (Exception ex)
            {
                Logger.Write("Creating the startup task failed: " + ex.Message);
                return ex.Message;
            }
            finally
            {
                try { File.Delete(xmlPath); } catch (Exception) { }
            }
        }

        private static string Unregister()
        {
            try
            {
                if (!IsRegistered()) return null;

                int exitCode;
                string output;
                if (!RunSchtasks("/Delete /TN \"" + AppInfo.ScheduledTaskName + "\" /F", out exitCode, out output) || exitCode != 0)
                {
                    string detail = output.Trim();
                    Logger.Write("Removing the startup task failed (code " + exitCode + "): " + detail);
                    return detail.Length > 0 ? detail : "schtasks failed with code " + exitCode + ".";
                }
                return null;
            }
            catch (Exception ex)
            {
                Logger.Write("Removing the startup task failed: " + ex.Message);
                return ex.Message;
            }
        }

        private static string BuildTaskXml()
        {
            string user = SecurityElement.Escape(WindowsIdentity.GetCurrent().Name);
            string exe = SecurityElement.Escape("\"" + Application.ExecutablePath + "\"");
            string folder = SecurityElement.Escape(Path.GetDirectoryName(Application.ExecutablePath));

            StringBuilder xml = new StringBuilder();
            xml.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-16\"?>");
            xml.AppendLine("<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">");
            xml.AppendLine("  <RegistrationInfo><Author>ZEDEPE</Author><Description>Starts Fan Control when you sign in to Windows.</Description></RegistrationInfo>");
            xml.AppendLine("  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + user + "</UserId><Delay>PT5S</Delay></LogonTrigger></Triggers>");
            xml.AppendLine("  <Principals><Principal id=\"Author\"><UserId>" + user + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>");
            xml.AppendLine("  <Settings>");
            xml.AppendLine("    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>");
            xml.AppendLine("    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>");
            xml.AppendLine("    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>");
            xml.AppendLine("    <AllowHardTerminate>true</AllowHardTerminate>");
            xml.AppendLine("    <StartWhenAvailable>false</StartWhenAvailable>");
            xml.AppendLine("    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>");
            xml.AppendLine("    <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>");
            xml.AppendLine("    <AllowStartOnDemand>true</AllowStartOnDemand>");
            xml.AppendLine("    <Enabled>true</Enabled>");
            xml.AppendLine("    <Hidden>false</Hidden>");
            xml.AppendLine("    <RunOnlyIfIdle>false</RunOnlyIfIdle>");
            xml.AppendLine("    <WakeToRun>false</WakeToRun>");
            xml.AppendLine("    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>");
            xml.AppendLine("    <Priority>7</Priority>");
            xml.AppendLine("  </Settings>");
            xml.AppendLine("  <Actions Context=\"Author\"><Exec><Command>" + exe + "</Command><Arguments>--autostart</Arguments><WorkingDirectory>" + folder + "</WorkingDirectory></Exec></Actions>");
            xml.AppendLine("</Task>");
            return xml.ToString();
        }

        private static bool RunSchtasks(string arguments, out int exitCode, out string output)
        {
            exitCode = -1;
            output = string.Empty;
            try
            {
                ProcessStartInfo info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), arguments);
                info.UseShellExecute = false;
                info.CreateNoWindow = true;
                info.RedirectStandardOutput = true;
                info.RedirectStandardError = true;

                using (Process process = Process.Start(info))
                {
                    string stdout = process.StandardOutput.ReadToEnd();
                    string stderr = process.StandardError.ReadToEnd();
                    if (!process.WaitForExit(20000)) return false;
                    exitCode = process.ExitCode;
                    output = stdout + stderr;
                    return true;
                }
            }
            catch (Exception ex)
            {
                output = ex.Message;
                return false;
            }
        }
    }
}
