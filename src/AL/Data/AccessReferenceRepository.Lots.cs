using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// ПАРТИИ ЧИСЛОВЫХ ОБЪЕКТОВ — таблица «Фифо» (см. Lots): что и когда сложилось в кучу, и по
/// какому порядку из неё берут. Все методы работают внутри чужой транзакции: партии — часть
/// той же записи, что и операция.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>ЛИФО ли выбран в «Параметрах системы» (иначе ФИФО).</summary>
    private static bool WriteOffLifo
        => string.Equals(AL.Services.UserSettings.Current.WriteOffMethod, Lots.Lifo, StringComparison.OrdinalIgnoreCase);

    /// <summary>Измеритель объекта: 0 — штучный, 1 — весовой, 2 — денежный; и его величина.</summary>
    private static (int Measure, decimal Value, DateTime Created) MeasureAndValue(OleDbConnection conn, OleDbTransaction? tx, int objectId)
    {
        Amounts amounts;
        int objRef;
        DateTime created;
        using (var cmd = new OleDbCommand(
            $"SELECT {Measures.ColumnsSql()}, [Дата создания], [Объект] FROM [Объекты] WHERE [ID] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                return (0, 0m, default);
            }

            amounts = Amounts.Read(r);
            created = r["Дата создания"] is null or DBNull ? default : Convert.ToDateTime(r["Дата создания"]);
            objRef = r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]);
        }

        // ИЗМЕРИТЕЛЬ — ПО ЭТАЛОНУ НАЗВАНИЯ («Фт»), а не по числам (ошибка, найденная 17.09.2026):
        // штучный сплав несёт и массу частей и по числам сходил за весовой — «Разделить» раздавал
        // тогда партии по массе, все доставались одной части, а остаток кучи оставался без партий.
        //
        // Формат не известен (старые базы, где эталон ещё не заполнен) — по числам: в таких базах у
        // весового могло лежать и количество, поэтому измеритель узнаётся по прочим показателям, а
        // штучный — по их отсутствию.
        var measure = Measures.ByFormat(ReadTraits(conn, tx, objRef).Format) ?? LotMeasureOf(amounts);
        return (measure.Code, amounts.Value(measure), created);
    }

    /// <summary>Измеритель по числам партии: первый положительный из нештучных, иначе количество.</summary>
    private static Measure LotMeasureOf(Amounts a)
        => Measures.All.FirstOrDefault(m => !m.IsPiece && a.Value(m) > 0m) ?? Measures.Qty;

    // Та же точность, что при записи и последующем чтении из Access.
    private static decimal StoredLotValue(Amounts amounts, Measure measure)
        => measure.DbValue(amounts[measure]) switch
        {
            null => 0m,
            decimal currency => decimal.FromOACurrency(decimal.ToOACurrency(currency)),
            object value => Convert.ToDecimal(value)
        };

    private static Measure StoredLotMeasure(Amounts amounts)
        => Measures.All.FirstOrDefault(m => !m.IsPiece && StoredLotValue(amounts, m) > 0m) ?? Measures.Qty;

    private static decimal LotValue(OleDbDataReader r)
    {
        var a = Amounts.ReadLot(r);
        return a.Value(LotMeasureOf(a));
    }

    /// <summary>Собственные живые партии объекта, по поступлению и номеру.</summary>
    /// <param name="lifetime">
    /// Партии ЗА ВСЮ ЖИЗНЬ объекта, и выбывшие (обходы назад; ошибка 12.10.2026, тест 243). Состав объекта не меняется – всякое
    /// изменение числа даёт новый объект, – а изъятие части помечает выбывшими только взятые партии: у выбывшей кучи живые строки –
    /// лишь нетронутые, и по ним одним куча из двух истоков казалась однородной. У живого объекта разницы нет.
    /// </param>
    private static List<LotRow> OwnLots(OleDbConnection conn, OleDbTransaction? tx, int objectId, bool lifetime = false)
    {
        var list = new List<LotRow>();
        using var cmd = new OleDbCommand(
            $"SELECT [ID], [Объект], [Исток], [Создан], {Measures.LotColumnsSql()} FROM {Q(Lots.Table)} "
            + (lifetime ? "WHERE [Объект] = ? " : "WHERE [Объект] = ? AND [Выбыл] IS NULL ")
            + "ORDER BY [Создан], [Исток], [ID]", conn, tx);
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
    private List<LotRow> LotsOf(OleDbConnection conn, OleDbTransaction? tx, int objectId, out bool own, out bool selfOnly,
        bool lifetime = false)
    {
        selfOnly = false;

        // ОБЪЕКТ «ИЗ НИЧЕГО» ЭТОЙ ТРАНЗАКЦИИ (ускорение, 07.10.2026; см. TxMemory): ни партий, ни источника – партия он
        // сам. Обход ниже пришёл бы к тому же, потратив несколько запросов.
        if (IsWithoutSource(tx, objectId))
        {
            own = false;
            selfOnly = true;
            var (_, v0, c0) = MeasureAndValue(conn, tx, objectId);
            return new List<LotRow> { new(0, objectId, objectId, c0, v0) };
        }

        var mine = OwnLots(conn, tx, objectId, lifetime);
        if (mine.Count > 0)
        {
            own = true;
            return mine;
        }

        own = false;
        var (measure, value, firstCreated) = MeasureAndValue(conn, tx, objectId);
        var cur = objectId;
        for (var guard = 0; guard < 64; guard++)
        {
            var prev = WholeSourceOf(conn, tx, cur, measure, value);
            if (prev is null)
            {
                break;
            }

            cur = prev.Value;
            var theirs = OwnLots(conn, tx, cur, lifetime);
            if (theirs.Count > 0)
            {
                return theirs.Select(l => new LotRow(0, objectId, l.Origin, l.Created, l.Value)).ToList();
            }
        }

        // Цепочка не сдвинулась – дата поступления уже прочитана (тем же запросом не ходим второй раз).
        var created = cur == objectId ? firstCreated : MeasureAndValue(conn, tx, cur).Created;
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
        // «Добавить» (1) расхода не имеет – источника у её объекта нет; второй запрос не нужен (ускорение, 07.10.2026).
        if (number is 1 or 10 or 2 or 6 or 7 or 8)
        {
            return null;
        }

        var expense = new List<int>();
        var income = new List<int>();
        using (var cmd = new OleDbCommand(
                   "SELECT g.[Объект], f.[Расход] FROM [Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID] "
                   + "WHERE f.[Операция] = ? ORDER BY g.[ID]", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = opId;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var isExpense = r[1] is not (null or DBNull) && Convert.ToBoolean(r[1]);
                (isExpense ? expense : income).Add(Convert.ToInt32(r[0]));
            }
        }

        // ПОСТРОЧНЫЕ ОПЕРАЦИИ (9, 15, «Начислить труд» 34 – 15.10.2026): объектов в операции несколько, источник – той же строки.
        int source;
        if (expense.Count == 1 && income.Count == 1)
        {
            source = expense[0];
        }
        else if (OperationLabor.IsRowWise(number) && expense.Count == income.Count && income.IndexOf(objectId) is var at and >= 0)
        {
            source = expense[at];
        }
        else
        {
            return null;
        }

        var (m, v, _) = MeasureAndValue(conn, tx, source);
        return m == measure && v == value ? source : null;
    }

    private static void WriteLot(OleDbConnection conn, OleDbTransaction tx, int owner, int origin, DateTime created,
        int measure, decimal value)
    {
        if (value <= 0m)
        {
            return;
        }

        // Партия несёт ровно свой измеритель: у нештучной количества нет (прежде писалась единица
        // как «число куч»; снято 26.09.2026, решение пользователя). LotValue читает нештучные
        // показатели, затем количество. Прочие столбцы — нулями (столбцы партии пустоты не терпят).
        var own = Measures.ByCode(measure);
        var fields = new List<(string col, OleDbType type, object? val)>
        {
            (Lots.Owner, OleDbType.Integer, owner),
            (Lots.Origin, OleDbType.Integer, origin),
            (Lots.Created, OleDbType.DBTimeStamp, created)
        };
        fields.AddRange(Measures.All.Select(m => (m.LotColumn, m.DbType, m.DbValue(m == own ? value : 0m))));
        ForgetWithoutSource(tx, owner); // партия есть – пометка «без партий» снята (см. TxMemory)
        InsertRowTx(conn, tx, Lots.Table, fields.ToArray());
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
    private void WriteMergeLots(OleDbConnection conn, OleDbTransaction tx, int newObjectId, IEnumerable<int> sources,
        (int ObjectRef, int AddedId, DateTime Created, Amounts Added, Amounts Result)? accepted = null)
    {
        try
        {
            var format = accepted is { } input
                ? Measures.ByFormat(ReadTraits(conn, tx, input.ObjectRef).Format)
                : null;
            var measure = accepted is { } result
                ? (format ?? StoredLotMeasure(result.Result)).Code
                : MeasureAndValue(conn, tx, newObjectId).Measure;

            // ПАРТИИ ПИШУТСЯ ПО ПОРЯДКУ ПОСТУПЛЕНИЯ, а не по порядку источников: так строки
            // кучи читаются как очередь, и ничья по моменту не зависит от того, кто из двух
            // объектов оказался «добавляемым».
            var all = new List<LotRow>();
            foreach (var source in sources)
            {
                if (accepted is { } addition && source == addition.AddedId
                    && addition.Created == Sec(addition.Created) && IsWithoutSource(tx, source))
                {
                    var sourceMeasure = format ?? StoredLotMeasure(addition.Added);
                    all.Add(new LotRow(0, source, source, addition.Created, StoredLotValue(addition.Added, sourceMeasure)));
                }
                else
                {
                    all.AddRange(LotsOf(conn, tx, source, out _));
                }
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

            var all = InWriteOffOrder(LotsOf(conn, tx, id, out _)).ToList();
            var lots = all.Where(l => l.Origin > 0 && l.Origin != id).ToList();
            // ОДИН ИСТОК У ВСЕХ ПАРТИЙ – КУЧА ТОЖЕ ОДНОРОДНА (ошибка пользователя, 23.10.2026: «Трассировка» «Предмет: какие орудия на него
            // воздействовали» с «одной штукой» не видела Сервант, Табуретку, Стул – часть кучи после «Начислить труд»). Партии ведут к
            // объекту, с которого куча началась, – к версии ДО поздних событий (акт труда 34 – построчное продолжение, партии переходят
            // как есть); переход к нему терял эти события. Все штуки такой кучи одинаковы – штука есть доля самой кучи.
            if (lots.Count == 0 || all.All(l => l.Origin == lots[0].Origin))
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
            var taken = LotsOf(conn, null, objectId, out _, out _, lifetime: true).Where(l => l.Origin == origin).Sum(l => l.Value);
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
            var lots = LotsOf(conn, null, objectId, out _, out var selfOnly, lifetime: true);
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

    /// <summary>
    /// ИЗНОС (решение пользователя, 01.10.2026): сведения по объектам с резервом. Берутся только те,
    /// чья вторая половина – НЕОБЯЗАТЕЛЬСТВО (плановый без контрагента, будущее «Удалить»); срок
    /// выбытия – его «Дата создания». Поступление – по партиям (см. WearLotsOf).
    /// </summary>
    private Dictionary<int, WearInfo> WearInfosOf(OleDbConnection conn, IEnumerable<KeyValuePair<int, int>> reserved)
    {
        var result = new Dictionary<int, WearInfo>();
        foreach (var (objectId, groundId) in reserved)
        {
            DateTime due;
            using (var cmd = new OleDbCommand(
                       "SELECT [Плановый], [Контрагент], [Дата создания] FROM [Объекты] WHERE [ID] = ?", conn))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = groundId;
                using var r = cmd.ExecuteReader();
                if (!r.Read())
                {
                    continue;
                }

                var planned = r[0] is not (null or DBNull) && Convert.ToBoolean(r[0]);
                var counterparty = r[1] is null or DBNull ? 0 : Convert.ToInt32(r[1]);
                if (!planned || counterparty != 0 || r[2] is not DateTime d)
                {
                    continue;   // обязательство отдать либо не плановый – износа нет
                }

                due = d;
            }

            var (measure, value, _) = MeasureAndValue(conn, null, objectId);
            var lots = WearLotsOf(conn, objectId, measure, value);
            // Вес в группе (вариант «а»): штучный – количеством, весовой и денежный – единицей.
            result[objectId] = new WearInfo(due, measure == 0 ? Math.Max(value, 1m) : 1m,
                lots.Select(l => (l.Created, l.Value)).ToList(), ReservedFromOf(conn, objectId, groundId, measure, value));
        }

        return result;
    }

    /// <summary>
    /// НАЧАЛО РЕЗЕРВИРОВАНИЯ объекта (решение пользователя, 01.10.2026; для амортизации): идём по цепочке
    /// целых переходов назад (WholeSourceOf) до объекта, рождённого в блоке, где родилось само
    /// необязательство, – его появление и есть начало резерва. Резерв, переходя на новый объект, у
    /// прежнего стирается (RepointReserve), поэтому по одним живым ссылкам этого момента не узнать.
    /// Не нашли (основание пересоздано делением) – появление самого объекта.
    /// </summary>
    private static DateTime? ReservedFromOf(OleDbConnection conn, int objectId, int groundId, int measure, decimal value)
    {
        var groundBlock = CreatingBlockOf(conn, groundId);
        DateTime? own = null;
        var cur = objectId;
        for (var guard = 0; guard < 64; guard++)
        {
            var (_, _, created) = MeasureAndValue(conn, null, cur);
            own ??= created;
            if (groundBlock is not null && CreatingBlockOf(conn, cur) == groundBlock)
            {
                return created;
            }

            if (WholeSourceOf(conn, null, cur, measure, value) is not int prev)
            {
                break;
            }

            cur = prev;
        }

        return own;
    }

    /// <summary>Блок операции, создавшей объект (null – не найден).</summary>
    private static int? CreatingBlockOf(OleDbConnection conn, int objectId)
    {
        using var cmd = new OleDbCommand(
            "SELECT TOP 1 op.[Блок] FROM ([Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) "
            + "INNER JOIN [Операции] AS op ON f.[Операция] = op.[ID] WHERE g.[Объект] = ? AND f.[Расход] = False", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        return cmd.ExecuteScalar() is { } v and not DBNull ? Convert.ToInt32(v) : null;
    }

    /// <summary>
    /// Партии объекта ЗА ВСЮ ЕГО ЖИЗНЬ (выбывшие тоже: отчёт смотрит и в прошлое, а у живущего
    /// объекта состав не меняется – всякое изменение числа даёт новый объект). Своих нет – по
    /// цепочке целых переходов, как в LotsOf; цепочка кончилась – сам её начальный объект со своим
    /// поступлением.
    /// </summary>
    private static List<LotRow> WearLotsOf(OleDbConnection conn, int objectId, int measure, decimal value)
    {
        var cur = objectId;
        for (var guard = 0; guard < 64; guard++)
        {
            var lots = new List<LotRow>();
            using (var cmd = new OleDbCommand(
                       $"SELECT [ID], [Объект], [Исток], [Создан], {Measures.LotColumnsSql()} FROM {Q(Lots.Table)} " // все измерители (этап 6, 02.10.2026)
                       + "WHERE [Объект] = ? ORDER BY [Создан], [Исток], [ID]", conn))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = cur;
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    lots.Add(new LotRow(Convert.ToInt32(r["ID"]), objectId,
                        r["Исток"] is null or DBNull ? 0 : Convert.ToInt32(r["Исток"]),
                        r["Создан"] is null or DBNull ? default : Convert.ToDateTime(r["Создан"]),
                        LotValue(r)));
                }
            }

            if (lots.Count > 0)
            {
                return lots;
            }

            if (WholeSourceOf(conn, null, cur, measure, value) is not int prev)
            {
                break;
            }

            cur = prev;
        }

        var (_, _, created) = MeasureAndValue(conn, null, cur);
        return new List<LotRow> { new(0, objectId, cur, created, value) };
    }
}
