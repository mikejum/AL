using System.Data;
using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// СВЯЗИ ОБЪЕКТОВ С СУБЪЕКТАМИ (решения пользователя, 10.10.2026; см. <see cref="SubjectLink"/>).
///
/// ЗАПИСЬ – ОБЩИМ ШАГОМ ФИКСАЦИИ ТРАНЗАКЦИИ (<see cref="WriteSubjectLinksOfTx"/> в CommitTx), как пользовательские измерители:
/// по операциям, создавшим объекты транзакции (ключ больше рубежа BeginTx), в их порядке:
/// • окно действия выбрало субъекта итоговому объекту (<see cref="StageObjectLink"/>, по названию) – пишется выбранное, без
///   вопросов; выбор «никого» тоже явный – связи нет;
/// • иначе исходный объект операции ТОГО ЖЕ НАЗВАНИЯ со связью передаёт её: СЛУЖЕБНАЯ операция (Создание = 1: остаток после
///   изъятия части, авто-соединение, «Отработать», резерв…) – молча (решение пользователя); ПОЛЬЗОВАТЕЛЬСКАЯ – по вопросу
///   (<see cref="SubjectLinkQuestion"/>; «Да» – перенести). Одноимённого итогового нет – не спрашиваем (у новых названий свой
///   выбор в окне);
/// • несколько исходных с разными субъектами (авто-соединение двух связанных куч) – берётся первый по порядку операции,
///   расхождение – в журнал.
/// Строки выбывших объектов не трогаются: это их история (см. описание <see cref="SubjectLink"/>).
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>Тип столбца OLE DB «длинное целое» (adInteger).</summary>
    private const int AdInteger = 3;

    /// <inheritdoc />
    public Func<string, bool>? SubjectLinkQuestion { get; set; }

    // ==================== Поля ====================

    /// <inheritdoc />
    public bool CanHaveLinkColumn(string? table)
        => table is not null
           && (IsLinkRoot(table) || (DatabaseSchema.IsExtraReferenceTable(table) && IsLinkBranchTable(table)));

    private static bool IsLinkRoot(string table) => table is SubjectLink.ObjectsTable or SubjectSide.Table
        or "Поля фазы" or "Поля операции";

    /// <summary>Допсправочник принадлежит одному из разделов свойств.</summary>
    private bool IsLinkBranchTable(string table)
    {
        List<ExtraReference> links;
        try
        {
            links = GetExtraReferences().ToList();
        }
        catch
        {
            return false;
        }

        var current = table;
        for (var depth = 0; depth < 20; depth++)
        {
            var link = links.FirstOrDefault(r => string.Equals(r.TableName, current, StringComparison.OrdinalIgnoreCase));
            if (link is null)
            {
                return false;
            }

            if (IsLinkRoot(link.OwnerTable))
            {
                return true;
            }

            current = link.OwnerTable;
        }

        return false;
    }

    /// <inheritdoc />
    public void AddLinkColumn(string table, string column, bool? phaseSide = null)
    {
        if (!CanHaveLinkColumn(table))
        {
            throw new InvalidOperationException("Эта таблица не поддерживает ссылки на субъектов.");
        }

        if (table is "Поля фазы" or "Поля операции")
        {
            if (!GetColumnNames(table).Contains(SubjectLink.TypeColumn))
                ExecuteDdl($"ALTER TABLE {Q(table)} ADD COLUMN {Q(SubjectLink.TypeColumn)} YESNO");
            var values = new Dictionary<string, object?> { ["Название поля"] = column, ["Порядок"] = 0, [SubjectLink.TypeColumn] = true };
            if (table == "Поля фазы") values["Расходы"] = phaseSide ?? false;
            InsertReturningId(table, values);
            return;
        }

        ExecuteDdl($"ALTER TABLE {Q(table)} ADD COLUMN {Q(column)} {SubjectLink.DdlType}");
    }

    private readonly Dictionary<string, (int Version, IReadOnlySet<string> Columns)> _linkColumns = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public IReadOnlySet<string> GetLinkColumnNames(string table)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!CanHaveLinkColumn(table))
        {
            return set;
        }

        if (table is "Поля фазы" or "Поля операции")
        {
            if (!GetColumnNames(table).Contains(SubjectLink.TypeColumn)) return set;
            using var connection = OpenConnection();
            using var command = new OleDbCommand($"SELECT [Название поля] FROM {Q(table)} WHERE {Q(SubjectLink.TypeColumn)} = True", connection);
            using var reader = command.ExecuteReader();
            while (reader.Read()) set.Add(reader.GetString(0));
            return set;
        }

        int version;
        lock (SchemaLock)
        {
            version = _schemaVersion;
        }

        lock (_linkColumns)
        {
            if (_linkColumns.TryGetValue(table, out var cached) && cached.Version == version)
            {
                return cached.Columns;
            }
        }

        try
        {
            using var conn = OpenConnection();
            var schema = conn.GetOleDbSchemaTable(OleDbSchemaGuid.Columns, new object?[] { null, null, table, null });
            if (schema is not null)
            {
                foreach (DataRow row in schema.Rows.Cast<DataRow>()
                             .OrderBy(r => r["ORDINAL_POSITION"] is { } p and not DBNull ? Convert.ToInt64(p) : long.MaxValue))   // порядок заведения
                {
                    if (row["COLUMN_NAME"]?.ToString() is { Length: > 0 } name
                        && row["DATA_TYPE"] is not (null or DBNull) && Convert.ToInt32(row["DATA_TYPE"]) == AdInteger
                        && !SubjectLink.IsServiceIntColumn(table, name))
                    {
                        set.Add(name);
                    }
                }
            }
        }
        catch
        {
            // таблицы нет – ссылок нет
        }

        lock (_linkColumns)
        {
            _linkColumns[table] = (version, set);
        }

        return set;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetObjectLinkFields()
    {
        var columns = GetLinkColumnNames(SubjectLink.ObjectsTable);
        if (columns.Count == 0)
        {
            return Array.Empty<string>();
        }

        var order = GetFieldOrder(SubjectLink.ObjectsTable);
        return columns.Select((c, i) => (c, i))
            .OrderBy(x => order.TryGetValue(x.c, out var o) ? o : 1000 + x.i)
            .Select(x => x.c)
            .ToList();
    }

    /// <summary>
    /// Столбец удалён (<paramref name="newName"/> null) либо переименован – связи объектов по его ключу удаляются либо получают
    /// новый ключ. Не ссылочный столбец строк не имеет – запрос ничего не тронет.
    /// </summary>
    private void SubjectLinkColumnGone(string table, string column, string? newName)
    {
        if (!string.Equals(table, SubjectLink.ObjectsTable, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(newName is null
                ? $"DELETE FROM {Q(SubjectLink.Table)} WHERE {Q(SubjectLink.Property)} = ?"
                : $"UPDATE {Q(SubjectLink.Table)} SET {Q(SubjectLink.Property)} = ? WHERE {Q(SubjectLink.Property)} = ?", conn);
            if (newName is not null)
            {
                cmd.Parameters.Add("?", OleDbType.VarWChar).Value = SubjectLink.RootKey(newName);
            }

            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = SubjectLink.RootKey(column);
            cmd.ExecuteNonQuery();
        }
        catch (Exception ex)
        {
            AL.Services.DebugLog.Write("связи с субъектами: правка ключа поля не удалась – " + ex.Message);
        }
    }

    // ==================== Чтение ====================

    /// <inheritdoc />
    public IReadOnlyDictionary<int, IReadOnlyDictionary<string, int>> GetSubjectLinks(IReadOnlyCollection<int> objectIds)
    {
        var result = new Dictionary<int, IReadOnlyDictionary<string, int>>();
        var fields = GetObjectLinkFields();
        if (fields.Count == 0 || objectIds.Count == 0)
        {
            return result;
        }

        var byKey = fields.ToDictionary(f => SubjectLink.RootKey(f), f => f, StringComparer.OrdinalIgnoreCase);
        var maps = new Dictionary<int, Dictionary<string, int>>();
        using var conn = OpenConnection();
        foreach (var chunk in objectIds.Distinct().Chunk(500))
        {
            using var cmd = new OleDbCommand(
                $"SELECT {Q(SubjectLink.Object)}, {Q(SubjectLink.Property)}, {Q(SubjectLink.Subject)} FROM {Q(SubjectLink.Table)} "
                + $"WHERE {Q(SubjectLink.Object)} IN ({string.Join(",", chunk)}) ORDER BY {Q(SubjectLink.Id)}", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r[0] is null or DBNull || r[2] is null or DBNull
                    || !byKey.TryGetValue(r[1]?.ToString() ?? string.Empty, out var field))
                {
                    continue;
                }

                var id = Convert.ToInt32(r[0]);
                if (!maps.TryGetValue(id, out var map))
                {
                    maps[id] = map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                }

                map[field] = Convert.ToInt32(r[2]);   // последняя строка – действующая
            }
        }

        foreach (var (id, map) in maps)
        {
            result[id] = map;
        }

        return result;
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<int, string> GetSubjectNameMap()
    {
        var map = new Dictionary<int, string>();
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand("SELECT [ID], [Имя] FROM [Справочник субъектов]", conn);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (r[0] is not (null or DBNull))
            {
                map[Convert.ToInt32(r[0])] = (r[1]?.ToString() ?? string.Empty).Trim();
            }
        }

        return map;
    }

    // ==================== Выбор окна ====================

    /// <summary>Отложенный выбор окна: (название, поле) → субъект (null – явно никого).</summary>
    private readonly Dictionary<(string Name, string Field), int?> _stagedLinks = new();

    /// <inheritdoc />
    public void StageObjectLink(string objectName, string field, int? subjectId)
    {
        var n = TextNorm.Normalize(objectName ?? string.Empty);
        if (n.Length == 0 || string.IsNullOrWhiteSpace(field))
        {
            return;
        }

        lock (_stagedLinks)
        {
            _stagedLinks[(n.ToUpperInvariant(), field.Trim().ToUpperInvariant())] = subjectId;
        }
    }

    /// <summary>Сбросить отложенный выбор (DiscardStaged).</summary>
    private void DiscardStagedLinks()
    {
        lock (_stagedLinks)
        {
            _stagedLinks.Clear();
        }
    }

    // ==================== Запись при фиксации ====================

    /// <summary>Рубеж объектов транзакции для связей (только если ссылочные поля есть).</summary>
    private void RememberSubjectLinkBaseline(OleDbConnection conn, OleDbTransaction tx)
    {
        // Выбор окна переходит в память транзакции: проходов разрешения может быть несколько (перед соединениями и при фиксации).
        Dictionary<(string Name, string Field), int?> staged;
        lock (_stagedLinks)
        {
            staged = new Dictionary<(string Name, string Field), int?>(_stagedLinks);
            _stagedLinks.Clear();
        }

        if (GetObjectLinkFields().Count == 0)
        {
            return;
        }

        MemoryOf(tx).StagedLinks = staged;

        MemoryOf(tx).SubjectLinkBaseline = ObjectBaselineOf(conn, tx);
    }

    /// <summary>Объект фазы: ключ, название (ключ справочника и текст).</summary>
    private readonly record struct LinkObject(int Id, int ObjRef, string Name);

    private static List<LinkObject> LinkPhaseObjects(OleDbConnection conn, OleDbTransaction tx, int opId, bool expense)
    {
        var list = new List<LinkObject>();
        using var cmd = new OleDbCommand(
            "SELECT o.[ID], o.[Объект], s.[Название] FROM (([Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) "
            + "INNER JOIN [Объекты] AS o ON g.[Объект] = o.[ID]) LEFT JOIN [Справочник объектов] AS s ON o.[Объект] = s.[ID] "
            + $"WHERE f.[Операция] = {opId} AND f.[Расход] = {(expense ? "True" : "False")} ORDER BY o.[ID]", conn, tx);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new LinkObject(Convert.ToInt32(r[0]), r[1] is null or DBNull ? 0 : Convert.ToInt32(r[1]),
                (r[2]?.ToString() ?? string.Empty).Trim()));
        }

        return list;
    }

    /// <summary>Действующая связь объекта по полю (последняя строка); null – нет.</summary>
    private static int? LinkOfTx(OleDbConnection conn, OleDbTransaction tx, int objectId, string key)
    {
        using var cmd = new OleDbCommand(
            $"SELECT TOP 1 {Q(SubjectLink.Subject)} FROM {Q(SubjectLink.Table)} "
            + $"WHERE {Q(SubjectLink.Object)} = {objectId} AND {Q(SubjectLink.Property)} = ? ORDER BY {Q(SubjectLink.Id)} DESC", conn, tx);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = key;
        return cmd.ExecuteScalar() is { } v and not DBNull ? Convert.ToInt32(v) : null;
    }

    private static bool LinkRowExistsTx(OleDbConnection conn, OleDbTransaction tx, int objectId, string key)
    {
        using var cmd = new OleDbCommand(
            $"SELECT COUNT(*) FROM {Q(SubjectLink.Table)} WHERE {Q(SubjectLink.Object)} = {objectId} AND {Q(SubjectLink.Property)} = ?",
            conn, tx);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = key;
        return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
    }

    private static void WriteLinkTx(OleDbConnection conn, OleDbTransaction tx, int objectId, string key, int subjectId)
        => InsertRowTx(conn, tx, SubjectLink.Table,
            (SubjectLink.Property, OleDbType.VarWChar, key),
            (SubjectLink.Object, OleDbType.Integer, objectId),
            (SubjectLink.Subject, OleDbType.Integer, subjectId));

    private static string SubjectNameTx(OleDbConnection conn, OleDbTransaction tx, int subjectId)
    {
        using var cmd = new OleDbCommand($"SELECT [Имя] FROM [Справочник субъектов] WHERE [ID] = {subjectId}", conn, tx);
        return cmd.ExecuteScalar() is { } v and not DBNull ? (v.ToString() ?? string.Empty).Trim() : subjectId.ToString();
    }

    /// <summary>Перенести и записать связи объектов транзакции при её фиксации (см. описание класса).</summary>
    private void WriteSubjectLinksOfTx(OleDbConnection conn, OleDbTransaction tx) => ResolveSubjectLinksTx(conn, tx);

    /// <summary>
    /// РАЗРЕШИТЬ СВЯЗИ ОБЪЕКТОВ ТРАНЗАКЦИИ, СОЗДАННЫХ К ЭТОМУ МОМЕНТУ (см. описание класса). Зовётся повторно: при фиксации
    /// транзакции и перед всяким авто-соединением (<see cref="LinksAllowMerge"/>) – связь соединяемого должна быть известна
    /// заранее. Решённое (записанное либо «нет») помнится в памяти транзакции: второй проход не спрашивает снова.
    /// </summary>
    private void ResolveSubjectLinksTx(OleDbConnection conn, OleDbTransaction tx)
    {
        var memory = MemoryOf(tx);
        if (memory.SubjectLinkBaseline is not int baseline)
        {
            return;
        }

        var fields = GetObjectLinkFields();
        if (fields.Count == 0)
        {
            return;
        }

        var ops = new List<(int Id, bool Service)>();
        using (var cmd = new OleDbCommand(
                   "SELECT DISTINCT op.[ID], op.[Создание] FROM ([Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) "
                   + "INNER JOIN [Операции] AS op ON f.[Операция] = op.[ID] "
                   + $"WHERE g.[Объект] > {baseline} AND f.[Расход] = False ORDER BY op.[ID]", conn, tx))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                ops.Add((Convert.ToInt32(r[0]), r[1] is not (null or DBNull) && Convert.ToInt32(r[1]) != 0));
            }
        }

        // Ответ на вопрос – один на исходный объект и поле: итоговых тёзок может быть несколько.
        var answers = new Dictionary<(int Source, string Key), bool>();
        foreach (var (opId, service) in ops)
        {
            var income = LinkPhaseObjects(conn, tx, opId, expense: false).Where(o => o.Id > baseline).ToList();
            if (income.Count == 0)
            {
                continue;
            }

            var expense = LinkPhaseObjects(conn, tx, opId, expense: true);
            foreach (var field in fields)
            {
                var key = SubjectLink.RootKey(field);
                foreach (var o in income)
                {
                    if (!memory.LinkDecided.Add((o.Id, key)) || LinkRowExistsTx(conn, tx, o.Id, key))
                    {
                        continue;
                    }

                    // Выбор окна – у объектов пользовательской операции (служебные продолжения несут прежнее).
                    if (!service && memory.StagedLinks.TryGetValue((o.Name.ToUpperInvariant(), field.Trim().ToUpperInvariant()), out var chosen))
                    {
                        if (chosen is int s)
                        {
                            WriteLinkTx(conn, tx, o.Id, key, s);
                        }

                        continue;
                    }

                    var same = expense.Where(e => e.ObjRef == o.ObjRef && e.ObjRef != 0).ToList();

                    var sources = same
                        .Select(e => (e.Id, Subject: LinkOfTx(conn, tx, e.Id, key)))
                        .Where(e => e.Subject is not null)
                        .ToList();
                    if (sources.Count == 0)
                    {
                        continue;
                    }

                    if (sources.Select(s => s.Subject).Distinct().Count() > 1)
                    {
                        AL.Services.DebugLog.Write($"связи с субъектами: у объекта {o.Id} («{o.Name}») исходные связаны с разными субъектами "
                                                   + $"по полю «{field}» – перенесена связь первого");
                    }

                    var (sourceId, subject) = sources[0];
                    // «Переместить» (11.10.2026): объект тот же, меняется только место – связь переходит без вопроса.
                    var carry = service || _moveInProgress;
                    if (!carry)
                    {
                        if (!answers.TryGetValue((sourceId, key), out carry))
                        {
                            var question = SubjectLink.TransferQuestion(SubjectNameTx(conn, tx, subject!.Value),
                                fields.Count > 1 ? field : null);
                            carry = SubjectLinkQuestion?.Invoke(question) ?? true;
                            answers[(sourceId, key)] = carry;
                        }
                    }

                    if (carry)
                    {
                        WriteLinkTx(conn, tx, o.Id, key, subject!.Value);
                    }
                }
            }
        }
    }

    /// <summary>Разные связи сохраняются раздельно при любом автоматическом соединении, без вопроса.</summary>
    private bool LinksAllowMerge(OleDbConnection conn, OleDbTransaction tx, int addedId, int foundId, string name)
    {
        var memory = MemoryOf(tx);
        if (memory.SubjectLinkBaseline is null)
        {
            return true;
        }

        var fields = GetObjectLinkFields();
        if (fields.Count == 0)
        {
            return true;
        }

        ResolveSubjectLinksTx(conn, tx);
        foreach (var field in fields)
        {
            var key = SubjectLink.RootKey(field);
            var a = LinkOfTx(conn, tx, addedId, key);
            var b = LinkOfTx(conn, tx, foundId, key);
            if (a == b)
            {
                continue;
            }

            return false;
        }

        return true;
    }

    /// <summary>Сколько раз субъект назван в связях объектов и в ссылочных полях записей.</summary>
    private int CountSubjectLinkMentions(OleDbConnection conn, int subjectId)
    {
        var total = 0;
        using var subjectCommand = new OleDbCommand($"SELECT [Имя] FROM {Q(SubjectSide.Table)} WHERE [ID] = {subjectId}", conn);
        var subjectName = Convert.ToString(subjectCommand.ExecuteScalar());
        foreach (var (meta, values) in new[] { ("Поля фазы", "Значения фазы"), ("Поля операции", "Значения операции") })
        {
            var ids = SubjectFieldIds(conn, null, meta);
            if (ids.Count == 0) continue;
            using var cmd = new OleDbCommand($"SELECT COUNT(*) FROM {Q(values)} WHERE [Поле] IN ({string.Join(",", ids)}) AND [Значение] = ?", conn);
            cmd.Parameters.AddWithValue("@subject", subjectName ?? "");
            total += Convert.ToInt32(cmd.ExecuteScalar());
        }
        try
        {
            using var cmd = new OleDbCommand(
                $"SELECT COUNT(*) FROM {Q(SubjectLink.Table)} WHERE {Q(SubjectLink.Subject)} = {subjectId}", conn);
            total += Convert.ToInt32(cmd.ExecuteScalar());
        }
        catch
        {
            // таблицы нет – связей нет
        }

        List<ExtraReference> links;
        try
        {
            links = GetExtraReferences().ToList();
        }
        catch
        {
            return total;
        }

        foreach (var table in links.Select(l => l.TableName).Append(SubjectSide.Table).Where(CanHaveLinkColumn))
        {
            foreach (var column in GetLinkColumnNames(table))
            {
                try
                {
                    using var cmd = new OleDbCommand($"SELECT COUNT(*) FROM {Q(table)} WHERE {Q(column)} = {subjectId}", conn);
                    total += Convert.ToInt32(cmd.ExecuteScalar());
                }
                catch
                {
                    // столбца нет – и ссылок нет
                }
            }
        }

        return total;
    }
}
