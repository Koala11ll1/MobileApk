using ZarobitokApp.Localization;
using System.ComponentModel;
using ZarobitokApp.Models;
using ZarobitokApp.Services;

namespace ZarobitokApp.Pages;

public partial class ShiftPage : TabPage
{
    private IDispatcherTimer? _timer;
    private Window? _window;
    private bool _inBackground;

    private bool _loading;
    private bool _startPicked;   // час початку вибрала людина; інакше пікер просто показує «зараз»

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

        // Повернення у згорнуту апку вкладка сама не бачить: OnAppearing тоді не викликається.
        _inBackground = false;
        _window = Window;
        if (_window is not null)
        {
            _window.Stopped += OnStopped;
            _window.Resumed += OnResumed;
        }

        LoadStartTimeIntoUi();
        Refresh();
    }

    protected override void OnDisappearing()
    {
        if (_window is not null)
        {
            _window.Stopped -= OnStopped;
            _window.Resumed -= OnResumed;
            _window = null;
        }

        StopTicking();
        base.OnDisappearing();
    }

    private void OnStopped(object? sender, EventArgs e)
    {
        _inBackground = true;
        StopTicking();
    }

    private void OnResumed(object? sender, EventArgs e)
    {
        _inBackground = false;
        Refresh();
    }

    /// <summary>
    /// Поки зміна триває, цифра росте щосекунди. На простому екрані міняється лише час, з якого почнеться
    /// зміна (і підсумок дня опівночі), — для цього досить раз на хвилину. Згорнута апка не тікає зовсім:
    /// кінець зміни відлічує будильник, а свіжі цифри рахуються при поверненні.
    /// </summary>
    private void SyncTicking(bool running)
    {
        if (_inBackground) return;

        var next = TimeSpan.FromSeconds(running ? 1 : 60 - DateTime.Now.Second);
        if (_timer is null)
        {
            _timer = Dispatcher.CreateTimer();
            _timer.Tick += (_, _) =>
            {
                if (IsRetired) StopTicking();
                else Refresh();
            };
        }
        else if (running && _timer.Interval == next)
        {
            return;   // уже тікає щосекунди
        }

        _timer.Stop();
        _timer.Interval = next;
        _timer.Start();
    }

    private void StopTicking()
    {
        _timer?.Stop();
        _timer = null;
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
            if (!_startPicked) LoadStartTimeIntoUi();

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
        else error = _startPicked
            ? ShiftManager.StartShiftAt(ToUtcStart(StartTimePicker.Time))
            : ShiftManager.StartShift();

        LoadStartTimeIntoUi();
        Refresh();

        if (error is not null) await DisplayAlert(L.T("Не збережено"), error, "OK");
    }

    private async void OnStartTimeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_loading || e.PropertyName != TimePicker.TimeProperty.PropertyName) return;

        // Поки зміна не запущена, пікер — просто заготовка на майбутній старт.
        if (!ShiftStore.Load().IsRunning)
        {
            _startPicked = true;
            return;
        }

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
        _startPicked = false;
        var s = ShiftStore.Load();
        StartTimePicker.Format = s.Use12Hour ? "h:mm tt" : "HH:mm";

        StartTimePicker.Time = s.IsRunning
            ? s.StartedAtUtc!.Value.ToLocalTime().TimeOfDay
            : DateTime.Now.TimeOfDay;

        _loading = false;
    }
}
