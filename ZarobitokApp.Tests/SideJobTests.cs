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
}
