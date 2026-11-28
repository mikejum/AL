using System.Globalization;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «РАЗРЕЗАТЬ»/«РАЗДЕЛИТЬ» В НОВОМ ИНТЕРФЕЙСЕ ВЕЛИЧИН (решения пользователя, 05.10.2026; по образцу «Собрать»):
/// • «Было» – вместо полей измерителей «Число» (величина собственного измерителя исходного) и «Ед.» – список единиц его
///   формата (у денег – валюты названия), выбор пересчитывает «Число»;
/// • «Станет» – у каждой части «Число» и «Единица измерения» (SplitPartRowViewModel.AttachUnit): единицы тех форматов,
///   которыми часть может быть (штучный исходный и «Разделить» – штуки; весовой, объёмный… – его измеритель и штуки;
///   составной – штуки и масса, объём, длина, площадь; денежный – номинал). Прежние поля измерителей скрыты, проверки,
///   деление и запись – прежние;
/// • СОПУТСТВУЮЩИЕ величины частей скрыты и делятся ПРОПОРЦИОНАЛЬНО «ЧИСЛУ» части (решение пользователя): у штучного
///   исходного – масса, номинал, О/Д/П по количеству; у весового (объёмного…) – прочие сохраняющие по определяющему
///   измерителю, штучным частям – ноль. «Разделить» так делил и прежде (RecomputeMassSumByCount).
/// </summary>
public sealed partial class SplitOperationViewModel
{
    private bool? _unitInput;

    /// <summary>Режим «Число» + «Единица» – по общей галочке «Новый интерфейс» (тесты задают явно, до Load).</summary>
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

    /// <summary>Собственный измеритель исходного – по эталону названия («Фт»), иначе по числам.</summary>
    private Measure SourceOwn
        => Measures.ByCodeOrNull(SafeMeasureOfName()) ?? _source.Amounts.FirstNonZero() ?? Measures.Qty;

    private int? SafeMeasureOfName()
    {
        try
        {
            return _repo.MeasureOfObjectName(_source.Name);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Валюта исходного (у денежного – из допсправочника, иначе основная).</summary>
    private string SourceCurrency
    {
        get
        {
            try
            {
                return _repo.GetObjectCurrencies().TryGetValue(_source.Name.Trim(), out var c) && !string.IsNullOrWhiteSpace(c)
                    ? c.Trim()
                    : MainCurrency;
            }
            catch
            {
                return MainCurrency;
            }
        }
    }

    /// <summary>Единица исходного названия (если запомнена), иначе null.</summary>
    private int? SourceNameUnit()
    {
        try
        {
            return _repo.GetNameUnits().TryGetValue(_source.Name.Trim(), out var id) ? id : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>«Было»: «Число» и «Ед.» вместо полей измерителей.</summary>
    private void AddBeforeUnitFields()
    {
        var own = SourceOwn;
        var currency = own.IsMoney ? SourceCurrency : null;
        var choices = UnitPicker.OfMeasure(own, Units(), currency);
        var unit = UnitPicker.Preferred(Units(), SourceNameUnit(), own, currency);
        var value = _source.Amounts.Value(own);

        var number = new FieldEntry { Name = "Число", IsUnitNumber = true, IsReadOnly = true };
        void Show(MeasureUnit? u)
            => number.Value = value == 0m
                ? string.Empty
                : (u is null || u.Ratio == 1d ? value : value / (decimal)u.Ratio).ToString("0.##########", CultureInfo.CurrentCulture);
        Show(unit);

        var unitField = new FieldEntry
        {
            Name = "Ед.",
            IconKind = UnitPicker.Kind,
            UnitItems = choices,
            SelectedUnit = choices.FirstOrDefault(c => unit is not null && c.Unit?.Id == unit.Id) ?? choices.FirstOrDefault()
        };
        unitField.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.SelectedUnit))
            {
                Show(unitField.SelectedUnit?.Unit);
            }
        };

        BeforeFields.Add(number);
        BeforeFields.Add(unitField);
    }

    /// <summary>
    /// Форматы, которыми часть может быть: «Разделить» и штучный исходный – штуки; составной – штуки и сохраняющие; весовой
    /// (объёмный…) – его определяющий измеритель и штуки; денежный – номинал.
    /// </summary>
    private IReadOnlyList<Measure> PartMeasures()
    {
        if (_byCount || (HasQty && !AllowMassParts))
        {
            return new[] { Measures.Qty };
        }

        if (HasQty)
        {
            return new[] { Measures.Qty }.Concat(Measures.Conserved).ToList();
        }

        if (MainConserved is { } main)
        {
            return AllowPieceParts ? new[] { main, Measures.Qty } : new[] { main };
        }

        return new[] { Measures.Sum };
    }

    /// <summary>Часть «Станет» – на «Число» и «Единицу измерения»: формат по умолчанию – собственный исходного.</summary>
    private void AttachPartUnit(SplitPartRowViewModel row)
    {
        var measures = PartMeasures();
        var currency = measures.Any(m => m.IsMoney) ? SourceCurrency : null;
        var choices = measures.Count == 1
            ? UnitPicker.OfMeasure(measures[0], Units(), currency)
            : UnitPicker.Build(measures, Units(), MainCurrency);
        var own = measures.Contains(SourceOwn) ? SourceOwn : measures[0];
        var unit = UnitPicker.Preferred(Units(), SourceNameUnit(), own, currency);
        if (unit is null)
        {
            return; // единиц нет (таблица единиц не читается) – строка остаётся в прежнем виде
        }

        row.AttachUnit(choices, unit);
        row.FormatSwitched = OnPartFormatSwitched;
    }

    /// <summary>
    /// Часть переходит в другой формат: прежнее поле – ноль МИМО ПРОВЕРОК ПРАВКИ (у составного «Количество» правкой не
    /// обнулить, у весового доля ушла бы прочим частям), затем – сопутствующие и труд.
    /// </summary>
    private void OnPartFormatSwitched(SplitPartRowViewModel row, Measure old, Measure now)
    {
        _adjusting = true;
        try
        {
            SetVal(row, old, 0);
        }
        finally
        {
            _adjusting = false;
        }

        RecomputeConcomitant();
        RefreshPartWork();
    }

    /// <summary>
    /// СОПУТСТВУЮЩИЕ ВЕЛИЧИНЫ ЧАСТЕЙ – ПРОПОРЦИОНАЛЬНО «ЧИСЛУ» (решение пользователя, 05.10.2026). Только в новом интерфейсе:
    /// там они скрыты и задать их нельзя. «Разделить» делит их сам (RecomputeMassSumByCount).
    /// </summary>
    private void RecomputeConcomitant()
    {
        if (!UnitInput || _byCount || Parts.Count == 0)
        {
            return;
        }

        _adjusting = true;
        try
        {
            if (HasQty && !AllowMassParts)
            {
                // Штучный исходный: масса, номинал, О/Д/П – по количеству частей.
                var weights = Parts.Select(p => ParseNum(p.QtyField.Value)).ToArray();
                foreach (var m in Measures.All.Where(m => !m.IsPiece && Has(m) && !Indivisible(m)))
                {
                    Spread(Parts.ToList(), weights, m, Total(m));
                }
            }
            else if (!HasQty && MainConserved is { } main)
            {
                // Весовой (объёмный…): прочие сохраняющие – по определяющему измерителю весовых частей; их доля – доля
                // весовых частей в определяющем (штучные части забрали своё и прочего не несут).
                var weightParts = Parts.Where(p => !IsPiecePart(p)).ToList();
                var weights = weightParts.Select(p => ParseNum(p.FieldOf(main).Value)).ToArray();
                var share = Total(main) > 0 ? Math.Min(1d, weights.Sum() / Total(main)) : 0d;
                foreach (var m in Measures.Conserved.Where(m => m != main && Has(m) && !Indivisible(m)))
                {
                    foreach (var p in Parts.Where(IsPiecePart))
                    {
                        SetVal(p, m, 0);
                    }

                    Spread(weightParts, weights, m, Math.Abs(share - 1d) < 1e-12 ? Total(m) : Total(m) * share);
                }
            }
        }
        finally
        {
            _adjusting = false;
        }
    }

    /// <summary>Разложить величину по весам с точностью измерителя; последней – остаток (доли сходятся в целое).</summary>
    private void Spread(List<SplitPartRowViewModel> list, double[] weights, Measure m, double total)
    {
        if (list.Count == 0)
        {
            return;
        }

        var sum = weights.Sum();
        double used = 0;
        for (var i = 0; i < list.Count; i++)
        {
            double v;
            if (i == list.Count - 1)
            {
                v = total - used;
            }
            else
            {
                v = sum > 0
                    ? Math.Round(total * weights[i] / sum, m.Decimals, MidpointRounding.AwayFromZero)
                    : Math.Round(total / list.Count, m.Decimals, MidpointRounding.AwayFromZero);
                used += v;
            }

            SetVal(list[i], m, Math.Max(0d, v));
        }
    }
}
