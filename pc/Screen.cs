using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace PocketDesk
{
    /// Copies the main screen into memory, at full size or scaled down, with GDI (works on every Windows 10/11 PC).
    public sealed unsafe class Grabber : IDisposable
    {
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, int rop);
        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, int sw, int sh, int rop);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
        [DllImport("gdi32.dll")] static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr old);
        [DllImport("gdi32.dll")] static extern bool GdiFlush();
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER bi, uint usage, out IntPtr bits, IntPtr sec, uint off);

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight; public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }

        const int SRCCOPY = 0x00CC0020, HALFTONE = 4;
        IntPtr dc, dib, old;
        public IntPtr Bits;
        public int W, H, Stride, ScreenW, ScreenH, SrcX, SrcY;

        /// The monitor at (srcX, srcY) of size screenW x screenH, into a picture of w x h.
        public Grabber(int srcX, int srcY, int screenW, int screenH, int w, int h)
        {
            SrcX = srcX; SrcY = srcY; ScreenW = screenW; ScreenH = screenH; W = w; H = h; Stride = w * 4;
            IntPtr scr = GetDC(IntPtr.Zero);
            dc = CreateCompatibleDC(scr);
            ReleaseDC(IntPtr.Zero, scr);
            var bi = new BITMAPINFOHEADER { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
            dib = CreateDIBSection(dc, ref bi, 0, out Bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero) throw new Exception("could not make the screen buffer");
            old = SelectObject(dc, dib);
            if (w != screenW || h != screenH) { SetStretchBltMode(dc, HALFTONE); SetBrushOrgEx(dc, 0, 0, IntPtr.Zero); }
        }

        /// False when the screen cannot be read (for example the lock screen or a UAC prompt in 1.0).
        public bool Grab()
        {
            IntPtr scr = GetDC(IntPtr.Zero);
            if (scr == IntPtr.Zero) return false;
            bool ok = W == ScreenW && H == ScreenH
                ? BitBlt(dc, 0, 0, W, H, scr, SrcX, SrcY, SRCCOPY)
                : StretchBlt(dc, 0, 0, W, H, scr, SrcX, SrcY, ScreenW, ScreenH, SRCCOPY);
            ReleaseDC(IntPtr.Zero, scr);
            GdiFlush();
            return ok;
        }

        public void Dispose()
        {
            if (dc != IntPtr.Zero) { SelectObject(dc, old); DeleteObject(dib); DeleteDC(dc); dc = IntPtr.Zero; }
        }
    }

    /// Finds the parts of the picture that changed since the last frame, in 64 by 64 tiles,
    /// joined into a few rectangles.
    public sealed unsafe class Differ
    {
        public const int T = 64;
        readonly int w, h, stride, cols, rows;
        readonly byte[] prev;
        bool first = true;

        public Differ(int w, int h, int stride)
        {
            this.w = w; this.h = h; this.stride = stride;
            cols = (w + T - 1) / T; rows = (h + T - 1) / T;
            prev = new byte[stride * h];
        }

        public void Reset() { first = true; }

        public List<Rectangle> Changes(IntPtr bits)
        {
            var dirty = new bool[rows, cols];
            byte* cur = (byte*)bits;
            fixed (byte* pv = prev)
            {
                for (int ty = 0; ty < rows; ty++)
                {
                    int y0 = ty * T, y1 = Math.Min(h, y0 + T);
                    for (int tx = 0; tx < cols; tx++)
                    {
                        int x0 = tx * T, x1 = Math.Min(w, x0 + T), n = (x1 - x0) * 4;
                        bool d = first;
                        for (int y = y0; y < y1 && !d; y++)
                        {
                            long* a = (long*)(cur + y * stride + x0 * 4), b = (long*)(pv + y * stride + x0 * 4);
                            int k = n / 8;
                            for (int i = 0; i < k; i++) if (a[i] != b[i]) { d = true; break; }
                            if (!d && (n & 7) != 0 && *(int*)((byte*)a + n - 4) != *(int*)((byte*)b + n - 4)) d = true;
                        }
                        if (!d) continue;
                        dirty[ty, tx] = true;
                        for (int y = y0; y < y1; y++) Buffer.MemoryCopy(cur + y * stride + x0 * 4, pv + y * stride + x0 * 4, n, n);
                    }
                }
            }
            first = false;

            // runs of changed tiles in each row, then runs that line up from row to row become one rectangle
            var open = new List<Rectangle>(); var done = new List<Rectangle>();
            long area = 0;
            for (int ty = 0; ty < rows; ty++)
            {
                var runs = new List<Rectangle>();
                for (int tx = 0; tx < cols; tx++)
                {
                    if (!dirty[ty, tx]) continue;
                    int s = tx; while (tx + 1 < cols && dirty[ty, tx + 1]) tx++;
                    runs.Add(new Rectangle(s, ty, tx - s + 1, 1));
                }
                var next = new List<Rectangle>();
                foreach (var o in open)
                {
                    int i = runs.FindIndex(r => r.X == o.X && r.Width == o.Width);
                    if (i >= 0) { next.Add(new Rectangle(o.X, o.Y, o.Width, o.Height + 1)); runs.RemoveAt(i); }
                    else done.Add(o);
                }
                next.AddRange(runs);
                open = next;
            }
            done.AddRange(open);
            var px = new List<Rectangle>();
            foreach (var r in done)
            {
                var p = Rectangle.Intersect(new Rectangle(r.X * T, r.Y * T, r.Width * T, r.Height * T), new Rectangle(0, 0, w, h));
                area += (long)p.Width * p.Height;
                px.Add(p);
            }
            // much changed: one picture is smaller and quicker than many
            if (px.Count > 48 || area > (long)w * h * 6 / 10) { px.Clear(); if (area > 0) px.Add(new Rectangle(0, 0, w, h)); }
            return px;
        }
    }

    public static unsafe class Jpeg
    {
        static readonly ImageCodecInfo codec = Array.Find(ImageCodecInfo.GetImageEncoders(), c => c.MimeType == "image/jpeg");

        public static byte[] Encode(IntPtr bits, int stride, Rectangle r, int quality)
        {
            using (var b = new Bitmap(r.Width, r.Height, stride, PixelFormat.Format32bppRgb, new IntPtr((byte*)bits + r.Y * stride + r.X * 4)))
            using (var ms = new MemoryStream())
            using (var ep = new EncoderParameters(1))
            {
                ep.Param[0] = new EncoderParameter(Encoder.Quality, (long)quality);
                b.Save(ms, codec, ep);
                return ms.ToArray();
            }
        }
    }

    /// The mouse pointer: where it is, and its picture when it changes.
    public static class Pointer
    {
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct CURSORINFO { public int cbSize, flags; public IntPtr hCursor; public POINT pt; }
        [StructLayout(LayoutKind.Sequential)] struct ICONINFO { public bool fIcon; public int xHotspot, yHotspot; public IntPtr hbmMask, hbmColor; }
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CURSORINFO ci);
        [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr h, out ICONINFO ii);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);

        public static bool Read(out int x, out int y, out bool shown, out IntPtr handle)
        {
            var ci = new CURSORINFO { cbSize = Marshal.SizeOf(typeof(CURSORINFO)) };
            x = y = 0; shown = false; handle = IntPtr.Zero;
            if (!GetCursorInfo(ref ci)) return false;
            x = ci.pt.X; y = ci.pt.Y; shown = (ci.flags & 1) != 0 || (Privacy.CursorHidden && ci.hCursor != IntPtr.Zero); handle = ci.hCursor;
            return true;
        }

        [DllImport("user32.dll")] static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int w, int h, int step, IntPtr brush, int flags);

        /// The pointer's picture as PNG with its hot spot. It is drawn on black and on white: the difference gives
        /// true transparency, and pixels that turn the screen's colour round (the I-beam) become black with a light edge.
        public static byte[] Picture(IntPtr h, out int hotX, out int hotY)
        {
            hotX = hotY = 0;
            ICONINFO ii; int size = 32;
            if (GetIconInfo(h, out ii))
            {
                hotX = ii.xHotspot; hotY = ii.yHotspot;
                if (ii.hbmColor != IntPtr.Zero) { using (var b = Image.FromHbitmap(ii.hbmColor)) size = Math.Max(b.Width, b.Height); }
                else if (ii.hbmMask != IntPtr.Zero) { using (var b = Image.FromHbitmap(ii.hbmMask)) size = Math.Max(b.Width, b.Height / 2); }
                if (ii.hbmMask != IntPtr.Zero) DeleteObject(ii.hbmMask);
                if (ii.hbmColor != IntPtr.Zero) DeleteObject(ii.hbmColor);
            }
            size = Math.Max(16, Math.Min(256, size));
            using (var onBlack = new Bitmap(size, size, PixelFormat.Format32bppRgb))
            using (var onWhite = new Bitmap(size, size, PixelFormat.Format32bppRgb))
            {
                foreach (var pair in new[] { Tuple.Create(onBlack, Color.Black), Tuple.Create(onWhite, Color.White) })
                    using (var g = Graphics.FromImage(pair.Item1))
                    {
                        g.Clear(pair.Item2);
                        IntPtr dc = g.GetHdc();
                        DrawIconEx(dc, 0, 0, h, size, size, 0, IntPtr.Zero, 3);   // DI_NORMAL
                        g.ReleaseHdc(dc);
                    }
                var outp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
                var invert = new bool[size, size];
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        Color b = onBlack.GetPixel(x, y), w = onWhite.GetPixel(x, y);
                        int a = 255 - (w.G - b.G);
                        if (b.G > w.G + 64) { invert[x, y] = true; outp.SetPixel(x, y, Color.Black); continue; }
                        a = Math.Max(0, Math.Min(255, a));
                        if (a == 0) continue;
                        outp.SetPixel(x, y, Color.FromArgb(a, Math.Min(255, b.R * 255 / a), Math.Min(255, b.G * 255 / a), Math.Min(255, b.B * 255 / a)));
                    }
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        if (invert[x, y] || outp.GetPixel(x, y).A > 0) continue;
                        bool near = false;
                        for (int dy = -1; dy <= 1 && !near; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int nx = x + dx, ny = y + dy;
                                if (nx >= 0 && ny >= 0 && nx < size && ny < size && invert[nx, ny]) { near = true; break; }
                            }
                        if (near) outp.SetPixel(x, y, Color.White);
                    }
                using (outp)
                using (var ms = new MemoryStream()) { outp.Save(ms, ImageFormat.Png); return ms.ToArray(); }
            }
        }
    }
}
