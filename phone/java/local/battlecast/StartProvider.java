package local.battlecast;

import android.app.Activity;
import android.app.Application;
import android.content.ContentProvider;
import android.content.ContentValues;
import android.content.Context;
import android.content.Intent;
import android.database.Cursor;
import android.net.Uri;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.util.Log;

/**
 * Créé par Android avant tout le reste de l'application. Suit les écrans du jeu : le serveur
 * tourne quand un écran est visible, et s'arrête après 10 minutes en arrière-plan.
 */
public class StartProvider extends ContentProvider implements Application.ActivityLifecycleCallbacks {
    private static final long BACKGROUND = 10 * 60 * 1000;
    private final Handler handler = new Handler(Looper.getMainLooper());
    private int visible;
    private final Runnable sleep = new Runnable() {
        @Override public void run() {
            Context context = getContext();
            context.stopService(new Intent(context, ServerService.class));
        }
    };

    @Override public boolean onCreate() {
        Context application = getContext().getApplicationContext();
        if (application instanceof Application) ((Application) application).registerActivityLifecycleCallbacks(this);
        return true;
    }

    static void startServer(Context context) {
        try {
            context.startService(new Intent(context, ServerService.class));
        } catch (RuntimeException e) {
            Log.e(Engine.TAG, "service", e);
            StartActivity.problem = e.toString();
        }
    }

    @Override public void onActivityStarted(Activity activity) {
        visible++;
        handler.removeCallbacks(sleep);
        if (activity instanceof ModsActivity) return;       // le serveur lit les mods en démarrant : pas avant "Play"
        ModsActivity.gameStarted = true;
        startServer(activity);
    }

    @Override public void onActivityStopped(Activity activity) {
        if (--visible <= 0) {
            visible = 0;
            handler.postDelayed(sleep, BACKGROUND);
        }
    }

    @Override public void onActivityCreated(Activity activity, Bundle state) { }
    @Override public void onActivityResumed(Activity activity) { }
    @Override public void onActivityPaused(Activity activity) { }
    @Override public void onActivitySaveInstanceState(Activity activity, Bundle state) { }
    @Override public void onActivityDestroyed(Activity activity) { }

    @Override public Cursor query(Uri uri, String[] columns, String where, String[] values, String order) { return null; }
    @Override public String getType(Uri uri) { return null; }
    @Override public Uri insert(Uri uri, ContentValues values) { return null; }
    @Override public int delete(Uri uri, String where, String[] values) { return 0; }
    @Override public int update(Uri uri, ContentValues content, String where, String[] values) { return 0; }
}
