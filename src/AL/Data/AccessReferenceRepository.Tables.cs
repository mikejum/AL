using System.Data;
using System.Data.OleDb;
using System.IO;
using System.Runtime.InteropServices;

namespace AL.Data;

/// <summary>
/// ОБЩИЙ ДОСТУП К ТАБЛИЦАМ И ВЫГРУЗКА В ФАЙЛ.
///
/// Часть общего класса доступа к базе: файл AccessReferenceRepository.cs разросся до
/// пятнадцати тысяч строк, и разбирать в нём что-либо стало нельзя. Деление ПО СМЫСЛУ,
/// а не по размеру: в одной части — одно дело.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    public DataTable Load(ReferenceTableOptions table)
    {
        using var conn = OpenConnection();
        using var adapter = new OleDbDataAdapter(SelectVisibleSql(table.TableName), conn)
        {
            MissingSchemaAction = MissingSchemaAction.AddWithKey
        };

        var dt = new DataTable(table.TableName);
        adapter.Fill(dt);
        return dt;
    }

    public void Save(ReferenceTableOptions table, DataTable data)
    {
        UnitShow.Invalidate();   // единицы и валюты для показа устарели (см. UnitShow)
        using var conn = OpenConnection();
        using var adapter = new OleDbDataAdapter(SelectVisibleSql(table.TableName), conn)
        {
            MissingSchemaAction = MissingSchemaAction.AddWithKey
        };

        // CommandBuilder сам построит INSERT/UPDATE/DELETE по SELECT и ключу.
        using var builder = new OleDbCommandBuilder(adapter)
        {
            QuotePrefix = "[",
            QuoteSuffix = "]"
        };

        // Переименованные названия справочника объектов – до AcceptChanges (прежнее значение ещё помнится):
        // картинка объекта переезжает следом (DataEvents.ObjectNameRenamed, решение пользователя, 06.10.2026).
        var renamed = RenamedObjectNames(table.TableName, data);

        adapter.Update(data);
        data.AcceptChanges();

        foreach (var (was, now) in renamed)
        {
            AL.Services.DataEvents.RaiseObjectNameRenamed(was, now);
        }
    }

    /// <summary>Пары (прежнее, новое) изменённых «Названий» справочника объектов в сохраняемой таблице.</summary>
    private static List<(string Was, string Now)> RenamedObjectNames(string tableName, DataTable data)
    {
        var list = new List<(string, string)>();
        if (!string.Equals(tableName, ObjectTraits.Table, StringComparison.Ordinal) || !data.Columns.Contains("Название"))
        {
            return list;
        }

        foreach (DataRow row in data.Rows)
        {
            if (row.RowState == DataRowState.Modified
                && row["Название", DataRowVersion.Original] is string was
                && row["Название", DataRowVersion.Current] is string now
                && !string.Equals(was, now, StringComparison.Ordinal))
            {
                list.Add((was, now));
            }
        }

        return list;
    }

    public void AddTextColumn(ReferenceTableOptions table, string columnName)
    {
        using var conn = OpenConnection();
        // TEXT(255) — короткий текст в терминах Access.
        var sql = $"ALTER TABLE {Q(table.TableName)} ADD COLUMN {Q(columnName)} TEXT(255)";
        using var cmd = new OleDbCommand(sql, conn);
        cmd.ExecuteNonQuery();
        SchemaChanged();
    }

    public (bool AnyObjects, bool AnyPlanned) ObjectPresence()
    {
        using var conn = OpenConnection();
        bool Any(string sql)
        {
            using var cmd = new OleDbCommand(sql, conn);
            return cmd.ExecuteScalar() is not (null or DBNull);
        }

        var any = Any("SELECT TOP 1 [ID] FROM [Объекты]");
        return (any, any && Any("SELECT TOP 1 [ID] FROM [Объекты] WHERE [Плановый] = True"));
    }

    public bool FillCatalogValueIfEmpty(int objectRef, string column, string value)
    {
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand(
            $"UPDATE {Q(ObjectTraits.Table)} SET {Q(column)} = ? WHERE [ID] = ? AND ({Q(column)} IS NULL OR {Q(column)} = '')", conn);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = value;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectRef;
        return cmd.ExecuteNonQuery() > 0;
    }

    public void DropColumn(ReferenceTableOptions table, string columnName)
    {
        using var conn = OpenConnection();
        var sql = $"ALTER TABLE {Q(table.TableName)} DROP COLUMN {Q(columnName)}";
        using var cmd = new OleDbCommand(sql, conn);
        cmd.ExecuteNonQuery();
        SchemaChanged();
        UserMeasureColumnGone(table.TableName, columnName, null);   // числа поля у объектов – с ним (09.10.2026)
        SubjectLinkColumnGone(table.TableName, columnName, null);   // связи объектов по ссылочному полю – с ним (10.10.2026)
    }

    public int InsertReturningId(string tableName, IReadOnlyDictionary<string, object?> values)
    {
        UnitShow.Invalidate();   // единицы и валюты для показа устарели (см. UnitShow)
        using var conn = OpenConnection();

        var cols = values.Keys.ToList();
        var colList = string.Join(", ", cols.Select(Q));
        var placeholders = string.Join(", ", cols.Select(_ => "?"));
        var sql = $"INSERT INTO {Q(tableName)} ({colList}) VALUES ({placeholders})";

        using (var cmd = new OleDbCommand(sql, conn))
        {
            foreach (var c in cols)
            {
                GuardNonNegative(tableName, c, values[c]);
                cmd.Parameters.AddWithValue("?", values[c] ?? DBNull.Value);
            }

            cmd.ExecuteNonQuery();
        }

        using (var idCmd = new OleDbCommand("SELECT @@IDENTITY", conn))
        {
            var result = idCmd.ExecuteScalar();
            return result is null or DBNull ? 0 : Convert.ToInt32(result);
        }
    }

    public void UpdateRow(string tableName, object id, IReadOnlyDictionary<string, object?> values)
    {
        UnitShow.Invalidate();   // единицы и валюты для показа устарели (см. UnitShow)
        if (values.Count == 0)
        {
            return;
        }

        using var conn = OpenConnection();
        using var subjectTx = tableName == SubjectSide.Table ? BeginTx(conn) : null;
        var setClause = string.Join(", ", values.Keys.Select(c => $"{Q(c)} = ?"));
        var sql = $"UPDATE {Q(tableName)} SET {setClause} WHERE [ID] = ?";

        using var cmd = new OleDbCommand(sql, conn, subjectTx);
        string? oldSubject = null;
        if (subjectTx is not null && values.ContainsKey("Имя"))
        {
            using var read = new OleDbCommand($"SELECT [Имя] FROM {Q(tableName)} WHERE [ID] = ?", conn, subjectTx);
            read.Parameters.AddWithValue("?", id);
            oldSubject = read.ExecuteScalar() as string;
        }
        foreach (var c in values.Keys)
        {
            GuardNonNegative(tableName, c, values[c]);
            cmd.Parameters.AddWithValue("?", values[c] ?? DBNull.Value);
        }

        // Переименование названия справочника объектов – прежнее имя читаем до записи (картинка объекта, 06.10.2026).
        string? oldName = null;
        if (string.Equals(tableName, ObjectTraits.Table, StringComparison.Ordinal) && values.TryGetValue("Название", out var newName))
        {
            using var read = new OleDbCommand($"SELECT [Название] FROM {Q(tableName)} WHERE [ID] = ?", conn);
            read.Parameters.AddWithValue("?", id);
            oldName = read.ExecuteScalar() as string;
            if (newName is not string nn || string.Equals(oldName, nn, StringComparison.Ordinal))
            {
                oldName = null;
            }
        }

        cmd.Parameters.AddWithValue("?", id); // параметр WHERE — после SET

        cmd.ExecuteNonQuery();

        if (oldSubject is not null && values["Имя"] is string newSubject && oldSubject != newSubject)
            RenameSubjectFieldValues(conn, subjectTx, oldSubject, newSubject);
        if (subjectTx is not null) CommitTx(conn, subjectTx);

        if (oldName is not null && values["Название"] is string renamedTo)
        {
            AL.Services.DataEvents.RaiseObjectNameRenamed(oldName, renamedTo);
        }
    }

    // ⚠️ DeleteById УДАЛЁН: удалением записей справочника занимается Save по изменённой
    // таблице, а удалением объектов — операции; общего «удали строку по номеру» никто не звал.

    public void DeletePhaseField(object fieldId)
    {
        var fid = Convert.ToInt32(fieldId);

        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            using (var cmd = new OleDbCommand("DELETE FROM [Значения фазы] WHERE [Поле] = ?", conn, tx))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = fid;
                cmd.ExecuteNonQuery();
            }

            using (var cmd = new OleDbCommand("DELETE FROM [Поля фазы] WHERE [ID] = ?", conn, tx))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = fid;
                cmd.ExecuteNonQuery();
            }

            CommitTx(conn, tx);
        }
        catch
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw;
        }
    }

    public object? FindId(string tableName, string keyColumn, string keyValue)
    {
        using var conn = OpenConnection();
        var sql = $"SELECT [ID] FROM {Q(tableName)} WHERE {Q(keyColumn)} = ?";
        using var cmd = new OleDbCommand(sql, conn);
        cmd.Parameters.AddWithValue("?", keyValue);

        var result = cmd.ExecuteScalar();
        return result is null or DBNull ? null : result;
    }

    public DataTable Query(string sql, IReadOnlyList<object?> args)
    {
        using var conn = OpenConnection();
        using var adapter = new OleDbDataAdapter(sql, conn);

        for (var i = 0; i < args.Count; i++)
        {
            adapter.SelectCommand!.Parameters.AddWithValue("?", args[i] ?? DBNull.Value);
        }

        var dt = new DataTable();
        adapter.Fill(dt);
        return dt;
    }

    public IReadOnlyList<string> GetColumnNames(string tableName)
        // Из памяти схемы (07.10.2026; см. SchemaCache): прежде – соединение и чтение схемы на каждый вызов.
        => Remembered(ColumnMemory, SchemaKey(tableName), () =>
        {
            using var conn = OpenConnection();
            using var adapter = new OleDbDataAdapter($"SELECT * FROM {Q(tableName)}", conn);
            var dt = new DataTable();
            adapter.FillSchema(dt, SchemaType.Source);
            return dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName)
                // СВОЙСТВА НАЗВАНИЯ (Фт/Сч/Вщ) — служебная запись Системы, а не поля справочника
                // (решение пользователя, 11.09.2026): в окнах и дереве их нет, как свойства объекта
                // они не копируются. Читает и пишет их только сама Система (см. ObjectTraits).
                .Where(c => !IsHiddenTraitColumn(tableName, c))
                .ToArray();
        });

    /// <summary>Столбец свойств названия в эталоне — скрыт от всего, что перечисляет поля.</summary>
    private static bool IsHiddenTraitColumn(string tableName, string column)
        => string.Equals(tableName, ObjectTraits.Table, StringComparison.OrdinalIgnoreCase)
           && ObjectTraits.IsHiddenColumn(column);   // и ссылка на субъект (05.10.2026)

    /// <summary>
    /// «SELECT *» для окон справочника — но у эталона БЕЗ свойств названия: окно их не видит, а
    /// сохранение по такой выборке их не трогает (построитель команд пишет только выбранные
    /// столбцы, и новая запись получает «не известен»).
    /// </summary>
    private string SelectVisibleSql(string tableName)
    {
        if (!string.Equals(tableName, ObjectTraits.Table, StringComparison.OrdinalIgnoreCase))
        {
            return $"SELECT * FROM {Q(tableName)}";
        }

        var columns = GetColumnNames(tableName);
        return $"SELECT {string.Join(", ", columns.Select(c => Q(c)))} FROM {Q(tableName)}";
    }

    /// <summary>
    /// Есть ли уже поле (характеристика) с таким именем в любом из справочников —
    /// субъектов, объектов, фаз (приход/расход), операций ИЛИ дополнительных
    /// справочников. Используется, чтобы запретить одинаковые поля: названия уникальны
    /// во всей базе — так пользователю понятнее, а в отчётах нет двусмысленности.
    /// </summary>
    /// <summary>
    /// ВСЕ имена полей/столбцов во всех справочниках разом (столбцы объектов/субъектов и
    /// допсправочников, поля фаз и операций, включая скрытые). Для дерева структуры: считать
    /// один раз и держать в памяти, чтобы проверка занятости имени не била в базу на каждый ввод
    /// (иначе — десяток запросов на каждую фиксацию имени, отсюда задержки в несколько секунд).
    /// </summary>
    public ISet<string> GetAllCharacteristicNames()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(IEnumerable<string> names)
        {
            foreach (var x in names)
            {
                var s = (x ?? string.Empty).Trim();
                if (s.Length > 0)
                {
                    set.Add(s);
                }
            }
        }

        // ОДНО подключение на весь сбор. Прежде каждый источник (реестр допсправочников,
        // столбцы объектов/субъектов, столбцы каждого допсправочника, поля фаз ×2, поля
        // операций) открывал СВОЁ подключение к Access — десяток открытий подряд, по полсекунды
        // каждое, давали задержку в несколько секунд на первой фиксации имени. Теперь всё
        // читается по одному соединению: имена столбцов — из схемы, поля фаз/операций — прямым
        // запросом.
        try
        {
            using var conn = OpenConnection();

            // Имена таблиц допсправочников — из реестра связей (тем же соединением).
            var extraTables = new List<string>();
            try
            {
                using var cmd = new OleDbCommand($"SELECT [Таблица] FROM {Q(ExtraRegistry)}", conn);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var t = r["Таблица"]?.ToString()?.Trim();
                    if (!string.IsNullOrEmpty(t))
                    {
                        extraTables.Add(t);
                    }
                }
            }
            catch
            {
                // реестра ещё нет — допсправочников нет
            }

            foreach (var t in extraTables)
            {
                Add(ColumnNamesOf(conn, t));
            }

            Add(ColumnNamesOf(conn, "Справочник субъектов"));
            Add(ColumnNamesOf(conn, "Справочник объектов"));
            // Столбцы «Объектов» – и «Место хранения» среди них (11.10.2026): его имя пользователь правит в том же дереве.
            Add(ColumnNamesOf(conn, ObjectStorage.Table));
            // includeHidden: скрытое поле всё равно занимает имя — берём все строки таблиц-полей.
            Add(SingleColumnOf(conn, "SELECT [Название поля] FROM [Поля фазы]"));
            Add(SingleColumnOf(conn, "SELECT [Название поля] FROM [Поля операции]"));
        }
        catch
        {
            // при сбое возвращаем то, что успели собрать
        }

        return set;
    }

    /// <summary>Имена столбцов таблицы по СХЕМЕ открытого соединения (без отдельного подключения).</summary>
    private static IEnumerable<string> ColumnNamesOf(OleDbConnection conn, string table)
    {
        var names = new List<string>();
        try
        {
            var schema = conn.GetOleDbSchemaTable(OleDbSchemaGuid.Columns,
                new object?[] { null, null, table, null });
            if (schema is not null)
            {
                foreach (DataRow row in schema.Rows)
                {
                    var n = row["COLUMN_NAME"]?.ToString();
                    if (!string.IsNullOrEmpty(n))
                    {
                        names.Add(n);
                    }
                }
            }
        }
        catch
        {
            // таблицы может не быть — столбцов нет
        }

        return names;
    }

    /// <summary>Значения первого столбца запроса по открытому соединению (для имён полей-строк).</summary>
    private static IEnumerable<string> SingleColumnOf(OleDbConnection conn, string sql)
    {
        var values = new List<string>();
        try
        {
            using var cmd = new OleDbCommand(sql, conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var n = r[0]?.ToString()?.Trim();
                if (!string.IsNullOrEmpty(n))
                {
                    values.Add(n);
                }
            }
        }
        catch
        {
            // таблицы-поля может ещё не быть
        }

        return values;
    }

    public bool CharacteristicNameExists(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var n = name.Trim();

        // Имена свойств названия (Фт/Сч/Вщ) заняты столбцами эталона, хоть те и не показываются:
        // поле с таким именем пользователь завести не может.
        if (ObjectTraits.IsHiddenColumn(n))
        {
            return true;
        }

        bool Has(IEnumerable<string> names) =>
            names.Any(x => string.Equals((x ?? string.Empty).Trim(), n, StringComparison.OrdinalIgnoreCase));

        try
        {
            // Дополнительные справочники — тоже носители полей: названия не должны
            // повторяться НИГДЕ, включая их.
            if (GetExtraReferences().Any(link => Has(GetColumnNames(link.TableName))))
            {
                return true;
            }

            return Has(GetColumnNames("Справочник субъектов"))
                   || Has(GetColumnNames("Справочник объектов"))
                   // Журнал цен в реестре допсправочников не числится, но его столбцы
                   // («Момент регистрации») имя тоже занимают — иначе одноимённое поле
                   // справочника выглядело бы служебным.
                   || Has(GetColumnNames(PriceCatalog.Archive))
                   // includeHidden: скрытое поле всё равно занимает имя — дублей быть не должно.
                   || Has(GetPhaseFields(isExpense: false, includeHidden: true).Select(f => f.Name))
                   || Has(GetPhaseFields(isExpense: true, includeHidden: true).Select(f => f.Name))
                   || Has(GetOperationFields(includeHidden: true).Select(f => f.Name));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Заголовок столбца для выгрузки: Caption (человекочитаемая шапка отчёта), а если он
    /// не задан — само имя столбца. У таблиц «Настройки» Caption не ставится и равен ColumnName,
    /// поэтому поведение для них не меняется; у отчёта «Остатки-обороты» Caption — это шапка
    /// (комбинация · измеритель · поле) одной строкой.</summary>
    private static string ExportHeader(DataColumn c) =>
        string.IsNullOrEmpty(c.Caption) ? c.ColumnName : c.Caption;

    /// <summary>Столбец выгрузки: имя поля в файле и тип значений (см. <see cref="ExportView"/>).</summary>
    private sealed record ExportColumn(string Header, Type Type);

    /// <summary>
    /// ИМЯ ПОЛЯ, ПРИГОДНОЕ ДЛЯ ФАЙЛА. Шапка отчёта складывается из ДАННЫХ («2026-1 кв. · ←Остаток
    /// · Количество», имя субъекта, значение свойства), а имя поля в Access и Excel — не всякая
    /// строка: точка, восклицательный знак, скобки и обратная кавычка запрещены, длина не больше
    /// 64 знаков, и двух одинаковых имён быть не может. Отчёт по кварталам ронял выгрузку на
    /// первом же столбце — в подписи квартала есть точка.
    ///
    /// Повторы разводим номером в скобках: «Цена», «Цена (2)». Пустое имя (шапка из одних
    /// запрещённых знаков) заменяем на «Поле».
    /// </summary>
    private static string ExportFieldName(string raw, HashSet<string> used)
    {
        var chars = (raw ?? string.Empty)
            .Select(ch => ".!`[]".IndexOf(ch) >= 0 || char.IsControl(ch) ? ' ' : ch)
            .ToArray();
        var name = new string(chars).Trim();
        while (name.Contains("  ", StringComparison.Ordinal))
        {
            name = name.Replace("  ", " ", StringComparison.Ordinal);
        }

        if (name.Length == 0)
        {
            name = "Поле";
        }

        if (name.Length > 64)
        {
            name = name.Substring(0, 64).Trim();
        }

        var unique = name;
        var n = 1;
        while (!used.Add(unique))
        {
            n++;
            var tail = $" ({n})";
            var head = name.Length + tail.Length > 64 ? name.Substring(0, 64 - tail.Length).Trim() : name;
            unique = head + tail;
        }

        return unique;
    }

    /// <summary>
    /// ПОКАЗАНО ЛИ В ЯЧЕЙКЕ ЧИСЛО. Разряды отделяются неразрывным пробелом, дробь — запятой,
    /// минус бывает. Крестик «×» и пустая клетка числом не считаются; а вот «1 000,00 ?»
    /// считается — цифры в ней настоящие, знак вопроса лишь говорит, что учтено не всё.
    /// </summary>
    private static bool LooksNumeric(string? shown)
    {
        if (string.IsNullOrWhiteSpace(shown))
        {
            return false;
        }

        var digits = false;
        foreach (var ch in shown)
        {
            if (char.IsDigit(ch))
            {
                digits = true;
                continue;
            }

            // Пометка «?» (часть стоимости неизвестна) числу не мешает: сосчитанное в ней
            // настоящее, и в файл оно должно уйти числом. Минус бывает и типографский (−).
            if (char.IsWhiteSpace(ch) || ch == ',' || ch == '.' || ch == '-' || ch == '+'
                || ch == '?' || ch == '\u2212')
            {
                continue;
            }

            return false;
        }

        return digits;
    }

    public string ExportView(DataView view, string title, string accessPath, string excelPath)
    {
        // Столбцы (кроме служебного ID и вспомогательных с «__»: состояние видимости «__…»,
        // родство/номер строки «__relation»/«__id», а также скрытые числовые двойники «…__n»)
        // и строки с учётом фильтра и сортировки представления. Признак служебного — двойное
        // подчёркивание в любом месте имени (в реальных полях справочников его не бывает).
        var visible = view.Table.Columns.Cast<DataColumn>()
            .Where(c => !string.Equals(c.ColumnName, "ID", StringComparison.OrdinalIgnoreCase)
                        && !c.ColumnName.Contains("__", StringComparison.Ordinal)
                        // И СЛУЖЕБНЫЕ ПО ПОМЕТКЕ (см. ServiceColumn): «ТипОбъекта»,
                        // «ПлановыйСтатус», «Блок» — это признаки показа, а не данные; в файле
                        // они стояли рядом с данными сырыми числами.
                        && !ServiceColumn.Is(c))
            .ToList();

        // ЧИСЛА ВЫГРУЖАЮТСЯ ЧИСЛАМИ (решение пользователя). На экране число — это готовая
        // подпись («1 234,56» с неразрывным пробелом), и в файле такой столбец не складывается и
        // не сортируется. У каждого числового столбца отчёта есть скрытый двойник «…__n» с сырым
        // значением — его и берём. Ячейки, где числа нет (крестик «×», неизвестная стоимость
        // «?», пустая клетка), уходят в файл пустыми: столбец в файле однотипный, текст в
        // числовое поле не положишь.
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cols = new List<ExportColumn>(visible.Count);
        var sources = new List<(string Name, bool Numeric)>(visible.Count);
        foreach (var c in visible)
        {
            var twin = c.ColumnName + "__n";
            var numeric = c.DataType == typeof(string) && view.Table.Columns.Contains(twin)
                          && view.Table.Columns[twin]!.DataType == typeof(decimal);

            cols.Add(new ExportColumn(ExportFieldName(ExportHeader(c), used),
                numeric ? typeof(decimal) : c.DataType));
            sources.Add((numeric ? twin : c.ColumnName, numeric));
        }

        var rows = new List<object?[]>();
        foreach (DataRowView drv in view)
        {
            var arr = new object?[cols.Count];
            for (var i = 0; i < cols.Count; i++)
            {
                var (src, numeric) = sources[i];

                // ЧИСЛО БЕРЁМ, ТОЛЬКО ЕСЛИ НА ЭКРАНЕ ЧИСЛО. Пустая клетка, крестик «×» (остатка
                // тут не бывает) и «?» (стоимость неизвестна) числами не являются, а двойник
                // хранит для них ноль — и ноль этот в файле читался бы как «сосчитано и вышло
                // ноль». Такие ячейки уходят пустыми.
                arr[i] = numeric && !LooksNumeric(drv[visible[i].ColumnName] as string)
                    ? null
                    : drv[src];
            }

            rows.Add(arr);
        }

        var name = SanitizeName(string.IsNullOrWhiteSpace(title) ? "Отчёт" : title);

        var ok = new List<string>();
        var fail = new List<string>();

        if (!string.IsNullOrWhiteSpace(accessPath))
        {
            try
            {
                ExportToAccess(cols, rows, name, accessPath);
                ok.Add("Access: " + accessPath);
            }
            catch (Exception ex)
            {
                fail.Add("Access – " + ex.Message);
            }
        }

        if (!string.IsNullOrWhiteSpace(excelPath))
        {
            try
            {
                ExportToExcel(cols, rows, name, excelPath);
                ok.Add("Excel: " + excelPath);
            }
            catch (Exception ex)
            {
                fail.Add("Excel – " + ex.Message);
            }
        }

        var sb = new System.Text.StringBuilder();
        if (ok.Count > 0)
        {
            sb.Append("Сохранено:\n").Append(string.Join("\n", ok));
        }

        if (fail.Count > 0)
        {
            if (sb.Length > 0)
            {
                sb.Append("\n");
            }

            sb.Append("Не удалось:\n").Append(string.Join("\n", fail));
        }

        return sb.ToString();
    }

    /// <summary>Имя, пригодное для таблицы Access / листа Excel.</summary>
    private static string SanitizeName(string title)
    {
        var chars = title.Select(ch => "[]:*?/\\'".IndexOf(ch) >= 0 ? '_' : ch).ToArray();
        var name = new string(chars).Trim();
        if (name.Length == 0)
        {
            name = "Отчёт";
        }

        return name.Length > 31 ? name.Substring(0, 31) : name; // лист Excel ограничен 31 символом
    }

    private static string EscBr(string identifier) => identifier.Replace("]", string.Empty);

    /// <summary>Тип столбца DDL (для Access — точный, для Excel — совместимый).</summary>
    private static string DdlType(Type t, bool forExcel)
    {
        if (t == typeof(bool))
        {
            return forExcel ? "VARCHAR" : "BIT";
        }

        if (t == typeof(byte) || t == typeof(short) || t == typeof(int) || t == typeof(long))
        {
            return forExcel ? "DOUBLE" : "INTEGER";
        }

        if (t == typeof(float) || t == typeof(double))
        {
            return "DOUBLE";
        }

        if (t == typeof(decimal))
        {
            return forExcel ? "DOUBLE" : "CURRENCY";
        }

        if (t == typeof(DateTime))
        {
            return "DATETIME";
        }

        return forExcel ? "VARCHAR" : "MEMO"; // текст
    }

    private static OleDbType OleType(Type t, bool forExcel)
    {
        if (t == typeof(bool))
        {
            return forExcel ? OleDbType.VarWChar : OleDbType.Boolean;
        }

        if (t == typeof(byte) || t == typeof(short) || t == typeof(int) || t == typeof(long))
        {
            return forExcel ? OleDbType.Double : OleDbType.Integer;
        }

        if (t == typeof(float) || t == typeof(double))
        {
            return OleDbType.Double;
        }

        if (t == typeof(decimal))
        {
            return forExcel ? OleDbType.Double : OleDbType.Currency;
        }

        if (t == typeof(DateTime))
        {
            return OleDbType.Date;
        }

        return forExcel ? OleDbType.VarWChar : OleDbType.LongVarWChar; // текст
    }

    /// <summary>
    /// ИМЯ ВРЕМЕННОГО ФАЙЛА ВЫГРУЗКИ — рядом с целевым и с тем же расширением: и Access, и Excel
    /// узнают формат по расширению, а провайдер должен видеть тот же диск (файл потом просто
    /// переименовывается).
    /// </summary>
    private static string TempExportPath(string path)
    {
        var dir = Path.GetDirectoryName(path) ?? string.Empty;
        return Path.Combine(dir,
            Path.GetFileNameWithoutExtension(path) + "~вр" + Path.GetExtension(path));
    }

    /// <summary>
    /// ГОТОВЫЙ ВРЕМЕННЫЙ ФАЙЛ — НА МЕСТО ЦЕЛЕВОГО. Прежний удаляется только теперь, когда новый
    /// уже собран: раньше выгрузка стирала его ПЕРВЫМ делом, и любая неудача (нет компонента
    /// ADOX, запрещённое имя поля, кончилось место) оставляла пользователя без вчерашнего файла
    /// и без сегодняшнего.
    /// </summary>
    private static void ReplaceWithTemp(string temp, string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            File.Move(temp, path);
        }
        catch
        {
            // Целевой файл открыт (его смотрят в Excel) или переименование не удалось. Недоделок
            // за собой не оставляем: временный убираем, а о неудаче скажет общий отчёт выгрузки.
            try { if (File.Exists(temp)) { File.Delete(temp); } } catch { /* игнорируем */ }
            throw;
        }
    }

    private void ExportToAccess(List<ExportColumn> cols, List<object?[]> rows, string tableName, string path)
    {
        var target = path;
        var temp = TempExportPath(path);
        if (File.Exists(temp))
        {
            File.Delete(temp);   // остаток прошлой неудачной выгрузки
        }

        try
        {
            var connStr = $"Provider={_options.Provider};Data Source={temp};";

            // Создать пустую базу через ADOX (как и остальные операции со схемой).
            var catalogType = Type.GetTypeFromProgID("ADOX.Catalog")
                ?? throw new InvalidOperationException("Не найден компонент ADOX (Microsoft ADO Ext.) для создания файла Access.");
            object? catalog = null;
            try
            {
                catalog = Activator.CreateInstance(catalogType);
                dynamic cat = catalog!;
                cat.Create(connStr);
                try { cat.ActiveConnection.Close(); } catch { /* освобождаем файл */ }
            }
            finally
            {
                if (catalog is not null && Marshal.IsComObject(catalog))
                {
                    Marshal.ReleaseComObject(catalog);
                }
            }

            using (var conn = new OleDbConnection(connStr))
            {
                conn.Open();
                using var tx = BeginTx(conn);
                try
                {
                    var ddl = $"CREATE TABLE [{EscBr(tableName)}] (" +
                              string.Join(", ", cols.Select(c => $"[{EscBr(c.Header)}] {DdlType(c.Type, false)}")) + ")";
                    using (var cmd = new OleDbCommand(ddl, conn, tx))
                    {
                        cmd.ExecuteNonQuery();
                    }

                    WriteRows(conn, tx, tableName, cols, rows, forExcel: false);
                    CommitTx(conn, tx);
                }
                catch
                {
                    try { tx.Rollback(); } catch { /* игнорируем */ }
                    throw;
                }
            }
        }
        catch
        {
            // Недоделанный файл за собой убираем: целевой при этом цел — его не трогали.
            OleDbConnection.ReleaseObjectPool();
            try { if (File.Exists(temp)) { File.Delete(temp); } } catch { /* игнорируем */ }
            throw;
        }

        // Файл собран и закрыт — теперь и только теперь он занимает место целевого.
        OleDbConnection.ReleaseObjectPool();
        ReplaceWithTemp(temp, target);
    }

    private void ExportToExcel(List<ExportColumn> cols, List<object?[]> rows, string sheetName, string path)
    {
        var target = path;
        var temp = TempExportPath(path);
        if (File.Exists(temp))
        {
            File.Delete(temp);   // остаток прошлой неудачной выгрузки
        }

        try
        {
            var connStr = $"Provider={_options.Provider};Data Source={temp};" +
                          "Extended Properties=\"Excel 12.0 Xml;HDR=YES\";";

            using (var conn = new OleDbConnection(connStr))
            {
                conn.Open();

                var ddl = $"CREATE TABLE [{EscBr(sheetName)}] (" +
                          string.Join(", ", cols.Select(c => $"[{EscBr(c.Header)}] {DdlType(c.Type, true)}")) + ")";
                using (var cmd = new OleDbCommand(ddl, conn))
                {
                    cmd.ExecuteNonQuery();
                }

                WriteRows(conn, null, sheetName, cols, rows, forExcel: true);
            }
        }
        catch
        {
            // Недоделанный файл за собой убираем: целевой при этом цел — его не трогали.
            OleDbConnection.ReleaseObjectPool();
            try { if (File.Exists(temp)) { File.Delete(temp); } } catch { /* игнорируем */ }
            throw;
        }

        // Файл собран и закрыт — теперь и только теперь он занимает место целевого.
        OleDbConnection.ReleaseObjectPool();
        ReplaceWithTemp(temp, target);
    }

    private static void WriteRows(OleDbConnection conn, OleDbTransaction? tx, string name,
        List<ExportColumn> cols, List<object?[]> rows, bool forExcel)
    {
        if (rows.Count == 0)
        {
            return;
        }

        var colList = string.Join(", ", cols.Select(c => $"[{EscBr(c.Header)}]"));
        var placeholders = string.Join(", ", cols.Select(_ => "?"));
        var sql = $"INSERT INTO [{EscBr(name)}] ({colList}) VALUES ({placeholders})";

        foreach (var row in rows)
        {
            using var cmd = tx is null ? new OleDbCommand(sql, conn) : new OleDbCommand(sql, conn, tx);
            for (var i = 0; i < cols.Count; i++)
            {
                var p = cmd.Parameters.Add($"p{i}", OleType(cols[i].Type, forExcel));
                var val = row[i];
                if (val is null or DBNull)
                {
                    p.Value = DBNull.Value;
                }
                else if (forExcel && cols[i].Type == typeof(bool))
                {
                    p.Value = (bool)val ? "Да" : "Нет";
                }
                else
                {
                    p.Value = val;
                }
            }

            cmd.ExecuteNonQuery();
        }
    }
}
