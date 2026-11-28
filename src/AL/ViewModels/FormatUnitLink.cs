using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «ФТ» ↔ «ЕДИНИЦА ИЗМЕРЕНИЯ» – ОБЩИЙ МЕХАНИЗМ ОКОН ДЕЙСТВИЙ (решения пользователя, 06.10.2026): в «Станет» нового названия
/// формат и единица связаны в обе стороны. Выбрали единицу – «Фт» встаёт по её формату; выбрали «Фт» – встаёт единица этого
/// формата (единица названия, иначе текущая); «Фт» «не известен» ↔ «???». Без выбора и при новом названии – «???» (так
/// выходит само: «Фт» нового названия «не известен»). Записать с «???» нельзя: открывается окно «Единицы измерения»
/// (<see cref="ResolveNewUnit"/>), выбранное встаёт в запись, запись не делается – пользователь видит итог.
/// Запертый «Фт» (известное название) единицей не меняется: список и так ограничен его форматом.
/// Окна, где измеритель итога задают исходные объекты («Собрать», «Расплавить/Смешать», части «Разрезать/Разделить»), его
/// не подключают (решение пользователя, 06.10.2026).
/// </summary>
public sealed class FormatUnitLink
{
    private readonly ObjectTraitFields _traits;
    private readonly FieldEntry _unit;
    private readonly Func<string?> _name;
    private readonly Func<IReadOnlyList<UnitChoice>> _rebuild;
    private bool _sync;

    private FormatUnitLink(ObjectTraitFields traits, FieldEntry unit, Func<string?> name, Func<IReadOnlyList<UnitChoice>> rebuild)
    {
        _traits = traits;
        _unit = unit;
        _name = name;
        _rebuild = rebuild;

        unit.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.SelectedUnit))
            {
                _warned = false;
                OnUnitChosen();
            }
            else if (e.PropertyName == nameof(FieldEntry.UnitItems))
            {
                ApplyFormatAvailability();
            }
        };
        traits.FormatChanged += OnFormatChanged;
        OnFormatChanged(); // сразу: «Фт» не известен – «???», известен – его единица
    }

    /// <summary>
    /// Связать «Фт» набора свойств с полем «Единица измерения». name – название записи (единица названия, валюта);
    /// rebuild – пункты списка заново (после окна «Единицы измерения» могли появиться единица и валюта), с «???» первым.
    /// null – связывать нечего (нет свойств или списка).
    /// </summary>
    public static FormatUnitLink? Attach(ObjectTraitFields? traits, FieldEntry? unit, Func<string?> name,
        Func<IReadOnlyList<UnitChoice>> rebuild)
        => traits is null || unit?.UnitItems is null ? null : new FormatUnitLink(traits, unit, name, rebuild);

    /// <summary>Выбрано «???» – записывать нельзя, пока не выбрана единица.</summary>
    public bool NeedsUnit => _unit.SelectedUnit is { IsNewUnit: true };

    /// <summary>О «???» уже напомнили обводкой – следующая попытка открывает окно единиц.</summary>
    private bool _warned;

    private static string MainCurrency => (UserSettings.Current.MainCurrency ?? string.Empty).Trim();

    /// <summary>Единица → «Фт» (только открытый: у известного названия формат заперт эталоном).</summary>
    private void OnUnitChosen()
    {
        if (_sync || _traits.Format.IsReadOnly || _unit.SelectedUnit is not { } choice)
        {
            return;
        }

        var current = _traits.Values.Format;
        int code;
        if (choice.IsNewUnit)
        {
            code = ObjectTraits.Unknown;
        }
        else if (choice.Unit is null)
        {
            return;
        }
        else
        {
            // Единицы количества – и у абстрактного: выбранный абстрактный формат штуками не сбивается.
            code = choice.Measure == Measures.Qty && current == ObjectTraits.AbstractFormat
                ? ObjectTraits.AbstractFormat
                : choice.Measure.Format;
        }

        if (code == current || _traits.Format.TraitChoices?.Any(c => c.Value == code) == false)
        {
            return;
        }

        _sync = true;
        try
        {
            _traits.Format.IconValue = code;
        }
        finally
        {
            _sync = false;
        }
    }

    /// <summary>«Фт» → единица: «не известен» – «???», иначе единица формата (название, иначе текущая).</summary>
    private void OnFormatChanged()
    {
        ApplyFormatAvailability();
        if (_sync || _unit.UnitItems is not { } items)
        {
            return;
        }

        var format = _traits.Values.Format;
        UnitChoice? pick;
        if (format == ObjectTraits.Unknown)
        {
            pick = items.FirstOrDefault(i => i.IsNewUnit);
        }
        else if (Measures.ByFormat(format) is { } measure)
        {
            if (_unit.SelectedUnit is { IsNewUnit: false, Unit: not null } now && now.Measure == measure)
            {
                return; // единица уже этого формата
            }

            var currency = measure.IsMoney ? _unit.UnitCurrency ?? UnitShow.CurrencyOf(_name()) : null;
            var preferred = UnitPicker.Preferred(UnitShow.Units, UnitShow.NameUnitOf(_name()), measure, currency);
            pick = items.FirstOrDefault(i => i.IsSelectable && preferred is not null && i.Unit?.Id == preferred.Id)
                   ?? UnitPicker.Default(items, measure, currency, MainCurrency);
        }
        else
        {
            return;
        }

        if (pick is null || ReferenceEquals(pick, _unit.SelectedUnit))
        {
            return;
        }

        _sync = true;
        try
        {
            _unit.SelectedUnit = pick;
        }
        finally
        {
            _sync = false;
        }
    }

    private void ApplyFormatAvailability()
    {
        if (_unit.UnitItems is not { } items) return;
        var abstractOnly = ObjectTraits.IsAbstract(_traits.Values.Format);
        foreach (var item in items)
        {
            item.IsAllowedByFormat = !abstractOnly || item.Measure == Measures.Qty;
        }
        foreach (var header in items.Where(i => i.IsHeader && !i.IsSeparator))
        {
            header.IsAvailable = items.Any(i => !i.IsHeader && !i.IsNewUnit && !i.IsSeparator
                && i.IsAvailable && i.Measure == header.Measure
                && (header.Level == 0 || string.Equals(i.Currency, header.Currency, StringComparison.OrdinalIgnoreCase)));
        }
    }

    /// <summary>
    /// ЗАПИСЬ С «???» (решение пользователя, 06.10.2026; как прежде в «Добавить»): окно «Единицы измерения» на формате из «Фт»;
    /// после него пункты перечитываются, выбранная единица встаёт в запись (и её «Фт»). true – единица так и не выбрана: запись не делается.
    /// </summary>
    public bool ResolveNewUnit(IReferenceRepository repo, IShellHost shell, IDialogService dialog)
    {
        if (!NeedsUnit)
        {
            return false;
        }

        // СПЕРВА – ЗЕЛЁНАЯ ОБВОДКА ВОКРУГ ЕДИНИЦЫ, ОКНО – ЛИШЬ СО ВТОРОЙ ПОПЫТКИ (решение пользователя, 27.10.2026): курсор на «???»,
        // поле мигает; запись не идёт. Нажали снова, не выбрав единицу, – окно «Единицы измерения».
        if (!_warned)
        {
            _warned = true;
            FieldFocus.RequestWithFlash(_unit, error: true);
            return true;
        }

        _warned = false;
        var measure = Measures.ByFormat(_traits.Values.Format);
        var panel = new AL.Views.MeasureUnitsPanel(repo, shell, dialog, pick: true, startMeasure: measure,
            startCurrency: _unit.UnitCurrency ?? (measure is { IsMoney: true } ? UnitShow.CurrencyOf(_name()) : null));
        shell.ShowModal(panel, blocksMenu: false);

        UnitShow.Refresh();
        var items = _rebuild();
        _unit.UnitItems = items;
        _unit.SelectedUnit = panel.Chosen is { } chosen
            ? items.FirstOrDefault(i => i.Unit?.Id == chosen.Id && i.IsSelectable) ?? items.FirstOrDefault(i => i.IsNewUnit)
            : items.FirstOrDefault(i => i.IsNewUnit);

        // ЕДИНИЦА ВЫБРАНА – ЗАПИСЬ ИДЁТ ДАЛЬШЕ (решение пользователя, 15.10.2026: возврат в окно – лишнее действие; затем, если нужно,
        // окно цены – и операция выполнена). Не выбрана («Назад») либо не подходит – остаёмся в окне.
        return _unit.SelectedUnit?.IsNewUnit != false;
    }
}
