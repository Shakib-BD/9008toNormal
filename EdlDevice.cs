using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace EdlToNormal
{
    /// <summary>A Qualcomm device sitting in EDL (9008) mode on a COM port.</summary>
    internal sealed class EdlDevice
    {
        public string Port { get; set; }          // e.g. "COM5"
        public string Name { get; set; }          // e.g. "Qualcomm HS-USB QDLoader 9008 (COM5)"
    }

    internal sealed class RebootResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
        public string Output { get; set; }
        /// <summary>The device's one-time Sahara session was used up; other methods can't work now.</summary>
        public bool SessionUsed { get; set; }
    }

    internal static class EdlTools
    {
        /// <summary>Folder that holds xtool.exe, boot and r (next to this exe).</summary>
        /// <summary>
        /// Where xtool.exe, boot and r live. Normally the embedded files unpacked by
        /// Bootstrap; falls back to a loose "bin" folder next to the exe if present.
        /// </summary>
        public static string BinDir
        {
            get
            {
                if (Bootstrap.BinDir != null) return Bootstrap.BinDir;
                return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "bin");
            }
        }

        public static string XtoolPath => Path.Combine(BinDir, "xtool.exe");
        public static string LoaderPath => Path.Combine(BinDir, "boot");
        public static string ResetXmlPath => Path.Combine(BinDir, "r");

        /// <summary>Returns the names of any required files that are missing.</summary>
        public static List<string> MissingFiles()
        {
            var missing = new List<string>();
            if (!File.Exists(XtoolPath)) missing.Add(@"bin\xtool.exe");
            if (!File.Exists(LoaderPath)) missing.Add(@"bin\boot");
            if (!File.Exists(ResetXmlPath)) missing.Add(@"bin\r");
            return missing;
        }

        /// <summary>
        /// Finds Qualcomm 9008 ports. Same rule as the original tool: a value under
        /// HKLM\HARDWARE\DEVICEMAP\SERIALCOMM whose name contains "\Device\QC...USB"
        /// (the Qualcomm QDLoader driver). Friendly names come from WMI when available.
        /// </summary>
        public static List<EdlDevice> Scan()
        {
            var ports = new List<string>();
            try
            {
                using (var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM"))
                {
                    if (key != null)
                    {
                        foreach (var valueName in key.GetValueNames())
                        {
                            if (valueName.IndexOf(@"Device\QC", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                valueName.IndexOf("USB", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                var port = key.GetValue(valueName) as string;
                                if (!string.IsNullOrEmpty(port) && !ports.Contains(port, StringComparer.OrdinalIgnoreCase))
                                    ports.Add(port);
                            }
                        }
                    }
                }
            }
            catch
            {
                // Registry not readable: return what we have.
            }

            var names = FriendlyNames();
            return ports
                .OrderBy(p => PortNumber(p))
                .Select(p => new EdlDevice
                {
                    Port = p,
                    Name = names.TryGetValue(p, out var n) ? n : "Qualcomm HS-USB QDLoader 9008"
                })
                .ToList();
        }

        private static int PortNumber(string port)
        {
            var m = Regex.Match(port ?? "", @"\d+");
            return m.Success ? int.Parse(m.Value) : int.MaxValue;
        }

        private static Dictionary<string, string> FriendlyNames()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var searcher = new ManagementObjectSearcher(
                    "SELECT Name FROM Win32_PnPEntity WHERE Name LIKE '%(COM%'"))
                {
                    foreach (ManagementObject mo in searcher.Get())
                    {
                        var name = mo["Name"] as string;
                        if (string.IsNullOrEmpty(name)) continue;
                        var m = Regex.Match(name, @"\((COM\d+)\)");
                        if (m.Success) map[m.Groups[1].Value] = name.Substring(0, m.Index).Trim();
                    }
                }
            }
            catch
            {
                // WMI unavailable: fall back to the generic name.
            }
            return map;
        }

        /// <summary>
        /// Fallback (old method): uploads bin\boot as firehose loader, then sends bin\r:
        ///   xtool.exe -protocol FIREHOSE -p COMx -f boot -x r
                /// Output is streamed line by line to <paramref name="log"/>.
        /// </summary>
        public static RebootResult RebootWithLoader(string port, Action<string> log, int timeoutSeconds = 30)
        {
            {
                var psi = new ProcessStartInfo(XtoolPath, "-protocol FIREHOSE -p " + port + " -f boot -x r")
                {
                    WorkingDirectory = BinDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                var output = new System.Text.StringBuilder();
                using (var proc = new Process { StartInfo = psi })
                {
                    DataReceivedEventHandler onLine = (s, e) =>
                    {
                        if (string.IsNullOrWhiteSpace(e.Data)) return;
                        lock (output) output.AppendLine(e.Data);
                        log("  " + e.Data.Trim());
                    };
                    proc.OutputDataReceived += onLine;
                    proc.ErrorDataReceived += onLine;

                    try { proc.Start(); }
                    catch (Exception ex)
                    {
                        return new RebootResult { Success = false, Message = "Could not start xtool.exe: " + ex.Message, Output = "" };
                    }
                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();

                    if (!proc.WaitForExit(timeoutSeconds * 1000))
                    {
                        try { proc.Kill(); } catch { }
                        return new RebootResult { Success = false, Message = "xtool did not finish within " + timeoutSeconds + " s", Output = "" };
                    }
                    proc.WaitForExit(); // flush async output

                    string text;
                    lock (output) text = output.ToString();

                    if (text.Contains("Status: 0 The operation completed successfully."))
                        return new RebootResult { Success = true, Message = "Rebooted to system", Output = text };
                    if (text.Contains("Status: 21 The device is not ready."))
                        return new RebootResult { Success = false, Message = "Device is not ready", Output = text };
                    if (text.IndexOf("Sahara hello", StringComparison.OrdinalIgnoreCase) >= 0)
                        return new RebootResult { Success = false, Message = "No Sahara hello (re-enter 9008 mode)", Output = text };
                    return new RebootResult { Success = false, Message = "Loader method failed", Output = text };
                }
            }
        }

        /// <summary>Runs the loader-free reset in a child process (see Program.Main).</summary>
        public static RebootResult SaharaReset(string port, Action<string> log, int timeoutSeconds = 25)
        {
            {
                var psi = new ProcessStartInfo(System.Windows.Forms.Application.ExecutablePath, "--sahara-reset " + port)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                RebootResult result = null;
                using (var proc = new Process { StartInfo = psi })
                {
                    proc.OutputDataReceived += (s, e) =>
                    {
                        if (string.IsNullOrWhiteSpace(e.Data)) return;
                        if (e.Data.StartsWith("RESULT|"))
                        {
                            var p = e.Data.Split(new[] { '|' }, 4);
                            result = new RebootResult { Success = p[1] == "1", SessionUsed = p[2] == "1", Message = p[3], Output = "" };
                        }
                        else log(e.Data);
                    };
                    proc.Start();
                    proc.BeginOutputReadLine();
                    if (!proc.WaitForExit(timeoutSeconds * 1000))
                    {
                        try { proc.Kill(); } catch { }
                        return new RebootResult { Success = false, SessionUsed = true, Message = "Timed out talking to the device", Output = "" };
                    }
                    proc.WaitForExit();
                }
                return result ?? new RebootResult { Success = false, Message = "Reset helper failed", Output = "" };
            }
        }

        /// <summary>
        /// After a reset, watches the port. Returns true if the device came straight
        /// back in 9008 mode (EDL flag still set), false if it left for good.
        /// </summary>
        public static bool CameBackToEdl(string port)
        {
            bool seenGone = false;
            int presentStreak = 0;
            DateTime? goneSince = null;
            var start = DateTime.UtcNow;
            while ((DateTime.UtcNow - start).TotalSeconds < 12)
            {
                bool present = Scan().Exists(d => string.Equals(d.Port, port, StringComparison.OrdinalIgnoreCase));
                if (!present) { seenGone = true; presentStreak = 0; goneSince = goneSince ?? DateTime.UtcNow; }
                else { presentStreak++; goneSince = null; }

                // Gone for 4 s straight = it left 9008 for good.
                if (goneSince.HasValue && (DateTime.UtcNow - goneSince.Value).TotalSeconds >= 4) return false;

                // Present for ~1.5 s after the first 3 s (or after we saw it vanish) = back in EDL.
                if (presentStreak >= 5 && (seenGone || (DateTime.UtcNow - start).TotalSeconds > 3)) return true;
                Thread.Sleep(300);
            }
            return false;
        }
    }
}
