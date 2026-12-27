package com.pocketdesk.app;

import android.content.Context;
import android.text.InputType;
import android.view.KeyEvent;
import android.view.View;
import android.view.inputmethod.BaseInputConnection;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.InputConnection;

/**
 * An invisible text box for the phone's keyboard: what is typed goes to the PC as it is typed.
 * Words the keyboard is still forming (Bangla, swipe typing) are corrected on the PC as they change.
 */
final class KeyInput extends View {
    interface Out { void text(String s); void key(int vk); }
    private final Out out;
    private String composing = "";

    KeyInput(Context c, Out o) { super(c); out = o; setFocusable(true); setFocusableInTouchMode(true); }

    @Override public boolean onCheckIsTextEditor() { return true; }

    static int vkOf(int code) {
        switch (code) {
            case KeyEvent.KEYCODE_DEL: return 0x08;
            case KeyEvent.KEYCODE_FORWARD_DEL: return 0x2E;
            case KeyEvent.KEYCODE_ENTER: case KeyEvent.KEYCODE_NUMPAD_ENTER: return 0x0D;
            case KeyEvent.KEYCODE_TAB: return 0x09;
            case KeyEvent.KEYCODE_ESCAPE: return 0x1B;
            case KeyEvent.KEYCODE_DPAD_LEFT: return 0x25;
            case KeyEvent.KEYCODE_DPAD_UP: return 0x26;
            case KeyEvent.KEYCODE_DPAD_RIGHT: return 0x27;
            case KeyEvent.KEYCODE_DPAD_DOWN: return 0x28;
            case KeyEvent.KEYCODE_MOVE_HOME: return 0x24;
            case KeyEvent.KEYCODE_MOVE_END: return 0x23;
            case KeyEvent.KEYCODE_PAGE_UP: return 0x21;
            case KeyEvent.KEYCODE_PAGE_DOWN: return 0x22;
        }
        return 0;
    }

    private void change(String from, String to) {
        int same = 0;
        while (same < from.length() && same < to.length() && from.charAt(same) == to.charAt(same)) same++;
        for (int i = same; i < from.length(); i++) out.key(0x08);
        if (same < to.length()) out.text(to.substring(same));
    }

    @Override public InputConnection onCreateInputConnection(EditorInfo info) {
        info.inputType = InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS;
        info.imeOptions = EditorInfo.IME_FLAG_NO_EXTRACT_UI | EditorInfo.IME_FLAG_NO_FULLSCREEN | EditorInfo.IME_ACTION_NONE;
        return new BaseInputConnection(this, false) {
            @Override public boolean commitText(CharSequence t, int pos) { change(composing, t.toString()); composing = ""; return true; }
            @Override public boolean setComposingText(CharSequence t, int pos) { change(composing, t.toString()); composing = t.toString(); return true; }
            @Override public boolean finishComposingText() {
                boolean idle = composing.isEmpty();
                composing = "";
                if (idle && onIdle != null) onIdle.run();
                return true;
            }
            @Override public boolean deleteSurroundingText(int before, int after) {
                for (int i = 0; i < before; i++) out.key(0x08);
                for (int i = 0; i < after; i++) out.key(0x2E);
                return true;
            }
            @Override public boolean sendKeyEvent(KeyEvent e) {
                if (e.getAction() != KeyEvent.ACTION_DOWN) return true;
                int vk = vkOf(e.getKeyCode());
                if (vk != 0) { composing = ""; out.key(vk); }
                else if (e.getUnicodeChar() != 0) out.text(String.valueOf((char) e.getUnicodeChar()));
                return true;
            }
            @Override public boolean performEditorAction(int a) { out.key(0x0D); return true; }
        };
    }

    // a hardware keyboard
    @Override public boolean onKeyDown(int code, KeyEvent e) {
        int vk = vkOf(code);
        if (vk != 0) { out.key(vk); return true; }
        int u = e.getUnicodeChar();
        if (u != 0) { out.text(String.valueOf((char) u)); return true; }
        return super.onKeyDown(code, e);
    }

    void reset() { composing = ""; }

    /** Called when the keyboard is put away with the back / down arrow. */
    Runnable onHidden;
    /** finishComposingText with no word under way: on older phones, a sign the keyboard was put away. */
    Runnable onIdle;
    @Override public boolean onKeyPreIme(int code, KeyEvent e) {
        if (code == KeyEvent.KEYCODE_BACK && e.getAction() == KeyEvent.ACTION_UP && onHidden != null) onHidden.run();
        return super.onKeyPreIme(code, e);
    }
}
