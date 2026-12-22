using ZarobitokApp.Localization;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ZarobitokApp.Models;

namespace ZarobitokApp.Services;

/// <summary>Усі дані апки одним об'єктом — для резервної копії.</summary>
public sealed record BackupData(
    int Version,
    ShiftState State,
    List<ShiftLogEntry> Log,
    List<ExtraItem> Items,
    List<ExtraTick> Ticks,
    List<SideJob>? SideJobs = null);   // з'явився пізніше — старі копії без нього теж відновлюються

/// <summary>Експорт у CSV і резервна копія в JSON. Без залежностей від MAUI.</summary>
public static class DataExport
{
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Ім'я з часом: кілька копій за день не плутаються й сортуються за датою.</summary>
    public static string BackupFileName(DateTime local)
        => $"zarobitok-backup-{local.ToString("yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture)}.json";

    public static string ToBackupJson(
        ShiftState state, List<ShiftLogEntry> log, List<ExtraItem> items, List<ExtraTick> ticks,
        List<SideJob>? sideJobs = null)
        => JsonSerializer.Serialize(new BackupData(CurrentVersion, state, log, items, ticks, sideJobs ?? new List<SideJob>()), Json);

    /// <summary>
    /// Розбирає й перевіряє резервну копію. Повертає null, якщо файл не наш,
    /// пошкоджений або містить значення, що поламають апку (див. межі налаштувань).
    /// </summary>
    public static BackupData? FromBackupJson(string json)
    {
        try
        {
            var data = JsonSerializer.Deserialize<BackupData>(json, Json);
            if (data is null || data.Version != CurrentVersion
                || data.State is null || data.Log is null || data.Items is null || data.Ticks is null)
                return null;

            var s = data.State;
            if (s.RatePerHour is < 0 or > Limits.MaxRate
                || s.PlannedHours is <= 0 or > Limits.MaxPlannedHours
                || s.UnpaidBreakMinutes is < 0 or > Limits.MaxBreakMinutes
                || s.NightStartHour is < 0 or > 23
                || s.NightEndHour is < 0 or > 23
                || s.ReminderMinutes is < 0 or >= 24 * 60
                || s.WeekendRate is < 0 or > Limits.MaxRate
                || s.NightRate is < 0 or > Limits.MaxRate
                || s.TaxPercent is < 0 or > 100
                || s.MonthlyGoal is < 0 or > Limits.MaxRate * 100
                || s.Currency is null)
                return null;

            // Дублі типів і порожні чи безглузді записи поламали б підрахунки вже після відновлення.
            if (!data.Log.All(IsValid)
                || !data.Items.All(i => i is { Label: not null, UnitPrice: >= 0 and <= Limits.MaxPrice })
                || data.Items.DistinctBy(i => i.Id).Count() != data.Items.Count
                || !data.Ticks.All(t => t is { Delta: >= -Limits.MaxTickDelta and <= Limits.MaxTickDelta }
                                        && t.UnitPrice is null or (>= 0 and <= Limits.MaxPrice)))
                return null;

            if (data.SideJobs is { } jobs && !jobs.All(SideJobs.IsValid))
                return null;

            return data;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsValid(ShiftLogEntry? e)
        => e is not null
           && e.EndedAtUtc >= e.StartedAtUtc
           && e.RatePerHour is >= 0 and <= Limits.MaxRate
           && e.Earned is >= 0 and <= Limits.MaxEarned
           && (e.Rules is not { } r
               || (r.WeekendRate is null or (>= 0 and <= Limits.MaxRate)
                   && r.NightRate is null or (>= 0 and <= Limits.MaxRate)
                   && r.NightStartHour is >= 0 and <= 23
                   && r.NightEndHour is >= 0 and <= 23));

    /// <summary>
    /// CSV для Excel/Sheets: роздільник ';' (так він відкривається в українській
    /// локалі), числа з крапкою, дати у місцевому часі. Підробіток — окремою таблицею під змінами.
    /// </summary>
    public static string ToCsv(
        IEnumerable<ShiftLogEntry> log, IEnumerable<ExtraItem> items, IEnumerable<ExtraTick> ticks,
        string currency, IEnumerable<SideJob>? sideJobs = null)
    {
        var itemList = items.ToList();
        var tickList = ticks.ToList();
        var inv = CultureInfo.InvariantCulture;

        var sb = new StringBuilder();
        sb.AppendLine(L.F("Дата;Початок;Кінець;Годин;Ставка ({0}/год);За час;Допзаробіток;Разом", Clean(currency)));

        foreach (var e in log.OrderBy(x => x.StartedAtUtc))
        {
            var start = e.StartedAtUtc.ToLocalTime();
            var end = e.EndedAtUtc.ToLocalTime();
            var extras = EarningsCalculator.TicksTotal(itemList, tickList, e.StartedAtUtc, e.EndedAtUtc);

            sb.AppendLine(string.Join(';',
                end.ToString("yyyy-MM-dd", inv),
                start.ToString("yyyy-MM-dd HH:mm", inv),
                end.ToString("yyyy-MM-dd HH:mm", inv),
                e.Duration.TotalHours.ToString("0.00", inv),
                e.RatePerHour.ToString("0.##", inv),
                e.Earned.ToString("0.00", inv),
                extras.ToString("0.00", inv),
                (e.Earned + extras).ToString("0.00", inv)));
        }

        var jobs = (sideJobs ?? Array.Empty<SideJob>()).OrderBy(j => j.Date).ToList();
        if (jobs.Count == 0) return sb.ToString();

        sb.AppendLine();
        sb.AppendLine(L.F("Дата;Підробіток;Годин;Ставка ({0}/год);Разом", Clean(currency)));
        foreach (var j in jobs)
            sb.AppendLine(string.Join(';',
                j.Date.ToString("yyyy-MM-dd", inv),
                Clean(j.Title),
                j.Hours.ToString("0.00", inv),
                j.RatePerHour.ToString("0.##", inv),
                j.Earned.ToString("0.00", inv)));

        return sb.ToString();
    }

    // Валюта й назва — довільний текст користувача; ';', лапки чи перенос зламали б колонки.
    private static string Clean(string s) => s.Replace(';', ',').Replace('"', '\'').Replace('\n', ' ').Replace('\r', ' ');
}

/// <summary>Допустимі межі налаштувань — одні й ті самі для екрана й для відновлення з копії.</summary>
public static class Limits
{
    public const decimal MaxRate = 1_000_000m;
    public const decimal MaxPrice = 1_000_000_000m;
    public const decimal MaxEarned = 1_000_000_000_000m;
    public const int MaxTickDelta = 1_000_000;
    public const double MaxPlannedHours = 48;
    public const int MaxBreakMinutes = 24 * 60;
}
