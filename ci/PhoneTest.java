package com.pocketdesk.app;

import java.io.FileOutputStream;
import java.net.Socket;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Base64;
import java.util.List;

/**
 * Plays the phone against the real PC app on the build machine, with the phone's own connection code (Proto.java):
 * connects as a paired phone, checks the screen comes through, moves the mouse and types.
 * args: pc id, device id (hex), key (base64), port, folder for the first picture
 */
public class PhoneTest {
    static void fail(String m) { System.out.println("FAIL: " + m); System.exit(1); }

    public static void main(String[] a) throws Exception {
        byte[] dev = new byte[16];
        for (int i = 0; i < 16; i++) dev[i] = (byte) Integer.parseInt(a[1].substring(i * 2, i * 2 + 2), 16);
        byte[] key = Base64.getDecoder().decode(a[2]);
        int port = Integer.parseInt(a[3]);
        List<String> found = new ArrayList<>();
        long t0 = System.currentTimeMillis();
        Socket s = Proto.open(a[0], Arrays.asList("10.255.255.1", "127.0.0.1"), port, found, 8000);
        Proto.Channel ch = Proto.handshake(s, dev, key, false, "CI Phone");
        System.out.println("connected in " + (System.currentTimeMillis() - t0) + " ms via " + found);
        ch.send(new Proto.W(Proto.SETTINGS).u8(0).u16(1920).u8(0).done());
        ch.send(new Proto.W(Proto.CLIP_FROM_PHONE).str("from the phone").done());
        ch.send(new Proto.W(Proto.SOUND).u8(1).done());
        ch.send(new Proto.W(Proto.ACTION).u8(2).u8(1).done());   // privacy screen: the picture must still show the desktop
        // a small file, in two pieces
        ch.send(new Proto.W(Proto.FILE_BEGIN).u32(1).u64(11).str("pocketdesk-test.txt").done());
        Proto.W p1 = new Proto.W(Proto.FILE_DATA).u32(1); p1.b.write("hello ".getBytes(), 0, 6); ch.send(p1.done());
        Proto.W p2 = new Proto.W(Proto.FILE_DATA).u32(1); p2.b.write("world".getBytes(), 0, 5); ch.send(p2.done());
        ch.send(new Proto.W(Proto.FILE_END).u32(1).done());
        int audio = 0; boolean saved2 = false; long lateArea = 0;
        int frames = 0, rects = 0, info = 0, cursor = 0, shapes = 0; long bytes = 0; int fw = 0, fh = 0;
        boolean saved = false, moved = false, typed = false;
        long end = System.currentTimeMillis() + 12000;
        s.setSoTimeout(4000);
        while (System.currentTimeMillis() < end) {
            byte[] m;
            try { m = ch.receive(); }
            catch (java.net.SocketTimeoutException quiet) {   // nothing changes on the screen (the lock screen): nothing is sent
                if (frames > 0) break;
                throw quiet;
            }
            switch (m[0]) {
                case Proto.INFO:
                    info++; fw = Proto.u16(m, 5); fh = Proto.u16(m, 7);
                    System.out.println("info: screen " + Proto.u16(m, 1) + "x" + Proto.u16(m, 3) + ", picture " + fw + "x" + fh + ", monitor " + (m[9] + 1) + " of " + m[10] + ", pc " + new String(m, 11, m.length - 11, "UTF-8"));
                    break;
                case Proto.FRAME: {
                    frames++; bytes += m.length;
                    long id = Proto.u32(m, 1);
                    int n = Proto.u16(m, 5), o = 7;
                    for (int i = 0; i < n; i++) {
                        int x = Proto.u16(m, o), y = Proto.u16(m, o + 2), w = Proto.u16(m, o + 4), h = Proto.u16(m, o + 6);
                        int len = (int) Proto.u32(m, o + 8); o += 12;
                        if ((m[o] & 255) != 0xFF || (m[o + 1] & 255) != 0xD8) fail("part is not a JPEG");
                        if (!saved && w == fw && h == fh) {
                            try (FileOutputStream f = new FileOutputStream(a[4] + "/first-frame.jpg")) { f.write(m, o, len); }
                            saved = true;
                        }
                        // the biggest change after the privacy screen came on: it must not be the dark cover
                        if (System.currentTimeMillis() - t0 > 4000 && (long) w * h > lateArea) {
                            lateArea = (long) w * h;
                            try (FileOutputStream f = new FileOutputStream(a[4] + "/late.jpg")) { f.write(m, o, len); }
                            System.out.println("late part " + w + "x" + h + " at " + x + "," + y);
                        }
                        o += len; rects++;
                    }
                    ch.send(new Proto.W(Proto.ACK).u32(id).done());
                    if (!moved && frames >= 1) {
                        ch.send(new Proto.W(Proto.MOVE_ABS).u16(fw / 3).u16(fh / 3).done());
                        moved = true;
                    }
                    if (moved && !typed && frames >= 2) {
                        ch.send(new Proto.W(Proto.TEXT).str("hello আমি").done());
                        typed = true;
                    }
                    break;
                }
                case Proto.CURSOR_POS: cursor++; if (moved && cursor > 0) System.out.println("pointer at " + Proto.u16(m, 1) + "," + Proto.u16(m, 3)); break;
                case Proto.CURSOR_SHAPE: shapes++; break;
                case Proto.CLIP_TO_PHONE: System.out.println("clipboard from the PC: " + new String(m, 1, m.length - 1, "UTF-8")); break;
                case Proto.NOTE: {
                    String n = new String(m, 1, m.length - 1, "UTF-8");
                    System.out.println("note: " + n);
                    if (n.startsWith("Saved on the PC")) saved2 = true;
                    break;
                }
                case Proto.AUDIO: audio++; break;
                case Proto.BYE: fail("PC said bye: " + new String(m, 1, m.length - 1, "UTF-8"));
            }
        }
        System.out.println("frames " + frames + ", parts " + rects + ", " + bytes / 1024 + " KB, pointer updates " + cursor + ", pointer pictures " + shapes);
        ch.send(new Proto.W(Proto.ACTION).u8(2).u8(0).done());
        System.out.println("sound packets " + audio);
        if (!saved2) fail("the file was not saved");
        if (info == 0) fail("no screen info");
        if (frames == 0) fail("no picture");
        if (!saved) fail("no full first picture");
        s.close();
        // a phone with a wrong key must be refused
        try {
            Socket s2 = Proto.open(a[0], Arrays.asList("127.0.0.1"), port, found, 4000);
            Proto.Channel c2 = Proto.handshake(s2, dev, Proto.random(32), false, "Bad");
            c2.receive();
            fail("a wrong key was let in");
        } catch (Exception e) { System.out.println("wrong key refused: " + e.getClass().getSimpleName()); }
        System.out.println("PASS");
        System.exit(0);
    }
}
