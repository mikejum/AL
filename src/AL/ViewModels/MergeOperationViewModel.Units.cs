using System.Globalization;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «СОБРАТЬ» (И «СПЛАВИТЬ») В НОВОМ ИНТЕРФЕЙСЕ ВЕЛИЧИН (решение пользователя, 05.10.2026; образец для окон действий):
/// итог задаётся двумя полями – «Число» и «Единица измерения» (формат / единица, без денег). Прежние поля измерителей итога
/// остаются скрытыми: расчёт предложения (RecalcStalo), проверки «ровно одно», «итог больше суммы», коэффициенты и запись
/// работают с ними, как прежде. Пока число не правили, оно показывает предложенное в выбранной единице; при записи
/// число × соотношение ложится в поле своего измерителя, прочие очищаются.
/// «Было» – у каждой строки «Число» в единице названия (иначе текущей) и «Ед.» (MergePartRowViewModel.AttachUnit).
/// </summary>
public sealed partial class MergeOperationViewModel
{
    public const string FNumber = "Число";
    public const string FUnit = "Единица измерения";

    private FieldEntry? _numberField;
    private FieldEntry? _unitField;
    private bool _numberEdited;
    private bool _unitChosen;
    private bool _syncing;
    private bool? _unitInput;

    /// <summary>Режим двух полей – по общей галочке «Новый интерфейс» (тесты задают явно).</summary>
    public bool UnitInput
    {
        get => _unitInput ?? NumberUnitPreview.Enabled;
        set => _unitInput = value;
    }

    private static string MainCurrency => (UserSettings.Current.MainCurrency ?? string.Empty).Trim();

    private IReadOnlyList<MeasureUnit>? _units;

    private IReadOnlyList<MeasureUnit> Units()
    {
        if (_units is null)
        {
            try
            {
                _units = _repo.GetMeasureUnits();
            }
            catch
            {
                _units = Array.Empty<MeasureUnit>();
            }
        }

        return _units;
    }

    /// <summary>Поля «Число» и «Единица измерения» итога – на месте полей измерителей.</summary>
    private void BuildUnitFields()
    {
        _numberField = new FieldEntry { Name = FNumber, IsUnitNumber = true, Value = string.Empty, IsNumeric = true };
        _numberField.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.Value) && !_syncing)
            {
                _numberEdited = true;
            }
        };

        _unitField = new FieldEntry
        {
            Name = FUnit,
            IconKind = UnitPicker.Kind,
            RebuildUnitItems = () => UnitPicker.Build(Measures.All.Where(m => !m.IsMoney), UnitShow.Units, MainCurrency),
            // Итог сборки и плавки не бывает денежным – номинал у него сопутствующий (только просмотр).
            UnitItems = UnitPicker.Build(Measures.All.Where(m => !m.IsMoney), Units(), MainCurrency)
        };
        _unitField.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.SelectedUnit) && !_syncing)
            {
                _unitChosen = true;
                SyncNumberFromHidden();
                ApplyFactorLock();
            }
        };

        Fields.Add(_numberField);
        Fields.Add(_unitField);
    }

    /// <summary>
    /// Предложенное окном – в «Число» (пока его не правили): единица – выбранная пользователем, иначе текущая единица
    /// того измерителя, который предложил расчёт (у «Собрать» – количество, у «Сплавить» – общий измеритель).
    /// </summary>
    private void SyncNumberFromHidden()
    {
        if (!UnitInput || _numberEdited || _numberField is null || _unitField?.UnitItems is not { } items)
        {
            return;
        }

        _syncing = true;
        try
        {
            if (!_unitChosen)
            {
                var proposed = SetResultMeasures().FirstOrDefault() ?? Measures.Qty;
                if (_unitField.SelectedUnit?.Measure != proposed || _unitField.SelectedUnit.Unit is null)
                {
                    _unitField.SelectedUnit = UnitPicker.Default(items, proposed, null, MainCurrency);
                }
            }

            var chosen = _unitField.SelectedUnit;
            var text = chosen is null ? string.Empty : ResultField(chosen.Measure)?.Value ?? string.Empty;
            _numberField.Value = chosen?.Unit is { } unit && TryParse(text, out var baseValue) && baseValue != 0m
                ? Format(unit.Ratio == 1d ? baseValue : baseValue / (decimal)unit.Ratio)
                : string.Empty;
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>
    /// «Число» × соотношение – в скрытое поле измерителя выбранной единицы, прочие поля измерителей – пусто. Текст ошибки –
    /// величина не число или не помещается в точность хранения.
    /// </summary>
    private string? PushNumberToHidden()
    {
        if (_unitField?.SelectedUnit is not { Unit: { } unit } chosen)
        {
            return "Выберите единицу измерения.";
        }

        var m = chosen.Measure;
        var text = _numberEdited ? _numberField?.Value : ResultField(m)?.Value;
        if (!TryParse(text, out var entered))
        {
            return NumericField.InvalidFormatMessage;
        }

        var value = _numberEdited ? entered * (decimal)unit.Ratio : entered;
        if (m.Round(value) != value)
        {
            return NumericField.RoundingMessage;
        }

        _syncing = true;
        try
        {
            foreach (var mm in Measures.All.Where(x => !x.IsMoney))
            {
                if (ResultField(mm) is { } field)
                {
                    field.Value = mm == m ? Format(value) : string.Empty;
                }
            }
        }
        finally
        {
            _syncing = false;
        }

        return null;
    }

    private static bool TryParse(string? text, out decimal value)
        => decimal.TryParse((text ?? string.Empty).Replace(" ", string.Empty).Replace(" ", string.Empty).Replace('.', ','),
            NumberStyles.Number, CultureInfo.GetCultureInfo("ru-RU"), out value);

    private static string Format(decimal value)
        => value.ToString("0.##########", CultureInfo.GetCultureInfo("ru-RU"));

    private IReadOnlyDictionary<string, string>? _currencies;

    /// <summary>Валюта денежного названия (из допсправочника), иначе основная.</summary>
    private string CurrencyOf(string name)
    {
        if (_currencies is null)
        {
            try
            {
                _currencies = _repo.GetObjectCurrencies();
            }
            catch
            {
                _currencies = new Dictionary<string, string>();
            }
        }

        return _currencies.TryGetValue(name.Trim(), out var c) && !string.IsNullOrWhiteSpace(c) ? c.Trim() : MainCurrency;
    }

    /// <summary>«Было»: строка переводится на «Число» и «Ед.» – список единиц своего формата (у денег – валюты названия).</summary>
    private void AttachRowUnit(MergePartRowViewModel row, string name, Measure own)
    {
        var currency = own.IsMoney ? CurrencyOf(name) : null;
        row.AttachUnit(own, UnitPicker.OfMeasure(own, Units(), currency), RowUnit(name, own, currency));
    }

    /// <summary>«Было»: единица строки – единица названия, иначе текущая единица её формата (у денег – валюты названия).</summary>
    private MeasureUnit? RowUnit(string name, Measure own, string? currency)
    {
        IReadOnlyDictionary<string, int> nameUnits;
        try
        {
            nameUnits = _repo.GetNameUnits();
        }
        catch
        {
            nameUnits = new Dictionary<string, int>();
        }

        return UnitPicker.Preferred(Units(), nameUnits.TryGetValue(name.Trim(), out var id) ? id : null, own, currency);
    }
}
