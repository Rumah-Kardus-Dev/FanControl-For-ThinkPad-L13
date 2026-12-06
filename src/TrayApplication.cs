using System;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Zedepe.FanControl
{
    // Owns the tray icon, the main window and the controller. The app lives until Shutdown runs.
    internal sealed class TrayApplication : ApplicationContext
    {
        private readonly NotifyIcon tray;
        private readonly Control marshal;
        private readonly EcController controller;
        private readonly MainForm form;
        private readonly Icon staticIcon;
        private readonly RegisteredWaitHandle showWait;
        private readonly RegisteredWaitHandle exitWait;

        private Icon dynamicIcon;
        private FanStatus lastStatus;
        private string lastIconLabel = string.Empty;
        private Color lastIconColor = Color.Empty;
        private string lastTooltip = string.Empty;
        private bool exiting;

        public TrayApplication(bool startedByWindows, EventWaitHandle showEvent, EventWaitHandle exitEvent)
        {
            AppSettings.Current = AppSettings.Load();
            AppSettings settings = AppSettings.Current;

            marshal = new Control();
            IntPtr forceHandle = marshal.Handle;
            GC.KeepAlive(forceHandle);

            staticIcon = AppResources.LoadIcon(SystemInformation.SmallIconSize);

            form = new MainForm(this);
            form.FormClosing += OnFormClosing;

            tray = new NotifyIcon();
            tray.Icon = staticIcon;
            tray.Text = AppInfo.Name;
            tray.ContextMenuStrip = BuildMenu();
            tray.MouseClick += OnTrayMouseClick;
            tray.Visible = true;

            EnsureStartupEntry(settings);

            SystemEvents.SessionEnding += OnSessionEnding;

            controller = new EcController();
            controller.StatusChanged += OnControllerStatus;
            controller.NoticeRaised += OnControllerNotice;
            controller.Start();

            showWait = ThreadPool.RegisterWaitForSingleObject(showEvent,
                delegate(object state, bool timedOut) { PostToUi(ShowWindow); },
                null, Timeout.Infinite, false);
            exitWait = ThreadPool.RegisterWaitForSingleObject(exitEvent,
                delegate(object state, bool timedOut) { PostToUi(delegate { Shutdown(false); }); },
                null, Timeout.Infinite, true);

            bool hidden = startedByWindows && settings.StartHiddenInTray;
            if (!hidden) ShowWindow();
        }

        // Returns null on success, otherwise a message about the Windows startup entry.
        public string ApplySettings(AppSettings settings)
        {
            settings.AutoStartSuspended = false;
            AppSettings.Current = settings;
            settings.Save();

            string startupError = AutoStartManager.Sync(settings);
            controller.RefreshNow();
            if (lastStatus != null) UpdateTray(lastStatus);
            return startupError;
        }

        public void ShowWindow()
        {
            if (exiting) return;
            if (!form.Visible) form.Show();
            if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
            form.Activate();
            form.BringToFront();
        }

        private ContextMenuStrip BuildMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();

            ToolStripMenuItem open = new ToolStripMenuItem("Open Fan Control");
            open.Font = new Font(open.Font, FontStyle.Bold);
            open.Click += delegate { ShowWindow(); };

            ToolStripMenuItem exit = new ToolStripMenuItem("Exit");
            exit.Click += delegate { Shutdown(true); };

            menu.Items.Add(open);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exit);
            return menu;
        }

        private void OnTrayMouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) ShowWindow();
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (exiting) return;

            if (e.CloseReason != CloseReason.UserClosing)
            {
                Shutdown(false);
                return;
            }

            e.Cancel = true;
            ResumeSuspendedStartup();
            if (AppSettings.Current.KeepRunningInTray) form.Hide();
            else Shutdown(false);
        }

        // Closing the window to the tray turns automatic start back on after a tray Exit.
        private void ResumeSuspendedStartup()
        {
            AppSettings settings = AppSettings.Current;
            if (!settings.AutoStartSuspended) return;

            AppSettings next = settings.Clone();
            next.AutoStartSuspended = false;
            AppSettings.Current = next;
            next.Save();

            string error = AutoStartManager.Sync(next);
            if (error != null) Logger.Write("Could not restore the startup entry: " + error);
        }

        private static void EnsureStartupEntry(AppSettings settings)
        {
            if (!settings.StartWithWindows || settings.AutoStartSuspended) return;
            if (AutoStartManager.IsRegistered()) return;

            string error = AutoStartManager.Sync(settings);
            if (error != null) Logger.Write("Could not create the startup entry: " + error);
        }

        // suspendStartup is true for the tray Exit command: it skips the next automatic start.
        private void Shutdown(bool suspendStartup)
        {
            if (exiting) return;
            exiting = true;

            tray.Visible = false;
            form.Hide();

            AppSettings settings = AppSettings.Current;
            if (suspendStartup && settings.StartWithWindows)
            {
                AppSettings next = settings.Clone();
                next.AutoStartSuspended = true;
                AppSettings.Current = next;
                next.Save();

                string error = AutoStartManager.Sync(next);
                if (error != null) Logger.Write("Could not suspend the startup entry: " + error);
            }

            SystemEvents.SessionEnding -= OnSessionEnding;
            showWait.Unregister(null);
            exitWait.Unregister(null);
            controller.Stop();

            tray.Dispose();
            if (dynamicIcon != null) dynamicIcon.Dispose();
            ExitThread();
        }

        private void OnSessionEnding(object sender, SessionEndingEventArgs e)
        {
            try
            {
                controller.Stop();
            }
            catch (Exception ex)
            {
                Logger.Write("Releasing the fan at session end failed: " + ex.Message);
            }
        }

        private void OnControllerStatus(FanStatus status)
        {
            PostToUi(delegate { HandleStatus(status); });
        }

        private void OnControllerNotice(string title, string text)
        {
            PostToUi(delegate
            {
                if (!exiting && AppSettings.Current.ShowNotifications)
                    tray.ShowBalloonTip(6000, title, text, ToolTipIcon.Info);
            });
        }

        private void HandleStatus(FanStatus status)
        {
            if (exiting) return;
            lastStatus = status;
            UpdateTray(status);
            form.UpdateStatus(status);
        }

        private void UpdateTray(FanStatus status)
        {
            if (AppSettings.Current.ShowTemperatureOnTrayIcon)
            {
                string label = status.Link == LinkState.Online && status.HasTemperature
                    ? status.TemperatureC.ToString(CultureInfo.InvariantCulture)
                    : "--";
                Color color = StatusColors.Background(status);

                if (dynamicIcon == null || label != lastIconLabel || color != lastIconColor)
                {
                    Icon next = TrayIconRenderer.Render(label, color);
                    tray.Icon = next;
                    if (dynamicIcon != null) dynamicIcon.Dispose();
                    dynamicIcon = next;
                    lastIconLabel = label;
                    lastIconColor = color;
                }
            }
            else if (dynamicIcon != null)
            {
                tray.Icon = staticIcon;
                dynamicIcon.Dispose();
                dynamicIcon = null;
            }

            string tooltip = BuildTooltip(status);
            if (tooltip != lastTooltip)
            {
                NotifyIconText.Set(tray, tooltip);
                lastTooltip = tooltip;
            }
        }

        private static string BuildTooltip(FanStatus status)
        {
            StringBuilder text = new StringBuilder(AppInfo.Name);
            switch (status.Link)
            {
                case LinkState.Online:
                    if (status.HasTemperature)
                        text.Append("\nCPU: ").Append(status.TemperatureC).Append(" ").Append(AppInfo.DegreeC);
                    else
                        text.Append("\nCPU: no valid reading");
                    text.Append("\nFan: ").Append(status.ForcedByApp ? "maximum (Fan Control)" : "automatic (EC)");
                    if (status.FanPercentEstimate >= 0)
                        text.Append(", ~").Append(status.FanPercentEstimate).Append("%");
                    text.Append("\nTake over ").Append(status.TakeoverC)
                        .Append(" / return ").Append(status.ReleaseC).Append(" ").Append(AppInfo.DegreeC);
                    break;
                case LinkState.ProbeMissing:
                    text.Append("\nNo EC access");
                    break;
                case LinkState.UnsupportedEc:
                    text.Append("\nUnsupported EC firmware");
                    break;
                case LinkState.ReadError:
                    text.Append("\nCannot read the EC");
                    break;
                default:
                    text.Append("\nStarting...");
                    break;
            }
            return text.ToString();
        }

        private void PostToUi(Action action)
        {
            try
            {
                if (!marshal.IsDisposed && marshal.IsHandleCreated) marshal.BeginInvoke(action);
            }
            catch (InvalidOperationException)
            {
            }
        }
    }
}
