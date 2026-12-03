using System.Data;
using System.Data.OleDb;

namespace AL.Data;

public sealed partial class AccessReferenceRepository
{
    // У свойств фаз/операций значения лежат в общем текстовом хранилище.
    // Ссылка хранит уникальное имя субъекта; переименование каскадируется в той же
    // транзакции. Справочники и зависимые ветви используют обычные столбцы LONG.
    private static HashSet<int> SubjectFieldIds(OleDbConnection conn, OleDbTransaction? tx, string table)
    {
        if (tx is not null && MemoryOf(tx).SubjectFields.TryGetValue(table, out var cached)) return cached;
        using var cmd = new OleDbCommand($"SELECT * FROM {Q(table)}", conn, tx);
        using var reader = cmd.ExecuteReader();
        var ids = new HashSet<int>();
        if (tx is not null) MemoryOf(tx).SubjectFields[table] = ids;
        if (!Enumerable.Range(0, reader.FieldCount).Any(i => reader.GetName(i) == SubjectLink.TypeColumn)) return ids;
        while (reader.Read())
            if (reader[SubjectLink.TypeColumn] is true) ids.Add(Convert.ToInt32(reader["ID"]));
        return ids;
    }

    private static void ValidateSubjectFieldValue(OleDbConnection conn, OleDbTransaction tx, string table,
        (string col, OleDbType type, object? val)[] fields)
    {
        if (table is not ("Значения фазы" or "Значения операции")) return;
        var id = fields.FirstOrDefault(f => f.col == "Поле").val;
        if (id is null or DBNull) return;
        var meta = table == "Значения фазы" ? "Поля фазы" : "Поля операции";
        if (!SubjectFieldIds(conn, tx, meta).Contains(Convert.ToInt32(id))) return;
        var value = TextNorm.Normalize(fields.FirstOrDefault(f => f.col == "Значение").val?.ToString() ?? "");
        if (value.Length == 0) return;
        using var cmd = new OleDbCommand($"SELECT COUNT(*) FROM {Q(SubjectSide.Table)} WHERE [Имя] = ?", conn, tx);
        cmd.Parameters.AddWithValue("?", value);
        if (Convert.ToInt32(cmd.ExecuteScalar()) == 0) throw new InvalidOperationException(SubjectLink.UnknownSubject(value));
    }

    private static void RenameSubjectFieldValues(OleDbConnection conn, OleDbTransaction? tx, string oldName, string newName)
    {
        foreach (var (meta, values) in new[] { ("Поля фазы", "Значения фазы"), ("Поля операции", "Значения операции") })
        {
            var ids = SubjectFieldIds(conn, tx, meta);
            if (ids.Count == 0) continue;
            using var cmd = new OleDbCommand($"UPDATE {Q(values)} SET [Значение] = ? WHERE [Значение] = ? AND [Поле] IN ({string.Join(",", ids)})", conn, tx);
            cmd.Parameters.AddWithValue("?", newName);
            cmd.Parameters.AddWithValue("?", oldName);
            cmd.ExecuteNonQuery();
        }
    }

    private static void RenameSubjectFieldsInRows(OleDbConnection conn, OleDbTransaction? tx, DataTable data)
    {
        var changes = new List<(string Temporary, string Name)>();
        foreach (DataRow row in data.Rows)
            if (row.RowState == DataRowState.Modified && row.HasVersion(DataRowVersion.Original))
            {
                var before = row["Имя", DataRowVersion.Original]?.ToString() ?? "";
                var after = row["Имя"]?.ToString() ?? "";
                if (before == after) continue;
                var temporary = Guid.NewGuid().ToString("N");
                RenameSubjectFieldValues(conn, tx, before, temporary);
                changes.Add((temporary, after));
            }
        // Одновременные A→B и B→C не должны перепривязывать ссылки A к субъекту C.
        foreach (var (temporary, name) in changes) RenameSubjectFieldValues(conn, tx, temporary, name);
    }
}
