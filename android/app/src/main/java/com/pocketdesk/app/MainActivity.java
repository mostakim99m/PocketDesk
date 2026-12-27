package com.pocketdesk.app;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.Intent;
import android.os.Bundle;
import android.text.InputType;
import android.view.Gravity;
import android.widget.EditText;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

/** The paired PCs: tap one to see and control it. */
public class MainActivity extends Activity {
    private LinearLayout rows;
    private String theme;

    @Override protected void onCreate(Bundle b) {
        Look.apply(this);
        super.onCreate(b);
        theme = Store.prefs.getString("theme", "system");
        LinearLayout page = new LinearLayout(this);
        page.setOrientation(LinearLayout.VERTICAL);
        page.setBackgroundColor(Look.bg);

        LinearLayout head = new LinearLayout(this);
        head.setGravity(Gravity.CENTER_VERTICAL);
        head.addView(Look.text(this, "PocketDesk", 24, true, Look.ink), Look.lp(this, 0, -2, 1, 4, 0, 8, 0));
        head.addView(Look.icon(this, R.drawable.ic_settings, "Settings", 0, Look.ink, v -> startActivity(new Intent(this, SettingsActivity.class))), Look.lp(this, 48, 48, 0, 0, 0, 0, 0));
        page.addView(head, Look.lp(this, -1, -2, 0, 16, 12, 8, 4));

        rows = new LinearLayout(this);
        rows.setOrientation(LinearLayout.VERTICAL);
        int g = Look.dp(this, 16);
        rows.setPadding(g, Look.dp(this, 8), g, g);
        ScrollView s = new ScrollView(this);
        s.addView(rows);
        page.addView(s, Look.lp(this, -1, 0, 1, 0, 0, 0, 0));
        page.addView(Look.button(this, "Add a PC", Look.fill, Look.onFill, 0, v -> startActivity(new Intent(this, PairActivity.class))), Look.lp(this, -1, 54, 0, 16, 4, 16, 16));

        setContentView(page);
        Look.edges(this, page, false, (t, bot) -> page.setPadding(0, t, 0, bot));
    }

    @Override protected void onResume() {
        super.onResume();
        if (!theme.equals(Store.prefs.getString("theme", "system"))) { recreate(); return; }
        fill();
        if (!Store.pcs.isEmpty()) About.firstRun(this);
    }

    private void fill() {
        rows.removeAllViews();
        if (Store.pcs.isEmpty()) {
            LinearLayout box = card();
            box.addView(Look.text(this, "No PC yet", 20, true, Look.ink));
            TextView t = Look.text(this, "1. Install PocketDesk on your Windows PC and open it.\n2. On the PC, click Add a phone.\n3. Here, tap Add a PC and scan the code.\n\nAway from home? Install Tailscale on both, signed in to the same account.", 15, false, Look.sub);
            t.setLineSpacing(0, 1.2f);
            box.addView(t, Look.lp(this, -1, -2, 0, 0, 8, 0, 0));
            rows.addView(box, Look.lp(this, -1, -2, 0, 0, 0, 0, 0));
            return;
        }
        for (Store.Pc p : Store.pcs) {
            LinearLayout box = card();
            box.setOrientation(LinearLayout.HORIZONTAL);
            box.setGravity(Gravity.CENTER_VERTICAL);
            ImageView ic = new ImageView(this);
            ic.setImageResource(R.drawable.ic_pc);
            ic.setColorFilter(Look.main);
            box.addView(ic, Look.lp(this, 36, 36, 0, 0, 0, 14, 0));
            LinearLayout names = new LinearLayout(this);
            names.setOrientation(LinearLayout.VERTICAL);
            names.addView(Look.text(this, p.name, 18, true, Look.ink));
            names.addView(Look.text(this, p.last > 0 ? "Last used " + Look.ago(p.last) : "Tap to connect", 14, false, Look.sub));
            box.addView(names, Look.lp(this, 0, -2, 1, 0, 0, 0, 0));
            box.setOnClickListener(v -> startActivity(new Intent(this, ViewerActivity.class).putExtra("pc", p.id)));
            box.setOnLongClickListener(v -> { options(p); return true; });
            rows.addView(box, Look.lp(this, -1, -2, 0, 0, 0, 0, 10));
        }
        TextView hint = Look.text(this, "Touch and hold a PC to rename or remove it.", 13, false, Look.sub);
        hint.setGravity(Gravity.CENTER);
        rows.addView(hint, Look.lp(this, -1, -2, 0, 0, 6, 0, 0));
    }

    private LinearLayout card() {
        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setBackground(Look.box(this, Look.card, 0, 22));
        int p = Look.dp(this, 18);
        box.setPadding(p, p, p, p);
        box.setClickable(true);
        // a soft ripple in the card's own shape (the system list selector was orange on some phones)
        android.graphics.drawable.GradientDrawable mask = new android.graphics.drawable.GradientDrawable();
        mask.setCornerRadius(Look.dp(this, 22)); mask.setColor(0xFFFFFFFF);
        box.setForeground(new android.graphics.drawable.RippleDrawable(android.content.res.ColorStateList.valueOf(Look.dark ? 0x22FFFFFF : 0x1A2F5BD3), null, mask));
        return box;
    }

    private void options(Store.Pc p) {
        new AlertDialog.Builder(this).setTitle(p.name).setItems(new String[]{"Rename", "Remove"}, (d, w) -> {
            if (w == 0) {
                EditText e = new EditText(this);
                e.setText(p.name); e.setSingleLine(true); e.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_CAP_WORDS);
                new AlertDialog.Builder(this).setTitle("Rename").setView(e).setPositiveButton("Save", (x, y) -> {
                    String n = e.getText().toString().trim();
                    if (!n.isEmpty()) { p.name = n; Store.save(); fill(); }
                }).setNegativeButton("Cancel", null).show();
            } else {
                new AlertDialog.Builder(this).setTitle("Remove " + p.name + "?").setMessage("To use it again, add it again with the code on the PC.")
                        .setPositiveButton("Remove", (x, y) -> { Store.pcs.remove(p); Store.save(); fill(); }).setNegativeButton("Cancel", null).show();
            }
        }).show();
    }
}
