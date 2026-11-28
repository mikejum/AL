using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// ЧАСТЬ СМЕШАННОЙ КУЧИ В «ТРАССИРОВКЕ» – ЧЕРЕЗ ПРОМЕЖУТОЧНЫЕ ВЕРСИИ, ПРИ СОЕДИНЕНИИ – ПО ПАРТИЯМ (вариант «В», решение пользователя,
/// 26.10.2026). Классификатор связей ведёт часть смешанной кучи прямо к истокам её партий (точно говорит, какие штуки или килограммы
/// взяты по ФИФО/ЛИФО), но перепрыгивает через все версии кучи после соединения – акты «Начислить труд», «Переместить», «Изменить»
/// над кучей обход не видел («Лимон» пользователя: Пв 2,66, а актов труда в отчёте нет). Теперь в обходе часть идёт к своему
/// непосредственному целому (доля – как у однородной кучи), дальше – по версиям кучи; у соединения (20) доля каждого слагаемого
/// берётся из партий части: сколько её величины пришло от истоков этого слагаемого. Вверх – зеркально: прошли соединение от
/// слагаемого – у части, отделённой от кучи, доля – её партии от истоков этого слагаемого. Пв и Ов делятся по величине, поэтому
/// трудовая раскладка (RootLaborCalculator) идёт тем же путём, но без партий – пропорционально, как труд и записан.
/// Прочие потребители классификатора («Разобрать», «Разложить», сверка связей) – по-прежнему (ObjectLinksOf).
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>Пометка связи части смешанной кучи с её целым (обход «Трассировки»).</summary>
    private const string MixedPartNote = "часть смешанной кучи";

    /// <summary>
    /// Партии части, несомые обходом. Вниз (<see cref="Up"/> = false): величина части от каждого истока (<see cref="Amounts"/>) и доля
    /// части (<see cref="Scale"/>) – у соединения из них доля слагаемого. Вверх: истоки слагаемого, через которое прошли соединение
    /// (<see cref="Origins"/>), и его доля – у части, отделённой от кучи, из них её доля.
    /// </summary>
    private sealed record TraceLots(bool Up, IReadOnlyDictionary<int, double> Amounts, IReadOnlySet<int> Origins, double? Scale, bool SingleUnit = false);

    /// <summary>
    /// Связи для «Трассировки»: как у классификатора, но часть смешанной кучи – к своему целому (доля – по величине, как у
    /// однородной), с пометкой <see cref="MixedPartNote"/>.
    /// Повторные пути используют результат в области чтения: поправка связи тоже читает долю из базы.
    /// </summary>
    private ObjectLinks TraceLinksOf(OleDbConnection conn, int id)
        => ScopeRead("trace-links", id.ToString(), null, () => TraceLinksCore(conn, id));

    private ObjectLinks TraceLinksCore(OleDbConnection conn, int id)
    {
        var links = ObjectLinksOf(conn, id);
        if (links.OperationNumber is not (3 or 4) || links.OperationId <= 0 || links.Links.Count == 0
            || !links.Links.All(l => l.Kind == LinkKind.HeapTerm && l.Note == "по партиям"))
        {
            return links;
        }

        var expense = PhaseObjects(conn, links.OperationId, expense: true);
        if (expense.Count != 1)
        {
            return links;
        }

        var whole = expense[0];
        return links with
        {
            Links = new[] { new ObjectLink(whole, LinkKind.Share, ShareInSource(conn, id, whole, division: true), MixedPartNote) }
        };
    }

    /// <summary>Величина объекта от каждого истока партий за всю жизнь; читается раз за область построения отчёта.</summary>
    private Dictionary<int, double> LotAmountsOf(OleDbConnection conn, int id)
        => ScopeRead("trace-lot-amounts", id.ToString(), null, () => LotsOf(conn, null, id, out _, out _, lifetime: true)
            .Where(l => l.Origin > 0)
            .GroupBy(l => l.Origin)
            .ToDictionary(g => g.Key, g => (double)g.Sum(l => l.Value)));

    /// <summary>Истоки партий объекта и он сам – чьи партии могли прийти через него.</summary>
    private HashSet<int> LotOriginSetOf(OleDbConnection conn, int id)
    {
        var set = LotAmountsOf(conn, id).Keys.ToHashSet();
        set.Add(id);
        return set;
    }

    /// <summary>Величина объекта в измерителе названия (по модулю).</summary>
    private static double LotScaleAmountOf(OleDbConnection conn, int id)
        => ScopeRead("trace-lot-scale", id.ToString(), null, () => Math.Abs((double)MeasureAndValue(conn, null, id).Value));
}
