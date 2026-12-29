package com.pocketdesk.app;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Matrix;
import android.graphics.Paint;
import android.graphics.PointF;
import android.graphics.RectF;
import android.view.View;

/** Draws the PC's screen, zoomed and moved as the user likes, with the PC's mouse pointer on top. */
final class DeskView extends View {
    final Object lock = new Object();
    private Bitmap frame;
    private Canvas frameCanvas;
    int fw, fh, sw = 1, sh = 1;          // picture size, and the PC screen's real size
    float zoom = 1, panX, panY;          // zoom 1 = the whole screen fits
    int curX = -1, curY = -1;             // pointer, in picture pixels
    boolean curShown;
    long localMoveAt;                    // the finger moved the pointer here: the PC's slightly older position waits
    private Bitmap cursor;
    private int hotX, hotY;
    private final Paint smooth = new Paint(Paint.FILTER_BITMAP_FLAG | Paint.ANTI_ALIAS_FLAG);
    private final Paint arrow = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Matrix m = new Matrix();

    DeskView(Context c) { super(c); setBackgroundColor(Color.BLACK); }

    /** A new picture size: starts black until the first frame. */
    void setup(int screenW, int screenH, int w, int h) {
        synchronized (lock) {
            sw = screenW; sh = screenH;
            if (frame == null || frame.getWidth() != w || frame.getHeight() != h) {
                if (frame != null) frame.recycle();
                frame = Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888);
                frame.eraseColor(Color.BLACK);
                frameCanvas = new Canvas(frame);
            }
            fw = w; fh = h;
        }
        postInvalidate();
    }

    /** Draws one changed part (a JPEG) into the picture. Runs on the connection's thread. */
    void paint(byte[] data, int off, int len, int x, int y) {
        BitmapFactory.Options o = new BitmapFactory.Options();
        o.inPreferredConfig = Bitmap.Config.ARGB_8888;
        Bitmap b = BitmapFactory.decodeByteArray(data, off, len, o);
        if (b == null) return;
        synchronized (lock) { if (frameCanvas != null) frameCanvas.drawBitmap(b, x, y, null); }
        b.recycle();
    }

    void setCursor(byte[] png, int off, int len, int hx, int hy) {
        Bitmap b = BitmapFactory.decodeByteArray(png, off, len);
        synchronized (lock) { cursor = b; hotX = hx; hotY = hy; }
        postInvalidate();
    }

    boolean ready() { return fw > 0; }

    // ---------- where things are ----------
    float base() { return fw == 0 ? 1 : Math.min(getWidth() / (float) fw, getHeight() / (float) fh); }
    float scale() { return base() * zoom; }

    RectF place() {
        float s = scale(), w = fw * s, h = fh * s;
        float x = (getWidth() - w) / 2 + panX, y = (getHeight() - h) / 2 + panY;
        return new RectF(x, y, x + w, y + h);
    }

    /** Keeps the picture on the screen: no empty strips while zoomed in. */
    void clampPan() {
        float s = scale(), w = fw * s, h = fh * s;
        float mx = Math.max(0, (w - getWidth()) / 2), my = Math.max(0, (h - getHeight()) / 2);
        panX = Math.max(-mx, Math.min(mx, panX));
        panY = Math.max(-my, Math.min(my, panY));
    }

    PointF toFrame(float x, float y) {
        RectF r = place(); float s = scale();
        return new PointF(Math.max(0, Math.min(fw - 1, (x - r.left) / s)), Math.max(0, Math.min(fh - 1, (y - r.top) / s)));
    }

    PointF toView(float fx, float fy) { RectF r = place(); float s = scale(); return new PointF(r.left + fx * s, r.top + fy * s); }

    /** Zooms around a point of the view. */
    void zoomAt(float newZoom, float vx, float vy) {
        PointF f = toFrame(vx, vy);
        zoom = Math.max(1, Math.min(6, newZoom));
        PointF after = toView(f.x, f.y);
        panX += vx - after.x; panY += vy - after.y;
        clampPan();
        invalidate();
    }

    /** While zoomed in, moves the view so the pointer stays in sight. */
    void follow() {
        if (zoom <= 1.01f || curX < 0) return;
        PointF p = toView(curX, curY);
        // the picture starts to slide when the pointer comes within a quarter of the edge (was 12%), so what
        // lies ahead of the pointer stays in sight
        float margin = getWidth() * 0.25f;
        if (p.x < margin) panX += margin - p.x; else if (p.x > getWidth() - margin) panX -= p.x - (getWidth() - margin);
        float my = getHeight() * 0.25f;
        if (p.y < my) panY += my - p.y; else if (p.y > getHeight() - my) panY -= p.y - (getHeight() - my);
        clampPan();
    }

    @Override protected void onSizeChanged(int w, int h, int ow, int oh) { clampPan(); }

    @Override protected void onDraw(Canvas c) {
        synchronized (lock) {
            if (frame == null) return;
            RectF r = place();
            m.reset();
            m.postScale(scale(), scale());
            m.postTranslate(r.left, r.top);
            c.drawBitmap(frame, m, smooth);
            if (curShown && curX >= 0) {
                PointF p = toView(curX, curY);
                // the PC's pointer, at least as big as a finger can follow
                // the PC's own size on the phone, but kept between a small and a finger-sized pointer
                float dp = getResources().getDisplayMetrics().density;
                float k = Math.max(dp * 0.42f, Math.min(dp * 0.62f, scale() * fw / (float) sw));
                if (cursor != null) {
                    RectF d = new RectF(p.x - hotX * k, p.y - hotY * k, p.x + (cursor.getWidth() - hotX) * k, p.y + (cursor.getHeight() - hotY) * k);
                    c.drawBitmap(cursor, null, d, smooth);
                } else {
                    float a = 18 * getResources().getDisplayMetrics().density;
                    android.graphics.Path t = new android.graphics.Path();
                    t.moveTo(p.x, p.y); t.lineTo(p.x, p.y + a); t.lineTo(p.x + a * 0.3f, p.y + a * 0.72f); t.lineTo(p.x + a * 0.68f, p.y + a * 0.7f); t.close();
                    arrow.setStyle(Paint.Style.FILL); arrow.setColor(Color.WHITE); c.drawPath(t, arrow);
                    arrow.setStyle(Paint.Style.STROKE); arrow.setStrokeWidth(2); arrow.setColor(Color.BLACK); c.drawPath(t, arrow);
                }
            }
        }
    }
}
