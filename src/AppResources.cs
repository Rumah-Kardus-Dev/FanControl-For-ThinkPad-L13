using System;
using System.Drawing;
using System.IO;
using System.Reflection;

namespace Zedepe.FanControl
{
    internal static class AppResources
    {
        private const string IconResource = "app.ico";

        // Keeps every size inside the .ico so Windows can pick the sharpest one.
        public static Icon LoadFullIcon()
        {
            try
            {
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(IconResource))
                {
                    if (stream != null) return new Icon(stream);
                }
            }
            catch (Exception ex)
            {
                Logger.Write("Could not load the app icon: " + ex.Message);
            }
            return (Icon)SystemIcons.Application.Clone();
        }

        public static Icon LoadIcon(Size size)
        {
            try
            {
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(IconResource))
                {
                    if (stream != null) return new Icon(stream, size);
                }
            }
            catch (Exception ex)
            {
                Logger.Write("Could not load the app icon: " + ex.Message);
            }
            return (Icon)SystemIcons.Application.Clone();
        }
    }
}
