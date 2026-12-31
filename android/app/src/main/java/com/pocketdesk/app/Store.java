package com.pocketdesk.app;

import android.content.Context;
import android.content.SharedPreferences;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.util.Base64;
import android.widget.Toast;
import java.security.SecureRandom;
import java.util.ArrayList;
import java.util.List;
import org.json.JSONArray;
import org.json.JSONObject;

/** This phone's id, the paired PCs and the settings. */
final class Store {
    static final class Pc {
        String id = "", name = "", key = "";   // key: base64, from the PC when it was paired
        List<String> addrs = new ArrayList<>();
        int port = 47290;
        long last;
        byte[] keyBytes() { return Base64.decode(key, Base64.NO_WRAP); }
    }

    static Context app;
    static SharedPreferences prefs;
    static final List<Pc> pcs = new ArrayList<>();
    static final Handler main = new Handler(Looper.getMainLooper());

    static void init(Context c) {
        if (app != null) return;
        app = c.getApplicationContext();
        prefs = app.getSharedPreferences("pocketdesk", Context.MODE_PRIVATE);
        if (prefs.getString("device", "").isEmpty()) {
            byte[] b = new byte[16]; new SecureRandom().nextBytes(b);
            prefs.edit().putString("device", Base64.encodeToString(b, Base64.NO_WRAP)).apply();
        }
        load();
    }

    static byte[] deviceId() { return Base64.decode(prefs.getString("device", ""), Base64.NO_WRAP); }
    /** The phone's own name (Settings > About phone, e.g. "Infinix HOT 10"), else brand and model. The maker's
     *  full company name ("INFINIX MOBILITY LIMITED") is left out: it made the name far too long. */
    static String phoneName() {
        String n = null;
        try { n = android.provider.Settings.Global.getString(app.getContentResolver(), "device_name"); } catch (Exception ignored) { }
        if (n == null || n.trim().isEmpty()) {
            String m = Build.MODEL == null ? "Phone" : Build.MODEL.trim();
            String b = Build.BRAND == null || Build.BRAND.trim().isEmpty() ? (Build.MANUFACTURER == null ? "" : Build.MANUFACTURER) : Build.BRAND;
            b = b.trim().split("\\s+")[0];   // first word only
            if (!b.isEmpty() && !m.toLowerCase().startsWith(b.toLowerCase())) m = Character.toUpperCase(b.charAt(0)) + b.substring(1).toLowerCase() + " " + m;
            n = m;
        }
        n = n.trim();
        return n.length() > 32 ? n.substring(0, 32).trim() : n;
    }

    static void load() {
        pcs.clear();
        try {
            JSONArray a = new JSONArray(prefs.getString("pcs", "[]"));
            for (int i = 0; i < a.length(); i++) {
                JSONObject o = a.getJSONObject(i);
                Pc p = new Pc();
                p.id = o.getString("id"); p.name = o.getString("name"); p.key = o.getString("key");
                p.port = o.optInt("port", 47290); p.last = o.optLong("last", 0);
                JSONArray ad = o.optJSONArray("addrs");
                if (ad != null) for (int k = 0; k < ad.length(); k++) p.addrs.add(ad.getString(k));
                pcs.add(p);
            }
        } catch (Exception ignored) { }
    }

    static void save() {
        JSONArray a = new JSONArray();
        try {
            for (Pc p : pcs) {
                JSONObject o = new JSONObject();
                o.put("id", p.id); o.put("name", p.name); o.put("key", p.key); o.put("port", p.port); o.put("last", p.last);
                JSONArray ad = new JSONArray(); for (String s : p.addrs) ad.put(s);
                o.put("addrs", ad);
                a.put(o);
            }
        } catch (Exception ignored) { }
        prefs.edit().putString("pcs", a.toString()).apply();
    }

    static Pc find(String id) { for (Pc p : pcs) if (p.id.equals(id)) return p; return null; }

    /** Puts an address first (the one that worked last), keeping at most eight. */
    static void remember(Pc p, String addr) {
        p.addrs.remove(addr);
        p.addrs.add(0, addr);
        while (p.addrs.size() > 8) p.addrs.remove(p.addrs.size() - 1);
    }

    /** Adds addresses the PC says it has (after those that worked), keeping at most eight. */
    static void learn(Pc p, String[] addrs) {
        for (String a : addrs) {
            if (a.isEmpty() || p.addrs.contains(a)) continue;
            // a Tailscale address goes near the front, so trimming to eight never drops it
            if (a.startsWith("100.")) p.addrs.add(Math.min(1, p.addrs.size()), a); else p.addrs.add(a);
        }
        while (p.addrs.size() > 8) p.addrs.remove(p.addrs.size() - 1);
    }

    static void say(String s) { main.post(() -> Toast.makeText(app, s, Toast.LENGTH_SHORT).show()); }
}
