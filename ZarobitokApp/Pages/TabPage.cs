using ZarobitokApp.Services;

namespace ZarobitokApp.Pages;

/// <summary>
/// Спільна основа п'яти вкладок.
///
/// Вміст вкладки створюється не під час старту, а при першій появі — або трохи раніше, коли перший
/// екран уже показано (див. AppTabs): видно лише одну вкладку, а чекати довелося б на побудову всіх п'яти.
///
/// Дані й тема міняються не лише з самої вкладки (віджет, ярлик, автостоп, сусідня вкладка).
/// Перемальовуємо тільки ту, що на виду; прихована не краде кадрів і наздоганяє при появі.
/// </summary>
public abstract class TabPage : ContentPage
{
    private readonly int _generation = AppTabs.Generation;
    private bool _built;

    protected TabPage()
    {
        ShiftManager.Changed += OnStoreChanged;
        ThemeManager.Changed += OnThemeChanged;
    }

    protected bool IsOnScreen { get; private set; }

    /// <summary>Інтерфейс перестворено (інша мова, нове вікно): цю вкладку вже ніхто не бачить, і вона має мовчати.</summary>
    protected bool IsRetired => _generation != AppTabs.Generation;

    /// <summary>Створити вміст вкладки, якщо його ще немає.</summary>
    public void EnsureBuilt()
    {
        if (_built) return;
        _built = true;
        Build();
    }

    /// <summary>InitializeComponent і початковий стан. Викликається рівно один раз.</summary>
    protected abstract void Build();

    /// <summary>Заповнити вже створену вкладку даними наперед, до першої появи.</summary>
    public virtual void Prefill() { }

    /// <summary>Дані змінились, поки вкладка на виду.</summary>
    protected virtual void OnDataChanged() { }

    /// <summary>Змінилась тема: оновити кольори, задані в коді (ті, що в XAML, міняються самі).</summary>
    protected virtual void OnColorsChanged() { }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        EnsureBuilt();
        IsOnScreen = true;
    }

    protected override void OnDisappearing()
    {
        IsOnScreen = false;
        base.OnDisappearing();
    }

    private void OnStoreChanged()
    {
        if (!Unsubscribed()) MainThread.BeginInvokeOnMainThread(() => { if (IsOnScreen && !IsRetired) OnDataChanged(); });
    }

    private void OnThemeChanged()
    {
        if (!Unsubscribed() && _built) OnColorsChanged();
    }

    // Події статичні: без відписки старі вкладки лишались би в пам'яті до кінця життя процесу.
    private bool Unsubscribed()
    {
        if (!IsRetired) return false;
        ShiftManager.Changed -= OnStoreChanged;
        ThemeManager.Changed -= OnThemeChanged;
        return true;
    }
}
