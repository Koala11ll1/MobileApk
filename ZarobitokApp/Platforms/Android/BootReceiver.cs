using Android.App;
using Android.Content;
using ZarobitokApp.Services;

namespace ZarobitokApp.Platforms.Android;

/// <summary>
/// Після ребуту всі будильники стерті, але час старту зміни збережено.
/// Відновлюємо розклад — сума не губиться, бо рахується від часу старту.
/// Те саме, коли змінились годинник, часовий пояс чи мова: від них залежать «сьогодні»
/// на віджеті, час нагадування й тексти.
/// </summary>
[BroadcastReceiver(Name = "com.zarobitok.app.BootReceiver", Exported = true, Enabled = true, Permission = "android.permission.RECEIVE_BOOT_COMPLETED")]
[IntentFilter(new[]
{
    Intent.ActionBootCompleted,
    "android.intent.action.QUICKBOOT_POWERON",
    Intent.ActionMyPackageReplaced,
    Intent.ActionTimeChanged,
    Intent.ActionTimezoneChanged,
    Intent.ActionLocaleChanged
})]
public class BootReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null) return;
        if (intent?.Action == Intent.ActionTimezoneChanged) TimeZoneInfo.ClearCachedData();

        WidgetScheduler.Sync(context);
        EarningsWidget.RefreshAll(context);
    }
}
