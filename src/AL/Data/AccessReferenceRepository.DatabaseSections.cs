using System.Data.OleDb;

namespace AL.Data;

public sealed partial class AccessReferenceRepository
{
    private const string ExportSectionsTable = "[AL_Разделы_экспорта]";
    private const string ExportSectionsName = "AL_Разделы_экспорта";
    private const string ObjectsExportSection = "objects";

    private void WriteExportSections(string path, IReadOnlyDictionary<string, string>? sections, bool includeObjects)
    {
        using var conn = OpenDatabaseFile(path);
        DropExportSections(conn);
        if (sections is null && includeObjects)
            return;

        using (var create = new OleDbCommand(
            $"CREATE TABLE {ExportSectionsTable} ([Раздел] TEXT(40), [Часть] LONG, [Данные] MEMO, PRIMARY KEY ([Раздел], [Часть]))", conn))
        {
            create.ExecuteNonQuery();
        }

        using var tx = conn.BeginTransaction();
        using var insert = new OleDbCommand($"INSERT INTO {ExportSectionsTable} VALUES (?, ?, ?)", conn, tx);
        var name = insert.Parameters.Add("?", OleDbType.VarWChar, 40);
        var index = insert.Parameters.Add("?", OleDbType.Integer);
        var value = insert.Parameters.Add("?", OleDbType.LongVarWChar);
        void Write(string section, string data)
        {
            const int chunk = 16000;
            name.Value = section;
            for (var start = 0; start < data.Length; start += chunk)
            {
                index.Value = start / chunk;
                value.Value = data.Substring(start, Math.Min(chunk, data.Length - start));
                insert.ExecuteNonQuery();
            }
        }

        if (includeObjects)
            Write(ObjectsExportSection, "true");
        if (sections is not null)
            foreach (var (section, data) in sections)
                Write(section, data);
        if (sections is not null && (sections.ContainsKey("balance") || sections.ContainsKey("trace"))
            && !sections.ContainsKey(ReportUnitTransfer.Section))
            Write(ReportUnitTransfer.Section, System.Text.Json.JsonSerializer.Serialize(
                GetExistingMeasureUnits().Select(ReportUnitTransfer.From).ToList()));
        tx.Commit();
    }

    private static IReadOnlyDictionary<string, string>? ReadExportSections(OleDbConnection conn)
    {
        if (!ColumnNamesOf(conn, ExportSectionsName).Any())
            return null;

        var parts = new Dictionary<string, System.Text.StringBuilder>(StringComparer.Ordinal);
        using var cmd = new OleDbCommand($"SELECT [Раздел], [Данные] FROM {ExportSectionsTable} ORDER BY [Раздел], [Часть]", conn);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var section = reader.GetString(0);
            if (!parts.TryGetValue(section, out var data))
                parts.Add(section, data = new());
            data.Append(reader.GetString(1));
        }
        reader.Close();
        var result = parts.ToDictionary(pair => pair.Key, pair => pair.Value.ToString(), StringComparer.Ordinal);
        // Old reports-only files contain the seed database, not the source unit dictionary.
        if (!result.ContainsKey(ReportUnitTransfer.Section) && result.ContainsKey(ObjectsExportSection)
            && (result.ContainsKey("balance") || result.ContainsKey("trace"))
            && ColumnNamesOf(conn, MeasureUnits.Table).Any())
            result[ReportUnitTransfer.Section] = System.Text.Json.JsonSerializer.Serialize(
                ReadUnits(conn, null).Select(ReportUnitTransfer.From).ToList());
        return result;
    }

    private static void DropExportSections(OleDbConnection conn)
    {
        if (ColumnNamesOf(conn, ExportSectionsName).Any())
        {
            using var cmd = new OleDbCommand($"DROP TABLE {ExportSectionsTable}", conn);
            cmd.ExecuteNonQuery();
        }
    }

    private void PreserveLocalOperators(string live, string staged)
    {
        using var source = OpenDatabaseFile(live);
        using var target = OpenDatabaseFile(staged);
        DropExportSections(target);
        if (!ColumnNamesOf(target, Operators.Table).Any())
        {
            using var create = new OleDbCommand(
                $"CREATE TABLE {OT} ({Q(Operators.Id)} COUNTER PRIMARY KEY, {Q(Operators.Login)} TEXT(255), {Q(Operators.Password)} TEXT(255))", target);
            create.ExecuteNonQuery();
            using var index = new OleDbCommand($"CREATE UNIQUE INDEX {Q("ix_" + Operators.Login)} ON {OT} ({Q(Operators.Login)})", target);
            index.ExecuteNonQuery();
        }

        using var tx = target.BeginTransaction();
        ClearOperatorAttribution(target, tx);
        using (var delete = new OleDbCommand($"DELETE FROM {OT}", target, tx))
            delete.ExecuteNonQuery();

        if (ColumnNamesOf(source, Operators.Table).Any())
        {
            var columns = $"{Q(Operators.Id)}, {Q(Operators.Login)}, {Q(Operators.Password)}";
            using var select = new OleDbCommand($"SELECT {columns} FROM {OT} ORDER BY {Q(Operators.Id)}", source);
            using var reader = select.ExecuteReader();
            using var insert = new OleDbCommand($"INSERT INTO {OT} ({columns}) VALUES (?, ?, ?)", target, tx);
            var id = insert.Parameters.Add("?", OleDbType.Integer);
            var login = insert.Parameters.Add("?", OleDbType.VarWChar, 255);
            var password = insert.Parameters.Add("?", OleDbType.VarWChar, 255);
            while (reader.Read())
            {
                id.Value = reader[0];
                login.Value = reader[1];
                password.Value = reader[2];
                insert.ExecuteNonQuery();
            }
        }
        tx.Commit();
    }

    private static void ClearOperatorAttribution(OleDbConnection conn, OleDbTransaction tx)
    {
        var schema = DatabaseSchema.Read(conn);
        foreach (var table in new[] { "Объекты", PriceCatalog.Archive })
        {
            if (!schema.TryGetValue(table, out var columns) || !columns.Contains(Operators.Column))
                continue;
            using var clear = new OleDbCommand(
                $"UPDATE {Q(table)} SET {Q(Operators.Column)} = NULL WHERE {Q(Operators.Column)} IS NOT NULL", conn, tx);
            clear.ExecuteNonQuery();
        }
    }
}
