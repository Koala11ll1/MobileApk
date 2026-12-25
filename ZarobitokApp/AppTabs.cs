using ZarobitokApp.Localization;
using ZarobitokApp.Pages;

namespace ZarobitokApp;

public class AppTabs : TabbedPage
{
    /// <summary>
    /// Номер "покоління" інтерфейсу. Після зміни мови чи перестворення вікна вкладки створюються заново, а старі
    /// сторінки ще підписані на статичні події; вони порівнюють свій номер із поточним і мовчать (див. TabPage).
    /// </summary>
    public static int Generation { get; private set; }

    /// <summary>Скільки дати першому екрану, перш ніж готувати решту, і пауза між кроками — щоб не заважати дотикам.</summary>
    private static readonly TimeSpan PrepareAfter = TimeSpan.FromMilliseconds(500), PrepareStep = TimeSpan.FromMilliseconds(120);

    private readonly int _generation;

    public AppTabs()
    {
        _generation = ++Generation;

        Title = L.T("Заробіток");
        ApplyColors();
        ThemeManager.Changed += ApplyColors;

        // Вкладки внизу: на високому екрані (S24 Ultra, 6.8") верх недосяжний однією рукою.
        // Гортання вкладок пальцем лишається, як і було.
        var android = On<Microsoft.Maui.Controls.PlatformConfiguration.Android>();
        Microsoft.Maui.Controls.PlatformConfiguration.AndroidSpecific.TabbedPage.SetToolbarPlacement(
            android, Microsoft.Maui.Controls.PlatformConfiguration.AndroidSpecific.ToolbarPlacement.Bottom);
        Microsoft.Maui.Controls.PlatformConfiguration.AndroidSpecific.TabbedPage.SetIsSwipePagingEnabled(android, true);

        Children.Add(new ShiftPage { Title = L.T("Зміна"), IconImageSource = "tab_shift.png" });
        Children.Add(new ExtrasPage { Title = L.T("Додатково"), IconImageSource = "tab_extras.png" });
        Children.Add(new HistoryPage { Title = L.T("Журнал"), IconImageSource = "tab_history.png" });
        Children.Add(new StatsPage { Title = L.T("Статистика"), IconImageSource = "tab_stats.png" });
        Children.Add(new SettingsPage { Title = L.T("Параметри"), IconImageSource = "tab_settings.png" });

        if (OpenSettingsOnLaunch)
        {
            OpenSettingsOnLaunch = false;
            CurrentPage = Children[^1];   // до підключення до вікна — це просто властивість, платформа не чіпається
        }

        // Стартовий екран — одразу з вмістом; решта вкладок — коли він уже на місці.
        (CurrentPage as TabPage)?.EnsureBuilt();
        Loaded += OnFirstLoaded;
    }

    private void OnFirstLoaded(object? sender, EventArgs e)
    {
        Loaded -= OnFirstLoaded;
        Dispatcher.DispatchDelayed(PrepareAfter, PrepareOtherTabs);
    }

    /// <summary>
    /// Готує решту вкладок маленькими кроками: спершу вміст, потім дані. До першого свайпу все вже на місці,
    /// а жоден крок не тримає UI-потік надовго.
    /// </summary>
    private void PrepareOtherTabs()
    {
        var steps = new Queue<Action>();
        foreach (var tab in Children.OfType<TabPage>().Where(t => t != CurrentPage))
        {
            steps.Enqueue(tab.EnsureBuilt);
            steps.Enqueue(tab.Prefill);
        }
        Next();

        void Next()
        {
            if (_generation != Generation || !steps.TryDequeue(out var step)) return;
            step();
            Dispatcher.DispatchDelayed(PrepareStep, Next);
        }
    }

    private void ApplyColors()
    {
        if (_generation != Generation) { ThemeManager.Changed -= ApplyColors; return; }

        BackgroundColor = ThemeManager.Get("Bg");
        BarBackgroundColor = ThemeManager.Get("Card");
        SelectedTabColor = ThemeManager.Get("Accent");
        UnselectedTabColor = ThemeManager.Get("TextMuted");
    }

    /// <summary>Після перезапуску активності (зміна мови) лишаємо користувача в налаштуваннях.</summary>
    public static bool OpenSettingsOnLaunch { get; set; }

    /// <summary>
    /// Зміна мови: тексти беруться під час створення сторінок, тож потрібен новий екземпляр інтерфейсу.
    /// Підміна Window.Page на запущеному вікні в MAUI на Android не відмальовується, тому
    /// перезапускаємо саму активність — вікно й вкладки створюються заново з новою мовою.
    /// </summary>
    public static void Rebuild()
    {
        Generation++;           // старі сторінки замовкають одразу, не чекаючи на новий інтерфейс
        OpenSettingsOnLaunch = true;

#if ANDROID
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            await Task.Delay(400);   // дати пікеру мови закрити своє діалогове вікно
            Microsoft.Maui.ApplicationModel.Platform.CurrentActivity?.Recreate();
        });
#endif
    }
}
