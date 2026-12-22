using ZarobitokApp.Localization;
using Android.App;
using Android.Content;
using Android.OS;
using ZarobitokApp.Services;

namespace ZarobitokApp.Platforms.Android;

public static class NotificationHelper
{
    private const string ChannelId = "zarobitok_events";
    private const int EndNotificationId = 9101;

    /// <summary>«Зміну завершено» із сумою за день, якому належить зміна (вона могла закінчитись ще вчора).</summary>
    public static void ShowShiftEnd(Context context, DateTime endedAtUtc)
    {
        var s = ShiftStore.Load();
        L.Use(s.Language);   // процес міг стартувати з нуля (будильник, ребут)

        var day = endedAtUtc.ToLocalTime().Date;
        var total = StatsCalculator.LastDays(
            ShiftStore.LoadLog(), ShiftStore.LoadExtraItems(), ShiftStore.LoadExtraTicks(), day, 1)[0].Total;
        var amount = EarningsCalculator.Format(total, s.Currency);

        Show(context, EndNotificationId, L.T("Зміну завершено"),
            day == DateTime.Today ? L.F("Сьогодні зароблено {0}", amount) : L.F("За {0:dd.MM} зароблено {1}", day, amount));
    }

    public static void Show(Context context, int id, string title, string text)
    {
        var manager = (NotificationManager?)context.GetSystemService(Context.NotificationService);
        if (manager is null) return;

        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
        {
            manager.CreateNotificationChannel(
                new NotificationChannel(ChannelId, L.T("Нагадування"), NotificationImportance.Default));
        }

        var open = PendingIntent.GetActivity(
            context, 0,
            new Intent(context, typeof(MainActivity)).SetFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop),
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        var builder = Build.VERSION.SdkInt >= BuildVersionCodes.O
            ? new Notification.Builder(context, ChannelId)
            : new Notification.Builder(context);

        builder
            .SetSmallIcon(global::Android.Resource.Drawable.IcDialogInfo)
            .SetContentTitle(title)
            .SetContentText(text)
            .SetContentIntent(open)
            .SetAutoCancel(true);

        // Без дозволу POST_NOTIFICATIONS (Android 13+) система просто не покаже сповіщення.
        manager.Notify(id, builder.Build());
    }
}
