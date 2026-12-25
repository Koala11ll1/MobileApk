using ZarobitokApp.Models;

namespace ZarobitokApp.Services;

/// <summary>
/// Швидкий підрахунок допзаробітку по проміжках часу. Тіки сортуються один раз,
/// ціни складаються у словник один раз, а межі проміжку шукаються бінарним пошуком.
/// Один індекс служить усім екранам і віджету, поки не змінились тіки чи типи (див. ShiftStore.Extras):
/// зміна коштує O(log n), а не повний прохід по всіх тіках зі збіркою словника щоразу.
/// </summary>
public sealed class TicksIndex
{
    private readonly ExtraTick[] _sorted;
    private readonly Dictionary<Guid, decimal> _priceById;

    public TicksIndex(IEnumerable<ExtraItem> items, IEnumerable<ExtraTick> ticks)
    {
        _priceById = items.ToDictionary(i => i.Id, i => i.UnitPrice);
        _sorted = ticks.ToArray();

        // Сховище тримає новіші тіки першими, тож зазвичай досить розвернути; сортуємо, лише якщо є правки заднім числом.
        Array.Reverse(_sorted);
        for (var i = 1; i < _sorted.Length; i++)
        {
            if (_sorted[i - 1].AtUtc <= _sorted[i].AtUtc) continue;
            Array.Sort(_sorted, static (a, b) => a.AtUtc.CompareTo(b.AtUtc));
            break;
        }
    }

    /// <summary>Тіки в проміжку [fromUtc, toUtc], від старих до нових.</summary>
    public ReadOnlySpan<ExtraTick> Between(DateTime fromUtc, DateTime toUtc)
    {
        var from = LowerBound(fromUtc);
        var to = from;
        while (to < _sorted.Length && _sorted[to].AtUtc <= toUtc) to++;
        return _sorted.AsSpan(from, to - from);
    }

    /// <summary>
    /// Сума тіків у проміжку [fromUtc, toUtc]. Ціна береться зі знімка в самому тіку, тож зміна ціни типу
    /// не переписує минуле.
    /// </summary>
    public decimal Total(DateTime fromUtc, DateTime toUtc)
    {
        var sum = 0m;
        foreach (var t in Between(fromUtc, toUtc)) sum += Value(t);
        return sum;
    }

    /// <summary>Скільки одиниць кожного типу набігло в проміжку [fromUtc, toUtc].</summary>
    public Dictionary<Guid, int> Counts(DateTime fromUtc, DateTime toUtc)
    {
        var counts = new Dictionary<Guid, int>();
        foreach (var t in Between(fromUtc, toUtc)) counts[t.ItemId] = counts.GetValueOrDefault(t.ItemId) + t.Delta;
        return counts;
    }

    public decimal Value(ExtraTick t) => EarningsCalculator.TickValue(t, _priceById);

    // Перший індекс із часом >= value.
    private int LowerBound(DateTime value)
    {
        int lo = 0, hi = _sorted.Length;
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (_sorted[mid].AtUtc < value) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }
}
