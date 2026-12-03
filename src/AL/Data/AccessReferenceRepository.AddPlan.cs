using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// «ДОБАВИТЬ» – ВСЕ ЗАПИСИ ДЕЙСТВИЯ ОДНОЙ ТРАНЗАКЦИЕЙ (решение пользователя, 08.10.2026). Прежде окно заводило новые
/// названия справочника отдельной записью до основной транзакции; отказ сверки в ней (например, субъектный формат – «заводится
/// только в «Свойствах субъектов»») откатывал объекты, а название оставалось – и потом мешало завести субъекта с тем же именем.
/// Теперь названия, правка их свойств, валюта и единица названия пишутся внутри AddObjectsWithMerge.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    private sealed record AddTwin(int Id, Amounts Amounts, Labor Work);

    private static string AddTwinDateSql(bool isFuture) => isFuture
        ? "AND [Дата создания] = ? AND ([Контрагент] IS NULL OR [Контрагент] = 0) "
        : "AND [Дата создания] <= ? ";

    private Dictionary<int, (string Place, AddTwin? Twin)> ReadAddTwins(
        OleDbConnection conn, OleDbTransaction tx, int subject, DateTime operationDate,
        IEnumerable<(int Ref, DateTime Date)> rows, IReadOnlyDictionary<int, string>? catalogNames)
    {
        var memory = MemoryOf(tx);
        string ExpectedPlace(int objRef)
        {
            if (memory.PlaceBaseline is null)
            {
                return string.Empty;
            }

            // До порога пакетного чтения справочника проверяем основное место операции.
            // Если фактическое место отличается, поиск по строке повторится с точным местом.
            return catalogNames is not null && catalogNames.TryGetValue(objRef, out var name)
                ? memory.StagedPlaces.GetValueOrDefault(name, memory.DefaultPlace)
                : memory.DefaultPlace;
        }

        var result = new Dictionary<int, (string Place, AddTwin? Twin)>();
        var groups = rows.GroupBy(row => row.Ref)
            .Where(group => group.Key > 0 && group.Count() == 1
                && (catalogNames is null || catalogNames.ContainsKey(group.Key)))
            .Select(group => group.Single())
            .GroupBy(row => (row.Date, Place: ExpectedPlace(row.Ref)));

        foreach (var group in groups)
        {
            var (date, place) = group.Key;
            var future = date > operationDate;
            foreach (var chunk in group.Select(row => row.Ref).Chunk(BatchChunk))
            {
                if (chunk.Length < 2)
                {
                    continue;
                }

                using var cmd = new OleDbCommand(
                    $"SELECT [Объект], [ID], {Measures.ColumnsSql()}, {Labor.ColumnsSql()} FROM [Объекты] "
                    + "WHERE [Субъект] = ? AND [Дата выбытия] IS NULL "
                    + AddTwinDateSql(future)
                    + $"AND [Объект] IN ({string.Join(", ", chunk)}) AND [Плановый] = ? "
                    + SamePlaceSql()
                    + $"AND {NonNegativeMeasuresSql()} AND {ObjectReserve.FreeWhere()} "
                    + "ORDER BY [Дата создания] DESC, [ID] DESC", conn, tx);
                cmd.Parameters.Add("?", OleDbType.Integer).Value = subject;
                cmd.Parameters.Add("?", OleDbType.DBTimeStamp).Value = future ? date : operationDate;
                cmd.Parameters.Add("?", OleDbType.Boolean).Value = future;
                cmd.Parameters.Add("?", OleDbType.VarWChar).Value = place;

                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    var objRef = Convert.ToInt32(reader["Объект"]);
                    if (!result.ContainsKey(objRef))
                    {
                        result.Add(objRef, (place, new AddTwin(Convert.ToInt32(reader["ID"]),
                            Amounts.Read(reader).NullsToZero(), Labor.Read(reader))));
                    }
                }

                foreach (var objRef in chunk)
                {
                    result.TryAdd(objRef, (place, null));
                }
            }
        }

        return result;
    }

    /// <summary>Завести новые названия и поправить свойства существующих; ключи новых – по порядку строк плана.</summary>
    private List<int> WriteCatalogNamesTx(OleDbConnection conn, OleDbTransaction tx, CatalogNames? names)
    {
        var ids = new List<int>();
        if (names is null)
        {
            return ids;
        }

        foreach (var values in names.NewRows)
        {
            var cols = values.Keys.ToList();
            using (var cmd = new OleDbCommand(
                       $"INSERT INTO {Q(ObjectTraits.Table)} ({string.Join(", ", cols.Select(Q))}) VALUES ({string.Join(", ", cols.Select(_ => "?"))})",
                       conn, tx))
            {
                foreach (var c in cols)
                {
                    GuardNonNegative(ObjectTraits.Table, c, values[c]);
                    cmd.Parameters.AddWithValue("?", values[c] ?? DBNull.Value);
                }

                cmd.ExecuteNonQuery();
            }

            using var idCmd = new OleDbCommand("SELECT @@IDENTITY", conn, tx);
            var result = idCmd.ExecuteScalar();
            ids.Add(result is null or DBNull ? 0 : Convert.ToInt32(result));
        }

        // Правка свойств выбранного названия (с согласия пользователя, спрошено окном): название (ключ) не меняется.
        foreach (var (id, values) in names.Updates)
        {
            if (values.Count == 0)
            {
                continue;
            }

            using var cmd = new OleDbCommand(
                $"UPDATE {Q(ObjectTraits.Table)} SET {string.Join(", ", values.Keys.Select(c => $"{Q(c)} = ?"))} WHERE [ID] = ?", conn, tx);
            foreach (var c in values.Keys)
            {
                GuardNonNegative(ObjectTraits.Table, c, values[c]);
                cmd.Parameters.AddWithValue("?", values[c] ?? DBNull.Value);
            }

            cmd.Parameters.AddWithValue("?", id);
            cmd.ExecuteNonQuery();
        }

        if (names.NewRows.Count > 0 || names.Updates.Count > 0)
        {
            UnitShow.Invalidate();
        }

        return ids;
    }

    /// <summary>
    /// Валюта денежного названия (только если её ещё нет – указанная не переписывается) и единица, которой название добавили
    /// (неизменённая не переписывается).
    /// </summary>
    private void WriteAddExtrasTx(OleDbConnection conn, OleDbTransaction tx, AddObjectsExtras? extras,
        IReadOnlyList<(string Table, string Field, string Value)>? dictionaryRows = null, DateTime? priceMoment = null)
    {
        WriteDictionaryValuesTx(conn, tx, dictionaryRows);

        if (extras is null || (extras.Currencies.Count == 0 && extras.NameUnits.Count == 0
                              && (extras.MainCurrencyMoneyNames?.Count ?? 0) == 0))
        {
            return;
        }

        UnitShow.Invalidate();   // единицы и валюты для показа устарели (см. UnitShow)

        int? CatalogId(string name)
        {
            using var cmd = new OleDbCommand($"SELECT [ID] FROM {Q(ObjectTraits.Table)} WHERE Trim([Название]) = ?", conn, tx);
            cmd.Parameters.AddWithValue("?", TextNorm.Normalize(name));
            return cmd.ExecuteScalar() is { } v and not DBNull ? Convert.ToInt32(v) : null;
        }

        foreach (var (name, currency) in extras.Currencies)
        {
            var value = TextNorm.Normalize(currency ?? string.Empty);
            if (value.Length == 0 || CatalogId(name) is not { } id)
            {
                continue;
            }

            using var cmd = new OleDbCommand(
                $"UPDATE {Q(ObjectTraits.Table)} SET {Q(PriceCatalog.Currency)} = ? WHERE [ID] = ? "
                + $"AND ({Q(PriceCatalog.Currency)} IS NULL OR Trim({Q(PriceCatalog.Currency)}) = '')", conn, tx);
            cmd.Parameters.AddWithValue("?", value);
            cmd.Parameters.AddWithValue("?", id);
            cmd.ExecuteNonQuery();
        }

        foreach (var name in extras.MainCurrencyMoneyNames ?? Array.Empty<string>())
        {
            if (CatalogId(name) is not { } id) continue;
            using var read = new OleDbCommand(
                $"SELECT {Q(PriceCatalog.Price)} FROM {Q(PriceCatalog.OwnerTable)} WHERE [ID] = ?", conn, tx);
            read.Parameters.AddWithValue("?", id);
            if (read.ExecuteScalar() is null or DBNull)
                WriteNamePriceTx(conn, tx, id, 1m, priceMoment ?? AL.Services.AppClock.Now);
        }

        // Последнее слово – за последней записью названия.
        var wanted = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var (name, unitId) in extras.NameUnits)
        {
            var n = TextNorm.Normalize(name ?? string.Empty);
            if (n.Length > 0)
            {
                wanted[n] = unitId;
            }
        }

        foreach (var (name, unitId) in wanted)
        {
            if (CatalogId(name) is not { } id)
            {
                continue;
            }

            using (var read = new OleDbCommand(
                       $"SELECT {Q(MeasureUnits.NameUnitUnit)} FROM {Q(MeasureUnits.NameUnitsTable)} WHERE {Q(MeasureUnits.NameUnitName)} = ?", conn, tx))
            {
                read.Parameters.AddWithValue("?", id);
                if (read.ExecuteScalar() is { } cur and not DBNull && Convert.ToInt32(cur) == unitId)
                {
                    continue;   // та же единица – не переписываем
                }
            }

            using (var del = new OleDbCommand(
                       $"DELETE FROM {Q(MeasureUnits.NameUnitsTable)} WHERE {Q(MeasureUnits.NameUnitName)} = ?", conn, tx))
            {
                del.Parameters.AddWithValue("?", id);
                del.ExecuteNonQuery();
            }

            using var ins = new OleDbCommand(
                $"INSERT INTO {Q(MeasureUnits.NameUnitsTable)} ({Q(MeasureUnits.NameUnitName)}, {Q(MeasureUnits.NameUnitUnit)}) VALUES (?, ?)", conn, tx);
            ins.Parameters.AddWithValue("?", id);
            ins.Parameters.AddWithValue("?", unitId);
            ins.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// АВТОНАПОЛНЕНИЕ СЛОВАРЕЙ ПОЛЕЙ – в транзакции действия (решение пользователя, 08.10.2026; прежде – отдельно после записи,
    /// AbsorbIntoFieldDictionary). Значение, которого в словаре ещё нет (сравнение – как прежде, с учётом регистра), дописывается.
    /// </summary>
    private static void WriteDictionaryValuesTx(OleDbConnection conn, OleDbTransaction tx,
        IReadOnlyList<(string Table, string Field, string Value)>? rows)
    {
        if (rows is null || rows.Count == 0)
        {
            return;
        }

        foreach (var group in rows.GroupBy(r => (r.Table, r.Field)))
        {
            var existing = new HashSet<string>(StringComparer.CurrentCulture);
            using (var read = new OleDbCommand($"SELECT {Q(group.Key.Field)} FROM {Q(group.Key.Table)}", conn, tx))
            using (var r = read.ExecuteReader())
            {
                while (r.Read())
                {
                    if (r[0] is not (null or DBNull))
                    {
                        existing.Add((r[0].ToString() ?? string.Empty).Trim());
                    }
                }
            }

            foreach (var value in group.Select(g => g.Value).Distinct(StringComparer.CurrentCulture))
            {
                if (!existing.Add(value))
                {
                    continue;   // уже есть – не дублируем
                }

                using var ins = new OleDbCommand($"INSERT INTO {Q(group.Key.Table)} ({Q(group.Key.Field)}) VALUES (?)", conn, tx);
                ins.Parameters.Add("?", OleDbType.VarWChar).Value = value;
                ins.ExecuteNonQuery();
            }
        }
    }
}
