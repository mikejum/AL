using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// РЕЗЕРВИРОВАНИЕ: поле-ссылка «Зарезервировано» (см. <see cref="ObjectReserve"/>) — заведение
/// столбца и работа со взаимными ссылками. Записи идут внутри ЧУЖОЙ транзакции: связь — часть
/// той же операции, что и сами объекты.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>На какой объект ссылается этот (0 — свободен либо его уже нет).</summary>
    private static int ReadReserve(OleDbConnection conn, OleDbTransaction? tx, int objectId)
    {
        if (objectId <= 0)
        {
            return ObjectReserve.Free;
        }

        // Резерва в базе нет ни у кого – читать нечего (память транзакции, см. AnyReserveTx).
        if (tx is not null && !AnyReserveTx(conn, tx))
        {
            return ObjectReserve.Free;
        }

        using var cmd = new OleDbCommand(
            $"SELECT {Q(ObjectReserve.Column)} FROM {Q(ObjectReserve.Table)} WHERE [ID] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        return ObjectReserve.KeyOf(cmd.ExecuteScalar());
    }

    /// <summary>
    /// Записать ссылку в поле (0 — «Свободно»). Это ИМЕННО запись в поле, а не авто-изменение:
    /// так дописывается вторая половина ссылки сразу после рождения обеих и так ссылка
    /// перенаправляется на пересозданную половину (см. <see cref="ObjectReserve"/>).
    /// </summary>
    private static void WriteReserve(OleDbConnection conn, OleDbTransaction? tx, int objectId, int key)
    {
        if (objectId <= 0)
        {
            return;
        }

        if (tx is not null)
        {
            var memory = MemoryOf(tx);
            if (memory.ReserveBlock > 0)
            {
                if (!memory.ReserveBefore.TryGetValue(memory.ReserveBlock, out var before))
                    memory.ReserveBefore[memory.ReserveBlock] = before = new();
                if (!before.ContainsKey(objectId))
                    before[objectId] = ReadReserve(conn, tx, objectId);
            }
            ForgetNoReserve(tx);
        }

        using var cmd = new OleDbCommand(
            $"UPDATE {Q(ObjectReserve.Table)} SET {Q(ObjectReserve.Column)} = ? WHERE [ID] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = key == ObjectReserve.Free ? DBNull.Value : key;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        cmd.ExecuteNonQuery();
    }

    // Ссылки меняются на месте, в отличие от самих объектов. Сохраняем первое значение
    // каждого изменённого поля в блоке, в той же транзакции: оно нужно и после перезапуска.
    private static void SaveReserveHistory(OleDbConnection conn, OleDbTransaction tx)
    {
        foreach (var (block, before) in MemoryOf(tx).ReserveBefore)
        {
            using var cmd = new OleDbCommand(
                "UPDATE [Операционные блоки] SET [Резерв до операции] = ? WHERE [ID] = ?", conn, tx);
            cmd.Parameters.Add("?", OleDbType.LongVarWChar).Value = System.Text.Json.JsonSerializer.Serialize(before);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = block;
            cmd.ExecuteNonQuery();
        }
    }

    private static void RestoreReserveHistory(OleDbConnection conn, OleDbTransaction tx, IEnumerable<int> blocks)
    {
        foreach (var block in blocks.Distinct().OrderByDescending(b => b))
        {
            using var cmd = new OleDbCommand(
                "SELECT [Резерв до операции] FROM [Операционные блоки] WHERE [ID] = ?", conn, tx);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = block;
            if (cmd.ExecuteScalar() is not string json || string.IsNullOrWhiteSpace(json))
                continue;
            var before = System.Text.Json.JsonSerializer.Deserialize<Dictionary<int, int>>(json)!;
            foreach (var (id, reserve) in before)
                WriteReserve(conn, tx, id, reserve);
        }
    }

    /// <summary>
    /// СВЯЗАТЬ резерв и основание взаимными ссылками. Порядок именно такой: сперва рождаются оба
    /// объекта (иначе ключа второго ещё нет), затем каждому пишется ключ другого.
    /// </summary>
    private static void LinkReserve(OleDbConnection conn, OleDbTransaction tx, int reserveId, int groundId)
    {
        if (reserveId <= 0 || groundId <= 0)
        {
            return;
        }

        WriteReserve(conn, tx, reserveId, groundId);
        WriteReserve(conn, tx, groundId, reserveId);
    }

    /// <summary>
    /// ПЕРЕНАПРАВИТЬ ссылку с выбывающей половины на её преемника: объект <paramref name="oldId"/>
    /// пересоздан (частичная актуализация, частичная отмена, «Изменить», авто-соединение), и
    /// вместо него ту же роль играет <paramref name="newId"/>. Обычная запись в поле, без
    /// авто-изменения: иначе половины пересоздавали бы друг друга без конца.
    /// </summary>
    private static void RepointReserve(OleDbConnection conn, OleDbTransaction tx, int oldId, int newId)
    {
        var other = ReadReserve(conn, tx, oldId);
        if (other == ObjectReserve.Free || newId <= 0)
        {
            return;
        }

        WriteReserve(conn, tx, newId, other);
        WriteReserve(conn, tx, oldId, ObjectReserve.Free);

        if (ReadReserve(conn, tx, other) == oldId)
        {
            WriteReserve(conn, tx, other, newId);
        }
    }

    /// <summary>
    /// ПЕРЕДАТЬ РЕЗЕРВ ОСТАТКУ, А ОСНОВАНИЕ РАЗДЕЛИТЬ (решение пользователя, 12.09.2026).
    ///
    /// У зарезервированной вещи взяли часть: остаток остаётся резервом (п. 11 ТЗ), но покрывает
    /// он теперь МЕНЬШЕ, чем обещано. Основание делится в общем порядке: одна половина — под
    /// уцелевший резерв, другая свободна и ждёт своего (замечено пользователем: прежде
    /// обязательство оставалось целым, и связь врала о величине).
    ///
    /// Зовётся отовсюду, где у объекта отделяют часть: удаление части, изъятие в передачу или
    /// обмен, «Изменить», авто-удаление планового источника.
    /// </summary>
    private void MoveReserveToRemainder(OleDbConnection conn, OleDbTransaction tx, int blockId,
        int sourceId, int remainderId, DateTime operationTime)
    {
        var ground = ReadReserve(conn, tx, sourceId);
        if (ground == ObjectReserve.Free || remainderId <= 0)
        {
            return;
        }

        RepointReserve(conn, tx, sourceId, remainderId);

        // Величины — по всем измерителям (этап 3, 27.09.2026).
        var rem = ObjectAmountsOf(conn, tx, remainderId);
        var promisedAmounts = ObjectAmountsOf(conn, tx, ground);

        var remainder = Magnitude(rem);
        var promised = Magnitude(promisedAmounts);
        if (promised <= remainder)
        {
            return;   // основание и так не больше того, что осталось
        }

        var covered = SplitGroundAndReserve(conn, tx, blockId, ground, operationTime, rem, out var restId);
        if (covered != ground)
        {
            LinkReserve(conn, tx, remainderId, covered);
        }

        // НАЗВАНИЕ СОХРАНЕНО – РЕЗЕРВ УМЕНЬШАЕТСЯ (решение пользователя, 01.10.2026): непокрытая часть
        // необязательства удаляется; у обязательства она остаётся свободной, как прежде.
        if (restId != 0 && IsNonObligationGround(conn, tx, restId))
        {
            DeleteGround(conn, tx, blockId, restId, operationTime);
        }
    }

    /// <summary>
    /// РЕЗЕРВ ДЕЛИТСЯ МЕЖДУ ПРЕЕМНИКАМИ С ТЕМ ЖЕ НАЗВАНИЕМ (решения пользователя, 01.10.2026): пока вещь
    /// сохраняет название, резерв остаётся. Зарезервированная вещь выбыла в этом блоке («Разделить»,
    /// «Разрезать», «Разобрать» с уцелевшим остатком), а в блоке появились объекты того же названия у
    /// того же субъекта – основание делится между ними по их величине, и каждый остаётся в резерве
    /// своей долей. Доля частей, сменивших название, – утерянный резерв: необязательство на неё
    /// удаляется, обязательство освобождается. Хвост основания сверх прежнего резерва остаётся как был.
    /// Авто-соединения (20) преемниками не считаются: в слитой куче резерва не было.
    /// false – преемников нет, резерв утерян целиком (решает ReleasePartnerReserve).
    /// </summary>
    private bool ContinueReserveOnSuccessors(OleDbConnection conn, OleDbTransaction tx, int blockId,
        int sourceId, DateTime operationTime)
    {
        var ground = ReadReserve(conn, tx, sourceId);
        if (ground == ObjectReserve.Free || ReadReserve(conn, tx, ground) != sourceId
            || IsGround(conn, tx, sourceId) || !IsGround(conn, tx, ground))
        {
            return false;
        }

        int subj, objRef;
        bool planned;
        using (var cmd = new OleDbCommand(
                   "SELECT [Субъект], [Объект], [Плановый] FROM [Объекты] WHERE [ID] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = sourceId;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                return false;
            }

            subj = ToIntOrNull(r[0]) ?? 0;
            objRef = ToIntOrNull(r[1]) ?? 0;
            planned = r[2] is not (null or DBNull) && Convert.ToBoolean(r[2]);
        }

        // Величины — по всем измерителям (этап 6 «новых измерителей», 02.10.2026): прежняя тройка не
        // видела объёма, длины и площади, и объёмный преемник резерва не получал.
        var successors = new List<(int Id, Amounts A)>();
        using (var cmd = new OleDbCommand(
                   $"SELECT o.[ID], o.[Плановый], {Measures.ColumnsSql("o")} "
                   + "FROM ((([Объекты] AS o INNER JOIN [Группы] AS g ON g.[Объект] = o.[ID]) "
                   + "INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) INNER JOIN [Операции] AS op ON f.[Операция] = op.[ID]) "
                   + "WHERE op.[Блок] = ? AND f.[Расход] = False AND op.[Номер операции] <> 20 "
                   + "AND o.[Дата выбытия] IS NULL AND o.[Субъект] = ? AND o.[Объект] = ? AND o.[ID] <> ? ORDER BY o.[ID]",
                   conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = blockId;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = subj;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = sourceId;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var p = r[1] is not (null or DBNull) && Convert.ToBoolean(r[1]);
                var a = Amounts.Read(r);
                if (p == planned && Magnitude(a) > 0m && !a.AnyNegative)
                {
                    successors.Add((Convert.ToInt32(r[0]), a));
                }
            }
        }

        successors = successors.Where(s => ReadReserve(conn, tx, s.Id) == ObjectReserve.Free).ToList();
        if (successors.Count == 0)
        {
            return false;
        }

        // Доля частей, сменивших название (утерянная): величина вещи минус величины преемников.
        var src = ObjectAmountsOf(conn, tx, sourceId);
        var lost = Measures.All.Aggregate(Amounts.Empty, (acc, m) => src[m] is not { } v ? acc
            : acc.With(m, Math.Max(0m, v - successors.Sum(s => s.A.Value(m)))));

        WriteReserve(conn, tx, sourceId, ObjectReserve.Free);   // вещь выбыла – её ссылка стирается
        var rest = ground;
        var restIsOriginal = true;   // исходное основание ещё ссылается на выбывшую вещь

        void ReleaseOriginal()
        {
            // Основание целиком ушло в утерянную долю: необязательство удаляется, обязательство освобождается.
            if (IsNonObligationGround(conn, tx, rest))
            {
                DeleteGround(conn, tx, blockId, rest, operationTime);
            }
            else if (restIsOriginal)
            {
                ReplaceWithFreeCopy(conn, tx, blockId, rest, operationTime);
            }
        }

        foreach (var s in successors)
        {
            if (rest == 0)
            {
                break;
            }

            if (Magnitude(s.A) >= Magnitude(ObjectAmountsOf(conn, tx, rest)))
            {
                // Преемник покрывает всё, что осталось от основания.
                if (restIsOriginal)
                {
                    WriteReserve(conn, tx, rest, s.Id);   // перенаправление ссылки: основание то же
                    WriteReserve(conn, tx, s.Id, rest);
                }
                else
                {
                    var copy = ReplaceWithReservedCopy(conn, tx, blockId, rest, operationTime);
                    LinkReserve(conn, tx, s.Id, copy == 0 ? rest : copy);
                }

                rest = 0;
                break;
            }

            var covered = SplitGroundAndReserve(conn, tx, blockId, rest, operationTime, s.A, out var next);
            LinkReserve(conn, tx, s.Id, covered);
            rest = next;
            restIsOriginal = false;
        }

        // Утерянная доля (части с другим названием) – из остатка основания.
        if (rest != 0 && Magnitude(lost) > 0m)
        {
            if (Magnitude(lost) >= Magnitude(ObjectAmountsOf(conn, tx, rest)))
            {
                ReleaseOriginal();
                rest = 0;
            }
            else
            {
                var lostId = SplitGroundForReserve(conn, tx, blockId, rest, operationTime, lost, out var next);
                if (IsNonObligationGround(conn, tx, lostId))
                {
                    DeleteGround(conn, tx, blockId, lostId, operationTime);
                }

                rest = next;
                restIsOriginal = false;
            }
        }

        // Хвост сверх прежнего резерва: исходное основание, всё ещё ссылающееся на выбывшую вещь, освобождаем.
        if (rest != 0 && restIsOriginal)
        {
            ReplaceWithFreeCopy(conn, tx, blockId, rest, operationTime);
        }

        return true;
    }

    /// <summary>Величины объекта по всем измерителям (для сравнения резерва с основанием); нет объекта — пусто.</summary>
    private static Amounts ObjectAmountsOf(OleDbConnection conn, OleDbTransaction? tx, int objectId)
    {
        using var cmd = new OleDbCommand(
            $"SELECT {Measures.ColumnsSql()} FROM [Объекты] WHERE [ID] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        using var r = cmd.ExecuteReader();
        return r.Read() ? Amounts.Read(r) : Amounts.Empty;
    }

    /// <summary>
    /// Величина объекта по модулю — сумма модулей всех показателей (этап 3, 27.09.2026): измеритель у
    /// резерва и основания один и тот же. Перегрузка прежней тройкой снята (этап 6, 02.10.2026).
    /// </summary>
    private static decimal Magnitude(Amounts a)
        => Measures.All.Sum(m => Math.Abs(a.Value(m)));

    /// <summary>
    /// СНЯТЬ РЕЗЕРВ У ВСЕГО, ЧТО ВЫБЫЛО В ЭТОМ БЛОКЕ (решение пользователя, 12.09.2026, п. 11 ТЗ).
    ///
    /// Объект целиком ушёл в операцию — «Собрать», «Разрезать», «Сплавить», «Расплавить»,
    /// «Разложить», «Разобрать», передачу, — и резерва у него больше нет: вторая половина
    /// освобождается авто-изменением здесь же, в этом блоке.
    ///
    /// ОДНА УБОРКА НА ОПЕРАЦИЮ, А НЕ ПРОВЕРКА В КАЖДОМ МЕСТЕ ВЫБЫТИЯ: объекты выбывают в полутора
    /// десятках мест, и забыть одно было бы легко — а забытое оставило бы ссылку на выбывшую
    /// половину. Там же, где объект ПРОДОЛЖАЕТ СЕБЯ (остаток после изъятия части, «Изменить»,
    /// «Рабочее время»), ссылка уже переставлена на преемника, и сюда объект приходит свободным:
    /// уборка его не замечает.
    /// </summary>
    private void ReleaseLostReservesOfBlock(OleDbConnection conn, OleDbTransaction tx, int blockId,
        DateTime operationTime)
    {
        var departed = new List<int>();
        using (var cmd = new OleDbCommand(
            "SELECT DISTINCT g.[Объект] " +
            "FROM (([Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) " +
            "INNER JOIN [Операции] AS o ON f.[Операция] = o.[ID]) " +
            "WHERE o.[Блок] = ? AND f.[Расход] = True", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = blockId;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r[0] is not (null or DBNull))
                {
                    departed.Add(Convert.ToInt32(r[0]));
                }
            }
        }

        foreach (var id in departed)
        {
            if (ReadReserve(conn, tx, id) == ObjectReserve.Free)
            {
                continue;
            }

            // Выбыл ли он на самом деле: в расходной фазе объект бывает и как источник
            // служебного разделения, чьи половины тут же живут дальше.
            var gone = false;
            using (var cmd = new OleDbCommand(
                "SELECT [Дата выбытия] FROM [Объекты] WHERE [ID] = ?", conn, tx))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
                using var r = cmd.ExecuteReader();
                gone = r.Read() && r["Дата выбытия"] is not (null or DBNull);
            }

            if (gone)
            {
                // Название сохранилось у преемников – резерв делится между ними (решение пользователя, 01.10.2026).
                if (ContinueReserveOnSuccessors(conn, tx, blockId, id, operationTime))
                {
                    continue;
                }

                ReleasePartnerReserve(conn, tx, blockId, id, operationTime);
            }
        }
    }

    /// <summary>
    /// УБРАТЬ ССЫЛКУ НА МЁРТВУЮ ПОЛОВИНУ. Нужна оживлению объектов при отмене: объект
    /// возвращается с тем резервом, какой был у него в день выбытия, а половина за это время
    /// могла исчезнуть. Служебной операции тут не пишем — объект и так только что вернулся.
    /// </summary>
    private static void DropDeadReserveLink(OleDbConnection conn, OleDbTransaction tx, int objectId)
    {
        var other = ReadReserve(conn, tx, objectId);
        if (other == ObjectReserve.Free)
        {
            return;
        }

        var alive = false;
        using (var cmd = new OleDbCommand(
            "SELECT [Дата выбытия] FROM [Объекты] WHERE [ID] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = other;
            using var r = cmd.ExecuteReader();
            alive = r.Read() && r["Дата выбытия"] is null or DBNull;
        }

        if (!alive || ReadReserve(conn, tx, other) != objectId)
        {
            WriteReserve(conn, tx, objectId, ObjectReserve.Free);
        }
    }

    /// <summary>
    /// ЗАМЕНИТЬ ОБЪЕКТ ТАКИМ ЖЕ, НО СВОБОДНЫМ (решение пользователя, 12.09.2026): прежний
    /// выбывает, вместо него встаёт точная копия без резерва — служебное «Изменить»
    /// (авто-изменение) в том же блоке. Возвращает ключ копии.
    ///
    /// Тем же порядком резерв ставится (см. <see cref="ReserveObjectForGround"/>): в живущий
    /// объект ссылка не вписывается и из живущего не стирается.
    /// </summary>
    private int ReplaceWithFreeCopy(OleDbConnection conn, OleDbTransaction tx, int blockId,
        int objectId, DateTime operationTime)
        => ReplaceWithCopy(conn, tx, blockId, objectId, operationTime, reserved: false);

    /// <summary>
    /// ЗАМЕНИТЬ ОБЪЕКТ ТАКИМ ЖЕ ПОД РЕЗЕРВ (решение пользователя, 12.09.2026): разделить основание
    /// и вписать в него резерв — ДВА РАЗНЫХ ДЕЙСТВИЯ, значит и две служебные операции. Разделение
    /// (авто-разрезание) оставляет обе половины СВОБОДНЫМИ, а ссылку несёт запись, созданную этим
    /// авто-изменением. Возвращает ключ копии; ссылку в неё вписывает <see cref="LinkReserve"/>.
    /// </summary>
    private int ReplaceWithReservedCopy(OleDbConnection conn, OleDbTransaction tx, int blockId,
        int objectId, DateTime operationTime)
        => ReplaceWithCopy(conn, tx, blockId, objectId, operationTime, reserved: true);

    /// <summary>Общая часть обеих замен: прежний объект выбывает, копия встаёт на его место.</summary>
    private int ReplaceWithCopy(OleDbConnection conn, OleDbTransaction tx, int blockId,
        int objectId, DateTime operationTime, bool reserved)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";

        int subj, objRef;
        int? inherits, counterparty;
        Amounts amounts;
        bool composite, complex, planned;
        DateTime created;
        using (var cmd = new OleDbCommand(
            $"SELECT [Субъект], [Объект], {Measures.ColumnsSql()}, {ObjectTraits.CompositeOfObjectSql()}, " +
            $"{ObjectTraits.ComplexOfObjectSql()}, [Плановый], [Наследует], [Дата создания], [Контрагент] " +
            $"FROM {Q(TblObjects)} WHERE [ID] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                return 0;
            }

            subj = r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]);
            objRef = r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]);
            amounts = Amounts.Read(r);   // все измерители (этап 3, 27.09.2026)
            composite = r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]);
            complex = r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]);
            planned = r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]);
            inherits = ToIntOrNull(r["Наследует"]);
            created = r["Дата создания"] is null or DBNull ? operationTime : Convert.ToDateTime(r["Дата создания"]);
            counterparty = ToIntOrNull(r["Контрагент"]);
        }

        var opId = InsertTx(conn, tx, TblOperations,
            ("Блок", OleDbType.Integer, blockId),
            ("Номер операции", OleDbType.Integer, 9), // «Изменить»
            ("Создание", OleDbType.Integer, 1),       // 1 — авто (служебная)
            ("Плановая", OleDbType.Boolean, planned),
            ("Комментарий", OleDbType.LongVarWChar,
                AL.Services.OperationDefaults.ForService(9,
                    reserved ? "Резервирование" : "Снятие резерва",
                    reserved ? "[Объект зарезервирован]" : "[Резерв снят]")));

        var expenseId = InsertTx(conn, tx, TblPhase,
            ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, true));
        InsertRowTx(conn, tx, TblRecords,
            ("Фаза", OleDbType.Integer, expenseId), ("Объект", OleDbType.Integer, objectId));
        SetDeparted(conn, tx, TblObjects, objectId, operationTime);

        var incomeId = InsertTx(conn, tx, TblPhase,
            ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));

        // Копия точная: труд, «Наследует», срок и контрагент переносятся — объект тот же, ушёл
        // только резерв. У планового «Дата создания» — СРОК, его подменять нельзя.
        var freeId = InsertTx(conn, tx, TblObjects, ObjectFields(amounts,
            ("Субъект", OleDbType.Integer, subj),
            ("Объект", OleDbType.Integer, objRef),
            ("Дата создания", OleDbType.DBTimeStamp, planned ? created : operationTime),
            (WorkTimeRule.Column, OleDbType.Double, ReadLabor(conn, tx, objectId)),
            ("Составной", OleDbType.Boolean, composite),
            ("Сложный", OleDbType.Boolean, complex),
            ("Плановый", OleDbType.Boolean, planned),
            ("Наследует", OleDbType.Integer, inherits),
            ("Контрагент", OleDbType.Integer, counterparty)));
        InsertRowTx(conn, tx, TblRecords,
            ("Фаза", OleDbType.Integer, incomeId), ("Объект", OleDbType.Integer, freeId));

        // Освобождённый объект — обычный, и с одноимёнными свободными соединяется в общем порядке
        // (решение пользователя): держать его особняком больше не за что. А идущий под резерв
        // не соединяется ни с кем (п. 8 ТЗ) — соединять нечего.
        if (!reserved)
        {
            MergeIdentical(conn, tx, subj, blockId, operationTime, freeId, objRef,
                planned ? created : operationTime,
                // Величины — по всем измерителям (этап 6 «новых измерителей», 02.10.2026).
                amounts.NullsToZero(), isFuture: planned);
        }

        return freeId;
    }

    /// <summary>
    /// СНЯТЬ РЕЗЕРВ У ВТОРОЙ ПОЛОВИНЫ (решение пользователя, 12.09.2026, п. 10 ТЗ). Объект теряет
    /// резерв — отменён, удалён, актуализирован, пущен в другую операцию, — и вторая половина
    /// остаётся ни с чем: её резерв стирается ТЕМ ЖЕ ПОРЯДКОМ, каким ставился, авто-изменением В
    /// ТОМ ЖЕ БЛОКЕ. Висячих ссылок в базе не остаётся.
    ///
    /// Ссылку самого объекта стираем записью в поле: он всё равно выбывает, и заводить ради этого
    /// ещё одну служебную операцию незачем.
    /// </summary>
    /// <remarks>
    /// УТЕРЯ РЕЗЕРВА ВЕЩЬЮ УДАЛЯЕТ НЕОБЯЗАТЕЛЬСТВО (решения пользователя, 01.10.2026): резерв под
    /// необязательством – учёт износа орудия, и без вещи необязательству описывать нечего. Удаляется
    /// служебным «Удалить» в том же блоке (DeleteGround). Обязательство отдать – как прежде,
    /// освобождается. Утратило резерв само основание – вещь освобождается. Отмена операции
    /// (<paramref name="deleteNonObligation"/> = false) необязательств не удаляет: она возвращает
    /// прежнее, а не совершает новое.
    /// </remarks>
    private void ReleasePartnerReserve(OleDbConnection conn, OleDbTransaction tx, int blockId,
        int objectId, DateTime operationTime, bool deleteNonObligation = true)
    {
        var other = ReadReserve(conn, tx, objectId);
        if (other == ObjectReserve.Free)
        {
            return;
        }

        WriteReserve(conn, tx, objectId, ObjectReserve.Free);

        // Отвечает ли половина взаимностью и жива ли она: чужую ссылку не трогаем.
        if (ReadReserve(conn, tx, other) != objectId)
        {
            return;
        }

        var alive = false;
        using (var cmd = new OleDbCommand(
            "SELECT [Дата выбытия] FROM [Объекты] WHERE [ID] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = other;
            using var r = cmd.ExecuteReader();
            alive = r.Read() && r["Дата выбытия"] is null or DBNull;
        }

        if (!alive)
        {
            WriteReserve(conn, tx, other, ObjectReserve.Free);
            return;
        }

        if (deleteNonObligation && IsNonObligationGround(conn, tx, other) && !IsGround(conn, tx, objectId))
        {
            DeleteGround(conn, tx, blockId, other, operationTime);
            return;
        }

        ReplaceWithFreeCopy(conn, tx, blockId, other, operationTime);
    }

    /// <summary>Основание: отрицательный плановый объект (обязательство либо необязательство).</summary>
    private static bool IsGround(OleDbConnection conn, OleDbTransaction tx, int objectId)
        => GroundKindOf(conn, tx, objectId) is not null;

    /// <summary>Необязательство: отрицательный плановый объект без контрагента.</summary>
    private static bool IsNonObligationGround(OleDbConnection conn, OleDbTransaction tx, int objectId)
        => GroundKindOf(conn, tx, objectId) == false;

    /// <summary>Вид основания: null – не основание, true – обязательство, false – необязательство.</summary>
    private static bool? GroundKindOf(OleDbConnection conn, OleDbTransaction tx, int objectId)
    {
        using var cmd = new OleDbCommand(
            $"SELECT [Плановый], [Контрагент], {Measures.ColumnsSql()} FROM [Объекты] WHERE [ID] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        using var r = cmd.ExecuteReader();
        if (!r.Read() || r[0] is null or DBNull || !Convert.ToBoolean(r[0]))
        {
            return null;
        }

        // Знак — по всем измерителям (этап 6 «новых измерителей», 02.10.2026): прежде только К, М, Н.
        if (!Amounts.Read(r).AnyNegative)
        {
            return null;
        }

        return (ToIntOrNull(r[1]) ?? 0) != 0;
    }

    /// <summary>Случай служебного «Удалить» для умолчаний комментария (см. DefaultsViewModel).</summary>
    public const string GroundLostCase = "Удаление необязательства при утере резерва";

    /// <summary>
    /// УДАЛИТЬ НЕОБЯЗАТЕЛЬСТВО (решение пользователя, 01.10.2026): служебное «Удалить» (14) в том же
    /// блоке – «Отменить операцию» вернёт его вместе со всем блоком. Ссылка резерва стирается.
    /// </summary>
    private void DeleteGround(OleDbConnection conn, OleDbTransaction tx, int blockId, int groundId,
        DateTime operationTime)
    {
        WriteReserve(conn, tx, groundId, ObjectReserve.Free);
        var opId = InsertTx(conn, tx, "Операции",
            ("Блок", OleDbType.Integer, blockId),
            ("Номер операции", OleDbType.Integer, 14),
            ("Создание", OleDbType.Integer, 1),
            ("Плановая", OleDbType.Boolean, true),
            ("Комментарий", OleDbType.LongVarWChar,
                AL.Services.OperationDefaults.ForService(14, GroundLostCase,
                    "[Авто. Резерв утрачен – необязательство удалено]")));
        var expenseId = InsertTx(conn, tx, "Фаза",
            ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, true));
        InsertRowTx(conn, tx, "Группы",
            ("Фаза", OleDbType.Integer, expenseId), ("Объект", OleDbType.Integer, groundId));
        SetDeparted(conn, tx, "Объекты", groundId, operationTime);
    }

    /// <summary>
    /// РАЗДЕЛИТЬ ОСНОВАНИЕ, если резерв покрывает его лишь частью (решение пользователя,
    /// 12.09.2026, п. 7д ТЗ): отрицательный плановый объект выбывает, вместо него встают две
    /// половины того же срока и того же контрагента. ОБЕ СВОБОДНЫ: резерв вписывает отдельная
    /// служебная операция (см. <see cref="SplitGroundAndReserve"/>). Возвращается ключ той
    /// половины, которая пойдёт под резерв.
    ///
    /// Партий у основания нет и быть не может: обязанность отдать — не вещь, а будущий расход
    /// (см. Lots). Труда у неё тоже нет — плановая пара его не несёт (правило «в»).
    /// </summary>
    /// <remarks>
    /// С ключом второй (непокрытой) половины; 0 – делить было нечего. Величины – по всем измерителям
    /// (перегрузки прежней тройкой сняты, этап 6 «новых измерителей», 02.10.2026).
    /// </remarks>
    private int SplitGroundForReserve(OleDbConnection conn, OleDbTransaction tx, int blockId,
        int groundId, DateTime operationTime, Amounts covered, out int restId)
    {
        restId = 0;
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";

        int subj, objRef;
        int? counterparty;
        Amounts ground;
        bool composite, complex;
        DateTime term;
        using (var cmd = new OleDbCommand(
            $"SELECT [Субъект], [Объект], {Measures.ColumnsSql()}, {ObjectTraits.CompositeOfObjectSql()}, " +
            $"{ObjectTraits.ComplexOfObjectSql()}, [Дата создания], [Контрагент] " +
            $"FROM {Q(TblObjects)} WHERE [ID] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = groundId;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                throw new InvalidOperationException("Плановый объект, под который создаётся резерв, не найден.");
            }

            subj = r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]);
            objRef = r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]);
            ground = Amounts.Read(r);
            composite = r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]);
            complex = r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]);
            term = r["Дата создания"] is null or DBNull ? operationTime : Convert.ToDateTime(r["Дата создания"]);
            counterparty = ToIntOrNull(r["Контрагент"]);
        }

        // Величины основания отрицательны; покрытая часть приходит положительной — приводим
        // обе к одному знаку, минус ставим только полю-измерителю (общий приём). По каждому
        // измерителю перечня: пустой показатель остаётся пустым у обеих половин.
        var coveredNeg = Amounts.Empty;
        var rest = Amounts.Empty;
        var hasRest = false;
        foreach (var m in Measures.All)
        {
            if (ground[m] is not { } g)
            {
                continue;
            }

            var c = -Math.Min(Math.Abs(g), Math.Abs(covered[m] ?? g));
            var r = g - c;
            coveredNeg = coveredNeg.With(m, c);
            rest = rest.With(m, r);
            // У дробных показателей — с допуском на погрешность двоичной дроби (как прежде у массы).
            hasRest |= m.IsInteger || m.IsMoney ? r < 0m : r < -0.000000001m;
        }

        if (!hasRest)
        {
            return groundId; // резерв покрывает основание целиком — делить нечего
        }

        // У штучного объекта количество есть всегда и не меньше единицы — обеим половинам.
        if (ground[Measures.Qty] is < 0m)
        {
            coveredNeg = coveredNeg.With(Measures.Qty, Math.Min(-1m, coveredNeg[Measures.Qty] ?? -1m));
            rest = rest.With(Measures.Qty, Math.Min(-1m, rest[Measures.Qty] ?? -1m));
        }

        var splitOpId = InsertTx(conn, tx, TblOperations,
            ("Блок", OleDbType.Integer, blockId),
            ("Номер операции", OleDbType.Integer, SplitOpNumber(IsPieceObjectTx(conn, tx, groundId))),
            ("Создание", OleDbType.Integer, 1),
            ("Плановая", OleDbType.Boolean, true),
            ("Комментарий", OleDbType.LongVarWChar,
                AL.Services.OperationDefaults.ForService(
                    SplitOpNumber(IsPieceObjectTx(conn, tx, groundId)),
                    "Разделение основания при резервировании",
                    SplitOpFallback(SplitOpNumber(IsPieceObjectTx(conn, tx, groundId))))));

        var expenseId = InsertTx(conn, tx, TblPhase,
            ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, true));
        InsertRowTx(conn, tx, TblRecords,
            ("Фаза", OleDbType.Integer, expenseId), ("Объект", OleDbType.Integer, groundId));
        SetDeparted(conn, tx, TblObjects, groundId, operationTime);

        var incomeId = InsertTx(conn, tx, TblPhase,
            ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, false));

        int WriteHalf(Amounts half)
        {
            var id = InsertTx(conn, tx, TblObjects, ObjectFields(half,
                ("Субъект", OleDbType.Integer, subj),
                ("Объект", OleDbType.Integer, objRef),
                // «Дата создания» планового объекта — СРОК: у половин он прежний.
                ("Дата создания", OleDbType.DBTimeStamp, term),
                ("Составной", OleDbType.Boolean, composite),
                ("Сложный", OleDbType.Boolean, complex),
                ("Плановый", OleDbType.Boolean, true),
                ("Контрагент", OleDbType.Integer, counterparty)));
            InsertRowTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, incomeId), ("Объект", OleDbType.Integer, id));
            return id;
        }

        var coveredId = WriteHalf(coveredNeg);
        restId = WriteHalf(rest);
        return coveredId;
    }

    /// <summary>
    /// РАЗДЕЛИТЬ ОСНОВАНИЕ И ПОСТАВИТЬ ЕГО ЧАСТЬ ПОД РЕЗЕРВ — ДВЕ СЛУЖЕБНЫЕ ОПЕРАЦИИ (решение
    /// пользователя, 12.09.2026): сперва авто-разрезание (у штучного — авто-разделение) даёт две
    /// свободные половины, затем авто-изменение ставит на место нужной половины такую же, которая
    /// и понесёт ссылку. Одной операцией и делить, и вписывать резерв нельзя.
    ///
    /// Возвращается ключ той записи, которой достаётся ссылка: делить было нечего — само основание.
    /// </summary>
    /// <remarks>Перегрузки прежней тройкой сняты (этап 6 «новых измерителей», 02.10.2026).</remarks>
    private int SplitGroundAndReserve(OleDbConnection conn, OleDbTransaction tx, int blockId,
        int groundId, DateTime operationTime, Amounts coveredAmounts)
        => SplitGroundAndReserve(conn, tx, blockId, groundId, operationTime, coveredAmounts, out _);

    /// <summary>То же, с ключом свободной непокрытой половины основания (0 – делить было нечего).</summary>
    private int SplitGroundAndReserve(OleDbConnection conn, OleDbTransaction tx, int blockId,
        int groundId, DateTime operationTime, Amounts coveredAmounts, out int restId)
    {
        var covered = SplitGroundForReserve(conn, tx, blockId, groundId, operationTime, coveredAmounts, out restId);
        if (covered == groundId)
        {
            return groundId;   // резерв покрывает основание целиком — делить нечего
        }

        var changed = ReplaceWithReservedCopy(conn, tx, blockId, covered, operationTime);
        return changed == 0 ? covered : changed;
    }

    /// <summary>То же по величинам всех измерителей (этап 3, 27.09.2026).</summary>
    private int ReserveObjectForGround(OleDbConnection conn, OleDbTransaction tx, int blockId,
        int sourceId, DateTime operationTime, bool wholeObject, Amounts want)
        => ReserveObjectForGround(conn, tx, blockId, sourceId, operationTime, wholeObject, want, out _);

    /// <summary>
    /// То же, но с ключом СВОБОДНОГО ОСТАТКА (0 — остатка нет): он обычный объект, и вызывающему
    /// бывает нужно поступить с ним как со всяким новым — например, авто-соединить с тёзками.
    /// </summary>
    private int ReserveObjectForGround(OleDbConnection conn, OleDbTransaction tx, int blockId,
        int sourceId, DateTime operationTime, bool wholeObject, Amounts want, out int remainderObjectId)
    {
        remainderObjectId = 0;
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";

        if (ReadReserve(conn, tx, sourceId) != ObjectReserve.Free)
        {
            return ObjectReserve.Free;
        }

        int subj, objRef;
        int? inherits, counterparty;
        Amounts sourceAmounts;
        bool composite, complex, planned;
        DateTime created;
        using (var cmd = new OleDbCommand(
            $"SELECT [Субъект], [Объект], {Measures.ColumnsSql()}, {ObjectTraits.CompositeOfObjectSql()}, " +
            $"{ObjectTraits.ComplexOfObjectSql()}, [Плановый], [Наследует], [Дата создания], [Контрагент] " +
            $"FROM {Q(TblObjects)} WHERE [ID] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = sourceId;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                throw new InvalidOperationException("Объект для резервирования не найден.");
            }

            subj = r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]);
            objRef = r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]);
            sourceAmounts = Amounts.Read(r);   // все измерители (этап 3, 27.09.2026)
            composite = r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]);
            complex = r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]);
            planned = r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]);
            inherits = ToIntOrNull(r["Наследует"]);
            created = r["Дата создания"] is null or DBNull ? operationTime : Convert.ToDateTime(r["Дата создания"]);
            counterparty = ToIntOrNull(r["Контрагент"]);
        }

        // Взятое и остаток — общим расчётом изъятия части (см. PlanWithdrawal).
        var w = PlanWithdrawal(conn, tx, objRef, sourceAmounts, want);
        var taken = w.Taken;
        var rem = w.Remainder;
        var hasRemainder = w.HasRemainder;

        // «Дата создания» у планового объекта — СРОК, его подменять нельзя; у фактического это
        // момент появления, и он равен времени служебной операции (общий приём, см. splitCreated).
        var newCreated = planned ? created : operationTime;

        if (wholeObject || !hasRemainder)
        {
            // АВТО-ИЗМЕНЕНИЕ: объект тот же и весь, меняется только резерв.
            var opId = InsertTx(conn, tx, TblOperations,
                ("Блок", OleDbType.Integer, blockId),
                ("Номер операции", OleDbType.Integer, 9), // «Изменить»
                ("Создание", OleDbType.Integer, 1),       // 1 — авто (служебная)
                ("Плановая", OleDbType.Boolean, planned),
                ("Комментарий", OleDbType.LongVarWChar,
                    AL.Services.OperationDefaults.ForService(9, "Резервирование", "[Объект зарезервирован]")));

            var expenseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, true));
            InsertRowTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, expenseId), ("Объект", OleDbType.Integer, sourceId));
            SetDeparted(conn, tx, TblObjects, sourceId, operationTime);

            var incomeId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));

            // Точная копия прежнего: труд, «Наследует» и контрагент переносятся — объект тот же
            // (правило «б»), и место в иерархии он терять не должен.
            var wholeId = InsertTx(conn, tx, TblObjects, ObjectFields(sourceAmounts,
                ("Субъект", OleDbType.Integer, subj),
                ("Объект", OleDbType.Integer, objRef),
                ("Дата создания", OleDbType.DBTimeStamp, newCreated),
                (WorkTimeRule.Column, OleDbType.Double, ReadLabor(conn, tx, sourceId)),
                ("Составной", OleDbType.Boolean, composite),
                ("Сложный", OleDbType.Boolean, complex),
                ("Плановый", OleDbType.Boolean, planned),
                ("Наследует", OleDbType.Integer, inherits),
                ("Контрагент", OleDbType.Integer, counterparty)));
            InsertRowTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, incomeId), ("Объект", OleDbType.Integer, wholeId));

            return wholeId;
        }

        // АВТО-РАЗРЕЗАНИЕ: отделяется нужная часть, обе половины выходят СВОБОДНЫМИ — при
        // разрезании «Рз» меняться не может (решение пользователя, 12.09.2026). Резерв ставит
        // следующее за ним авто-изменение, в конце этой ветки.
        ForbidPartialComposite(conn, tx, objRef, composite, sourceAmounts, taken);

        var splitSourceId = sourceId;

        // Измеритель читаем ДО обнуления массы: после него весовой объект сошёл бы за штучный.
        var splitNum = SplitOpNumber(IsPieceObjectTx(conn, tx, splitSourceId));

        // Веса для деления труда запоминаем тоже до обнуления — иначе весь труд достался бы
        // одной половине.
        var wTaken = taken.WorkWeight;
        var wRem = rem.WorkWeight;

        // Массы может не хватить обеим половинам хотя бы на 0,0001 — тогда сперва служебное
        // «Изменить» обнуляет её (общий приём, см. изъятие частей).
        if (TooSmallToSplit(sourceAmounts) is { Count: > 0 } tiny)
        {
            splitSourceId = AutoZeroMass(conn, tx, blockId, splitSourceId, operationTime, planned, tiny);
            taken = ZeroOut(taken, tiny);
            rem = ZeroOut(rem, tiny);
        }

        var splitOpId = InsertTx(conn, tx, TblOperations,
            ("Блок", OleDbType.Integer, blockId),
            ("Номер операции", OleDbType.Integer, splitNum),
            ("Создание", OleDbType.Integer, 1),
            ("Плановая", OleDbType.Boolean, planned),
            ("Комментарий", OleDbType.LongVarWChar,
                AL.Services.OperationDefaults.ForService(splitNum, "Разделение при резервировании",
                    SplitOpFallback(splitNum))));

        var splitExpense = InsertTx(conn, tx, TblPhase,
            ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, true));
        InsertRowTx(conn, tx, TblRecords,
            ("Фаза", OleDbType.Integer, splitExpense), ("Объект", OleDbType.Integer, splitSourceId));
        SetDeparted(conn, tx, TblObjects, splitSourceId, operationTime);

        var splitIncome = InsertTx(conn, tx, TblPhase,
            ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, false));

        // Труд делится вместе с объектом (правило «б»): и резерву, и остатку — своя доля.
        var work = SplitWork(ReadLabor(conn, tx, splitSourceId), new[] { wTaken, wRem });

        var reservedId = InsertTx(conn, tx, TblObjects, ObjectFields(taken,
            ("Субъект", OleDbType.Integer, subj),
            ("Объект", OleDbType.Integer, objRef),
            ("Дата создания", OleDbType.DBTimeStamp, newCreated),
            (WorkTimeRule.Column, OleDbType.Double, work[0]),
            ("Составной", OleDbType.Boolean, composite),
            ("Сложный", OleDbType.Boolean, complex),
            ("Плановый", OleDbType.Boolean, planned),
            ("Контрагент", OleDbType.Integer, counterparty)));
        InsertRowTx(conn, tx, TblRecords,
            ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, reservedId));

        var remainderId = InsertTx(conn, tx, TblObjects, ObjectFields(rem,
            ("Субъект", OleDbType.Integer, subj),
            ("Объект", OleDbType.Integer, objRef),
            ("Дата создания", OleDbType.DBTimeStamp, newCreated),
            (WorkTimeRule.Column, OleDbType.Double, work[1]),
            ("Составной", OleDbType.Boolean, composite),
            ("Сложный", OleDbType.Boolean, complex),
            ("Плановый", OleDbType.Boolean, planned),
            ("Контрагент", OleDbType.Integer, counterparty)));
        InsertRowTx(conn, tx, TblRecords,
            ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, remainderId));

        // Партии кучи: взятые — резерву, прочие — остатку (см. Lots).
        TakeLots(conn, tx, splitSourceId, reservedId, remainderId, operationTime);

        remainderObjectId = remainderId;

        // АВТО-ИЗМЕНЕНИЕ ПОВЕРХ АВТО-РАЗРЕЗАНИЯ (решение пользователя, 12.09.2026): разрезать и
        // зарезервировать — два разных действия, и «Рз» появляется только при изменении. Нужная
        // половина заменяется такой же, и вот она-то и несёт ссылку; остаток не трогаем.
        var changedId = ReplaceWithReservedCopy(conn, tx, blockId, reservedId, operationTime);
        return changedId == 0 ? reservedId : changedId;
    }

    /// <summary>
    /// ВКЛЮЧЕНО ЛИ РЕЗЕРВИРОВАНИЕ (параметр системы, решение пользователя, 17.09.2026; по умолчанию
    /// нет). Выключено — резерв не ставится нигде. Уже записанные ссылки обслуживаются и тогда
    /// (перенос на остаток, снятие при выбытии половины): иначе в базе остались бы висячие.
    /// </summary>
    private static bool ReserveEnabled => AL.Services.UserSettings.Current.ReserveEnabled;

    /// <summary>SQL: ни один показатель не отрицателен (пусто либо ≥ 0) — по всем измерителям (этап 3, 27.09.2026).</summary>
    private static string NonNegativeWhereSql()
        => "(" + string.Join(" AND ", Measures.All.Select(m => $"([{m.Column}] IS NULL OR [{m.Column}] >= 0)")) + ")";

    /// <summary>SQL: хоть один показатель отрицателен — по всем измерителям (этап 3, 27.09.2026).</summary>
    private static string AnyNegativeWhereSql()
        => "(" + string.Join(" OR ", Measures.All.Select(m => $"[{m.Column}] < 0")) + ")";

    /// <summary>Живой свободный объект — участник подбора пары для резерва.</summary>
    private sealed record ReserveCandidate(int Id, int Subj, int ObjRef, Amounts Amounts,
        bool Planned, DateTime Created)
    {

        public double? Mass => Amounts.Mass;

        public decimal? Sum => Amounts.Sum;

        /// <summary>Отрицательный: необязательство либо обязательство отдать.</summary>
        public bool Negative => Amounts.AnyNegative;
    }

    /// <summary>Объект как участник подбора; null — выбыл или уже зарезервирован.</summary>
    private static ReserveCandidate? ReadReserveCandidate(OleDbConnection conn, OleDbTransaction tx, int id)
    {
        using var cmd = new OleDbCommand(
            $"SELECT [Субъект], [Объект], {Measures.ColumnsSql()}, [Плановый], [Дата создания] " +
            $"FROM [Объекты] WHERE [ID] = ? AND [Дата выбытия] IS NULL AND {ObjectReserve.FreeWhere()}",
            conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadReserveCandidateRow(r, id) : null;
    }

    private static ReserveCandidate? ReadReserveCandidateRow(OleDbDataReader r, int id)
    {
        if (r["Объект"] is null or DBNull || r["Дата создания"] is null or DBNull)
        {
            return null;
        }

        return new ReserveCandidate(id,
            r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]),
            Convert.ToInt32(r["Объект"]),
            Amounts.Read(r),
            r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]),
            Sec(Convert.ToDateTime(r["Дата создания"])));
    }

    private static Dictionary<int, ReserveCandidate> ReadIncomingReserveCandidates(
        OleDbConnection conn, OleDbTransaction tx, IEnumerable<int> incoming)
    {
        var candidates = new Dictionary<int, ReserveCandidate>();
        foreach (var chunk in incoming.Chunk(BatchChunk))
        {
            using var cmd = new OleDbCommand(
                $"SELECT [ID], [Субъект], [Объект], {Measures.ColumnsSql()}, [Плановый], [Дата создания] "
                + $"FROM [Объекты] WHERE [ID] IN ({string.Join(", ", chunk)}) "
                + $"AND [Дата выбытия] IS NULL AND {ObjectReserve.FreeWhere()}", conn, tx);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var id = Convert.ToInt32(reader["ID"]);
                if (ReadReserveCandidateRow(reader, id) is { } candidate)
                {
                    candidates.Add(id, candidate);
                }
            }
        }

        return candidates;
    }

    /// <summary>
    /// Формат названия (1 штучный, 2 весовой, 3 денежный) — по эталону. Величины сравниваются
    /// ТОЛЬКО по измерителю: у составного рядом с количеством лежат масса и номинал частей, и
    /// складывать их с количеством нельзя.
    /// </summary>
    private static int ReserveFormatOf(OleDbConnection conn, OleDbTransaction tx, ReserveCandidate c)
    {
        var format = ReadTraits(conn, tx, c.ObjRef).Format;
        if (ObjectTraits.IsKnownFormat(format))
        {
            return format;
        }

        // Эталон ещё не знает формата — по числам самого объекта: первый ненулевой из нештучных
        // (в хранимых долях), иначе штучный.
        var abs = c.Amounts.Abs();
        return (Measures.All.FirstOrDefault(m => !m.IsPiece && m.Units(abs[m]) > 0) ?? Measures.Qty).Format;
    }

    /// <summary>Величина объекта по модулю — по измерителю формата.</summary>
    private static decimal ReserveAmountOf(ReserveCandidate c, int format)
    {
        var m = Measures.ByFormat(format) ?? Measures.Qty;
        return m.Round(Math.Abs(c.Amounts.Value(m)));
    }

    /// <summary>
    /// Доля объекта величиной <paramref name="part"/> из <paramref name="whole"/> — положительными
    /// числами: измеритель ровно, прочие показатели (масса и номинал у штучного составного) — в той
    /// же доле. У нештучного количества нет (решение пользователя, 26.09.2026).
    /// </summary>
    private static Amounts ReservePartAmounts(ReserveCandidate c, int format, decimal part, decimal whole)
    {
        var own = Measures.ByFormat(format) ?? Measures.Qty;
        var factor = whole == 0m ? 1m : part / whole;
        var result = c.Amounts.Abs().Scale(factor).With(own, part);
        // Количество — только у штучного.
        return own.IsPiece ? result : result.With(Measures.Qty, null);
    }

    /// <summary>
    /// Можно ли отложить под основание НУЖНУЮ ЧАСТЬ положительного объекта. Составной при изъятии
    /// части не режется (решение пользователя, 11.09.2026): часть массы или номинала у него взять
    /// нельзя — такая пара не складывается, ищется следующая.
    /// </summary>
    private static bool ReserveCutAllowed(OleDbConnection conn, OleDbTransaction tx, ReserveCandidate pos,
        int format, decimal want)
    {
        var have = ReserveAmountOf(pos, format);
        if (want >= have || ReadTraits(conn, tx, pos.ObjRef).Structure != 2)
        {
            return true;
        }

        // Часть — по всем измерителям; показатель, которого у части нет, берётся у самого объекта
        // (как прежде у тройки: «q ?? pos.Qty»). Этап 3, 27.09.2026.
        var part = ReservePartAmounts(pos, format, want, have);
        var taken = pos.Amounts;
        foreach (var m in Measures.All)
        {
            taken = taken.With(m, part[m] ?? pos.Amounts[m]);
        }

        try
        {
            ForbidPartialComposite(conn, tx, pos.ObjRef, composite: true, pos.Amounts, taken);
            return true;
        }
        catch (AutoMergeStructureException)
        {
            return false;   // проверка только читает — транзакция не тронута
        }
    }

    /// <summary>Момент регистрации блока — момент служебных операций резервирования.</summary>
    private static DateTime BlockRegistrationOf(OleDbConnection conn, OleDbTransaction tx, int blockId)
    {
        using var cmd = new OleDbCommand(
            "SELECT [Дата регистрации] FROM [Операционные блоки] WHERE [ID] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = blockId;
        var v = cmd.ExecuteScalar();
        return Sec(v is null or DBNull ? AL.Services.AppClock.Now : Convert.ToDateTime(v));
    }

    /// <summary>
    /// АВТО-РЕЗЕРВИРОВАНИЕ ОБЪЕКТОВ БЛОКА (решение пользователя, 17.09.2026) — по аналогии с
    /// авто-соединением: всякий объект, появившийся в этом блоке, ищет своего двойника.
    /// • Новый ОТРИЦАТЕЛЬНЫЙ плановый (необязательство либо обязательство отдать) — одноимённый
    ///   свободный ФАКТИЧЕСКИЙ объект того же субъекта, появившийся не позже срока отрицательного.
    ///   Порядок — метод выбытия (ФИФО/ЛИФО).
    /// • Новый ПОЛОЖИТЕЛЬНЫЙ фактический — одноимённый свободный отрицательный плановый со сроком
    ///   не раньше появления объекта; ближний срок первым.
    /// РЕЗЕРВИРУЮТСЯ РАВНЫЕ ВЕЛИЧИНЫ: большая половина авто-разрезается (штучная — авто-разделяется),
    /// и её свободный остаток ищет следующего двойника, пока они есть.
    ///
    /// Зовётся В КОНЦЕ операции, после авто-соединения: резервируется уже сложенная куча.
    /// <paramref name="skipNames"/> — названия, у которых пользователь в этой операции резерв
    /// снял («Изменить» → «Свободно»): ставить его тут же снова значило бы не услышать выбор.
    /// «Отменить» прохода не зовёт: отмена возвращает прежнее, а не заводит новое.
    /// </summary>
    private void AutoReserveOfBlock(OleDbConnection conn, OleDbTransaction tx, int blockId,
        ISet<(int Subj, int ObjRef)>? skipNames = null, bool batchIncoming = false)
    {
        // Конец операции – здесь же сверка абстрактного формата (решение пользователя, 04.10.2026).
        GuardAbstractOfBlock(conn, tx, blockId);
        GuardSubjectOfBlock(conn, tx, blockId);   // субъектный формат (05.10.2026)

        // ОБМЕН: Рв и Ов отданного – на полученное (решение пользователя, 08.10.2026); до резервирования: его
        // авто-изменение переносит их на преемника.
        CarryGivenWorkOfBlock(conn, tx, blockId);

        // «Работа выполнена» – в Ов объекта-субъекта текущего субъекта (решение пользователя, 08.10.2026, п. 4).
        WriteLabourOfBlock(conn, tx, blockId);

        AutoReservePairsOfBlock(conn, tx, blockId, skipNames, batchIncoming);

        // Труд ОТДАВАЕМОЙ ВЕЩИ – НА ПОЛОЖИТЕЛЬНОЕ ОБЯЗАТЕЛЬСТВО СДЕЛКИ (решение пользователя, 10.10.2026): после резервирования –
        // связь вещи со сделкой знает только резерв.
        RedirectReservedLaborOfBlock(conn, tx, blockId);
    }

    /// <summary>Авто-резервирование блока (см. AutoReserveOfBlock): пары по аналогии с авто-соединением.</summary>
    private void AutoReservePairsOfBlock(OleDbConnection conn, OleDbTransaction tx, int blockId,
        ISet<(int Subj, int ObjRef)>? skipNames, bool batchIncoming)
    {
        if (!ReserveEnabled || blockId <= 0)
        {
            return;
        }

        var time = BlockRegistrationOf(conn, tx, blockId);

        // Каждая пара рождает новые объекты блока (половины), поэтому список перечитывается.
        // Всякая пара убавляет свободную величину, так что проход конечен; предел — страховка.
        for (var round = 0; round < 10000; round++)
        {
            var incoming = IncomingOfBlock(conn, tx, blockId);
            var candidates = batchIncoming ? ReadIncomingReserveCandidates(conn, tx, incoming) : null;
            var paired = false;
            foreach (var id in incoming.OrderBy(x => x))
            {
                var me = candidates is null
                    ? ReadReserveCandidate(conn, tx, id)
                    : candidates.GetValueOrDefault(id);
                if (me is null || skipNames?.Contains((me.Subj, me.ObjRef)) == true)
                {
                    continue;
                }

                var format = ReserveFormatOf(conn, tx, me);
                if (ReserveAmountOf(me, format) <= 0m)
                {
                    continue;
                }

                ReserveCandidate? partner;
                if (me.Planned && me.Negative)
                {
                    // НЕОБЯЗАТЕЛЬСТВО АВТОМАТИЧЕСКИ НЕ РЕЗЕРВИРУЕТСЯ (решение пользователя, 01.10.2026): к вещи
                    // его привязывает только будущее «Удалить» самой вещи; созданное без привязки живёт само
                    // по себе (иначе утеря резерва вещью удалила бы и его).
                    if (IsNonObligationGround(conn, tx, me.Id))
                    {
                        continue;
                    }

                    partner = FindReservePositive(conn, tx, me, format);
                }
                else if (!me.Planned && !me.Negative)
                {
                    partner = FindReserveNegative(conn, tx, me, format);
                }
                else
                {
                    continue;   // ожидаемое поступление резерва не несёт
                }

                if (partner is null)
                {
                    continue;
                }

                if (me.Negative)
                {
                    PairReserve(conn, tx, blockId, me, partner, format, time, incoming);
                }
                else
                {
                    PairReserve(conn, tx, blockId, partner, me, format, time, incoming);
                }

                paired = true;
                break;
            }

            if (!paired)
            {
                return;
            }
        }
    }

    /// <summary>Двойник отрицательного: свободный фактический тёзка (см. AutoReserveOfBlock).</summary>
    private static ReserveCandidate? FindReservePositive(OleDbConnection conn, OleDbTransaction tx,
        ReserveCandidate neg, int format)
    {
        var lifo = Lots.Method(AL.Services.UserSettings.Current.WriteOffMethod) == Lots.Lifo;
        var order = lifo ? "DESC" : "ASC";
        var ids = new List<int>();
        using (var cmd = new OleDbCommand(
            "SELECT [ID] FROM [Объекты] WHERE [Субъект] = ? AND [Объект] = ? AND [Плановый] = False " +
            $"AND [Дата выбытия] IS NULL AND {ObjectReserve.FreeWhere()} AND [Дата создания] <= ? " +
            // Ни одного отрицательного показателя — по всем измерителям (этап 3, 27.09.2026).
            $"AND {NonNegativeWhereSql()} " +
            $"ORDER BY [Дата создания] {order}, [ID] {order}", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = neg.Subj;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = neg.ObjRef;
            cmd.Parameters.Add("?", OleDbType.DBTimeStamp).Value = neg.Created;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                ids.Add(Convert.ToInt32(r[0]));
            }
        }

        var want = ReserveAmountOf(neg, format);
        foreach (var id in ids)
        {
            var pos = ReadReserveCandidate(conn, tx, id);
            if (pos is not null && ReserveAmountOf(pos, format) > 0m
                && ReserveCutAllowed(conn, tx, pos, format, want))
            {
                return pos;
            }
        }

        return null;
    }

    /// <summary>Двойник положительного: свободный отрицательный плановый тёзка (см. AutoReserveOfBlock).</summary>
    private static ReserveCandidate? FindReserveNegative(OleDbConnection conn, OleDbTransaction tx,
        ReserveCandidate pos, int format)
    {
        var ids = new List<int>();
        using (var cmd = new OleDbCommand(
            "SELECT [ID] FROM [Объекты] WHERE [Субъект] = ? AND [Объект] = ? AND [Плановый] = True " +
            $"AND [Дата выбытия] IS NULL AND {ObjectReserve.FreeWhere()} AND [Дата создания] >= ? " +
            // Хоть один отрицательный показатель — по всем измерителям (этап 3, 27.09.2026).
            $"AND {AnyNegativeWhereSql()} " +
            // ТОЛЬКО ОБЯЗАТЕЛЬСТВА: необязательство автоматически не резервируется (решение пользователя,
            // 01.10.2026) – созданное без привязки к вещи живёт само по себе.
            "AND [Контрагент] IS NOT NULL AND [Контрагент] <> 0 " +
            "ORDER BY [Дата создания] ASC, [ID] ASC", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = pos.Subj;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = pos.ObjRef;
            cmd.Parameters.Add("?", OleDbType.DBTimeStamp).Value = pos.Created;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                ids.Add(Convert.ToInt32(r[0]));
            }
        }

        foreach (var id in ids)
        {
            var neg = ReadReserveCandidate(conn, tx, id);
            if (neg is not null && ReserveAmountOf(neg, format) > 0m
                && ReserveCutAllowed(conn, tx, pos, format, ReserveAmountOf(neg, format)))
            {
                return neg;
            }
        }

        return null;
    }

    /// <summary>
    /// ЗАРЕЗЕРВИРОВАТЬ ПАРУ РАВНЫМИ ВЕЛИЧИНАМИ (решение пользователя, 17.09.2026). Большая половина
    /// делится прежним порядком: авто-разрезание (штучная — авто-разделение) даёт две свободные
    /// части, авто-изменение ставит на место нужной такую же, со ссылкой. Равная величина — только
    /// авто-изменение; объект, рождённый в этом же блоке, получает ссылку прямо (как основание
    /// плановой сделки): подменять новорождённого ещё одним было бы пустой записью.
    /// </summary>
    private void PairReserve(OleDbConnection conn, OleDbTransaction tx, int blockId,
        ReserveCandidate neg, ReserveCandidate pos, int format, DateTime time, ISet<int> bornInBlock)
    {
        var negAmount = ReserveAmountOf(neg, format);
        var posAmount = ReserveAmountOf(pos, format);

        // Доли — величинами по всем измерителям (этап 3, 27.09.2026).
        int reserveId;
        if (posAmount > negAmount)
        {
            var part = ReservePartAmounts(pos, format, negAmount, posAmount);
            reserveId = ReserveObjectForGround(conn, tx, blockId, pos.Id, time, wholeObject: false, part);
        }
        else
        {
            reserveId = bornInBlock.Contains(pos.Id)
                ? pos.Id
                : ReserveObjectForGround(conn, tx, blockId, pos.Id, time, wholeObject: true, Amounts.Empty);
        }

        int groundId;
        if (negAmount > posAmount)
        {
            var part = ReservePartAmounts(neg, format, posAmount, negAmount);
            groundId = SplitGroundAndReserve(conn, tx, blockId, neg.Id, time, part);
        }
        else
        {
            groundId = bornInBlock.Contains(neg.Id)
                ? neg.Id
                : ReplaceWithReservedCopy(conn, tx, blockId, neg.Id, time);
        }

        LinkReserve(conn, tx, reserveId, groundId);
    }

    /// <summary>
    /// ЗАРЕЗЕРВИРОВАТЬ ИМЕННО ЭТУ ПАРУ, без подбора: продолжение резерва после частичной
    /// актуализации — недоизъятый план и остаток вещи. Величины уравниваются тем же порядком.
    /// </summary>
    private void PairReserveByIds(OleDbConnection conn, OleDbTransaction tx, int blockId, int negId, int posId)
    {
        if (!ReserveEnabled)
        {
            return;
        }

        var neg = ReadReserveCandidate(conn, tx, negId);
        var pos = ReadReserveCandidate(conn, tx, posId);
        if (neg is null || pos is null || !neg.Negative || pos.Negative || pos.Planned)
        {
            return;
        }

        var format = ReserveFormatOf(conn, tx, pos);
        if (ReserveAmountOf(neg, format) <= 0m || ReserveAmountOf(pos, format) <= 0m
            || !ReserveCutAllowed(conn, tx, pos, format, ReserveAmountOf(neg, format)))
        {
            return;
        }

        PairReserve(conn, tx, blockId, neg, pos, format, BlockRegistrationOf(conn, tx, blockId),
            IncomingOfBlock(conn, tx, blockId));
    }
}
