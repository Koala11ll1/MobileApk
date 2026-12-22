using ZarobitokApp.Localization;
using ZarobitokApp.Models;
using ZarobitokApp.Services;

namespace ZarobitokApp.Tests;

[Collection("Language")]   // тексти помилок беруться через L — мова спільна з іншими тестами
public class SideJobTests
{
    public SideJobTests() => L.Use("uk");

    private static SideJob Job(int month, int day, decimal hours, decimal rate, string title = "Доставка")
        => new(Guid.NewGuid(), new DateTime(2026, month, day), title, hours, rate);

    [Theory]
    [InlineData("4", 4)]
    [InlineData("2.5", 2.5)]
    [InlineData("2,5", 2.5)]
    [InlineData(" 2:30 ", 2.5)]
    [InlineData("0:45", 0.75)]
    public void Hours_accept_decimals_and_hours_with_minutes(string text, double expected)
    {
        Assert.True(SideJobs.TryParseHours(text, out var h));
        Assert.Equal((decimal)expected, h);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("2:75")]
    [InlineData("2:")]
    [InlineData("-1:30")]
    public void Bad_hours_are_rejected(string text) => Assert.False(SideJobs.TryParseHours(text, out _));

    [Theory]
    [InlineData(4, "4")]
    [InlineData(2.5, "2:30")]
    [InlineData(0.75, "0:45")]
    [InlineData(1.99999, "2")]
    public void Hours_are_shown_as_hours_and_minutes(double hours, string expected)
        => Assert.Equal(expected, SideJobs.FormatHours((decimal)hours));

    [Fact]
    public void Earned_is_hours_times_rate_rounded_to_kopecks()
    {
        Assert.Equal(375m, Job(3, 1, 2.5m, 150m).Earned);
        Assert.Equal(33.33m, Job(3, 1, 1m / 3m, 100m).Earned);
    }

    [Fact]
    public void Validation_catches_empty_title_and_impossible_hours()
    {
        Assert.Null(SideJobs.Validate("Ремонт", 4, 200));
        Assert.NotNull(SideJobs.Validate("  ", 4, 200));
        Assert.NotNull(SideJobs.Validate("Ремонт", 0, 200));
        Assert.NotNull(SideJobs.Validate("Ремонт", 25, 200));
        Assert.NotNull(SideJobs.Validate("Ремонт", 4, -1));
        Assert.NotNull(SideJobs.Validate(new string('x', 61), 4, 200));
    }

    [Fact]
    public void Month_totals_only_count_that_month()
    {
        var jobs = new[] { Job(3, 1, 4, 100), Job(3, 31, 2.5m, 200), Job(4, 1, 8, 100), Job(2, 28, 1, 100) };

        var m = SideJobs.ForMonth(jobs, 2026, 3);

        Assert.Equal(900m, m.Total);
        Assert.Equal(6.5m, m.Hours);
        Assert.Equal(2, m.Count);
        Assert.Equal(new SideJobMonth(0, 0, 0), SideJobs.ForMonth(jobs, 2026, 5));
    }

    [Fact]
    public void Backup_keeps_side_jobs_and_old_backups_without_them_still_restore()
    {
        var state = new ShiftState { RatePerHour = 100m };
        var jobs = new List<SideJob> { Job(3, 1, 4, 150) };

        var back = DataExport.FromBackupJson(DataExport.ToBackupJson(state, new(), new(), new(), jobs));
        Assert.NotNull(back);
        Assert.Equal(jobs, back!.SideJobs);

        // Копія, зроблена до появи підробітку: поля SideJobs немає зовсім.
        var old = """{"Version":1,"State":{"RatePerHour":100,"PlannedHours":8},"Log":[],"Items":[],"Ticks":[]}""";
        var restored = DataExport.FromBackupJson(old);
        Assert.NotNull(restored);
        Assert.Null(restored!.SideJobs);
    }

    [Fact]
    public void Backup_with_broken_side_job_is_rejected()
    {
        var jobs = new List<SideJob> { Job(3, 1, 1000, 150) };
        Assert.Null(DataExport.FromBackupJson(DataExport.ToBackupJson(new ShiftState(), new(), new(), new(), jobs)));
    }

    [Theory]
    [InlineData("2026-12-01T00:00:00+14:00")]
    [InlineData("2026-12-01T00:00:00-11:00")]
    [InlineData("2026-12-01T00:00:00")]
    [InlineData("2026-12-01")]
    public void Day_stays_the_same_in_any_time_zone(string stored)
    {
        var json = $$"""{"Id":"{{Guid.NewGuid()}}","Date":"{{stored}}","Title":"Ремонт","Hours":4,"RatePerHour":100}""";
        var job = System.Text.Json.JsonSerializer.Deserialize<SideJob>(json)!;

        Assert.Equal(new DateTime(2026, 12, 1), job.Date);
        Assert.Contains("\"Date\":\"2026-12-01\"", System.Text.Json.JsonSerializer.Serialize(job));
    }

    [Theory]
    [InlineData("2:30", "100", 250)]
    [InlineData("4", "0", 0)]
    public void Preview_shows_the_sum(string hours, string rate, int expected)
        => Assert.Equal(expected, SideJobs.Preview(hours, rate));

    [Theory]
    [InlineData("99999999999999999999", "99999999999999999999")]   // добуток не влазить у decimal
    [InlineData("4", "99999999999999999999")]
    [InlineData("0", "100")]
    [InlineData("", "100")]
    [InlineData("4", null)]
    public void Preview_is_empty_for_impossible_input(string? hours, string? rate)
        => Assert.Null(SideJobs.Preview(hours, rate));

    [Fact]
    public void Csv_lists_side_jobs_in_their_own_table()
    {
        var csv = DataExport.ToCsv(Array.Empty<ShiftLogEntry>(), Array.Empty<ExtraItem>(), Array.Empty<ExtraTick>(), "₴",
            new[] { Job(3, 2, 2.5m, 200, "Ремонт; \"дах\"") });

        Assert.Contains("Дата;Підробіток;Годин;Ставка (₴/год);Разом", csv);
        Assert.Contains("2026-03-02;Ремонт, 'дах';2.50;200;500.00", csv);
    }

    [Fact]
    public void Months_with_only_side_jobs_can_be_picked()
    {
        var months = StatsCalculator.MonthsWithData(
            Array.Empty<ShiftLogEntry>(), new DateTime(2026, 5, 10), new[] { Job(3, 2, 4, 100), Job(3, 9, 4, 100) });

        Assert.Equal(new[] { new DateTime(2026, 5, 1), new DateTime(2026, 3, 1) }, months);
    }

    private static BackupData Backup(List<ShiftLogEntry>? log = null, List<ExtraItem>? items = null, List<ExtraTick>? ticks = null)
        => new(DataExport.CurrentVersion, new ShiftState(), log ?? new(), items ?? new(), ticks ?? new());

    private static BackupData? RoundTrip(BackupData b)
        => DataExport.FromBackupJson(System.Text.Json.JsonSerializer.Serialize(b));

    [Fact]
    public void Backup_with_records_that_would_break_the_app_is_rejected()
    {
        var item = new ExtraItem(Guid.NewGuid(), "x", 10m);
        var t = new DateTime(2026, 3, 1, 9, 0, 0, DateTimeKind.Utc);

        Assert.NotNull(RoundTrip(Backup(
            new() { new(t, t.AddHours(8), 100m, 800m) }, new() { item }, new() { new(Guid.NewGuid(), item.Id, t, 1) })));

        Assert.Null(RoundTrip(Backup(items: new() { item, item })));
        Assert.Null(RoundTrip(Backup(items: new() { null! })));
        Assert.Null(RoundTrip(Backup(items: new() { item with { UnitPrice = decimal.MaxValue } })));
        Assert.Null(RoundTrip(Backup(ticks: new() { null! })));
        Assert.Null(RoundTrip(Backup(ticks: new() { new(Guid.NewGuid(), item.Id, t, 1, decimal.MaxValue) })));
        Assert.Null(RoundTrip(Backup(log: new() { null! })));
        Assert.Null(RoundTrip(Backup(log: new() { new(t, t.AddHours(-1), 100m, 0m) })));
        Assert.Null(RoundTrip(Backup() with { SideJobs = new() { null! } }));
    }

    [Fact]
    public void Backup_file_names_are_unique_within_a_day_and_sort_by_time()
    {
        var morning = DataExport.BackupFileName(new DateTime(2026, 12, 22, 9, 5, 7));
        var evening = DataExport.BackupFileName(new DateTime(2026, 12, 22, 21, 5, 7));

        Assert.Equal("zarobitok-backup-2026-12-22-090507.json", morning);
        Assert.True(string.CompareOrdinal(morning, evening) < 0);
    }
}
