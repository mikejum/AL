
namespace AL.Data;

/// <summary>
/// СВОЙСТВА НАЗВАНИЯ — ЭТАЛОН В «СПРАВОЧНИКЕ ОБЪЕКТОВ» (решение пользователя, 11.09.2026).
///
/// Формат (Фт), составность (Сч) и вещественность (Вщ) принадлежат НАЗВАНИЮ, а не отдельному
/// объекту: «Сахарный песок» либо весовой, либо штучный — всюду в Системе и навсегда. Прежде
/// Система выводила их каждый раз из самих объектов (живых, выбывших, отменённых), и правило
/// единства одноимённых держалось на переборе таблицы объектов — с дырами там, где тёзка уже
/// выбыл. Теперь свойства записаны в эталоне, и сверка идёт по нему одним чтением.
///
/// ЗНАЧЕНИЯ — ЧИСЛА, А НЕ «ДА/НЕТ»: у всех трёх нужен вариант «не известен», а поле «Да/Нет»
/// в Access пустым не бывает.
/// • Фт: 0 — не известен, 1 — штучный, 2 — весовой, 3 — денежный;
/// • Сч: 0 — не известен, 1 — элементарный, 2 — составной;
/// • Вщ: 0 — не известен, 1 — простой, 2 — сложный.
///
/// ПРАВИТСЯ ТОЛЬКО НОЛЬ: значение становится известным при первой записи объекта с этим
/// названием и дальше не меняется. Исключение одно — название, под которым остались ОДНИ
/// отменённые объекты: «Удалить» в справочнике сбрасывает его свойства в 0 (см.
/// <c>ResetObjectTraitsIfOnlyUndone</c>).
///
/// ТЕКСТОМ ЭТИ СТОЛБЦЫ НЕ ПОКАЗЫВАЮТСЯ НИГДЕ — только значками. Пока значение не известно, его
/// задаёт пользователь выпадающим словарём значков (решение пользователя, 11.09.2026; см.
/// <c>ObjectTraitFields</c>): в справочнике, «Добавить», плановом выбытии по названию, «Изменить».
///
/// У САМИХ ОБЪЕКТОВ ЭТИХ ПРИЗНАКОВ НЕТ (11.09.2026): столбцы «Составной»/«Сложный» из «Объектов»
/// удалены. Операции сообщают признаки нового объекта точке записи, та сверяет их с эталоном и
/// вписывает туда; запросы берут их из эталона (выражения ниже).
/// </summary>
public static class ObjectTraits
{
    /// <summary>Таблица-эталон.</summary>
    public const string Table = "Справочник объектов";

    /// <summary>Формат (числовой измеритель): 0 не известен, 1 штучный, 2 весовой, 3 денежный, 4–6 – О/Д/П, 7 абстрактный.</summary>
    public const string Format = "Фт";

    /// <summary>Составность: 0 не известен, 1 элементарный, 2 составной.</summary>
    public const string Structure = "Сч";

    /// <summary>Вещественность: 0 не известен, 1 простой, 2 сложный.</summary>
    public const string Matter = "Вщ";

    /// <summary>Все три столбца — для заведения и отбора.</summary>
    public static readonly string[] Columns = { Format, Structure, Matter };

    /// <summary>
    /// ЗНАЧЕНИЯ СВОЙСТВА СЛОВАМИ (решение пользователя, 12.09.2026): словарь узла дерева и
    /// отбор в отчёте. «Не известен» не выдаём: свойство показывается у объектов, а у них оно
    /// к этому времени уже определено.
    /// </summary>
    public static IReadOnlyList<string> ValuesOf(string? column)
        => string.Equals(column, Format, StringComparison.OrdinalIgnoreCase)
            ? AllFormats.Select(f => Capital(FormatWord(f))).ToArray()
            : string.Equals(column, Structure, StringComparison.OrdinalIgnoreCase)
                ? new[] { Capital(StructureWord(1)), Capital(StructureWord(2)) }
                : string.Equals(column, Matter, StringComparison.OrdinalIgnoreCase)
                    ? new[] { Capital(MatterWord(1)), Capital(MatterWord(2)) }
                    : System.Array.Empty<string>();

    /// <summary>Значение свойства объекта словами с заглавной (для отчёта и словаря).</summary>
    public static string WordOf(string? column, int value)
        => string.Equals(column, Format, StringComparison.OrdinalIgnoreCase) ? Capital(FormatWord(value))
            : string.Equals(column, Structure, StringComparison.OrdinalIgnoreCase) ? Capital(StructureWord(value))
            : string.Equals(column, Matter, StringComparison.OrdinalIgnoreCase) ? Capital(MatterWord(value))
            : string.Empty;

    /// <summary>Слово с заглавной буквы: в словарях Системы значения пишутся так.</summary>
    private static string Capital(string word)
        => string.IsNullOrEmpty(word) ? word : char.ToUpper(word[0]) + word[1..];

    /// <summary>Значение «не известен» — общее для всех трёх.</summary>
    public const int Unknown = 0;

    /// <summary>Столбец ли это свойств названия (такие не показываются и не копируются как поля).</summary>
    public static bool IsTrait(string? name)
        => string.Equals(name, Format, StringComparison.OrdinalIgnoreCase)
           || string.Equals(name, Structure, StringComparison.OrdinalIgnoreCase)
           || string.Equals(name, Matter, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Фт по внутреннему измерителю Системы (0 штучный, 1 весовой, 2 денежный, null — измерителя
    /// нет: все три показателя нули). Пустая строка формата не задаёт — остаётся «не известен».
    /// </summary>
    public static int FormatOfMeasure(int? measure) => Measures.ByCodeOrNull(measure)?.Format ?? Unknown;

    /// <summary>Фт по измерителю (null — измерителя нет).</summary>
    public static int FormatOfMeasure(Measure? measure) => measure?.Format ?? Unknown;

    /// <summary>Внутренний измеритель по Фт (null — не известен).</summary>
    public static int? MeasureOfFormat(int format) => Measures.ByFormat(format)?.Code;

    /// <summary>Известен ли формат (есть такой измеритель).</summary>
    public static bool IsKnownFormat(int format) => Measures.ByFormat(format) is not null;

    /// <summary>Сч по признаку «составной».</summary>
    public static int StructureOf(bool composite) => composite ? 2 : 1;

    /// <summary>Вщ по признаку «сложный».</summary>
    public static int MatterOf(bool complex) => complex ? 2 : 1;

    /// <summary>Слово для сообщения: каким значится формат.</summary>
    public static string FormatWord(int format)
        => format == AbstractFormat ? AbstractWord : format == SubjectFormat ? SubjectWord
            : Measures.ByFormat(format)?.Word ?? "с неизвестным форматом";

    /// <summary>Все форматы через запятую для подсказок: «штучный, весовой, денежный, объёмный, протяжённый, плоский».</summary>
    public static string FormatWordsList => string.Join(", ", AllFormats.Select(FormatWord));

    // ==================== Абстрактный формат (решение пользователя, 04.10.2026) ====================
    // НЕМАТЕРИАЛЬНЫЙ АКТИВ: величина – целое число в поле «Количество» (своего столбца нет), формат
    // отличает только эталон названия («Фт» = 7). Поэтому всё, что угадывает формат по числам,
    // принимает абстрактный за штучный, а запреты и значок идут по эталону. Правила:
    // • не вступает в «Собрать», «Разрезать», «Разобрать», «Расплавить/Смешать», «Разложить»;
    // • в одной операции – только с одноимёнными (Рв-действия – «Отработать», зарплата,
    //   амортизация – исключение: абстрактный и предмет, и орудие труда);
    // • «Изменить» – только величина и переименование в несуществующее название; формат не меняется
    //   ни из абстрактного, ни в абстрактный; Сч/Вщ – всегда элементарный и простой; коэффициентов нет.

    /// <summary>Код «Фт» абстрактного формата.</summary>
    public const int AbstractFormat = 7;

    /// <summary>Слово формата: «абстрактный».</summary>
    public const string AbstractWord = "абстрактный";

    /// <summary>Абстрактный ли формат.</summary>
    public static bool IsAbstract(int format) => format == AbstractFormat;

    // ==================== Субъектный формат (решение пользователя, 05.10.2026) ====================
    // ЛЮДИ – СВОИ СУБЪЕКТЫ И РАБОТНИКИ: одновременно субъекты и объекты. Количество – всегда 1, в поле
    // «Количество»; формат – только в эталоне («Фт» = 8), название связано с субъектом ссылкой
    // (SubjectLink) и меняется только из «Свойств субъектов». Заводятся только там (служебное «Добавить»),
    // составные и сложные. Их можно изменять, перемещать и учитывать в трудовых действиях.
    // Они фактические, без резерва и авто-соединения. Владелец: «Я сам» – себя и всех работников, прочие
    // свои – только себя.

    /// <summary>Код «Фт» субъектного формата.</summary>
    public const int SubjectFormat = 8;

    /// <summary>Слово формата: «субъектный».</summary>
    public const string SubjectWord = "субъектный";

    /// <summary>Субъектный ли формат.</summary>
    public static bool IsSubject(int format) => format == SubjectFormat;

    /// <summary>
    /// Столбец эталона – ссылка названия на субъект («Справочник субъектов».ID); служебный, как Фт/Сч/Вщ:
    /// в окнах, дереве и свойствах объекта его нет.
    /// </summary>
    public const string SubjectLink = "Субъект";

    /// <summary>Служебный ли столбец эталона: свойства названия либо ссылка на субъект.</summary>
    public static bool IsHiddenColumn(string? name)
        => IsTrait(name) || string.Equals(name, SubjectLink, StringComparison.OrdinalIgnoreCase)
           || string.Equals(name, ObjectArticle.Column, StringComparison.OrdinalIgnoreCase);   // «Статья» названия (17.10.2026)

    /// <summary>Хранится ли формат в количестве, будучи отличным от штучного (абстрактный, субъектный).</summary>
    public static bool IsQuantityLike(int format) => format is AbstractFormat or SubjectFormat;

    /// <summary>Все известные форматы («Фт») – измерители перечня, абстрактный и субъектный.</summary>
    public static IReadOnlyList<int> AllFormats { get; } = Measures.All.Select(m => m.Format).Append(AbstractFormat).Append(SubjectFormat).ToArray();

    /// <summary>Форматы, которые пользователь выбирает у нового названия: субъектный заводится только из «Свойств субъектов».</summary>
    public static IReadOnlyList<int> ChoosableFormats { get; } = AllFormats.Where(f => f != SubjectFormat).ToArray();

    /// <summary>
    /// СОВМЕСТИМ ЛИ ФОРМАТ ЗАПИСИ С ЭТАЛОНОМ: равны – да; эталон абстрактный, а запись штучная по
    /// числам – да (абстрактный хранится в количестве, и операции, не знающие формата, выводят из
    /// чисел штучный; чужое название в операцию не пускает сверка блока).
    /// </summary>
    public static bool FormatMatches(int etalon, int incoming)
        => etalon == incoming || (IsQuantityLike(etalon) && incoming == Measures.Qty.Format);

    /// <summary>
    /// Изменение версии эталона: свойства какого-то названия стали известны либо сброшены. По нему
    /// окна перечитывают набор абстрактных названий (см. AbstractNames).
    /// </summary>
    public static int Version => _version;

    private static int _version;

    /// <summary>Отметить, что эталон изменился.</summary>
    public static void Touch() => System.Threading.Interlocked.Increment(ref _version);

    /// <summary>Слово для сообщения: какова составность.</summary>
    public static string StructureWord(int structure) => structure == 2 ? "составной" : "элементарный";

    /// <summary>Слово для сообщения: какова вещественность.</summary>
    public static string MatterWord(int matter) => matter == 2 ? "сложный" : "простой";

    // ==================== Признаки в запросах экранов ====================
    // Снятие чтений «Составной»/«Сложный» из «Объектов» (решение пользователя, 11.09.2026):
    // экраны берут признаки из эталона названия, а столбцы таблиц зовутся по-прежнему — на эти
    // имена опираются значки, фильтры, карточки и сортировка.

    /// <summary>Имя столбца «Составной» в таблицах экранов.</summary>
    public const string CompositeColumn = "Составной";

    /// <summary>Имя столбца «Сложный» в таблицах экранов.</summary>
    public const string ComplexColumn = "Сложный";

    /// <summary>
    /// SQL-выражение «составной» по эталону для псевдонима «Справочника объектов». Access отдаёт его
    /// ЧИСЛОМ (−1/0), а не «да/нет», — прочитанную таблицу пропустить через <see cref="FlagColumnsToBool"/>.
    /// </summary>
    public static string CompositeSql(string catalogAlias) => $"({catalogAlias}.[{Structure}] = 2)";

    /// <summary>SQL-выражение «сложный» по эталону (см. <see cref="CompositeSql"/>).</summary>
    public static string ComplexSql(string catalogAlias) => $"({catalogAlias}.[{Matter}] = 2)";

    /// <summary>Условие отбора по составности: «нет» — всё, что не составной (и «не известен» тоже).</summary>
    public static string CompositeWhere(string catalogAlias, bool composite)
        => composite
            ? $"{catalogAlias}.[{Structure}] = 2"
            : $"({catalogAlias}.[{Structure}] IS NULL OR {catalogAlias}.[{Structure}] <> 2)";

    /// <summary>Условие отбора по вещественности (см. <see cref="CompositeWhere"/>).</summary>
    public static string ComplexWhere(string catalogAlias, bool complex)
        => complex
            ? $"{catalogAlias}.[{Matter}] = 2"
            : $"({catalogAlias}.[{Matter}] IS NULL OR {catalogAlias}.[{Matter}] <> 2)";

    /// <summary>
    /// СТОЛБЕЦ «Составной» ОБЪЕКТА ПО ЭТАЛОНУ — вместо <c>[Составной]</c> в выборке из «Объектов»
    /// (шаг 3 снятия чтений). Подзапрос к эталону по ссылке объекта; Access отдаёт −1/0, и прежнее
    /// чтение (<c>Convert.ToBoolean</c>) понимает его как «да/нет». Нет записи в эталоне — «нет».
    /// </summary>
    /// <param name="objectRef">Ссылка объекта на справочник во внешнем запросе: <c>[Объекты].[Объект]</c>
    /// либо с псевдонимом, например <c>o.[Объект]</c>.</param>
    public static string CompositeOfObjectSql(string objectRef = "[Объекты].[Объект]")
        => EtalonFlagSql(Structure, objectRef, CompositeColumn);

    /// <summary>Столбец «Сложный» объекта по эталону (см. <see cref="CompositeOfObjectSql"/>).</summary>
    public static string ComplexOfObjectSql(string objectRef = "[Объекты].[Объект]")
        => EtalonFlagSql(Matter, objectRef, ComplexColumn);

    private static string EtalonFlagSql(string traitColumn, string objectRef, string alias)
        => $"IIF((SELECT et.[{traitColumn}] FROM [{Table}] AS et WHERE et.[ID] = {objectRef}) = 2, True, False) AS [{alias}]";

    /// <summary>Код Сч/Вщ из читателя: «да» — только 2 (составной, сложный).</summary>
    public static bool IsYes(object? code) => code is not (null or DBNull) && Convert.ToInt32(code) == 2;

    /// <summary>
    /// Столбцы «Составной»/«Сложный», пришедшие из выражений по эталону числами, — к «да/нет» на
    /// ПРЕЖНЕМ МЕСТЕ и под ПРЕЖНИМ ИМЕНЕМ. Столбец уже «да/нет» (читан из объектов) не трогается.
    /// </summary>
    public static void FlagColumnsToBool(System.Data.DataTable? table)
    {
        if (table is null)
        {
            return;
        }

        var changed = false;
        foreach (var name in new[] { CompositeColumn, ComplexColumn })
        {
            if (table.Columns[name] is not { } source || source.DataType == typeof(bool))
            {
                continue;
            }

            var ordinal = source.Ordinal;
            var flag = new System.Data.DataColumn(name + "__да", typeof(bool));
            table.Columns.Add(flag);
            foreach (System.Data.DataRow row in table.Rows)
            {
                row[flag] = row[source] is not (null or DBNull) && Convert.ToInt32(row[source]) != 0;
            }

            table.Columns.Remove(source);
            flag.ColumnName = name;
            flag.SetOrdinal(ordinal);
            changed = true;
        }

        if (changed)
        {
            table.AcceptChanges();   // таблица только для показа: пересчёт признака — не правка
        }
    }
}

/// <summary>Свойства названия из эталона: Фт, Сч, Вщ (0 — не известен).</summary>
public readonly record struct ObjectTraitValues(int Format, int Structure, int Matter)
{
    /// <summary>Все три не известны — название ещё ни разу не воплощалось.</summary>
    public bool IsEmpty => Format == ObjectTraits.Unknown
                           && Structure == ObjectTraits.Unknown
                           && Matter == ObjectTraits.Unknown;
}
