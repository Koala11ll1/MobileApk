using System.Text.Json;
using ZarobitokApp.Localization;
using ZarobitokApp.Models;
using ZarobitokApp.Services;

namespace ZarobitokApp.Tests;

/// <summary>Сховище: кеш у пам'яті не розходиться з диском, а дані всіх попередніх версій читаються як раніше.</summary>
[Collection("Language")]   // мова й сховище — спільний статичний стан
public class ShiftStoreTests : IDisposable
{
    private static readonly DateTime T = new(2026, 3, 2, 9, 0, 0, DateTimeKind.Utc);

    public ShiftStoreTests() { L.Use("uk"); Preferences.Default.Clear(); ShiftStore.ForgetCache(); }
    public void Dispose() { Preferences.Default.Clear(); ShiftStore.ForgetCache(); }

    private static ShiftLogEntry Entry(int day) => new(T.AddDays(day), T.AddDays(day).AddHours(8), 100m, 800m, 0);

    [Fact]
    public void Everything_saved_is_there_after_a_process_restart()
    {
        var state = new ShiftState { RatePerHour = 123.45m, Currency = "грн", WeekendRate = 200m, StartedAtUtc = T, Language = "en" };
        var log = new List<ShiftLogEntry> { Entry(1) with { Rules = new RateRules(150m, null, 23, 5) }, Entry(0) with { BreakMinutes = null } };
        var items = new List<ExtraItem> { new(Guid.NewGuid(), "Ред «Бул» & Ко", 12.5m, Archived: true) };
        var ticks = new List<ExtraTick> { new(Guid.NewGuid(), items[0].Id, T.AddTicks(1), -1, 9.99m), new(Guid.NewGuid(), items[0].Id, T, 1) };
        var jobs = new List<SideJob> { new(Guid.NewGuid(), new DateTime(2026, 3, 1), "Ремонт", 2.5m, 300m) };

        ShiftStore.SaveAll(state, log, items, ticks, jobs);
        ShiftStore.ForgetCache();   // новий процес: лише те, що на диску

        var s = ShiftStore.Load();
        Assert.Equal((123.45m, "грн", 200m, T, "en"), (s.RatePerHour, s.Currency, s.WeekendRate!.Value, s.StartedAtUtc!.Value, s.Language));
        Assert.Equal(DateTimeKind.Utc, s.StartedAtUtc!.Value.Kind);
        Assert.Equal(log, ShiftStore.LoadLog());
        Assert.Equal(items, ShiftStore.LoadExtraItems());
        Assert.Equal(ticks, ShiftStore.LoadExtraTicks());
        Assert.Equal(jobs, ShiftStore.LoadSideJobs());
    }

    [Fact]
    public void Loaded_data_can_be_changed_without_touching_what_is_stored()
    {
        ShiftStore.SaveAll(new ShiftState { RatePerHour = 100m }, new() { Entry(0) });

        ShiftStore.Load().RatePerHour = 999m;
        ShiftStore.LoadLog().Clear();

        Assert.Equal(100m, ShiftStore.Load().RatePerHour);
        Assert.Single(ShiftStore.LoadLog());
    }

    [Fact]
    public void Saved_lists_do_not_follow_later_changes_of_the_callers_list()
    {
        var log = new List<ShiftLogEntry> { Entry(0) };
        ShiftStore.SaveLog(log);
        log.Add(Entry(1));

        Assert.Single(ShiftStore.LoadLog());
    }

    [Fact]
    public void Saving_the_same_settings_reports_no_change()
    {
        Assert.True(ShiftStore.Save(new ShiftState { RatePerHour = 100m }));
        Assert.False(ShiftStore.Save(new ShiftState { RatePerHour = 100m }));

        ShiftStore.ForgetCache();
        Assert.False(ShiftStore.Save(new ShiftState { RatePerHour = 100m }));
        Assert.True(ShiftStore.Save(new ShiftState { RatePerHour = 101m }));
    }

    [Fact]
    public void Settings_that_did_not_change_do_not_refresh_the_screens()
    {
        ShiftManager.UpdateSettings(s => s.RatePerHour = 150m);
        var version = ShiftManager.Version;

        ShiftManager.UpdateSettings(s => s.RatePerHour = 150m);   // поле просто втратило фокус
        Assert.Equal(version, ShiftManager.Version);

        ShiftManager.UpdateSettings(s => s.RatePerHour = 160m);
        Assert.NotEqual(version, ShiftManager.Version);
    }

    [Fact]
    public void Extras_index_is_shared_until_ticks_or_prices_change()
    {
        var item = new ExtraItem(Guid.NewGuid(), "x", 10m);
        ShiftStore.SaveAll(items: new() { item }, ticks: new() { new(Guid.NewGuid(), item.Id, T, 1) });

        var index = ShiftStore.Extras;
        Assert.Equal(10m, index.Total(T, T));

        ShiftStore.SaveAll(new ShiftState(), new() { Entry(0) });
        Assert.Same(index, ShiftStore.Extras);                     // журнал і налаштування його не стосуються

        ShiftStore.SaveExtraItems(new() { item with { UnitPrice = 20m } });
        Assert.Equal(20m, ShiftStore.Extras.Total(T, T));

        ShiftStore.SaveExtraTicks(new());
        Assert.Equal(0m, ShiftStore.Extras.Total(T, T));
    }

    [Fact]
    public void Damaged_records_fall_back_to_defaults_instead_of_crashing()
    {
        foreach (var key in new[] { "shift_state_json", "shift_log_json", "extra_items_json", "extra_ticks_json", "side_jobs_json" })
            Preferences.Default.Set(key, "{ не json");

        Assert.False(ShiftStore.Load().IsRunning);
        Assert.Empty(ShiftStore.LoadLog());
        Assert.Empty(ShiftStore.LoadExtraItems());
        Assert.Empty(ShiftStore.LoadExtraTicks());
        Assert.Empty(ShiftStore.LoadSideJobs());
    }

    // ---- Формат на диску: рядки, які справді писали попередні версії ----

    [Fact]
    public void Data_written_by_earlier_versions_reads_the_same()
    {
        var item = Guid.NewGuid();
        Preferences.Default.Set("shift_state_json", """{"RatePerHour":120,"Currency":"\u20B4","StartedAtUtc":"2026-03-02T09:00:00Z","PlannedHours":7.5}""");
        Preferences.Default.Set("shift_log_json", """
            [{"StartedAtUtc":"2026-03-01T09:00:00Z","EndedAtUtc":"2026-03-01T17:30:00.1234567Z","RatePerHour":120,"Earned":960.0,"BreakMinutes":30,"Rules":null,"Duration":"08:30:00.1234567"},
             {"StartedAtUtc":"2026-02-28T09:00:00Z","EndedAtUtc":"2026-02-28T17:00:00Z","RatePerHour":100,"Earned":800}]
            """);
        Preferences.Default.Set("extra_items_json", $$"""[{"Id":"{{item}}","Label":"\u041A\u0430\u0432\u0430","UnitPrice":40.5}]""");
        Preferences.Default.Set("extra_ticks_json", $$"""[{"Id":"{{Guid.NewGuid()}}","ItemId":"{{item}}","AtUtc":"2026-03-01T12:00:00Z","Delta":2}]""");
        Preferences.Default.Set("side_jobs_json", $$"""[{"Id":"{{Guid.NewGuid()}}","Date":"2026-03-01T00:00:00+02:00","Title":"x","Hours":4,"RatePerHour":150}]""");

        var s = ShiftStore.Load();
        Assert.Equal((120m, "₴", T, 7.5, "dark", 22), (s.RatePerHour, s.Currency, s.StartedAtUtc!.Value, s.PlannedHours, s.Theme, s.NightStartHour));

        var log = ShiftStore.LoadLog();
        Assert.Equal(new ShiftLogEntry(T.AddDays(-1), T.AddDays(-1).AddHours(8.5).AddTicks(1234567), 120m, 960.0m, 30), log[0]);
        Assert.Equal(new ShiftLogEntry(T.AddDays(-2), T.AddDays(-2).AddHours(8), 100m, 800m), log[1]);

        Assert.Equal(new ExtraItem(item, "Кава", 40.5m), ShiftStore.LoadExtraItems().Single());
        Assert.Equal(81m, ShiftStore.Extras.Total(log[0].StartedAtUtc, log[0].EndedAtUtc));
        Assert.Equal(new DateTime(2026, 3, 1), ShiftStore.LoadSideJobs().Single().Date);
    }

    [Fact]
    public void Generated_serializer_writes_the_same_json_as_the_reflection_one()
    {
        // Рефлексія — те, чим писали попередні версії. Імена, порядок і формат полів мають збігатись.
        void Same<T>(T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> generated)
            => Assert.Equal(JsonSerializer.Serialize(value), JsonSerializer.Serialize(value, generated));

        Same(new ShiftState { StartedAtUtc = T, NightRate = 1.50m, PlannedHours = 7.25, MonthlyGoal = 30000m }, StoreJson.Default.ShiftState);
        Same(new List<ShiftLogEntry> { Entry(0), Entry(1) with { Rules = new RateRules(1m, null, 22, 6) } }, StoreJson.Default.ListShiftLogEntry);
        Same(new List<ExtraItem> { new(Guid.NewGuid(), "Ж'є \"x\"", 0.10m, true) }, StoreJson.Default.ListExtraItem);
        Same(new List<ExtraTick> { new(Guid.NewGuid(), Guid.NewGuid(), T.AddTicks(7), -1, 5m), new(Guid.NewGuid(), Guid.NewGuid(), T, 1) }, StoreJson.Default.ListExtraTick);
        Same(new List<SideJob> { new(Guid.NewGuid(), new DateTime(2026, 3, 1), "Дах", 2.5m, 300m) }, StoreJson.Default.ListSideJob);
        Same(new List<CrashEntry> { new(T, "1.4", "Samsung", "16", "at X\n at Y", true) }, StoreJson.Default.ListCrashEntry);
    }

    [Fact]
    public void Backup_json_keeps_its_readable_format()
    {
        var state = new ShiftState { RatePerHour = 120m };
        var log = new List<ShiftLogEntry> { Entry(0) };
        var expected = JsonSerializer.Serialize(
            new BackupData(DataExport.CurrentVersion, state, log, new(), new(), new()), new JsonSerializerOptions { WriteIndented = true });

        Assert.Equal(expected, DataExport.ToBackupJson(state, log, new(), new()));
    }
}
