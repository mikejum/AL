using System.Globalization;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// СТРОКА «БЫЛО» В НОВОМ ИНТЕРФЕЙСЕ ВЕЛИЧИН (решение пользователя, 05.10.2026; образец – «Собрать»): «Число» – величина своего
/// измерителя в единице строки (единица названия, иначе текущая), «Ед.» – эта единица (список единиц формата: выбор пересчитывает «Число»). «Число» – посредник: правка уходит в
/// поле измерителя (× соотношение), и дальше работают прежние проверки, откат и пересчёт сопутствующих; изменения поля
/// измерителя (откат, пересчёт) возвращаются в «Число». Прежний код строки не меняется – окна, не перешедшие на новый
/// интерфейс, этого не вызывают.
/// </summary>
public sealed partial class MergePartRowViewModel : IUnitRow
{
    public bool HasUnit => UnitNumberField is not null;

    /// <summary>По умолчанию (окна, подключающие строки через ShownMeasures): собственный измеритель, единицы его формата.</summary>
    public bool AttachDefaultUnit()
    {
        var own = ObjectMeasure;
        var currency = own.IsMoney ? UnitShow.CurrencyOf(Name) : null;
        var choices = UnitPicker.OfMeasure(own, UnitShow.Units, currency);
        if (choices.Count == 0)
        {
            return false;
        }

        AttachUnit(own, choices, UnitPicker.Preferred(UnitShow.Units, UnitShow.NameUnitOf(Name), own, currency));
        return true;
    }

    private decimal _unitRatio = 1m;
    private bool _unitSync;

    /// <summary>Поле «Число» (null – строка в прежнем интерфейсе).</summary>
    public FieldEntry? UnitNumberField { get; private set; }

    /// <summary>Единица строки (строчными).</summary>
    public string UnitLabel { get; private set; } = string.Empty;

    /// <summary>
    /// Поле «Ед.» – список единиц своего формата (решение пользователя, 05.10.2026: поле разблокировано). Выбор меняет
    /// только показ: «Число» пересчитывается в новую единицу, величина в поле измерителя прежняя.
    /// </summary>
    public FieldEntry? UnitField { get; private set; }

    /// <summary>Измеритель, который правит «Число».</summary>
    public Measure? UnitMeasure { get; private set; }

    /// <summary>
    /// Перевести строку на «Число» + «Ед.»: own – собственный измеритель, choices – единицы его формата (у номинала – валюты
    /// названия), unit – единица показа (null – основная).
    /// </summary>
    public void AttachUnit(Measure own, IReadOnlyList<UnitChoice> choices, MeasureUnit? unit)
    {
        UnitMeasure = own;
        _unitRatio = (decimal)(unit?.Ratio ?? 1d);
        UnitLabel = (unit?.Name ?? Lang.T(own.Field)).ToLower(CultureInfo.CurrentCulture);

        var source = Fld(own);
        var number = new FieldEntry { Name = "Число", IsUnitNumber = true, IsNumeric = true, IsReadOnly = source.IsReadOnly, Value = Shown(source.Value) };
        number.LockTip = source.LockTip; // почему не правится (05.10.2026)
        FieldFocus.Alias(source, number); // ошибка в скрытом поле – курсор в «Число»
        UnitNumberField = number;

        source.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(FieldEntry.Value) when !_unitSync:
                    _unitSync = true;
                    number.Value = Shown(source.Value);
                    _unitSync = false;
                    break;
                case nameof(FieldEntry.IsReadOnly):
                    number.IsReadOnly = source.IsReadOnly;
                    break;
                case nameof(FieldEntry.LockTip):
                    number.LockTip = source.LockTip;
                    break;
                case nameof(FieldEntry.Invalid) when source.Invalid:
                    number.Invalid = true;
                    break;
            }
        };
        number.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.Value) && !_unitSync)
            {
                _unitSync = true;
                source.Value = ToBase(number.Value);
                _unitSync = false;
            }
        };

        var unitField = new FieldEntry
        {
            Name = "Ед.",
            IconKind = UnitPicker.Kind,
            UnitItems = choices,
            IsReadOnly = _lockNumbers,
            SelectedUnit = choices.FirstOrDefault(c => unit is not null && c.Unit?.Id == unit.Id) ?? choices.FirstOrDefault()
        };
        UnitField = unitField;
        unitField.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.SelectedUnit) && unitField.SelectedUnit?.Unit is { } chosen)
            {
                // Величина в поле измерителя прежняя – меняется только её запись в «Числе».
                _unitRatio = (decimal)chosen.Ratio;
                UnitLabel = chosen.Name.ToLower(CultureInfo.CurrentCulture);
                _unitSync = true;
                number.Value = Shown(source.Value);
                _unitSync = false;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(UnitLabel)));
            }
        };

        // Форма: вместо полей измерителей – «Число» и «Ед.» на их месте.
        var measureFields = Measures.All.Select(Fld).ToList();
        var at = FormFields.IndexOf(measureFields.FirstOrDefault(FormFields.Contains)!);
        foreach (var f in measureFields)
        {
            FormFields.Remove(f);
        }

        at = at < 0 ? FormFields.Count : at;
        FormFields.Insert(at, number);
        FormFields.Insert(at + 1, unitField);
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(UnitNumberField)));
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(UnitField)));
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(UnitLabel)));
    }

    /// <summary>Величина в основной единице → в единице строки (не число – как есть: его покажет проверка).</summary>
    private string Shown(string? baseText)
        => TryParseUnit(baseText, out var v)
            ? (_unitRatio == 1m ? v : v / _unitRatio).ToString("0.##########", CultureInfo.CurrentCulture)
            : baseText ?? string.Empty;

    /// <summary>Набранное в единице строки → в основную единицу (не число – как есть).</summary>
    private string ToBase(string? text)
        => TryParseUnit(text, out var v)
            ? (_unitRatio == 1m ? v : v * _unitRatio).ToString("0.##########", CultureInfo.CurrentCulture)
            : text ?? string.Empty;

    private static bool TryParseUnit(string? text, out decimal value)
    {
        value = 0m;
        var t = (text ?? string.Empty).Trim().Replace(" ", string.Empty).Replace(" ", string.Empty);
        return t.Length > 0
               && decimal.TryParse(t.Replace('.', ','), NumberStyles.Number, CultureInfo.GetCultureInfo("ru-RU"), out value);
    }
}
