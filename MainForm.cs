using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace EdlToNormal
{
    internal sealed class MainForm : Form
    {
        private static readonly Color Accent = Color.FromArgb(0, 103, 192);
        private static readonly Color AccentHover = Color.FromArgb(0, 88, 166);
        private static readonly Color AccentDisabled = Color.FromArgb(150, 185, 220);
        private static readonly Color Border = Color.FromArgb(221, 225, 230);
        private static readonly Color SubtleBg = Color.FromArgb(248, 249, 251);
        private static readonly Color TextMain = Color.FromArgb(32, 33, 36);
        private static readonly Color TextMuted = Color.FromArgb(102, 108, 116);
        private static readonly Color Ok = Color.FromArgb(16, 124, 16);
        private static readonly Color Bad = Color.FromArgb(196, 43, 28);

        private readonly float _scale;
        private readonly Button _button = new Button();
        private readonly RichTextBox _log = new RichTextBox();
        private readonly Label _deviceText = new Label();
        private readonly Panel _deviceDot = new Panel();
        private readonly Panel _progress = new Panel();
        private readonly System.Windows.Forms.Timer _scanTimer = new System.Windows.Forms.Timer { Interval = 1500 };
        private readonly System.Windows.Forms.Timer _animTimer = new System.Windows.Forms.Timer { Interval = 100 };
        private readonly StringBuilder _pendingLog = new StringBuilder();

        private string _lastDeviceKey = "";
        private volatile bool _busy, _scanning;
        private int _progressValue;
        private Color _progressColor = Accent;

        public MainForm()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) _scale = g.DpiX / 96f;
            AutoScaleMode = AutoScaleMode.None;

            Text = "9008 to Normal";
            Font = new Font("Segoe UI", 9f);
            BackColor = Color.White;
            ForeColor = TextMain;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            ClientSize = Sz(440, 462);
            try { using (var st = AppIconStream()) Icon = new Icon(st); } catch { }

            BuildUi();

            _scanTimer.Tick += (s, e) => StartScan();
            _animTimer.Tick += (s, e) =>
            {
                _progressValue = Math.Min(90, _progressValue + Math.Max(1, (90 - _progressValue) / 14));
                _progress.Invalidate();
            };
            Load += OnLoad;
            FormClosed += (s, e) => Bootstrap.Cleanup();
        }

        private static Stream AppIconStream() =>
            typeof(MainForm).Assembly.GetManifestResourceStream("EdlToNormal.app.ico");

        private int S(int v) => (int)Math.Round(v * _scale);
        private Size Sz(int w, int h) => new Size(S(w), S(h));
        private Rectangle R(int x, int y, int w, int h) => new Rectangle(S(x), S(y), S(w), S(h));

        // ---------------------------------------------------------------- UI

        private void BuildUi()
        {
            // Header: icon + title
            var logo = new PictureBox { Bounds = R(20, 18, 44, 44), SizeMode = PictureBoxSizeMode.Zoom };
            try { logo.Image = Image.FromStream(typeof(MainForm).Assembly.GetManifestResourceStream("EdlToNormal.logo.png")); } catch { }

            var title = new Label
            {
                Text = "9008 to Normal",
                Font = new Font("Segoe UI Semibold", 14f),
                ForeColor = TextMain,
                AutoSize = true,
                Location = new Point(S(74), S(16))
            };
            var subtitle = new Label
            {
                Text = "Reboot Qualcomm EDL (9008) device to system",
                ForeColor = TextMuted,
                AutoSize = true,
                Location = new Point(S(76), S(44))
            };
            // Place the subtitle under the title's real rendered height (DPI safe).
            title.Location = new Point(S(74), S(14));
            subtitle.Location = new Point(S(76), title.Top + title.PreferredHeight - S(2));
            subtitle.AutoSize = false;
            subtitle.AutoEllipsis = true;
            subtitle.Size = new Size(S(420) - subtitle.Left, subtitle.PreferredHeight + S(4));

            // Device line
            var deviceBox = new Panel { Bounds = R(20, 80, 400, 40), BackColor = SubtleBg };
            deviceBox.Paint += (s, e) =>
            {
                using (var p = new Pen(Border)) e.Graphics.DrawRectangle(p, 0, 0, deviceBox.Width - 1, deviceBox.Height - 1);
            };
            _deviceDot.Bounds = R(14, 15, 10, 10);
            _deviceDot.BackColor = Color.Transparent;
            _deviceDot.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var b = new SolidBrush((Color)(_deviceDot.Tag ?? TextMuted)))
                    e.Graphics.FillEllipse(b, 0, 0, _deviceDot.Width - 1, _deviceDot.Height - 1);
            };
            _deviceText.Bounds = R(32, 1, 360, 38);
            _deviceText.TextAlign = ContentAlignment.MiddleLeft;
            _deviceText.AutoEllipsis = true;
            _deviceText.BackColor = Color.Transparent;
            deviceBox.Controls.Add(_deviceDot);
            deviceBox.Controls.Add(_deviceText);
            SetDevice(null);

            // Log
            var logBorder = new Panel { Bounds = R(20, 132, 400, 210), BackColor = Border, Padding = new Padding(1) };
            var logInner = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(S(8), S(6), S(4), S(4)) };
            _log.Dock = DockStyle.Fill;
            _log.ReadOnly = true;
            _log.BorderStyle = BorderStyle.None;
            _log.BackColor = Color.White;
            _log.ForeColor = TextMain;
            _log.Font = new Font("Consolas", 9f);
            _log.DetectUrls = false;
            _log.ScrollBars = RichTextBoxScrollBars.Vertical;
            _log.ContextMenuStrip = BuildLogMenu();
            logInner.Controls.Add(_log);
            logBorder.Controls.Add(logInner);

            // Progress
            _progress.Bounds = R(20, 354, 400, 6);
            _progress.Paint += (s, e) =>
            {
                using (var t = new SolidBrush(Color.FromArgb(232, 235, 239))) e.Graphics.FillRectangle(t, _progress.ClientRectangle);
                if (_progressValue > 0)
                    using (var f = new SolidBrush(_progressColor))
                        e.Graphics.FillRectangle(f, 0, 0, _progress.Width * _progressValue / 100, _progress.Height);
            };

            // The one button
            _button.Bounds = R(20, 372, 400, 48);
            _button.Text = "9008 to Normal";
            _button.FlatStyle = FlatStyle.Flat;
            _button.FlatAppearance.BorderSize = 0;
            _button.FlatAppearance.MouseOverBackColor = AccentHover;
            _button.FlatAppearance.MouseDownBackColor = AccentHover;
            _button.BackColor = Accent;
            _button.ForeColor = Color.White;
            _button.Font = new Font("Segoe UI Semibold", 11f);
            _button.Cursor = Cursors.Hand;
            _button.UseVisualStyleBackColor = false;
            _button.Click += (s, e) => StartReboot();

            // Credit line
            var credit = new LinkLabel
            {
                Text = "By- @Shakib_BD [TG]",
                LinkArea = new LinkArea(4, 10),
                AutoSize = true,
                ForeColor = TextMuted,
                LinkColor = Accent,
                ActiveLinkColor = AccentHover,
                VisitedLinkColor = Accent,
                LinkBehavior = LinkBehavior.HoverUnderline,
                TabStop = false
            };
            credit.Location = new Point((ClientSize.Width - credit.PreferredWidth) / 2, S(430));
            credit.LinkClicked += (s, e) =>
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://t.me/Shakib_BD") { UseShellExecute = true }); }
                catch { }
            };

            Controls.AddRange(new Control[] { logo, title, subtitle, deviceBox, logBorder, _progress, _button, credit });
            AcceptButton = _button;
            ActiveControl = _button;
            _log.TabStop = false;
        }

        private void SetDevice(EdlDevice d)
        {
            if (d == null)
            {
                _deviceDot.Tag = Color.FromArgb(180, 186, 194);
                _deviceText.ForeColor = TextMuted;
                _deviceText.Text = "Waiting for 9008 device…";
            }
            else
            {
                _deviceDot.Tag = Ok;
                _deviceText.ForeColor = TextMain;
                _deviceText.Text = d.Port + "  ·  " + d.Name;
            }
            _deviceDot.Invalidate();
        }

        // ------------------------------------------------------------ Logic

        private void OnLoad(object sender, EventArgs e)
        {
            Log("Ready. Connect a device in 9008 mode and press the button.", TextMuted);
            var missing = EdlTools.MissingFiles();
            if (missing.Count > 0)
                Log("Note: bin folder incomplete (" + string.Join(", ", missing) + "). Only the loader-free method is available.", TextMuted);
            StartScan();
            _scanTimer.Start();
        }

        /// <summary>Marshals an action onto the UI thread (safe from worker threads).</summary>
        private void UI(Action a)
        {
            if (IsDisposed || Disposing) return;
            try { BeginInvoke(a); } catch { }
        }

        private static Thread Worker(ThreadStart body)
        {
            var t = new Thread(body) { IsBackground = true };
            t.Start();
            return t;
        }

        private void StartScan()
        {
            if (_busy || _scanning) return;
            _scanning = true;
            Worker(() =>
            {
                try
                {
                    var devices = EdlTools.Scan();
                    var key = string.Join("|", devices.Select(d => d.Port));
                    UI(() =>
                    {
                        if (key == _lastDeviceKey) return;
                        _lastDeviceKey = key;
                        SetDevice(devices.FirstOrDefault());
                        if (devices.Count > 0)
                        {
                            _progressValue = 0;
                            _progress.Invalidate();
                        }
                        foreach (var d in devices) Log("Found " + d.Port + "  " + d.Name, Accent);
                    });
                }
                finally
                {
                    _scanning = false;
                }
            });
        }

        private void StartReboot()
        {
            if (_busy) return;
            SetBusy(true);
            Worker(RunReboot);
        }

        private void RunReboot()
        {
            bool allOk = true;
            bool showBar = true;
            try
            {
                UI(() => Log("Searching 9008 port…"));
                var devices = EdlTools.Scan();
                if (devices.Count == 0)
                {
                    allOk = false;
                    showBar = false;
                    UI(() => Log("Not found! Check the Qualcomm 9008 driver and USB cable.", Bad));
                    return;
                }

                bool haveLoader = EdlTools.MissingFiles().Count == 0;
                foreach (var d in devices)
                {
                    var dev = d;
                    UI(() => SetDevice(dev));
                    var port = d.Port;
                    bool ok = false;
                    string error = null;

                    // Same as the original tool: run xtool, and while the port is
                    // still there afterwards, run it again.
                    for (int pass = 1; pass <= 6; pass++)
                    {
                        int p = pass;
                        UI(() => Log(port + ": Rebooting To Normal…" + (p > 1 ? " (pass " + p + ")" : "")));
                        var result = haveLoader
                            ? EdlTools.RebootWithLoader(port, LogFromWorker, 120)
                            : EdlTools.SaharaReset(port, LogFromWorker);

                        if (!result.Success)
                        {
                            // xtool may report an error while the phone still reboots: check the port.
                            Thread.Sleep(3000);
                            var left = !EdlTools.Scan().Exists(x => string.Equals(x.Port, port, StringComparison.OrdinalIgnoreCase));
                            if (left) { var m = result.Message; UI(() => Log(port + ": " + m + ", but the device left 9008.", TextMuted)); ok = true; }
                            else error = result.Message;
                            break;
                        }

                        UI(() => Log(port + ": OK", Ok));
                        if (!EdlTools.CameBackToEdl(port))
                        {
                            ok = true;
                            break;
                        }
                        UI(() => Log(port + ": still in 9008, running again…", TextMuted));
                    }

                    if (ok)
                    {
                        UI(() => Log(port + ": device left 9008 and is booting to system.", Ok));
                    }
                    else
                    {
                        allOk = false;
                        var er = error;
                        UI(() =>
                        {
                            Log(port + ": " + (er ?? "Still in 9008 mode after 6 passes"), Bad);
                            Log("Unplug the phone, enter 9008 again and retry.", TextMuted);
                        });
                    }
                }
            }
            finally
            {
                bool fin = allOk, bar = showBar;
                UI(() =>
                {
                    FinishProgress(fin, bar);
                    SetBusy(false);
                    _lastDeviceKey = "?"; // force the device line to refresh
                    WriteLogFile();
                });
            }
        }

        private static bool PortStillThere(string port) =>
            Array.IndexOf(System.IO.Ports.SerialPort.GetPortNames(), port) >= 0;

        private void LogFromWorker(string text)
        {
            if (IsDisposed) return;
            BeginInvoke(new Action(() => Log(text, TextMuted, detail: true)));
        }

        private void FinishProgress(bool ok, bool show)
        {
            _animTimer.Stop();
            _progressColor = ok ? Ok : Bad;
            _progressValue = show ? 100 : 0;
            _progress.Invalidate();
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            _button.Enabled = !busy;
            _button.BackColor = busy ? AccentDisabled : Accent;
            _button.Text = busy ? "Rebooting…" : "9008 to Normal";
            UseWaitCursor = busy;
            if (busy)
            {
                _progressColor = Accent;
                _progressValue = 3;
                _progress.Invalidate();
                _animTimer.Start();
            }
        }

        // Raw tool output is a "detail" line: always saved to logs\, shown on
        // screen only when "Show details" is ticked (right-click the log).
        private readonly System.Collections.Generic.List<Tuple<string, string, Color, bool>> _entries =
            new System.Collections.Generic.List<Tuple<string, string, Color, bool>>();
        private bool _showDetails;

        private void Log(string text, Color? color = null, bool detail = false)
        {
            var stamp = DateTime.Now.ToString("HH:mm:ss");
            _pendingLog.Append(stamp).Append("  ").AppendLine(text);
            var entry = Tuple.Create(stamp, text, color ?? TextMain, detail);
            _entries.Add(entry);
            if (!detail || _showDetails) AppendEntry(entry);
            _log.ScrollToCaret();
        }

        private void AppendEntry(Tuple<string, string, Color, bool> e)
        {
            _log.SelectionStart = _log.TextLength;
            _log.SelectionLength = 0;
            _log.SelectionColor = TextMuted;
            _log.AppendText(e.Item1 + "  ");
            _log.SelectionColor = e.Item3;
            _log.AppendText((e.Item4 ? "  " : "") + e.Item2 + Environment.NewLine);
            _log.SelectionColor = _log.ForeColor;
        }

        private void SetShowDetails(bool show)
        {
            _showDetails = show;
            _log.Clear();
            foreach (var e in _entries)
                if (!e.Item4 || _showDetails) AppendEntry(e);
            _log.ScrollToCaret();
        }

        private ContextMenuStrip BuildLogMenu()
        {
            var menu = new ContextMenuStrip();
            var details = new ToolStripMenuItem("Show details") { CheckOnClick = true };
            details.CheckedChanged += (s, e) => SetShowDetails(details.Checked);
            var copy = new ToolStripMenuItem("Copy log", null, (s, e) =>
            {
                var sb = new StringBuilder();
                foreach (var x in _entries) sb.Append(x.Item1).Append("  ").AppendLine(x.Item2);
                if (sb.Length > 0) Clipboard.SetText(sb.ToString());
            });
            var open = new ToolStripMenuItem("Open logs folder", null, (s, e) =>
            {
                try
                {
                    var dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
                    Directory.CreateDirectory(dir);
                    System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\"");
                }
                catch { }
            });
            var clear = new ToolStripMenuItem("Clear", null, (s, e) => { _entries.Clear(); _log.Clear(); });
            menu.Items.AddRange(new ToolStripItem[] { details, copy, open, new ToolStripSeparator(), clear });
            return menu;
        }

        private void WriteLogFile()
        {
            try
            {
                var dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, DateTime.Now.ToString("yyyy-MM-dd") + ".txt"), _pendingLog.ToString());
                _pendingLog.Clear();
            }
            catch
            {
                // Folder not writable: keep the log on screen only.
            }
        }
    }
}
