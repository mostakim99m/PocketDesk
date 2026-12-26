using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace PocketDesk
{
    public static class Crypto
    {
        static readonly RandomNumberGenerator rng = RandomNumberGenerator.Create();

        public static byte[] Random(int n) { var b = new byte[n]; lock (rng) rng.GetBytes(b); return b; }

        public static byte[] Hmac(byte[] key, params byte[][] parts)
        {
            using (var h = new HMACSHA256(key))
            {
                foreach (var p in parts) h.TransformBlock(p, 0, p.Length, null, 0);
                h.TransformFinalBlock(new byte[0], 0, 0);
                return h.Hash;
            }
        }

        public static byte[] Utf8(string s) { return Encoding.UTF8.GetBytes(s ?? ""); }

        public static string B64u(byte[] b) { return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }

        public static string Hex(byte[] b) { var sb = new StringBuilder(); foreach (byte x in b) sb.Append(x.ToString("x2")); return sb.ToString(); }

        public static bool Same(byte[] a, int ao, byte[] b, int bo, int n)
        {
            int d = 0;
            for (int i = 0; i < n; i++) d |= a[ao + i] ^ b[bo + i];
            return d == 0;
        }
    }

    /// Messages over one TCP connection, each encrypted (AES-256-CBC) and signed (HMAC-SHA256, with a running
    /// number so nothing can be replayed or reordered). On the wire: length (4 bytes), IV (16), data, tag (16).
    public sealed class Channel : IDisposable
    {
        readonly Stream s;
        readonly byte[] macKey;
        readonly Aes aes;
        readonly object sendLock = new object();
        ulong sendNo, recvNo;
        public const int MaxMessage = 32 * 1024 * 1024;

        public Channel(Stream stream, byte[] sessionKey)
        {
            s = stream;
            macKey = Crypto.Hmac(sessionKey, Crypto.Utf8("mac"));
            aes = Aes.Create();
            aes.Key = Crypto.Hmac(sessionKey, Crypto.Utf8("enc"));
            aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.PKCS7;
        }

        static byte[] No(ulong n) { var b = new byte[8]; for (int i = 0; i < 8; i++) b[i] = (byte)(n >> (8 * i)); return b; }

        public void Send(byte[] data, int off, int len)
        {
            lock (sendLock)
            {
                byte[] iv = Crypto.Random(16), ct;
                using (var e = aes.CreateEncryptor(aes.Key, iv)) ct = e.TransformFinalBlock(data, off, len);
                byte[] tag;
                using (var h = new HMACSHA256(macKey))
                {
                    byte[] no = No(sendNo++);
                    h.TransformBlock(no, 0, 8, null, 0); h.TransformBlock(iv, 0, 16, null, 0);
                    h.TransformFinalBlock(ct, 0, ct.Length);
                    tag = h.Hash;
                }
                int total = 16 + ct.Length + 16;
                var head = BitConverter.GetBytes(total);
                var buf = new byte[4 + total];
                Buffer.BlockCopy(head, 0, buf, 0, 4); Buffer.BlockCopy(iv, 0, buf, 4, 16);
                Buffer.BlockCopy(ct, 0, buf, 20, ct.Length); Buffer.BlockCopy(tag, 0, buf, 20 + ct.Length, 16);
                s.Write(buf, 0, buf.Length);
                s.Flush();
            }
        }

        public void Send(byte[] data) { Send(data, 0, data.Length); }

        static void ReadAll(Stream s, byte[] b, int n)
        {
            int got = 0;
            while (got < n) { int r = s.Read(b, got, n - got); if (r <= 0) throw new EndOfStreamException(); got += r; }
        }

        /// Blocks until a whole message has come; throws when the connection ends or a message was tampered with.
        public byte[] Receive()
        {
            var head = new byte[4];
            ReadAll(s, head, 4);
            int total = BitConverter.ToInt32(head, 0);
            if (total < 48 || total > MaxMessage || (total - 32) % 16 != 0) throw new IOException("bad message size");
            var buf = new byte[total];
            ReadAll(s, buf, total);
            int ctLen = total - 32;
            byte[] tag;
            using (var h = new HMACSHA256(macKey))
            {
                byte[] no = No(recvNo++);
                h.TransformBlock(no, 0, 8, null, 0);
                h.TransformFinalBlock(buf, 0, 16 + ctLen);
                tag = h.Hash;
            }
            if (!Crypto.Same(tag, 0, buf, 16 + ctLen, 16)) throw new IOException("message failed its check");
            var iv = new byte[16];
            Buffer.BlockCopy(buf, 0, iv, 0, 16);
            using (var d = aes.CreateDecryptor(aes.Key, iv)) return d.TransformFinalBlock(buf, 16, ctLen);
        }

        public void Dispose() { aes.Dispose(); }
    }
}
