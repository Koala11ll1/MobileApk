using ZarobitokApp.Localization;
using ZarobitokApp.Models;
using ZarobitokApp.Services;

namespace ZarobitokApp.Tests;

/// <summary>Операції цілком: сховище (у пам'яті) + ShiftManager, як їх викликають екрани.</summary>
[Collection("Language")]   // мова й сховище — спільний статичний стан
public class ShiftManagerTests : IDisposable
{
    private static readonly DateTime Now = DateTime.UtcNow;

    public ShiftManagerTests() { L.Use("uk"); Preferences.Default.Clear(); ShiftStore.ForgetCache(); }
    public void Dispose() { Preferences.Default.Clear(); ShiftStore.ForgetCache(); }

    private static ShiftLogEntry Logged(double fromHoursAgo, double toHoursAgo)
    {
        var e = new ShiftLogEntry(Now.AddHours(-fromHoursAgo), Now.AddHours(-toHoursAgo), 100m,
            (decimal)(fromHoursAgo - toHoursAgo) * 100m, 0);
        ShiftStore.SaveLog(ShiftStore.LoadLog().Prepend(e).ToList());
        return e;
    }

    private static decimal Extras(ShiftLogEntry e) => ShiftStore.Extras.Total(e.StartedAtUtc, e.EndedAtUtc);

    private static void AddTick(ExtraTick t) => ShiftStore.SaveExtraTicks(ShiftStore.LoadExtraTicks().Prepend(t).ToList());

    // ---- «−1» після зміни ціни ----

    [Fact]
    public void Minus_in_a_finished_shift_removes_a_unit_at_the_price_it_was_added()
    {
        var e = Logged(10, 2);
        var item = ShiftManager.AddOrGetExtraItem("Red Bull", 50m);
        for (var i = 0; i < 3; i++) ShiftManager.TickInShift(item.Id, +1, e.StartedAtUtc, e.EndedAtUtc);

        ShiftManager.UpdateExtraItem(item.Id, item.Label, 60m);
        ShiftManager.TickInShift(item.Id, -1, e.StartedAtUtc, e.EndedAtUtc);

        Assert.Equal(100m, Extras(e));
    }

    [Fact]
    public void Plus_and_minus_around_a_price_change_leave_nothing_in_the_running_shift()
    {
        ShiftManager.StartShiftAt(Now.AddHours(-1));
        var item = ShiftManager.AddOrGetExtraItem("Red Bull", 50m);
        ShiftManager.Tick(item.Id, +1);
        ShiftManager.UpdateExtraItem(item.Id, item.Label, 60m);
        ShiftManager.Tick(item.Id, +1);

        ShiftManager.Tick(item.Id, -1);
        Assert.Equal(new[] { -1, 1, 1 }, ShiftStore.LoadExtraTicks().Select(t => t.Delta));
        Assert.Equal(60m, ShiftStore.LoadExtraTicks()[0].UnitPrice);   // спершу — остання додана

        ShiftManager.Tick(item.Id, -1);
        Assert.Equal(50m, ShiftStore.LoadExtraTicks()[0].UnitPrice);
    }

    [Fact]
    public void Removal_price_ignores_other_shifts_and_other_items()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid();
        ExtraTick T(Guid id, double hoursAgo, decimal? price) => new(Guid.NewGuid(), id, Now.AddHours(-hoursAgo), 1, price);
        var ticks = new[] { T(a, 20, 10m), T(b, 5, 20m), T(a, 5, 30m) };

        Assert.Equal(30m, EarningsCalculator.PriceForRemoval(ticks, a, Now.AddHours(-8), Now, 99m));
        Assert.Equal(99m, EarningsCalculator.PriceForRemoval(ticks, a, Now.AddHours(-2), Now, 99m));   // нема чого знімати
        Assert.Equal(99m, EarningsCalculator.PriceForRemoval(new[] { T(a, 5, null) }, a, Now.AddHours(-8), Now, 99m));
    }

    // ---- Початок зміни не заходить на вже оплачений час ----

    [Fact]
    public void Start_inside_a_logged_shift_is_refused()
    {
        Logged(8, 1);

        Assert.NotNull(ShiftManager.StartShiftAt(Now.AddHours(-1.5)));
        Assert.False(ShiftStore.Load().IsRunning);

        Assert.Null(ShiftManager.StartShiftAt(Now.AddHours(-0.5)));
        Assert.True(ShiftStore.Load().IsRunning);
    }

    [Fact]
    public void Start_before_a_whole_logged_shift_is_refused_too()
    {
        Logged(3, 2);
        Assert.NotNull(ShiftManager.StartShiftAt(Now.AddHours(-5)));
    }

    [Fact]
    public void Overlap_under_a_minute_snaps_to_the_end_of_the_previous_shift()
    {
        var e = Logged(8, 1);
        Assert.Null(ShiftManager.StartShiftAt(e.EndedAtUtc.AddSeconds(-40)));   // пікер не має секунд
        Assert.Equal(e.EndedAtUtc, ShiftStore.Load().StartedAtUtc);
    }

    [Fact]
    public void Moving_the_start_onto_a_logged_shift_is_refused_and_changes_nothing()
    {
        Logged(8, 2);
        var start = Now.AddHours(-1);
        ShiftManager.StartShiftAt(start);

        Assert.NotNull(ShiftManager.SetShiftStart(Now.AddHours(-3)));
        Assert.Equal(start, ShiftStore.Load().StartedAtUtc);
    }

    [Fact]
    public void Moving_the_start_later_keeps_extras_already_added()
    {
        var item = ShiftManager.AddOrGetExtraItem("Red Bull", 50m);
        ShiftManager.StartShiftAt(Now.AddHours(-3));
        AddTick(new ExtraTick(Guid.NewGuid(), item.Id, Now.AddHours(-2), 1, 50m));

        Assert.Null(ShiftManager.SetShiftStart(Now.AddHours(-1)));
        ShiftManager.StopShift();

        Assert.Equal(50m, Extras(ShiftStore.LoadLog().Single()));
    }

    [Fact]
    public void Overdue_shift_stops_exactly_at_its_planned_end_once()
    {
        var start = Now.AddHours(-20);
        ShiftManager.StartShiftAt(start);

        Assert.True(ShiftManager.CheckAutoStop());
        Assert.False(ShiftManager.CheckAutoStop());
        Assert.Equal(start.AddHours(8), ShiftStore.LoadLog().Single().EndedAtUtc);
    }

    // ---- Межа сусідніх змін ----

    [Fact]
    public void Extra_added_afterwards_belongs_to_one_of_two_adjacent_shifts()
    {
        var first = Logged(10, 6);
        var second = Logged(6, 2);
        var item = ShiftManager.AddOrGetExtraItem("Red Bull", 50m);

        ShiftManager.TickInShift(item.Id, +1, first.StartedAtUtc, first.EndedAtUtc);

        Assert.Equal(50m, Extras(first));
        Assert.Equal(0m, Extras(second));
    }

    [Fact]
    public void Ticks_left_on_the_boundary_by_old_versions_are_settled_into_the_earlier_shift()
    {
        var first = Logged(10, 6);
        var second = Logged(6, 2);
        var item = ShiftManager.AddOrGetExtraItem("Red Bull", 50m);
        AddTick(new ExtraTick(Guid.NewGuid(), item.Id, first.EndedAtUtc, 1, 50m));
        AddTick(new ExtraTick(Guid.NewGuid(), item.Id, first.StartedAtUtc, 1, 50m));

        ShiftManager.SettleTicks();

        Assert.Equal(100m, Extras(first));
        Assert.Equal(0m, Extras(second));
        Assert.Null(ShiftEditing.SettleTicks(ShiftStore.LoadExtraTicks(), ShiftStore.LoadLog()));   // вдруге — нічого
    }

    // ---- Правка старої зміни за її власним розкладом ----

    [Fact]
    public void Editing_uses_the_schedule_the_shift_was_worked_under()
    {
        ShiftManager.UpdateSettings(s => { s.RatePerHour = 100m; s.WeekendRate = 200m; s.NightRate = 200m; s.NightStartHour = 0; s.NightEndHour = 23; });
        var day = DateTime.Today.AddDays(-3);
        DateTime At(int h) => DateTime.SpecifyKind(day.AddHours(h), DateTimeKind.Local).ToUniversalTime();
        Assert.Null(ShiftManager.AddManualShift(At(9), At(17)));

        ShiftManager.UpdateSettings(s => { s.WeekendRate = 900m; s.NightRate = 900m; });
        Assert.Null(ShiftManager.EditLogEntry(ShiftStore.LoadLog().Single(), At(9), At(13)));

        Assert.Equal(800m, ShiftStore.LoadLog().Single().Earned);
    }

    [Fact]
    public void Legacy_entry_paid_at_a_flat_rate_is_not_repriced_by_a_newer_schedule()
    {
        var e = Logged(10, 2);
        var newer = new ShiftState { WeekendRate = 900m, NightRate = 900m, NightStartHour = 0, NightEndHour = 23 };

        var rates = ShiftEditing.RatesFor(newer, e);

        Assert.Equal(100m, rates.RatePerHour);
        Assert.False(rates.HasRateSchedule);
    }

    [Fact]
    public void Legacy_entry_that_matches_the_current_schedule_keeps_using_it()
    {
        var s = new ShiftState { RatePerHour = 100m, WeekendRate = 200m, NightRate = 200m, NightStartHour = 0, NightEndHour = 23 };
        var (a, b) = (Now.AddHours(-10), Now.AddHours(-2));
        var e = new ShiftLogEntry(a, b, 100m, EarningsCalculator.EarnedForRange(s, a, b, 0), 0);

        Assert.Equal(200m, ShiftEditing.RatesFor(s, e).NightRate);
    }

    // ---- Зміна, що вичерпала план, поки апка спала ----

    [Fact]
    public void A_forgotten_shift_past_its_plan_does_not_block_a_new_one()
    {
        ShiftManager.StartShiftAt(Now.AddHours(-20));

        Assert.Null(ShiftManager.StartShift());   // ярлик «Почати зміну» наступного ранку

        Assert.Equal(Now.AddHours(-12), ShiftStore.LoadLog().Single().EndedAtUtc);
        Assert.True(ShiftStore.Load().StartedAtUtc >= Now);
    }

    [Fact]
    public void Stopping_a_shift_past_its_plan_ends_it_at_the_plan_not_now()
    {
        ShiftManager.StartShiftAt(Now.AddHours(-20));
        ShiftManager.StopShift();
        Assert.Equal(Now.AddHours(-12), ShiftStore.LoadLog().Single().EndedAtUtc);
    }

    // ---- Журнал і копія ----

    [Fact]
    public void Deleting_a_log_entry_removes_only_it()
    {
        var a = Logged(10, 6);
        var b = Logged(5, 2);

        ShiftManager.DeleteLogEntry(a);

        Assert.Equal(b, ShiftStore.LoadLog().Single());
    }

    [Fact]
    public void Editing_a_shift_leaves_ticks_alone_when_none_of_them_moved()
    {
        var e = Logged(10, 2);
        var item = ShiftManager.AddOrGetExtraItem("Red Bull", 50m);
        AddTick(new ExtraTick(Guid.NewGuid(), item.Id, Now.AddHours(-5), 1, 50m));
        var index = ShiftStore.Extras;

        Assert.Null(ShiftManager.EditLogEntry(e, Now.AddHours(-9), Now.AddHours(-3)));

        Assert.Same(index, ShiftStore.Extras);
        Assert.Equal(50m, Extras(ShiftStore.LoadLog().Single()));
    }

    [Fact]
    public void Restoring_a_backup_replaces_everything_and_separates_boundary_ticks()
    {
        Logged(100, 90);
        var item = new ExtraItem(Guid.NewGuid(), "x", 10m);
        var first = new ShiftLogEntry(Now.AddHours(-10), Now.AddHours(-6), 100m, 400m, 0);
        var second = new ShiftLogEntry(Now.AddHours(-6), Now.AddHours(-2), 100m, 400m, 0);

        ShiftManager.RestoreAll(new BackupData(DataExport.CurrentVersion, new ShiftState { RatePerHour = 77m },
            new() { second, first }, new() { item }, new() { new(Guid.NewGuid(), item.Id, first.EndedAtUtc, 1) }));

        Assert.Equal(77m, ShiftStore.Load().RatePerHour);
        Assert.Equal(new[] { second, first }, ShiftStore.LoadLog());
        Assert.Equal((10m, 0m), (Extras(first), Extras(second)));
    }
}
