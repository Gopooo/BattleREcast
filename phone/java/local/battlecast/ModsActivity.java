package local.battlecast;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.ActivityNotFoundException;
import android.content.DialogInterface;
import android.content.Intent;
import android.database.Cursor;
import android.graphics.Color;
import android.graphics.Typeface;
import android.net.Uri;
import android.os.Bundle;
import android.provider.OpenableColumns;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.Button;
import android.widget.CompoundButton;
import android.widget.LinearLayout;
import android.widget.ProgressBar;
import android.widget.ScrollView;
import android.widget.Switch;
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
        scroll.setBackgroundColor(Color.rgb(20, 24, 43));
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

    private Button button(String words, View.OnClickListener action) {
        Button view = new Button(this);
        view.setText(words);
        view.setOnClickListener(action);
        return view;
    }

    private static LinearLayout.LayoutParams wide() {
        return new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1);
    }

    private LinearLayout row() {
        LinearLayout row = new LinearLayout(this);
        row.setGravity(Gravity.CENTER_VERTICAL);
        return row;
    }

    private void fill() {
        final List<ModStore.Mod> mods = store.list();
        int byHand = store.byHand();
        page.removeAllViews();
        int white = Color.WHITE, grey = Color.rgb(170, 178, 205);

        LinearLayout top = row();
        TextView title = text("Battlecast Mods", 24, white);
        title.setTypeface(Typeface.DEFAULT_BOLD);
        top.addView(title, wide());
        top.addView(button("Add a mod (.zip)", new View.OnClickListener() {
            @Override public void onClick(View view) { choose(); }
        }));
        top.addView(button("Play", new View.OnClickListener() {
            @Override public void onClick(View view) { play(); }
        }));
        page.addView(top);

        LinearLayout all = row();
        all.setPadding(0, px(10), 0, px(10));
        LinearLayout words = new LinearLayout(this);
        words.setOrientation(LinearLayout.VERTICAL);
        words.addView(text("Use mods", 18, white));
        words.addView(text(store.allOn() ? "Turn this off to play the original game. Your mods stay here." : "Off: the original game, without any mod.", 14, grey));
        all.addView(words, wide());
        all.addView(toggle(store.allOn(), new CompoundButton.OnCheckedChangeListener() {
            @Override public void onCheckedChanged(CompoundButton view, final boolean on) {
                work("Please wait...", new Work() {
                    @Override public String run() throws IOException {
                        store.setAll(on);
                        return null;
                    }
                });
            }
        }));
        page.addView(all);

        for (final ModStore.Mod mod : mods) page.addView(card(mod, mods, white, grey));
        if (byHand > 0) {
            LinearLayout loose = row();
            loose.setPadding(0, px(12), 0, 0);
            loose.addView(text(byHand + (byHand > 1 ? " files were" : " file was") + " copied by hand into the mods folder. The game uses them too. Sort them to turn each character on and off.", 14, grey), wide());
            loose.addView(button("Sort into mods", new View.OnClickListener() {
                @Override public void onClick(View view) {
                    work("Sorting...", new Work() {
                        @Override public String run() throws IOException {
                            int made = store.sort();
                            return made == 0 ? "Nothing to sort." : made + (made > 1 ? " mods made." : " mod made.") + " No file was moved.";
                        }
                    });
                }
            }));
            page.addView(loose, page.getChildCount() - mods.size());
        }
        if (mods.isEmpty() && byHand == 0) page.addView(padded(text("No mod yet. Copy a .zip to this device, for example in Downloads, then tap \"Add a mod\".", 16, grey)));
        page.addView(padded(text("Only add mods from people you trust. A deck that uses the cards of a mod loses them while the mod is off.", 13, grey)));
    }

    private View padded(View view) {
        view.setPadding(0, px(12), 0, 0);
        return view;
    }

    private Switch toggle(boolean on, CompoundButton.OnCheckedChangeListener action) {
        Switch view = new Switch(this);
        view.setChecked(on);
        view.setOnCheckedChangeListener(action);
        return view;
    }

    private View card(final ModStore.Mod mod, List<ModStore.Mod> mods, int white, int grey) {
        LinearLayout row = row();
        row.setBackgroundColor(Color.rgb(34, 40, 68));
        row.setPadding(px(14), px(10), px(10), px(10));
        LinearLayout words = new LinearLayout(this);
        words.setOrientation(LinearLayout.VERTICAL);
        words.addView(text(mod.name + (mod.version.length() > 0 ? "  " + mod.version : ""), 18, mod.on && store.allOn() ? white : grey));
        words.addView(text((mod.author.length() > 0 ? "by " + mod.author + "  -  " : "") + ModStore.contents(mod), 14, grey));
        if (mod.about.length() > 0) words.addView(text(mod.about, 14, grey));
        List<String> shares = store.shares(mod, mods);
        if (!shares.isEmpty()) {
            StringBuilder names = new StringBuilder();
            for (String name : shares) names.append(names.length() > 0 ? ", " : "").append(name);
            words.addView(text("Has files in common with " + names + ". The last one turned on is used.", 13, Color.rgb(255, 200, 90)));
        }
        row.addView(words, wide());
        Switch toggle = toggle(mod.on, new CompoundButton.OnCheckedChangeListener() {
            @Override public void onCheckedChanged(CompoundButton view, final boolean on) {
                work("Please wait...", new Work() {
                    @Override public String run() throws IOException {
                        store.set(mod, on);
                        return null;
                    }
                });
            }
        });
        toggle.setEnabled(store.allOn());
        row.addView(toggle);
        row.addView(button("Delete", new View.OnClickListener() {
            @Override public void onClick(View view) {
                new AlertDialog.Builder(ModsActivity.this).setMessage("Delete \"" + mod.name + "\"? To use it again you will need its .zip.")
                        .setNegativeButton("Cancel", null).setPositiveButton("Delete", new DialogInterface.OnClickListener() {
                    @Override public void onClick(DialogInterface dialog, int which) {
                        work("Please wait...", new Work() {
                            @Override public String run() throws IOException {
                                store.delete(mod);
                                return null;
                            }
                        });
                    }
                }).show();
            }
        }));
        LinearLayout.LayoutParams room = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        room.topMargin = px(8);
        row.setLayoutParams(room);
        return row;
    }

    // --- Travail ------------------------------------------------------------------------

    private ProgressBar bar;

    private void work(String words, final Work work) {
        if (working) return;
        working = true;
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
                        if (shown != null) new AlertDialog.Builder(ModsActivity.this).setMessage(shown).setPositiveButton("OK", null).show();
                    }
                });
            }
        }.start();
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
            store.install(copy, name, new ModStore.Progress() {
                @Override public void at(final int permille) {
                    runOnUiThread(new Runnable() {
                        @Override public void run() {
                            if (bar == null) return;
                            bar.setIndeterminate(false);
                            bar.setProgress(permille);
                        }
                    });
                }
            });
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
