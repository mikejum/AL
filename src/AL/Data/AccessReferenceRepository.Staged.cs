using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// ВСЕ ЗАПИСИ ДЕЙСТВИЯ – ОДНОЙ ТРАНЗАКЦИЕЙ (решение пользователя, 08.10.2026). Окна действий заводили новые названия
/// справочника объектов ДО записи операции, отдельным соединением (ObjectCatalogFields.EnsureRecord): отказ операции
/// откатывал объекты, а название оставалось. Теперь окно название лишь ОТКЛАДЫВАЕТ (<see cref="StageCatalogRecord"/>), а
/// записывается оно первым шагом транзакции самого действия (<see cref="BeginTx"/> – им открываются все транзакции
/// репозитория). Окно сбрасывает отложенное после попытки записи (<see cref="DiscardStaged"/>): неудача до открытия
/// транзакции не оставит его следующему действию.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>Отложенные названия: название → значения свойств (столбец → значение).</summary>
    private readonly Dictionary<string, IReadOnlyDictionary<string, object?>> _staged = new(StringComparer.CurrentCultureIgnoreCase);

    /// <inheritdoc />
    public void StageCatalogRecord(string name, IReadOnlyDictionary<string, object?> values)
    {
        var n = TextNorm.Normalize(name ?? string.Empty);
        if (n.Length > 0)
        {
            lock (_staged)
            {
                _staged[n] = values;
            }
        }
    }

    /// <inheritdoc />
    public void DiscardStaged()
    {
        lock (_staged)
        {
            _staged.Clear();
        }

        _actionPrices.Clear();
        _stagedReceivedWork = null;
        lock (_stagedFactors)
        {
            _stagedFactors.Clear();
        }

        DiscardStagedLinks();
        DiscardStagedPlaces();
    }

    /// <summary>
    /// Открыть транзакцию и первым её шагом завести отложенные названия (которых ещё нет). Отложенное расходуется:
    /// откатится транзакция – откатятся и названия.
    /// </summary>
    private OleDbTransaction BeginTx(OleDbConnection conn)
    {
        var tx = conn.BeginTransaction();
        RememberCatalogBaseline(conn, tx);   // цена и валюта новых названий – перед фиксацией (CommitTx, 09.10.2026)
        RememberUserMeasureBaseline(conn, tx);   // пользовательские измерители новых объектов – там же (09.10.2026)
        RememberSubjectLinkBaseline(conn, tx);   // связи с субъектами новых объектов – там же (10.10.2026)
        RememberStorageBaseline(conn, tx);   // места хранения новых объектов – там же (11.10.2026)
        RememberArticleBaseline(conn, tx);   // статьи новых объектов – там же (16.10.2026)
        List<KeyValuePair<string, IReadOnlyDictionary<string, object?>>> staged;
        lock (_staged)
        {
            if (_staged.Count == 0)
            {
                return tx;
            }

            staged = _staged.ToList();
            _staged.Clear();
        }

        try
        {
            foreach (var (name, values) in staged)
            {
                CatalogRefTx(conn, tx, name, values);
            }
        }
        catch
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            tx.Dispose();
            throw;
        }

        return tx;
    }

    /// <summary>
    /// Ключ названия справочника объектов в транзакции: есть – его ключ, нет – заводится (со свойствами, если даны).
    /// Вместо прежнего «FindId ?? InsertReturningId» отдельным соединением.
    /// </summary>
    private int CatalogRefTx(OleDbConnection conn, OleDbTransaction tx, string name,
        IReadOnlyDictionary<string, object?>? values = null)
    {
        var n = TextNorm.Normalize(name);
        if (FindCatalogRefByName(conn, tx, n) is { } existing)
        {
            return existing;
        }

        var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (values is not null)
        {
            foreach (var (k, v) in values)
            {
                row[k] = v is string s ? (TextNorm.Normalize(s) is { Length: > 0 } t ? t : null) : v;
            }
        }

        row["Название"] = n;
        var cols = row.Keys.ToList();
        using (var cmd = new OleDbCommand(
                   $"INSERT INTO {Q(ObjectTraits.Table)} ({string.Join(", ", cols.Select(Q))}) VALUES ({string.Join(", ", cols.Select(_ => "?"))})",
                   conn, tx))
        {
            foreach (var c in cols)
            {
                GuardNonNegative(ObjectTraits.Table, c, row[c]);
                cmd.Parameters.AddWithValue("?", row[c] ?? DBNull.Value);
            }

            cmd.ExecuteNonQuery();
        }

        UnitShow.Invalidate();
        using var idCmd = new OleDbCommand("SELECT @@IDENTITY", conn, tx);
        return Convert.ToInt32(idCmd.ExecuteScalar());
    }
}

/// <summary>
/// ОТЛОЖЕННЫЕ КОЭФФИЦИЕНТЫ ПЕРЕВОДА (решение пользователя, 08.10.2026: все записи действия – одной транзакцией). «Собрать»,
/// «Расплавить/Смешать» и «Изменить» вычисляют коэффициент в окне и прежде писали его отдельно ПОСЛЕ операции; теперь окно его
/// откладывает, а операция пишет перед фиксацией своей транзакции (справочник и строка «Архива цен» со ссылкой на её блок).
/// </summary>
public sealed partial class AccessReferenceRepository
{
    private readonly List<(int? ObjectId, string? Name, string? ResultName, Factor Factor, double Value)> _stagedFactors = new();

    /// <inheritdoc />
    public void StageObjectFactor(int objectId, Factor factor, double value)
    {
        lock (_stagedFactors)
        {
            _stagedFactors.Add((objectId, null, null, factor, value));
        }
    }

    /// <inheritdoc />
    public void StageNameFactor(string name, Factor factor, double value)
    {
        lock (_stagedFactors)
        {
            _stagedFactors.Add((null, name, null, factor, value));
        }
    }

    /// <inheritdoc />
    public void StagePairFactor(int? sourceObjectId, string sourceName, string resultName, Factor kind, double value)
    {
        if (!kind.IsPair || !(value > 0d) || double.IsInfinity(value))
        {
            return;
        }

        lock (_stagedFactors)
        {
            _stagedFactors.Add((sourceObjectId, sourceName, resultName, kind, value));
        }
    }

    /// <summary>
    /// Отложенная пара (13.10.2026): исходный – по объекту (его название) либо по названию, итоговый – по названию (оно уже
    /// заведено транзакцией). Пишется, если вид совпадает с форматами названий (известен хоть один – тот должен входить в вид).
    /// </summary>
    private void ApplyStagedPairTx(OleDbConnection conn, OleDbTransaction tx, int? sourceObjectId, string? sourceName,
        string? resultName, Factor kind, double value, int? blockId)
    {
        int? source = null;
        if (sourceObjectId is int oid)
        {
            using var cmd = new OleDbCommand("SELECT [Объект] FROM [Объекты] WHERE [ID] = ?", conn, tx);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = oid;
            source = cmd.ExecuteScalar() is { } v and not DBNull ? Convert.ToInt32(v) : null;
        }

        source ??= sourceName is null ? null : FindCatalogRefByName(conn, tx, TextNorm.Normalize(sourceName));
        var result = resultName is null ? null : FindCatalogRefByName(conn, tx, TextNorm.Normalize(resultName));
        if (source is not int s || result is not int t || s == t)
        {
            return;
        }

        if (PairKindTx(conn, tx, s, t) is { } known && known != kind)
        {
            AL.Services.DebugLog.Write($"пара не записана: вид {kind.Column} не совпадает с форматами ({known.Column})");
            return;
        }

        WritePairFactorTx(conn, tx, s, t, kind, value, blockId);
    }

    /// <summary>Записать отложенные коэффициенты в транзакции операции; блок – последний (только что записанный).</summary>
    private void ApplyStagedFactorsTx(OleDbConnection conn, OleDbTransaction tx)
    {
        List<(int? ObjectId, string? Name, string? ResultName, Factor Factor, double Value)> staged;
        lock (_stagedFactors)
        {
            if (_stagedFactors.Count == 0)
            {
                return;
            }

            staged = _stagedFactors.ToList();
            _stagedFactors.Clear();
        }

        int? blockId;
        using (var cmd = new OleDbCommand("SELECT MAX([ID]) FROM [Операционные блоки]", conn, tx))
        {
            blockId = cmd.ExecuteScalar() is { } v and not DBNull ? Convert.ToInt32(v) : null;
        }

        foreach (var (objectId, name, resultName, factor, value) in staged)
        {
            try
            {
            if (factor.IsPair)
            {
                ApplyStagedPairTx(conn, tx, objectId, name, resultName, factor, value, blockId);
                continue;
            }

            var sql = objectId is not null
                ? $"SELECT c.[ID], c.{Q(PriceCatalog.Owner)}, c.{Q(PriceCatalog.Price)}, {Factors.ColumnsSql("c")} "
                  + $"FROM [Объекты] AS o INNER JOIN {Q(PriceCatalog.OwnerTable)} AS c ON o.[Объект] = c.[ID] WHERE o.[ID] = ?"
                : $"SELECT c.[ID], c.{Q(PriceCatalog.Owner)}, c.{Q(PriceCatalog.Price)}, {Factors.ColumnsSql("c")} "
                  + $"FROM {Q(PriceCatalog.OwnerTable)} AS c WHERE Trim(c.{Q(PriceCatalog.Owner)}) = ?";
            int refId;
            string owner;
            decimal? price;
            FactorValues factors;
            using (var cmd = new OleDbCommand(sql, conn, tx))
            {
                if (objectId is not null)
                {
                    cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId.Value;
                }
                else
                {
                    cmd.Parameters.AddWithValue("?", TextNorm.Normalize(name ?? string.Empty));
                }

                using var r = cmd.ExecuteReader();
                if (!r.Read() || r[0] is null or DBNull)
                {
                    continue;   // писать некуда – как прежде (SetObjectFactor/SetNameFactor возвращали false)
                }

                refId = Convert.ToInt32(r[0]);
                owner = r[1] is null or DBNull ? string.Empty : (r[1].ToString() ?? string.Empty).Trim();
                price = r[2] is null or DBNull ? null : Convert.ToDecimal(r[2]);
                factors = FactorValues.Read(r);
            }

            using (var upd = new OleDbCommand(
                       $"UPDATE {Q(PriceCatalog.OwnerTable)} SET {Q(factor.Column)} = ? WHERE [ID] = ?", conn, tx))
            {
                upd.Parameters.Add("?", OleDbType.Double).Value = value;
                upd.Parameters.Add("?", OleDbType.Integer).Value = refId;
                upd.ExecuteNonQuery();
            }

            if (owner.Length == 0)
            {
                continue;
            }

            var when = AL.Services.AppClock.Now;
            when = when.AddTicks(-(when.Ticks % TimeSpan.TicksPerMinute));
            using var ins = new OleDbCommand(
                $"INSERT INTO {Q(PriceCatalog.Archive)} " +
                $"({Q(PriceCatalog.Owner)}, {Q(PriceCatalog.Moment)}, {Q(PriceCatalog.Price)}, " +
                $"{Factors.ColumnsSql()}, {Q(PriceCatalog.Block)}, {Q(Operators.Column)}) VALUES (?, ?, ?, {Factors.PlaceholdersSql()}, ?, ?)", conn, tx);
            ins.Parameters.Add("?", OleDbType.VarWChar).Value = owner;
            ins.Parameters.Add("?", OleDbType.DBTimeStamp).Value = when;
            ins.Parameters.Add("?", OleDbType.Currency).Value = price.HasValue ? price.Value : DBNull.Value;
            factors.With(factor, value).AddParameters(ins);
            ins.Parameters.Add("?", OleDbType.Integer).Value = blockId.HasValue ? blockId.Value : DBNull.Value;
            ins.Parameters.Add("?", OleDbType.Integer).Value = Operators.CurrentValue;
            ins.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                // Как прежде у SetObjectFactor/SetNameFactor: коэффициент не записался – операция от этого не страдает.
                AL.Services.DebugLog.Write($"коэффициент не записан: {ex.Message}");
            }
        }
    }
}

public sealed partial class AccessReferenceRepository
{
    /// <summary>
    /// Ключ субъекта по имени в транзакции: есть – его ключ, нет – заводится (только имя, как прежде заводило окно «Изменить»).
    /// </summary>
    private int SubjectRefTx(OleDbConnection conn, OleDbTransaction tx, string name)
    {
        var n = TextNorm.Normalize(name);
        using (var find = new OleDbCommand("SELECT [ID] FROM [Справочник субъектов] WHERE Trim([Имя]) = ?", conn, tx))
        {
            find.Parameters.AddWithValue("?", n);
            if (find.ExecuteScalar() is { } v and not DBNull)
            {
                return Convert.ToInt32(v);
            }
        }

        using (var ins = new OleDbCommand("INSERT INTO [Справочник субъектов] ([Имя]) VALUES (?)", conn, tx))
        {
            ins.Parameters.AddWithValue("?", n);
            ins.ExecuteNonQuery();
        }

        using var idCmd = new OleDbCommand("SELECT @@IDENTITY", conn, tx);
        return Convert.ToInt32(idCmd.ExecuteScalar());
    }
}
