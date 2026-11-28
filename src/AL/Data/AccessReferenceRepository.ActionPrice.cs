using System.Data.OleDb;

namespace AL.Data;

public sealed partial class AccessReferenceRepository
{
    private readonly Dictionary<string, (decimal? Price, string? Currency, DateTime Moment, bool WritePrice)> _actionPrices
        = new(StringComparer.CurrentCultureIgnoreCase);

    public void StageActionPrice(string name, decimal? price, string? currency, DateTime moment, bool writePrice = true)
        => _actionPrices[TextNorm.Normalize(name)] = (price, currency, moment, writePrice);

    public IReadOnlyDictionary<string, decimal?> ActionPrices()
        => _actionPrices.ToDictionary(p => p.Key, p => p.Value.Price, StringComparer.CurrentCultureIgnoreCase);

    private void WriteActionPricesTx(OleDbConnection conn, OleDbTransaction tx)
    {
        foreach (var (name, entry) in _actionPrices)
        {
            using var read = new OleDbCommand("SELECT [ID], [Цена] FROM [Справочник объектов] WHERE Trim([Название]) = ?", conn, tx);
            read.Parameters.AddWithValue("?", name);
            int id;
            decimal? current;
            using (var r = read.ExecuteReader())
            {
                if (!r.Read()) throw new InvalidOperationException($"Не найден объект «{name}» для записи цены.");
                id = Convert.ToInt32(r[0]);
                current = r[1] is DBNull ? null : Convert.ToDecimal(r[1]);
            }
            if (!string.IsNullOrWhiteSpace(entry.Currency))
            {
                using var update = new OleDbCommand("UPDATE [Справочник объектов] SET [Валюта] = ? WHERE [ID] = ?", conn, tx);
                update.Parameters.AddWithValue("?", entry.Currency);
                update.Parameters.AddWithValue("?", id);
                update.ExecuteNonQuery();
                UnitShow.Invalidate();
            }
            if (entry.WritePrice && entry.Price is decimal price && current != Math.Round(price, 4, MidpointRounding.AwayFromZero))
                WriteNamePriceTx(conn, tx, id, price, entry.Moment);
        }
    }
}
