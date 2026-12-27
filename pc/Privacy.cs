using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace PocketDesk
{
    /// Privacy screen: the PC's monitors show a dark "in use from a phone" screen, while the phone still sees and
    /// uses the desktop under it (the cover is left out of the screen picture and lets the phone's clicks through).
    /// The PC's own keyboard and mouse are blocked meanwhile (the installed version only; Ctrl+Alt+Del ends it).
    public sealed class Privacy
    {
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
        [DllImport("user32.dll")] static extern bool BlockInput(bool block);
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, int key, byte alpha, int flags);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);

        /// Only Windows' own taskbar and Start menu are pushed under the cover. Other always-on-top windows (a lock
        /// screen app such as FaceGuard, a break reminder such as EyeGuardian) stay above it: fighting them made both flicker.
        static bool ShellAbove(IntPtr cover)
        {
            var sb = new System.Text.StringBuilder(128);
            for (IntPtr h = GetWindow(cover, 3); h != IntPtr.Zero; h = GetWindow(h, 3))   // GW_HWNDPREV: the windows above
            {
                if (!IsWindowVisible(h)) continue;
                sb.Length = 0; GetClassName(h, sb, sb.Capacity);
                string c = sb.ToString();
                if (c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd" || c == "Windows.UI.Core.CoreWindow" || c == "XamlExplorerHostIslandWindow") return true;
            }
            return false;
        }

        Thread ui;
        volatile Form first;
        volatile bool blocked;

        public bool On { get { return ui != null; } }

        sealed class Cover : Form
        {
            readonly string phone; readonly int look; string shown = "";
            readonly System.Windows.Forms.Timer tick;
            public Cover(Rectangle r, string phone, int look)
            {
                this.phone = phone; this.look = look;
                FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
                BackColor = look == 1 ? Color.FromArgb(12, 16, 28) : Color.FromArgb(15, 29, 58); Bounds = r; DoubleBuffered = true;
                if (look != 1)
                {
                    tick = new System.Windows.Forms.Timer { Interval = 1000 };   // redraw when the minute changes
                    tick.Tick += delegate { if (DateTime.Now.ToString("t") != shown) Invalidate(); };
                    tick.Start();
                }
            }
            protected override void Dispose(bool disposing) { if (disposing && tick != null) tick.Dispose(); base.Dispose(disposing); }
            protected override bool ShowWithoutActivation { get { return true; } }
            // never focused, not in Alt+Tab, and clicks go through (the phone's clicks reach the desktop under it)
            protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80 | 0x20 | 0x80000 | 0x8; return p; } }
            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                // a layered window shows nothing until it is given its opacity (in 1.5 the cover stayed invisible)
                SetLayeredWindowAttributes(Handle, 0, 255, 2);
                SetWindowDisplayAffinity(Handle, 0x11);   // left out of screen pictures (Windows 10 2004 and newer)
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                if (look != 1) { PaintClock(g); return; }
                using (var big = new Font("Segoe UI Semibold", 26f)) using (var small = new Font("Segoe UI", 14f))
                using (var w = new SolidBrush(Color.White)) using (var s = new SolidBrush(Color.FromArgb(163, 175, 204)))
                {
                    var f = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    var r = ClientRectangle;
                    g.DrawString("This PC is in use from " + phone, big, w, new RectangleF(0, r.Height / 2 - 60, r.Width, 60), f);
                    g.DrawString("PocketDesk privacy screen", small, s, new RectangleF(0, r.Height / 2 + 4, r.Width, 40), f);
                }
            }

            /// Looks like a locked PC: time, date and a small "Locked" at the bottom; nothing says a phone is using it.
            void PaintClock(Graphics g)
            {
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                var now = DateTime.Now; shown = now.ToString("t");
                var r = ClientRectangle;
                float k = Math.Max(0.5f, r.Height / 1080f);
                var f = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Near };
                using (var time = new Font("Segoe UI Semibold", 96f * k, GraphicsUnit.Pixel)) using (var date = new Font("Segoe UI", 26f * k, GraphicsUnit.Pixel))
                using (var low = new Font("Segoe UI", 18f * k, GraphicsUnit.Pixel)) using (var icon = new Font("Segoe MDL2 Assets", 18f * k, GraphicsUnit.Pixel))
                using (var w = new SolidBrush(Color.White)) using (var d = new SolidBrush(Color.FromArgb(219, 228, 255))) using (var s = new SolidBrush(Color.FromArgb(143, 160, 200)))
                {
                    float top = r.Height * 0.16f;
                    g.DrawString(shown, time, w, new RectangleF(0, top, r.Width, 140 * k), f);
                    g.DrawString(now.ToString("dddd, d MMMM"), date, d, new RectangleF(0, top + 128 * k, r.Width, 50 * k), f);
                    // a lock glyph and "Locked", centred together near the bottom
                    const string word = "Locked";
                    float iw = g.MeasureString("\uE72E", icon).Width, ww = g.MeasureString(word, low).Width;
                    float x = (r.Width - iw - ww) / 2f, y = r.Height - 70 * k;
                    g.DrawString("\uE72E", icon, s, x, y + 2 * k);
                    g.DrawString(word, low, s, x + iw, y);
                }
            }
        }

        public void Show(string phone, int look)
        {
            if (ui != null) return;
            ui = new Thread(() =>
            {
                Desk.Follow();
                var covers = new System.Collections.Generic.List<Cover>();
                foreach (var m in Monitors.All()) { var c = new Cover(m, phone, look); c.Show(); covers.Add(c); }
                first = covers[0];
                // above the taskbar and the Start menu; other always-on-top programs are left alone
                var t = new System.Windows.Forms.Timer { Interval = 700 };
                t.Tick += delegate { foreach (var c in covers) if (ShellAbove(c.Handle)) SetWindowPos(c.Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); };
                t.Start();
                Application.Run();
                t.Dispose();
                foreach (var c in covers) c.Dispose();
            }) { IsBackground = true, Name = "privacy" };
            ui.SetApartmentState(ApartmentState.STA);
            ui.Start();
        }

        public void Hide()
        {
            var f = first; var t = ui;
            ui = null; first = null;
            if (f != null) { try { f.BeginInvoke(new Action(Application.ExitThread)); } catch (Exception) { } }
            else if (t != null) new Thread(() => { Thread.Sleep(800); var g = first; if (g != null) try { g.BeginInvoke(new Action(Application.ExitThread)); } catch (Exception) { } }) { IsBackground = true }.Start();
        }

        /// Call from the thread that sends the phone's input: only that thread may send input while it is blocked.
        public bool Block(bool on)
        {
            if (on == blocked) return true;
            if (!BlockInput(on)) return false;
            blocked = on;
            return true;
        }
    }
}
