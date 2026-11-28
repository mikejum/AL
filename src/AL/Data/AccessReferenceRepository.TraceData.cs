using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// «ТРАССИРОВКА» – ДАННЫЕ ДЛЯ СТРОК ОТЧЁТА (решение пользователя, 12.10.2026: отчёт – список строк, у каждой свой алгоритм
/// сканирования; столбцы общие). Оценка поступлений – по
/// цене названия на момент. Расчёты – те же, что в отчёте «Себестоимость» (Cost.cs), чтобы «Трассировка» его повторяла.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <inheritdoc />
    public IReadOnlyList<decimal?> CostsAtMoments(IReadOnlyList<(int ObjectId, int ObjRef, Amounts? Values, DateTime Moment)> items,
        string? mainCurrency, bool residual = false)
    {
        using var memo = ReadMemo();
        using var conn = OpenConnection();
        var contexts = new Dictionary<DateTime, (Dictionary<int, decimal?> Prices, HashSet<int> CurrencyRefs, HashSet<int> MainRefs)>();
        var result = new List<decimal?>();
        foreach (var (objectId, objRef, values, moment) in items)
        {
            if (!contexts.TryGetValue(moment, out var ctx))
            {
                ctx = LoadPriceContext(conn, moment, mainCurrency, mainCurrency, earliestIfNone: false);
                contexts[moment] = ctx;
            }

            // Доля неизвестна – сумма неизвестна. НОМИНАЛ – ТОЖЕ (ошибка пользователя, 26.10.2026): без него у денежного объекта
            // стоимость выходила нулём, и отчёт по деньгам был пуст; как в «Остатках и оборотах», измеритель – первый ненулевой.
            if (objRef == 0 || values is not { } known)
            {
                result.Add(null);   // доля неизвестна – и стоимость
                continue;
            }

            var amounts = Amounts.Empty;
            foreach (var m in Measures.All)
            {
                if (known[m] is decimal d)
                {
                    if (d != 0m)
                    {
                        amounts = amounts.With(m, d);
                    }
                }
            }

            var (cost, unknown) = CostOf(ctx.CurrencyRefs.Contains(objRef), amounts,
                ctx.Prices.TryGetValue(objRef, out var p) ? p : null, 1m, ctx.MainRefs.Contains(objRef));
            // ОСТАТОЧНАЯ (13.10.2026) – за минусом износа объекта на момент: износ есть лишь у зарезервированного необязательством.
            if (residual && !unknown && WearOfObjectAt(conn, objectId, moment) is double wear)
            {
                cost *= 1m - (decimal)Math.Clamp(wear, 0d, 1d);
            }

            result.Add(unknown ? null : Math.Round(cost, 2, MidpointRounding.AwayFromZero));
        }

        return result;
    }

    /// <summary>Износ объекта на момент (доля 0…1); не зарезервирован необязательством – null.</summary>
    private double? WearOfObjectAt(OleDbConnection conn, int objectId, DateTime moment)
    {
        if (objectId <= 0)
        {
            return null;
        }

        using var cmd = new OleDbCommand($"SELECT {Q(ObjectReserve.Column)} FROM [Объекты] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        var v = cmd.ExecuteScalar();
        if (!ObjectReserve.IsReserved(v))
        {
            return null;
        }

        return WearInfosOf(conn, new[] { new KeyValuePair<int, int>(objectId, ObjectReserve.KeyOf(v)) }).TryGetValue(objectId, out var info)
            ? WearRule.OfObject(info, moment)
            : null;
    }
}
