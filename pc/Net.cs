using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace PocketDesk
{
    /// Message types (first byte). PC to phone: 1-9 and 21; phone to PC: 10-20, 22 and 23.
    public static class Kind
    {
        public const byte Info = 1, Frame = 2, CursorPos = 3, CursorShape = 4, Pong = 5, Bye = 6, ClipToPhone = 7, Note = 8, Audio = 9, Paired = 21, PrivacyState = 29, Addrs = 30;
        public const byte Ack = 10, MoveAbs = 11, Button = 12, Wheel = 13, Key = 14, Text = 15, Settings = 16, Ping = 17, Action = 18, MoveRel = 19, Hello = 20, Refresh = 22, ClipFromPhone = 23, Sound = 24, FileBegin = 25, FileData = 26, FileEnd = 27;
    }

    /// Little-endian message writer.
    public sealed class Msg
    {
        readonly MemoryStream m = new MemoryStream();
        public Msg(byte kind) { m.WriteByte(kind); }
        public Msg U8(int v) { m.WriteByte((byte)v); return this; }
        public Msg U16(int v) { m.WriteByte((byte)v); m.WriteByte((byte)(v >> 8)); return this; }
        public Msg U32(long v) { for (int i = 0; i < 4; i++) m.WriteByte((byte)(v >> (8 * i))); return this; }
        public Msg U64(long v) { for (int i = 0; i < 8; i++) m.WriteByte((byte)(v >> (8 * i))); return this; }
        public Msg Bytes(byte[] b) { m.Write(b, 0, b.Length); return this; }
        public Msg Str(string s) { return Bytes(Encoding.UTF8.GetBytes(s ?? "")); }
        public byte[] Done() { return m.ToArray(); }
    }

    public static class Addr
    {
        public static bool Tailscale(IPAddress a)
        {
            byte[] b = a.GetAddressBytes();
            return b.Length == 4 && b[0] == 100 && (b[1] & 0xC0) == 64;   // 100.64.0.0/10
        }

        /// This PC's IPv4 addresses a phone can reach: Tailscale first, then the local network.
        public static List<string> Mine()
        {
            var ts = new List<string>(); var lan = new List<string>();
            try
            {
                foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var u in n.GetIPProperties().UnicastAddresses)
                    {
                        var a = u.Address;
                        if (a.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(a) || a.ToString().StartsWith("169.254.")) continue;
                        if (Tailscale(a)) ts.Add(a.ToString()); else lan.Add(a.ToString());
                    }
                }
            }
            catch (Exception) { }
            ts.AddRange(lan);
            return ts;
        }
    }

    /// Listens for phones, checks who they are, and runs one session at a time.
    public sealed class Host
    {
        readonly Store store;
        TcpListener listener;
        UdpClient finder;
        Session current;
        byte[] pairToken; DateTime pairUntil;
        readonly object gate = new object();

        public event Action<string, string> Connected;   // phone name, how (Wi-Fi / Tailscale)
        public event Action<string> Disconnected;        // why
        public event Action DevicesChanged;
        public event Action<string> Problem;
        /// The PC's clipboard (text), shared with the phone while it is connected.
        public Clip Clip;
        /// Sends Ctrl+Alt+Del; returns null, or why it could not. Only the installed version (the service) can.
        public Func<string> CtrlAltDel;
        /// A file from the phone was saved here.
        public event Action<string> FileReceived;
        public bool AutoPrivacy { get { return store.Privacy; } set { store.Privacy = value; store.Save(); } }
        public int PrivacyLook { get { return store.PrivacyLook == 1 ? 1 : 2; } set { store.PrivacyLook = value; store.Save(); } }
        public void Received(string path) { var f = FileReceived; if (f != null) f(path); }

        public Host(Store s)
        {
            store = s;
            Sound.Persist = v => { store.VolumeBack = v; store.Save(); };
            Sound.RestoreSaved(store.VolumeBack);
        }

        void ClipChanged(string t) { var c = current; if (c != null && c.Alive) c.Send(new Msg(Kind.ClipToPhone).Str(t).Done()); }

        public bool Busy { get { var c = current; return c != null && c.Alive; } }
        public string PcName { get { return Environment.MachineName; } }

        public void Start()
        {
            if (Clip != null) { Clip.Changed += ClipChanged; Clip.Start(); }
            try
            {
                listener = new TcpListener(IPAddress.Any, store.Port);
                listener.Start();
                new Thread(AcceptLoop) { IsBackground = true, Name = "accept" }.Start();
            }
            catch (Exception e) { if (Problem != null) Problem("Port " + store.Port + " is in use: " + e.Message); }
            try
            {
                finder = new UdpClient();
                finder.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                finder.Client.Bind(new IPEndPoint(IPAddress.Any, store.Port + 1));
                new Thread(FindLoop) { IsBackground = true, Name = "find" }.Start();
            }
            catch (Exception) { }
        }

        /// A new one-time code for the QR: good for 5 minutes or one phone.
        public string StartPairing()
        {
            lock (gate) { pairToken = Crypto.Random(16); pairUntil = DateTime.UtcNow.AddMinutes(5); }
            var ips = Addr.Mine().Take(3);
            return "PKD1;" + store.PcId + ";" + Crypto.B64u(pairToken) + ";" + store.Port + ";" + string.Join(",", ips);
        }
        public void StopPairing() { lock (gate) pairToken = null; }

        public void Kick(string why) { var c = current; if (c != null) c.Close(why); }

        void AcceptLoop()
        {
            while (true)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClient(); } catch (Exception) { return; }
                new Thread(() => Handshake(c)) { IsBackground = true, Name = "session" }.Start();
            }
        }

        void FindLoop()
        {
            while (true)
            {
                try
                {
                    var from = new IPEndPoint(IPAddress.Any, 0);
                    byte[] q = finder.Receive(ref from);
                    string s = Encoding.ASCII.GetString(q);
                    if (s != "PKDQ;" + store.PcId) continue;
                    byte[] a = Encoding.ASCII.GetBytes("PKDA;" + store.PcId + ";" + store.Port + ";" + string.Join(",", Addr.Mine()));
                    finder.Send(a, a.Length, from);
                }
                catch (ObjectDisposedException) { return; }
                catch (Exception) { Thread.Sleep(200); }
            }
        }

        static void ReadAll(Stream s, byte[] b)
        {
            int got = 0;
            while (got < b.Length) { int r = s.Read(b, got, b.Length - got); if (r <= 0) throw new EndOfStreamException(); got += r; }
        }

        void Handshake(TcpClient c)
        {
            Session s = null;
            try
            {
                c.NoDelay = true;
                c.ReceiveTimeout = 10000;
                var st = c.GetStream();
                var hi = new byte[37];
                ReadAll(st, hi);
                if (Encoding.ASCII.GetString(hi, 0, 4) != "PKD1") { c.Close(); return; }
                var devId = new byte[16]; var nc = new byte[16];
                Buffer.BlockCopy(hi, 4, devId, 0, 16); Buffer.BlockCopy(hi, 20, nc, 0, 16);
                bool pairing = hi[36] == 1;
                string id = Crypto.Hex(devId);
                byte[] key = null; Device dev = null;
                if (pairing) { lock (gate) if (pairToken != null && DateTime.UtcNow < pairUntil) key = pairToken; }
                else { dev = store.Find(id); if (dev != null) key = dev.KeyBytes(); }
                var ns = Crypto.Random(16);
                var reply = new byte[21];
                Encoding.ASCII.GetBytes("PKD1").CopyTo(reply, 0); ns.CopyTo(reply, 4);
                reply[20] = (byte)(key != null ? 0 : pairing ? 2 : 1);   // 1: not paired, 2: pairing code no longer good
                st.Write(reply, 0, reply.Length);
                if (key == null) { Thread.Sleep(300); c.Close(); return; }

                var ch = new Channel(st, Crypto.Hmac(key, Crypto.Utf8("PocketDesk 1"), nc, ns));
                byte[] hello = ch.Receive();   // fails if the phone does not have the key
                if (hello.Length < 1 || hello[0] != Kind.Hello) { c.Close(); return; }
                string name = Encoding.UTF8.GetString(hello, 1, hello.Length - 1).Trim();
                if (name.Length == 0) name = "Phone";
                if (name.Length > 60) name = name.Substring(0, 60);

                if (pairing)
                {
                    lock (gate) { if (pairToken != key) { c.Close(); return; } pairToken = null; }   // one phone per code
                    var dk = Crypto.Random(32);
                    lock (Store.Lock)
                    {
                        store.Devices.RemoveAll(d => d.Id == id);
                        dev = new Device { Id = id, Name = name, Added = DateTime.UtcNow.Ticks };
                        dev.SetKey(dk);
                        store.Devices.Add(dev);
                    }
                    ch.Send(new Msg(Kind.Paired).Bytes(dk).Str(PcName).Done());
                }
                lock (Store.Lock) { dev.Name = name; dev.LastSeen = DateTime.UtcNow.Ticks; }
                store.Save();
                if (pairing && DevicesChanged != null) DevicesChanged();

                var ip = ((IPEndPoint)c.Client.RemoteEndPoint).Address;
                if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
                string how = Addr.Tailscale(ip) ? "Tailscale" : "Wi-Fi";
                s = new Session(c, ch, name, this);
                Session old;
                lock (gate) { old = current; current = s; }
                if (old != null) old.Close("Another phone connected");
                if (Connected != null) Connected(name, how);
                c.ReceiveTimeout = 0;
                s.Run();
            }
            catch (Exception) { try { c.Close(); } catch (Exception) { } }
            finally
            {
                if (s != null)
                {
                    bool was;
                    lock (gate) { was = current == s; if (was) current = null; }
                    if (was && Disconnected != null) Disconnected(s.Why ?? "Disconnected");
                }
            }
        }
    }

    /// One connected phone: sends the screen, carries out its mouse and keyboard.
    public sealed class Session
    {
        readonly TcpClient tcp;
        readonly Channel ch;
        readonly Host host;
        public readonly string Name;
        public string Why;
        volatile bool alive = true;
        public bool Alive { get { return alive; } }

        // what the phone asked for
        volatile int quality = 0, maxW = 1920, monitor = 0;
        volatile bool rebuild = true, refresh;
        // in-flight frames, for pacing to the connection's speed
        readonly object flight = new object();
        readonly Dictionary<long, long> sent = new Dictionary<long, long>();
        double lag = 60;
        // the monitor shown (virtual-screen pixels) and the picture's size
        volatile int frameW = 1, frameH = 1, monX, monY, monW = 1, monH = 1;
        long lastHeard = Environment.TickCount, lastInput;

        public Session(TcpClient c, Channel channel, string name, Host h) { tcp = c; ch = channel; Name = name; host = h; }

        /// Privacy screen on or off.
        void SetPrivacy(bool on)
        {
            if (on)
            {
                privacy.Show(Name, host.PrivacyLook);
                if (!privacy.Block(true)) Send(new Msg(Kind.Note).Str("Privacy screen is on. The PC's own keyboard and mouse still work: blocking them needs the installed version.").Done());
            }
            else { privacy.Block(false); privacy.Hide(); }
            Send(new Msg(Kind.PrivacyState).U8(on ? 1 : 0).Done());
        }

        public void Close(string why)
        {
            if (!alive) return;
            Why = why; alive = false;
            try { ch.Send(new Msg(Kind.Bye).Str(why).Done()); } catch (Exception) { }
            try { tcp.Close(); } catch (Exception) { }
        }

        public void Send(byte[] m) { try { ch.Send(m); } catch (Exception) { } }

        public void Run()
        {
            // the screen thread starts again when Windows will not move it to another desktop (it then has
            // something tied to the old one); a new thread can always move
            var t = new Thread(() => { while (alive && Stream()) { } }) { IsBackground = true, Name = "screen" };
            var p = new Thread(PointerLoop) { IsBackground = true, Name = "pointer" };
            t.Start(); p.Start();
            try
            {
                if (host.AutoPrivacy) SetPrivacy(true);
                // the PC's addresses now (Tailscale first): the phone keeps them, so it can reach this PC over
                // Tailscale later even if Tailscale was not on when the phone was added
                Send(new Msg(Kind.Addrs).Str(string.Join(";", Addr.Mine())).Done());
                while (alive)
                {
                    byte[] m = ch.Receive();
                    lastHeard = Environment.TickCount;
                    Handle(m);
                }
            }
            catch (Exception) { if (alive) Why = "The phone went away"; }
            alive = false;
            if (privacy.On) { privacy.Block(false); privacy.Hide(); }
            if (sound != null) sound.Stop();
            foreach (var f in files.Values) { try { f.Item1.Dispose(); File.Delete(f.Item2); } catch (Exception) { } }   // cut short: not kept
            try { tcp.Close(); } catch (Exception) { }
            t.Join(2000); p.Join(1000);
        }

        static int U16(byte[] m, int o) { return m[o] | m[o + 1] << 8; }
        static int I16(byte[] m, int o) { return (short)(m[o] | m[o + 1] << 8); }
        static long U32(byte[] m, int o) { return (long)(uint)(m[o] | m[o + 1] << 8 | m[o + 2] << 16 | m[o + 3] << 24); }

        System.Drawing.Rectangle Mon { get { return new System.Drawing.Rectangle(monX, monY, monW, monH); } }

        void Handle(byte[] m)
        {
            if (m.Length == 0) return;
            byte k = m[0];
            // input goes to the desktop in front: the lock screen and UAC too, when running as the service
            if (k >= Kind.MoveAbs && k <= Kind.Text || k == Kind.MoveRel) Desk.Follow();
            switch (k)
            {
                case Kind.Ack:
                    if (m.Length < 5) return;
                    long id = U32(m, 1);
                    lock (flight)
                    {
                        long at;
                        if (sent.TryGetValue(id, out at)) { lag = lag * 0.8 + (Environment.TickCount - at) * 0.2; sent.Remove(id); }
                        Monitor.PulseAll(flight);
                    }
                    break;
                case Kind.MoveAbs:
                    if (m.Length < 5) return;
                    Input.MoveTo(monX + (int)((long)U16(m, 1) * monW / Math.Max(1, frameW)), monY + (int)((long)U16(m, 3) * monH / Math.Max(1, frameH)));
                    Touched(); break;
                case Kind.MoveRel:
                    if (m.Length < 5) return;
                    Input.MoveBy(I16(m, 1), I16(m, 3), Mon); Touched(); break;
                case Kind.Button:
                    if (m.Length < 3) return;
                    Input.Button(m[1], m[2] != 0); Touched(); break;
                case Kind.Wheel:
                    if (m.Length < 5) return;
                    Input.Wheel(I16(m, 1), I16(m, 3)); Touched(); break;
                case Kind.Key:
                    if (m.Length < 4) return;
                    Input.Key(U16(m, 1), m[3] != 0); Touched(); break;
                case Kind.Text:
                    Input.Text(Encoding.UTF8.GetString(m, 1, m.Length - 1)); Touched(); break;
                case Kind.Settings:
                    if (m.Length < 4) return;
                    quality = m[1]; maxW = Math.Max(640, Math.Min(3840, U16(m, 2)));
                    if (m.Length >= 5 && m[4] != 255) monitor = m[4];
                    rebuild = true; break;
                case Kind.Ping:
                    var pong = new byte[m.Length]; Buffer.BlockCopy(m, 0, pong, 0, m.Length); pong[0] = Kind.Pong;
                    Send(pong);
                    break;
                case Kind.Refresh: refresh = true; break;
                case Kind.ClipFromPhone:
                    if (host.Clip != null) host.Clip.Set(Encoding.UTF8.GetString(m, 1, m.Length - 1));
                    break;
                case Kind.Sound:
                    if (m.Length < 2) return;
                    if (m[1] != 0)
                    {
                        if (sound == null) sound = new Sound(Send) { OnNote = n => Send(new Msg(Kind.Note).Str(n).Done()) };
                        sound.Start();
                    }
                    else if (sound != null) { sound.Stop(); sound = null; }
                    break;
                case Kind.FileBegin:
                    if (m.Length < 13) return;
                    FileBegin((int)U32(m, 1), Encoding.UTF8.GetString(m, 13, m.Length - 13));
                    break;
                case Kind.FileData:
                    if (m.Length < 5) return;
                    Tuple<FileStream, string> fd;
                    if (files.TryGetValue((int)U32(m, 1), out fd)) fd.Item1.Write(m, 5, m.Length - 5);
                    break;
                case Kind.FileEnd:
                    if (m.Length < 5) return;
                    Tuple<FileStream, string> fe;
                    int fid = (int)U32(m, 1);
                    if (!files.TryGetValue(fid, out fe)) return;
                    files.Remove(fid);
                    fe.Item1.Dispose();
                    Send(new Msg(Kind.Note).Str("Saved on the PC in Downloads: " + Path.GetFileName(fe.Item2)).Done());
                    host.Received(fe.Item2);
                    break;
                case Kind.Action:
                    if (m.Length >= 3 && m[1] == 2)   // privacy screen on / off
                    {
                        SetPrivacy(m[2] != 0);
                    }
                    else if (m.Length >= 2 && m[1] == 1)
                    {
                        string err = host.CtrlAltDel != null ? host.CtrlAltDel() : "Ctrl+Alt+Del needs the installed version of PocketDesk.";
                        if (err != null) Send(new Msg(Kind.Note).Str(err).Done());
                    }
                    break;
            }
        }

        void Touched() { lastInput = Environment.TickCount; }

        Sound sound;
        readonly Privacy privacy = new Privacy();
        readonly Dictionary<int, Tuple<FileStream, string>> files = new Dictionary<int, Tuple<FileStream, string>>();

        /// A file from the phone: into the signed-in person's Downloads, with a new name if that one is taken.
        void FileBegin(int id, string name)
        {
            try
            {
                string dir = Folders.Downloads();
                Directory.CreateDirectory(dir);
                name = Path.GetFileName(name ?? "");
                foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
                if (name.Trim('.', ' ').Length == 0) name = "From the phone";
                string path = Path.Combine(dir, name);
                for (int n = 2; File.Exists(path); n++) path = Path.Combine(dir, Path.GetFileNameWithoutExtension(name) + " (" + n + ")" + Path.GetExtension(name));
                files[id] = Tuple.Create(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 1 << 16), path);
            }
            catch (Exception e) { Send(new Msg(Kind.Note).Str("The PC could not save " + name + ": " + e.Message).Done()); }
        }

        // ---------- the pointer: on its own, about 60 times a second, so it moves smoothly ----------
        void PointerLoop()
        {
            long lastHandle = 0; int lastX = int.MinValue, lastY = int.MinValue; bool lastShown = false; int n = 0;
            while (alive)
            {
                Thread.Sleep(16);
                if (n++ % 15 == 0) Desk.Follow();   // the pointer of the lock screen and UAC lives on their desktop
                if (frameW <= 1) continue;
                int px, py; bool shown; IntPtr ph;
                if (!Pointer.Read(out px, out py, out shown, out ph)) continue;
                var r = Mon;
                if (!r.Contains(px, py)) shown = false;   // on another monitor
                int fx = (int)((long)(px - r.X) * frameW / r.Width), fy = (int)((long)(py - r.Y) * frameH / r.Height);
                try
                {
                    if (shown && ph != IntPtr.Zero && ph.ToInt64() != lastHandle)
                    {
                        lastHandle = ph.ToInt64();
                        try
                        {
                            int hx, hy; byte[] png = Pointer.Picture(ph, out hx, out hy);
                            ch.Send(new Msg(Kind.CursorShape).U16(hx).U16(hy).Bytes(png).Done());
                        }
                        catch (Exception) { }
                    }
                    if (fx != lastX || fy != lastY || shown != lastShown)
                    {
                        lastX = fx; lastY = fy; lastShown = shown;
                        ch.Send(new Msg(Kind.CursorPos).U16(Math.Max(0, fx) & 0xffff).U16(Math.Max(0, fy) & 0xffff).U8(shown ? 1 : 0).Done());
                    }
                }
                catch (Exception) { return; }
            }
        }

        // ---------- the screen ----------
        int q = 70; double level = 1;   // JPEG quality and scale, tuned to the connection when Auto

        long frameNo;

        /// Sends the screen until the session ends (false) or the thread has to be replaced (true).
        bool Stream()
        {
            bool again = false;
            var th = new Thread(() => again = StreamOn()) { IsBackground = true, Name = "screen" };
            th.Start(); th.Join();
            return again;
        }

        bool StreamOn()
        {
            Grabber g = null; Differ d = null;
            bool failNoted = false;
            int idle = 0, tuneAt = Environment.TickCount;
            string desk = "";
            try
            {
                while (alive)
                {
                    // the lock screen and UAC prompts are other desktops: follow them, and send a whole new picture
                    string now = Desk.Follow();
                    if (now != null && Desk.Stuck != 0) { Send(new Msg(Kind.Note).Str("Moving to the " + now + " screen (" + Desk.Stuck + ")").Done()); Thread.Sleep(500); return true; }
                    if (now != null && now != desk) { desk = now; if (d != null) d.Reset(); }

                    var mons = Monitors.All();
                    int mi = Math.Min(monitor, mons.Count - 1);
                    var mr = mons[mi];
                    if (g == null || rebuild || mr.X != monX || mr.Y != monY || mr.Width != monW || mr.Height != monH)
                    {
                        rebuild = false;
                        if (g != null) g.Dispose();
                        int mode = quality;
                        if (mode == 1) { q = 85; level = 1; } else if (mode == 2) { q = 65; level = 1; } else if (mode == 3) { q = 45; level = 0.75; }
                        double sc = Math.Min(1.0, (double)maxW / mr.Width) * level;
                        int fw = Math.Max(320, (int)(mr.Width * sc)) & ~1, fh = Math.Max(200, (int)(mr.Height * sc)) & ~1;
                        if (fw > mr.Width) fw = mr.Width; if (fh > mr.Height) fh = mr.Height;
                        g = new Grabber(mr.X, mr.Y, mr.Width, mr.Height, fw, fh);
                        d = new Differ(fw, fh, g.Stride);
                        monX = mr.X; monY = mr.Y; monW = mr.Width; monH = mr.Height;
                        frameW = fw; frameH = fh;
                        ch.Send(new Msg(Kind.Info).U16(mr.Width).U16(mr.Height).U16(fw).U16(fh).U8(mi).U8(mons.Count).Str(host.PcName).Done());
                    }
                    if (refresh) { refresh = false; d.Reset(); }

                    // at most two frames on the way: the picture follows the connection's speed, without a queue
                    lock (flight)
                    {
                        if (sent.Count >= 2) { Monitor.Wait(flight, 30); if (sent.Count >= 2) { DropLost(); continue; } }
                    }

                    if (!g.Grab())
                    {
                        if (!failNoted) { failNoted = true; Send(new Msg(Kind.Note).Str("The " + (now ?? "current") + " screen cannot be read (" + Marshal.GetLastWin32Error() + ")").Done()); }
                        Thread.Sleep(200); continue;
                    }
                    var rects = d.Changes(g.Bits);
                    if (rects.Count == 0)
                    {
                        idle++;
                        // quiet screen: look less often, but right away again after the phone's own input
                        Thread.Sleep(idle > 20 && Environment.TickCount - lastInput > 1500 ? 80 : 25);
                        if (Environment.TickCount - lastHeard > 20000) { Close("The phone stopped answering"); break; }
                        continue;
                    }
                    idle = 0;
                    var msg = new Msg(Kind.Frame).U32(++frameNo).U16(rects.Count);
                    foreach (var r in rects)
                    {
                        byte[] jpg = Jpeg.Encode(g.Bits, g.Stride, r, q);
                        msg.U16(r.X).U16(r.Y).U16(r.Width).U16(r.Height).U32(jpg.Length).Bytes(jpg);
                    }
                    lock (flight) sent[frameNo] = Environment.TickCount;
                    ch.Send(msg.Done());

                    if (quality == 0 && Environment.TickCount - tuneAt > 1000) { tuneAt = Environment.TickCount; Tune(); }
                    Thread.Sleep(15);
                    if (Environment.TickCount - lastHeard > 20000) { Close("The phone stopped answering"); break; }
                }
            }
            catch (Exception e) { Program.Log(e); if (alive) Close("Connection lost"); }
            finally { if (g != null) g.Dispose(); }
            return false;
        }

        void DropLost()
        {
            // frames not answered in 4 s are counted as lost, so a lost answer cannot stop the picture
            long now = Environment.TickCount;
            foreach (var k in sent.Where(p => now - p.Value > 4000).Select(p => p.Key).ToList()) sent.Remove(k);
            if (now - lastHeard > 20000) Close("The phone stopped answering");
        }

        void Tune()
        {
            double l; lock (flight) l = lag;
            if (l > 260) { if (q > 40) q -= 10; else if (level > 0.5) { level = level > 0.8 ? 0.75 : 0.5; rebuild = true; } }
            else if (l < 90) { if (q < 75) q += 5; else if (level < 1) { level = level < 0.6 ? 0.75 : 1; rebuild = true; } }
        }
    }
}
