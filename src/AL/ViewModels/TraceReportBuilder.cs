using AL.Data;

namespace AL.ViewModels;

/// <summary>
/// СТРОКА ОТЧЁТА «ТРАССИРОВКИ» ДЛЯ ПОСТРОЕНИЯ (решение пользователя, 12.10.2026): у каждой строки свой алгоритм сканирования –
/// правила обхода по операциям, условия и уровни внутри строки (сбор записей журнала «Амортизация» снят 14.10.2026 – таблицы
/// больше нет). Столбцы – общие для отчёта (<see cref="TraceColumns"/>).
/// </summary>
public sealed record TraceRowInput(
    string Name,
    IReadOnlyDictionary<TraceRuleKey, TraceWay> Rules,
    IReadOnlyList<AL.Data.TraceCondition> Conditions,
    IReadOnlyList<(string Key, string Caption)> Levels,
    // Свойства дерева, нужные уровням строки: их значения у узлов – в TraceNode.Props (13.10.2026).
    IReadOnlyList<CharacteristicKey>? LevelKeys = null,
    // СОСТАВНОЙ ОТЧЁТ (решение пользователя, 14.10.2026): строка – отдельный отчёт со своими «кучей», «величиной узла» и «направлением
    // обхода»; null – общие параметры построения.
    bool? HeapUnit = null, bool? Shares = null, bool? Upward = null,
    // «По всем направлениям до выбранного объекта» строки (22.10.2026); null – общий выбор.
    bool? AllDirections = null,
    // «Что прослеживаем» строки: true – труд (связи «Ов – Пв», 16.10.2026); null – общий выбор.
    bool? Labor = null,
    // Вектор трудовой связи строки (18.10.2026): true – «Предмет – орудие»; null – общий выбор.
    bool? LaborToTools = null,
    // ДОПОЛНИТЕЛЬНЫЕ УСЛОВИЯ ОСТАНОВА (17.10.2026); null – прежнее поведение (условия забора и останавливают).
    IReadOnlyList<AL.Data.TraceCondition>? StopConditions = null,
    // «ОСТАНАВЛИВАТЬ ОБХОД ПОСЛЕ ЗАБОРА ДАННЫХ» (18.10.2026).
    bool StopAfterTake = false,
    // ФОРМУЛЫ УСЛОВИЙ ЗАБОРА И ОСТАНОВА (18.10.2026); null – группы «и/или».
    TraceFormula? Formula = null,
    TraceFormula? StopFormula = null,
    bool ByRelations = false);

/// <summary>Общие столбцы отчёта: измерители (в доле корня), «Сумма» (стоимость поступления), Ов, Пв, «Труд».</summary>
public sealed record TraceColumns(IReadOnlyList<Measure> Measures, bool Cost, bool Labor, bool CostNow,
    IReadOnlyDictionary<int, decimal>? Ratios = null, bool Residual = false, Func<DateTime, decimal?>? StandardPrice = null,
    // ПОЛЬЗОВАТЕЛЬСКИЕ ИЗМЕРИТЕЛИ (14.10.2026): поле и делитель выбранной единицы; число – записанное у объекта в доле узла.
    IReadOnlyList<(Measure M, decimal Ratio)>? User = null,
    // «ОТРАБОТАННОЕ ВРЕМЯ» (Ов) И «ПОТРЕБЛЕННОЕ ВРЕМЯ» (Пв) – как в «Остатках и оборотах» (14.10.2026): накопители Труда узла в доле узла,
    // делитель – выбранная единица времени.
    bool Spent = false, bool Consumed = false, decimal SpentRatio = 1m, decimal ConsumedRatio = 1m,
    // ПРИРОСТ В ОПЕРАЦИИ (17.10.2026): Ов и Пв – прирост в операции, создавшей узел, а не накопленная величина.
    bool SpentGain = false, bool ConsumedGain = false,
    // ВЕЛИЧИНЫ СРАВНЕНИЙ ФОРМУЛ (18.10.2026); null – по столбцам.
    TraceOperandSettings? Operands = null,
    // «ЧИСЛО ОДНОИМЕННЫХ ОБЪЕКТОВ (КУЧ)» (решение пользователя, 21.10.2026; из «Остатков и оборотов»): одно название – один объект; у строки
    // группы – число различных названий её вкладов, не сумма.
    bool Names = false, bool UseFactors = false, bool FactorsNow = false)
{
    /// <summary>
    /// Сумма в деньгах отчёта (эталон, 13.10.2026 – как в «Остатках и оборотах»): делится на цену эталона на момент; цены нет – «?».
    /// </summary>
    public decimal? InStandard(decimal? sum, DateTime moment)
        => sum is not decimal s || StandardPrice is null
            ? sum
            : StandardPrice(moment) is decimal p && p != 0m ? Math.Round(s / p, 2, MidpointRounding.AwayFromZero) : null;

    /// <summary>Величина в единице отчёта (окно «Данные», 13.10.2026): основных единиц в одной выбранной – делитель.</summary>
    public decimal? InUnit(Measure m, decimal? v)
        => v is decimal d && Ratios is not null && Ratios.TryGetValue(m.Code, out var r) && r != 0m ? d / r : v;

    public const string SumColumn = "Сумма";
    public const string LaborColumn = "Труд";
    public const string SpentColumn = AL.Data.Labor.SpentShort;
    public const string ConsumedColumn = AL.Data.Labor.ConsumedShort;

    /// <summary>Столбец «Число объектов» (сокращение «Чо», как в «Остатках и оборотах»).</summary>
    public const string NamesColumn = "Чо";

    /// <summary>Подписи столбцов по порядку.</summary>
    public IReadOnlyList<string> Captions => Measures.Select(m => m.Short)
        .Concat((User ?? Array.Empty<(Measure, decimal)>()).Select(u => u.M.Field))
        .Concat(Cost ? new[] { SumColumn } : Array.Empty<string>())
        .Concat(Spent ? new[] { SpentColumn } : Array.Empty<string>())
        .Concat(Consumed ? new[] { ConsumedColumn } : Array.Empty<string>())
        .Concat(Labor ? new[] { LaborColumn } : Array.Empty<string>())
        .Concat(Names ? new[] { NamesColumn } : Array.Empty<string>())
        .ToList();
}

/// <summary>
/// ШАПКА ЧИСЛОВОГО СТОЛБЦА ИТОГА И ДЕТАЛИЗАЦИИ – как в «Остатках и оборотах» (решение пользователя, 14.10.2026): над полем «Остатки»
/// малиновым, под ним единица. <see cref="Key"/> – имя столбца таблицы, <see cref="Field"/> – полное имя поля (в шапке – сокращение,
/// полное – подсказкой). Таблица несёт шапки в ExtendedProperties[<see cref="TableKey"/>] – их читает TraceGridLook.
/// </summary>
public sealed record TraceColumnHead(string Key, string Field, string Unit)
{
    public const string TableKey = "TraceHeads";

    /// <summary>Подпись над полем.</summary>
    public const string Group = "Остатки";
}

/// <summary>
/// ВКЛАД – строка итога «Трассировки»: находка (узел); <see cref="Path"/> – значения уровней своей строки
/// отчёта; числа – в доле корня по общим столбцам (не применимо – нет ключа; неизвестно – null).
/// </summary>
public sealed class TraceItem
{
    public int RowIndex { get; init; }

    public string RowName { get; init; } = string.Empty;

    public string[] Path { get; init; } = Array.Empty<string>();

    public TraceNode? Node { get; init; }

    /// <summary>Номер значения (партнёра по труду), по которому вклад отделён от тёзок того же узла (ExpandPath); null – значение одно.</summary>
    public int? ValueIndex { get; init; }

    public Dictionary<string, decimal?> Values { get; } = new();
}

/// <summary>
/// ПОСТРОИТЕЛЬ ОТЧЁТА ИЗ НЕСКОЛЬКИХ СТРОК (решение пользователя, 12.10.2026): для каждой строки – свой обход (Trace), свой сбор и
/// свои уровни; итог – вклады с общими столбцами. Без окна: им пользуются окно «Трассировки» и тесты.
/// </summary>
public static class TraceReportBuilder
{
    public static List<TraceItem> Build(IReferenceRepository repo, int rootId, bool heapUnit, int maxDepth, bool shares,
        bool severalProportional, IReadOnlyList<TraceRowInput> rows, TraceColumns columns, string? mainCurrency,
        bool showNotFound = false, Func<bool>? cancelled = null)
        => Build(repo, new[] { rootId }, heapUnit, maxDepth, shares, severalProportional, rows, columns, mainCurrency, showNotFound, cancelled);

    /// <summary>
    /// НЕСКОЛЬКО ОБЪЕКТОВ – ОДНИМ ОБЩИМ ИТОГОМ (решение пользователя, 14.10.2026): по каждому свой обход, вклады складываются, как будто
    /// это один объект. <paramref name="cancelled"/> – отмена по Escape.
    /// </summary>
    public static List<TraceItem> Build(IReferenceRepository repo, IReadOnlyList<int> rootIds, bool heapUnit, int maxDepth, bool shares,
        bool severalProportional, IReadOnlyList<TraceRowInput> rows, TraceColumns columns, string? mainCurrency,
        bool showNotFound = false, Func<bool>? cancelled = null, bool upward = false, bool labor = false, int? currentSubjectId = null,
        ICollection<string>? messages = null,   // сообщения Системы обходов – «определить невозможно» (17.10.2026)
        bool laborToTools = false,   // вектор трудовой связи (18.10.2026)
        bool allDirections = false,   // «по всем направлениям до выбранного объекта» (22.10.2026)
        DateTime? moment = null)   // граница обхода вниз – дата-время панели «1. Объекты» (25.10.2026)
    {
        var names = new Dictionary<int, string>();
        string SubjectName(int id)
        {
            if (!names.TryGetValue(id, out var name))
            {
                var t = repo.Query("SELECT [Имя] FROM [Справочник субъектов] WHERE [ID] = ?", new object?[] { id });
                name = t.Rows.Count > 0 ? t.Rows[0][0]?.ToString()?.Trim() ?? string.Empty : string.Empty;
                names[id] = name;
            }

            return name;
        }

        var items = new List<TraceItem>();
        for (var i = 0; i < rows.Count; i++)
        foreach (var rootId in rootIds)
        {
            AL.Services.ReportBuild.Check();
            var row = rows[i];
            var result = repo.Trace(new TraceRequest(rootId, row.HeapUnit ?? heapUnit, row.Rules, maxDepth, row.Conditions.ToList(),
                row.Shares ?? shares, severalProportional, showNotFound, row.LevelKeys, cancelled, row.Upward ?? upward,
                row.Labor ?? labor, row.StopConditions,
                row.StopConditions is null ? (TraceWay?)null : row.Rules.TryGetValue(TraceRuleKey.Root, out var rootWay) ? rootWay : TraceWay.Node,
                currentSubjectId, row.StopAfterTake, row.Formula, row.StopFormula,
                columns.Operands ?? new TraceOperandSettings(columns.Ratios, columns.SpentRatio, columns.ConsumedRatio, columns.SpentGain,
                    columns.ConsumedGain, columns.CostNow, columns.Residual, mainCurrency, columns.StandardPrice),
                row.LaborToTools ?? laborToTools, row.AllDirections ?? allDirections, moment,
                row.ByRelations ? TraceRelations.RolesOf(row.Conditions) : null));
            foreach (var m in result.Messages.Where(m => messages is not null && !messages.Contains(m)))
            {
                AL.Services.ReportBuild.Check();
                messages!.Add(m);
            }


            var finds = result.Finds.Where(f => f.IsFind || showNotFound && f.NotFound is not null).ToList();
            var values = ValuesOf(repo, finds, columns, mainCurrency);
            for (var j = 0; j < finds.Count; j++)
            {
                AL.Services.ReportBuild.Check();
                var f = finds[j];
                var path = row.Levels.Select(l => NodeLevel(l.Key, f, SubjectName)).ToArray();
                // НЕСКОЛЬКО ЗНАЧЕНИЙ УРОВНЯ (партнёры по труду, решение пользователя, 19.10.2026) – по строке на значение, числа узла
                // повторяются в каждой; уровни одного партнёра (Название, Имя…) идут рядом по номеру значения.
                var expanded = ExpandPath(path).ToList();
                for (var n = 0; n < expanded.Count; n++)
                {
                    AL.Services.ReportBuild.Check();
                    var one = expanded[n];
                    var item = new TraceItem { RowIndex = i, RowName = row.Name, Node = f, Path = one, ValueIndex = expanded.Count > 1 ? n : null };
                    foreach (var kv in values[j])
                    {
                        AL.Services.ReportBuild.Check();
                        item.Values[kv.Key] = kv.Value;
                    }

                    items.Add(item);
                }
            }
        }

        return items;
    }

    /// <summary>
    /// ЧИСЛА НАХОДОК ПО ОБЩИМ СТОЛБЦАМ (окно «Данные»): измерители и пользовательские – в доле узла и в выбранных единицах, «Сумма», Ов,
    /// Пв, «Труд». Общие для таблицы уровней и плоского списка (ошибка пользователя, 18.10.2026: в списке были «Число» и «Ед.», а Ов не было).
    /// </summary>
    public static List<Dictionary<string, decimal?>> ValuesOf(IReferenceRepository repo, IReadOnlyList<TraceNode> finds, TraceColumns columns,
        string? mainCurrency)
    {
        if (finds.Count == 0)
            return new();

        DateTime CostMoment(TraceNode f) => columns.CostNow ? AL.Services.AppClock.Now : f.Created;
        var costs = columns.Cost
            ? repo.CostsAtMoments(finds.Select(f => (f.ObjectId, f.ObjRef, InShare(f), CostMoment(f))).ToList(), mainCurrency,
                    columns.Residual)
                .Select((c, j) => columns.InStandard(c, CostMoment(finds[j]))).ToList()
            : null;
        var factorNow = AL.Services.AppClock.Now;
        var amounts = columns.UseFactors
            ? repo.AmountsAtMoments(finds.Select(f => (f.ObjRef, InShare(f), columns.FactorsNow ? factorNow : f.Created)).ToList())
            : null;
        var userValues = columns.User is { Count: > 0 }
            ? repo.GetUserMeasureValues(finds.Select(f => f.ObjectId).Distinct().ToList())
            : null;
        var list = new List<Dictionary<string, decimal?>>();
        for (var j = 0; j < finds.Count; j++)
        {
            AL.Services.ReportBuild.Check();
            var f = finds[j];
            var item = new Dictionary<string, decimal?>();
            var share = amounts is null ? InShare(f) : amounts[j];
            foreach (var m in columns.Measures)
            {
                AL.Services.ReportBuild.Check();
                // При выключенном расчёте коэффициентов отсутствующий у объекта измеритель — пустое поле,
                // а не неизвестный результат. Это позволяет HideZeros скрыть пустые строки и столбцы.
                // Неизвестная доля узла по-прежнему остаётся «?».
                if (!columns.UseFactors && share is { } original && original[m] is null)
                {
                    continue;
                }

                // При включённых коэффициентах либо неизвестной доле отсутствующее значение остаётся «?».
                item[m.Short] = share is { } s && s[m] is decimal d ? columns.InUnit(m, d) : null;
            }

            // Пользовательские измерители: число объекта × доля узла, в выбранной единице; нет числа или доли – «?».
            foreach (var (m, ratio) in columns.User ?? Array.Empty<(Measure, decimal)>())
            {
                item[m.Field] = f.Share is double k && userValues is not null && userValues.TryGetValue(f.ObjectId, out var byKey)
                                && byKey.TryGetValue(m.Column, out var v)
                    ? (decimal)v * (decimal)k / ratio
                    : null;
            }

            if (costs is not null)
            {
                item[TraceColumns.SumColumn] = f.Share is null ? null : costs[j];
            }

            // ТРУД УЗЛА (Пв − Ов) И ЕГО НАКОПИТЕЛИ – в доле узла, в выбранных единицах времени (14.10.2026); доля неизвестна – «?» (22.10.2026).
            // ТРУДОВЫЕ СВЯЗИ И «БРАТЬ ДОЛЮ» – часть, пришедшая от выбранного объекта (25.10.2026; TraceNode.SpentShown).
            {
                if (columns.Spent)
                {
                    item[TraceColumns.SpentColumn] = f.SpentShown(columns.SpentGain) is double sv ? (decimal)sv / columns.SpentRatio : null;
                }

                if (columns.Consumed)
                {
                    item[TraceColumns.ConsumedColumn] = f.ConsumedShown(columns.ConsumedGain) is double cv ? (decimal)cv / columns.ConsumedRatio : null;
                }

                if (columns.Labor)
                {
                    item[TraceColumns.LaborColumn] = f.WorkShown is double wv ? columns.InUnit(AL.Data.Measures.Time, (decimal)wv) : null;
                }
            }

            if (columns.Names)
            {
                item[TraceColumns.NamesColumn] = 1m;   // метка: строка считает различные названия (TraceSetupViewModel.Total)
            }

            list.Add(item);
        }

        return list;
    }

    /// <summary>
    /// Величины узла в доле корня; доля неизвестна – null. БЕЗ ОКРУГЛЕНИЯ (сверка, тест 242): Amounts.Scale округляет до точности
    /// измерителя, у количества – до целого, и ⅔ доски становились доской; доля бывает дробной (решение пользователя, 17.09.2026).
    /// </summary>
    public static Amounts? InShare(TraceNode n)
    {
        if (n.Share is not double k)
        {
            return null;
        }

        var a = Amounts.Empty;
        foreach (var m in Measures.All)
        {
            AL.Services.ReportBuild.Check();
            if (n.Own[m] is decimal d)
            {
                a = a.With(m, d * (decimal)k);
            }
        }

        return a;
    }

    /// <summary>Путь уровней со склеенными значениями (CharacteristicKey.ValueSeparator) – путями по одному значению.</summary>
    public static IEnumerable<string[]> ExpandPath(string[] path)
    {
        var parts = path.Select(CharacteristicKey.SplitValues).ToArray();
        var count = parts.Length == 0 ? 1 : parts.Max(p => p.Length);
        for (var k = 0; k < count; k++)
        {
            AL.Services.ReportBuild.Check();
            yield return parts.Select(p => p.Length == 1 ? p[0] : k < p.Length ? p[k] : string.Empty).ToArray();
        }
    }

    /// <summary>Значение уровня у находки (узла).</summary>
    public static string NodeLevel(string key, TraceNode f, Func<int, string> subjectName) => key switch
    {
        "Источник" => f.Boundary == LinkBoundary.Received && f.SenderId > 0 ? subjectName(f.SenderId) : f.Name,
        "Начало ветви" => LinkWords.Start(f.Boundary),
        "Орудие" => string.Empty,
        _ => TraceSetupViewModel.LevelValue(key, f),
    };
}
