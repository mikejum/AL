using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// «ТРАССИРОВКА» – ОБРАЗЕЦ УНИВЕРСАЛЬНОГО ОТЧЁТА (решение пользователя, 11.10.2026). С 12.10.2026 обход идёт ПО КЛАССИФИКАТОРУ
/// СВЯЗЕЙ (ObjectLinksOf) – тем же чтением, что «Разобрать», «Составные части», «Вещественный состав», «Поставщики» и
/// «Себестоимость». С 17.10.2026 (решение пользователя) правило – у узла, по операции, создавшей его: «Пройти», «Забрать данные и пройти»,
/// «Забрать данные и остановиться», «Остановиться»; забор – по «Условиям забора данных», останов – по правилу и «Дополнительным условиям
/// останова»; объект текущего субъекта – всегда остановка.
///   • граница (добавлен, получен извне, отмена, заведён планом) – конец ветви с причиной;
///   • доля корня – произведение долей w по пути; неизвестная – «?»; несколько предков – каждый целиком (сборка, куча), у
///     плавки при «пропорционально» – масса узла делится по массам (вещество распределено равномерно).
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>Наибольшее число обработанных узлов/контекстов обхода; отброшенные повторы лимит не расходуют.</summary>
    public const int TraceNodeBudget = 30000;

    // Часы узла уже собраны по всем путям в RootLaborCalculator. Повторяется только
    // отличающийся контекст обхода, например продолжение вместо возврата или останова.
    private readonly record struct LaborVisitKey(int Id, bool OtherSide, bool Up, TraceRuleKey? Rule,
        bool Root, bool RootChain, bool Returned, bool HaltAfter, LinkKind? ConditionLink, bool TakenOnPath,
        double? FormulaShare, bool UnknownShare, string SingleUnitLots, bool UnknownStructure);

    public TraceResult Trace(TraceRequest q)
    {
        using var memo = ReadMemo();   // смотровое чтение: строки объектов и справочное – раз
        using var conn = OpenConnection();

        var needsSubject = q.RelationRoles is not null
            || q.Conditions.Any(c => c.Values.Contains(CharacteristicKey.SelectedSubjectToken))
            || q.StopConditions?.Any(c => c.Values.Contains(CharacteristicKey.SelectedSubjectToken)) == true;
        int? selectedSubject = needsSubject && ReadHistoryObject(conn, q.RootId) is { } selected
            ? SubjectOfName(conn, selected.ObjRef) : null;
        HashSet<int>? relationSeeds = null;
        if (q.RelationRoles is { } roles)
        {
            if (selectedSubject is not int subjectId || roles.Count == 0)
            {
                var message = selectedSubject is null
                    ? TraceRelations.SubjectRequiredMessage
                    : "Добавьте «Отправители», «Получатели» или «Потребители» в условия забора данных.";
                return new TraceResult(null, Array.Empty<TraceNode>()) { Messages = new List<string> { message } };
            }

            relationSeeds = TraceRelationSeeds(conn, q, subjectId);
            q = q with { HeapUnit = false, Shares = false, AllDirections = false };
        }

        // ВВЕРХ – ЭТО БУДУЩЕЕ ОБЪЕКТА, А ОНО НАЧИНАЕТСЯ С ЕГО ВЫБЫТИЯ (решение пользователя, 25.10.2026, повторено им не раз): у текущего
        // (невыбывшего) объекта будущего нет – при любых настройках итог пуст. Вектор «Орудие – предмет» с направлением не связан.
        if (relationSeeds is null && q.Upward && ReadHistoryObject(conn, q.RootId) is { Departed: null })
        {
            return new TraceResult(null, Array.Empty<TraceNode>()) { Visited = new List<(int, double?)>(), Messages = new List<string>() };
        }

        // «ОДНА ШТУКА» КУЧИ – И ОБЪЕКТ, И ЕГО ДОЛЯ (ошибка, найденная сверкой с рабочей базой пользователя, 15.10.2026; тест 292): прежде
        // доля штуки отбрасывалась, и у кучи 9 «Огурцов 2», отделённой от кучи 10, «одна штука» показывала все 10.
        var selectedQuantity = q.HeapUnit && !q.Upward ? Math.Abs(QuantityOf(conn, null, q.RootId)) : 0;
        var unit = q.HeapUnit && selectedQuantity <= 1 ? SingleUnitOf(conn, null, q.RootId) : (q.RootId, (double?)1d, true);
        var rootId = unit.Item1;
        var rootShare = unit.Item2;
        TraceLots? rootLots = null;
        if (selectedQuantity > 1)
        {
            // Не перескакивать к истоку партии: между ним и выбранной кучей могли начислить труд.
            rootId = q.RootId;
            rootShare = 1d / selectedQuantity;
            var lots = InWriteOffOrder(LotsOf(conn, null, rootId, out _, out _, lifetime: true))
                .Where(l => l.Origin > 0 && l.Value > 0).ToList();
            if (lots.Select(l => l.Origin).Distinct().Skip(1).Any())
            {
                rootLots = new TraceLots(false,
                    new Dictionary<int, double> { [lots[0].Origin] = 1d }, new HashSet<int>(), 1d, SingleUnit: true);
            }
        }
        // Название корня: версии самого выбранного объекта (тот же объект) останову «текущий субъект» не подлежат (18.10.2026).
        var rootRef = ReadHistoryObject(conn, rootId)?.ObjRef ?? 0;
        var finds = new List<TraceNode>();
        var visited = new List<(int ObjectId, double? Share)>();
        var path = new HashSet<int>();
        var budget = TraceNodeBudget;
        var messages = new List<string>();
        void LimitReached(string stage)
        {
            var message = $"Достигнут предел {stage} ({TraceNodeBudget}).";
            if (!messages.Contains(message)) messages.Add(message);
        }

        // ЗНАЧЕНИЯ СВОЙСТВ УЗЛОВ (13.10.2026): нужны условиям (находка закрывает ветвь) и уровням вывода. Предварительный проход
        // собирает узлы, которых может достичь обход, – значения грузятся одной пачкой общим куском с «Остатками и оборотами».
        var keys = q.Conditions.Concat(q.StopConditions ?? Array.Empty<TraceCondition>()).Select(c => c.Key ?? TraceKeys.Legacy(c.Field)).OfType<CharacteristicKey>()
            .Concat(q.Characteristics ?? Array.Empty<CharacteristicKey>())
            // Числовые поля дерева в сравнениях формул (18.10.2026).
            .Concat(new[] { q.Formula, q.StopFormula }.OfType<TraceFormula>().SelectMany(f => f.Operands).Select(o => o.Key).OfType<CharacteristicKey>())
            .GroupBy(k => CharacteristicKey.ColumnKey(k.Category, k.Name)).Select(g => g.First()).ToList();
        var lazyProperties = (relationSeeds is not null || !q.Labor)
            && (q.StopAfterTake || q.StopConditions is null || q.StopConditions.Count > 0 || q.StopFormula is not null);
        var props = keys.Count > 0 && !lazyProperties
            ? TraceProperties(conn, ReachableIds(conn, rootId, q, relationSeeds,
                () => LimitReached("предварительного обхода")), keys)
            : new Dictionary<int, Dictionary<string, string>>();

        // Сначала проверяем останов на корне, не читая всю историю. Если вещественный
        // обход продолжился, читаем историю пачкой: поузловая загрузка длинной цепи дороже.
        // По отношениям независимые стартовые операции загружаются по мере продолжения.
        // Доли и пути от способа загрузки свойств не зависят.
        var propertiesRead = new HashSet<int>();
        var materialPropertiesExpanded = false;
        void LoadProperties(IEnumerable<int> ids)
        {
            if (!lazyProperties || keys.Count == 0) return;
            var fresh = ids.Where(id => !propertiesRead.Contains(id)).Distinct().Take(budget).ToArray();
            if (fresh.Length == 0) return;
            if (q.Cancelled?.Invoke() == true) throw new OperationCanceledException(EscapeCancel.Reason);
            if (relationSeeds is null && !materialPropertiesExpanded && propertiesRead.Count > 0)
            {
                materialPropertiesExpanded = true;
                fresh = ReachableIds(conn, rootId, q, null, () => LimitReached("предварительного обхода"))
                    .Concat(fresh).Where(id => !propertiesRead.Contains(id)).Distinct().ToArray();
            }
            PrefetchNodes(conn, fresh, q.Upward || q.AllDirections);
            foreach (var entry in TraceProperties(conn, fresh, keys)) props[entry.Key] = entry.Value;
            propertiesRead.UnionWith(fresh);
        }

        // Раскладка труда использует уже прочитанные пачками узлы предварительного обхода.
        // «Брать целиком» — собственные Ов и Пв, без раскладки доли выбранного объекта.
        var rootLabor = q.Labor && q.Shares ? RootLaborCalculator(conn, rootId, rootRef, rootShare, q.LaborToTools,
            () => LimitReached("расчёта трудовых долей")) : null;

        // Действие блока операции (раз на операцию за область чтения – и между обходами одного построения, 19.10.2026).
        string ActionOf(int operationId)
        {
            if (operationId == 0)
            {
                return string.Empty;
            }

            return ScopeRead("action", operationId.ToString(), null, () =>
            {
                using var cmd = new OleDbCommand(
                    "SELECT b.[Действие] FROM [Операции] AS o INNER JOIN [Операционные блоки] AS b ON o.[Блок] = b.[ID] WHERE o.[ID] = ?", conn);
                cmd.Parameters.Add("?", OleDbType.Integer).Value = operationId;
                return cmd.ExecuteScalar() is { } a and not DBNull ? OperationAction.NameOf(Convert.ToInt32(a)) : string.Empty;
            });
        }

        // ПРАВИЛО – У УЗЛА (решение пользователя, 17.10.2026): способ прохода задаёт операция, создавшая узел («забрать данные» – узел в
        // отчёт, «пройти» – дальше от него); корень – строка «Корень»; объект без предков (вниз) – строка своей границы; объект, выбывший
        // без преемника (вверх), – строка выбытия. Сочетания нет в таблице – «Забрать данные и пройти».
        TraceWay WayOfKey(TraceRuleKey key, TraceWay fallback = TraceWay.Node) => q.Rules.TryGetValue(key, out var w) ? w : fallback;

        var legacy = q.StopConditions is null;   // прежнее поведение (тесты сверки): условия забора и закрывают ветвь
        var stopConditions = q.StopConditions ?? Array.Empty<TraceCondition>();

        // Выбыл без преемника – операцией «Удалить», «Потребить», «Передать» (номер расходной операции; 0 – нет).
        int DepartureOf(TraceNode node)
        {
            if (node.Departed is null)
            {
                return 0;
            }

            var used = FindPhaseOperation(conn, node.ObjectId, expense: true);
            var number = used.Number;
            return number is 14 or Consumption.Operation || number == AL.Services.OperationVerbs.Transfer ? number : 0;
        }

        // Рёбра узла: соседний объект, связь, доля соседа, правило соседа (вверх – по операции, создавшей потомка), «насквозь».
        // «ПО ВСЕМ НАПРАВЛЕНИЯМ ДО ВЫБРАННОГО ОБЪЕКТА» (решение пользователя, 22.10.2026): рёбра в обе стороны, сосед – только внутри
        // временных границ; доля по ребру – как в его направлении (к предку – k × w, к потомку – k × доля потомка от предка).
        var directions = TraceDirections(q);
        var inWindow = TraceWindowOf(conn, q);
        var seenAll = new HashSet<int>();
        var visitOnce = !q.Labor && (q.AllDirections || relationSeeds is not null);
        var laborVisits = new Dictionary<LaborVisitKey, int>();
        var laborFinds = new HashSet<(int Id, bool OtherSide)>();
        var formulaUsesShare = new[] { q.Formula, q.StopFormula }.OfType<TraceFormula>()
            .SelectMany(f => f.Operands).Any(o => o.Kind is TraceOperandKind.Measure or TraceOperandKind.Cost);
        var conditionUsesLink = q.Conditions.Concat(stopConditions).Any(c => c.Key is null && c.Field == "Тип связи");
        var returnedIds = new HashSet<int>();   // версии выбранного объекта, к которым вернулись иным путём (25.10.2026)   // при обходе во все стороны – каждый объект раз

        // Рёбра узла: соседний объект, связь, доля соседа, правило соседа (вверх – по операции, создавшей потомка), «насквозь», направление.
        List<(int Id, LinkKind Kind, double? Share, TraceRuleKey? Rule, bool Through, bool Up, TraceLots? Lots)> EdgesOf(int id, ObjectLinks links,
            double? k, TraceWay way, int objRef = 0, TraceLots? lots = null)
        {
            var list = new List<(int, LinkKind, double?, TraceRuleKey?, bool, bool, TraceLots?)>();
            if (relationSeeds is not null && id == rootId)
            {
                foreach (var seed in relationSeeds.Order())
                    list.Add((seed, LinkKind.SubjectRelation, 1d, null, false, q.Upward, null));
                return list;
            }

            foreach (var up in directions)
            {
            var edgesHere = TraceEdgesOf(conn, id, links, up);
            // ПАРТИИ ЧАСТИ У СОЕДИНЕНИЯ (вариант «В», 26.10.2026): вниз через соединение (20) – доля слагаемого из партий части; ни одна
            // партия не нашла своего слагаемого (иная история базы) – прежняя доля, партии дальше не несём.
            var downLots = !up && (q.Shares || lots is { SingleUnit: true }) && lots is { Up: false } dl && links.OperationNumber == 20 ? dl : null;
            Dictionary<int, double>? takenOf = null;
            if (downLots is not null)
            {
                takenOf = edgesHere.ToDictionary(e => e.OtherId, e =>
                {
                    var origins = LotOriginSetOf(conn, e.OtherId);
                    return downLots.Amounts.Where(a => origins.Contains(a.Key)).Sum(a => a.Value);
                });
                if (takenOf.Values.Sum() <= 1e-12)
                {
                    downLots = null;
                    takenOf = null;
                }
            }

            foreach (var link in edgesHere)
            {
                if (downLots is { SingleUnit: true } && takenOf?.GetValueOrDefault(link.OtherId) <= 0d)
                {
                    continue;   // эта ветвь соединения не содержит выбранную штуку
                }
                if (!inWindow(link.OtherId))
                {
                    continue;
                }

                // ТРУДОВЫЕ СВЯЗИ (решение пользователя, 18.10.2026, вторые): материальная связь – трудовая, если по ней переходят Ов или Пв
                // (у предка они не нули); без переноса – не обходится. Встроенных правил больше нет: переименованный, целое разделённого,
                // соединённые – обход идёт всюду, где перенос есть, останавливает его пользователь (прежде – только версии самого объекта).
                if (q.Labor && !CarriesLabor(conn, id, up ? id : link.OtherId, link.Weight, rootRef, q.LaborToTools))
                {
                    continue;
                }

                // ДОЛЯ ПОТОМКА – k × w ПО КАЖДОЙ СВЯЗИ (12.10.2026): у сборки и соединения w = 1, у штук кучи – по партиям, у плавки –
                // пропорционально (классификатор). Плавка «целиком» – если так выбрано (SeveralProportional = false).
                double? share = !q.Shares ? 1d
                    : k is not double kk ? null
                    : link.Kind == LinkKind.Melt && !q.SeveralProportional ? kk
                    : up ? (ForwardShare(conn, id, link.OtherId, link.Weight, link.Parents) is double fw ? kk * fw : null)
                    : link.Weight is double w ? kk * w : null;

                // ПАРТИИ ЧАСТИ СМЕШАННОЙ КУЧИ (вариант «В», 26.10.2026): какие несём дальше и где из них считается доля.
                TraceLots? next = null;
                if (q.Shares || lots is { SingleUnit: true })
                {
                    var continues = link.Kind is LinkKind.Continuation or LinkKind.Share or LinkKind.HeapTerm;
                    if (!up)
                    {
                        if (downLots is not null && takenOf is not null)
                        {
                            // Слагаемое соединения: его доля – величина части, пришедшая от его истоков, ÷ величина слагаемого.
                            var origins = LotOriginSetOf(conn, link.OtherId);
                            var amount = LotScaleAmountOf(conn, link.OtherId);
                            share = !q.Shares ? 1d : downLots.Scale is double sc && amount > 1e-12 ? sc * takenOf[link.OtherId] / amount : null;
                            next = downLots with { Amounts = downLots.Amounts.Where(a => origins.Contains(a.Key)).ToDictionary(a => a.Key, a => a.Value) };
                        }
                        else if (link.Note == MixedPartNote)
                        {
                            // Часть смешанной кучи → её целое: партии части (если их ещё не несём – от этой части).
                            next = lots is { Up: false } ? lots : new TraceLots(false, LotAmountsOf(conn, id), new HashSet<int>(), k);
                        }
                        else if (lots is { Up: false } && continues)
                        {
                            next = lots;
                        }
                    }
                    else if (link.Note == MixedPartNote && lots is { Up: true } ul)
                    {
                        // Часть, отделённая от кучи, после пройденного соединения: её доля – партии от истоков того слагаемого.
                        var amount = LotScaleAmountOf(conn, link.OtherId);
                        var taken = LotAmountsOf(conn, link.OtherId).Where(a => ul.Origins.Contains(a.Key)).Sum(a => a.Value);
                        share = ul.Scale is double sc && amount > 1e-12 ? sc * taken / amount : null;
                        next = ul;
                    }
                    else if (link.Kind == LinkKind.HeapTerm && link.RuleOperation == 20)
                    {
                        // Вверх через соединение от слагаемого: дальше несём его истоки и долю.
                        next = lots is { Up: true } ? lots : new TraceLots(true, new Dictionary<int, double>(), LotOriginSetOf(conn, id), k);
                    }
                    else if (lots is { Up: true } && continues)
                    {
                        next = lots;
                    }
                }

                var through = up ? WayOfKey(link.RuleKey) == TraceWay.Through : way == TraceWay.Through;
                list.Add((link.OtherId, link.Kind, share, up ? link.RuleKey : null, through, up, next));
            }
            }

            // СВЯЗИ «ОРУДИЕ – ПРЕДМЕТ» (16–17.10.2026): пары актов «Начислить труд»; соседняя версия создана актом – правило «Начислить труд».
            if (q.Labor)
            {
                foreach (var up in directions)
                foreach (var (other, coefficient) in LaborPartners(conn, id, links, up, q.LaborToTools))
                {
                    if (inWindow(other))
                    {
                        list.Add((other, LinkKind.Labor, !q.Shares ? 1d : k is double kk ? kk * coefficient : null,
                            TraceRuleKey.Of(OperationLabor.Operation, LinkKind.Continuation), false, up, null));
                    }
                }
            }

            return list;
        }

        // ОПРЕДЕЛИТЬ НЕВОЗМОЖНО (решения пользователя, 17.10.2026): отдельная строка итога – копия узла с причиной; числа – только если сам узел не
        // забран (иначе его доля посчиталась бы дважды). Причины, о которых Система сообщает отдельно, – в messages.
        void Impossible(TraceNode node, bool taken, string reason, string? message = null)
        {
            node.Impossible ??= reason;
            if (message is not null && !messages.Contains(message))
            {
                messages.Add(message);
            }

            if (!q.ShowNotFound || finds.Any(f => ReferenceEquals(f.ImpossibleOf, node)))
            {
                return;
            }

            finds.Add(new TraceNode
            {
                ObjectId = node.ObjectId, ObjRef = node.ObjRef, Created = node.Created, Creation = node.Creation, Departed = node.Departed,
                Obligation = node.Obligation, Work = node.Work, Labor = taken ? default : node.Labor, LaborGain = taken ? default : node.LaborGain,
                Reserved = node.Reserved, Name = node.Name, Subject = node.Subject, Operation = node.Operation, OperationId = node.OperationId,
                Action = node.Action, Link = node.Link, Boundary = node.Boundary, SenderId = node.SenderId, Format = node.Format,
                Composite = node.Composite, Complex = node.Complex, Planned = node.Planned, Own = node.Own, Share = taken ? 0d : node.Share,
                Path = node.Path, Props = node.Props, NotFound = reason, ImpossibleOf = node,
                RootLabor = node.RootLabor is null ? null : taken ? Labor.Zero : node.RootLabor,
                RootLaborGain = taken ? default : node.RootLaborGain, OtherSide = node.OtherSide,
            });
        }

        TraceNode? Visit(int id, double? k, int depth, string trail, LinkKind? via, TraceRuleKey? viaRule, bool takenOnPath,
            bool insidePart = false, bool haltAfter = false, bool? arrivedUp = null, bool rootChain = false, bool returned = false,
            bool afterLabor = false, TraceLots? lots = null, TraceNode? parent = null, bool unknownStructure = false)
        {
            if (q.Cancelled?.Invoke() == true)
            {
                throw new OperationCanceledException(EscapeCancel.Reason);
            }

            if (visitOnce && seenAll.Contains(id) || path.Contains(id))
            {
                return null;
            }

            // Направление, которым пришли к узлу (при обходе во все стороны – своё у каждого ребра; корень – направление обхода).
            var up = arrivedUp ?? q.Upward;
            if (q.Labor)
            {
                var singleUnitLots = lots is { SingleUnit: true }
                    ? string.Join(";", lots.Amounts.OrderBy(a => a.Key).Select(a =>
                        a.Key + ":" + a.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture)))
                    : string.Empty;
                var key = new LaborVisitKey(id, afterLabor, up, up ? viaRule : null, depth == 0,
                    rootChain, returned, haltAfter, conditionUsesLink ? via : null, legacy && takenOnPath,
                    formulaUsesShare ? k : null, k is null, singleUnitLots, unknownStructure);
                if (laborVisits.TryGetValue(key, out var previousDepth) && (q.MaxDepth <= 0 || previousDepth <= depth))
                    return null;
                // При ограниченной глубине более короткий путь может открыть ещё не пройденных предков.
                laborVisits[key] = depth;
            }

            if (budget <= 0)
            {
                if (!legacy && parent is not null)
                    Impossible(parent, parent.IsFind, "предел числа узлов", $"Достигнут предел числа узлов обхода ({TraceNodeBudget}).");
                return null;
            }
            LoadProperties(new[] { id });
            budget--;
            path.Add(id);
            seenAll.Add(id);

            try
            {
                if (ReadHistoryObject(conn, id) is not { } info)
                {
                    return null;
                }

                var links = TraceLinksOf(conn, id);
                // Разрезание составного делает долю неопределимой уже у самого куска.
                // Неучтённые части добавленного или полученного целого не меняют известную
                // долю самого объекта. Их отсутствие по-прежнему отмечается ниже.
                unknownStructure |= links.Links.Any(l => l.Kind == LinkKind.CompositePiece);
                if (q.Shares && unknownStructure)
                {
                    k = null;
                    lots = null;
                }
                var node = new TraceNode
                {
                    ObjectId = id,
                    ObjRef = info.ObjRef,
                    Created = info.EditDate,
                    Creation = links.ServiceOperation ? 1 : 0,
                    Departed = info.Departed,
                    Obligation = info.Obligation,
                    Work = info.Work,
                    Labor = ReadLabor(conn, null, id),
                    LaborGain = LaborGainOf(conn, id, links),
                    Reserved = info.Reserved,
                    Name = info.Name,
                    Subject = info.Subject,
                    Operation = links.OperationNumber,
                    OperationId = links.OperationId,
                    Action = ActionOf(links.OperationId),
                    Format = ReadTraits(conn, null, info.ObjRef).Format,
                    Composite = info.Composite,
                    Complex = info.Complex,
                    Planned = info.Planned,
                    Own = info.Values,
                    Share = k,
                    Path = trail.Length == 0 ? info.Name : trail + (up ? " → " : " ← ") + info.Name,
                    Link = via,
                    Boundary = links.Boundary,
                    SenderId = links.SenderId,
                    Props = props.TryGetValue(id, out var nodeProps) ? nodeProps : new Dictionary<string, string>(),
                };
                visited.Add((id, k));

                // ТРУДОВЫЕ СВЯЗИ И «БРАТЬ ДОЛЮ» – Пв и Ов узла, пришедшие от выбранного объекта (решения пользователя, 25.10.2026): свойство
                // самого узла, а не пути; ими же считают формулы условий.
                if (!unknownStructure && rootLabor?.Invoke(id) is { } part)
                {
                    node.RootLabor = part.Total;
                    node.RootLaborGain = part.Gain;
                }

                // ЗА ТРУДОВОЙ СВЯЗЬЮ – ДРУГАЯ СТОРОНА АКТА (решение пользователя, 26.10.2026): часы узла – в другом накопителе, чем у выбранного.
                node.OtherSide = q.Labor && afterLabor;

                // СПОСОБ УЗЛА. Вниз – по операции, создавшей его (первая вещественная связь), без предков – по своей границе; вверх – правило
                // ребра, по которому пришли, у выбывшего без преемника – строка выбытия.
                // Корень – строкой «Корень»; при прежнем поведении (RootWay = null) – как прочие узлы (вниз – по своей операции).
                TraceWay way;
                var relationRoot = relationSeeds is not null && depth == 0;
                if (relationRoot)
                {
                    way = TraceWay.Pass;
                }
                else if (relationSeeds?.Contains(id) == true)
                {
                    way = TraceWay.Node;
                }
                else if (depth == 0 && (q.RootWay is not null || q.Upward))
                {
                    way = q.RootWay ?? TraceWay.Node;
                }
                else if (!up)
                {
                    var down = TraceEdgesOf(conn, id, links, upward: false);
                    way = down.Count > 0 ? WayOfKey(down[0].RuleKey)
                        // Во все стороны (22.10.2026) конец ветви вниз – лишь «вниз дальше некуда»: рёбра вверх он не запирает.
                        : links.Boundary != LinkBoundary.None && !q.AllDirections ? WayOfKey(TraceRuleKey.Boundary(links.Boundary), TraceWay.Stop)
                        : TraceWay.Node;
                }
                else
                {
                    way = viaRule is { } vr ? WayOfKey(vr) : TraceWay.Node;
                }

                var edges = EdgesOf(id, links, k, way, info.ObjRef, lots);
                if (up && !q.AllDirections && depth > 0 && relationSeeds?.Contains(id) != true
                    && edges.Count == 0 && DepartureOf(node) is var dep and > 0)
                {
                    way = WayOfKey(TraceRuleKey.Departure(dep), TraceWay.Stop);
                }

                // «ОСТАНОВИТЬСЯ» В СТРОКЕ ОПЕРАЦИИ – ПОСЛЕ ЗАБОРА ДАННЫХ (решение пользователя, 17.10.2026): вниз обход переходит через операцию,
                // создавшую узел, забирает данные объектов за ней (у «Собрать» – частей) и лишь затем останавливается. Вверх так и было: правило –
                // у объекта, созданного операцией. Корень – строкой «Корень» (её «Остановиться» – только сам корень).
                if (haltAfter)
                {
                    way = TraceWay.Stop;
                }

                var haltChildren = !legacy && !up && !haltAfter && depth > 0 && way == TraceWay.Stop && edges.Count > 0;

                // ЗАБРАТЬ ДАННЫЕ: способ берёт узел и он отвечает условиям забора (нет условий – безусловно). Корень при прежнем поведении
                // (RootWay = null) и «насквозь» – только по условиям.
                var holds = HoldsBy(q.Conditions, q.Formula, c => Matches(c, node, info.Values), op => OperandValue(op, node));
                var take = !relationRoot && (depth == 0 && q.RootWay is null || way == TraceWay.Through
                    ? q.Conditions.Count > 0 && holds
                    : way.Takes() && holds);
                // ТРУДОВЫЕ СВЯЗИ: берётся значение САМОГО узла, начиная с корня, а не его партнёра по связи (решение пользователя,
                // 18.10.2026, вторые; прежде в итог шли только концы трудовой связи). Корень и версии объекта отбирают условия
                // («Название ≠ [Выбранный объект]»).

                if (take)
                {
                    node.IsFind = true;
                    // Разные пути/контексты могут открыть продолжение, но часы одной версии
                    // в одном накопителе попадают в итог один раз. Пв и Ов — разные вклады.
                    if (!q.Labor || laborFinds.Add((id, node.OtherSide)))
                        finds.Add(node);
                }

                // ОСТАНОВ: способ не ведёт дальше; дополнительные условия останова (прежнее поведение – находка); объект текущего субъекта
                // (кроме корня); предел глубины; рёбер нет.
                // ВОЗВРАТ К ВЫБРАННОМУ ОБЪЕКТУ (решение пользователя, 25.10.2026): его версия, достигнутая иным путём (работник съел помидор,
                // над которым работал), – узел, забор по условиям, но дальше от него обход не идёт: это конец ветви, а не цикл.
                string? end = relationRoot ? null : returned ? "возврат к выбранному объекту"
                    : !way.Continues() && !haltChildren ? "остановка"
                    : legacy && take ? "находка"
                    : q.StopAfterTake && take ? "условие останова"   // «Останавливать обход после забора данных» (18.10.2026)
                    : stopConditions.Count > 0 && HoldsBy(stopConditions, q.StopFormula, c => Matches(c, node, info.Values), op => OperandValue(op, node)) ? "условие останова"
                    // Трудовые связи – без этого останова (решение пользователя, 25.10.2026): конец – только на выбранном объекте (ниже, у рёбер).
                    : !q.Labor && depth > 0 && info.ObjRef != rootRef && IsCurrentSubjectObject(conn, info.ObjRef, q.CurrentSubjectId) ? "текущий субъект"
                    : q.MaxDepth > 0 && depth >= q.MaxDepth ? "предел глубины"
                    : edges.Count == 0 ? (up ? "нет потомков" : LinkWords.Of(links.Boundary))
                    : null;

                // Прежнее поведение: без условий конец ветви – строка отчёта, и у корня.
                if (!take && legacy && depth == 0 && q.Conditions.Count == 0 && end is not null)
                {
                    take = true;
                    node.IsFind = true;
                    finds.Add(node);
                }

                // ЧАСТЬ ВНУТРИ СОСТАВНОГО (вверх): пришли по сборке – прослеживаем часть, а не целое; разборка возвращает её себе.
                var inside = via == LinkKind.Assembly || via != LinkKind.PreviousSelf && insidePart;

                if (!legacy)
                {
                    // Пользователь остановил обход (способ, условие останова, текущий субъект) либо ветвь кончилась сама – ничего. Конец ветви вниз
                    // («Добавить», «Получить от чужого») способом не считается: его строка заперта на «Остановиться».
                    var userStop = relationRoot || haltAfter || end is "условие останова" or "текущий субъект" or "возврат к выбранному объекту" || end == "остановка" && (edges.Count > 0 || depth == 0);
                    if (!userStop)
                    {
                        if (end == "предел глубины" && edges.Count > 0)
                        {
                            Impossible(node, take, end, "Достигнут предел глубины.");
                        }
                        else if (!up && links.Boundary == LinkBoundary.NoOperation)
                        {
                            Impossible(node, take, "нет операции", "У объекта нет операции-создателя (повреждённая база).");
                        }
                        else if (!up && !q.Labor && node.Composite && !ObjectTraits.IsSubject(node.Format)
                                 && links.Boundary is LinkBoundary.Added or LinkBoundary.Received)
                        {
                            // Составной, добавленный в учёт или полученный от чужого: части в нём есть, но не учтены. Объект-субъект (человек)
                            // составной лишь по эталону – частей у него нет, учитывать нечего (ошибка пользователя, 26.10.2026: у «Я сам»
                            // «Получено от поставщиков» давало «[Определить невозможно]» с его стоимостью).
                            Impossible(node, take, "структура неизвестна");
                        }
                    }

                    // КУСОК РАЗРЕЗАННОГО СОСТАВНОГО: какие части в каком куске – неизвестно. Вниз – от куска к целому, вверх – от части (внутри
                    // составного) к кускам. Связь происхождения сохраняется: неизвестен состав куска, а не его история.
                    if (end is null && !q.Labor)   // трудовым связям структура частей не важна (18.10.2026)
                    {
                        var lost = edges.Where(e => e.Kind == LinkKind.CompositePiece && (!e.Up || inside)).ToList();
                        if (lost.Count > 0)
                        {
                            edges = edges.Select(e =>
                            {
                                if (q.Shares && lost.Contains(e))
                                {
                                    // Не выдаём пропорцию массы за известную долю каждого компонента.
                                    // «Брать целиком» показывает собственные величины исторических объектов.
                                    e.Share = null;
                                    e.Lots = null;
                                }
                                return e;
                            }).ToList();
                            Impossible(node, take, "структура утеряна");
                        }
                    }
                }

                var anyChild = false;
                if (end is null)
                {
                    PrefetchNodes(conn, edges.Select(e => e.Id), q.Upward || q.AllDirections);   // соседи – одной пачкой (20.10.2026)
                    LoadProperties(edges.Select(e => e.Id));
                    foreach (var e in edges)
                    {
                        // Трудовое ребро назад, к партнёру того же акта, уже стоящему на пути (орудие → предмет → то же орудие), – не цикл,
                        // а та же пара: пропускаем молча (18.10.2026).
                        if (e.Kind == LinkKind.Labor && path.Contains(e.Id))
                        {
                            continue;
                        }

                        // Во все стороны (22.10.2026): объект уже пройден (тем же ребром назад либо другим путём) – не цикл, а тот же объект.
                        if (visitOnce && seenAll.Contains(e.Id) || q.Labor && q.AllDirections && path.Contains(e.Id))
                        {
                            continue;
                        }

                        if (!legacy && path.Contains(e.Id))
                        {
                            Impossible(node, take, "цикл", "Повторный заход в тот же объект (цикл).");
                            continue;
                        }

                        // ТРУДОВЫЕ СВЯЗИ – КОНЕЦ ТОЛЬКО НА ВЫБРАННОМ ОБЪЕКТЕ (решения пользователя, 25.10.2026; прежде – на объекте текущего субъекта):
                        // его версии проходятся, пока путь идёт по ним самим (вещественными связями); вернулись к нему иным путём – узел без
                        // продолжения (возврат), каждая его версия – раз.
                        var childOnChain = false;
                        var back = false;
                        if (q.Labor)
                        {
                            var sameAsRoot = ReadHistoryObject(conn, e.Id)?.ObjRef == rootRef;
                            if (sameAsRoot && (!rootChain || e.Kind == LinkKind.Labor))
                            {
                                if (!returnedIds.Add(e.Id))
                                {
                                    continue;
                                }

                                back = true;
                            }

                            childOnChain = rootChain && sameAsRoot && !back;
                        }

                        var child = Visit(e.Id, e.Share, e.Through ? depth : depth + 1, node.Path, e.Kind, e.Rule, takenOnPath || take, inside, haltChildren, e.Up,
                            childOnChain, back, afterLabor || e.Kind == LinkKind.Labor, e.Lots, node, unknownStructure);
                        if (child is null)
                        {
                            continue;
                        }

                        anyChild = true;
                        // «Насквозь» – тот же объект: его узел не показывается, наверх идут его дети.
                        if (e.Through && !child.IsFind && child.NotFound is null)
                        {
                            node.Children.AddRange(child.Children);
                        }
                        else
                        {
                            node.Children.Add(child);
                        }
                    }
                }

                // ВЕТВЬ БЕЗ НАХОДКИ (при условиях забора): конец ветви, где ни этот узел, ни узлы выше по пути не забраны.
                if (!relationRoot && legacy && !anyChild && !take && !takenOnPath && q.Conditions.Count > 0)
                {
                    node.NotFound = end ?? (up ? "нет потомков" : LinkWords.Of(links.Boundary));
                    if (q.ShowNotFound)
                    {
                        finds.Add(node);
                    }
                }

                return node;
            }
            finally
            {
                path.Remove(id);
            }
        }

        // Условие – любое из значений (значения словаря «Остатков и оборотов» бывают с заглавной: сверяем без регистра).
        // УСЛОВИЕ – любое из значений, без учёта регистра. СВОЙСТВО ДЕРЕВА (ключ условия либо прежнее имя – TraceKeys.Legacy) –
        // по значению узла, посчитанному общим куском с «Остатками и оборотами» (13.10.2026: те же слова, что в словарях отчёта;
        // прежде «Трассировка» считала свои – «плановый», «обязательство» в «Пл»…). Свои свойства обхода – по узлу.
        // ФОРМУЛА (18.10.2026): задана – сочетание по номерам условий; нет – группы «и/или».
        static bool HoldsBy(IReadOnlyList<TraceCondition> list, TraceFormula? formula, Func<TraceCondition, bool> one, Func<TraceOperand, double?> value)
            => formula is null ? TraceCondition.Holds(list, one) : formula.Eval(n => n >= 1 && n <= list.Count && one(list[n - 1]), value);

        // ВЕЛИЧИНА СРАВНЕНИЯ ФОРМУЛЫ У УЗЛА (решение пользователя, 18.10.2026): измерители – в доле узла (как столбцы итога), в единицах окна
        // «Данные»; параметр «1»/«2» – свой выбор, без него – как в окне; поле дерева – значение свойства узла. Нет величины – null («[пусто]»).
        var operandSettings = q.OperandSettings ?? new TraceOperandSettings();
        var costs = new Dictionary<(int, bool, double), double?>();
        double? OperandValue(TraceOperand op, TraceNode node)
        {
            var s = operandSettings;
            decimal RatioOf(Measure m) => s.Ratios is not null && s.Ratios.TryGetValue(m.Code, out var r) && r > 0m ? r : 1m;
            if (op.Kind == TraceOperandKind.Field)
            {
                if (op.Key is not { } key || !node.Props.TryGetValue(CharacteristicKey.ColumnKey(key.Category, key.Name), out var text))
                {
                    return null;
                }

                var clean = new string((text ?? string.Empty).Where(ch => !char.IsWhiteSpace(ch)).ToArray()).Replace(',', '.');
                return double.TryParse(clean, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d)
                    ? d : null;
            }

            if (node.Share is not double k)
            {
                return null;
            }

            switch (op.Kind)
            {
                case TraceOperandKind.Measure:
                    return op.Measure is { } m && node.Own[m] is decimal v ? (double)(v * (decimal)k / RatioOf(m)) : null;
                case TraceOperandKind.Spent:
                {
                    var gain = op.Param == 2 || op.Param == 0 && s.SpentGain;
                    return node.SpentShown(gain) is double sv ? sv / (double)s.SpentRatio : null;
                }

                case TraceOperandKind.Consumed:
                {
                    var gain = op.Param == 2 || op.Param == 0 && s.ConsumedGain;
                    return node.ConsumedShown(gain) is double cv ? cv / (double)s.ConsumedRatio : null;
                }

                case TraceOperandKind.Labor:
                    return node.WorkShown is double wv ? wv / (double)RatioOf(Measures.Time) : null;
                case TraceOperandKind.Cost:
                {
                    var now = op.Param == 1 || op.Param == 0 && s.CostNow;
                    if (!costs.TryGetValue((node.ObjectId, now, k), out var cost))
                    {
                        var moment = now ? AL.Services.AppClock.Now : node.Created;
                        var amounts = Amounts.Empty;
                        foreach (var mm in Measures.All)
                        {
                            if (node.Own[mm] is decimal d)
                            {
                                amounts = amounts.With(mm, d * (decimal)k);
                            }
                        }

                        var sum = CostsAtMoments(new[] { (node.ObjectId, node.ObjRef, (Amounts?)amounts, moment) }, s.MainCurrency, s.Residual)[0];
                        if (sum is decimal sv && s.StandardPrice is not null)
                        {
                            sum = s.StandardPrice(moment) is decimal p && p != 0m ? sv / p : null;
                        }

                        cost = sum is decimal c ? (double)c : null;
                        costs[(node.ObjectId, now, k)] = cost;
                    }

                    return cost;
                }

                default:
                    return null;
            }
        }

        // «[ВЫБРАННЫЙ ОБЪЕКТ]» – ТОЛЬКО КОРЕНЬ (решение пользователя, 18.10.2026; прежде в тот же день – корень и его предки/потомки по
        // материальным и трудовым связям): выбранный объект (у кучи – и взятая штука).
        bool IsSelected(int id) => id == rootId || id == q.RootId;

        string? selectedName = null;
        string? selectedSubjectName = null;
        bool SelectedInRelation(CharacteristicKey key, IReadOnlyList<string> values, int objectId)
        {
            if (key.Category is not (CharacteristicKey.ToolCategory or CharacteristicKey.TargetCategory)
                || key.Name != "Название") return IsSelected(objectId);

            // В трудовом отношении сравнивается название участника акта, а не объект строки.
            // Разные версии выбранного объекта сохраняют это название, как и обычный критерий словаря.
            selectedName ??= ReadHistoryObject(conn, q.RootId)?.Name.Trim() ?? string.Empty;
            return selectedName.Length > 0 && values.Any(value => string.Equals(value, selectedName, StringComparison.CurrentCultureIgnoreCase));
        }

        // УСЛОВИЕ «НЕ» (18.10.2026) – обратное.
        bool Matches(TraceCondition c, TraceNode node, Amounts values) => MatchesPlain(c, node) != c.Negated;

        bool MatchesPlain(TraceCondition c, TraceNode node)
        {
            if ((c.Key ?? TraceKeys.Legacy(c.Field)) is { } key)
            {
                var raw = node.Props.TryGetValue(CharacteristicKey.ColumnKey(key.Category, key.Name), out var pv) ? pv : string.Empty;
                var values = CharacteristicKey.SplitValues(raw).Select(s => s.Trim()).ToList();
                // «[ВЫБРАННЫЙ ОБЪЕКТ]» – корень у самого объекта, участник акта у трудовых отношений; «[ПУСТО]» – поле не заполнено; несколько значений
                // (партнёры по труду, 19.10.2026) – подходит любое.
                return c.Values.Any(v => v switch
                {
                    CharacteristicKey.SelectedObjectToken => SelectedInRelation(key, values, node.ObjectId),
                    CharacteristicKey.SelectedSubjectToken => TraceRelations.IsRole(key.Category) && key.Name == "Имя"
                        && selectedSubject is int sid
                        && (selectedSubjectName ??= SubjectNameTx(conn, null!, sid)).Length > 0
                        && values.Contains(selectedSubjectName, StringComparer.CurrentCultureIgnoreCase),
                    _ => values.Any(value => string.Equals((v ?? string.Empty).Trim(), value, StringComparison.CurrentCultureIgnoreCase)
                        || value.Length == 0 && string.Equals(v, CharacteristicKey.EmptyToken, StringComparison.Ordinal))
                });
            }

            return c.Values.Any(v => MatchesOne(c.Field, (v ?? string.Empty).Trim().ToLowerInvariant(), node));
        }

        var senderNames = new Dictionary<int, string>();
        string SourceOf(TraceNode node)
        {
            if (node.Boundary != LinkBoundary.Received || node.SenderId <= 0)
            {
                return node.Name.Trim();
            }

            if (!senderNames.TryGetValue(node.SenderId, out var name))
            {
                name = SubjectNameTx(conn, null!, node.SenderId);
                senderNames[node.SenderId] = name;
            }

            return name;
        }

        bool MatchesOne(string field, string v, TraceNode node)
        {
            switch (field)
            {
                // ПОЛУЧЕНИЕ ИЗВНЕ (прежде «Получен снаружи») – граница «получен извне» (от чужого или работника; свой – это «продолжение»). Вместо
                // «Действие = Передать/Получить»: действие блока цепляло и авто-соединение внутри сделки (О7).
                case "Получение извне":   // снято 13.10.2026 (= «Начало ветви = Получен извне»); прежние запросы
                case "Получен снаружи":
                    return v.StartsWith("да") == (node.Boundary == LinkBoundary.Received);
                // НАЧАЛО ВЕТВИ – граница узла (добавлен, получен извне, …): строка «Добавлено» себестоимости.
                case "Начало ветви":
                    return string.Equals(LinkWords.Start(node.Boundary), v, StringComparison.CurrentCultureIgnoreCase)
                           || string.Equals(LinkWords.Of(node.Boundary), v, StringComparison.CurrentCultureIgnoreCase);   // прежние слова
                // ИСТОЧНИК (13.10.2026) – как значение уровня: у полученного извне – отправитель, иначе – название узла.
                case "Источник":
                    return string.Equals(SourceOf(node), v, StringComparison.CurrentCultureIgnoreCase);
                case "Тип связи":
                    return node.Link is { } link && string.Equals(LinkWords.Of(link), v, StringComparison.CurrentCultureIgnoreCase);
                default:
                    return false;   // в образце не действует – окно предупреждает заранее
            }
        }

        PrefetchNodes(conn, new[] { rootId }, q.Upward || q.AllDirections);
        var root = Visit(rootId, rootShare, 0, string.Empty, null, null, false, rootChain: true, lots: rootLots);

        return new TraceResult(root, finds) { Visited = visited, Messages = messages };
    }

    /// <summary>Слова «Фт» по коду формата (1 – штучный … 8 – субъектный).</summary>
    public static readonly string[] FormatWords =
    {
        "штучный", "весовой", "денежный", "объёмный", "длина", "площадь", "абстрактный", "субъектный",
    };
}
