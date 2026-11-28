using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// РЁБРА ОБХОДА «ТРАССИРОВКИ» В ОБЕ СТОРОНЫ (решение пользователя, 14.10.2026: «Направление обхода» – вниз, в прошлое, либо вверх, в
/// будущее; всё прочее одинаково). Вниз – связи классификатора (ObjectLinksOf) как есть; вверх – ТЕ ЖЕ СВЯЗИ, ОБРАЩЁННЫЕ: потомок –
/// объект, у которого классификатор называет данный объект предком. Кандидаты в потомки – приход операции, израсходовавшей объект,
/// объекты, «наследующие» его (разборка), и объекты с партиями от него («Фифо», исток) – затем каждый сверяется классификатором.
/// Правило обхода – как вниз: по операции, создавшей объект-потомка, и типу связи.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>
    /// Ребро обхода: соседний объект, тип связи и доля w (как у классификатора: какая часть ПРЕДКА пришлась на потомка); правило –
    /// по операции <see cref="RuleOperation"/>, создавшей потомка; <see cref="Parents"/> – сколько предков у потомка.
    /// </summary>
    private sealed record TraceEdge(int OtherId, LinkKind Kind, double? Weight, int RuleOperation, int Parents, int RuleVariant = 0, string Note = "")
    {
        public TraceRuleKey RuleKey => TraceRuleKey.Of(RuleOperation, Kind, RuleVariant);
    }

    // Состав рёбер зависит от узла и направления, но не от доли корня или пройденного пути.
    // Предварительный и основной обходы используют одно чтение в области построения отчёта.
    private IReadOnlyList<TraceEdge> TraceEdgesOf(OleDbConnection conn, int id, ObjectLinks own, bool upward)
        => ScopeRead("trace-edges", $"{id}:{upward}", null, () => TraceEdgesCore(conn, id, own, upward));

    private List<TraceEdge> TraceEdgesCore(OleDbConnection conn, int id, ObjectLinks own, bool upward)
    {
        if (!upward)
        {
            return own.Links.Select(l => new TraceEdge(l.ParentId, l.Kind, l.Weight, own.OperationNumber, own.Links.Count, VariantOf(conn, l.Kind, l.ParentId), l.Note)).ToList();
        }

        var edges = new List<TraceEdge>();
        var candidates = ChildCandidates(conn, id);
        PrefetchNodes(conn, candidates, upward: true);   // кандидаты сверяются классификатором – одной пачкой (20.10.2026)
        foreach (var child in candidates)
        {
            var links = TraceLinksOf(conn, child);   // часть смешанной кучи – через целое (26.10.2026)
            edges.AddRange(links.Links.Where(l => l.ParentId == id)
                .Select(l => new TraceEdge(child, l.Kind, l.Weight, links.OperationNumber, links.Links.Count, VariantOf(conn, l.Kind, id), l.Note)));
        }

        return edges;
    }

    /// <summary>
    /// Вариант правила связи (16.10.2026): у актуализации – обязательство ли исполненный план (есть контрагент) либо необязательство.
    /// </summary>
    private static int VariantOf(OleDbConnection conn, LinkKind kind, int planId)
    {
        if (kind != LinkKind.PlanFulfilment)
        {
            return 0;
        }

        return ScopeRead("variant", planId.ToString(), null, () =>
        {
            using var cmd = new OleDbCommand("SELECT [Контрагент] FROM [Объекты] WHERE [ID] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = planId;
            return cmd.ExecuteScalar() is { } c and not DBNull ? 0 : TraceRuleKey.NonObligation;
        });
    }

    /// <summary>
    /// НАПРАВЛЕНИЯ РЁБЕР УЗЛА: обычно – одно (вниз либо вверх); «по всем направлениям до выбранного объекта» (22.10.2026) – оба.
    /// </summary>
    private static bool[] TraceDirections(TraceRequest q) => q.AllDirections ? new[] { false, true } : new[] { q.Upward };

    /// <summary>
    /// ВРЕМЕННЫЕ ГРАНИЦЫ ОБХОДА «ПО ВСЕМ НАПРАВЛЕНИЯМ» (решения пользователя, 22.10.2026, 25.10.2026): вниз (прошлое) – объекты,
    /// появившиеся не позже ДАТЫ-ВРЕМЕНИ ПАНЕЛИ «1. Объекты» (без панели – текущего момента; прежде – появления выбранной версии, и
    /// съеденное после её появления, но до текущего момента, не находилось); вверх (будущее) – не раньше её ВЫБЫТИЯ (прежде – появления:
    /// у текущего объекта находилось «будущее»; у невыбывшего обход вверх и не начинается). Без галочки границ нет.
    /// </summary>
    private Func<int, bool> TraceWindowOf(OleDbConnection conn, TraceRequest q)
    {
        if (q.RelationRoles is not null)
        {
            var cutoff = q.Moment ?? AL.Services.AppClock.Now;
            return id => ReadHistoryObject(conn, id) is not { } related || related.EditDate <= cutoff;
        }

        if (!q.AllDirections || ReadHistoryObject(conn, q.RootId) is not { } root)
        {
            return _ => true;
        }

        var moment = q.Upward ? root.Departed ?? DateTime.MaxValue : q.Moment ?? AL.Services.AppClock.Now;
        return id => ReadHistoryObject(conn, id) is not { } o || (q.Upward ? o.EditDate >= moment : o.EditDate <= moment);
    }

    /// <summary>Объекты, которые могут быть потомками: приход операции-расходователя, «наследующие», с партиями от объекта.</summary>
    private static List<int> ChildCandidates(OleDbConnection conn, int id)
        => new(ScopeRead("children", id.ToString(), null, () => ChildCandidatesCore(conn, id)));

    private static List<int> ChildCandidatesCore(OleDbConnection conn, int id)
    {
        var list = new List<int>();
        var used = FindPhaseOperation(conn, id, expense: true);
        if (used.OperationId > 0)
        {
            list.AddRange(PhaseObjects(conn, used.OperationId, expense: false));
        }

        void Add(string sql)
        {
            try
            {
                using var cmd = new OleDbCommand(sql, conn);
                cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    if (r[0] is not (null or DBNull))
                    {
                        list.Add(Convert.ToInt32(r[0]));
                    }
                }
            }
            catch
            {
                // столбца или таблицы нет (старая база) – кандидатов этого вида нет
            }
        }

        Add("SELECT [ID] FROM [Объекты] WHERE [Наследует] = ?");
        Add("SELECT DISTINCT [Объект] FROM [Фифо] WHERE [Исток] = ?");
        return list.Where(c => c != id).Distinct().ToList();
    }

    /// <summary>
    /// ДОЛЯ ПОТОМКА, ПРИХОДЯЩАЯСЯ НА ПРЕДКА (обход вверх): потомок с одним предком – весь от него (1); с несколькими – w × величина
    /// предка ÷ величина потомка в общем измерителе (одноимённые – собственный измеритель потомка, иначе сохраняющий: масса, объём,
    /// длина, площадь); общего измерителя нет – null («?»).
    /// </summary>
    private double? ForwardShare(OleDbConnection conn, int parentId, int childId, double? w, int parents)
    {
        if (parents <= 1)
        {
            return 1d;
        }

        if (w is not double weight || ReadHistoryObject(conn, parentId) is not { } parent
            || ReadHistoryObject(conn, childId) is not { } child)
        {
            return null;
        }

        var candidates = parent.ObjRef == child.ObjRef
            ? Measures.All.Where(m => child.Values.Value(m) != 0m).Take(1)
            : Measures.Conserved.OrderBy(m => m == Measures.Mass ? 0 : 1).AsEnumerable();
        foreach (var m in candidates)
        {
            var p = Math.Abs((double)parent.Values.Value(m));
            var c = Math.Abs((double)child.Values.Value(m));
            if (p > 1e-12 && c > 1e-12)
            {
                return weight * p / c;
            }
        }

        return null;
    }
}
