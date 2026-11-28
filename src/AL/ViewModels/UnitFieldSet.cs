using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using AL.Data;

namespace AL.ViewModels;

/// <summary>
/// ЗАПИСЬ ПОЛЕЙ В НОВОМ ИНТЕРФЕЙСЕ ВЕЛИЧИН (решение пользователя, 05.10.2026; образец – «Добавить») – для окон, где объект
/// описывается списком полей («Поле/Значение», таблица FieldTable): ручное выбытие, ввод по названиям, «Актуализировать».
/// Данные окна не меняются: поля измерителей остаются в его списке, по ним идут проверки и запись. Показывается другой
/// список (<see cref="Display"/>) – тот же, но вместо полей измерителей «Число» и «Единица измерения» (формат / единица).
/// «Число» × соотношение уходит в поле измерителя выбранной единицы; единица другого формата – прежнее поле пустеет,
/// число уходит в новое. Формат, чьё поле окно заперло (известное название), притушен; запертым оказался выбранный –
/// выбор переходит на текущую единицу открытого формата.
/// </summary>
public sealed class UnitFieldSet
{
    private readonly IList<FieldEntry> _data;
    private readonly Func<string?> _name;
    private readonly List<Measure> _measures;
    private decimal _ratio = 1m;
    private bool _sync;

    public FieldEntry Number { get; }

    public FieldEntry Unit { get; }

    /// <summary>Показываемый список: поля окна, поля измерителей заменены «Числом» и «Единицей измерения».</summary>
    public ObservableCollection<FieldEntry> Display { get; } = new();

    /// <param name="data">Поля записи окна (с полями измерителей).</param>
    /// <param name="name">Название записи – для единицы названия и валюты.</param>
    /// <param name="withNew">Пункт «???» первым (окна со связью «Фт» ↔ единица, FormatUnitLink; 06.10.2026).</param>
    public UnitFieldSet(IList<FieldEntry> data, Func<string?> name, bool withNew = false)
    {
        _data = data;
        _name = name;
        _withNew = withNew;
        _measures = Measures.All.Where(m => FieldOf(m) is not null).ToList();
        var main = (AL.Services.UserSettings.Current.MainCurrency ?? string.Empty).Trim();

        Number = new FieldEntry { Name = "Число", IsUnitNumber = true, IsNumeric = true };
        foreach (var m in _measures)
        {
            FieldFocus.Alias(FieldOf(m)!, Number); // ошибка в скрытом поле – курсор в «Число»
        }

        Unit = new FieldEntry
        {
            Name = "Единица измерения",
            IconKind = UnitPicker.Kind,
            RebuildUnitItems = RebuildItems,
            UnitItems = UnitPicker.Build(_measures, UnitShow.Units, main, withNew)
        };

        var start = _measures.FirstOrDefault(m => !string.IsNullOrWhiteSpace(FieldOf(m)!.Value))
                    ?? _measures.FirstOrDefault(m => !FieldOf(m)!.IsReadOnly)
                    ?? _measures.FirstOrDefault();
        if (start is not null)
        {
            Select(start);
        }

        ShowNumber();
        Refresh();

        foreach (var m in _measures)
        {
            var measure = m;
            FieldOf(m)!.PropertyChanged += (_, e) =>
            {
                switch (e.PropertyName)
                {
                    case nameof(FieldEntry.Value) when !_sync && measure == Selected:
                        ShowNumber();
                        break;
                    case nameof(FieldEntry.IsReadOnly):
                        Refresh();
                        break;
                    case nameof(FieldEntry.Invalid):
                        Number.Invalid = _measures.Any(x => FieldOf(x)!.Invalid);
                        break;
                }
            };
        }

        Number.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.Value) && !_sync && Selected is { } m)
            {
                _sync = true;
                FieldOf(m)!.Value = ToBase(Number.Value);
                _sync = false;
            }
        };

        Unit.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(FieldEntry.SelectedUnit) || Unit.SelectedUnit?.Unit is not { } chosen)
            {
                return;
            }

            _ratio = (decimal)chosen.Ratio;
            if (_current is { } old && old != chosen.Measure && !_sync)
            {
                // Другой формат: прежнее поле пустеет (у объекта одно числовое поле), набранное – в новое.
                var text = Number.Value;
                _sync = true;
                FieldOf(old)!.Value = string.Empty;
                FieldOf(chosen.Measure)!.Value = ToBase(text);
                _sync = false;
            }

            _current = chosen.Measure;
            ShowNumber();
            Refresh();
        };

        Rebuild();
        if (data is INotifyCollectionChanged live)
        {
            live.CollectionChanged += (_, _) => Rebuild();
        }
    }

    /// <summary>
    /// Измеритель выбранной единицы – в его поле лежит число. Выбрано «???» – прежний: число остаётся, где было, пока
    /// единицу не выберут (06.10.2026).
    /// </summary>
    public Measure? Selected => _current;

    private Measure? _current;
    private readonly bool _withNew;

    /// <summary>Пункты заново (после окна «Единицы измерения» – новая единица или валюта), доступность – по запиранию.</summary>
    public IReadOnlyList<UnitChoice> RebuildItems()
    {
        var main = (AL.Services.UserSettings.Current.MainCurrency ?? string.Empty).Trim();
        var items = UnitPicker.Build(_measures, UnitShow.Units, main, _withNew);
        Unit.UnitItems = items;
        Refresh();
        return items;
    }

    private FieldEntry? FieldOf(Measure m)
        => _data.FirstOrDefault(f => string.Equals(f.Name, m.Field, StringComparison.OrdinalIgnoreCase));

    private string Currency => UnitShow.CurrencyOf(_name());

    /// <summary>Выбрать единицу формата m: единица названия, иначе текущая.</summary>
    private void Select(Measure m)
    {
        var unit = UnitPicker.Preferred(UnitShow.Units, UnitShow.NameUnitOf(_name()), m, m.IsMoney ? Currency : null);
        var item = Unit.UnitItems!.FirstOrDefault(c => unit is not null && c.Unit?.Id == unit.Id)
                   ?? Unit.UnitItems!.FirstOrDefault(c => c.Unit is not null && c.Measure == m);
        _current = m;
        _sync = true;
        Unit.SelectedUnit = item;
        _sync = false;
        _ratio = (decimal)(item?.Unit?.Ratio ?? 1d);
    }

    /// <summary>
    /// Доступность форматов – по запиранию полей окна; выбранный заперт, а открыт другой – выбор переходит туда (окно
    /// заперло формат по названию). «Число» правится, пока открыто поле выбранного формата.
    /// </summary>
    private void Refresh()
    {
        if (Unit.UnitItems is not { } items)
        {
            return;
        }

        foreach (var i in items.Where(i => !i.IsHeader && !i.IsSeparator && !i.IsNewUnit))
        {
            i.IsAvailable = FieldOf(i.Measure) is { IsReadOnly: false } || i.Measure == Selected;
        }

        foreach (var h in items.Where(i => i.IsHeader && !i.IsSeparator))
        {
            h.IsAvailable = items.Any(i => !i.IsHeader && !i.IsSeparator && i.IsAvailable && i.Measure == h.Measure);
        }

        if (Selected is { } s && FieldOf(s) is { IsReadOnly: true }
            && _measures.FirstOrDefault(m => FieldOf(m) is { IsReadOnly: false }) is { } open)
        {
            Select(open);
            ShowNumber();
            Refresh();
            return;
        }

        Number.IsReadOnly = Selected is not { } sel || FieldOf(sel) is not { IsReadOnly: false };
    }

    private void ShowNumber()
    {
        _sync = true;
        Number.Value = Selected is { } m ? FromBase(FieldOf(m)!.Value) : string.Empty;
        _sync = false;
    }

    /// <summary>Показываемый список – поля окна, поля измерителей заменены «Числом» и «Единицей измерения».</summary>
    private void Rebuild()
    {
        var measureFields = _measures.Select(FieldOf).OfType<FieldEntry>().ToHashSet();
        Display.Clear();
        var placed = false;
        foreach (var f in _data)
        {
            if (measureFields.Contains(f))
            {
                if (!placed)
                {
                    Display.Add(Number);
                    Display.Add(Unit);
                    placed = true;
                }

                continue;
            }

            Display.Add(f);
        }
    }

    private string FromBase(string? text)
        => TryParse(text, out var v)
            ? v == 0m ? string.Empty : (_ratio == 1m ? v : v / _ratio).ToString("0.##########", CultureInfo.CurrentCulture)
            : text ?? string.Empty;

    private string ToBase(string? text)
        => TryParse(text, out var v)
            ? (_ratio == 1m ? v : v * _ratio).ToString("0.##########", CultureInfo.CurrentCulture)
            : text ?? string.Empty;

    private static bool TryParse(string? text, out decimal value)
    {
        value = 0m;
        var t = (text ?? string.Empty).Trim().Replace(" ", string.Empty).Replace(" ", string.Empty);
        return t.Length > 0
               && decimal.TryParse(t.Replace('.', ','), NumberStyles.Number, CultureInfo.GetCultureInfo("ru-RU"), out value);
    }
}
