using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// Команды вставки одной транзакции. Значения не входят в ключ: перед выполнением
/// InsertCore обновляет каждый параметр, включая null. Порядок столбцов и типы входят:
/// OleDb связывает параметры по позиции. Prepare не вызывается, размер строк не фиксируется.
/// </summary>
internal sealed class TransactionInsertCommands : IDisposable
{
    private sealed record Entry(string Table, (string Column, OleDbType Type)[] Fields, OleDbCommand Command);

    private readonly List<Entry> _entries = new();

    internal TransactionInsertCommands(OleDbTransaction transaction) => Transaction = transaction;

    internal OleDbTransaction Transaction { get; }

    internal OleDbCommand Get(OleDbConnection connection, string table,
        (string col, OleDbType type, object? val)[] fields)
    {
        // Форм одного INSERT в действии немного; сравнение не создаёт SQL и ключей на каждую строку.
        foreach (var entry in _entries)
        {
            if (!string.Equals(entry.Table, table, StringComparison.Ordinal) || entry.Fields.Length != fields.Length)
            {
                continue;
            }

            var matches = true;
            for (var i = 0; i < fields.Length; i++)
            {
                if (entry.Fields[i].Column != fields[i].col || entry.Fields[i].Type != fields[i].type)
                {
                    matches = false;
                    break;
                }
            }

            if (matches)
            {
                return entry.Command;
            }
        }

        // То же правило имён, что у AccessReferenceRepository.Q.
        static string Quote(string name) => "[" + name.Replace("]", string.Empty) + "]";
        var columns = string.Join(", ", fields.Select(f => Quote(f.col)));
        var placeholders = string.Join(", ", fields.Select(_ => "?"));
        var command = new OleDbCommand($"INSERT INTO {Quote(table)} ({columns}) VALUES ({placeholders})", connection, Transaction);
        try
        {
            foreach (var field in fields)
            {
                command.Parameters.Add("?", field.type);
            }

            // Храним только описание полей, а не значения первой вставленной строки.
            _entries.Add(new Entry(table, fields.Select(f => (f.col, f.type)).ToArray(), command));
            return command;
        }
        catch
        {
            command.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        foreach (var entry in _entries)
        {
            entry.Command.Dispose();
        }

        _entries.Clear();
    }
}
