package local.battlecast;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.ActivityNotFoundException;
import android.content.DialogInterface;
import android.content.Intent;
import android.database.Cursor;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Color;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.Bundle;
import android.provider.OpenableColumns;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.ProgressBar;
import android.widget.ScrollView;
import android.widget.TextView;

import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.util.ArrayList;
import java.util.List;

/** Écran "Battlecast Mods" (sa propre icône, le bouton MODS du jeu et celui du démarrage) : ajouter un mod en .zip, l'activer, le couper, le supprimer. */
public class ModsActivity extends Activity {
    private static final int CHOOSE = 2;
    /** Le jeu ou son serveur ont déjà lu les mods dans ce programme : il faudra repartir de zéro. */
    static boolean gameStarted;

    private ModStore store;
    private LinearLayout page;
    private boolean working;
    private float dp;
    private List<ModStore.Mod> mods = new ArrayList<ModStore.Mod>();
    private final List<ModCard> cards = new ArrayList<ModCard>();
    private TextView count;
    private volatile int loading;           // une nouvelle liste arrête le chargement de l'ancienne

    private interface Work {
        String run() throws IOException;        // message pour le joueur, ou null
    }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        dp = getResources().getDisplayMetrics().density;
        store = new ModStore(getExternalFilesDir(null));
        page = new LinearLayout(this);
        page.setOrientation(LinearLayout.VERTICAL);
        int side = px(20);
        page.setPadding(side, px(16), side, side);
        ScrollView scroll = new ScrollView(this);
        scroll.setBackgroundDrawable(new GradientDrawable(GradientDrawable.Orientation.TOP_BOTTOM, new int[] {Color.rgb(38, 30, 84), Color.rgb(12, 14, 34)}));
        scroll.setFillViewport(true);
        scroll.addView(page);
        setContentView(scroll);
        fill();
    }

    private int px(int size) { return (int) (size * dp); }

    private TextView text(String words, int size, int color) {
        TextView view = new TextView(this);
        view.setText(words);
        view.setTextSize(size);
        view.setTextColor(color);
        return view;
    }

    private static GradientDrawable plate(int light, int dark, float round, int line) {
        GradientDrawable back = new GradientDrawable(GradientDrawable.Orientation.TOP_BOTTOM, new int[] {light, dark});
        back.setCornerRadius(round);
        back.setStroke(Math.max(2, (int) (round / 5)), line);
        return back;
    }

    private Button button(String words, int light, int dark, View.OnClickListener action) {
        Button view = new Button(this);
        view.setText(words);
        view.setTextColor(Color.WHITE);
        view.setTextSize(16);
        view.setTypeface(ModCard.BOLD);
        view.setMinHeight(0);
        view.setMinimumHeight(0);
        view.setPadding(px(16), px(9), px(16), px(9));
        view.setBackgroundDrawable(plate(light, dark, 9 * dp, ModCard.GOLD));
        view.setOnClickListener(action);
        LinearLayout.LayoutParams room = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        room.leftMargin = px(8);
        view.setLayoutParams(room);
        return view;
    }

    private Button blue(String words, View.OnClickListener action) {
        return button(words, Color.rgb(66, 112, 214), Color.rgb(30, 48, 128), action);
    }

    private static LinearLayout.LayoutParams wide() {
        return new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1);
    }

    private LinearLayout row(int above) {
        LinearLayout row = new LinearLayout(this);
        row.setGravity(Gravity.CENTER_VERTICAL);
        row.setPadding(0, px(above), 0, 0);
        return row;
    }

    private View padded(View view) {
        view.setPadding(0, px(12), 0, 0);
        return view;
    }

    private void fill() {
        mods = store.list();
        cards.clear();
        int byHand = store.byHand(), grey = Color.rgb(188, 196, 224);
        final boolean all = store.allOn();
        page.removeAllViews();

        LinearLayout top = row(0);
        TextView title = text("BATTLECAST MODS", 26, ModCard.GOLD);
        title.setTypeface(ModCard.BOLD);
        title.setShadowLayer(3 * dp, 0, 2 * dp, Color.BLACK);
        top.addView(title, wide());
        top.addView(blue("ADD A MOD (.ZIP)", new View.OnClickListener() {
            @Override public void onClick(View view) { choose(); }
        }));
        top.addView(button("PLAY", Color.rgb(255, 170, 50), Color.rgb(196, 84, 12), new View.OnClickListener() {
            @Override public void onClick(View view) { play(); }
        }));
        page.addView(top);

        LinearLayout use = row(12);
        LinearLayout words = new LinearLayout(this);
        words.setOrientation(LinearLayout.VERTICAL);
        words.addView(text("Use mods", 18, Color.WHITE));
        words.addView(text(all ? "Turn this off to play the original game. Your choices below are kept." : "OFF: the original game, without any mod.", 14, grey));
        use.addView(words, wide());
        Button main = button(all ? "ON" : "OFF", all ? Color.rgb(74, 214, 104) : Color.rgb(226, 76, 76), all ? Color.rgb(24, 128, 48) : Color.rgb(140, 24, 24), new View.OnClickListener() {
            @Override public void onClick(View view) {
                work("Please wait...", new Work() {
                    @Override public String run() throws IOException {
                        store.setAll(!all);
                        return null;
                    }
                });
            }
        });
        main.setTextSize(20);
        main.setMinWidth(px(96));
        use.addView(main);
        page.addView(use);

        if (byHand > 0) {
            LinearLayout loose = row(12);
            loose.addView(text(byHand + (byHand > 1 ? " files were" : " file was") + " copied by hand into the mods folder. The game uses them too. Sort them to turn each character on and off.", 14, grey), wide());
            loose.addView(blue("SORT INTO MODS", new View.OnClickListener() {
                @Override public void onClick(View view) {
                    work("Sorting...", new Work() {
                        @Override public String run() throws IOException {
                            int made = store.sort();
                            return made == 0 ? "Nothing to sort." : made + (made > 1 ? " mods made." : " mod made.") + " No file was moved.";
                        }
                    });
                }
            }));
            page.addView(loose);
        }

        List<ModStore.Mod> people = new ArrayList<ModStore.Mod>(), others = new ArrayList<ModStore.Mod>();
        for (ModStore.Mod mod : mods) (ModStore.contents(mod).contains("character") ? people : others).add(mod);
        if (!mods.isEmpty()) {
            LinearLayout each = row(12);
            count = text("", 16, Color.WHITE);
            each.addView(count, wide());
            each.addView(blue("TURN ALL ON", every(true)));
            each.addView(blue("TURN ALL OFF", every(false)));
            page.addView(each);
        }
        section("CHARACTERS", people, all);
        section(people.isEmpty() ? "" : "STAGES, REALMS AND MORE", others, all);
        if (mods.isEmpty() && byHand == 0) page.addView(padded(text("No mod yet. Copy a .zip to this device, for example in Downloads, then tap \"ADD A MOD\".", 16, grey)));
        page.addView(padded(text("Only add mods from people you trust. A deck that uses the cards of a mod loses them while the mod is off.", 13, grey)));
        notes();
        load();
    }

    private View.OnClickListener every(final boolean on) {
        return new View.OnClickListener() {
            @Override public void onClick(View view) {
                work(on ? "Turning all mods on..." : "Turning all mods off...", new Work() {
                    @Override public String run() throws IOException {
                        store.setEach(mods, on, progress());
                        return null;
                    }
                });
            }
        };
    }

    private void section(String name, List<ModStore.Mod> some, boolean enabled) {
        if (some.isEmpty()) return;
        if (name.length() > 0) {
            TextView title = text(name, 17, ModCard.GOLD);
            title.setTypeface(ModCard.BOLD);
            page.addView(padded(title));
        }
        int room = getResources().getDisplayMetrics().widthPixels - page.getPaddingLeft() - page.getPaddingRight();
        int columns = Math.max(3, room / px(150)), gap = px(4);
        LinearLayout row = null;
        for (int i = 0; i < some.size(); i++) {
            if (i % columns == 0) page.addView(row = new LinearLayout(this));
            ModStore.Mod mod = some.get(i);
            ModCard card = new ModCard(this, mod, store.look(mod).element, tap);
            card.enabled = enabled;
            LinearLayout.LayoutParams place = new LinearLayout.LayoutParams(room / columns - 2 * gap, ViewGroup.LayoutParams.WRAP_CONTENT);
            place.setMargins(gap, gap, gap, gap);
            row.addView(card, place);
            cards.add(card);
        }
    }

    /** Fichiers en commun entre mods actifs, et le compte. */
    private void notes() {
        int on = 0;
        for (ModCard card : cards) {
            if (card.on) on++;
            List<String> shares = store.shares(card.mod, mods);
            card.note = shares.isEmpty() ? "" : "Same files as " + shares.get(0) + (shares.size() > 1 ? "..." : "");
            card.describe();
        }
        if (count != null) count.setText(on + " of " + cards.size() + (cards.size() > 1 ? " mods on" : " mod on"));
    }

    private final ModCard.Tap tap = new ModCard.Tap() {
        @Override public void toggle(final ModCard card) {
            if (working || !card.enabled) return;
            working = card.busy = true;
            card.invalidate();
            final boolean on = !card.on;
            new Thread("battlecast-mods") {
                @Override public void run() {
                    String trouble = null;
                    try {
                        store.set(card.mod, on);
                    } catch (Exception e) {
                        trouble = e.getMessage() == null ? e.toString() : e.getMessage();
                    }
                    final String shown = trouble;
                    runOnUiThread(new Runnable() {
                        @Override public void run() {
                            working = card.busy = false;
                            card.on = card.mod.on;
                            if (isFinishing()) return;
                            notes();
                            if (shown != null) say("That did not work: " + shown);
                        }
                    });
                }
            }.start();
        }

        @Override public void delete(final ModCard card) {
            if (working) return;
            new AlertDialog.Builder(ModsActivity.this).setMessage("Delete \"" + card.mod.name + "\"? To use it again you will need its .zip.")
                    .setNegativeButton("Cancel", null).setPositiveButton("Delete", new DialogInterface.OnClickListener() {
                @Override public void onClick(DialogInterface dialog, int which) {
                    work("Please wait...", new Work() {
                        @Override public String run() throws IOException {
                            store.delete(card.mod);
                            return null;
                        }
                    });
                }
            }).show();
        }
    };

    private void say(String words) {
        new AlertDialog.Builder(this).setMessage(words).setPositiveButton("OK", null).show();
    }

    /** Les images, une par une, sans bloquer l'écran. */
    private void load() {
        final int mine = ++loading, size = px(150);
        final List<ModCard> some = new ArrayList<ModCard>(cards);
        new Thread("battlecast-pictures") {
            @Override public void run() {
                for (final ModCard card : some) {
                    if (mine != loading || isFinishing()) return;
                    File file = store.look(card.mod).picture;
                    if (file == null) continue;
                    Bitmap made = null;
                    try {
                        BitmapFactory.Options options = new BitmapFactory.Options();
                        options.inJustDecodeBounds = true;
                        BitmapFactory.decodeFile(file.getPath(), options);
                        options.inSampleSize = 1;
                        while (Math.min(options.outWidth, options.outHeight) / (options.inSampleSize * 2) >= size) options.inSampleSize *= 2;
                        options.inJustDecodeBounds = false;
                        made = BitmapFactory.decodeFile(file.getPath(), options);
                    } catch (OutOfMemoryError e) {
                        return;
                    }
                    if (made == null) continue;
                    final Bitmap bitmap = made;
                    runOnUiThread(new Runnable() {
                        @Override public void run() { card.show(bitmap); }
                    });
                }
            }
        }.start();
    }

    // --- Travail ------------------------------------------------------------------------

    private ProgressBar bar;

    private void work(String words, final Work work) {
        if (working) return;
        working = true;
        loading++;
        page.removeAllViews();
        page.addView(padded(text(words, 18, Color.WHITE)));
        bar = new ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal);
        bar.setMax(1000);
        bar.setIndeterminate(true);
        page.addView(bar);
        new Thread("battlecast-mods") {
            @Override public void run() {
                String message;
                try {
                    message = work.run();
                } catch (Exception e) {
                    message = e instanceof ModStore.Refused ? e.getMessage() : "That did not work: " + (e.getMessage() == null ? e.toString() : e.getMessage());
                }
                final String shown = message;
                runOnUiThread(new Runnable() {
                    @Override public void run() {
                        working = false;
                        if (isFinishing()) return;
                        fill();
                        if (shown != null) say(shown);
                    }
                });
            }
        }.start();
    }

    private ModStore.Progress progress() {
        return new ModStore.Progress() {
            @Override public void at(final int permille) {
                runOnUiThread(new Runnable() {
                    @Override public void run() {
                        if (bar == null) return;
                        bar.setIndeterminate(false);
                        bar.setProgress(permille);
                    }
                });
            }
        };
    }

    private void choose() {
        Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT);
        intent.addCategory(Intent.CATEGORY_OPENABLE);
        intent.setType("*/*");
        intent.putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true);
        try {
            startActivityForResult(intent, CHOOSE);
        } catch (ActivityNotFoundException e) {
            new AlertDialog.Builder(this).setMessage("This device has no file picker. Unzip the mod into\n" + new File(getExternalFilesDir(null), "mods")).setPositiveButton("OK", null).show();
        }
    }

    @Override protected void onActivityResult(int request, int result, Intent data) {
        if (request != CHOOSE || result != RESULT_OK || data == null) return;
        final List<Uri> files = new ArrayList<Uri>();
        if (data.getClipData() != null) for (int i = 0; i < data.getClipData().getItemCount(); i++) files.add(data.getClipData().getItemAt(i).getUri());
        else if (data.getData() != null) files.add(data.getData());
        if (files.isEmpty()) return;
        work("Adding the mod...", new Work() {
            @Override public String run() throws IOException {
                StringBuilder trouble = new StringBuilder();
                for (Uri file : files) {
                    String name = name(file);
                    try {
                        add(file, name);
                    } catch (IOException e) {
                        if (trouble.length() > 0) trouble.append("\n\n");
                        trouble.append(name).append("\n").append(e.getMessage());
                    } catch (SecurityException e) {
                        trouble.append(name).append("\nThis file cannot be opened. Copy it to Downloads first.");
                    }
                }
                return trouble.length() > 0 ? trouble.toString() : null;
            }
        });
    }

    private String name(Uri uri) {
        try {
            Cursor cursor = getContentResolver().query(uri, new String[] {OpenableColumns.DISPLAY_NAME}, null, null, null);
            if (cursor != null) try {
                if (cursor.moveToFirst() && cursor.getString(0) != null) return cursor.getString(0);
            } finally {
                cursor.close();
            }
        } catch (RuntimeException e) {
            // nom inconnu
        }
        String last = uri.getLastPathSegment();
        return last == null ? "Mod.zip" : last.substring(last.lastIndexOf('/') + 1);
    }

    private void add(Uri uri, String name) throws IOException {
        File copy = new File(getExternalFilesDir(null), "mod.part");
        try {
            InputStream in = getContentResolver().openInputStream(uri);
            if (in == null) throw new IOException("This file cannot be opened.");
            try {
                OutputStream out = new FileOutputStream(copy);
                try {
                    byte[] buffer = new byte[1 << 16];
                    for (int n; (n = in.read(buffer)) > 0; ) out.write(buffer, 0, n);
                } finally {
                    out.close();
                }
            } finally {
                in.close();
            }
            store.install(copy, name, progress());
        } finally {
            copy.delete();
        }
    }

    @Override public void onBackPressed() {
        if (!working) super.onBackPressed();
    }

    /** Le jeu lit les mods une seule fois, en démarrant. */
    private void play() {
        if (working) return;
        Intent start = new Intent(this, StartActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_CLEAR_TASK);
        startActivity(start);
        finish();
        if (!gameStarted) return;
        stopService(new Intent(this, ServerService.class));
        Engine.stop();
        android.os.Process.killProcess(android.os.Process.myPid());     // Android rouvre l'écran de démarrage dans un programme neuf
    }
}
