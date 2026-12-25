using ZarobitokApp.Localization;
using ZarobitokApp.Models;
using ZarobitokApp.Services;

namespace ZarobitokApp.Pages;

/// <summary>
/// Рядок журналу. Entry — сам запис, за ним і видаляємо. Тексти складаються, лише коли рядок справді
/// показують: у журналі за кілька років на екрані водночас видно десяток рядків із сотень.
/// </summary>
public sealed class ShiftRow(ShiftLogEntry entry, DateTime day, decimal total, ShiftState settings)
{
    public ShiftLogEntry Entry => entry;
    public DateTime Day => day;
    public string TimeText => $"{Time(entry.StartedAtUtc)} — {Time(entry.EndedAtUtc)}";
    public string DetailText => $"{EarningsCalculator.FormatDuration(entry.Duration)} · {entry.RatePerHour:0.##} {settings.Currency}/{L.T("год")}";
    public string AmountText => EarningsCalculator.Format(total, settings.Currency);

    private string Time(DateTime utc) => EarningsCalculator.FormatTime(utc.ToLocalTime(), settings.Use12Hour);
}

/// <summary>Один день журналу з підсумком за нього.</summary>
public sealed class DayGroup(DateTime day, decimal total, string currency, IEnumerable<ShiftRow> rows) : List<ShiftRow>(rows)
{
    public string DayText
        => day == DateTime.Today ? L.T("Сьогодні")
            : day == DateTime.Today.AddDays(-1) ? L.T("Вчора")
            : day.ToString("dd.MM.yyyy");

    public string TotalText => EarningsCalculator.Format(total, currency);
}

/// <summary>Одна клітинка місячної сітки. Date == null — порожня клітинка-заповнювач.</summary>
public sealed class CalendarDayCell : LiveRow
{
    private string _dayText = "";
    private Color _background = Colors.Transparent, _text = Colors.Transparent;
    private FontAttributes _font;

    public DateTime? Date { get; private set; }
    public string DayText { get => _dayText; private set => Set(ref _dayText, value); }
    public Color BackgroundColor { get => _background; private set => Set(ref _background, value); }
    public Color TextColor { get => _text; private set => Set(ref _text, value); }
    public FontAttributes FontAttributes { get => _font; private set => Set(ref _font, value); }

    public void Show(DateTime? date, Color background, Color text, bool bold)
    {
        Date = date;
        DayText = date?.Day.ToString() ?? "";
        BackgroundColor = background;
        TextColor = text;
        FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None;
    }
}

public partial class HistoryPage : TabPage
{
    private bool _showCalendar;
    private DateTime _visibleMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    // За якими даними і в який день намальовано список і календар. Якщо нічого не змінилось,
    // при появі вкладки чи перемиканні режиму перебудовувати нічого не треба.
    private (int Version, DateTime Day) _listShown = (-1, default), _calendarShown = (-1, default);

    protected override void Build()
    {
        InitializeComponent();
        ApplyMode();
    }

    public override void Prefill() => Reload();

    protected override void OnDataChanged() => Reload();

    protected override void OnColorsChanged()
    {
        ApplyMode();
        _calendarShown = (-1, default);   // кольори клітинок задаються в коді; у списку вони міняються самі
        if (_showCalendar) Reload();
    }

    private static (int, DateTime) Current => (ShiftManager.Version, DateTime.Today);

    private bool IsStale() => (_showCalendar ? _calendarShown : _listShown) != Current;

    /// <summary>Оновлює те, що на виду: список або календар. Друге дочекається перемикання режиму.</summary>
    private void Reload()
    {
        if (!IsStale()) return;
        if (_showCalendar) RenderCalendar();
        else LoadHistory();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();

        if (!IsStale()) return;
        UiTiming.RunLater(UiTiming.AfterSwipe, () => { if (IsOnScreen) Reload(); });
    }

    private void LoadHistory()
    {
        _listShown = Current;

        var s = ShiftStore.Load();
        var extras = ShiftStore.Extras;

        // Сума за зміну = час-заробіток (Earned) + допзаробіток по її
        // діапазону, порахований наживо з тіків — це і дає можливість
        // редагувати кількість тіків для вже завершеної зміни заднім числом.
        //
        // Групуємо за днем ЗАВЕРШЕННЯ зміни — так само, як рахується "сьогодні"
        // (StatsCalculator.ForDay). Інакше зміна через північ показувалась би
        // під іншим днем тут, ніж на вкладці «Зміна» й у віджеті.
        HistoryView.ItemsSource = ShiftStore.LoadLog()
            .Select(e => (entry: e, total: StatsCalculator.ShiftTotal(e, extras)))   // суму зміни рахуємо один раз
            .GroupBy(x => x.entry.EndedAtUtc.ToLocalTime().Date)
            .OrderByDescending(g => g.Key)
            .Select(g => new DayGroup(
                g.Key, g.Sum(x => x.total), s.Currency,
                g.OrderByDescending(x => x.entry.StartedAtUtc).Select(x => new ShiftRow(x.entry, g.Key, x.total, s))))
            .ToList();
    }

    private void RenderCalendar()
    {
        _calendarShown = Current;

        var s = ShiftStore.Load();
        var extras = ShiftStore.Extras;

        var shiftDays = new HashSet<DateTime>();
        var monthEntries = new List<ShiftLogEntry>();
        foreach (var e in ShiftStore.LoadLog())
        {
            var day = e.EndedAtUtc.ToLocalTime().Date;
            if (day.Year != _visibleMonth.Year || day.Month != _visibleMonth.Month) continue;
            shiftDays.Add(day);
            monthEntries.Add(e);
        }

        // Окремо: скільки дала сама ставка і скільки — допзаробіток.
        var (baseSum, extrasSum) = StatsCalculator.Split(monthEntries, extras);
        var monthTotal = baseSum + extrasSum;

        var total = L.F("Заробіток за місяць: {0}", EarningsCalculator.Format(monthTotal, s.Currency));
        if (s.TaxPercent > 0)
            total += L.F("\nпісля податку: {0}", EarningsCalculator.Format(StatsCalculator.Net(monthTotal, s.TaxPercent), s.Currency));

        MonthLabel.Text = $"{L.Months[_visibleMonth.Month - 1]} {_visibleMonth.Year}";
        MonthTotalLabel.Text = total;
        MonthBaseLabel.Text = EarningsCalculator.Format(baseSum, s.Currency);
        MonthExtrasLabel.Text = EarningsCalculator.Format(extrasSum, s.Currency);

        // Підробіток — окремо, у загальну суму основної роботи не входить.
        var side = SideJobs.ForMonth(ShiftStore.LoadSideJobs(), _visibleMonth.Year, _visibleMonth.Month);
        MonthSideCaption.IsVisible = MonthSideLabel.IsVisible = side.Count > 0;
        MonthSideLabel.Text = EarningsCalculator.Format(side.Total, s.Currency);

        SetWeekdayHeaders(s.WeekStartsOnSunday);
        ShowCells(_visibleMonth, shiftDays, s.WeekStartsOnSunday);
    }

    private void ShowCells(DateTime month, HashSet<DateTime> shiftDays, bool sundayFirst)
    {
        var today = DateTime.Today;
        var daysInMonth = DateTime.DaysInMonth(month.Year, month.Month);

        // DayOfWeek у .NET рахує з неділі (0). Для тижня з понеділка зсуваємо
        // так, щоб понеділок став 0; для тижня з неділі беремо як є.
        var leadingBlanks = sundayFirst ? (int)month.DayOfWeek : ((int)month.DayOfWeek + 6) % 7;
        var count = (leadingBlanks + daysInMonth + 6) / 7 * 7;

        // У більшості місяців сітка того самого розміру — тоді міняємо вміст клітинок, а не самі клітинки.
        var same = CalendarView.ItemsSource is List<CalendarDayCell> shown && shown.Count == count;
        var cells = same ? (List<CalendarDayCell>)CalendarView.ItemsSource : Enumerable.Range(0, count).Select(_ => new CalendarDayCell()).ToList();

        var (surface, accent, primary, faint) =
            (ThemeManager.Get("Surface"), ThemeManager.Get("Accent"), ThemeManager.Get("TextPrimary"), ThemeManager.Get("TextFaint"));

        for (var i = 0; i < count; i++)
        {
            var day = i - leadingBlanks + 1;
            if (day < 1 || day > daysInMonth)
            {
                cells[i].Show(null, Colors.Transparent, Colors.Transparent, bold: false);
                continue;
            }

            var date = new DateTime(month.Year, month.Month, day);
            var (hasShift, isToday) = (shiftDays.Contains(date), date == today);
            cells[i].Show(date,
                hasShift ? surface : Colors.Transparent,
                hasShift ? accent : isToday ? primary : faint,
                bold: hasShift || isToday);
        }

        if (!same) CalendarView.ItemsSource = cells;
    }

    private void SetWeekdayHeaders(bool sundayFirst)
    {
        var names = L.Weekdays(sundayFirst);
        var labels = new[] { Wd0, Wd1, Wd2, Wd3, Wd4, Wd5, Wd6 };
        for (var i = 0; i < 7; i++) labels[i].Text = names[i];
    }

    private async void OnAddShiftClicked(object? sender, EventArgs e)
    {
        var dateText = await DisplayPromptAsync(
            L.T("Додати зміну"), L.T("Дата початку (дд.мм.рррр)"), L.T("Далі"), L.T("Скасувати"),
            initialValue: DateTime.Today.ToString("dd.MM.yyyy"));
        if (dateText is null) return;

        var startText = await DisplayPromptAsync(
            L.T("Початок зміни"), L.T("Година:хвилина (наприклад 09:00)"), L.T("Далі"), L.T("Скасувати"));
        if (startText is null) return;

        var endText = await DisplayPromptAsync(
            L.T("Кінець зміни"), L.T("Година:хвилина. Якщо раніше за початок — це наступна доба."), L.T("Додати"), L.T("Скасувати"));
        if (endText is null) return;

        if (!DateTime.TryParseExact(dateText.Trim(), "dd.MM.yyyy",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date)
            || !Input.TryTimeOfDay(startText, out var startTod)
            || !Input.TryTimeOfDay(endText, out var endTod))
        {
            await DisplayAlert(L.T("Невірні дані"), L.T("Дата має бути дд.мм.рррр, а час — ГГ:ХХ."), "OK");
            return;
        }

        var (startUtc, endUtc) = ShiftEditing.ResolveRange(date, startTod, endTod);
        var error = ShiftManager.AddManualShift(startUtc, endUtc);
        if (error is not null)
            await DisplayAlert(L.T("Не додано"), error, "OK");
    }

    private void OnListModeClicked(object? sender, EventArgs e) => SetMode(showCalendar: false);

    private void OnCalendarModeClicked(object? sender, EventArgs e) => SetMode(showCalendar: true);

    private void SetMode(bool showCalendar)
    {
        _showCalendar = showCalendar;
        ApplyMode();
        Reload();
    }

    private void ApplyMode()
    {
        var showCalendar = _showCalendar;

        HistoryView.IsVisible = !showCalendar;
        HintLabel.IsVisible = !showCalendar;
        CalendarContainer.IsVisible = showCalendar;

        ListModeButton.BackgroundColor = ThemeManager.Get(showCalendar ? "Surface" : "Accent");
        ListModeButton.TextColor = ThemeManager.Get(showCalendar ? "TextSecondary" : "AccentOn");
        CalendarModeButton.BackgroundColor = ThemeManager.Get(showCalendar ? "Accent" : "Surface");
        CalendarModeButton.TextColor = ThemeManager.Get(showCalendar ? "AccentOn" : "TextSecondary");
    }

    private void OnPrevMonthClicked(object? sender, EventArgs e)
    {
        _visibleMonth = _visibleMonth.AddMonths(-1);
        RenderCalendar();
    }

    private void OnNextMonthClicked(object? sender, EventArgs e)
    {
        _visibleMonth = _visibleMonth.AddMonths(1);
        RenderCalendar();
    }

    private async void OnCalendarDayTapped(object? sender, TappedEventArgs e)
    {
        if (e.Parameter is not CalendarDayCell { Date: { } day }) return;

        var hasShift = ShiftStore.LoadLog().Any(x => x.EndedAtUtc.ToLocalTime().Date == day);
        if (!hasShift) return;

        await OpenDayDetail(day);
    }

    private async void OnRowTapped(object? sender, TappedEventArgs e)
    {
        if (e.Parameter is not ShiftRow row) return;
        await OpenDayDetail(row.Day);
    }

    private async Task OpenDayDetail(DateTime day)
    {
        var s = ShiftStore.Load();
        var dayEntries = ShiftStore.LoadLog().Where(x => x.EndedAtUtc.ToLocalTime().Date == day).ToList();

        await Navigation.PushModalAsync(new DayDetailPage(day, s.Currency, s.Use12Hour, dayEntries));
    }

    private async void OnDeleteClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: ShiftRow row }) return;

        var confirmed = await DisplayAlert(
            L.T("Видалити зміну?"),
            $"{row.TimeText} · {row.AmountText}",
            L.T("Видалити"),
            L.T("Скасувати"));

        if (!confirmed) return;

        ShiftManager.DeleteLogEntry(row.Entry);
        Reload();
    }
}
