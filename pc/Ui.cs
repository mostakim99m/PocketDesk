using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PocketDesk
{
    public static class Look
    {
        public static bool Dark;
        public static float K = 1;
        public static string Face = "Nirmala UI"; // has both English and Bangla letters
        public static Color Bg, Card, Ink, Sub, Line, Main, On, Hero, Danger;
        /// Filled buttons and on/off states: a deeper accent with white text, calm in dark mode too (Main stays for accent text).
        public static Color Solid, OnSolid;

        public static int S(float v) { return (int)Math.Round(v * K); }

        public static void Load(string theme)
        {
            Dark = theme == "dark" || (theme != "light" && SystemDark());
            Bg = Hex(Dark ? 0x0d1220 : 0xe9eef9); Card = Hex(Dark ? 0x18213a : 0xffffff);
            Ink = Hex(Dark ? 0xe8edf9 : 0x111a33); Sub = Hex(Dark ? 0xa3afcc : 0x4a5779); Line = Hex(Dark ? 0x2a3555 : 0xd5ddef);
            Main = Hex(Dark ? 0x8aaeff : 0x2f5bd3); On = Hex(Dark ? 0x0a1640 : 0xffffff); Hero = Hex(Dark ? 0x22408f : 0x2f5bd3);
            Danger = Hex(Dark ? 0xff9d94 : 0xb3261e);
            Solid = Hex(Dark ? 0x24396e : 0x2f5bd3); OnSolid = Dark ? Main : Color.White;   // dark: a dim tint with the light accent, like the other apps
        }

        static bool SystemDark()
        {
            try { return Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1)) == 0; }
            catch (Exception) { return false; }
        }

        /// Menus (the tray menu) in the app's colours, light or dark.
        public static void ThemeMenu(ToolStrip m)
        {
            m.Renderer = new MenuLook();
            m.BackColor = Card;
            m.Font = F(14, false);
            m.Padding = new Padding(S(4), S(6), S(4), S(6));
            foreach (ToolStripItem it in m.Items) { it.ForeColor = it.Tag is Color ? (Color)it.Tag : it.Enabled ? Ink : Sub; it.BackColor = Card; it.Padding = new Padding(S(2), S(3), S(2), S(3)); }
            if (m.IsHandleCreated) RoundMenu(m.Handle);
        }

        public static Color Hex(int v) { return Color.FromArgb(255, v >> 16 & 255, v >> 8 & 255, v & 255); }

        static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        public static Font F(float px, bool bold)
        {
            string k = px + (bold ? "b" : "") + K;
            Font f;
            if (!fonts.TryGetValue(k, out f)) fonts[k] = f = new Font(Face, px * K, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
            return f;
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, RectangleF r, float rad, Color c) { using (var p = Round(r, rad)) using (var b = new SolidBrush(c)) g.FillPath(b, p); }

        public static void Text(Graphics g, string s, Font f, Rectangle r, Color c, TextFormatFlags more)
        { TextRenderer.DrawText(g, s, f, r, c, more | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding); }

        /// Line icons on a 24 by 24 grid.
        public static void Icon(Graphics g, string name, RectangleF box, Color c)
        {
            var old = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(box.X, box.Y); g.ScaleTransform(box.Width / 24, box.Height / 24);
            using (var p = new Pen(c, 2) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                switch (name)
                {
                    case "copy":
                        using (var r = Round(new RectangleF(8, 8, 12, 12), 3)) g.DrawPath(p, r);
                        g.DrawLines(p, new[] { new PointF(16, 5), new PointF(15, 4), new PointF(6, 4), new PointF(4, 6), new PointF(4, 15), new PointF(5, 16) }); break;
                    case "pin": case "pinned":
                        var pin = new[] { new PointF(9, 4), new PointF(15, 4), new PointF(14, 10), new PointF(17, 13), new PointF(7, 13), new PointF(10, 10) };
                        if (name == "pinned") using (var b = new SolidBrush(c)) g.FillPolygon(b, pin);
                        g.DrawPolygon(p, pin); g.DrawLine(p, 12, 13, 12, 20); break;
                    case "trash":
                        g.DrawLine(p, 5, 7, 19, 7); g.DrawLines(p, new[] { new PointF(7, 7), new PointF(8, 20), new PointF(16, 20), new PointF(17, 7) });
                        g.DrawLines(p, new[] { new PointF(9.5f, 7), new PointF(9.5f, 4), new PointF(14.5f, 4), new PointF(14.5f, 7) }); break;
                    case "send": g.DrawLine(p, 5, 12, 19, 12); g.DrawLines(p, new[] { new PointF(13, 6), new PointF(19, 12), new PointF(13, 18) }); break;
                    case "back": g.DrawLine(p, 5, 12, 19, 12); g.DrawLines(p, new[] { new PointF(11, 6), new PointF(5, 12), new PointF(11, 18) }); break;
                    case "find": g.DrawEllipse(p, 4.5f, 4.5f, 13, 13); g.DrawLine(p, 16, 16, 20.5f, 20.5f); break;
                    case "phone":
                        using (var r = Round(new RectangleF(7, 3, 10, 18), 2.5f)) g.DrawPath(p, r);
                        g.DrawLine(p, 11, 18, 13, 18); break;
                    case "plus": g.DrawLine(p, 12, 5, 12, 19); g.DrawLine(p, 5, 12, 19, 12); break;
                    case "close": g.DrawLine(p, 6, 6, 18, 18); g.DrawLine(p, 18, 6, 6, 18); break;
                    case "settings":
                        g.DrawLine(p, 4, 7, 13, 7); g.DrawLine(p, 19, 7, 20, 7); g.DrawEllipse(p, 13, 4, 6, 6);
                        g.DrawLine(p, 4, 17, 5, 17); g.DrawLine(p, 11, 17, 20, 17); g.DrawEllipse(p, 5, 14, 6, 6); break;
                }
            g.Restore(old);
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);
        public static void TitleBar(Form f) { try { int v = Dark ? 1 : 0; DwmSetWindowAttribute(f.Handle, 20, ref v, 4); } catch (Exception) { } }
        /// Hides a window from the screen while it is drawn (no white flash).
        public static void Cloak(IntPtr h, bool on) { try { int v = on ? 1 : 0; DwmSetWindowAttribute(h, 13, ref v, 4); } catch (Exception) { } }
        /// Windows 11: small round corners and a border in the theme's line colour (ignored on Windows 10).
        public static void RoundMenu(IntPtr h)
        {
            try { int v = 3; DwmSetWindowAttribute(h, 33, ref v, 4); v = Line.B << 16 | Line.G << 8 | Line.R; DwmSetWindowAttribute(h, 34, ref v, 4); } catch (Exception) { }
        }
    }

    public sealed class Btn : Button
    {
        public Color Face = Color.Empty, Border = Color.Empty; public float Radius = 14; public string Icon; public Color Under = Color.Empty; bool over;
        public Btn(string text, float px, bool bold)
        {
            Text = text; Font = Look.F(px, bold); FlatStyle = FlatStyle.Flat; Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
        protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { over = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Under != Color.Empty ? Under : Parent.BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            if (Face != Color.Empty) Look.Fill(g, r, Look.S(Radius), over ? ControlPaint.Light(Face, .15f) : Face);
            if (Border != Color.Empty || (Focused && ShowFocusCues))
                using (var p = Look.Round(r, Look.S(Radius))) using (var pen = new Pen(Focused && ShowFocusCues ? ForeColor : Border, Look.K * 1.5f)) g.DrawPath(pen, p);
            if (Icon != null) { float d = Look.S(20); Look.Icon(g, Icon, new RectangleF((Width - d) / 2f - .5f, (Height - d) / 2f - .5f, d, d), ForeColor); return; }
            Look.Text(g, Text, Font, ClientRectangle, ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    public sealed class Toggle : CheckBox
    {
        public Toggle() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); Cursor = Cursors.Hand; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias;
            float h = Look.S(28), w = Look.S(50), y = (Height - h) / 2;
            Look.Fill(g, new RectangleF(1, y, w, h), h / 2, Checked ? Look.Solid : Look.Hex(0x7c869e));
            float d = Look.S(20), pad = Look.S(4);
            using (var b = new SolidBrush(Checked ? Look.OnSolid : Color.White)) g.FillEllipse(b, Checked ? w - d - pad + 1 : pad + 1, y + pad, d, d);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
        }
    }

    /// Small message at the bottom right that never takes the keyboard.
    public sealed class Toast : Form
    {
        static Toast now;
        readonly Timer t = new Timer { Interval = 2600 };
        readonly string head, body;
        /// Settings › Show popups off: only problems (red) still pop up.
        public static bool Quiet;
        public static void Pop(string head, string body, Color ground) { if (Quiet && ground.ToArgb() != Look.Hex(0xb3261e).ToArgb()) return; if (now != null && !now.IsDisposed) now.Close(); now = new Toast(head, body, ground); now.Show(); }
        Toast(string h, string b, Color c)
        {
            head = h; body = (b ?? "").Replace("\r", " ").Replace("\n", " ");
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual; DoubleBuffered = true; BackColor = c;
            Size = new Size(Look.S(360), Look.S(body.Length > 0 ? 84 : 56));
            var a = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(a.Right - Width - Look.S(16), a.Bottom - Height - Look.S(16));
            using (var p = Look.Round(new RectangleF(0, 0, Width, Height), Look.S(16))) Region = new Region(p);
            t.Tick += delegate { Close(); }; t.Start();
            Click += delegate { Close(); };
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80; return p; } }
        protected override void OnFormClosed(FormClosedEventArgs e) { t.Dispose(); base.OnFormClosed(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var one = TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
            Look.Text(e.Graphics, head, Look.F(16, true), new Rectangle(Look.S(18), Look.S(body.Length > 0 ? 12 : 14), Width - Look.S(36), Look.S(28)), Color.White, one);
            if (body.Length > 0) Look.Text(e.Graphics, body, Look.F(15, false), new Rectangle(Look.S(18), Look.S(44), Width - Look.S(36), Look.S(26)), Color.White, one);
        }
    }

    class MenuColors : ProfessionalColorTable
    {
        static Color Hot { get { return Look.Hex(Look.Dark ? 0x26345c : 0xdde5f8); } }
        public override Color ToolStripDropDownBackground { get { return Look.Card; } }
        public override Color ImageMarginGradientBegin { get { return Look.Card; } }
        public override Color ImageMarginGradientMiddle { get { return Look.Card; } }
        public override Color ImageMarginGradientEnd { get { return Look.Card; } }
        public override Color MenuItemSelected { get { return Hot; } }
        public override Color MenuItemSelectedGradientBegin { get { return Hot; } }
        public override Color MenuItemSelectedGradientEnd { get { return Hot; } }
        public override Color MenuItemBorder { get { return Hot; } }
        public override Color MenuBorder { get { return Look.Line; } }
        public override Color SeparatorDark { get { return Look.Line; } }
        public override Color SeparatorLight { get { return Look.Line; } }
    }

    class MenuLook : ToolStripProfessionalRenderer
    {
        public MenuLook() : base(new MenuColors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Tag is Color ? (Color)e.Item.Tag : e.Item.Enabled ? Look.Ink : Look.Sub;
            if (e.Item.Tag is Color) e.TextFont = Look.F(14, true);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Look.Sub;
            base.OnRenderArrow(e);
        }

        // Windows draws the (round) border on Windows 11; a square one drawn here would show at the corners.
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (Environment.OSVersion.Version.Build < 22000) base.OnRenderToolStripBorder(e);
        }

        // the highlighted item as a rounded box
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Look.Fill(e.Graphics, new RectangleF(Look.S(2), 0, e.Item.Width - Look.S(4) - 1, e.Item.Height - 1), Look.S(5), Look.Hex(Look.Dark ? 0x26345c : 0xdde5f8));
        }
    }

    /// A yes / no question in the app's colours (the Windows message box stayed light in the dark theme).
    public sealed class AskForm : Form
    {
        public static bool Ask(Form owner, string title, string text, string yes, bool danger)
        {
            using (var f = new AskForm(owner, title, text, yes, danger)) return f.ShowDialog(owner) == DialogResult.OK;
        }

        AskForm(Form owner, string title, string text, string yes, bool danger)
        {
            Text = title; AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            ClientSize = new Size(Look.S(380), Look.S(168)); BackColor = Look.Bg; DoubleBuffered = true;
            if (owner != null && owner.Icon != null) Icon = owner.Icon;
            StartPosition = FormStartPosition.Manual;
            Rectangle over = owner != null && owner.Visible ? owner.Bounds : Screen.PrimaryScreen.WorkingArea;
            Location = new Point(over.X + (over.Width - Width) / 2, over.Y + (over.Height - Height) / 2);
            var h = new Label { Text = title, Font = Look.F(18, true), ForeColor = Look.Ink, BackColor = Look.Bg, UseMnemonic = false };
            h.SetBounds(Look.S(24), Look.S(20), Look.S(332), Look.S(30));
            var b = new Label { Text = text, Font = Look.F(14, false), ForeColor = Look.Sub, BackColor = Look.Bg, UseMnemonic = false };
            b.SetBounds(Look.S(24), Look.S(56), Look.S(332), Look.S(44));
            var ok = new Btn(yes, 15, true) { Face = danger ? Look.Danger : Look.Solid, ForeColor = danger && Look.Dark ? Look.On : Look.OnSolid, Radius = 18, DialogResult = DialogResult.OK };
            ok.SetBounds(Look.S(256), Look.S(114), Look.S(100), Look.S(38));
            var no = new Btn("Cancel", 15, true) { Face = Look.Card, ForeColor = Look.Ink, Radius = 18, DialogResult = DialogResult.Cancel };
            no.SetBounds(Look.S(146), Look.S(114), Look.S(100), Look.S(38));
            Controls.AddRange(new Control[] { h, b, ok, no });
            AcceptButton = ok; CancelButton = no;
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Look.TitleBar(this); Look.Cloak(Handle, true); }
        protected override void OnShown(EventArgs e) { base.OnShown(e); ActiveControl = null; Refresh(); Look.Cloak(Handle, false); }
    }

    /// The About popup, like the other apps: icon, name, version, what it does, who made it.
    public sealed class AboutForm : Form
    {
        public AboutForm(Icon icon, Rectangle over, bool owned)
        {
            Text = "About PocketDesk"; AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            ShowInTaskbar = !owned; TopMost = !owned;
            ClientSize = new Size(Look.S(400), Look.S(236)); BackColor = Look.Bg; DoubleBuffered = true;
            // placed by hand in the middle of the window, or of the screen with the tray: CenterScreen put it
            // at the top left when the main window was hidden
            StartPosition = FormStartPosition.Manual;
            Location = new Point(over.X + (over.Width - Width) / 2, over.Y + (over.Height - Height) / 2);
            if (icon != null) Icon = icon;
            var pic = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom, BackColor = Look.Bg };
            pic.SetBounds(Look.S(24), Look.S(22), Look.S(52), Look.S(52));
            if (icon != null) using (var big = new Icon(icon, 64, 64)) pic.Image = big.ToBitmap();
            Controls.Add(pic);
            Add("PocketDesk", 22, true, Look.Ink, 92, 20, 280, 32);
            Add("Version " + AppInfo.Version, 14, false, Look.Sub, 93, 52, 280, 22);
            Add("Control this PC from your Android phone: live screen, touch and keyboard, at home and over Tailscale.", 14, false, Look.Ink, 24, 92, 352, 44);
            Add("Developed by Mostakim Alam", 15, true, Look.Main, 24, 146, 352, 24);
            var ok = new Btn("OK", 15, true) { Face = Look.Solid, ForeColor = Look.OnSolid, Radius = 18, DialogResult = DialogResult.OK };
            ok.SetBounds(Look.S(296), Look.S(184), Look.S(80), Look.S(38));
            Controls.Add(ok);
            AcceptButton = ok; CancelButton = ok;
        }

        void Add(string t, float px, bool bold, Color c, float x, float y, float w, float h)
        {
            var l = new Label { Text = t, Font = Look.F(px, bold), ForeColor = c, BackColor = Look.Bg, UseMnemonic = false };
            l.SetBounds(Look.S(x), Look.S(y), Look.S(w), Look.S(h));
            Controls.Add(l);
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Look.TitleBar(this); Look.Cloak(Handle, true); }
        protected override void OnShown(EventArgs e) { base.OnShown(e); Refresh(); Look.Cloak(Handle, false); }
    }
}
