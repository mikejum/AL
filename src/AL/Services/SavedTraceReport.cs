using System.Collections.ObjectModel;
using AL.Data;

namespace AL.Services;

/// <summary>
/// СОХРАНЁННЫЙ ОТЧЁТ «ТРАССИРОВКИ» (решение пользователя, 13.10.2026): набор настроек без объекта – объект указывается при
/// построении (кнопка-список в «1. Объекты»). Хранится в настройках программы (UserSettings.SavedTraceReports), как
/// пользовательские отчёты «Остатков и оборотов».
/// </summary>
public sealed class SavedTraceReport
{
    public SavedTraceReport CopyAs(string name)
    {
        var copy = System.Text.Json.JsonSerializer.Deserialize<SavedTraceReport>(System.Text.Json.JsonSerializer.Serialize(this))!;
        copy.Name = name;
        copy.Id = Guid.NewGuid().ToString("N");
        return copy;
    }

    public string Name { get; set; } = string.Empty;

    /// <summary>Постоянный ключ отчёта – ссылки форм держатся за него, а не за имя (14.10.2026); заводится при первой ссылке.</summary>
    public string? Id { get; set; }

    /// <summary>Строки отчёта – у каждой свои правила, условия, уровни, вид сбора.</summary>
    public List<SavedTraceRow> Rows { get; set; } = new();

    public int HeapMode { get; set; } = 1;   // 1 – одна штука (умолчание с 14.10.2026)
    public bool UseQuantity { get; set; } = true;
    public bool UseMass { get; set; } = true;
    public bool UseSum { get; set; }
    public bool UseVolume { get; set; }
    public bool UseLength { get; set; }
    public bool UseArea { get; set; }
    // Пользовательские измерители – отмеченные поля (14.10.2026; прежде общий флажок UseUserMeasures – при чтении пропускается).
    public List<SavedUserMeasure> UserMeasures { get; set; } = new();
    public bool UseCost { get; set; }
    public bool UseCostWear { get; set; }
    public string? ReportStandard { get; set; }
    public bool UseLabor { get; set; }
    public bool UseSpent { get; set; }
    public bool UseConsumed { get; set; }
    public bool UseNameCount { get; set; }   // «Число одноименных объектов (куч)» (21.10.2026)
    public int CostMoment { get; set; }
    public int ShareMode { get; set; }
    public bool UseFactors { get; set; }

    public int FactorMode { get; set; }
    public int ViewMode { get; set; } = 2;   // 2 – список, 3 – сеть («Дерево» снято 14.10.2026)
    public bool ShowTotal { get; set; } = true;
    public bool HideZeros { get; set; } = true;   // по умолчанию да (19.10.2026)
    // «Не показывать ветви с пустым значением» (18.10.2026).
    public bool HideEmptyBranches { get; set; }   // по умолчанию – нет (26.10.2026)

    /// <summary>«Останавливать обход после забора данных» (18.10.2026): условия останова не действуют.</summary>
    public bool StopAfterTake { get; set; } = true;   // по умолчанию – да (18.10.2026)
    // «СКЛЕЕННЫЕ ПОЛЯ В ДЕТАЛИЗАЦИИ» (решение пользователя, 15.10.2026): поля – столбцами «Детализации» сразу после «Объекта».
    public List<SavedTraceField> DetailFields { get; set; } = new();
    // СКРЫТ В «1. ОБЪЕКТЫ» (решение пользователя, 14.10.2026): отчёт настроен, но в кнопке-списке отсутствует; виден в «4. Трассировка».
    public bool Hidden { get; set; }

    // «Направление обхода»: 0 – вниз (в прошлое), 1 – вверх (в будущее) (14.10.2026).
    public int Direction { get; set; }

    // «Отслеживать по всем направлениям до выбранного объекта» (решение пользователя, 22.10.2026; по умолчанию – нет).
    public bool AllDirections { get; set; }

    // «Что прослеживаем»: 0 – вещество, 1 – труд (связи «Ов – Пв»; 16.10.2026).
    public int Tracked { get; set; }

    // Ов и Пв: 0 – общая величина, 1 – прирост в операции (17.10.2026).
    public int SpentMode { get; set; }

    public int ConsumedMode { get; set; }

    /// <summary>Единицы числовых полей (ключ измерителя → ключ единицы; окно «Данные», 13.10.2026); нет – текущие.</summary>
    public Dictionary<string, int>? UnitIds { get; set; }

    /// <summary>
    /// СОСТАВНОЙ ОТЧЁТ (решения пользователя, 14.10.2026): объединяет уже настроенные отчёты, своих настроек нет; строится всегда списком,
    /// верхний уровень – показатели (<see cref="SavedTracePart.Indicator"/>), ниже – уровни своих отчётов; измерители – все, заданные в них.
    /// </summary>
    public bool Composite { get; set; }

    /// <summary>Отчёты, входящие в составной (по названию), порядком строк.</summary>
    public List<SavedTracePart> Parts { get; set; } = new();

    /// <summary>Порядковый номер в списке «4. Трассировка» (21.10.2026) – ставит TraceReportStore при перечитывании, в настройки не пишется.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int Number { get; set; }
}

/// <summary>Строка составного отчёта: отчёт (по названию) и показатель – как строка называется в составном отчёте.</summary>
public sealed class SavedTracePart
{
    public string Report { get; set; } = string.Empty;

    public string Indicator { get; set; } = string.Empty;
}

/// <summary>Строка сохранённого отчёта «Трассировки».</summary>
public sealed class SavedTraceRow
{
    public string Name { get; set; } = string.Empty;

    public List<SavedTraceCondition> Conditions { get; set; } = new();

    public List<SavedTraceField> Levels { get; set; } = new();

    /// <summary>Дополнительные условия останова (17.10.2026).</summary>
    public List<SavedTraceCondition> StopConditions { get; set; } = new();

    /// <summary>Формула условий забора (18.10.2026): null – галочка снята, группы «и/или».</summary>
    public string? Formula { get; set; }

    /// <summary>Формула условий останова (18.10.2026).</summary>
    public string? StopFormula { get; set; }

}

/// <summary>Поле условия или уровня: раздел дерева (у своих свойств «Трассировки» – «Трассировка») и имя.</summary>
public class SavedTraceField
{
    public string Section { get; set; } = string.Empty;

    private string _field = string.Empty;
    public string Field
    {
        get => _field;
        set => _field = AL.Data.OperationAction.CanonicalField(value ?? string.Empty);
    }
}

/// <summary>Условие: поле и значения (любое из них).</summary>
public sealed class SavedTraceCondition : SavedTraceField
{
    private List<string> _values = new();
    public List<string> Values
    {
        get => AL.Data.OperationTransform.CanonicalValues(Field, _values);
        set => _values = value ?? new();
    }

    /// <summary>Группа «или» (13.10.2026); прежние отчёты – 0, все условия «и».</summary>
    public int Group { get; set; }

    /// <summary>Условие «не» (18.10.2026); прежние отчёты – нет.</summary>
    public bool Negated { get; set; }
}

/// <summary>
/// СПИСОК СОХРАНЁННЫХ ОТЧЁТОВ «ТРАССИРОВКИ» – один на программу: его показывают пункт меню «4. Трассировка» и кнопка-список в
/// «1. Объекты»; изменение (запись, переименование, удаление) видно обоим сразу. ПОРЯДОК – ПОЛЬЗОВАТЕЛЯ (решение пользователя,
/// 21.10.2026; прежде – по названию): порядок списка в настройках, номер – Number, перестановка – Move; новый отчёт – в конец.
/// </summary>
public static class TraceReportStore
{
    /// <summary>
    /// «ОЧИСТИТЬ БАЗУ» С ГАЛОЧКОЙ «Удалять отчёты «Трассировка»» – все отчёты (решение пользователя, 16.10.2026; прежде очистка
    /// удаляла все, кроме «Составных частей», «Вещественного состава», «Истории» – особое правило снято).
    /// </summary>
    public static void DeleteAll()
    {
        UserSettings.Current.SavedTraceReports?.Clear();
        UserSettings.Current.ChosenTraceReport = null;
        Reload();
    }

    public static ObservableCollection<SavedTraceReport> Reports { get; } = new();

    private static bool _loaded;

    /// <summary>Названия показанных отчётов и их скрытость – на момент последнего перестроения (переименование и скрытие меняют сам отчёт).</summary>
    private static List<string> _names = new();

    /// <summary>Перечитать из настроек (порядком списка).</summary>
    public static void Reload()
    {
        _loaded = true;
        var list = UserSettings.Current.SavedTraceReports ?? new List<SavedTraceReport>();
        var sorted = list.Where(r => !string.IsNullOrWhiteSpace(r.Name)).ToList();
        for (var i = 0; i < sorted.Count; i++)
        {
            sorted[i].Number = i + 1;
        }

        // Те же отчёты под теми же названиями – список не трогаем; переименование (тот же отчёт, другое название) – перестраиваем:
        // иначе кнопка-список «1. Объекты» показывала бы прежнее название.
        var names = sorted.Select(r => r.Number + ". " + r.Name + (r.Hidden ? " (скрыт)" : string.Empty)).ToList();   // скрытие – тоже перестроение (14.10.2026)
        if (sorted.SequenceEqual(Reports) && names.SequenceEqual(_names))
        {
            return;
        }

        _names = names;

        Reports.Clear();
        foreach (var r in sorted)
        {
            Reports.Add(r);
        }
    }

    /// <summary>Список, прочитанный хотя бы раз.</summary>
    public static ObservableCollection<SavedTraceReport> Loaded()
    {
        if (!_loaded)
        {
            Reload();
        }

        return Reports;
    }

    /// <summary>Отчёты кнопки-списка «1. Объекты» – без скрытых (14.10.2026).</summary>
    public static IEnumerable<SavedTraceReport> Shown() => Loaded().Where(r => !r.Hidden);

    /// <summary>Скрыть/показать отчёт в «1. Объекты» (как «Скрыть/показать поле» в «Свойствах»). false – файл настроек недоступен.</summary>
    public static bool ToggleHidden(SavedTraceReport report)
    {
        report.Hidden = !report.Hidden;
        var ok = UserSettings.Current.Save();
        Reload();
        return ok;
    }

    public static SavedTraceReport? Find(string? name)
        => Loaded().FirstOrDefault(r => string.Equals(r.Name, name?.Trim(), StringComparison.CurrentCultureIgnoreCase));

    /// <summary>Записать (отчёт с тем же названием заменяется). false – файл настроек недоступен.</summary>
    public static bool Save(SavedTraceReport report)
    {
        var list = UserSettings.Current.SavedTraceReports ??= new List<SavedTraceReport>();
        // Тот же отчёт – на своём месте (порядок пользователя, 21.10.2026), новый – в конец.
        var at = list.FindIndex(r => string.Equals(r.Name, report.Name, StringComparison.CurrentCultureIgnoreCase));
        if (at >= 0) report.Id = list[at].Id;
        list.RemoveAll(r => string.Equals(r.Name, report.Name, StringComparison.CurrentCultureIgnoreCase));
        list.Insert(at >= 0 ? Math.Min(at, list.Count) : list.Count, report);
        var ok = UserSettings.Current.Save();
        Reload();
        return ok;
    }

    /// <summary>
    /// ПЕРЕСТАВИТЬ ОТЧЁТ («Выше»/«Ниже» в «4. Трассировка», решение пользователя, 21.10.2026): на <paramref name="delta"/> мест в общем списке.
    /// false – двигать некуда либо файл настроек недоступен.
    /// </summary>
    public static bool Move(SavedTraceReport report, int delta)
    {
        var list = UserSettings.Current.SavedTraceReports;
        var from = list?.IndexOf(report) ?? -1;
        var to = from + delta;
        if (list is null || from < 0 || to < 0 || to >= list.Count)
        {
            return false;
        }

        list.RemoveAt(from);
        list.Insert(to, report);
        var ok = UserSettings.Current.Save();
        Reload();
        return ok;
    }

    /// <summary>
    /// ПЕРЕТАСКИВАНИЕ В ПЕРВОМ ОКНЕ «ТРАССИРОВКИ» (решение пользователя, 22.10.2026): отчёт встаёт на место <paramref name="target"/> (вниз – за
    /// ним, вверх – перед ним), прочие сдвигаются; порядок – и в кнопке-списке «1. Объекты».
    /// </summary>
    public static bool MoveTo(SavedTraceReport report, SavedTraceReport target)
    {
        var list = UserSettings.Current.SavedTraceReports;
        var from = list?.IndexOf(report) ?? -1;
        var to = list?.IndexOf(target) ?? -1;
        if (list is null || from < 0 || to < 0 || from == to)
        {
            return false;
        }

        list.RemoveAt(from);
        list.Insert(to, report);
        var ok = UserSettings.Current.Save();
        Reload();
        return ok;
    }

    public static bool Remove(IReadOnlySet<SavedTraceReport> reports)
    {
        var settings = UserSettings.Current;
        var names = reports.Select(r => r.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        if (settings.SavedTraceReports is { } saved)
        {
            saved.RemoveAll(reports.Contains);
            foreach (var composite in saved.Where(r => r.Composite))
            {
                composite.Parts?.RemoveAll(part => names.Contains(part.Report));
            }
        }

        if (settings.ChosenTraceReport is { } chosen && names.Contains(chosen))
        {
            settings.ChosenTraceReport = null;
        }

        var ok = settings.Save();
        Reload();
        return ok;
    }

    /// <summary>Переименовать; null – удалось, иначе причина отказа.</summary>
    public static string? Rename(SavedTraceReport report, string? newName)
    {
        var name = TextNorm.Normalize(newName ?? string.Empty);
        if (name.Length == 0)
        {
            return "Введите название отчёта.";
        }

        if (Loaded().Any(r => !ReferenceEquals(r, report)
                              && string.Equals(r.Name, name, StringComparison.CurrentCultureIgnoreCase)))
        {
            return Lang.F("Отчёт «{0}» уже есть.", name);
        }

        if (string.Equals(UserSettings.Current.ChosenTraceReport, report.Name, StringComparison.CurrentCultureIgnoreCase))
        {
            UserSettings.Current.ChosenTraceReport = name;
        }

        // Составные отчёты ссылаются на входящие по названию – переименование переносится и туда (14.10.2026). ПОКАЗАТЕЛЬ ПО УМОЛЧАНИЮ –
        // НАЗВАНИЕ ОТЧЁТА: не изменённый пользователем переименовывается вместе с ним (ошибка пользователя, 25.10.2026: составной показывал
        // прежнее название).
        foreach (var part in Loaded().SelectMany(r => r.Parts ?? new List<SavedTracePart>())
                     .Where(p => string.Equals(p.Report, report.Name, StringComparison.CurrentCultureIgnoreCase)))
        {
            if (string.Equals(part.Indicator?.Trim(), report.Name, StringComparison.CurrentCultureIgnoreCase))
            {
                part.Indicator = name;
            }

            part.Report = name;
        }

        ReportViewMemory.Rename(report.Name, name, ReportViewMemory.TraceMode, ReportViewMemory.TraceChart, ReportViewMemory.TraceChartKind, ReportViewMemory.TraceDetail);
        report.Name = name;
        UserSettings.Current.Save();
        Reload();
        return null;
    }
}
