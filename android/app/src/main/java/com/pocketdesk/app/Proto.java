package com.pocketdesk.app;

import java.io.ByteArrayOutputStream;
import java.io.DataInputStream;
import java.io.EOFException;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.Socket;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.SecureRandom;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.atomic.AtomicReference;
import javax.crypto.Cipher;
import javax.crypto.Mac;
import javax.crypto.spec.IvParameterSpec;
import javax.crypto.spec.SecretKeySpec;

/** The connection to the PC: the same format as the PC app (Net.cs and Crypto.cs). No Android classes here. */
final class Proto {
    // message types: PC to phone
    static final int INFO = 1, FRAME = 2, CURSOR_POS = 3, CURSOR_SHAPE = 4, PONG = 5, BYE = 6, CLIP_TO_PHONE = 7, NOTE = 8, AUDIO = 9, PAIRED = 21, PRIVACY_STATE = 29, ADDRS = 30;
    // phone to PC
    static final int ACK = 10, MOVE_ABS = 11, BUTTON = 12, WHEEL = 13, KEY = 14, TEXT = 15, SETTINGS = 16, PING = 17, ACTION = 18, MOVE_REL = 19, HELLO = 20, REFRESH = 22, CLIP_FROM_PHONE = 23, SOUND = 24, FILE_BEGIN = 25, FILE_DATA = 26, FILE_END = 27;

    static final SecureRandom rnd = new SecureRandom();
    static byte[] random(int n) { byte[] b = new byte[n]; rnd.nextBytes(b); return b; }

    static byte[] hmac(byte[] key, byte[]... parts) {
        try {
            Mac m = Mac.getInstance("HmacSHA256");
            m.init(new SecretKeySpec(key, "HmacSHA256"));
            for (byte[] p : parts) m.update(p);
            return m.doFinal();
        } catch (Exception e) { throw new RuntimeException(e); }
    }

    static byte[] utf8(String s) { return s.getBytes(StandardCharsets.UTF_8); }

    /** Little-endian message writer. */
    static final class W {
        final ByteArrayOutputStream b = new ByteArrayOutputStream();
        W(int kind) { b.write(kind); }
        W u8(int v) { b.write(v); return this; }
        W u16(int v) { b.write(v); b.write(v >> 8); return this; }
        W u32(long v) { for (int i = 0; i < 4; i++) b.write((int) (v >> (8 * i))); return this; }
        W u64(long v) { for (int i = 0; i < 8; i++) b.write((int) (v >> (8 * i))); return this; }
        W str(String s) { byte[] x = utf8(s); b.write(x, 0, x.length); return this; }
        byte[] done() { return b.toByteArray(); }
    }

    static int u16(byte[] m, int o) { return (m[o] & 255) | (m[o + 1] & 255) << 8; }
    static long u32(byte[] m, int o) { return (m[o] & 255L) | (m[o + 1] & 255L) << 8 | (m[o + 2] & 255L) << 16 | (m[o + 3] & 255L) << 24; }

    /** Encrypted, signed messages: length (4), IV (16), AES-256-CBC data, HMAC-SHA256 tag (16) over a running number, IV and data. */
    static final class Channel {
        final DataInputStream in;
        final OutputStream out;
        final SecretKeySpec enc;
        final byte[] macKey;
        long sendNo, recvNo;
        final Mac recvMac;

        Channel(InputStream i, OutputStream o, byte[] session) throws Exception {
            in = new DataInputStream(i); out = o;
            enc = new SecretKeySpec(hmac(session, utf8("enc")), "AES");
            macKey = hmac(session, utf8("mac"));
            recvMac = Mac.getInstance("HmacSHA256");
            recvMac.init(new SecretKeySpec(macKey, "HmacSHA256"));
        }

        static byte[] no(long n) { byte[] b = new byte[8]; for (int i = 0; i < 8; i++) b[i] = (byte) (n >> (8 * i)); return b; }

        synchronized void send(byte[] data) throws IOException {
            try {
                byte[] iv = random(16);
                Cipher c = Cipher.getInstance("AES/CBC/PKCS5Padding");
                c.init(Cipher.ENCRYPT_MODE, enc, new IvParameterSpec(iv));
                byte[] ct = c.doFinal(data);
                Mac m = Mac.getInstance("HmacSHA256");
                m.init(new SecretKeySpec(macKey, "HmacSHA256"));
                m.update(no(sendNo++)); m.update(iv); m.update(ct);
                byte[] tag = m.doFinal();
                int total = 16 + ct.length + 16;
                byte[] buf = new byte[4 + total];
                buf[0] = (byte) total; buf[1] = (byte) (total >> 8); buf[2] = (byte) (total >> 16); buf[3] = (byte) (total >> 24);
                System.arraycopy(iv, 0, buf, 4, 16);
                System.arraycopy(ct, 0, buf, 20, ct.length);
                System.arraycopy(tag, 0, buf, 20 + ct.length, 16);
                out.write(buf);
                out.flush();
            } catch (IOException e) { throw e; } catch (Exception e) { throw new IOException(e); }
        }

        /** Blocks until a whole message has come. Only one thread reads. */
        byte[] receive() throws IOException {
            byte[] h = new byte[4];
            in.readFully(h);
            int total = (h[0] & 255) | (h[1] & 255) << 8 | (h[2] & 255) << 16 | (h[3] & 255) << 24;
            if (total < 48 || total > 32 * 1024 * 1024 || (total - 32) % 16 != 0) throw new IOException("bad message size");
            byte[] buf = new byte[total];
            in.readFully(buf);
            int ctLen = total - 32;
            recvMac.update(no(recvNo++));
            recvMac.update(buf, 0, 16 + ctLen);
            byte[] tag = recvMac.doFinal();
            byte[] got = new byte[16]; System.arraycopy(buf, 16 + ctLen, got, 0, 16);
            byte[] want = new byte[16]; System.arraycopy(tag, 0, want, 0, 16);
            if (!MessageDigest.isEqual(got, want)) throw new IOException("message failed its check");
            try {
                Cipher c = Cipher.getInstance("AES/CBC/PKCS5Padding");
                c.init(Cipher.DECRYPT_MODE, enc, new IvParameterSpec(buf, 0, 16));
                return c.doFinal(buf, 16, ctLen);
            } catch (Exception e) { throw new IOException(e); }
        }
    }

    static final class Refused extends IOException { Refused(String m) { super(m); } }

    /**
     * Says who this phone is and proves it has the key. pairing: the key is the one-time code from the QR.
     * Returns the channel, ready for messages.
     */
    static Channel handshake(Socket s, byte[] deviceId, byte[] key, boolean pairing, String phoneName) throws Exception {
        s.setTcpNoDelay(true);
        s.setSoTimeout(10000);
        InputStream in = s.getInputStream();
        OutputStream out = s.getOutputStream();
        byte[] nc = random(16);
        byte[] hi = new byte[37];
        System.arraycopy(utf8("PKD1"), 0, hi, 0, 4);
        System.arraycopy(deviceId, 0, hi, 4, 16);
        System.arraycopy(nc, 0, hi, 20, 16);
        hi[36] = (byte) (pairing ? 1 : 0);
        out.write(hi); out.flush();
        byte[] r = new byte[21];
        new DataInputStream(in).readFully(r);
        if (!new String(r, 0, 4, StandardCharsets.US_ASCII).equals("PKD1")) throw new IOException("not a PocketDesk PC");
        if (r[20] == 1) throw new Refused("This phone is no longer paired with the PC. Remove it and add it again.");
        if (r[20] == 2) throw new Refused("The code on the PC is no longer good. Tap Add a phone on the PC for a new one.");
        byte[] ns = new byte[16]; System.arraycopy(r, 4, ns, 0, 16);
        Channel ch = new Channel(in, out, hmac(key, utf8("PocketDesk 1"), nc, ns));
        ch.send(new W(HELLO).str(phoneName).done());
        return ch;
    }

    /**
     * Opens a connection to the first address that answers, trying them all at once, and asks the local
     * network for the PC as well (its address may have changed). found: addresses that worked or answered.
     */
    static Socket open(final String pcId, List<String> addrs, final int port, final List<String> found, int timeoutMs) throws IOException {
        final AtomicReference<Socket> win = new AtomicReference<>();
        final Object done = new Object();
        final List<Thread> ts = new ArrayList<>();
        final List<String> tried = new ArrayList<>();
        class Try implements Runnable {
            final String a; Try(String a) { this.a = a; }
            public void run() {
                Socket s = new Socket();
                try {
                    s.connect(new InetSocketAddress(a, port), 4000);
                    if (win.compareAndSet(null, s)) { synchronized (found) { found.add(0, a); } synchronized (done) { done.notifyAll(); } return; }
                } catch (Exception ignored) { }
                try { s.close(); } catch (Exception ignored) { }
            }
        }
        for (String a : addrs) { tried.add(a); Thread t = new Thread(new Try(a)); ts.add(t); t.start(); }
        // ask the local network: the PC answers with its current addresses
        Thread ask = new Thread(() -> {
            try (DatagramSocket d = new DatagramSocket()) {
                d.setBroadcast(true);
                d.setSoTimeout(700);
                byte[] q = utf8("PKDQ;" + pcId);
                long end = System.currentTimeMillis() + Math.min(3000, timeoutMs);
                while (System.currentTimeMillis() < end && win.get() == null) {
                    d.send(new DatagramPacket(q, q.length, InetAddress.getByName("255.255.255.255"), port + 1));
                    byte[] b = new byte[512];
                    DatagramPacket p = new DatagramPacket(b, b.length);
                    try {
                        d.receive(p);
                        String[] f = new String(b, 0, p.getLength(), StandardCharsets.US_ASCII).split(";");
                        if (f.length >= 4 && f[0].equals("PKDA") && f[1].equals(pcId)) {
                            List<String> more = new ArrayList<>();
                            more.add(p.getAddress().getHostAddress());
                            for (String x : f[3].split(",")) if (!x.isEmpty()) more.add(x);
                            for (String x : more) synchronized (tried) { if (!tried.contains(x)) { tried.add(x); new Thread(new Try(x)).start(); } }
                        }
                    } catch (Exception ignored) { }
                }
            } catch (Exception ignored) { }
        });
        ask.start();
        long end = System.currentTimeMillis() + timeoutMs;
        synchronized (done) {
            while (win.get() == null && System.currentTimeMillis() < end) {
                try { done.wait(200); } catch (InterruptedException e) { break; }
            }
        }
        Socket s = win.get();
        if (s == null) throw new IOException("The PC did not answer");
        return s;
    }

    static void readFully(InputStream in, byte[] b) throws IOException {
        int got = 0;
        while (got < b.length) { int r = in.read(b, got, b.length - got); if (r < 0) throw new EOFException(); got += r; }
    }
}
