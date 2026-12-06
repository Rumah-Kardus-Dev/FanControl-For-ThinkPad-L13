using System;
using System.Threading;
using System.Windows.Forms;

namespace Zedepe.FanControl
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            bool startedByWindows = HasArgument(args, "--autostart");
            bool exitRequested = HasArgument(args, "--exit");

            bool firstInstance;
            using (Mutex instanceLock = new Mutex(true, AppInfo.InstanceMutexName, out firstInstance))
            using (EventWaitHandle showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, AppInfo.ShowEventName))
            using (EventWaitHandle exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, AppInfo.ExitEventName))
            {
                if (!firstInstance)
                {
                    if (exitRequested) exitEvent.Set();
                    else if (!startedByWindows) showEvent.Set();
                    return 0;
                }
                if (exitRequested) return 0;

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                {
                    Logger.Write("Unhandled UI error: " + e.Exception);
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
                {
                    Logger.Write("Unhandled error: " + e.ExceptionObject);
                };

                try
                {
                    Application.Run(new TrayApplication(startedByWindows, showEvent, exitEvent));
                }
                catch (Exception ex)
                {
                    Logger.Write("Fatal error: " + ex);
                    MessageBox.Show("Fan Control could not start.\n\n" + ex.Message, AppInfo.Name,
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }

                GC.KeepAlive(instanceLock);
                return 0;
            }
        }

        private static bool HasArgument(string[] args, string name)
        {
            foreach (string arg in args)
            {
                if (string.Equals(arg, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }
}
