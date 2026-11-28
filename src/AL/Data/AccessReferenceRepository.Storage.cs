using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// «МЕСТО ХРАНЕНИЯ» (задание пользователя, 11.10.2026; см. <see cref="ObjectStorage"/>): столбец, ярлыки, наследование.
///
/// НАСЛЕДОВАНИЕ – ОБЩИМ ШАГОМ ФИКСАЦИИ ТРАНЗАКЦИИ (<see cref="ResolvePlacesTx"/> в CommitTx и перед всяким авто-соединением),
/// как связи с субъектами: по операциям, создавшим объекты транзакции (ключ больше рубежа BeginTx), в их порядке:
/// • окно действия выбрало место итоговому объекту (<see cref="StagePlace"/>, по названию; «Станет», «Переместить») –
///   пишется выбранное (только у объектов пользовательской операции: служебные продолжения несут прежнее);
/// • иначе – место исходного ТОГО ЖЕ НАЗВАНИЯ; нет такого – общее место всех исходных (у сделок – только одноимённых: полученное
///   за отданное лежит не там, где отданное); исходные из разных мест – место первого (окно в таком случае выбор требует);
/// • исходных нет («Добавить», получение) – у служебной операции место тёзки, решённого раньше в транзакции, иначе место по
///   умолчанию (<see cref="StageDefaultPlace"/> – открытый ярлык «1. Объекты»), иначе основное (пусто).
/// Объекты без мест в базе и без выбора – шаг ничего не делает (рубеж не берётся): у кого мест нет, тот за них не платит.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    private bool _storageColumnChecked;
    private string? _storageColumn;
    private string? _mainStorageName;

    /// <summary>Есть ли в «Объектах» непустые места (null – не проверяли); сброс – очистка базы.</summary>
    private bool? _anyPlace;

    /// <inheritdoc />
    public string StorageColumn
    {
        get
        {
            EnsureStorageColumn();
            return _storageColumn ?? ObjectStorage.DefaultColumn;
        }
    }

    /// <summary>Строка реестра «Порядок полей» с данным именем таблицы (null – нет).</summary>
    private static string? ReadStorageRegistry(OleDbConnection conn, string key)
    {
        try
        {
            using var cmd = new OleDbCommand($"SELECT TOP 1 [Поле] FROM {Q(TblFieldOrder)} WHERE [Таблица] = ? ORDER BY [ID]", conn);
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = key;
            return cmd.ExecuteScalar() is { } v and not DBNull && v.ToString()?.Trim() is { Length: > 0 } s ? s : null;
        }
        catch
        {
            return null;
        }
    }

    private static void WriteStorageRegistry(OleDbConnection conn, string key, string value)
    {
        using (var del = new OleDbCommand($"DELETE FROM {Q(TblFieldOrder)} WHERE [Таблица] = ?", conn))
        {
            del.Parameters.Add("?", OleDbType.VarWChar).Value = key;
            del.ExecuteNonQuery();
        }

        using var ins = new OleDbCommand($"INSERT INTO {Q(TblFieldOrder)} ([Таблица], [Поле], [Порядок]) VALUES (?, ?, 0)", conn);
        ins.Parameters.Add("?", OleDbType.VarWChar).Value = key;
        ins.Parameters.Add("?", OleDbType.VarWChar).Value = value;
        ins.ExecuteNonQuery();
    }

    /// <summary>
    /// Столбец заводится при открытии (эталон его несёт; прежние базы – здесь), имя – из реестра. Строки реестра нет – столбец
    /// по умолчанию (есть – записывается в реестр, нет – заводится). Реестр называет столбец, которого нет (сбой), – тоже по
    /// умолчанию.
    /// </summary>
    private void EnsureStorageColumn()
    {
        if (_storageColumnChecked)
        {
            return;
        }

        _storageColumnChecked = true;
        try
        {
            List<string> existing;
            string? registered;
            using (var conn = new OleDbConnection(ConnectionString))
            {
                conn.Open();
                existing = ColumnNamesOf(conn, ObjectStorage.Table).ToList();
                if (existing.Count == 0)
                {
                    _storageColumnChecked = false;   // базы ещё нет
                    return;
                }

                registered = ReadStorageRegistry(conn, ObjectStorage.Table);
            }

            bool Has(string name) => existing.Any(c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase));
            if (registered is not null && Has(registered))
            {
                _storageColumn = existing.First(c => string.Equals(c, registered, StringComparison.OrdinalIgnoreCase));
                return;
            }

            if (!Has(ObjectStorage.DefaultColumn))
            {
                ExecuteDdl($"ALTER TABLE {Q(ObjectStorage.Table)} ADD COLUMN {Q(ObjectStorage.DefaultColumn)} TEXT(255)");
            }

            using (var conn = new OleDbConnection(ConnectionString))
            {
                conn.Open();
                WriteStorageRegistry(conn, ObjectStorage.Table, ObjectStorage.DefaultColumn);
            }

            _storageColumn = ObjectStorage.DefaultColumn;
        }
        catch (Exception ex)
        {
            _storageColumnChecked = false;
            AL.Services.DebugLog.Write("место хранения: столбец не заведён – " + ex.Message);
        }
    }

    /// <summary>Столбец переименован в дереве «Свойств» (RenameColumn) – реестр за ним.</summary>
    private void StorageColumnRenamed(string table, string oldName, string newName)
    {
        if (!string.Equals(table, ObjectStorage.Table, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(oldName, StorageColumn, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        using (var conn = new OleDbConnection(ConnectionString))
        {
            conn.Open();
            WriteStorageRegistry(conn, ObjectStorage.Table, newName.Trim());
        }

        _storageColumn = newName.Trim();
    }

    /// <summary>«Очистить базу»: реестр стёрт – столбцу возвращается имя по умолчанию, основному ярлыку – тоже.</summary>
    private void ResetStorageAfterClear()
    {
        var current = _storageColumn;
        _storageColumnChecked = false;
        _storageColumn = null;
        _mainStorageName = null;
        _anyPlace = null;
        _stagedDefaultPlace = null;
        if (current is not null && !string.Equals(current, ObjectStorage.DefaultColumn, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                RenameColumn(new ReferenceTableOptions { TableName = ObjectStorage.Table, IdColumn = "ID", UniqueColumn = current },
                    current, ObjectStorage.DefaultColumn);
            }
            catch (Exception ex)
            {
                AL.Services.DebugLog.Write("место хранения: прежнее имя столбца не возвращено – " + ex.Message);
            }
        }

        EnsureStorageColumn();
    }

    // ==================== Основной ярлык ====================

    /// <inheritdoc />
    public string MainStorageName
    {
        get
        {
            if (_mainStorageName is { } cached)
            {
                return cached;
            }

            try
            {
                using var conn = new OleDbConnection(ConnectionString);
                conn.Open();
                _mainStorageName = ReadStorageRegistry(conn, ObjectStorage.MainTabRegistry) ?? ObjectStorage.DefaultMainTab;
            }
            catch
            {
                return ObjectStorage.DefaultMainTab;
            }

            return _mainStorageName;
        }
    }

    /// <inheritdoc />
    public void RenameMainStorage(string newName)
    {
        var n = ObjectStorage.Norm(newName);
        if (n.Length == 0)
        {
            throw new InvalidOperationException("Название места хранения не может быть пустым.");
        }

        if (!ObjectStorage.Same(n, MainStorageName) && GetStoragePlaces().Any(p => ObjectStorage.Same(p, n)))
        {
            throw new InvalidOperationException($"Место хранения «{n}» уже есть.");
        }

        using (var conn = new OleDbConnection(ConnectionString))
        {
            conn.Open();
            WriteStorageRegistry(conn, ObjectStorage.MainTabRegistry, n);
        }

        _mainStorageName = n;
    }

    /// <inheritdoc />
    public void RenameStoragePlace(string oldValue, string newValue)
    {
        var o = ObjectStorage.Norm(oldValue);
        var n = ObjectStorage.Norm(newValue);
        if (n.Length == 0)
        {
            throw new InvalidOperationException("Название места хранения не может быть пустым.");
        }

        if (o.Length == 0 || ObjectStorage.Same(o, MainStorageName))
        {
            RenameMainStorage(n);   // основное место: в базе пусто – меняется только имя ярлыка
            return;
        }

        if (ObjectStorage.Same(o, n))
        {
            return;
        }

        if (ObjectStorage.Same(n, MainStorageName) || GetStoragePlaces().Any(p => ObjectStorage.Same(p, n)))
        {
            throw new InvalidOperationException($"Место хранения «{n}» уже есть.");
        }

        var order = GetStoragePlaces().ToList();   // ярлык остаётся на своём месте (22.10.2026)

        // Как правка значения словаря в «Свойствах»: записи объектов (и выбывших – это их история), зависимая ветвь, словарь поля,
        // синонимы.
        var column = StorageColumn;
        RenameColumnValue(ObjectStorage.Table, column, o, n);
        try { PropagateOwnerValueRename(ObjectStorage.Table, column, o, n); }
        catch { /* зависимой ветви нет либо не поправилась – записи объектов уже переименованы */ }

        if (GetFieldDictionaryValues(column).Any(v => ObjectStorage.Same(v, o)))
        {
            DeleteFieldDictionaryValue(column, o);
            AddFieldDictionaryValue(column, n);
        }

        try { RenameSynonymsValue(column, o, n); }
        catch { /* синонимы перенести не удалось – место уже переименовано */ }

        SavePlaceOrder(order.Select(p => ObjectStorage.Same(p, o) ? n : p).ToList());
    }

    // ==================== Места ====================

    /// <inheritdoc />
    public IReadOnlyList<string> GetStoragePlaces()
    {
        var column = StorageColumn;
        var set = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
        try
        {
            foreach (var v in GetDistinctColumnValues(ObjectStorage.Table, column))
            {
                if (ObjectStorage.Norm(v) is { Length: > 0 } n)
                {
                    set.Add(n);
                }
            }
        }
        catch
        {
            // столбца нет – мест нет
        }

        foreach (var v in GetFieldDictionaryValues(column))
        {
            if (ObjectStorage.Norm(v) is { Length: > 0 } n)
            {
                set.Add(n);
            }
        }

        return OrderPlaces(set);   // порядок ярлыков – записанный (22.10.2026), прочие – по алфавиту
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<int, string> GetObjectPlaces(IReadOnlyCollection<int> objectIds)
    {
        var result = new Dictionary<int, string>();
        if (objectIds.Count == 0)
        {
            return result;
        }

        var column = StorageColumn;
        using var conn = OpenConnection();
        foreach (var chunk in objectIds.Distinct().Chunk(500))
        {
            using var cmd = new OleDbCommand(
                $"SELECT [ID], {Q(column)} FROM {Q(ObjectStorage.Table)} WHERE [ID] IN ({string.Join(",", chunk)})", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                result[Convert.ToInt32(r[0])] = ObjectStorage.Norm(r[1] is DBNull ? null : r[1]?.ToString());
            }
        }

        return result;
    }

    /// <summary>Есть ли в базе хоть одно непустое место (раз за сеанс; ставится и записью места).</summary>
    private bool AnyPlaceInBase(OleDbConnection conn, OleDbTransaction tx)
    {
        if (_anyPlace is { } known)
        {
            return known;
        }

        using var cmd = new OleDbCommand(
            $"SELECT TOP 1 [ID] FROM {Q(ObjectStorage.Table)} WHERE {Q(StorageColumn)} Is Not Null AND Trim({Q(StorageColumn)}) <> ''",
            conn, tx);
        _anyPlace = cmd.ExecuteScalar() is not (null or DBNull);
        return _anyPlace.Value;
    }

    /// <summary>Место объекта (пусто – основное).</summary>
    private string PlaceOfTx(OleDbConnection conn, OleDbTransaction tx, int objectId)
    {
        using var cmd = new OleDbCommand($"SELECT {Q(StorageColumn)} FROM {Q(ObjectStorage.Table)} WHERE [ID] = {objectId}", conn, tx);
        return ObjectStorage.Norm(cmd.ExecuteScalar() is { } v and not DBNull ? v.ToString() : null);
    }

    private void WritePlaceTx(OleDbConnection conn, OleDbTransaction tx, int objectId, string place)
    {
        using var cmd = new OleDbCommand($"UPDATE {Q(ObjectStorage.Table)} SET {Q(StorageColumn)} = ? WHERE [ID] = {objectId}", conn, tx);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = place.Length == 0 ? DBNull.Value : place;
        cmd.ExecuteNonQuery();
        if (place.Length > 0)
        {
            _anyPlace = true;
        }
    }

    /// <summary>Условие отбора тёзки при авто-соединении: то же место (параметр – место присоединяемого).</summary>
    private string SamePlaceSql(string alias = "")
        => $" AND {ObjectStorage.ValueSql(alias.Length == 0 ? Q(ObjectStorage.Table) : alias, StorageColumn)} = ? ";

    // ==================== Выбор окна ====================

    private readonly Dictionary<string, string> _stagedPlaces = new(StringComparer.CurrentCultureIgnoreCase);
    private string? _stagedDefaultPlace;

    /// <inheritdoc />
    public void StagePlace(string objectName, string? place)
    {
        var n = TextNorm.Normalize(objectName ?? string.Empty);
        if (n.Length == 0)
        {
            return;
        }

        lock (_stagedPlaces)
        {
            _stagedPlaces[n] = ObjectStorage.Norm(place);
        }
    }

    /// <inheritdoc />
    public void StageDefaultPlace(string? place)
    {
        lock (_stagedPlaces)
        {
            _stagedDefaultPlace = ObjectStorage.Norm(place);
        }
    }

    /// <inheritdoc />
    public string CurrentPlace => _stagedDefaultPlace ?? string.Empty;

    private void DiscardStagedPlaces()
    {
        lock (_stagedPlaces)
        {
            _stagedPlaces.Clear();
        }
    }

    /// <summary>Рубеж объектов транзакции для мест (только если места вообще есть – в базе либо выбраны окном).</summary>
    private void RememberStorageBaseline(OleDbConnection conn, OleDbTransaction tx)
    {
        Dictionary<string, string> staged;
        string? fallback;
        lock (_stagedPlaces)
        {
            staged = new Dictionary<string, string>(_stagedPlaces, StringComparer.CurrentCultureIgnoreCase);
            fallback = _stagedDefaultPlace;   // открытый ярлык не расходуется – действует до смены ярлыка
            _stagedPlaces.Clear();
        }

        if (!staged.Values.Any(v => v.Length > 0) && string.IsNullOrEmpty(fallback) && !AnyPlaceInBase(conn, tx))
        {
            return;
        }

        var memory = MemoryOf(tx);
        memory.StagedPlaces = staged;
        memory.DefaultPlace = fallback ?? string.Empty;
        memory.PlaceBaseline = ObjectBaselineOf(conn, tx);
    }

    /// <summary>Операции сделок: полученное за отданное места отданного не наследует.</summary>
    private static readonly HashSet<int> DealOperationNumbers = new() { 11 };

    /// <summary>
    /// РАЗРЕШИТЬ МЕСТА ОБЪЕКТОВ ТРАНЗАКЦИИ, СОЗДАННЫХ К ЭТОМУ МОМЕНТУ (см. описание класса). Зовётся повторно: при фиксации и перед
    /// авто-соединением (место присоединяемого должно быть известно). Решённое помнится в памяти транзакции.
    /// </summary>
    private void ResolvePlacesTx(OleDbConnection conn, OleDbTransaction tx)
    {
        var memory = MemoryOf(tx);
        if (memory.PlaceBaseline is not int baseline)
        {
            return;
        }

        var ops = new List<(int Id, bool Service, int Number)>();
        using (var cmd = new OleDbCommand(
                   "SELECT DISTINCT op.[ID], op.[Создание], op.[Номер операции] FROM ([Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) "
                   + "INNER JOIN [Операции] AS op ON f.[Операция] = op.[ID] "
                   + $"WHERE g.[Объект] > {baseline} AND f.[Расход] = False ORDER BY op.[ID]", conn, tx))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                var id = Convert.ToInt32(r[0]);
                if (!memory.PlaceOpsDone.Contains(id))
                {
                    ops.Add((id, r[1] is not (null or DBNull) && Convert.ToInt32(r[1]) != 0,
                        r[2] is null or DBNull ? 0 : Convert.ToInt32(r[2])));
                }
            }
        }

        foreach (var (opId, service, number) in ops)
        {
            var income = LinkPhaseObjects(conn, tx, opId, expense: false).Where(o => o.Id > baseline).ToList();
            List<(LinkObject Obj, string Place)>? expense = null;
            foreach (var o in income)
            {
                if (!memory.PlaceDecided.Add(o.Id))
                {
                    continue;
                }

                string place;
                if (!service && memory.StagedPlaces.TryGetValue(o.Name, out var chosen))
                {
                    place = chosen;
                }
                else
                {
                    expense ??= LinkPhaseObjects(conn, tx, opId, expense: true)
                        .Select(e => (e, PlaceOfTx(conn, tx, e.Id))).ToList();
                    var same = expense.Where(e => e.Obj.ObjRef == o.ObjRef && o.ObjRef != 0).ToList();
                    var pool = same.Count > 0 || DealOperationNumbers.Contains(number) ? same : expense;
                    if (pool.Count > 0)
                    {
                        place = pool[0].Place;
                        if (pool.Select(p => p.Place.ToUpperInvariant()).Distinct().Count() > 1)
                        {
                            AL.Services.DebugLog.Write($"место хранения: у объекта {o.Id} («{o.Name}») исходные из разных мест – взято место первого");
                        }
                    }
                    else if (service)
                    {
                        // Служебный объект из ничего (недостающее при «Изменить», объект-субъект при запуске…) – место тёзки,
                        // решённого раньше в этой транзакции, иначе основное: открытый ярлык – дело пользовательских действий.
                        place = memory.PlaceByName.TryGetValue(o.ObjRef, out var twin) ? twin : string.Empty;
                    }
                    else
                    {
                        place = memory.DefaultPlace;
                    }
                }

                memory.PlaceByName[o.ObjRef] = place;
                if (place.Length > 0)
                {
                    WritePlaceTx(conn, tx, o.Id, place);
                }
            }

            memory.PlaceOpsDone.Add(opId);
        }
    }

    /// <summary>Место присоединяемого для отбора тёзки (места объектов транзакции разрешаются заранее).</summary>
    private string PlaceForMerge(OleDbConnection conn, OleDbTransaction tx, int addedId)
    {
        if (MemoryOf(tx).PlaceBaseline is null)
        {
            return string.Empty;   // мест нет ни в базе, ни в выборе – у всех основное
        }

        ResolvePlacesTx(conn, tx);
        return PlaceOfTx(conn, tx, addedId);
    }

    // ==================== Переместить ====================

    /// <inheritdoc />
    public int MoveObjects(IReadOnlyList<ModifyObjectInput> items, string? place, DateTime registrationDate, DateTime operationTime,
        string? comment, IReadOnlyList<PhaseValueData> expensePhaseValues, IReadOnlyList<PhaseValueData> incomePhaseValues,
        IReadOnlyList<PhaseValueData> operationValues, double addedWork = 0d, int? replacesOperationId = null,
        int? initiatorSubjectId = null)
    {
        if (items.Count == 0)
        {
            throw new InvalidOperationException("Для перемещения нужно выбрать хотя бы один объект.");
        }

        // place = null – места уже выбраны окном по строкам «Станет» (StagePlace); иначе – одно место всем.
        if (place is not null)
        {
            var target = ObjectStorage.Norm(place);
            if (ObjectStorage.Same(target, MainStorageName))
            {
                target = string.Empty;   // имя основного ярлыка – это пустое поле
            }

            // Название результата – прежнее: место выбирается ему по названию (StagePlace), связи и резерв переходят, как у «Изменить».
            var names = GetObjectsInfo(items.Select(i => i.SourceId).ToList()).ToDictionary(i => i.Id, i => i.Name);
            foreach (var it in items)
            {
                if (names.TryGetValue(it.SourceId, out var n))
                {
                    StagePlace(n, target);
                }
            }
        }

        _moveInProgress = true;
        try
        {
            return ModifyObjects(items, registrationDate, operationTime, comment, expensePhaseValues, incomePhaseValues,
                operationValues, createdNames: null, addedWork: addedWork, replacesOperationId, initiatorSubjectId);
        }
        finally
        {
            _moveInProgress = false;
        }
    }

    /// <summary>«Изменить» идёт от «Переместить»: блок – действие 22, связи с субъектами переходят без вопроса.</summary>
    private bool _moveInProgress;

    /// <summary>Действие блока «Изменить»: 9 либо «Переместить».</summary>
    private int ModifyBlockAction => _moveInProgress ? ObjectStorage.MoveAction : 9;

    /// <inheritdoc />
    public int MoveWholeObjects(IReadOnlyList<int> objectIds, string? place, DateTime moment, string? comment,
        IReadOnlyList<PhaseValueData> expensePhaseValues, IReadOnlyList<PhaseValueData> incomePhaseValues,
        IReadOnlyList<PhaseValueData> operationValues)
    {
        var info = GetObjectsInfo(objectIds.ToList());
        var items = info.Select(i => new ModifyObjectInput(i.Id, null, null, null, Name: i.Name, Values: i.Amounts)).ToList();
        return MoveObjects(items, place, moment, moment, comment, expensePhaseValues, incomePhaseValues, operationValues);
    }

    // ==================== Порядок ярлыков, добавление и удаление мест (решение пользователя, 22.10.2026) ====================

    private static List<string> ReadPlaceOrder(OleDbConnection conn)
    {
        var list = new List<string>();
        try
        {
            using var cmd = new OleDbCommand(
                $"SELECT [Поле] FROM {Q(TblFieldOrder)} WHERE [Таблица] = ? ORDER BY [Порядок], [ID]", conn);
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = ObjectStorage.OrderRegistry;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r[0] is not DBNull && ObjectStorage.Norm(r[0]?.ToString()) is { Length: > 0 } n)
                {
                    list.Add(n);
                }
            }
        }
        catch
        {
            // реестра нет – порядок по алфавиту
        }

        return list;
    }

    private static void WritePlaceOrder(OleDbConnection conn, IReadOnlyList<string> places)
    {
        using (var del = new OleDbCommand($"DELETE FROM {Q(TblFieldOrder)} WHERE [Таблица] = ?", conn))
        {
            del.Parameters.Add("?", OleDbType.VarWChar).Value = ObjectStorage.OrderRegistry;
            del.ExecuteNonQuery();
        }

        for (var i = 0; i < places.Count; i++)
        {
            using var ins = new OleDbCommand($"INSERT INTO {Q(TblFieldOrder)} ([Таблица], [Поле], [Порядок]) VALUES (?, ?, ?)", conn);
            ins.Parameters.Add("?", OleDbType.VarWChar).Value = ObjectStorage.OrderRegistry;
            ins.Parameters.Add("?", OleDbType.VarWChar).Value = places[i];
            ins.Parameters.Add("?", OleDbType.Integer).Value = i;
            ins.ExecuteNonQuery();
        }
    }

    /// <summary>Места в порядке ярлыков: сперва записанный порядок, затем прочие по алфавиту.</summary>
    private List<string> OrderPlaces(IEnumerable<string> places)
    {
        var all = places.ToList();
        List<string> saved;
        using (var conn = new OleDbConnection(ConnectionString))
        {
            conn.Open();
            saved = ReadPlaceOrder(conn);
        }

        var result = new List<string>();
        foreach (var s in saved)
        {
            if (all.FirstOrDefault(p => ObjectStorage.Same(p, s)) is { } p && !result.Any(x => ObjectStorage.Same(x, p)))
            {
                result.Add(p);
            }
        }

        result.AddRange(all.Where(p => !result.Any(x => ObjectStorage.Same(x, p))));
        return result;
    }

    private void SavePlaceOrder(IReadOnlyList<string> places)
    {
        using var conn = new OleDbConnection(ConnectionString);
        conn.Open();
        WritePlaceOrder(conn, places);
    }

    /// <inheritdoc />
    public void AddStoragePlace(string name, string? after)
    {
        var n = ObjectStorage.Norm(name);
        if (n.Length == 0)
        {
            throw new InvalidOperationException("Название места хранения не может быть пустым.");
        }

        var places = GetStoragePlaces().ToList();
        if (ObjectStorage.Same(n, MainStorageName) || places.Any(p => ObjectStorage.Same(p, n)))
        {
            throw new InvalidOperationException($"Место хранения «{n}» уже есть.");
        }

        AddFieldDictionaryValue(StorageColumn, n);   // сразу в словарь поля – «Свойства» его видят
        var index = after is null ? -1 : places.FindIndex(p => ObjectStorage.Same(p, after));
        var at = after is null ? places.Count
            : ObjectStorage.Norm(after).Length == 0 || ObjectStorage.Same(after, MainStorageName) ? 0
            : index < 0 ? places.Count : index + 1;
        places.Insert(at, n);
        SavePlaceOrder(places);
    }

    /// <inheritdoc />
    public void DeleteStoragePlace(string name)
    {
        var n = ObjectStorage.Norm(name);
        if (n.Length == 0 || ObjectStorage.Same(n, MainStorageName))
        {
            throw new InvalidOperationException(AL.Services.Lang.F("«{0}» – служебное значение (основное место хранения): его нельзя удалить, можно переименовать.", MainStorageName));
        }

        // Как в «Свойствах» (ValueUsedInBase): значение, стоящее хоть в одной записи объектов (и выбывших – это их история), не удаляется.
        bool used;
        using (var conn = OpenConnection())
        {
            using var cmd = new OleDbCommand(
                $"SELECT COUNT(*) FROM {Q(ObjectStorage.Table)} WHERE Trim({Q(StorageColumn)}) = ?", conn);
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = n;
            used = Convert.ToInt32(cmd.ExecuteScalar()) > 0;
        }

        if (used)
        {
            throw new InvalidOperationException("Удаление невозможно, так как значение используется в базе.");
        }

        foreach (var v in GetFieldDictionaryValues(StorageColumn).Where(v => ObjectStorage.Same(v, n)).ToList())
        {
            DeleteFieldDictionaryValue(StorageColumn, v);
        }

        SavePlaceOrder(GetStoragePlaces().Where(p => !ObjectStorage.Same(p, n)).ToList());
    }

    /// <inheritdoc />
    public void MoveStoragePlace(string name, string target)
    {
        var places = GetStoragePlaces().ToList();
        var from = places.FindIndex(p => ObjectStorage.Same(p, name));
        if (from < 0)
        {
            return;
        }

        var to = ObjectStorage.Norm(target).Length == 0 || ObjectStorage.Same(target, MainStorageName)
            ? 0
            : places.FindIndex(p => ObjectStorage.Same(p, target));
        if (to < 0 || to == from)
        {
            return;
        }

        // Номер ярлыка-цели до перестановки: вправо – встаёт за ним, влево – перед ним (как листы в Экселе).
        var moved = places[from];
        places.RemoveAt(from);
        places.Insert(to, moved);
        SavePlaceOrder(places);
    }
}
