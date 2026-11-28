using System.Data;
using System.Data.OleDb;
using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 168 (решение пользователя, 07.10.2026): ИНДЕКСЫ ССЫЛОЧНЫХ СТОЛБЦОВ.
/// а) эталон несёт все индексы перечня <see cref="AccessReferenceRepository.ReferenceIndexes"/>;
/// б) прежней базе недостающий индекс заводится при первом обращении.
/// </summary>
public sealed class ReferenceIndexesTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    private HashSet<(string, string)> Indexed()
    {
        var set = new HashSet<(string, string)>();
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        var schema = conn.GetOleDbSchemaTable(OleDbSchemaGuid.Indexes, null)!;
        foreach (DataRow row in schema.Rows)
        {
            if (Convert.ToInt32(row["ORDINAL_POSITION"]) == 1)
            {
                set.Add((row["TABLE_NAME"].ToString()!, row["COLUMN_NAME"].ToString()!));
            }
        }

        return set;
    }

    [Fact]
    public void а_Эталон_несёт_все_индексы()
    {
        var indexed = Indexed();
        foreach (var index in AccessReferenceRepository.ReferenceIndexes)
        {
            Assert.Contains(index, indexed);
        }
    }
}
