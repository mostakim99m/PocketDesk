package com.pocketdesk.app;

import android.app.Activity;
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

        LinearLayout g = group();
        g.addView(Look.text(this, "Away from home", 16, true, Look.ink), Look.lp(this, -1, -2, 0, 0, 6, 0, 0));
        TextView t = Look.text(this, "Install Tailscale on the PC and on this phone, signed in to the same account. PocketDesk then connects from anywhere, with nothing else to set up.", 15, false, Look.sub);
        t.setLineSpacing(0, 1.15f);
        g.addView(t, Look.lp(this, -1, -2, 0, 0, 6, 0, 8));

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
            Button b = Look.button(this, names[i], on ? Look.main : Look.bg, on ? Look.on : Look.ink, 0, x -> {
                Store.prefs.edit().putString(key, v).apply();
                if (restart) recreate(); else build();
            });
            b.setTextSize(14);
            row.addView(b, Look.lp(this, 0, 44, 1, 0, 0, i < values.length - 1 ? 6 : 0, 0));
        }
        g.addView(row);
    }
}
