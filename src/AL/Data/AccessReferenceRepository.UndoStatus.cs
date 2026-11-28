using System.Data.OleDb;

namespace AL.Data;

public sealed partial class AccessReferenceRepository
{
    private const string UndoneOperationMessage = "Операция уже отменена.";
    private readonly object _undoSchemaLock = new();
    private volatile bool _undoBlockColumnChecked;

    private void EnsureUndoBlockColumn()
    {
        if (_undoBlockColumnChecked)
        {
            return;
        }

        lock (_undoSchemaLock)
        {
            if (_undoBlockColumnChecked)
            {
                return;
            }

            using var conn = new OleDbConnection(ConnectionString);
            conn.Open();
            var columns = ColumnNamesOf(conn, "Операционные блоки").ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var name in new[] { "Блок отмены", "Исходный блок сделки" })
            {
                if (columns.Contains(name))
                {
                    continue;
                }

                using var cmd = new OleDbCommand($"ALTER TABLE [Операционные блоки] ADD COLUMN {Q(name)} LONG", conn);
                cmd.ExecuteNonQuery();
                SchemaChanged();
            }

            if (!columns.Contains("Резерв до операции"))
            {
                using var cmd = new OleDbCommand("ALTER TABLE [Операционные блоки] ADD COLUMN [Резерв до операции] MEMO", conn);
                cmd.ExecuteNonQuery();
                SchemaChanged();
            }

            if (!ColumnNamesOf(conn, "Операции").Contains("Выбранные объекты", StringComparer.OrdinalIgnoreCase))
            {
                using var cmd = new OleDbCommand("ALTER TABLE [Операции] ADD COLUMN [Выбранные объекты] MEMO", conn);
                cmd.ExecuteNonQuery();
                SchemaChanged();
            }

            _undoBlockColumnChecked = true;
        }
    }

    public IReadOnlySet<int> GetUndoneOperationBlocks()
    {
        using var conn = OpenConnection();
        return ReadUndoneOperationBlocks(conn, null);
    }

    private static HashSet<int> ReadUndoneOperationBlocks(OleDbConnection conn, OleDbTransaction? tx)
    {
        var blocks = new HashSet<int>();
        using (var cmd = new OleDbCommand(
            "SELECT [ID] FROM [Операционные блоки] WHERE [Блок отмены] IS NOT NULL", conn, tx))
        using (var reader = cmd.ExecuteReader())
        {
            while (reader.Read())
            {
                blocks.Add(Convert.ToInt32(reader[0]));
            }
        }

        const string unlinkedUndo =
            "rev.[Номер операции] = 17 AND rev.[Блок] NOT IN " +
            "(SELECT [Блок отмены] FROM [Операционные блоки] WHERE [Блок отмены] IS NOT NULL)";
        using (var cmd = new OleDbCommand(
            "SELECT TOP 1 rev.[ID] FROM [Операции] rev WHERE " + unlinkedUndo, conn, tx))
        {
            if (cmd.ExecuteScalar() is null or DBNull)
            {
                return blocks;
            }
        }

        // До появления ссылки на блок отмены исходную операцию можно найти по обратным фазам.
        // Для каждого объекта берём ближайшую предшествующую операцию с противоположной фазой.
        const string legacySql =
            "SELECT DISTINCT op.[Блок] FROM [Операции] op WHERE op.[ID] IN (" +
            "SELECT MAX(src.[ID]) FROM ((((([Операции] rev " +
            "INNER JOIN [Фаза] rf ON rev.[ID] = rf.[Операция]) " +
            "INNER JOIN [Группы] rg ON rf.[ID] = rg.[Фаза]) " +
            "INNER JOIN [Группы] sg ON rg.[Объект] = sg.[Объект]) " +
            "INNER JOIN [Фаза] sf ON sg.[Фаза] = sf.[ID]) " +
            "INNER JOIN [Операции] src ON sf.[Операция] = src.[ID]) " +
            "WHERE " + unlinkedUndo + " AND src.[Номер операции] NOT IN (16, 17) " +
            "AND src.[ID] < rev.[ID] AND src.[Блок] <> rev.[Блок] AND sf.[Расход] <> rf.[Расход] " +
            "GROUP BY rev.[ID], rg.[Объект], rf.[Расход])";
        using (var cmd = new OleDbCommand(legacySql, conn, tx))
        using (var reader = cmd.ExecuteReader())
        {
            while (reader.Read())
            {
                blocks.Add(Convert.ToInt32(reader[0]));
            }
        }

        return blocks;
    }
}
