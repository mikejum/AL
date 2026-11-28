using AL.Data;

namespace AL.Services.Exchange;

/// <summary>
/// НАЙТИ ВПИСАННОЕ (ИЛИ ПРИСЛАННОЕ) В НАЛИЧИИ у владельца и собрать части операции. Одноимённых
/// объектов бывает несколько — берём целиком от большего к меньшему, остаток — частью; не
/// хватает в сумме — отказ, а сколько есть, возвращается вызывающему для сообщения.
///
/// Общее для окна ввода по названиям и для исполнения сделок по документам: и там, и там объект
/// назван словами, а находится в учёте лишь при записи.
/// </summary>
public static class StockParts
{
    /// <summary>
    /// true — частей хватило, они дописаны в <paramref name="parts"/>; false — нет вовсе или не
    /// хватает, <paramref name="available"/> говорит, сколько есть (0 — нет вовсе).
    /// </summary>
    public static bool TryResolve(IReferenceRepository repo, int ownerId, PlannedExchangeItem item,
        List<MergePartInput> parts, out decimal available)
        => TryResolve(repo, ownerId, item, parts, out available, out _);

    /// <summary>
    /// То же, с подсказкой: <paramref name="measureHint"/> заполнена, когда объект под этим
    /// названием в наличии ЕСТЬ, но с ДРУГИМ измерителем (у нас весовой, а просят штуки) —
    /// «нет в наличии» тут было бы неправдой (замечено пользователем).
    /// </summary>
    public static bool TryResolve(IReferenceRepository repo, int ownerId, PlannedExchangeItem item,
        List<MergePartInput> parts, out decimal available, out string? measureHint)
    {
        measureHint = null;
        var name = item.Name.Trim();
        var measure = item.Measure;

        decimal Mag(MergeObjectInfo o) => o.Amounts.Value(measure);

        var ids = repo.FindCurrentObjectsByName(ownerId, name);
        var candidates = (ids.Count == 0 ? Array.Empty<MergeObjectInfo>() : repo.GetObjectsInfo(ids))
            .Where(o => o.Available && !o.Planned && Mag(o) > 0m)
            .OrderByDescending(Mag)
            .ToList();

        available = candidates.Sum(Mag);
        if (available < item.Magnitude)
        {
            if (candidates.Count == 0)
            {
                var other = (ids.Count == 0 ? Array.Empty<MergeObjectInfo>() : repo.GetObjectsInfo(ids))
                    .FirstOrDefault(o => o.Available && !o.Planned);
                if (other is not null)
                {
                    // Наш измеритель — первый показатель больше нуля; пусто — денежный (как прежде).
                    var ours = Measures.All.FirstOrDefault(m => other.Amounts.Value(m) > 0m) ?? Measures.Sum;
                    measureHint = Lang.F("«{0}» – у вас это {1} объект, а в документе указано {2}",
                        name, KindWord(ours.Code), MeasureWord(item.TypeField));
                }
            }

            return false;
        }

        var left = item.Magnitude;
        foreach (var o in candidates)
        {
            if (left <= 0m)
            {
                break;
            }

            var m = Mag(o);
            var whole = m <= left;
            var taken = whole ? m : left;
            parts.Add(MergePartInput.Of(o.Id, whole, Amounts.Single(measure, taken)));
            left -= taken;
        }

        return true;
    }

    private static string KindWord(int typeField) => Measures.ByCode(typeField).Word;

    private static string MeasureWord(int typeField) => Measures.ByCode(typeField).Field.ToLowerInvariant();

    /// <summary>Величина словами: до хранимой точности измерителя (масса — четыре знака, прочее — два).</summary>
    public static string Format(decimal value, int typeField)
    {
        var m = Measures.ByCode(typeField);
        var format = m.Decimals <= 2 ? "0.##" : "0." + new string('#', m.Decimals);
        return value.ToString(format, System.Globalization.CultureInfo.CurrentCulture);
    }
}
