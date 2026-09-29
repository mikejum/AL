using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.Linq;

namespace AL.Data;

/// <summary>
/// ПАРТИИ ЧИСЛОВЫХ ОБЪЕКТОВ — таблица «Фифо» (см. Lots): что и когда сложилось в кучу, и по
/// какому порядку из неё берут. Все методы работают внутри чужой транзакции: партии — часть
/// той же записи, что и операция.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    private bool _lotsChecked;

    /// <summary>Завести таблицу «Фифо» при первом обращении (как реестр словарей, см. CLAUDE.md).</summary>
    private void EnsureLotsTable()
    {
        if (_lotsChecked)
        {
            return;
        }

        _lotsChecked = true;
        try
        {
            var tables = GetTableNames();
            if (tables.Any(t => string.Equals(t, Lots.Table, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            ExecuteDdl($"CREATE TABLE {Q(Lots.Table)} ("
                       + $"{Q(Lots.Id)} AUTOINCREMENT PRIMARY KEY, "
                       + $"{Q(Lots.Owner)} LONG, "
                       + $"{Q(Lots.Origin)} LONG, "
                       + $"{Q(Lots.Created)} DATETIME, "
                       + $"{Q(Lots.Quantity)} LONG, "
                       + $"{Q(Lots.Mass)} DOUBLE, "
                       + $"{Q(Lots.Sum)} CURRENCY, "
                       + $"{Q(Lots.Departed)} DATETIME)");
        }
        catch
        {
            _lotsChecked = false; // базы ещё нет — попробуем при следующем обращении
        }
    }

    /// <summary>ЛИФО ли выбран в «Параметрах системы» (иначе ФИФО).</summary>
    private static bool WriteOffLifo
        => string.Equals(AL.Services.UserSettings.Current.WriteOffMethod, Lots.Lifo, StringComparison.OrdinalIgnoreCase);

    /// <summary>Измеритель объекта: 0 — штучный, 1 — весовой, 2 — денежный; и его величина.</summary>
    private static (int Measure, decimal Value, DateTime Created) MeasureAndValue(OleDbConnection conn, OleDbTransaction? tx, int objectId)
    {
        int qty, objRef;
        double mass;
        decimal sum;
        DateTime created;
        using (var cmd = new OleDbCommand(
            "SELECT [Количество], [Масса], [Сумма], [Дата создания], [Объект] FROM [Объекты] WHERE [ID] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                return (0, 0m, default);
            }

            qty = r["Количество"] is null or DBNull ? 0 : Convert.ToInt32(r["Количество"]);
            mass = r["Масса"] is null or DBNull ? 0d : Convert.ToDouble(r["Масса"]);
            sum = r["Сумма"] is null or DBNull ? 0m : Convert.ToDecimal(r["Сумма"]);
            created = r["Дата создания"] is null or DBNull ? default : Convert.ToDateTime(r["Дата создания"]);
            objRef = r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]);
        }

        // ИЗМЕРИТЕЛЬ — ПО ЭТАЛОНУ НАЗВАНИЯ («Фт»), а не по числам (ошибка, найденная 17.09.2026):
        // штучный сплав несёт и массу частей и по числам сходил за весовой — «Разделить» раздавал
        // тогда партии по массе, все доставались одной части, а остаток кучи оставался без партий.
        switch (ReadTraits(conn, tx, objRef).Format)
        {
            case 1:
                return (0, qty, created);
            case 2:
                return (1, (decimal)mass, created);
            case 3:
                return (2, sum, created);
        }

        // Формат не известен (старые базы, где эталон ещё не заполнен) — по числам: в таких базах у
        // весового могло лежать и количество, поэтому измеритель узнаётся по массе и номиналу, а
        // штучный — по их отсутствию.
        if (mass > 0d)
        {
            return (1, (decimal)mass, created);
        }

        return sum > 0m ? (2, sum, created) : (0, qty, created);
    }

    private static decimal LotValue(OleDbDataReader r)
    {
        var qty = r[Lots.Quantity] is null or DBNull ? 0 : Convert.ToInt32(r[Lots.Quantity]);
        var mass = r[Lots.Mass] is null or DBNull ? 0d : Convert.ToDouble(r[Lots.Mass]);
        var sum = r[Lots.Sum] is null or DBNull ? 0m : Convert.ToDecimal(r[Lots.Sum]);
        return mass > 0d ? (decimal)mass : sum > 0m ? sum : qty;
    }

    /// <summary>Собственные живые партии объекта, по поступлению и номеру.</summary>
    private static List<LotRow> OwnLots(OleDbConnection conn, OleDbTransaction? tx, int objectId)
    {
        var list = new List<LotRow>();
        using var cmd = new OleDbCommand(
            $"SELECT [ID], [Объект], [Исток], [Создан], [Количество], [Масса], [Номинал] FROM {Q(Lots.Table)} "
            + "WHERE [Объект] = ? AND [Выбыл] IS NULL ORDER BY [Создан], [Исток], [ID]", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new LotRow(Convert.ToInt32(r["ID"]), Convert.ToInt32(r["Объект"]),
                r["Исток"] is null or DBNull ? 0 : Convert.ToInt32(r["Исток"]),
                r["Создан"] is null or DBNull ? default : Convert.ToDateTime(r["Создан"]),
                LotValue(r)));
        }

        return list;
    }

    /// <summary>
    /// СОСТАВ ОБЪЕКТА ПО ПАРТИЯМ. Свои партии есть — они. Нет — состав прослеживается через
    /// источник (решение пользователя): по операции, сохранившей кучу целиком (один расход,
    /// один приход, та же величина; актуализация не в счёт — плановое с фактическим не
    /// соотносится). Цепочка упёрлась в объект без партий — он сам одна партия со своей датой
    /// поступления. <paramref name="own"/> — партии принадлежат самому объекту.
    /// </summary>
    private List<LotRow> LotsOf(OleDbConnection conn, OleDbTransaction? tx, int objectId, out bool own)
        => LotsOf(conn, tx, objectId, out own, out _);

    /// <param name="selfOnly">
    /// Партий нет ни у объекта, ни у его целых источников: единственная «партия» — сам объект на
    /// начале цепочки целых переходов («Изменить», передача). Истоком состава это не является.
    /// </param>
    private List<LotRow> LotsOf(OleDbConnection conn, OleDbTransaction? tx, int objectId, out bool own, out bool selfOnly)
    {
        selfOnly = false;
        var mine = OwnLots(conn, tx, objectId);
        if (mine.Count > 0)
        {
            own = true;
            return mine;
        }

        own = false;
        var (measure, value, _) = MeasureAndValue(conn, tx, objectId);
        var cur = objectId;
        for (var guard = 0; guard < 64; guard++)
        {
            var prev = WholeSourceOf(conn, tx, cur, measure, value);
            if (prev is null)
            {
                break;
            }

            cur = prev.Value;
            var theirs = OwnLots(conn, tx, cur);
            if (theirs.Count > 0)
            {
                return theirs.Select(l => new LotRow(0, objectId, l.Origin, l.Created, l.Value)).ToList();
            }
        }

        var (_, _, created) = MeasureAndValue(conn, tx, cur);
        selfOnly = true;
        return new List<LotRow> { new(0, objectId, cur, created, value) };
    }

    /// <summary>
    /// Источник объекта, если он перешёл на эту строку ЦЕЛИКОМ: у создавшей операции один
    /// объект в расходе и один в приходе, той же величины. null — источника нет или их несколько.
    /// </summary>
    private static int? WholeSourceOf(OleDbConnection conn, OleDbTransaction? tx, int objectId, int measure, decimal value)
    {
        int opId, number;
        using (var cmd = new OleDbCommand(
                   "SELECT TOP 1 op.[ID], op.[Номер операции] FROM ([Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) "
                   + "INNER JOIN [Операции] AS op ON f.[Операция] = op.[ID] "
                   + "WHERE g.[Объект] = ? AND f.[Расход] = False", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                return null;
            }

            opId = Convert.ToInt32(r[0]);
            number = r[1] is null or DBNull ? 0 : Convert.ToInt32(r[1]);
        }

        // Актуализация плановое с фактическим не соотносит (решение пользователя). Сборка,
        // сплавление, расплавление и разложение дают ОДНОРОДНЫЙ новый объект: его состав к
        // партиям источника не восходит, пока он не сложится с новым количеством.
        if (number is 10 or 2 or 6 or 7 or 8)
        {
            return null;
        }

        var expense = new List<int>();
        var incomeCount = 0;
        using (var cmd = new OleDbCommand(
                   "SELECT g.[Объект], f.[Расход] FROM [Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID] "
                   + "WHERE f.[Операция] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = opId;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var isExpense = r[1] is not (null or DBNull) && Convert.ToBoolean(r[1]);
                if (isExpense)
                {
                    expense.Add(Convert.ToInt32(r[0]));
                }
                else
                {
                    incomeCount++;
                }
            }
        }

        if (expense.Count != 1 || incomeCount != 1)
        {
            return null;
        }

        var (m, v, _) = MeasureAndValue(conn, tx, expense[0]);
        return m == measure && v == value ? expense[0] : null;
    }

    private static void WriteLot(OleDbConnection conn, OleDbTransaction tx, int owner, int origin, DateTime created,
        int measure, decimal value)
    {
        if (value <= 0m)
        {
            return;
        }

        InsertTx(conn, tx, Lots.Table,
            (Lots.Owner, OleDbType.Integer, owner),
            (Lots.Origin, OleDbType.Integer, origin),
            (Lots.Created, OleDbType.DBTimeStamp, created),
            // Партия несёт ровно свой измеритель: у нештучной количества нет (прежде писалась единица
            // как «число куч»; снято 26.09.2026, решение пользователя). LotValue читает массу, номинал,
            // затем количество.
            (Lots.Quantity, OleDbType.Integer, measure == 0 ? decimal.ToInt32(value) : 0),
            (Lots.Mass, OleDbType.Double, measure == 1 ? (double)value : 0d),
            (Lots.Sum, OleDbType.Currency, measure == 2 ? value : 0m));
    }

    /// <summary>
    /// ВСЕ ПАРТИИ ОБЪЕКТА ВЫБЫВАЮТ — при сплавлении и расплавлении (решение пользователя):
    /// состав результата однороден, и партии источника к нему не относятся.
    /// </summary>
    private static void DepartLots(OleDbConnection conn, OleDbTransaction tx, int objectId, DateTime at)
    {
        using var cmd = new OleDbCommand(
            $"UPDATE {Q(Lots.Table)} SET [Выбыл] = ? WHERE [Объект] = ? AND [Выбыл] IS NULL", conn, tx);
        cmd.Parameters.Add("?", OleDbType.DBTimeStamp).Value = at.AddTicks(-(at.Ticks % TimeSpan.TicksPerSecond));
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// ПАРТИИ ОБЪЕКТА ВОЗВРАЩАЮТСЯ — при отмене операции (просьба 10.09.2026). Объект, который
    /// операция израсходовала, оживает; вместе с ним обязаны ожить и его партии, иначе куча
    /// осталась бы без своего состава, а прослеживание пошло бы окольным путём — через
    /// источник (см. LotsOf).
    /// </summary>
    private static void ReviveLots(OleDbConnection conn, OleDbTransaction tx, int objectId)
    {
        using var cmd = new OleDbCommand(
            $"UPDATE {Q(Lots.Table)} SET [Выбыл] = NULL WHERE [Объект] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// ПАРТИИ ОТМЕНЁННОЙ КУЧИ УБИРАЮТСЯ СОВСЕМ (просьба 10.09.2026): объект, созданный
    /// отменяемой операцией, снимается с учёта, и его строки партий — след операции, которой
    /// больше нет. Оставь их — и «Фифо» помнила бы кучи, которых не существует.
    /// </summary>
    private static void DropLots(OleDbConnection conn, OleDbTransaction tx, int objectId)
    {
        using var cmd = new OleDbCommand(
            $"DELETE FROM {Q(Lots.Table)} WHERE [Объект] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        cmd.ExecuteNonQuery();
    }

    private static void DepartLot(OleDbConnection conn, OleDbTransaction tx, int lotId, DateTime at)
    {
        using var cmd = new OleDbCommand($"UPDATE {Q(Lots.Table)} SET [Выбыл] = ? WHERE [ID] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.DBTimeStamp).Value = at.AddTicks(-(at.Ticks % TimeSpan.TicksPerSecond));
        cmd.Parameters.Add("?", OleDbType.Integer).Value = lotId;
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Партии объекта как СВОИ: не было — заводятся по составу, прослеженному через источник
    /// (см. LotsOf). Нужно перед изъятием: выбытие ставится на собственные строки.
    /// </summary>
    private List<LotRow> MaterializeLots(OleDbConnection conn, OleDbTransaction tx, int objectId)
    {
        var lots = LotsOf(conn, tx, objectId, out var own);
        if (own)
        {
            return lots;
        }

        var (measure, _, _) = MeasureAndValue(conn, tx, objectId);
        foreach (var l in lots)
        {
            WriteLot(conn, tx, objectId, l.Origin, l.Created, measure, l.Value);
        }

        return OwnLots(conn, tx, objectId);
    }

    /// <summary>
    /// АВТО-СОЕДИНЕНИЕ: куча <paramref name="newObjectId"/> сложена из <paramref name="sources"/> —
    /// её партии суть партии источников (свои либо прослеженные), с исходными датами.
    /// </summary>
    private void WriteMergeLots(OleDbConnection conn, OleDbTransaction tx, int newObjectId, IEnumerable<int> sources)
    {
        try
        {
            var (measure, _, _) = MeasureAndValue(conn, tx, newObjectId);

            // ПАРТИИ ПИШУТСЯ ПО ПОРЯДКУ ПОСТУПЛЕНИЯ, а не по порядку источников: так строки
            // кучи читаются как очередь, и ничья по моменту не зависит от того, кто из двух
            // объектов оказался «добавляемым».
            var all = new List<LotRow>();
            foreach (var source in sources)
            {
                all.AddRange(LotsOf(conn, tx, source, out _));
            }

            foreach (var l in all.OrderBy(l => l.Created).ThenBy(l => l.Origin).ThenBy(l => l.Id))
            {
                WriteLot(conn, tx, newObjectId, l.Origin, l.Created, measure, l.Value);
            }
        }
        catch (Exception ex)
        {
            AL.Services.DebugLog.Write($"партии при соединении объекта {newObjectId} не записаны: {ex.Message}");
        }
    }

    /// <summary>Партии в порядке выбытия: ФИФО — раньше поступившие первыми, ЛИФО — наоборот.</summary>
    /// <remarks>
    /// НИЧЬЯ ПО МОМЕНТУ РЕШАЕТСЯ НОМЕРОМ ИСТОКА, а не строки партии (замечено пользователем):
    /// три сплава, созданные одним моментом и сложенные в кучу, списывались не по порядку —
    /// строки партий добавляемого объекта ложились раньше строк найденной кучи. Номер
    /// исходного объекта в «Объектах» растёт по порядку появления, и он ничью решает верно.
    /// </remarks>
    private static List<LotRow> InWriteOffOrder(List<LotRow> lots)
        => WriteOffLifo
            ? lots.OrderByDescending(l => l.Created).ThenByDescending(l => l.Origin).ThenByDescending(l => l.Id).ToList()
            : lots.OrderBy(l => l.Created).ThenBy(l => l.Origin).ThenBy(l => l.Id).ToList();

    /// <summary>
    /// ИЗЪЯТИЕ ЧАСТИ: из кучи <paramref name="sourceId"/> взята часть <paramref name="takenId"/>,
    /// остаток — <paramref name="remainderId"/> (0 — остатка нет). Партии берутся по методу
    /// списания: взятая целиком выбывает; взятая частично выбывает и возвращается остатком с той
    /// же датой; нетронутые не меняются. Взятые переписываются под взятую часть, оставшиеся — под
    /// остаток. Сбой здесь операцию не срывает: партии — справочная сторона учёта.
    /// </summary>
    private void TakeLots(OleDbConnection conn, OleDbTransaction tx, int sourceId, int takenId, int remainderId, DateTime at)
    {
        try
        {
            var (measure, takenValue, _) = MeasureAndValue(conn, tx, takenId);
            var lots = InWriteOffOrder(MaterializeLots(conn, tx, sourceId));
            var need = takenValue;
            foreach (var l in lots)
            {
                if (need <= 0m)
                {
                    if (remainderId > 0)
                    {
                        WriteLot(conn, tx, remainderId, l.Origin, l.Created, measure, l.Value);
                    }

                    continue;
                }

                DepartLot(conn, tx, l.Id, at);
                if (l.Value <= need)
                {
                    WriteLot(conn, tx, takenId, l.Origin, l.Created, measure, l.Value);
                    need -= l.Value;
                }
                else
                {
                    WriteLot(conn, tx, takenId, l.Origin, l.Created, measure, need);
                    if (remainderId > 0)
                    {
                        WriteLot(conn, tx, remainderId, l.Origin, l.Created, measure, l.Value - need);
                    }

                    need = 0m;
                }
            }
        }
        catch (Exception ex)
        {
            AL.Services.DebugLog.Write($"партии при изъятии из объекта {sourceId} не записаны: {ex.Message}");
        }
    }

    /// <summary>
    /// РАЗДЕЛЕНИЕ НА ЧАСТИ: куча <paramref name="sourceId"/> раздаётся частям по порядку списка —
    /// каждая следующая часть берёт партии за предыдущей, по методу списания. Порядок задаёт
    /// вызывающий (при разделении — сначала части с новым названием). Все партии кучи выбывают.
    /// </summary>
    private void SplitLots(OleDbConnection conn, OleDbTransaction tx, int sourceId,
        IReadOnlyList<(int Id, decimal Value)> parts, DateTime at)
    {
        try
        {
            var (measure, _, _) = MeasureAndValue(conn, tx, sourceId);
            var queue = new Queue<LotRow>(InWriteOffOrder(MaterializeLots(conn, tx, sourceId)));
            foreach (var l in queue)
            {
                DepartLot(conn, tx, l.Id, at);
            }

            foreach (var part in parts)
            {
                var need = part.Value;
                while (need > 0m && queue.Count > 0)
                {
                    var l = queue.Dequeue();
                    if (l.Value <= need)
                    {
                        WriteLot(conn, tx, part.Id, l.Origin, l.Created, measure, l.Value);
                        need -= l.Value;
                    }
                    else
                    {
                        WriteLot(conn, tx, part.Id, l.Origin, l.Created, measure, need);
                        // Недобранный остаток партии — следующей части, с той же датой.
                        var rest = new LotRow(l.Id, l.Owner, l.Origin, l.Created, l.Value - need);
                        var tail = queue.ToList();
                        queue.Clear();
                        queue.Enqueue(rest);
                        foreach (var t in tail)
                        {
                            queue.Enqueue(t);
                        }

                        need = 0m;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            AL.Services.DebugLog.Write($"партии при разделении объекта {sourceId} не записаны: {ex.Message}");
        }
    }

    /// <summary>Живые партии объекта — для проверок и иерархии (свои либо прослеженные).</summary>
    public IReadOnlyList<LotRow> GetLots(int objectId)
    {
        EnsureLotsTable();
        using var conn = OpenConnection();
        return LotsOf(conn, null, objectId, out _);
    }

    /// <summary>
    /// ИСТОКИ КУЧИ ПО ПАРТИЯМ — для иерархии («Составные части», «Вещественный состав»):
    /// из каких именно объектов сложено количество. Пусто — партий нет либо объект сам себе
    /// партия (истока, отличного от него, не даёт). <c>Partial</c> — из истока взята часть:
    /// количества по такому истоку известны не целиком.
    /// </summary>
    /// <summary>
    /// ОДНА ШТУКА ИЗ КУЧИ, ВЫБРАННАЯ МЕТОДОМ ВЫБЫТИЯ (решение пользователя, 10.09.2026).
    ///
    /// У множественного объекта вопрос «из чего он сделан» имеет два ответа: про всю кучу и
    /// про одну штуку. Какую именно штуку — говорит метод выбытия: уйдёт первой та, что
    /// назовут ФИФО либо ЛИФО (см. InWriteOffOrder). Ответ:
    /// • <c>Id</c> — объект, состав которого и есть состав штуки;
    /// • <c>Share</c> — доля целого для масс (1 — взята готовая штука, 1/N — куча однородна и
    ///   штука есть её N-я часть);
    /// • <c>CountsKnown</c> — можно ли доверять КОЛИЧЕСТВАМ частей: у однородной кучи штука
    ///   есть доля, и целыми числами части в ней не выражаются.
    ///
    /// ОДНОРОДНАЯ КУЧА — та, что получена целиком одной операцией (сплавили два объекта,
    /// записав результат количеством «2»): партий у неё нет, и все штуки в ней одинаковы —
    /// вещество распределено равномерно (правило пользователя). Выбирать в ней нечего.
    /// </summary>
    private (int Id, double? Share, bool CountsKnown) SingleUnitOf(
        OleDbConnection conn, OleDbTransaction? tx, int objectId)
    {
        var id = objectId;
        double? share = 1.0;

        // Предохранитель от петли по истокам: цепочка «куча → штука» конечна, но база
        // может быть повреждена, и крутиться здесь вечно нельзя.
        for (var step = 0; step < 20; step++)
        {
            var qty = System.Math.Abs(QuantityOf(conn, tx, id));
            if (qty <= 1)
            {
                return (id, share, true); // не куча: штука и есть сам объект
            }

            var lots = InWriteOffOrder(LotsOf(conn, tx, id, out _))
                .Where(l => l.Origin > 0 && l.Origin != id)
                .ToList();
            if (lots.Count == 0)
            {
                // Однородная куча: штука — её доля. Числа частей целыми не выйдут.
                return (id, share is double s ? s / qty : null, false);
            }

            id = lots[0].Origin; // та штука, что уйдёт первой
        }

        return (id, share, true);
    }

    /// <summary>Количество объекта (0 — не задано либо объект не найден).</summary>
    private static int QuantityOf(OleDbConnection conn, OleDbTransaction? tx, int objectId)
    {
        try
        {
            using var cmd = new OleDbCommand(
                "SELECT [Количество] FROM [Объекты] WHERE [ID] = ?", conn, tx);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
            var v = cmd.ExecuteScalar();
            return v is null or DBNull ? 0 : Convert.ToInt32(v);
        }
        catch
        {
            return 0;
        }
    }


    /// <summary>
    /// ДОЛЯ ИСТОКА, ДОСТАВШАЯСЯ ОБЪЕКТУ ПО ПАРТИЯМ (сколько его штук взято ÷ сколько было): нужна
    /// «Составным частям» при делении кучи составных — у отделённого стола половина ножек кучи, а
    /// не все (решение пользователя, 18.09.2026). null — долю не установить.
    /// </summary>
    private double? LotShareOf(OleDbConnection conn, int objectId, int origin)
    {
        try
        {
            var taken = LotsOf(conn, null, objectId, out _).Where(l => l.Origin == origin).Sum(l => l.Value);
            var (_, whole, _) = MeasureAndValue(conn, null, origin);
            return whole > 0m && taken > 0m ? (double)(taken / whole) : null;
        }
        catch
        {
            return null;
        }
    }

    private List<(int Origin, bool Partial)> LotOriginsOf(OleDbConnection conn, int objectId)
    {
        var result = new List<(int Origin, bool Partial)>();
        try
        {
            // ТОТ ЖЕ ОБЪЕКТ — НЕ ИСТОК (ошибка, найденная пользователем 14.09.2026). У объекта без
            // партий, прошедшего «Изменить» или передачу, «партия» — он сам до перехода. Прежде
            // она шла истоком, и дерево состава показывало переименованный «Объект 3» собранным
            // из «Объекта 1-2» (прежнего себя): лишний уровень, разборка предлагала в «Станет»
            // «Объект 3» вместо единственной оставшейся части, а прежнее «я» можно было вынуть.
            // Без истоков обход идёт по связке операций, где узел-изменение уровня не образует.
            var lots = LotsOf(conn, null, objectId, out _, out var selfOnly);
            if (selfOnly)
            {
                return result;
            }

            foreach (var group in lots.GroupBy(l => l.Origin))
            {
                if (group.Key <= 0 || group.Key == objectId)
                {
                    continue;
                }

                var (_, whole, _) = MeasureAndValue(conn, null, group.Key);
                result.Add((group.Key, group.Sum(l => l.Value) < whole));
            }
        }
        catch (Exception ex)
        {
            AL.Services.DebugLog.Write($"истоки партий объекта {objectId} не прочитаны: {ex.Message}");
        }

        return result;
    }
}
