using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace EdlToNormal
{
    /// <summary>
    /// Unpacks the embedded, encrypted bin files (xtool.exe, boot, r) to a private
    /// temp folder at startup, and removes them reliably when the tool closes.
    ///
    /// Honest note: the AES key lives inside this exe, so this stops casual poking
    /// (you can't open the exe in a zip tool to pull the files out), but a determined
    /// person can still recover them from the temp folder while it runs, or by
    /// reversing the exe. It is obfuscation, not real DRM.
    /// </summary>
    internal static class Bootstrap
    {
        // Must match the pack step. Obfuscation key only.
        private static readonly byte[] Key = FromHex("6f9b2d4a7c1e8f05a3b6c9d2e5f8010a4b7d0e3f6a9c2d5e8f1b4a7d0c3e6f9b");
        private static readonly byte[] IV = FromHex("1a2b3c4d5e6f7081920a3b4c5d6e7f80");

        private const string Prefix = "9x8n_";

        private static string _dir;
        private static int _hooked;

        /// <summary>Folder the bin files were extracted to (null until Extract runs).</summary>
        public static string BinDir => _dir;

        public static void Extract()
        {
            if (_dir != null) return;

            // Remove anything left over from a previous run (covers a hard kill).
            SweepLeftovers();
            HookExitHandlers();

            byte[] plain;
            var asm = Assembly.GetExecutingAssembly();
            using (var res = asm.GetManifestResourceStream("EdlToNormal.payload.bin"))
            {
                if (res == null) throw new FileNotFoundException("Embedded payload missing.");
                var enc = new byte[res.Length];
                int read = 0;
                while (read < enc.Length)
                {
                    int n = res.Read(enc, read, enc.Length - read);
                    if (n <= 0) break;
                    read += n;
                }
                using (var aes = new AesManaged { Key = Key, IV = IV, Mode = CipherMode.CBC, Padding = PaddingMode.PKCS7 })
                using (var dec = aes.CreateDecryptor())
                    plain = dec.TransformFinalBlock(enc, 0, enc.Length);
            }

            var target = Path.Combine(Path.GetTempPath(), Prefix + Guid.NewGuid().ToString("N").Substring(0, 10));
            Directory.CreateDirectory(target);

            // Container: [int32 count], then per file [int32 nameLen][name][int64 dataLen][data].
            int pos = 0;
            int count = BitConverter.ToInt32(plain, pos); pos += 4;
            for (int i = 0; i < count; i++)
            {
                int nameLen = BitConverter.ToInt32(plain, pos); pos += 4;
                string name = Encoding.UTF8.GetString(plain, pos, nameLen); pos += nameLen;
                long dataLen = BitConverter.ToInt64(plain, pos); pos += 8;
                var dest = Path.Combine(target, Path.GetFileName(name));
                using (var fs = File.Create(dest))
                    fs.Write(plain, pos, (int)dataLen);
                pos += (int)dataLen;
            }

            _dir = target;
        }

        /// <summary>
        /// Removes the extracted files. Retries a few times because xtool.exe may
        /// still hold a handle for a moment after it exits.
        /// </summary>
        public static void Cleanup()
        {
            var dir = Interlocked.Exchange(ref _dir, null);
            if (dir == null) return;
            DeleteWithRetry(dir);
        }

        /// <summary>Deletes stray folders from earlier runs (e.g. after a hard kill).</summary>
        public static void SweepLeftovers()
        {
            try
            {
                var temp = Path.GetTempPath();
                foreach (var d in Directory.GetDirectories(temp, Prefix + "*"))
                {
                    // Skip our own live folder.
                    if (_dir != null && string.Equals(d, _dir, StringComparison.OrdinalIgnoreCase)) continue;
                    DeleteWithRetry(d, attempts: 2, delayMs: 100);
                }
            }
            catch { }
        }

        private static void DeleteWithRetry(string dir, int attempts = 10, int delayMs = 200)
        {
            for (int i = 0; i < attempts; i++)
            {
                try
                {
                    if (!Directory.Exists(dir)) return;
                    // Clear read-only flags that could block deletion.
                    foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                    {
                        try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
                    }
                    Directory.Delete(dir, true);
                    return;
                }
                catch
                {
                    Thread.Sleep(delayMs); // a handle may still be closing
                }
            }
        }

        private static void HookExitHandlers()
        {
            if (Interlocked.Exchange(ref _hooked, 1) != 0) return;
            try
            {
                AppDomain.CurrentDomain.ProcessExit += (s, e) => Cleanup();
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Cleanup();
            }
            catch { }
        }

        private static byte[] FromHex(string hex)
        {
            var b = new byte[hex.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return b;
        }
    }
}
