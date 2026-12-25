using Android.App;
using Android.Content;
using Android.OS;
using ZarobitokApp.Services;

namespace ZarobitokApp.Platforms.Android;

/// <summary>
/// Оновлює ЛИШЕ суму у віджеті. Час тікає сам через Chronometer,
/// тому тут не потрібні ні сервіс, ні щосекундні пробудження.
///
/// Свідомо використовуємо будильники БЕЗ Wakeup: якщо екран
/// вимкнено — віджета ніхто не бачить, і будити пристрій немає сенсу.
/// Звідси майже нульова витрата батареї і байдужість до Samsung Device Care.
/// Віджета на головному екрані немає — немає й будильників: кінець зміни
/// ловить окремий одноразовий (NotificationScheduler).
/// </summary>
public static class WidgetScheduler
{
    /// <summary>
    /// 60 с, бо система все одно піднімає коротші інтервали
    /// SetRepeating до хвилини (API 19+). Не боремося з платформою.
    /// </summary>
    private const long IntervalMs = 60_000;

    /// <summary>Найвужче вікно неточного будильника, яке дозволяє Android 12+. Звичайний Set() міг би запізнитись на годину.</summary>
    private const long WindowMs = 10 * 60_000;

    private const int RequestCode = 7001;

    public static void Stop(Context context)
        => ((AlarmManager?)context.GetSystemService(Context.AlarmService))?.Cancel(BuildPendingIntent(context));

    /// <summary>Привести будильники до поточного стану: після старту/стопу, зміни налаштувань, ребуту, відкриття апки.</summary>
    public static void Sync(Context context)
    {
        if (!EarningsWidget.IsPlaced(context)) Stop(context);
        else if (ShiftStore.Load().IsRunning) EveryMinute(context);
        else AtMidnight(context);

        // Усі місця, що міняють розклад (старт/стоп, налаштування, ребут, відкриття
        // апки), вже викликають саме цей метод — тож сповіщення чіпляємо тут.
        NotificationScheduler.Sync(context);
    }

    private static void EveryMinute(Context context)
        => ((AlarmManager?)context.GetSystemService(Context.AlarmService))?.SetRepeating(
            AlarmType.ElapsedRealtime,          // не будить пристрій
            SystemClock.ElapsedRealtime() + IntervalMs,
            IntervalMs,
            BuildPendingIntent(context));

    /// <summary>Зміна не йде — сума за день зміниться лише опівночі, коли «сьогодні» почнеться з нуля.</summary>
    private static void AtMidnight(Context context)
        => ((AlarmManager?)context.GetSystemService(Context.AlarmService))?.SetWindow(
            AlarmType.Rtc,                      // теж не будить: спрацює, коли телефон прокинеться
            new DateTimeOffset(DateTime.Today.AddDays(1)).ToUnixTimeMilliseconds() + 1000,
            WindowMs,
            BuildPendingIntent(context));

    private static PendingIntent BuildPendingIntent(Context context)
    {
        var intent = new Intent(context, typeof(EarningsWidget));
        intent.SetAction(EarningsWidget.ActionTick);

        return PendingIntent.GetBroadcast(
            context, RequestCode, intent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;
    }
}
