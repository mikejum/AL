using System.Globalization;
using AL.Data;

namespace AL.ViewModels;

/// <summary>
/// ЧАСТЬ «СТАНЕТ» В НОВОМ ИНТЕРФЕЙСЕ ВЕЛИЧИН (решение пользователя, 05.10.2026; по образцу «Собрать»): «Число» и «Единица
/// измерения» вместо полей измерителей. «Число» – посредник поля измерителя выбранной единицы (× соотношение): правка уходит
/// в поле, и дальше работают прежние проверки, деление и откат; изменения поля (пересчёт, откат) возвращаются в «Число».
/// Единица другого формата переводит часть в этот формат: прежнее поле обнуляется, набранное «Число» уходит в новое.
/// Сопутствующие величины скрыты – их делит окно (SplitOperationViewModel.RecomputeConcomitant). Прежний код строки не
/// меняется – окна, не перешедшие на новый интерфейс, этого не вызывают.
/// </summary>
public sealed partial class SplitPartRowViewModel : IUnitRow
{
    public bool HasUnit => UnitNumberField is not null;

    /// <summary>По умолчанию (окна, подключающие строки через ShownMeasures): собственный измеритель, единицы его формата.</summary>
    public bool AttachDefaultUnit() => AttachUnits(new[] { ObjectMeasure }, "Ед.");

    /// <summary>
    /// Перевести строку на «Число» и «Единицу измерения» с выбором среди форматов measures (окна, где часть может сменить
    /// формат, – «Изменить», «Расплавить»…): один формат – плоский список, несколько – формат / единица. Выбрана единица
    /// собственного измерителя строки (названия, иначе текущая). Единицы форматов, чьи поля заперты, притушены и следуют
    /// за запиранием (окно запирает измерители по своим правилам). false – единиц нет.
    /// </summary>
    /// <param name="withNew">Пункт «???» первым (окна со связью «Фт» ↔ единица, FormatUnitLink; 06.10.2026).</param>
    public bool AttachUnits(IReadOnlyList<Measure> measures, string label = "Единица измерения", bool withNew = false)
    {
        _unitMeasures = measures;
        _unitCurrency = null;
        _unitWithNew = withNew;
        var own = measures.Contains(ObjectMeasure) ? ObjectMeasure : measures[0];
        var currency = measures.Any(m => m.IsMoney) ? UnitShow.CurrencyOf(Name) : null;
        var choices = BuildUnitChoices();
        if (UnitPicker.Preferred(UnitShow.Units, UnitShow.NameUnitOf(Name), own, currency) is not { } unit || choices.Count == 0)
        {
            return false;
        }

        AttachUnitCore(choices, unit, label);
        if (measures.Count > 1 || withNew)
        {
            RefreshUnitAvailability();
            foreach (var m in measures)
            {
                Fld(m).PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(FieldEntry.IsReadOnly))
                    {
                        RefreshUnitAvailability();
                    }
                };
            }
        }

        return true;
    }

    private IReadOnlyList<Measure> _unitMeasures = Array.Empty<Measure>();
    private bool _unitWithNew;
    private string? _unitCurrency;

    /// <summary>Пункты списка единиц строки: один формат – плоский список, несколько – формат / единица (и «???», если просили).</summary>
    private IReadOnlyList<UnitChoice> BuildUnitChoices()
    {
        var currency = _unitMeasures.Any(m => m.IsMoney) ? (_unitCurrency ?? UnitShow.CurrencyOf(Name)) : null;
        var main = (AL.Services.UserSettings.Current.MainCurrency ?? string.Empty).Trim();
        return _unitMeasures.Count == 1 && !_unitWithNew
            ? UnitPicker.OfMeasure(_unitMeasures[0], UnitShow.Units, currency)
            : UnitPicker.Build(_unitMeasures, UnitShow.Units, main, _unitWithNew);
    }

    /// <summary>Пункты заново (после окна «Единицы измерения» – новая единица или валюта), доступность – по запиранию.</summary>
    public IReadOnlyList<UnitChoice> RebuildUnitChoices()
    {
        var items = BuildUnitChoices();
        if (UnitField is { } field)
        {
            field.UnitItems = items;
            RefreshUnitAvailability();
        }

        return items;
    }

    /// <summary>Доступность пунктов: формат с запертым полем недоступен (кроме выбранного); заголовок – если есть доступная единица.</summary>
    private void RefreshUnitAvailability()
    {
        if (UnitField?.UnitItems is not { } items)
        {
            return;
        }

        foreach (var i in items.Where(i => !i.IsHeader && !i.IsSeparator && !i.IsNewUnit))
        {
            i.IsAvailable = !Fld(i.Measure).IsReadOnly || i.Measure == UnitMeasure;
        }

        foreach (var h in items.Where(i => i.IsHeader && !i.IsSeparator))
        {
            h.IsAvailable = items.Any(i => !i.IsHeader && !i.IsSeparator && i.IsAvailable && i.Measure == h.Measure);
        }
    }

    private decimal _unitRatio = 1m;
    private bool _unitSync;

    /// <summary>Поле «Число» (null – строка в прежнем интерфейсе).</summary>
    public FieldEntry? UnitNumberField { get; private set; }

    /// <summary>Поле «Единица измерения» – список единиц форматов, которыми часть может быть.</summary>
    public FieldEntry? UnitField { get; private set; }

    /// <summary>Измеритель выбранной единицы – его поле правит «Число» (null – прежний интерфейс).</summary>
    public Measure? UnitMeasure { get; private set; }

    /// <summary>Перевести строку на «Число» + «Единица измерения»: choices – пункты списка, unit – выбранная единица, label – имя поля (выбор формата – «Единица измерения», показ – «Ед.»).</summary>
    public void AttachUnit(IReadOnlyList<UnitChoice> choices, MeasureUnit unit, string label = "Единица измерения")
    {
        // Прямое подключение (разделение) тоже должно сохранять область выбора для справочника.
        _unitMeasures = choices.Where(c => !c.IsSeparator && !c.IsNewUnit).Select(c => c.Measure).Distinct().ToArray();
        _unitWithNew = choices.Any(c => c.IsNewUnit);
        _unitCurrency = unit.Measure.IsMoney ? unit.Currency : null;
        AttachUnitCore(choices, unit, label);
    }

    private void AttachUnitCore(IReadOnlyList<UnitChoice> choices, MeasureUnit unit, string label)
    {
        UnitMeasure = unit.Measure;
        _unitRatio = (decimal)unit.Ratio;

        // Запирание – С САМОГО НАЧАЛА как у поля выбранного измерителя (ошибка пользователя, 09.10.2026: в «Разобрать» масса
        // части правилась, хотя её поле заперто, а после смены единицы «Число» запиралось – запирание доходило лишь при смене).
        var number = new FieldEntry
        {
            Name = "Число", IsUnitNumber = true, IsNumeric = true, Highlight = true,
            IsReadOnly = Fld(unit.Measure).IsReadOnly, LockTip = Fld(unit.Measure).LockTip
        };
        foreach (var m in Measures.All)
        {
            FieldFocus.Alias(Fld(m), number); // ошибка в скрытом поле – курсор в «Число»
        }

        UnitNumberField = number;
        SyncNumber();

        foreach (var m in Measures.All)
        {
            var measure = m;
            Fld(measure).PropertyChanged += (_, e) =>
            {
                switch (e.PropertyName)
                {
                    case nameof(FieldEntry.Value) when !_unitSync && measure == UnitMeasure:
                        SyncNumber();
                        break;
                    case nameof(FieldEntry.IsReadOnly) when measure == UnitMeasure:
                        number.IsReadOnly = Fld(measure).IsReadOnly;
                        break;
                    case nameof(FieldEntry.Invalid):
                        // Ошибка в любом скрытом поле – курсор на «Число» (другого числа у части не видно).
                        number.Invalid = Measures.All.Any(x => Fld(x).Invalid);
                        break;
                }
            };
        }

        number.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.Value) && !_unitSync && UnitMeasure is { } m)
            {
                _unitSync = true;
                Fld(m).Value = ToBase(number.Value);
                _unitSync = false;
                // Поле могло откатить правку (и не сообщить «Числу», пока шла правка) – показываем то, что в нём.
                SyncNumber();
            }
        };

        var unitField = new FieldEntry
        {
            Name = label,
            IconKind = UnitPicker.Kind,
            RebuildUnitItems = RebuildUnitChoices,
            UnitItems = choices,
            SelectedUnit = choices.FirstOrDefault(c => c.Unit?.Id == unit.Id)
        };
        UnitField = unitField;
        unitField.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.SelectedUnit) && unitField.SelectedUnit?.Unit is { } chosen)
            {
                OnUnitChosen(chosen);
            }
        };

        // Форма: вместо полей измерителей – «Число» и «Единица измерения» на их месте.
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
    }

    /// <summary>
    /// Выбрана единица. Того же формата – меняется только запись «Числа». Другого – часть переходит в этот формат: прежнее
    /// поле обнуляется (его доля уходит по правилам окна), набранное «Число» – в поле нового измерителя.
    /// </summary>
    private void OnUnitChosen(MeasureUnit chosen)
    {
        var old = UnitMeasure;
        var text = UnitNumberField!.Value;
        UnitMeasure = chosen.Measure;
        _unitRatio = (decimal)chosen.Ratio;
        UnitNumberField.IsReadOnly = Fld(chosen.Measure).IsReadOnly;
        if (old is null || old == chosen.Measure)
        {
            SyncNumber();
            return;
        }

        // Обнуляет прежнее поле окно – мимо проверок правки (у составного «Количество» правкой не обнулить).
        // Окно без своего правила – прежнее поле просто пустеет (одно числовое поле у объекта).
        if (FormatSwitched is { } switched)
        {
            switched(this, old, chosen.Measure);
        }
        else
        {
            Fld(old).Value = string.Empty;
        }

        if (!string.IsNullOrWhiteSpace(text))
        {
            _unitSync = true;
            Fld(chosen.Measure).Value = ToBase(text);
            _unitSync = false;
        }

        SyncNumber();
        RefreshUnitAvailability();
    }

    /// <summary>Часть переходит в другой формат (прежний измеритель, новый): окно обнуляет прежнее поле.</summary>
    public System.Action<SplitPartRowViewModel, Measure, Measure>? FormatSwitched { get; set; }

    /// <summary>«Число» – величина поля выбранного измерителя в выбранной единице (ноль – пусто).</summary>
    private void SyncNumber()
    {
        if (UnitNumberField is null || UnitMeasure is null)
        {
            return;
        }

        _unitSync = true;
        UnitNumberField.Value = Shown(Fld(UnitMeasure).Value);
        _unitSync = false;
    }

    /// <summary>Величина в основной единице → в единице строки (ноль – пусто; не число – как есть: его покажет проверка).</summary>
    private string Shown(string? baseText)
        => TryParseUnit(baseText, out var v)
            ? v == 0m ? string.Empty : (_unitRatio == 1m ? v : v / _unitRatio).ToString("0.##########", CultureInfo.CurrentCulture)
            : baseText ?? string.Empty;

    /// <summary>Набранное в единице строки → в основную единицу (пусто – ноль; не число – как есть).</summary>
    private string ToBase(string? text)
        => string.IsNullOrWhiteSpace(text)
            ? "0"
            : TryParseUnit(text, out var v)
                ? (_unitRatio == 1m ? v : v * _unitRatio).ToString("0.##########", CultureInfo.CurrentCulture)
                : text;

    private static bool TryParseUnit(string? text, out decimal value)
    {
        value = 0m;
        var t = (text ?? string.Empty).Trim().Replace(" ", string.Empty).Replace(" ", string.Empty);
        return t.Length > 0
               && decimal.TryParse(t.Replace('.', ','), NumberStyles.Number, CultureInfo.GetCultureInfo("ru-RU"), out value);
    }
}
