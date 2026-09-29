using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.Linq;
using AL.Services.Exchange;

namespace AL.Data;

/// <summary>
/// АРХИВ ДОКУМЕНТОВ СДЕЛОК (см. <see cref="DealArchive"/>, «Протокол обмена документами.md»).
/// Только хранение: запись, чтение, статусы, поиск по теме и по номеру с отправителем.
/// Правила смены статусов и исполнение сделки — в службе DealFlow.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>Гарантировать таблицу архива (создаётся при первом обращении, как реестр словарей).</summary>
    private void EnsureDealArchive()
    {
        try
        {
            var tables = GetTableNames();
            if (tables.Any(t => string.Equals(t, DealArchive.Table, StringComparison.OrdinalIgnoreCase)))
            {
                // СТОЛБЕЦ «БЛОК» ДОПИСЫВАЕТСЯ В ГОТОВУЮ ТАБЛИЦУ (появился 07.09.2026): архивы,
                // заведённые раньше, его не имеют. Столбец «Ответ на отправителя» старых таблиц
                // не трогаем — он просто не читается.
                var have = GetColumnNames(DealArchive.Table);
                if (!have.Any(c => string.Equals(c, DealArchive.Block, StringComparison.OrdinalIgnoreCase)))
                {
                    ExecuteDdl($"ALTER TABLE {Q(DealArchive.Table)} ADD COLUMN {Q(DealArchive.Block)} LONG");
                }

                return;
            }

            ExecuteDdl($"CREATE TABLE {Q(DealArchive.Table)} ("
                       + $"{Q(DealArchive.Id)} AUTOINCREMENT PRIMARY KEY, "
                       + $"{Q(DealArchive.Theme)} GUID, "
                       + $"{Q(DealArchive.SenderNumber)} LONG, "
                       + $"{Q(DealArchive.Created)} DATETIME, "
                       + $"{Q(DealArchive.ReplyNumber)} LONG, "
                       + $"{Q(DealArchive.Block)} LONG, "
                       + $"{Q(DealArchive.Sender)} TEXT(255), "
                       + $"{Q(DealArchive.Receiver)} TEXT(255), "
                       + $"{Q(DealArchive.Action)} TEXT(50), "
                       + $"{Q(DealArchive.Kind)} TEXT(50), "
                       + $"{Q(DealArchive.Received)} YESNO, "
                       + $"{Q(DealArchive.Status)} TEXT(50), "
                       + $"{Q(DealArchive.Text)} MEMO)");
        }
        catch
        {
            // не удалось создать — переписка не заработает, сообщит первая же запись
        }
    }

    /// <inheritdoc />
    public int SaveDealDocument(DealDocument doc, bool received, string status)
    {
        EnsureDealArchive();
        using var conn = OpenConnection();

        // ТЕКСТ У СВОЕГО ДОКУМЕНТА ПИШЕТСЯ ВТОРЫМ ХОДОМ: номер документа — это ID строки, а он
        // известен только после вставки; текст же обязан нести тот же номер, что и файл.
        using (var ins = new OleDbCommand(
                   $"INSERT INTO {Q(DealArchive.Table)} ({Q(DealArchive.Theme)}, {Q(DealArchive.SenderNumber)}, "
                   + $"{Q(DealArchive.Created)}, {Q(DealArchive.ReplyNumber)}, "
                   + $"{Q(DealArchive.Sender)}, {Q(DealArchive.Receiver)}, {Q(DealArchive.Action)}, "
                   + $"{Q(DealArchive.Kind)}, {Q(DealArchive.Received)}, {Q(DealArchive.Status)}, {Q(DealArchive.Text)}) "
                   + "VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)", conn))
        {
            ins.Parameters.Add("?", OleDbType.Guid).Value = doc.Theme;
            ins.Parameters.Add("?", OleDbType.Integer).Value = received ? doc.Number : 0;
            ins.Parameters.Add("?", OleDbType.Date).Value = Sec(doc.Created);
            ins.Parameters.Add("?", OleDbType.Integer).Value = doc.ReplyTo is { } r ? r.Number : (object)DBNull.Value;
            ins.Parameters.Add("?", OleDbType.VarWChar).Value = doc.Sender;
            ins.Parameters.Add("?", OleDbType.VarWChar).Value = doc.Receiver;
            ins.Parameters.Add("?", OleDbType.VarWChar).Value = doc.Action;
            ins.Parameters.Add("?", OleDbType.VarWChar).Value = doc.Kind;
            ins.Parameters.Add("?", OleDbType.Boolean).Value = received;
            ins.Parameters.Add("?", OleDbType.VarWChar).Value = status;
            ins.Parameters.Add("?", OleDbType.LongVarWChar).Value = received ? DealFormat.ToText(doc) : string.Empty;
            ins.ExecuteNonQuery();
        }

        int id;
        using (var idCmd = new OleDbCommand("SELECT @@IDENTITY", conn))
        {
            id = Convert.ToInt32(idCmd.ExecuteScalar());
        }

        if (!received)
        {
            doc.Number = id;
            using var upd = new OleDbCommand(
                $"UPDATE {Q(DealArchive.Table)} SET {Q(DealArchive.Text)} = ?, {Q(DealArchive.SenderNumber)} = ? WHERE [ID] = ?", conn);
            upd.Parameters.Add("?", OleDbType.LongVarWChar).Value = DealFormat.ToText(doc);
            upd.Parameters.Add("?", OleDbType.Integer).Value = id;
            upd.Parameters.Add("?", OleDbType.Integer).Value = id;
            upd.ExecuteNonQuery();
        }

        return id;
    }

    /// <inheritdoc />
    public void SetDealBlock(int id, int block)
    {
        EnsureDealArchive();
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand($"UPDATE {Q(DealArchive.Table)} SET {Q(DealArchive.Block)} = ? WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = block;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
        cmd.ExecuteNonQuery();
    }

    public DealRecord? FindDealByBlock(int block)
        => ReadDeals($"SELECT * FROM {Q(DealArchive.Table)} WHERE {Q(DealArchive.Block)} = ?",
            cmd => cmd.Parameters.Add("?", OleDbType.Integer).Value = block).FirstOrDefault();

    /// <summary>Самый новый блок операций (null — блоков нет). Нужен, чтобы после записи найти новый.</summary>
    public int? NewestBlockId()
    {
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand("SELECT MAX([ID]) FROM [Операционные блоки]", conn);
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? null : Convert.ToInt32(v);
    }

    /// <summary>Первый блок, записанный после блока с этим ID (null — новых нет).</summary>
    public int? FirstBlockAfter(int id)
    {
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand("SELECT MIN([ID]) FROM [Операционные блоки] WHERE [ID] > ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? null : Convert.ToInt32(v);
    }

    /// <summary>Блок операции (null — операции нет).</summary>
    public int? BlockOfOperation(int operationId)
    {
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand("SELECT [Блок] FROM [Операции] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = operationId;
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? null : Convert.ToInt32(v);
    }

    public void SetDealStatus(int id, string status)
    {
        EnsureDealArchive();
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand($"UPDATE {Q(DealArchive.Table)} SET {Q(DealArchive.Status)} = ? WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = status;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
        cmd.ExecuteNonQuery();
    }

    /// <inheritdoc />
    public IReadOnlyList<DealRecord> GetDealDocuments()
        => ReadDeals($"SELECT * FROM {Q(DealArchive.Table)} ORDER BY [ID] DESC", null);

    /// <inheritdoc />
    public IReadOnlyList<DealRecord> GetThemeDocuments(Guid theme)
        => ReadDeals($"SELECT * FROM {Q(DealArchive.Table)} WHERE {Q(DealArchive.Theme)} = ? ORDER BY [ID]",
            cmd => cmd.Parameters.Add("?", OleDbType.Guid).Value = theme);

    /// <inheritdoc />
    public DealRecord? FindDealDocument(string sender, int number)
    {
        var s = (sender ?? string.Empty).Trim();
        if (s.Length == 0 || number <= 0)
        {
            return null;
        }

        // Наш документ — по ID (это и есть его номер), полученный — по номеру отправителя.
        var found = ReadDeals(
            $"SELECT * FROM {Q(DealArchive.Table)} WHERE {Q(DealArchive.Sender)} = ? AND "
            + $"(({Q(DealArchive.Received)} = True AND {Q(DealArchive.SenderNumber)} = ?) "
            + $"OR ({Q(DealArchive.Received)} = False AND [ID] = ?))",
            cmd =>
            {
                cmd.Parameters.Add("?", OleDbType.VarWChar).Value = s;
                cmd.Parameters.Add("?", OleDbType.Integer).Value = number;
                cmd.Parameters.Add("?", OleDbType.Integer).Value = number;
            });

        return found.Count > 0 ? found[0] : null;
    }

    /// <inheritdoc />
    public DealRecord? GetDealDocument(int id)
    {
        var found = ReadDeals($"SELECT * FROM {Q(DealArchive.Table)} WHERE [ID] = ?",
            cmd => cmd.Parameters.Add("?", OleDbType.Integer).Value = id);
        return found.Count > 0 ? found[0] : null;
    }

    private IReadOnlyList<DealRecord> ReadDeals(string sql, Action<OleDbCommand>? bind)
    {
        EnsureDealArchive();
        var list = new List<DealRecord>();
        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(sql, conn);
            bind?.Invoke(cmd);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new DealRecord(
                    Convert.ToInt32(r[DealArchive.Id]),
                    r[DealArchive.Theme] is Guid g ? g : Guid.Empty,
                    r[DealArchive.SenderNumber] is null or DBNull ? 0 : Convert.ToInt32(r[DealArchive.SenderNumber]),
                    r[DealArchive.Created] is null or DBNull ? DateTime.MinValue : Convert.ToDateTime(r[DealArchive.Created]),
                    r[DealArchive.ReplyNumber] is null or DBNull ? null : Convert.ToInt32(r[DealArchive.ReplyNumber]),
                    r[DealArchive.Block] is null or DBNull ? null : Convert.ToInt32(r[DealArchive.Block]),
                    r[DealArchive.Sender]?.ToString() ?? string.Empty,
                    r[DealArchive.Receiver]?.ToString() ?? string.Empty,
                    r[DealArchive.Action]?.ToString() ?? string.Empty,
                    r[DealArchive.Kind]?.ToString() ?? string.Empty,
                    r[DealArchive.Received] is not (null or DBNull) && Convert.ToBoolean(r[DealArchive.Received]),
                    r[DealArchive.Status]?.ToString() ?? string.Empty,
                    r[DealArchive.Text]?.ToString() ?? string.Empty));
            }
        }
        catch
        {
            // таблицы нет — архив пуст
        }

        return list;
    }
}
