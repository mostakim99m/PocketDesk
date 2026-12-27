using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace PocketDesk
{
    /// What the PC plays (WASAPI loopback of the default speakers), as 24 kHz stereo IMA ADPCM packets of about 40 ms.
    public sealed class Sound
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        }

        [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioClient
        {
            [PreserveSig] int Initialize(int share, int flags, long buffer, long period, IntPtr format, IntPtr session);
            [PreserveSig] int GetBufferSize(out uint frames);
            [PreserveSig] int GetStreamLatency(out long latency);
            [PreserveSig] int GetCurrentPadding(out uint padding);
            [PreserveSig] int IsFormatSupported(int share, IntPtr format, out IntPtr closest);
            [PreserveSig] int GetMixFormat(out IntPtr format);
            [PreserveSig] int GetDevicePeriod(out long def, out long min);
            [PreserveSig] int Start();
            [PreserveSig] int Stop();
            [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr h);
            [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        }

        [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioCaptureClient
        {
            [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out long pos, out long qpc);
            [PreserveSig] int ReleaseBuffer(uint frames);
            [PreserveSig] int GetNextPacketSize(out uint frames);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr n);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr n);
            [PreserveSig] int GetChannelCount(out uint n);
            [PreserveSig] int SetMasterVolumeLevel(float db, IntPtr ctx);
            [PreserveSig] int SetMasterVolumeLevelScalar(float v, IntPtr ctx);
            [PreserveSig] int GetMasterVolumeLevel(out float db);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float v);
        }

        /// The default speakers' volume (0 to 1); sets it when set >= 0. Returns the volume before, or -1.
        static float Volume(float set)
        {
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                IMMDevice dev;
                if (en.GetDefaultAudioEndpoint(0, 1, out dev) != 0 || dev == null) return -1;
                Guid iid = typeof(IAudioEndpointVolume).GUID; object o;
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out o) != 0) return -1;
                var v = (IAudioEndpointVolume)o;
                float was;
                if (v.GetMasterVolumeLevelScalar(out was) != 0) return -1;
                if (set >= 0) v.SetMasterVolumeLevelScalar(set, IntPtr.Zero);
                return was;
            }
            catch (Exception) { return -1; }
        }

        // While the phone listens the PC's speakers are turned down to 0 (loopback takes the sound before the
        // volume, so the phone still hears it), and put back when it stops. The volume to put back is also saved
        // (Persist), so it comes back after a crash too (RestoreSaved at start).
        static readonly object gate = new object();
        static int listeners; static float back = -1;
        public static Action<float> Persist;
        static void Quiet()
        {
            lock (gate)
            {
                if (listeners++ > 0) return;
                back = Volume(0);
                if (back >= 0 && Persist != null) Persist(back);
            }
        }
        static void Loud()
        {
            lock (gate)
            {
                if (--listeners > 0) return;
                if (back >= 0) Volume(back);
                back = -1;
                if (Persist != null) Persist(-1);
            }
        }
        public static void RestoreSaved(float saved)
        {
            if (saved < 0) return;
            var t = new Thread(() => { lock (gate) { if (listeners == 0) { Volume(saved); if (Persist != null) Persist(-1); } } }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.MTA); t.Start();
        }

        const int OutRate = 24000;
        readonly Action<byte[]> send;
        volatile bool on;
        Thread t;

        public Sound(Action<byte[]> sendPacket) { send = sendPacket; }

        public void Start()
        {
            if (on) return;
            on = true;
            t = new Thread(Run) { IsBackground = true, Name = "sound" };
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
        }

        public void Stop() { on = false; }

        /// Returns why the sound could not start (no speakers, …), or null; runs until Stop.
        void Run()
        {
            IAudioClient client = null; bool quiet = false;
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                IMMDevice dev;
                if (en.GetDefaultAudioEndpoint(0, 1, out dev) != 0 || dev == null) { Note("This PC has no speakers to listen to"); return; }   // eRender, eMultimedia
                Guid iac = typeof(IAudioClient).GUID; object o;
                Marshal.ThrowExceptionForHR(dev.Activate(ref iac, 23, IntPtr.Zero, out o));
                client = (IAudioClient)o;
                IntPtr fmt;
                Marshal.ThrowExceptionForHR(client.GetMixFormat(out fmt));
                int tag = Marshal.ReadInt16(fmt, 0), ch = Marshal.ReadInt16(fmt, 2), rate = Marshal.ReadInt32(fmt, 4), bits = Marshal.ReadInt16(fmt, 14);
                bool isFloat = tag == 3 || (tag == unchecked((short)0xFFFE) && Marshal.ReadInt32(fmt, 24) == 3);
                Marshal.ThrowExceptionForHR(client.Initialize(0, 0x00020000, 2000000, 0, fmt, IntPtr.Zero));   // shared, loopback, 200 ms
                Marshal.FreeCoTaskMem(fmt);
                Guid icc = typeof(IAudioCaptureClient).GUID;
                Marshal.ThrowExceptionForHR(client.GetService(ref icc, out o));
                var cap = (IAudioCaptureClient)o;
                Marshal.ThrowExceptionForHR(client.Start());
                Quiet(); quiet = true;

                var enc = new Adpcm(2);
                double step = (double)rate / OutRate, pos = 0;
                var outBuf = new short[OutRate / 25 * 2];   // 40 ms, stereo
                int outN = 0;
                while (on)
                {
                    Thread.Sleep(10);
                    uint next;
                    while (on && cap.GetNextPacketSize(out next) == 0 && next > 0)
                    {
                        IntPtr data; uint frames, flags; long p1, p2;
                        if (cap.GetBuffer(out data, out frames, out flags, out p1, out p2) != 0) break;
                        bool silent = (flags & 2) != 0;
                        // down to 24 kHz stereo (nearest sample: the ADPCM is the bigger loss anyway)
                        for (; pos < frames; pos += step)
                        {
                            int f = (int)pos;
                            short l = 0, r = 0;
                            if (!silent)
                            {
                                if (isFloat && bits == 32)
                                {
                                    l = F(Read32f(data, (f * ch) * 4));
                                    r = ch > 1 ? F(Read32f(data, (f * ch + 1) * 4)) : l;
                                }
                                else if (bits == 16)
                                {
                                    l = Marshal.ReadInt16(data, f * ch * 2);
                                    r = ch > 1 ? Marshal.ReadInt16(data, (f * ch + 1) * 2) : l;
                                }
                            }
                            outBuf[outN++] = l; outBuf[outN++] = r;
                            if (outN == outBuf.Length) { send(enc.Packet(outBuf, outN / 2, OutRate)); outN = 0; }
                        }
                        pos -= frames;
                        cap.ReleaseBuffer(frames);
                    }
                }
            }
            catch (Exception e) { Note("The PC's sound could not be read (" + e.Message.Split('\n')[0].Trim() + ")"); }
            finally
            {
                try { if (client != null) client.Stop(); } catch (Exception) { }
                if (quiet) Loud();
            }
        }

        public Action<string> OnNote;
        void Note(string s) { var n = OnNote; if (n != null) n(s); }

        static float Read32f(IntPtr p, int off) { return BitConverter.ToSingle(BitConverter.GetBytes(Marshal.ReadInt32(p, off)), 0); }
        static short F(float v) { v = Math.Max(-1f, Math.Min(1f, v)); return (short)(v * 32767); }
    }

    /// IMA ADPCM, 4 bits a sample. The phone's Audio.java decodes it.
    public sealed class Adpcm
    {
        static readonly int[] Step = { 7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118,
            130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552,
            1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899,
            15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767 };
        static readonly int[] Index = { -1, -1, -1, -1, 2, 4, 6, 8 };
        readonly int ch; readonly int[] pred, idx;

        public Adpcm(int channels) { ch = channels; pred = new int[ch]; idx = new int[ch]; }

        /// Kind.Audio, u16 rate, u8 channels, u16 frames, per channel (i16 predictor, u8 index), then the codes.
        public byte[] Packet(short[] pcm, int frames, int rate)
        {
            int n = frames * ch, head = 1 + 5 + 3 * ch;
            var b = new byte[head + (n + 1) / 2];
            b[0] = Kind.Audio;
            b[1] = (byte)rate; b[2] = (byte)(rate >> 8); b[3] = (byte)ch; b[4] = (byte)frames; b[5] = (byte)(frames >> 8);
            int o = 6;
            for (int c = 0; c < ch; c++) { b[o] = (byte)pred[c]; b[o + 1] = (byte)(pred[c] >> 8); b[o + 2] = (byte)idx[c]; o += 3; }
            for (int i = 0; i < n; i++)
            {
                int c = i % ch, step = Step[idx[c]], diff = pcm[i] - pred[c], code = 0;
                if (diff < 0) { code = 8; diff = -diff; }
                int d = step >> 3;
                if (diff >= step) { code |= 4; diff -= step; d += step; }
                step >>= 1; if (diff >= step) { code |= 2; diff -= step; d += step; }
                step >>= 1; if (diff >= step) { code |= 1; d += step; }
                pred[c] += (code & 8) != 0 ? -d : d;
                pred[c] = Math.Max(-32768, Math.Min(32767, pred[c]));
                idx[c] = Math.Max(0, Math.Min(88, idx[c] + Index[code & 7]));
                if ((i & 1) == 0) b[o + (i >> 1)] = (byte)code; else b[o + (i >> 1)] |= (byte)(code << 4);
            }
            return b;
        }
    }
}
