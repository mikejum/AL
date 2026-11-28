using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// ЕДИНИЦА НАЗВАНИЯ (решения пользователя, 05.10.2026; см. MeasureUnits.NameUnitsTable): после «Добавить» название
/// помнит единицу, которой его добавляли (новая перезаписывает прежнюю); в ней его предлагает «Добавить» и показывают
/// таблицы. Здесь же – валюты денежных названий одним запросом (для таблиц).
/// </summary>
public sealed partial class AccessReferenceRepository
{
    private bool _nameUnitsChecked;

    private void EnsureNameUnitsTable()
    {
        if (_nameUnitsChecked)
        {
            return;
        }

        _nameUnitsChecked = true;
        try
        {
            if (GetTableNames().Any(t => string.Equals(t, MeasureUnits.NameUnitsTable, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            ExecuteDdl($"CREATE TABLE {Q(MeasureUnits.NameUnitsTable)} ("
                       + $"{Q(MeasureUnits.Id)} AUTOINCREMENT PRIMARY KEY, "
                       + $"{Q(MeasureUnits.NameUnitName)} LONG, "
                       + $"{Q(MeasureUnits.NameUnitUnit)} LONG)");
            AL.Services.DebugLog.Write($"таблица заведена: {MeasureUnits.NameUnitsTable}");
        }
        catch
        {
            _nameUnitsChecked = false; // базы ещё нет — попробуем при следующем обращении
        }
    }

    /// <summary>Единицы названий: название (без учёта регистра) → ключ единицы.</summary>
    public IReadOnlyDictionary<string, int> GetNameUnits()
        // Область чтения (07.10.2026): окна читают единицы названий на каждую таблицу.
        => Memo("nameunits", GetNameUnitsCore);

    private IReadOnlyDictionary<string, int> GetNameUnitsCore()
    {
        EnsureNameUnitsTable();
        var map = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"SELECT so.[Название], nu.{Q(MeasureUnits.NameUnitUnit)} FROM {Q(MeasureUnits.NameUnitsTable)} AS nu "
                + $"INNER JOIN [Справочник объектов] AS so ON nu.{Q(MeasureUnits.NameUnitName)} = so.[ID]", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var name = r[0] is null or DBNull ? string.Empty : r[0].ToString()!.Trim();
                if (name.Length > 0 && r[1] is not (null or DBNull))
                {
                    map[name] = Convert.ToInt32(r[1]);
                }
            }
        }
        catch
        {
            // таблицы нет – единиц названий тоже
        }

        return map;
    }

    /// <summary>Запомнить единицу названия (прежняя перезаписывается). Названия нет в «Свойствах объектов» – ничего.</summary>
    public void SetNameUnit(string name, int unitId)
    {
        UnitShow.Invalidate();   // единицы и валюты для показа устарели (см. UnitShow)
        EnsureNameUnitsTable();
        if (FindId("Справочник объектов", "Название", name.Trim()) is not { } found)
        {
            return;
        }

        var catalogId = Convert.ToInt32(found);
        using var conn = OpenConnection();
        using (var del = new OleDbCommand(
                   $"DELETE FROM {Q(MeasureUnits.NameUnitsTable)} WHERE {Q(MeasureUnits.NameUnitName)} = ?", conn))
        {
            del.Parameters.Add("?", OleDbType.Integer).Value = catalogId;
            del.ExecuteNonQuery();
        }

        using var ins = new OleDbCommand(
            $"INSERT INTO {Q(MeasureUnits.NameUnitsTable)} ({Q(MeasureUnits.NameUnitName)}, {Q(MeasureUnits.NameUnitUnit)}) VALUES (?, ?)", conn);
        ins.Parameters.Add("?", OleDbType.Integer).Value = catalogId;
        ins.Parameters.Add("?", OleDbType.Integer).Value = unitId;
        ins.ExecuteNonQuery();
    }

    /// <summary>Удалённая единица названиям больше не единица (они вернутся к текущей единице формата).</summary>
    private void ForgetNameUnit(OleDbConnection conn, int unitId)
    {
        EnsureNameUnitsTable();
        try
        {
            using var del = new OleDbCommand(
                $"DELETE FROM {Q(MeasureUnits.NameUnitsTable)} WHERE {Q(MeasureUnits.NameUnitUnit)} = ?", conn);
            del.Parameters.Add("?", OleDbType.Integer).Value = unitId;
            del.ExecuteNonQuery();
        }
        catch
        {
            // таблицы нет – забывать нечего
        }
    }

    /// <summary>
    /// Валюты денежных названий: название (без учёта регистра) → валюта. С вливания master (05.10.2026) «Валюта» – столбец
    /// самого «Справочника объектов» (ReadCurrencyByName), допсправочника при «Названии» больше нет.
    /// </summary>
    public IReadOnlyDictionary<string, string> GetObjectCurrencies()
        => Memo("objectcurrencies", GetObjectCurrenciesCore);

    private IReadOnlyDictionary<string, string> GetObjectCurrenciesCore()
    {
        try
        {
            using var conn = OpenConnection();
            return ReadCurrencyByName(conn);
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.CurrentCultureIgnoreCase);
        }
    }
}
