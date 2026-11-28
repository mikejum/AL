using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// «ВАЛЮТА» – СТОЛБЕЦ САМОГО «СПРАВОЧНИКА ОБЪЕКТОВ» (решение пользователя, 05.10.2026; тест 154).
/// Прежде она жила столбцом допсправочника «Названия» (зависимой ветви «Названия»), и денежным
/// считалось всякое название, заведённое в том допсправочнике. Теперь – обычное поле верхнего
/// уровня, прямо над «Ценой»; денежное название – с непустой «Валютой».
///
/// Эталон столбец несёт (копия <c>base.accdb.20261005-before-currency-column.bak</c>); базам,
/// начатым раньше, он заводится при первом обращении, а значения ПЕРЕНОСЯТСЯ из прежнего столбца
/// допсправочника (данные не теряются), после чего прежний столбец удаляется, а опустевший
/// допсправочник «Названия» (без иных полей) – вместе со своей записью реестра.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    private static string CurText(object? v)
        => v is null or DBNull ? string.Empty : (v.ToString() ?? string.Empty).Trim();

    /// <summary>
    /// ВАЛЮТЫ НАЗВАНИЙ: название → валюта (только непустые), одним чтением справочника объектов.
    /// Ошибку не глотаем – решают вызывающие (одни молчат, другие обязаны отличать «нет» от «не
    /// прочиталось»).
    /// </summary>
    private Dictionary<string, string> ReadCurrencyByName(OleDbConnection conn, OleDbTransaction? tx = null)
        // Вне транзакции в области чтения – раз (07.10.2026); на выдачу копия: вызывающие вправе её менять.
        => tx is null
            ? new Dictionary<string, string>(Memo("currencybyname", () => ReadCurrencyByNameCore(conn, null)),
                StringComparer.CurrentCultureIgnoreCase)
            : ReadCurrencyByNameCore(conn, tx);

    private static Dictionary<string, string> ReadCurrencyByNameCore(OleDbConnection conn, OleDbTransaction? tx)
    {
        var map = new Dictionary<string, string>(StringComparer.CurrentCultureIgnoreCase);
        using var cmd = new OleDbCommand(
            $"SELECT {Q(PriceCatalog.Owner)}, {Q(PriceCatalog.Currency)} FROM {Q(PriceCatalog.OwnerTable)} "
                + $"WHERE {Q(PriceCatalog.Currency)} IS NOT NULL AND {Q(PriceCatalog.Currency)} <> ''", conn, tx);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var name = CurText(r[0]);
            var currency = CurText(r[1]);
            if (name.Length > 0 && currency.Length > 0)
            {
                map[name] = currency;
            }
        }

        return map;
    }

    /// <inheritdoc />
    public (IReadOnlyList<string> WithObjects, IReadOnlyList<string> WithoutObjects) GetCurrencyNames(string currency)
    {
        var with = new List<string>();
        var without = new List<string>();
        foreach (var (id, name, hasObjects) in CurrencyNames(currency))
        {
            (hasObjects ? with : without).Add(name);
        }

        return (with, without);
    }

    /// <inheritdoc />
    public void DeleteCurrency(string currency)
    {
        UnitShow.Invalidate();   // единицы и валюты для показа устарели (см. UnitShow)
        var c = TextNorm.Normalize(currency);
        if (c.Length == 0)
        {
            return;
        }

        var names = CurrencyNames(c);
        if (names.Any(n => n.HasObjects))
        {
            throw new InvalidOperationException(
                $"Валюту «{c}» удалить нельзя: с ней в базе записаны объекты ("
                + string.Join(", ", names.Where(n => n.HasObjects).Select(n => $"«{n.Name}»")) + ").");
        }

        using (var conn = OpenConnection())
        {
            foreach (var (id, _, _) in names)
            {
                using var cmd = new OleDbCommand(
                    $"UPDATE {Q(PriceCatalog.OwnerTable)} SET {Q(PriceCatalog.Currency)} = NULL WHERE [ID] = ?", conn);
                cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
                cmd.ExecuteNonQuery();
            }
        }

        DeleteFieldDictionaryValue(PriceCatalog.Currency, c);
        DeleteCurrencyUnits(c);
    }

    /// <summary>Записи «Свойств объектов» с этой валютой и есть ли у них объекты (любые строки «Объектов»).</summary>
    private List<(int Id, string Name, bool HasObjects)> CurrencyNames(string currency)
    {
        var c = TextNorm.Normalize(currency);
        var list = new List<(int Id, string Name, bool HasObjects)>();
        if (c.Length == 0)
        {
            return list;
        }

        using var conn = OpenConnection();
        var found = new List<(int Id, string Name)>();
        using (var cmd = new OleDbCommand(
                   $"SELECT [ID], {Q(PriceCatalog.Owner)}, {Q(PriceCatalog.Currency)} FROM {Q(PriceCatalog.OwnerTable)} "
                   + $"WHERE {Q(PriceCatalog.Currency)} IS NOT NULL", conn))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                if (string.Equals(TextNorm.Normalize(CurText(r[2])), c, StringComparison.CurrentCultureIgnoreCase))
                {
                    found.Add((Convert.ToInt32(r[0]), CurText(r[1])));
                }
            }
        }

        foreach (var (id, name) in found)
        {
            using var cnt = new OleDbCommand("SELECT COUNT(*) FROM [Объекты] WHERE [Объект] = ?", conn);
            cnt.Parameters.Add("?", OleDbType.Integer).Value = id;
            list.Add((id, name, Convert.ToInt32(cnt.ExecuteScalar()) > 0));
        }

        return list;
    }

    /// <inheritdoc />
    public void SetObjectCurrency(string name, string? currency)
    {
        UnitShow.Invalidate();   // единицы и валюты для показа устарели (см. UnitShow)
        var target = TextNorm.Normalize(name ?? string.Empty);
        if (target.Length == 0)
        {
            return;
        }

        var value = TextNorm.Normalize(currency ?? string.Empty);
        using var conn = OpenConnection();
        int? id = null;
        using (var cmd = new OleDbCommand(
                   $"SELECT [ID], {Q(PriceCatalog.Owner)} FROM {Q(PriceCatalog.OwnerTable)}", conn))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                if (string.Equals(CurText(r[1]), target, StringComparison.CurrentCultureIgnoreCase))
                {
                    id = Convert.ToInt32(r[0]);
                    break;
                }
            }
        }

        if (id is null)
        {
            using var ins = new OleDbCommand(
                $"INSERT INTO {Q(PriceCatalog.OwnerTable)} ({Q(PriceCatalog.Owner)}, {Q(PriceCatalog.Currency)}) VALUES (?, ?)", conn);
            ins.Parameters.Add("?", OleDbType.LongVarWChar).Value = target;
            ins.Parameters.Add("?", OleDbType.VarWChar).Value = value.Length == 0 ? DBNull.Value : value;
            ins.ExecuteNonQuery();
        }
        else
        {
            using var up = new OleDbCommand(
                $"UPDATE {Q(PriceCatalog.OwnerTable)} SET {Q(PriceCatalog.Currency)} = ? WHERE [ID] = ?", conn);
            up.Parameters.Add("?", OleDbType.VarWChar).Value = value.Length == 0 ? DBNull.Value : value;
            up.Parameters.Add("?", OleDbType.Integer).Value = id.Value;
            up.ExecuteNonQuery();
        }

        if (value.Length > 0)
        {
            AddCurrencyToDictionary(value);
        }
    }
}
