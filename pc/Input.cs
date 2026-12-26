using System;
using System.Runtime.InteropServices;

namespace PocketDesk
{
    /// Mouse and keyboard as if typed here (SendInput).
    public static class Input
    {
        [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Explicit)] struct UNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
        [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public UNION u; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);

        const uint MOVE = 0x1, LEFTDOWN = 0x2, LEFTUP = 0x4, RIGHTDOWN = 0x8, RIGHTUP = 0x10, MIDDLEDOWN = 0x20, MIDDLEUP = 0x40,
                   WHEEL = 0x800, HWHEEL = 0x1000, ABSOLUTE = 0x8000;
        const uint KEYUP = 0x2, UNICODE = 0x4, EXTENDED = 0x1;

        static void Send(params INPUT[] i) { SendInput((uint)i.Length, i, Marshal.SizeOf(typeof(INPUT))); }
        static INPUT Mouse(int dx, int dy, uint data, uint flags) { var i = new INPUT { type = 0 }; i.u.mi = new MOUSEINPUT { dx = dx, dy = dy, mouseData = data, dwFlags = flags }; return i; }

        /// Moves the pointer to a pixel of the main screen.
        public static void MoveTo(int x, int y, int screenW, int screenH)
        {
            x = Math.Max(0, Math.Min(screenW - 1, x)); y = Math.Max(0, Math.Min(screenH - 1, y));
            Send(Mouse((int)((x * 65535L + screenW / 2) / Math.Max(1, screenW - 1)), (int)((y * 65535L + screenH / 2) / Math.Max(1, screenH - 1)), 0, MOVE | ABSOLUTE));
        }

        public static void MoveBy(int dx, int dy, int screenW, int screenH)
        {
            POINT p; if (!GetCursorPos(out p)) return;
            MoveTo(p.X + dx, p.Y + dy, screenW, screenH);
        }

        public static void Button(int b, bool down)
        {
            uint f = b == 1 ? (down ? RIGHTDOWN : RIGHTUP) : b == 2 ? (down ? MIDDLEDOWN : MIDDLEUP) : (down ? LEFTDOWN : LEFTUP);
            Send(Mouse(0, 0, 0, f));
        }

        public static void Wheel(int dy, int dx)
        {
            if (dy != 0) Send(Mouse(0, 0, (uint)dy, WHEEL));
            if (dx != 0) Send(Mouse(0, 0, (uint)dx, HWHEEL));
        }

        static bool Extended(int vk)
        {
            switch (vk)
            {
                case 0x21: case 0x22: case 0x23: case 0x24: case 0x25: case 0x26: case 0x27: case 0x28: // page, end, home, arrows
                case 0x2D: case 0x2E: case 0x5B: case 0x5C: case 0x5D: case 0x6F: case 0x90: case 0xA3: case 0xA5: case 0x2C:
                    return true;
            }
            return false;
        }

        public static void Key(int vk, bool down)
        {
            var i = new INPUT { type = 1 };
            i.u.ki = new KEYBDINPUT { wVk = (ushort)vk, wScan = (ushort)MapVirtualKey((uint)vk, 0), dwFlags = (down ? 0 : KEYUP) | (Extended(vk) ? EXTENDED : 0) };
            Send(i);
        }

        /// Any text, Bangla too: each letter as a Unicode key press.
        public static void Text(string s)
        {
            foreach (char c in s)
            {
                if (c == '\n') { Key(0x0D, true); Key(0x0D, false); continue; }
                if (c == '\r') continue;
                var d = new INPUT { type = 1 }; d.u.ki = new KEYBDINPUT { wScan = c, dwFlags = UNICODE };
                var u = new INPUT { type = 1 }; u.u.ki = new KEYBDINPUT { wScan = c, dwFlags = UNICODE | KEYUP };
                Send(d, u);
            }
        }
    }
}
