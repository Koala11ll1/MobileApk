using ZarobitokApp.Localization;
using ZarobitokApp.Models;
using ZarobitokApp.Services;

namespace ZarobitokApp.Pages;

public partial class ExtrasPage : TabPage
{
    private IDispatcherTimer? _timer;
    private int _shownVersion = -1;
    private DateTime _shownDay;

    protected override void Build() => InitializeComponent();

    public override void Prefill() { if (IsStale()) Refresh(); }

    /// <summary>Зміна могла завершитись сама, а «+1» — прийти з віджета. Після власних дій версія вже показана.</summary>
    protected override void OnDataChanged() { if (IsStale()) Refresh(); }

    private bool IsStale() => _shownVersion != ShiftManager.Version || _shownDay != DateTime.Today;

    protected override void OnAppearing()
    {
        base.OnAppearing();

        if (IsStale()) UiTiming.RunLater(UiTiming.AfterSwipe, () => { if (IsOnScreen && IsStale()) Refresh(); });
        else SyncTicking(ShiftStore.Load().IsRunning);
    }

    protected override void OnDisappearing()
    {
        SyncTicking(false);
        base.OnDisappearing();
    }

    protected override void OnStopped() => SyncTicking(false);   // згорнуту апку про кінець зміни сповістить будильник

    protected override void OnResumed()
    {
        if (IsStale()) Refresh();
        else SyncTicking(ShiftStore.Load().IsRunning);
    }

    /// <summary>
    /// Лічильники міняються лише від дій, тож перемальовувати їх за таймером нема чого. Таймер потрібен
    /// тільки під час зміни й лише для одного: помітити, що план вийшов і зміна завершилась сама.
    /// </summary>
    private void SyncTicking(bool running)
    {
        if (running)
        {
            if (_timer is not null) return;

            _timer = Dispatcher.CreateTimer();
            _timer.Interval = TimeSpan.FromSeconds(3);
            _timer.Tick += (_, _) =>
            {
                if (IsRetired) SyncTicking(false);
                else ShiftManager.CheckAutoStop();   // завершила — прийде Changed, і екран оновиться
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
        _shownVersion = ShiftManager.Version;
        _shownDay = DateTime.Today;

        var s = ShiftStore.Load();
        UpdateSideJobsButton(s);
        NoShiftLabel.IsVisible = !s.IsRunning;

        var now = DateTime.UtcNow;
        var counts = s.IsRunning ? ShiftStore.Extras.Counts(s.StartedAtUtc!.Value, now) : new Dictionary<Guid, int>();
        var active = ShiftStore.LoadExtraItems().Where(i => !i.Archived).ToList();
        ExtraRow.Show(ItemsView, active, counts, s.Currency, canEdit: s.IsRunning);

        var total = s.IsRunning ? ShiftStore.Extras.Total(s.StartedAtUtc!.Value, now) : 0m;
        ShiftExtrasTotalLabel.Text = EarningsCalculator.Format(total, s.Currency);

        SyncTicking(s.IsRunning && IsOnScreen && !IsInBackground);
    }

    private async void OnAddClicked(object? sender, EventArgs e)
    {
        var label = LabelEntry.Text?.Trim();
        if (string.IsNullOrWhiteSpace(label)) return;

        if (!Input.TryDecimal(PriceEntry.Text, out var price) || price is <= 0 or > Limits.MaxPrice) return;

        var existing = ShiftStore.LoadExtraItems()
            .FirstOrDefault(i => string.Equals(i.Label, label, StringComparison.OrdinalIgnoreCase));

        if (existing is { Archived: false })
        {
            // Ціну активного типу тут не міняємо — для цього є меню «⋯» біля нього.
            await DisplayAlert(L.T("Вже є"),
                L.F("«{0}» уже в списку за {1:0.##}. Щоб змінити ціну, натисни «⋯» біля нього.", existing.Label, existing.UnitPrice), "OK");
            return;
        }

        if (existing is not null)
            ShiftManager.RestoreExtraItem(existing.Id, price);   // був прибраний — повертаємо з новою ціною
        else
            ShiftManager.AddOrGetExtraItem(label, price);

        LabelEntry.Text = string.Empty;
        PriceEntry.Text = string.Empty;
        Refresh();
    }

    private async void OnMenuClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: ExtraRow row }) return;

        var changePrice = L.T("Змінити ціну");
        var rename = L.T("Перейменувати");
        var remove = L.T("Прибрати зі списку");

        var action = await DisplayActionSheet(row.Label, L.T("Скасувати"), null, changePrice, rename, remove);

        switch (action)
        {
            case var a when a == changePrice:
            {
                var text = await DisplayPromptAsync(
                    row.Label, L.T("Нова ціна за одиницю. Минулі підрахунки не зміняться."),
                    L.T("Зберегти"), L.T("Скасувати"), keyboard: Keyboard.Numeric, initialValue: row.Price.ToString("0.##"));
                if (!Input.TryDecimal(text, out var price) || price is <= 0 or > Limits.MaxPrice) return;
                ShiftManager.UpdateExtraItem(row.Id, row.Label, price);
                break;
            }
            case var a when a == rename:
            {
                var name = (await DisplayPromptAsync(
                    L.T("Нова назва"), row.Label, L.T("Зберегти"), L.T("Скасувати"), initialValue: row.Label))?.Trim();
                if (string.IsNullOrWhiteSpace(name)) return;

                var clash = ShiftStore.LoadExtraItems().Any(i => i.Id != row.Id
                    && string.Equals(i.Label, name, StringComparison.OrdinalIgnoreCase));
                if (clash)
                {
                    await DisplayAlert(L.T("Назва зайнята"), L.F("Тип «{0}» уже існує.", name), "OK");
                    return;
                }
                ShiftManager.UpdateExtraItem(row.Id, name, row.Price);
                break;
            }
            case var a when a == remove:
            {
                var ok = await DisplayAlert(L.T("Прибрати зі списку?"),
                    L.F("«{0}» зникне зі списку, але минулі підрахунки в журналі збережуться.", row.Label),
                    L.T("Прибрати"), L.T("Скасувати"));
                if (!ok) return;
                ShiftManager.ArchiveExtraItem(row.Id);
                break;
            }
            default:
                return;
        }

        Refresh();
    }

    private void OnPlusClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: ExtraRow row }) return;
        ShiftManager.Tick(row.Id, +1);
        Refresh();
    }

    private void OnMinusClicked(object? sender, EventArgs e)
    {
        if (sender is not Button { CommandParameter: ExtraRow row } || row.Count <= 0) return;
        ShiftManager.Tick(row.Id, -1);
        Refresh();
    }

    // ---- Підробіток ----

    private void UpdateSideJobsButton(ShiftState s)
    {
        var today = DateTime.Today;
        var month = SideJobs.ForMonth(ShiftStore.LoadSideJobs(), today.Year, today.Month);
        SideJobsButton.Text = month.Count > 0
            ? L.F("＋ Підробіток  ·  цей місяць {0}", EarningsCalculator.Format(month.Total, s.Currency))
            : L.T("＋ Підробіток (окрема робота)");
    }

    private async void OnSideJobsClicked(object? sender, EventArgs e)
        => await Navigation.PushModalAsync(new SideJobsPage());
}
