using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// ПОЛЬЗОВАТЕЛЬСКИЕ ИЗМЕРИТЕЛИ У ОБЪЕКТОВ (решения пользователя, 09.10.2026; см. <see cref="UserMeasureLog"/>). Сахару
/// указывают калории; разрезанный сахар получает другое название, и указывать калории каждому потомку трудоёмко и
/// бессмысленно – число считается у каждого потомка, а объединившиеся объекты складывают свои числа.
///
/// ЗАПИСЬ – ОБЩИМ ШАГОМ ФИКСАЦИИ ТРАНЗАКЦИИ (<see cref="WriteUserMeasuresOfTx"/> в CommitTx), а не в каждом из десятков мест
/// записи объектов: по операциям, создавшим объекты транзакции (ключ больше рубежа, запомненного BeginTx), в их порядке
/// число расходной фазы переходит к приходной, как масса:
/// • объекту прихода ТОГО ЖЕ НАЗВАНИЯ, что исходный, – доля по величине (разделение, остаток, передача, соединение,
///   «Изменить», «Отработать», резерв); величины прихода больше исходной не бывает – доля не больше единицы;
/// • прочее (новые названия: сборка, плавка, разрезание с новыми названиями, разборка, разложение, «Изменить» с новым
///   названием) – объектам прихода других названий, по величине;
/// • в СДЕЛКАХ (операция 11) отданное другим названиям не переходит: полученное от «чужого» пришло со своим числом;
/// • объект без источника (добавлен, получен от «чужого», служебно добавлен) – значение поля у названия × величина.
/// Отрицательные (обещано отдать) числа не несут. Строка пишется у всякого нового объекта блока, и нулевая: отсутствие
/// строки значит «объект старше 09.10.2026», ему число считается по названию при чтении.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>Пользовательское числовое поле объектов: ключ, допсправочник, столбец, путь для отчёта.</summary>
    private sealed record UserField(string Key, ExtraReference Link, string Column, CharacteristicKey Characteristic);

    private (int Version, IReadOnlyList<UserField> Fields, IReadOnlyList<ExtraReference> Links)? _userFields;

    /// <summary>Числовые поля объектов (как <see cref="GetObjectNumericFields"/>), с ключами; память – до смены схемы.</summary>
    private (IReadOnlyList<UserField> Fields, IReadOnlyList<ExtraReference> Links) ObjectUserFields()
    {
        int version;
        lock (SchemaLock)
        {
            version = _schemaVersion;
        }

        if (_userFields is { } cached && cached.Version == version)
        {
            return (cached.Fields, cached.Links);
        }

        var fields = new List<UserField>();
        List<ExtraReference> links;
        try
        {
            links = GetExtraReferences().ToList();
        }
        catch
        {
            return (fields, Array.Empty<ExtraReference>());
        }

        foreach (var link in links)
        {
            if (PathOf(link, links, 0) is not { } path || !path.StartsWith("Объект: ", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var column in GetNumericColumnNames(link.TableName))
            {
                if (string.Equals(column, "ID", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(column, link.Field, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                fields.Add(new UserField(UserMeasureLog.KeyOf(link.TableName, column), link, column, new CharacteristicKey(path, column)));
            }
        }

        _userFields = (version, fields, links);
        return (fields, links);
    }

    /// <summary>
    /// Столбец допсправочника удалён (<paramref name="newName"/> null) либо переименован – строки чисел объектов по его ключу
    /// удаляются либо получают новый ключ. Не числовой столбец строк не имеет – запрос ничего не тронет.
    /// </summary>
    private void UserMeasureColumnGone(string table, string column, string? newName)
    {
        if (!DatabaseSchema.IsExtraReferenceTable(table))
        {
            return;
        }

        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(newName is null
                ? $"DELETE FROM {Q(UserMeasureLog.Table)} WHERE {Q(UserMeasureLog.Field)} = ?"
                : $"UPDATE {Q(UserMeasureLog.Table)} SET {Q(UserMeasureLog.Field)} = ? WHERE {Q(UserMeasureLog.Field)} = ?", conn);
            if (newName is not null)
            {
                cmd.Parameters.Add("?", OleDbType.VarWChar).Value = UserMeasureLog.KeyOf(table, newName);
            }

            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = UserMeasureLog.KeyOf(table, column);
            cmd.ExecuteNonQuery();

            // Единицы поля («Единицы измерения», ярлык поля): ключ – в столбце «Валюта»; основная единица звалась именем поля.
            using var units = new OleDbCommand(newName is null
                ? $"DELETE FROM {Q(MeasureUnits.Table)} WHERE {Q(MeasureUnits.MeasureCode)} = {Measures.UserCode} AND {Q(MeasureUnits.Currency)} = ?"
                : $"UPDATE {Q(MeasureUnits.Table)} SET {Q(MeasureUnits.Currency)} = ? "
                  + $"WHERE {Q(MeasureUnits.MeasureCode)} = {Measures.UserCode} AND {Q(MeasureUnits.Currency)} = ?", conn);
            if (newName is not null)
            {
                units.Parameters.Add("?", OleDbType.VarWChar).Value = UserMeasureLog.KeyOf(table, newName);
            }

            units.Parameters.Add("?", OleDbType.VarWChar).Value = UserMeasureLog.KeyOf(table, column);
            units.ExecuteNonQuery();
            if (newName is not null)
            {
                using var baseName = new OleDbCommand(
                    $"UPDATE {Q(MeasureUnits.Table)} SET {Q(MeasureUnits.Name)} = ? WHERE {Q(MeasureUnits.MeasureCode)} = {Measures.UserCode} "
                    + $"AND {Q(MeasureUnits.Currency)} = ? AND {Q(MeasureUnits.Name)} = ?", conn);
                baseName.Parameters.Add("?", OleDbType.VarWChar).Value = newName;
                baseName.Parameters.Add("?", OleDbType.VarWChar).Value = UserMeasureLog.KeyOf(table, newName);
                baseName.Parameters.Add("?", OleDbType.VarWChar).Value = column;
                baseName.ExecuteNonQuery();
            }

            AL.Data.UnitShow.Invalidate();
        }
        catch (Exception ex)
        {
            AL.Services.DebugLog.Write("пользовательские измерители: правка ключа поля не удалась – " + ex.Message);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<Measure> GetUserMeasures() => ObjectUserFields().Fields.Select(f => Measures.UserOf(f.Key)).ToList();

    /// <inheritdoc />
    public string? UserMeasureKeyOf(CharacteristicKey field)
        => ObjectUserFields().Fields.FirstOrDefault(f => f.Characteristic == field)?.Key;

    /// <summary>
    /// Значение поля у названия объекта (без умножения на величину): ключ допсправочника – значение его поля у владельца
    /// (у «Справочника объектов» – запись названия, у вложенного – по цепочке). null – значения нет.
    /// </summary>
    private static double? NameFieldValue(OleDbConnection conn, OleDbTransaction? tx, int objRef, UserField field,
        IReadOnlyList<ExtraReference> links, Dictionary<(int, string), double?> memo)
    {
        if (memo.TryGetValue((objRef, field.Key), out var known))
        {
            return known;
        }

        double? result = null;
        if (KeyValueOf(conn, tx, objRef, field.Link, links, 0) is { Length: > 0 } key)
        {
            using var cmd = new OleDbCommand(
                $"SELECT TOP 1 {Q(field.Column)} FROM {Q(field.Link.TableName)} WHERE {Q(field.Link.Field)} = ?", conn, tx);
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = key;
            if (cmd.ExecuteScalar() is { } v and not DBNull)
            {
                result = Convert.ToDouble(v);
            }
        }

        memo[(objRef, field.Key)] = result;
        return result;
    }

    /// <summary>Значение ключевого поля допсправочника <paramref name="link"/> для названия (текстом; null – нет).</summary>
    private static string? KeyValueOf(OleDbConnection conn, OleDbTransaction? tx, int objRef, ExtraReference link,
        IReadOnlyList<ExtraReference> links, int depth)
    {
        if (depth > 10)
        {
            return null;
        }

        if (string.Equals(link.OwnerTable, "Справочник объектов", StringComparison.OrdinalIgnoreCase))
        {
            using var cmd = new OleDbCommand($"SELECT {Q(link.Field)} FROM [Справочник объектов] WHERE [ID] = ?", conn, tx);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
            return cmd.ExecuteScalar() is { } v and not DBNull ? v.ToString()?.Trim() : null;
        }

        var owner = links.FirstOrDefault(r => string.Equals(r.TableName, link.OwnerTable, StringComparison.OrdinalIgnoreCase));
        if (owner is null || KeyValueOf(conn, tx, objRef, owner, links, depth + 1) is not { Length: > 0 } ownerKey)
        {
            return null;
        }

        using var c2 = new OleDbCommand(
            $"SELECT TOP 1 {Q(link.Field)} FROM {Q(owner.TableName)} WHERE {Q(owner.Field)} = ?", conn, tx);
        c2.Parameters.Add("?", OleDbType.VarWChar).Value = ownerKey;
        return c2.ExecuteScalar() is { } v2 and not DBNull ? v2.ToString()?.Trim() : null;
    }

    /// <summary>Объект операции: ключ, название, величины, плановый.</summary>
    private readonly record struct UmObject(int Id, int ObjRef, Amounts A, bool Planned)
    {
        public bool Negative => A.AnyNegative;
    }

    private static List<UmObject> UmPhaseObjects(OleDbConnection conn, OleDbTransaction tx, int opId, bool expense)
    {
        var list = new List<UmObject>();
        using var cmd = new OleDbCommand(
            $"SELECT o.[ID], o.[Объект], o.[Плановый], {Measures.ColumnsSql("o")} FROM ([Группы] AS g INNER JOIN [Фаза] AS f "
            + "ON g.[Фаза] = f.[ID]) INNER JOIN [Объекты] AS o ON g.[Объект] = o.[ID] "
            + $"WHERE f.[Операция] = {opId} AND f.[Расход] = {(expense ? "True" : "False")} ORDER BY o.[ID]", conn, tx);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new UmObject(Convert.ToInt32(r["ID"]), r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]),
                Amounts.Read(r), r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"])));
        }

        return list;
    }

    /// <summary>Собственная величина объекта (мерой его формата; нет – первый ненулевой показатель).</summary>
    private static double OwnAmountOf(OleDbConnection conn, OleDbTransaction? tx, UmObject o)
        => MeasureOfObjectTx(conn, tx, o.ObjRef, o.A) is { } m ? Math.Abs((double)o.A.Value(m)) : 0d;

    /// <summary>
    /// Веса объектов при раздаче числа – как у массы: общий сохраняющий измеритель (масса, объём, длина, площадь), если он есть
    /// у всех; иначе собственная величина; всё по нулям – поровну.
    /// </summary>
    private static double[] UmWeights(OleDbConnection conn, OleDbTransaction tx, IReadOnlyList<UmObject> objects)
    {
        foreach (var m in Measures.Conserved)
        {
            if (objects.All(o => o.A.Value(m) > 0m))
            {
                return objects.Select(o => (double)o.A.Value(m)).ToArray();
            }
        }

        var own = objects.Select(o => OwnAmountOf(conn, tx, o)).ToArray();
        return own.Sum() > 0d ? own : objects.Select(_ => 1d).ToArray();
    }

    /// <summary>Вес одного объекта в той же мере, что и <paramref name="like"/> (для доли тёзок в исходном).</summary>
    private static double UmWeightLike(OleDbConnection conn, OleDbTransaction tx, UmObject o, IReadOnlyList<UmObject> like)
    {
        foreach (var m in Measures.Conserved)
        {
            if (o.A.Value(m) > 0m && like.All(x => x.A.Value(m) > 0m))
            {
                return (double)o.A.Value(m);
            }
        }

        return OwnAmountOf(conn, tx, o);
    }

    /// <summary>
    /// Число объекта по полю: записанное; строки нет – по названию × величина (объект старше 09.10.2026). null – НЕИЗВЕСТНО
    /// (у названия поле не заполнено, либо записано пусто). Потомок неизвестен, только если ВСЕ его источники неизвестны;
    /// иначе несёт сумму известных (у муки калорий не указано – тесто несёт калории сахара).
    /// </summary>
    private static double? UmValueOf(OleDbConnection conn, OleDbTransaction? tx, UmObject o, UserField field,
        IReadOnlyList<ExtraReference> links, Dictionary<(int, string), double?> memo)
    {
        if (o.Negative)
        {
            return 0d;
        }

        using (var cmd = new OleDbCommand(
                   $"SELECT TOP 1 {Q(UserMeasureLog.Number)} FROM {Q(UserMeasureLog.Table)} "
                   + $"WHERE {Q(UserMeasureLog.Object)} = {o.Id} AND {Q(UserMeasureLog.Field)} = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = field.Key;
            if (cmd.ExecuteScalar() is { } v)
            {
                return v is DBNull ? null : Convert.ToDouble(v);
            }
        }

        return NameFieldValue(conn, tx, o.ObjRef, field, links, memo) is double nv ? nv * OwnAmountOf(conn, tx, o) : null;
    }

    private static bool UmHasRow(OleDbConnection conn, OleDbTransaction tx, int objectId, string key)
    {
        using var cmd = new OleDbCommand(
            $"SELECT COUNT(*) FROM {Q(UserMeasureLog.Table)} WHERE {Q(UserMeasureLog.Object)} = {objectId} AND {Q(UserMeasureLog.Field)} = ?",
            conn, tx);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = key;
        return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
    }

    private static void UmWrite(OleDbConnection conn, OleDbTransaction tx, int objectId, string key, double? value)
        => InsertRowTx(conn, tx, UserMeasureLog.Table,
            (UserMeasureLog.Object, OleDbType.Integer, objectId),
            (UserMeasureLog.Field, OleDbType.VarWChar, key),
            (UserMeasureLog.Number, OleDbType.Double, value is double d ? Math.Round(d, 4, MidpointRounding.AwayFromZero) : DBNull.Value));

    /// <summary>Рубеж объектов транзакции для пользовательских измерителей (только если такие поля есть).</summary>
    private void RememberUserMeasureBaseline(OleDbConnection conn, OleDbTransaction tx)
    {
        if (ObjectUserFields().Fields.Count == 0)
        {
            return;
        }

        MemoryOf(tx).UserMeasureBaseline = ObjectBaselineOf(conn, tx);
    }

    /// <summary>Перенести числа пользовательских измерителей по операциям транзакции (см. описание класса).</summary>
    private void WriteUserMeasuresOfTx(OleDbConnection conn, OleDbTransaction tx)
    {
        if (MemoryOf(tx).UserMeasureBaseline is not int baseline)
        {
            return;
        }

        var (fields, links) = ObjectUserFields();
        if (fields.Count == 0)
        {
            return;
        }

        var ops = new List<(int Id, int Number)>();
        using (var cmd = new OleDbCommand(
                   "SELECT DISTINCT op.[ID], op.[Номер операции] FROM ([Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) "
                   + "INNER JOIN [Операции] AS op ON f.[Операция] = op.[ID] "
                   + $"WHERE g.[Объект] > {baseline} AND f.[Расход] = False ORDER BY op.[ID]", conn, tx))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                ops.Add((Convert.ToInt32(r[0]), r[1] is null or DBNull ? 0 : Convert.ToInt32(r[1])));
            }
        }

        var memo = new Dictionary<(int, string), double?>();
        foreach (var (opId, number) in ops)
        {
            var income = UmPhaseObjects(conn, tx, opId, expense: false).Where(o => !o.Negative && o.Id > baseline).ToList();
            if (income.Count == 0)
            {
                continue;
            }

            var expense = UmPhaseObjects(conn, tx, opId, expense: true).Where(o => !o.Negative).ToList();
            var deal = number == 11;
            foreach (var field in fields)
            {
                var todo = income.Where(o => !UmHasRow(conn, tx, o.Id, field.Key)).ToList();
                if (todo.Count == 0)
                {
                    continue;
                }

                var share = income.ToDictionary(o => o.Id, _ => 0d);
                var sourced = new HashSet<int>();   // объекты прихода, получившие число от исходных
                var pool = 0d;
                var poolKnown = false;
                var known = new HashSet<int>();   // получили хоть одно известное слагаемое
                foreach (var e in expense)
                {
                    var uv = UmValueOf(conn, tx, e, field, links, memo);
                    var u = uv ?? 0d;
                    var same = income.Where(i => i.ObjRef == e.ObjRef).ToList();
                    if (same.Count == 0)
                    {
                        pool += u;
                        poolKnown |= uv is not null;
                        continue;
                    }

                    sourced.UnionWith(same.Select(s => s.Id));
                    if (uv is not null)
                    {
                        known.UnionWith(same.Select(s => s.Id));
                    }
                    var like = same.Append(e).ToList();
                    var whole = UmWeightLike(conn, tx, e, like);
                    var parts = same.Select(s => UmWeightLike(conn, tx, s, like)).ToArray();
                    var frac = whole > 0d ? Math.Min(1d, parts.Sum() / whole) : 1d;
                    var w = parts.Sum() > 0d ? parts : same.Select(_ => 1d).ToArray();
                    for (var k = 0; k < same.Count; k++)
                    {
                        share[same[k].Id] += u * frac * w[k] / w.Sum();
                    }

                    pool += u * (1d - frac);
                    poolKnown |= uv is not null && frac < 1d;
                }

                var expenseNames = expense.Select(e => e.ObjRef).ToHashSet();
                var others = income.Where(i => !expenseNames.Contains(i.ObjRef)).ToList();
                if (others.Count > 0 && expense.Count > 0 && !deal)
                {
                    var w = UmWeights(conn, tx, others);
                    for (var k = 0; k < others.Count; k++)
                    {
                        share[others[k].Id] += pool * w[k] / w.Sum();
                        sourced.Add(others[k].Id);
                        if (poolKnown)
                        {
                            known.Add(others[k].Id);
                        }
                    }
                }

                foreach (var o in todo)
                {
                    // Без источника – по названию (добавлено, получено от «чужого»).
                    double? value = sourced.Contains(o.Id)
                        ? (known.Contains(o.Id) ? share[o.Id] : null)
                        : NameFieldValue(conn, tx, o.ObjRef, field, links, memo) is double nv ? nv * OwnAmountOf(conn, tx, o) : null;
                    UmWrite(conn, tx, o.Id, field.Key, value);
                }
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<int, IReadOnlyDictionary<string, double>> GetUserMeasureValues(IReadOnlyCollection<int> objectIds)
    {
        var result = new Dictionary<int, IReadOnlyDictionary<string, double>>();
        var (fields, links) = ObjectUserFields();
        if (fields.Count == 0 || objectIds.Count == 0)
        {
            return result;
        }

        using var conn = OpenConnection();
        var stored = new Dictionary<(int, string), double?>();   // null – записано «неизвестно»
        foreach (var chunk in objectIds.Distinct().Chunk(500))
        {
            using var cmd = new OleDbCommand(
                $"SELECT {Q(UserMeasureLog.Object)}, {Q(UserMeasureLog.Field)}, {Q(UserMeasureLog.Number)} FROM {Q(UserMeasureLog.Table)} "
                + $"WHERE {Q(UserMeasureLog.Object)} IN ({string.Join(",", chunk)})", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                stored[(Convert.ToInt32(r[0]), r[1]?.ToString() ?? string.Empty)] = r[2] is null or DBNull ? null : Convert.ToDouble(r[2]);
            }
        }

        var memo = new Dictionary<(int, string), double?>();
        var objects = new Dictionary<int, UmObject>();
        foreach (var chunk in objectIds.Distinct().Chunk(500))
        {
            using var cmd = new OleDbCommand(
                $"SELECT [ID], [Объект], [Плановый], {Measures.ColumnsSql()} FROM [Объекты] WHERE [ID] IN ({string.Join(",", chunk)})", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var o = new UmObject(Convert.ToInt32(r["ID"]), r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]),
                    Amounts.Read(r), r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]));
                objects[o.Id] = o;
            }
        }

        foreach (var o in objects.Values)
        {
            var map = new Dictionary<string, double>();
            foreach (var f in fields)
            {
                // Строки нет и у названия поля нет – число НЕИЗВЕСТНО: ключа нет (отчёт покажет «?»).
                if (o.Negative)
                {
                    map[f.Key] = 0d;
                }
                else if (stored.TryGetValue((o.Id, f.Key), out var v))
                {
                    if (v is double known)
                    {
                        map[f.Key] = known;
                    }
                }
                else if (NameFieldValue(conn, null, o.ObjRef, f, links, memo) is double nv)
                {
                    map[f.Key] = nv * OwnAmountOf(conn, null, o);
                }
            }

            result[o.Id] = map;
        }

        return result;
    }
}
