using System.Globalization;
using AL.Data;

namespace AL.ViewModels;

/// <summary>
/// «ЧИСЛО» И «ЕД.» ДЛЯ СТРОКИ С ПОЛЯМИ ИЗМЕРИТЕЛЕЙ (новый интерфейс величин, решение пользователя, 05.10.2026) – для строк,
/// у которых своего посредника нет (образцы – MergePartRowViewModel/SplitPartRowViewModel.AttachUnit). «Число» – величина
/// поля собственного измерителя в выбранной единице, правка уходит в поле (× соотношение), изменения поля возвращаются;
/// «Ед.» – список единиц того же формата, выбор меняет только показ. В форме строки оба поля встают на место полей
/// измерителей.
/// </summary>
public sealed class UnitProxy
{
    private readonly FieldEntry _source;
    private decimal _ratio;
    private bool _sync;

    public FieldEntry Number { get; }

    public FieldEntry Unit { get; }

    private UnitProxy(FieldEntry source, IReadOnlyList<UnitChoice> choices, MeasureUnit? unit)
    {
        _source = source;
        _ratio = (decimal)(unit?.Ratio ?? 1d);
        Number = new FieldEntry { Name = "Число", IsUnitNumber = true, IsNumeric = true, IsReadOnly = source.IsReadOnly };
        FieldFocus.Alias(source, Number); // ошибка в скрытом поле – курсор в «Число»
        Unit = new FieldEntry
        {
            Name = "Ед.",
            IconKind = UnitPicker.Kind,
            UnitItems = choices,
            SelectedUnit = choices.FirstOrDefault(c => unit is not null && c.Unit?.Id == unit.Id) ?? choices.FirstOrDefault()
        };
        Show();

        source.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(FieldEntry.Value) when !_sync:
                    Show();
                    break;
                case nameof(FieldEntry.IsReadOnly):
                    Number.IsReadOnly = source.IsReadOnly;
                    break;
                case nameof(FieldEntry.Invalid):
                    Number.Invalid = source.Invalid;
                    break;
            }
        };
        Number.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.Value) && !_sync)
            {
                _sync = true;
                source.Value = Convert(Number.Value, toBase: true);
                _sync = false;
            }
        };
        Unit.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.SelectedUnit) && Unit.SelectedUnit?.Unit is { } chosen)
            {
                _ratio = (decimal)chosen.Ratio;
                Show();
            }
        };
    }

    /// <summary>
    /// Посредник для поля собственного измерителя own (единица – названия, иначе текущая; у денег – валюты названия); поля
    /// измерителей формы заменяются «Числом» и «Ед.». null – единиц нет (строка остаётся в прежнем виде).
    /// </summary>
    public static UnitProxy? Attach(string? name, Measure own, Func<Measure, FieldEntry> fieldOf, IList<FieldEntry> formFields)
    {
        var currency = own.IsMoney ? UnitShow.CurrencyOf(name) : null;
        var choices = UnitPicker.OfMeasure(own, UnitShow.Units, currency);
        if (choices.Count == 0)
        {
            return null;
        }

        var proxy = new UnitProxy(fieldOf(own), choices,
            UnitPicker.Preferred(UnitShow.Units, UnitShow.NameUnitOf(name), own, currency));

        var measureFields = Measures.All.Select(fieldOf).ToList();
        var at = formFields.IndexOf(measureFields.FirstOrDefault(formFields.Contains)!);
        foreach (var f in measureFields)
        {
            formFields.Remove(f);
        }

        at = at < 0 ? formFields.Count : at;
        formFields.Insert(at, proxy.Number);
        formFields.Insert(at + 1, proxy.Unit);
        return proxy;
    }

    private void Show()
    {
        _sync = true;
        Number.Value = Convert(_source.Value, toBase: false);
        _sync = false;
    }

    /// <summary>Пересчёт между основной единицей и выбранной (ноль показывается пустым; не число – как есть).</summary>
    private string Convert(string? text, bool toBase)
    {
        var t = (text ?? string.Empty).Trim().Replace(" ", string.Empty).Replace(" ", string.Empty);
        if (t.Length == 0 || !decimal.TryParse(t.Replace('.', ','), NumberStyles.Number, CultureInfo.GetCultureInfo("ru-RU"), out var v))
        {
            return text ?? string.Empty;
        }

        if (!toBase && v == 0m)
        {
            return string.Empty;
        }

        var r = _ratio == 1m ? v : toBase ? v * _ratio : v / _ratio;
        return r.ToString("0.##########", CultureInfo.CurrentCulture);
    }
}
