using System.Globalization;

namespace AL.Data;

/// <summary>
/// ВЕЛИЧИНА ДЛЯ ПОКАЗА – ЧИСЛОМ И ЕДИНИЦЕЙ (новый интерфейс величин, решение пользователя, 05.10.2026): просмотрщики
/// («Составные части», «Вещественный состав», «Поставщики», выбор «Разложить») показывают величину в единице названия
/// (которой его добавляли последний раз), иначе в основной единице формата; у денег – единицы валюты названия.
/// Единицы перечитываются при каждом открытии окна (<see cref="Refresh"/>); репозиторий – с запуска (<see cref="Init"/>).
/// </summary>
public static class UnitShow
{
    private static IReferenceRepository? _repo;
    private static IReadOnlyList<MeasureUnit> _units = Array.Empty<MeasureUnit>();
    private static IReadOnlyDictionary<string, int> _nameUnits = new Dictionary<string, int>();
    private static IReadOnlyDictionary<string, string> _currencies = new Dictionary<string, string>();

    public static void Init(IReferenceRepository repo)
    {
        _repo = repo;
        Refresh();
    }

    /// <summary>
    /// Прочитано в этом «такте» интерфейса: до ближайшего простоя (ApplicationIdle) повторный <see cref="Refresh"/> не
    /// читает (ускорение, 07.10.2026: окно действия звало его на каждую таблицу – 3–4 раза по 4–5 соединений). Запись
    /// единиц, единиц названий, валют и строк справочников сбрасывает признак сама (<see cref="Invalidate"/>).
    /// </summary>
    private static bool _freshThisTurn;

    /// <summary>Единицы и валюты для показа устарели – следующий <see cref="Refresh"/> читает.</summary>
    public static void Invalidate() => _freshThisTurn = false;

    /// <summary>Перечитать единицы, единицы названий и валюты названий (окно открывается – данные свежие).</summary>
    public static void Refresh()
    {
        if (_repo is not { } repo || _freshThisTurn)
        {
            return;
        }

        try
        {
            _units = repo.GetMeasureUnits();
            _nameUnits = repo.GetNameUnits();
            _currencies = repo.GetObjectCurrencies();
            MarkFresh();
        }
        catch
        {
            // база недоступна – показываем в основных единицах
        }
    }

    /// <summary>Свежо до простоя интерфейса; без приложения (тесты без окон) не помним – читаем всякий раз.</summary>
    private static void MarkFresh()
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || !dispatcher.CheckAccess())
        {
            return;
        }

        _freshThisTurn = true;
        dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,
            new Action(() => _freshThisTurn = false));
    }

    /// <summary>Единицы измерения (перечитываются <see cref="Refresh"/>).</summary>
    public static IReadOnlyList<MeasureUnit> Units => _units;

    /// <summary>Единица названия (которой его добавляли последний раз), иначе null.</summary>
    public static int? NameUnitOf(string? name)
        => _nameUnits.TryGetValue((name ?? string.Empty).Trim(), out var id) ? id : null;

    /// <summary>Валюта названия (из допсправочника), иначе основная.</summary>
    public static string CurrencyOf(string? name)
        => _currencies.TryGetValue((name ?? string.Empty).Trim(), out var c) && !string.IsNullOrWhiteSpace(c)
            ? c.Trim()
            : (AL.Services.UserSettings.Current.MainCurrency ?? string.Empty).Trim();

    /// <summary>Число для показа («?» – величина неизвестна, пусто – нет величины).</summary>
    public static string Number(string? name, Amounts values, bool unknown = false)
    {
        if (unknown)
        {
            return "?";
        }

        var (value, _) = Resolve(name, values);
        return value is { } v && v != 0m
            ? v.ToString("#,##0.####", CultureInfo.CurrentCulture)
            : string.Empty;
    }

    /// <summary>Единица для показа (строчными).</summary>
    public static string Unit(string? name, Amounts values, bool unknown = false)
        => unknown ? string.Empty : Resolve(name, values).Unit ?? string.Empty;

    private static (decimal? Value, string? Unit) Resolve(string? name, Amounts values)
    {
        if (values.FirstNonZero() is not { } own)
        {
            return (null, null);
        }

        var n = (name ?? string.Empty).Trim();
        var main = (AL.Services.UserSettings.Current.MainCurrency ?? string.Empty).Trim();
        var currency = own.IsMoney && _currencies.TryGetValue(n, out var c) ? c : main;
        var units = _units.Where(u => u.Measure == own
                                      && (!own.IsMoney || string.Equals(u.Currency, currency, StringComparison.CurrentCultureIgnoreCase)))
            .ToList();
        var unit = (_nameUnits.TryGetValue(n, out var id) ? units.FirstOrDefault(u => u.Id == id) : null)
                   ?? units.FirstOrDefault(u => u.IsBase);
        var value = values.Value(own);
        if (unit is null)
        {
            return (value, AL.Services.Lang.T(own.Field).ToLower(CultureInfo.CurrentCulture));
        }

        var shown = unit.Ratio == 1d ? value : Math.Round(value / (decimal)unit.Ratio, 10, MidpointRounding.AwayFromZero);
        return (shown, unit.Name.ToLower(CultureInfo.CurrentCulture));
    }
}
