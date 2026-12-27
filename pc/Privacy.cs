using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace PocketDesk
{
    /// Privacy screen: the PC's monitors show a dark "in use from a phone" screen, while the phone still sees and
    /// uses the desktop under it (the cover is left out of the screen picture and lets the phone's clicks through).
    /// The PC's own keyboard and mouse are blocked meanwhile (the pointer does not move either). Ctrl+Alt+Del
    /// on the PC ends the blocking. The phone's input is sent by this program (marked injected) and always goes through.
    public sealed class Privacy
    {
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
        delegate IntPtr HookProc(int code, IntPtr wp, IntPtr lp);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc p, IntPtr mod, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr wp, IntPtr lp);
        [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr d);
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, int key, byte alpha, int flags);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
        delegate void WinEventProc(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc p, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr h);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("Magnification.dll")] static extern bool MagInitialize();
        [DllImport("Magnification.dll")] static extern bool MagUninitialize();
        [DllImport("Magnification.dll")] static extern bool MagShowSystemCursor(bool show);

        /// The mouse pointer is hidden on the PC's monitors while the cover shows: the phone moves it, and a pointer
        /// moving over the cover told the people at the PC what was being done. The phone still gets and draws it.

        static readonly System.Collections.Generic.Dictionary<int, bool> shellPid = new System.Collections.Generic.Dictionary<int, bool>();
        /// Windows of explorer.exe: the taskbar and Start, and what shell add-ons such as StartAllBack put there.
        static bool FromExplorer(IntPtr h)
        {
            int pid; GetWindowThreadProcessId(h, out pid);
            bool yes;
            if (shellPid.TryGetValue(pid, out yes)) return yes;
            try { using (var p = System.Diagnostics.Process.GetProcessById(pid)) yes = string.Equals(p.ProcessName, "explorer", StringComparison.OrdinalIgnoreCase); }
            catch (Exception) { yes = false; }
            if (shellPid.Count > 200) shellPid.Clear();
            shellPid[pid] = yes;
            return yes;
        }

        /// Windows kept under the cover: the taskbar, the Start menu, tooltips (the mouse moving over the desktop under
        /// the cover shows them) and PocketDesk's own bar. Other always-on-top windows (a lock screen app such as
        /// FaceGuard, a break reminder such as EyeGuardian) stay above it: fighting them made both flicker.
        static bool KeepUnder(IntPtr h)
        {
            var sb = new System.Text.StringBuilder(128);
            GetClassName(h, sb, sb.Capacity);
            string c = sb.ToString();
            if (c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd" || c == "Windows.UI.Core.CoreWindow" || c == "XamlExplorerHostIslandWindow"
                || c == "tooltips_class32" || c == "SysShadow") return true;
            sb.Length = 0; GetWindowText(h, sb, sb.Capacity);
            return sb.ToString() == "PocketDesk bar" || FromExplorer(h);
        }

        /// Puts the cover just above the highest window that belongs under it, so windows above that one keep their place.
        static void Settle(IntPtr cover)
        {
            IntPtr top = IntPtr.Zero;
            for (IntPtr h = GetWindow(cover, 3); h != IntPtr.Zero; h = GetWindow(h, 3))   // GW_HWNDPREV: the windows above
                if (IsWindowVisible(h) && KeepUnder(h)) top = h;
            if (top == IntPtr.Zero) return;
            IntPtr prev = GetWindow(top, 3);
            SetWindowPos(cover, prev == IntPtr.Zero ? new IntPtr(-1) : prev, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
        }
        static WinEventProc shownProc;   // kept alive while the hook is in place

        Thread ui;
        volatile Form first;
        volatile bool blocked;
        static HookProc mouseProc, keyProc;   // kept alive while the hooks are in place

        /// Physical input is dropped while blocked; injected input (the phone's) goes through.
        IntPtr OnMouse(int code, IntPtr wp, IntPtr lp)
        {
            if (code >= 0 && blocked && (Marshal.ReadInt32(lp, 12) & 1) == 0) return new IntPtr(1);   // not LLMHF_INJECTED
            return CallNextHookEx(IntPtr.Zero, code, wp, lp);
        }
        IntPtr OnKey(int code, IntPtr wp, IntPtr lp)
        {
            if (code >= 0 && blocked && (Marshal.ReadInt32(lp, 8) & 0x10) == 0) return new IntPtr(1);   // not LLKHF_INJECTED
            return CallNextHookEx(IntPtr.Zero, code, wp, lp);
        }

        static string InputDesk()
        {
            IntPtr d = OpenInputDesktop(0, false, 0x0001);
            if (d == IntPtr.Zero) return null;
            try { return Desk.Name(d); } finally { CloseDesktop(d); }
        }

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
                // transparent until its first picture is drawn (no white flash); Show() makes it opaque afterwards
                SetLayeredWindowAttributes(Handle, 0, 0, 2);
                int off = 1; DwmSetWindowAttribute(Handle, 3, ref off, 4);   // DWMWA_TRANSITIONS_FORCEDISABLED: no fade-in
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
                string desk = Desk.Follow();
                var covers = new System.Collections.Generic.List<Cover>();
                foreach (var m in Monitors.All()) { var c = new Cover(m, phone, look); c.Show(); c.Update(); covers.Add(c); }
                foreach (var c in covers) SetLayeredWindowAttributes(c.Handle, 0, 255, 2);   // drawn: now opaque
                first = covers[0];
                // the windows that belong under the cover go under it as soon as they show, and every 0.7 s to be sure
                var t = new System.Windows.Forms.Timer { Interval = 250 };
                t.Tick += delegate { foreach (var c in covers) Settle(c.Handle); };
                t.Start();
                // a window shown, windows reordered (the taskbar comes forward when the pointer nears Start), or a new
                // foreground window: put the cover back above what belongs under it at once
                shownProc = (hook, ev, h, obj, child, thread, time) =>
                {
                    if (ev == 0x8002 && (obj != 0 || !KeepUnder(h))) return;
                    foreach (var c in covers) Settle(c.Handle);
                };
                IntPtr shown = SetWinEventHook(0x8002, 0x8002, IntPtr.Zero, shownProc, 0, 0, 0);   // EVENT_OBJECT_SHOW, out of context
                IntPtr order = SetWinEventHook(0x8004, 0x8004, IntPtr.Zero, shownProc, 0, 0, 0);   // EVENT_OBJECT_REORDER
                IntPtr fore = SetWinEventHook(0x0003, 0x0003, IntPtr.Zero, shownProc, 0, 0, 0);    // EVENT_SYSTEM_FOREGROUND
                bool mag = false;
                try { mag = MagInitialize(); if (mag) MagShowSystemCursor(false); } catch (Exception) { mag = false; }
                // the PC's own keys and clicks; Ctrl+Alt+Del (another desktop takes the input) lets them through again
                mouseProc = OnMouse; keyProc = OnKey;
                IntPtr mod = GetModuleHandle(null);
                IntPtr hm = SetWindowsHookEx(14, mouseProc, mod, 0), hk = SetWindowsHookEx(13, keyProc, mod, 0);   // WH_MOUSE_LL, WH_KEYBOARD_LL
                var watch = new System.Windows.Forms.Timer { Interval = 300 };
                watch.Tick += delegate { if (blocked) { string now = InputDesk(); if (now != null && desk != null && now != desk) blocked = false; } };
                watch.Start();
                Application.Run();
                watch.Dispose();
                if (shown != IntPtr.Zero) UnhookWinEvent(shown);
                if (order != IntPtr.Zero) UnhookWinEvent(order);
                if (fore != IntPtr.Zero) UnhookWinEvent(fore);
                if (mag) { try { MagShowSystemCursor(true); MagUninitialize(); } catch (Exception) { } }
                if (hm != IntPtr.Zero) UnhookWindowsHookEx(hm);
                if (hk != IntPtr.Zero) UnhookWindowsHookEx(hk);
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

        /// Blocks or frees the PC's own keyboard and mouse while the privacy screen is shown.
        public bool Block(bool on)
        {
            blocked = on;
            return true;
        }
    }
}
