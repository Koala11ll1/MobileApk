using ZarobitokApp.Localization;
using ZarobitokApp.Models;
using ZarobitokApp.Services;

namespace ZarobitokApp.Pages;

/// <summary>Підробіток: додати запис (день, години, ставка) і переглянути/видалити попередні.</summary>
public partial class SideJobsPage : ContentPage
{
    // Довгий список у VerticalStackLayout гальмує — показуємо останні записи, решта лишається в даних і статистиці.
    private const int MaxShown = 100;

    // Рядки створюємо порціями: перші — одразу, решту — між кадрами. Так сторінка відкривається миттєво.
    private const int FirstBatch = 8, NextBatch = 6;
    private int _batch;          // номер побудови: порції попередньої, що ще в черзі, впізнають себе й зупиняються
    private bool _batchPending;

    private readonly string _currency;

    public SideJobsPage()
    {
        InitializeComponent();

        _currency = ShiftStore.Load().Currency;
        RateCaption.Text = L.F("Ставка, {0}/год", _currency);
        DatePick.Date = DateTime.Today;
        DatePick.MaximumDate = DateTime.Today.AddDays(1);

        // Найчастіше підробіток той самий — підставляємо назву й ставку з останнього запису.
        var last = ShiftStore.LoadSideJobs().OrderByDescending(j => j.Date).FirstOrDefault();
        if (last is not null)
        {
            TitleEntry.Text = last.Title;
            RateEntry.Text = last.RatePerHour.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        }

        RenderList();
        UpdatePreview();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
#if ANDROID
        // Модальна сторінка має своє вікно — фарбуємо його панелі, коли воно вже показане.
        UiTiming.RunLater(TimeSpan.FromMilliseconds(120), ZarobitokApp.Platforms.Android.SystemBars.Apply);
#endif
    }

    private DateTime SelectedDay => ((DatePick.Date as DateTime?) ?? DateTime.Today).Date;

    private void OnInputChanged(object? sender, TextChangedEventArgs e) => UpdatePreview();

    private void OnDateSelected(object? sender, DateChangedEventArgs e) => UpdatePreview();

    private void UpdatePreview()
    {
        ErrorLabel.IsVisible = false;
        PreviewLabel.Text = SideJobs.Preview(HoursEntry.Text, RateEntry.Text) is { } sum
            ? L.F("= {0}", EarningsCalculator.Format(sum, _currency))
            : string.Empty;
    }

    private void OnAddClicked(object? sender, EventArgs e)
    {
        var title = (TitleEntry.Text ?? string.Empty).Trim();
        var hoursOk = SideJobs.TryParseHours(HoursEntry.Text, out var hours);
        var rateOk = Input.TryDecimal(RateEntry.Text, out var rate);

        var error = !hoursOk ? L.T("Години: число, наприклад 4, 2.5 або 2:30")
            : !rateOk ? L.T("Неправильна ставка")
            : SideJobs.Validate(title, hours, rate);
        if (error is not null)
        {
            ErrorLabel.Text = error;
            ErrorLabel.IsVisible = true;
            return;
        }

        var job = new SideJob(Guid.NewGuid(), SelectedDay, title, hours, rate);
        ShiftManager.AddSideJob(job);

        HoursEntry.Text = string.Empty;   // назву й ставку лишаємо — так швидше додати ще один день
        HoursEntry.Unfocus();
        ShowAdded(job);
    }

    /// <summary>Від нових до старих.</summary>
    private static List<SideJob> Jobs() => ShiftStore.LoadSideJobs().OrderByDescending(j => j.Date).ToList();

    private void RenderList()
    {
        var jobs = Jobs();
        ShowSummary(jobs);
        JobsList.Children.Clear();
        AddRows(jobs, 0, ++_batch);
    }

    private void ShowSummary(List<SideJob> jobs)
    {
        var today = DateTime.Today;
        var month = SideJobs.ForMonth(jobs, today.Year, today.Month);
        MonthTotalLabel.Text = month.Count > 0
            ? L.F("цей місяць: {0}", EarningsCalculator.Format(month.Total, _currency))
            : string.Empty;

        EmptyLabel.IsVisible = jobs.Count == 0;
    }

    private void AddRows(List<SideJob> jobs, int from, int batch)
    {
        if (batch != _batch) return;

        var count = Math.Min(jobs.Count, MaxShown);
        var to = Math.Min(count, from + (from == 0 ? FirstBatch : NextBatch));
        for (var i = from; i < to; i++) JobsList.Children.Add(BuildRow(jobs[i]));

        _batchPending = to < count;
        if (_batchPending) Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(32), () => AddRows(jobs, to, batch));
    }

    /// <summary>Новий запис — один новий рядок на своєму місці, решта списку лишається як є.</summary>
    private void ShowAdded(SideJob job)
    {
        var jobs = Jobs();
        var at = jobs.FindIndex(j => j.Id == job.Id);
        if (_batchPending || at > JobsList.Children.Count) { RenderList(); return; }

        ShowSummary(jobs);
        if (at < MaxShown) JobsList.Children.Insert(at, BuildRow(job));
        if (JobsList.Children.Count > MaxShown) JobsList.Children.RemoveAt(MaxShown);
    }

    private void ShowDeleted(View row)
    {
        var jobs = Jobs();
        ShowSummary(jobs);
        JobsList.Children.Remove(row);

        // Список довший за показане — на місце видаленого піднімається наступний, старіший.
        var next = JobsList.Children.Count;
        if (!_batchPending && next < Math.Min(jobs.Count, MaxShown)) JobsList.Children.Add(BuildRow(jobs[next]));
    }

    private View BuildRow(SideJob job)
    {
        Border row = null!;
        var hoursText = SideJobs.FormatHours(job.Hours);

        var info = new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new Label { Text = job.Title, FontSize = 15, TextColor = ThemeManager.Get("TextPrimary") },
                new Label
                {
                    Text = L.F("{0:dd.MM.yyyy} · {1} год × {2}", job.Date, hoursText, EarningsCalculator.Format(job.RatePerHour, _currency)),
                    FontSize = 12,
                    TextColor = ThemeManager.Get("TextMuted")
                }
            }
        };

        var amount = new Label
        {
            Text = EarningsCalculator.Format(job.Earned, _currency),
            FontSize = 15,
            FontAttributes = FontAttributes.Bold,
            TextColor = ThemeManager.Get("Accent"),
            VerticalOptions = LayoutOptions.Center
        };

        var delete = new Button
        {
            Text = "✕",
            WidthRequest = 48,
            HeightRequest = 48,
            Padding = 0,
            CornerRadius = 12,
            BackgroundColor = ThemeManager.Get("Surface"),
            TextColor = ThemeManager.Get("Danger"),
            VerticalOptions = LayoutOptions.Center
        };
        SemanticProperties.SetDescription(delete, L.T("Видалити"));
        delete.Clicked += async (_, _) =>
        {
            var ok = await DisplayAlert(L.T("Видалити запис?"),
                L.F("{0}, {1:dd.MM.yyyy} — {2}", job.Title, job.Date, EarningsCalculator.Format(job.Earned, _currency)),
                L.T("Видалити"), L.T("Скасувати"));
            if (!ok) return;
            ShiftManager.DeleteSideJob(job.Id);
            ShowDeleted(row);
        };

        var grid = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto) },
            ColumnSpacing = 12
        };
        grid.Add(info, 0);
        grid.Add(amount, 1);
        grid.Add(delete, 2);

        row = new Border
        {
            BackgroundColor = ThemeManager.Get("Card"),
            Stroke = new SolidColorBrush(ThemeManager.Get("Hairline")),
            StrokeThickness = 1,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 14 },
            Padding = new Thickness(14, 8, 8, 8),
            Content = grid
        };
        return row;
    }

    private async void OnCloseClicked(object? sender, EventArgs e) => await Navigation.PopModalAsync();
}
