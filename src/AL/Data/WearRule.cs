
namespace AL.Data;

/// <summary>
/// Сведения об износе одного объекта для отчёта: срок необязательства (предполагаемое выбытие),
/// вес объекта в среднем по группе и партии (поступление и величина в измерителе объекта);
/// ReservedFrom – момент НАЧАЛА резервирования: появление того объекта цепочки целых переходов, что
/// родился в блоке необязательства (резерв, переходя на новый объект – «Изменить», «Рабочее время»,
/// зарплата, – у прежнего стирается, и без этого амортизация прежних промежутков терялась).
/// </summary>
public sealed record WearInfo(DateTime Due, decimal Weight, IReadOnlyList<(DateTime Arrival, decimal Value)> Lots,
    DateTime? ReservedFrom = null,
    // СЧИТАТЬ НЕ РАНЬШЕ (08.10.2026): объект продолжает прежнюю версию, которая в отчёте учтена сама (переход «Изменить»/
    // «Рабочее время», см. WithReservedPredecessors), – его амортизация идёт только с его появления, без двойного счёта.
    DateTime? CountFrom = null);

/// <summary>
/// ИЗНОС (решения пользователя, 01.10.2026) – числовое поле «Остатков и оборотов»:
/// • считается только у ФАКТИЧЕСКИХ объектов, зарезервированных НЕОБЯЗАТЕЛЬСТВОМ (будущее
///   «Удалить»); прочие – крестик;
/// • износ партии на момент остатка = P1 / (P1 + P2): P1 – от поступления партии до момента,
///   P2 – от момента до срока необязательства. Срок прошёл – 100 %, больше не бывает;
/// • только для остатков: в оборотах он бессмыслен – крестик;
/// • у кучи и группы – СРЕДНЕЕ: партии весят своей величиной (в измерителе объекта: штуки, масса, номинал,
///   объём, длина, площадь), объекты в группе – количеством у штучного и единицей у прочих (вариант «а»);
///   усреднённое значение помечается тильдой, если усреднялись РАЗНЫЕ значения (совпавшие
///   случайно – без тильды).
/// Момент поступления – из партий («Фифо», поле «Создан»): «Дата создания» самого
/// зарезервированного объекта – момент резервирования (резерв ставится авто-изменением).
///
/// СТОИМОСТЬ С УЧЁТОМ ИЗНОСА (решение пользователя, 01.10.2026): стоимость объекта (с трудом, если
/// отмечено) × (1 − износ объекта) – в остатках на момент остатка, в приходе на момент прихода, в
/// расходе на момент выбытия. АМОРТИЗАЦИЯ – (износ на конец − износ на начало промежутка) × стоимость
/// без износа, только в оборотах (у раздельных – в расходе), по группе – сумма.
/// </summary>
public static class WearRule
{
    /// <summary>Служебный столбец данных отчёта со сведениями <see cref="WearInfo"/>.</summary>
    public const string Column = "__wear";

    /// <summary>Знаков после запятой в проценте – и в показе, и в сравнении «совпали ли».</summary>
    public const int Digits = 1;

    /// <summary>Износ партии (доля 0…1) на момент <paramref name="at"/>.</summary>
    public static double Of(DateTime arrival, DateTime due, DateTime at)
    {
        if (at >= due)
        {
            return 1d;
        }

        if (at <= arrival)
        {
            return 0d;
        }

        var total = (due - arrival).TotalSeconds;
        return total <= 0d ? 1d : Math.Clamp((at - arrival).TotalSeconds / total, 0d, 1d);
    }

    /// <summary>Износ ОДНОГО объекта (доля 0…1) на момент: среднее по партиям, весом – величина партии.</summary>
    public static double OfObject(WearInfo o, DateTime at)
    {
        var lots = o.Lots.Count > 0 ? o.Lots : new[] { (at, 1m) };
        var equal = lots.All(l => l.Value <= 0m);
        double s = 0d, w = 0d;
        foreach (var (arrival, value) in lots)
        {
            var lw = equal ? 1d : (double)Math.Max(value, 0m);
            s += Of(arrival, o.Due, at) * lw;
            w += lw;
        }

        return w > 0d ? s / w : 0d;
    }

    /// <summary>
    /// Средний износ набора объектов на момент, в процентах, и признак приблизительности.
    /// null – считать не по чему (ни одного объекта со сведениями): тогда в ячейке крестик.
    /// </summary>
    public static (decimal Percent, bool Approx)? Average(IEnumerable<WearInfo> objects, DateTime at)
    {
        double sum = 0d, weight = 0d;
        var distinct = new HashSet<decimal>();
        var any = false;
        foreach (var o in objects)
        {
            any = true;
            var lots = o.Lots.Count > 0 ? o.Lots : new[] { (at, 1m) };
            // Партии без величины (не должно быть) весят поровну – иначе делить было бы не на что.
            var equal = lots.All(l => l.Value <= 0m);
            double s = 0d, w = 0d;
            foreach (var (arrival, value) in lots)
            {
                var lw = equal ? 1d : (double)Math.Max(value, 0m);
                if (lw == 0d)
                {
                    continue;
                }

                var x = Of(arrival, o.Due, at);
                distinct.Add(Round(x));
                s += x * lw;
                w += lw;
            }

            var ow = (double)(o.Weight > 0m ? o.Weight : 1m);
            if (w > 0d)
            {
                sum += s / w * ow;
                weight += ow;
            }
        }

        if (!any || weight <= 0d)
        {
            return null;
        }

        return (Round(sum / weight), distinct.Count > 1);
    }

    private static decimal Round(double share)
        => Math.Round((decimal)share * 100m, Digits, MidpointRounding.AwayFromZero);
}
