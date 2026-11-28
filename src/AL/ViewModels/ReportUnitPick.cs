using System.Globalization;
using AL.Data;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>
/// ЕДИНИЦА, В КОТОРОЙ СТРОИТСЯ ОТЧЁТ «ОСТАТКИ И ОБОРОТЫ» ПО ИЗМЕРИТЕЛЮ (решение пользователя, 06.10.2026): список рядом с
/// галочкой числового поля на вкладке «Числовые измерители». По умолчанию – основная единица («Единицы измерения»). Отчёт
/// считает в основной единице и делит на соотношение выбранной (BalanceReportViewModel.FieldValue).
/// </summary>
public sealed partial class ReportUnitPick : ObservableObject
{
    public ReportUnitPick(Measure measure, IReadOnlyList<MeasureUnit> units)
    {
        Measure = measure;
        Items = units.Where(u => u.Measure == measure)
            .OrderByDescending(u => u.IsBase).ThenByDescending(u => u.Ratio)
            .Select(u => new ReportUnitItem(u))
            .ToList();
        _selected = Items.FirstOrDefault(i => i.Unit.IsBase) ?? Items.FirstOrDefault();
    }

    public Measure Measure { get; }

    public IReadOnlyList<ReportUnitItem> Items { get; }

    [ObservableProperty]
    private ReportUnitItem? _selected;

    /// <summary>Вернуть основную единицу (умолчание).</summary>
    public void Reset() => Selected = Items.FirstOrDefault(i => i.Unit.IsBase) ?? Items.FirstOrDefault();

    /// <summary>Выбрать единицу по ключу (сохранённый отчёт); нет такой – умолчание.</summary>
    public void SelectById(int? id)
    {
        if (id is { } value && Items.FirstOrDefault(i => i.Unit.Id == value) is { } item)
        {
            Selected = item;
            return;
        }

        Reset();
    }
}

/// <summary>Пункт списка единиц отчёта (подпись строчными, как во всех списках единиц).</summary>
public sealed record ReportUnitItem(MeasureUnit Unit)
{
    public string Text => Unit.Name.ToLower(CultureInfo.CurrentCulture);

    public override string ToString() => Text;
}
