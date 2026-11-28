using System.Data;
using System.Data.OleDb;
using AL.Services;

namespace AL.Data;

/// <summary>
/// АКТУАЛИЗАЦИЯ ПЛАНОВЫХ ОБЪЕКТОВ.
///
/// Часть общего класса доступа к базе: файл AccessReferenceRepository.cs разросся до
/// пятнадцати тысяч строк, и разбирать в нём что-либо стало нельзя. Деление ПО СМЫСЛУ,
/// а не по размеру: в одной части — одно дело.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    public void ActualizeObject(object objectId)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";
        const string CatalogObjects = "Справочник объектов";

        var oid = Convert.ToInt32(objectId);
        var step = "старт";

        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            // Прочитать актуализируемый объект (копируем всё «в точности»). Значения
            // приводим к точным CLR-типам под параметры (иначе ACE: «Data type mismatch»).
            int subj, objRef, contra;
            DateTime editDate;
            // Величины — по всем измерителям (этап 3 «новых измерителей», 27.09.2026).
            Amounts amounts;
            bool composite, complex;

            step = "чтение объекта";
            using (var cmd = new OleDbCommand(
                $"SELECT [Субъект], [Объект], [Дата создания], {Measures.ColumnsSql()}, " +
                $"{ObjectTraits.CompositeOfObjectSql()}, {ObjectTraits.ComplexOfObjectSql()}, [Контрагент] FROM {Q(TblObjects)} WHERE [ID] = ?", conn, tx))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = oid;
                using var r = cmd.ExecuteReader();
                if (!r.Read())
                {
                    throw new InvalidOperationException("Объект не найден.");
                }

                subj = Convert.ToInt32(r["Субъект"]);
                objRef = Convert.ToInt32(r["Объект"]);
                editDate = Convert.ToDateTime(r["Дата создания"]);
                amounts = Amounts.Read(r);
                contra = r["Контрагент"] is null or DBNull ? 0 : Convert.ToInt32(r["Контрагент"]);
                composite = r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]);
                complex = r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]);
            }

            // Название — для комментария операции.
            step = "чтение названия";
            string name;
            using (var cmd = new OleDbCommand(
                $"SELECT [Название] FROM {Q(CatalogObjects)} WHERE [ID] = ?", conn, tx))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
                var v = cmd.ExecuteScalar();
                name = v is null or DBNull ? string.Empty : v.ToString() ?? string.Empty;
            }

            // Операция «Актуализировать» (Номер операции 10), по действию пользователя.
            // ACE (Jet) не хранит доли секунды: дату с миллисекундами он отвергает
            // с «Data type mismatch», поэтому округляем «сейчас» до секунд.
            var opDate = AppClock.Now;
            opDate = opDate.AddTicks(-(opDate.Ticks % TimeSpan.TicksPerSecond));

            step = "блок";
            var blockId = InsertTx(conn, tx, "Операционные блоки",
                ("Дата регистрации", OleDbType.DBTimeStamp, opDate),
                ("Действие", OleDbType.Integer, 10));

            step = "операция";
            var opId = InsertTx(conn, tx, TblOperations,
                ("Блок", OleDbType.Integer, blockId),
                ("Номер операции", OleDbType.Integer, 10),
                ("Создание", OleDbType.Integer, 0),
                ("Плановая", OleDbType.Boolean, false), // актуализация переводит в текущие
                // Актуализировать — ПОЛЬЗОВАТЕЛЬСКАЯ операция (Создание=0): её комментарий по
                // умолчанию берём из ПОЛЬЗОВАТЕЛЬСКИХ умолчаний (вкладка «Операции пользователя»,
                // 10 · Комментарий), а не из служебных. Запасной текст — если умолчание не задано.
                ("Комментарий", OleDbType.LongVarWChar,
                    OperationDefaults.ForComment(10)));

            // Фаза-расход: старый (будущий) объект выбывает.
            step = "фаза-расход";
            var causePhaseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId),
                ("Расход", OleDbType.Boolean, true));
            step = "группа-расход";
            InsertRowTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, causePhaseId), ("Объект", OleDbType.Integer, oid));
            step = "выбытие";
            SetDeparted(conn, tx, TblObjects, oid, editDate);

            // Точно такой же объект, но текущий (Плановый = False). «В точности» включает и
            // КОНТРАГЕНТА: план помнил, от кого объект ждётся, и факт обязан помнить то же.
            step = "новый объект";
            var newId = InsertTx(conn, tx, TblObjects, ObjectFields(amounts,
                ("Субъект", OleDbType.Integer, subj),
                ("Объект", OleDbType.Integer, objRef),
                ("Дата создания", OleDbType.DBTimeStamp, editDate),
                // ФАКТ НАСЛЕДУЕТ ТРУД ПЛАНА (правило «г»). Связь план↔факт актуализация рвёт
                // (правило пользователя), но вложенный труд — не связь, а свойство самой
                // вещи: обещали изделие, в которое вложено шесть часов, — столько же в нём и
                // пришло. Единственное место, где число переходит через этот разрыв.
                (WorkTimeRule.Column, OleDbType.Double, ReadLabor(conn, tx, oid)),
                ("Составной", OleDbType.Boolean, composite),
                ("Сложный", OleDbType.Boolean, complex),
                ("Плановый", OleDbType.Boolean, false),
                ("Контрагент", OleDbType.Integer, contra == 0 ? (object?)null : contra)));

            // Фаза-приход: новый (текущий) объект.
            step = "фаза-приход";
            var effectPhaseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId),
                ("Расход", OleDbType.Boolean, false));
            step = "группа-приход";
            InsertRowTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, effectPhaseId), ("Объект", OleDbType.Integer, newId));

            // АКТУАЛИЗАЦИЯ ОЖИДАЕМОГО — ЭТО И ЕСТЬ ФАКТ ПОЛУЧЕНИЯ: отправитель — контрагент,
            // от которого объект ждали (см. DealParty; без контрагента — не сделка, пусто).
            WriteDealParty(conn, tx, effectPhaseId, isExpense: false, contra);

            // Новые объекты операции ищут двойников для резерва (решение пользователя, 17.09.2026).
            AutoReserveOfBlock(conn, tx, blockId);

            CommitTx(conn, tx);
        }
        catch (Exception ex)
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw ex is AutoMergeStructureException
                ? new AutoMergeStructureException(ex.Message)
                : StepError(step, ex);
        }
    }

    /// <summary>
    /// Найти ПАРНЫЙ плановый объект у контрагента для СОВМЕСТНОЙ актуализации. Пара
    /// Передачи/Обмена создаётся в ОДНОМ операционном блоке, поэтому идём от планового объекта
    /// <paramref name="planObjectId"/> к его блоку (по приходной фазе) и в этом же блоке ищем
    /// плановый объект субъекта-контрагента (<paramref name="counterpartySubj"/>) с тем же
    /// названием (<paramref name="objRef"/>) и нужным знаком (<paramref name="wantNegative"/>),
    /// в наличии. Блок снимает неоднозначность с одноимёнными объектами на разные сроки.
    /// Возвращает (ID, величина по модулю) или null.
    ///
    /// ЗАПАСНОЙ ПУТЬ — ПО «КОНТРАГЕНТУ». Блок работает, пока обе половины пары живут там, где
    /// родились. Но плановый объект можно ПЕРЕДАТЬ дальше, и при частичной передаче он
    /// авто-разрезается: остаток рождается уже в блоке ПЕРЕДАЧИ, а парный −план контрагента
    /// остался в блоке, где пару создали. Поиск по блоку такую пару не находит, и актуализация
    /// шла бы «пара не найдена» — с двойным счётом (факт создаётся, а осиротевший план остаётся).
    /// Поэтому, если по блоку ничего нет, ищем по самой связи: у половин пары «Контрагент»
    /// указывает друг на друга, и он переносится во все производные (см. AutoRemovePlannedSource
    /// и разрезание в актуализации). Берём САМУЮ РАННЮЮ (наименьший ID) подходящую половину.
    /// </summary>
    private (int Id, decimal Magnitude, int TypeField)? FindPairedPlan(
        OleDbConnection conn, OleDbTransaction tx, int planObjectId, int counterpartySubj, int objRef, bool wantNegative)
    {
        const string TblObjects = "Объекты";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";
        const string TblOperations = "Операции";

        // Знак нужной половины: у отдающего минус (обязанность отдать), у получателя плюс.
        // По всем измерителям (этап 3 «новых измерителей», 27.09.2026).
        var signOp = wantNegative ? "<" : ">";
        var signCond = "(" + string.Join(" OR ", Measures.All.Select(m => $"[{m.Column}] {signOp} 0")) + ")";

        static (int Id, decimal Magnitude, int TypeField)? ReadPair(OleDbDataReader r)
        {
            if (!r.Read())
            {
                return null;
            }

            var id = Convert.ToInt32(r["ID"]);
            // Измеритель — первый ненулевой в порядке перечня (прежде: количество, масса, номинал);
            // всё пусто — нулевой номинал, как и прежде.
            var a = Amounts.Read(r);
            var m = a.FirstNonZero();
            return m is null ? (id, 0m, Measures.Sum.Code) : (id, Math.Abs(a.Value(m)), m.Code);
        }

        // Блок, в котором создан planObjectId (по его ПРИХОДНОЙ фазе — плановые живут по приходу).
        int blockId = 0;
        using (var cmd = new OleDbCommand(
            $"SELECT o.[Блок] FROM (({Q(TblRecords)} g " +
            $"INNER JOIN {Q(TblPhase)} ph ON g.[Фаза] = ph.[ID]) " +
            $"INNER JOIN {Q(TblOperations)} o ON ph.[Операция] = o.[ID]) " +
            $"WHERE g.[Объект] = ? AND ph.[Расход] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = planObjectId;
            cmd.Parameters.Add("?", OleDbType.Boolean).Value = false;
            var v = cmd.ExecuteScalar();
            if (v is not (null or DBNull))
            {
                blockId = Convert.ToInt32(v);
            }
        }

        // ДАННЫЕ САМОГО ПЛАНОВОГО ОБЪЕКТА — нужны обоим путям: его субъект (на него смотрит
        // «Контрагент» половины), его срок и его обратная ссылка.
        int ownerSubj;
        DateTime срок;
        using (var cmd = new OleDbCommand(
            $"SELECT [Субъект], [Контрагент], [Дата создания] FROM {Q(TblObjects)} WHERE [ID] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = planObjectId;
            using var r0 = cmd.ExecuteReader();
            if (!r0.Read() || r0["Субъект"] is null or DBNull || r0["Дата создания"] is null or DBNull)
            {
                return null;
            }

            if ((ToIntOrNull(r0["Контрагент"]) ?? 0) != counterpartySubj)
            {
                return null;
            }

            ownerSubj = Convert.ToInt32(r0["Субъект"]);
            срок = Convert.ToDateTime(r0["Дата создания"]);
        }

        // (1) В этом же блоке — плановый объект контрагента, то же название, нужный знак, в наличии.
        //
        // ТЕ ЖЕ РАЗЛИЧИТЕЛИ, ЧТО И У ЗАПАСНОГО ПУТИ: обратная ссылка «Контрагент» и СРОК, плюс
        // порядок по ID. По правилу Системы две независимые пары одного названия между теми же
        // субъектами в один блок не попадают, так что различители здесь — страховка; но без них
        // запрос брал ПЕРВУЮ попавшуюся строку, и одна опечатка в данных увела бы актуализацию
        // на чужое обязательство.
        if (blockId != 0)
        {
            using var cmd = new OleDbCommand(
                $"SELECT ob.[ID], {Measures.ColumnsSql("ob")} FROM ((({Q(TblRecords)} g " +
                $"INNER JOIN {Q(TblPhase)} ph ON g.[Фаза] = ph.[ID]) " +
                $"INNER JOIN {Q(TblOperations)} o ON ph.[Операция] = o.[ID]) " +
                $"INNER JOIN {Q(TblObjects)} ob ON g.[Объект] = ob.[ID]) " +
                $"WHERE o.[Блок] = ? AND ph.[Расход] = ? AND ob.[Субъект] = ? AND ob.[Объект] = ? " +
                $"AND ob.[Плановый] = ? AND ob.[Дата выбытия] IS NULL " +
                $"AND ob.[Контрагент] = ? AND ob.[Дата создания] BETWEEN ? AND ? " +
                $"AND {signCond} ORDER BY ob.[ID]", conn, tx);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = blockId;
            cmd.Parameters.Add("?", OleDbType.Boolean).Value = false;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = counterpartySubj;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
            cmd.Parameters.Add("?", OleDbType.Boolean).Value = true;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = ownerSubj;
            cmd.Parameters.Add("?", OleDbType.DBTimeStamp).Value = срок.AddSeconds(-1);
            cmd.Parameters.Add("?", OleDbType.DBTimeStamp).Value = срок.AddSeconds(1);
            using var r = cmd.ExecuteReader();
            if (ReadPair(r) is { } found)
            {
                return found;
            }
        }

        // (2) Запасной путь — по связи «Контрагент». Нужен субъект самого планового объекта:
        // именно на него смотрит «Контрагент» его половины. И сам объект должен указывать на
        // ТОГО ЖЕ контрагента — иначе связи нет и искать нечего: пара не «любые два плана
        // одного названия между теми же субъектами», а именно взаимная ссылка.
        // СРОК — ОБЯЗАТЕЛЬНЫЙ РАЗЛИЧИТЕЛЬ. Между теми же двумя субъектами может висеть
        // НЕСКОЛЬКО независимых пар одного названия (передачи на разные сроки), и без срока
        // запасной путь взял бы просто самую раннюю — то есть погасил бы ЧУЖОЕ обязательство.
        // Обе половины пары создаются одним и тем же сроком (CreatePair) и переносят его во все
        // производные (авто-разрезание, обнуление массы, остатки при актуализации).
        // Сравниваем окном в секунду, а не «равно»: дата в Access хранится числом с плавающей
        // точкой, и строгое равенство на таком поле — плохая опора.
        using (var cmd = new OleDbCommand(
            $"SELECT TOP 1 [ID], {Measures.ColumnsSql()} FROM {Q(TblObjects)} " +
            $"WHERE [Субъект] = ? AND [Контрагент] = ? AND [Объект] = ? AND [Плановый] = ? " +
            $"AND [Дата создания] BETWEEN ? AND ? " +
            $"AND [Дата выбытия] IS NULL AND {signCond} ORDER BY [ID]", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = counterpartySubj;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = ownerSubj;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
            cmd.Parameters.Add("?", OleDbType.Boolean).Value = true;
            cmd.Parameters.Add("?", OleDbType.DBTimeStamp).Value = срок.AddSeconds(-1);
            cmd.Parameters.Add("?", OleDbType.DBTimeStamp).Value = срок.AddSeconds(1);
            using var r = cmd.ExecuteReader();
            if (ReadPair(r) is { } bySrok)
            {
                return bySrok;
            }
        }

        // (3) НЕ НАШЛИ — БЕРЁМ ПО НАЗВАНИЮ (правило пользователя). Половина пары могла быть
        // пересоздана: её удалили и завели взамен новую, а срок при этом сдвинулся. Взаимная
        // ссылка «Контрагент», название и знак остаются — их и держим; из нескольких подходящих
        // берём САМУЮ РАННЮЮ (ORDER BY [ID]): раньше зарегистрировано — раньше и гасится.
        using (var cmd = new OleDbCommand(
            $"SELECT TOP 1 [ID], {Measures.ColumnsSql()} FROM {Q(TblObjects)} " +
            $"WHERE [Субъект] = ? AND [Контрагент] = ? AND [Объект] = ? AND [Плановый] = ? " +
            $"AND [Дата выбытия] IS NULL AND {signCond} ORDER BY [ID]", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = counterpartySubj;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = ownerSubj;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
            cmd.Parameters.Add("?", OleDbType.Boolean).Value = true;
            using var r = cmd.ExecuteReader();
            return ReadPair(r);
        }
    }

    /// <summary>
    /// Актуализировать ОТРИЦАТЕЛЬНЫЙ плановый объект (плановое удаление). Находим фактический
    /// объект того же названия, типа и структуры у того же субъекта и изымаем из него
    /// запланированную величину (частично, как «Было» в операциях), а плановую пометку
    /// удаляем. Нет подходящего фактического — исключение (отказ). Фактического не хватает —
    /// изымаем сколько есть, остаток остаётся плановым; возвращаем true (частичная актуализация).
    ///
    /// СОВМЕСТНАЯ актуализация: если у планового объекта заполнен «Контрагент» (пара
    /// Передачи/Обмена), в той же транзакции у контрагента создаётся фактический объект на
    /// переданную величину и (частично) гасится его парный ПОЛОЖИТЕЛЬНЫЙ план; пара не найдена —
    /// факт всё равно создаётся, а <paramref name="counterpartyPairMissing"/> = true (для сообщения).
    /// </summary>
    public bool ActualizeNegativePlan(object objectId, out bool counterpartyPairMissing,
        decimal? requestedAmount = null,
        DateTime? operationTime = null, string? comment = null,
        IReadOnlyList<PhaseValueData>? phaseValues = null,
        IReadOnlyList<PhaseValueData>? operationValues = null,
        double addedWork = 0d, int? replacesOperationId = null, int? initiatorSubjectId = null)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";
        const string TblPhaseValues = "Значения фазы";
        const string TblOperationValues = "Значения операции";
        const string CatalogObjects = "Справочник объектов";

        var oid = Convert.ToInt32(objectId);
        counterpartyPairMissing = false;
        var step = "старт";

        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            if (replacesOperationId is int original)
            {
                UndoLatestOperationTx(conn, tx, original, 10, initiatorSubjectId);
            }

            step = "чтение пометки";
            int subj, objRef, contra;
            DateTime planDate;
            // Величины — по всем измерителям (этап 3 «новых измерителей», 27.09.2026).
            Amounts planAmounts;
            bool composite, complex, planned;
            using (var cmd = new OleDbCommand(
                $"SELECT [Субъект],[Объект],[Дата создания],{Measures.ColumnsSql()}," +
                $"{ObjectTraits.CompositeOfObjectSql()},{ObjectTraits.ComplexOfObjectSql()},[Плановый],[Контрагент] FROM {Q(TblObjects)} WHERE [ID] = ?", conn, tx))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = oid;
                using var r = cmd.ExecuteReader();
                if (!r.Read())
                {
                    throw new InvalidOperationException("Плановый объект не найден.");
                }

                subj = r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]);
                objRef = r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]);
                contra = r["Контрагент"] is null or DBNull ? 0 : Convert.ToInt32(r["Контрагент"]);
                planDate = Convert.ToDateTime(r["Дата создания"]);
                planAmounts = Amounts.Read(r);
                composite = r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]);
                complex = r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]);
                planned = r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]);
            }

            if (!planned)
            {
                throw new InvalidOperationException("Объект не плановый – это не плановое удаление.");
            }

            // Тип и величина к изъятию — по ОТРИЦАТЕЛЬНОМУ полю: первый отрицательный показатель
            // в порядке перечня (прежде: количество, масса, номинал).
            var negMeasure = Measures.All.FirstOrDefault(m => planAmounts.Value(m) < 0m)
                ?? throw new InvalidOperationException("Это не плановое удаление: величина не отрицательна.");
            var typeField = negMeasure.Code;
            var need = -planAmounts.Value(negMeasure);

            step = "чтение названия";
            string name;
            using (var cmd = new OleDbCommand(
                $"SELECT [Название] FROM {Q(CatalogObjects)} WHERE [ID] = ?", conn, tx))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
                var v = cmd.ExecuteScalar();
                name = v is null or DBNull ? string.Empty : v.ToString() ?? string.Empty;
            }

            var dn = string.IsNullOrWhiteSpace(name) ? "без названия" : $"«{name}»";

            // Найти фактический объект того же названия, типа и структуры (в наличии).
            step = "поиск фактического";
            var typeCond = $"[{Measures.ByCode(typeField).Column}] > 0";
            var orderCol = $"[{Measures.ByCode(typeField).Column}]";
            int fId = 0;
            decimal avail = 0m;
            var factAmounts = default(Amounts);
            var found = false;
            using (var cmd = new OleDbCommand(
                $"SELECT [ID],{Measures.ColumnsSql()} FROM {Q(TblObjects)} " +
                $"WHERE [Субъект] = ? AND [Объект] = ? AND [Дата выбытия] IS NULL AND [Плановый] = ? " +
                // Совпадения «Составной»/«Сложный» не требуем: тёзка по названию и так того же
                // устройства (свойства названия — в эталоне).
                $"AND {typeCond} " +
                $"ORDER BY {orderCol} DESC, [ID] DESC", conn, tx))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = subj;
                cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
                cmd.Parameters.Add("?", OleDbType.Boolean).Value = false;
                using var r = cmd.ExecuteReader();
                if (r.Read())
                {
                    found = true;
                    fId = Convert.ToInt32(r["ID"]);
                    factAmounts = Amounts.Read(r);
                    avail = factAmounts.Value(Measures.ByCode(typeField));
                }
            }

            // СНАЧАЛА — СВОЙ РЕЗЕРВ (решение пользователя, 12.09.2026, п. 15 ТЗ). Под основание
            // могла быть отложена ИМЕННО ЭТА вещь — её и списываем, даже если у субъекта есть
            // тёзка покрупнее. Резерва нет или он уже выбыл — ищем среди подходящих, как прежде.
            step = "поиск своего резерва";
            var ownReserve = ReadReserve(conn, tx, oid);
            if (ownReserve != ObjectReserve.Free)
            {
                using var cmd = new OleDbCommand(
                    $"SELECT [ID],{Measures.ColumnsSql()} FROM {Q(TblObjects)} " +
                    $"WHERE [ID] = ? AND [Субъект] = ? AND [Объект] = ? AND [Дата выбытия] IS NULL " +
                    $"AND [Плановый] = ? AND {typeCond}", conn, tx);
                cmd.Parameters.Add("?", OleDbType.Integer).Value = ownReserve;
                cmd.Parameters.Add("?", OleDbType.Integer).Value = subj;
                cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
                cmd.Parameters.Add("?", OleDbType.Boolean).Value = false;
                using var rr = cmd.ExecuteReader();
                if (rr.Read())
                {
                    found = true;
                    fId = Convert.ToInt32(rr["ID"]);
                    factAmounts = Amounts.Read(rr);
                    avail = factAmounts.Value(Measures.ByCode(typeField));
                }
            }

            if (!found)
            {
                throw new InvalidOperationException(
                    $"Нет фактического объекта {dn} подходящего типа – актуализировать "
                        + $"плановое удаление нечем.");
            }

            // Частичная актуализация: пользователь мог уменьшить списываемую часть в окне
            // «Было». Требуемое — не больше запланированного (часть не больше целого) и строго
            // положительное; иначе актуализируем всё плановое удаление.
            var storedNeed = need;                   // вся запланированная величина к списанию
            var requested = requestedAmount is { } reqAmt && reqAmt > 0m && reqAmt < storedNeed
                ? reqAmt
                : storedNeed;

            var actual = Math.Min(requested, avail); // сколько реально изымаем сейчас
            // В плане остаётся ВСЁ, что не списали: и незатребованная часть, и нехватка факта.
            var leftover = storedNeed - actual;      // остаётся отрицательным плановым
            var remainder = avail - actual;          // у факта было больше — остаток сохраняем

            // Время операции — заданное пользователем (или «сейчас»). В будущее не пускаем.
            var now = AppClock.Now;
            now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
            var opDate = operationTime ?? now;
            opDate = opDate.AddTicks(-(opDate.Ticks % TimeSpan.TicksPerSecond));
            if (opDate > now)
            {
                opDate = now;
            }

            var opComment = string.IsNullOrWhiteSpace(comment)
                ? OperationDefaults.ForService(10, "Актуализация планового удаления",
                    "[Плановое удаление актуализировано]")
                : comment.Trim();

            step = "блок/операция";
            var blockId = InsertTx(conn, tx, "Операционные блоки",
                ("Дата регистрации", OleDbType.DBTimeStamp, now),
                ("Действие", OleDbType.Integer, 10));

            // ОСТАТКИ – ИЗЪЯТИЕМ ЧАСТИ (решение пользователя, 14.10.2026; прежде остаток факта, недоизъятый план и остаток парного
            // +плана писала сама актуализация в своей приходной фазе): сперва служебное «Разделить»/«Разрезать» отделяет от факта
            // списываемую часть, от плана и от парного плана – исполняемую, и актуализация списывает только их. Что зависит от
            // ИСХОДНЫХ объектов (потребитель плана, выплата зарплаты, резерв пары, парный план контрагента), читается до деления.
            var plannedConsumer = contra == 0 ? PlannedConsumerOf(conn, tx, oid) : null;
            var origin = contra != 0 ? PlanOriginAction(conn, tx, oid) : 0;
            var fromSalary = origin is DoWorkAction or OperationAction.PaySalary;   // 26.10.2026 – и «Выплатить зарплату»
            // РАБОТНИК ПОЛУЧАЕТ БЕЗВОЗМЕЗДНО – КАК ПОТРЕБЛЕНИЕ (решение пользователя, 16.10.2026): исполняется плановое «Передать»
            // работнику (одностороннее – действие блока 11).
            var gift = origin == AL.Services.OperationVerbs.Transfer && SubjectGroupTx(conn, tx, contra) == SubjectSide.WorkerTab;
            var pairWasReserved = fId != 0 && ReadReserve(conn, tx, oid) == fId;
            var pair = contra != 0 && actual > 0m && IsOwnSubjectTx(conn, tx, contra)
                ? FindPairedPlan(conn, tx, oid, contra, objRef, wantNegative: false)
                : null;
            if (pairWasReserved)
            {
                // Половины резерва выбывают обе; остатки свяжем ниже (решение пользователя, 12.09.2026, п. 10 ТЗ).
                WriteReserve(conn, tx, oid, ObjectReserve.Free);
                WriteReserve(conn, tx, fId, ObjectReserve.Free);
            }

            var remObjId = 0;
            var leftObjId = 0;
            var actualWork = ReadLabor(conn, tx, fId);   // Труд списанной части факта – для Труда потребителя либо работника
            if (remainder > 0m)
            {
                step = "изъятие части факта";
                var w = PlanWithdrawal(conn, tx, objRef, factAmounts, Amounts.Single(negMeasure, actual));
                ForbidPartialComposite(conn, tx, objRef, composite, factAmounts, w.Taken);
                var works = SplitWork(actualWork, new[] { w.Taken.WorkWeight, w.Remainder.WorkWeight });
                (fId, remObjId) = SplitOffTx(conn, tx, blockId, fId, w.Taken, w.Remainder, works[0], works[1], opDate);
                actualWork = works[0];
            }

            if (leftover > 0m)
            {
                step = "изъятие части плана";
                var works = SplitWork(ReadLabor(conn, tx, oid), new[] { (double)actual, (double)leftover });
                (oid, leftObjId) = SplitOffTx(conn, tx, blockId, oid, Amounts.Single(negMeasure, actual).Negate(),
                    Amounts.Single(negMeasure, leftover).Negate(), works[0], works[1], opDate);
            }

            // «РАБОТА ВЫПОЛНЕНА» (решение пользователя, 18.10.2026) – на списываемый фактический объект, который затем выбывает:
            // актом «Начислить труд» (34) этого блока до выбытия (как при передаче, AddWorkToGivenTx); выбывает преемник.
            // У отрицательного плана удаления без контрагента Пв хранит работу, заданную при планировании.
            // После изъятия части плана здесь остаётся только её доля; остаток исполнится отдельно.
            if (contra == 0) addedWork += Math.Max(0d, ReadLabor(conn, tx, oid).Consumed);
            if (addedWork > 0d && fId != 0)
            {
                step = "работа выполнена";
                fId = AddWorkToGivenTx(conn, tx, blockId, new[] { fId }, addedWork, opDate).GetValueOrDefault(fId, fId);
            }

            // ИСПОЛНЯЕТСЯ ПЛАНОВОЕ ПОТРЕБЛЕНИЕ (и безвозмездная передача работнику, 16.10.2026) – списанная часть факта воздействует на
            // потребителя перед выбытием, как при потреблении сразу: актом «Начислить труд» (34), только положительный Труд.
            if ((plannedConsumer is not null || gift) && fId != 0)
            {
                NoteArticle(tx, new[] { fId }, ObjectArticle.ConsumptionSubjects);   // потреблено – «Предметы потребления» (22.10.2026)
                step = "трудовое время потреблённого";
                fId = ConsumeLaborTx(conn, tx, blockId, plannedConsumer ?? contra, new[] { fId }, opDate).GetValueOrDefault(fId, fId);
            }

            var pairPartId = 0;
            var pairPartWork = Labor.Zero;
            if (pair is { } pp)
            {
                step = "контрагент: изъятие части парного плана";
                pairPartId = pp.Id;
                pairPartWork = ReadLabor(conn, tx, pp.Id);
                if (pp.Magnitude > actual)
                {
                    var works = SplitWork(pairPartWork, new[] { (double)actual, (double)(pp.Magnitude - actual) });
                    (pairPartId, _) = SplitOffTx(conn, tx, blockId, pp.Id, Amounts.Single(negMeasure, actual),
                        Amounts.Single(negMeasure, pp.Magnitude - actual), works[0], works[1], opDate);
                    pairPartWork = works[0];
                }
            }

            var opId = InsertTx(conn, tx, TblOperations,
                ("Блок", OleDbType.Integer, blockId),
                ("Номер операции", OleDbType.Integer, 10),
                ("Создание", OleDbType.Integer, 0),
                // Инициатор — держатель −плана (кто актуализирует): у него операция «своя»,
                // у контрагента (получателя) её объекты видны, но операция «на стороне».
                ("Инициатор", OleDbType.Integer, subj),
                ("Плановая", OleDbType.Boolean, false),
                ("Комментарий", OleDbType.LongVarWChar, opComment));

            // Свойства операции.
            if (operationValues is not null)
            {
                step = "свойства операции";
                foreach (var ov in operationValues)
                {
                    var val = TextNorm.Normalize(ov.Value);
                    if (val.Length == 0) continue;
                    InsertRowTx(conn, tx, TblOperationValues,
                        ("Операция", OleDbType.Integer, opId),
                        ("Поле", OleDbType.Integer, ov.FieldId),
                        ("Значение", OleDbType.LongVarWChar, val));
                }
            }

            // Расход: выбывают и плановая пометка, и фактический объект (целиком либо как «взятая часть»).
            step = "фаза-расход";
            var expensePhaseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, true));

            // АКТУАЛИЗАЦИЯ ОБЯЗАТЕЛЬСТВА ОТДАТЬ — ЭТО ФАКТ ПЕРЕДАЧИ: получатель — контрагент
            // (см. DealParty; без контрагента — плановое удаление, пусто).
            WriteDealParty(conn, tx, expensePhaseId, isExpense: true, contra);

            // ПЛАНОВОЕ ПОТРЕБЛЕНИЕ (05.10.2026): потребитель из фазы плановой операции (прочитан до деления плана) – в фазу расхода.
            if (plannedConsumer is int consumer)
            {
                WriteConsumer(conn, tx, expensePhaseId, consumer);
            }

            // Свойства РАСХОДНОЙ фазы (единственной содержательной у планового расхода).
            if (phaseValues is not null)
            {
                step = "свойства фазы расхода";
                foreach (var pv in phaseValues)
                {
                    var val = TextNorm.Normalize(pv.Value);
                    if (val.Length == 0) continue;
                    InsertRowTx(conn, tx, TblPhaseValues,
                        ("Фаза", OleDbType.Integer, expensePhaseId),
                        ("Поле", OleDbType.Integer, pv.FieldId),
                        ("Значение", OleDbType.LongVarWChar, val));
                }
            }

            InsertRowTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, expensePhaseId), ("Объект", OleDbType.Integer, oid));
            SetDeparted(conn, tx, TblObjects, oid, opDate);
            InsertRowTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, expensePhaseId), ("Объект", OleDbType.Integer, fId));
            SetDeparted(conn, tx, TblObjects, fId, opDate);

            // Приход: только объекты контрагента – остатки отделены изъятием части выше. Приходная фаза ОДНА на всю операцию:
            // операция одна (своя у отдающего, «на стороне» у получателя), второй операции у контрагента НЕ заводим.
            var incomePhaseId = 0;
            if (contra != 0 && actual > 0m)
            {
                step = "фаза-приход";
                incomePhaseId = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));

                // В той же приходной фазе объекты получает контрагент — отправитель для него мы.
                WriteDealParty(conn, tx, incomePhaseId, isExpense: false, subj);
            }

            // РЕЗЕРВ ПОСЛЕ АКТУАЛИЗАЦИИ (решение пользователя, 12.09.2026, пп. 5, 10 ТЗ). Обе половины выбыли (ссылки стёрты до
            // деления). Если актуализация ЧАСТИЧНАЯ и остались обе половины — недоизъятый план и остаток вещи, — резерв
            // продолжается между ними; осталась только вещь — она свободна. Продолжение резерва — РАВНЫМИ величинами (решение
            // пользователя, 17.09.2026) и только при включённом резервировании (см. PairReserveByIds).
            if (pairWasReserved && remObjId != 0 && leftObjId != 0)
            {
                PairReserveByIds(conn, tx, blockId, leftObjId, remObjId);
            }

            // ===== ПАРНАЯ актуализация: сторона контрагента (получателя) В ТОЙ ЖЕ операции =====
            // Пара Передачи/Обмена (задан «Контрагент»): у получателя ФАКТ на переданную величину и гашение исполняемой части его
            // парного +плана (остаток отделён выше) — ТЕМИ ЖЕ расходной/приходной фазами. Пары нет — факт всё равно создаём,
            // сигнал уходит для сообщения. ⚠️ ТОЛЬКО СВОЕМУ КОНТРАГЕНТУ (правило «за контрагента не пишет никто», см.
            // MirrorlessSkip): чужой гасит долг у себя сам.
            if (contra != 0 && actual > 0m && IsOwnSubjectTx(conn, tx, contra))
            {
                if (pairPartId != 0)
                {
                    step = "контрагент: расход парного плана";
                    InsertRowTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, expensePhaseId), ("Объект", OleDbType.Integer, pairPartId));
                    SetDeparted(conn, tx, TblObjects, pairPartId, opDate);
                }
                else
                {
                    counterpartyPairMissing = true;
                }

                // Труд ПЛАНА ПОЛУЧАТЕЛЯ – ЕГО ФАКТУ (решение пользователя, 10.10.2026): Труд исполняемой части. И ПВ И ОВ ОТДАННОЙ
                // ЧАСТИ ФАКТА – ЦЕЛИКОМ (решение пользователя, 18.10.2026: свои приравнены к себе самому).
                step = "контрагент: приход факта";
                if (IsOwnSubjectTx(conn, tx, subj))
                {
                    pairPartWork += ReadLabor(conn, tx, fId);
                }
                var cFactId = InsertTx(conn, tx, TblObjects, ObjectFields(Amounts.Single(negMeasure, actual),
                    ("Субъект", OleDbType.Integer, contra),
                    ("Объект", OleDbType.Integer, objRef),
                    ("Дата создания", OleDbType.DBTimeStamp, opDate),
                    (WorkTimeRule.Column, OleDbType.Double, pairPartWork),
                    ("Составной", OleDbType.Boolean, composite),
                    ("Сложный", OleDbType.Boolean, complex),
                    ("Плановый", OleDbType.Boolean, false),
                    // КОНТРАГЕНТ ФАКТА — держатель −плана, то есть тот, ОТ КОГО объект пришёл.
                    ("Контрагент", OleDbType.Integer, subj == 0 ? (object?)null : subj)));
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, incomePhaseId), ("Объект", OleDbType.Integer, cFactId));
            }

            // Труд ОБЪЕКТУ-СУБЪЕКТУ (решения пользователя, 09–10.10.2026; потребление – выше, актом 34): исполнена выплата зарплаты («Выполнить работу» будущим моментом) – работник получает Труд
            // выплаченных денег – актом, как и сразу.
            if (actual > 0m)
            {
                step = "отработанное время субъекта";
                if (fromSalary && fId != 0)
                {
                    // Актом «Начислить труд» (16.10.2026): выплаченная часть денег – орудие (акт встаёт перед её выбытием), работник – предмет.
                    ConsumeLaborTx(conn, tx, blockId, contra, new[] { fId }, opDate, SalaryCase, "[Авто. Труд выплаченных денег передан работнику]");
                }
            }

            // Остатки обязательств (−план отдающего, +план контрагента) при совпадении всех свойств
            // авто-соединяются с тёзками (решение пользователя, 11.09.2026).
            step = "авто-соединение плановых";
            MergePlannedOfBlock(conn, tx, blockId);

            // Новые объекты операции ищут двойников для резерва (решение пользователя, 17.09.2026).
            AutoReserveOfBlock(conn, tx, blockId);

            LinkDealReplacementTx(conn, tx, replacesOperationId, blockId);
            CommitTx(conn, tx);
            return leftover > 0m;
        }
        catch (Exception ex)
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw ex is InvalidOperationException
                ? ex
                : StepError(step, ex);
        }
    }

    public NegativePlanPreview? GetNegativePlanPreview(object objectId)
    {
        const string TblObjects = "Объекты";
        const string CatalogObjects = "Справочник объектов";

        var oid = Convert.ToInt32(objectId);
        using var conn = OpenConnection();

        // Отрицательная плановая пометка. Величины — по всем измерителям (этап 3, 27.09.2026).
        int subj, objRef;
        Amounts stored;
        bool planned;
        using (var cmd = new OleDbCommand(
            $"SELECT [Субъект],[Объект],{Measures.ColumnsSql()}," +
            $"[Плановый] FROM {Q(TblObjects)} WHERE [ID] = ?", conn))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = oid;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                return null;
            }

            subj = r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]);
            objRef = r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]);
            stored = Amounts.Read(r);
            planned = r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]);
        }

        if (!planned)
        {
            return null;
        }

        // Тип и величина к списанию — по ОТРИЦАТЕЛЬНОМУ полю (показываем положительной): первый
        // отрицательный показатель в порядке перечня (прежде: количество, масса, номинал).
        var negMeasure = Measures.All.FirstOrDefault(m => stored.Value(m) < 0m);
        if (negMeasure is null)
        {
            return null; // не плановое удаление
        }

        var typeField = negMeasure.Code;
        var planValues = Amounts.Single(negMeasure, -stored.Value(negMeasure));

        // Название и — ТЕМ ЖЕ ЗАПРОСОМ — составность и вещественность названия (эталон).
        var name = string.Empty;
        var composite = false;
        var complex = false;
        using (var cmd = new OleDbCommand(
            $"SELECT [Название], {Q(ObjectTraits.Structure)}, {Q(ObjectTraits.Matter)} " +
            $"FROM {Q(CatalogObjects)} WHERE [ID] = ?", conn))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
            using var r = cmd.ExecuteReader();
            if (r.Read())
            {
                name = r["Название"] is null or DBNull ? string.Empty : r["Название"].ToString() ?? string.Empty;
                (composite, complex) = TraitFlagsOfRecord(r);
            }
        }

        // Фактический тёзка того же типа/структуры (как в ActualizeNegativePlan).
        var typeCond = $"[{Measures.ByCode(typeField).Column}] > 0";
        var orderCol = $"[{Measures.ByCode(typeField).Column}]";
        var hasFactual = false;
        var fId = 0;
        var factValues = Amounts.Empty;
        using (var cmd = new OleDbCommand(
            $"SELECT [ID],{Measures.ColumnsSql()} FROM {Q(TblObjects)} " +
            $"WHERE [Субъект] = ? AND [Объект] = ? AND [Дата выбытия] IS NULL AND [Плановый] = ? " +
            // Совпадения «Составной»/«Сложный» не требуем: тёзка по названию и так того же
            // устройства (свойства названия — в эталоне).
            $"AND {typeCond} " +
            $"ORDER BY {orderCol} DESC, [ID] DESC", conn))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = subj;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
            cmd.Parameters.Add("?", OleDbType.Boolean).Value = false;
            using var r = cmd.ExecuteReader();
            if (r.Read())
            {
                hasFactual = true;
                fId = Convert.ToInt32(r["ID"]);
                factValues = Amounts.Read(r);
            }
        }

        // Прежняя тройка — рядом с величинами по всем измерителям (у окон, ещё читающих тройку).
        return new NegativePlanPreview(oid, name, typeField,
            planValues.Qty, planValues.Mass, planValues.Sum, composite, complex,
            hasFactual, fId, factValues.Qty, factValues.Mass, factValues.Sum,
            PlanValues: planValues, FactValues: factValues);
    }

    public ActualizationSource? GetActualizationSource(object objectId)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";
        const string TblPhaseValues = "Значения фазы";
        const string TblOperationValues = "Значения операции";
        const string CatalogObjects = "Справочник объектов";

        var oid = Convert.ToInt32(objectId);
        using var conn = OpenConnection();

        int objRef;
        DateTime editDate;
        // Величины — по всем измерителям (этап 3 «новых измерителей», 27.09.2026).
        Amounts amounts;
        double work;
        bool obligation;
        bool reserved;

        using (var cmd = new OleDbCommand(
            $"SELECT [Объект], [Дата создания], {Measures.ColumnsSql()}, " +
            $"[Контрагент], [{WorkTimeRule.Column}], {Q(ObjectReserve.Column)} " +
            $"FROM {Q(TblObjects)} WHERE [ID] = ?", conn))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = oid;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                return null;
            }

            objRef = Convert.ToInt32(r["Объект"]);
            editDate = Convert.ToDateTime(r["Дата создания"]);
            amounts = Amounts.Read(r);

            // РАБОЧЕЕ ВРЕМЯ ПЛАНОВОГО ОБЪЕКТА — окно актуализации показывает его справочно на
            // стороне «По плану». На стороне «По факту» его не знает никто: сколько труда
            // окажется у фактического объекта, решает сама операция при записи.
            work = r[WorkTimeRule.Column] is null or DBNull ? 0d : Convert.ToDouble(r[WorkTimeRule.Column]);

            // ОБЯЗАТЕЛЬСТВО — заполненный «Контрагент» у планового объекта (объект здесь всегда
            // плановый: неплановый актуализировать не из чего). Значку «Пл» этого довольно.
            obligation = r["Контрагент"] is not (null or DBNull) && Convert.ToInt32(r["Контрагент"]) != 0;

            // РЕЗЕРВ — для значка «Рз» (решение пользователя, 12.09.2026): отложена ли под это
            // основание вещь (см. ObjectReserve).
            reserved = ObjectReserve.IsReserved(r[ObjectReserve.Column]);
        }

        // Название и пользовательские поля справочника объекта — для показа (только чтение).
        // «Цена» — служебное поле справочника (задаётся только там), в свойства объекта для
        // окон операций не отдаём. См. PriceCatalog.
        var catalogCols = GetColumnNames(CatalogObjects)
            .Where(c => !string.Equals(c, "ID", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(c, PriceCatalog.Price, StringComparison.OrdinalIgnoreCase)
                        // «Валюта» — служебное поле справочника (05.10.2026), в операциях её нет.
                        && !PriceCatalog.IsCurrency(c))
            .ToList();
        var name = string.Empty;
        var catalogFields = new Dictionary<string, string>();
        // Составность и вещественность — по эталону названия, из той же записи справочника.
        var composite = false;
        var complex = false;
        using (var cmd = new OleDbCommand($"SELECT * FROM {Q(CatalogObjects)} WHERE [ID] = ?", conn))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
            using var r = cmd.ExecuteReader();
            if (r.Read())
            {
                foreach (var c in catalogCols)
                {
                    var v = r[c] is null or DBNull ? string.Empty : r[c].ToString() ?? string.Empty;
                    catalogFields[c] = v;
                    if (string.Equals(c, "Название", StringComparison.OrdinalIgnoreCase))
                    {
                        name = v;
                    }
                }

                (composite, complex) = TraitFlagsOfRecord(r);
            }
        }

        // Операция создания: фаза-приход, в которой этот объект появился.
        var phaseId = 0;
        var opId = 0;
        var found = false;
        using (var cmd = new OleDbCommand(
            $"SELECT ph.[ID] AS Ph, ph.[Операция] AS Op FROM {Q(TblPhase)} AS ph " +
            $"INNER JOIN {Q(TblRecords)} AS gr ON gr.[Фаза] = ph.[ID] " +
            $"WHERE gr.[Объект] = ? AND ph.[Расход] = False ORDER BY ph.[ID]", conn))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = oid;
            using var r = cmd.ExecuteReader();
            if (r.Read())
            {
                phaseId = Convert.ToInt32(r["Ph"]);
                opId = Convert.ToInt32(r["Op"]);
                found = true;
            }
        }

        var comment = string.Empty;
        var registrationDate = editDate; // запасной вариант, если операция создания не найдена
        var phaseVals = new Dictionary<int, string>();
        var opVals = new Dictionary<int, string>();

        if (found)
        {
            using (var cmd = new OleDbCommand(
                $"SELECT o.[Комментарий] AS Cmt, b.[Дата регистрации] AS RegDate " +
                $"FROM {Q(TblOperations)} AS o LEFT JOIN [Операционные блоки] AS b ON o.[Блок] = b.[ID] " +
                $"WHERE o.[ID] = ?", conn))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = opId;
                using var r = cmd.ExecuteReader();
                if (r.Read())
                {
                    comment = r["Cmt"] is null or DBNull ? string.Empty : r["Cmt"].ToString() ?? string.Empty;
                    if (r["RegDate"] is not (null or DBNull))
                    {
                        registrationDate = Convert.ToDateTime(r["RegDate"]);
                    }
                }
            }

            using (var cmd = new OleDbCommand(
                $"SELECT [Поле], [Значение] FROM {Q(TblPhaseValues)} WHERE [Фаза] = ?", conn))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = phaseId;
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    if (r["Поле"] is null or DBNull)
                    {
                        continue;
                    }

                    phaseVals[Convert.ToInt32(r["Поле"])] =
                        r["Значение"] is null or DBNull ? string.Empty : r["Значение"].ToString() ?? string.Empty;
                }
            }

            using (var cmd = new OleDbCommand(
                $"SELECT [Поле], [Значение] FROM {Q(TblOperationValues)} WHERE [Операция] = ?", conn))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = opId;
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    if (r["Поле"] is null or DBNull)
                    {
                        continue;
                    }

                    opVals[Convert.ToInt32(r["Поле"])] =
                        r["Значение"] is null or DBNull ? string.Empty : r["Значение"].ToString() ?? string.Empty;
                }
            }
        }

        // Прежняя тройка — рядом с величинами по всем измерителям (у окон, ещё читающих тройку).
        return new ActualizationSource(oid, name, editDate, registrationDate, amounts.Qty, amounts.Mass, amounts.Sum,
            composite, complex, catalogFields, comment, phaseVals, opVals, work, obligation, reserved,
            Values: amounts);
    }

    // ⚠️ ActualizeObjectEdited (обёртка на один объект) УДАЛЁН: все окна зовут
    // ActualizeObjectsEdited — и списком, и на один объект. Обёртка не звалась ниоткуда.

    public ActualizationResult ActualizeObjectsEdited(IReadOnlyList<MergePartInput> parts, DateTime registrationDate,
        DateTime operationTime, string? comment, IReadOnlyList<PhaseValueData> phaseValues,
        IReadOnlyList<PhaseValueData> operationValues, int initiatorSubjectId = 0, double addedWork = 0d,
        IReadOnlyList<PhaseValueData>? expensePhaseValues = null, int? replacesOperationId = null)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";
        const string TblPhaseValues = "Значения фазы";
        const string TblOperationValues = "Значения операции";

        if (parts is null || parts.Count < 1)
        {
            throw new InvalidOperationException("Для актуализации нужно выбрать хотя бы один объект.");
        }

        var step = "старт";
        // Совместная актуализация со стороны ПОЛУЧАТЕЛЯ (актуализируем +план): у отдающего
        // гасим парный −план и вычитаем переданное из его факта. Пары нет — сигнал для сообщения.
        var counterpartyPairMissing = false;

        // ACE (Jet) не хранит доли секунды — округляем до секунд.
        var regDate = registrationDate.AddTicks(-(registrationDate.Ticks % TimeSpan.TicksPerSecond));
        var opTime = operationTime.AddTicks(-(operationTime.Ticks % TimeSpan.TicksPerSecond));

        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            if (replacesOperationId is int original)
            {
                step = "отмена исправляемой операции";
                UndoLatestOperationTx(conn, tx, original, 10, initiatorSubjectId);
            }

            // Все исходные объекты разом — до вставок.
            step = "чтение объектов";
            // Величины — по всем измерителям (этап 3 «новых измерителей», 27.09.2026).
            var src = new Dictionary<int, (int Subj, int ObjRef, DateTime PlannedArrival, Amounts A,
                bool Composite, bool Complex, int Contra)>();
            var idList = string.Join(",", parts.Select(p => p.SourceId));
            using (var cmd = new OleDbCommand(
                $"SELECT [ID], [Субъект], [Объект], [Дата выбытия], [Плановый], [Дата создания], {Measures.ColumnsSql()}, " +
                $"{ObjectTraits.CompositeOfObjectSql()}, {ObjectTraits.ComplexOfObjectSql()}, [Контрагент] FROM {Q(TblObjects)} WHERE [ID] IN ({idList})", conn, tx))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    if (r["Дата выбытия"] is not (null or DBNull))
                    {
                        throw new InvalidOperationException(
                            "Один из выбранных объектов уже выбыл. Операция невозможна.");
                    }

                    // Актуализация переводит плановый объект в фактические. Фактический
                    // объект актуализировать нечем: он уже поступил. Без этой проверки
                    // цепочка от выбывшего планового объекта могла дойти до его уже
                    // актуализированного потомка и «актуализировать» его повторно.
                    if (r["Плановый"] is null or DBNull || !Convert.ToBoolean(r["Плановый"]))
                    {
                        throw new InvalidOperationException(
                            "Объект не является плановым – он уже актуализирован. "
                                + "Операция невозможна.");
                    }

                    // Планируемое время прихода: у планового объекта «Дата создания» —
                    // это момент, на который он запланирован.
                    var planned = Convert.ToDateTime(r["Дата создания"]);
                    planned = planned.AddTicks(-(planned.Ticks % TimeSpan.TicksPerSecond));

                    src[Convert.ToInt32(r["ID"])] = (
                        Convert.ToInt32(r["Субъект"]),
                        Convert.ToInt32(r["Объект"]),
                        planned,
                        Amounts.Read(r),
                        r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]),
                        r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]),
                        r["Контрагент"] is null or DBNull ? 0 : Convert.ToInt32(r["Контрагент"]));
                }
            }

            if (src.Count != parts.Count)
            {
                throw new InvalidOperationException(
                    "Некоторые из выбранных объектов не обнаружены. Обновите таблицу "
                        + "и повторите.");
            }

            var commentText = UserComment(comment);

            step = "блок";
            var blockId = InsertTx(conn, tx, "Операционные блоки",
                ("Дата регистрации", OleDbType.DBTimeStamp, regDate),
                ("Действие", OleDbType.Integer, 10));

            // (а) Актуализировать можно не весь объект, а его часть: тогда плановый объект
            // сначала делится операцией «Разрезать» (Номер 3) на актуализируемую часть и
            // остаток, и оба остаются плановыми. Актуализируется дальше только часть.
            var effective = new List<(int Id, int Subj, int ObjRef, DateTime PlannedArrival, Amounts A,
                bool Composite, bool Complex, int Contra)>();

            foreach (var p in parts)
            {
                var s = src[p.SourceId];
                var oid = p.SourceId;
                var amounts = s.A;

                if (!p.WholeObject)
                {
                    // Взятое и остаток — общим расчётом изъятия части (см. PlanWithdrawal); взятое —
                    // по всем измерителям (p.Taken).
                    var sourceAmounts = amounts;
                    var w = PlanWithdrawal(conn, tx, s.ObjRef, sourceAmounts, p.Taken);
                    var taken = w.Taken;
                    var rem = w.Remainder;
                    var hasRemainder = w.HasRemainder;

                    // Составной объект берётся только целиком (см. ForbidPartialComposite).
                    if (hasRemainder)
                    {
                        ForbidPartialComposite(conn, tx, s.ObjRef, s.Composite, sourceAmounts, taken);
                    }

                    if (hasRemainder)
                    {
                        // Массы может не хватить, чтобы и части, и остатку досталось хотя бы
                        // 0,0001 (наименьшая хранимая доля). Тогда поделить её без нарушения
                        // сохранения массы нельзя: масса обнуляется отдельной служебной
                        // операцией «Изменить», и обе половины получают нуль.
                        // ИЗМЕРИТЕЛЬ ЧИТАЕМ ДО ОБНУЛЕНИЯ МАССЫ: после него у весового объекта
                        // массы уже нет, и он ошибочно сошёл бы за штучный (номер 4 вместо 3).
                        var splitNum = SplitOpNumber(IsPieceObjectTx(conn, tx, oid));

                        // МАССУ ДЛЯ ДЕЛЕНИЯ ТРУДА ЗАПОМИНАЕМ ДО ОБНУЛЕНИЯ: после него делить
                        // было бы не по чему, и весь труд достался бы одной половине.
                        var wTaken = taken.WorkWeight;
                        var wRem = rem.WorkWeight;

                        if (TooSmallToSplit(sourceAmounts) is { Count: > 0 } tiny)
                        {
                            step = "авто-изменение (обнуление массы)";
                            oid = AutoZeroMass(conn, tx, blockId, oid, s.PlannedArrival, isPlanned: true, tiny);
                            amounts = ZeroOut(amounts, tiny);
                            taken = ZeroOut(taken, tiny);
                            rem = ZeroOut(rem, tiny);
                        }

                        step = "разделение планового объекта";

                        // Объект, который делим (после возможного обнуления массы он уже иной):
                        // от него партии и раздаются половинам.
                        var splitSource = oid;

                        var splitOpId = InsertTx(conn, tx, TblOperations,
                            ("Блок", OleDbType.Integer, blockId),
                            ("Номер операции", OleDbType.Integer, splitNum),
                            ("Создание", OleDbType.Integer, 1), // авто-создание, в составе актуализации
                            ("Плановая", OleDbType.Boolean, true),
                            ("Комментарий", OleDbType.LongVarWChar, OperationDefaults.ForService(splitNum, "Разделение при изъятии", SplitOpFallback(splitNum))));

                        var splitExpense = InsertTx(conn, tx, TblPhase,
                            ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, true));
                        InsertRowTx(conn, tx, TblRecords,
                            ("Фаза", OleDbType.Integer, splitExpense), ("Объект", OleDbType.Integer, oid));
                        SetDeparted(conn, tx, TblObjects, oid, opTime);

                        var splitIncome = InsertTx(conn, tx, TblPhase,
                            ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, false));

                        // Обе половины остаются плановыми: в текущие ниже переводится только
                        // выбранная часть, остаток продолжает ждать актуализации.
                        //
                        // ТРУД ДЕЛИТСЯ ВМЕСТЕ С ОБЪЕКТОМ (правило «б»), пропорционально
                        // измерителю. Доля считается ПО ЧИСЛАМ ДО обнуления массы (см. выше):
                        // после него делить было бы не по чему, и весь труд достался бы одной
                        // половине.
                        var planWork = SplitWork(ReadLabor(conn, tx, oid), new[] { wTaken, wRem });

                        var partId = InsertTx(conn, tx, TblObjects, ObjectFields(taken,
                            ("Субъект", OleDbType.Integer, s.Subj),
                            ("Объект", OleDbType.Integer, s.ObjRef),
                            ("Дата создания", OleDbType.DBTimeStamp, s.PlannedArrival),
                            (WorkTimeRule.Column, OleDbType.Double, planWork[0]),
                            ("Составной", OleDbType.Boolean, s.Composite),
                            ("Сложный", OleDbType.Boolean, s.Complex),
                            ("Плановый", OleDbType.Boolean, true),
                            // Пара Передачи/Обмена: обе половины наследуют «Контрагент»,
                            // чтобы остаток +плана можно было доактуализировать по паре.
                            ("Контрагент", OleDbType.Integer, s.Contra == 0 ? (object?)null : s.Contra)));
                        InsertRowTx(conn, tx, TblRecords,
                            ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, partId));

                        var remId = InsertTx(conn, tx, TblObjects, ObjectFields(rem,
                            ("Субъект", OleDbType.Integer, s.Subj),
                            ("Объект", OleDbType.Integer, s.ObjRef),
                            ("Дата создания", OleDbType.DBTimeStamp, s.PlannedArrival),
                            (WorkTimeRule.Column, OleDbType.Double, planWork[1]),
                            ("Составной", OleDbType.Boolean, s.Composite),
                            ("Сложный", OleDbType.Boolean, s.Complex),
                            ("Плановый", OleDbType.Boolean, true),
                            ("Контрагент", OleDbType.Integer, s.Contra == 0 ? (object?)null : s.Contra)));
                        InsertRowTx(conn, tx, TblRecords,
                            ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, remId));

                        // ПАРТИИ КУЧИ — КАК ВО ВСЕХ ПРОЧИХ ОПЕРАЦИЯХ (просьба 10.09.2026):
                        // взятые штуки уходят отделённой части по методу выбытия (ФИФО/ЛИФО),
                        // остальные остаются остатку. Прежде актуализация делила объект своим
                        // разделением и партий не касалась вовсе — единственное место, где
                        // общий механизм обходился стороной (см. Lots.TakeLots).
                        TakeLots(conn, tx, splitSource, partId, remId, opTime);

                        // Дальше актуализируется отделённая часть.
                        oid = partId;
                        amounts = taken;
                    }
                }

                effective.Add((oid, s.Subj, s.ObjRef, s.PlannedArrival, amounts, s.Composite,
                    s.Complex, s.Contra));
            }

            // ===== СТОРОНА ОТДАЮЩЕГО (зеркало парной актуализации) – ОСТАТКИ ИЗЪЯТИЕМ ЧАСТИ (решение пользователя, 14.10.2026;
            // прежде остаток его −плана и остаток его факта писала сама актуализация в своей приходной фазе). До операции
            // актуализации служебное «Разделить»/«Разрезать» отделяет от −плана отдающего исполняемую часть, от его факта –
            // передаваемую; актуализация (ниже) гасит только их. Пару ищем по БЛОКУ ИСХОДНОГО планового объекта
            // (`parts[i].SourceId`), а не разрезанной части. ОБЯЗАТЕЛЬСТВО ПЕРЕД ЧУЖИМ ГАСИТСЯ НЕ ЗДЕСЬ, А У НЕГО (его учёт – в его
            // базе; извещений о погашении с 07.09.2026 нет – решение пользователя).
            step = "контрагент (отдающий): изъятие части";
            var giver = new (int PlanPart, int FactPart, bool Missing)?[parts.Count];
            for (var i = 0; i < parts.Count; i++)
            {
                var s0 = src[parts[i].SourceId];
                if (s0.Contra == 0 || !IsOwnSubjectTx(conn, tx, s0.Contra))
                {
                    continue;
                }

                // Измеритель переданного — первый ненулевой показатель в порядке перечня; всё пусто — нечего передавать.
                var recvMeasure = effective[i].A.FirstNonZero();
                if (recvMeasure is null)
                {
                    continue;
                }

                var recv = Math.Abs(effective[i].A.Value(recvMeasure));
                if (FindPairedPlan(conn, tx, parts[i].SourceId, s0.Contra, s0.ObjRef, wantNegative: true) is not { } gp)
                {
                    giver[i] = (0, 0, true);
                    continue;
                }

                // (1) −план отдающего: остаток обязательства (план больше переданного) – той же записью, тем же сроком и
                // признаками; Труд остаётся у исполняемой части (остаток ожидаемого труда не несёт, как прежде).
                var planPart = gp.Id;
                if (gp.Magnitude > recv)
                {
                    (planPart, _) = SplitOffTx(conn, tx, blockId, gp.Id, Amounts.Single(recvMeasure, recv).Negate(),
                        Amounts.Single(recvMeasure, gp.Magnitude - recv).Negate(), ReadLabor(conn, tx, gp.Id), Labor.Zero, opTime);
                }

                // (2) ФАКТ отдающего: передаётся сколько есть (в минус факт не уводим), остаток остаётся у него с его долей
                // труда (правило «б»). ПРИЗНАКИ НЕ СВЕРЯЕМ (решение пользователя): берём самую крупную подходящую строку.
                var typeCond = $"[{recvMeasure.Column}] > 0";
                int gfId = 0;
                var gFact = default(Amounts);
                using (var cmd = new OleDbCommand(
                    $"SELECT [ID],{Measures.ColumnsSql()} FROM {Q(TblObjects)} " +
                    $"WHERE [Субъект] = ? AND [Объект] = ? AND [Дата выбытия] IS NULL AND [Плановый] = ? " +
                    $"AND {typeCond} ORDER BY [{recvMeasure.Column}] DESC, [ID] DESC", conn, tx))
                {
                    cmd.Parameters.Add("?", OleDbType.Integer).Value = s0.Contra;
                    cmd.Parameters.Add("?", OleDbType.Integer).Value = s0.ObjRef;
                    cmd.Parameters.Add("?", OleDbType.Boolean).Value = false;
                    using var r = cmd.ExecuteReader();
                    if (r.Read())
                    {
                        gfId = Convert.ToInt32(r["ID"]);
                        gFact = Amounts.Read(r);
                    }
                }

                var factPart = 0;
                var gAvail = gfId != 0 ? gFact.Value(recvMeasure) : 0m;
                if (gAvail > 0m)
                {
                    factPart = gfId;
                    var gGiven = Math.Min(recv, gAvail);
                    if (gAvail > gGiven)
                    {
                        var w = PlanWithdrawal(conn, tx, s0.ObjRef, gFact, Amounts.Single(recvMeasure, gGiven));
                        ForbidPartialComposite(conn, tx, s0.ObjRef, ReadHistoryObject(conn, gfId)?.Composite == true, gFact, w.Taken);
                        var works = SplitWork(ReadLabor(conn, tx, gfId), new[] { w.Taken.WorkWeight, w.Remainder.WorkWeight });
                        (factPart, _) = SplitOffTx(conn, tx, blockId, gfId, w.Taken, w.Remainder, works[0], works[1], opTime);
                    }
                }

                giver[i] = (planPart, factPart, false);
            }

            // (б) Сама актуализация: одна операция на все объекты, по фазе на сторону.
            step = "операция";

            // Актуализировать можно и объект, ушедший к другому субъекту (передали
            // будущей датой — у него плановый объект, актуализирую я). В базе всегда
            // «Создание» = 0 и записавший субъект; «на стороне» подставляется при показе
            // тому, для кого операцию сделал кто-то другой.
            var opId = InsertTx(conn, tx, TblOperations,
                ("Блок", OleDbType.Integer, blockId),
                ("Номер операции", OleDbType.Integer, 10),
                ("Создание", OleDbType.Integer, 0),
                ("Инициатор", OleDbType.Integer, InitiatorOr(initiatorSubjectId, effective.Select(e => e.Subj))),
                ("Плановая", OleDbType.Boolean, false), // актуализация переводит в текущие
                ("Комментарий", OleDbType.LongVarWChar, commentText));

            // Фаза-расход: старые (плановые) объекты выбывают.
            step = "фаза-расход";
            var causePhaseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId),
                ("Расход", OleDbType.Boolean, true));
            foreach (var e in effective)
            {
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, causePhaseId), ("Объект", OleDbType.Integer, e.Id));
                SetDeparted(conn, tx, TblObjects, e.Id, opTime);
            }

            // Свойства фазы расхода – из окна (решение пользователя, 20.10.2026; прежде расход шёл без свойств).
            if (expensePhaseValues is { Count: > 0 })
            {
                WritePhaseValues(conn, tx, TblPhaseValues, causePhaseId, expensePhaseValues);
            }

            // Фаза-приход: новые (текущие) объекты. «Дата создания» = фактическое время
            // прихода (opTime). Плановый момент остаётся у выбывшего планового
            // объекта — они связаны этой же операцией.
            step = "фаза-приход";
            var effectPhaseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId),
                ("Расход", OleDbType.Boolean, false));

            // СТОРОНЫ СДЕЛКИ: у всех актуализируемых один контрагент — он отправитель по приходу,
            // а их владелец — получатель по расходу (в той же расходной фазе гасится −план
            // отдающего). Разные контрагенты в одной актуализации — стороны не пишем.
            var partyContras = effective.Select(e => e.Contra).Distinct().ToList();
            var partyOwners = effective.Select(e => e.Subj).Distinct().ToList();
            if (partyContras.Count == 1 && partyContras[0] != 0)
            {
                WriteDealParty(conn, tx, effectPhaseId, isExpense: false, partyContras[0]);
                if (partyOwners.Count == 1)
                {
                    WriteDealParty(conn, tx, causePhaseId, isExpense: true, partyOwners[0]);
                }
            }

            var created = new List<(int Id, int Subj, int ObjRef, Amounts A)>();
            for (var ei = 0; ei < effective.Count; ei++)
            {
                var e = effective[ei];
                // СВОЙ ОТДАЮЩИЙ (решение пользователя, 18.10.2026: свои приравнены к себе самому) – Пв и Ов переданной части его
                // факта переходят к получателю целиком, сверх Труда плана. Пара бывает только у своего (giver).
                var givenLabor = ei < giver.Length && giver[ei] is { Missing: false, FactPart: > 0 } gl
                    && IsOwnSubjectTx(conn, tx, e.Subj)
                    ? ReadLabor(conn, tx, gl.FactPart) : Labor.Zero;
                step = "новый объект";
                var newId = InsertTx(conn, tx, TblObjects, ObjectFields(e.A,
                    ("Субъект", OleDbType.Integer, e.Subj),
                    ("Объект", OleDbType.Integer, e.ObjRef),
                    ("Дата создания", OleDbType.DBTimeStamp, opTime),
                    // ФАКТ НАСЛЕДУЕТ ТРУД ПЛАНА (правило «г»). Связь план↔факт актуализация
                    // рвёт, но труд — не связь, а свойство вещи: сколько в неё вложено, столько
                    // в ней и пришло.
                    (WorkTimeRule.Column, OleDbType.Double, ReadLabor(conn, tx, e.Id) + givenLabor),
                    ("Составной", OleDbType.Boolean, e.Composite),
                    ("Сложный", OleDbType.Boolean, e.Complex),
                    ("Плановый", OleDbType.Boolean, false),
                    // КОНТРАГЕНТ ПЕРЕЖИВАЕТ АКТУАЛИЗАЦИЮ. Плановый объект помнил, от кого он
                    // ждётся; факт, в который он превращается, обязан помнить то же самое —
                    // иначе уровень «Контрагент» пуст ровно там, где контрагент и был.
                    ("Контрагент", OleDbType.Integer, e.Contra == 0 ? (object?)null : e.Contra)));
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, effectPhaseId), ("Объект", OleDbType.Integer, newId));

                created.Add((newId, e.Subj, e.ObjRef, e.A));
            }

            // Значения полей фазы (по приходу) — общие для операции.
            step = "значения фазы";
            foreach (var pv in phaseValues)
            {
                var val = TextNorm.Normalize(pv.Value);
                if (val.Length == 0)
                {
                    continue;
                }

                InsertRowTx(conn, tx, TblPhaseValues,
                    ("Фаза", OleDbType.Integer, effectPhaseId),
                    ("Поле", OleDbType.Integer, pv.FieldId),
                    ("Значение", OleDbType.LongVarWChar, val));
            }

            // Значения полей операции.
            step = "значения операции";
            foreach (var ov in operationValues)
            {
                var val = TextNorm.Normalize(ov.Value);
                if (val.Length == 0)
                {
                    continue;
                }

                InsertRowTx(conn, tx, TblOperationValues,
                    ("Операция", OleDbType.Integer, opId),
                    ("Поле", OleDbType.Integer, ov.FieldId),
                    ("Значение", OleDbType.LongVarWChar, val));
            }

            // Новые объекты — текущие: проверяем авто-соединение с идентичным активным
            // объектом (как при обычном добавлении). Время объединения = регистрация
            // актуализации. Плановые объекты авто-соединением не сливаются, здесь же
            // объекты уже фактические, поэтому isFuture: false.
            // Величины — по всем измерителям (этап 6 «новых измерителей», 02.10.2026): прежняя тройка
            // теряла объём, длину и площадь, и актуализированный объёмный объект падал на «другом
            // числовом поле» при тёзке. Пусто — ноль, как и прежде.
            // «РАБОТА ВЫПОЛНЕНА» (решение пользователя, 18.10.2026) – на создаваемые фактические объекты, поровну: отметка, акт
            // «Начислить труд» (34) пишет конец блока (WriteLabourOfBlock – после авто-соединения, на итог).
            if (addedWork > 0d && created.Count > 0)
            {
                var share = WorkTimeRule.Round(addedWork / created.Count) ?? 0d;
                foreach (var c in created)
                {
                    CreditLabour(tx, c.Subj, c.Id, share);
                }
            }

            step = "авто-соединение";
            foreach (var c in created)
            {
                MergeIdentical(conn, tx, c.Subj, blockId, regDate, c.Id, c.ObjRef, opTime,
                    c.A.NullsToZero(), isFuture: false);
            }

            // ===== ПАРНАЯ актуализация со стороны ПОЛУЧАТЕЛЯ (+план). Это ТА ЖЕ операция актуализации (НЕ вторая!): у неё в
            // фазах — объекты ОБЕИХ сторон, как у обмена. У получателя: Было +план → Стало факт (выше). У отдающего (зеркало):
            // гасим исполняемую часть его −плана и передаваемую часть его ФАКТА (отделены изъятием части до операции). Всё в
            // ОБЩИЕ фазы, поэтому в списке — одна операция: своя у получателя, «на стороне» у отдающего. Пары нет → сигнал. =====
            step = "контрагент (отдающий)";
            foreach (var g in giver)
            {
                if (g is not { } gv)
                {
                    continue;
                }

                if (gv.Missing)
                {
                    counterpartyPairMissing = true;
                    continue;
                }

                foreach (var id in new[] { gv.PlanPart, gv.FactPart })
                {
                    if (id == 0)
                    {
                        continue;
                    }

                    InsertRowTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, causePhaseId), ("Объект", OleDbType.Integer, id));
                    SetDeparted(conn, tx, TblObjects, id, opTime);
                }
            }

            // Плановые остатки (неактуализированная часть, остаток −плана отдающего) при совпадении
            // всех свойств авто-соединяются с тёзками (решение пользователя, 11.09.2026).
            step = "авто-соединение плановых";
            MergePlannedOfBlock(conn, tx, blockId);

            // Новые объекты операции ищут двойников для резерва (решение пользователя, 17.09.2026).
            AutoReserveOfBlock(conn, tx, blockId);

            LinkDealReplacementTx(conn, tx, replacesOperationId, blockId);
            CommitTx(conn, tx);
            return new ActualizationResult(counterpartyPairMissing, opId);
        }
        catch (Exception ex)
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }

            // Наши собственные отказы (InvalidOperationException) отдаём КАК ЕСТЬ: их текст
            // написан для пользователя, и служебное «[шаг: …]» перед ним только мешает.
            // Так же поступают ActualizeNegativePlan и CancelNegativePlan.
            throw ex is AutoMergeStructureException
                ? new AutoMergeStructureException(ex.Message)
                : ex is InvalidOperationException ? ex
                : StepError(step, ex);
        }
    }
}
