using System.Data.OleDb;
using System.Text.Json;
using AL.Services;

namespace AL.Data;

/// <summary>Шаблоны операций (см. <see cref="OperationTemplates"/>; решения пользователя, 22.10.2026).</summary>
public sealed partial class AccessReferenceRepository
{
    private static string TT => Q(OperationTemplates.Table);

    private bool _templatesTableChecked;

    /// <summary>
    /// Таблица заводится при открытии, если её нет (ошибка пользователя, 22.10.2026): эталон её несёт, а рабочие базы, заведённые до
    /// 22.10.2026, – нет, и шаблон молча не сохранялся. Описания полей – только в эталоне.
    /// </summary>
    private void EnsureTemplatesTable()
    {
        if (_templatesTableChecked)
        {
            return;
        }

        _templatesTableChecked = true;
        try
        {
            using (var conn = new OleDbConnection(ConnectionString))
            {
                conn.Open();
                if (!ColumnNamesOf(conn, ObjectStorage.Table).Any())
                {
                    _templatesTableChecked = false;   // базы ещё нет
                    return;
                }

                var columns = ColumnNamesOf(conn, OperationTemplates.Table).ToList();
                if (columns.Count > 0)
                {
                    if (!columns.Contains(OperationTemplates.Parts, StringComparer.OrdinalIgnoreCase))
                    {
                        using var addParts = new OleDbCommand($"ALTER TABLE {TT} ADD COLUMN {Q(OperationTemplates.Parts)} MEMO", conn);
                        addParts.ExecuteNonQuery();
                    }

                    return;
                }
            }

            ExecuteDdl($"CREATE TABLE {TT} ({Q(OperationTemplates.Id)} COUNTER CONSTRAINT [pk_Шаблоны] PRIMARY KEY, "
                + $"{Q(OperationTemplates.Operation)} LONG, {Q(OperationTemplates.Name)} TEXT(255), {Q(OperationTemplates.Parts)} MEMO)");
            ExecuteDdl($"CREATE INDEX {Q("ix_" + OperationTemplates.Operation)} ON {TT} ({Q(OperationTemplates.Operation)})");
            DebugLog.Write("шаблоны: таблица «Шаблоны» заведена");
        }
        catch (Exception ex)
        {
            _templatesTableChecked = false;
            DebugLog.Write($"шаблоны: таблица не заведена – {ex.Message}");
        }
    }

    /// <summary>Шаблоны в порядке списка (по ключу).</summary>
    public IReadOnlyList<OperationTemplate> GetTemplates()
    {
        using var conn = OpenConnection();
        return ReadTemplates(conn);
    }

    private static List<OperationTemplate> ReadTemplates(OleDbConnection conn, OleDbTransaction? tx = null)
    {
        var list = new List<OperationTemplate>();
        using var cmd = new OleDbCommand(
            $"SELECT {Q(OperationTemplates.Id)}, {Q(OperationTemplates.Operation)}, {Q(OperationTemplates.Name)}, {Q(OperationTemplates.Parts)} FROM {TT} "
            + $"ORDER BY {Q(OperationTemplates.Id)}", conn, tx);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new OperationTemplate(Convert.ToInt32(r[0]),
                r[1] is null or DBNull ? 0 : Convert.ToInt32(r[1]),
                r[2] is null or DBNull ? string.Empty : r[2].ToString()!.Trim(),
                r.IsDBNull(3) ? null : JsonSerializer.Deserialize<string[]>(r.GetString(3))));
        }

        return list;
    }

    /// <summary>Шаблон с этим названием (без учёта регистра) либо null.</summary>
    public OperationTemplate? FindTemplate(string name)
    {
        var needle = name.Trim();
        return GetTemplates().FirstOrDefault(t => string.Equals(t.Name, needle, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>Записать шаблон: название занято – шаблон перезаписывается (новая операция-образец), иначе – новый в конце списка.</summary>
    public void SaveTemplate(string name, int operationId, IReadOnlyList<string>? parts = null, bool overwrite = true)
    {
        var clean = name.Trim();
        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            var templates = ReadTemplates(conn, tx);
            if (parts is not null)
            {
                var available = templates.Where(t => !t.Composite).Select(t => t.Name)
                    .ToHashSet(StringComparer.CurrentCultureIgnoreCase);
                if (parts.FirstOrDefault(part => !available.Contains(part)) is { } missing)
                {
                    throw new InvalidOperationException(Lang.F("Шаблон «{0}» не найден.", missing));
                }
            }

            var existing = templates.FirstOrDefault(t => string.Equals(t.Name, clean, StringComparison.CurrentCultureIgnoreCase));
            if (existing is not null)
            {
                if (!overwrite || existing.Composite != (parts is not null))
                {
                    throw new InvalidOperationException(Lang.F("Шаблон с названием «{0}» уже имеется.", clean));
                }

                WriteTemplate(conn, tx, new OperationTemplate(existing.Id, operationId, clean, parts), existing.Id);
            }
            else
            {
                using var ins = new OleDbCommand(
                    $"INSERT INTO {TT} ({Q(OperationTemplates.Operation)}, {Q(OperationTemplates.Name)}, {Q(OperationTemplates.Parts)}) VALUES (?, ?, ?)", conn, tx);
                ins.Parameters.AddWithValue("@o", operationId);
                ins.Parameters.AddWithValue("@n", clean);
                AddTemplateParts(ins, parts);
                ins.ExecuteNonQuery();
            }

            CommitTx(conn, tx);
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }

    /// <summary>Переименовать шаблон (проверку названия делает окно).</summary>
    public void RenameTemplate(int id, string name)
    {
        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            var templates = ReadTemplates(conn, tx);
            if (templates.FirstOrDefault(t => t.Id == id) is { } target)
            {
                var clean = name.Trim();
                bool Matches(string part) => string.Equals(part, target.Name, StringComparison.CurrentCultureIgnoreCase);
                WriteTemplate(conn, tx, target with { Name = clean }, id);
                foreach (var template in templates.Where(t => t.Parts?.Any(Matches) == true))
                {
                    var parts = template.Parts!.Select(part => Matches(part) ? clean : part).ToArray();
                    WriteTemplate(conn, tx, template with { Parts = parts }, template.Id);
                }
            }

            CommitTx(conn, tx);
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }

    /// <summary>Удалить шаблоны.</summary>
    public void DeleteTemplates(IEnumerable<int> ids)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0)
        {
            return;
        }

        using var conn = OpenConnection();
        using var cmd = new OleDbCommand(
            $"DELETE FROM {TT} WHERE {Q(OperationTemplates.Id)} IN ({string.Join(",", list)})", conn);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// НОВЫЙ ПОРЯДОК СПИСКА: шаблоны (ключи – в нужном порядке) раскладываются по ключам по возрастанию – содержимое строк переписывается
    /// одной транзакцией (порядок – порядок ключей, поля «Порядок» нет).
    /// </summary>
    public void ReorderTemplates(IReadOnlyList<int> orderedIds)
    {
        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            var current = ReadTemplates(conn, tx).ToDictionary(t => t.Id);
            var order = orderedIds.Where(current.ContainsKey).Distinct().ToList();
            var slots = order.OrderBy(i => i).ToList();
            for (var i = 0; i < order.Count; i++)
            {
                WriteTemplate(conn, tx, current[order[i]], slots[i]);
            }

            CommitTx(conn, tx);
        }
        catch
        {
            tx.Rollback();
            throw;
        }
    }

    private static void WriteTemplate(OleDbConnection conn, OleDbTransaction tx, OperationTemplate template, int id)
    {
        using var cmd = new OleDbCommand(
            $"UPDATE {TT} SET {Q(OperationTemplates.Operation)} = ?, {Q(OperationTemplates.Name)} = ?, {Q(OperationTemplates.Parts)} = ? "
            + $"WHERE {Q(OperationTemplates.Id)} = ?", conn, tx);
        cmd.Parameters.AddWithValue("@o", template.OperationId);
        cmd.Parameters.AddWithValue("@n", template.Name);
        AddTemplateParts(cmd, template.Parts);
        cmd.Parameters.AddWithValue("@id", id);
        cmd.ExecuteNonQuery();
    }

    private static void AddTemplateParts(OleDbCommand cmd, IReadOnlyList<string>? parts)
    {
        cmd.Parameters.Add("@parts", OleDbType.LongVarWChar).Value =
            parts is null ? DBNull.Value : JsonSerializer.Serialize(parts);
    }

    /// <summary>Наибольший ключ «Операционных блоков» (0 – блоков нет): рубеж перед записью операции окном.</summary>
    public int LastBlockId()
    {
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand("SELECT MAX([ID]) FROM [Операционные блоки]", conn);
        return cmd.ExecuteScalar() is { } v and not DBNull ? Convert.ToInt32(v) : 0;
    }

    /// <summary>
    /// ОСНОВНАЯ ОПЕРАЦИЯ ЗАПИСИ ОКНА: первая пользовательская операция (Создание = 0) первого блока после рубежа
    /// <paramref name="blockMarker"/>; записи не было (отказ, откат) – null.
    /// </summary>
    public int? MainOperationAfter(int blockMarker)
    {
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand(
            "SELECT TOP 1 o.[ID] FROM [Операции] AS o WHERE o.[Блок] > ? AND (o.[Создание] IS NULL OR o.[Создание] = 0) "
            + "ORDER BY o.[Блок], o.[ID]", conn);
        cmd.Parameters.AddWithValue("@b", blockMarker);
        return cmd.ExecuteScalar() is { } v and not DBNull ? Convert.ToInt32(v) : null;
    }
}
