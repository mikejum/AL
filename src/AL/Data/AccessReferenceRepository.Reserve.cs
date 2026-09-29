using System;
using System.Data.OleDb;
using System.Linq;

namespace AL.Data;

/// <summary>
/// РЕЗЕРВИРОВАНИЕ: поле-ссылка «Зарезервировано» (см. <see cref="ObjectReserve"/>) — заведение
/// столбца и работа со взаимными ссылками. Записи идут внутри ЧУЖОЙ транзакции: связь — часть
/// той же операции, что и сами объекты.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>Столбец резерва проверен в этом сеансе (проверка — раз за запуск).</summary>
    private bool _reserveColumnChecked;

    /// <summary>
    /// ЗАВЕСТИ СТОЛБЕЦ «Зарезервировано», ЕСЛИ ЕГО НЕТ. Схема живёт в эталоне базы, но рабочие
    /// базы, начатые раньше, этого столбца не имеют, а его читает и пишет всякая операция над
    /// объектами, — поэтому проверка стоит при первом же открытии соединения (как у столбцов
    /// свойств названия и таблицы партий). Пометка ставится ДО проверки: заведение само
    /// открывает соединение, и повторный вход сюда не зацикливается.
    /// </summary>
    private void EnsureReserveColumn()
    {
        if (_reserveColumnChecked)
        {
            return;
        }

        _reserveColumnChecked = true;
        try
        {
            bool exists;
            using (var conn = new OleDbConnection(ConnectionString))
            {
                conn.Open();
                var existing = ColumnNamesOf(conn, ObjectReserve.Table).ToList();
                if (existing.Count == 0)
                {
                    // Таблицы ещё нет (база не создана) — проверим при следующем обращении.
                    _reserveColumnChecked = false;
                    return;
                }

                exists = existing.Any(c => string.Equals(c, ObjectReserve.Column, StringComparison.OrdinalIgnoreCase));
            }

            if (!exists)
            {
                // LONG — ключ другого объекта. Значения по умолчанию не задаём: пустое поле
                // читается как «Свободно» (см. ObjectReserve.KeyOf), и старые записи менять
                // незачем.
                ExecuteDdl($"ALTER TABLE {Q(ObjectReserve.Table)} ADD COLUMN {Q(ObjectReserve.Column)} LONG");
            }
        }
        catch
        {
            _reserveColumnChecked = false; // не вышло — попробуем при следующем обращении
        }
    }

    /// <summary>На какой объект ссылается этот (0 — свободен либо его уже нет).</summary>
    private static int ReadReserve(OleDbConnection conn, OleDbTransaction? tx, int objectId)
    {
        if (objectId <= 0)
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

        using var cmd = new OleDbCommand(
            $"UPDATE {Q(ObjectReserve.Table)} SET {Q(ObjectReserve.Column)} = ? WHERE [ID] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = key == ObjectReserve.Free ? DBNull.Value : key;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        cmd.ExecuteNonQuery();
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
    /// РАЗВЯЗАТЬ: снять ссылку у объекта и у той половины, которая отвечает ему взаимностью.
    /// Чужую ссылку не трогаем: она может указывать на другой, ещё живой резерв.
    /// </summary>
    private static void UnlinkReserve(OleDbConnection conn, OleDbTransaction tx, int objectId)
    {
        var other = ReadReserve(conn, tx, objectId);
        if (other != ObjectReserve.Free && ReadReserve(conn, tx, other) == objectId)
        {
            WriteReserve(conn, tx, other, ObjectReserve.Free);
        }

        WriteReserve(conn, tx, objectId, ObjectReserve.Free);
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

        int? remQty, groundQty;
        double? remMass, groundMass;
        decimal? remSum, groundSum;

        (remQty, remMass, remSum) = AmountsOf(conn, tx, remainderId);
        (groundQty, groundMass, groundSum) = AmountsOf(conn, tx, ground);

        var remainder = Magnitude(remQty, remMass, remSum);
        var promised = Magnitude(groundQty, groundMass, groundSum);
        if (promised <= remainder)
        {
            return;   // основание и так не больше того, что осталось
        }

        var covered = SplitGroundAndReserve(conn, tx, blockId, ground, operationTime,
            remQty, remMass, remSum);
        if (covered != ground)
        {
            LinkReserve(conn, tx, remainderId, covered);
        }
    }

    /// <summary>Числовые величины объекта (для сравнения резерва с основанием).</summary>
    private static (int? Qty, double? Mass, decimal? Sum) AmountsOf(
        OleDbConnection conn, OleDbTransaction? tx, int objectId)
    {
        using var cmd = new OleDbCommand(
            "SELECT [Количество], [Масса], [Сумма] FROM [Объекты] WHERE [ID] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        using var r = cmd.ExecuteReader();
        return r.Read()
            ? (ToIntOrNull(r["Количество"]), ToDoubleOrNull(r["Масса"]), ToDecimalOrNull(r["Сумма"]))
            : (null, null, null);
    }

    /// <summary>Величина объекта по модулю: измеритель у резерва и основания один и тот же.</summary>
    private static decimal Magnitude(int? qty, double? mass, decimal? sum)
        => (decimal)Math.Abs(qty ?? 0) + (decimal)Math.Abs(mass ?? 0d) + Math.Abs(sum ?? 0m);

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
        int? qty, inherits, counterparty;
        double? mass;
        decimal? sum;
        bool composite, complex, planned;
        DateTime created;
        using (var cmd = new OleDbCommand(
            $"SELECT [Субъект], [Объект], [Количество], [Масса], [Сумма], {ObjectTraits.CompositeOfObjectSql()}, " +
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
            qty = ToIntOrNull(r["Количество"]);
            mass = ToDoubleOrNull(r["Масса"]);
            sum = ToDecimalOrNull(r["Сумма"]);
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
        InsertTx(conn, tx, TblRecords,
            ("Фаза", OleDbType.Integer, expenseId), ("Объект", OleDbType.Integer, objectId));
        SetDeparted(conn, tx, TblObjects, objectId, operationTime);

        var incomeId = InsertTx(conn, tx, TblPhase,
            ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));

        // Копия точная: труд, «Наследует», срок и контрагент переносятся — объект тот же, ушёл
        // только резерв. У планового «Дата создания» — СРОК, его подменять нельзя.
        var freeId = InsertTx(conn, tx, TblObjects,
            ("Субъект", OleDbType.Integer, subj),
            ("Объект", OleDbType.Integer, objRef),
            ("Дата создания", OleDbType.DBTimeStamp, planned ? created : operationTime),
            ("Количество", OleDbType.Integer, qty),
            ("Масса", OleDbType.Double, RoundMass(mass)),
            ("Сумма", OleDbType.Currency, sum),
            (WorkTimeRule.Column, OleDbType.Double, ReadWorkTime(conn, tx, objectId)),
            ("Составной", OleDbType.Boolean, composite),
            ("Сложный", OleDbType.Boolean, complex),
            ("Плановый", OleDbType.Boolean, planned),
            ("Наследует", OleDbType.Integer, inherits),
            ("Контрагент", OleDbType.Integer, counterparty));
        InsertTx(conn, tx, TblRecords,
            ("Фаза", OleDbType.Integer, incomeId), ("Объект", OleDbType.Integer, freeId));

        // Освобождённый объект — обычный, и с одноимёнными свободными соединяется в общем порядке
        // (решение пользователя): держать его особняком больше не за что. А идущий под резерв
        // не соединяется ни с кем (п. 8 ТЗ) — соединять нечего.
        if (!reserved)
        {
            MergeIdentical(conn, tx, subj, blockId, operationTime, freeId, objRef,
                planned ? created : operationTime,
                qty ?? 0, mass ?? 0d, sum ?? 0m, isFuture: planned);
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
    private void ReleasePartnerReserve(OleDbConnection conn, OleDbTransaction tx, int blockId,
        int objectId, DateTime operationTime)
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

        ReplaceWithFreeCopy(conn, tx, blockId, other, operationTime);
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
    private int SplitGroundForReserve(OleDbConnection conn, OleDbTransaction tx, int blockId,
        int groundId, DateTime operationTime, int? coveredQty, double? coveredMass, decimal? coveredSum)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";

        int subj, objRef;
        int? qty, counterparty;
        double? mass;
        decimal? sum;
        bool composite, complex;
        DateTime term;
        using (var cmd = new OleDbCommand(
            $"SELECT [Субъект], [Объект], [Количество], [Масса], [Сумма], {ObjectTraits.CompositeOfObjectSql()}, " +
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
            qty = ToIntOrNull(r["Количество"]);
            mass = ToDoubleOrNull(r["Масса"]);
            sum = ToDecimalOrNull(r["Сумма"]);
            composite = r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]);
            complex = r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]);
            term = r["Дата создания"] is null or DBNull ? operationTime : Convert.ToDateTime(r["Дата создания"]);
            counterparty = ToIntOrNull(r["Контрагент"]);
        }

        // Величины основания отрицательны; покрытая часть приходит положительной — приводим
        // обе к одному знаку, минус ставим только полю-измерителю (общий приём).
        var coveredQtyNeg = qty is null ? null : (int?)(-Math.Min(Math.Abs(qty.Value), Math.Abs(coveredQty ?? qty.Value)));
        var coveredMassNeg = mass is null ? null : (double?)(-Math.Min(Math.Abs(mass.Value), Math.Abs(coveredMass ?? mass.Value)));
        var coveredSumNeg = sum is null ? null : (decimal?)(-Math.Min(Math.Abs(sum.Value), Math.Abs(coveredSum ?? sum.Value)));

        var restQty = qty is null ? null : (int?)(qty.Value - (coveredQtyNeg ?? 0));
        var restMass = mass is null ? null : (double?)(mass.Value - (coveredMassNeg ?? 0d));
        var restSum = sum is null ? null : (decimal?)(sum.Value - (coveredSumNeg ?? 0m));

        var hasRest = (restQty ?? 0) < 0 || (restMass ?? 0d) < -1e-9 || (restSum ?? 0m) < 0m;
        if (!hasRest)
        {
            return groundId; // резерв покрывает основание целиком — делить нечего
        }

        // У штучного объекта количество есть всегда и не меньше единицы — обеим половинам.
        if (qty is < 0)
        {
            coveredQtyNeg = Math.Min(-1, coveredQtyNeg ?? -1);
            restQty = Math.Min(-1, restQty ?? -1);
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
        InsertTx(conn, tx, TblRecords,
            ("Фаза", OleDbType.Integer, expenseId), ("Объект", OleDbType.Integer, groundId));
        SetDeparted(conn, tx, TblObjects, groundId, operationTime);

        var incomeId = InsertTx(conn, tx, TblPhase,
            ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, false));

        int WriteHalf(int? halfQty, double? halfMass, decimal? halfSum)
        {
            var id = InsertTx(conn, tx, TblObjects,
                ("Субъект", OleDbType.Integer, subj),
                ("Объект", OleDbType.Integer, objRef),
                // «Дата создания» планового объекта — СРОК: у половин он прежний.
                ("Дата создания", OleDbType.DBTimeStamp, term),
                ("Количество", OleDbType.Integer, halfQty),
                ("Масса", OleDbType.Double, halfMass is null ? null : RoundMass(halfMass)),
                ("Сумма", OleDbType.Currency, halfSum),
                ("Составной", OleDbType.Boolean, composite),
                ("Сложный", OleDbType.Boolean, complex),
                ("Плановый", OleDbType.Boolean, true),
                ("Контрагент", OleDbType.Integer, counterparty));
            InsertTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, incomeId), ("Объект", OleDbType.Integer, id));
            return id;
        }

        var coveredId = WriteHalf(coveredQtyNeg, coveredMassNeg, coveredSumNeg);
        WriteHalf(restQty, restMass, restSum);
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
    private int SplitGroundAndReserve(OleDbConnection conn, OleDbTransaction tx, int blockId,
        int groundId, DateTime operationTime, int? coveredQty, double? coveredMass, decimal? coveredSum)
    {
        var covered = SplitGroundForReserve(conn, tx, blockId, groundId, operationTime,
            coveredQty, coveredMass, coveredSum);
        if (covered == groundId)
        {
            return groundId;   // резерв покрывает основание целиком — делить нечего
        }

        var changed = ReplaceWithReservedCopy(conn, tx, blockId, covered, operationTime);
        return changed == 0 ? covered : changed;
    }

    /// <summary>
    /// ПОСТАВИТЬ ОБЪЕКТ В РЕЗЕРВ ПОД ОСНОВАНИЕ (решение пользователя, 12.09.2026).
    ///
    /// Резерв НЕ ВПИСЫВАЕТСЯ В ЖИВУЩИЙ ОБЪЕКТ: прежний объект выбывает, а вместо него встаёт
    /// такой же — тот, что понесёт ссылку на основание. Резервируется объект целиком — служебное
    /// «Изменить» (авто-изменение); резервируется часть — ДВЕ служебные операции: сперва
    /// «Разрезать»/«Разделить» (авто-разрезание) даёт две СВОБОДНЫЕ половины, затем авто-изменение
    /// ставит на место нужной такую же, со ссылкой. Остаток остаётся свободным.
    ///
    /// Служебная операция идёт В ТОТ ЖЕ БЛОК, что и главная (решение пользователя): «Отменить»
    /// снимает всю цепочку разом. Момент у неё — момент записи, а не срок: объект-то фактический.
    ///
    /// РЕЗЕРВИРУЕМ НЕ БОЛЬШЕ ТОГО, ЧТО ЕСТЬ. Замыслить будущее выбытие можно и на большую
    /// величину, чем в наличии (так решено прежде, см. DeleteObjectParts), а отложить можно
    /// только существующее: основание тогда покрыто резервом лишь частью.
    ///
    /// УЖЕ ЗАРЕЗЕРВИРОВАННЫЙ ОБЪЕКТ НЕ ТРОГАЕМ и возвращаем 0 — второго резерва у объекта не
    /// бывает; основание в этом случае пишется без связи, прежним порядком (п. 5а ТЗ).
    /// Ссылку пишет вызывающий (<see cref="LinkReserve"/>): ключ основания известен только
    /// после его вставки.
    /// </summary>
    private int ReserveObjectForGround(OleDbConnection conn, OleDbTransaction tx, int blockId,
        int sourceId, DateTime operationTime, bool wholeObject,
        int? wantQty, double? wantMass, decimal? wantSum)
        => ReserveObjectForGround(conn, tx, blockId, sourceId, operationTime, wholeObject,
            wantQty, wantMass, wantSum, out _);

    /// <summary>
    /// То же, но с ключом СВОБОДНОГО ОСТАТКА (0 — остатка нет): он обычный объект, и вызывающему
    /// бывает нужно поступить с ним как со всяким новым — например, авто-соединить с тёзками.
    /// </summary>
    private int ReserveObjectForGround(OleDbConnection conn, OleDbTransaction tx, int blockId,
        int sourceId, DateTime operationTime, bool wholeObject,
        int? wantQty, double? wantMass, decimal? wantSum, out int remainderObjectId)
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
        int? qty, inherits, counterparty;
        double? mass;
        decimal? sum;
        bool composite, complex, planned;
        DateTime created;
        using (var cmd = new OleDbCommand(
            $"SELECT [Субъект], [Объект], [Количество], [Масса], [Сумма], {ObjectTraits.CompositeOfObjectSql()}, " +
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
            qty = ToIntOrNull(r["Количество"]);
            mass = ToDoubleOrNull(r["Масса"]);
            sum = ToDecimalOrNull(r["Сумма"]);
            composite = r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]);
            complex = r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]);
            planned = r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]);
            inherits = ToIntOrNull(r["Наследует"]);
            created = r["Дата создания"] is null or DBNull ? operationTime : Convert.ToDateTime(r["Дата создания"]);
            counterparty = ToIntOrNull(r["Контрагент"]);
        }

        var takenQty = qty is null ? null : (int?)Math.Max(0, Math.Min(qty.Value, wantQty ?? qty.Value));
        var takenMass = mass is null ? null : (double?)Math.Max(0d, Math.Min(mass.Value, wantMass ?? mass.Value));
        var takenSum = sum is null ? null : (decimal?)Math.Max(0m, Math.Min(sum.Value, wantSum ?? sum.Value));

        var remQty = qty is null ? null : (int?)(qty.Value - (takenQty ?? 0));
        var remMass = mass is null ? null : (double?)(mass.Value - (takenMass ?? 0d));
        var remSum = sum is null ? null : (decimal?)(sum.Value - (takenSum ?? 0m));

        var hasRemainder = (remQty ?? 0) > 0 || (remMass ?? 0d) > 1e-9 || (remSum ?? 0m) > 0m;

        // Количество — только у штучного (по формату эталона; решение пользователя, 26.09.2026): у
        // весового и денежного его нет, обе половины пишутся без него; у штучного при делении по
        // массе обе половины получают не меньше единицы — общий приём мест изъятия части.
        if (!IsPieceFormatTx(conn, tx, objRef, qty, mass, sum))
        {
            takenQty = null;
            remQty = null;
            hasRemainder = (remMass ?? 0d) > 1e-9 || (remSum ?? 0m) > 0m;
        }
        else if (hasRemainder && qty is > 0)
        {
            takenQty = Math.Max(1, takenQty ?? 0);
            remQty = Math.Max(1, remQty ?? 0);
        }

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
            InsertTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, expenseId), ("Объект", OleDbType.Integer, sourceId));
            SetDeparted(conn, tx, TblObjects, sourceId, operationTime);

            var incomeId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));

            // Точная копия прежнего: труд, «Наследует» и контрагент переносятся — объект тот же
            // (правило «б»), и место в иерархии он терять не должен.
            var wholeId = InsertTx(conn, tx, TblObjects,
                ("Субъект", OleDbType.Integer, subj),
                ("Объект", OleDbType.Integer, objRef),
                ("Дата создания", OleDbType.DBTimeStamp, newCreated),
                ("Количество", OleDbType.Integer, qty),
                ("Масса", OleDbType.Double, RoundMass(mass)),
                ("Сумма", OleDbType.Currency, sum),
                (WorkTimeRule.Column, OleDbType.Double, ReadWorkTime(conn, tx, sourceId)),
                ("Составной", OleDbType.Boolean, composite),
                ("Сложный", OleDbType.Boolean, complex),
                ("Плановый", OleDbType.Boolean, planned),
                ("Наследует", OleDbType.Integer, inherits),
                ("Контрагент", OleDbType.Integer, counterparty));
            InsertTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, incomeId), ("Объект", OleDbType.Integer, wholeId));

            return wholeId;
        }

        // АВТО-РАЗРЕЗАНИЕ: отделяется нужная часть, обе половины выходят СВОБОДНЫМИ — при
        // разрезании «Рз» меняться не может (решение пользователя, 12.09.2026). Резерв ставит
        // следующее за ним авто-изменение, в конце этой ветки.
        ForbidPartialComposite(conn, tx, objRef, composite, qty, takenQty, mass, takenMass, sum, takenSum);

        var splitSourceId = sourceId;

        // Измеритель читаем ДО обнуления массы: после него весовой объект сошёл бы за штучный.
        var splitNum = SplitOpNumber(IsPieceObjectTx(conn, tx, splitSourceId));

        // Массы для деления труда запоминаем тоже до обнуления — иначе весь труд достался бы
        // одной половине.
        var wTaken = takenMass ?? 0d;
        var wRem = remMass ?? 0d;

        // Массы может не хватить обеим половинам хотя бы на 0,0001 — тогда сперва служебное
        // «Изменить» обнуляет её (общий приём, см. изъятие частей).
        if (MassUnits(mass) > 0 && MassUnits(mass) < 2)
        {
            splitSourceId = AutoZeroMass(conn, tx, blockId, splitSourceId, operationTime, planned);
            takenMass = 0d;
            remMass = 0d;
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
        InsertTx(conn, tx, TblRecords,
            ("Фаза", OleDbType.Integer, splitExpense), ("Объект", OleDbType.Integer, splitSourceId));
        SetDeparted(conn, tx, TblObjects, splitSourceId, operationTime);

        var splitIncome = InsertTx(conn, tx, TblPhase,
            ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, false));

        // Труд делится вместе с объектом (правило «б»): и резерву, и остатку — своя доля.
        var work = SplitWork(ReadWorkTime(conn, tx, splitSourceId), new[]
        {
            (double)(takenQty ?? 0) + wTaken + (double)(takenSum ?? 0m),
            (double)(remQty ?? 0) + wRem + (double)(remSum ?? 0m)
        });

        var reservedId = InsertTx(conn, tx, TblObjects,
            ("Субъект", OleDbType.Integer, subj),
            ("Объект", OleDbType.Integer, objRef),
            ("Дата создания", OleDbType.DBTimeStamp, newCreated),
            ("Количество", OleDbType.Integer, takenQty),
            ("Масса", OleDbType.Double, RoundMass(takenMass)),
            ("Сумма", OleDbType.Currency, takenSum),
            (WorkTimeRule.Column, OleDbType.Double, work[0]),
            ("Составной", OleDbType.Boolean, composite),
            ("Сложный", OleDbType.Boolean, complex),
            ("Плановый", OleDbType.Boolean, planned),
            ("Контрагент", OleDbType.Integer, counterparty));
        InsertTx(conn, tx, TblRecords,
            ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, reservedId));

        var remainderId = InsertTx(conn, tx, TblObjects,
            ("Субъект", OleDbType.Integer, subj),
            ("Объект", OleDbType.Integer, objRef),
            ("Дата создания", OleDbType.DBTimeStamp, newCreated),
            ("Количество", OleDbType.Integer, remQty),
            ("Масса", OleDbType.Double, RoundMass(remMass)),
            ("Сумма", OleDbType.Currency, remSum),
            (WorkTimeRule.Column, OleDbType.Double, work[1]),
            ("Составной", OleDbType.Boolean, composite),
            ("Сложный", OleDbType.Boolean, complex),
            ("Плановый", OleDbType.Boolean, planned),
            ("Контрагент", OleDbType.Integer, counterparty));
        InsertTx(conn, tx, TblRecords,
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

    /// <summary>Живой свободный объект — участник подбора пары для резерва.</summary>
    private sealed record ReserveCandidate(int Id, int Subj, int ObjRef, int? Qty, double? Mass,
        decimal? Sum, bool Planned, DateTime Created)
    {
        /// <summary>Отрицательный: необязательство либо обязательство отдать.</summary>
        public bool Negative => (Qty ?? 0) < 0 || (Mass ?? 0d) < 0d || (Sum ?? 0m) < 0m;
    }

    /// <summary>Объект как участник подбора; null — выбыл или уже зарезервирован.</summary>
    private static ReserveCandidate? ReadReserveCandidate(OleDbConnection conn, OleDbTransaction tx, int id)
    {
        using var cmd = new OleDbCommand(
            "SELECT [Субъект], [Объект], [Количество], [Масса], [Сумма], [Плановый], [Дата создания] " +
            $"FROM [Объекты] WHERE [ID] = ? AND [Дата выбытия] IS NULL AND {ObjectReserve.FreeWhere()}",
            conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
        using var r = cmd.ExecuteReader();
        if (!r.Read() || r["Объект"] is null or DBNull || r["Дата создания"] is null or DBNull)
        {
            return null;
        }

        return new ReserveCandidate(id,
            r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]),
            Convert.ToInt32(r["Объект"]),
            ToIntOrNull(r["Количество"]), ToDoubleOrNull(r["Масса"]), ToDecimalOrNull(r["Сумма"]),
            r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]),
            Sec(Convert.ToDateTime(r["Дата создания"])));
    }

    /// <summary>
    /// Формат названия (1 штучный, 2 весовой, 3 денежный) — по эталону. Величины сравниваются
    /// ТОЛЬКО по измерителю: у составного рядом с количеством лежат масса и номинал частей, и
    /// складывать их с количеством нельзя.
    /// </summary>
    private static int ReserveFormatOf(OleDbConnection conn, OleDbTransaction tx, ReserveCandidate c)
    {
        var format = ReadTraits(conn, tx, c.ObjRef).Format;
        if (format is >= 1 and <= 3)
        {
            return format;
        }

        // Эталон ещё не знает формата — по числам самого объекта.
        return MassUnits(Math.Abs(c.Mass ?? 0d)) > 0 ? 2 : (c.Sum ?? 0m) != 0m ? 3 : 1;
    }

    /// <summary>Величина объекта по модулю — по измерителю формата.</summary>
    private static decimal ReserveAmountOf(ReserveCandidate c, int format) => format switch
    {
        2 => Math.Round((decimal)Math.Abs(c.Mass ?? 0d), 4),
        3 => Math.Abs(c.Sum ?? 0m),
        _ => Math.Abs(c.Qty ?? 0)
    };

    /// <summary>
    /// Доля объекта величиной <paramref name="part"/> из <paramref name="whole"/> — положительными
    /// числами: измеритель ровно, прочие показатели (масса и номинал у штучного составного) — в той
    /// же доле. У нештучного количества нет (решение пользователя, 26.09.2026).
    /// </summary>
    private static (int? Qty, double? Mass, decimal? Sum) ReservePartOf(ReserveCandidate c, int format,
        decimal part, decimal whole)
    {
        var factor = whole == 0m ? 1m : part / whole;
        int? qty = format == 1 ? (int)part : null;
        double? mass = format == 2 ? (double)part
            : c.Mass is null ? null : RoundMass(Math.Abs(c.Mass.Value) * (double)factor);
        decimal? sum = format == 3 ? part
            : c.Sum is null ? null : Math.Round(Math.Abs(c.Sum.Value) * factor, 2);
        return (qty, mass, sum);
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

        var (q, m, s) = ReservePartOf(pos, format, want, have);
        try
        {
            ForbidPartialComposite(conn, tx, pos.ObjRef, composite: true, pos.Qty, q ?? pos.Qty,
                pos.Mass, m ?? pos.Mass, pos.Sum, s ?? pos.Sum);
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
        ISet<(int Subj, int ObjRef)>? skipNames = null)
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
            var paired = false;
            foreach (var id in incoming.OrderBy(x => x))
            {
                var me = ReadReserveCandidate(conn, tx, id);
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
            "AND ([Количество] IS NULL OR [Количество] >= 0) AND ([Масса] IS NULL OR [Масса] >= 0) " +
            "AND ([Сумма] IS NULL OR [Сумма] >= 0) " +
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
            "AND ([Количество] < 0 OR [Масса] < 0 OR [Сумма] < 0) " +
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

        int reserveId;
        if (posAmount > negAmount)
        {
            var (q, m, s) = ReservePartOf(pos, format, negAmount, posAmount);
            reserveId = ReserveObjectForGround(conn, tx, blockId, pos.Id, time, wholeObject: false, q, m, s);
        }
        else
        {
            reserveId = bornInBlock.Contains(pos.Id)
                ? pos.Id
                : ReserveObjectForGround(conn, tx, blockId, pos.Id, time, wholeObject: true, null, null, null);
        }

        int groundId;
        if (negAmount > posAmount)
        {
            var (q, m, s) = ReservePartOf(neg, format, posAmount, negAmount);
            groundId = SplitGroundAndReserve(conn, tx, blockId, neg.Id, time, q, m, s);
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
