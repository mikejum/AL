using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// СЛОВАРИ ПОЛЕЙ операций и фаз. У полей операций/фаз (кроме «Комментария») нет таблицы
/// записей, но есть набор известных значений — «словарь». Он показывается в дереве и служит
/// быстрому вводу в операциях. Здесь словарь — самостоятельный редактируемый список: своя
/// одностолбцовая таблица на поле, редактируется ТИПОВЫМ окном справочника
/// (<see cref="ReferenceTableOptions"/> + <c>ReferenceTableViewModel</c>).
///
/// Отдельно от допсправочников (зависимых ветвей): словарь — плоский список значений, без
/// вложенных полей. Реестр «Словари полей» связывает имя поля с технической таблицей словаря.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    private const string DictRegistry = "Словари полей";

    /// <inheritdoc />
    public FieldDictionary? FindFieldDictionary(string field)
    {
        var f = (field ?? string.Empty).Trim();
        if (f.Length == 0)
        {
            return null;
        }

        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"SELECT [ID], [Поле], [Таблица] FROM {Q(DictRegistry)} WHERE [Поле] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = f;
            using var r = cmd.ExecuteReader();
            if (r.Read())
            {
                return new FieldDictionary(
                    Convert.ToInt32(r["ID"]),
                    r["Поле"]?.ToString() ?? f,
                    r["Таблица"]?.ToString() ?? string.Empty);
            }
        }
        catch
        {
            // реестра нет — словаря нет
        }

        return null;
    }

    /// <inheritdoc />
    public ReferenceTableOptions GetOrCreateFieldDictionary(string field, IEnumerable<string>? seed)
    {
        var f = (field ?? string.Empty).Trim();

        if (FindFieldDictionary(f) is { } existing)
        {
            return new ReferenceTableOptions { TableName = existing.TableName, IdColumn = "ID", UniqueColumn = f };
        }


        // Регистрируем запись (техническое имя таблицы — по её номеру, оно не меняется при
        // переименовании поля).
        int id;
        using (var conn = OpenConnection())
        {
            using (var ins = new OleDbCommand(
                       $"INSERT INTO {Q(DictRegistry)} ([Поле], [Таблица]) VALUES (?, '')", conn))
            {
                ins.Parameters.Add("?", OleDbType.VarWChar).Value = f;
                ins.ExecuteNonQuery();
            }

            using var idCmd = new OleDbCommand("SELECT @@IDENTITY", conn);
            id = Convert.ToInt32(idCmd.ExecuteScalar());
        }

        var tableName = $"Словарь {id}";
        ExecuteDdl($"CREATE TABLE {Q(tableName)} ([ID] AUTOINCREMENT PRIMARY KEY, {Q(f)} TEXT(255))");

        using (var conn = OpenConnection())
        using (var upd = new OleDbCommand($"UPDATE {Q(DictRegistry)} SET [Таблица] = ? WHERE [ID] = ?", conn))
        {
            upd.Parameters.Add("?", OleDbType.VarWChar).Value = tableName;
            upd.Parameters.Add("?", OleDbType.Integer).Value = id;
            upd.ExecuteNonQuery();
        }

        // Наполняем начальными значениями (тем, что уже показывал словарь: значения из операций).
        if (seed is not null)
        {
            var options = new ReferenceTableOptions { TableName = tableName, IdColumn = "ID", UniqueColumn = f };
            var seen = new HashSet<string>(StringComparer.CurrentCulture);
            foreach (var raw in seed)
            {
                var v = (raw ?? string.Empty).Trim();
                if (v.Length > 0 && seen.Add(v))
                {
                    try
                    {
                        AddTextRow(options, f, v);
                    }
                    catch
                    {
                        // одно значение не вставилось — пропускаем
                    }
                }
            }
        }

        return new ReferenceTableOptions { TableName = tableName, IdColumn = "ID", UniqueColumn = f };
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetCharacteristicValues(string category, string name)
    {
        // «Операция (выбытие)» – словари те же, что у операции (26.10.2026).
        var cat = CharacteristicKey.DepartureBase((category ?? string.Empty).Trim());
        var field = (name ?? string.Empty).Trim();
        if (field.Length == 0)
        {
            return Array.Empty<string>();
        }

        try
        {
            var linkOwner = cat switch
            {
                "Операция" => "Поля операции",
                CharacteristicKey.PhaseIncomeCategory or CharacteristicKey.PhaseExpenseCategory => "Поля фазы",
                "Субъект" or "Контрагент" => SubjectSide.Table,
                _ => null
            };
            if (linkOwner is not null && GetLinkColumnNames(linkOwner).Contains(field))
                return GetLinkSubjectNames(linkOwner, field, cat == CharacteristicKey.PhaseExpenseCategory ? true : cat == CharacteristicKey.PhaseIncomeCategory ? false : null);
            // СВОЙСТВА ОПЕРАЦИИ И ФАЗ — СЛОВАРЬ ПОЛЯ (а нет его — то, что уже введено в
            // операциях: тот же источник, что у быстрого ввода и панели «Словарь»).
            if (string.Equals(cat, "Операция", StringComparison.Ordinal))
            {
                return OperationAction.IsService(field)   // «Действие» и «№» (12.10.2026) – словари известны заранее
                    ? OperationAction.ValuesOf(field)
                    : GetFieldSuggestions(field, null);
            }

            if (string.Equals(cat, CharacteristicKey.PhaseIncomeCategory, StringComparison.Ordinal))
            {
                return GetFieldSuggestions(field, false);
            }

            if (string.Equals(cat, CharacteristicKey.PhaseExpenseCategory, StringComparison.Ordinal))
            {
                return GetFieldSuggestions(field, true);
            }

            // ОРУДИЕ И ПРЕДМЕТ (14.10.2026): ветвь «Вещи» – названия вещей, «Имя» – и люди, и вещи.
            if (CharacteristicKey.IsLaborCategory(cat, true) || CharacteristicKey.IsLaborCategory(cat, false))
            {
                if (string.Equals(field, "Название", StringComparison.Ordinal))
                {
                    return GetDistinctColumnValues("Справочник объектов", field);   // орудие – объект (14.10.2026)
                }

                if (string.Equals(field, SubjectSide.ThingsTitle, StringComparison.Ordinal))
                {
                    return GetThingNames();
                }

                if (string.Equals(field, "Имя", StringComparison.Ordinal) && cat.IndexOf(": ", StringComparison.Ordinal) < 0)
                {
                    return GetDistinctColumnValues("Справочник субъектов", field).Concat(GetThingNames())
                        .Distinct(StringComparer.CurrentCulture).ToList();
                }
            }

            // СУБЪЕКТЫ И ИХ РОДНЯ (контрагент, отправитель, получатель) — поля справочника
            // субъектов: имена там же, где и прочие их свойства.
            if (string.Equals(cat, "Субъект", StringComparison.Ordinal)
                || CharacteristicKey.IsPartyCategory(cat))
            {
                if (GetLinkColumnNames(SubjectSide.Table).Contains(field)) return GetLinkSubjectNames(SubjectSide.Table, field);
                return GetDistinctColumnValues("Справочник субъектов", field);
            }

            // ОБЪЕКТЫ — поля справочника объектов («Название» и пользовательские свойства).
            if (string.Equals(cat, "Объект", StringComparison.Ordinal))
            {
                // «Тип объекта» — служебное свойство: столбца нет, словарь известен заранее
                // (см. ObjectKind).
                if (ObjectKind.IsField(field))
                {
                    return ObjectKind.Values;
                }

                // «Характер использования» – так же (10.10.2026; см. ObjectUsage).
                if (ObjectUsage.IsField(field))
                {
                    return ObjectUsage.Values;
                }

                // «Операторы» – зарегистрированные логины (24.10.2026).
                if (Operators.IsField(field))
                {
                    return GetOperatorLogins();
                }

                // «Фт», «Сч», «Вщ» и «Рз» — тоже служебные свойства с готовым словарём
                // (решение пользователя, 12.09.2026): у первых трёх значения живут в эталоне
                // названия (см. ObjectTraits), у резерва их всего два (см. ObjectReserve).
                if (ObjectReserve.IsField(field))
                {
                    return ObjectReserve.Values;
                }

                // Словарь ссылочного поля отчёта — только задействованные субъекты.
                if (GetObjectLinkFields().Contains(field, StringComparer.OrdinalIgnoreCase))
                {
                    return GetLinkSubjectNames(SubjectLink.ObjectsTable, field);
                }

                // «Пл» — фактический/плановый (решение пользователя, 19.09.2026).
                if (ObjectPlanned.IsField(field))
                {
                    return ObjectPlanned.Values;
                }

                if (ObjectTraits.ValuesOf(field).Count > 0)
                {
                    return ObjectTraits.ValuesOf(field);
                }

                return GetDistinctColumnValues("Справочник объектов", field);
            }
        }
        catch (Exception ex)
        {
            AL.Services.DebugLog.Write($"словарь характеристики «{cat}: {field}» не прочитан: {ex.Message}");
        }

        return Array.Empty<string>();
    }

    /// <inheritdoc />
    public void EnsureFieldDictionary(string field)
    {
        var f = (field ?? string.Empty).Trim();
        if (f.Length == 0)
        {
            return;
        }

        // Словарь существует ВСЕГДА — заводится вместе с полем, изначально пустой.
        GetOrCreateFieldDictionary(f, seed: null);
    }

    /// <inheritdoc />
    public void RenameFieldDictionary(string oldField, string newField)
    {
        var o = (oldField ?? string.Empty).Trim();
        var n = (newField ?? string.Empty).Trim();
        if (o.Length == 0 || n.Length == 0 || string.Equals(o, n, StringComparison.Ordinal))
        {
            return;
        }

        if (FindFieldDictionary(o) is not { } dict)
        {
            return;
        }

        // Столбец словаря назван по полю — переименовываем его вместе с полем (как ключевой
        // столбец допсправочника) и правим запись реестра.
        try
        {
            RenameColumnRaw(dict.TableName, o, n);
        }
        catch
        {
            // столбец мог не переименоваться — реестр всё равно обновим
        }

        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand($"UPDATE {Q(DictRegistry)} SET [Поле] = ? WHERE [ID] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = n;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = dict.Id;
            cmd.ExecuteNonQuery();
        }
        catch
        {
            // не критично
        }
    }

    /// <inheritdoc />
    public void DropFieldDictionary(string field)
    {
        var f = (field ?? string.Empty).Trim();
        if (f.Length == 0 || FindFieldDictionary(f) is not { } dict)
        {
            return;
        }

        TryExecuteDdl($"DROP TABLE {Q(dict.TableName)}");

        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand($"DELETE FROM {Q(DictRegistry)} WHERE [ID] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = dict.Id;
            cmd.ExecuteNonQuery();
        }
        catch
        {
            // не критично
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetFieldDictionaryValues(string field)
    {
        if (FindFieldDictionary(field) is not { } dict)
        {
            return Array.Empty<string>();
        }

        return GetDistinctColumnValues(dict.TableName, (field ?? string.Empty).Trim());
    }

    /// <inheritdoc />
    public void AbsorbIntoFieldDictionary(string field, string value)
    {
        var f = (field ?? string.Empty).Trim();
        var v = (value ?? string.Empty).Trim();
        if (f.Length == 0 || v.Length == 0)
        {
            return;
        }

        // Автонаполнение нужно ТОЛЬКО у полей с заведённым словарём: там значения зафиксированы
        // в таблице, и новое из операции само не попадёт. У полей без словаря панель/быстрый ввод
        // и так показывают значения прямо из операций (fallback), добавлять некуда.
        if (FindFieldDictionary(f) is not { } dict)
        {
            return;
        }

        try
        {
            var existing = GetDistinctColumnValues(dict.TableName, f);
            if (existing.Any(x => string.Equals(x, v, StringComparison.CurrentCulture)))
            {
                return; // уже есть — не дублируем
            }

            AddTextRow(new ReferenceTableOptions { TableName = dict.TableName, IdColumn = "ID", UniqueColumn = f },
                f, v);
        }
        catch
        {
            // не удалось дополнить словарь — не критично для сохранения операции
        }
    }

    // ==================== ПРАВКА ЗНАЧЕНИЙ ПРЯМО В СЛОВАРЕ (просьба 09.09.2026) ====================
    //
    // Прежде значение правили в КАЖДОЙ записи по отдельности: словарь показывал то, что уже
    // введено, и переименовать значение разом было нечем. Теперь правка идёт из панели
    // «Словарь» и доходит до всех мест сразу: сам словарь поля, записи операций и фаз,
    // столбцы справочников и допсправочников, синонимы значения (их переносит модель).

    /// <summary>Номер поля операции по имени (null — такого поля в базе нет).</summary>
    private int? OperationFieldId(string field)
        => ScalarId("SELECT [ID] FROM [Поля операции] WHERE [Название поля] = ?", field, null);

    /// <summary>Номер свойства фазы по имени и стороне (null — такого поля в базе нет).</summary>
    private int? PhaseFieldId(string field, bool isExpense)
        => ScalarId("SELECT [ID] FROM [Поля фазы] WHERE [Название поля] = ? AND [Расходы] = ?", field, isExpense);

    private int? ScalarId(string sql, string field, bool? side)
    {
        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(sql, conn);
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = (field ?? string.Empty).Trim();
            if (side is bool s)
            {
                cmd.Parameters.Add("?", OleDbType.Boolean).Value = s;
            }

            var res = cmd.ExecuteScalar();
            return res is null or DBNull ? null : Convert.ToInt32(res);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Таблица значений: у поля операции — «Значения операции», у свойства фазы — «Значения фазы».</summary>
    private static string ValuesTable(bool? phaseSide) => phaseSide is null ? "Значения операции" : "Значения фазы";

    /// <inheritdoc />
    public bool FieldValueUsed(string field, bool? phaseSide, string value)
    {
        var f = (field ?? string.Empty).Trim();
        var v = (value ?? string.Empty).Trim();
        if (f.Length == 0 || v.Length == 0)
        {
            return false;
        }

        var id = phaseSide is bool side ? PhaseFieldId(f, side) : OperationFieldId(f);
        if (id is not int fieldId)
        {
            return false;
        }

        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"SELECT COUNT(*) FROM {Q(ValuesTable(phaseSide))} WHERE [Поле] = ? AND [Значение] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = fieldId;
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = v;
            return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
        }
        catch
        {
            return false;
        }
    }

    /// <inheritdoc />
    public void RenameFieldValue(string field, bool? phaseSide, string oldValue, string newValue)
    {
        var f = (field ?? string.Empty).Trim();
        var o = (oldValue ?? string.Empty).Trim();
        var n = (newValue ?? string.Empty).Trim();
        if (f.Length == 0 || o.Length == 0 || n.Length == 0
            || string.Equals(o, n, StringComparison.CurrentCulture))
        {
            return;
        }

        // САМ СЛОВАРЬ поля.
        if (FindFieldDictionary(f) is { } dict)
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"UPDATE {Q(dict.TableName)} SET {Q(f)} = ? WHERE {Q(f)} = ?", conn);
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = n;
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = o;
            cmd.ExecuteNonQuery();
        }

        // ЗАПИСИ: значения операций либо фаз. Без этого правка словаря разошлась бы с учётом —
        // в старых записях осталось бы прежнее слово.
        var id = phaseSide is bool side ? PhaseFieldId(f, side) : OperationFieldId(f);
        if (id is int fieldId)
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"UPDATE {Q(ValuesTable(phaseSide))} SET [Значение] = ? WHERE [Поле] = ? AND [Значение] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = n;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = fieldId;
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = o;
            cmd.ExecuteNonQuery();
        }
    }

    /// <inheritdoc />
    public void DeleteFieldDictionaryValue(string field, string value)
    {
        var f = (field ?? string.Empty).Trim();
        var v = (value ?? string.Empty).Trim();
        if (f.Length == 0 || v.Length == 0 || FindFieldDictionary(f) is not { } dict)
        {
            return;
        }

        using var conn = OpenConnection();
        using var cmd = new OleDbCommand($"DELETE FROM {Q(dict.TableName)} WHERE {Q(f)} = ?", conn);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = v;
        cmd.ExecuteNonQuery();
    }

    /// <inheritdoc />
    public void RenameColumnValue(string table, string column, string oldValue, string newValue)
    {
        var t = (table ?? string.Empty).Trim();
        var c = (column ?? string.Empty).Trim();
        var o = (oldValue ?? string.Empty).Trim();
        var n = (newValue ?? string.Empty).Trim();
        if (t.Length == 0 || c.Length == 0 || o.Length == 0 || n.Length == 0
            || string.Equals(o, n, StringComparison.CurrentCulture))
        {
            return;
        }

        using var conn = OpenConnection();
        using var cmd = new OleDbCommand($"UPDATE {Q(t)} SET {Q(c)} = ? WHERE {Q(c)} = ?", conn);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = n;
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = o;
        cmd.ExecuteNonQuery();
    }

    /// <inheritdoc />
    public void AddFieldDictionaryValue(string field, string value)
    {
        var f = (field ?? string.Empty).Trim();
        var v = (value ?? string.Empty).Trim();
        if (f.Length == 0 || v.Length == 0)
        {
            return;
        }

        // Словарь заводим, если его ещё нет: значение вписывают именно в него.
        GetOrCreateFieldDictionary(f, seed: null);
        AbsorbIntoFieldDictionary(f, v);
    }

    /// <summary>Вставить строку-значение в одностолбцовую таблицу словаря.</summary>
    private void AddTextRow(ReferenceTableOptions table, string column, string value)
    {
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand(
            $"INSERT INTO {Q(table.TableName)} ({Q(column)}) VALUES (?)", conn);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = value;
        cmd.ExecuteNonQuery();
    }
}

/// <summary>Связь «поле → таблица его словаря» (реестр «Словари полей»).</summary>
public sealed record FieldDictionary(int Id, string Field, string TableName);
