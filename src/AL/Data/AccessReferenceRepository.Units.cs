using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// ТАБЛИЦА «ЕДИНИЦЫ ИЗМЕРЕНИЯ» (решения пользователя, 04.10.2026; см. MeasureUnits): заводится при первом
/// обращении и наполняется единицами по умолчанию; «Очистить базу» её очищает (11.10.2026) – умолчания заводятся заново.
/// Основная единица каждого измерителя (у номинала – каждой валюты) не удаляется, соотношение у неё – 1.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    private bool _unitsChecked;

    private void EnsureUnitsTable()
    {
        if (_unitsChecked)
        {
            return;
        }

        _unitsChecked = true;
        try
        {
            if (GetTableNames().Any(t => string.Equals(t, MeasureUnits.Table, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            ExecuteDdl($"CREATE TABLE {Q(MeasureUnits.Table)} ("
                       + $"{Q(MeasureUnits.Id)} AUTOINCREMENT PRIMARY KEY, "
                       + $"{Q(MeasureUnits.MeasureCode)} LONG, "
                       + $"{Q(MeasureUnits.Currency)} TEXT(255), "
                       + $"{Q(MeasureUnits.Name)} TEXT({MeasureUnits.NameLength}), "
                       + $"{Q(MeasureUnits.Ratio)} DOUBLE, "
                       + $"{Q(MeasureUnits.IsBase)} YESNO, "
                       + $"{Q(MeasureUnits.IsCurrent)} YESNO)");
            AL.Services.DebugLog.Write($"таблица заведена: {MeasureUnits.Table}");
        }
        catch
        {
            _unitsChecked = false; // базы ещё нет — попробуем при следующем обращении
        }
    }

    /// <summary>
    /// Все единицы измерения. Недостающие основные (новый измеритель, новая валюта) заводятся здесь же
    /// с единицами по умолчанию; основная единица на вкладке всегда есть.
    /// </summary>
    public IReadOnlyList<MeasureUnit> GetMeasureUnits()
        // Область чтения (07.10.2026): единицы читаются тремя соединениями, а окна спрашивают их на каждую таблицу.
        => Memo("measureunits", GetMeasureUnitsCore);

    public IReadOnlyList<MeasureUnit> GetExistingMeasureUnits()
    {
        using var conn = OpenDatabaseFile(ResolvedDbPath);
        return ColumnNamesOf(conn, MeasureUnits.Table).Any() ? ReadUnits(conn, null) : new List<MeasureUnit>();
    }

    private IReadOnlyList<MeasureUnit> GetMeasureUnitsCore()
    {
        EnsureUnitsTable();
        var units = ReadUnits();

        var currencies = new List<string>();
        try
        {
            currencies.AddRange(GetCurrencyDictionary());
        }
        catch
        {
            // словаря валют ещё нет – только основная валюта
        }

        var main = (AL.Services.UserSettings.Current.MainCurrency ?? string.Empty).Trim();
        if (main.Length > 0)
        {
            currencies.Insert(0, main);
        }

        var added = false;
        foreach (var m in Measures.WithTime.Where(m => !m.IsMoney))
        {
            if (!units.Any(u => u.Measure == m && u.IsBase))
            {
                SeedUnits(m, string.Empty, MeasureUnits.Defaults(m));
                added = true;
            }
        }

        // ПОЛЬЗОВАТЕЛЬСКИЕ ИЗМЕРИТЕЛИ (09.10.2026): у каждого числового поля объектов – основная единица, имя поля.
        foreach (var m in GetUserMeasures())
        {
            if (!units.Any(u => u.Measure == m && u.IsBase))
            {
                SeedUnits(m, m.Column, new[] { (m.Field, 1d) });
                added = true;
            }
        }

        foreach (var c in currencies.Select(c => c.Trim()).Where(c => c.Length > 0)
                     .Distinct(StringComparer.CurrentCultureIgnoreCase))
        {
            if (!units.Any(u => u.Measure.IsMoney && SameText(u.Currency, c) && u.IsBase))
            {
                SeedUnits(Measures.Sum, c, MeasureUnits.CurrencyDefaults(c));
                added = true;
            }
        }

        return added ? ReadUnits() : units;
    }

    /// <summary>Добавить единицу (проверки названия и соотношения – у окна; здесь страховка).</summary>
    public int AddMeasureUnit(Measure measure, string currency, string name, double ratio)
    {
        UnitShow.Invalidate();   // единицы и валюты для показа устарели (см. UnitShow)
        EnsureUnitsTable();
        GuardUnit(measure, currency, name, ratio, exceptId: null);
        using var conn = OpenConnection();
        return InsertUnit(conn, measure, currency, name.Trim(), ratio, isBase: false);
    }

    /// <summary>Изменить единицу. У основной соотношение – 1 всегда, у основной единицы валюты – и название.</summary>
    public void UpdateMeasureUnit(int id, string name, double ratio)
    {
        UnitShow.Invalidate();   // единицы и валюты для показа устарели (см. UnitShow)
        EnsureUnitsTable();
        var unit = ReadUnits().FirstOrDefault(u => u.Id == id)
                   ?? throw new InvalidOperationException("Единица измерения не найдена.");
        if (unit.IsBase)
        {
            ratio = 1d;
            if (unit.Measure.IsMoney)
            {
                name = unit.Name;
            }
        }

        GuardUnit(unit.Measure, unit.Currency, name, ratio, exceptId: id);
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand(
            $"UPDATE {Q(MeasureUnits.Table)} SET {Q(MeasureUnits.Name)} = ?, {Q(MeasureUnits.Ratio)} = ? WHERE {Q(MeasureUnits.Id)} = ?", conn);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = name.Trim();
        cmd.Parameters.Add("?", OleDbType.Double).Value = ratio;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
        cmd.ExecuteNonQuery();
    }

    /// <summary>Удалить единицу. Основную – нельзя.</summary>
    public void DeleteMeasureUnit(int id)
    {
        UnitShow.Invalidate();   // единицы и валюты для показа устарели (см. UnitShow)
        EnsureUnitsTable();
        var units = ReadUnits();
        var unit = units.FirstOrDefault(u => u.Id == id);
        if (unit is null)
        {
            return;
        }

        if (unit.IsBase)
        {
            throw new InvalidOperationException("Основную единицу удалить нельзя.");
        }

        using var conn = OpenConnection();
        using (var cmd = new OleDbCommand($"DELETE FROM {Q(MeasureUnits.Table)} WHERE {Q(MeasureUnits.Id)} = ?", conn))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
            cmd.ExecuteNonQuery();
        }

        ForgetNameUnit(conn, id);
    }

    /// <summary>Страховка базы: те же правила, что проверяет окно.</summary>
    private void GuardUnit(Measure measure, string currency, string name, double ratio, int? exceptId)
    {
        var n = (name ?? string.Empty).Trim();
        if (n.Length == 0)
        {
            throw new InvalidOperationException("Не указано название единицы измерения.");
        }

        if (n.Length > MeasureUnits.NameLength)
        {
            throw new InvalidOperationException($"Название единицы измерения длиннее {MeasureUnits.NameLength} знаков.");
        }

        var siblings = ReadUnits().Where(u => u.Measure == measure && SameText(u.Currency, currency)).ToList();
        if (siblings.Any(u => u.Id != exceptId && SameText(u.Name, n)))
        {
            throw new InvalidOperationException($"Единица «{n}» уже есть.");
        }

        var baseName = siblings.FirstOrDefault(u => u.IsBase)?.Name ?? measure.Field;
        if (MeasureUnits.RatioError(measure, ratio, baseName) is { } err)
        {
            throw new InvalidOperationException(err);
        }
    }

    private void SeedUnits(Measure measure, string currency, IReadOnlyList<(string Name, double Ratio)> defaults)
    {
        using var conn = OpenConnection();
        for (var i = 0; i < defaults.Count; i++)
        {
            InsertUnit(conn, measure, currency, defaults[i].Name, defaults[i].Ratio, isBase: i == 0);
        }
    }

    private int InsertUnit(OleDbConnection conn, Measure measure, string currency, string name, double ratio,
        bool isBase)
    {
        using (var cmd = new OleDbCommand(
                   $"INSERT INTO {Q(MeasureUnits.Table)} ({Q(MeasureUnits.MeasureCode)}, {Q(MeasureUnits.Currency)}, " +
                   $"{Q(MeasureUnits.Name)}, {Q(MeasureUnits.Ratio)}, {Q(MeasureUnits.IsBase)}, {Q(MeasureUnits.IsCurrent)}) " +
                   "VALUES (?, ?, ?, ?, ?, ?)", conn))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = measure.Code;
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = currency;
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = name;
            cmd.Parameters.Add("?", OleDbType.Double).Value = ratio;
            cmd.Parameters.Add("?", OleDbType.Boolean).Value = isBase;
            cmd.Parameters.Add("?", OleDbType.Boolean).Value = isBase; // прежний столбец оставлен для совместимости схемы
            cmd.ExecuteNonQuery();
        }

        using var idCmd = new OleDbCommand("SELECT @@IDENTITY", conn);
        return Convert.ToInt32(idCmd.ExecuteScalar());
    }

    private List<MeasureUnit> ReadUnits()
    {
        using var conn = OpenConnection();
        return ReadUnits(conn, null);
    }

    private static List<MeasureUnit> ReadUnits(OleDbConnection conn, OleDbTransaction? tx)
    {
        var list = new List<MeasureUnit>();
        using var cmd = new OleDbCommand(
            $"SELECT {Q(MeasureUnits.Id)}, {Q(MeasureUnits.MeasureCode)}, {Q(MeasureUnits.Currency)}, {Q(MeasureUnits.Name)}, " +
            $"{Q(MeasureUnits.Ratio)}, {Q(MeasureUnits.IsBase)} FROM {Q(MeasureUnits.Table)}", conn, tx);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (r[1] is null or DBNull)
            {
                continue;
            }

            // Пользовательский измеритель (09.10.2026) – по ключу поля в столбце «Валюта».
            var code = Convert.ToInt32(r[1]);
            var m = code == Measures.UserCode && r[2] is not (null or DBNull) && r[2].ToString()!.Trim() is { Length: > 0 } key
                ? Measures.UserOf(key)
                : Measures.WithTime.FirstOrDefault(x => x.Code == code);
            if (m is null)
            {
                continue;
            }

            list.Add(new MeasureUnit(
                Convert.ToInt32(r[0]), m,
                r[2] is null or DBNull ? string.Empty : r[2].ToString()!.Trim(),
                r[3] is null or DBNull ? string.Empty : r[3].ToString()!.Trim(),
                r[4] is null or DBNull ? 1d : Convert.ToDouble(r[4]),
                r[5] is bool b && b));
        }

        return list;
    }

    /// <summary>
    /// ВАЛЮТА ДЕНЕЖНОГО НАЗВАНИЯ (у номинала единицы свои у каждой валюты) – столбец «Валюта» «Справочника объектов» (с
    /// вливания master, 05.10.2026; прежде – допсправочник при «Названии»). null – валюта не указана или не прочиталась.
    /// </summary>
    public string? CurrencyOfObjectName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        try
        {
            using var conn = OpenConnection();
            return ReadCurrencyByName(conn).TryGetValue(name.Trim(), out var c) ? c : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// ВАЛЮТУ УДАЛИЛИ ИЗ СЛОВАРЯ (решение пользователя, 06.10.2026) – её единицы уходят вместе с ней, иначе в «Единицах
    /// измерения» оставался ярлык валюты, которой нет. Основная валюта (параметр) заводит свои единицы заново сама.
    /// </summary>
    public void DeleteCurrencyUnits(string currency)
    {
        UnitShow.Invalidate();   // единицы и валюты для показа устарели (см. UnitShow)
        var c = TextNorm.Normalize(currency);
        if (c.Length == 0)
        {
            return;
        }

        EnsureUnitsTable();
        EnsureNameUnitsTable();
        var ids = ReadUnits().Where(u => u.Measure.IsMoney && SameText(u.Currency, c)).Select(u => u.Id).ToList();
        using var conn = OpenConnection();
        foreach (var id in ids)
        {
            ForgetNameUnit(conn, id);
            using var del = new OleDbCommand($"DELETE FROM {Q(MeasureUnits.Table)} WHERE {Q(MeasureUnits.Id)} = ?", conn);
            del.Parameters.Add("?", OleDbType.Integer).Value = id;
            del.ExecuteNonQuery();
        }
    }

    private static bool SameText(string? a, string? b)
        => string.Equals((a ?? string.Empty).Trim(), (b ?? string.Empty).Trim(), StringComparison.CurrentCultureIgnoreCase);
}
