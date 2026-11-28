using System.Data.OleDb;
using System.Globalization;

namespace AL.Data;

public sealed partial class AccessReferenceRepository
{
    /// <summary>Найти объекты фаз, в которых выбранный субъект записан в одной из заданных ролей.</summary>
    private static HashSet<int> TraceRelationSeeds(OleDbConnection conn, TraceRequest request, int subjectId)
    {
        var seeds = new HashSet<int>();
        foreach (var role in request.RelationRoles!)
        {
            var field = role switch
            {
                CharacteristicKey.SenderCategory => DealParty.Senders,
                CharacteristicKey.ReceiverCategory => DealParty.Receivers,
                CharacteristicKey.ConsumerCategory => DealParty.Consumers,
                _ => throw new ArgumentException($"Неизвестная роль субъекта: {role}.")
            };
            var expense = role != CharacteristicKey.SenderCategory;
            var date = expense ? "Дата выбытия" : "Дата создания";
            using var cmd = new OleDbCommand(
                "SELECT DISTINCT o.[ID] FROM ((([Фаза] AS ph INNER JOIN [Значения фазы] AS v ON ph.[ID] = v.[Фаза]) "
                + "INNER JOIN [Поля фазы] AS f ON v.[Поле] = f.[ID]) INNER JOIN [Группы] AS g ON ph.[ID] = g.[Фаза]) "
                + "INNER JOIN [Объекты] AS o ON g.[Объект] = o.[ID] "
                + $"WHERE ph.[Расход] = ? AND f.[Название поля] = ? AND v.[Значение] = ? AND o.[{date}] <= ? "
                + "ORDER BY o.[ID]", conn);
            cmd.Parameters.Add("?", OleDbType.Boolean).Value = expense;
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = field;
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = subjectId.ToString(CultureInfo.InvariantCulture);
            cmd.Parameters.Add("?", OleDbType.Date).Value = request.Moment ?? AL.Services.AppClock.Now;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                if (request.Cancelled?.Invoke() == true)
                    throw new OperationCanceledException(EscapeCancel.Reason);
                seeds.Add(Convert.ToInt32(reader[0]));
            }
        }

        seeds.Remove(request.RootId);
        return seeds;
    }
}
