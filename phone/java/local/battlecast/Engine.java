package local.battlecast;

import android.content.Context;
import android.content.pm.PackageManager;
import android.net.ConnectivityManager;
import android.net.LinkProperties;
import android.net.Network;
import android.net.NetworkInfo;
import android.system.Os;
import android.util.Log;

import java.io.BufferedReader;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.InetAddress;
import java.net.Proxy;
import java.net.URL;
import java.security.MessageDigest;
import java.util.ArrayDeque;
import java.util.Arrays;

/** Le serveur du jeu : un Python autonome lancé comme programme séparé, à côté du jeu. */
final class Engine {
    static final String TAG = "BattlecastServer";
    static final int PORT = 8000;
    /** Remplacés à chaque mise à jour de l'application. */
    private static final String[] PROGRAM = {
        "stdlib.zip", "cacert.pem", "phone_main.py", "server.py", "battlecast-definitions.txt"};
    private static final String TEXTS = "localization.json";

    private static Process process;
    private static OutputStream lifeline;       // fermée = le serveur s'arrête proprement
    private static final ArrayDeque<String> lastLines = new ArrayDeque<String>();

    private Engine() { }

    static File folder(Context context) {
        return new File(context.getFilesDir(), "battlecast");
    }

    // --- Fichiers ---------------------------------------------------------------------

    /** Copie le serveur hors de l'APK, une fois par version. La partie n'est jamais touchée. */
    static synchronized void prepare(Context context) throws IOException {
        File folder = folder(context);
        if (!folder.isDirectory() && !folder.mkdirs()) throw new IOException("no folder: " + folder);
        String version;
        try {
            version = "" + context.getPackageManager().getPackageInfo(context.getPackageName(), 0).lastUpdateTime;
        } catch (PackageManager.NameNotFoundException e) {
            version = "?";
        }
        File mark = new File(folder, "installed.txt");
        boolean complete = version.equals(readText(mark));
        for (String name : PROGRAM) complete &= new File(folder, name).isFile();
        if (complete) return;
        for (String name : PROGRAM) copyAsset(context, name, new File(folder, name));
        // Les textes peuvent avoir été complétés sur ce téléphone : ne remplacer que l'original.
        File texts = new File(folder, TEXTS), shipped = new File(folder, "localization.sha256");
        if (!texts.isFile() || sha256(texts).equals(readText(shipped))) {
            copyAsset(context, TEXTS, texts);
            writeText(shipped, sha256(texts));
        }
        writeText(mark, version);
    }

    private static void copyAsset(Context context, String name, File target) throws IOException {
        File temporary = new File(target.getPath() + ".new");
        InputStream in = context.getAssets().open("battlecast/" + name);
        try {
            OutputStream out = new FileOutputStream(temporary);
            try {
                byte[] buffer = new byte[65536];
                for (int n; (n = in.read(buffer)) > 0; ) out.write(buffer, 0, n);
            } finally {
                out.close();
            }
        } finally {
            in.close();
        }
        if (!temporary.renameTo(target)) throw new IOException("cannot write " + target);
    }

    private static String readText(File file) {
        try {
            byte[] data = new byte[(int) Math.min(file.length(), 1000)];
            FileInputStream in = new FileInputStream(file);
            try {
                int n = in.read(data);
                return new String(data, 0, Math.max(n, 0), "UTF-8").trim();
            } finally {
                in.close();
            }
        } catch (IOException e) {
            return "";
        }
    }

    private static void writeText(File file, String text) throws IOException {
        FileOutputStream out = new FileOutputStream(file);
        try {
            out.write(text.getBytes("UTF-8"));
        } finally {
            out.close();
        }
    }

    private static String sha256(File file) throws IOException {
        try {
            MessageDigest digest = MessageDigest.getInstance("SHA-256");
            FileInputStream in = new FileInputStream(file);
            try {
                byte[] buffer = new byte[65536];
                for (int n; (n = in.read(buffer)) > 0; ) digest.update(buffer, 0, n);
            } finally {
                in.close();
            }
            StringBuilder text = new StringBuilder();
            for (byte b : digest.digest()) text.append(String.format("%02x", b));
            return text.toString();
        } catch (java.security.NoSuchAlgorithmException e) {
            throw new IOException(e);
        }
    }

    // --- Programme --------------------------------------------------------------------

    private static boolean alive() {
        if (process == null) return false;
        try {
            process.exitValue();
            return false;
        } catch (IllegalThreadStateException e) {
            return true;
        }
    }

    /** Le vrai processeur : un émulateur x86 sait faire tourner le jeu ARM, mais pas ce programme. */
    private static String library() {
        String machine = "";
        try {
            machine = Os.uname().machine;
        } catch (RuntimeException e) {
            Log.w(TAG, "uname", e);
        }
        return machine.startsWith("x86") || machine.matches("i\\d86") ? "libbattlecast_x86.so" : "libbattlecast_arm.so";
    }

    static synchronized void start(final Context context) throws IOException {
        if (alive()) return;
        prepare(context);
        final File folder = folder(context);
        writeDns(context);
        File program = new File(context.getApplicationInfo().nativeLibraryDir, library());
        ProcessBuilder builder = new ProcessBuilder(program.getPath(), new File(folder, "stdlib.zip").getPath(),
                folder.getPath(), new File(folder, "phone_main.py").getPath());
        builder.directory(folder).redirectErrorStream(true);
        builder.environment().put("HOME", folder.getPath());
        builder.environment().put("TMPDIR", context.getCacheDir().getPath());
        note("start " + program);
        process = builder.start();
        lifeline = process.getOutputStream();
        final Process mine = process;
        Thread reader = new Thread("battlecast-log") {
            @Override public void run() {
                follow(mine, new File(folder, "log.txt"));
            }
        };
        reader.setDaemon(true);
        reader.start();
        Thread network = new Thread("battlecast-dns") {
            @Override public void run() {
                // Wi-Fi, 4G... : le serveur relit dns.txt à chaque recherche de nom.
                while (true) {
                    try {
                        Thread.sleep(10000);
                        synchronized (Engine.class) {
                            if (process != mine || !alive()) return;
                        }
                        writeDns(context);
                    } catch (InterruptedException e) {
                        return;
                    } catch (IOException e) {
                        Log.w(TAG, "dns", e);
                    }
                }
            }
        };
        network.setDaemon(true);
        network.start();
    }

    private static void follow(Process process, File log) {
        try {
            BufferedReader in = new BufferedReader(new InputStreamReader(process.getInputStream(), "UTF-8"));
            FileOutputStream out = new FileOutputStream(log);
            long size = 0;
            for (String line; (line = in.readLine()) != null; ) {
                if (line.length() == 0) continue;
                Log.i(TAG, line);
                note(line);
                byte[] data = (line + "\n").getBytes("UTF-8");
                if ((size += data.length) > 1000000) {      // le journal ne grossit pas sans fin
                    out.close();
                    log.renameTo(new File(log.getPath() + ".old"));
                    out = new FileOutputStream(log);
                    size = data.length;
                }
                out.write(data);
            }
            out.close();
        } catch (IOException e) {
            Log.w(TAG, "log", e);
        }
        try {
            note("server stopped, code " + process.waitFor());
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
        }
    }

    private static void note(String line) {
        synchronized (lastLines) {
            lastLines.addLast(line);
            while (lastLines.size() > 12) lastLines.removeFirst();
        }
    }

    /** Dernières lignes du serveur, montrées à l'écran s'il ne démarre pas. */
    static String lastWords() {
        synchronized (lastLines) {
            StringBuilder text = new StringBuilder();
            for (String line : lastLines) text.append(line).append('\n');
            return text.toString();
        }
    }

    static synchronized void stop() {
        if (lifeline != null) {
            try {
                lifeline.close();
            } catch (IOException e) {
                Log.w(TAG, "stop", e);
            }
        }
        lifeline = null;
        process = null;
    }

    static boolean answers() {
        HttpURLConnection connection = null;
        try {
            connection = (HttpURLConnection) new URL("http://127.0.0.1:" + PORT + "/config").openConnection(Proxy.NO_PROXY);
            connection.setConnectTimeout(1000);
            connection.setReadTimeout(5000);
            if (connection.getResponseCode() != 200) return false;
            byte[] start = new byte[4096];
            InputStream in = connection.getInputStream();
            int size = 0;
            for (int n; size < start.length && (n = in.read(start, size, start.length - size)) > 0; ) size += n;
            return new String(start, 0, size, "UTF-8").contains("playerdecks_v2");
        } catch (IOException e) {
            return false;
        } finally {
            if (connection != null) connection.disconnect();
        }
    }

    /** Android n'a pas de fichier avec les serveurs DNS : on le donne au serveur. */
    private static void writeDns(Context context) throws IOException {
        StringBuilder text = new StringBuilder();
        ConnectivityManager manager = (ConnectivityManager) context.getSystemService(Context.CONNECTIVITY_SERVICE);
        try {
            for (Network network : manager.getAllNetworks()) {
                NetworkInfo info = manager.getNetworkInfo(network);
                LinkProperties link = manager.getLinkProperties(network);
                if (info == null || !info.isConnected() || link == null) continue;
                for (InetAddress address : link.getDnsServers()) text.append(address.getHostAddress()).append('\n');
            }
        } catch (RuntimeException e) {
            Log.w(TAG, "network", e);
        }
        File file = new File(folder(context), "dns.txt");
        if (!text.toString().trim().equals(readText(file))) writeText(file, text.toString());
    }
}
