package com.pocketdesk.app;

import android.app.Activity;
import android.app.AlertDialog;
import android.os.Bundle;
import android.view.Gravity;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

public class SettingsActivity extends Activity {
    private LinearLayout col;

    @Override protected void onCreate(Bundle b) {
        Look.apply(this);
        super.onCreate(b);
        col = new LinearLayout(this);
        col.setOrientation(LinearLayout.VERTICAL);
        ScrollView s = new ScrollView(this);
        s.setBackgroundColor(Look.bg);
        s.setClipToPadding(false);
        s.addView(col);
        setContentView(s);
        int g = Look.dp(this, 16);
        col.setPadding(g, 0, g, g);
        Look.edges(this, s, false, (t, bot) -> s.setPadding(0, t, 0, bot));
        build();
    }

    private void build() {
        col.removeAllViews();
        LinearLayout head = new LinearLayout(this);
        head.setGravity(Gravity.CENTER_VERTICAL);
        head.addView(Look.icon(this, R.drawable.ic_back, "Back", 0, Look.ink, v -> finish()), Look.lp(this, 48, 48, 0, -8, 0, 6, 0));
        head.addView(Look.text(this, "Settings", 24, true, Look.ink));
        col.addView(head, Look.lp(this, -1, -2, 0, 0, 10, 0, 12));

        choice("Theme", "theme", new String[]{"system", "light", "dark"}, new String[]{"System", "Light", "Dark"}, true);
        choice("Starts in", "mode", new String[]{"touch", "touchpad"}, new String[]{"Touch", "Touchpad"}, false);
        choice("Share the clipboard", "clipS", new String[]{"on", "off"}, new String[]{"On", "Off"}, false);
        choice("Picture quality", "quality", new String[]{"auto", "high", "balanced", "low"}, new String[]{"Auto", "High", "Medium", "Low"}, false);
        flag("Sound from the PC", "sound", false, "Off", "On");
        flag("Screen direction", "landscape", false, "Turns with phone", "Always sideways");
        flag("Full screen in portrait", "fullPortrait", false, "Off", "On");
        flag("Privacy screen on the PC", "privacy", false, "Off", "On when connected");

        LinearLayout g = group();
        g.addView(Look.text(this, "Away from home", 16, true, Look.ink), Look.lp(this, -1, -2, 0, 0, 6, 0, 0));
        TextView t = Look.text(this, "Install Tailscale on the PC and on this phone, signed in to the same account. PocketDesk then connects from anywhere, with nothing else to set up.", 15, false, Look.sub);
        t.setLineSpacing(0, 1.15f);
        g.addView(t, Look.lp(this, -1, -2, 0, 0, 6, 0, 8));

        Button howTo = Look.button(this, "How to use PocketDesk", Look.card, Look.main, 0, v -> help(this));
        col.addView(howTo, Look.lp(this, -1, 52, 0, 0, 0, 0, 12));
        Button about = Look.button(this, "About PocketDesk", Look.card, Look.main, 0, v -> About.show(this));
        col.addView(about, Look.lp(this, -1, 52, 0, 0, 0, 0, 0));
    }

    private LinearLayout group() {
        LinearLayout group = new LinearLayout(this);
        group.setOrientation(LinearLayout.VERTICAL);
        group.setBackground(Look.box(this, Look.card, 0, 24));
        int p = Look.dp(this, 18);
        group.setPadding(p, Look.dp(this, 8), p, Look.dp(this, 10));
        col.addView(group, Look.lp(this, -1, -2, 0, 0, 0, 0, 12));
        return group;
    }

    private void choice(String title, String key, String[] values, String[] names, boolean restart) {
        LinearLayout g = group();
        g.addView(Look.text(this, title, 16, true, Look.ink), Look.lp(this, -1, -2, 0, 0, 6, 0, 8));
        LinearLayout row = new LinearLayout(this);
        String cur = Store.prefs.getString(key, values[0]);
        for (int i = 0; i < values.length; i++) {
            final String v = values[i];
            boolean on = v.equals(cur);
            Button b = Look.button(this, names[i], on ? Look.fill : Look.bg, on ? Look.onFill : Look.ink, 0, x -> {
                Store.prefs.edit().putString(key, v).apply();
                if (restart) recreate(); else build();
            });
            b.setTextSize(14);
            b.setSingleLine(true);   // "Medium" broke onto two lines on narrow phones
            b.setPadding(Look.dp(this, 2), 0, Look.dp(this, 2), 0);
            row.addView(b, Look.lp(this, 0, 44, 1, 0, 0, i < values.length - 1 ? 6 : 0, 0));
        }
        g.addView(row);
    }

    /** An on/off setting kept as a boolean. */
    private void flag(String title, String key, boolean def, String offName, String onName) {
        LinearLayout g = group();
        g.addView(Look.text(this, title, 16, true, Look.ink), Look.lp(this, -1, -2, 0, 0, 6, 0, 8));
        LinearLayout row = new LinearLayout(this);
        boolean cur = Store.prefs.getBoolean(key, def);
        for (int i = 0; i < 2; i++) {
            final boolean v = i == 1;
            boolean on = v == cur;
            Button b = Look.button(this, v ? onName : offName, on ? Look.fill : Look.bg, on ? Look.onFill : Look.ink, 0, x -> {
                Store.prefs.edit().putBoolean(key, v).apply();
                build();
            });
            b.setTextSize(14);
            b.setSingleLine(true);
            b.setPadding(Look.dp(this, 2), 0, Look.dp(this, 2), 0);
            row.addView(b, Look.lp(this, 0, 44, 1, 0, 0, i == 0 ? 6 : 0, 0));
        }
        g.addView(row);
    }

    static void help(Activity a) {
        new AlertDialog.Builder(a).setTitle("Using PocketDesk").setMessage(
                "Touch mode\n• Tap: click there\n• Touch and hold: right-click\n• Touch, hold, then move: drag (select text, move windows)\n• Slide one finger: move the pointer\n\n"
                + "Touchpad mode\n• Slide: move the pointer\n• Tap: click\n• Tap, then touch again and move: drag\n\n"
                + "Both\n• Two fingers close together, up or down: scroll\n• Two fingers far apart, moved together: slide the zoomed picture\n• Two-finger tap: right-click\n• Pinch: zoom in and out\n• Keyboard and Keys: type, and Ctrl, Alt, Win, arrows, F-keys, Ctrl+Alt+Del\n• Win: tap it, then a key, for Win+R, Win+E …; touch and hold it to open Start\n• Text you copy on the phone or the PC can be pasted on the other\n\n"
                + "Menu (the tab at the top)\n• Mode: touch or touchpad\n• Fit to screen: the whole screen again after zooming\n• Landscape: keep the screen sideways\n• Send a file: into Downloads on the PC\n\nSettings (on the first screen): sound, screen direction, picture quality, and the privacy screen (the PC's monitors are covered while you use it from here)\n• The tab can be slid left or right")
                .setPositiveButton("OK", null).show();
    }
}
