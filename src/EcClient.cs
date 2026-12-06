using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Zedepe.FanControl
{
    // Talks to the EC through ec-probe.exe from NoteBook FanControl.
    internal sealed class EcClient : IEcAccess
    {
        private const int TimeoutMs = 8000;

        private static readonly Regex RowPattern = new Regex(
            @"^([0-9A-Fa-f]{2})\s*\|\s*([0-9A-Fa-f]{2}(?:\s+[0-9A-Fa-f]{2}){15})$",
            RegexOptions.Compiled);

        private readonly object gate = new object();
        private readonly string probePath;

        public EcClient(string probePath)
        {
            this.probePath = probePath;
        }

        public string ProbePath { get { return probePath; } }

        public string Description { get { return "ec-probe (fallback)"; } }

        public bool TryReadSnapshot(bool includeFirmware, out byte[] registers, out string error)
        {
            return TryDump(out registers, out error);
        }

        public void Dispose()
        {
        }

        public static string FindProbe(string configuredPath)
        {
            List<string> candidates = new List<string>();
            if (!string.IsNullOrEmpty(configuredPath)) candidates.Add(configuredPath);
            candidates.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ec", "ec-probe.exe"));

            string[] roots = new string[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
            };
            foreach (string root in roots)
            {
                if (!string.IsNullOrEmpty(root))
                    candidates.Add(Path.Combine(root, "NoteBook FanControl", "ec-probe.exe"));
            }

            foreach (string candidate in candidates)
            {
                try
                {
                    if (File.Exists(candidate)) return candidate;
                }
                catch (Exception)
                {
                }
            }
            return null;
        }

        public bool TryDump(out byte[] registers, out string error)
        {
            registers = null;
            string output;
            int exitCode;
            if (!Run("dump", out output, out exitCode, out error)) return false;

            registers = ParseDump(output);
            if (registers == null)
            {
                error = "ec-probe returned an unexpected dump (exit code " + exitCode + ").";
                return false;
            }
            return true;
        }

        public bool Write(int register, int value, out string error)
        {
            string arguments = string.Format(CultureInfo.InvariantCulture, "write 0x{0:X2} {1}", register, value);
            string output;
            int exitCode;
            if (!Run(arguments, out output, out exitCode, out error)) return false;

            if (exitCode != 0)
                Logger.Write("ec-probe " + arguments + " exited with code " + exitCode + ".");
            return true;
        }

        private bool Run(string arguments, out string output, out int exitCode, out string error)
        {
            output = string.Empty;
            exitCode = 0;
            error = null;

            lock (gate)
            {
                try
                {
                    ProcessStartInfo info = new ProcessStartInfo(probePath, arguments);
                    info.UseShellExecute = false;
                    info.CreateNoWindow = true;
                    info.RedirectStandardOutput = true;
                    info.RedirectStandardError = true;
                    info.WindowStyle = ProcessWindowStyle.Hidden;
                    info.WorkingDirectory = Path.GetDirectoryName(probePath);

                    using (Process process = Process.Start(info))
                    {
                        Task<string> stdout = Task.Factory.StartNew(() => process.StandardOutput.ReadToEnd());
                        Task<string> stderr = Task.Factory.StartNew(() => process.StandardError.ReadToEnd());

                        if (!process.WaitForExit(TimeoutMs))
                        {
                            try { process.Kill(); } catch (Exception) { }
                            error = "ec-probe did not finish in time.";
                            return false;
                        }

                        stdout.Wait(2000);
                        stderr.Wait(2000);
                        output = stdout.IsCompleted ? stdout.Result : string.Empty;
                        exitCode = process.ExitCode;
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                    return false;
                }
            }
        }

        private static byte[] ParseDump(string text)
        {
            byte[] registers = new byte[256];
            int rows = 0;
            foreach (string raw in text.Split('\n'))
            {
                Match match = RowPattern.Match(raw.Trim());
                if (!match.Success) continue;

                int baseAddress = Convert.ToInt32(match.Groups[1].Value, 16);
                if (baseAddress % 16 != 0 || baseAddress > 0xF0) continue;

                string[] cells = match.Groups[2].Value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < cells.Length; i++)
                    registers[baseAddress + i] = Convert.ToByte(cells[i], 16);
                rows++;
            }
            return rows == 16 ? registers : null;
        }
    }
}
