using System;
using System.Collections.Generic;
using System.Linq;
using AL.Data;
using AL.Services;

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

        decimal Mag(MergeObjectInfo o) => item.TypeField switch
        {
            0 => o.Quantity ?? 0,
            1 => (decimal)(o.Mass ?? 0d),
            _ => o.Sum ?? 0m
        };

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
                    var ours = other.Quantity is > 0 ? 0 : other.Mass is > 0d ? 1 : 2;
                    measureHint = Lang.F("«{0}» – у вас это {1} объект, а в документе указано {2}",
                        name, KindWord(ours), MeasureWord(item.TypeField));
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
            parts.Add(new MergePartInput(o.Id, whole,
                item.TypeField == 0 ? (int?)decimal.ToInt32(taken) : null,
                item.TypeField == 1 ? (double?)(double)taken : null,
                item.TypeField == 2 ? (decimal?)taken : null));
            left -= taken;
        }

        return true;
    }

    private static string KindWord(int typeField) => typeField switch { 0 => "штучный", 1 => "весовой", _ => "денежный" };

    private static string MeasureWord(int typeField) => typeField switch { 0 => "количество", 1 => "масса", _ => "номинал" };

    /// <summary>Величина словами: масса — до четырёх знаков, прочее — до двух.</summary>
    public static string Format(decimal value, int typeField)
        => value.ToString(typeField == 1 ? "0.####" : "0.##", System.Globalization.CultureInfo.CurrentCulture);
}
