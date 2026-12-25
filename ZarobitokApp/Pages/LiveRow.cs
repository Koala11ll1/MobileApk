using System.ComponentModel;
using System.Runtime.CompilerServices;
using ZarobitokApp.Localization;
using ZarobitokApp.Models;

namespace ZarobitokApp.Pages;

/// <summary>
/// Рядок списку, який оновлює на екрані лише те своє поле, що змінилось. Без цього кожне «+/−»
/// чи інший місяць у календарі перебудовували б увесь список.
/// </summary>
public abstract class LiveRow : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>Тип допзаробітку з лічильником — і в поточній зміні, і в деталях дня.</summary>
public sealed class ExtraRow : LiveRow
{
    private string _label = "", _priceText = "";
    private int _count;
    private bool _canIncrement, _canDecrement;

    private ExtraRow(Guid id) => Id = id;

    public Guid Id { get; }
    public decimal Price { get; private set; }
    public string Label { get => _label; private set => Set(ref _label, value); }
    public string PriceText { get => _priceText; private set => Set(ref _priceText, value); }
    public int Count { get => _count; private set => Set(ref _count, value); }
    public bool CanIncrement { get => _canIncrement; private set => Set(ref _canIncrement, value); }
    public bool CanDecrement { get => _canDecrement; private set => Set(ref _canDecrement, value); }

    /// <summary>
    /// Показує типи з лічильниками. Якщо набір і порядок ті самі, рядки оновлюються на місці, інакше список стає новим.
    /// </summary>
    public static void Show(
        CollectionView view, IReadOnlyList<ExtraItem> items, IReadOnlyDictionary<Guid, int> counts, string currency, bool canEdit)
    {
        var shown = view.ItemsSource as List<ExtraRow>;
        var same = shown is not null && shown.Select(r => r.Id).SequenceEqual(items.Select(i => i.Id));
        var rows = same ? shown! : items.Select(i => new ExtraRow(i.Id)).ToList();

        for (var i = 0; i < rows.Count; i++)
        {
            var (row, item) = (rows[i], items[i]);
            row.Price = item.UnitPrice;
            row.Label = item.Label;
            row.PriceText = $"{item.UnitPrice:0.##} {currency}/{L.T("шт")}";
            row.Count = Math.Max(0, counts.GetValueOrDefault(item.Id));
            row.CanIncrement = canEdit;
            row.CanDecrement = canEdit && row.Count > 0;
        }

        if (!same) view.ItemsSource = rows;
    }
}
