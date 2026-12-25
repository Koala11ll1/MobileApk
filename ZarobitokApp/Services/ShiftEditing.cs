using ZarobitokApp.Localization;
using ZarobitokApp.Models;

namespace ZarobitokApp.Services;

/// <summary>Чиста логіка редагування журналу: перевірки й перенесення тіків. Без MAUI.</summary>
public static class ShiftEditing
{
    public static readonly TimeSpan MaxDuration = TimeSpan.FromHours(48);

    /// <summary>
    /// Текст помилки або null, якщо проміжок можна зберегти. <paramref name="others"/> —
    /// решта записів журналу (без того, що редагується), <paramref name="runningStartUtc"/> —
    /// початок активної зміни, якщо така є.
    /// </summary>
    public static string? Validate(
        IEnumerable<ShiftLogEntry> others, DateTime startUtc, DateTime endUtc,
        DateTime nowUtc, DateTime? runningStartUtc)
    {
        if (endUtc <= startUtc) return L.T("Кінець має бути після початку.");
        if (endUtc - startUtc > MaxDuration) return L.T("Зміна не може бути довшою за 48 годин.");
        if (endUtc > nowUtc) return L.T("Кінець зміни не може бути в майбутньому.");

        foreach (var o in others)
            if (startUtc < o.EndedAtUtc && endUtc > o.StartedAtUtc)
                return L.T("Зміна перетинається з іншою у журналі.");

        if (runningStartUtc is { } rs && endUtc > rs)
            return L.T("Зміна перетинається з поточною (активною).");

        return null;
    }

    /// <summary>
    /// Перевіряє початок нової (або пересунутої) поточної зміни: час, уже оплачений у журналі, не можна
    /// рахувати вдруге. Пікер дає час без секунд, тож накладку до хвилини просто підтягуємо до кінця попередньої.
    /// </summary>
    public static (DateTime StartUtc, string? Error) ResolveStart(
        IEnumerable<ShiftLogEntry> log, DateTime startUtc, DateTime nowUtc)
    {
        var busyUntil = log.Select(e => e.EndedAtUtc).Where(end => end > startUtc).DefaultIfEmpty(startUtc).Max();
        if (busyUntil == startUtc) return (startUtc, null);

        return busyUntil - startUtc < TimeSpan.FromMinutes(1) && busyUntil <= nowUtc
            ? (busyUntil, null)
            : (startUtc, L.T("Зміна перетинається з іншою у журналі."));
    }

    // Проміжок зміни включає обидва краї, тому тік рівно на межі двох сусідніх змін порахувався б двічі.
    // Усі тіки «заднім числом» ставимо на мить (100 нс) усередину зміни.
    private static readonly TimeSpan Inside = TimeSpan.FromTicks(1);

    /// <summary>Час для тіка, доданого до вже завершеної зміни.</summary>
    public static DateTime LastMomentOf(DateTime endUtc) => endUtc - Inside;

    /// <summary>
    /// Відсуває від країв тіки, збережені старими версіями рівно на межі зміни. Старі версії ставили їх
    /// на кінець зміни, тож спільна межа дістається тій, що закінчилась. Null — міняти нічого.
    /// </summary>
    public static List<ExtraTick>? SettleTicks(IReadOnlyCollection<ExtraTick> ticks, IReadOnlyCollection<ShiftLogEntry> log)
    {
        var ends = log.Select(e => e.EndedAtUtc).ToHashSet();
        var starts = log.Select(e => e.StartedAtUtc).ToHashSet();
        if (!ticks.Any(t => ends.Contains(t.AtUtc) || starts.Contains(t.AtUtc))) return null;

        return ticks.Select(t =>
            ends.Contains(t.AtUtc) ? t with { AtUtc = t.AtUtc - Inside }
            : starts.Contains(t.AtUtc) ? t with { AtUtc = t.AtUtc + Inside }
            : t).ToList();
    }

    /// <summary>
    /// Тіки зі старого проміжку лишаються з тією самою зміною: якщо проміжок
    /// звузили, тіки поза ним підтягуються до найближчого краю нового.
    /// </summary>
    public static List<ExtraTick> MoveTicks(
        IEnumerable<ExtraTick> ticks,
        DateTime oldStart, DateTime oldEnd, DateTime newStart, DateTime newEnd)
    {
        var first = newStart + Inside;
        var last = newEnd - Inside;
        return ticks.Select(t =>
            t.AtUtc >= oldStart && t.AtUtc <= oldEnd
                ? t with { AtUtc = t.AtUtc < first ? first : t.AtUtc > last ? last : t.AtUtc }
                : t).ToList();
    }

    /// <summary>
    /// Перетворює введені місцеві час початку й кінця на UTC-проміжок. Дата береться
    /// з <paramref name="startDateLocal"/>; якщо кінець не пізніше за початок —
    /// зміна нічна, і кінець припадає на наступну добу.
    /// </summary>
    public static (DateTime StartUtc, DateTime EndUtc) ResolveRange(
        DateTime startDateLocal, TimeSpan startTime, TimeSpan endTime)
    {
        var start = DateTime.SpecifyKind(startDateLocal.Date + startTime, DateTimeKind.Local);
        var end = DateTime.SpecifyKind(startDateLocal.Date + endTime, DateTimeKind.Local);
        if (end <= start) end = end.AddDays(1);
        return (start.ToUniversalTime(), end.ToUniversalTime());
    }

    /// <summary>Перерва запису: збережена або (для старих записів) виведена з суми.</summary>
    public static int BreakOf(ShiftLogEntry e)
    {
        if (e.BreakMinutes is { } b) return Math.Max(0, b);
        if (e.RatePerHour <= 0) return 0;

        var paidSeconds = (double)(e.Earned / e.RatePerHour * 3600m);
        var breakMinutes = (e.Duration.TotalSeconds - paidSeconds) / 60;
        return (int)Math.Max(0, Math.Round(breakMinutes));
    }

    /// <summary>
    /// Ставки для перерахунку запису: збережений у ньому розклад. У старих записах розкладу немає —
    /// беремо той варіант (поточний розклад або рівна ставка), який відтворює збережену суму.
    /// </summary>
    public static ShiftState RatesFor(ShiftState current, ShiftLogEntry e)
    {
        if (e.Rules is { } r)
            return new ShiftState
            {
                RatePerHour = e.RatePerHour,
                WeekendRate = r.WeekendRate,
                NightRate = r.NightRate,
                NightStartHour = r.NightStartHour,
                NightEndHour = r.NightEndHour
            };

        var scheduled = RatesFor(current, e.RatePerHour);
        var flat = new ShiftState { RatePerHour = e.RatePerHour };

        // Виведена з суми перерва округлена до хвилини — на стільки ж може розійтись і сума.
        var tolerance = 0.01m + (e.BreakMinutes is null ? e.RatePerHour / 60m : 0m);
        bool Matches(ShiftState s) => Math.Abs(
            EarningsCalculator.EarnedForRange(s, e.StartedAtUtc, e.EndedAtUtc, BreakOf(e)) - e.Earned) <= tolerance;

        return !Matches(scheduled) && Matches(flat) ? flat : scheduled;
    }

    /// <summary>Ставки для перерахунку запису: його власна базова + поточний розклад.</summary>
    public static ShiftState RatesFor(ShiftState current, decimal baseRate) => new()
    {
        RatePerHour = baseRate,
        WeekendRate = current.WeekendRate,
        NightRate = current.NightRate,
        NightStartHour = current.NightStartHour,
        NightEndHour = current.NightEndHour
    };

    /// <summary>
    /// Найближчий момент нагадування (місцевий час): сьогодні о заданий час,
    /// якщо він ще попереду, інакше завтра.
    /// </summary>
    public static DateTime NextReminder(DateTime localNow, int minutesFromMidnight)
    {
        var today = localNow.Date.AddMinutes(minutesFromMidnight);
        return today > localNow ? today : today.AddDays(1);
    }
}
