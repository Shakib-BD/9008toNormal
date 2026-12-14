using System;
using System.Windows.Forms;

namespace EdlToNormal
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            // Helper mode: a child process the GUI spawns to do the loader-free
            // Sahara reset in isolation (so the COM handle is always released when
            // it exits). It talks to the port directly and needs no unpacked files,
            // so it never extracts or sweeps the temp folder.
            if (args.Length == 2 && args[0] == "--sahara-reset")
            {
                var r = EdlReset.Run(args[1], s => { Console.Out.WriteLine(s); Console.Out.Flush(); });
                Console.Out.WriteLine("RESULT|" + (r.Success ? 1 : 0) + "|" + (r.SessionUsed ? 1 : 0) + "|" + r.Message);
                Console.Out.Flush();
                return r.Success ? 0 : 1;
            }

            // GUI mode: unpack the embedded bin files, run, then always clean up.
            try { Bootstrap.Extract(); }
            catch { /* fall back to a loose bin folder if present */ }
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
                return 0;
            }
            finally
            {
                Bootstrap.Cleanup();
            }
        }
    }
}
