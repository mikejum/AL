using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// ДОЛЯ УЗЛА ПРИ ТРУДОВЫХ СВЯЗЯХ – РАСКЛАДКА ПВ ПО ПРОИСХОЖДЕНИЮ (решения пользователя, 25.10.2026; возвращён расчёт f = H / Пв,
/// снятый 17.10.2026, – долей узла в столбцах Ов и Пв, а не отдельным измерителем: Ов орудия и Пв предмета – одно и то же). Только связи «Орудие – предмет» и «Предмет – орудие»: обход «Расход – приход»
/// не затронут (решение пользователя). Пв версии объекта складывается из составляющих, которые Система уже записала:
///   • унаследованное по связям «приход – расход» (классификатор связей): один предок – всё Пв предка, несколько – Пв предка × его доля;
///   • полученное в акте «Начислить труд» (34), где узел – предмет: прибавка делится между орудиями акта по их начислениям Ов (орудие –
///     его версия «Было»).
/// Доля составляющей c = её часы ÷ max(Пв узла, сумма составляющих) (остаток – правка Пв в «Изменить» – ничей). Число – свойство узла,
/// а не пути: тем же числом при любом пути к узлу.
///   • «Орудие ⭢ Предмет»: часы узла – сколько часов работы выбранного объекта в его Пв: u(узел) = Σ c × u(составляющая), у орудия –
///     версии выбранного объекта u = 1 (его работа), у прочих орудий u = часы ÷ Пв (вещь-орудие умножает вложенный в неё труд).
///     У версий самого выбранного объекта – его Ов (сделанная им работа).
///   • «Предмет ⭠ Орудие»: часы узла – сколько часов Пв выбранного объекта пришло от этого узла: Пв корня раскладывается назад по
///     тем же долям (к орудию – и дальше в его Пв, f может быть больше единицы).
/// КОНЕЦ – ТОЛЬКО НА ВЫБРАННОМ ОБЪЕКТЕ (решение пользователя, 25.10.2026; прежде граница – свой человек, «живой труд»): люди
/// проходятся, как вещи; версия выбранного объекта в роли орудия не раскладывается дальше – иначе счёт замкнулся бы на себя.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>Составляющая Пв узла: откуда, сколько часов и пришла ли от орудия акта «Начислить труд».</summary>
    private readonly record struct HoursPart(int OtherId, double Hours, bool Tool, int AfterId = 0);

    /// <summary>Наибольшее число узлов раскладки (страховка на очень большой базе).</summary>
    private const int RootHoursBudget = TraceNodeBudget;

    /// <summary>Пв узла и его составляющие (прежний LaborPartsDown, 16.10.2026).</summary>
    private (double Consumed, List<HoursPart> Parts) HoursPartsOf(OleDbConnection conn, int id)
    {
        var links = TraceLinksOf(conn, id);
        var consumed = ReadLabor(conn, null, id).Consumed;
        var parts = new List<HoursPart>();
        foreach (var l in links.Links)
        {
            var weight = links.Links.Count == 1 ? 1d : l.Weight ?? 1d;
            parts.Add(new HoursPart(l.ParentId, ReadLabor(conn, null, l.ParentId).Consumed * weight, false));
        }

        // Узел – предмет акта «Начислить труд»: прибавка Пв – от орудий акта (построчно: «Было» – расход, «Стало» – приход).
        if (links.OperationNumber == OperationLabor.Operation && links.OperationId > 0)
        {
            var before = PhaseObjectsTx(conn, null, links.OperationId, expense: true);
            var after = PhaseObjectsTx(conn, null, links.OperationId, expense: false);
            var at = after.IndexOf(id);
            if (at >= 0 && at < before.Count)
            {
                var gained = consumed - ReadLabor(conn, null, before[at]).Consumed;
                var tools = new List<(int Id, int After, double Spent)>();
                for (var i = 0; i < before.Count && i < after.Count; i++)
                {
                    var spent = ReadLabor(conn, null, after[i]).Spent - ReadLabor(conn, null, before[i]).Spent;
                    if (WorkTimeRule.Units(spent) > 0L)
                    {
                        tools.Add((before[i], after[i], spent));
                    }
                }

                var total = tools.Sum(t => t.Spent);
                if (WorkTimeRule.Units(gained) > 0L && total > 0d)
                {
                    parts.AddRange(tools.Select(t => new HoursPart(t.Id, gained * t.Spent / total, true, t.After)));
                }
            }
        }

        return (consumed, parts);
    }

    /// <summary>Доли составляющих узла: часы составляющей ÷ max(Пв узла, сумма составляющих).</summary>
    private List<(HoursPart Part, double Share)> HoursSharesOf(OleDbConnection conn, int id)
    {
        var (consumed, parts) = HoursPartsOf(conn, id);
        var divisor = Math.Max(consumed, parts.Sum(p => p.Hours));
        return divisor <= 0d
            ? new List<(HoursPart, double)>()
            : parts.Where(p => p.Hours > 0d).Select(p => (p, p.Hours / divisor)).ToList();
    }


    /// <summary>Версия «Было» узла в построчной операции, которой он создан (9, 15, 34); нет – null.</summary>
    private int? RowWisePrevOf(OleDbConnection conn, int id)
    {
        var links = TraceLinksOf(conn, id);
        if (!OperationLabor.IsRowWise(links.OperationNumber) || links.OperationId <= 0)
        {
            return null;
        }

        var before = PhaseObjectsTx(conn, null, links.OperationId, expense: true);
        var after = PhaseObjectsTx(conn, null, links.OperationId, expense: false);
        var at = after.IndexOf(id);
        return at >= 0 && at < before.Count ? before[at] : null;
    }

    /// <summary>
    /// ДОЛЯ ВЫБРАННОГО ОБЪЕКТА В ТРУДЕ УЗЛОВ (решения пользователя, 25.10.2026): Пв и Ов узла, пришедшие от выбранного объекта, – общая
    /// величина и прирост в операции, которой узел создан (разность с версией «Было» построчной операции; у прочих – ноль). Счёт –
    /// по требованию, с памятью на обход. <paramref name="rootShare"/> – доля корня (одна штука кучи); null – «?».
    /// </summary>
    private Func<int, (Labor Total, Labor Gain)?> RootLaborCalculator(OleDbConnection conn, int rootId, int rootRef, double? rootShare,
        bool toTools, Action? limitReached = null)
    {
        int RefOf(int id) => ReadHistoryObject(conn, id)?.ObjRef ?? 0;
        Func<int, Labor> total;
        if (toTools)
        {
            // «Предмет ⭠ Орудие»: Пв выбранного – назад по долям, в порядке убывания ключа (составляющая старше узла – её ключ меньше), так
            // каждый узел раскладывается, получив всё, что ему пришло. ПОТОК (hours) – Пв, ушедшее в выбранный объект через узел (у орудия –
            // его версия «Было», дальше в его Пв); РАБОТА (work) – часы, отданные орудием в акте, – у его версии «Стало».
            var hours = new Dictionary<int, double> { [rootId] = ReadLabor(conn, null, rootId).Consumed };
            var work = new Dictionary<int, double>();
            void Add(Dictionary<int, double> map, int key, double value) => map[key] = (map.TryGetValue(key, out var v) ? v : 0d) + value;
            var queue = new SortedSet<int>(Comparer<int>.Create((a, b) => b.CompareTo(a))) { rootId };
            var budget = RootHoursBudget;
            while (queue.Count > 0 && --budget >= 0)
            {
                var id = queue.Min;
                queue.Remove(id);
                if (hours[id] <= 0d)
                {
                    continue;
                }

                foreach (var (part, share) in HoursSharesOf(conn, id))
                {
                    if (part.Tool)
                    {
                        Add(work, part.AfterId, hours[id] * share);
                        // Собственная работа выбранного объекта — конец только этого трудового перехода.
                        // Та же версия может нести независимое Пв по обычной связи: его нужно продолжить,
                        // не добавляя к нему часы собственной работы и не останавливая весь узел.
                        if (RefOf(part.OtherId) == rootRef)
                        {
                            continue;
                        }
                    }

                    Add(hours, part.OtherId, hours[id] * share);
                    queue.Add(part.OtherId);
                }
            }

            if (queue.Count > 0) limitReached?.Invoke();

            // Ов – работа орудия, накопленная по его версиям (как и само Ов); Пв – поток, если у узла есть Пв (человек, только работавший, Пв
            // не несёт).
            var spentMemo = new Dictionary<int, double>();
            double Spent(int id)
            {
                if (!spentMemo.TryGetValue(id, out var s))
                {
                    spentMemo[id] = 0d;   // страховка от цикла
                    s = (work.TryGetValue(id, out var w) ? w : 0d) + (RowWisePrevOf(conn, id) is int prev ? Spent(prev) : 0d);
                    spentMemo[id] = s;
                }

                return s;
            }

            total = id => new Labor(
                ReadLabor(conn, null, id).Consumed > 0d && hours.TryGetValue(id, out var h) ? h : 0d,
                Spent(id));
        }
        else
        {
            // «Орудие ⭢ Предмет»: u(узел) – доля Пв узла, пришедшая от работы выбранного объекта; у прочих орудий она же – доля их работы
            // (вещь-орудие умножает вложенный в неё труд). Версии самого выбранного объекта: Ов – его работа целиком, Пв – та его часть, что
            // вернулась к нему через других (съел помидор, над которым сам работал; решение пользователя, 25.10.2026; прежде – ноль).
            var memo = new Dictionary<int, double>();
            var inProgress = new HashSet<int>();
            var left = RootHoursBudget;
            double U(int id)
            {
                if (memo.TryGetValue(id, out var known))
                {
                    return known;
                }

                if (inProgress.Contains(id))
                {
                    return 0d;
                }
                if (--left < 0)
                {
                    limitReached?.Invoke();
                    return 0d;
                }
                inProgress.Add(id);

                try
                {
                    var u = 0d;
                    // Без Пв работы выбранного в объекте нет. Отсечения «объект старше выбранного» нет: операции бывают задним числом.
                    if (ReadLabor(conn, null, id).Consumed > 0d)
                    {
                        foreach (var (part, share) in HoursSharesOf(conn, id))
                        {
                            u += share * (part.Tool && RefOf(part.OtherId) == rootRef ? 1d : U(part.OtherId));
                        }
                    }

                    memo[id] = u;
                    return u;
                }
                finally
                {
                    inProgress.Remove(id);
                }
            }

            total = id =>
            {
                var labor = ReadLabor(conn, null, id);
                return RefOf(id) == rootRef ? new Labor(labor.Consumed * U(id), labor.Spent) : labor.Times(U(id));
            };
        }

        var totals = new Dictionary<int, Labor>();
        Labor Total(int id)
        {
            if (!totals.TryGetValue(id, out var t))
            {
                t = total(id);
                totals[id] = t;
            }

            return t;
        }

        return id =>
        {
            if (rootShare is not double k)
            {
                return null;
            }

            var t = Total(id);
            var gain = RowWisePrevOf(conn, id) is int prev ? t - Total(prev) : Labor.Zero;
            return (t.Times(k), gain.Times(k));
        };
    }
}
