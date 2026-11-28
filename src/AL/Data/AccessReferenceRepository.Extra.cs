using System.Data;
using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// ДОПОЛНИТЕЛЬНЫЕ СПРАВОЧНИКИ. Поле справочника («Город») можно расширить своей таблицей:
/// ключевой столбец в ней — само поле, рядом столбцы пользователя («Регион», «Климат»).
///
/// Владельцем связи может быть и дополнительный справочник, поэтому расширение вглубь
/// получается само, без отдельного механизма.
///
/// Хранение: реестр «Доп справочники» (владелец, поле, имя таблицы) плюс сама таблица с
/// ТЕХНИЧЕСКИМ именем. Имя техническое нарочно: поля переименовываются, и собранное из
/// названий имя при первом же переименовании разъехалось бы с данными.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    private const string ExtraRegistry = "Доп справочники";

    /// <inheritdoc />
    public IReadOnlyList<ExtraReference> GetExtraReferences()
        => Memo("extrarefs", GetExtraReferencesCore);   // в области чтения – раз («Свойства»: пять разделов, 09.10.2026)

    private IReadOnlyList<ExtraReference> GetExtraReferencesCore()
    {
        var list = new List<ExtraReference>();

        using var conn = OpenConnection();
        using var cmd = new OleDbCommand(
            $"SELECT [ID], [Владелец], [Поле], [Таблица] FROM {Q(ExtraRegistry)} ORDER BY [ID]", conn);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new ExtraReference(
                Convert.ToInt32(reader["ID"]),
                reader["Владелец"]?.ToString() ?? string.Empty,
                reader["Поле"]?.ToString() ?? string.Empty,
                reader["Таблица"]?.ToString() ?? string.Empty));
        }

        return list;
    }

    /// <inheritdoc />
    public ExtraReference? FindExtraReference(string ownerTable, string field)
        => GetExtraReferences().FirstOrDefault(
            r => string.Equals(r.OwnerTable, ownerTable, StringComparison.OrdinalIgnoreCase)
                 && string.Equals(r.Field, field, StringComparison.OrdinalIgnoreCase));

    /// <inheritdoc />
    public ExtraReference CreateExtraReference(string ownerTable, string field)
    {
        if (FindExtraReference(ownerTable, field) is { } existing)
        {
            return existing;
        }

        // Имя таблицы — по номеру записи реестра: он единственный, что не меняется.
        var id = InsertRegistryRow(ownerTable, field);
        var tableName = $"Доп справочник {id}";

        // Ключевой столбец назван как поле-владелец. Его ИМЯ правится только из
        // справочника-владельца; значения пользователь набивает здесь, как обычно.
        ExecuteDdl($"CREATE TABLE {Q(tableName)} " +
                   $"([ID] AUTOINCREMENT PRIMARY KEY, {Q(field)} TEXT(255))");

        SetRegistryTable(id, tableName);
        return new ExtraReference(id, ownerTable, field, tableName);
    }

    /// <inheritdoc />
    public void DropExtraReference(string ownerTable, string field)
    {
        if (FindExtraReference(ownerTable, field) is not { } link)
        {
            return;
        }

        // Сначала вглубь: у полей ЭТОГО справочника могут быть свои справочники, и они
        // осиротеют, если удалить только верхний.
        foreach (var child in GetExtraReferences()
                     .Where(r => string.Equals(r.OwnerTable, link.TableName, StringComparison.OrdinalIgnoreCase))
                     .ToList())
        {
            DropExtraReference(child.OwnerTable, child.Field);
        }

        TryExecuteDdl($"DROP TABLE {Q(link.TableName)}");

        using var conn = OpenConnection();
        using var cmd = new OleDbCommand($"DELETE FROM {Q(ExtraRegistry)} WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = link.Id;
        cmd.ExecuteNonQuery();
    }

    /// <inheritdoc />
    public void RenameExtraReferenceField(string ownerTable, string oldField, string newField)
    {
        if (FindExtraReference(ownerTable, oldField) is not { } link)
        {
            return;
        }

        // Переименование поля-владельца связь НЕ рвёт: правим ключевой столбец и реестр.
        RenameColumnRaw(link.TableName, oldField, newField);

        using var conn = OpenConnection();
        using var cmd = new OleDbCommand(
            $"UPDATE {Q(ExtraRegistry)} SET [Поле] = ? WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = newField;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = link.Id;
        cmd.ExecuteNonQuery();
    }

    /// <inheritdoc />
    public void EnsureOwnerFieldValue(string ownerTable, string field, string value)
    {
        var v = (value ?? string.Empty).Trim();
        if (v.Length == 0 || string.IsNullOrWhiteSpace(ownerTable) || string.IsNullOrWhiteSpace(field))
        {
            return;
        }

        // Владельцы-РЕЕСТРЫ полей (фазы/операции) хранят допустимые значения поля НЕ столбцом,
        // а СЛОВАРЁМ поля (строка в самой таблице — это ПОЛЕ, а не значение!). Поэтому туда
        // вставлять строку нельзя: добавляем в словарь поля (если он заведён; иначе значения —
        // свободный текст из операций, добавлять некуда). Реестр полей — вершина, выше не идём.
        if (string.Equals(ownerTable, "Поля фазы", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ownerTable, "Поля операции", StringComparison.OrdinalIgnoreCase))
        {
            AbsorbIntoFieldDictionary(field, v);
            return;
        }

        // ИМЯ ОБЪЕКТА — ИСКЛЮЧЕНИЕ: ЗАВОДИМ СТРОКУ У РОДИТЕЛЯ (решение пользователя).
        //
        // Общее правило ниже (строку у родителя не заводить) писалось про допсправочники
        // НЕКЛЮЧЕВЫХ полей: допсправочник «Регион» — это словарь значений поля, и строка
        // «Юг/Сочи» не означает никакого субъекта. Здесь случай ровно обратный: ключевое поле
        // допсправочника — «Название», а «Название» и ЕСТЬ запись «Справочника объектов». Имя,
        // заведённое в допсправочнике валют, — это имя объекта, и в справочнике оно обязано
        // быть: иначе объект известен Системе «сбоку» (валюта у него есть), а в самом
        // справочнике его нет, и ни выбрать его при добавлении, ни увидеть измеритель нельзя.
        //
        // ТОЛЬКО ОБЪЕКТЫ. Субъекты сюда не берём нарочно: их заводят осознанно, и появление
        // субъекта из-за правки словаря было бы неожиданностью — а спрашивали именно про
        // объекты.
        if (string.Equals(ownerTable, "Справочник объектов", StringComparison.OrdinalIgnoreCase)
            && string.Equals(field, "Название", StringComparison.OrdinalIgnoreCase))
        {
            EnsureRow(
                new ReferenceTableOptions { TableName = ownerTable, IdColumn = "ID", UniqueColumn = field },
                v);
            return;   // «Справочник объектов» — вершина, выше подниматься некуда
        }

        // СТРОКУ У РОДИТЕЛЯ БОЛЬШЕ НЕ ЗАВОДИМ.
        //
        // Прежде здесь вставлялась строка, у которой заполнено ОДНО поле — то, ради значения
        // которого допсправочник и заведён. Для справочника-РЕЕСТРА СУЩНОСТЕЙ это бессмыслица:
        // завёл пользователь в допсправочнике «Регион» запись «Юг/Сочи» — и в «Справочнике
        // субъектов» сам собой появлялся субъект С ПУСТЫМ ИМЕНЕМ и регионом «Юг». Субъекта
        // такого нет; строка эта — мусор, который потом лезет во все списки и отчёты.
        //
        // Направление связи ОБРАТНОЕ: допсправочник и ЕСТЬ словарь допустимых значений поля,
        // а родитель получает значение тогда, когда пользователь ПРИСВОИТ его конкретной
        // записи. Подсказки допсправочника по-прежнему берутся из значений родителя
        // (ParentKeyValues) — эта сторона связи не менялась.

        // Родитель сам может быть связанной таблицей: тогда значение должно дойти и до ЕГО
        // родителя — там оно может оказаться СЛОВАРЁМ ПОЛЯ (ветка выше), куда попасть обязано.
        // Ищем связь, где ownerTable — дочерняя.
        var parent = GetExtraReferences().FirstOrDefault(
            r => string.Equals(r.TableName, ownerTable, StringComparison.OrdinalIgnoreCase));

        // ТОЛЬКО ЕСЛИ ЭТО ЗНАЧЕНИЕ КЛЮЧА РОДИТЕЛЯ. Ключевой столбец связанной таблицы —
        // это `parent.Field` (по нему она и заведена). Если мы поднимаем значение ДРУГОГО,
        // неключевого столбца, то у деда оно относится к совсем иному полю: значение
        // «Регион» уходило в словарь поля «Город» и навсегда оставалось в его списке.
        if (parent is not null && string.Equals(field, parent.Field, StringComparison.OrdinalIgnoreCase))
        {
            EnsureOwnerFieldValue(parent.OwnerTable, parent.Field, v);
        }
    }

    /// <inheritdoc />
    public void PropagateOwnerValueRename(string ownerTable, string field, string oldValue, string newValue)
    {
        var oldV = (oldValue ?? string.Empty).Trim();
        var newV = (newValue ?? string.Empty).Trim();
        if (oldV.Length == 0 || newV.Length == 0
            || string.Equals(oldV, newV, StringComparison.CurrentCulture)
            || string.IsNullOrWhiteSpace(ownerTable) || string.IsNullOrWhiteSpace(field))
        {
            return;
        }

        // Журнал цен («Архив цен») в реестре допсправочников не числится — переименование
        // объекта доводим до него отдельно, тем же условием (владелец «Справочник объектов»,
        // поле «Название»). См. PriceCatalog.
        if (string.Equals(ownerTable, PriceCatalog.OwnerTable, StringComparison.OrdinalIgnoreCase)
            && string.Equals(field, PriceCatalog.Owner, StringComparison.OrdinalIgnoreCase))
        {
            RenamePriceOwner(oldV, newV);
        }

        // Есть ли у этого поля дочерний справочник? Нет — распространять некуда.
        var link = GetExtraReferences().FirstOrDefault(
            r => string.Equals(r.OwnerTable, ownerTable, StringComparison.OrdinalIgnoreCase)
                 && string.Equals(r.Field, field, StringComparison.OrdinalIgnoreCase));
        if (link is null)
        {
            return;
        }

        // Старое значение всё ещё встречается у владельца — значит, оно не «переименовано», а
        // лишь у ОДНОЙ записи заменено (поле с повторами); ключ дочерней таблицы ещё нужен.
        if (OwnerStillHasValue(ownerTable, field, oldV))
        {
            return;
        }

        using (var conn = OpenConnection())
        using (var cmd = new OleDbCommand(
            $"UPDATE {Q(link.TableName)} SET {Q(field)} = ? WHERE {Q(field)} = ?", conn))
        {
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = newV;
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = oldV;
            cmd.ExecuteNonQuery();
        }

        // Вглубь: ключевой столбец дочерней таблицы может быть расширен своим (внучатым)
        // справочником — там значение тоже нужно переименовать. После UPDATE у дочерней таблицы
        // старого значения уже нет, поэтому проверка «осталось ли» на следующем уровне пройдёт.
        PropagateOwnerValueRename(link.TableName, field, oldV, newV);
    }

    /// <summary>Остались ли у владельца строки с этим значением в поле (после правки).</summary>
    private bool OwnerStillHasValue(string ownerTable, string field, string value)
    {
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand(
            $"SELECT COUNT(*) FROM {Q(ownerTable)} WHERE {Q(field)} = ?", conn);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = value;
        return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
    }

    private int InsertRegistryRow(string ownerTable, string field)
    {
        using var conn = OpenConnection();
        using (var cmd = new OleDbCommand(
                   $"INSERT INTO {Q(ExtraRegistry)} ([Владелец], [Поле], [Таблица]) VALUES (?, ?, '')", conn))
        {
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = ownerTable;
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = field;
            cmd.ExecuteNonQuery();
        }

        using var id = new OleDbCommand("SELECT @@IDENTITY", conn);
        return Convert.ToInt32(id.ExecuteScalar());
    }

    private void SetRegistryTable(int id, string tableName)
    {
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand(
            $"UPDATE {Q(ExtraRegistry)} SET [Таблица] = ? WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = tableName;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Переименовать столбец таблицы. Через тот же путь, что и в справочниках: Access
    /// не умеет этого через SQL, переименование делает ADOX (см. RenameColumn).
    /// </summary>
    private void RenameColumnRaw(string table, string oldName, string newName)
        => RenameColumn(new ReferenceTableOptions { TableName = table }, oldName, newName);

    /// <summary>DDL, которому позволено не получиться (таблицы может уже не быть).</summary>
    private void TryExecuteDdl(string sql)
    {
        try
        {
            ExecuteDdl(sql);
        }
        catch
        {
            // Намеренно молча: удаление уже удалённого — не ошибка.
        }
    }
}
