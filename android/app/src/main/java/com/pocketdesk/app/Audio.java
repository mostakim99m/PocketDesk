package com.pocketdesk.app;

import android.media.AudioAttributes;
import android.media.AudioFormat;
import android.media.AudioTrack;
import java.util.concurrent.ArrayBlockingQueue;

/** Plays the PC's sound: IMA ADPCM packets (4 bits a sample) from the PC, decoded here. */
final class Audio {
    private static final int[] STEP = {7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118,
            130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552,
            1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899,
            15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767};
    private static final int[] INDEX = {-1, -1, -1, -1, 2, 4, 6, 8};

    private AudioTrack track;
    private int rate, channels;
    private final ArrayBlockingQueue<short[]> queue = new ArrayBlockingQueue<>(12);   // a little under half a second
    private Thread player;
    private volatile boolean on;

    /** One packet: u16 rate, u8 channels, u16 frames, per channel (i16 predictor, u8 index), then the 4-bit codes. */
    void packet(byte[] m, int o) {
        int r = Proto.u16(m, o), ch = m[o + 2] & 255, frames = Proto.u16(m, o + 3);
        o += 5;
        if (ch < 1 || ch > 2 || frames <= 0) return;
        int[] pred = new int[ch], idx = new int[ch];
        for (int c = 0; c < ch; c++) { pred[c] = (short) Proto.u16(m, o); idx[c] = Math.min(88, m[o + 2] & 255); o += 3; }
        short[] pcm = new short[frames * ch];
        int n = frames * ch;
        for (int i = 0; i < n; i++) {
            int b = o + (i >> 1);
            if (b >= m.length) break;
            int code = (i & 1) == 0 ? (m[b] & 15) : ((m[b] >> 4) & 15);
            int c = i % ch;
            int step = STEP[idx[c]], diff = step >> 3;
            if ((code & 4) != 0) diff += step;
            if ((code & 2) != 0) diff += step >> 1;
            if ((code & 1) != 0) diff += step >> 2;
            pred[c] += (code & 8) != 0 ? -diff : diff;
            pred[c] = Math.max(-32768, Math.min(32767, pred[c]));
            idx[c] = Math.max(0, Math.min(88, idx[c] + INDEX[code & 7]));
            pcm[i] = (short) pred[c];
        }
        if (r != rate || ch != channels || track == null) start(r, ch);
        if (!queue.offer(pcm)) { queue.clear(); queue.offer(pcm); }   // behind: drop, so the sound stays close to the picture
    }

    private synchronized void start(int r, int ch) {
        stop();
        rate = r; channels = ch;
        int fmt = ch == 2 ? AudioFormat.CHANNEL_OUT_STEREO : AudioFormat.CHANNEL_OUT_MONO;
        int min = AudioTrack.getMinBufferSize(r, fmt, AudioFormat.ENCODING_PCM_16BIT);
        track = new AudioTrack.Builder()
                .setAudioAttributes(new AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).setContentType(AudioAttributes.CONTENT_TYPE_MUSIC).build())
                .setAudioFormat(new AudioFormat.Builder().setSampleRate(r).setChannelMask(fmt).setEncoding(AudioFormat.ENCODING_PCM_16BIT).build())
                .setBufferSizeInBytes(Math.max(min, r * ch * 2 / 5)).setTransferMode(AudioTrack.MODE_STREAM).build();
        track.play();
        on = true;
        final AudioTrack t = track;
        player = new Thread(() -> {
            while (on) {
                try { short[] p = queue.take(); if (!on) break; t.write(p, 0, p.length); } catch (Exception e) { break; }
            }
        });
        player.start();
    }

    synchronized void stop() {
        on = false;
        if (player != null) player.interrupt();
        if (track != null) { try { track.stop(); track.release(); } catch (Exception ignored) { } track = null; }
        queue.clear();
    }
}
