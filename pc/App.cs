using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Timer = System.Windows.Forms.Timer;

[assembly: AssemblyTitle("PocketDesk")]
[assembly: AssemblyProduct("PocketDesk")]

namespace PocketDesk
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += (o, e) => Log(e.ExceptionObject as Exception);
            // the installed version: the service, and the agent it starts in the session with the screen
            if (Array.IndexOf(args, "-service") >= 0) { Store.Machine = true; System.ServiceProcess.ServiceBase.Run(new PdService()); return; }
            if (Array.IndexOf(args, "-agent") >= 0) { RunAgent(); return; }
            bool first;
            using (var one = new Mutex(true, "PocketDesk.One", out first))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, "PocketDesk.Show"))
            {
                if (!first) { show.Set(); return; }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += (o, e) => Log(e.Exception);
                using (var g = Graphics.FromHwnd(IntPtr.Zero)) Look.K = g.DpiX / 96f;
                var store = Store.Load();
                Look.Load(store.Theme);
                var f = new MainForm(store);
                IntPtr h = f.Handle;
                new Thread(delegate () { while (true) { show.WaitOne(); try { f.BeginInvoke((Action)f.Open); } catch (Exception) { return; } } }) { IsBackground = true }.Start();
                if (Array.IndexOf(args, "-tray") < 0) f.Open();
                Application.Run();
                GC.KeepAlive(one);
            }
        }

        static void RunAgent()
        {
            Store.Machine = true;
            bool first;
            using (var one = new Mutex(true, "Global\\PocketDesk.Agent", out first))
            {
                if (!first) return;
                var store = Store.Load();
                var host = new Host(store) { Clip = new Clip(), CtrlAltDel = PdService.AskForSas };
                host.Start();
                new UiPipe(host, store).Start();
                Thread.Sleep(Timeout.Infinite);
                GC.KeepAlive(one);
            }
        }

        public static void Log(Exception e)
        {
            try { System.IO.Directory.CreateDirectory(Store.Dir); System.IO.File.AppendAllText(System.IO.Path.Combine(Store.Dir, "crash.log"), DateTime.Now + "  " + e + "\r\n\r\n"); } catch (Exception) { }
        }
    }

    public sealed class MainForm : Form
    {
        readonly Store store;
        readonly IHost host;
        readonly NotifyIcon tray = new NotifyIcon();
        readonly Panel page = new Smooth();
        readonly Timer pairTimer = new Timer { Interval = 1000 };
        Bar bar;
        bool pairing, quitting; DateTime pairEnds;
        string phone, how;   // connected phone, and over what

        sealed class Smooth : Panel { public Smooth() { DoubleBuffered = true; } }

        public MainForm(Store s)
        {
            store = s;
            // installed: the service's agent talks to phones (lock screen too); portable: this program does
            host = PdService.Installed() ? (IHost)new RemoteHost() : new LocalHost(s);
            if (host.Installed && s.Devices.Count > 0)
            {
                // phones paired before the service: handed to the agent (RemoteHost), and kept out of this file
                try { System.IO.File.Copy(System.IO.Path.Combine(Store.UserDir, "settings.json"), RemoteHost.ImportFile, true); } catch (Exception) { }
                lock (Store.Lock) s.Devices.Clear();
                s.Save();
            }
            Text = "PocketDesk"; AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
            ClientSize = new Size(Look.S(420), Look.S(640));
            StartPosition = FormStartPosition.Manual;
            var area = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(area.Right - Width - Look.S(16), Math.Max(area.Top, area.Bottom - Height - Look.S(16)));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }
            BackColor = Look.Bg;
            Controls.Add(page); page.Dock = DockStyle.Fill; page.BackColor = Look.Bg;
            // a remote desktop is only useful if it is running: on at the first start, and the user can turn it off
            if (!store.Started) { store.Started = true; store.Save(); try { AutoStart = true; } catch (Exception) { } }
            else if (AutoStart) AutoStart = true;   // the program may have moved

            tray.Icon = Icon ?? SystemIcons.Application; tray.Visible = true; tray.Text = "PocketDesk";
            tray.MouseClick += (o, e) => { if (e.Button == MouseButtons.Left) Open(); };
            var menu = new ContextMenuStrip { ShowImageMargin = false };
            menu.HandleCreated += delegate { Look.RoundMenu(menu.Handle); };
            Action fill = delegate
            {
                menu.Items.Clear();
                var st = menu.Items.Add(phone != null ? phone + " (" + how + ")" : "No phone connected");
                st.Enabled = false; st.Tag = phone != null ? Look.Main : Look.Ink;
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Open PocketDesk", null, delegate { Open(); });
                if (phone != null) menu.Items.Add("Disconnect the phone", null, delegate { host.Kick("Disconnected on the PC"); });
                menu.Items.Add("About PocketDesk", null, delegate { ShowAbout(); });
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Exit", null, delegate { Quit(); });
                Look.ThemeMenu(menu);
            };
            tray.MouseDown += (o, e) => { if (e.Button == MouseButtons.Right) fill(); };
            fill();
            tray.ContextMenuStrip = menu;

            host.Connected += (n, w) => Ui(() =>
            {
                phone = n; how = w;
                tray.Text = "PocketDesk: " + n + " connected";
                if (store.ShowBar) { if (bar != null) bar.Close(); bar = new Bar(n); bar.Show(); }
                Build();
            });
            host.Disconnected += why => Ui(() =>
            {
                if (phone == null) return;
                phone = null;
                tray.Text = "PocketDesk";
                if (bar != null) { bar.Close(); bar = null; }
                Build();
            });
            host.DevicesChanged += () => Ui(() =>
            {
                if (pairing) { pairing = false; pairTimer.Stop(); Toast.Pop("Phone added", "You can now connect from it.", Look.Hero); }
                Build();
            });
            host.Problem += m => Ui(() => Toast.Pop("PocketDesk cannot listen", m, Look.Hex(0xb3261e)));
            host.FileReceived += f => Ui(() => Toast.Pop("File from " + (phone ?? "the phone"), System.IO.Path.GetFileName(f) + " is in Downloads.", Look.Hero));
            pairTimer.Tick += delegate { if (DateTime.UtcNow > pairEnds) StopPair(); else if (countdown != null && !countdown.IsDisposed) countdown.Text = CountdownText(); };
            host.Start();
            Build();
            Location = new Point(area.Right - Width - Look.S(16), Math.Max(area.Top, area.Bottom - Height - Look.S(16)));
        }

        void Ui(Action a) { try { if (IsHandleCreated) BeginInvoke(a); } catch (Exception) { } }

        public void Open()
        {
            if (!Visible) { Look.Cloak(Handle, true); Show(); Refresh(); Look.Cloak(Handle, false); }
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Look.TitleBar(this); }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!quitting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); StopPair(); return; }
            base.OnFormClosing(e);
        }

        void Quit()
        {
            if (phone != null && !AskForm.Ask(Visible ? this : null, "Exit PocketDesk?", "The phone that is connected will be disconnected.", "Exit", true)) return;
            quitting = true;
            host.Kick("PocketDesk was closed on the PC");
            tray.Visible = false;
            Application.Exit();
        }

        bool aboutOpen;
        void ShowAbout()
        {
            if (aboutOpen) return;
            aboutOpen = true;
            bool owned = Visible && WindowState != FormWindowState.Minimized;
            try { using (var f = new AboutForm(Icon, owned ? Bounds : Screen.FromPoint(Cursor.Position).WorkingArea, owned)) f.ShowDialog(owned ? this : null); }
            finally { aboutOpen = false; }
        }

        static bool AutoStart
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")) return k != null && k.GetValue("PocketDesk") != null; }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    if (value) k.SetValue("PocketDesk", "\"" + Application.ExecutablePath + "\" -tray"); else k.DeleteValue("PocketDesk", false);
                }
            }
        }

        void StartPair()
        {
            // the installed version asks the service's agent: never wait for it here, the window would freeze
            new Thread(() =>
            {
                string code = host.StartPairing();
                Ui(() =>
                {
                    if (string.IsNullOrEmpty(code)) { Toast.Pop("PocketDesk is starting", "Try again in a moment.", Look.Hero); return; }
                    pairing = true; pairEnds = DateTime.UtcNow.AddMinutes(5); pairCode = code;
                    pairTimer.Start();
                    Build();
                });
            }) { IsBackground = true }.Start();
        }

        void StopPair()
        {
            if (!pairing) return;
            pairing = false; pairTimer.Stop(); host.StopPairing();
            Build();
        }
        string pairCode;
        Label countdown;
        string CountdownText()
        {
            int left = Math.Max(0, (int)(pairEnds - DateTime.UtcNow).TotalSeconds);
            return "In PocketDesk on the phone, tap Add a PC. The code works once, for " + (left / 60) + ":" + (left % 60).ToString("00") + " more.";
        }

        // ---------- the page ----------
        Label Say(Control on, string t, float px, bool bold, float x, float y, float w, float h, Color c)
        {
            var l = new Label { Text = t, Font = Look.F(px, bold), ForeColor = c, BackColor = on.BackColor, UseMnemonic = false, AutoEllipsis = true };
            l.SetBounds(Look.S(x), Look.S(y), Look.S(w), Look.S(h));
            on.Controls.Add(l);
            return l;
        }

        void Build()
        {
            page.SuspendLayout();
            foreach (Control c in page.Controls.Cast<Control>().ToList()) c.Dispose();
            page.Controls.Clear();

            // status card
            var head = new Panel { BackColor = phone != null ? Look.Hero : Look.Card };
            head.SetBounds(Look.S(16), Look.S(16), Look.S(388), Look.S(phone != null ? 128 : 104));
            head.Paint += (o, e) => { };
            Color hi = phone != null ? Color.White : Look.Ink, lo = phone != null ? Look.Hex(0xdbe4ff) : Look.Sub;
            Say(head, "PocketDesk", 22, true, 20, 16, 340, 32, hi);
            Say(head, phone != null ? "Connected: " + phone : "Ready. Open PocketDesk on your phone to connect.", 15, false, 20, 52, 350, 24, lo);
            if (phone != null)
            {
                Say(head, "over " + how, 14, false, 20, 76, 200, 22, lo);
                var dis = new Btn("Disconnect", 14, true) { Face = Color.White, ForeColor = Look.Hex(0x1b3a8f), Radius = 16 };
                dis.SetBounds(Look.S(250), Look.S(78), Look.S(120), Look.S(34));
                dis.Click += delegate { host.Kick("Disconnected on the PC"); };
                head.Controls.Add(dis);
            }
            else Say(head, Environment.MachineName + (host.Installed ? "  ·  lock screen and UAC too" : ""), 14, false, 20, 76, 350, 22, lo);
            Round(head, 18);
            page.Controls.Add(head);
            int y = head.Bottom + Look.S(18);

            if (pairing) y = PairCard(y); else y = Phones(y);

            // settings
            var set = new Panel { BackColor = Look.Card };
            set.SetBounds(Look.S(16), y, Look.S(388), Look.S(204));
            AddToggle(set, "Start with Windows, in the tray", 12, AutoStart, v => AutoStart = v);
            AddToggle(set, "Show a bar while a phone is connected", 58, store.ShowBar, v => { store.ShowBar = v; store.Save(); });
            AddToggle(set, "Privacy screen when a phone connects", 104, host.Privacy, v => host.Privacy = v);
            Say(set, "Privacy screen look", 15, false, 20, 160, 180, 24, Look.Ink);
            var looks = new[] { new Btn("Message", 14, false), new Btn("Clock", 14, false) };
            Action paint = () =>
            {
                for (int i = 0; i < 2; i++)
                {
                    bool on = host.PrivacyLook == i + 1;
                    looks[i].Face = on ? Look.Solid : Color.Empty; looks[i].Border = on ? Color.Empty : Look.Line;
                    looks[i].ForeColor = on ? Look.OnSolid : Look.Ink; looks[i].Invalidate();
                }
            };
            for (int i = 0; i < 2; i++)
            {
                int n = i + 1;
                looks[i].Radius = 16;
                looks[i].SetBounds(Look.S(198 + i * 88), Look.S(154), Look.S(82), Look.S(34));
                looks[i].Click += delegate { host.PrivacyLook = n; paint(); };
                set.Controls.Add(looks[i]);
            }
            paint();
            Round(set, 18);
            page.Controls.Add(set);
            y = set.Bottom + Look.S(10);

            var about = new Btn("About PocketDesk", 14, false) { ForeColor = Look.Main, Under = Look.Bg };
            about.SetBounds(Look.S(16), y, Look.S(160), Look.S(32));
            about.Click += delegate { ShowAbout(); };
            page.Controls.Add(about);
            Say(page, "Version " + AppInfo.Version, 13, false, 250, (y / Look.K) + 7, 154, 20, Look.Sub).TextAlign = ContentAlignment.TopRight;
            page.ResumeLayout();
            // the window fits what it shows (the code to scan makes it taller)
            int want = y + Look.S(44);
            if (ClientSize.Height != want) { int bottom = Bottom; ClientSize = new Size(Look.S(420), want); if (Visible) Top = Math.Max(Screen.FromControl(this).WorkingArea.Top, bottom - Height); }
        }

        int Phones(int y)
        {
            Say(page, "Phones", 16, true, 20, y / Look.K, 200, 26, Look.Ink);
            y += Look.S(32);
            List<Device> list = host.Devices();
            var card = new Panel { BackColor = Look.Card };
            int rows = Math.Max(1, list.Count);
            card.SetBounds(Look.S(16), y, Look.S(388), Look.S(rows * 60 + 68));
            int ry = 8;
            if (list.Count == 0) Say(card, "No phone yet. Add one to start.", 15, false, 20, 22, 340, 24, Look.Sub);
            foreach (var d in list)
            {
                var dev = d;
                var ic = new Panel { BackColor = Look.Card };
                ic.SetBounds(Look.S(16), Look.S(ry + 12), Look.S(28), Look.S(28));
                ic.Paint += (o, e) => Look.Icon(e.Graphics, "phone", new RectangleF(0, 0, Look.S(26), Look.S(26)), Look.Main);
                card.Controls.Add(ic);
                Say(card, d.Name, 15, true, 56, ry + 6, 260, 24, Look.Ink);
                string seen = d.LastSeen > 0 ? "Last used " + Ago(new DateTime(d.LastSeen, DateTimeKind.Utc)) : "Added";
                if (phone != null && phone == d.Name) seen = "Connected now";
                Say(card, seen, 13, false, 56, ry + 30, 260, 20, Look.Sub);
                var rm = new Btn("", 14, false) { Icon = "close", ForeColor = Look.Sub, Radius = 16 };
                rm.SetBounds(Look.S(332), Look.S(ry + 10), Look.S(36), Look.S(36));
                rm.Click += delegate
                {
                    if (!AskForm.Ask(this, "Remove " + dev.Name + "?", "It can no longer connect until you add it again.", "Remove", true)) return;
                    host.Remove(dev.Id);
                    if (phone == dev.Name) host.Kick("This phone was removed on the PC");
                    Build();
                };
                card.Controls.Add(rm);
                ry += 60;
            }
            var add = new Btn("Add a phone", 15, true) { Face = Look.Solid, ForeColor = Look.OnSolid, Radius = 20, Under = Look.Card };
            add.SetBounds(Look.S(16), Look.S(rows * 60 + 16), Look.S(356), Look.S(42));
            add.Click += delegate { StartPair(); };
            card.Controls.Add(add);
            Round(card, 18);
            page.Controls.Add(card);
            return card.Bottom + Look.S(16);
        }

        int PairCard(int y)
        {
            var card = new Panel { BackColor = Look.Card };
            card.SetBounds(Look.S(16), y, Look.S(388), Look.S(356));
            Say(card, "Scan this code with your phone", 16, true, 20, 14, 350, 26, Look.Ink);
            var qr = new Panel { BackColor = Color.White };
            qr.SetBounds(Look.S(104), Look.S(48), Look.S(180), Look.S(180));
            bool[,] m = Qr.Make(pairCode);
            qr.Paint += (o, e) =>
            {
                int n = m.GetLength(0); float cell = (qr.Width - Look.S(16)) / (float)n, off = Look.S(8);
                e.Graphics.Clear(Color.White);
                for (int yy = 0; yy < n; yy++) for (int xx = 0; xx < n; xx++)
                        if (m[xx, yy]) e.Graphics.FillRectangle(Brushes.Black, off + xx * cell, off + yy * cell, cell + .5f, cell + .5f);
            };
            card.Controls.Add(qr);
            countdown = Say(card, CountdownText(), 13, false, 20, 236, 350, 36, Look.Sub);
            var ips = Addr.Mine();
            bool ts = ips.Any(a => Addr.Tailscale(System.Net.IPAddress.Parse(a)));
            Say(card, ts ? "Tailscale is on: the phone can connect from anywhere." : "For use away from home, install Tailscale on this PC and on the phone.", 13, false, 20, 272, 350, 36, ts ? Look.Main : Look.Sub);
            var cancel = new Btn("Cancel", 14, true) { Face = Look.Bg, ForeColor = Look.Ink, Radius = 16, Under = Look.Card };
            cancel.SetBounds(Look.S(272), Look.S(312), Look.S(100), Look.S(32));
            cancel.Click += delegate { StopPair(); };
            card.Controls.Add(cancel);
            Round(card, 18);
            page.Controls.Add(card);
            return card.Bottom + Look.S(16);
        }

        void AddToggle(Panel on, string text, float y, bool value, Action<bool> set)
        {
            var t = new Toggle { Checked = value, BackColor = on.BackColor };
            t.SetBounds(Look.S(318), Look.S(y + 4), Look.S(56), Look.S(36));
            t.CheckedChanged += delegate { set(t.Checked); };
            on.Controls.Add(t);
            Say(on, text, 15, false, 20, y + 10, 290, 24, Look.Ink);
        }

        static void Round(Control c, float r)
        {
            using (var p = Look.Round(new RectangleF(0, 0, c.Width, c.Height), Look.S(r))) c.Region = new Region(p);
        }

        static string Ago(DateTime at)
        {
            var d = DateTime.UtcNow - at;
            if (d.TotalMinutes < 1) return "just now";
            if (d.TotalMinutes < 60) return (int)d.TotalMinutes + " min ago";
            if (d.TotalHours < 24) return (int)d.TotalHours + " hr ago";
            return (int)d.TotalDays + (d.TotalDays < 2 ? " day ago" : " days ago");
        }
    }

    /// A small sign at the top of the screen while a phone is connected. Clicks go through it to what is under it,
    /// and the phone does not see it, so it is never in the way. Disconnect from the tray icon or the window.
    public sealed class Bar : Form
    {
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);
        readonly string text;

        public Bar(string phone)
        {
            text = phone + " is connected";
            Text = "PocketDesk bar";   // not shown; lets the privacy screen find it and stay above it
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            BackColor = Look.Hex(0x22408f); DoubleBuffered = true; AutoScaleMode = AutoScaleMode.None;
            Opacity = 0.88;
            using (var g = CreateGraphics()) Size = new Size(Math.Min(Look.S(360), TextRenderer.MeasureText(g, text, Look.F(13, true)).Width + Look.S(44)), Look.S(28));
            var a = Screen.PrimaryScreen.Bounds;
            Location = new Point(a.X + (a.Width - Width) / 2, a.Y + Look.S(2));
            using (var p = Look.Round(new RectangleF(0, 0, Width, Height), Look.S(14))) Region = new Region(p);
        }

        protected override bool ShowWithoutActivation { get { return true; } }
        // no focus, not in Alt+Tab, and transparent to the mouse
        protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80 | 0x20 | 0x80000; return p; } }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); try { SetWindowDisplayAffinity(Handle, 0x11); } catch (Exception) { } }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var dot = new SolidBrush(Look.Hex(0x7dffb0))) e.Graphics.FillEllipse(dot, Look.S(12), Look.S(10), Look.S(8), Look.S(8));
            Look.Text(e.Graphics, text, Look.F(13, true), new Rectangle(Look.S(26), 0, Width - Look.S(32), Height), Color.White, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }
    }
}
