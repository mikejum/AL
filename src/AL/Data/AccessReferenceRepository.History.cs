using System.Data;
using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// ИСТОРИЯ ОБЪЕКТА, ВЛОЖЕННОСТЬ И ВЕЩЕСТВЕННЫЙ СОСТАВ.
///
/// Часть общего класса доступа к базе: файл AccessReferenceRepository.cs разросся до
/// пятнадцати тысяч строк, и разбирать в нём что-либо стало нельзя. Деление ПО СМЫСЛУ,
/// а не по размеру: в одной части — одно дело.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    public IReadOnlyList<int> GetSurvivingDescendants(int objectId)
    {
        const string TblObjects = "Объекты";

        // Предохранитель от зацикливания на битых данных: обход и так ограничен
        // множеством посещённых, но глубину лучше иметь конечную.
        const int MaxSteps = 10000;

        var result = new List<int>();
        using var conn = OpenConnection();

        var visited = new HashSet<int>();

        // Вместе с объектом несём МНОЖИТЕЛЬ — какая доля исходной массы досталась этой
        // ветви. null означает «долю посчитать не удалось» (где-то по пути не заполнена
        // масса): такие части покажутся с вопросительным знаком, но соседние ветви, где
        // масса известна, посчитаются как обычно.
        var queue = new Queue<int>();
        queue.Enqueue(objectId);
        visited.Add(objectId);

        var steps = 0;
        while (queue.Count > 0 && steps++ < MaxSteps)
        {
            var id = queue.Dequeue();

            bool present;
            int objRef;
            using (var cmd = new OleDbCommand(
                $"SELECT [Дата выбытия], [Объект] FROM {Q(TblObjects)} WHERE [ID] = ?", conn))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
                using var r = cmd.ExecuteReader();
                if (!r.Read())
                {
                    continue;
                }

                present = r["Дата выбытия"] is null or DBNull;
                objRef = r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]);
            }

            // В наличии — дальше идти некуда: объект ещё не израсходован, это лист.
            if (present)
            {
                if (!result.Contains(id))
                {
                    result.Add(id);
                }

                continue;
            }

            // Объект выбыл — значит, его израсходовала какая-то операция; её приход
            // и есть его потомки.
            var link = FindPhaseOperation(conn, id, expense: true);
            if (link.OperationId == 0)
            {
                continue;
            }

            foreach (var child in RelatedByOperation(conn, id, objRef, link.OperationId, link.Number, forward: true))
            {
                if (child != id && visited.Add(child))
                {
                    queue.Enqueue(child);
                }
            }
        }

        return result;
    }

    public DateTime? GetLatestArrival(IReadOnlyList<int> objectIds)
    {
        const string TblObjects = "Объекты";

        if (objectIds is null || objectIds.Count == 0)
        {
            return null;
        }

        var idList = string.Join(",", objectIds);
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand(
            $"SELECT MAX([Дата создания]) FROM {Q(TblObjects)} WHERE [ID] IN ({idList})", conn);
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? null : Convert.ToDateTime(v);
    }

    public DateTime? GetLatestArrivalRegistration(IReadOnlyList<int> objectIds, bool plannedOnly = false)
    {
        if (objectIds.Count == 0) return null;
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand(
            "SELECT MAX(b.[Дата регистрации]) FROM ((([Группы] AS g "
            + "INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) "
            + "INNER JOIN [Операции] AS op ON f.[Операция] = op.[ID]) "
            + "INNER JOIN [Операционные блоки] AS b ON op.[Блок] = b.[ID]) "
            + "INNER JOIN [Объекты] AS o ON g.[Объект] = o.[ID] "
            + $"WHERE f.[Расход] = False AND o.[ID] IN ({string.Join(",", objectIds)})"
            + (plannedOnly ? " AND o.[Плановый] = True" : ""), conn);
        var value = cmd.ExecuteScalar();
        return value is null or DBNull ? null : Convert.ToDateTime(value);
    }

    public ObjectHistoryItem? GetComposition(int objectId, int maxDepth = 12, bool? singleUnit = null)
    {
        using var memo = ReadMemo();   // смотровое чтение: свойства названий и справочное – раз (07.10.2026)
        using var conn = OpenConnection();

        // По умолчанию состав выбранного объекта целиком. Одна штука — только по явному запросу.
        var startId = singleUnit == true
            ? SingleUnitOf(conn, null, objectId).Id
            : objectId;

        // СОСТАВ – ПО КЛАССИФИКАТОРУ СВЯЗЕЙ (решение пользователя, 12.10.2026; см. BuildCompositionTree): правила обрыва
        // задают типы связей.
        var tree = BuildCompositionTree(conn, startId, maxDepth);

        // ШТУКА — ПОД НАЗВАНИЕМ КУЧИ (тест пользователя № 25, 14.09.2026). Исток штуки может носить
        // прежнее название (куча «Объект 5» сложена из переименованных «1-2» и «3-4»), и окно
        // называлось «Составные части: Объект 1-2», хотя смотрят объект 5. Смотрят штуку объекта 5 —
        // она «Объект 5», 1 шт.; номер узла (по нему ищутся части) остаётся штукиным.
        return tree is not null && startId != objectId && ReadHistoryObject(conn, objectId) is { } heap
            ? tree with { Name = heap.Name, Quantity = 1, Values = tree.Amounts.With(Measures.Qty, 1) }
            : tree;
    }

    private ObjectHistoryItem? BuildHistory(OleDbConnection conn, int objectId, bool forward,
        int depthLeft, HashSet<int> path, bool isChange, int[] budget)
    {
        if (budget[0] <= 0)
        {
            return null;
        }

        budget[0]--;

        // НАБОР ТЕКУЩЕЙ ВЕТВИ, А НЕ ВСЕГО ОБХОДА. Общий набор молча вырезал вторую ветвь
        // «ромба»: слиток разрезан на две части, части сплавлены обратно — у первой части
        // предок нарисован, у второй предков «нет вовсе».
        if (!path.Add(objectId))
        {
            return null;
        }

        try
        {
            return BuildHistoryCore(conn, objectId, forward, depthLeft, path, isChange, budget);
        }
        finally
        {
            path.Remove(objectId);
        }
    }

    /// <summary>
    /// «ИСТОРИЯ ОБЪЕКТА» – события как есть, назад (из чего получен) либо вперёд (что из него получилось). Связи – по фазам
    /// операции (<see cref="RelatedByOperation"/>). Режима «состав» у этого обхода больше нет: дерево состава строит
    /// классификатор связей (BuildCompositionTree, 12.10.2026), и прежние структурные ветки («Наследует», партии, обрыв на
    /// резке составного, схлопывание узлов-изменений, строка вопросов) удалены как мёртвый код.
    /// </summary>
    private ObjectHistoryItem? BuildHistoryCore(OleDbConnection conn, int objectId, bool forward,
        int depthLeft, HashSet<int> path, bool isChange, int[] budget)
    {
        var info = ReadHistoryObject(conn, objectId);
        if (info is null)
        {
            return null;
        }

        var (name, editDate, objRef, composite, complex, planned, subject, qty, mass, sum,
            obligation, departed, work, reserved, values, _) = info.Value;

        // Номер операции показывается тот, которой объект получен.
        var created = FindPhaseOperation(conn, objectId, expense: false);
        var children = new List<ObjectHistoryItem>();

        if (depthLeft > 0)
        {
            // Куда смотреть за связями: назад — в расход создавшей операции, вперёд — в приход
            // операции, которая объект израсходовала.
            var link = forward ? FindPhaseOperation(conn, objectId, expense: true) : created;
            if (link.OperationId != 0)
            {
                // ТОТ ЖЕ ОБЪЕКТ, А НЕ ЕГО ЧАСТЬ — узел-изменение: глубины не тратит («Изменить», передачи, учёт
                // труда; см. PassThroughOperations). Объект, двенадцать раз переданный, иначе исчерпывал бы глубину,
                // не показав ни одного предка. В «Истории» узел-изменение – строка: передача – этап существования.
                var childIsChange = PassThroughOperations.Contains(link.Number);
                foreach (var id in RelatedByOperation(conn, objectId, objRef, link.OperationId, link.Number, forward))
                {
                    if (id == objectId)
                    {
                        continue;
                    }

                    var child = BuildHistory(conn, id, forward, childIsChange ? depthLeft : depthLeft - 1, path,
                        childIsChange, budget);
                    if (child is not null && children.All(c => c.ObjectId != child.ObjectId))
                    {
                        children.Add(child);
                    }
                }
            }
        }

        // ⚠️ СТОРОНА СМОТРЯЩЕГО — ТО ЖЕ ПРАВИЛО, ЧТО В СПИСКЕ ОПЕРАЦИЙ. Передача-получение в
        // базе записана ОДНОЙ операцией (номер 11), а имён у неё два. Здесь операция найдена по
        // ПРИХОДНОЙ фазе — значит, вещь к нам пришла, и читаться запись должна «Получение».
        // Исключение одно: отрицательный плановый объект в приходе есть ОБЯЗАТЕЛЬСТВО отдать,
        // то есть будущая передача, — его имя остаётся «Передача».
        var shownNumber = created.Number;
        if (AL.Services.OperationVerbs.IsTransfer(shownNumber)
            && !(planned && values.AnyNegative))
        {
            shownNumber = AL.Services.OperationVerbs.Mirror(shownNumber);
        }

        return new ObjectHistoryItem(objectId, name, editDate, shownNumber,
            composite, complex, planned, subject, isChange, qty, mass, sum,
            created.Creation == 1, created.Creation, children, obligation,
            departed,
            // ВЕТВЬ ОБРЕЗАНА ГЛУБИНОЙ — не то же, что «предков больше нет». «Добавить» (1) исключено: у
            // добавленного объекта предков нет по определению.
            depthLeft <= 0 && created.Number is > 0 and not 1,
            work,
            reserved,
            Values: values);
    }

    /// <summary>
    /// Поддерево в доле <paramref name="share"/> — части отделённой доли кучи (дерево состава,
    /// BuildCompositionTree). Количество штучных частей — целое: у одинаковых штук кучи оно делится нацело.
    /// </summary>
    private static ObjectHistoryItem Scaled(ObjectHistoryItem item, double share)
        => item with
        {
            Quantity = item.Quantity is int q ? (int)Math.Round(q * share, MidpointRounding.AwayFromZero) : null,
            Mass = item.Mass is double m ? Math.Round(m * share, 4, MidpointRounding.AwayFromZero) : null,
            Sum = item.Sum is decimal s ? Math.Round(s * (decimal)share, 2, MidpointRounding.AwayFromZero) : null,
            WorkTime = item.WorkTime is double w ? w * share : null,
            // Все измерители в той же доле (этап 6 «новых измерителей», 02.10.2026).
            Values = item.Amounts.Scale((decimal)share),
            Children = item.Children.Select(c => Scaled(c, share)).ToList()
        };

    /// <summary>Данные объекта для строки истории.</summary>
    /// <summary>
    /// Строка объекта для дерева истории/вложенности. ОДНИМ ЗАПРОСОМ, с названиями обоих
    /// справочников: прежде их дочитывали двумя отдельными запросами при ОТКРЫТОМ читателе, и
    /// на дерево в двести узлов это давало четыреста лишних обращений к базе (по трети секунды
    /// каждое). Соединения ЛЕВЫЕ: осиротевшая ссылка справочника не должна уносить весь узел —
    /// прежде такой объект вовсе исчезал из дерева, вместе со своим поддеревом.
    /// </summary>
    private static (string Name, DateTime EditDate, int ObjRef, bool Composite, bool Complex,
        bool Planned, string Subject, int? Quantity, double? Mass, decimal? Sum, bool Obligation,
        DateTime? Departed, double? Work, bool Reserved, Amounts Values, int? Inherits)?
        ReadHistoryObject(OleDbConnection conn, int objectId)
        => ScopeRow("hist", objectId, () => ReadHistoryObjectCore(conn, objectId));

    private static (string Name, DateTime EditDate, int ObjRef, bool Composite, bool Complex,
        bool Planned, string Subject, int? Quantity, double? Mass, decimal? Sum, bool Obligation,
        DateTime? Departed, double? Work, bool Reserved, Amounts Values, int? Inherits)?
        ReadHistoryObjectCore(OleDbConnection conn, int objectId)
    {
        using var cmd = new OleDbCommand(HistorySelectSql(string.Empty) + "WHERE o.[ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;

        using var r = cmd.ExecuteReader();
        return r.Read() ? HistoryOf(r) : null;
    }

    /// <summary>
    /// Выборка строки объекта для дерева (без WHERE); <paramref name="extra"/> – дополнительные столбцы перед FROM (пачечное чтение
    /// «Трассировки», 20.10.2026: тот же разбор строки, что у одного объекта).
    /// </summary>
    private static string HistorySelectSql(string extra)
        =>
            // Составность и вещественность — по эталону названия (снятие чтений из «Объектов»).
            $"SELECT {extra}o.[Дата создания], o.[Объект], so.[{ObjectTraits.Structure}] AS TrS, " +
            $"so.[{ObjectTraits.Matter}] AS TrM, o.[Плановый], " +
            "o.[Субъект], " + Measures.ColumnsSql("o") + ", o.[Контрагент], o.[Дата выбытия], " +
            $"o.[{ObjectReserve.Column}] AS Rsv, " +
            $"o.[{WorkTimeRule.Column}] AS Wk, " +
            // «Наследует» – тем же чтением (07.10.2026): прежде отдельный запрос на узел.
            "o.[Наследует] AS Inh, " +
            "so.[Название] AS ObjName, ss.[Имя] AS SubjName " +
            "FROM (([Объекты] AS o " +
            "LEFT JOIN [Справочник объектов] AS so ON o.[Объект] = so.[ID]) " +
            "LEFT JOIN [Справочник субъектов] AS ss ON o.[Субъект] = ss.[ID]) ";

    /// <summary>Разбор строки выборки <see cref="HistorySelectSql"/>.</summary>
    private static (string Name, DateTime EditDate, int ObjRef, bool Composite, bool Complex,
        bool Planned, string Subject, int? Quantity, double? Mass, decimal? Sum, bool Obligation,
        DateTime? Departed, double? Work, bool Reserved, Amounts Values, int? Inherits)
        HistoryOf(System.Data.IDataRecord r)
    {
        var objRef = r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]);

        var result = (
            Name: r["ObjName"] is null or DBNull ? string.Empty : r["ObjName"].ToString() ?? string.Empty,
            EditDate: r["Дата создания"] is DateTime d ? d : DateTime.MinValue,
            ObjRef: objRef,
            Composite: ObjectTraits.IsYes(r["TrS"]),
            Complex: ObjectTraits.IsYes(r["TrM"]),
            Planned: r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]),
            Subject: r["SubjName"] is null or DBNull ? string.Empty : r["SubjName"].ToString() ?? string.Empty,
            Quantity: r["Количество"] is null or DBNull ? (int?)null : Convert.ToInt32(r["Количество"]),
            Mass: r["Масса"] is null or DBNull ? (double?)null : Convert.ToDouble(r["Масса"]),
            Sum: r["Сумма"] is null or DBNull ? (decimal?)null : Convert.ToDecimal(r["Сумма"]),
            // ОБЯЗАТЕЛЬСТВО — плановый объект С КОНТРАГЕНТОМ.
            Obligation: r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"])
                && r["Контрагент"] is not (null or DBNull) && Convert.ToInt32(r["Контрагент"]) != 0,
            // ВЫБЫТИЕ. Живой объект — тот, у кого оно пусто; по дереву это было не видно ничем,
            // и на пункт операции летели объекты, которых давно нет.
            Departed: r["Дата выбытия"] is DateTime dep ? dep : (DateTime?)null,
            // РАБОЧЕЕ ВРЕМЯ — для столбца «Рв» в деревьях и таблицах истории/вложенности.
            Work: r["Wk"] is null or DBNull ? (double?)null : Convert.ToDouble(r["Wk"]),
            // РЕЗЕРВ — для столбца «Рз» там же (решение пользователя, 12.09.2026).
            Reserved: ObjectReserve.IsReserved(r["Rsv"]),
            // ВСЕ ИЗМЕРИТЕЛИ (этап 6 «новых измерителей», 02.10.2026).
            Values: Amounts.Read(r),
            Inherits: r["Inh"] is null or DBNull || Convert.ToInt32(r["Inh"]) <= 0 ? (int?)null : Convert.ToInt32(r["Inh"]));

        return result;
    }

    /// <summary>Название записи справочника по ID (пусто, если нет).</summary>
    private static string ReadCatalogName(OleDbConnection conn, string table, int id)
    {
        if (id == 0)
        {
            return string.Empty;
        }

        var column = table == "Справочник субъектов" ? "Имя" : "Название";
        using var cmd = new OleDbCommand($"SELECT [{column}] FROM [{table}] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = id;

        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? string.Empty : v.ToString() ?? string.Empty;
    }

    /// <summary>Субъект объекта — для сопоставления при актуализации (см. RelatedByOperation).</summary>
    private static int ReadSubjectOf(OleDbConnection conn, int objectId)
    {
        using var cmd = new OleDbCommand("SELECT [Субъект] FROM [Объекты] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;

        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? 0 : Convert.ToInt32(v);
    }

    private static int ReadObjectRef(OleDbConnection conn, int objectId)
    {
        using var cmd = new OleDbCommand("SELECT [Объект] FROM [Объекты] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;

        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? 0 : Convert.ToInt32(v);
    }

    /// <summary>Плановый ли объект (для сопоставления преемственности: факт↔факт, план↔план).</summary>
    private static bool ReadPlanned(OleDbConnection conn, int objectId)
    {
        using var cmd = new OleDbCommand("SELECT [Плановый] FROM [Объекты] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;

        var v = cmd.ExecuteScalar();
        return v is not (null or DBNull) && Convert.ToBoolean(v);
    }

    /// <summary>Ссылка справочника объекта («Объект»); 0 — не прочиталось.</summary>
    private static int ReadCatalogRef(OleDbConnection conn, OleDbTransaction? tx, int objectId)
    {
        try
        {
            using var cmd = new OleDbCommand("SELECT [Объект] FROM [Объекты] WHERE [ID] = ?", conn, tx);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
            var v = cmd.ExecuteScalar();
            return v is null or DBNull ? 0 : Convert.ToInt32(v);
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>«Наследует» объекта (ссылка на его прежнее «я») либо null, если пусто.</summary>
    private static int? ReadInherits(OleDbConnection conn, int objectId)
        => ScopeRead("inherits", objectId.ToString(), null, () => ReadInheritsCore(conn, objectId));

    private static int? ReadInheritsCore(OleDbConnection conn, int objectId)
    {
        try
        {
            using var cmd = new OleDbCommand("SELECT [Наследует] FROM [Объекты] WHERE [ID] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
            var v = cmd.ExecuteScalar();
            if (v is null or DBNull)
            {
                return null;
            }

            var id = Convert.ToInt32(v);
            return id > 0 ? id : null;
        }
        catch
        {
            return null; // столбца ещё нет (старая база) — как будто не наследует
        }
    }

    private static (int OperationId, int Number, int Creation) FindPhaseOperation(OleDbConnection conn,
        int objectId, bool expense)
        => ScopeRead("phaseop", $"{objectId}:{expense}", null, () => FindPhaseOperationCore(conn, objectId, expense));

    private static (int OperationId, int Number, int Creation) FindPhaseOperationCore(OleDbConnection conn,
        int objectId, bool expense)
    {
        // ОДНИМ ЗАПРОСОМ (ускорение, 07.10.2026): фаза и номер её операции прежде читались двумя запросами на каждый узел
        // обхода. Берётся первая строка порядка – как и прежде.
        using var cmd = new OleDbCommand(
            // ПРИХОД — ПЕРВЫЙ, РАСХОД — ПОСЛЕДНИЙ. Приходная фаза у объекта одна (сортировка
            // по возрастанию берёт исходную создающую операцию, а не приход от «Отменить»).
            // А расходных фаз может быть НЕСКОЛЬКО: «Отменить» оживляет объект сырым UPDATE,
            // и его расходуют заново. Прежде брался самый ранний расход — дерево «Потомки»
            // показывало ОТМЕНЁННОЕ будущее, а настоящих потомков не показывало вовсе.
            "SELECT TOP 1 ph.[Операция] AS Op, op.[Номер операции] AS Num, op.[Создание] AS Cr " +
            "FROM ([Фаза] AS ph INNER JOIN [Группы] AS gr ON gr.[Фаза] = ph.[ID]) " +
            "LEFT JOIN [Операции] AS op ON ph.[Операция] = op.[ID] " +
            "WHERE gr.[Объект] = ? AND ph.[Расход] = ? " +
            (expense ? "ORDER BY ph.[ID] DESC" : "ORDER BY ph.[ID]"), conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        cmd.Parameters.Add("?", OleDbType.Boolean).Value = expense;

        using var r = cmd.ExecuteReader();
        if (!r.Read() || r["Op"] is null or DBNull)
        {
            return (0, 0, 0);
        }

        var opId = Convert.ToInt32(r["Op"]);
        if (opId == 0)
        {
            return (0, 0, 0);
        }

        var number = r["Num"] is null or DBNull ? 0 : Convert.ToInt32(r["Num"]);
        var creation = r["Cr"] is null or DBNull ? 0 : Convert.ToInt32(r["Cr"]);
        return (opId, number, creation);
    }

    /// <summary>
    /// ВЕЩЕСТВЕННЫЙ СОСТАВ сложного объекта: из каких **простых элементарных** объектов
    /// он в конечном счёте состоит.
    ///
    /// Вещественность образуется плавкой: сплавили железо и медь — получили сплав железа
    /// и меди. Что происходило с медью и железом раньше, значения не имеет, поэтому
    /// поиск идёт ВНИЗ и останавливается на первом простом элементарном объекте — он и
    /// есть вещественная часть.
    ///
    /// Правило спуска одно на все случаи: объект, который сам не простой элементарный,
    /// заменяется тем, из чего он получен, — расходом создавшей его операции. Этим
    /// одинаково разбираются плавка, соединение и авто-соединение, составной объект,
    /// разрезание, изменение, актуализация и обмен (при обмене поиск сам уходит в учёт
    /// другого субъекта — расход обменной операции лежит там).
    ///
    /// ОПИРАТЬСЯ НА «Сложный» У СОСТАВНОГО ОБЪЕКТА НЕЛЬЗЯ: у него этот признак означает
    /// лишь «внутри есть хотя бы один сложный». Поэтому условие остановки — «не сложный
    /// И не составной», а не одно из двух.
    ///
    /// СТРОИТСЯ ДЕРЕВО, а список получается схлопыванием его листьев — это один поиск в
    /// двух видах, а не два разных. В дереве медь может встретиться в нескольких местах,
    /// в списке она одна: там сложены количества и массы.
    ///
    /// КОЛИЧЕСТВО теряется на разделении (разрезать, разобрать, разложить): доля
    /// исходного количества, доставшаяся ветви, из базы не выводится. Встретив такую
    /// операцию, помечаем ответ и не показываем количество вовсе — лучше молчать, чем
    /// показать неверное.
    ///
    /// МАССА считается множителем по пути: источник ОДИН — наш объект есть его доля,
    /// множитель умножается на отношение масс; источников НЕСКОЛЬКО — масса частей равна
    /// массе целого, множитель не меняется. Ноль — законное значение; вопрос (null)
    /// остаётся только там, где массу не удалось установить вовсе.
    /// </summary>
    public MaterialComposition GetMaterialComposition(int objectId, bool? singleUnit = null)
    {
        using var memo = ReadMemo();   // смотровое чтение: свойства названий и справочное – раз (07.10.2026)
        using var conn = OpenConnection();

        // Операции получают состав выбранного объекта целиком; старый параметр системы не применяется.
        var start = singleUnit == true
            ? SingleUnitOf(conn, null, objectId)
            : (Id: objectId, Share: (double?)1.0, CountsKnown: true);

        var result = Compose(conn, new[] { (start.Id, start.Share) }, start.CountsKnown);

        // Штука — под названием кучи (см. GetComposition): исток мог носить прежнее название.
        return result.Tree is { } tree && start.Id != objectId && ReadHistoryObject(conn, objectId) is { } heap
            ? result with { Tree = tree with { Name = heap.Name } }
            : result;
    }

    /// <summary>
    /// ВЕЩЕСТВЕННЫЙ СОСТАВ ВЗЯТЫХ ШТУК — тех, что уйдут из кучи по методу выбытия
    /// (просьба 10.09.2026). Нужен операциям: раскладывают не «долю кучи», а конкретные штуки,
    /// и вещество у них своё. <paramref name="units"/> — сколько штук берут; целая куча (либо
    /// не куча вовсе) считается как обычно.
    ///
    /// Партий нет — куча однородна, и взятое есть её доля (числа частей тогда не целые).
    /// Дерево в ответе — по первой из взятых штук: списку веществ оно не нужно, а окну
    /// разложения дерево и не показывается.
    /// </summary>
    public MaterialComposition GetMaterialCompositionOfUnits(int objectId, int units)
    {
        using var conn = OpenConnection();

        var qty = Math.Abs(QuantityOf(conn, null, objectId));
        if (units <= 0 || qty <= 1 || units >= qty)
        {
            return Compose(conn, new[] { (objectId, (double?)1.0) }, countsKnown: true);
        }

        var lots = InWriteOffOrder(LotsOf(conn, null, objectId, out _))
            .Where(l => l.Origin > 0 && l.Origin != objectId)
            .ToList();

        if (lots.Count == 0)
        {
            // Однородная куча: штуки одинаковы, взятое — доля целого по массе.
            return Compose(conn, new[] { (objectId, (double?)((double)units / qty)) }, countsKnown: false);
        }

        var roots = new List<(int Id, double? Share)>();
        var countsKnown = true;
        var need = units;
        foreach (var lot in lots)
        {
            if (need <= 0)
            {
                break;
            }

            var lotUnits = Math.Max(1, (int)Math.Round((double)lot.Value, MidpointRounding.AwayFromZero));
            var take = Math.Min(need, lotUnits);
            need -= take;

            // Доля ИСТОКА: сколько его штук уходит к нам. Исток сам был кучей — берём его долю,
            // и целыми числами части в ней уже не выражаются.
            var originQty = Math.Abs(QuantityOf(conn, null, lot.Origin));
            if (originQty > 1)
            {
                countsKnown = false;
                roots.Add((lot.Origin, take / (double)originQty));
            }
            else
            {
                roots.Add((lot.Origin, 1.0));
            }
        }

        return Compose(conn, roots, countsKnown);
    }

    /// <summary>
    /// Общий обход вещественности: спуск от каждого корня со своим множителем массы, листья
    /// складываются в один перечень. Корней несколько, когда состав считается по нескольким
    /// взятым штукам (см. GetMaterialCompositionOfUnits).
    /// </summary>
    private MaterialComposition Compose(OleDbConnection conn,
        IReadOnlyList<(int Id, double? Share)> roots, bool countsKnown)
    {
        const int MaxDepth = 40;

        var quantityKnown = countsKnown;
        // СОСТАВ ИЗВЕСТЕН ПОЛНОСТЬЮ (решение пользователя, 17.09.2026): false, если ветвь
        // сложного объекта оборвалась, не дойдя до веществ, — объект просто добавлен, связь
        // сорвана отменой либо кончилась глубина обхода.
        var complete = true;
        var leaves = new Dictionary<int, MaterialPart>();   // ключ — запись справочника
        var scaledQty = new Dictionary<int, double>();      // количество листа в доле корня (до округления)
        var unscaledQty = new HashSet<int>();               // хоть одно вхождение без доли – количество как есть

        // Путь нужен для защиты от зацикливания: помним объекты ТЕКУЩЕЙ ветви, а не все
        // посещённые. Один и тот же объект законно встречается в разных ветвях, и общий
        // набор посещённых обрезал бы дерево.
        var path = new HashSet<int>();

        // КОЭФФИЦИЕНТЫ ПЕРЕВОДА ДЛЯ ШТУЧНЫХ ВЕЩЕСТВ (решение пользователя, 17.09.2026, тест 65):
        // современные – на текущий момент, исторические – на момент сплавления; выбор – тот же, что
        // «Считать коэффициенты перевода» в «Параметрах системы» (прежде – в настройке отчёта,
        // перенесено 19.09.2026). Считаются всегда. Кэш – по моменту.
        var factorsAtEnd = AL.Services.UserSettings.Current.FactorAtPeriodEnd;
        var factorCache = new Dictionary<DateTime, Dictionary<int, FactorValues>>();
        // Множитель «собственная величина → масса» названия на момент (этап 4: не только у штучного).
        double? ToMassAt(int objRef, Measure own, DateTime moment)
        {
            var at = factorsAtEnd ? moment : AL.Services.AppClock.Now;
            if (!factorCache.TryGetValue(at, out var map))
            {
                factorCache[at] = map = LoadFactorContext(conn, at);
            }

            return map.TryGetValue(objRef, out var f) && f.To(own, Measures.Mass) is double m && m > 0d ? m : null;
        }

        // МАССА ЕДИНИЦЫ ИСТОЧНИКА ПЛАВКИ (13.10.2026): с количеством перевод – у ПАРЫ «источник → итог» (вес болта в сплаве), в
        // измерителе итога; не масса – дальше коэффициентом итога в массу. Объём, длина, площадь – коэффициентом источника.
        var pairCache = new Dictionary<DateTime, Dictionary<(int Source, int Result), double>>();
        double? SourceMassAt(int srcRef, Measure own, int resultRef, Amounts resultValues, DateTime moment)
        {
            if (Factors.Between(own, Measures.Mass) is not null)
            {
                return ToMassAt(srcRef, own, moment);
            }

            if (resultValues.FirstNonZero() is not { IsMoney: false } x || Factors.PairBetween(own, x) is null)
            {
                return null;
            }

            var at = factorsAtEnd ? moment : AL.Services.AppClock.Now;
            if (!pairCache.TryGetValue(at, out var pairs))
            {
                pairCache[at] = pairs = LoadPairFactorContext(conn, at);
            }

            if (!pairs.TryGetValue((srcRef, resultRef), out var k) || k <= 0d)
            {
                return null;
            }

            return x == Measures.Mass ? k : ToMassAt(resultRef, x, moment) is double m ? k * m : null;
        }

        // О, Д, П ВЕЩЕСТВА В ДОЛЕ (этап 6 «новых измерителей», 02.10.2026) – для показа рядом с массой.
        // Доля неизвестна – величины нет (окно покажет «?» по формату вещества).
        static Amounts OwnShare(Amounts values, double? k)
        {
            var a = Amounts.Empty;
            foreach (var m in new[] { Measures.Volume, Measures.Length, Measures.Area })
            {
                if (values.Value(m) != 0m && k is double kk && double.IsFinite(kk))
                {
                    a = a.With(m, values.Value(m) * (decimal)kk);
                }
            }

            return a;
        }

        // Сложение двух вхождений одного вещества: одно неизвестное делает неизвестной и сумму.
        static Amounts MergeOwn(Amounts x, Amounts y)
        {
            var a = Amounts.Empty;
            foreach (var m in new[] { Measures.Volume, Measures.Length, Measures.Area })
            {
                if (x[m] is decimal p && y[m] is decimal q)
                {
                    a = a.With(m, p + q);
                }
            }

            return a;
        }

        // effectiveMass – масса узла, переведённая из количества (штучный источник сплава, см. ниже);
        // null – собственная масса объекта.
        MaterialNode? Descend(int id, double? k, int depthLeft, double? effectiveMass = null)
        {
            if (depthLeft <= 0 || !path.Add(id))
            {
                // Дальше не пошли: кончилась глубина обхода либо ветвь замкнулась. Состав
                // неполон — окно скажет об этом строкой-вопросом (решение пользователя, 17.09.2026).
                complete = false;
                return null;
            }

            try
            {
                var info = ReadMaterialObject(conn, id);
                if (info is null)
                {
                    return null;
                }

                var (objRef, name, composite, complex, planned, qty, storedMass, created, subjId, obligation, values) = info.Value;

                // ВЕЩЕСТВЕННЫЙ СОСТАВ СЧИТАЕТСЯ В МАССЕ (решение пользователя; этап 6 «новых измерителей»,
                // 02.10.2026): у объёмного, протяжённого и плоского объекта (ни массы, ни штук) масса –
                // его величина × коэффициент в массу («М↔О» и т. д.); коэффициента нет – масса
                // неизвестна («?»), как у доли, которую установить не удалось.
                var selfMeasure = values.FirstNonZero();
                if (Math.Abs(storedMass) < 1e-9 && qty == 0
                    && values.FirstNonZero(Measures.Volume, Measures.Length, Measures.Area) is { } conserved)
                {
                    storedMass = ToMassAt(objRef, conserved, created) is double toMass
                        ? (double)values.Value(conserved) * toMass
                        : double.NaN;
                }

                var mass = effectiveMass ?? storedMass;

                // Операция, которой объект появился, — для столбцов «№» и «Тип». Нужна и
                // листу: у него дальше не спускаемся, но показать её всё равно надо.
                var origin = FindPhaseOperation(conn, id, expense: false);
                var subject = subjId == 0 ? string.Empty : ReadCatalogName(conn, "Справочник субъектов", subjId);
                // Нулевая собственная масса даёт НОЛЬ независимо от множителя: ноль,
                // умноженный на что угодно, — ноль, даже если долю установить не удалось.
                var own = double.IsNaN(mass) ? null : Math.Abs(mass) < 1e-9
                    ? 0d
                    : k is double kk ? kk * mass : (double?)null;

                // Простой элементарный — лист: он и есть вещественная часть.
                if (!complex && !composite)
                {
                    // КОЛИЧЕСТВО – В ТОЙ ЖЕ ДОЛЕ, ЧТО И МАССА (тест 238 «О6», 12.10.2026): у половины кучи – половина ножек.
                    // Доли складываются до округления (у двух столов по полдоски – одна доска); итог – в конце обхода.
                    var leafQty = qty;
                    if (k is double kq)
                    {
                        scaledQty[objRef] = scaledQty.GetValueOrDefault(objRef) + kq * qty;
                    }
                    else
                    {
                        unscaledQty.Add(objRef);   // доля неизвестна – количество как есть
                    }

                    if (leaves.TryGetValue(objRef, out var had))
                    {
                        leaves[objRef] = had with
                        {
                            Quantity = had.Quantity + leafQty,
                            // Одна неизвестная масса делает неизвестной и сумму.
                            Mass = had.Mass is double a && own is double b ? a + b : null,
                            Own = MergeOwn(had.Own, OwnShare(values, k)),
                            // Второй источник того же вещества → происхождение неоднозначно.
                            SourceId = null
                        };
                    }
                    else
                    {
                        leaves[objRef] = new MaterialPart(objRef, name, leafQty, own,
                            composite, complex, planned, SourceId: id, MeasureCode: selfMeasure?.Code, Own: OwnShare(values, k));
                    }

                    return new MaterialNode(id, name, false, false, planned, own, qty,
                        created, origin.Number, origin.Creation, subject,
                        Array.Empty<MaterialNode>(), obligation, values);
                }

                // ИСТОЧНИКИ И ДОЛИ – ПО КЛАССИФИКАТОРУ СВЯЗЕЙ (решение пользователя, 12.10.2026: «Вещественный состав» – третий
                // потребитель после «Разобрать» и «Составных частей»). Прежде здесь был свой разбор: партии, «Наследует»,
                // фазы, сквозные операции, отдельное правило доли разборки.
                var links = ObjectLinksOf(conn, id);
                var kinds = links.Links.Select(l => l.Kind).Distinct().ToList();

                // Граница (добавлен, получен от чужого, отмена), исполнение плана (план и факт не связаны – правило
                // пользователя), не узнанная связь – вещества сложного или составного объекта не установить.
                if (links.Links.Count == 0 || kinds.Any(x => x is LinkKind.PlanFulfilment or LinkKind.Unknown))
                {
                    complete = false;
                    return new MaterialNode(id, name, composite, complex, planned, own, qty,
                        created, origin.Number, origin.Creation, subject,
                        Array.Empty<MaterialNode>(), obligation, values);
                }

                // ИЗВЛЕЧЕНИЕ («Разложить») – конец поиска, и это не обрыв, а ответ: вещества установила сама операция.
                // Объект – ЛИСТ (обрыв убрал бы его из перечня молча); соседи по приходу – не наши потомки.
                if (kinds.Contains(LinkKind.Extraction))
                {
                    quantityKnown = false;     // количество такого листа – как есть, в долю не пересчитывается
                    unscaledQty.Add(objRef);
                    if (leaves.TryGetValue(objRef, out var was))
                    {
                        leaves[objRef] = was with
                        {
                            Quantity = was.Quantity + qty,
                            Mass = was.Mass is double x && own is double y ? x + y : null,
                            Own = MergeOwn(was.Own, OwnShare(values, k)),
                            // Второй источник того же вещества → происхождение неоднозначно.
                            SourceId = null
                        };
                    }
                    else
                    {
                        leaves[objRef] = new MaterialPart(objRef, name, qty, own,
                            composite, complex, planned, SourceId: id, MeasureCode: selfMeasure?.Code, Own: OwnShare(values, k));
                    }

                    return new MaterialNode(id, name, composite, complex, planned, own, qty,
                        created, origin.Number, origin.Creation, subject,
                        Array.Empty<MaterialNode>(), obligation, values);
                }

                var sources = links.Links.Select(l => l.ParentId).ToList();

                // МНОЖИТЕЛЬ ДЛЯ ПОТОМКА – k × w ПО КАЖДОЙ СВЯЗИ (12.10.2026): один предок – доля w по мере предка (у куска
                // составного – по массе); сборка и соединение – w = 1 (части несут свои величины – решение пользователя,
                // 12.10.2026); штуки кучи – по партиям; ПЛАВКА – ВЕЩЕСТВО РАСПРЕДЕЛЕНО РАВНОМЕРНО, доля пропорциональная
                // (решения пользователя, 17.09.2026 и 12.10.2026; считает классификатор – MeltShare). Неизвестна – «?».
                //
                // МАССА ИСТОЧНИКА ПЛАВКИ БЕЗ МАССЫ (штуки, объём …) – собственная величина × коэффициент в массу: её получает
                // лист-вещество (NaN – коэффициента нет; массу такого источника по решению пользователя должна спрашивать
                // сама операция).
                var childMass = new double?[sources.Count];
                if (sources.Count > 1 && kinds.All(x => x == LinkKind.Melt))
                {
                    for (var i = 0; i < sources.Count; i++)
                    {
                        if (ReadMaterialObject(conn, sources[i]) is not { } src || Math.Abs(src.Mass) > 1e-9)
                        {
                            continue;
                        }

                        var (ownMeasure, ownValue) = src.Qty != 0
                            ? (Measures.Qty, (double)src.Qty)
                            : ReadConservedAmount(conn, sources[i]);
                        childMass[i] = ownMeasure is null
                            ? 0d
                            : SourceMassAt(src.ObjRef, ownMeasure, objRef, values, created) is double toMass ? Math.Abs(ownValue) * toMass : double.NaN;
                    }
                }

                var children = new List<MaterialNode>();
                for (var i = 0; i < sources.Count; i++)
                {
                    var next = k is double kv && links.Links[i].Weight is double w ? kv * w : (double?)null;
                    var child = Descend(sources[i], next, depthLeft - 1, childMass[i]);
                    if (child is not null)
                    {
                        children.Add(child);
                    }
                }

                return new MaterialNode(id, name, composite, complex, planned, own, qty,
                        created, origin.Number, origin.Creation, subject, children, obligation, values);
            }
            finally
            {
                path.Remove(id);
            }
        }

        // ПЕРВЫЙ КОРЕНЬ ДАЁТ ДЕРЕВО, прочие только пополняют перечень листьев: дерево — вид
        // одного объекта, а взятых штук бывает несколько.
        MaterialNode? root = null;
        foreach (var (id, share) in roots)
        {
            var node = Descend(id, share, MaxDepth);
            root ??= node;
        }

        // МАССЫ ЧАСТЕЙ — В ТОТ ЖЕ ФОРМАТ, ЧТО И В БАЗЕ (четыре знака). Прежде состав не
        // округлялся вовсе, а запись при «Разложить» округляла каждое вещество отдельно —
        // и части переставали сходиться с целым: 0,16665 + 0,16665 давало в базе 0,3334
        // при исходных 0,3333.
        // КОЛИЧЕСТВО В ДОЛЕ (12.10.2026): у всех вхождений листа доля известна – сумма долей; целой не вышла – ближайшее
        // целое, и количества ненадёжны.
        foreach (var (leafRef, total) in scaledQty)
        {
            if (unscaledQty.Contains(leafRef) || !leaves.TryGetValue(leafRef, out var leaf))
            {
                continue;
            }

            var rounded = Math.Round(total);
            if (Math.Abs(total - rounded) > 1e-6)
            {
                quantityKnown = false;
            }

            leaves[leafRef] = leaf with { Quantity = (int)rounded };
        }

        var parts = leaves.Values
            .Select(p => p.Mass is double m ? p with { Mass = RoundMass(m) } : p)
            .OrderBy(p => p.Name)
            .ToList();

        return new MaterialComposition(root, parts, quantityKnown, complete);
    }

    /// <summary>
    /// ДОЛЯ ОБЪЕКТА В ЕДИНСТВЕННОМ ИСТОЧНИКЕ — ПО МЕРЕ ИСТОЧНИКА (решение пользователя, 17.09.2026):
    /// весовой делится по массе, штучный — по количеству, денежный — по номиналу. Мера — по ЭТАЛОНУ
    /// названия («Фт»), а не по числам: у штучного сплава бывает и масса (сумма масс частей), и по
    /// числам он сошёл бы за весовой. Формат не известен — по числам. Прежде доля считалась только
    /// по массам, и у штучной кучи без массы выходила нулевой. Меры источника у объекта нет (весь
    /// источник сменил формат, не деление) — объект и есть весь источник; у части при разрезании
    /// или разделении (<paramref name="division"/>) — доля НЕИЗВЕСТНА (null). Общая для «Поставщиков объекта» и
    /// «Вещественного состава».
    /// </summary>
    private static double? ShareInSource(OleDbConnection conn, int objectId, int sourceId, bool division)
    {
        var src = ReadAmounts(conn, sourceId);
        // Мера источника — по эталону; формат не известен — первый ненулевой из нештучных (в хранимых
        // долях), иначе количество.
        var measure = Measures.ByFormat(ReadTraits(conn, null, ReadMaterialObject(conn, sourceId)?.ObjRef ?? 0).Format)
                      ?? Measures.All.FirstOrDefault(m => !m.IsPiece && m.Units(src[m]) > 0)
                      ?? Measures.Qty;

        var self = ReadAmounts(conn, objectId);
        var whole = src.Value(measure);
        var part = self.Value(measure);

        // ДОЛЯ НЕИЗВЕСТНА, А НЕ РАВНА НУЛЮ (решение пользователя, 17.09.2026): у источника нет
        // меры (делить не от чего) либо у части нет меры источника (от весового отрезали штучную
        // часть). Ноль читался бы как «вещества нет».
        return whole <= 0m ? null
            : part > 0m ? (double)(part / whole)
            : division ? null : 1d;
    }

    /// <summary>Числа объекта по модулю (пусто — ноль): доля по мере формата.</summary>
    private static Amounts ReadAmounts(OleDbConnection conn, int objectId)
        => ReadObjectAmounts(conn, null, objectId).Abs().NullsToZero();

    /// <summary>Величины объекта из «Объектов» (нет объекта — пусто).</summary>
    private static Amounts ReadObjectAmounts(OleDbConnection conn, OleDbTransaction? tx, int objectId)
        => ScopeRead("amounts", objectId.ToString(), tx, () => ReadObjectAmountsCore(conn, tx, objectId));

    private static Amounts ReadObjectAmountsCore(OleDbConnection conn, OleDbTransaction? tx, int objectId)
    {
        using var cmd = new OleDbCommand(
            $"SELECT {Measures.ColumnsSql()} FROM [Объекты] WHERE [ID] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        using var r = cmd.ExecuteReader();
        return r.Read() ? Amounts.Read(r) : Amounts.Empty;
    }

    /// <summary>Приходная фаза объекта (0 — её нет): по ней читаются стороны сделки.</summary>
    private static int ReadIncomePhase(OleDbConnection conn, int objectId)
    {
        using var cmd = new OleDbCommand(
            "SELECT TOP 1 ph.[ID] FROM [Фаза] AS ph INNER JOIN [Группы] AS gr ON gr.[Фаза] = ph.[ID] " +
            "WHERE gr.[Объект] = ? AND ph.[Расход] = False ORDER BY ph.[ID]", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? 0 : Convert.ToInt32(v);
    }

    /// <summary>Значение служебного поля фазы (пусто — не записано).</summary>
    private static string? ReadPhaseValue(OleDbConnection conn, int phaseId, int fieldId)
    {
        if (phaseId <= 0 || fieldId <= 0)
        {
            return null;
        }

        using var cmd = new OleDbCommand(
            "SELECT TOP 1 [Значение] FROM [Значения фазы] WHERE [Фаза] = ? AND [Поле] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = phaseId;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = fieldId;
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? null : v.ToString();
    }

    /// <summary>Свойства объекта, нужные обходу вещественного состава.</summary>
    private static (int ObjRef, string Name, bool Composite, bool Complex, bool Planned,
        int Qty, double Mass, DateTime Created, int SubjectId, bool Obligation, Amounts Values)?
        ReadMaterialObject(OleDbConnection conn, int objectId)
        => ScopeRow("material", objectId, () => ReadMaterialObjectCore(conn, objectId));

    private static (int ObjRef, string Name, bool Composite, bool Complex, bool Planned,
        int Qty, double Mass, DateTime Created, int SubjectId, bool Obligation, Amounts Values)?
        ReadMaterialObjectCore(OleDbConnection conn, int objectId)
    {
        using var cmd = new OleDbCommand(
            // Составность и вещественность — по эталону названия (снятие чтений из «Объектов»).
            $"SELECT o.[Объект], so.[{ObjectTraits.Structure}] AS TrS, so.[{ObjectTraits.Matter}] AS TrM, " +
            "o.[Плановый], " + Measures.ColumnsSql("o") + ", " +
            "o.[Дата создания], o.[Субъект], o.[Контрагент], so.[Название] " +
            // ЛЕВОЕ соединение: осиротевшая ссылка справочника прежде уносила весь узел, а
            // с ним и всё его поддерево веществ — молча, без единого признака.
            "FROM [Объекты] AS o LEFT JOIN [Справочник объектов] AS so ON o.[Объект] = so.[ID] " +
            "WHERE o.[ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;

        using var r = cmd.ExecuteReader();
        if (!r.Read())
        {
            return null;
        }

        return (
            r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]),
            r["Название"]?.ToString() ?? string.Empty,
            ObjectTraits.IsYes(r["TrS"]),
            ObjectTraits.IsYes(r["TrM"]),
            r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]),
            r["Количество"] is null or DBNull ? 0 : Convert.ToInt32(r["Количество"]),
            // НЕЗАПОЛНЕННАЯ масса читается как НОЛЬ, а не как «неизвестно». В базе пустое
            // числовое поле и ноль — одно и то же по смыслу: массы у объекта нет.
            // Иначе такой объект давал вопросительный знак вместо законного нуля, да ещё
            // и заражал им всю ветвь ниже.
            r["Масса"] is null or DBNull ? 0d : Convert.ToDouble(r["Масса"]),
            r["Дата создания"] is null or DBNull ? default : Convert.ToDateTime(r["Дата создания"]),
            r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]),
            // ОБЯЗАТЕЛЬСТВО — плановый объект С КОНТРАГЕНТОМ: у него свой значок.
            r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"])
                && r["Контрагент"] is not (null or DBNull) && Convert.ToInt32(r["Контрагент"]) != 0,
            // Все измерители (этап 6 «новых измерителей», 02.10.2026): объём, длина, площадь.
            Amounts.Read(r));
    }

    /// <summary>
    /// Величина объекта в объёме, длине либо площади (первый ненулевой показатель; нет – null):
    /// собственный измеритель источника сплава, у которого нет ни массы, ни количества.
    /// </summary>
    private static (Measure? Measure, double Value) ReadConservedAmount(OleDbConnection conn, int objectId)
    {
        try
        {
            using var cmd = new OleDbCommand($"SELECT {Measures.ColumnsSql()} FROM [Объекты] WHERE [ID] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
            using var r = cmd.ExecuteReader();
            if (r.Read())
            {
                var amounts = Amounts.Read(r);
                if (amounts.FirstNonZero(Measures.Volume, Measures.Length, Measures.Area) is { } own)
                {
                    return (own, (double)amounts.Value(own));
                }
            }
        }
        catch
        {
            // столбцов новых измерителей у базы ещё нет – величины нет
        }

        return (null, 0d);
    }

    /// <summary>Масса объекта или null, если не заполнена. Нужна для долей при спуске.</summary>
    private static double ReadMass(OleDbConnection conn, int objectId)
    {
        using var cmd = new OleDbCommand("SELECT [Масса] FROM [Объекты] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        var v = cmd.ExecuteScalar();

        // Незаполненное поле — это ноль, а не «неизвестно»: см. ReadMaterialObject.
        return v is null or DBNull ? 0d : Convert.ToDouble(v);
    }

    /// <summary>Объекты фазы операции (в порядке записи, без дублей).</summary>
    private static List<int> PhaseObjects(OleDbConnection conn, int operationId, bool expense)
        => PhaseObjectsTx(conn, null, operationId, expense);

    /// <summary>То же внутри транзакции (поиск сборки при «Разобрать» – тем же порядком строк, что дерево).</summary>
    private static List<int> PhaseObjectsTx(OleDbConnection conn, OleDbTransaction? tx, int operationId, bool expense)
        => new(ScopeRead("phase", $"{operationId}:{expense}", tx, () => PhaseObjectsCore(conn, tx, operationId, expense)));   // копия: список правят

    private static List<int> PhaseObjectsCore(OleDbConnection conn, OleDbTransaction? tx, int operationId, bool expense)
    {
        var list = new List<int>();
        using var cmd = new OleDbCommand(
            "SELECT gr.[Объект] AS Obj FROM [Фаза] AS ph " +
            "INNER JOIN [Группы] AS gr ON gr.[Фаза] = ph.[ID] " +
            "WHERE ph.[Операция] = ? AND ph.[Расход] = ? ORDER BY gr.[ID]", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = operationId;
        cmd.Parameters.Add("?", OleDbType.Boolean).Value = expense;

        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (r["Obj"] is null or DBNull)
            {
                continue;
            }

            // ДУБЛИ ОТСЕКАЕМ: строка «Группы» могла задвоиться, а по этому списку идут и
            // позиционные сопоставления (i-й отданный ↔ i-й полученный), и проверка «источник
            // один» в вещественном составе. Задвоение сдвигало бы то и другое.
            var id = Convert.ToInt32(r["Obj"]);
            if (!list.Contains(id))
            {
                list.Add(id);
            }
        }

        return list;
    }

    /// <summary>
    /// Объекты, связанные с данным по ту сторону операции: вперёд (<paramref name="forward"/>
    /// = true) — что из него получилось, назад — из чего он получился.
    ///
    /// Общий для «Истории объекта», «Вложенности» и обхода потомков планового объекта,
    /// поэтому правила сопоставления заданы здесь один раз:
    /// — «Передать»/«Обменять» (11/12): в фазах лежат объекты обеих сторон, пары явно не
    ///   записаны — сопоставляем по записи справочника, иначе притянутся чужие;
    /// — «Отменить» (17): СВЯЗИ НЕТ ВООБЩЕ (см. SeveringOperations);
    /// — «Актуализировать» (10): остаётся ОДНА связь — тот же объект того же разряда у того же
    ///   субъекта (остаток плана, остаток факта). План с фактом не связывается никогда;
    /// — «Изменить» (9) правит объект (может менять и название), поэтому строго построчно.
    /// </summary>
    private static List<int> RelatedByOperation(OleDbConnection conn, int objectId, int objRef,
        int operationId, int operationNumber, bool forward)
    {
        // СВЯЗИ НЕТ ВОВСЕ (см. SeveringOperations): отмена объектов друг в друга не
        // превращает. Проверка стои́т ПЕРВОЙ — читать фазы незачем.
        if (SeveringOperations.Contains(operationNumber))
        {
            return new List<int>();
        }

        var related = PhaseObjects(conn, operationId, expense: !forward);

        // АКТУАЛИЗАЦИЯ (10). Правило пользователя: ни один плановый объект не имеет ничего
        // общего ни с одним фактическим. В одной операции актуализации лежат ШЕСТЬ строк
        // ОДНОГО названия — ±планы и факты ОБЕИХ сторон, — и прежний отбор (название + разряд)
        // вытаскивал чужой объект: вперёд от плана получателя дерево показывало остаток
        // обязательства ОТДАЮЩЕГО, назад от факта получателя — фактический объект отдающего.
        //
        // Оставляем единственную законную связь: ТОТ ЖЕ объект, ТОГО ЖЕ разряда, У ТОГО ЖЕ
        // СУБЪЕКТА — остаток плана при частичной актуализации и остаток факта у отдающего.
        // Всё остальное — другая сущность либо чужое имущество.
        if (operationNumber is 10)
        {
            var subject = ReadSubjectOf(conn, objectId);
            var planned = ReadPlanned(conn, objectId);
            return related
                .Where(id => ReadObjectRef(conn, id) == objRef
                    && ReadPlanned(conn, id) == planned
                    && ReadSubjectOf(conn, id) == subject)
                .ToList();
        }

        // Сделки (все – операция 11: передача, обмен, долг в обе стороны) и
        // резервирование: все они пишут расход и приход одним циклом по одному набору.
        if (AL.Services.OperationVerbs.IsTransfer(operationNumber))
        {
            // ПОСТРОЧНО, КОГДА СПИСКИ СХОДЯТСЯ. Передача пишет расход и приход одним циклом по
            // одному набору, поэтому i-му отданному отвечает i-й полученный — это самое точное
            // соответствие. Оно нужно и когда объект ПЕРЕИМЕНОВАЛИ (передача и обмен это
            // позволяют: по названию пары тогда не найти), и когда одной операцией ушли ДВА
            // одноимённых объекта, а переименовали только один: отбор по названию дал бы
            // чужого. Длины разошлись (обмен: отдали одно, получили другое число объектов) —
            // остаётся прежний отбор по названию справочника.
            var own = PhaseObjects(conn, operationId, expense: forward);
            var position = own.IndexOf(objectId);
            if (own.Count == related.Count && position >= 0)
            {
                related = new List<int> { related[position] };
            }
            else
            {
                var same = related.Where(id => ReadObjectRef(conn, id) == objRef).ToList();
                related = same.Count > 0 ? same : new List<int>();
            }
        }

        // «Изменить» (9) и «Рабочее время» (15) — ПОСТРОЧНО. Обе пишут ОДНУ расходную и ОДНУ
        // приходную фазу на весь список объектов, и без этой ветки каждый источник связался бы
        // с КАЖДЫМ результатом: в состав одного изделия попали бы вещества другого.
        if (OperationLabor.IsRowWise(operationNumber))
        {
            var own = PhaseObjects(conn, operationId, expense: forward);
            var position = own.IndexOf(objectId);

            related = position >= 0 && position < related.Count
                ? new List<int> { related[position] }
                : new List<int>();
        }

        // «РАЗОБРАТЬ» (5) — ПОСТРОЧНО, КОГДА СПИСКИ СХОДЯТСЯ. Заключительная операция разборки
        // пишет ВСЕ изъятые части одним расходом и их же, воссозданные, одним приходом — тем же
        // циклом по одному набору, i-й ↔ i-й. Без этой ветки каждая изъятая часть считалась
        // источником каждой: «Дуб 4» выходил собранным из «Дуба 2», хотя они в базе порознь
        // (замечено пользователем). Служебный шаг «разборка уровня» (тоже 5) пишет один расход
        // и несколько приходов — там списки не сходятся, и все части законно идут от узла.
        if (operationNumber is 5)
        {
            var own = PhaseObjects(conn, operationId, expense: forward);
            var position = own.IndexOf(objectId);
            if (own.Count == related.Count && position >= 0)
            {
                related = new List<int> { related[position] };
            }
        }

        return related;
    }
}
