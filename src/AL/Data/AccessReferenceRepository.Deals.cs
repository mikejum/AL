using System.Data.OleDb;
using AL.Services.Exchange;

namespace AL.Data;

/// <summary>Объект, фактически отданный «чужому» в блоке (основа извещения, см. DealFlow.SendForBlock).</summary>
public sealed record GivenItem(int GiverId, string GiverName, int CounterpartyId, string CounterpartyName,
    int ObjectId, string Name, Amounts Amounts, DateTime Moment);

/// <summary>
/// АРХИВ ИЗВЕЩЕНИЙ (см. <see cref="DealArchive"/>). Только хранение: запись, чтение, привязка к блоку. Правила – в
/// службе DealFlow.
/// </summary>
public sealed partial class AccessReferenceRepository
{

    /// <inheritdoc />
    public int SaveDealDocument(DealDocument doc, bool received, int? block = null)
    {
        using var conn = OpenConnection();

        // ТЕКСТ У СВОЕГО ИЗВЕЩЕНИЯ ПИШЕТСЯ ВТОРЫМ ХОДОМ: номер — это ID строки, а он известен только после вставки;
        // текст же обязан нести тот же номер, что и файл.
        using (var ins = new OleDbCommand(
                   $"INSERT INTO {Q(DealArchive.Table)} ({Q(DealArchive.SenderNumber)}, {Q(DealArchive.Created)}, "
                   + $"{Q(DealArchive.Block)}, {Q(DealArchive.Sender)}, {Q(DealArchive.Receiver)}, "
                   + $"{Q(DealArchive.Received)}, {Q(DealArchive.Text)}) VALUES (?, ?, ?, ?, ?, ?, ?)", conn))
        {
            ins.Parameters.Add("?", OleDbType.Integer).Value = received ? doc.Number : 0;
            ins.Parameters.Add("?", OleDbType.Date).Value = Sec(doc.Created);
            ins.Parameters.Add("?", OleDbType.Integer).Value = block is > 0 ? block.Value : DBNull.Value;
            ins.Parameters.Add("?", OleDbType.VarWChar).Value = doc.Sender;
            ins.Parameters.Add("?", OleDbType.VarWChar).Value = doc.Receiver;
            ins.Parameters.Add("?", OleDbType.Boolean).Value = received;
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
    public bool DeletePendingDealDocument(int id)
    {
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand($"DELETE FROM {Q(DealArchive.Table)} WHERE [ID] = ? " +
            $"AND {Q(DealArchive.Received)} = True AND ({Q(DealArchive.Block)} IS NULL OR {Q(DealArchive.Block)} <= 0)", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
        return cmd.ExecuteNonQuery() > 0;
    }

    public void SetDealBlock(int id, int block)
    {
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand($"UPDATE {Q(DealArchive.Table)} SET {Q(DealArchive.Block)} = ? WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = block;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
        cmd.ExecuteNonQuery();
    }

    public DealRecord? FindDealByBlock(int block)
    {
        using var conn = OpenConnection();
        while (block > 0)
        {
            var current = block;
            var direct = ReadDeals($"SELECT * FROM {Q(DealArchive.Table)} WHERE {Q(DealArchive.Block)} = ?",
                cmd => cmd.Parameters.Add("?", OleDbType.Integer).Value = current, conn).FirstOrDefault();
            if (direct is not null)
            {
                return direct;
            }

            using var cmd = new OleDbCommand("SELECT [Исходный блок сделки] FROM [Операционные блоки] WHERE [ID] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = current;
            var value = cmd.ExecuteScalar();
            block = value is null or DBNull ? 0 : Convert.ToInt32(value);
            if (block >= current)
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>Отправленное извещение остаётся документом исходной сделки. Новый блок ссылается на неё.</summary>
    private void LinkDealReplacementTx(OleDbConnection conn, OleDbTransaction tx, int? originalOperationId, int newBlock)
    {
        if (originalOperationId is not int operationId)
        {
            return;
        }

        var originalBlock = CascadeBlockOf(conn, operationId, tx);
        using var cmd = new OleDbCommand(
            "UPDATE [Операционные блоки] SET [Исходный блок сделки] = ? WHERE [ID] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = originalBlock;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = newBlock;
        if (originalBlock <= 0 || originalBlock >= newBlock || cmd.ExecuteNonQuery() != 1)
        {
            throw new InvalidOperationException("Не удалось связать исправленную сделку с исходной.");
        }

        MoveReceivedDocumentTx(conn, tx, originalBlock, newBlock);
    }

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

    /// <summary>Блоки, записанные после блока с этим ID, по возрастанию.</summary>
    public IReadOnlyList<int> BlocksAfter(int id)
    {
        var list = new List<int>();
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand("SELECT [ID] FROM [Операционные блоки] WHERE [ID] > ? ORDER BY [ID]", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(Convert.ToInt32(r[0]));
        }

        return list;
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

    /// <inheritdoc />
    public IReadOnlyList<GivenItem> GetGivenInBlock(int blockId)
    {
        var result = new List<GivenItem>();
        var (_, receiversField) = GetDealPartyFieldIds();
        if (receiversField <= 0)
        {
            return result;
        }

        using var conn = OpenConnection();

        // ФАЗЫ РАСХОДА БЛОКА С ПОЛУЧАТЕЛЕМ: сторону сделки пишет только фактическая передача (см. WriteDealParty), так
        // что плановая отдача сюда не попадает – обещание не накладная.
        var phases = new List<(int Phase, int Counterparty)>();
        using (var cmd = new OleDbCommand(
                   "SELECT f.[ID], v.[Значение] FROM ([Фаза] AS f INNER JOIN [Операции] AS op ON f.[Операция] = op.[ID]) "
                   + "INNER JOIN [Значения фазы] AS v ON v.[Фаза] = f.[ID] "
                   + "WHERE op.[Блок] = ? AND f.[Расход] = True AND v.[Поле] = ?", conn))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = blockId;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = receiversField;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (int.TryParse(r[1]?.ToString(), out var cp) && cp > 0)
                {
                    phases.Add((Convert.ToInt32(r[0]), cp));
                }
            }
        }

        var names = new Dictionary<int, string>();
        string SubjectName(int id)
        {
            if (!names.TryGetValue(id, out var n))
            {
                using var c = new OleDbCommand("SELECT [Имя] FROM [Справочник субъектов] WHERE [ID] = ?", conn);
                c.Parameters.Add("?", OleDbType.Integer).Value = id;
                n = c.ExecuteScalar()?.ToString()?.Trim() ?? string.Empty;
                names[id] = n;
            }

            return n;
        }

        foreach (var (phase, counterparty) in phases)
        {
            using var cmd = new OleDbCommand(
                "SELECT o.*, s.[Название] AS [__name] FROM ([Группы] AS g INNER JOIN [Объекты] AS o ON g.[Объект] = o.[ID]) "
                + "INNER JOIN [Справочник объектов] AS s ON o.[Объект] = s.[ID] WHERE g.[Фаза] = ? ORDER BY o.[ID]", conn);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = phase;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var giver = r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]);
                var moment = r["Дата выбытия"] is null or DBNull ? DateTime.MinValue : Convert.ToDateTime(r["Дата выбытия"]);
                result.Add(new GivenItem(giver, string.Empty, counterparty, string.Empty, Convert.ToInt32(r["ID"]),
                    r["__name"]?.ToString()?.Trim() ?? string.Empty, Amounts.Read(r), moment));
            }
        }

        return result
            .Select(g => g with { GiverName = SubjectName(g.GiverId), CounterpartyName = SubjectName(g.CounterpartyId) })
            .ToList();
    }

    /// <inheritdoc />
    public IReadOnlyList<DealRecord> GetDealDocuments()
        => ReadDeals($"SELECT * FROM {Q(DealArchive.Table)} ORDER BY [ID] DESC", null);

    /// <inheritdoc />
    public DealRecord? FindDealDocument(string sender, int number)
    {
        var s = (sender ?? string.Empty).Trim();
        if (s.Length == 0 || number <= 0)
        {
            return null;
        }

        // Наше извещение — по ID (это и есть его номер), полученное — по номеру отправителя.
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

    private IReadOnlyList<DealRecord> ReadDeals(string sql, Action<OleDbCommand>? bind, OleDbConnection? existing = null)
    {
        var list = new List<DealRecord>();
        try
        {
            using var owned = existing is null ? OpenConnection() : null;
            using var cmd = new OleDbCommand(sql, existing ?? owned!);
            bind?.Invoke(cmd);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new DealRecord(
                    Convert.ToInt32(r[DealArchive.Id]),
                    r[DealArchive.SenderNumber] is null or DBNull ? 0 : Convert.ToInt32(r[DealArchive.SenderNumber]),
                    r[DealArchive.Created] is null or DBNull ? DateTime.MinValue : Convert.ToDateTime(r[DealArchive.Created]),
                    r[DealArchive.Block] is null or DBNull ? null : Convert.ToInt32(r[DealArchive.Block]),
                    r[DealArchive.Sender]?.ToString() ?? string.Empty,
                    r[DealArchive.Receiver]?.ToString() ?? string.Empty,
                    r[DealArchive.Received] is not (null or DBNull) && Convert.ToBoolean(r[DealArchive.Received]),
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
