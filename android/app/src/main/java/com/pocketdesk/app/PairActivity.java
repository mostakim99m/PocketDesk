package com.pocketdesk.app;

import android.app.Activity;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.hardware.Camera;
import android.os.Bundle;
import android.util.Base64;
import android.view.Gravity;
import android.view.SurfaceHolder;
import android.view.SurfaceView;
import android.view.View;
import android.widget.Button;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import com.google.zxing.BinaryBitmap;
import com.google.zxing.PlanarYUVLuminanceSource;
import com.google.zxing.common.HybridBinarizer;
import com.google.zxing.qrcode.QRCodeReader;
import java.net.Socket;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;

/** Scans the code PocketDesk shows on the PC and pairs with it. */
@SuppressWarnings("deprecation") // the old camera API keeps the app free of camera libraries
public class PairActivity extends Activity implements SurfaceHolder.Callback, Camera.PreviewCallback {
    private Camera cam;
    private SurfaceView view;
    private FrameLayout box;
    private Button scan;
    private TextView hint;
    private boolean ready, done;
    private volatile boolean busy;

    @Override protected void onCreate(Bundle b) {
        Look.apply(this);
        super.onCreate(b);
        LinearLayout col = new LinearLayout(this);
        col.setOrientation(LinearLayout.VERTICAL);
        int g = Look.dp(this, 20);
        int blue = Look.c(Look.dark ? 0x142a66 : 0x2f5bd3);
        col.addView(Look.text(this, "Scan the code on your PC", 28, true, Color.WHITE));
        hint = Look.text(this, "Open PocketDesk on the PC and click Add a phone. You only do this once.", 16, false, Color.WHITE);
        col.addView(hint, Look.lp(this, -1, -2, 0, 0, 8, 0, 18));

        box = new FrameLayout(this);
        box.setBackground(Look.box(this, Look.c(0x0c1a40), 0, 24));
        box.setClipToOutline(true);
        view = new SurfaceView(this);
        view.setVisibility(View.GONE);
        view.getHolder().addCallback(this);
        box.addView(view, new FrameLayout.LayoutParams(-1, -1, Gravity.CENTER));
        scan = Look.button(this, "Scan QR code", Color.WHITE, Look.c(0x1b3a8f), 0, v -> askCamera());
        box.addView(scan, new FrameLayout.LayoutParams(-2, Look.dp(this, 52), Gravity.CENTER));
        col.addView(box, Look.lp(this, -1, 380, 0, 0, 0, 0, 0));
        TextView ts = Look.text(this, "Away from home: with Tailscale on the PC and this phone (same account), PocketDesk connects from anywhere.", 14, false, Look.c(0xdbe4ff));
        col.addView(ts, Look.lp(this, -1, -2, 0, 0, 18, 0, 0));

        ScrollView s = new ScrollView(this);
        s.setBackgroundColor(blue);
        s.addView(col);
        setContentView(s);
        Look.edges(this, s, true, (t, bot) -> col.setPadding(g, t + g, g, bot + g));
        askCamera();
    }

    private void askCamera() {
        if (checkSelfPermission("android.permission.CAMERA") == PackageManager.PERMISSION_GRANTED) openCamera();
        else requestPermissions(new String[]{"android.permission.CAMERA"}, 2);
    }

    @Override public void onRequestPermissionsResult(int code, String[] p, int[] r) {
        if (r.length > 0 && r[0] == PackageManager.PERMISSION_GRANTED) openCamera();
        else hint.setText("PocketDesk needs the camera once, to read the code on the PC.");
    }

    private void openCamera() { scan.setVisibility(View.GONE); view.setVisibility(View.VISIBLE); }

    private void startCamera(SurfaceHolder h) {
        try {
            cam = Camera.open();
            Camera.Parameters p = cam.getParameters();
            Camera.Size best = null;
            for (Camera.Size z : p.getSupportedPreviewSizes())
                if (best == null || Math.abs(z.width * z.height - 1280 * 720) < Math.abs(best.width * best.height - 1280 * 720)) best = z;
            p.setPreviewSize(best.width, best.height);
            if (p.getSupportedFocusModes().contains(Camera.Parameters.FOCUS_MODE_CONTINUOUS_PICTURE)) p.setFocusMode(Camera.Parameters.FOCUS_MODE_CONTINUOUS_PICTURE);
            cam.setParameters(p);
            Camera.CameraInfo info = new Camera.CameraInfo();
            Camera.getCameraInfo(0, info);
            cam.setDisplayOrientation(info.orientation % 360);   // the screen is locked to portrait
            view.getLayoutParams().height = Math.round(box.getWidth() * (float) best.width / best.height);
            view.requestLayout();
            cam.setPreviewDisplay(h);
            cam.setPreviewCallback(this);
            cam.startPreview();
        } catch (Exception e) {
            stopCamera();
            view.setVisibility(View.GONE);
            scan.setVisibility(View.VISIBLE);
            hint.setText("The camera did not open. Try again.");
        }
    }

    private void stopCamera() {
        if (cam == null) return;
        cam.setPreviewCallback(null);
        cam.stopPreview();
        cam.release();
        cam = null;
    }

    @Override public void surfaceCreated(SurfaceHolder h) { ready = true; if (cam == null) startCamera(h); }
    @Override public void surfaceChanged(SurfaceHolder h, int f, int w, int t) { }
    @Override public void surfaceDestroyed(SurfaceHolder h) { ready = false; stopCamera(); }

    @Override public void onPreviewFrame(byte[] data, Camera c) {
        if (busy || done) return;
        busy = true;
        final Camera.Size z = c.getParameters().getPreviewSize();
        new Thread(() -> {
            try {
                String t = new QRCodeReader().decode(new BinaryBitmap(new HybridBinarizer(
                        new PlanarYUVLuminanceSource(data, z.width, z.height, 0, 0, z.width, z.height, false)))).getText();
                String[] p = t.split(";", -1);
                if (p.length == 5 && p[0].equals("PKD1")) runOnUiThread(() -> pair(p));
                else runOnUiThread(() -> hint.setText("That is not a PocketDesk code. Point at the one PocketDesk shows on your PC."));
            } catch (Exception none) { /* no code in this frame */ }
            busy = false;
        }).start();
    }

    /** PKD1;pc id;one-time code;port;addresses */
    private void pair(String[] p) {
        if (done) return;
        done = true;
        stopCamera();
        view.setVisibility(View.GONE);
        hint.setText("Pairing with your PC…");
        new Thread(() -> {
            try {
                byte[] token = Base64.decode(p[2], Base64.URL_SAFE | Base64.NO_PADDING | Base64.NO_WRAP);
                int port = Integer.parseInt(p[3]);
                List<String> addrs = new ArrayList<>(Arrays.asList(p[4].split(",")));
                addrs.remove("");
                List<String> found = new ArrayList<>();
                Socket s = Proto.open(p[1], addrs, port, found, 8000);
                Proto.Channel ch = Proto.handshake(s, Store.deviceId(), token, true, Store.phoneName());
                byte[] m = ch.receive();
                while (m.length > 0 && m[0] != Proto.PAIRED) m = ch.receive();
                if (m.length < 33) throw new Exception("The PC did not finish pairing");
                byte[] key = Arrays.copyOfRange(m, 1, 33);
                String name = new String(m, 33, m.length - 33, StandardCharsets.UTF_8);
                try { s.close(); } catch (Exception ignored) { }
                runOnUiThread(() -> {
                    Store.Pc pc = Store.find(p[1]);
                    if (pc == null) { pc = new Store.Pc(); Store.pcs.add(pc); }
                    pc.id = p[1]; pc.name = name.isEmpty() ? "My PC" : name; pc.port = port;
                    pc.key = Base64.encodeToString(key, Base64.NO_WRAP);
                    pc.addrs.clear(); pc.addrs.addAll(addrs);
                    for (String a : found) Store.remember(pc, a);
                    Store.save();
                    Store.say("Paired with " + pc.name);
                    finish();
                });
            } catch (Exception e) {
                runOnUiThread(() -> {
                    done = false;
                    hint.setText((e instanceof Proto.Refused ? e.getMessage() : "Could not reach the PC. Check that the phone and the PC are on the same Wi-Fi (or both on Tailscale), then scan again.") );
                    view.setVisibility(View.VISIBLE);
                    if (ready && cam == null) startCamera(view.getHolder());
                });
            }
        }).start();
    }

    @Override protected void onPause() { stopCamera(); super.onPause(); }
    @Override protected void onResume() { super.onResume(); if (ready && cam == null && view.getVisibility() == View.VISIBLE) startCamera(view.getHolder()); }
}
