using System;
using System.Collections.Generic;
using System.Data;
using System.Data.OleDb;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using AL.Services;

namespace AL.Data;

/// <summary>
/// ПОЛЯ ОПЕРАЦИЙ И ФАЗ, РЕЕСТРЫ ВИДИМОСТИ И ПОРЯДКА, СЛОВАРИ ЗНАЧЕНИЙ.
///
/// Часть общего класса доступа к базе: файл AccessReferenceRepository.cs разросся до
/// пятнадцати тысяч строк, и разбирать в нём что-либо стало нельзя. Деление ПО СМЫСЛУ,
/// а не по размеру: в одной части — одно дело.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    public IReadOnlyList<PhaseFieldInfo> GetOperationFields(bool includeHidden = false)
    {
        var result = new List<PhaseFieldInfo>();
        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                "SELECT [ID], [Название поля] FROM [Поля операции] ORDER BY [Порядок], [ID]", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var id = Convert.ToInt32(r["ID"]);
                var name = r["Название поля"] is null or DBNull ? string.Empty : r["Название поля"].ToString() ?? string.Empty;
                if (name.Trim().Length > 0)
                {
                    result.Add(new PhaseFieldInfo(id, name.Trim()));
                }
            }
        }
        catch
        {
            // таблицы «Поля операции» может ещё не быть — тогда полей операции нет
        }

        // В операциях скрытые поля не показываем; для проверок (уникальность имён) — все.
        if (!includeHidden)
        {
            var hidden = GetHiddenFieldNames();
            if (hidden.Count > 0)
            {
                result.RemoveAll(f => hidden.Contains(f.Name));
            }
        }

        return result;
    }

    public bool PhaseFieldNameExists(string name) => FieldNameExists("Поля фазы", name);

    public bool OperationFieldNameExists(string name) => FieldNameExists("Поля операции", name);

    /// <summary>
    /// Есть ли в указанной таблице полей строка с таким «Название поля» (без учёта регистра
    /// и окружающих пробелов). Если таблицы ещё нет — возвращает false.
    /// </summary>
    private bool FieldNameExists(string tableName, string name)
    {
        var needle = (name ?? string.Empty).Trim();
        if (needle.Length == 0)
        {
            return false;
        }

        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"SELECT COUNT(*) FROM [{tableName}] WHERE [Название поля] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = needle;
            var count = Convert.ToInt32(cmd.ExecuteScalar() ?? 0);
            return count > 0;
        }
        catch
        {
            // таблицы может ещё не быть — считаем, что совпадений нет
            return false;
        }
    }

    public void DeleteOperationField(object fieldId)
    {
        var fid = Convert.ToInt32(fieldId);

        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();
        try
        {
            using (var cmd = new OleDbCommand("DELETE FROM [Значения операции] WHERE [Поле] = ?", conn, tx))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = fid;
                cmd.ExecuteNonQuery();
            }

            using (var cmd = new OleDbCommand("DELETE FROM [Поля операции] WHERE [ID] = ?", conn, tx))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = fid;
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }
        catch
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw;
        }
    }

    private void ExecuteDdl(string sql)
    {
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand(sql, conn);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Служебные поля фаз заведены? Проверка идёт РАЗ ЗА ЗАПУСК: полей ровно два, а
    /// GetPhaseFields вызывается на каждое построение операции и отчёта — лишний запрос
    /// к базе там ни к чему.
    /// </summary>
    private bool _phaseServiceFieldsChecked;

    /// <summary>
    /// Завести служебные поля фаз, если база их ещё не знает: «Доходы» на приходной стороне и
    /// «Расходы» на расходной (см. <see cref="PhaseCatalog"/>). Заводятся ПОСЛЕДНИМИ в своей
    /// стороне — место у них не постоянное, двигать их разрешено.
    ///
    /// Молча ничего не делаем, если таблицы «Поля фазы» ещё нет: она появляется вместе с
    /// первой фазой, и до того заводить в ней нечего.
    /// </summary>
    public void EnsurePhaseServiceFields()
    {
        if (_phaseServiceFieldsChecked)
        {
            return;
        }

        try
        {
            using var conn = OpenConnection();
            // Служебные поля обеих сторон: «Доходы»/«Расходы» (см. PhaseCatalog) и стороны сделки
            // «Отправители»/«Получатели» (см. DealParty).
            var wanted = new (string Name, bool IsExpense)[]
            {
                (PhaseCatalog.ServiceName(false), false), (PhaseCatalog.ServiceName(true), true),
                (DealParty.Name(false), false), (DealParty.Name(true), true)
            };
            foreach (var (name, isExpense) in wanted)
            {
                var side = isExpense ? "True" : "False";

                using (var find = new OleDbCommand(
                    $"SELECT COUNT(*) FROM [Поля фазы] WHERE [Название поля] = ? AND [Расходы] = {side}", conn))
                {
                    find.Parameters.Add("p", OleDbType.VarWChar).Value = name;
                    if (Convert.ToInt32(find.ExecuteScalar()) > 0)
                    {
                        continue;
                    }
                }

                int order;
                using (var last = new OleDbCommand(
                    $"SELECT MAX([Порядок]) FROM [Поля фазы] WHERE [Расходы] = {side}", conn))
                {
                    var v = last.ExecuteScalar();
                    order = v is null or DBNull ? 1 : Convert.ToInt32(v) + 1;
                }

                using var ins = new OleDbCommand(
                    $"INSERT INTO [Поля фазы] ([Название поля], [Расходы], [Порядок]) VALUES (?, {side}, ?)", conn);
                ins.Parameters.Add("n", OleDbType.VarWChar).Value = name;
                ins.Parameters.Add("o", OleDbType.Integer).Value = order;
                ins.ExecuteNonQuery();

                // Словарь значений — как у всякого свойства фазы; у сторон сделки словаря нет:
                // там ключи субъектов, а не текст.
                if (!DealParty.IsParty(name))
                {
                    EnsureFieldDictionary(name);
                }
            }

            _phaseServiceFieldsChecked = true;
        }
        catch
        {
            // таблицы «Поля фазы» ещё нет (фаз не заводили) — заведём при следующем обращении
        }
    }

    public IReadOnlyList<string> GetObjectCounterpartyNames()
    {
        var list = new List<string>();
        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                "SELECT DISTINCT s.[Имя] FROM [Объекты] AS o INNER JOIN [Справочник субъектов] AS s "
                + "ON o.[Контрагент] = s.[ID] ORDER BY s.[Имя]", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var n = r[0]?.ToString()?.Trim();
                if (!string.IsNullOrEmpty(n))
                {
                    list.Add(n);
                }
            }
        }
        catch
        {
            // таблиц ещё нет — словарь пуст
        }

        return list;
    }

    public (int Senders, int Receivers) GetDealPartyFieldIds()
    {
        var senders = GetPhaseFields(isExpense: false, includeHidden: true)
            .FirstOrDefault(f => DealParty.IsParty(f.Name, isExpense: false))?.Id ?? 0;
        var receivers = GetPhaseFields(isExpense: true, includeHidden: true)
            .FirstOrDefault(f => DealParty.IsParty(f.Name, isExpense: true))?.Id ?? 0;
        return (senders, receivers);
    }

    public IReadOnlyList<PhaseFieldInfo> GetPhaseFields(bool isExpense, bool includeHidden = false)
    {
        EnsurePhaseServiceFields();

        var result = new List<PhaseFieldInfo>();
        try
        {
            using var conn = OpenConnection();
            var cond = isExpense ? "True" : "False";
            using var cmd = new OleDbCommand(
                $"SELECT [ID], [Название поля] FROM [Поля фазы] WHERE [Расходы] = {cond} ORDER BY [Порядок], [ID]", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var id = Convert.ToInt32(r["ID"]);
                var name = r["Название поля"] is null or DBNull ? string.Empty : r["Название поля"].ToString() ?? string.Empty;
                if (name.Trim().Length > 0)
                {
                    result.Add(new PhaseFieldInfo(id, name.Trim()));
                }
            }
        }
        catch
        {
            // таблицы «Поля фазы» может ещё не быть — тогда полей фазы нет
        }

        // СТОРОНЫ СДЕЛКИ («Отправители»/«Получатели») — служебные: в окнах операций и на
        // вкладках фаз отчёта их нет, видны они только в справочнике фаз (includeHidden).
        if (!includeHidden)
        {
            result.RemoveAll(f => DealParty.IsParty(f.Name));
        }

        // В операциях скрытые свойства фазы не показываем; для проверок — все.
        if (!includeHidden)
        {
            var hidden = GetHiddenFieldNames();
            if (hidden.Count > 0)
            {
                result.RemoveAll(f => hidden.Contains(f.Name));
            }
        }

        return result;
    }

    // ==================== Видимость полей (реестр «Скрытые поля») ====================

    private const string TblHiddenFields = "Скрытые поля";

    public void EnsureHiddenFieldsTable()
    {
        try
        {
            var tables = GetTableNames();
            if (!tables.Any(t => string.Equals(t, TblHiddenFields, StringComparison.OrdinalIgnoreCase)))
            {
                ExecuteDdl($"CREATE TABLE {Q(TblHiddenFields)} " +
                           "([ID] AUTOINCREMENT PRIMARY KEY, [Таблица] TEXT(255), [Поле] TEXT(255))");
            }
        }
        catch
        {
            // не удалось создать — видимостью просто нельзя будет управлять; не критично
        }
    }

    // ==================== Порядок полей (реестр «Порядок полей») ====================
    //
    // Дерево структуры позволяет менять поля местами. У полей фаз/операций порядок хранит
    // столбец «Порядок» их таблиц, а у СТОЛБЦОВЫХ справочников (объекты/субъекты и
    // доп.справочники) столбцы Access физически не переставить — поэтому порядок показа
    // держим в реестре «Порядок полей» ([Таблица],[Поле],[Порядок]). Для полей фаз/операций
    // порядок дублируем и в их «Порядок», чтобы их собственные страницы совпадали с деревом.

    private const string TblFieldOrder = "Порядок полей";

    public void EnsureFieldOrderTable()
    {
        try
        {
            var tables = GetTableNames();
            if (!tables.Any(t => string.Equals(t, TblFieldOrder, StringComparison.OrdinalIgnoreCase)))
            {
                ExecuteDdl($"CREATE TABLE {Q(TblFieldOrder)} " +
                           "([ID] AUTOINCREMENT PRIMARY KEY, [Таблица] TEXT(255), [Поле] TEXT(255), [Порядок] LONG)");
            }
        }
        catch
        {
            // не удалось создать — порядок столбцовых полей просто не будет храниться
        }
    }

    // ⚠️ RenameFieldOrder УДАЛЁН: переименование поля переносит его порядок само
    // (см. SetFieldPositions — оно перезаписывает реестр целиком), и отдельного переноса
    // никто не звал.

    public IReadOnlyDictionary<string, int> GetFieldOrder(string table)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var t = (table ?? string.Empty).Trim();
        if (t.Length == 0)
        {
            return map;
        }

        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"SELECT [Поле], [Порядок] FROM {Q(TblFieldOrder)} WHERE [Таблица] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = t;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r["Поле"] is not (null or DBNull) && r["Порядок"] is not (null or DBNull))
                {
                    var name = r["Поле"].ToString()?.Trim();
                    if (!string.IsNullOrEmpty(name))
                    {
                        map[name] = Convert.ToInt32(r["Порядок"]);
                    }
                }
            }
        }
        catch
        {
            // реестра ещё нет — порядок пуст
        }

        return map;
    }

    /// <summary>
    /// Записать порядок полей таблицы по списку имён (индекс = порядок). Полностью
    /// перезаписывает записи реестра для этой таблицы. Для таблиц полей фаз/операций/суммы
    /// дополнительно обновляет их собственный столбец «Порядок» (по имени поля), чтобы их
    /// страницы совпадали с деревом.
    /// </summary>
    public void SetFieldPositions(string table, IReadOnlyList<string> orderedNames)
    {
        var t = (table ?? string.Empty).Trim();
        if (t.Length == 0 || orderedNames is null)
        {
            return;
        }

        EnsureFieldOrderTable();

        using (var conn = OpenConnection())
        {
            using (var del = new OleDbCommand($"DELETE FROM {Q(TblFieldOrder)} WHERE [Таблица] = ?", conn))
            {
                del.Parameters.Add("?", OleDbType.VarWChar).Value = t;
                del.ExecuteNonQuery();
            }

            for (var i = 0; i < orderedNames.Count; i++)
            {
                var name = (orderedNames[i] ?? string.Empty).Trim();
                if (name.Length == 0)
                {
                    continue;
                }

                using var ins = new OleDbCommand(
                    $"INSERT INTO {Q(TblFieldOrder)} ([Таблица], [Поле], [Порядок]) VALUES (?, ?, ?)", conn);
                ins.Parameters.Add("?", OleDbType.VarWChar).Value = t;
                ins.Parameters.Add("?", OleDbType.VarWChar).Value = name;
                ins.Parameters.Add("?", OleDbType.Integer).Value = i;
                ins.ExecuteNonQuery();
            }
        }

        // Таблицы-поля: обновить их собственный «Порядок» по имени (у фаз имя уникально
        // по обеим сторонам, поэтому строка одна).
        var isMeta = string.Equals(t, "Поля операции", StringComparison.OrdinalIgnoreCase)
                     || string.Equals(t, "Поля фазы", StringComparison.OrdinalIgnoreCase);
        if (isMeta)
        {
            try
            {
                using var conn = OpenConnection();
                for (var i = 0; i < orderedNames.Count; i++)
                {
                    var name = (orderedNames[i] ?? string.Empty).Trim();
                    if (name.Length == 0)
                    {
                        continue;
                    }

                    using var upd = new OleDbCommand(
                        $"UPDATE {Q(t)} SET [Порядок] = ? WHERE [Название поля] = ?", conn);
                    upd.Parameters.Add("?", OleDbType.Integer).Value = i;
                    upd.Parameters.Add("?", OleDbType.VarWChar).Value = name;
                    upd.ExecuteNonQuery();
                }
            }
            catch
            {
                // не критично: порядок в дереве всё равно возьмётся из реестра
            }
        }
    }

    public System.Collections.Generic.ISet<string> GetHiddenFieldNames()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand($"SELECT [Поле] FROM {Q(TblHiddenFields)}", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r["Поле"] is not (null or DBNull))
                {
                    var name = r["Поле"].ToString()?.Trim();
                    if (!string.IsNullOrEmpty(name))
                    {
                        set.Add(name);
                    }
                }
            }
        }
        catch
        {
            // таблицы ещё нет — скрытых полей нет
        }

        return set;
    }

    public bool IsFieldHidden(string table, string field)
    {
        var t = (table ?? string.Empty).Trim();
        var f = (field ?? string.Empty).Trim();
        if (f.Length == 0)
        {
            return false;
        }

        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"SELECT COUNT(*) FROM {Q(TblHiddenFields)} WHERE [Таблица] = ? AND [Поле] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = t;
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = f;
            return Convert.ToInt32(cmd.ExecuteScalar() ?? 0) > 0;
        }
        catch
        {
            return false;
        }
    }

    public void SetFieldHidden(string table, string field, bool hidden)
    {
        var t = (table ?? string.Empty).Trim();
        var f = (field ?? string.Empty).Trim();
        if (f.Length == 0)
        {
            return;
        }

        EnsureHiddenFieldsTable();

        // Уже в нужном состоянии — ничего не делаем (иначе плодятся дубли строк).
        var already = IsFieldHidden(t, f);
        if (already == hidden)
        {
            return;
        }

        using var conn = OpenConnection();
        if (hidden)
        {
            using var cmd = new OleDbCommand(
                $"INSERT INTO {Q(TblHiddenFields)} ([Таблица], [Поле]) VALUES (?, ?)", conn);
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = t;
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = f;
            cmd.ExecuteNonQuery();
        }
        else
        {
            using var cmd = new OleDbCommand(
                $"DELETE FROM {Q(TblHiddenFields)} WHERE [Таблица] = ? AND [Поле] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = t;
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = f;
            cmd.ExecuteNonQuery();
        }
    }

    public void RenameHiddenField(string table, string oldName, string newName)
    {
        var t = (table ?? string.Empty).Trim();
        var o = (oldName ?? string.Empty).Trim();
        var n = (newName ?? string.Empty).Trim();
        if (o.Length == 0 || n.Length == 0)
        {
            return;
        }

        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"UPDATE {Q(TblHiddenFields)} SET [Поле] = ? WHERE [Таблица] = ? AND [Поле] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = n;
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = t;
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = o;
            cmd.ExecuteNonQuery();
        }
        catch
        {
            // реестра ещё нет — переносить нечего
        }
    }

    /// <summary>
    /// Уникальные непустые значения столбца (словарь основного поля) — для панели-словаря
    /// дерева структуры. Отсортированы по возрастанию. Пустые/пробельные отбрасываются.
    /// </summary>
    /// <summary>
    /// ИМЕНА СУБЪЕКТОВ ОДНОЙ ПОЛОВИНЫ справочника — своих или чужих (см. <see cref="SubjectSide"/>).
    ///
    /// Нужен словарю ветвей «Свои» и «Чужие» в дереве структуры. Общий путь словаря читает
    /// столбец, НАЗВАННЫЙ КАК ВЕТВЬ, а столбцов «Свои»/«Чужие» в базе нет вовсе — словарь у обеих
    /// ветвей выходил пустым, хотя субъекты в таблице есть. Здесь читается настоящий столбец
    /// имён, а ветвь лишь выбирает половину.
    ///
    /// Столбца-признака может не оказаться (база старой схемы) — тогда деления нет, и
    /// возвращаются все имена.
    /// </summary>
    /// <summary>
    /// СВОЙ ЛИ СУБЪЕКТ (см. <see cref="SubjectSide"/>). От этого зависит, как записывается
    /// передача: своему — сразу и целиком (учёт обоих в этой базе), чужому — с ожиданием
    /// ответа и накладной, потому что учёт чужого ведёт он сам, в своей базе.
    ///
    /// Столбца-признака может не быть (база старой схемы) — тогда деления нет, и все субъекты
    /// свои: программа работает ровно как до сетевой версии.
    /// </summary>
    public bool IsOwnSubject(int subjectId)
    {
        try
        {
            using var conn = OpenConnection();
            return IsOwnSubjectTx(conn, null, subjectId);
        }
        catch
        {
            return true; // не смогли прочитать — считаем своим (прежнее поведение)
        }
    }

    /// <summary>То же внутри уже открытого соединения/транзакции.</summary>
    private bool IsOwnSubjectTx(OleDbConnection conn, OleDbTransaction? tx, int subjectId)
    {
        if (subjectId == 0)
        {
            return true;
        }

        // СТОЛБЕЦ ПРОВЕРЯЕМ ПОПЫТКОЙ, А НЕ ЗАПРОСОМ СХЕМЫ. Этот метод зовётся ВНУТРИ уже
        // начатой транзакции, а чтение схемы (GetColumnNames) открывает СВОЁ соединение —
        // второе соединение к той же базе посреди записи ACE переносит плохо. Нет столбца —
        // запрос отвалится, и мы разберём это как «деления на половины в базе ещё нет».
        try
        {
            using var cmd = new OleDbCommand(
                $"SELECT {Q(SubjectSide.Column)} FROM {Q(SubjectSide.Table)} WHERE [ID] = ?", conn, tx);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = subjectId;
            var v = cmd.ExecuteScalar();

            // Пусто — субъект заведён до деления на половины: считаем своим.
            return v is null or DBNull || Convert.ToBoolean(v);
        }
        catch
        {
            return true;
        }
    }

    public IReadOnlyList<string> GetSubjectNames(bool own)
    {
        var list = new List<string>();
        try
        {
            var divided = GetColumnNames(SubjectSide.Table)
                .Any(c => string.Equals(c, SubjectSide.Column, StringComparison.OrdinalIgnoreCase));

            const string NameColumn = "Имя";
            var half = divided ? $"AND {Q(SubjectSide.Column)} = {(own ? "True" : "False")} " : string.Empty;

            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"SELECT DISTINCT {Q(NameColumn)} FROM {Q(SubjectSide.Table)} " +
                $"WHERE {Q(NameColumn)} IS NOT NULL AND Trim({Q(NameColumn)} & '') <> '' {half}" +
                $"ORDER BY {Q(NameColumn)}", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var s = r[0] is null or DBNull ? string.Empty : (r[0].ToString()?.Trim() ?? string.Empty);
                if (s.Length > 0)
                {
                    list.Add(s);
                }
            }
        }
        catch
        {
            // не удалось прочитать — словарь останется пустым
        }

        return list;
    }

    public IReadOnlyList<string> GetDistinctColumnValues(string table, string column)
    {
        var t = (table ?? string.Empty).Trim();
        var c = (column ?? string.Empty).Trim();
        var list = new List<string>();
        if (t.Length == 0 || c.Length == 0)
        {
            return list;
        }

        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"SELECT DISTINCT {Q(c)} FROM {Q(t)} " +
                $"WHERE {Q(c)} IS NOT NULL AND Trim({Q(c)} & '') <> '' ORDER BY {Q(c)}", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var v = r[0];
                if (v is null or DBNull)
                {
                    continue;
                }

                var s = v.ToString()?.Trim() ?? string.Empty;
                if (s.Length > 0)
                {
                    list.Add(s);
                }
            }
        }
        catch
        {
            // таблицы/столбца может не быть — словарь просто пуст
        }

        return list;
    }

    public IReadOnlyList<string> GetDistinctPhaseValues(string fieldName, bool isExpense)
    {
        var name = (fieldName ?? string.Empty).Trim();
        var list = new List<string>();
        if (name.Length == 0)
        {
            return list;
        }

        try
        {
            using var conn = OpenConnection();

            // Номер свойства фазы по имени и стороне (имена уникальны, но фильтр по стороне
            // оставляем на случай совпадений в старых базах).
            int fieldId;
            using (var idCmd = new OleDbCommand(
                       "SELECT [ID] FROM [Поля фазы] WHERE [Название поля] = ? AND [Расходы] = ?", conn))
            {
                idCmd.Parameters.Add("?", OleDbType.VarWChar).Value = name;
                idCmd.Parameters.Add("?", OleDbType.Boolean).Value = isExpense;
                var res = idCmd.ExecuteScalar();
                if (res is null or DBNull)
                {
                    return list; // поля ещё нет в базе (новое/несохранённое) — значений нет
                }

                fieldId = Convert.ToInt32(res);
            }

            using var cmd = new OleDbCommand(
                "SELECT DISTINCT [Значение] FROM [Значения фазы] " +
                "WHERE [Поле] = ? AND [Значение] IS NOT NULL AND Trim([Значение] & '') <> '' " +
                "ORDER BY [Значение]", conn);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = fieldId;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var v = r[0];
                if (v is null or DBNull)
                {
                    continue;
                }

                var s = v.ToString()?.Trim() ?? string.Empty;
                if (s.Length > 0)
                {
                    list.Add(s);
                }
            }
        }
        catch
        {
            // таблиц может не быть — словарь просто пуст
        }

        return list;
    }

    public IReadOnlyList<string> GetFieldSuggestions(string field, bool? phaseSide)
    {
        var name = (field ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            return System.Array.Empty<string>();
        }

        // Заведён словарь поля — берём его значения; иначе — уже введённые в операциях/фазах.
        if (FindFieldDictionary(name) is not null)
        {
            return GetFieldDictionaryValues(name);
        }

        return phaseSide is bool side ? GetDistinctPhaseValues(name, side) : GetDistinctOperationValues(name);
    }

    public IReadOnlyList<string> GetDistinctOperationValues(string fieldName)
    {
        var name = (fieldName ?? string.Empty).Trim();
        var list = new List<string>();
        if (name.Length == 0)
        {
            return list;
        }

        try
        {
            using var conn = OpenConnection();

            int fieldId;
            using (var idCmd = new OleDbCommand(
                       "SELECT [ID] FROM [Поля операции] WHERE [Название поля] = ?", conn))
            {
                idCmd.Parameters.Add("?", OleDbType.VarWChar).Value = name;
                var res = idCmd.ExecuteScalar();
                if (res is null or DBNull)
                {
                    return list; // поля ещё нет в базе — значений нет
                }

                fieldId = Convert.ToInt32(res);
            }

            using var cmd = new OleDbCommand(
                "SELECT DISTINCT [Значение] FROM [Значения операции] " +
                "WHERE [Поле] = ? AND [Значение] IS NOT NULL AND Trim([Значение] & '') <> '' " +
                "ORDER BY [Значение]", conn);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = fieldId;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var v = r[0];
                if (v is null or DBNull)
                {
                    continue;
                }

                var s = v.ToString()?.Trim() ?? string.Empty;
                if (s.Length > 0)
                {
                    list.Add(s);
                }
            }
        }
        catch
        {
            // таблиц может не быть — словарь просто пуст
        }

        return list;
    }

    public IReadOnlyDictionary<string, IReadOnlyList<string>> GetOperationValueDictionaries()
        => BuildValueDictionaries(
            "SELECT F.[Название поля] AS Fname, V.[Значение] AS Val " +
            "FROM [Значения операции] V INNER JOIN [Поля операции] F ON V.[Поле] = F.[ID] " +
            "WHERE V.[Значение] IS NOT NULL AND Trim(V.[Значение] & '') <> ''",
            isExpense: null);

    public IReadOnlyDictionary<string, IReadOnlyList<string>> GetPhaseValueDictionaries(bool isExpense)
        => BuildValueDictionaries(
            "SELECT F.[Название поля] AS Fname, V.[Значение] AS Val " +
            "FROM [Значения фазы] V INNER JOIN [Поля фазы] F ON V.[Поле] = F.[ID] " +
            "WHERE F.[Расходы] = ? AND V.[Значение] IS NOT NULL AND Trim(V.[Значение] & '') <> ''",
            isExpense);

    /// <summary>
    /// Словари значений полей ОДНИМ запросом: имя поля → отсортированные уникальные значения.
    /// Для быстрого ввода в операциях (подстановка/выбор из словаря) — чтобы не бить в базу
    /// на каждое поле формы.
    /// </summary>
    private Dictionary<string, IReadOnlyList<string>> BuildValueDictionaries(string sql, bool? isExpense)
    {
        var byField = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(sql, conn);
            if (isExpense is bool e)
            {
                cmd.Parameters.Add("?", OleDbType.Boolean).Value = e;
            }

            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var fname = r["Fname"]?.ToString()?.Trim() ?? string.Empty;
                var val = r["Val"]?.ToString()?.Trim() ?? string.Empty;
                if (fname.Length == 0 || val.Length == 0)
                {
                    continue;
                }

                if (!byField.TryGetValue(fname, out var set))
                {
                    set = new HashSet<string>(StringComparer.CurrentCulture);
                    byField[fname] = set;
                }

                set.Add(val);
            }
        }
        catch
        {
            // таблиц может не быть — словари просто пустые
        }

        var result = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in byField)
        {
            var values = kv.Value.ToList();
            values.Sort(StringComparer.CurrentCulture);
            result[kv.Key] = values;
        }

        return result;
    }

    public bool ColumnHasValues(string table, string column)
    {
        var t = (table ?? string.Empty).Trim();
        var c = (column ?? string.Empty).Trim();
        if (t.Length == 0 || c.Length == 0)
        {
            return false;
        }

        try
        {
            using var conn = OpenConnection();
            // Непустое значение = не NULL и не пустая строка. Trim убирает пробельные «пустышки».
            using var cmd = new OleDbCommand(
                $"SELECT COUNT(*) FROM {Q(t)} WHERE {Q(c)} IS NOT NULL AND Trim({Q(c)} & '') <> ''", conn);
            return Convert.ToInt32(cmd.ExecuteScalar() ?? 0) > 0;
        }
        catch
        {
            // при сомнении не блокируем удаление (столбца/таблицы может не быть)
            return false;
        }
    }

    // ⚠️ «ЕСТЬ ЛИ ЗНАЧЕНИЯ У ПОЛЯ» (PhaseFieldHasValues, OperationFieldHasValues и общий им
    // FieldValuesExist) УДАЛЕНО: ни одно окно этого не спрашивало. Удаление поля сторожится
    // иначе — по самим значениям в момент удаления.
}
