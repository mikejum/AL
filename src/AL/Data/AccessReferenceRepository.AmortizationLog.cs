using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// ТРУДОВОЕ ВОЗДЕЙСТВИЕ «ОРУДИЕ → ПРЕДМЕТ» (решения пользователя, 03.10.2026; с 15.10.2026 – акты операции «Начислить труд»,
/// 34, OperationLabor; прежде – таблица «Амортизация»): пары «орудие → предмет», отчёт «Амортизация объекта», отмена воздействия.
/// </summary>
public sealed partial class AccessReferenceRepository
{

    /// <summary>
    /// АКТ ТРУДА – ОПЕРАЦИЯ «НАЧИСЛИТЬ ТРУД» (34; решения пользователя, 15.10.2026, см. OperationLabor): строки расхода и прихода –
    /// построчно (порядок строк «Группы»); у орудия выросло Ов, у предмета – Пв, сколько – разница «Стало» и «Было». Объект после
    /// воздействия – <c>In</c>, до – <c>Out</c>.
    /// </summary>
    internal readonly record struct LaborSide(int In, int Out, double Hours);

    internal sealed record LaborAct(int Operation, int Block, IReadOnlyList<LaborSide> Tools, IReadOnlyList<LaborSide> Targets);

    /// <summary>
    /// Акты труда: все либо только те, где участвуют объекты <paramref name="ids"/> (версии после воздействия). Отменённое
    /// воздействие не читается: его объекты сняты операцией «Отменить» (поля «Отмена» нет, 14.10.2026).
    /// </summary>
    private static List<LaborAct> LaborActsOf(OleDbConnection conn, IEnumerable<int>? ids = null)
    {
        var acts = new List<LaborAct>();
        var list = ids is null ? null : string.Join(",", ids.Distinct());
        if (list is { Length: 0 })
        {
            return acts;
        }

        var filter = list is null ? string.Empty
            : " AND op.[ID] IN (SELECT f2.[Операция] FROM [Фаза] AS f2 INNER JOIN [Группы] AS g2 ON g2.[Фаза] = f2.[ID] "
              + $"WHERE f2.[Расход] = False AND g2.[Объект] IN ({list}))";
        var rows = new Dictionary<int, (int Block, List<(int Id, double Consumed, double Spent)> Out, List<(int Id, double Consumed, double Spent)> In)>();
        using (var cmd = new OleDbCommand(
                   $"SELECT op.[ID], op.[Блок], f.[Расход], g.[Объект], o.{Q(Labor.ConsumedColumn)}, o.{Q(Labor.SpentColumn)} "
                   + "FROM (([Операции] AS op INNER JOIN [Фаза] AS f ON f.[Операция] = op.[ID]) "
                   + "INNER JOIN [Группы] AS g ON g.[Фаза] = f.[ID]) INNER JOIN [Объекты] AS o ON g.[Объект] = o.[ID] "
                   + $"WHERE op.[Номер операции] = {OperationLabor.Operation}{filter} ORDER BY g.[ID]", conn))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                var op = Convert.ToInt32(r[0]);
                if (!rows.TryGetValue(op, out var a))
                {
                    rows[op] = a = (r[1] is null or DBNull ? 0 : Convert.ToInt32(r[1]), new(), new());
                }

                var item = (Convert.ToInt32(r[3]), r[4] is null or DBNull ? 0d : Convert.ToDouble(r[4]),
                    r[5] is null or DBNull ? 0d : Convert.ToDouble(r[5]));
                (r[2] is not (null or DBNull) && Convert.ToBoolean(r[2]) ? a.Out : a.In).Add(item);
            }
        }

        var undone = UndoneObjects(conn);
        foreach (var (op, a) in rows)
        {
            if (a.In.Count == 0 || a.In.Count != a.Out.Count || a.In.Any(i => undone.Contains(i.Id)))
            {
                continue;
            }

            var tools = new List<LaborSide>();
            var targets = new List<LaborSide>();
            for (var i = 0; i < a.In.Count; i++)
            {
                var spent = a.In[i].Spent - a.Out[i].Spent;
                var consumed = a.In[i].Consumed - a.Out[i].Consumed;
                if (spent > 0.00005d)
                {
                    tools.Add(new LaborSide(a.In[i].Id, a.Out[i].Id, spent));
                }
                else if (consumed > 0.00005d)
                {
                    targets.Add(new LaborSide(a.In[i].Id, a.Out[i].Id, consumed));
                }
            }

            acts.Add(new LaborAct(op, a.Block, tools, targets));
        }

        return acts;
    }

    /// <summary>Действующие пары трудового воздействия и распределённое время.</summary>
    public IReadOnlyList<LaborPair> GetLaborPairs()
    {
        using var conn = OpenConnection();
        var pairs = new List<LaborPair>();
        foreach (var act in LaborActsOf(conn))
        {
            var total = act.Targets.Sum(y => y.Hours);
            if (total <= 0d) continue;
            foreach (var tool in act.Tools)
            foreach (var target in act.Targets)
                pairs.Add(new LaborPair(act.Operation, tool.In, target.In, tool.Hours * target.Hours / total));
        }
        return pairs;
    }

    /// <summary>
    /// Объекты, снятые отменой: расход операций «Отменить» (17) – прежний приход отменённых операций (см. UndoOperation).
    /// </summary>
    private static HashSet<int> UndoneObjects(OleDbConnection conn)
    {
        var result = new HashSet<int>();
        using var cmd = new OleDbCommand(
            "SELECT g.[Объект] FROM ([Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) "
            + "INNER JOIN [Операции] AS u ON f.[Операция] = u.[ID] WHERE u.[Номер операции] = 17 AND f.[Расход] = True", conn);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (r[0] is not (null or DBNull))
            {
                result.Add(Convert.ToInt32(r[0]));
            }
        }

        return result;
    }

}
