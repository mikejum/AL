using System;
using System.Collections.Generic;
using System.Data;
using System.Data.OleDb;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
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
        using var tx = conn.BeginTransaction();
        try
        {
            // Прочитать актуализируемый объект (копируем всё «в точности»). Значения
            // приводим к точным CLR-типам под параметры (иначе ACE: «Data type mismatch»).
            int subj, objRef, contra;
            DateTime editDate;
            int? qty;
            double? mass;
            decimal? sum;
            bool composite, complex;

            step = "чтение объекта";
            using (var cmd = new OleDbCommand(
                $"SELECT [Субъект], [Объект], [Дата создания], [Количество], [Масса], [Сумма], " +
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
                qty = r["Количество"] is null or DBNull ? null : Convert.ToInt32(r["Количество"]);
                mass = r["Масса"] is null or DBNull ? null : Convert.ToDouble(r["Масса"]);
                sum = r["Сумма"] is null or DBNull ? null : Convert.ToDecimal(r["Сумма"]);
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
            InsertTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, causePhaseId), ("Объект", OleDbType.Integer, oid));
            step = "выбытие";
            SetDeparted(conn, tx, TblObjects, oid, editDate);

            // Точно такой же объект, но текущий (Плановый = False). «В точности» включает и
            // КОНТРАГЕНТА: план помнил, от кого объект ждётся, и факт обязан помнить то же.
            step = "новый объект";
            var newId = InsertTx(conn, tx, TblObjects,
                ("Субъект", OleDbType.Integer, subj),
                ("Объект", OleDbType.Integer, objRef),
                ("Дата создания", OleDbType.DBTimeStamp, editDate),
                ("Количество", OleDbType.Integer, qty),
                ("Масса", OleDbType.Double, RoundMass(mass)),
                ("Сумма", OleDbType.Currency, sum),
                // ФАКТ НАСЛЕДУЕТ ТРУД ПЛАНА (правило «г»). Связь план↔факт актуализация рвёт
                // (правило пользователя), но вложенный труд — не связь, а свойство самой
                // вещи: обещали изделие, в которое вложено шесть часов, — столько же в нём и
                // пришло. Единственное место, где число переходит через этот разрыв.
                (WorkTimeRule.Column, OleDbType.Double, ReadWorkTime(conn, tx, oid)),
                ("Составной", OleDbType.Boolean, composite),
                ("Сложный", OleDbType.Boolean, complex),
                ("Плановый", OleDbType.Boolean, false),
                ("Контрагент", OleDbType.Integer, contra == 0 ? (object?)null : contra));

            // Фаза-приход: новый (текущий) объект.
            step = "фаза-приход";
            var effectPhaseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId),
                ("Расход", OleDbType.Boolean, false));
            step = "группа-приход";
            InsertTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, effectPhaseId), ("Объект", OleDbType.Integer, newId));

            // АКТУАЛИЗАЦИЯ ОЖИДАЕМОГО — ЭТО И ЕСТЬ ФАКТ ПОЛУЧЕНИЯ: отправитель — контрагент,
            // от которого объект ждали (см. DealParty; без контрагента — не сделка, пусто).
            WriteDealParty(conn, tx, effectPhaseId, isExpense: false, contra);

            // Новые объекты операции ищут двойников для резерва (решение пользователя, 17.09.2026).
            AutoReserveOfBlock(conn, tx, blockId);

            tx.Commit();
        }
        catch (Exception ex)
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw ex is AutoMergeStructureException
                ? new AutoMergeStructureException(ex.Message)
                : new InvalidOperationException($"[шаг: {step}] {ex.Message}", ex);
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
        var signCond = wantNegative
            ? "([Количество] < 0 OR [Масса] < 0 OR [Сумма] < 0)"
            : "([Количество] > 0 OR [Масса] > 0 OR [Сумма] > 0)";

        static (int Id, decimal Magnitude, int TypeField)? ReadPair(OleDbDataReader r)
        {
            if (!r.Read())
            {
                return null;
            }

            var id = Convert.ToInt32(r["ID"]);
            var q = ToIntOrNull(r["Количество"]);
            var m = ToDoubleOrNull(r["Масса"]);
            var s = ToDecimalOrNull(r["Сумма"]);
            if ((q ?? 0) != 0) return (id, Math.Abs((decimal)q!.Value), 0);
            if ((m ?? 0d) != 0d) return (id, Math.Abs((decimal)m!.Value), 1);
            return (id, Math.Abs(s ?? 0m), 2);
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
                $"SELECT ob.[ID], ob.[Количество], ob.[Масса], ob.[Сумма] FROM ((({Q(TblRecords)} g " +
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
            $"SELECT TOP 1 [ID], [Количество], [Масса], [Сумма] FROM {Q(TblObjects)} " +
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
            $"SELECT TOP 1 [ID], [Количество], [Масса], [Сумма] FROM {Q(TblObjects)} " +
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
        IReadOnlyList<PhaseValueData>? operationValues = null)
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
        using var tx = conn.BeginTransaction();
        try
        {
            step = "чтение пометки";
            int subj, objRef, contra;
            DateTime planDate;
            int? qty; double? mass; decimal? sum;
            bool composite, complex, planned;
            using (var cmd = new OleDbCommand(
                $"SELECT [Субъект],[Объект],[Дата создания],[Количество],[Масса],[Сумма]," +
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
                qty = ToIntOrNull(r["Количество"]);
                mass = ToDoubleOrNull(r["Масса"]);
                sum = ToDecimalOrNull(r["Сумма"]);
                composite = r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]);
                complex = r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]);
                planned = r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]);
            }

            if (!planned)
            {
                throw new InvalidOperationException("Объект не плановый – это не плановое удаление.");
            }

            // Тип и величина к изъятию — по ОТРИЦАТЕЛЬНОМУ полю.
            int typeField; // 0 — количество, 1 — масса, 2 — номинал
            decimal need;
            if ((qty ?? 0) < 0) { typeField = 0; need = -qty!.Value; }
            else if ((mass ?? 0d) < 0d) { typeField = 1; need = -(decimal)mass!.Value; }
            else if ((sum ?? 0m) < 0m) { typeField = 2; need = -sum!.Value; }
            else
            {
                throw new InvalidOperationException("Это не плановое удаление: величина не отрицательна.");
            }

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
            var typeCond = typeField == 0 ? "[Количество] > 0" : typeField == 1 ? "[Масса] > 0" : "[Сумма] > 0";
            var orderCol = typeField == 0 ? "[Количество]" : typeField == 1 ? "[Масса]" : "[Сумма]";
            int fId = 0;
            decimal avail = 0m;
            var found = false;
            using (var cmd = new OleDbCommand(
                $"SELECT [ID],[Количество],[Масса],[Сумма] FROM {Q(TblObjects)} " +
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
                    avail = typeField == 0 ? (r["Количество"] is null or DBNull ? 0 : Convert.ToInt32(r["Количество"]))
                        : typeField == 1 ? (r["Масса"] is null or DBNull ? 0m : (decimal)Convert.ToDouble(r["Масса"]))
                        : (r["Сумма"] is null or DBNull ? 0m : Convert.ToDecimal(r["Сумма"]));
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
                    $"SELECT [ID],[Количество],[Масса],[Сумма] FROM {Q(TblObjects)} " +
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
                    avail = typeField == 0 ? (rr["Количество"] is null or DBNull ? 0 : Convert.ToInt32(rr["Количество"]))
                        : typeField == 1 ? (rr["Масса"] is null or DBNull ? 0m : (decimal)Convert.ToDouble(rr["Масса"]))
                        : (rr["Сумма"] is null or DBNull ? 0m : Convert.ToDecimal(rr["Сумма"]));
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
                    InsertTx(conn, tx, TblOperationValues,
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

            // Свойства РАСХОДНОЙ фазы (единственной содержательной у планового расхода).
            if (phaseValues is not null)
            {
                step = "свойства фазы расхода";
                foreach (var pv in phaseValues)
                {
                    var val = TextNorm.Normalize(pv.Value);
                    if (val.Length == 0) continue;
                    InsertTx(conn, tx, TblPhaseValues,
                        ("Фаза", OleDbType.Integer, expensePhaseId),
                        ("Поле", OleDbType.Integer, pv.FieldId),
                        ("Значение", OleDbType.LongVarWChar, val));
                }
            }

            InsertTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, expensePhaseId), ("Объект", OleDbType.Integer, oid));
            SetDeparted(conn, tx, TblObjects, oid, opDate);
            InsertTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, expensePhaseId), ("Объект", OleDbType.Integer, fId));
            SetDeparted(conn, tx, TblObjects, fId, opDate);

            // Приход: остаток факта (если было больше), недоизъятый остаток плана И — для пары —
            // объекты контрагента. Приходная фаза ОДНА на всю операцию: операция одна (своя у
            // отдающего, «на стороне» у получателя), второй операции у контрагента НЕ заводим.
            var needIncome = remainder > 0m || leftover > 0m || (contra != 0 && actual > 0m);
            var incomePhaseId = 0;
            if (needIncome)
            {
                step = "фаза-приход";
                incomePhaseId = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));

                // В той же приходной фазе объекты получает контрагент — отправитель для него мы.
                if (contra != 0 && actual > 0m)
                {
                    WriteDealParty(conn, tx, incomePhaseId, isExpense: false, subj);
                }
            }

            // Половины резерва выбывают обе; были ли они связаны — помним, чтобы связать
            // остатки (решение пользователя, 12.09.2026, п. 10 ТЗ).
            var pairWasReserved = fId != 0 && ReadReserve(conn, tx, oid) == fId;
            var remObjId = 0;
            var leftObjId = 0;

            if (remainder > 0m)
            {
                // ОСТАТОК ФАКТА ОСТАЁТСЯ У ВЛАДЕЛЬЦА, и с ним остаётся его доля труда
                // (правило «б»): ушедшая часть унесла свою — но, уйдя к контрагенту, она
                // труд теряет (правило «в»), поэтому здесь считаем именно долю остатка.
                var factShare = SplitWork(ReadWorkTime(conn, tx, fId),
                    new[] { (double)actual, (double)remainder });

                var (rq, rm, rs) = NumForType(typeField, remainder);
                var remId = remObjId = InsertTx(conn, tx, TblObjects,
                    ("Субъект", OleDbType.Integer, subj),
                    ("Объект", OleDbType.Integer, objRef),
                    ("Дата создания", OleDbType.DBTimeStamp, opDate),
                    ("Количество", OleDbType.Integer, rq),
                    ("Масса", OleDbType.Double, rm is null ? null : RoundMass(rm)),
                    ("Сумма", OleDbType.Currency, rs),
                    (WorkTimeRule.Column, OleDbType.Double, factShare[1]),
                    ("Составной", OleDbType.Boolean, composite),
                    ("Сложный", OleDbType.Boolean, complex),
                    ("Плановый", OleDbType.Boolean, false));
                InsertTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, incomePhaseId), ("Объект", OleDbType.Integer, remId));
            }

            if (leftover > 0m)
            {
                // Недоизъятое остаётся ПЛАНОВЫМ (отрицательным) на прежнюю дату плана. Для пары
                // сохраняем «Контрагент», чтобы остаток можно было доактуализировать совместно.
                var (lq, lm, ls) = NumForType(typeField, -leftover);
                var leftId = leftObjId = InsertTx(conn, tx, TblObjects,
                    ("Субъект", OleDbType.Integer, subj),
                    ("Объект", OleDbType.Integer, objRef),
                    ("Дата создания", OleDbType.DBTimeStamp, planDate),
                    ("Количество", OleDbType.Integer, lq),
                    ("Масса", OleDbType.Double, lm is null ? null : RoundMass(lm)),
                    ("Сумма", OleDbType.Currency, ls),
                    ("Составной", OleDbType.Boolean, composite),
                    ("Сложный", OleDbType.Boolean, complex),
                    ("Плановый", OleDbType.Boolean, true),
                    ("Контрагент", OleDbType.Integer, contra == 0 ? (object?)null : contra));
                InsertTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, incomePhaseId), ("Объект", OleDbType.Integer, leftId));
            }

            // РЕЗЕРВ ПОСЛЕ АКТУАЛИЗАЦИИ (решение пользователя, 12.09.2026, пп. 5, 10 ТЗ).
            // Обе половины выбыли: списаны и основание, и отложенная под него вещь. Если
            // актуализация ЧАСТИЧНАЯ и остались обе половины — недоизъятый план и остаток вещи, —
            // резерв продолжается между ними. Если осталась только вещь (план исполнен целиком),
            // она свободна. Ссылки выбывших половин стираем: в базе висячих не держим. Продолжение
            // резерва — РАВНЫМИ величинами (решение пользователя, 17.09.2026) и только при
            // включённом резервировании (см. PairReserveByIds).
            if (pairWasReserved)
            {
                WriteReserve(conn, tx, oid, ObjectReserve.Free);
                WriteReserve(conn, tx, fId, ObjectReserve.Free);

                if (remObjId != 0 && leftObjId != 0)
                {
                    PairReserveByIds(conn, tx, blockId, leftObjId, remObjId);
                }
            }

            // ===== ПАРНАЯ актуализация: сторона контрагента (получателя) В ТОЙ ЖЕ операции =====
            // Пара Передачи/Обмена (задан «Контрагент»): у получателя ФАКТ на переданную величину
            // и (частичное) гашение его парного +плана — ТЕМИ ЖЕ расходной/приходной фазами (не
            // отдельной операцией). Пары нет — факт всё равно создаём, сигнал уходит для сообщения.
            // ⚠️ ТОЛЬКО СВОЕМУ КОНТРАГЕНТУ. Половина чужого в нашей базе не пишется (правило «за
            // контрагента не пишет никто», см. MirrorlessSkip): чужой гасит долг у себя сам.
            // Прежде факт заводился и чужому.
            if (contra != 0 && actual > 0m && IsOwnSubjectTx(conn, tx, contra))
            {
                var pair = FindPairedPlan(conn, tx, oid, contra, objRef, wantNegative: false);

                DateTime pairPlanDate = planDate;
                decimal pairMag = 0m;
                if (pair is { } pr)
                {
                    pairMag = pr.Magnitude;
                    using (var pc = new OleDbCommand(
                        $"SELECT [Дата создания] FROM {Q(TblObjects)} WHERE [ID] = ?", conn, tx))
                    {
                        pc.Parameters.Add("?", OleDbType.Integer).Value = pr.Id;
                        var pv = pc.ExecuteScalar();
                        pairPlanDate = pv is null or DBNull ? planDate : Convert.ToDateTime(pv);
                    }

                    step = "контрагент: расход парного плана";
                    InsertTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, expensePhaseId), ("Объект", OleDbType.Integer, pr.Id));
                    SetDeparted(conn, tx, TblObjects, pr.Id, opDate);
                }
                else
                {
                    counterpartyPairMissing = true;
                }

                step = "контрагент: приход факта";
                var (cq, cm, cs) = NumForType(typeField, actual);
                var cFactId = InsertTx(conn, tx, TblObjects,
                    ("Субъект", OleDbType.Integer, contra),
                    ("Объект", OleDbType.Integer, objRef),
                    ("Дата создания", OleDbType.DBTimeStamp, opDate),
                    ("Количество", OleDbType.Integer, cq),
                    ("Масса", OleDbType.Double, cm is null ? null : RoundMass(cm)),
                    ("Сумма", OleDbType.Currency, cs),
                    // РАБОЧЕЕ ВРЕМЯ ОЧИЩАЕТСЯ ПРИ ПЕРЕДАЧЕ (правило «в»): объект поступает к
                    // субъекту от контрагента с нулевым трудом. Чужой труд своим не считают —
                    // получатель за него не работал, а заплатил (это уже цена, а не труд).
                    (WorkTimeRule.Column, OleDbType.Double, 0d),
                    ("Составной", OleDbType.Boolean, composite),
                    ("Сложный", OleDbType.Boolean, complex),
                    ("Плановый", OleDbType.Boolean, false),
                    // КОНТРАГЕНТ ФАКТА — держатель −плана, то есть тот, ОТ КОГО объект пришёл.
                    // План его знал, а факт терял: отчётный уровень «Контрагент» после
                    // актуализации выходил пустым.
                    ("Контрагент", OleDbType.Integer, subj == 0 ? (object?)null : subj));
                InsertTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, incomePhaseId), ("Объект", OleDbType.Integer, cFactId));

                // Остаток парного +плана (если он больше переданного) — снова плановым, тот же срок.
                var pairLeftover = pairMag - actual;
                if (pair is not null && pairLeftover > 0m)
                {
                    var (pq, pm, ps) = NumForType(typeField, pairLeftover);
                    var pLeftId = InsertTx(conn, tx, TblObjects,
                        ("Субъект", OleDbType.Integer, contra),
                        ("Объект", OleDbType.Integer, objRef),
                        ("Дата создания", OleDbType.DBTimeStamp, pairPlanDate),
                        ("Количество", OleDbType.Integer, pq),
                        ("Масса", OleDbType.Double, pm is null ? null : RoundMass(pm)),
                        ("Сумма", OleDbType.Currency, ps),
                        ("Составной", OleDbType.Boolean, composite),
                        ("Сложный", OleDbType.Boolean, complex),
                        ("Плановый", OleDbType.Boolean, true),
                        ("Контрагент", OleDbType.Integer, subj));
                    InsertTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, incomePhaseId), ("Объект", OleDbType.Integer, pLeftId));
                }
            }

            // Остатки обязательств (−план отдающего, +план контрагента) при совпадении всех свойств
            // авто-соединяются с тёзками (решение пользователя, 11.09.2026).
            step = "авто-соединение плановых";
            MergePlannedOfBlock(conn, tx, blockId);

            // Новые объекты операции ищут двойников для резерва (решение пользователя, 17.09.2026).
            AutoReserveOfBlock(conn, tx, blockId);

            tx.Commit();
            return leftover > 0m;
        }
        catch (Exception ex)
        {
            try { tx.Rollback(); } catch { /* игнорируем */ }
            throw ex is InvalidOperationException
                ? ex
                : new InvalidOperationException($"[шаг: {step}] {ex.Message}", ex);
        }
    }

    /// <summary>Числовые поля объекта заданного типа (0 количество, 1 масса, 2 номинал) по величине.</summary>
    private static (int? Qty, double? Mass, decimal? Sum) NumForType(int type, decimal value) => type switch
    {
        0 => ((int?)decimal.ToInt32(decimal.Round(value, 0, MidpointRounding.AwayFromZero)), null, null),
        1 => (null, (double?)(double)value, null),
        _ => (null, null, (decimal?)value)
    };

    public NegativePlanPreview? GetNegativePlanPreview(object objectId)
    {
        const string TblObjects = "Объекты";
        const string CatalogObjects = "Справочник объектов";

        var oid = Convert.ToInt32(objectId);
        using var conn = OpenConnection();

        // Отрицательная плановая пометка.
        int subj, objRef;
        int? qty; double? mass; decimal? sum;
        bool planned;
        using (var cmd = new OleDbCommand(
            $"SELECT [Субъект],[Объект],[Количество],[Масса],[Сумма]," +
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
            qty = ToIntOrNull(r["Количество"]);
            mass = ToDoubleOrNull(r["Масса"]);
            sum = ToDecimalOrNull(r["Сумма"]);
            planned = r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]);
        }

        if (!planned)
        {
            return null;
        }

        // Тип и величина к списанию — по ОТРИЦАТЕЛЬНОМУ полю (показываем положительной).
        int typeField;
        int? planQty = null; double? planMass = null; decimal? planSum = null;
        if ((qty ?? 0) < 0) { typeField = 0; planQty = -qty!.Value; }
        else if ((mass ?? 0d) < 0d) { typeField = 1; planMass = -mass!.Value; }
        else if ((sum ?? 0m) < 0m) { typeField = 2; planSum = -sum!.Value; }
        else
        {
            return null; // не плановое удаление
        }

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
        var typeCond = typeField == 0 ? "[Количество] > 0" : typeField == 1 ? "[Масса] > 0" : "[Сумма] > 0";
        var orderCol = typeField == 0 ? "[Количество]" : typeField == 1 ? "[Масса]" : "[Сумма]";
        var hasFactual = false;
        var fId = 0;
        int? factQty = null; double? factMass = null; decimal? factSum = null;
        using (var cmd = new OleDbCommand(
            $"SELECT [ID],[Количество],[Масса],[Сумма] FROM {Q(TblObjects)} " +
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
                factQty = ToIntOrNull(r["Количество"]);
                factMass = ToDoubleOrNull(r["Масса"]);
                factSum = ToDecimalOrNull(r["Сумма"]);
            }
        }

        return new NegativePlanPreview(oid, name, typeField,
            planQty, planMass, planSum, composite, complex,
            hasFactual, fId, factQty, factMass, factSum);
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
        int? qty;
        double? mass;
        decimal? sum;
        double work;
        bool obligation;
        bool reserved;

        using (var cmd = new OleDbCommand(
            $"SELECT [Объект], [Дата создания], [Количество], [Масса], [Сумма], " +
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
            qty = r["Количество"] is null or DBNull ? null : Convert.ToInt32(r["Количество"]);
            mass = r["Масса"] is null or DBNull ? null : Convert.ToDouble(r["Масса"]);
            sum = r["Сумма"] is null or DBNull ? null : Convert.ToDecimal(r["Сумма"]);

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
                        && !string.Equals(c, PriceCatalog.Price, StringComparison.OrdinalIgnoreCase))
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

        return new ActualizationSource(oid, name, editDate, registrationDate, qty, mass, sum, composite, complex,
            catalogFields, comment, phaseVals, opVals, work, obligation, reserved);
    }

    // ⚠️ ActualizeObjectEdited (обёртка на один объект) УДАЛЁН: все окна зовут
    // ActualizeObjectsEdited — и списком, и на один объект. Обёртка не звалась ниоткуда.

    public ActualizationResult ActualizeObjectsEdited(IReadOnlyList<MergePartInput> parts, DateTime registrationDate,
        DateTime operationTime, string? comment, IReadOnlyList<PhaseValueData> phaseValues,
        IReadOnlyList<PhaseValueData> operationValues, int initiatorSubjectId = 0)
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
        using var tx = conn.BeginTransaction();
        try
        {
            // Все исходные объекты разом — до вставок.
            step = "чтение объектов";
            var src = new Dictionary<int, (int Subj, int ObjRef, DateTime PlannedArrival, int? Qty,
                double? Mass, decimal? Sum, bool Composite, bool Complex, int Contra)>();
            var idList = string.Join(",", parts.Select(p => p.SourceId));
            using (var cmd = new OleDbCommand(
                $"SELECT [ID], [Субъект], [Объект], [Дата выбытия], [Плановый], [Дата создания], [Количество], " +
                $"[Масса], [Сумма], {ObjectTraits.CompositeOfObjectSql()}, {ObjectTraits.ComplexOfObjectSql()}, [Контрагент] FROM {Q(TblObjects)} WHERE [ID] IN ({idList})", conn, tx))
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
                        r["Количество"] is null or DBNull ? null : Convert.ToInt32(r["Количество"]),
                        r["Масса"] is null or DBNull ? null : Convert.ToDouble(r["Масса"]),
                        r["Сумма"] is null or DBNull ? null : Convert.ToDecimal(r["Сумма"]),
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
            var effective = new List<(int Id, int Subj, int ObjRef, DateTime PlannedArrival, int? Qty,
                double? Mass, decimal? Sum, bool Composite, bool Complex, int Contra)>();

            foreach (var p in parts)
            {
                var s = src[p.SourceId];
                var oid = p.SourceId;
                var qty = s.Qty;
                var mass = s.Mass;
                var sum = s.Sum;

                if (!p.WholeObject)
                {
                    int? takenQty = qty is null ? null : Math.Max(0, Math.Min(qty.Value, p.TakenQty ?? qty.Value));
                    double? takenMass = mass is null ? null : Math.Max(0d, Math.Min(mass.Value, p.TakenMass ?? mass.Value));
                    decimal? takenSum = sum is null ? null : Math.Max(0m, Math.Min(sum.Value, p.TakenSum ?? sum.Value));

                    int? remQty = qty is null ? null : qty.Value - (takenQty ?? 0);
                    double? remMass = mass is null ? null : mass.Value - (takenMass ?? 0d);
                    decimal? remSum = sum is null ? null : sum.Value - (takenSum ?? 0m);

                    var hasRemainder = (remQty ?? 0) > 0 || (remMass ?? 0d) > 1e-9 || (remSum ?? 0m) > 0m;

                    // Составной объект берётся только целиком (см. ForbidPartialComposite).
                    if (hasRemainder)
                    {
                        ForbidPartialComposite(conn, tx, s.ObjRef, s.Composite, qty, takenQty, mass, takenMass, sum, takenSum);
                    }

                    // Количество — только у штучного (по формату эталона; решение пользователя,
                    // 26.09.2026): у весового и денежного его нет, обе половины пишутся без него; у
                    // штучного при делении по массе обе половины получают не меньше единицы.
                    if (!IsPieceFormatTx(conn, tx, s.ObjRef, qty, mass, sum))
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
                        var wTaken = takenMass ?? 0d;
                        var wRem = remMass ?? 0d;

                        if (MassUnits(mass) > 0 && MassUnits(mass) < 2)
                        {
                            step = "авто-изменение (обнуление массы)";
                            oid = AutoZeroMass(conn, tx, blockId, oid, s.PlannedArrival, isPlanned: true);
                            mass = 0d;
                            takenMass = 0d;
                            remMass = 0d;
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
                        InsertTx(conn, tx, TblRecords,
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
                        var planWork = SplitWork(ReadWorkTime(conn, tx, oid), new[]
                        {
                            (double)(takenQty ?? 0) + wTaken + (double)(takenSum ?? 0m),
                            (double)(remQty ?? 0) + wRem + (double)(remSum ?? 0m)
                        });

                        var partId = InsertTx(conn, tx, TblObjects,
                            ("Субъект", OleDbType.Integer, s.Subj),
                            ("Объект", OleDbType.Integer, s.ObjRef),
                            ("Дата создания", OleDbType.DBTimeStamp, s.PlannedArrival),
                            ("Количество", OleDbType.Integer, takenQty),
                            ("Масса", OleDbType.Double, RoundMass(takenMass)),
                            ("Сумма", OleDbType.Currency, takenSum),
                            (WorkTimeRule.Column, OleDbType.Double, planWork[0]),
                            ("Составной", OleDbType.Boolean, s.Composite),
                            ("Сложный", OleDbType.Boolean, s.Complex),
                            ("Плановый", OleDbType.Boolean, true),
                            // Пара Передачи/Обмена: обе половины наследуют «Контрагент»,
                            // чтобы остаток +плана можно было доактуализировать по паре.
                            ("Контрагент", OleDbType.Integer, s.Contra == 0 ? (object?)null : s.Contra));
                        InsertTx(conn, tx, TblRecords,
                            ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, partId));

                        var remId = InsertTx(conn, tx, TblObjects,
                            ("Субъект", OleDbType.Integer, s.Subj),
                            ("Объект", OleDbType.Integer, s.ObjRef),
                            ("Дата создания", OleDbType.DBTimeStamp, s.PlannedArrival),
                            ("Количество", OleDbType.Integer, remQty),
                            ("Масса", OleDbType.Double, RoundMass(remMass)),
                            ("Сумма", OleDbType.Currency, remSum),
                            (WorkTimeRule.Column, OleDbType.Double, planWork[1]),
                            ("Составной", OleDbType.Boolean, s.Composite),
                            ("Сложный", OleDbType.Boolean, s.Complex),
                            ("Плановый", OleDbType.Boolean, true),
                            ("Контрагент", OleDbType.Integer, s.Contra == 0 ? (object?)null : s.Contra));
                        InsertTx(conn, tx, TblRecords,
                            ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, remId));

                        // ПАРТИИ КУЧИ — КАК ВО ВСЕХ ПРОЧИХ ОПЕРАЦИЯХ (просьба 10.09.2026):
                        // взятые штуки уходят отделённой части по методу выбытия (ФИФО/ЛИФО),
                        // остальные остаются остатку. Прежде актуализация делила объект своим
                        // разделением и партий не касалась вовсе — единственное место, где
                        // общий механизм обходился стороной (см. Lots.TakeLots).
                        TakeLots(conn, tx, splitSource, partId, remId, opTime);

                        // Дальше актуализируется отделённая часть.
                        oid = partId;
                        qty = takenQty;
                        mass = takenMass;
                        sum = takenSum;
                    }
                }

                effective.Add((oid, s.Subj, s.ObjRef, s.PlannedArrival, qty, mass, sum, s.Composite,
                    s.Complex, s.Contra));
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
                InsertTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, causePhaseId), ("Объект", OleDbType.Integer, e.Id));
                SetDeparted(conn, tx, TblObjects, e.Id, opTime);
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

            var created = new List<(int Id, int Subj, int ObjRef, int Qty, double Mass, decimal Sum)>();
            foreach (var e in effective)
            {
                step = "новый объект";
                var newId = InsertTx(conn, tx, TblObjects,
                    ("Субъект", OleDbType.Integer, e.Subj),
                    ("Объект", OleDbType.Integer, e.ObjRef),
                    ("Дата создания", OleDbType.DBTimeStamp, opTime),
                    ("Количество", OleDbType.Integer, e.Qty),
                    ("Масса", OleDbType.Double, RoundMass(e.Mass)),
                    ("Сумма", OleDbType.Currency, e.Sum),
                    // ФАКТ НАСЛЕДУЕТ ТРУД ПЛАНА (правило «г»). Связь план↔факт актуализация
                    // рвёт, но труд — не связь, а свойство вещи: сколько в неё вложено, столько
                    // в ней и пришло.
                    (WorkTimeRule.Column, OleDbType.Double, ReadWorkTime(conn, tx, e.Id)),
                    ("Составной", OleDbType.Boolean, e.Composite),
                    ("Сложный", OleDbType.Boolean, e.Complex),
                    ("Плановый", OleDbType.Boolean, false),
                    // КОНТРАГЕНТ ПЕРЕЖИВАЕТ АКТУАЛИЗАЦИЮ. Плановый объект помнил, от кого он
                    // ждётся; факт, в который он превращается, обязан помнить то же самое —
                    // иначе уровень «Контрагент» пуст ровно там, где контрагент и был.
                    ("Контрагент", OleDbType.Integer, e.Contra == 0 ? (object?)null : e.Contra));
                InsertTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, effectPhaseId), ("Объект", OleDbType.Integer, newId));

                created.Add((newId, e.Subj, e.ObjRef, e.Qty ?? 0, e.Mass ?? 0d, e.Sum ?? 0m));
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

                InsertTx(conn, tx, TblPhaseValues,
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

                InsertTx(conn, tx, TblOperationValues,
                    ("Операция", OleDbType.Integer, opId),
                    ("Поле", OleDbType.Integer, ov.FieldId),
                    ("Значение", OleDbType.LongVarWChar, val));
            }

            // Новые объекты — текущие: проверяем авто-соединение с идентичным активным
            // объектом (как при обычном добавлении). Время объединения = регистрация
            // актуализации. Плановые объекты авто-соединением не сливаются, здесь же
            // объекты уже фактические, поэтому isFuture: false.
            step = "авто-соединение";
            foreach (var c in created)
            {
                MergeIdentical(conn, tx, c.Subj, blockId, regDate, c.Id, c.ObjRef, opTime,
                    c.Qty, c.Mass, c.Sum, isFuture: false);
            }

            // ===== ПАРНАЯ актуализация со стороны ПОЛУЧАТЕЛЯ (+план). Это ТА ЖЕ операция
            // актуализации (НЕ вторая!): она одна, но у неё в фазах — объекты ОБЕИХ сторон, как
            // у обмена. У получателя: Было +план → Стало факт (расход/приход выше). У отдающего
            // (зеркало): гасим парный −план (остаток обязательства — снова −планом) и вычитаем
            // переданное из его ФАКТА (Было его факт → Стало остаток). Всё в ОБЩИЕ фазы
            // (`causePhaseId`/`effectPhaseId`), поэтому в списке — одна операция: своя у
            // получателя, «на стороне» у отдающего. Пары нет → сигнал для сообщения. Пару ищем
            // по БЛОКУ ИСХОДНОГО планового объекта (`parts[i].SourceId`), а не разрезанной части. =====
            step = "контрагент (отдающий)";

            // ОБЯЗАТЕЛЬСТВО ПЕРЕД ЧУЖИМ ГАСИТСЯ НЕ ЗДЕСЬ, А У НЕГО. Его учёт — в его базе, парного
            // −плана в нашей нет и быть не может, и «пара не найдена» тут не сбой, а порядок
            // вещей.
            for (var i = 0; i < parts.Count; i++)
            {
                var s0 = src[parts[i].SourceId];
                if (s0.Contra == 0)
                {
                    continue; // не пара Передачи/Обмена
                }

                if (!IsOwnSubjectTx(conn, tx, s0.Contra))
                {
                    // Чужой гасит долг у себя сам (извещений о погашении с 07.09.2026 нет —
                    // решение пользователя); парного плана у него в нашей базе нет.
                    continue;
                }

                var f = created[i]; // созданный получателю факт этой части

                int tf; decimal recv;
                if (f.Qty != 0) { tf = 0; recv = Math.Abs((decimal)f.Qty); }
                else if (f.Mass != 0d) { tf = 1; recv = Math.Abs((decimal)f.Mass); }
                else if (f.Sum != 0m) { tf = 2; recv = Math.Abs(f.Sum); }
                else continue; // нечего передавать

                var gpair = FindPairedPlan(conn, tx, parts[i].SourceId, s0.Contra, s0.ObjRef, wantNegative: true);
                if (gpair is not { } gp)
                {
                    counterpartyPairMissing = true;
                    continue;
                }

                var gid = gp.Id;
                var gmag = gp.Magnitude;

                // (1) Гасим −план отдающего В ТОЙ ЖЕ расходной фазе; остаток обязательства
                //     (если план больше переданного) — снова −планом на прежний срок.
                step = "отдающий: расход −плана";
                DateTime gPlanDate = opTime;
                var gPlanComposite = false;
                var gPlanComplex = false;
                using (var pc = new OleDbCommand(
                    $"SELECT [Дата создания], {ObjectTraits.CompositeOfObjectSql()}, {ObjectTraits.ComplexOfObjectSql()} FROM {Q(TblObjects)} WHERE [ID] = ?",
                    conn, tx))
                {
                    pc.Parameters.Add("?", OleDbType.Integer).Value = gid;
                    using var pr = pc.ExecuteReader();
                    if (pr.Read())
                    {
                        if (pr["Дата создания"] is not (null or DBNull))
                        {
                            gPlanDate = Convert.ToDateTime(pr["Дата создания"]);
                        }

                        gPlanComposite = pr["Составной"] is not (null or DBNull)
                            && Convert.ToBoolean(pr["Составной"]);
                        gPlanComplex = pr["Сложный"] is not (null or DBNull)
                            && Convert.ToBoolean(pr["Сложный"]);
                    }
                }

                InsertTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, causePhaseId), ("Объект", OleDbType.Integer, gid));
                SetDeparted(conn, tx, TblObjects, gid, opTime);

                var gLeftover = gmag - recv;
                if (gLeftover > 0m)
                {
                    var (lq, lm, ls) = NumForType(tf, -gLeftover);
                    // ОСТАТОК ОБЯЗАТЕЛЬСТВА — ТОТ ЖЕ ОБЪЕКТ, что и погашенный: переносим и срок,
                    // и признаки. Прежде здесь стояли жёсткие «нет»/«нет», и остаток становился
                    // простым элементарным. Отдающему это потом мешало его актуализировать:
                    // фактический объект для списания ищется в том числе ПО СОВПАДЕНИЮ признаков,
                    // и составной объект под такой остаток уже не подходил.
                    var gLeftId = InsertTx(conn, tx, TblObjects,
                        ("Субъект", OleDbType.Integer, s0.Contra),
                        ("Объект", OleDbType.Integer, s0.ObjRef),
                        ("Дата создания", OleDbType.DBTimeStamp, gPlanDate),
                        ("Количество", OleDbType.Integer, lq),
                        ("Масса", OleDbType.Double, lm is null ? null : RoundMass(lm)),
                        ("Сумма", OleDbType.Currency, ls),
                        // Остаток ОЖИДАЕМОГО (плановый объект получателя) труда не несёт:
                        // полученное от контрагента приходит с нулевым трудом (правило «в»),
                        // и его план о чужом труде знать не может.
                        (WorkTimeRule.Column, OleDbType.Double, 0d),
                        ("Составной", OleDbType.Boolean, gPlanComposite),
                        ("Сложный", OleDbType.Boolean, gPlanComplex),
                        ("Плановый", OleDbType.Boolean, true),
                        ("Контрагент", OleDbType.Integer, s0.Subj));
                    InsertTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, effectPhaseId), ("Объект", OleDbType.Integer, gLeftId));
                }

                // (2) Вычитаем переданное из ФАКТА отдающего В ТЕХ ЖЕ фазах: его фактический
                //     тёзка выбывает, остаток (факт − переданное) появляется снова. Факта
                //     нет/не хватает — вычитаем сколько есть (в минус факт не уводим).
                step = "отдающий: вычет из факта";
                var typeCond = tf == 0 ? "[Количество] > 0" : tf == 1 ? "[Масса] > 0" : "[Сумма] > 0";
                var orderCol = tf == 0 ? "[Количество]" : tf == 1 ? "[Масса]" : "[Сумма]";
                int gfId = 0; decimal gAvail = 0m; bool gComposite = false, gComplex = false;

                // ПРИЗНАКИ НЕ СВЕРЯЕМ (решение пользователя): обещано название, а в каком виде
                // оно у контрагента лежит — его дело. Берём самую крупную подходящую строку.
                using (var cmd = new OleDbCommand(
                    $"SELECT [ID],[Количество],[Масса],[Сумма],{ObjectTraits.CompositeOfObjectSql()},{ObjectTraits.ComplexOfObjectSql()} FROM {Q(TblObjects)} " +
                    $"WHERE [Субъект] = ? AND [Объект] = ? AND [Дата выбытия] IS NULL AND [Плановый] = ? " +
                    $"AND {typeCond} ORDER BY {orderCol} DESC, [ID] DESC", conn, tx))
                {
                    cmd.Parameters.Add("?", OleDbType.Integer).Value = s0.Contra;
                    cmd.Parameters.Add("?", OleDbType.Integer).Value = s0.ObjRef;
                    cmd.Parameters.Add("?", OleDbType.Boolean).Value = false;
                    using var r = cmd.ExecuteReader();
                    if (r.Read())
                    {
                        gfId = Convert.ToInt32(r["ID"]);
                        gAvail = tf == 0 ? (r["Количество"] is null or DBNull ? 0 : Convert.ToInt32(r["Количество"]))
                            : tf == 1 ? (r["Масса"] is null or DBNull ? 0m : (decimal)Convert.ToDouble(r["Масса"]))
                            : (r["Сумма"] is null or DBNull ? 0m : Convert.ToDecimal(r["Сумма"]));
                        gComposite = r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]);
                        gComplex = r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]);
                    }
                }

                if (gfId != 0 && gAvail > 0m)
                {
                    InsertTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, causePhaseId), ("Объект", OleDbType.Integer, gfId));
                    SetDeparted(conn, tx, TblObjects, gfId, opTime);

                    var gGiven = Math.Min(recv, gAvail);
                    var gRemain = gAvail - gGiven;
                    if (gRemain > 0m)
                    {
                        // ОСТАВШЕМУСЯ У ОТДАЮЩЕГО — ЕГО ДОЛЯ ТРУДА (правило «б»). Ушедшая
                        // часть свою долю не уносит: у получателя она обнуляется (правило «в»),
                        // и складывать их обратно незачем.
                        var gWork = SplitWork(ReadWorkTime(conn, tx, gfId),
                            new[] { (double)gGiven, (double)gRemain });

                        var (rq, rm, rs) = NumForType(tf, gRemain);
                        var gRemId = InsertTx(conn, tx, TblObjects,
                            ("Субъект", OleDbType.Integer, s0.Contra),
                            ("Объект", OleDbType.Integer, s0.ObjRef),
                            ("Дата создания", OleDbType.DBTimeStamp, opTime),
                            ("Количество", OleDbType.Integer, rq),
                            ("Масса", OleDbType.Double, rm is null ? null : RoundMass(rm)),
                            ("Сумма", OleDbType.Currency, rs),
                            (WorkTimeRule.Column, OleDbType.Double, gWork[1]),
                            ("Составной", OleDbType.Boolean, gComposite),
                            ("Сложный", OleDbType.Boolean, gComplex),
                            ("Плановый", OleDbType.Boolean, false));
                        InsertTx(conn, tx, TblRecords,
                            ("Фаза", OleDbType.Integer, effectPhaseId), ("Объект", OleDbType.Integer, gRemId));
                    }
                }
            }

            // Плановые остатки (неактуализированная часть, остаток −плана отдающего) при совпадении
            // всех свойств авто-соединяются с тёзками (решение пользователя, 11.09.2026).
            step = "авто-соединение плановых";
            MergePlannedOfBlock(conn, tx, blockId);

            // Новые объекты операции ищут двойников для резерва (решение пользователя, 17.09.2026).
            AutoReserveOfBlock(conn, tx, blockId);

            tx.Commit();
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
                : new InvalidOperationException($"[шаг: {step}] {ex.Message}", ex);
        }
    }
}
