using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace PocketDesk
{
    /// The desktop that has the keyboard and screen right now: the normal one, the lock / sign-in screen (Winlogon)
    /// or a UAC prompt. Only the installed version (running as SYSTEM through the service) can follow it there.
    public static class Desk
    {
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll", SetLastError = true)] static extern bool SetThreadDesktop(IntPtr d);
        [DllImport("user32.dll", SetLastError = true)] static extern bool CloseDesktop(IntPtr d);
        [DllImport("user32.dll", SetLastError = true)] static extern bool GetUserObjectInformation(IntPtr o, int index, StringBuilder info, int len, out int needed);
        const uint ALL = 0x10000000;

        [ThreadStatic] static string current;
        /// The calling thread is not on the input desktop (Windows refused the move): err is why.
        [ThreadStatic] public static int Stuck;
        [ThreadStatic] static IntPtr handle;

        public static string Name(IntPtr d)
        {
            var sb = new StringBuilder(256); int n;
            return GetUserObjectInformation(d, 2, sb, sb.Capacity * 2, out n) ? sb.ToString() : "";
        }

        /// Moves the calling thread to the input desktop if it changed. Call before reading the screen or sending input.
        /// Returns the input desktop's name ("Default", "Winlogon", …), or null when it cannot be opened (a normal user).
        public static string Follow()
        {
            IntPtr d = OpenInputDesktop(0, false, ALL);
            if (d == IntPtr.Zero) return null;
            string name = Name(d);
            if (name == current) { CloseDesktop(d); Stuck = 0; return name; }
            if (SetThreadDesktop(d))
            {
                if (handle != IntPtr.Zero) CloseDesktop(handle);
                handle = d; current = name; Stuck = 0;
            }
            else { Stuck = Marshal.GetLastWin32Error(); CloseDesktop(d); }
            return name;
        }
    }

    /// The monitors, in the virtual-screen pixels Windows uses for the mouse.
    public static class Monitors
    {
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cb; public RECT rc, work; public int flags; }
        delegate bool Proc(IntPtr m, IntPtr dc, ref RECT r, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, Proc p, IntPtr data);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO mi);

        /// The main monitor first, then the others from left to right.
        public static List<Rectangle> All()
        {
            var list = new List<Rectangle>(); Rectangle main = Rectangle.Empty;
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr dc, ref RECT r, IntPtr data) =>
            {
                var mi = new MONITORINFO { cb = Marshal.SizeOf(typeof(MONITORINFO)) };
                if (!GetMonitorInfo(m, ref mi)) return true;
                var rc = Rectangle.FromLTRB(mi.rc.L, mi.rc.T, mi.rc.R, mi.rc.B);
                if ((mi.flags & 1) != 0) main = rc; else list.Add(rc);
                return true;
            }, IntPtr.Zero);
            list.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
            if (main != Rectangle.Empty) list.Insert(0, main);
            if (list.Count == 0) list.Add(new Rectangle(0, 0, 1920, 1080));
            return list;
        }
    }
}

namespace PocketDesk
{
    /// Folders of the person signed in at the screen (the agent runs as SYSTEM, so it asks for their token).
    public static class Folders
    {
        [System.Runtime.InteropServices.DllImport("wtsapi32.dll", SetLastError = true)] static extern bool WTSQueryUserToken(uint session, out System.IntPtr token);
        [System.Runtime.InteropServices.DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(ref System.Guid id, uint flags, System.IntPtr token, out System.IntPtr path);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool CloseHandle(System.IntPtr h);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool ProcessIdToSessionId(uint pid, out uint session);

        public static string Downloads()
        {
            var id = new System.Guid("374DE290-123F-4565-9164-39C4925E467B");
            System.IntPtr token = System.IntPtr.Zero;
            if (Store.Machine)
            {
                uint s; ProcessIdToSessionId((uint)System.Diagnostics.Process.GetCurrentProcess().Id, out s);
                if (!WTSQueryUserToken(s, out token)) token = System.IntPtr.Zero;
            }
            try
            {
                System.IntPtr p;
                if (SHGetKnownFolderPath(ref id, 0, token, out p) == 0)
                {
                    string r = System.Runtime.InteropServices.Marshal.PtrToStringUni(p);
                    System.Runtime.InteropServices.Marshal.FreeCoTaskMem(p);
                    if (!Store.Machine || !r.StartsWith(System.Environment.GetFolderPath(System.Environment.SpecialFolder.Windows), System.StringComparison.OrdinalIgnoreCase)) return r;
                }
            }
            finally { if (token != System.IntPtr.Zero) CloseHandle(token); }
            // nobody signed in (lock screen at start-up): the shared Downloads
            return System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.CommonDocuments), "..", "Downloads");
        }
    }
}
