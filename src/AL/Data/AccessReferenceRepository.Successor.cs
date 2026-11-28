using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// ПРЕЕМНИК ОБЪЕКТА ПОСЛЕ ОПЕРАЦИИ (решение пользователя, 21.10.2026: «если после выполнения операции объект не удаляется, то оставлять
/// фокус на нём»). Объект в наличии – он сам. Выбывший – объект прихода той операции, что его израсходовала, того же названия и того же
/// субъекта (у построчных операций – на той же позиции), и так дальше по цепочке («Изменить», «Начислить труд», авто-соединение и т. п.),
/// пока не встретится объект в наличии. Ушёл без такого преемника (удалён, передан, вошёл в другой объект) – null.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    public int? FindLiveSuccessor(int objectId)
    {
        using var conn = OpenConnection();
        var id = objectId;
        var visited = new HashSet<int>();
        while (visited.Add(id) && visited.Count <= 100)
        {
            using var cmd = new OleDbCommand(
                "SELECT [Объект], [Субъект], [Дата выбытия] FROM [Объекты] WHERE [ID] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                return null;
            }

            if (r["Дата выбытия"] is null or DBNull)
            {
                return id;
            }

            var catalogRef = r["Объект"];
            var subject = r["Субъект"];
            r.Close();

            var (opId, _, _) = FindPhaseOperation(conn, id, expense: true);
            if (opId == 0)
            {
                return null;
            }

            var expense = PhaseObjects(conn, opId, expense: true);
            var income = PhaseObjects(conn, opId, expense: false);
            var same = income.Where(o => SameNameAndSubject(conn, o, catalogRef, subject)).ToList();
            if (same.Count == 0)
            {
                return null;
            }

            // Построчная операция (списки равной длины) – преемник на той же позиции; иначе – первый того же названия.
            var position = expense.IndexOf(id);
            id = income.Count == expense.Count && position >= 0 && same.Contains(income[position]) ? income[position] : same[0];
        }

        return null;
    }

    private static bool SameNameAndSubject(OleDbConnection conn, int objectId, object catalogRef, object subject)
    {
        using var cmd = new OleDbCommand("SELECT [Объект], [Субъект] FROM [Объекты] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        using var r = cmd.ExecuteReader();
        return r.Read() && Equals(r["Объект"], catalogRef) && Equals(r["Субъект"], subject);
    }
}
