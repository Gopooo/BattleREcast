package local.battlecast;

import android.app.Notification;
import android.app.PendingIntent;
import android.app.Service;
import android.content.Intent;
import android.os.IBinder;
import android.util.Log;

/** Garde le serveur en vie pendant le jeu, même quand une page s'ouvre dans le navigateur. */
public class ServerService extends Service {
    @Override public int onStartCommand(Intent intent, int flags, int id) {
        Notification.Builder builder = new Notification.Builder(this)
                .setSmallIcon(getApplicationInfo().icon)
                .setContentTitle("Skylanders Battlecast")
                .setContentText("The game server is running on this device.")
                .setOngoing(true);
        Intent open = getPackageManager().getLaunchIntentForPackage(getPackageName());
        if (open != null) builder.setContentIntent(PendingIntent.getActivity(this, 0, open, 0x04000000));   // FLAG_IMMUTABLE
        startForeground(8000, builder.build());
        new Thread("battlecast-start") {
            @Override public void run() {
                try {
                    Engine.start(getApplicationContext());
                } catch (Exception e) {
                    Log.e(Engine.TAG, "start", e);
                    StartActivity.problem = e.toString();
                }
            }
        }.start();
        return START_NOT_STICKY;
    }

    @Override public void onTaskRemoved(Intent root) {
        stopSelf();                 // l'application a été balayée de l'écran
    }

    @Override public void onDestroy() {
        Engine.stop();
        super.onDestroy();
    }

    @Override public IBinder onBind(Intent intent) {
        return null;
    }
}
