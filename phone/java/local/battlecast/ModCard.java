package local.battlecast;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.LinearGradient;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.RadialGradient;
import android.graphics.Rect;
import android.graphics.RectF;
import android.graphics.Shader;
import android.graphics.Typeface;
import android.view.MotionEvent;
import android.view.View;

/** Un mod, dessiné comme une carte : cadre de la couleur de l'élément, image, nom, et un gros ON ou OFF. */
final class ModCard extends View {
    interface Tap {
        void toggle(ModCard card);
        void delete(ModCard card);
    }

    static final Typeface BOLD = Typeface.create("sans-serif-condensed", Typeface.BOLD);
    static final int GOLD = Color.rgb(255, 205, 84), GREEN = Color.rgb(46, 190, 76), RED = Color.rgb(200, 48, 48);

    final ModStore.Mod mod;
    final String element;
    boolean on, busy, enabled = true;
    String note = "";
    private final String line;
    private final Tap tap;
    private Bitmap picture;
    private boolean cut;                    // image détourée : posée entière sur le fond
    private Rect part;                      // sans ses marges transparentes
    private float x, y;
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG);

    ModCard(Context context, ModStore.Mod mod, String element, Tap tap) {
        super(context);
        this.mod = mod;
        this.element = element;
        this.tap = tap;
        on = mod.on;
        String what = ModStore.contents(mod);
        line = (what.equals("1 character") || what.equals("1 card") || what.equals("1 stage")) && element.length() > 0 ? element : what;
        setClickable(true);
        describe();
    }

    void describe() {
        setContentDescription(mod.name + (on ? ", on" : ", off"));
        invalidate();
    }

    void show(Bitmap bitmap) {
        picture = bitmap;
        cut = bitmap.hasAlpha() && Color.alpha(bitmap.getPixel(0, 0)) < 40;
        int w = bitmap.getWidth(), h = bitmap.getHeight(), left = w, top = h, right = 0, bottom = 0;
        if (cut) for (int j = 0; j < h; j += 3) for (int i = 0; i < w; i += 3) if (Color.alpha(bitmap.getPixel(i, j)) > 90) {
            left = Math.min(left, i);
            right = Math.max(right, i + 1);
            top = Math.min(top, j);
            bottom = Math.max(bottom, j + 1);
        }
        part = right > left && bottom > top ? new Rect(left, top, right, bottom) : new Rect(0, 0, w, h);
        invalidate();
    }

    /** Clair et foncé de chaque élément. */
    static int[] colours(String element) {
        if (element.equals("FIRE")) return new int[] {Color.rgb(255, 126, 36), Color.rgb(140, 24, 10)};
        if (element.equals("WATER")) return new int[] {Color.rgb(64, 156, 255), Color.rgb(12, 48, 140)};
        if (element.equals("AIR")) return new int[] {Color.rgb(158, 226, 250), Color.rgb(44, 108, 156)};
        if (element.equals("EARTH")) return new int[] {Color.rgb(206, 148, 80), Color.rgb(92, 54, 22)};
        if (element.equals("LIFE")) return new int[] {Color.rgb(126, 214, 66), Color.rgb(26, 92, 28)};
        if (element.equals("UNDEAD")) return new int[] {Color.rgb(156, 142, 186), Color.rgb(44, 34, 72)};
        if (element.equals("TECH")) return new int[] {Color.rgb(248, 186, 56), Color.rgb(130, 72, 10)};
        if (element.equals("MAGIC")) return new int[] {Color.rgb(196, 98, 250), Color.rgb(74, 18, 130)};
        if (element.equals("DARK")) return new int[] {Color.rgb(112, 100, 140), Color.rgb(16, 12, 28)};
        if (element.equals("LIGHT")) return new int[] {Color.rgb(255, 244, 184), Color.rgb(176, 138, 52)};
        return new int[] {Color.rgb(112, 138, 214), Color.rgb(34, 44, 98)};
    }

    @Override protected void onMeasure(int wide, int high) {
        int w = MeasureSpec.getSize(wide);
        setMeasuredDimension(w, Math.round(w * 1.42f));
    }

    private float fit(String words, float size, float room) {
        paint.setTextSize(size);
        float width = paint.measureText(words);
        if (width > room) paint.setTextSize(size * room / width);
        return paint.getTextSize();
    }

    private void centred(Canvas canvas, String words, float middle, float at, float size, float room, int colour) {
        fit(words, size, room);
        paint.setTextAlign(Paint.Align.CENTER);
        paint.setColor(colour);
        canvas.drawText(words, middle, at - (paint.ascent() + paint.descent()) / 2, paint);
    }

    @Override protected void onDraw(Canvas canvas) {
        float w = getWidth(), h = getHeight(), u = w / 100;
        int[] colour = colours(element);
        paint.setTypeface(BOLD);
        paint.setStyle(Paint.Style.FILL);
        // cadre : bord doré, puis la couleur de l'élément
        RectF box = new RectF(u, u, w - u, h - u);
        paint.setColor(Color.rgb(20, 16, 34));
        canvas.drawRoundRect(box, 7 * u, 7 * u, paint);
        box.inset(1.2f * u, 1.2f * u);
        paint.setShader(new LinearGradient(0, 0, 0, h, new int[] {Color.rgb(255, 232, 150), Color.rgb(176, 116, 32), Color.rgb(240, 196, 96)}, null, Shader.TileMode.CLAMP));
        canvas.drawRoundRect(box, 6 * u, 6 * u, paint);
        box.inset(1.8f * u, 1.8f * u);
        paint.setShader(new LinearGradient(0, 0, 0, h, colour[0], colour[1], Shader.TileMode.CLAMP));
        canvas.drawRoundRect(box, 5 * u, 5 * u, paint);
        paint.setShader(null);
        // image
        RectF inside = new RectF(8 * u, 8 * u, w - 8 * u, h - 44 * u);
        Path shape = new Path();
        shape.addRoundRect(inside, 4 * u, 4 * u, Path.Direction.CW);
        canvas.save();
        canvas.clipPath(shape);
        paint.setShader(new RadialGradient(inside.centerX(), inside.centerY(), inside.height() * .75f, colour[0], colour[1], Shader.TileMode.CLAMP));
        canvas.drawRect(inside, paint);
        paint.setShader(null);
        if (picture != null) {
            float pw = part.width(), ph = part.height();
            float scale = cut ? Math.min(inside.width() / pw, inside.height() / ph) * .98f : Math.max(inside.width() / pw, inside.height() / ph);
            float left = inside.centerX() - (part.left + pw / 2) * scale, top = inside.centerY() - (part.top + ph / 2) * scale;
            canvas.drawBitmap(picture, new Rect(0, 0, picture.getWidth(), picture.getHeight()), new RectF(left, top, left + picture.getWidth() * scale, top + picture.getHeight() * scale), paint);
        } else {
            centred(canvas, mod.name.substring(0, 1).toUpperCase(java.util.Locale.ROOT), inside.centerX(), inside.centerY(), 46 * u, 80 * u, Color.argb(190, 255, 255, 255));
        }
        if (!on || !enabled) canvas.drawColor(Color.argb(165, 10, 12, 26));
        canvas.restore();
        paint.setStyle(Paint.Style.STROKE);
        paint.setStrokeWidth(1.1f * u);
        paint.setColor(Color.argb(200, 20, 16, 34));
        canvas.drawRoundRect(inside, 4 * u, 4 * u, paint);
        paint.setStyle(Paint.Style.FILL);
        // bandeau du nom
        RectF name = new RectF(4 * u, h - 50 * u, w - 4 * u, h - 34 * u);
        paint.setColor(Color.rgb(24, 20, 44));
        canvas.drawRoundRect(name, 3 * u, 3 * u, paint);
        paint.setColor(GOLD);
        canvas.drawRect(name.left + 3 * u, name.top, name.right - 3 * u, name.top + .9f * u, paint);
        canvas.drawRect(name.left + 3 * u, name.bottom - .9f * u, name.right - 3 * u, name.bottom, paint);
        centred(canvas, mod.name.toUpperCase(java.util.Locale.ROOT), w / 2, name.centerY(), 11 * u, name.width() - 6 * u, Color.WHITE);
        centred(canvas, note.length() > 0 ? note : line, w / 2, h - 29 * u, 6.6f * u, w - 14 * u, note.length() > 0 ? Color.rgb(255, 224, 130) : Color.argb(235, 255, 255, 255));
        // ON / OFF
        RectF pill = new RectF(14 * u, h - 24 * u, w - 14 * u, h - 7 * u);
        paint.setColor(Color.rgb(16, 14, 30));
        canvas.drawRoundRect(pill, 9 * u, 9 * u, paint);
        pill.inset(1.2f * u, 1.2f * u);
        paint.setColor(busy ? Color.rgb(110, 110, 125) : !enabled ? Color.rgb(84, 86, 104) : on ? GREEN : RED);
        canvas.drawRoundRect(pill, 8 * u, 8 * u, paint);
        centred(canvas, busy ? "..." : on ? "ON" : "OFF", w / 2, pill.centerY(), 13 * u, 60 * u, Color.WHITE);
        // supprimer
        float cx = w - 13 * u, cy = 13 * u, r = 6.2f * u;
        paint.setColor(Color.argb(215, 20, 16, 34));
        canvas.drawCircle(cx, cy, r, paint);
        paint.setStyle(Paint.Style.STROKE);
        paint.setStrokeWidth(1.5f * u);
        paint.setColor(Color.WHITE);
        canvas.drawLine(cx - 2.4f * u, cy - 2.4f * u, cx + 2.4f * u, cy + 2.4f * u, paint);
        canvas.drawLine(cx - 2.4f * u, cy + 2.4f * u, cx + 2.4f * u, cy - 2.4f * u, paint);
        paint.setStyle(Paint.Style.FILL);
        if (isPressed()) {
            paint.setColor(Color.argb(50, 255, 255, 255));
            canvas.drawRoundRect(box, 5 * u, 5 * u, paint);
        }
    }

    @Override protected void drawableStateChanged() {
        super.drawableStateChanged();
        invalidate();
    }

    @Override public boolean onTouchEvent(MotionEvent event) {
        x = event.getX();
        y = event.getY();
        return super.onTouchEvent(event);
    }

    @Override public boolean performClick() {
        super.performClick();
        float corner = getWidth() * .23f;
        if (busy) return true;
        if (x > getWidth() - corner && y < corner && y > 0) tap.delete(this);
        else tap.toggle(this);
        x = y = 0;
        return true;
    }
}
