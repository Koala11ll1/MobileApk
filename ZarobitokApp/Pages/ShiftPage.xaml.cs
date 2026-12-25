using ZarobitokApp.Localization;
using System.ComponentModel;
using ZarobitokApp.Models;
using ZarobitokApp.Services;

namespace ZarobitokApp.Pages;

public partial class ShiftPage : TabPage
{
    private IDispatcherTimer? _timer;
    private bool _loading;

    // Завершені сьогодні зміни міняються лише разом із даними (або опівночі), а Refresh() бігає щосекунди:
    // підсумок за них рахуємо один раз на версію даних, щосекунди — тільки поточну зміну.
    private DayTotals _doneToday = new(0m, TimeSpan.Zero, 0);
    private (int Version, DateTime Day) _doneFor = (-1, default);

    protected override void Build() => InitializeComponent();

    /// <summary>Зміну могли почати, завершити чи виправити ззовні: ярлик, автостоп, журнал.</summary>
    protected override void OnDataChanged()
    {
        LoadStartTimeIntoUi();
        Refresh();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();

        LoadStartTimeIntoUi();
        Refresh();
    }

    protected override void OnDisappearing()
    {
        SyncTicking(false);
        base.OnDisappearing();
    }

    /// <summary>
    /// Секундний тікер потрібен лише поки зміна триває — цифра оновлюється
    /// щосекунди тільки тоді. Коли зміна не активна, простій екран нічого
    /// не показує, що б мінялось раз на секунду, тож таймер просто гаситься:
    /// це прибирає фонову роботу (парсинг, LINQ) саме тоді, коли вона нікому
    /// не потрібна, а конкурує за UI-потік зі свайпом між вкладками.
    /// </summary>
    private void SyncTicking(bool running)
    {
        if (running)
        {
            if (_timer is not null) return;

            _timer = Dispatcher.CreateTimer();
            _timer.Interval = TimeSpan.FromSeconds(1);
            _timer.Tick += (_, _) =>
            {
                if (IsRetired) SyncTicking(false);
                else Refresh();
            };
            _timer.Start();
        }
        else
        {
            _timer?.Stop();
            _timer = null;
        }
    }

    private void Refresh()
    {
        // Якщо план щойно вийшов — зміна автоматично зупиниться тут, і пікер
        // має показати час для наступної.
        if (ShiftManager.CheckAutoStop()) LoadStartTimeIntoUi();

        var s = ShiftStore.Load();
        var now = DateTime.UtcNow;

        var current = (ShiftManager.Version, DateTime.Today);
        if (_doneFor != current)
        {
            _doneToday = StatsCalculator.ForDay(ShiftStore.LoadLog(), ShiftStore.Extras, DateTime.Today);
            _doneFor = current;
        }

        var thisShift = EarningsCalculator.EarnedThisShiftWithExtras(s, ShiftStore.Extras, now);
        var paid = EarningsCalculator.PaidElapsed(s, now);

        var todayTotal = _doneToday.Earned + thisShift;
        var todayTotalText = EarningsCalculator.Format(todayTotal, s.Currency);

        AmountLabel.Text = todayTotalText;

        PerSecondLabel.Text =
            $"+{EarningsCalculator.PerSecond(s, now):0.0000} {s.Currency}/{L.T("сек")}";

        ThisShiftLabel.Text = EarningsCalculator.Format(thisShift, s.Currency);
        PaidTimeLabel.Text = EarningsCalculator.FormatDuration(paid);

        // Поки зміна йде, paid < planned завжди: щойно вони зрівняються,
        // CheckAutoStop() вище вже встиг зупинити зміну на цьому ж тику.
        var planned = TimeSpan.FromHours(s.PlannedHours);
        RemainingLabel.Text = s.IsRunning
            ? EarningsCalculator.FormatDuration(planned - paid)
            : "—";

        TodayLabel.Text = todayTotalText;
        TodayCountLabel.Text = _doneToday.Shifts.ToString();
        TodayHoursLabel.Text = EarningsCalculator.FormatDuration(_doneToday.Worked + paid);

        RateLabel.Text = s.HasRateSchedule
            ? L.F("{0:0.##} {1}/год (зараз)", RateSchedule.RateAt(s, now), s.Currency)
            : $"{s.RatePerHour:0.##} {s.Currency}/{L.T("год")}";

        TodayNetRow.IsVisible = s.TaxPercent > 0;
        if (s.TaxPercent > 0)
            TodayNetLabel.Text = EarningsCalculator.Format(
                StatsCalculator.Net(todayTotal, s.TaxPercent), s.Currency);

        if (s.IsRunning)
        {
            ElapsedLabel.Text = L.F("Зміна триває {0}", EarningsCalculator.FormatDuration(paid));
            ShiftProgress.Progress = EarningsCalculator.Progress(s, now);

            StartHintLabel.Text = L.T("Можна пересунути, якщо натиснув не вчасно");

            ToggleButton.Text = L.T("Завершити зміну");
            ToggleButton.BackgroundColor = ThemeManager.Get("Danger");
            ToggleButton.TextColor = ThemeManager.Get("DangerOn");
        }
        else
        {
            ElapsedLabel.Text = L.T("Зміна не активна");
            ShiftProgress.Progress = 0;

            StartHintLabel.Text = L.T("Зміна почнеться з цього часу");

            ToggleButton.Text = L.T("Почати зміну");
            ToggleButton.BackgroundColor = ThemeManager.Get("Accent");
            ToggleButton.TextColor = ThemeManager.Get("AccentOn");
        }

        SyncTicking(s.IsRunning);
    }

    private async void OnToggleClicked(object? sender, EventArgs e)
    {
        string? error = null;
        if (ShiftStore.Load().IsRunning) ShiftManager.StopShift();
        else error = ShiftManager.StartShiftAt(ToUtcStart(StartTimePicker.Time));

        LoadStartTimeIntoUi();
        Refresh();

        if (error is not null) await DisplayAlert(L.T("Не збережено"), error, "OK");
    }

    private async void OnStartTimeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_loading || e.PropertyName != TimePicker.TimeProperty.PropertyName) return;

        // Поки зміна не запущена, пікер — просто заготовка на майбутній старт.
        if (!ShiftStore.Load().IsRunning) return;

        var error = ShiftManager.SetShiftStart(ToUtcStart(StartTimePicker.Time));
        if (error is not null) LoadStartTimeIntoUi();   // повернути в пікер справжній початок
        Refresh();

        if (error is not null) await DisplayAlert(L.T("Не збережено"), error, "OK");
    }

    /// <summary>
    /// Пікер дає лише час доби. Якщо він сьогодні ще не настав —
    /// значить зміна почалась учора: так працює нічна зміна.
    /// </summary>
    private static DateTime ToUtcStart(TimeSpan? timeOfDay)
    {
        var local = DateTime.Today + (timeOfDay ?? DateTime.Now.TimeOfDay);
        if (local > DateTime.Now) local = local.AddDays(-1);
        return local.ToUniversalTime();
    }

    private void LoadStartTimeIntoUi()
    {
        _loading = true;
        var s = ShiftStore.Load();
        StartTimePicker.Format = s.Use12Hour ? "h:mm tt" : "HH:mm";

        StartTimePicker.Time = s.IsRunning
            ? s.StartedAtUtc!.Value.ToLocalTime().TimeOfDay
            : DateTime.Now.TimeOfDay;

        _loading = false;
    }
}
