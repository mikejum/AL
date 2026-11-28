namespace AL.Data;

/// <summary>
/// ГРУППЫ СУБЪЕКТОВ — «Свои», «Чужие», «Работники» (решение пользователя, 30.09.2026; прежде
/// половин было две — свои и чужие).
///
/// «Свои» — субъекты, чей учёт ведёт ЭТА база: сам пользователь и его имитации (управляет ими
/// один человек, поэтому текущим субъектом можно сделать только своего). «Чужие» — настоящие
/// контрагенты, чей учёт живёт в ЧУЖОЙ базе: их записи здесь только для того, чтобы с ними
/// работать операциями. «Работники» — те же чужие (операции с ними те же), но ВСЕГДА БЕЗ
/// СИНХРОНИЗАЦИИ, что бы ни стояло в «Параметрах системы»; им выплачивают зарплату
/// («15. Выплатить зарплату»).
///
/// Признак — числовой столбец [Группа] самой таблицы справочника: 0 свой, 1 чужой, 2 работник;
/// пусто читается «свой» (субъект заведён до деления справочника). ПОЛЕМ справочника он не
/// показывается: его показ — ЯРЛЫКИ таблицы и ЗАПЕРТЫЕ ВЕТВИ «Свои», «Чужие», «Работники» под
/// «Именем» в дереве структуры. Столбец служебный: в дереве его не переименовать, не удалить,
/// не скрыть, не перенести.
///
/// ПЕРЕНОСА МЕЖДУ ГРУППАМИ НЕТ (решение пользователя, подтверждено 30.09.2026): он задним числом
/// менял бы смысл всего, что с субъектом уже записано.
/// </summary>
public static class SubjectSide
{
    /// <summary>Таблица, которой принадлежит признак.</summary>
    public const string Table = "Справочник субъектов";

    /// <summary>Столбец-признак: 0 — свой, 1 — чужой, 2 — работник (пусто — свой).</summary>
    public const string Column = "Группа";

    internal const string ObjectActionRefusal = "Объект «{0}» не может участвовать в этом действии.";

    /// <summary>
    /// ОБМЕН И ОДАЛЖИВАНИЕ МЕЖДУ СВОИМИ ЗАПРЕЩЕНЫ (решение пользователя, 12.10.2026): передача между своими – тот же объект,
    /// между своими – только передача и получение. Работник – наравне с чужим.
    /// </summary>
    public const string OwnSwapRefusal =
        "Обмен и одалживание между «своими» невозможны: между «своими» – только передача и получение.";

    /// <summary>Название ярлыка (и ветви дерева) своих.</summary>
    public const string OwnTitle = "Свои";

    /// <summary>Название ярлыка (и ветви дерева) чужих.</summary>
    public const string OtherTitle = "Чужие";

    /// <summary>Название ярлыка (и ветви дерева) работников.</summary>
    public const string WorkerTitle = "Работники";

    /// <summary>Номер группы (и ярлыка) своих.</summary>
    public const int OwnTab = 0;

    /// <summary>Номер группы (и ярлыка) чужих.</summary>
    public const int OtherTab = 1;

    /// <summary>Номер группы (и ярлыка) работников.</summary>
    public const int WorkerTab = 2;

    /// <summary>Названия групп по номерам.</summary>
    public static readonly string[] Titles = { OwnTitle, OtherTitle, WorkerTitle };

    /// <summary>
    /// ВЕТВЬ «ВЕЩИ» разделов «Орудия (Ов)» и «Предметы (Пв)» отчёта (решение пользователя, 14.10.2026): орудием и предметом
    /// бывает и вещь, а не только человек. Не группа справочника – номер вне <see cref="Titles"/>; значение – название вещи.
    /// </summary>
    public const string ThingsTitle = "Вещи";

    /// <summary>Номер ветви «Вещи» (вне групп справочника).</summary>
    public const int ThingsGroup = 3;

    /// <summary>
    /// «ТИПАЖ» (решение пользователя, 19.10.2026): служебная ветвь отчётных деревьев под «Именем» субъекта и «Названием» орудия/предмета;
    /// значение – название группы стороны («Свои», «Чужие», «Работники»; у вещи – «Вещи»). Так отчёт раскладывается по группам
    /// («Отправители: Типаж»), а не по именам.
    /// </summary>
    public const string KindTitle = "Типаж";

    /// <summary>Номер ветви «Типаж» (вне групп справочника).</summary>
    public const int KindGroup = 4;

    /// <summary>Значение «Типажа» для группы субъекта.</summary>
    public static string KindOf(int group) => group >= 0 && group < Titles.Length ? Titles[group] : string.Empty;

    /// <summary>Загнать номер ярлыка в допустимые пределы (в настройках может лежать что угодно).</summary>
    public static int Clamp(int tab) => tab is OtherTab or WorkerTab ? tab : OwnTab;

    /// <summary>Название группы по номеру.</summary>
    public static string TitleOf(int group) => Titles[Clamp(group)];

    /// <summary>Номер группы по названию ветви; -1 — не группа.</summary>
    public static int GroupOf(string? title)
        => System.Array.FindIndex(Titles, t => string.Equals(t, title, System.StringComparison.OrdinalIgnoreCase));

    /// <summary>Значение столбца → номер группы (пусто и непонятное — свой).</summary>
    public static int Read(object? value)
        => value is null or System.DBNull ? OwnTab : Clamp(System.Convert.ToInt32(value));

    /// <summary>Условие отбора группы для SQL и для отбора DataView (пусто у признака — свой).</summary>
    public static string Where(int group)
        => group == OwnTab
            ? $"([{Column}] = {OwnTab} OR [{Column}] IS NULL)"
            : $"[{Column}] = {group}";

    /// <summary>Служебный столбец группы субъектов — полем справочника не показывается.</summary>
    public static bool IsServiceColumn(string? name)
        => string.Equals(name, Column, System.StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Параметры таблицы для окна ветви. Своих у неё нет — это та же таблица справочника,
    /// показанная отбором группы и без права правки.
    /// </summary>
    public static ReferenceTableOptions ViewOptions => new()
    {
        TableName = Table,
        IdColumn = "ID",
        UniqueColumn = "Имя"
    };
}
