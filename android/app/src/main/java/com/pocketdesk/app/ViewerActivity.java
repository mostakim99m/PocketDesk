package com.pocketdesk.app;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.Intent;
import android.database.Cursor;
import android.net.Uri;
import android.provider.OpenableColumns;
import java.io.InputStream;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.graphics.Rect;
import android.content.Context;
import android.graphics.Color;
import android.graphics.PointF;
import android.os.Build;
import android.os.Bundle;
import android.os.SystemClock;
import android.view.Gravity;
import android.view.HapticFeedbackConstants;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewGroup;
import android.view.WindowManager;
import android.view.inputmethod.InputMethodManager;
import android.widget.Button;
import android.widget.FrameLayout;
import android.widget.HorizontalScrollView;
import android.widget.ImageButton;
import android.widget.LinearLayout;
import android.widget.TextView;
import java.net.Socket;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.List;

/** The PC's screen, full screen, with touch, touchpad and keyboard. */
public class ViewerActivity extends Activity implements KeyInput.Out {
    private Store.Pc pc;
    private DeskView desk;
    private KeyInput keys;
    private TextView status, info;
    private Button retry;
    private LinearLayout panel, keyBar;
    private ImageButton handle;
    private Button modeBtn;
    private volatile Proto.Channel ch;
    private volatile Socket sock;
    private volatile boolean running;
    private Thread net;
    private boolean touchpad;
    private long pingSent;
    private int lagMs = -1;
    private String how = "";
    private int monitor, monitors = 1;
    private Button screenBtn;
    private ClipboardManager clipboard;
    private String lastClip = "";
    private final Audio audio = new Audio();
    private final boolean[] mods = new boolean[4];   // Ctrl, Alt, Shift, Win: held for the next key
    private final Button[] modBtns = new Button[4];
    private static final int[] MOD_VK = {0x11, 0x12, 0x10, 0x5B};

    @Override protected void onCreate(Bundle b) {
        Look.apply(this);
        super.onCreate(b);
        pc = Store.find(getIntent().getStringExtra("pc"));
        if (pc == null) { finish(); return; }
        touchpad = Store.prefs.getString("mode", "touch").equals("touchpad");
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        // black behind the system bars too, so nothing light shows around the PC's screen
        getWindow().setBackgroundDrawable(new android.graphics.drawable.ColorDrawable(Color.BLACK));
        getWindow().setStatusBarColor(Color.BLACK);
        getWindow().setNavigationBarColor(Color.BLACK);
        getWindow().setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE | WindowManager.LayoutParams.SOFT_INPUT_STATE_HIDDEN);

        root = new FrameLayout(this);
        root.setBackgroundColor(Color.BLACK);
        desk = new DeskView(this);
        desk.setOnTouchListener((v, e) -> { touch(e); return true; });
        col = new LinearLayout(this);
        col.setOrientation(LinearLayout.VERTICAL);
        col.addView(desk, new LinearLayout.LayoutParams(-1, 0, 1));
        keyBar = buildKeyBar();
        keyBar.setVisibility(View.GONE);
        col.addView(keyBar, new LinearLayout.LayoutParams(-1, -2));
        root.addView(col, new FrameLayout.LayoutParams(-1, -1));

        keys = new KeyInput(this, this);
        keys.onHidden = () -> { if (imeShown) { imeShown = false; paintItems(); } };   // put away with the arrow
        // Android 10 and older: a keyboard ends any unfinished word when it is put away; with nothing being typed
        // that is the only sign a floating keyboard gives of going away
        if (Build.VERSION.SDK_INT < 30) keys.onIdle = () -> { if (SystemClock.uptimeMillis() - shownAt > 1000) keys.onHidden.run(); };   // not while it is just opening
        root.addView(keys, new FrameLayout.LayoutParams(1, 1));

        LinearLayout mid = new LinearLayout(this);
        mid.setOrientation(LinearLayout.VERTICAL);
        mid.setGravity(Gravity.CENTER);
        status = Look.text(this, "", 17, false, Color.WHITE);
        status.setGravity(Gravity.CENTER);
        mid.addView(status, Look.lp(this, -2, -2, 0, 24, 0, 24, 14));
        retry = Look.button(this, "Try again", Color.WHITE, Look.c(0x1b3a8f), 0, v -> connect());
        retry.setVisibility(View.GONE);
        mid.addView(retry, Look.lp(this, 180, 50, 0, 0, 0, 0, 0));
        root.addView(mid, new FrameLayout.LayoutParams(-1, -1, Gravity.CENTER));

        panel = buildPanel();
        panel.setVisibility(View.GONE);
        root.addView(panel, new FrameLayout.LayoutParams(-1, -2, Gravity.TOP));

        // a small tab at the top: pulls the menu down, and stays out of the way of the PC's screen
        // faint, small, and it can be slid left or right out of the way (tap opens the menu)
        handle = new ImageButton(this);
        handle.setImageResource(R.drawable.ic_down);
        handle.setColorFilter(0xDDFFFFFF);
        handle.setContentDescription("Menu");
        android.graphics.drawable.GradientDrawable tab = new android.graphics.drawable.GradientDrawable();
        float rr = Look.dp(this, 12);
        tab.setCornerRadii(new float[]{0, 0, 0, 0, rr, rr, rr, rr});
        tab.setColor(0x38000000);
        handle.setBackground(tab);
        handle.setPadding(0, 0, 0, 0);
        handle.setScaleType(android.widget.ImageView.ScaleType.FIT_CENTER);
        FrameLayout.LayoutParams mp = new FrameLayout.LayoutParams(Look.dp(this, 44), Look.dp(this, 20), Gravity.TOP | Gravity.START);
        root.addView(handle, mp);
        handle.setOnTouchListener(new View.OnTouchListener() {
            float startX, startRaw; boolean slid;
            @Override public boolean onTouch(View v, MotionEvent e) {
                switch (e.getActionMasked()) {
                    case MotionEvent.ACTION_DOWN: startRaw = e.getRawX(); startX = v.getX(); slid = false; return true;
                    case MotionEvent.ACTION_MOVE:
                        float dx = e.getRawX() - startRaw;
                        if (Math.abs(dx) > Look.dp(ViewerActivity.this, 6)) slid = true;
                        if (slid) v.setX(Math.max(0, Math.min(((View) v.getParent()).getWidth() - v.getWidth(), startX + dx)));
                        return true;
                    case MotionEvent.ACTION_UP:
                        if (slid) {
                            int room = Math.max(1, ((View) v.getParent()).getWidth() - v.getWidth());
                            Store.prefs.edit().putFloat("tab", v.getX() / room).apply();
                        } else togglePanel();
                        return true;
                }
                return false;
            }
        });
        root.addOnLayoutChangeListener((v, l, t, r, bot, ol, ot, orr, ob) -> {
            if (r - l != orr - ol) handle.setX(Store.prefs.getFloat("tab", 0.5f) * Math.max(0, (r - l) - handle.getWidth()));
        });
        if (landscape()) setRequestedOrientation(android.content.pm.ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE);

        setContentView(root);
        immersive();
        // a floating keyboard comes and goes without any layout change: look now and then (Android 11+)
        if (Build.VERSION.SDK_INT >= 30) root.post(new Runnable() { @Override public void run() { syncIme(); if (!isFinishing()) root.postDelayed(this, 600); } });
        root.getViewTreeObserver().addOnGlobalLayoutListener(() -> {
            int kb = coverHeight();
            placeKeys();
            if (col.getPaddingBottom() != kb) { col.setPadding(0, 0, 0, kb); desk.post(() -> { desk.clampPan(); desk.follow(); desk.invalidate(); }); }
            syncIme();
        });
        clipboard = (ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE);
        clipboard.addPrimaryClipChangedListener(this::phoneClip);
    }

    private void immersive() {
        // the status and navigation bars are hidden in landscape; in portrait there is room for both (the status
        // bar's strip is empty anyway around the camera hole), unless Settings asks for full screen there too
        boolean full = getResources().getConfiguration().orientation == android.content.res.Configuration.ORIENTATION_LANDSCAPE
                || Store.prefs.getBoolean("fullPortrait", false);
        int f = View.SYSTEM_UI_FLAG_LAYOUT_STABLE;
        if (full) f |= View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY | View.SYSTEM_UI_FLAG_FULLSCREEN | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN
                | View.SYSTEM_UI_FLAG_HIDE_NAVIGATION | View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION;
        getWindow().setStatusBarColor(0xFF000000);
        getWindow().setNavigationBarColor(0xFF000000);
        getWindow().getDecorView().setSystemUiVisibility(f);
    }

    @Override public void onConfigurationChanged(android.content.res.Configuration c) { super.onConfigurationChanged(c); immersive(); }   // navigation bar: shown in portrait, hidden in landscape
    @Override public void onWindowFocusChanged(boolean has) { super.onWindowFocusChanged(has); if (has) { immersive(); phoneClip(); } }

    @Override protected void onStart() { super.onStart(); connect(); }
    private boolean picking;   // the file picker is in front: stay connected
    @Override protected void onStop() { if (!picking) disconnect(); super.onStop(); }

    @Override public void onBackPressed() {
        if (panel.getVisibility() == View.VISIBLE) { togglePanel(); return; }
        new AlertDialog.Builder(this).setTitle("Disconnect from " + pc.name + "?")
                .setPositiveButton("Disconnect", (d, w) -> finish()).setNegativeButton("Stay", null).show();
    }

    // ---------- connection ----------
    private void connect() {
        if (running) return;
        running = true;
        retry.setVisibility(View.GONE);
        status.setText("Connecting to " + pc.name + "…");
        status.setVisibility(View.VISIBLE);
        final List<String> addrs = new ArrayList<>(pc.addrs);
        net = new Thread(() -> {
            String why = null;
            try {
                List<String> found = new ArrayList<>();
                Socket s = Proto.open(pc.id, addrs, pc.port, found, 9000);
                sock = s;
                String a = s.getInetAddress().getHostAddress();
                how = isTailscale(a) ? "Tailscale" : "Wi-Fi";
                Proto.Channel c = Proto.handshake(s, Store.deviceId(), pc.keyBytes(), false, Store.phoneName());
                s.setSoTimeout(25000);
                ch = c;
                runOnUiThread(() -> {
                    Store.remember(pc, a);
                    pc.last = System.currentTimeMillis();
                    Store.save();
                    status.setText("Connected. Waiting for the picture…");
                });
                send(new Proto.W(Proto.SETTINGS).u8(quality()).u16(1920).u8(monitor).done());
                send(new Proto.W(Proto.SOUND).u8(sound() ? 1 : 0).done());
                // the privacy screen comes on when Settings says so (or stays on after a reconnect)
                if (privacy || Store.prefs.getBoolean("privacy", false)) send(new Proto.W(Proto.ACTION).u8(2).u8(1).done());
                runOnUiThread(this::phoneClip);
                Thread pinger = new Thread(this::pingLoop);
                pinger.start();
                while (running) handle(c.receive());
            } catch (Proto.Refused r) { why = r.getMessage(); }
            catch (Bye b) { why = b.getMessage(); }
            catch (Exception e) { why = running ? (ch == null ? "Could not reach " + pc.name + ". Is PocketDesk running on it, and is the phone on the same Wi-Fi or on Tailscale?" : "The connection was lost.") : null; }
            ch = null;
            close();
            boolean wasRunning = running;
            running = false;
            final String w = why;
            if (wasRunning && w != null) runOnUiThread(() -> {
                status.setText(w);
                status.setVisibility(View.VISIBLE);
                retry.setVisibility(View.VISIBLE);
            });
        });
        net.start();
    }

    static final class Bye extends Exception { Bye(String m) { super(m); } }

    private static boolean isTailscale(String a) {
        String[] p = a.split("\\.");
        if (p.length != 4) return false;
        try { int x = Integer.parseInt(p[0]), y = Integer.parseInt(p[1]); return x == 100 && (y & 0xC0) == 64; } catch (Exception e) { return false; }
    }

    private int quality() {
        String q = Store.prefs.getString("quality", "auto");
        return q.equals("high") ? 1 : q.equals("balanced") ? 2 : q.equals("low") ? 3 : 0;
    }

    private void close() { Socket s = sock; sock = null; if (s != null) try { s.close(); } catch (Exception ignored) { } }

    private void disconnect() { running = false; close(); audio.stop(); }

    private void pingLoop() {
        while (running && ch != null) {
            pingSent = SystemClock.elapsedRealtime();
            send(new Proto.W(Proto.PING).u64(pingSent).done());
            SystemClock.sleep(3000);
        }
    }

    private void send(byte[] m) {
        Proto.Channel c = ch;
        if (c == null) return;
        try { c.send(m); } catch (Exception e) { close(); }
    }

    /** Sending runs off the main thread: the network may be slow. */
    private final java.util.concurrent.ExecutorService out = java.util.concurrent.Executors.newSingleThreadExecutor();
    private void post(byte[] m) { try { out.execute(() -> send(m)); } catch (Exception ignored) { } }

    private void handle(byte[] m) throws Bye {
        if (m.length == 0) return;
        switch (m[0]) {
            case Proto.INFO:
                desk.setup(Proto.u16(m, 1), Proto.u16(m, 3), Proto.u16(m, 5), Proto.u16(m, 7));
                monitor = m[9] & 255; monitors = m[10] & 255;
                runOnUiThread(() -> { screenBtn.setVisibility(monitors > 1 ? View.VISIBLE : View.GONE); screenBtn.setText("Screen " + (monitor + 1) + " of " + monitors); });
                String n = new String(m, 11, m.length - 11, StandardCharsets.UTF_8);
                runOnUiThread(() -> { if (!n.isEmpty() && !n.equals(pc.name) && pc.name.equals("My PC")) { pc.name = n; Store.save(); } });
                break;
            case Proto.FRAME: {
                long id = Proto.u32(m, 1);
                int count = Proto.u16(m, 5), o = 7;
                for (int i = 0; i < count && o + 12 <= m.length; i++) {
                    int x = Proto.u16(m, o), y = Proto.u16(m, o + 2);
                    int len = (int) Proto.u32(m, o + 8);
                    o += 12;
                    if (o + len > m.length) break;
                    desk.paint(m, o, len, x, y);
                    o += len;
                }
                send(new Proto.W(Proto.ACK).u32(id).done());
                runOnUiThread(() -> { if (status.getVisibility() == View.VISIBLE) status.setVisibility(View.GONE); desk.invalidate(); });
                break;
            }
            case Proto.CURSOR_POS:
                // while the finger moves the pointer, the phone already shows where it goes; the PC's report is older
                if (SystemClock.uptimeMillis() - desk.localMoveAt < 250) { desk.curShown = m[5] != 0; break; }
                desk.curX = Proto.u16(m, 1); desk.curY = Proto.u16(m, 3); desk.curShown = m[5] != 0;
                runOnUiThread(() -> { desk.follow(); desk.invalidate(); });
                break;
            case Proto.CURSOR_SHAPE:
                desk.setCursor(m, 5, m.length - 5, Proto.u16(m, 1), Proto.u16(m, 3));
                break;
            case Proto.PONG:
                lagMs = (int) (SystemClock.elapsedRealtime() - pingSent);
                runOnUiThread(this::showInfo);
                break;
            case Proto.CLIP_TO_PHONE: {
                String t = new String(m, 1, m.length - 1, StandardCharsets.UTF_8);
                if (!"on".equals(Store.prefs.getString("clipS", "on"))) break;
                runOnUiThread(() -> {
                    lastClip = t;
                    try { clipboard.setPrimaryClip(ClipData.newPlainText("PocketDesk", t)); } catch (Exception ignored) { }
                    if (android.os.Build.VERSION.SDK_INT < 33) Store.say("Copied from the PC");
                });
                break;
            }
            case Proto.PRIVACY_STATE:
                privacy = m.length > 1 && m[1] != 0;
                break;
            case Proto.AUDIO:
                if (sound()) audio.packet(m, 1);
                break;
            case Proto.ADDRS: {
                // the PC's current addresses, its Tailscale one included: kept for connecting from elsewhere
                String[] list = new String(m, 1, m.length - 1, StandardCharsets.UTF_8).split(";");
                runOnUiThread(() -> { Store.learn(pc, list); Store.save(); });
                break;
            }
            case Proto.NOTE:
                Store.say(new String(m, 1, m.length - 1, StandardCharsets.UTF_8));
                break;
            case Proto.BYE:
                throw new Bye(new String(m, 1, m.length - 1, StandardCharsets.UTF_8));
        }
    }

    // ---------- touch ----------
    private float downX, downY, lastX, lastY, slop, startDist, startZoom, scrollAcc, scrollAccX, relX, relY;
    private long downT, lastTapT;
    private float lastTapX, lastTapY;
    private boolean moved, held, dragging, two, twoMoved, zooming, tapDrag;
    private PointF startMid;
    private final Runnable longPress = () -> { if (!moved && !two) { held = true; desk.performHapticFeedback(HapticFeedbackConstants.LONG_PRESS); } };

    private void moveAbs(float vx, float vy) {
        PointF f = desk.toFrame(vx, vy);
        desk.curX = (int) f.x; desk.curY = (int) f.y; desk.localMoveAt = SystemClock.uptimeMillis();
        post(new Proto.W(Proto.MOVE_ABS).u16((int) f.x).u16((int) f.y).done());
        desk.invalidate();
    }
    private void button(int b, boolean down) { post(new Proto.W(Proto.BUTTON).u8(b).u8(down ? 1 : 0).done()); }
    private void click(int b) { button(b, true); button(b, false); }

    private void touch(MotionEvent e) {
        if (!desk.ready() || ch == null) return;
        if (slop == 0) slop = Look.dp(this, 8);
        int n = e.getPointerCount();
        switch (e.getActionMasked()) {
            case MotionEvent.ACTION_DOWN:
                downX = lastX = e.getX(); downY = lastY = e.getY(); downT = SystemClock.uptimeMillis();
                moved = held = dragging = two = twoMoved = zooming = false;
                tapDrag = touchpad && downT - lastTapT < 300 && Math.hypot(downX - lastTapX, downY - lastTapY) < slop * 4;
                if (!touchpad) {
                    // a second tap near the first lands exactly on it, so Windows sees a double-click
                    if (downT - lastTapT < 350 && Math.hypot(downX - lastTapX, downY - lastTapY) < slop * 3) { downX = lastTapX; downY = lastTapY; }
                    moveAbs(downX, downY);
                    desk.postDelayed(longPress, 450);
                }
                break;
            case MotionEvent.ACTION_POINTER_DOWN:
                desk.removeCallbacks(longPress);
                if (dragging) { button(0, false); dragging = false; }
                if (n == 2) {
                    two = true; twoMoved = false; zooming = false; sliding = false;
                    startDist = dist(e); startZoom = desk.zoom; startMid = mid(e);
                    scrollAcc = scrollAccX = 0;
                }
                break;
            case MotionEvent.ACTION_MOVE:
                if (two && n >= 2) { twoFingers(e); break; }
                if (two) break;
                float x = e.getX(), y = e.getY();
                if (!moved && Math.hypot(x - downX, y - downY) > slop) {
                    moved = true; if (!held) desk.removeCallbacks(longPress);
                    // touchpad: the pointer starts moving from here; the slop passed before was sent in one
                    // lump and made the pointer jump at the start of a move
                    if (touchpad) { lastX = x; lastY = y; lastMoveT = e.getEventTime(); break; }
                }
                if (!moved) break;
                if (touchpad) {
                    if (tapDrag && !dragging) { dragging = true; button(0, true); }
                    relative(x - lastX, y - lastY, e);
                } else {
                    if (held && !dragging) { dragging = true; button(0, true); }
                    moveAbs(x, y);
                    desk.follow();
                }
                lastX = x; lastY = y;
                break;
            case MotionEvent.ACTION_UP:
                desk.removeCallbacks(longPress);
                long now = SystemClock.uptimeMillis();
                if (two) {
                    // two fingers tapped together: right click
                    if (!twoMoved && now - downT < 300) {
                        if (!touchpad) moveAbs(startMid.x, startMid.y);
                        click(1);
                    }
                    two = false;
                    break;
                }
                if (dragging) { button(0, false); dragging = false; break; }
                if (!touchpad && held && !moved) { click(1); break; }
                if (!moved && now - downT < 350) {
                    click(0);
                    lastTapT = now; lastTapX = downX; lastTapY = downY;
                }
                break;
            case MotionEvent.ACTION_CANCEL:
                desk.removeCallbacks(longPress);
                if (dragging) { button(0, false); dragging = false; }
                two = false;
                break;
        }
    }

    private long lastMoveT;

    private void relative(float dx, float dy, MotionEvent e) {
        // faster finger, farther pointer
        long dt = Math.max(8, e.getEventTime() - lastMoveT);   // since the movement last sent (dx covers that span)
        lastMoveT = e.getEventTime();
        float speed = (float) Math.hypot(dx, dy) / dt;   // px per ms
        // one finger-pixel moves the pointer about one pixel of what is on the phone's screen, so it slows down
        // when zoomed in; quick swipes go a little farther
        float perView = desk.sw / (desk.fw * desk.scale());
        float k = perView * (0.75f + Math.min(1.0f, speed * 0.5f));   // a little slower than before (0.9 + up to 1.2)
        relX += dx * k; relY += dy * k;
        int ix = (int) relX, iy = (int) relY;
        if (ix == 0 && iy == 0) return;
        relX -= ix; relY -= iy;
        if (desk.curX >= 0) {
            desk.curX = Math.max(0, Math.min(desk.fw - 1, desk.curX + Math.round(ix * desk.fw / (float) desk.sw)));
            desk.curY = Math.max(0, Math.min(desk.fh - 1, desk.curY + Math.round(iy * desk.fh / (float) desk.sh)));
            desk.localMoveAt = SystemClock.uptimeMillis();
            desk.follow();
            desk.invalidate();
        }
        post(new Proto.W(Proto.MOVE_REL).u16(ix & 0xffff).u16(iy & 0xffff).done());
    }

    private boolean sliding;

    private void twoFingers(MotionEvent e) {
        float d = dist(e);
        PointF m = mid(e);
        // a gesture is a scroll or a zoom, whichever shows first: once scrolling, the fingers drifting apart a
        // little no longer turns it into a zoom (the picture grew and shrank while scrolling)
        if (!zooming && (!twoMoved || sliding) && Math.abs(d / startDist - 1) > 0.12f) {
            // zoom and slide from here on: starting from where the fingers first touched made the picture jump
            // by everything moved before the pinch was recognised (12% of zoom and the slide so far)
            zooming = true; twoMoved = true;
            startMid = m; startZoom = desk.zoom; startDist = d;
            return;
        }
        if (zooming) {
            desk.zoomAt(startZoom * d / startDist, m.x, m.y);
            desk.panX += m.x - startMid.x; desk.panY += m.y - startMid.y;
            desk.clampPan(); desk.invalidate();
            startMid = m; startZoom = desk.zoom; startDist = d;
            return;
        }
        float dy = m.y - startMid.y, dx = m.x - startMid.x;
        if (!twoMoved && Math.hypot(dx, dy) > slop) {
            twoMoved = true;
            // fingers far apart moving together slide the picture; close together they scroll the PC
            sliding = startDist > Look.dp(this, 150);
            startMid = m;
            return;
        }
        if (!twoMoved) return;
        if (sliding) {
            desk.panX += dx; desk.panY += dy;
            desk.clampPan(); desk.invalidate();
            startMid = m;
            return;
        }
        // two fingers moving together: scroll, like a laptop touchpad (fingers up, page up)
        scrollAcc += dy * 3; scrollAccX += -dx * 3;
        startMid = m;
        int wy = (int) (scrollAcc / 30) * 30, wx = (int) (scrollAccX / 30) * 30;
        if (wy != 0 || wx != 0) {
            scrollAcc -= wy; scrollAccX -= wx;
            post(new Proto.W(Proto.WHEEL).u16(wy & 0xffff).u16(wx & 0xffff).done());
        }
    }

    private static float dist(MotionEvent e) { return (float) Math.hypot(e.getX(0) - e.getX(1), e.getY(0) - e.getY(1)); }
    private static PointF mid(MotionEvent e) { return new PointF((e.getX(0) + e.getX(1)) / 2, (e.getY(0) + e.getY(1)) / 2); }

    // ---------- keyboard ----------
    @Override public void text(String s) {
        boolean any = mods[0] || mods[1] || mods[3];
        if (any && s.length() == 1 && Character.isLetterOrDigit(s.charAt(0)) && s.charAt(0) < 128) {
            key(Character.toUpperCase(s.charAt(0)));
            return;
        }
        post(new Proto.W(Proto.TEXT).str(s).done());
        clearMods();
    }

    /** A key press, with Ctrl / Alt / Shift / Win if they are on. */
    @Override public void key(int vk) {
        for (int i = 0; i < 4; i++) if (mods[i]) post(new Proto.W(Proto.KEY).u16(MOD_VK[i]).u8(1).done());
        post(new Proto.W(Proto.KEY).u16(vk).u8(1).done());
        post(new Proto.W(Proto.KEY).u16(vk).u8(0).done());
        for (int i = 3; i >= 0; i--) if (mods[i]) post(new Proto.W(Proto.KEY).u16(MOD_VK[i]).u8(0).done());
        clearMods();
    }

    private void combo(int... vks) {
        for (int v : vks) post(new Proto.W(Proto.KEY).u16(v).u8(1).done());
        for (int i = vks.length - 1; i >= 0; i--) post(new Proto.W(Proto.KEY).u16(vks[i]).u8(0).done());
    }

    private void clearMods() {
        boolean any = false;
        for (int i = 0; i < 4; i++) { any |= mods[i]; mods[i] = false; }
        if (any) runOnUiThread(this::paintMods);
    }

    private void paintMods() {
        for (int i = 0; i < 4; i++) Look.paint(modBtns[i], mods[i] ? Look.c(0x34508f) : Look.c(0x26304a), mods[i] ? Look.c(0xdbe5ff) : Color.WHITE, 0);
    }

    private void toggleKeyboard() {
        InputMethodManager im = (InputMethodManager) getSystemService(Context.INPUT_METHOD_SERVICE);
        // The answer says what the keyboard really was: a floating keyboard that put itself away (Android 10 does
        // not tell) makes "hide" a no-op, and then it is opened instead, so one tap always does the expected thing.
        android.os.ResultReceiver after = new android.os.ResultReceiver(new android.os.Handler(android.os.Looper.getMainLooper())) {
            @Override protected void onReceiveResult(int code, Bundle data) {
                if (code == InputMethodManager.RESULT_UNCHANGED_HIDDEN) showKeyboard(im);       // it was already away
                else if (code == InputMethodManager.RESULT_UNCHANGED_SHOWN) { im.hideSoftInputFromWindow(keys.getWindowToken(), 0); imeShown = false; paintItems(); }
            }
        };
        if (imeShown) {
            im.hideSoftInputFromWindow(keys.getWindowToken(), 0, after);
            imeShown = false;
        } else {
            keys.reset();
            keys.requestFocus();
            shownAt = SystemClock.uptimeMillis();
            im.showSoftInput(keys, InputMethodManager.SHOW_FORCED, after);
            imeShown = true;   // the Keys row is its own button: not opened with the keyboard
        }
        paintItems();
    }

    private void showKeyboard(InputMethodManager im) {
        keys.reset();
        keys.requestFocus();
        shownAt = SystemClock.uptimeMillis();
        im.showSoftInput(keys, InputMethodManager.SHOW_FORCED);
        imeShown = true;
        paintItems();
    }
    private boolean imeShown, wasTall;
    private long shownAt;

    /** Keeps the Keyboard button in step with the keyboard. Android 11 and newer say whether it shows, floating
     *  ones (Gboard in landscape) too. Older phones only show a docked keyboard taking room, so there only a change
     *  of that counts: a floating keyboard takes no room, and the button keeps what it was told. */
    private void syncIme() {
        boolean open;
        if (Build.VERSION.SDK_INT >= 30) {
            android.view.WindowInsets in = root.getRootWindowInsets();
            if (in == null) return;
            open = in.isVisible(android.view.WindowInsets.Type.ime());
        } else {
            boolean tall = kbHeight() > 0;
            if (tall == wasTall) return;
            wasTall = tall;
            open = tall;
        }
        if (open != imeShown) { imeShown = open; paintItems(); }
    }
    private FrameLayout root;

    /** How much of this window the keyboard covers (0 when the phone already made the window smaller for it). */
    private int coverHeight() {
        Rect r = new Rect();
        root.getWindowVisibleDisplayFrame(r);
        int[] at = new int[2];
        root.getLocationOnScreen(at);
        int kb = at[1] + root.getHeight() - r.bottom;   // from the bottom of this screen's own area (above the navigation bar in portrait)
        return kb < root.getRootView().getHeight() / 7 ? 0 : kb;   // smaller: just the navigation bar
    }

    /** The keyboard's height on the screen (0: closed). Measured against the whole screen, since the phone may
     *  shrink the window for the keyboard: measured against the window, an open keyboard looked closed. */
    private int kbHeight() {
        Rect r = new Rect();
        root.getWindowVisibleDisplayFrame(r);
        android.graphics.Point size = new android.graphics.Point();
        getWindowManager().getDefaultDisplay().getRealSize(size);
        int kb = size.y - r.bottom;
        return kb < size.y / 7 ? 0 : kb;   // smaller: just the navigation bar
    }

    private Button smallKey(String label, View.OnClickListener on) {
        Button b = Look.button(this, label, Look.c(0x26304a), Color.WHITE, 0, on);
        b.setTextSize(14);
        b.setPadding(Look.dp(this, 12), 0, Look.dp(this, 12), 0);
        return b;
    }

    private LinearLayout buildKeyBar() {
        LinearLayout row = new LinearLayout(this);
        final LinearLayout row1 = row;
        int p = Look.dp(this, 6);
        row.setPadding(p, p, p, p);
        String[] modNames = {"Ctrl", "Alt", "Shift", "Win"};
        for (int i = 0; i < 4; i++) {
            final int k = i;
            modBtns[i] = smallKey(modNames[i], v -> { mods[k] = !mods[k]; paintMods(); });
            // Win: a tap holds it for the next key like the others; touch and hold opens Start
            if (i == 3) modBtns[i].setOnLongClickListener(v -> { mods[3] = false; paintMods(); combo(0x5B); return true; });
            row.addView(modBtns[i], Look.lp(this, -2, 40, 0, 0, 0, 6, 0));
        }
        Object[][] list = {
                {"Esc", 0x1B}, {"Tab", 0x09}, {R.drawable.ic_key_left, 0x25}, {R.drawable.ic_key_up, 0x26}, {R.drawable.ic_key_down, 0x28}, {R.drawable.ic_key_right, 0x27}, {"Del", 0x2E},
                {"Home", 0x24}, {"End", 0x23}, {"PgUp", 0x21}, {"PgDn", 0x22}};
        String[] arrowNames = {"Left", "Up", "Right", "Down"};   // VK 0x25 to 0x28
        for (Object[] k : list) {
            final int vk = (Integer) k[1];
            if (k[0] instanceof String) { row.addView(smallKey((String) k[0], v -> key(vk)), Look.lp(this, -2, 40, 0, 0, 0, 6, 0)); continue; }
            // arrows are drawn: some phones' bold font shows the arrow characters as other letters (IJ, ij, ’, ŉ)
            row.addView(Look.icon(this, (Integer) k[0], arrowNames[vk - 0x25], Look.c(0x26304a), Color.WHITE, v -> key(vk)), Look.lp(this, 48, 40, 0, 0, 0, 6, 0));
        }
        LinearLayout row2 = new LinearLayout(this);
        row2.setPadding(p, 0, p, p);
        row = row2;   // the rest: a second line in portrait
        row.addView(smallKey("Ctrl+Alt+Del", v -> post(new Proto.W(Proto.ACTION).u8(1).done())), Look.lp(this, -2, 40, 0, 0, 0, 6, 0));
        row.addView(smallKey("Alt+Tab", v -> combo(0x12, 0x09)), Look.lp(this, -2, 40, 0, 0, 0, 6, 0));
        row.addView(smallKey("Win+D", v -> combo(0x5B, 0x44)), Look.lp(this, -2, 40, 0, 0, 0, 6, 0));
        row.addView(smallKey("Copy", v -> combo(0x11, 0x43)), Look.lp(this, -2, 40, 0, 0, 0, 6, 0));
        row.addView(smallKey("Paste", v -> combo(0x11, 0x56)), Look.lp(this, -2, 40, 0, 0, 0, 6, 0));
        row.addView(smallKey("Undo", v -> combo(0x11, 0x5A)), Look.lp(this, -2, 40, 0, 0, 0, 6, 0));
        for (int f = 1; f <= 12; f++) { final int vk = 0x6F + f; row.addView(smallKey("F" + f, v -> key(vk)), Look.lp(this, -2, 40, 0, 0, 0, 6, 0)); }
        row.addView(smallKey("PrtSc", v -> key(0x2C)), Look.lp(this, -2, 40, 0, 0, 0, 6, 0));
        keysB = row2;
        keysLine = new LinearLayout(this);
        keysLine.addView(row1);
        HorizontalScrollView hs = new HorizontalScrollView(this);
        hs.setHorizontalScrollBarEnabled(false);
        hs.addView(keysLine);
        keysScrollB = new HorizontalScrollView(this);
        keysScrollB.setHorizontalScrollBarEnabled(false);
        LinearLayout wrap = new LinearLayout(this);
        wrap.setOrientation(LinearLayout.VERTICAL);
        wrap.setBackgroundColor(Look.c(0x111827));
        wrap.addView(hs, new LinearLayout.LayoutParams(-1, -2));
        wrap.addView(keysScrollB, new LinearLayout.LayoutParams(-1, -2));
        keysLines(false);
        paintModsLater = true;
        return wrap;
    }
    private LinearLayout keysLine, keysB;
    private HorizontalScrollView keysScrollB;

    /** Two lines of keys in portrait with the keyboard away (there is room below the picture), else one line. */
    private void keysLines(boolean two) {
        if (keysB == null) return;
        ViewGroup want = two ? keysScrollB : keysLine;
        if (keysB.getParent() != want) {
            if (keysB.getParent() != null) ((ViewGroup) keysB.getParent()).removeView(keysB);
            want.addView(keysB);
            int p = Look.dp(this, 6);
            keysB.setPadding(two ? p : 0, two ? 0 : p, p, p);
        }
        keysScrollB.setVisibility(two ? View.VISIBLE : View.GONE);
    }
    private boolean paintModsLater;

    // ---------- menu ----------
    private Button kbBtn, keysBtn, landBtn;
    private boolean privacy;

    private LinearLayout buildPanel() {
        LinearLayout p = new LinearLayout(this);
        p.setOrientation(LinearLayout.VERTICAL);
        p.setBackgroundColor(0xE6111827);
        int g = Look.dp(this, 10);
        p.setPadding(0, g, 0, g);
        LinearLayout top = new LinearLayout(this);
        top.setGravity(Gravity.CENTER_VERTICAL);
        info = Look.text(this, "", 13, false, Look.c(0xb8c4e0));
        top.addView(info, Look.lp(this, 0, -2, 1, 14, 0, 8, 0));
        // tucks the menu away again
        top.addView(Look.icon(this, R.drawable.ic_up, "Hide the menu", 0, Color.WHITE, v -> togglePanel()), Look.lp(this, 40, 40, 0, 0, 0, 8, 0));
        p.addView(top, Look.lp(this, -1, -2, 0, 0, 0, 0, 6));
        LinearLayout row = new LinearLayout(this);
        row.setPadding(g, 0, g, 0);
        kbBtn = item("Keyboard", v -> toggleKeyboard());
        row.addView(kbBtn);
        keysBtn = item("Keys", v -> { keyBar.setVisibility(keyBar.getVisibility() == View.VISIBLE ? View.GONE : View.VISIBLE); paintItems(); });
        row.addView(keysBtn);
        modeBtn = item(touchpad ? "Mode: Touchpad" : "Mode: Touch", v -> setMode(!touchpad));
        row.addView(modeBtn);
        landBtn = item("Landscape", v -> setLandscape(!landscape()));
        row.addView(landBtn);
        screenBtn = item("Screen 1", v -> {
            monitor = (monitor + 1) % Math.max(1, monitors);
            desk.zoom = 1; desk.panX = desk.panY = 0;
            post(new Proto.W(Proto.SETTINGS).u8(quality()).u16(1920).u8(monitor).done());
        });
        screenBtn.setVisibility(View.GONE);
        row.addView(screenBtn);
        row.addView(item("Fit to screen", v -> { desk.zoom = 1; desk.panX = desk.panY = 0; desk.invalidate(); }));
        row.addView(item("Send a file", v -> pickFile()));
        // used now and then: Sound, screen direction, picture quality and the help are in Settings (main screen)
        row.addView(item("Disconnect", v -> finish()));
        HorizontalScrollView hs = new HorizontalScrollView(this);
        hs.setHorizontalScrollBarEnabled(false);
        hs.addView(row);
        p.addView(hs, new LinearLayout.LayoutParams(-1, -2));
        return p;
    }

    private Button item(String label, View.OnClickListener on) {
        Button b = Look.button(this, label, Look.c(0x26304a), Color.WHITE, 0, on);
        b.setTextSize(15);
        b.setLayoutParams(Look.lp(this, -2, 44, 0, 0, 0, 8, 0));
        return b;
    }

    /** Buttons that are on look on (keyboard open, keys shown, landscape, sound). */
    private LinearLayout col;

    /** The Keys row sits just above the keyboard, a little higher than the keyboard's own measure: Gboard's top
     *  strip (GIF, clipboard, mic) is not counted in it and covered the row. A floating keyboard takes no room. */
    private void placeKeys() {
        if (keyBar == null) return;
        LinearLayout.LayoutParams lp = (LinearLayout.LayoutParams) keyBar.getLayoutParams();
        boolean portrait = getResources().getConfiguration().orientation == android.content.res.Configuration.ORIENTATION_PORTRAIT;
        // only in portrait does Gboard leave its top strip out of the measure; in landscape it counts it
        int m = portrait && imeShown && coverHeight() > 0 ? Look.dp(this, 48) : 0;
        keysLines(!imeShown && portrait);
        if (lp.bottomMargin != m) { lp.bottomMargin = m; keyBar.setLayoutParams(lp); }
    }

    private void paintItems() {
        placeKeys();
        if (kbBtn == null) return;
        Object[][] on = {{kbBtn, imeShown}, {keysBtn, keyBar.getVisibility() == View.VISIBLE}, {landBtn, landscape()}};
        for (Object[] o : on) {
            boolean b = (Boolean) o[1];
            Look.paint((Button) o[0], b ? Look.c(0x34508f) : Look.c(0x26304a), b ? Look.c(0xdbe5ff) : Color.WHITE, 0);
        }
    }

    private void togglePanel() {
        boolean show = panel.getVisibility() != View.VISIBLE;
        panel.setVisibility(show ? View.VISIBLE : View.GONE);
        handle.setVisibility(show ? View.GONE : View.VISIBLE);
        if (show) {
            syncIme();
            showInfo(); paintItems();
        }
        if (paintModsLater) { paintModsLater = false; paintMods(); }
    }

    private boolean landscape() { return Store.prefs.getBoolean("landscape", false); }



    private void showInfo() {
        if (info == null) return;
        info.setText(pc.name + (ch != null ? "  ·  " + how + (lagMs >= 0 ? "  ·  " + lagMs + " ms" : "") : ""));
    }

    private void setMode(boolean pad) {
        touchpad = pad;
        Store.prefs.edit().putString("mode", pad ? "touchpad" : "touch").apply();
        modeBtn.setText(pad ? "Mode: Touchpad" : "Mode: Touch");
        showInfo();
        Store.say(pad ? "Touchpad: slide to move the pointer, tap to click" : "Touch: tap where you want to click");
    }


    /** Sideways or turning with the phone; also kept as the Screen direction setting. */
    private void setLandscape(boolean on) {
        Store.prefs.edit().putBoolean("landscape", on).apply();
        setRequestedOrientation(on ? android.content.pm.ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE : android.content.pm.ActivityInfo.SCREEN_ORIENTATION_FULL_USER);
        paintItems();
    }

    // ---------- sound ----------
    private boolean sound() { return Store.prefs.getBoolean("sound", false); }


    // ---------- files to the PC ----------
    private static final int PICK = 7;

    private void pickFile() {
        Intent i = new Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE).setType("*/*").putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true);
        try { picking = true; startActivityForResult(i, PICK); } catch (Exception e) { picking = false; Store.say("No file picker on this phone"); }
    }

    @Override protected void onActivityResult(int req, int res, Intent data) {
        super.onActivityResult(req, res, data);
        if (req == PICK) picking = false;
        if (req != PICK || res != RESULT_OK || data == null) return;
        final List<Uri> files = new ArrayList<>();
        if (data.getClipData() != null) for (int i = 0; i < data.getClipData().getItemCount(); i++) files.add(data.getClipData().getItemAt(i).getUri());
        else if (data.getData() != null) files.add(data.getData());
        new Thread(() -> { for (Uri u : files) sendFile(u); }).start();
    }

    private static int fileNo;

    /** Sends one file in pieces; the PC puts it in Downloads and says so. */
    private void sendFile(Uri u) {
        String name = "file"; long size = -1;
        try (Cursor c = getContentResolver().query(u, null, null, null, null)) {
            if (c != null && c.moveToFirst()) {
                int n = c.getColumnIndex(OpenableColumns.DISPLAY_NAME), s = c.getColumnIndex(OpenableColumns.SIZE);
                if (n >= 0) name = c.getString(n);
                if (s >= 0 && !c.isNull(s)) size = c.getLong(s);
            }
        } catch (Exception ignored) { }
        int id = ++fileNo;
        final String shown = name;
        Store.say("Sending " + shown + " to " + pc.name + "…");
        for (int i = 0; i < 150 && ch == null && running; i++) SystemClock.sleep(100);   // connecting again
        try (InputStream in = getContentResolver().openInputStream(u)) {
            if (in == null || ch == null) throw new Exception();
            send(new Proto.W(Proto.FILE_BEGIN).u32(id).u64(size).str(name).done());
            byte[] buf = new byte[48 * 1024];
            int r;
            while ((r = in.read(buf)) > 0) {
                if (ch == null) throw new Exception();
                Proto.W w = new Proto.W(Proto.FILE_DATA).u32(id);
                w.b.write(buf, 0, r);
                send(w.done());
            }
            send(new Proto.W(Proto.FILE_END).u32(id).done());
        } catch (Exception e) {
            Store.say("Could not send " + shown);
        }
    }

    /** Text copied on the phone goes to the PC's clipboard (when the phone lets the app read it: in front). */
    private void phoneClip() {
        if (!"on".equals(Store.prefs.getString("clipS", "on")) || ch == null || clipboard == null) return;
        try {
            ClipData c = clipboard.getPrimaryClip();
            if (c == null || c.getItemCount() == 0) return;
            CharSequence t = c.getItemAt(0).coerceToText(this);
            if (t == null) return;
            String s = t.toString();
            if (s.isEmpty() || s.equals(lastClip) || s.length() > 200000) return;
            lastClip = s;
            post(new Proto.W(Proto.CLIP_FROM_PHONE).str(s).done());
        } catch (Exception ignored) { }
    }

    @Override protected void onDestroy() { out.shutdownNow(); super.onDestroy(); }
}
