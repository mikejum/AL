using System.Data.OleDb;
using AL.Services;

namespace AL.Data;

public sealed partial class AccessReferenceRepository
{
    /// <summary>Материальные компоненты операции. Раздельные пары не превращаются в «много ко многим».</summary>
    private Dictionary<(int Operation, int Object, bool Expense), string> ReadMaterialTransformations(
        OleDbConnection conn, IReadOnlyCollection<int> operationIds, IReadOnlyDictionary<int, int> numbers)
    {
        var result = new Dictionary<(int, int, bool), string>();
        var operations = new Dictionary<int, HashSet<(bool Expense, int Object)>>();
        using (var cmd = new OleDbCommand(
            "SELECT DISTINCT f.[Операция] AS Op, f.[Расход] AS Ex, g.[Объект] AS Obj "
            + "FROM ([Фаза] AS f INNER JOIN [Группы] AS g ON g.[Фаза] = f.[ID]) "
            + "INNER JOIN [Объекты] AS ob ON g.[Объект] = ob.[ID] "
            + $"WHERE f.[Операция] IN ({string.Join(",", operationIds)}) AND {Measures.NoNegativeSql("ob")}", conn))
        using (var reader = cmd.ExecuteReader())
        {
            while (reader.Read())
            {
                var op = Convert.ToInt32(reader["Op"]);
                if (!operations.TryGetValue(op, out var nodes)) operations[op] = nodes = new();
                nodes.Add((Convert.ToBoolean(reader["Ex"]), Convert.ToInt32(reader["Obj"])));
            }
        }

        foreach (var (op, nodes) in operations)
        {
            var number = numbers.GetValueOrDefault(op);
            var graph = nodes.ToDictionary(n => n, _ => new HashSet<(bool Expense, int Object)>());
            var sources = nodes.Where(n => n.Expense).Select(n => n.Object).ToHashSet();
            foreach (var output in nodes.Where(n => !n.Expense))
            {
                // Используем общие материальные соответствия: пары «Изменить»/труда/финальной разборки,
                // остатки актуализации, а также обычные соединения и разделения.
                var parents = RelatedByOperation(conn, output.Object, ReadObjectRef(conn, output.Object),
                    op, number, forward: false);
                foreach (var input in parents.Where(sources.Contains))
                {
                    if (OperationVerbs.IsTransfer(number)
                        && (!IsOwnSubjectTx(conn, null, ReadSubjectOf(conn, input))
                            || !IsOwnSubjectTx(conn, null, ReadSubjectOf(conn, output.Object)))) continue;
                    var source = (Expense: true, Object: input);
                    graph[source].Add(output);
                    graph[output].Add(source);
                }
            }

            var visited = new HashSet<(bool Expense, int Object)>();
            foreach (var start in nodes)
            {
                if (!visited.Add(start)) continue;
                var component = new List<(bool Expense, int Object)>();
                var queue = new Queue<(bool Expense, int Object)>();
                queue.Enqueue(start);
                while (queue.TryDequeue(out var node))
                {
                    component.Add(node);
                    foreach (var neighbor in graph[node])
                        if (visited.Add(neighbor)) queue.Enqueue(neighbor);
                }
                var inputs = component.Count(n => n.Expense);
                var outputs = component.Count - inputs;
                var type = OperationTransform.NameOf(inputs, outputs, rowWise: false);
                if (inputs > 1 && outputs > 1)
                    DebugLog.Write($"тип преобразования операции {op}: неоднозначная материальная связь {inputs} → {outputs}");
                foreach (var node in component) result[(op, node.Object, node.Expense)] = type;
            }
        }
        return result;
    }
}