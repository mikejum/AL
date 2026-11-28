using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// РАЗРЕЗАНИЕ ДЕНЕГ (решение пользователя, 11.10.2026): части денежного объекта – тоже деньги той же валюты и по той же цене
/// (курсу). Прежде новое название части оставалось без валюты (поле «Валюта» в окнах действий не показывается), и Система
/// спрашивала её после записи, а цену не знала вовсе.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>
    /// Частям-деньгам (измеритель – номинал) без своей валюты – валюта исходного, без своей цены – его цена (справочник и «Архив
    /// цен» моментом операции). Часть с другой валютой не трогается.
    /// </summary>
    private void InheritMoneyOfParts(OleDbConnection conn, OleDbTransaction tx, int srcRef,
        IReadOnlyList<(int Ref, Amounts Amounts)> parts, DateTime moment)
    {
        (string Currency, decimal? Price) Read(int id)
        {
            using var cmd = new OleDbCommand(
                $"SELECT {Q(PriceCatalog.Currency)}, {Q(PriceCatalog.Price)} FROM {Q(PriceCatalog.OwnerTable)} WHERE [ID] = {id}", conn, tx);
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                return (string.Empty, null);
            }

            return (TextNorm.Normalize(r[0] is DBNull ? string.Empty : r[0]?.ToString() ?? string.Empty),
                r[1] is null or DBNull ? null : Convert.ToDecimal(r[1]));
        }

        var source = Read(srcRef);
        if (source.Currency.Length == 0)
        {
            return;   // исходный – не деньги
        }

        foreach (var partRef in parts.Where(p => p.Ref != srcRef && p.Amounts.FirstPositiveOrQty().IsMoney)
                     .Select(p => p.Ref).Distinct())
        {
            var part = Read(partRef);
            if (part.Currency.Length == 0)
            {
                using var upd = new OleDbCommand(
                    $"UPDATE {Q(PriceCatalog.OwnerTable)} SET {Q(PriceCatalog.Currency)} = ? WHERE [ID] = {partRef}", conn, tx);
                upd.Parameters.Add("?", OleDbType.VarWChar).Value = source.Currency;
                upd.ExecuteNonQuery();
            }
            else if (!string.Equals(part.Currency, source.Currency, StringComparison.CurrentCultureIgnoreCase))
            {
                continue;   // своя валюта – и курс свой
            }

            if (part.Price is null && source.Price is decimal price)
            {
                WriteNamePriceTx(conn, tx, partRef, price, moment);
            }
        }
    }
}
