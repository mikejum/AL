using System.Data.OleDb;
using System.Text.Json;

namespace AL.Data;

/// <summary>
/// ОБРАЗЕЦ ШАБЛОНА И ПОДБОР ИСХОДНЫХ ДЛЯ ПОВТОРА (решения пользователя, 22.10.2026; см. <see cref="TemplateSample"/>).
/// </summary>
public sealed partial class AccessReferenceRepository
{
    private sealed record SelectedPart(int ObjectId, bool Whole, Dictionary<int, decimal?> Values, string? Name);

    private static string SerializeSelectedParts(IReadOnlyList<MergePartInput> parts)
        => JsonSerializer.Serialize(parts.Select(p => new SelectedPart(p.SourceId, p.WholeObject,
            Measures.All.Where(m => p.Taken[m].HasValue).ToDictionary(m => m.Code, m => p.Taken[m]), p.NewName)));

    /// <summary>Прочитать образец шаблона по его операции (нет операции – null).</summary>
    public TemplateSample? GetTemplateSample(int operationId, int? includeServiceOperation = null)
    {
        using var conn = OpenConnection();
        operationId = OriginalOperationId(conn, operationId);
        var blockId = Scalar(conn, "SELECT [Блок] FROM [Операции] WHERE [ID] = ?", operationId);
        if (blockId is not int block)
        {
            return null;
        }

        int action;
        DateTime registered;
        using (var b = new OleDbCommand("SELECT [Действие], [Дата регистрации] FROM [Операционные блоки] WHERE [ID] = ?", conn))
        {
            b.Parameters.AddWithValue("@b", block);
            using var r = b.ExecuteReader();
            if (!r.Read())
            {
                return null;
            }

            action = r[0] is DBNull ? 0 : Convert.ToInt32(r[0]);
            registered = r[1] is DBNull ? DateTime.MinValue : Convert.ToDateTime(r[1]);
        }

        // Операции блока по порядку записи.
        var ops = new List<(int Id, int Number, string? Comment, bool User)>();
        var selected = new Dictionary<int, SelectedPart[]>();
        WorkCorrectionInputs? workInputs = null;
        // Копии после правки текста не являются отдельными движениями. Источники и
        // выбранные доли берём у исходных записей, текст — у их действующих версий.
        using (var c = new OleDbCommand("SELECT [ID], [Номер операции], [Комментарий], [Создание], [Выбранные объекты] FROM [Операции] WHERE [Блок] = ? AND [Номер операции] <> 17 " +
            "AND [ID] NOT IN (SELECT [Актуальность] FROM [Операции] WHERE [Актуальность] IS NOT NULL) ORDER BY [ID]", conn))
        {
            c.Parameters.AddWithValue("@b", block);
            using var r = c.ExecuteReader();
            while (r.Read())
            {
                var id = Convert.ToInt32(r[0]);
                ops.Add((id, r[1] is DBNull ? 0 : Convert.ToInt32(r[1]),
                    r[2] is DBNull ? null : r[2]?.ToString(), r[3] is DBNull || Convert.ToInt32(r[3]) == 0));
                if (r[4] is not string json)
                {
                    continue;
                }

                if (action == DoWorkAction && json.StartsWith('{'))
                {
                    workInputs = JsonSerializer.Deserialize<WorkCorrectionInputs>(json);
                }
                else if (JsonSerializer.Deserialize<SelectedPart[]>(json) is { } parts)
                {
                    selected.Add(id, parts);
                }
            }
        }

        if (ops.Count == 0)
        {
            return null;
        }

        var opIds = string.Join(",", ops.Select(o => o.Id));
        var actualOps = ops.ToDictionary(o => o.Id, o => ResolveActual(conn, null, "Операции", o.Id));

        // Фазы и их объекты (порядок строк «Группы»).
        var phases = new List<(int Id, int Op, bool Expense)>();
        using (var c = new OleDbCommand($"SELECT [ID], [Операция], [Расход] FROM [Фаза] WHERE [Операция] IN ({opIds}) ORDER BY [ID]", conn))
        using (var r = c.ExecuteReader())
        {
            while (r.Read())
            {
                phases.Add((Convert.ToInt32(r[0]), Convert.ToInt32(r[1]), r[2] is not DBNull && Convert.ToBoolean(r[2])));
            }
        }

        var groups = new Dictionary<int, List<int>>();
        if (phases.Count > 0)
        {
            using var c = new OleDbCommand(
                $"SELECT [Фаза], [Объект] FROM [Группы] WHERE [Фаза] IN ({string.Join(",", phases.Select(p => p.Id))}) ORDER BY [ID]", conn);
            using var r = c.ExecuteReader();
            while (r.Read())
            {
                var ph = Convert.ToInt32(r[0]);
                if (!groups.TryGetValue(ph, out var list))
                {
                    groups[ph] = list = new List<int>();
                }

                list.Add(Convert.ToInt32(r[1]));
            }
        }

        List<int> ObjectsOf(int op, bool expense)
            => phases.Where(p => p.Op == op && p.Expense == expense)
                .SelectMany(p => groups.TryGetValue(p.Id, out var l) ? l : new List<int>()).ToList();

        // Свойства операций и фаз.
        var opValues = new Dictionary<int, Dictionary<int, string>>();
        using (var c = new OleDbCommand($"SELECT [Операция], [Поле], [Значение] FROM [Значения операции] WHERE [Операция] IN ({string.Join(",", actualOps.Values)})", conn))
        using (var r = c.ExecuteReader())
        {
            while (r.Read())
            {
                if (r[1] is DBNull)
                {
                    continue;
                }

                var op = Convert.ToInt32(r[0]);
                if (!opValues.TryGetValue(op, out var map))
                {
                    opValues[op] = map = new Dictionary<int, string>();
                }

                map[Convert.ToInt32(r[1])] = r[2] is DBNull ? string.Empty : r[2]?.ToString() ?? string.Empty;
            }
        }

        var actualPhases = phases.ToDictionary(p => p.Id, p => ResolveActual(conn, null, "Фаза", p.Id));
        var phaseValues = new Dictionary<int, List<(int Field, string Name, string Value)>>();
        if (phases.Count > 0)
        {
            using var c = new OleDbCommand(
                "SELECT v.[Фаза], v.[Поле], v.[Значение], pf.[Название поля] FROM [Значения фазы] AS v INNER JOIN [Поля фазы] AS pf "
                + $"ON v.[Поле] = pf.[ID] WHERE v.[Фаза] IN ({string.Join(",", actualPhases.Values)})", conn);
            using var r = c.ExecuteReader();
            while (r.Read())
            {
                var ph = Convert.ToInt32(r[0]);
                if (!phaseValues.TryGetValue(ph, out var list))
                {
                    phaseValues[ph] = list = new List<(int Field, string Name, string Value)>();
                }

                list.Add((Convert.ToInt32(r[1]), r[3] is DBNull ? string.Empty : r[3]?.ToString()?.Trim() ?? string.Empty,
                    r[2] is DBNull ? string.Empty : r[2]?.ToString() ?? string.Empty));
            }
        }

        // Объекты всех фаз блока.
        var allIds = groups.Values.SelectMany(l => l)
            .Concat(selected.Values.SelectMany(parts => parts.Select(p => p.ObjectId))).Distinct().ToList();
        var objects = ReadSampleObjects(conn, allIds);
        // Выбытие очищает/перенаправляет ссылки на месте. Образцу нужен резерв
        // до выполнения блока, а не оставшееся значение у выбывшего объекта.
        using (var c = new OleDbCommand("SELECT [Резерв до операции] FROM [Операционные блоки] WHERE [ID] = ?", conn))
        {
            c.Parameters.AddWithValue("@b", block);
            if (c.ExecuteScalar() is string json && !string.IsNullOrWhiteSpace(json)
                && JsonSerializer.Deserialize<Dictionary<int, int>>(json) is { } before)
            {
                foreach (var (id, key) in before)
                    if (objects.TryGetValue(id, out var obj))
                        objects[id] = obj with { Reserved = key != ObjectReserve.Free };
            }
        }

        IReadOnlyList<TemplateSource>? SelectedSourcesOf(int id)
        {
            if (!selected.TryGetValue(id, out var parts) || parts.Any(p => !objects.ContainsKey(p.ObjectId)))
            {
                return null;
            }

            return parts.Select(p => new TemplateSource(objects[p.ObjectId], p.Whole
                ? objects[p.ObjectId].Amounts
                : Measures.All.Aggregate(Amounts.Empty, (amounts, measure) =>
                    amounts.With(measure, p.Values.GetValueOrDefault(measure.Code))), SelectedName: p.Name)).ToArray();
        }

        var createdIn = new Dictionary<int, (int Op, int Number, int Index, bool User)>();
        var expensedInBlock = new HashSet<int>();
        foreach (var op in ops)
        {
            var inc = ObjectsOf(op.Id, false);
            for (var i = 0; i < inc.Count; i++)
            {
                createdIn.TryAdd(inc[i], (op.Id, op.Number, i, op.User));
            }

            foreach (var e in ObjectsOf(op.Id, true))
            {
                expensedInBlock.Add(e);
            }
        }

        // Шаг назад внутри блока: служебное изъятие части (один исходный) либо построчная операция – та же позиция.
        int? Back(int id)
        {
            if (!createdIn.TryGetValue(id, out var c))
            {
                return null;
            }

            var exp = ObjectsOf(c.Op, true);
            if (OperationLabor.IsRowWise(c.Number))
            {
                return c.Index < exp.Count ? exp[c.Index] : null;
            }

            return exp.Count == 1 ? exp[0] : null;
        }

        int OriginOf(int id)
        {
            var cur = id;
            for (var guard = 0; guard < 200 && createdIn.ContainsKey(cur); guard++)
            {
                if (Back(cur) is not int prev)
                {
                    return -1;   // родилось в блоке не из одного исходного – не исходный
                }

                cur = prev;
            }

            return createdIn.ContainsKey(cur) ? -1 : cur;
        }

        var userOps = ops.Where(o => o.User || o.Number == includeServiceOperation).ToList();
        var sampleOps = new List<TemplateSampleOperation>();
        var originOrder = new List<int>();
        var resultOf = new Dictionary<int, int>();   // исходный → итог той же строки (построчные и «один к одному»)
        foreach (var op in userOps)
        {
            var expense = ObjectsOf(op.Id, true);
            var income = ObjectsOf(op.Id, false);
            for (var i = 0; i < expense.Count; i++)
            {
                var o = OriginOf(expense[i]);
                if (o > 0 && !originOrder.Contains(o))
                {
                    originOrder.Add(o);
                }

                if (o > 0 && (OperationLabor.IsRowWise(op.Number) ? i < income.Count : expense.Count == 1 && income.Count == 1))
                {
                    resultOf.TryAdd(o, OperationLabor.IsRowWise(op.Number) ? income[i] : income[0]);
                }
            }

            var ev = new Dictionary<int, string>();
            var iv = new Dictionary<int, string>();
            int receiver = 0, sender = 0, consumer = 0;
            foreach (var ph in phases.Where(p => p.Op == op.Id))
            {
                foreach (var v in phaseValues.TryGetValue(actualPhases[ph.Id], out var l) ? l : new List<(int Field, string Name, string Value)>())
                {
                    if (DealParty.IsParty(v.Name))
                    {
                        var subject = int.TryParse(v.Value, out var s) ? s : 0;
                        if (DealParty.IsConsumer(v.Name))
                        {
                            consumer = subject;
                        }
                        else if (ph.Expense)
                        {
                            receiver = subject;
                        }
                        else
                        {
                            sender = subject;
                        }

                        continue;
                    }

                    (ph.Expense ? ev : iv)[v.Field] = v.Value;
                }
            }

            var comment = op.Comment;
            if (actualOps[op.Id] != op.Id)
            {
                using var c = new OleDbCommand("SELECT [Комментарий] FROM [Операции] WHERE [ID] = ?", conn);
                c.Parameters.AddWithValue("?", actualOps[op.Id]);
                comment = c.ExecuteScalar() as string;
            }
            sampleOps.Add(new TemplateSampleOperation(op.Id, op.Number, comment,
                opValues.TryGetValue(actualOps[op.Id], out var ov) ? ov : new Dictionary<int, string>(), ev, iv, receiver, sender, consumer,
                expense.Where(objects.ContainsKey).Select(i => objects[i]).ToList(),
                ObjectsOf(op.Id, false).Where(objects.ContainsKey).Select(i => objects[i]).ToList(),
                ExpenseOrigins: expense.Distinct().ToDictionary(id => id, OriginOf),
                SelectedSources: SelectedSourcesOf(op.Id)));
        }

        if (sampleOps.Count == 0)
        {
            return null;
        }

        // «ИЗМЕНИТЬ» С УВЕЛИЧЕНИЕМ ВЕЛИЧИНЫ: изменённый объект служебно соединён (20) с недостающим, добавленным в том же блоке
        // служебным «Добавить» (1), – итог строки – соединённый. С тёзкой, бывшим до блока, – нет (его величина не наша).
        foreach (var origin in resultOf.Keys.ToList())
        {
            var cur = resultOf[origin];
            for (var guard = 0; guard < 20; guard++)
            {
                var next = ops.Where(o => !o.User && o.Number == 20 && ObjectsOf(o.Id, true).Contains(cur)).Select(o => o.Id).FirstOrDefault();
                if (next == 0)
                {
                    break;
                }

                var others = ObjectsOf(next, true).Where(x => x != cur).ToList();
                var inc = ObjectsOf(next, false);
                if (inc.Count != 1 || others.Count == 0
                    || !others.All(x => createdIn.TryGetValue(x, out var c) && c is { User: false, Number: 1 }))
                {
                    break;
                }

                cur = inc[0];
            }

            resultOf[origin] = cur;
        }

        // Взятое: прежняя величина минус куски, оставшиеся в блоке неизрасходованными.
        var sources = new List<TemplateSource>();
        foreach (var origin in originOrder)
        {
            if (!objects.TryGetValue(origin, out var info))
            {
                continue;
            }

            var left = Amounts.Empty;
            foreach (var piece in createdIn.Keys.Where(k => !expensedInBlock.Contains(k) && OriginOf(k) == origin))
            {
                if (objects.TryGetValue(piece, out var p) && createdIn[piece] is { User: false, Number: 3 or 4 })
                {
                    left = left.Plus(p.Amounts);
                }
            }

            sources.Add(new TemplateSource(info, info.Amounts.Minus(left),
                resultOf.TryGetValue(origin, out var res) && objects.TryGetValue(res, out var resObj) ? resObj : null));
        }

        // «Работа выполнена»: служебные акты 34 – прирост Ов объекта-субъекта (орудие – человек).
        var labour = 0d;
        var givenLabour = 0d;
        var receiptId = action == 12
            ? sampleOps.FirstOrDefault(o => o.Expense.Count == 0 && o.Income.Any(x => !x.Amounts.AnyNegative))?.Id
            : null;
        foreach (var op in ops.Where(o => !o.User && o.Number == OperationLabor.Operation))
        {
            var exp = ObjectsOf(op.Id, true);
            var inc = ObjectsOf(op.Id, false);
            for (var i = 0; i < Math.Min(exp.Count, inc.Count); i++)
            {
                if (objects.TryGetValue(exp[i], out var before) && objects.TryGetValue(inc[i], out var after)
                    && _sampleIsPerson.Contains(after.Id) && after.Labor.Spent > before.Labor.Spent)
                {
                    var hours = after.Labor.Spent - before.Labor.Spent;
                    labour += hours;
                    if (receiptId is int receipt && op.Id < receipt)
                    {
                        givenLabour += hours;
                    }
                }
            }
        }

        // Будущим моментом: момент операции позже регистрации – у каждой операции свой (у «Дать в долг» вторая – срок возврата).
        TimeSpan? OffsetOf(TemplateSampleOperation op)
        {
            DateTime? moment = op.Income.Count > 0
                ? op.Income.Max(o => _sampleCreated.TryGetValue(o.Id, out var d) ? d : (DateTime?)null)
                : op.Expense.Min(o => _sampleDeparted.TryGetValue(o.Id, out var d) ? d : (DateTime?)null);
            return moment is { } m && registered != DateTime.MinValue && m - registered > TimeSpan.FromMinutes(1) ? m - registered : null;
        }

        sampleOps = sampleOps.Select(o => o with { FutureOffset = OffsetOf(o) }).ToList();
        TimeSpan? latest = null;
        foreach (var op in ops)
        {
            var inc = ObjectsOf(op.Id, false).Where(objects.ContainsKey).Select(i => objects[i]).ToList();
            var exp = ObjectsOf(op.Id, true).Where(objects.ContainsKey).Select(i => objects[i]).ToList();
            if (OffsetOf(new TemplateSampleOperation(op.Id, op.Number, null, new Dictionary<int, string>(), new Dictionary<int, string>(),
                    new Dictionary<int, string>(), 0, 0, 0, exp, inc)) is { } o && (latest is null || o > latest))
            {
                latest = o;
            }
        }

        var offset = sampleOps[0].FutureOffset;

        return new TemplateSample(block, action, registered, offset, sampleOps, sources, WorkTimeRule.Round(labour) ?? labour, latest,
            WorkTimeRule.Round(givenLabour) ?? givenLabour, receiptId == operationId, workInputs);
    }

    // Даты и признак «человек» объектов последнего прочитанного образца (читаются вместе с объектами).
    private readonly Dictionary<int, DateTime> _sampleCreated = new();
    private readonly Dictionary<int, DateTime> _sampleDeparted = new();
    private readonly HashSet<int> _sampleIsPerson = new();

    private Dictionary<int, TemplateSampleObject> ReadSampleObjects(OleDbConnection conn, IReadOnlyList<int> ids)
    {
        _sampleCreated.Clear();
        _sampleDeparted.Clear();
        _sampleIsPerson.Clear();
        var map = new Dictionary<int, TemplateSampleObject>();
        if (ids.Count == 0)
        {
            return map;
        }

        var refs = new Dictionary<int, int>();
        var inherits = new Dictionary<int, int>();
        foreach (var chunk in ids.Chunk(500))
        {
            using var c = new OleDbCommand(
                "SELECT o.[ID], o.[Объект], o.[Дата создания], o.[Дата выбытия], so.[Субъект], o.[Наследует] FROM [Объекты] AS o "
                + $"LEFT JOIN [Справочник объектов] AS so ON o.[Объект] = so.[ID] WHERE o.[ID] IN ({string.Join(",", chunk)})", conn);
            using var r = c.ExecuteReader();
            while (r.Read())
            {
                var id = Convert.ToInt32(r[0]);
                refs[id] = r[1] is DBNull ? 0 : Convert.ToInt32(r[1]);
                if (r[2] is not DBNull)
                {
                    _sampleCreated[id] = Convert.ToDateTime(r[2]);
                }

                if (r[3] is not DBNull)
                {
                    _sampleDeparted[id] = Convert.ToDateTime(r[3]);
                }

                if (r[4] is not DBNull && Convert.ToInt32(r[4]) > 0)
                {
                    _sampleIsPerson.Add(id);
                }

                if (r[5] is not DBNull && Convert.ToInt32(r[5]) > 0)
                {
                    inherits[id] = Convert.ToInt32(r[5]);
                }
            }
        }

        var places = GetObjectPlaces(ids.ToList());
        var inheritedNames = inherits.Count == 0
            ? new Dictionary<int, string>()
            : GetObjectsInfo(inherits.Values.Distinct().ToList()).ToDictionary(i => i.Id, i => i.Name);
        foreach (var info in GetObjectsInfo(ids.ToList()))
        {
            map[info.Id] = new TemplateSampleObject(info.Id, info.Name, refs.TryGetValue(info.Id, out var nr) ? nr : 0, info.Amounts,
                info.Planned, info.SubjectId, info.CounterpartyId, places.TryGetValue(info.Id, out var pl) ? pl : string.Empty, info.Labor,
                inherits.TryGetValue(info.Id, out var ih) && inheritedNames.TryGetValue(ih, out var ihName) ? ihName : null,
                info.Composite, inherits.TryGetValue(info.Id, out var inheritedId) ? inheritedId : null, info.Reserved);
        }

        return map;
    }

    private static int? Scalar(OleDbConnection conn, string sql, int arg)
    {
        using var c = new OleDbCommand(sql, conn);
        c.Parameters.AddWithValue("@a", arg);
        return c.ExecuteScalar() is { } v and not DBNull ? Convert.ToInt32(v) : null;
    }

    /// <summary>
    /// ПОДБОР ИСХОДНЫХ (решения пользователя, 22.10.2026): на каждый исходный образца – наличный объект того же названия и субъекта,
    /// той же плановости (у планового – и того же контрагента), того же знака, где взятого хватает; сперва – в том же месте хранения,
    /// затем в прочих по порядку ярлыков; в одном месте – по методу выбытия. Кучи не складываются, объект берётся один раз.
    /// Не нашлось хоть одного – null.
    /// </summary>
    public TemplateMatch? FindTemplateSources(TemplateSample sample)
    {
        var pairs = new List<(TemplateSource, int)>();
        var used = new HashSet<int>();
        var placeOrder = new List<string> { string.Empty };
        placeOrder.AddRange(GetStoragePlaces().Select(ObjectStorage.Norm));
        var lifo = Lots.Method(AL.Services.UserSettings.Current.WriteOffMethod) == Lots.Lifo;

        var remainder = sample.SplitRemainder;
        var fixedParts = remainder is { } split
            ? sample.Main.Income.Where(o => o.Id != split.PartId)
                .Aggregate(Amounts.Empty, (sum, part) => sum.Plus(part.Amounts.Abs()))
            : Amounts.Empty;

        using var conn = OpenConnection();
        foreach (var source in sample.Sources)
        {
            var origin = source.Origin;
            var candidates = new List<int>();
            using (var c = new OleDbCommand(
                       "SELECT [ID] FROM [Объекты] WHERE [Объект] = ? AND [Субъект] = ? AND [Дата выбытия] IS NULL", conn))
            {
                c.Parameters.AddWithValue("@n", origin.NameRef);
                c.Parameters.AddWithValue("@s", origin.SubjectId);
                using var r = c.ExecuteReader();
                while (r.Read())
                {
                    var id = Convert.ToInt32(r[0]);
                    if (!used.Contains(id))
                    {
                        candidates.Add(id);
                    }
                }
            }

            if (candidates.Count == 0)
            {
                return null;
            }

            var links = GetSubjectLinks(candidates.Append(origin.Id).Distinct().ToArray());
            var originLinks = links.GetValueOrDefault(origin.Id);
            var infos = GetObjectsInfo(candidates).Where(i =>
            {
                var current = links.GetValueOrDefault(i.Id);
                return (current?.Count ?? 0) == (originLinks?.Count ?? 0)
                    && (originLinks is null || originLinks.All(pair =>
                        current is not null && current.TryGetValue(pair.Key, out var subject) && subject == pair.Value));
            }).ToList();
            var places = GetObjectPlaces(candidates);
            var dates = new Dictionary<int, DateTime>();
            foreach (var chunk in candidates.Chunk(500))
            {
                using var c = new OleDbCommand($"SELECT [ID], [Дата создания] FROM [Объекты] WHERE [ID] IN ({string.Join(",", chunk)})", conn);
                using var r = c.ExecuteReader();
                while (r.Read())
                {
                    dates[Convert.ToInt32(r[0])] = r[1] is DBNull ? DateTime.MinValue : Convert.ToDateTime(r[1]);
                }
            }

            var negative = origin.Amounts.AnyNegative;
            var required = source.Taken;
            if (sample.Action is 5 or 7 || (sample.Action == DoWorkAction
                && (AL.ViewModels.DoWorkTemplate.IsTool(source) || AL.ViewModels.DoWorkTemplate.IsTarget(source))))
            {
                // Разборка проверяет состав ниже. Плавление и работа используют текущий объект целиком.
                required = Amounts.Empty;
            }
            else if (remainder is { } flexible)
            {
                // При делении по количеству сопутствующие измерители пересчитываются пропорционально.
                if (flexible.Measures.Contains(Measures.Qty))
                {
                    required = Amounts.Empty;
                }

                foreach (var measure in flexible.Measures)
                {
                    required = required.With(measure, null);
                }
            }

            var fit = infos.Where(i => i.Available && i.Planned == origin.Planned && i.Reserved == origin.Reserved
                                       && (!origin.Planned || i.CounterpartyId == origin.CounterpartyId)
                                       && i.Amounts.AnyNegative == negative
                                       && Covers(i.Amounts, required)
                                       && (remainder is not { } rest || (i.Composite == origin.Composite
                                           && rest.Measures.All(m => m.Round(Math.Abs(i.Amounts.Value(m)) - fixedParts.Value(m)) > 0m))))
                .ToList();
            // «РАЗОБРАТЬ»: годится тёзка, в составе которого есть вынимаемые части (остаток прежней разборки под тем же названием – нет).
            if (sample.Action == 5)
            {
                var needed = AL.ViewModels.TemplateReplay.Extracted(sample);
                fit = fit.Where(i => HasParts(GetComposition(i.Id), needed)).ToList();
            }

            if (fit.Count == 0)
            {
                return null;
            }

            int PlaceRank(MergeObjectInfo i)
            {
                var place = places.TryGetValue(i.Id, out var p) ? ObjectStorage.Norm(p) : string.Empty;
                if (string.Equals(place, ObjectStorage.Norm(origin.Place), StringComparison.CurrentCultureIgnoreCase))
                {
                    return -1;
                }

                var at = placeOrder.FindIndex(x => string.Equals(x, place, StringComparison.CurrentCultureIgnoreCase));
                return at < 0 ? int.MaxValue : at;
            }

            var ordered = fit.OrderBy(PlaceRank);
            var chosen = (lifo
                    ? ordered.ThenByDescending(i => dates.TryGetValue(i.Id, out var d) ? d : DateTime.MinValue).ThenByDescending(i => i.Id)
                    : ordered.ThenBy(i => dates.TryGetValue(i.Id, out var d) ? d : DateTime.MinValue).ThenBy(i => i.Id))
                .First();
            used.Add(chosen.Id);
            pairs.Add((source, chosen.Id));
        }

        return new TemplateMatch(sample, pairs);
    }

    /// <summary>Есть ли в составе узлы с этими названиями (с повторами – столько же узлов).</summary>
    private static bool HasParts(ObjectHistoryItem? tree, IReadOnlyList<TemplateSampleObject> parts)
    {
        if (tree is null)
        {
            return parts.Count == 0;
        }

        var all = new List<ObjectHistoryItem>();
        void Walk(ObjectHistoryItem item)
        {
            foreach (var c in item.Children)
            {
                if (!c.IsUnknownRow && !c.IsChange)
                {
                    all.Add(c);
                }

                Walk(c);
            }
        }

        Walk(tree);
        foreach (var part in parts.OrderByDescending(p => p.Amounts.Qty ?? 0))
        {
            var at = all.FindIndex(a => AL.ViewModels.TemplateReplay.CanExtract(a, part));
            if (at < 0)
            {
                return false;
            }

            all.RemoveAt(at);
        }

        return true;
    }

    /// <summary>Хватает ли величины объекта на взятое (по модулю, по каждому измерителю взятого).</summary>
    private static bool Covers(Amounts have, Amounts taken)
    {
        foreach (var m in Measures.All)
        {
            var need = Math.Abs(taken.Value(m));
            if (need > 0m && Math.Abs(have.Value(m)) + m.Epsilon / 2m < need)
            {
                return false;
            }
        }

        return true;
    }
}
