using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace PocketDesk
{
    /// The installed version: a Windows service (LocalSystem) keeps an agent running in the session that has the
    /// screen. The agent runs as SYSTEM, so it can show and use the lock screen, the sign-in screen, UAC prompts and
    /// programs running as administrator. The tray app talks to the agent through a named pipe.
    public sealed class PdService : ServiceBase
    {
        public const string ServiceName0 = "PocketDesk";
        Thread watch;
        volatile bool stopping;
        Process agent; uint agentSession = 0xFFFFFFFF;

        public PdService() { ServiceName = ServiceName0; CanStop = true; CanHandleSessionChangeEvent = true; }

        protected override void OnStart(string[] args)
        {
            watch = new Thread(Watch) { IsBackground = true, Name = "agent watch" };
            watch.Start();
            new Thread(SasPipe) { IsBackground = true, Name = "sas" }.Start();
        }

        protected override void OnStop()
        {
            stopping = true;
            Kill();
        }

        protected override void OnSessionChange(SessionChangeDescription d)
        {
            if (d.Reason == SessionChangeReason.ConsoleConnect || d.Reason == SessionChangeReason.ConsoleDisconnect) agentSession = 0xFFFFFFFE;   // check now
        }

        void Kill()
        {
            try { if (agent != null && !agent.HasExited) agent.Kill(); } catch (Exception) { }
            agent = null;
        }

        void Watch()
        {
            int quickExits = 0; DateTime started = DateTime.MinValue;
            while (!stopping)
            {
                try
                {
                    uint s = Native.WTSGetActiveConsoleSessionId();
                    bool dead = agent == null || agent.HasExited;
                    if (s != 0xFFFFFFFF && (dead || s != agentSession))
                    {
                        if (dead && agent != null && (DateTime.UtcNow - started).TotalSeconds < 10) quickExits++; else if (!dead) quickExits = 0;
                        Kill();
                        if (quickExits >= 5) { Thread.Sleep(30000); quickExits = 0; }
                        agent = Native.StartInSession(s, Process.GetCurrentProcess().MainModule.FileName, "-agent");
                        agentSession = s; started = DateTime.UtcNow;
                    }
                }
                catch (Exception e) { Program.Log(e); Thread.Sleep(5000); }
                Thread.Sleep(1000);
            }
        }

        /// Ctrl+Alt+Del for the agent: only a service may send it.
        void SasPipe()
        {
            while (!stopping)
            {
                try
                {
                    var ps = new PipeSecurity();
                    ps.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
                    using (var p = new NamedPipeServerStream("PocketDesk.Svc", PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.None, 256, 256, ps))
                    {
                        p.WaitForConnection();
                        int b = p.ReadByte();
                        if (b == 1) { Native.SendSAS(false); p.WriteByte(1); }
                    }
                }
                catch (Exception) { Thread.Sleep(1000); }
            }
        }

        public static string AskForSas()
        {
            try
            {
                using (var p = new NamedPipeClientStream(".", "PocketDesk.Svc", PipeDirection.InOut))
                {
                    p.Connect(2000);
                    p.WriteByte(1);
                    return p.ReadByte() == 1 ? null : "Windows did not take Ctrl+Alt+Del.";
                }
            }
            catch (Exception) { return "Ctrl+Alt+Del did not work: the PocketDesk service is not answering."; }
        }

        public static bool Installed()
        {
            try { using (var c = new ServiceController(ServiceName0)) { var x = c.Status; return true; } }
            catch (Exception) { return false; }
        }
    }

    static class Native
    {
        [DllImport("kernel32.dll")] public static extern uint WTSGetActiveConsoleSessionId();
        [DllImport("sas.dll")] public static extern void SendSAS(bool asUser);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr p, uint access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool DuplicateTokenEx(IntPtr t, uint access, IntPtr attrs, int level, int type, out IntPtr dup);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool SetTokenInformation(IntPtr t, int cls, ref uint value, int len);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] public static extern bool GetNamedPipeClientSessionId(IntPtr pipe, out uint session);
        [DllImport("kernel32.dll")] public static extern bool ProcessIdToSessionId(uint pid, out uint session);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct STARTUPINFO
        {
            public int cb; public string lpReserved, lpDesktop, lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }
        [StructLayout(LayoutKind.Sequential)] struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool CreateProcessAsUser(IntPtr token, string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);

        /// Starts this program as SYSTEM in another session (the one with the screen), on its interactive desktop.
        public static Process StartInSession(uint session, string exe, string args)
        {
            IntPtr tok, dup;
            if (!OpenProcessToken(GetCurrentProcess(), 0x0002 | 0x0008 | 0x0001 | 0x0080 | 0x0100, out tok)) throw new Exception("OpenProcessToken " + Marshal.GetLastWin32Error());
            try
            {
                if (!DuplicateTokenEx(tok, 0x02000000, IntPtr.Zero, 2, 1, out dup)) throw new Exception("DuplicateTokenEx " + Marshal.GetLastWin32Error());
                try
                {
                    if (!SetTokenInformation(dup, 12, ref session, 4)) throw new Exception("SetTokenInformation " + Marshal.GetLastWin32Error());
                    var si = new STARTUPINFO { cb = Marshal.SizeOf(typeof(STARTUPINFO)), lpDesktop = "winsta0\\default" };
                    PROCESS_INFORMATION pi;
                    var cmd = new StringBuilder("\"" + exe + "\" " + args);
                    if (!CreateProcessAsUser(dup, null, cmd, IntPtr.Zero, IntPtr.Zero, false, 0x08000000 | 0x00000400, IntPtr.Zero, Path.GetDirectoryName(exe), ref si, out pi))
                        throw new Exception("CreateProcessAsUser " + Marshal.GetLastWin32Error());
                    CloseHandle(pi.hThread); CloseHandle(pi.hProcess);
                    return Process.GetProcessById(pi.dwProcessId);
                }
                finally { CloseHandle(dup); }
            }
            finally { CloseHandle(tok); }
        }
    }

    /// What the window and tray need from the part that talks to phones: in this process (portable version)
    /// or in the service's agent (installed version).
    public interface IHost
    {
        event Action<string, string> Connected;
        event Action<string> Disconnected;
        event Action DevicesChanged;
        event Action<string> Problem;
        event Action<string> FileReceived;
        bool Installed { get; }
        /// The privacy screen comes on by itself when a phone connects.
        bool Privacy { get; set; }
        /// The privacy screen's look: 1 message, 2 clock.
        int PrivacyLook { get; set; }
        void Start();
        string StartPairing();
        void StopPairing();
        void Kick(string why);
        List<Device> Devices();
        void Remove(string id);
    }

    public sealed class LocalHost : IHost
    {
        readonly Host h; readonly Store store;
        public LocalHost(Store s) { store = s; h = new Host(s) { Clip = new Clip() }; }
        public event Action<string, string> Connected { add { h.Connected += value; } remove { h.Connected -= value; } }
        public event Action<string> Disconnected { add { h.Disconnected += value; } remove { h.Disconnected -= value; } }
        public event Action DevicesChanged { add { h.DevicesChanged += value; } remove { h.DevicesChanged -= value; } }
        public event Action<string> Problem { add { h.Problem += value; } remove { h.Problem -= value; } }
        public event Action<string> FileReceived { add { h.FileReceived += value; } remove { h.FileReceived -= value; } }
        public bool Installed { get { return false; } }
        public bool Privacy { get { return h.AutoPrivacy; } set { h.AutoPrivacy = value; } }
        public int PrivacyLook { get { return h.PrivacyLook; } set { h.PrivacyLook = value; } }
        public void Start() { h.Start(); }
        public string StartPairing() { return h.StartPairing(); }
        public void StopPairing() { h.StopPairing(); }
        public void Kick(string why) { h.Kick(why); }
        public List<Device> Devices() { lock (Store.Lock) return new List<Device>(store.Devices); }
        public void Remove(string id) { lock (Store.Lock) store.Devices.RemoveAll(d => d.Id == id); store.Save(); }
    }

    /// The agent's side of the tray app's pipe. Lines of text; answers start with "R", news with "E".
    public sealed class UiPipe
    {
        readonly Host host; readonly Store store;
        readonly List<StreamWriter> clients = new List<StreamWriter>();
        string phone, how;

        public UiPipe(Host h, Store s)
        {
            host = h; store = s;
            h.Connected += (n, w) => { phone = n; how = w; Tell("E connected\t" + n + "\t" + w); };
            h.Disconnected += w => { phone = null; Tell("E disconnected\t" + w); };
            h.DevicesChanged += () => Tell("E devices");
            h.Problem += m => Tell("E problem\t" + m);
            h.FileReceived += f => Tell("E file\t" + f);
        }

        void Tell(string line)
        {
            lock (clients) foreach (var c in clients.ToArray()) { try { c.WriteLine(line); c.Flush(); } catch (Exception) { clients.Remove(c); } }
        }

        public void Start() { new Thread(Loop) { IsBackground = true, Name = "ui pipe" }.Start(); }

        void Loop()
        {
            uint mine; Native.ProcessIdToSessionId((uint)Process.GetCurrentProcess().Id, out mine);
            while (true)
            {
                NamedPipeServerStream p = null;
                try
                {
                    var ps = new PipeSecurity();
                    ps.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
                    ps.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
                    // overlapped: news can be written while a read waits (with plain pipes Windows makes them wait for each other)
                    p = new NamedPipeServerStream("PocketDesk.Ui", PipeDirection.InOut, 8, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 4096, ps);
                    p.WaitForConnection();
                    uint theirs;
                    // only the person at this screen (this session) may pair phones
                    if (!Native.GetNamedPipeClientSessionId(p.SafePipeHandle.DangerousGetHandle(), out theirs) || theirs != mine) { p.Dispose(); continue; }
                    var conn = p;
                    new Thread(() => Serve(conn)) { IsBackground = true }.Start();
                }
                catch (Exception) { if (p != null) p.Dispose(); Thread.Sleep(500); }
            }
        }

        void Serve(NamedPipeServerStream p)
        {
            var r = new StreamReader(p, new UTF8Encoding(false)); var w = new StreamWriter(p, new UTF8Encoding(false));
            lock (clients) clients.Add(w);
            try
            {
                if (phone != null) { lock (clients) { w.WriteLine("E connected\t" + phone + "\t" + how); w.Flush(); } }
                string line;
                while ((line = r.ReadLine()) != null)
                {
                    string[] f = line.Split('\t');
                    string ans = "";
                    switch (f[0])
                    {
                        case "pair": ans = host.StartPairing(); break;
                        case "stoppair": host.StopPairing(); break;
                        case "privacy": if (f.Length > 1) host.AutoPrivacy = f[1] == "1"; ans = host.AutoPrivacy ? "1" : "0"; break;
                        case "look": int lk; if (f.Length > 1 && int.TryParse(f[1], out lk)) host.PrivacyLook = lk; ans = host.PrivacyLook.ToString(); break;
                        case "kick": host.Kick(f.Length > 1 ? f[1] : "Disconnected on the PC"); break;
                        case "devices":
                            var list = new List<object>();
                            lock (Store.Lock) foreach (var d in store.Devices) list.Add(new { d.Id, d.Name, d.Added, d.LastSeen });
                            ans = new JavaScriptSerializer().Serialize(list); break;
                        case "remove":
                            lock (Store.Lock) store.Devices.RemoveAll(d => d.Id == f[1]);
                            store.Save(); break;
                        case "import":
                            // phones paired with the portable version or 1.0, moved over by the tray app
                            if (f.Length >= 6)
                            {
                                lock (Store.Lock)
                                {
                                    if (!store.Devices.Exists(d => d.Id == f[1]))
                                    {
                                        var d = new Device { Id = f[1], Name = f[2], Added = long.Parse(f[4]), LastSeen = long.Parse(f[5]) };
                                        d.SetKey(Convert.FromBase64String(f[3]));
                                        store.Devices.Add(d);
                                    }
                                }
                                store.Save();
                            }
                            break;
                    }
                    lock (clients) { w.WriteLine("R " + ans); w.Flush(); }
                }
            }
            catch (Exception) { }
            lock (clients) clients.Remove(w);
            try { p.Dispose(); } catch (Exception) { }
        }
    }

    /// The tray app's side: the same as LocalHost, but the work happens in the agent.
    public sealed class RemoteHost : IHost
    {
        public event Action<string, string> Connected;
        public event Action<string> Disconnected;
        public event Action DevicesChanged;
        public event Action<string> Problem;
        public event Action<string> FileReceived;
        public bool Installed { get { return true; } }
        volatile bool privacy;
        public bool Privacy
        {
            get { return privacy; }
            set { privacy = value; new Thread(() => Ask("privacy\t" + (value ? "1" : "0"))) { IsBackground = true }.Start(); }
        }
        volatile int look = 2;
        public int PrivacyLook
        {
            get { return look; }
            set { look = value; new Thread(() => Ask("look\t" + value)) { IsBackground = true }.Start(); }
        }
        NamedPipeClientStream pipe; StreamWriter w;
        readonly object gate = new object();
        readonly Queue<string> answers = new Queue<string>();
        readonly AutoResetEvent got = new AutoResetEvent(false);

        public void Start() { new Thread(Loop) { IsBackground = true, Name = "agent pipe" }.Start(); }

        void Loop()
        {
            bool told = false;
            while (true)
            {
                try
                {
                    var p = new NamedPipeClientStream(".", "PocketDesk.Ui", PipeDirection.InOut, PipeOptions.Asynchronous);
                    p.Connect(3000);
                    var r = new StreamReader(p, new UTF8Encoding(false));
                    lock (gate) { pipe = p; w = new StreamWriter(p, new UTF8Encoding(false)); }
                    told = false;
                    new Thread(() => { Migrate(); Refresh(); }) { IsBackground = true }.Start();
                    string line;
                    while ((line = r.ReadLine()) != null)
                    {
                        if (line.StartsWith("R ")) { lock (answers) answers.Enqueue(line.Substring(2)); got.Set(); continue; }
                        string[] f = line.Split('\t');
                        if (f[0] == "E connected" && Connected != null) Connected(f[1], f.Length > 2 ? f[2] : "");
                        else if (f[0] == "E disconnected" && Disconnected != null) Disconnected(f.Length > 1 ? f[1] : "");
                        else if (f[0] == "E devices") new Thread(Refresh) { IsBackground = true }.Start();   // not here: this thread reads the answer
                        else if (f[0] == "E problem" && Problem != null) Problem(f.Length > 1 ? f[1] : "");
                        else if (f[0] == "E file" && FileReceived != null && f.Length > 1) FileReceived(f[1]);
                    }
                }
                catch (Exception) { }
                lock (gate) { pipe = null; w = null; }
                if (Disconnected != null) Disconnected("");
                if (!told && Problem != null) { told = true; }
                Thread.Sleep(1500);
            }
        }

        string Ask(string line)
        {
            lock (gate)
            {
                if (w == null) return null;
                lock (answers) answers.Clear();
                try { w.WriteLine(line); w.Flush(); } catch (Exception) { return null; }
                for (int i = 0; i < 50; i++)
                {
                    got.WaitOne(100);
                    lock (answers) if (answers.Count > 0) return answers.Dequeue();
                }
                return null;
            }
        }

        public bool Ready { get { lock (gate) return w != null; } }
        public string StartPairing() { return Ask("pair"); }
        public void StopPairing() { new Thread(() => Ask("stoppair")) { IsBackground = true }.Start(); }
        public void Kick(string why) { new Thread(() => Ask("kick\t" + why)) { IsBackground = true }.Start(); }
        public void Remove(string id)
        {
            lock (cacheLock) cache.RemoveAll(d => d.Id == id);
            new Thread(() => { Ask("remove\t" + id); Refresh(); }) { IsBackground = true }.Start();
        }

        // the window draws from this copy, so it never waits for the agent
        List<Device> cache = new List<Device>();
        readonly object cacheLock = new object();
        public List<Device> Devices() { lock (cacheLock) return new List<Device>(cache); }

        void Refresh()
        {
            string pv = Ask("privacy");
            if (pv != null) privacy = pv == "1";
            string lv = Ask("look");
            if (lv == "1" || lv == "2") look = int.Parse(lv);
            string a = Ask("devices");
            if (a == null) return;
            try { var list = new JavaScriptSerializer().Deserialize<List<Device>>(a); lock (cacheLock) cache = list ?? new List<Device>(); } catch (Exception) { }
            if (DevicesChanged != null) DevicesChanged();
        }

        public static string ImportFile { get { return Path.Combine(Store.UserDir, "phones-to-move.json"); } }

        /// Phones paired before the PC had the service (1.0, or the portable version) keep working.
        void Migrate()
        {
            try
            {
                string f = ImportFile;
                if (!File.Exists(f)) return;
                var old = new JavaScriptSerializer().Deserialize<Store>(File.ReadAllText(f));
                if (old == null || old.Devices == null || old.Devices.Count == 0) return;
                foreach (var d in old.Devices)
                {
                    byte[] k = d.KeyBytes();
                    if (k == null) continue;
                    if (Ask("import\t" + d.Id + "\t" + d.Name.Replace("\t", " ") + "\t" + Convert.ToBase64String(k) + "\t" + d.Added + "\t" + d.LastSeen) == null) return;
                }
                File.Delete(f);
            }
            catch (Exception) { }
        }
    }
}
