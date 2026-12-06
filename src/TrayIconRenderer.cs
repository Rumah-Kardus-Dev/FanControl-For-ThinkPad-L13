using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Zedepe.FanControl
{
    internal static class NativeMethods
    {
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool DestroyIcon(IntPtr handle);
    }

    // All colors keep white text above 4.5:1 contrast; text colors for white backgrounds keep the same ratio.
    internal static class StatusColors
    {
        private static readonly Color Cool = Color.FromArgb(0x2E, 0x7D, 0x32);
        private static readonly Color Warm = Color.FromArgb(0xB4, 0x53, 0x09);
        private static readonly Color Hot = Color.FromArgb(0xC2, 0x41, 0x0C);
        private static readonly Color Critical = Color.FromArgb(0xB9, 0x1C, 0x1C);
        private static readonly Color Unknown = Color.FromArgb(0x4B, 0x55, 0x63);

        private static readonly Color CoolText = Color.FromArgb(0x1B, 0x5E, 0x20);

        public static Color Background(FanStatus status)
        {
            if (status == null || status.Link != LinkState.Online || !status.HasTemperature) return Unknown;
            if (status.ForcedByApp) return Critical;
            int t = status.TemperatureC;
            if (t < 60) return Cool;
            if (t < 75) return Warm;
            if (t < 90) return Hot;
            return Critical;
        }

        public static Color Text(FanStatus status)
        {
            Color background = Background(status);
            return background == Cool ? CoolText : background;
        }
    }

    internal static class TrayIconRenderer
    {
        public static Icon Render(string text, Color background)
        {
            int size = Math.Max(16, SystemInformation.SmallIconSize.Width);
            using (Bitmap bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    g.Clear(Color.Transparent);

                    using (GraphicsPath shape = RoundedRectangle(size, size / 5f))
                    using (SolidBrush fill = new SolidBrush(background))
                    {
                        g.FillPath(fill, shape);
                    }

                    float fontPixels = text.Length <= 2 ? size * 0.72f : size * 0.54f;
                    using (Font font = new Font("Segoe UI", fontPixels, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (StringFormat format = new StringFormat(StringFormat.GenericTypographic))
                    {
                        format.Alignment = StringAlignment.Center;
                        format.LineAlignment = StringAlignment.Center;
                        g.DrawString(text, font, Brushes.White, new RectangleF(0, 0, size, size), format);
                    }
                }

                // GetHicon leaks a GDI handle unless it is destroyed after the icon is cloned.
                IntPtr handle = bitmap.GetHicon();
                try
                {
                    using (Icon borrowed = Icon.FromHandle(handle))
                    {
                        return (Icon)borrowed.Clone();
                    }
                }
                finally
                {
                    NativeMethods.DestroyIcon(handle);
                }
            }
        }

        private static GraphicsPath RoundedRectangle(float size, float radius)
        {
            float d = radius * 2f;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(0, 0, d, d, 180, 90);
            path.AddArc(size - d, 0, d, d, 270, 90);
            path.AddArc(size - d, size - d, d, d, 0, 90);
            path.AddArc(0, size - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal static class NotifyIconText
    {
        // NotifyIcon.Text throws above 63 characters, but the shell accepts 127.
        public static void Set(NotifyIcon icon, string text)
        {
            if (text.Length > 127) text = text.Substring(0, 127);
            if (text.Length < 64)
            {
                icon.Text = text;
                return;
            }

            try
            {
                BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Instance;
                Type type = typeof(NotifyIcon);
                type.GetField("text", hidden).SetValue(icon, text);
                if ((bool)type.GetField("added", hidden).GetValue(icon))
                    type.GetMethod("UpdateIcon", hidden).Invoke(icon, new object[] { true });
            }
            catch (Exception)
            {
                icon.Text = text.Substring(0, 63);
            }
        }
    }
}
