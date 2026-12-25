namespace ZarobitokApp.Services;

/// <summary>Заміна MAUI Preferences для тестів: ShiftStore поза Android пише саме сюди.</summary>
public static class Preferences
{
    public static FakePreferences Default { get; } = new();
}

public sealed class FakePreferences
{
    private readonly Dictionary<string, string> _data = new();

    public T Get<T>(string key, T fallback) => _data.TryGetValue(key, out var v) ? (T)(object)v : fallback;
    public void Set(string key, string value) => _data[key] = value;
    public void Remove(string key) => _data.Remove(key);
    public void Clear() => _data.Clear();
}
