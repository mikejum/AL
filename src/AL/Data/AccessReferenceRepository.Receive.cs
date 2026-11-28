using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// ПОЛУЧЕНИЕ ОТ ЧУЖОГО БЕЗ СИНХРОНИЗАЦИИ.
///
/// ⚠️ ОТДЕЛЬНОГО ПУНКТА «ПОЛУЧИТЬ» У СИСТЕМЫ НЕТ И НЕ БЫЛО (замысел пользователя). Со своим
/// субъектом получение оформляют с другой стороны: заходят в базу своего и записывают там
/// передачу — она же и есть наше получение. С чужим такой номер не проходит: его базы у нас
/// нет, а при выключенной синхронизации нет и накладной, которой он бы о передаче сообщил.
///
/// Поэтому получение здесь — САМОСТОЯТЕЛЬНОЕ СОБЫТИЕ, и записывается оно так же скупо, как
/// передача без синхронизации, только зеркально: у передачи один расход, у получения один
/// приход. Операция та же — передача-получение (11), и читается она по стороне: у нас приход,
/// значит «Получили».
///
/// Объекты задаются НАЗВАНИЯМИ: пришедшего у нас в учёте ещё нет, и выбрать его неоткуда.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>
    /// Записать получение. Возвращает ID операции.
    ///
    /// Разряд объекта задаёт МОМЕНТ ОПЕРАЦИИ: он в будущем — вещь ещё не пришла, и пишется
    /// ПОЛОЖИТЕЛЬНЫЙ плановый объект (ожидание получить) со сроком; момент настал — вещь
    /// пришла, и объект фактический. То же правило, что во всех операциях Системы.
    /// </summary>
    public int ReceiveObjects(int subjectId, int counterpartyId,
        IReadOnlyList<PlannedExchangeItem> items, ExchangeSideInput side, int? replacesOperationId = null)
    {
        var refByName = CheckAndResolve(subjectId, counterpartyId, items, "Не задано, что получено.");

        var step = "старт";
        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            if (replacesOperationId is int original)
            {
                step = "отмена исправляемой операции";
                UndoLatestOperationTx(conn, tx, original, OperationAction.Receive, subjectId);
            }

            FillRefsTx(conn, tx, refByName);

            step = "блок";
            var blockId = InsertTx(conn, tx, "Операционные блоки",
                ("Дата регистрации", OleDbType.DBTimeStamp, Sec(side.RegistrationDate)),
                // ДЕЙСТВИЕ БЛОКА — «Получить» (решение пользователя, 12.10.2026: Передать и Получить – разные действия; прежде 11).
                ("Действие", OleDbType.Integer, OperationAction.Receive));

            var opId = ReceiveCore(conn, tx, blockId, subjectId, counterpartyId, items, side, refByName,
                keepActualMoment: replacesOperationId.HasValue);
            LinkDealReplacementTx(conn, tx, replacesOperationId, blockId);

            // Новые объекты операции ищут двойников для резерва (решение пользователя, 17.09.2026).
            AutoReserveOfBlock(conn, tx, blockId);

            ApplyStagedReceivedWorkTx(conn, tx);   // Рв на полученное – в транзакции сделки (08.10.2026)
            CommitTx(conn, tx);
            return opId;
        }
        catch (Exception ex)
        {
            try
            {
                tx.Rollback();
            }
            catch
            {
                // игнорируем: откат уже невозможен
            }

            throw StepError(step, ex);
        }
    }

    private static void MoveReceivedDocumentTx(OleDbConnection conn, OleDbTransaction tx, int oldBlock, int newBlock)
    {
        using var cmd = new OleDbCommand(
            $"UPDATE {Q(DealArchive.Table)} SET {Q(DealArchive.Block)} = ? " +
            $"WHERE {Q(DealArchive.Block)} = ? AND {Q(DealArchive.Received)} = True", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = newBlock;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = oldBlock;
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// ВЗЯТЬ В ДОЛГ У ЧУЖОГО БЕЗ СИНХРОНИЗАЦИИ — зеркало «Дать в долг» (замысел пользователя).
    ///
    /// Две записи в ОДНОМ блоке, как и у одалживающего:
    ///   (1) ПОЛУЧЕНИЕ вещи — та же запись, что у простого получения;
    ///   (2) ОБЯЗАТЕЛЬСТВО ВЕРНУТЬ — отрицательный плановый объект со сроком и контрагентом.
    ///
    /// Половина контрагента (его право требовать) не пишется: его учёт не наш
    /// (см. MirrorlessSkip — он сам разберёт, чья тут сторона).
    /// </summary>
    public int BorrowObjects(int subjectId, int counterpartyId,
        IReadOnlyList<PlannedExchangeItem> items, ExchangeSideInput receiveSide,
        IReadOnlyList<PlannedExchangeItem> toReturn, ExchangeSideInput returnSide, int? replacesOperationId = null)
    {
        var refByName = CheckAndResolve(subjectId, counterpartyId, items, "Не задано, что взято в долг.");

        if (toReturn is null || toReturn.Count == 0)
        {
            throw new InvalidOperationException("Укажите, что и в каком количестве необходимо вернуть.");
        }

        // СРОК ВОЗВРАТА — ВСЕГДА ПОЗЖЕ ПОЛУЧЕНИЯ. Долг, который следует вернуть раньше, чем
        // взят, — не долг; правило то же, что у «Дать в долг».
        if (Sec(returnSide.OperationTime) <= Sec(receiveSide.OperationTime))
        {
            throw new InvalidOperationException(
                "Срок возврата должен быть позже момента получения.");
        }

        var step = "старт";
        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            if (replacesOperationId is int original)
            {
                step = "отмена исправляемой операции";
                UndoLatestOperationTx(conn, tx, original, OperationAction.Borrow, subjectId);
            }

            ForbidOwnSwapTx(conn, tx, subjectId, counterpartyId, swap: true);   // в долг – не у своего (12.10.2026)
            FillRefsTx(conn, tx, refByName);

            // ОДИН БЛОК НА ОБЕ ЗАПИСИ: в «Текущих операциях» они идут вместе, одной группой.
            step = "блок";
            var blockId = InsertTx(conn, tx, "Операционные блоки",
                ("Дата регистрации", OleDbType.DBTimeStamp, Sec(receiveSide.RegistrationDate)),
                // ДЕЙСТВИЕ БЛОКА — «Взять в долг» (решение пользователя, 12.10.2026: Дать в долг и Взять в долг – разные
                // действия; прежде 13 «Одолжить»).
                ("Действие", OleDbType.Integer, OperationAction.Borrow));

            step = "получение";
            var opId = ReceiveCore(conn, tx, blockId, subjectId, counterpartyId, items,
                receiveSide, refByName, keepActualMoment: replacesOperationId.HasValue);

            // ОБЯЗАТЕЛЬСТВО ВЕРНУТЬ — ВТОРАЯ ОПЕРАЦИЯ ТОГО ЖЕ БЛОКА, служебная (Создание = 1):
            // человек её не заказывал, она следует из самого одалживания. Роли переставлены:
            // отдающий тут МЫ (вернуть предстоит нам), получатель — контрагент, и его половину
            // запись не пишет сама.
            step = "обязательство";
            ExchangePlannedByNamesCore(conn, tx, subjectId, counterpartyId, toReturn,
                new List<PlannedExchangeItem>(), returnSide, returnSide,
                operationNumber: 21, creation: 1, existingBlockId: blockId);

            LinkDealReplacementTx(conn, tx, replacesOperationId, blockId);
            ApplyStagedReceivedWorkTx(conn, tx);   // Рв на полученное – в транзакции сделки (08.10.2026)
            CommitTx(conn, tx);
            return opId;
        }
        catch (Exception ex)
        {
            try
            {
                tx.Rollback();
            }
            catch
            {
                // игнорируем: откат уже невозможен
            }

            throw StepError(step, ex);
        }
    }

    /// <summary>
    /// Проверить входные данные и завести ссылки справочника. Ссылки заводятся ОТДЕЛЬНО и
    /// СРАЗУ, до транзакции: Jet проверяет ссылочную целостность по зафиксированным данным
    /// (то же правило, что в ExchangePlannedByNames).
    /// </summary>
    private Dictionary<string, int> CheckAndResolve(int subjectId, int counterpartyId,
        IReadOnlyList<PlannedExchangeItem> items, string emptyMessage)
    {
        if (items is null || items.Count == 0)
        {
            throw new InvalidOperationException(emptyMessage);
        }

        if (counterpartyId == subjectId)
        {
            throw new InvalidOperationException("Контрагент и субъект не могут быть одним лицом.");
        }

        foreach (var it in items)
        {
            if (string.IsNullOrWhiteSpace(it.Name))
            {
                throw new InvalidOperationException("Не задано название объекта.");
            }

            if (it.Magnitude <= 0m)
            {
                throw new InvalidOperationException(NumericField.GreaterThanZeroMessage);
            }
        }

        var refByName = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var it in items)
        {
            var name = it.Name.Trim();
            if (refByName.ContainsKey(name))
            {
                continue;
            }

            refByName[name] = 0;   // ключ – в транзакции действия (FillRefsTx; решение пользователя, 08.10.2026)
        }

        return refByName;
    }

    /// <summary>Ключи названий – в транзакции действия: нет названия – заводится там же (все записи действия – одной транзакцией).</summary>
    private void FillRefsTx(OleDbConnection conn, OleDbTransaction tx, Dictionary<string, int> refByName)
    {
        foreach (var name in refByName.Keys.ToList())
        {
            refByName[name] = CatalogRefTx(conn, tx, name);
        }
    }

    /// <summary>
    /// САМА ЗАПИСЬ ПОЛУЧЕНИЯ — в готовом блоке и в чужой транзакции. Отдельно от обёртки
    /// потому, что получение бывает не только само по себе: «Взять в долг» пишет его же, а
    /// рядом, в том же блоке, — обязательство вернуть.
    /// </summary>
    private int ReceiveCore(OleDbConnection conn, OleDbTransaction tx, int blockId,
        int subjectId, int counterpartyId, IReadOnlyList<PlannedExchangeItem> items,
        ExchangeSideInput side, Dictionary<string, int> refByName, bool keepActualMoment = false)
    {
        var reg = Sec(side.RegistrationDate);
        var moment = Sec(side.OperationTime);
        var planned = moment > reg;
        var arrival = planned || keepActualMoment ? moment : reg;

        var step = "операция";
        try
        {
            var opId = InsertTx(conn, tx, "Операции",
                ("Блок", OleDbType.Integer, blockId),
                ("Номер операции", OleDbType.Integer, AL.Services.OperationVerbs.Transfer),
                ("Создание", OleDbType.Integer, 0),
                ("Инициатор", OleDbType.Integer, subjectId),
                ("Плановая", OleDbType.Boolean, planned),
                ("Комментарий", OleDbType.LongVarWChar,
                    string.IsNullOrWhiteSpace(side.Comment)
                        ? AL.Services.OperationDefaults.ForComment(
                            AL.Services.OperationVerbs.Mirror(AL.Services.OperationVerbs.Transfer))
                        : TextNorm.Normalize(side.Comment)));

            foreach (var ov in side.OperationValues)
            {
                var val = TextNorm.Normalize(ov.Value);
                if (val.Length == 0)
                {
                    continue;
                }

                InsertRowTx(conn, tx, "Значения операции",
                    ("Операция", OleDbType.Integer, opId),
                    ("Поле", OleDbType.Integer, ov.FieldId),
                    ("Значение", OleDbType.LongVarWChar, val));
            }

            // ⚠️ РАСХОДНОЙ ФАЗЫ У ПОЛУЧЕНИЯ НЕТ. Расход — это то, что ушло У НАС; здесь не ушло
            // ничего. Ушло у контрагента, а его учёт не наш (см. MirrorlessSkip).
            step = "фаза-приход";
            var incomeId = InsertTx(conn, tx, "Фаза",
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));

            // СТОРОНА СДЕЛКИ ПО ПРИХОДУ — отправитель (контрагент); только по факту.
            if (!planned)
            {
                WriteDealParty(conn, tx, incomeId, isExpense: false, counterpartyId);
            }

            foreach (var pv in side.IncomePhaseValues)
            {
                var val = TextNorm.Normalize(pv.Value);
                if (val.Length == 0)
                {
                    continue;
                }

                InsertRowTx(conn, tx, "Значения фазы",
                    ("Фаза", OleDbType.Integer, incomeId),
                    ("Поле", OleDbType.Integer, pv.FieldId),
                    ("Значение", OleDbType.LongVarWChar, val));
            }

            step = "объекты";
            var created = new List<(int Id, int ObjRef, Amounts A)>();
            foreach (var it in items)
            {
                var objRef = refByName[it.Name.Trim()];
                // Величина — по всем измерителям: ровно один показатель, в измерителе строки
                // (этап 3 «новых измерителей», 27.09.2026).
                var amounts = it.Amounts;

                // ПРИЗНАКИ — ПО ОБРАЗЦУ: объект задан названием, и каким он устроен, известно
                // только по одноимённому. Нет образца — простой элементарный: выдумывать
                // устройство чужой вещи не из чего.
                var (composite, complex) = SampleObjectFlags(conn, tx, subjectId, objRef) ?? (false, false);

                // ВЫБРАННОЕ В ОКНЕ — ПЕРВЫМ (решение пользователя, 18.09.2026): у нового названия
                // свойства задаёт человек, как в «Добавить»; составной всегда сложный.
                if (it.Traits.Structure != ObjectTraits.Unknown)
                {
                    composite = it.Traits.Structure == 2;
                }

                if (it.Traits.Matter != ObjectTraits.Unknown)
                {
                    complex = it.Traits.Matter == 2;
                }

                complex |= composite;

                var id = InsertTx(conn, tx, "Объекты", ObjectFields(amounts,
                    ("Субъект", OleDbType.Integer, subjectId),
                    ("Объект", OleDbType.Integer, objRef),
                    // У ПЛАНОВОГО «Дата создания» — это СРОК, у фактического — миг поступления.
                    ("Дата создания", OleDbType.DBTimeStamp, arrival),
                    // ТРУД С ВЕЩЬЮ НЕ ПЕРЕХОДИТ (правило «в»): он остался у того, кто его вложил.
                    (WorkTimeRule.Column, OleDbType.Double, 0d),
                    ("Составной", OleDbType.Boolean, composite),
                    ("Сложный", OleDbType.Boolean, complex),
                    (ObjectTraits.Format, OleDbType.Integer, it.Traits.Format),
                    ("Плановый", OleDbType.Boolean, planned),
                    // ОТ КОГО ПРИШЛО — так же, как в обмене со своим (см. WriteSide).
                    ("Контрагент", OleDbType.Integer, counterpartyId)));

                InsertRowTx(conn, tx, "Группы",
                    ("Фаза", OleDbType.Integer, incomeId), ("Объект", OleDbType.Integer, id));

                created.Add((id, objRef, amounts));
            }

            // АВТО-СОЕДИНЕНИЕ с одноимёнными: пришедшая вещь — обычная вещь, и держать её
            // особняком не за что. Правило и код те же, что у всех прочих операций.
            // Величины — по всем измерителям (этап 4): прежняя тройка теряла объём, длину и площадь, и
            // полученный объёмный объект с тёзкой не соединялся («другое числовое поле»).
            step = "авто-соединение";
            foreach (var c in created)
            {
                MergeIdentical(conn, tx, subjectId, blockId, reg, c.Id, c.ObjRef,
                    arrival, c.A.NullsToZero(), isFuture: planned);
            }

            return opId;
        }
        catch (Exception ex)
        {
            // Откат и сообщение — дело ОБЁРТКИ: транзакция здесь чужая, и распоряжаться ею
            // изнутри нельзя. Своё ядро добавляет только шаг, на котором споткнулось.
            throw StepError(step, ex);
        }
    }

    /// <summary>
    /// ОБМЕН С ЧУЖИМ БЕЗ СИНХРОНИЗАЦИИ — ОДНОЙ ЗАПИСЬЮ (замечено пользователем).
    ///
    /// Наше уходит, названное приходит; операций две, блок один (действие «Обменять»), и
    /// ТРАНЗАКЦИЯ ТОЖЕ ОДНА. Прежде окна писали порознь: первое записывало передачу сразу, и
    /// отказ от второго оставлял половину обмена — а передумать человек вправе до самого конца.
    ///
    /// Оба окна теперь только СОБИРАЮТ введённое, а пишет всё разом этот метод. Не сложилось —
    /// не записано ничего.
    /// </summary>
    public int ExchangeWithoutSync(int subjectId, int counterpartyId,
        IReadOnlyList<MergePartInput> given, ExchangeSideInput giveSide,
        IReadOnlyList<PlannedExchangeItem> received, ExchangeSideInput receiveSide,
        string? mainCurrency = null, double givenWork = 0d, int? receivedFromCounterpartyId = null,
        int? replacesOperationId = null)
    {
        var receiveCounterpartyId = receivedFromCounterpartyId ?? counterpartyId;
        var refByName = CheckAndResolve(subjectId, receiveCounterpartyId, received,
            "Не задано, что получено взамен.");

        var step = "старт";
        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            if (replacesOperationId is int original)
            {
                step = "отмена исправляемой операции";
                UndoLatestOperationTx(conn, tx, original, 12, subjectId);
            }

            FillRefsTx(conn, tx, refByName);

            step = "блок";
            var blockId = InsertTx(conn, tx, "Операционные блоки",
                ("Дата регистрации", OleDbType.DBTimeStamp, Sec(giveSide.RegistrationDate)),
                // ДЕЙСТВИЕ БЛОКА — «Обменять» (12): человек менялся, а не просто отдавал.
                ("Действие", OleDbType.Integer, 12));

            // ЧЕМ ЗАПЛАТИЛИ — читаем ДО передачи: после неё объекты выбыли, и читать их нечем.
            // Нужно цене покупки (см. WritePurchasePriceTx).
            step = "чем заплатили";
            var paid = new List<(int ObjRef, decimal Sum)>();
            foreach (var p in given)
            {
                var o = ReadPendingObject(conn, tx, p.SourceId);
                // Номинал — из величин по всем измерителям (этап 3, 27.09.2026); пусто — ноль.
                paid.Add((o.ObjRef, p.WholeObject ? o.A.Value(Measures.Sum) : p.Taken.Value(Measures.Sum)));
            }

            // ПЕРЕДАЧА. «Сейчас» — обычным ядром, в этот же блок: половину контрагента оно не
            // пишет само (см. MirrorlessSkip), так что остаётся один расход.
            //
            // ⚠️ БУДУЩИЙ МОМЕНТ ОПЕРАЦИИ — ЭТО ОБЯЗАТЕЛЬСТВО ОТДАТЬ, А НЕ ВЫБЫТИЕ (решение
            // пользователя, 12.09.2026). Прежде эта ветвь ВСЕГДА шла фактическим ядром, и
            // плановость первого окна не значила ничего: ядро заводило плановую копию вещи, её же
            // и гасило, сама вещь оставалась свободной (её можно было отдать ещё раз), а
            // обязательства отдать не возникало нигде — именно та скверна, о которой сказано в
            // ExchangeObjectsCore. Теперь будущая отдача пишется ТЕМ ЖЕ ПЛАНОВЫМ ЯДРОМ, что и со
            // своим контрагентом: у нас остаётся ОТРИЦАТЕЛЬНЫЙ ПЛАНОВЫЙ объект («Контрагент» —
            // чужой, «Дата создания» — срок), половина контрагента не пишется, а фактическая вещь
            // стои́т на месте и ждёт исполнения (актуализации).
            step = "передача";
            var givePlanned = Sec(giveSide.OperationTime) > Sec(giveSide.RegistrationDate);
            var opId = 0;
            if (givePlanned)
            {
                ExchangePlannedCore(conn, tx, subjectId, counterpartyId, given,
                    new List<MergePartInput>(), giveSide, giveSide, 12, mainCurrency,
                    existingBlockId: blockId);
                AddWorkToPlannedGivenTx(conn, tx, blockId, subjectId, givenWork, Sec(giveSide.RegistrationDate));
            }
            else
            {
                opId = ExchangeObjectsCore(conn, tx, subjectId, counterpartyId, given,
                    new List<MergePartInput>(), giveSide, giveSide, 12, mainCurrency,
                    existingBlockId: blockId, givenWork: givenWork);
            }

            step = "получение";
            ReceiveCore(conn, tx, blockId, subjectId, receiveCounterpartyId, received, receiveSide, refByName,
                keepActualMoment: replacesOperationId.HasValue);

            // ЦЕНА ПОКУПКИ — как у обмена со своим: отдали деньги, получили вещи (см.
            // WritePurchasePriceTx). Момент — регистрация обмена.
            step = "цена покупки";
            // Величины — по всем измерителям (этап 6 «новых измерителей», 02.10.2026): прежняя тройка
            // теряла объём, длину и площадь, и купленный объёмный объект оставался без цены.
            var bought = received
                .Select(it => (refByName[it.Name.Trim()], it.Amounts.ZerosToNull()))
                .ToList();
            WritePurchasePriceTx(conn, tx, paid, bought, Sec(giveSide.RegistrationDate), mainCurrency, blockId);

            // Новые объекты операции ищут двойников для резерва (решение пользователя, 17.09.2026).
            AutoReserveOfBlock(conn, tx, blockId);

            LinkDealReplacementTx(conn, tx, replacesOperationId, blockId);
            ApplyStagedReceivedWorkTx(conn, tx);   // Рв на полученное – в транзакции сделки (08.10.2026)
            CommitTx(conn, tx);
            return opId;
        }
        catch (Exception ex)
        {
            try
            {
                tx.Rollback();
            }
            catch
            {
                // игнорируем: откат уже невозможен
            }

            throw StepError(step, ex);
        }
    }

    /// <summary>
    /// СВОЙ субъект с таким именем (0 — нет такого). По нему проверяется, нам ли адресован
    /// документ сделки: тот называет получателя, а принимать чужое нельзя — объекты легли бы
    /// не в тот учёт (см. DealFlow.Load).
    ///
    /// Ищем только среди СВОИХ (см. <see cref="SubjectSide"/>): чужие субъекты — контрагенты,
    /// их учёт ведётся в их базах, и адресованное им нас не касается.
    /// </summary>
    public int FindOwnSubject(string? name)
    {
        var n = TextNorm.Normalize(name ?? string.Empty);
        if (n.Length == 0)
        {
            return 0;
        }

        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"SELECT [ID] FROM {Q(SubjectSide.Table)} WHERE [Имя] = ? " +
                $"AND {SubjectSide.Where(SubjectSide.OwnTab)}", conn);
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = n;
            var v = cmd.ExecuteScalar();
            return v is null or DBNull ? 0 : Convert.ToInt32(v);
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// Прочитать объект перед записью (он должен быть в наличии): чем заплатили при обмене.
    /// Величины — по всем измерителям (этап 3 «новых измерителей», 27.09.2026).
    /// </summary>
    private (int ObjRef, Amounts A, bool Composite, bool Complex, bool Planned)
        ReadPendingObject(OleDbConnection conn, OleDbTransaction tx, int id)
    {
        // Составность и вещественность — по эталону названия, ТЕМ ЖЕ ЗАПРОСОМ (подзапрос к
        // «Справочнику объектов», см. ObjectTraits.CompositeOfObjectSql).
        using var cmd = new OleDbCommand(
            $"SELECT [Объект], {Measures.ColumnsSql()}, " +
            $"{ObjectTraits.CompositeOfObjectSql()}, {ObjectTraits.ComplexOfObjectSql()}, " +
            "[Плановый], [Дата выбытия] FROM [Объекты] WHERE [ID] = ?", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
        using var r = cmd.ExecuteReader();
        if (!r.Read())
        {
            throw new InvalidOperationException("Один из выбранных объектов не найден. Обновите список.");
        }

        if (r["Дата выбытия"] is not DBNull)
        {
            throw new InvalidOperationException("Один из выбранных объектов уже выбыл.");
        }

        return (
            r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]),
            Amounts.Read(r),
            r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]),
            r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]),
            r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]));
    }
}
