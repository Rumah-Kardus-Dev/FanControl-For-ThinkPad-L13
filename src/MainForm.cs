using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace Zedepe.FanControl
{
    internal sealed class MainForm : Form
    {
        private static readonly Color OkText = Color.FromArgb(0x1B, 0x5E, 0x20);
        private static readonly Color ErrorText = Color.FromArgb(0xB9, 0x1C, 0x1C);

        private readonly TrayApplication app;
        private readonly ToolTip toolTip = new ToolTip();

        private Label temperatureValue;
        private Label modeValue;
        private Label fanValue;
        private Label thresholdValue;
        private Label firmwareValue;
        private Label accessValue;
        private Label registersValue;
        private Label updatedValue;
        private Label messageValue;

        private NumericUpDown takeoverBox;
        private NumericUpDown releaseBox;
        private NumericUpDown pollBox;
        private CheckBox startWithWindowsBox;
        private CheckBox startHiddenBox;
        private CheckBox keepInTrayBox;
        private CheckBox showTemperatureBox;
        private CheckBox notificationsBox;
        private CheckBox allowUnrecognizedBox;
        private CheckBox preferProbeBox;
        private TextBox probePathBox;
        private Label saveResult;

        public MainForm(TrayApplication app)
        {
            this.app = app;

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Segoe UI", 9F);
            Text = AppInfo.Name;
            Icon = AppResources.LoadFullIcon();
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(600, 680);

            TabControl tabs = new TabControl();
            tabs.Dock = DockStyle.Fill;
            tabs.TabPages.Add(BuildStatusPage());
            tabs.TabPages.Add(BuildSettingsPage());
            tabs.TabPages.Add(BuildAboutPage());
            Controls.Add(tabs);

            toolTip.SetToolTip(takeoverBox, "The fan is forced to maximum speed when the CPU reaches this temperature.");
            toolTip.SetToolTip(releaseBox, "Control goes back to the laptop's EC when the CPU cools to this temperature.");
            toolTip.SetToolTip(startHiddenBox, "Applies only when Windows starts the app. Open it from the tray icon.");
            toolTip.SetToolTip(allowUnrecognizedBox, "The register map was only verified on EC firmware R15H. Other firmware may behave differently.");

            LoadSettingsIntoControls(AppSettings.Current);
        }

        public void UpdateStatus(FanStatus status)
        {
            if (IsDisposed) return;

            bool online = status.Link == LinkState.Online;
            if (online && status.HasTemperature)
            {
                temperatureValue.Text = status.TemperatureC + " " + AppInfo.DegreeC;
                temperatureValue.ForeColor = StatusColors.Text(status);
            }
            else
            {
                temperatureValue.Text = "--";
                temperatureValue.ForeColor = StatusColors.Text(null);
            }

            if (status.Link == LinkState.Starting)
                modeValue.Text = "Starting...";
            else if (!online)
                modeValue.Text = "Not available";
            else if (status.ForcedByApp)
                modeValue.Text = "Taken over by Fan Control (maximum speed)";
            else if (status.OverrideBitSet)
                modeValue.Text = "Manual override set by another program";
            else
                modeValue.Text = "Automatic (laptop EC)";

            fanValue.Text = online && status.FanPercentEstimate >= 0
                ? "About " + status.FanPercentEstimate + " %"
                : "Unknown";

            thresholdValue.Text = status.TakeoverC + " " + AppInfo.DegreeC + " / " + status.ReleaseC + " " + AppInfo.DegreeC;
            firmwareValue.Text = status.FirmwareId.Length > 0 ? status.FirmwareId : "Unknown";
            accessValue.Text = status.AccessMode.Length > 0 ? status.AccessMode : "Not connected";
            registersValue.Text = online
                ? string.Format(CultureInfo.InvariantCulture, "0x93 = {0:X2}    0x94 = {1:X2}    0x95 = {2:X2}",
                    status.ModeFlag, status.FanTarget, status.FanMeasured)
                : "Unknown";
            updatedValue.Text = status.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

            messageValue.Text = status.Message;
            messageValue.Visible = status.Message.Length > 0;
            messageValue.ForeColor = online ? SystemColors.ControlText : ErrorText;
        }

        private TabPage BuildStatusPage()
        {
            TabPage page = new TabPage("Status");
            page.UseVisualStyleBackColor = true;
            page.Padding = new Padding(16);

            TableLayoutPanel table = NewTable();

            Label caption = MakeLabel("CPU temperature");
            AddSpan(table, caption);

            temperatureValue = MakeLabel("--");
            temperatureValue.Font = new Font("Segoe UI", 40F, FontStyle.Bold);
            temperatureValue.ForeColor = StatusColors.Text(null);
            temperatureValue.Margin = new Padding(0, 0, 0, 12);
            AddSpan(table, temperatureValue);

            modeValue = MakeLabel("Starting...");
            fanValue = MakeLabel("Unknown");
            thresholdValue = MakeLabel(AppSettings.DefaultTakeoverTemp + " " + AppInfo.DegreeC + " / " + AppSettings.DefaultReleaseTemp + " " + AppInfo.DegreeC);
            firmwareValue = MakeLabel("Unknown");
            accessValue = MakeLabel("Not connected");
            registersValue = MakeLabel("Unknown");
            updatedValue = MakeLabel("-");

            AddRow(table, MakeLabel("Fan control"), modeValue);
            AddRow(table, MakeLabel("Fan speed (estimated)"), fanValue);
            AddRow(table, MakeLabel("Take over / return at"), thresholdValue);
            AddRow(table, MakeLabel("EC firmware"), firmwareValue);
            AddRow(table, MakeLabel("EC access"), accessValue);
            AddRow(table, MakeLabel("EC registers"), registersValue);
            AddRow(table, MakeLabel("Last update"), updatedValue);

            messageValue = MakeLabel(string.Empty);
            messageValue.MaximumSize = new Size(520, 0);
            messageValue.Margin = new Padding(0, 14, 0, 0);
            messageValue.Visible = false;
            AddSpan(table, messageValue);

            page.Controls.Add(table);
            return page;
        }

        private TabPage BuildSettingsPage()
        {
            TabPage page = new TabPage("Settings");
            page.UseVisualStyleBackColor = true;
            page.AutoScroll = true;
            page.Padding = new Padding(12);

            TableLayoutPanel root = new TableLayoutPanel();
            root.ColumnCount = 1;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.Dock = DockStyle.Top;
            root.AutoSize = true;
            root.AutoSizeMode = AutoSizeMode.GrowAndShrink;

            GroupBox thresholds = NewGroup("Temperature thresholds");
            TableLayoutPanel thresholdTable = NewGroupTable();
            takeoverBox = NewNumber(1, 100, "Take-over temperature");
            releaseBox = NewNumber(1, 100, "Return temperature");
            AddRow(thresholdTable, MakeLabel("Take over the fan when the CPU reaches (" + AppInfo.DegreeC + ")"), takeoverBox);
            AddRow(thresholdTable, MakeLabel("Return control to the EC when the CPU cools to (" + AppInfo.DegreeC + ")"), releaseBox);
            Label thresholdHint = MakeHint("Both values range from 1 to 100. The return temperature must be lower than the take-over temperature.");
            AddSpan(thresholdTable, thresholdHint);
            thresholds.Controls.Add(thresholdTable);
            AddGroup(root, thresholds);

            GroupBox startup = NewGroup("Startup and tray");
            TableLayoutPanel startupTable = NewGroupTable();
            startWithWindowsBox = NewCheck("Start automatically when Windows starts");
            startHiddenBox = NewCheck("Start hidden in the system tray when Windows starts");
            keepInTrayBox = NewCheck("Keep running in the system tray when the window is closed");
            showTemperatureBox = NewCheck("Show the CPU temperature on the tray icon");
            notificationsBox = NewCheck("Show a notification when Fan Control takes over or returns the fan");
            AddSpan(startupTable, startWithWindowsBox);
            AddSpan(startupTable, startHiddenBox);
            AddSpan(startupTable, keepInTrayBox);
            AddSpan(startupTable, showTemperatureBox);
            AddSpan(startupTable, notificationsBox);
            Label startupHint = MakeHint("Choosing Exit from the tray icon closes the app and skips the next automatic start. Opening the app and closing its window again turns automatic start back on.");
            AddSpan(startupTable, startupHint);
            startup.Controls.Add(startupTable);
            AddGroup(root, startup);

            GroupBox advanced = NewGroup("Advanced");
            TableLayoutPanel advancedTable = NewGroupTable();
            AddSpan(advancedTable, MakeLabel("ec-probe.exe location (leave empty to use the copy installed with the app)"));

            probePathBox = new TextBox();
            probePathBox.Dock = DockStyle.Fill;
            probePathBox.AccessibleName = "ec-probe.exe location";
            Button browseButton = new Button();
            browseButton.Text = "&Browse...";
            browseButton.AutoSize = true;
            browseButton.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            browseButton.Click += OnBrowse;
            AddRow(advancedTable, probePathBox, browseButton);

            pollBox = NewNumber(1, 10, "Update interval in seconds");
            AddRow(advancedTable, MakeLabel("Update interval (seconds)"), pollBox);
            preferProbeBox = NewCheck("Use ec-probe instead of direct EC access (slower, for troubleshooting)");
            AddSpan(advancedTable, preferProbeBox);
            allowUnrecognizedBox = NewCheck("Allow fan control on unrecognized EC firmware (not recommended)");
            AddSpan(advancedTable, allowUnrecognizedBox);
            advanced.Controls.Add(advancedTable);
            AddGroup(root, advanced);

            FlowLayoutPanel buttons = new FlowLayoutPanel();
            buttons.AutoSize = true;
            buttons.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            buttons.Margin = new Padding(0, 4, 0, 0);

            Button save = new Button();
            save.Text = "&Save";
            save.AutoSize = true;
            save.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            save.Click += OnSave;

            Button reset = new Button();
            reset.Text = "&Reset to Defaults";
            reset.AutoSize = true;
            reset.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            reset.Click += OnResetDefaults;

            saveResult = MakeLabel(string.Empty);
            saveResult.Margin = new Padding(12, 6, 0, 0);
            saveResult.MaximumSize = new Size(300, 0);
            saveResult.AccessibleRole = AccessibleRole.Alert;

            buttons.Controls.Add(save);
            buttons.Controls.Add(reset);
            buttons.Controls.Add(saveResult);
            AddGroup(root, buttons);

            page.Controls.Add(root);
            return page;
        }

        private TabPage BuildAboutPage()
        {
            TabPage page = new TabPage("About");
            page.UseVisualStyleBackColor = true;
            page.Padding = new Padding(16);

            TableLayoutPanel table = NewTable();

            PictureBox logo = new PictureBox();
            logo.Size = new Size(64, 64);
            logo.SizeMode = PictureBoxSizeMode.Zoom;
            using (Icon icon = AppResources.LoadIcon(new Size(64, 64)))
            {
                logo.Image = icon.ToBitmap();
            }
            logo.AccessibleName = "Fan Control icon";
            AddSpan(table, logo);

            Label name = MakeLabel(AppInfo.Name);
            name.Font = new Font("Segoe UI", 18F, FontStyle.Bold);
            AddSpan(table, name);
            AddSpan(table, MakeLabel("Version " + AppInfo.Version));

            Label spacer = MakeLabel(string.Empty);
            AddSpan(table, spacer);

            AddRow(table, MakeLabel("Developer"), MakeLabel(AppInfo.Developer));
            AddRow(table, MakeLabel("Publisher"), MakeLabel(AppInfo.Publisher));
            AddRow(table, MakeLabel("Supported model"), MakeLabel(AppInfo.SupportedModel + " only"));
            AddRow(table, MakeLabel("Tested EC firmware"), MakeLabel(AppInfo.TestedEcFirmware));

            Label notice = MakeLabel(
                "This application supports the Lenovo ThinkPad L13 only. It reads the CPU temperature from the laptop's " +
                "embedded controller (EC) and sets the fan to maximum speed when the CPU gets too hot. It reaches the EC " +
                "through the WinRing0 driver, with ec-probe from NoteBook FanControl (github.com/hirschmann/nbfc) as a fallback. " +
                "Third-party components are listed in the notices file. Use it at your own risk.");
            notice.MaximumSize = new Size(520, 0);
            notice.Margin = new Padding(0, 16, 0, 12);
            AddSpan(table, notice);

            Button openLog = new Button();
            openLog.Text = "Open &Log Folder";
            openLog.AutoSize = true;
            openLog.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            openLog.Click += OnOpenLogFolder;
            AddSpan(table, openLog);

            Button openNotices = new Button();
            openNotices.Text = "Open &Third-Party Notices";
            openNotices.AutoSize = true;
            openNotices.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            openNotices.Click += OnOpenNotices;
            AddSpan(table, openNotices);

            page.Controls.Add(table);
            return page;
        }

        private void LoadSettingsIntoControls(AppSettings s)
        {
            takeoverBox.Value = Clamp(s.TakeoverTemp, 1, 100);
            releaseBox.Value = Clamp(s.ReleaseTemp, 1, 100);
            pollBox.Value = Clamp(s.PollSeconds, 1, 10);
            startWithWindowsBox.Checked = s.StartWithWindows;
            startHiddenBox.Checked = s.StartHiddenInTray;
            keepInTrayBox.Checked = s.KeepRunningInTray;
            showTemperatureBox.Checked = s.ShowTemperatureOnTrayIcon;
            notificationsBox.Checked = s.ShowNotifications;
            allowUnrecognizedBox.Checked = s.AllowUnrecognizedEc;
            preferProbeBox.Checked = s.PreferEcProbe;
            probePathBox.Text = s.EcProbePath ?? string.Empty;
        }

        private void OnSave(object sender, EventArgs e)
        {
            AppSettings s = AppSettings.Current.Clone();
            s.TakeoverTemp = (int)takeoverBox.Value;
            s.ReleaseTemp = (int)releaseBox.Value;
            s.PollSeconds = (int)pollBox.Value;
            s.StartWithWindows = startWithWindowsBox.Checked;
            s.StartHiddenInTray = startHiddenBox.Checked;
            s.KeepRunningInTray = keepInTrayBox.Checked;
            s.ShowTemperatureOnTrayIcon = showTemperatureBox.Checked;
            s.ShowNotifications = notificationsBox.Checked;
            s.AllowUnrecognizedEc = allowUnrecognizedBox.Checked;
            s.PreferEcProbe = preferProbeBox.Checked;
            s.EcProbePath = probePathBox.Text.Trim();

            string problem = AppSettings.Validate(s);
            if (problem != null)
            {
                ShowResult(problem, true);
                return;
            }

            string startupError = app.ApplySettings(s);
            if (startupError == null)
                ShowResult("Settings saved.", false);
            else
                ShowResult("Settings saved, but the Windows startup entry could not be updated: " + startupError, true);
        }

        private void OnResetDefaults(object sender, EventArgs e)
        {
            LoadSettingsIntoControls(new AppSettings());
            ShowResult("Defaults loaded. Select Save to apply them.", false);
        }

        private void OnBrowse(object sender, EventArgs e)
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "Select ec-probe.exe";
                dialog.Filter = "ec-probe.exe|ec-probe.exe|Programs (*.exe)|*.exe";
                if (probePathBox.Text.Length > 0 && File.Exists(probePathBox.Text))
                    dialog.InitialDirectory = Path.GetDirectoryName(probePathBox.Text);
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    probePathBox.Text = dialog.FileName;
            }
        }

        private void OnOpenLogFolder(object sender, EventArgs e)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.DataDirectory);
                Process.Start("explorer.exe", "\"" + AppPaths.DataDirectory + "\"");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not open the folder: " + ex.Message, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OnOpenNotices(object sender, EventArgs e)
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "THIRD-PARTY-NOTICES.txt");
            try
            {
                if (!File.Exists(path)) throw new FileNotFoundException("THIRD-PARTY-NOTICES.txt was not found in the install folder.");
                Process.Start(path);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not open the notices: " + ex.Message, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void ShowResult(string text, bool isError)
        {
            saveResult.Text = text;
            saveResult.ForeColor = isError ? ErrorText : OkText;
        }

        private static decimal Clamp(int value, int min, int max)
        {
            return Math.Max(min, Math.Min(max, value));
        }

        private static Label MakeLabel(string text)
        {
            Label label = new Label();
            label.Text = text;
            label.AutoSize = true;
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.Margin = new Padding(0, 6, 16, 6);
            return label;
        }

        private static Label MakeHint(string text)
        {
            Label label = MakeLabel(text);
            label.MaximumSize = new Size(500, 0);
            label.ForeColor = Color.FromArgb(0x4B, 0x55, 0x63);
            return label;
        }

        private static CheckBox NewCheck(string text)
        {
            CheckBox box = new CheckBox();
            box.Text = text;
            box.AutoSize = true;
            box.Margin = new Padding(0, 4, 0, 4);
            return box;
        }

        private static NumericUpDown NewNumber(int min, int max, string accessibleName)
        {
            NumericUpDown box = new NumericUpDown();
            box.Minimum = min;
            box.Maximum = max;
            box.Width = 64;
            box.AccessibleName = accessibleName;
            box.TextAlign = HorizontalAlignment.Right;
            return box;
        }

        private static GroupBox NewGroup(string title)
        {
            GroupBox group = new GroupBox();
            group.Text = title;
            group.AutoSize = true;
            group.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            group.Dock = DockStyle.Fill;
            group.Padding = new Padding(10, 6, 10, 10);
            group.Margin = new Padding(0, 0, 0, 10);
            return group;
        }

        private static TableLayoutPanel NewGroupTable()
        {
            TableLayoutPanel table = new TableLayoutPanel();
            table.ColumnCount = 2;
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.Dock = DockStyle.Top;
            table.AutoSize = true;
            table.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            return table;
        }

        private static TableLayoutPanel NewTable()
        {
            TableLayoutPanel table = new TableLayoutPanel();
            table.ColumnCount = 2;
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            table.Dock = DockStyle.Top;
            table.AutoSize = true;
            table.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            return table;
        }

        private static void AddRow(TableLayoutPanel table, Control left, Control right)
        {
            int row = table.RowCount;
            table.RowCount = row + 1;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.Controls.Add(left, 0, row);
            table.Controls.Add(right, 1, row);
        }

        private static void AddSpan(TableLayoutPanel table, Control control)
        {
            int row = table.RowCount;
            table.RowCount = row + 1;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.Controls.Add(control, 0, row);
            table.SetColumnSpan(control, 2);
        }

        private static void AddGroup(TableLayoutPanel root, Control control)
        {
            int row = root.RowCount;
            root.RowCount = row + 1;
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(control, 0, row);
        }
    }
}
