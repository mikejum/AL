using System.Data;
using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// КОЭФФИЦИЕНТЫ ПАР НАЗВАНИЙ (решения пользователя, 13.10.2026; см. <see cref="PairFactors"/>): заведение таблиц, чтение пары
/// (с обратным направлением), запись операциями и окном «Коэффициенты», журнал, отмена, исторический контекст для долей.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    // ==================== Чтение ====================

    /// <summary>
    /// Коэффициент пары в направлении «исходный → итоговый» (единиц измерителя итогового на единицу измерителя исходного):
    /// прямая строка – её значение, обратная – 1/значение. null – пары нет.
    /// </summary>
    private static double? PairFactorTx(OleDbConnection conn, OleDbTransaction? tx, int sourceRef, int resultRef, Factor kind)
    {
        if (sourceRef <= 0 || resultRef <= 0 || !kind.IsPair)
        {
            return null;
        }

        using var cmd = new OleDbCommand(
            $"SELECT {Q(PairFactors.Source)}, {Q(PairFactors.Value)} FROM {Q(PairFactors.Table)} "
            + $"WHERE {Q(PairFactors.Kind)} = ? AND (({Q(PairFactors.Source)} = ? AND {Q(PairFactors.Result)} = ?) "
            + $"OR ({Q(PairFactors.Source)} = ? AND {Q(PairFactors.Result)} = ?))", conn, tx);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = kind.Column;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = sourceRef;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = resultRef;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = resultRef;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = sourceRef;
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (r[1] is null or DBNull)
            {
                continue;
            }

            var v = Convert.ToDouble(r[1]);
            if (v > 0d)
            {
                return Convert.ToInt32(r[0]) == sourceRef ? v : 1d / v;
            }
        }

        return null;
    }

    /// <inheritdoc />
    public double? PairFactor(string sourceName, string resultName, Factor kind)
    {
        try
        {
            using var conn = OpenConnection();
            return FindCatalogRefByName(conn, null, sourceName) is int s && FindCatalogRefByName(conn, null, resultName) is int t
                ? PairFactorTx(conn, null, s, t, kind)
                : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Вид пары по собственным измерителям исходного и итогового названий (null – измеритель не известен либо пары нет).</summary>
    private static Factor? PairKindTx(OleDbConnection conn, OleDbTransaction? tx, int sourceRef, int resultRef)
        => Measures.ByCodeOrNull(ObjectTraits.MeasureOfFormat(ReadTraits(conn, tx, sourceRef).Format)) is { } a
           && Measures.ByCodeOrNull(ObjectTraits.MeasureOfFormat(ReadTraits(conn, tx, resultRef).Format)) is { } b
            ? Factors.PairBetween(a, b)
            : null;

    /// <inheritdoc />
    public DataTable GetPairFactors(Factor kind)
    {
        using var conn = OpenConnection();
        var table = NewPairTable(kind, archive: false);
        using var cmd = new OleDbCommand(
            $"SELECT p.{Q(PairFactors.Id)}, a.[Название], b.[Название], p.{Q(PairFactors.Value)} "
            + $"FROM ({Q(PairFactors.Table)} AS p LEFT JOIN [Справочник объектов] AS a ON p.{Q(PairFactors.Source)} = a.[ID]) "
            + $"LEFT JOIN [Справочник объектов] AS b ON p.{Q(PairFactors.Result)} = b.[ID] "
            + $"WHERE p.{Q(PairFactors.Kind)} = ? ORDER BY p.{Q(PairFactors.Id)}", conn);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = kind.Column;
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            table.Rows.Add(Convert.ToInt32(r[0]), Text(r[1]), Text(r[2]), r[3] is null or DBNull ? DBNull.Value : Convert.ToDouble(r[3]));
        }

        table.AcceptChanges();
        return table;
    }

    /// <inheritdoc />
    public DataTable GetPairFactorArchive(Factor kind)
    {
        using var conn = OpenConnection();
        var table = NewPairTable(kind, archive: true);
        using var cmd = new OleDbCommand(
            $"SELECT p.{Q(PairFactors.Id)}, a.[Название], b.[Название], p.{Q(PairFactors.Value)}, p.{Q(PairFactors.Moment)}, "
            + $"p.{Q(PairFactors.Block)} "
            + $"FROM ({Q(PairFactors.Archive)} AS p LEFT JOIN [Справочник объектов] AS a ON p.{Q(PairFactors.Source)} = a.[ID]) "
            + $"LEFT JOIN [Справочник объектов] AS b ON p.{Q(PairFactors.Result)} = b.[ID] "
            + $"WHERE p.{Q(PairFactors.Kind)} = ? ORDER BY p.{Q(PairFactors.Moment)}, p.{Q(PairFactors.Id)}", conn);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = kind.Column;
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            table.Rows.Add(Convert.ToInt32(r[0]), Text(r[1]), Text(r[2]),
                r[3] is null or DBNull ? DBNull.Value : Convert.ToDouble(r[3]),
                r[4] is null or DBNull ? DBNull.Value : Convert.ToDateTime(r[4]),
                r[5] is null or DBNull ? DBNull.Value : Convert.ToInt32(r[5]));
        }

        table.AcceptChanges();
        return table;
    }

    private static string Text(object? v) => v is null or DBNull ? string.Empty : (v.ToString() ?? string.Empty).Trim();

    /// <summary>Таблица ярлыка: ID, Название, Итоговый объект, значение под именем вида («К↔М»); у архива – момент и блок.</summary>
    private static DataTable NewPairTable(Factor kind, bool archive)
    {
        var table = new DataTable(archive ? PairFactors.Archive : PairFactors.Table);
        table.Columns.Add(PairFactors.Id, typeof(int));
        table.Columns.Add(PairFactors.Source, typeof(string));
        table.Columns.Add(PairFactors.Result, typeof(string));
        table.Columns.Add(kind.Column, typeof(double));
        if (archive)
        {
            table.Columns.Add(PairFactors.Moment, typeof(DateTime));
            table.Columns.Add(PairFactors.Block, typeof(int));
        }

        table.PrimaryKey = new[] { table.Columns[PairFactors.Id]! };
        return table;
    }

    // ==================== Запись ====================

    /// <summary>
    /// Записать пару в транзакции: прежняя строка пары (в любом направлении) заменяется, в журнал – строка с моментом и блоком.
    /// value null – пара удаляется (в журнале – пустое значение).
    /// </summary>
    private void WritePairFactorTx(OleDbConnection conn, OleDbTransaction tx, int sourceRef, int resultRef, Factor kind,
        double? value, int? blockId)
    {
        using (var del = new OleDbCommand(
                   $"DELETE FROM {Q(PairFactors.Table)} WHERE {Q(PairFactors.Kind)} = ? "
                   + $"AND (({Q(PairFactors.Source)} = ? AND {Q(PairFactors.Result)} = ?) OR ({Q(PairFactors.Source)} = ? AND {Q(PairFactors.Result)} = ?))",
                   conn, tx))
        {
            del.Parameters.Add("?", OleDbType.VarWChar).Value = kind.Column;
            del.Parameters.Add("?", OleDbType.Integer).Value = sourceRef;
            del.Parameters.Add("?", OleDbType.Integer).Value = resultRef;
            del.Parameters.Add("?", OleDbType.Integer).Value = resultRef;
            del.Parameters.Add("?", OleDbType.Integer).Value = sourceRef;
            del.ExecuteNonQuery();
        }

        if (value is double v)
        {
            InsertRowTx(conn, tx, PairFactors.Table,
                (PairFactors.Kind, OleDbType.VarWChar, kind.Column),
                (PairFactors.Source, OleDbType.Integer, sourceRef),
                (PairFactors.Result, OleDbType.Integer, resultRef),
                (PairFactors.Value, OleDbType.Double, v));
        }

        var when = AL.Services.AppClock.Now;
        when = when.AddTicks(-(when.Ticks % TimeSpan.TicksPerMinute));
        InsertRowTx(conn, tx, PairFactors.Archive,
            (PairFactors.Kind, OleDbType.VarWChar, kind.Column),
            (PairFactors.Source, OleDbType.Integer, sourceRef),
            (PairFactors.Result, OleDbType.Integer, resultRef),
            (PairFactors.Value, OleDbType.Double, value),
            (PairFactors.Moment, OleDbType.DBTimeStamp, when),
            (PairFactors.Block, OleDbType.Integer, blockId));
    }

    /// <inheritdoc />
    public string? SavePairFactor(int? id, Factor kind, string sourceName, string resultName, double value)
    {
        if (!kind.IsPair)
        {
            return AL.Services.Lang.T("Это не коэффициент пары.");
        }

        if (!(value > 0d) || double.IsInfinity(value))
        {
            return AL.Services.Lang.F("Коэффициент {0} – число больше нуля.", kind.Column);
        }

        using var conn = OpenConnection();
        if (CheckPair(conn, kind, sourceName, resultName, out var s, out var t) is { } refusal)
        {
            return refusal;
        }

        return SavePairCore(conn, id, kind, s, t, value);
    }

    /// <summary>
    /// ПРОВЕРКА ПАРЫ (окно «Коэффициенты» и журнал пар): названия есть в «Свойствах объектов», разные, вид подходит форматам
    /// (известны оба – пара обязана им соответствовать; известен один – он должен входить в вид). Текст отказа либо null.
    /// </summary>
    private string? CheckPair(OleDbConnection conn, Factor kind, string? sourceName, string? resultName, out int s, out int t)
    {
        s = t = 0;
        var source = FindCatalogRefByName(conn, null, TextNorm.Normalize(sourceName ?? string.Empty));
        var result = FindCatalogRefByName(conn, null, TextNorm.Normalize(resultName ?? string.Empty));
        if (source is not int sr)
        {
            return AL.Services.Lang.F("Названия «{0}» нет в «Свойствах объектов».", (sourceName ?? string.Empty).Trim());
        }

        if (result is not int tr)
        {
            return AL.Services.Lang.F("Названия «{0}» нет в «Свойствах объектов».", (resultName ?? string.Empty).Trim());
        }

        (s, t) = (sr, tr);
        if (s == t)
        {
            return AL.Services.Lang.T("Исходный и итоговый объекты – одно и то же название.");
        }

        // ВИД – ПО ФОРМАТАМ НАЗВАНИЙ: известны оба – пара обязана им соответствовать; известен один – он должен входить в вид.
        var a = Measures.ByCodeOrNull(ObjectTraits.MeasureOfFormat(ReadTraits(conn, null, s).Format));
        var b = Measures.ByCodeOrNull(ObjectTraits.MeasureOfFormat(ReadTraits(conn, null, t).Format));
        var fits = (a, b) switch
        {
            ({ } x, { } y) => Factors.PairBetween(x, y) == kind,
            ({ } x, null) => !x.IsMoney && (kind.Involves(x)),
            (null, { } y) => !y.IsMoney && (kind.Involves(y)),
            _ => true
        };
        if (!fits)
        {
            return AL.Services.Lang.F("Коэффициент {0} не подходит этой паре: {1} → {2}.", kind.Column, PairWords(a), PairWords(b));
        }

        return null;
    }

    private string? SavePairCore(OleDbConnection conn, int? id, Factor kind, int s, int t, double value)
    {
        using var tx = BeginTx(conn);
        if (id is int existing)
        {
            // Правка строки: прежняя пара (если сменились названия) удаляется с отметкой в журнале.
            (int Source, int Result)? old = null;
            using (var read = new OleDbCommand(
                       $"SELECT {Q(PairFactors.Source)}, {Q(PairFactors.Result)} FROM {Q(PairFactors.Table)} WHERE {Q(PairFactors.Id)} = ?",
                       conn, tx))
            {
                read.Parameters.Add("?", OleDbType.Integer).Value = existing;
                using var r = read.ExecuteReader();
                if (r.Read() && r[0] is not (null or DBNull) && r[1] is not (null or DBNull))
                {
                    old = (Convert.ToInt32(r[0]), Convert.ToInt32(r[1]));
                }
            }

            if (old is var (os, ot) && !((os == s && ot == t) || (os == t && ot == s)))
            {
                if (PairFactorTx(conn, tx, s, t, kind) is not null)
                {
                    tx.Rollback();
                    return AL.Services.Lang.T("Такая пара уже есть (возможно, в обратном порядке) – измените её строку.");
                }

                WritePairFactorTx(conn, tx, os, ot, kind, null, null);
            }
        }
        else if (PairFactorTx(conn, tx, s, t, kind) is not null)
        {
            tx.Rollback();
            return AL.Services.Lang.T("Такая пара уже есть (возможно, в обратном порядке) – измените её строку.");
        }

        WritePairFactorTx(conn, tx, s, t, kind, value, null);
        CommitTx(conn, tx);
        return null;
    }

    /// <inheritdoc />
    public string? SavePairArchiveRow(int? id, Factor kind, string sourceName, string resultName, double? value)
    {
        // ЖУРНАЛ ПАР ПРАВИТСЯ, КАК «АРХИВ ЦЕН» (решение пользователя, 13.10.2026): новая строка – текущим моментом (до минуты),
        // правка момент не трогает и снимает ссылку на операцию (строка становится записью пользователя); пустое значение –
        // «пара удалена». Действующие пары журнал не меняет: это история (как «Архив цен» не пополняет справочник).
        if (!kind.IsPair)
        {
            return AL.Services.Lang.T("Это не коэффициент пары.");
        }

        if (value is double v && (!(v > 0d) || double.IsInfinity(v)))
        {
            return AL.Services.Lang.F("Коэффициент {0} – число больше нуля.", kind.Column);
        }

        using var conn = OpenConnection();
        if (CheckPair(conn, kind, sourceName, resultName, out var s, out var t) is { } refusal)
        {
            return refusal;
        }

        if (id is int existing)
        {
            using var upd = new OleDbCommand(
                $"UPDATE {Q(PairFactors.Archive)} SET {Q(PairFactors.Source)} = ?, {Q(PairFactors.Result)} = ?, {Q(PairFactors.Value)} = ?, "
                + $"{Q(PairFactors.Block)} = NULL WHERE {Q(PairFactors.Id)} = ? AND {Q(PairFactors.Kind)} = ?", conn);
            upd.Parameters.Add("?", OleDbType.Integer).Value = s;
            upd.Parameters.Add("?", OleDbType.Integer).Value = t;
            upd.Parameters.Add("?", OleDbType.Double).Value = value.HasValue ? value.Value : DBNull.Value;
            upd.Parameters.Add("?", OleDbType.Integer).Value = existing;
            upd.Parameters.Add("?", OleDbType.VarWChar).Value = kind.Column;
            upd.ExecuteNonQuery();
            return null;
        }

        var when = AL.Services.AppClock.Now;
        when = when.AddTicks(-(when.Ticks % TimeSpan.TicksPerMinute));
        using var ins = new OleDbCommand(
            $"INSERT INTO {Q(PairFactors.Archive)} ({Q(PairFactors.Kind)}, {Q(PairFactors.Source)}, {Q(PairFactors.Result)}, "
            + $"{Q(PairFactors.Value)}, {Q(PairFactors.Moment)}) VALUES (?, ?, ?, ?, ?)", conn);
        ins.Parameters.Add("?", OleDbType.VarWChar).Value = kind.Column;
        ins.Parameters.Add("?", OleDbType.Integer).Value = s;
        ins.Parameters.Add("?", OleDbType.Integer).Value = t;
        ins.Parameters.Add("?", OleDbType.Double).Value = value.HasValue ? value.Value : DBNull.Value;
        ins.Parameters.Add("?", OleDbType.DBTimeStamp).Value = when;
        ins.ExecuteNonQuery();
        return null;
    }

    /// <inheritdoc />
    public void DeletePairArchiveRow(int id)
    {
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand($"DELETE FROM {Q(PairFactors.Archive)} WHERE {Q(PairFactors.Id)} = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
        cmd.ExecuteNonQuery();
    }

    private static string PairWords(Measure? m) => m is null ? AL.Services.Lang.T("формат не известен") : AL.Services.Lang.T(m.Field).ToLowerInvariant();

    /// <inheritdoc />
    public void DeletePairFactor(int id)
    {
        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        (Factor Kind, int Source, int Result)? row = null;
        using (var read = new OleDbCommand(
                   $"SELECT {Q(PairFactors.Kind)}, {Q(PairFactors.Source)}, {Q(PairFactors.Result)} FROM {Q(PairFactors.Table)} "
                   + $"WHERE {Q(PairFactors.Id)} = ?", conn, tx))
        {
            read.Parameters.Add("?", OleDbType.Integer).Value = id;
            using var r = read.ExecuteReader();
            if (r.Read() && Factors.ByShort(Text(r[0])) is { IsPair: true } kind
                && r[1] is not (null or DBNull) && r[2] is not (null or DBNull))
            {
                row = (kind, Convert.ToInt32(r[1]), Convert.ToInt32(r[2]));
            }
        }

        if (row is not { } x)
        {
            tx.Rollback();
            return;
        }

        WritePairFactorTx(conn, tx, x.Source, x.Result, x.Kind, null, null);
        CommitTx(conn, tx);
    }

    /// <summary>Пары и их журнал, где участвует удалённое название (удаление записи «Свойств объектов»).</summary>
    private static void DeletePairFactorsOfNameTx(OleDbConnection conn, OleDbTransaction? tx, int catalogRef)
    {
        foreach (var table in new[] { PairFactors.Table, PairFactors.Archive })
        {
            using var cmd = new OleDbCommand(
                $"DELETE FROM {Q(table)} WHERE {Q(PairFactors.Source)} = ? OR {Q(PairFactors.Result)} = ?", conn, tx);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = catalogRef;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = catalogRef;
            cmd.ExecuteNonQuery();
        }
    }

    /// <inheritdoc />
    public void DeletePairFactorsOfName(int catalogRef)
    {
        try
        {
            using var conn = OpenConnection();
            DeletePairFactorsOfNameTx(conn, null, catalogRef);
        }
        catch (Exception ex)
        {
            AL.Services.DebugLog.Write($"пары названия {catalogRef} не удалены: {ex.Message}");
        }
    }

    // ==================== Отмена ====================

    /// <summary>
    /// ПАРЫ, ЗАПИСАННЫЕ ОТМЕНЁННЫМИ БЛОКАМИ, УХОДЯТ С НИМИ (как цены, CleanupUndonePrices): строки журнала этих блоков
    /// удаляются, действующее значение пары – по последней уцелевшей строке журнала (её нет либо она пустая – пары нет).
    /// </summary>
    private void CleanupUndonePairFactors(OleDbConnection conn, OleDbTransaction tx, string blockList)
    {
        if (string.IsNullOrWhiteSpace(blockList))
        {
            return;
        }

        var touched = new HashSet<(string Kind, int Source, int Result)>();
        using (var cmd = new OleDbCommand(
                   $"SELECT {Q(PairFactors.Kind)}, {Q(PairFactors.Source)}, {Q(PairFactors.Result)} FROM {Q(PairFactors.Archive)} "
                   + $"WHERE {Q(PairFactors.Block)} IN ({blockList})", conn, tx))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                if (r[1] is not (null or DBNull) && r[2] is not (null or DBNull))
                {
                    touched.Add((Text(r[0]), Convert.ToInt32(r[1]), Convert.ToInt32(r[2])));
                }
            }
        }

        if (touched.Count == 0)
        {
            return;
        }

        using (var del = new OleDbCommand(
                   $"DELETE FROM {Q(PairFactors.Archive)} WHERE {Q(PairFactors.Block)} IN ({blockList})", conn, tx))
        {
            del.ExecuteNonQuery();
        }

        foreach (var (kindText, s, t) in touched)
        {
            if (Factors.ByShort(kindText) is not { IsPair: true } kind)
            {
                continue;
            }

            // Последняя уцелевшая строка журнала этой пары (в любом направлении).
            (int Source, double? Value)? last = null;
            using (var cmd = new OleDbCommand(
                       $"SELECT TOP 1 {Q(PairFactors.Source)}, {Q(PairFactors.Value)} FROM {Q(PairFactors.Archive)} "
                       + $"WHERE {Q(PairFactors.Kind)} = ? AND (({Q(PairFactors.Source)} = ? AND {Q(PairFactors.Result)} = ?) "
                       + $"OR ({Q(PairFactors.Source)} = ? AND {Q(PairFactors.Result)} = ?)) "
                       + $"ORDER BY {Q(PairFactors.Moment)} DESC, {Q(PairFactors.Id)} DESC", conn, tx))
            {
                cmd.Parameters.Add("?", OleDbType.VarWChar).Value = kind.Column;
                cmd.Parameters.Add("?", OleDbType.Integer).Value = s;
                cmd.Parameters.Add("?", OleDbType.Integer).Value = t;
                cmd.Parameters.Add("?", OleDbType.Integer).Value = t;
                cmd.Parameters.Add("?", OleDbType.Integer).Value = s;
                using var r = cmd.ExecuteReader();
                if (r.Read())
                {
                    last = (Convert.ToInt32(r[0]), r[1] is null or DBNull ? null : Convert.ToDouble(r[1]));
                }
            }

            using (var del = new OleDbCommand(
                       $"DELETE FROM {Q(PairFactors.Table)} WHERE {Q(PairFactors.Kind)} = ? "
                       + $"AND (({Q(PairFactors.Source)} = ? AND {Q(PairFactors.Result)} = ?) OR ({Q(PairFactors.Source)} = ? AND {Q(PairFactors.Result)} = ?))",
                       conn, tx))
            {
                del.Parameters.Add("?", OleDbType.VarWChar).Value = kind.Column;
                del.Parameters.Add("?", OleDbType.Integer).Value = s;
                del.Parameters.Add("?", OleDbType.Integer).Value = t;
                del.Parameters.Add("?", OleDbType.Integer).Value = t;
                del.Parameters.Add("?", OleDbType.Integer).Value = s;
                del.ExecuteNonQuery();
            }

            if (last is { Value: double v } l)
            {
                InsertRowTx(conn, tx, PairFactors.Table,
                    (PairFactors.Kind, OleDbType.VarWChar, kind.Column),
                    (PairFactors.Source, OleDbType.Integer, l.Source),
                    (PairFactors.Result, OleDbType.Integer, l.Source == s ? t : s),
                    (PairFactors.Value, OleDbType.Double, v));
            }
        }
    }

    // ==================== Исторический контекст ====================

    /// <summary>
    /// ПАРЫ НА МОМЕНТ (доли плавки, масса источника в «Вещественном составе»): (исходный, итоговый) → коэффициент в направлении
    /// «исходный → итоговый», обратные направления тоже. По журналу – последняя строка не позже момента; вся история позже –
    /// коэффициента нет (решение пользователя, 15.10.2026; прежде – самый ранний); журнала нет – действующее значение.
    /// </summary>
    private Dictionary<(int Source, int Result), double> LoadPairFactorContext(OleDbConnection conn, DateTime moment)
    {
        var at = new Dictionary<(string, int, int), (DateTime When, int Id, double? Value)>();
        var after = new Dictionary<(string, int, int), (DateTime When, int Id, double? Value)>();
        using (var cmd = new OleDbCommand(
                   $"SELECT {Q(PairFactors.Kind)}, {Q(PairFactors.Source)}, {Q(PairFactors.Result)}, {Q(PairFactors.Value)}, "
                   + $"{Q(PairFactors.Moment)}, {Q(PairFactors.Id)} FROM {Q(PairFactors.Archive)}", conn))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                if (r[1] is null or DBNull || r[2] is null or DBNull || r[4] is null or DBNull)
                {
                    continue;
                }

                var (s, t) = (Convert.ToInt32(r[1]), Convert.ToInt32(r[2]));
                var key = (Text(r[0]), Math.Min(s, t), Math.Max(s, t));
                var when = Convert.ToDateTime(r[4]);
                var id = Convert.ToInt32(r[5]);
                double? v = r[3] is null or DBNull ? null : Convert.ToDouble(r[3]);
                // Значение журнала – в направлении его строки; храним в направлении «меньший ключ → больший».
                if (v is double d && d > 0d && s > t)
                {
                    v = 1d / d;
                }

                if (when <= moment)
                {
                    if (!at.TryGetValue(key, out var cur) || when > cur.When || (when == cur.When && id > cur.Id))
                    {
                        at[key] = (when, id, v);
                    }
                }
                else if (!after.TryGetValue(key, out var cur) || when < cur.When || (when == cur.When && id < cur.Id))
                {
                    after[key] = (when, id, v);
                }
            }
        }

        var result = new Dictionary<(int, int), double>();
        void Put(int a, int b, double v)
        {
            if (v > 0d)
            {
                result[(a, b)] = v;
                result[(b, a)] = 1d / v;
            }
        }

        // НА МОМЕНТ ЗАПИСИ ЕЩЁ НЕ БЫЛО – КОЭФФИЦИЕНТА НЕТ (решение пользователя, 15.10.2026; прежде – самый ранний из известных).
        var journaled = at.Keys.Concat(after.Keys).Select(k => (k.Item2, k.Item3)).ToHashSet();
        foreach (var key in at.Keys)
        {
            var v = at[key].Value;
            if (v is double d)
            {
                Put(key.Item2, key.Item3, d);
            }
        }

        // Пар без журнала (заведены мимо него) – действующее значение.
        using (var cmd = new OleDbCommand(
                   $"SELECT {Q(PairFactors.Source)}, {Q(PairFactors.Result)}, {Q(PairFactors.Value)} FROM {Q(PairFactors.Table)}", conn))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                if (r[0] is not (null or DBNull) && r[1] is not (null or DBNull) && r[2] is not (null or DBNull)
                    && !result.ContainsKey((Convert.ToInt32(r[0]), Convert.ToInt32(r[1])))
                    && !journaled.Contains((Math.Min(Convert.ToInt32(r[0]), Convert.ToInt32(r[1])), Math.Max(Convert.ToInt32(r[0]), Convert.ToInt32(r[1])))))
                {
                    Put(Convert.ToInt32(r[0]), Convert.ToInt32(r[1]), Convert.ToDouble(r[2]));
                }
            }
        }

        return result;
    }
}
