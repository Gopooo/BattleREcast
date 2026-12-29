package local.battlecast;

import android.app.Activity;
import android.content.ActivityNotFoundException;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.res.AssetFileDescriptor;
import android.content.res.AssetManager;
import android.graphics.Color;
import android.net.Uri;
import android.os.Bundle;
import android.view.Gravity;
import android.view.View;
import android.view.WindowManager;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.ProgressBar;
import android.widget.ScrollView;
import android.widget.TextView;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileNotFoundException;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.util.Arrays;
import java.util.HashSet;
import java.util.List;
import java.util.Set;
import java.util.zip.CRC32;

/** Premier écran : met en place le gros fichier du jeu et les modèles, attend le serveur, puis lance le jeu. */
public class StartActivity extends Activity {
    static volatile String problem;
    private static final String GAME = "com.unity3d.player.UnityPlayerNativeActivity";
    private static final String BUILT_IN = "battlecast/game.obb";
    private static final int CHOOSE = 1;
    private static final long SMALLEST = 50L << 20;

    private TextView text;
    private ProgressBar bar;
    private Button button, mods;
    private long opened;
    private volatile boolean gone;
    private boolean working;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        float dp = getResources().getDisplayMetrics().density;
        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setGravity(Gravity.CENTER);
        int side = (int) (32 * dp);
        box.setPadding(side, side, side, side);
        text = new TextView(this);
        text.setTextColor(Color.WHITE);
        text.setTextSize(18);
        text.setGravity(Gravity.CENTER);
        bar = new ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal);
        bar.setMax(1000);
        button = new Button(this);
        button.setVisibility(View.GONE);
        box.addView(text);
        box.addView(bar, new LinearLayout.LayoutParams((int) (320 * dp), LinearLayout.LayoutParams.WRAP_CONTENT));
        box.addView(button, new LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT));
        mods = new Button(this);        // aussi le moyen de couper un mod qui empêche le jeu de démarrer
        mods.setText("Mods");
        mods.setOnClickListener(new View.OnClickListener() {
            @Override public void onClick(View view) {
                gone = true;
                startActivity(new Intent(StartActivity.this, ModsActivity.class));
                finish();
            }
        });
        LinearLayout.LayoutParams below = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        below.topMargin = side;
        box.addView(mods, below);
        opened = System.currentTimeMillis();
        new File(getExternalFilesDir(null), "mods_store").mkdirs();     // le jeu montre son bouton MODS quand ce dossier existe
        ScrollView page = new ScrollView(this);
        page.setFillViewport(true);
        page.setBackgroundColor(Color.rgb(20, 24, 43));
        page.addView(box);
        setContentView(page);
        next();
    }

    @Override protected void onDestroy() {
        gone = true;
        super.onDestroy();
    }

    private void show(final String message, final int progress) {
        runOnUiThread(new Runnable() {
            @Override public void run() {
                text.setText(message);
                bar.setVisibility(progress < -1 ? View.GONE : View.VISIBLE);
                bar.setIndeterminate(progress == -1);
                if (progress >= 0) bar.setProgress(progress);
                button.setVisibility(View.GONE);
            }
        });
    }

    private void offer(final String message, final String label, final Runnable action) {
        runOnUiThread(new Runnable() {
            @Override public void run() {
                working = false;
                show(message, -2);
                text.post(new Runnable() {
                    @Override public void run() {
                        button.setText(label);
                        button.setVisibility(View.VISIBLE);
                        button.setOnClickListener(new View.OnClickListener() {
                            @Override public void onClick(View view) {
                                action.run();
                            }
                        });
                    }
                });
            }
        });
    }

    // --- Fichier du jeu (OBB) ---------------------------------------------------------

    private File gameFile() {
        int version = 1187;
        try {
            version = getPackageManager().getPackageInfo(getPackageName(), 0).versionCode;
        } catch (PackageManager.NameNotFoundException e) {
            // garder 1187
        }
        return new File(getObbDir(), "main." + version + "." + getPackageName() + ".obb");
    }

    private static boolean usable(File file) {
        if (file.length() < SMALLEST) return false;
        try {
            FileInputStream in = new FileInputStream(file);
            try {
                return in.read() == 'P' && in.read() == 'K';
            } finally {
                in.close();
            }
        } catch (IOException e) {
            return true;            // présent, mais Android demande encore l'autorisation de le lire
        }
    }

    private void next() {
        if (working) return;
        working = true;
        AssetFileDescriptor found = null;
        try {
            found = getAssets().openFd(BUILT_IN);
        } catch (IOException e) {
            // jeu fabriqué sans ses données
        }
        final AssetFileDescriptor inside = found;
        // Une autre taille : le jeu a été refait avec ou sans la version iPad, et Unity n'accepte que le fichier prévu.
        if (usable(gameFile()) && (inside == null || inside.getLength() == gameFile().length())) {
            models();
            return;
        }
        if (inside != null) {
            install(inside.getLength(), new Source() {
                @Override public InputStream open() throws IOException {
                    return inside.createInputStream();
                }
            }, true);
        } else {
            askForFile("The game needs its data file (about 530 MB), named\nmain.1187." + getPackageName()
                    + ".obb\n\nCopy it to this device, for example in Downloads, then choose it here.");
        }
    }

    private void askForFile(String message) {
        offer(message, "Choose the OBB file", new Runnable() {
            @Override public void run() {
                Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT);
                intent.addCategory(Intent.CATEGORY_OPENABLE);
                intent.setType("*/*");
                try {
                    startActivityForResult(intent, CHOOSE);
                } catch (ActivityNotFoundException e) {
                    askForFile("This device has no file picker. Copy the OBB file by USB to\n" + gameFile() + "\nthen start the game again.");
                }
            }
        });
    }

    @Override protected void onActivityResult(int request, int result, Intent data) {
        if (request != CHOOSE || result != RESULT_OK || data == null || data.getData() == null || working) return;
        working = true;
        final Uri uri = data.getData();
        long size = 0;
        try {
            AssetFileDescriptor file = getContentResolver().openAssetFileDescriptor(uri, "r");
            size = file.getLength();
            file.close();
        } catch (Exception e) {
            // taille inconnue : la copie marche quand même
        }
        install(size, new Source() {
            @Override public InputStream open() throws IOException {
                return getContentResolver().openInputStream(uri);
            }
        }, false);
    }

    private interface Source {
        InputStream open() throws IOException;
    }

    private void install(final long size, final Source source, final boolean builtIn) {
        show("Installing the game data. This happens only once.", 0);
        new Thread("battlecast-obb") {
            @Override public void run() {
                File target = gameFile(), temporary = new File(target.getPath() + ".part");
                String trouble = null;
                try {
                    File folder = target.getParentFile();
                    if (!folder.isDirectory() && !folder.mkdirs()) throw new IOException("cannot create " + folder);
                    if (size > 0 && folder.getUsableSpace() < size + (20L << 20))
                        throw new IOException("not enough free space: " + ((size - folder.getUsableSpace()) >> 20) + " MB missing");
                    InputStream in = source.open();
                    long done = 0;
                    try {
                        OutputStream out = new FileOutputStream(temporary);
                        try {
                            byte[] buffer = new byte[1 << 18];
                            int shown = -1;
                            for (int n; (n = in.read(buffer)) > 0; ) {
                                out.write(buffer, 0, n);
                                done += n;
                                int progress = size > 0 ? (int) (done * 1000 / size) : -1;
                                if (progress != shown) show("Installing the game data. This happens only once.", shown = progress);
                                if (gone) return;
                            }
                        } finally {
                            out.close();
                        }
                    } finally {
                        in.close();
                    }
                    if (size > 0 && done != size) throw new IOException("incomplete copy");
                    if (!usable(temporary)) throw new IOException("this is not the game data file");
                    if (!temporary.renameTo(target)) throw new IOException("cannot write " + target);
                } catch (Exception e) {
                    trouble = e.getMessage() == null ? e.toString() : e.getMessage();
                } finally {
                    if (temporary.exists() && !target.exists()) temporary.delete();
                }
                if (trouble == null) models();
                else if (builtIn) offer("The game data could not be installed: " + trouble, "Try again", new Runnable() {
                    @Override public void run() {
                        next();
                    }
                });
                else askForFile("That did not work: " + trouble + "\n\nChoose main.1187." + getPackageName() + ".obb");
            }
        }.start();
    }

    // --- Fichiers de la version iPad (facultatifs) ------------------------------------

    /** Met dans "models" les fichiers que le builder a convertis. Le jeu les prend avant les siens. */
    private void models() {
        show("Starting...", -1);
        new Thread("battlecast-models") {
            @Override public void run() {
                String trouble = null;
                try {
                    copyModels();
                } catch (Exception e) {
                    trouble = e.getMessage() == null ? e.toString() : e.getMessage();
                    unpackAgain();
                }
                if (gone) return;
                if (trouble == null) waitForServer();
                else offer("The iPad graphics could not be installed: " + trouble, "Try again", new Runnable() {
                    @Override public void run() {
                        next();
                    }
                });
            }
        }.start();
    }

    /** Une ligne par fichier dans models.txt : empreinte, taille, chemin. */
    private void copyModels() throws IOException {
        File folder = new File(getExternalFilesDir(null), "models"), done = new File(folder, "models.txt");
        String wanted;
        try {
            wanted = read(getAssets().open("battlecast/models.txt"));
        } catch (FileNotFoundException e) {     // jeu fabriqué sans la version iPad
            if (folder.exists()) {
                unpackAgain();
                delete(folder);
            }
            return;
        }
        String present = done.isFile() ? read(new FileInputStream(done)) : "";
        if (present.equals(wanted)) {
            removeDoubles(wanted);
            return;
        }
        if (folder.exists()) unpackAgain();
        if (!folder.isDirectory() && !folder.mkdirs()) throw new IOException("cannot create " + folder);
        List<String> before = Arrays.asList(present.split("\n"));
        long total = 0, copied = 0;
        String[] lines = wanted.trim().split("\n");
        for (String line : lines) total += Long.parseLong(line.split(" ", 3)[1]);
        if (folder.getUsableSpace() < total + (20L << 20))
            throw new IOException("not enough free space (" + (total >> 20) + " MB needed)");
        done.delete();
        Set<File> keep = new HashSet<File>();
        byte[] buffer = new byte[1 << 16];
        for (String line : lines) {
            String[] part = line.split(" ", 3);
            long size = Long.parseLong(part[1]);
            File target = new File(folder, part[2]), temporary = new File(target.getPath() + ".part");
            keep.add(target);
            if (!before.contains(line) || target.length() != size) {
                File parent = target.getParentFile();
                if (!parent.isDirectory() && !parent.mkdirs()) throw new IOException("cannot create " + parent);
                CRC32 sum = new CRC32();
                InputStream in = getAssets().open("battlecast/models/" + part[2], AssetManager.ACCESS_STREAMING);
                try {
                    OutputStream out = new FileOutputStream(temporary);
                    try {
                        for (int n; (n = in.read(buffer)) > 0; ) {
                            out.write(buffer, 0, n);
                            sum.update(buffer, 0, n);
                            if (gone) return;
                        }
                    } finally {
                        out.close();
                    }
                } finally {
                    in.close();
                }
                if (sum.getValue() != Long.parseLong(part[0], 16) || temporary.length() != size) throw new IOException("damaged file: " + part[2]);
                target.delete();
                if (!temporary.renameTo(target)) throw new IOException("cannot write " + target);
            }
            copied += size;
            show("Installing the iPad graphics. This happens only once.", total > 0 ? (int) (copied * 1000 / total) : 0);
        }
        clean(folder, keep);
        OutputStream out = new FileOutputStream(done);
        try {
            out.write(wanted.getBytes("UTF-8"));
        } finally {
            out.close();
        }
    }

    private File gameFolder() {
        return new File(getExternalFilesDir(null), "assets/AssetBundles");
    }

    /** Le jeu sort ses fichiers de l'OBB quand cette marque manque. */
    private void unpackAgain() {
        new File(gameFolder(), "localVersion.txt").delete();
    }

    /** Un fichier remplacé par celui de l'iPad ne sert plus : environ 300 Mo de moins une fois que le jeu a tout sorti. */
    private void removeDoubles(String list) {
        File game = gameFolder(), folder = new File(getExternalFilesDir(null), "models");
        if (!new File(game, "localVersion.txt").isFile()) return;
        for (String line : list.trim().split("\n")) {
            String path = line.split(" ", 3)[2];
            if (!new File(folder, path).isFile()) {         // effacé à la main : tout remettre
                unpackAgain();
                new File(folder, "models.txt").delete();
                return;
            }
        }
        for (String line : list.trim().split("\n")) {
            String path = line.split(" ", 3)[2];
            new File(game, path).delete();
            if (path.endsWith(".shq")) new File(game, path.substring(0, path.length() - 4) + ".slq").delete();
        }
    }

    private static String read(InputStream in) throws IOException {
        try {
            ByteArrayOutputStream text = new ByteArrayOutputStream();
            byte[] buffer = new byte[8192];
            for (int n; (n = in.read(buffer)) > 0; ) text.write(buffer, 0, n);
            return text.toString("UTF-8");
        } finally {
            in.close();
        }
    }

    /** Retire ce qui reste d'une ancienne liste. */
    private static void clean(File folder, Set<File> keep) {
        File[] files = folder.listFiles();
        if (files == null) return;
        for (File file : files) {
            if (file.isDirectory()) clean(file, keep);
            else if (!keep.contains(file)) file.delete();
        }
    }

    private static void delete(File file) {
        File[] files = file.listFiles();
        if (files != null) for (File one : files) delete(one);
        file.delete();
    }

    // --- Serveur ----------------------------------------------------------------------

    private void waitForServer() {
        show("Starting...", -1);
        problem = null;
        StartProvider.startServer(this);
        new Thread("battlecast-wait") {
            @Override public void run() {
                long limit = System.currentTimeMillis() + 60000;
                while (!gone && System.currentTimeMillis() < limit && problem == null) {
                    if (System.currentTimeMillis() - opened > 2500 && Engine.answers()) {      // le temps de voir le bouton Mods
                        runOnUiThread(new Runnable() {
                            @Override public void run() {
                                if (gone) return;
                                startActivity(new Intent().setClassName(StartActivity.this, GAME));
                                finish();
                            }
                        });
                        return;
                    }
                    try {
                        Thread.sleep(200);
                    } catch (InterruptedException e) {
                        return;
                    }
                }
                if (gone) return;
                offer("The game server did not start.\n" + (problem == null ? "" : problem + "\n") + Engine.lastWords(), "Try again", new Runnable() {
                    @Override public void run() {
                        stopService(new Intent(StartActivity.this, ServerService.class));
                        next();
                    }
                });
            }
        }.start();
    }
}
