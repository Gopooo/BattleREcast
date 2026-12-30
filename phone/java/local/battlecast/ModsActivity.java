package local.battlecast;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.ActivityNotFoundException;
import android.content.DialogInterface;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.pm.ResolveInfo;
import android.database.Cursor;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Color;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Environment;
import android.provider.OpenableColumns;
import android.text.format.DateFormat;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.AdapterView;
import android.widget.BaseAdapter;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.ListPopupWindow;
import android.widget.ProgressBar;
import android.widget.ScrollView;
import android.widget.TextView;

import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.util.ArrayList;
import java.util.Date;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;

/** Écran "Battlecast Mods" (bouton MODS du jeu, et bouton Mods au démarrage) : ajouter un mod en .zip, l'activer, le couper, le supprimer. */
public class ModsActivity extends Activity {
    private static final int CHOOSE = 2, ALLOW = 3;
    private static final String[] ELEMENTS = {"FIRE", "WATER", "EARTH", "AIR", "LIFE", "UNDEAD", "TECH", "MAGIC", "LIGHT", "DARK"};
    /** Le jeu ou son serveur ont déjà lu les mods dans ce programme : il faudra repartir de zéro. */
    static boolean gameStarted;

    private ModStore store;
    private LinearLayout page;
    private boolean working;
    private float dp;
    private List<ModStore.Mod> mods = new ArrayList<ModStore.Mod>();
    private final List<ModCard> cards = new ArrayList<ModCard>();
    private TextView count;
    private boolean adding, asked;
    private int kind;                       // ModStore.KINDS
    private final List<ModStore.Mod> shown = new ArrayList<ModStore.Mod>();
    private volatile int searching;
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
        if (!store.toSplit()) fill();
        else work("Sorting...", new Work() {            // rangé en un bloc par une version d'avant
            @Override public String run() throws IOException {
                store.splitAll();
                return null;
            }
        });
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
        adding = false;
        searching++;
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
        top.addView(blue("ADD A MOD", new View.OnClickListener() {
            @Override public void onClick(View view) { add(true); }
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

        final int[] counts = new int[ModStore.KINDS.length];
        for (ModStore.Mod mod : mods) counts[ModStore.kind(mod)]++;
        if (counts[kind] == 0) for (int i = counts.length - 1; i >= 0; i--) if (counts[i] > 0) kind = i;
        shown.clear();
        for (ModStore.Mod mod : mods) if (ModStore.kind(mod) == kind) shown.add(mod);
        if (!mods.isEmpty()) {
            LinearLayout each = row(12);
            final Button menu = button(ModStore.KINDS[kind] + "  (" + counts[kind] + ")   \u25BC", Color.rgb(110, 74, 190), Color.rgb(56, 30, 116), null);
            menu.setTextSize(18);
            menu.setMinWidth(px(230));
            ((LinearLayout.LayoutParams) menu.getLayoutParams()).leftMargin = 0;
            menu.setOnClickListener(new View.OnClickListener() {
                @Override public void onClick(View view) { menu(menu, counts); }
            });
            each.addView(menu);
            count = text("", 15, Color.WHITE);
            count.setPadding(px(14), 0, 0, 0);
            each.addView(count, wide());
            each.addView(blue("TURN ALL ON", every(true)));
            each.addView(blue("TURN ALL OFF", every(false)));
            page.addView(each);
        }
        if (kind > 1) section("", shown, all);
        else {
            Map<String, List<ModStore.Mod>> groups = new LinkedHashMap<String, List<ModStore.Mod>>();
            for (String element : ELEMENTS) groups.put(element, new ArrayList<ModStore.Mod>());
            groups.put("OTHER", new ArrayList<ModStore.Mod>());
            for (ModStore.Mod mod : shown) {
                String element = store.look(mod).element;
                groups.get(groups.containsKey(element) ? element : "OTHER").add(mod);
            }
            for (Map.Entry<String, List<ModStore.Mod>> group : groups.entrySet()) section(group.getKey(), group.getValue(), all);
        }
        if (mods.isEmpty() && byHand == 0) page.addView(padded(text("No mod yet. Copy a .zip to this device, for example in Downloads, then tap \"ADD A MOD\".", 16, grey)));
        page.addView(padded(text("Only add mods from people you trust. A deck that uses the cards of a mod loses them while the mod is off.", 13, grey)));
        notes();
        load();
    }

    /** Le menu déroulant : une sorte de mods à la fois. */
    private void menu(View under, final int[] counts) {
        final List<Integer> kinds = new ArrayList<Integer>();
        for (int i = 0; i < counts.length; i++) if (i < 6 || counts[i] > 0) kinds.add(i);
        final ListPopupWindow list = new ListPopupWindow(this);
        list.setAnchorView(under);
        list.setWidth(Math.max(under.getWidth(), px(250)));
        list.setModal(true);
        list.setBackgroundDrawable(plate(Color.rgb(52, 40, 108), Color.rgb(28, 22, 62), 7 * dp, ModCard.GOLD));
        list.setAdapter(new BaseAdapter() {
            @Override public int getCount() { return kinds.size(); }
            @Override public Object getItem(int at) { return kinds.get(at); }
            @Override public long getItemId(int at) { return at; }
            @Override public View getView(int at, View old, ViewGroup parent) {
                int one = kinds.get(at);
                TextView view = text(ModStore.KINDS[one] + "  (" + counts[one] + ")", 18, one == kind ? ModCard.GOLD : counts[one] == 0 ? Color.rgb(130, 134, 164) : Color.WHITE);
                view.setTypeface(ModCard.BOLD);
                view.setPadding(px(18), px(12), px(18), px(12));
                return view;
            }
        });
        list.setOnItemClickListener(new AdapterView.OnItemClickListener() {
            @Override public void onItemClick(AdapterView<?> parent, View view, int at, long id) {
                list.dismiss();
                if (working || counts[kinds.get(at)] == 0) return;
                kind = kinds.get(at);
                fill();
            }
        });
        list.show();
    }

    private View.OnClickListener every(final boolean on) {
        return new View.OnClickListener() {
            @Override public void onClick(View view) {
                StringBuilder names = new StringBuilder();
                if (on) for (ModStore.Mod mod : shown) if (!mod.on && ModStore.hasCode(mod)) names.append(names.length() > 0 ? ", " : "").append(mod.name);
                if (names.length() == 0) all();
                else warn(names.toString(), new Runnable() {
                    @Override public void run() { all(); }
                });
            }

            private void all() {
                work(on ? "Turning them on..." : "Turning them off...", new Work() {
                    @Override public String run() throws IOException {
                        store.setEach(mods, new ArrayList<ModStore.Mod>(shown), on, progress());
                        return null;
                    }
                });
            }
        };
    }

    private void section(String name, List<ModStore.Mod> some, boolean enabled) {
        if (some.isEmpty()) return;
        if (name.length() > 0) {
            boolean element = java.util.Arrays.asList(ELEMENTS).contains(name);
            TextView title = text(name + "  (" + some.size() + ")", 19, element ? ModCard.colours(name)[0] : ModCard.GOLD);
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
        if (count != null) count.setText(on + " of " + cards.size() + " on");
    }

    private final ModCard.Tap tap = new ModCard.Tap() {
        @Override public void toggle(final ModCard card) {
            if (working || !card.enabled) return;
            if (!card.on && ModStore.hasCode(card.mod)) {
                warn(card.mod.name, new Runnable() {
                    @Override public void run() { change(card); }
                });
                return;
            }
            change(card);
        }

        private void change(final ModCard card) {
            if (working) return;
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

    /** Avant d'activer du code. */
    private void warn(String name, final Runnable yes) {
        new AlertDialog.Builder(this).setTitle("This mod contains code").setMessage("\"" + name + "\" changes how the game works. Its code can do anything the game can do, such as reading or deleting your save. "
                + "Turn it on only if you trust the person who made it.\n\nIf the game no longer starts, tap Mods on the start screen and turn it off.")
                .setNegativeButton("Keep it off", null).setPositiveButton("Turn it on", new DialogInterface.OnClickListener() {
            @Override public void onClick(DialogInterface dialog, int which) { yes.run(); }
        }).show();
    }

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

    // --- Page "Add a mod" -----------------------------------------------------------------

    /** Les mods déjà sur l'appareil, et les autres façons d'en prendre un. */
    private void add(boolean ask) {
        if (working) return;
        adding = true;
        loading++;
        final int mine = ++searching;
        int grey = Color.rgb(188, 196, 224);
        page.removeAllViews();
        LinearLayout top = row(0);
        TextView title = text("ADD A MOD", 26, ModCard.GOLD);
        title.setTypeface(ModCard.BOLD);
        top.addView(title, wide());
        top.addView(blue("BACK", new View.OnClickListener() {
            @Override public void onClick(View view) { fill(); }
        }));
        page.addView(top);

        final Intent windows = windows();
        if (windows != null) source("IMPORT FROM WINDOWS", "Opens the Media Manager of BlueStacks: choose \"Import From Windows\", pick the .zip, then come back here. It will be in the list below.", new View.OnClickListener() {
            @Override public void onClick(View view) { open(windows, 0); }
        });
        source("BROWSE FILES", "The file picker of Android: Downloads, storage, SD card, Drive...", new View.OnClickListener() {
            @Override public void onClick(View view) {
                Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE).setType("*/*");
                intent.putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true);
                intent.putExtra("android.content.extra.SHOW_ADVANCED", true);       // montre aussi le stockage interne
                intent.putExtra("android.provider.extra.SHOW_ADVANCED", true);
                open(intent, CHOOSE);
            }
        });
        source("ANOTHER APP", "Choose the app you want to open the .zip with, such as your own file manager.", new View.OnClickListener() {
            @Override public void onClick(View view) {
                Intent intent = new Intent(Intent.ACTION_GET_CONTENT).addCategory(Intent.CATEGORY_OPENABLE).setType("*/*");
                intent.putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true);
                open(Intent.createChooser(intent, "Open the .zip with"), CHOOSE);
            }
        });

        TextView found = text("FOUND ON THIS DEVICE", 19, ModCard.GOLD);
        found.setTypeface(ModCard.BOLD);
        page.addView(padded(found));
        final LinearLayout list = new LinearLayout(this);
        list.setOrientation(LinearLayout.VERTICAL);
        page.addView(list);
        if (Build.VERSION.SDK_INT >= 23 && checkSelfPermission(Manifest.permission.READ_EXTERNAL_STORAGE) != PackageManager.PERMISSION_GRANTED) {
            list.addView(padded(text("Allow the game to read files, and the mods on this device will be listed here.", 15, grey)));
            LinearLayout allow = row(8);
            allow.addView(blue("ALLOW", new View.OnClickListener() {
                @Override public void onClick(View view) { allow(); }
            }));
            list.addView(allow);
            if (ask && !asked) allow();
            return;
        }
        final TextView wait = text("Searching...", 15, grey);
        list.addView(padded(wait));
        new Thread("battlecast-search") {
            @Override public void run() {
                List<File> roots = new ArrayList<File>();
                roots.add(Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS));
                roots.add(new File("/mnt/windows"));                // dossier partagé de BlueStacks
                roots.add(Environment.getExternalStorageDirectory());
                File[] cards = new File("/storage").listFiles();
                if (cards != null) for (File card : cards) if (!card.getName().equals("self") && !card.getName().equals("emulated")) roots.add(card);
                final List<File> zips = ModStore.find(roots);
                runOnUiThread(new Runnable() {
                    @Override public void run() {
                        if (mine != searching || isFinishing()) return;
                        list.removeAllViews();
                        if (zips.isEmpty()) list.addView(padded(text("No mod (.zip) found yet.", 15, Color.rgb(188, 196, 224))));
                        for (File zip : zips) list.addView(zip(zip));
                    }
                });
            }
        }.start();
    }

    private void source(String name, String about, View.OnClickListener action) {
        LinearLayout row = row(12);
        Button button = blue(name, action);
        button.setMinWidth(px(210));
        ((LinearLayout.LayoutParams) button.getLayoutParams()).leftMargin = 0;
        row.addView(button);
        TextView words = text(about, 14, Color.rgb(188, 196, 224));
        words.setPadding(px(14), 0, 0, 0);
        row.addView(words, wide());
        page.addView(row);
    }

    private View zip(final File file) {
        LinearLayout row = row(0);
        row.setBackgroundDrawable(plate(Color.rgb(46, 50, 98), Color.rgb(30, 32, 68), 7 * dp, Color.rgb(92, 98, 160)));
        row.setPadding(px(14), px(8), px(10), px(8));
        LinearLayout words = new LinearLayout(this);
        words.setOrientation(LinearLayout.VERTICAL);
        words.addView(text(file.getName(), 17, Color.WHITE));
        String folder = file.getParent(), storage = Environment.getExternalStorageDirectory().getPath();
        if (folder.startsWith(storage)) folder = folder.length() > storage.length() + 1 ? folder.substring(storage.length() + 1) : "Storage";
        long kb = Math.max(1, file.length() / 1024);
        words.addView(text(folder + "  -  " + (kb < 1024 ? kb + " KB" : kb / 1024 + " MB") + "  -  " + DateFormat.getDateFormat(this).format(new Date(file.lastModified())), 13, Color.rgb(188, 196, 224)));
        row.addView(words, wide());
        row.addView(button("ADD", Color.rgb(74, 214, 104), Color.rgb(24, 128, 48), new View.OnClickListener() {
            @Override public void onClick(View view) {
                work("Adding the mod...", new Work() {
                    @Override public String run() throws IOException {
                        return added(store.install(file, file.getName(), progress()));
                    }
                });
            }
        }));
        LinearLayout.LayoutParams room = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        room.topMargin = px(7);
        row.setLayoutParams(room);
        return row;
    }

    private void open(Intent intent, int request) {
        try {
            if (request == 0) startActivity(intent);
            else startActivityForResult(intent, request);
        } catch (ActivityNotFoundException e) {
            say("No app on this device can do that. Copy the .zip to Downloads: it will be in the list.");
        } catch (SecurityException e) {
            say("This app cannot be opened from here. Open it from the home screen, then come back.");
        }
    }

    /** Le gestionnaire de médias de BlueStacks, qui prend des fichiers dans Windows ; null ailleurs. */
    private Intent windows() {
        PackageManager manager = getPackageManager();
        for (ResolveInfo app : manager.queryIntentActivities(new Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER), 0)) {
            String program = app.activityInfo.packageName.toLowerCase(Locale.ROOT), label = String.valueOf(app.loadLabel(manager)).toLowerCase(Locale.ROOT);
            boolean named = label.equals("media manager") || label.equals("gestionnaire de m\u00e9dias") || label.equals("gestionnaire de medias");
            boolean theirs = (program.contains("bluestacks") || program.contains("uncube")) && (program.contains("filemanager") || program.contains("media") || label.contains("media") || label.contains("m\u00e9dia"));
            if (named || theirs) return new Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER).setClassName(app.activityInfo.packageName, app.activityInfo.name);
        }
        return null;
    }

    private void allow() {
        asked = true;
        if (Build.VERSION.SDK_INT >= 23) requestPermissions(new String[] {Manifest.permission.READ_EXTERNAL_STORAGE}, ALLOW);
    }

    @Override public void onRequestPermissionsResult(int request, String[] names, int[] results) {
        if (request == ALLOW && adding) add(false);
    }

    /** Retour du gestionnaire de médias : la liste a peut-être changé. */
    @Override protected void onRestart() {
        super.onRestart();
        if (adding && !working) add(false);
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
                        String made = add(file, name);
                        if (trouble.length() > 0) trouble.append("\n\n");
                        trouble.append(made);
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

    /** "Added and on: Fiesta, Smolderdash." et la liste s'ouvre au bon endroit. */
    private String added(List<ModStore.Mod> made) {
        kind = ModStore.kind(made.get(0));
        StringBuilder on = new StringBuilder(), off = new StringBuilder();
        int more = 0;
        for (ModStore.Mod mod : made) {
            StringBuilder names = mod.on ? on : off;
            if (names.length() > 300) more++;
            else names.append(names.length() > 0 ? ", " : "").append(mod.name);
        }
        return (on.length() > 0 ? "Added and on: " + on + (more > 0 ? " and " + more + " more" : "") + "." : "")
                + (off.length() > 0 ? (on.length() > 0 ? "\n\n" : "") + "Added, but still off because it contains code: " + off + ". Tap its card to turn it on." : "");
    }

    private String add(Uri uri, String name) throws IOException {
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
            return added(store.install(copy, name, progress()));
        } finally {
            copy.delete();
        }
    }

    @Override public void onBackPressed() {
        if (working) return;
        if (adding) fill();
        else super.onBackPressed();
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
