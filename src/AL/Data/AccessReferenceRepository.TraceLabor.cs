
namespace AL.Data;

/// <summary>
/// «ТРАССИРОВКА» ПО СВЯЗЯМ «ОРУДИЕ – ПРЕДМЕТ» (решения пользователя, 16–17.10.2026; «Модель AL», Ф18.10). Узлы – те же объекты, что при
/// связях «приход – расход»; к вещественным рёбрам добавляются трудовые – пары «орудие → предмет» актов «Начислить труд» (34). Числа
/// узла – записанные Ов и Пв (общие либо прирост в операции, создавшей узел); при «Брать долю…» – их часть, пришедшая от выбранного
/// объекта (раскладка f = H / Пв, снятая 17.10.2026 и возвращённая долей узла 25.10.2026, – AccessReferenceRepository.TraceRootHours.cs).
///   • соседи по акту – по роли узла (орудие – к предметам, предмет – к орудиям) при любом направлении обхода (18.10.2026; прежде вниз –
///     только к орудиям, вверх – только к предметам): направление – хронология, связь – вектор трудовых усилий.
/// Доля соседа по трудовому ребру – такая, чтобы его прирост в акте, взятый в доле, был частью работы, пришедшейся на эту пару.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>
    /// МАТЕРИАЛЬНАЯ СВЯЗЬ С ПЕРЕНОСОМ ТРУДА (решения пользователя, 18.10.2026, вторые; 25.10.2026): связь обходится, если у объекта, на котором
    /// стоит обход (нет – останов: искать нечего), и у предка связи есть Пв (известная нулевая доля – не переходит). ПО ПВ ПРИ ЛЮБОМ ВЕКТОРЕ
    /// (25.10.2026; прежде по стрелкам – по Ов): Ов орудия и Пв предмета – две стороны одного труда, у предмета он сохраняется как Пв и с ним
    /// переходит по связям «приход – расход» (помидор → его кусок → потребление). По стрелкам версии самого выбранного объекта проходятся и по Ов:
    /// у орудия-корня Пв может не быть, его работа – в Ов (против стрелок корень – предмет, у него Пв). Связь без переноса трудовой не считается и в трудовых режимах не обходится.
    /// </summary>
    private bool CarriesLabor(OleDbConnection conn, int currentId, int parentId, double? weight, int rootRef, bool toTools)
    {
        if (weight is double w && w <= 0d)
        {
            return false;
        }

        bool Has(int id)
        {
            var labor = ReadLabor(conn, null, id);
            if (WorkTimeRule.Units(Math.Abs(labor.Consumed)) > 0L)
            {
                return true;
            }

            return !toTools && WorkTimeRule.Units(Math.Abs(labor.Spent)) > 0L && ReadHistoryObject(conn, id)?.ObjRef == rootRef;
        }

        return Has(currentId) && (parentId == currentId || Has(parentId));
    }

    /// <summary>
    /// ОБЪЕКТ-СУБЪЕКТ ТЕКУЩЕГО СУБЪЕКТА (решение пользователя, 17.10.2026; прежде – всякого своего): на нём обход всегда останавливается –
    /// иначе цепочка «потребил – работал – потребил» замкнулась бы.
    /// </summary>
    private static bool IsCurrentSubjectObject(OleDbConnection conn, int objRef, int? currentSubjectId)
    {
        if (currentSubjectId is not int me)
        {
            return false;
        }

        return SubjectOfName(conn, objRef) is int subject && subject == me;
    }

    /// <summary>Субъект названия (поле «Субъект» эталона; null – не субъектное) – раз за область чтения (19.10.2026).</summary>
    private static int? SubjectOfName(OleDbConnection conn, int objRef)
        => ScopeRead("namesubject", objRef.ToString(), null, () =>
        {
            using var cmd = new OleDbCommand(
                $"SELECT [{ObjectTraits.SubjectLink}] FROM [Справочник объектов] WHERE [ID] = {objRef}", conn);
            return cmd.ExecuteScalar() is { } s && s is not DBNull ? Convert.ToInt32(s) : (int?)null;
        });

    /// <summary>
    /// ПРИРОСТ В ОПЕРАЦИИ (решение пользователя, 17.10.2026): Пв и Ов узла минус Пв и Ов его прежней версии в построчной операции, создавшей
    /// узел («Начислить труд», «Изменить», «Отработать» – «Стало» минус «Было» той же строки); у прочих операций – ноль.
    /// </summary>
    private Labor LaborGainOf(OleDbConnection conn, int id, ObjectLinks links)
    {
        if (!OperationLabor.IsRowWise(links.OperationNumber) || links.OperationId <= 0)
        {
            return Labor.Zero;
        }

        var before = PhaseObjectsTx(conn, null, links.OperationId, expense: true);
        var after = PhaseObjectsTx(conn, null, links.OperationId, expense: false);
        var at = after.IndexOf(id);
        return at >= 0 && at < before.Count ? ReadLabor(conn, null, id) - ReadLabor(conn, null, before[at]) : Labor.Zero;
    }

    /// <summary>
    /// ПАРТНЁРЫ ПО АКТУ «НАЧИСЛИТЬ ТРУД» – ПО РОЛИ УЗЛА, А НЕ ПО НАПРАВЛЕНИЮ ОБХОДА (ошибка пользователя, 18.10.2026: «вверх-вниз – хронология,
    /// орудие – предмет – вектор трудовых усилий»; прежде вниз шли только «предмет → орудия», вверх – только «орудие → предметы», и «к каким
    /// предметам прикладывал усилия объект» не находилось ни в какую сторону). Акт – вниз: операция, создавшая узел (узел – версия «Стало»);
    /// вверх: операция, израсходовавшая узел (узел – версия «Было»). Узел – орудие (вырос Ов) – соседи: предметы акта; предмет (вырос Пв) –
    /// орудия акта. Сосед – всегда версия «Стало». Доля: у предметов орудия – прирост Ов орудия ÷ сумма приростов Ов орудий акта; у орудий
    /// предмета – прирост Пв предмета ÷ та же сумма (прирост соседа в этой доле – часы, пришедшиеся на пару).
    /// </summary>
    private List<(int Other, double Coefficient)> LaborPartners(OleDbConnection conn, int id, ObjectLinks links, bool upward, bool toTools)
    {
        var result = new List<(int, double)>();
        int operationId;
        if (upward)
        {
            var used = FindPhaseOperation(conn, id, expense: true);
            if (used.OperationId <= 0 || used.Number != OperationLabor.Operation)
            {
                return result;
            }

            operationId = used.OperationId;
        }
        else
        {
            if (links.OperationNumber != OperationLabor.Operation || links.OperationId <= 0)
            {
                return result;
            }

            operationId = links.OperationId;
        }

        var before = PhaseObjectsTx(conn, null, operationId, expense: true);
        var after = PhaseObjectsTx(conn, null, operationId, expense: false);
        var at = upward ? before.IndexOf(id) : after.IndexOf(id);
        if (at < 0 || at >= before.Count || at >= after.Count)
        {
            return result;
        }

        var gains = new List<Labor>();
        for (var i = 0; i < before.Count && i < after.Count; i++)
        {
            gains.Add(ReadLabor(conn, null, after[i]) - ReadLabor(conn, null, before[i]));
        }

        static bool Grew(double v) => WorkTimeRule.Units(v) > 0L;
        var total = gains.Where(g => Grew(g.Spent)).Sum(g => g.Spent);
        if (total <= 0d)
        {
            return result;
        }

        var own = gains[at];
        for (var i = 0; i < gains.Count; i++)
        {
            if (i == at)
            {
                continue;
            }

            // ВЕКТОР СВЯЗИ (решение пользователя, 18.10.2026): «Орудие – предмет» – только от орудия к предметам, «Предмет – орудие» – только от
            // предмета к орудиям; обратного перехода нет (иначе от станка через «Я сам», работавшего над ним, приходили чужие орудия).
            if (!toTools && Grew(own.Spent) && Grew(gains[i].Consumed))
            {
                result.Add((after[i], own.Spent / total));       // орудие → предмет
            }
            else if (toTools && Grew(own.Consumed) && Grew(gains[i].Spent))
            {
                result.Add((after[i], own.Consumed / total));    // предмет → орудие
            }
        }

        return result;
    }
}
