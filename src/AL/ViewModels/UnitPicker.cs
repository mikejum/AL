using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using AL.Data;

namespace AL.ViewModels;

/// <summary>
/// ПУНКТ СПИСКА «ЕДИНИЦА ИЗМЕРЕНИЯ» (решение пользователя, 05.10.2026): список иерархический – формат, у номинала
/// ещё валюта, затем единицы. Заголовки (формат, валюта) не выбираются; недоступные пункты притушены.
/// </summary>
public sealed class UnitChoice : INotifyPropertyChanged
{
    private bool _isAvailable = true;
    private bool _isAllowedByFormat = true;

    public UnitChoice(int level, string text, Measure measure, string currency, MeasureUnit? unit, string path)
    {
        Level = level;
        Text = text;
        Measure = measure;
        Currency = currency;
        Unit = unit;
        Path = path;
    }

    /// <summary>Уровень вложенности: 0 – формат, 1 – валюта либо единица, 2 – единица валюты.</summary>
    public int Level { get; }

    /// <summary>Подпись пункта в раскрытом списке.</summary>
    public string Text { get; }

    /// <summary>Подпись выбранного пункта: «Масса / тонна», «Номинал / рубли / копейки».</summary>
    public string Path { get; }

    public Measure Measure { get; }

    /// <summary>Валюта (у номинала), иначе пусто.</summary>
    public string Currency { get; }

    /// <summary>Единица (null – заголовок формата или валюты).</summary>
    public MeasureUnit? Unit { get; }

    /// <summary>Пункт «???» – новая единица: выбран при записи – открывается окно «Единицы измерения» (05.10.2026).</summary>
    public bool IsNewUnit { get; init; }

    /// <summary>Разделитель между форматами (решение пользователя, 05.10.2026): линия, не выбирается.</summary>
    public bool IsSeparator { get; init; }

    public bool IsHeader => Unit is null && !IsNewUnit;

    /// <summary>Доступен ли пункт (у известного названия – только его формат, у денежного – его валюта).</summary>
    public bool IsAvailable
    {
        get => _isAvailable && _isAllowedByFormat;
        set
        {
            if (_isAvailable == value) return;
            _isAvailable = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsSelectable));
        }
    }

    // Ограничение выбранного формата сохраняется при пересчёте обычной доступности
    // единиц окном операции (например, при вводе числа или смене названия).
    internal bool IsAllowedByFormat
    {
        set
        {
            if (_isAllowedByFormat == value) return;
            _isAllowedByFormat = value;
            OnPropertyChanged(nameof(IsAvailable));
            OnPropertyChanged(nameof(IsSelectable));
        }
    }

    /// <summary>Можно ли выбрать: единица и доступна.</summary>
    public bool IsSelectable => !IsSeparator && (IsNewUnit || (!IsHeader && IsAvailable));

    public override string ToString() => Path;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>Построение списка единиц и правила доступности.</summary>
public static class UnitPicker
{
    /// <summary>Вид поля «Единица измерения» (IconKind): шаблон «FormIcon_UnitPicker», правится списком в ячейке.</summary>
    public const string Kind = "UnitPicker";

    /// <summary>Подпись пункта «новая единица».</summary>
    public const string NewUnitText = "???";

    /// <summary>Подписи – строчными (решение пользователя: валюты с заглавной смотрятся некрасиво).</summary>
    private static string Low(string s) => s.ToLower(CultureInfo.CurrentCulture);

    /// <summary>
    /// Пункты списка: показанные форматы по порядку перечня измерителей, у номинала – валюты (основная первой),
    /// под ними – единицы (основная первой, далее по убыванию соотношения).
    /// </summary>
    public static IReadOnlyList<UnitChoice> Build(IEnumerable<Measure> shown, IReadOnlyList<MeasureUnit> units, string mainCurrency,
        bool withNew = false)
    {
        var list = new List<UnitChoice>();

        // «???» – первым (решение пользователя, 05.10.2026): выбрать его и нажать «Добавить» – окно «Единицы измерения».
        if (withNew)
        {
            list.Add(new UnitChoice(0, NewUnitText, Measures.Qty, string.Empty, null, NewUnitText) { IsNewUnit = true });
        }

        foreach (var m in shown)
        {
            var format = AL.Services.Lang.T(m.Field);
            if (list.Count > 0)
            {
                list.Add(new UnitChoice(0, string.Empty, m, string.Empty, null, string.Empty) { IsSeparator = true });
            }

            list.Add(new UnitChoice(0, format, m, string.Empty, null, format));
            if (m.IsMoney)
            {
                var currencies = units.Where(u => u.Measure == m && u.Currency.Length > 0)
                    .Select(u => u.Currency).Distinct(StringComparer.CurrentCultureIgnoreCase)
                    .OrderBy(c => string.Equals(c, mainCurrency, StringComparison.CurrentCultureIgnoreCase) ? 0 : 1)
                    .ThenBy(c => c, StringComparer.CurrentCultureIgnoreCase);
                foreach (var c in currencies)
                {
                    list.Add(new UnitChoice(1, Low(c), m, c, null, $"{format} / {Low(c)}"));
                    foreach (var u in Ordered(units.Where(u => u.Measure == m && Same(u.Currency, c))))
                    {
                        list.Add(new UnitChoice(2, Low(u.Name), m, c, u, $"{format} / {Low(c)} / {Low(u.Name)}"));
                    }
                }
            }
            else
            {
                foreach (var u in Ordered(units.Where(u => u.Measure == m)))
                {
                    list.Add(new UnitChoice(1, Low(u.Name), m, string.Empty, u, $"{format} / {Low(u.Name)}"));
                }
            }
        }

        return list;
    }

    /// <summary>
    /// Доступность: own – формат известного названия (null – любой), currency – валюта названия (null – любая).
    /// Заголовок доступен, если доступна хоть одна его единица.
    /// </summary>
    public static void Restrict(IReadOnlyList<UnitChoice> items, Measure? own, string? currency)
    {
        foreach (var i in items.Where(i => !i.IsHeader && !i.IsNewUnit))
        {
            i.IsAvailable = (own is null || i.Measure == own)
                            && (!i.Measure.IsMoney || currency is null || Same(i.Currency, currency));
        }

        foreach (var h in items.Where(i => i.IsHeader))
        {
            h.IsAvailable = items.Any(i => !i.IsHeader && !i.IsNewUnit && i.IsAvailable && i.Measure == h.Measure
                                           && (h.Level == 0 || Same(i.Currency, h.Currency)));
        }
    }

    /// <summary>
    /// Пункт по умолчанию среди доступных: ОСНОВНАЯ единица (формат – own либо первый доступный; валюта – currency
    /// либо основная).
    /// </summary>
    public static UnitChoice? Default(IReadOnlyList<UnitChoice> items, Measure? own, string? currency, string mainCurrency)
    {
        var selectable = items.Where(i => i.IsSelectable && !i.IsNewUnit).ToList();
        var measure = own ?? selectable.FirstOrDefault()?.Measure;
        var pool = selectable.Where(i => i.Measure == measure).ToList();
        if (measure is { IsMoney: true })
        {
            var cur = currency ?? mainCurrency;
            var inCurrency = pool.Where(i => Same(i.Currency, cur)).ToList();
            if (inCurrency.Count > 0)
            {
                pool = inCurrency;
            }
        }

        return pool.FirstOrDefault(i => i.Unit!.IsBase) ?? pool.FirstOrDefault();
    }

    /// <summary>
    /// Плоский список единиц ОДНОГО формата (у номинала – одной валюты): «Ед.» строки «Было» – формат строки известен,
    /// заголовки не нужны, в поле – только название единицы (решение пользователя, 05.10.2026).
    /// </summary>
    public static IReadOnlyList<UnitChoice> OfMeasure(Measure m, IReadOnlyList<MeasureUnit> units, string? currency)
        => Ordered(units.Where(u => u.Measure == m && (!m.IsMoney || Same(u.Currency, currency))))
            .Select(u => new UnitChoice(0, Low(u.Name), m, u.Currency, u, Low(u.Name)))
            .ToList();

    /// <summary>
    /// Единица показа величины названия: единица названия (если она того же формата и валюты), иначе основная единица
    /// формата (решение пользователя, 05.10.2026; общее окнам действий).
    /// </summary>
    public static MeasureUnit? Preferred(IReadOnlyList<MeasureUnit> units, int? nameUnitId, Measure m, string? currency)
    {
        var pool = units.Where(u => u.Measure == m && (!m.IsMoney || Same(u.Currency, currency))).ToList();
        return (nameUnitId is { } id ? pool.FirstOrDefault(u => u.Id == id) : null)
               ?? pool.FirstOrDefault(u => u.IsBase);
    }

    private static IEnumerable<MeasureUnit> Ordered(IEnumerable<MeasureUnit> units)
        => units.OrderByDescending(u => u.IsBase).ThenByDescending(u => u.Ratio);

    private static bool Same(string? a, string? b)
        => string.Equals((a ?? string.Empty).Trim(), (b ?? string.Empty).Trim(), StringComparison.CurrentCultureIgnoreCase);
}
