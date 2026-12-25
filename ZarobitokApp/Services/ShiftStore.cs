using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using ZarobitokApp.Models;

#if ANDROID
using Android.Content;
using Application = Android.App.Application;
#endif

namespace ZarobitokApp.Services;

/// <summary>
/// Єдине джерело правди для UI, віджета і будильників.
///
/// ВАЖЛИВО: віджет — це окремий BroadcastReceiver, який часто працює,
/// коли активності апки вже немає в пам'яті. Тому MAUI Preferences тут
/// не підходять напряму; звертаємось до Android SharedPreferences з
/// фіксованим іменем, доступним усім компонентам пакета.
///
/// Розібрані дані тримаємо в пам'яті: екрани, віджет і будильники живуть в одному процесі, а пише в
/// сховище лише цей клас, тож JSON розбирається один раз на процес, а не на кожен тик таймера.
/// Load* віддають копії — їх можна міняти, на збережене це не впливає, поки не викликано Save*.
/// </summary>
public static class ShiftStore
{
    public const string PrefsName = "zarobitok_shared_store";

    private const string KeyState = "shift_state_json";
    private const string KeyLog = "shift_log_json";
    private const string KeyExtraItems = "extra_items_json";
    private const string KeyExtraTicks = "extra_ticks_json";
    private const string KeySideJobs = "side_jobs_json";

    private static readonly object Gate = new();

    private static ShiftState? _state;
    private static string? _stateJson;
    private static List<ShiftLogEntry>? _log;
    private static List<ExtraItem>? _items;
    private static List<ExtraTick>? _ticks;
    private static List<SideJob>? _sideJobs;
    private static TicksIndex? _extras;

    // ---- Читання ----

    public static ShiftState Load()
    {
        lock (Gate)
        {
            if (_state is null)
            {
                _stateJson = ReadKey(KeyState);
                _state = Parse(_stateJson, StoreJson.Default.ShiftState) ?? new ShiftState();
            }
            return _state.Clone();
        }
    }

    /// <summary>Журнал завершених змін, від нових до старих.</summary>
    public static List<ShiftLogEntry> LoadLog() => Copy(ref _log, KeyLog, StoreJson.Default.ListShiftLogEntry);

    /// <summary>Каталог типів допзаробітку (живе постійно, не прив'язаний до зміни).</summary>
    public static List<ExtraItem> LoadExtraItems() => Copy(ref _items, KeyExtraItems, StoreJson.Default.ListExtraItem);

    /// <summary>Тіки (+1/−1 по типу допзаробітку, з міткою часу), від нових до старих.</summary>
    public static List<ExtraTick> LoadExtraTicks() => Copy(ref _ticks, KeyExtraTicks, StoreJson.Default.ListExtraTick);

    /// <summary>Підробіток (окремі записи поза основною зміною).</summary>
    public static List<SideJob> LoadSideJobs() => Copy(ref _sideJobs, KeySideJobs, StoreJson.Default.ListSideJob);

    /// <summary>
    /// Індекс допзаробітку — спільний для екранів і віджета. Будується наново, лише коли змінились тіки чи типи.
    /// </summary>
    public static TicksIndex Extras
    {
        get { lock (Gate) return _extras ??= new TicksIndex(LoadExtraItems(), LoadExtraTicks()); }
    }

    private static List<T> Copy<T>(ref List<T>? cache, string key, JsonTypeInfo<List<T>> json)
    {
        lock (Gate) return new List<T>(cache ??= Parse(ReadKey(key), json) ?? new List<T>());
    }

    private static T? Parse<T>(string? raw, JsonTypeInfo<T> json) where T : class
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;

        try
        {
            return JsonSerializer.Deserialize(raw, json);
        }
        catch (JsonException)
        {
            return null;   // пошкоджені дані краще скинути, ніж падати при старті віджета
        }
    }

    // ---- Запис ----

    /// <summary>Зберігає налаштування й поточну зміну. False — усе так само, як було, і на диск нічого не пішло.</summary>
    public static bool Save(ShiftState state)
    {
        lock (Gate)
        {
            Load();   // щоб було з чим порівняти
            var json = JsonSerializer.Serialize(state, StoreJson.Default.ShiftState);
            if (json == _stateJson) return false;

            SaveAll(state: state);
            return true;
        }
    }

    public static void SaveLog(List<ShiftLogEntry> log) => SaveAll(log: log);
    public static void SaveExtraItems(List<ExtraItem> items) => SaveAll(items: items);
    public static void SaveExtraTicks(List<ExtraTick> ticks) => SaveAll(ticks: ticks);
    public static void SaveSideJobs(List<SideJob> jobs) => SaveAll(sideJobs: jobs);

    /// <summary>
    /// Записує передані частини одним комітом: на диску або все разом, або нічого. Тому зміна не може
    /// водночас лишитись і в журналі, і «поточною», якщо процес уб'ють посеред запису.
    /// </summary>
    public static void SaveAll(
        ShiftState? state = null, List<ShiftLogEntry>? log = null, List<ExtraItem>? items = null,
        List<ExtraTick>? ticks = null, List<SideJob>? sideJobs = null)
    {
        lock (Gate)
        {
            var changes = new List<(string Key, string Json)>(5);

            if (state is not null)
            {
                _state = state.Clone();
                _stateJson = JsonSerializer.Serialize(_state, StoreJson.Default.ShiftState);
                changes.Add((KeyState, _stateJson));
            }
            if (log is not null) Replace(ref _log, log, KeyLog, StoreJson.Default.ListShiftLogEntry);
            if (items is not null) Replace(ref _items, items, KeyExtraItems, StoreJson.Default.ListExtraItem);
            if (ticks is not null) Replace(ref _ticks, ticks, KeyExtraTicks, StoreJson.Default.ListExtraTick);
            if (sideJobs is not null) Replace(ref _sideJobs, sideJobs, KeySideJobs, StoreJson.Default.ListSideJob);
            if (items is not null || ticks is not null) _extras = null;

            WriteKeys(changes);

            void Replace<T>(ref List<T>? cache, List<T> value, string key, JsonTypeInfo<List<T>> json)
            {
                cache = new List<T>(value);
                changes.Add((key, JsonSerializer.Serialize(cache, json)));
            }
        }
    }

    /// <summary>Лише для тестів: забути розібране, наче процес щойно стартував.</summary>
    internal static void ForgetCache()
    {
        lock (Gate)
        {
            _state = null;
            _stateJson = null;
            _log = null;
            _items = null;
            _ticks = null;
            _sideJobs = null;
            _extras = null;
        }
    }

    // ---- Довільні рядкові налаштування (замок застосунку, журнал збоїв) ----

    public static string? GetString(string key) => ReadKey(key);

    public static void SetString(string key, string? value)
    {
        if (value is null) RemoveKey(key);
        else WriteKeys(new[] { (key, value) });
    }

    // ---- Платформозалежна частина ----

#if ANDROID
    private static ISharedPreferences? _prefs;

    private static ISharedPreferences Prefs
        => _prefs ??= Application.Context.GetSharedPreferences(PrefsName, FileCreationMode.Private)!;

    private static string? ReadKey(string key) => Prefs.GetString(key, null);

    private static void RemoveKey(string key)
    {
        using var editor = Prefs.Edit()!;
        editor.Remove(key);
        editor.Commit();
    }

    private static void WriteKeys(IEnumerable<(string Key, string Value)> changes)
    {
        using var editor = Prefs.Edit()!;
        foreach (var (key, value) in changes) editor.PutString(key, value);

        // Commit, а не Apply: записів мало (старт/стоп/зміна налаштувань),
        // зате журнал змін гарантовано на диску, навіть якщо систему
        // зараз же вб'є процес.
        editor.Commit();
    }
#else
    private static string? ReadKey(string key) => Preferences.Default.Get<string?>(key, null);

    private static void RemoveKey(string key) => Preferences.Default.Remove(key);

    private static void WriteKeys(IEnumerable<(string Key, string Value)> changes)
    {
        foreach (var (key, value) in changes) Preferences.Default.Set(key, value);
    }
#endif
}
