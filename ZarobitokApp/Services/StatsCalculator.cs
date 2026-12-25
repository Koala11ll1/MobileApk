using ZarobitokApp.Models;

namespace ZarobitokApp.Services;

public sealed record MonthStats(
    decimal Total,
    TimeSpan Worked,
    int Shifts,
    int ShiftDays,
    decimal PerHour,
    decimal PerShift);

/// <summary>Завершені зміни одного дня.</summary>
public sealed record DayTotals(decimal Earned, TimeSpan Worked, int Shifts);

/// <summary>Статистика з журналу. Зміна належить дню її ЗАВЕРШЕННЯ (як усюди в апці).</summary>
public static class StatsCalculator
{
    public static decimal ShiftTotal(ShiftLogEntry e, TicksIndex ticks)
        => e.Earned + ticks.Total(e.StartedAtUtc, e.EndedAtUtc);

    /// <summary>Сума змін, розкладена на заробіток за ставкою і допзаробіток (Base + Extras = сума ShiftTotal).</summary>
    public static (decimal Base, decimal Extras) Split(IEnumerable<ShiftLogEntry> entries, TicksIndex ticks)
    {
        decimal b = 0, x = 0;
        foreach (var e in entries)
        {
            b += e.Earned;
            x += ticks.Total(e.StartedAtUtc, e.EndedAtUtc);
        }
        return (b, x);
    }

    /// <summary>Підсумок завершених змін за місцевий день (без поточної, що ще триває).</summary>
    public static DayTotals ForDay(IEnumerable<ShiftLogEntry> log, TicksIndex extras, DateTime day)
    {
        var earned = 0m;
        var worked = TimeSpan.Zero;
        var shifts = 0;

        foreach (var e in log)
        {
            if (EndLocal(e).Date != day.Date) continue;
            earned += ShiftTotal(e, extras);
            worked += e.Duration;
            shifts++;
        }
        return new DayTotals(earned, worked, shifts);
    }

    public static MonthStats ForMonth(IEnumerable<ShiftLogEntry> log, TicksIndex extras, int year, int month)
    {
        var entries = log
            .Where(e => EndLocal(e) is var d && d.Year == year && d.Month == month)
            .ToList();

        var total = entries.Sum(e => ShiftTotal(e, extras));
        var worked = entries.Aggregate(TimeSpan.Zero, (sum, e) => sum + e.Duration);
        var days = entries.Select(e => EndLocal(e).Date).Distinct().Count();
        var hours = (decimal)worked.TotalHours;

        return new MonthStats(
            total,
            worked,
            entries.Count,
            days,
            hours > 0 ? total / hours : 0m,
            entries.Count > 0 ? total / entries.Count : 0m);
    }

    /// <summary>Підсумки за останні <paramref name="days"/> днів, включно з today, від старого до нового.</summary>
    public static List<(DateTime Day, decimal Total)> LastDays(
        IEnumerable<ShiftLogEntry> log, TicksIndex extras, DateTime today, int days)
    {
        // Групуємо журнал за днем один раз, а не фільтруємо весь журнал для кожного дня.
        var byDay = log
            .GroupBy(e => EndLocal(e).Date)
            .ToDictionary(g => g.Key, g => g.Sum(e => ShiftTotal(e, extras)));

        return Enumerable.Range(0, days)
            .Select(i => today.Date.AddDays(i - (days - 1)))
            .Select(day => (day, byDay.GetValueOrDefault(day, 0m)))
            .ToList();
    }

    /// <summary>
    /// Місяці для вибору в статистиці: поточний і всі, де завершувалась хоч одна зміна чи був підробіток, від нових до старих
    /// (перше число місяця). Майбутні місяці (збита дата) не показуємо.
    /// </summary>
    public static List<DateTime> MonthsWithData(
        IEnumerable<ShiftLogEntry> log, DateTime today, IEnumerable<SideJob>? sideJobs = null)
    {
        var current = new DateTime(today.Year, today.Month, 1);
        return log
            .Select(EndLocal)
            .Concat((sideJobs ?? Array.Empty<SideJob>()).Select(j => j.Date))
            .Select(d => new DateTime(d.Year, d.Month, 1))
            .Append(current)
            .Where(m => m <= current)
            .Distinct()
            .OrderByDescending(m => m)
            .ToList();
    }

    /// <summary>Сума після податку. Відсоток обмежений 0..100.</summary>
    public static decimal Net(decimal gross, decimal taxPercent)
        => gross * (1m - Math.Clamp(taxPercent, 0m, 100m) / 100m);

    private static DateTime EndLocal(ShiftLogEntry e) => e.EndedAtUtc.ToLocalTime();
}
