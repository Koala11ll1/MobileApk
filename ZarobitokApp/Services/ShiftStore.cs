using System.Text.Json;
using ZarobitokApp.Models;

#if ANDROID
using Android.Content;
using Application = Android.App.Application;
#endif

namespace ZarobitokApp.Services;

/// <summary>
/// Єдине джерело правди для UI, віджета і фонового сервісу.
///
/// ВАЖЛИВО: віджет — це окремий BroadcastReceiver, який часто працює,
/// коли активності апки вже немає в пам'яті. Тому MAUI Preferences тут
/// не підходять напряму; звертаємось до Android SharedPreferences з
/// фіксованим іменем, доступним усім компонентам пакета.
/// </summary>
public static class ShiftStore
{
    public const string PrefsName = "zarobitok_shared_store";
    private const string KeyState = "shift_state_json";

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = false
    };

    private static readonly object Gate = new();

    public static ShiftState Load()
    {
        lock (Gate)
        {
            var raw = ReadRaw();
            if (string.IsNullOrWhiteSpace(raw)) return new ShiftState();

            try
            {
                return JsonSerializer.Deserialize<ShiftState>(raw, JsonOpts) ?? new ShiftState();
            }
            catch (JsonException)
            {
                // Пошкоджені дані краще скинути, ніж падати при старті віджета.
                return new ShiftState();
            }
        }
    }

    public static void Save(ShiftState state)
    {
        lock (Gate)
        {
            WriteRaw(JsonSerializer.Serialize(state, JsonOpts));
        }
    }

    // ---- Журнал завершених змін ----

    private const string KeyLog = "shift_log_json";

    public static List<ShiftLogEntry> LoadLog()
    {
        var raw = ReadKey(KeyLog);
        if (string.IsNullOrWhiteSpace(raw)) return new List<ShiftLogEntry>();

        try
        {
            return JsonSerializer.Deserialize<List<ShiftLogEntry>>(raw, JsonOpts)
                   ?? new List<ShiftLogEntry>();
        }
        catch (JsonException)
        {
            return new List<ShiftLogEntry>();
        }
    }

    /// <summary>
    /// Викинути помилково створену зміну з журналу. Шукаємо за часом, а не за
    /// номером: автостоп може вставити новий запис і зсунути всі номери.
    /// </summary>
    public static void RemoveLog(ShiftLogEntry entry)
    {
        var log = LoadLog();
        if (log.RemoveAll(e => e.StartedAtUtc == entry.StartedAtUtc && e.EndedAtUtc == entry.EndedAtUtc) == 0)
            return;

        WriteKey(KeyLog, JsonSerializer.Serialize(log, JsonOpts));
    }

    public static void AppendLog(ShiftLogEntry entry)
    {
        var log = LoadLog();
        log.Insert(0, entry);
        WriteKey(KeyLog, JsonSerializer.Serialize(log, JsonOpts));
    }

    // ---- Каталог типів допзаробітку (живе постійно, не прив'язаний до зміни) ----

    private const string KeyExtraItems = "extra_items_json";

    public static List<ExtraItem> LoadExtraItems()
    {
        var raw = ReadKey(KeyExtraItems);
        if (string.IsNullOrWhiteSpace(raw)) return new List<ExtraItem>();

        try
        {
            return JsonSerializer.Deserialize<List<ExtraItem>>(raw, JsonOpts) ?? new List<ExtraItem>();
        }
        catch (JsonException)
        {
            return new List<ExtraItem>();
        }
    }

    public static void SaveExtraItems(List<ExtraItem> items)
        => WriteKey(KeyExtraItems, JsonSerializer.Serialize(items, JsonOpts));

    // ---- Підробіток (окремі записи поза основною зміною) ----

    private const string KeySideJobs = "side_jobs_json";

    public static List<SideJob> LoadSideJobs()
    {
        var raw = ReadKey(KeySideJobs);
        if (string.IsNullOrWhiteSpace(raw)) return new List<SideJob>();

        try
        {
            return JsonSerializer.Deserialize<List<SideJob>>(raw, JsonOpts) ?? new List<SideJob>();
        }
        catch (JsonException)
        {
            return new List<SideJob>();
        }
    }

    public static void SaveSideJobs(List<SideJob> jobs)
        => WriteKey(KeySideJobs, JsonSerializer.Serialize(jobs, JsonOpts));

    // ---- Тіки (+1/-1 по типу допзаробітку, з міткою часу) ----

    private const string KeyExtraTicks = "extra_ticks_json";

    public static List<ExtraTick> LoadExtraTicks()
    {
        var raw = ReadKey(KeyExtraTicks);
        if (string.IsNullOrWhiteSpace(raw)) return new List<ExtraTick>();

        try
        {
            return JsonSerializer.Deserialize<List<ExtraTick>>(raw, JsonOpts) ?? new List<ExtraTick>();
        }
        catch (JsonException)
        {
            return new List<ExtraTick>();
        }
    }

    public static void SaveLog(List<ShiftLogEntry> log)
        => WriteKey(KeyLog, JsonSerializer.Serialize(log, JsonOpts));

    public static void SaveExtraTicks(List<ExtraTick> ticks)
        => WriteKey(KeyExtraTicks, JsonSerializer.Serialize(ticks, JsonOpts));

    public static void AddExtraTick(ExtraTick tick)
    {
        var ticks = LoadExtraTicks();
        ticks.Insert(0, tick);
        WriteKey(KeyExtraTicks, JsonSerializer.Serialize(ticks, JsonOpts));
    }

    // ---- Довільні рядкові налаштування (замок застосунку) ----

    public static string? GetString(string key) => ReadKey(key);

    public static void SetString(string key, string? value)
    {
        if (value is null) RemoveKey(key);
        else WriteKey(key, value);
    }

    // ---- Платформозалежна частина ----

    private static string? ReadRaw() => ReadKey(KeyState);
    private static void WriteRaw(string value) => WriteKey(KeyState, value);

    private static string? ReadKey(string key)
    {
#if ANDROID
        var prefs = Application.Context.GetSharedPreferences(PrefsName, FileCreationMode.Private);
        return prefs?.GetString(key, null);
#else
        return Preferences.Default.Get<string?>(key, null);
#endif
    }

    private static void RemoveKey(string key)
    {
#if ANDROID
        var prefs = Application.Context.GetSharedPreferences(PrefsName, FileCreationMode.Private);
        using var editor = prefs!.Edit();
        editor!.Remove(key);
        editor.Commit();
#else
        Preferences.Default.Remove(key);
#endif
    }

    private static void WriteKey(string key, string value)
    {
#if ANDROID
        var prefs = Application.Context.GetSharedPreferences(PrefsName, FileCreationMode.Private);
        using var editor = prefs!.Edit();
        editor!.PutString(key, value);

        // Commit, а не Apply: записів мало (старт/стоп/зміна налаштувань),
        // зате журнал змін гарантовано на диску, навіть якщо систему
        // зараз же вб'є процес.
        editor.Commit();
#else
        Preferences.Default.Set(key, value);
#endif
    }
}
