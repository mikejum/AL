
namespace AL.Data;

/// <summary>
/// ПАКЕТНЫЕ ОБРАЩЕНИЯ ОКОН (ускорение, 07.10.2026): окна действий, сохраняя много записей, искали название, заводили
/// новое и запоминали единицу ПО ОДНОЙ записи – каждый раз новым соединением. Здесь то же самое для многих записей
/// сразу: одно соединение, запросы списком. Общие для всех окон.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>Сколько значений ставить в одно «IN (…)»: у Access предел длины запроса и числа параметров.</summary>
    private const int BatchChunk = 100;

    /// <inheritdoc />
    public IReadOnlyDictionary<string, int> FindIds(string tableName, string keyColumn, IEnumerable<string> keys)
    {
        // Сравнение – как у FindId (Access сравнивает текст без учёта регистра).
        var map = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
        var wanted = keys.Select(k => (k ?? string.Empty).Trim()).Where(k => k.Length > 0)
            .Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
        if (wanted.Count == 0)
        {
            return map;
        }

        using var conn = OpenConnection();
        foreach (var chunk in wanted.Chunk(BatchChunk))
        {
            using var cmd = new OleDbCommand(
                $"SELECT [ID], {Q(keyColumn)} FROM {Q(tableName)} WHERE {Q(keyColumn)} IN ({string.Join(", ", chunk.Select(_ => "?"))})",
                conn);
            foreach (var k in chunk)
            {
                cmd.Parameters.AddWithValue("?", k);
            }

            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r[0] is null or DBNull || r[1] is null or DBNull)
                {
                    continue;
                }

                var key = (r[1].ToString() ?? string.Empty).Trim();
                map.TryAdd(key, Convert.ToInt32(r[0]));
            }
        }

        return map;
    }
}
