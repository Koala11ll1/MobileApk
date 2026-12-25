package t.host;

import android.app.Activity;
import android.appwidget.*;
import android.content.*;
import android.os.Bundle;
import android.widget.*;

/** Тимчасово: тримає на екрані віджет «Заробітку», щоб перевірити його на емуляторі. */
public class HostActivity extends Activity {
    private AppWidgetHost host;

    @Override protected void onCreate(Bundle b) {
        super.onCreate(b);
        AppWidgetManager m = AppWidgetManager.getInstance(this);
        host = new AppWidgetHost(this, 77);
        SharedPreferences p = getSharedPreferences("h", 0);
        int id = p.getInt("id", 0);
        LinearLayout root = new LinearLayout(this);
        root.setPadding(40, 300, 40, 40);
        if (id == 0 || m.getAppWidgetInfo(id) == null) {
            id = host.allocateAppWidgetId();
            boolean ok = m.bindAppWidgetIdIfAllowed(id, new ComponentName("com.zarobitok.app", "com.zarobitok.app.EarningsWidget"));
            if (!ok) { TextView t = new TextView(this); t.setText("BIND FAILED"); setContentView(t); return; }
            p.edit().putInt("id", id).commit();
        }
        float d = getResources().getDisplayMetrics().density;
        root.addView(host.createView(getApplicationContext(), id, m.getAppWidgetInfo(id)), (int) (320 * d), (int) (110 * d));
        setContentView(root);
    }

    @Override protected void onStart() { super.onStart(); host.startListening(); }
    @Override protected void onStop() { super.onStop(); host.stopListening(); }
}
