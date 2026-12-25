using ZarobitokApp.Localization;
using ZarobitokApp.Models;
using ZarobitokApp.Services;

namespace ZarobitokApp.Pages;

public sealed class DayShiftRow : LiveRow
{
    private string _amountText = "";

    public required ShiftLogEntry Entry { get; init; }
    public required string TimeText { get; init; }
    public required string DetailText { get; init; }
    public string AmountText { get => _amountText; set => Set(ref _amountText, value); }
}

public sealed class ExtraBreakdownRow
{
    public required string LabelText { get; init; }
    public required string AmountText { get; init; }
}

public partial class DayDetailPage : ContentPage
{
    private readonly DateTime _day;
    private readonly string _currency;
    private readonly bool _use12Hour;
    private List<ShiftLogEntry> _dayEntries;

    // Редагування кількості дозволяємо, лише якщо за день рівно одна зміна — інакше
    // неоднозначно, до якої з кількох зміну віднести нову правку.
    private (DateTime from, DateTime to)? _editableRange;

    public DayDetailPage(DateTime day, string currency, bool use12Hour, List<ShiftLogEntry> dayEntries)
    {
        InitializeComponent();
        Title = DayTitle(day);

        _day = day;
        _currency = currency;
        _use12Hour = use12Hour;
        _dayEntries = dayEntries;

        Render();
    }

    private string Time(DateTime utc) => EarningsCalculator.FormatTime(utc.ToLocalTime(), _use12Hour);

    private void Render()
    {
        _editableRange = _dayEntries.Count == 1
            ? (_dayEntries[0].StartedAtUtc, _dayEntries[0].EndedAtUtc)
            : null;

        var extras = ShiftStore.Extras;
        var items = ShiftStore.LoadExtraItems();
        var shifts = _dayEntries
            .OrderByDescending(e => e.StartedAtUtc)
            .Select(e => (Entry: e, Extras: extras.Total(e.StartedAtUtc, e.EndedAtUtc)))
            .ToList();

        var totalExtras = shifts.Sum(x => x.Extras);
        var baseEarned = shifts.Sum(x => x.Entry.Earned);
        var totalEarned = baseEarned + totalExtras;
        var totalHours = shifts.Aggregate(TimeSpan.Zero, (sum, x) => sum + x.Entry.Duration);

        TotalLabel.Text = EarningsCalculator.Format(totalEarned, _currency);
        HoursLabel.Text = EarningsCalculator.FormatDuration(totalHours);
        ShiftCountLabel.Text = shifts.Count.ToString();
        ExtrasTotalLabel.Text = EarningsCalculator.Format(totalExtras, _currency);

        var hours = (decimal)totalHours.TotalHours;
        AvgRateLabel.Text = hours > 0 ? EarningsCalculator.Format(baseEarned / hours, _currency) : "—";
        AvgEffectiveLabel.Text = hours > 0 ? EarningsCalculator.Format(totalEarned / hours, _currency) : "—";

        // «+/−» міняє в рядку зміни лише суму — сам список перебудовуємо, тільки якщо змінились самі зміни.
        if (ShiftsView.ItemsSource is not List<DayShiftRow> rows || !rows.Select(r => r.Entry).SequenceEqual(shifts.Select(x => x.Entry)))
            ShiftsView.ItemsSource = rows = shifts.Select(x => new DayShiftRow
            {
                Entry = x.Entry,
                TimeText = $"{Time(x.Entry.StartedAtUtc)} — {Time(x.Entry.EndedAtUtc)}",
                DetailText = $"{EarningsCalculator.FormatDuration(x.Entry.Duration)} · {x.Entry.RatePerHour:0.##} {_currency}/{L.T("год")}"
            }).ToList();
        for (var i = 0; i < rows.Count; i++)
            rows[i].AmountText = EarningsCalculator.Format(shifts[i].Entry.Earned + shifts[i].Extras, _currency);

        if (_editableRange is { } range)
        {
            MultiShiftHintLabel.IsVisible = false;
            ExtrasBreakdownView.IsVisible = false;
            EditableExtrasView.IsVisible = true;

            // Прибрані типи показуємо лише якщо в цій зміні вони були.
            var counts = extras.Counts(range.from, range.to);
            ExtraRow.Show(EditableExtrasView,
                items.Where(i => !i.Archived || counts.GetValueOrDefault(i.Id) > 0).ToList(), counts, _currency, canEdit: true);
        }
        else
        {
            MultiShiftHintLabel.IsVisible = _dayEntries.Count > 1;
            EditableExtrasView.IsVisible = false;
            ExtrasBreakdownView.IsVisible = true;

            var ticks = new List<ExtraTick>();
            foreach (var x in shifts) ticks.AddRange(extras.Between(x.Entry.StartedAtUtc, x.Entry.EndedAtUtc));

            ExtrasBreakdownView.ItemsSource = ticks
                .OrderByDescending(t => t.AtUtc)
                .GroupBy(t => t.ItemId)
                .Select(g => (
                    label: items.FirstOrDefault(i => i.Id == g.Key)?.Label ?? L.T("Невідомий тип"),
                    count: g.Sum(t => t.Delta),
                    amount: g.Sum(extras.Value)))
                .Where(x => x.count != 0)
                .Select(x => new ExtraBreakdownRow
                {
                    LabelText = Math.Abs(x.count) > 1 ? $"{x.label} ×{x.count}" : x.label,
                    AmountText = EarningsCalculator.Format(x.amount, _currency)
                })
                .ToList();
        }
    }

    private void OnPlusClicked(object? sender, EventArgs e) => ChangeCount(sender, +1);

    private void OnMinusClicked(object? sender, EventArgs e) => ChangeCount(sender, -1);

    private void ChangeCount(object? sender, int delta)
    {
        if (sender is not Button { CommandParameter: ExtraRow row } || _editableRange is not { } range) return;
        if (delta < 0 && row.Count <= 0) return;

        ShiftManager.TickInShift(row.Id, delta, range.from, range.to);
        Render();
    }

    private async void OnEditShiftClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: DayShiftRow row }) return;
        var entry = row.Entry;

        var startText = await DisplayPromptAsync(
            L.T("Початок зміни"), L.T("Година:хвилина (наприклад 09:30)"), L.T("Далі"), L.T("Скасувати"),
            keyboard: Keyboard.Text, initialValue: entry.StartedAtUtc.ToLocalTime().ToString("HH:mm"));
        if (startText is null) return;

        var endText = await DisplayPromptAsync(
            L.T("Кінець зміни"), L.T("Година:хвилина. Якщо раніше за початок — це наступна доба."), L.T("Зберегти"), L.T("Скасувати"),
            keyboard: Keyboard.Text, initialValue: entry.EndedAtUtc.ToLocalTime().ToString("HH:mm"));
        if (endText is null) return;

        if (!Input.TryTimeOfDay(startText, out var startTod) || !Input.TryTimeOfDay(endText, out var endTod))
        {
            await DisplayAlert(L.T("Невірний час"), L.T("Введи час у форматі ГГ:ХХ, наприклад 09:30."), "OK");
            return;
        }

        var (startUtc, endUtc) = ShiftEditing.ResolveRange(entry.StartedAtUtc.ToLocalTime(), startTod, endTod);
        var error = ShiftManager.EditLogEntry(entry, startUtc, endUtc);
        if (error is not null)
        {
            await DisplayAlert(L.T("Не збережено"), error, "OK");
            return;
        }

        // Кінець міг переїхати на інший день — тоді цей екран більше не актуальний.
        _dayEntries = ShiftStore.LoadLog().Where(x => x.EndedAtUtc.ToLocalTime().Date == _day).ToList();

        if (_dayEntries.Count == 0) await Navigation.PopModalAsync();
        else Render();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
#if ANDROID
        // Модальна сторінка має своє вікно — фарбуємо його панелі, коли воно вже показане.
        UiTiming.RunLater(TimeSpan.FromMilliseconds(120), ZarobitokApp.Platforms.Android.SystemBars.Apply);
#endif
    }

    private async void OnCloseClicked(object? sender, EventArgs e)
        => await Navigation.PopModalAsync();

    private static string DayTitle(DateTime day)
    {
        if (day == DateTime.Today) return L.T("Сьогодні");
        if (day == DateTime.Today.AddDays(-1)) return L.T("Вчора");
        return day.ToString("dd.MM.yyyy");
    }
}
