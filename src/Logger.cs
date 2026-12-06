using System;
using System.IO;

namespace Zedepe.FanControl
{
    internal static class Logger
    {
        private const long MaxBytes = 512 * 1024;
        private static readonly object Gate = new object();

        public static void Write(string message)
        {
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(AppPaths.DataDirectory);
                    string file = AppPaths.LogFile;
                    FileInfo info = new FileInfo(file);
                    if (info.Exists && info.Length > MaxBytes)
                    {
                        string archive = file + ".old";
                        if (File.Exists(archive)) File.Delete(archive);
                        File.Move(file, archive);
                    }
                    File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine);
                }
            }
            catch (Exception)
            {
                // Logging must never take the fan controller down.
            }
        }
    }
}
