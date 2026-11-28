using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// ЦЕНА НОВОГО НАЗВАНИЯ (решения пользователя, 01.10.2026): при «Принудительном расчёте трудовой стоимости»
/// после действия, заведшего в «Справочнике объектов» новое название, Система предлагает указать ему
/// цену – если её не записала сама (правила WriteOperationPrices). Здесь – чтение таких названий и
/// запись цены; окно – NewNamePriceNotice.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    public int MaxCatalogId()
    {
        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand($"SELECT MAX([ID]) FROM {Q(PriceCatalog.OwnerTable)}", conn);
            return cmd.ExecuteScalar() is { } v and not DBNull ? Convert.ToInt32(v) : 0;
        }
        catch
        {
            return -1;
        }
    }

    public IReadOnlyList<UnpricedName> UnpricedNamesAfter(int afterCatalogId)
    {
        var result = new List<UnpricedName>();
        using var conn = OpenConnection();
        var fresh = new List<(int Id, string Name)>();
        using (var cmd = new OleDbCommand(
                   $"SELECT [ID], {Q(PriceCatalog.Owner)} FROM {Q(PriceCatalog.OwnerTable)} "
                   + $"WHERE [ID] > ? AND {Q(PriceCatalog.Price)} IS NULL ORDER BY [ID]", conn))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = afterCatalogId;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var name = (r[1]?.ToString() ?? string.Empty).Trim();
                if (name.Length > 0)
                {
                    fresh.Add((Convert.ToInt32(r[0]), name));
                }
            }
        }

        if (fresh.Count == 0)
        {
            return result;
        }

        // ДЕНЬГИ НЕ СПРАШИВАЕМ: их «цена» – курс, он задаётся в допсправочнике «Валюта».
        var money = new HashSet<string>(GetCurrencyObjectNames(), StringComparer.CurrentCultureIgnoreCase);
        foreach (var (id, name) in fresh)
        {
            if (money.Contains(name) || ReadTraits(conn, null, id).Format is 3 or ObjectTraits.SubjectFormat)
            {
                continue;
            }

            // Объект названия – САМЫЙ ПЕРВЫЙ: его появление и есть момент цены. Объектов нет – название
            // завели, но действие не записали (окно закрыли): спрашивать не о чем.
            using var cmd = new OleDbCommand(
                "SELECT TOP 1 o.[Дата создания], o.[Плановый], b.[Дата регистрации] "
                + "FROM ((([Объекты] AS o INNER JOIN [Группы] AS g ON g.[Объект] = o.[ID]) "
                + "INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) INNER JOIN [Операции] AS op ON f.[Операция] = op.[ID]) "
                + "INNER JOIN [Операционные блоки] AS b ON op.[Блок] = b.[ID] "
                + "WHERE o.[Объект] = ? AND f.[Расход] = False ORDER BY o.[ID]", conn);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                continue;
            }

            var planned = r[1] is not (null or DBNull) && Convert.ToBoolean(r[1]);
            // Момент операции; у плановой – момент регистрации (срок ещё не наступил).
            var moment = planned && r[2] is DateTime reg ? reg
                : r[0] is DateTime created ? created
                : AL.Services.AppClock.Now;
            result.Add(new UnpricedName(id, name, moment));
        }

        return result;
    }

    public void SetNamePrice(int catalogId, decimal price, DateTime moment)
    {
        EnsureFactorColumns();
        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            WriteNamePriceTx(conn, tx, catalogId, price, moment);   // общий с ценой в транзакции действия (09.10.2026)
            CommitTx(conn, tx);
        }
        catch
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw;
        }
    }
}
