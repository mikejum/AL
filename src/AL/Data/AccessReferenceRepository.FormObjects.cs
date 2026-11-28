
namespace AL.Data;

public sealed partial class AccessReferenceRepository
{
    /// <inheritdoc />
    public IReadOnlyList<(int Id, string Name)> GetTraceableObjects()
    {
        // Отрицательный объект не трассируется (как кнопка «Трассировки» в «1. Объекты»); выбывшие и плановые не предлагаются.
        var result = new List<(int, string)>();
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand(
            "SELECT o.[ID], c.[Название] FROM [Объекты] AS o INNER JOIN [Справочник объектов] AS c ON o.[Объект] = c.[ID] "
            + $"WHERE o.[Дата выбытия] IS NULL AND (o.[Плановый] = False OR o.[Плановый] IS NULL) AND {Measures.NoNegativeSql("o")} "
            + "ORDER BY c.[Название], o.[ID]", conn);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            result.Add((Convert.ToInt32(r[0]), r[1]?.ToString()?.Trim() ?? string.Empty));
        }

        return result;
    }
}
