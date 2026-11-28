using System.Data;
using System.Data.OleDb;
using AL.Services;

namespace AL.Data;

/// <summary>
/// РАЗРЕЗАНИЕ И РАЗБОРКА.
///
/// Часть общего класса доступа к базе: файл AccessReferenceRepository.cs разросся до
/// пятнадцати тысяч строк, и разбирать в нём что-либо стало нельзя. Деление ПО СМЫСЛУ,
/// а не по размеру: в одной части — одно дело.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <param name="byCount">
    /// Деление ПО КОЛИЧЕСТВУ («Разделить»): куча из N одинаковых объектов делится на
    /// меньшие кучи, и каждая штука остаётся сама собой. Тогда признаки «Составной»/«Сложный»
    /// ПЕРЕНОСЯТСЯ: разделив две сборки на одну и одну, мы не превратили их в элементарные.
    /// При обычном разрезании объект режется произвольно, и признаки частей неопределимы.
    ///
    /// В базу пишется НОМЕР 4 («Разделить»); обычное разрезание — номер 3.
    /// </param>
    public void SplitObjectElementary(object sourceId, IReadOnlyList<SplitPartInput> parts,
        DateTime registrationDate, DateTime operationTime, string? comment,
        IReadOnlyList<PhaseValueData> expensePhaseValues, IReadOnlyList<PhaseValueData> incomePhaseValues,
        IReadOnlyList<PhaseValueData> operationValues, IReadOnlyCollection<string>? createdNames = null,
        bool byCount = false, double addedWork = 0d, int? replacesOperationId = null, int? initiatorSubjectId = null)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";
        const string TblPhaseValues = "Значения фазы";
        const string TblOperationValues = "Значения операции";

        if (parts is null || parts.Count < 2)
        {
            throw new InvalidOperationException("Объект может быть разрезан не менее чем на две части.");
        }

        var oid = Convert.ToInt32(sourceId);
        var regDate = registrationDate.AddTicks(-(registrationDate.Ticks % TimeSpan.TicksPerSecond));
        var opTime = operationTime.AddTicks(-(operationTime.Ticks % TimeSpan.TicksPerSecond));
        var isPlanned = opTime > regDate;
        var step = "старт";

        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            if (replacesOperationId is int original)
            {
                step = "отмена исправляемой операции";
                UndoLatestOperationTx(conn, tx, original, byCount ? 4 : 3, initiatorSubjectId);
            }

            step = "чтение объекта";
            int subj;
            bool srcComplex;
            bool srcComposite;
            // Величины исходного — по всем измерителям (этап 3, 27.09.2026); прежняя тройка — производные.
            Amounts srcAmounts;
            int srcQty;
            int srcRef;
            int? srcContra;
            DateTime srcCreated;
            using (var cmd = new OleDbCommand(
                $"SELECT [Субъект], [Дата выбытия], {ObjectTraits.CompositeOfObjectSql()}, {ObjectTraits.ComplexOfObjectSql()}, {Measures.ColumnsSql()}, [Объект], [Плановый], [Контрагент], [Дата создания] FROM {Q(TblObjects)} WHERE [ID] = ?", conn, tx))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = oid;
                using var r = cmd.ExecuteReader();
                if (!r.Read())
                {
                    throw new InvalidOperationException("Объект не найден.");
                }

                if (r["Дата выбытия"] is not (null or DBNull))
                {
                    throw new InvalidOperationException("Объект выбыл: операция невозможна.");
                }

                subj = r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]);
                srcComplex = r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]);
                srcComposite = r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]);
                srcAmounts = Amounts.Read(r);
                srcQty = srcAmounts.Qty ?? 0;
                srcRef = r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]);

                // «КОНТРАГЕНТ» — связь плановой пары (обязательства). Делится объект или
                // режется, обе части остаются частями ТОГО ЖЕ обязательства, поэтому
                // контрагент переносится каждой из них.
                srcContra = ToIntOrNull(r["Контрагент"]);

                // «ДАТА СОЗДАНИЯ» У ПЛАНОВОГО ОБЪЕКТА — ЭТО СРОК. Части обязаны его сохранить:
                // подменив срок временем разрезания, мы молча отодвинули бы план (а у
                // просроченного — ещё и оторвали бы его от плановой пары: FindPairedPlan ищет
                // напарника по «Контрагенту» в окне ±1 с вокруг срока). Тот же приём в
                // AutoZeroMass и в авто-разделении при передаче.
                //
                // СРОК — ТОЛЬКО У ПЛАНОВОГО ИСТОЧНИКА (тест пользователя № 29, 15.09.2026). У
                // фактического «Дата создания» — момент поступления, а не срок: разрезание его
                // будущим числом давало плановые части с прошедшей датой поступления вместо
                // указанного срока. Срок таких частей — момент операции.
                var srcIsPlan = r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]);
                srcCreated = !srcIsPlan || r["Дата создания"] is null or DBNull
                    ? opTime
                    : Convert.ToDateTime(r["Дата создания"]);

                // РАЗРЯД НАСЛЕДУЕТСЯ: операция над ПЛАНОВЫМ объектом сама плановая, и всё, что
                // она порождает, — тоже плановое. Прежде разряд выводился только из дат
                // (операция позже регистрации), и разрезанный «текущим моментом» плановый объект
                // давал ФАКТИЧЕСКИЕ части — объекты, которых в действительности нет.
                isPlanned = isPlanned
                    || (r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]));
            }

            // ЧАСТЬ В ДРУГОМ ИЗМЕРИТЕЛЕ – ТОЛЬКО ПРИ ПРЯМОЙ ПАРЕ КОЭФФИЦИЕНТА (решение пользователя,
            // 01.10.2026; страховка – окно проверяет то же): объём, длина и площадь между собой не
            // переводятся. Годится и измеритель, который у исходного есть (сопутствующее число).
            if (MeasureOfObjectTx(conn, tx, srcRef, srcAmounts) is { } ownMeasure)
            {
                foreach (var p in parts)
                {
                    if (MeasureConversion.ResultMeasure(p.Amounts) is { } partMeasure
                        && !MeasureConversion.Joins(ownMeasure, srcAmounts, partMeasure))
                    {
                        throw new InvalidOperationException(MeasureConversion.PartMessage(
                            p.Name ?? string.Empty, ReadCatalogName(conn, tx, srcRef), ownMeasure, partMeasure));
                    }
                }
            }

            // Названия частей заводятся ДО всех прочих записей: с них начинается ЦЕНА, а она
            // пишется первой. Заодно раньше первой записи обнаруживается и часть без названия.
            step = "названия частей";

            // Массы может не хватить, чтобы каждой части досталось хотя бы 0,0001 (наименьшая
            // хранимая доля): тогда она обнуляется целиком (см. ниже). Знать об этом нужно уже
            // здесь — от массы зависит цена, а её мы пишем первой.
            // То же у объёма, длины и площади (этап 6 «новых измерителей», 02.10.2026): обнуляются все
            // сохраняющие измерители, которых не хватает на каждую часть.
            var zeroMass = TooSmallToSplit(srcAmounts, parts.Count);

            var partRefs = new List<(int Ref, bool Created)>();
            foreach (var p in parts)
            {
                var newName = (p.Name ?? string.Empty).Trim();
                if (newName.Length == 0)
                {
                    throw new InvalidOperationException("У одной из частей не задано название.");
                }

                var partRef = EnsureCatalogRef(conn, tx, newName, out var created);
                partRefs.Add((partRef, IsNewCatalogName(newName, created, createdNames)));

                // ЧАСТЬ АБСТРАКТНОГО – АБСТРАКТНАЯ (решение пользователя, 04.10.2026): новое название, формата
                // ещё не знающее, объявляется абстрактным, иначе по числам (количество) стало бы штучным.
                // Название с другим известным форматом не пропустит сверка блока.
                if (byCount && IsAbstractRef(conn, tx, srcRef) && ReadTraits(conn, tx, partRef).Format == ObjectTraits.Unknown)
                {
                    StampAbstract(conn, tx, partRef);
                }
            }

            // НОМЕР ОПЕРАЦИИ: «Разделить» (4) при делении по количеству, «Разрезать» (3) при
            // делении величины. Прежде и то и другое писалось номером 3, а номер 4 в справочнике
            // операций был объявлен, но не использовался.
            var opNumber = SplitOpNumber(byCount);

            step = "блок";
            var blockId = InsertTx(conn, tx, "Операционные блоки",
                ("Дата регистрации", OleDbType.DBTimeStamp, regDate),
                ("Действие", OleDbType.Integer, opNumber));

            // ЦЕНА — ПЕРВОЙ ЗАПИСЬЮ ОПЕРАЦИИ: У ЧАСТИ ЦЕНА ИСХОДНОГО, ЕСЛИ ИЗМЕРИТЕЛЬ СОХРАНЁН
            // (решение пользователя, 23.09.2026; тест 80, SplitInheritsPriceTests). Цена в Системе —
            // за единицу измерителя, и у части того же рода, что целое, она та же: стоимость делится
            // между частями сама, пропорционально массе (номиналу, количеству). Так обещает и Помощь
            // («Разрезать», п. 4). Пишется лишь названиям, заведённым этой операцией (правила «в», «г»
            // в WriteOperationPrices); части другого измерителя цены не получают (правило «ж»).
            //
            // ПРЕДОХРАНИТЕЛЬ — СУММА ЧАСТЕЙ НЕ БОЛЬШЕ ЦЕЛОГО. Прежде цена не писалась вовсе (старое
            // правило пользователя) из-за штучного случая: при обычном разрезании количество не
            // сохраняется, и шкаф в 1 шт. ценой 5000, разрезанный на «Шкаф» и «Дверцу», давал два
            // объекта по 5000 — стоимость удваивалась. Части, чей измеритель в сумме превышает
            // исходную величину, — не доли целого, и цена целого им не принадлежит: тогда не пишем
            // ничего. Массы — заданные пользователем, а не обнулённые (zeroMass): сравнивается
            // замысел деления.
            step = "цена";
            {
                // Измеритель — первый положительный показатель по перечню (прежнее NumericTypeOf;
                // этап 3, 27.09.2026), сумма частей того же измерителя — в его величине.
                var srcKind = srcAmounts.FirstPositiveOrQty();
                var sameKind = 0m;
                foreach (var p in parts)
                {
                    var pa = p.Amounts;
                    if (pa.FirstPositiveOrQty() == srcKind)
                    {
                        sameKind += pa.Value(srcKind);
                    }
                }

                var whole = srcAmounts.Value(srcKind);
                if (sameKind <= whole + 0.000000001m
                    && ReadPriceInfo(conn, tx, partRefs.Select(r => r.Ref).Append(srcRef).ToList()) is { } priceInfo)
                {
                    WriteOperationPrices(conn, tx, priceInfo,
                        new[] { (srcRef, srcAmounts.ZerosToNull()) },
                        // Величины частей — по всем измерителям (этап 6 «новых измерителей», 02.10.2026).
                        parts.Select((p, i) => (partRefs[i].Ref, partRefs[i].Created, p.Amounts.ZerosToNull())).ToList(),
                        inheritPrice: true, regDate, blockId);
                }
            }

            // ЧАСТИ ДЕНЕГ – ВАЛЮТА И ЦЕНА ИСХОДНОГО (решение пользователя, 11.10.2026).
            step = "валюта и цена денежных частей";
            InheritMoneyOfParts(conn, tx, srcRef, parts.Select((p, i) => (partRefs[i].Ref, p.Amounts)).ToList(), regDate);

            // Масса хранится с четырьмя знаками, поэтому наименьшая ненулевая доля —
            // 0,0001. Если массы не хватает даже на такую долю каждой части, поделить её
            // так, чтобы ни одна часть не осталась нулевой, нельзя. Тогда масса обнуляется —
            // но не втихую внутри разрезания: свободно менять массу вправе только операция
            // «Изменить», поэтому обнуление оформляется отдельной служебной операцией,
            // а разрезается уже объект с нулевой массой (все части получают нуль).
            if (zeroMass.Count > 0)
            {
                step = "авто-изменение (обнуление массы)";
                oid = AutoZeroMass(conn, tx, blockId, oid, opTime, isPlanned, zeroMass);
            }

            step = "операция";
            var opId = InsertTx(conn, tx, TblOperations,
                ("Блок", OleDbType.Integer, blockId),
                ("Номер операции", OleDbType.Integer, opNumber),
                ("Создание", OleDbType.Integer, 0),
                ("Плановая", OleDbType.Boolean, isPlanned),
                ("Комментарий", OleDbType.LongVarWChar,
                    UserComment(comment)));

            step = "фаза-расход";
            var expensePhaseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, true));
            InsertRowTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, expensePhaseId), ("Объект", OleDbType.Integer, oid));
            SetDeparted(conn, tx, TblObjects, oid, opTime);
            WritePhaseValues(conn, tx, TblPhaseValues, expensePhaseId, expensePhaseValues);

            step = "фаза-приход";
            var incomePhaseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));

            // РАБОЧЕЕ ВРЕМЯ ДЕЛИТСЯ (правило «б»), и делится ПО-РАЗНОМУ:
            //   • «РАЗДЕЛИТЬ» (byCount) — ПРОПОРЦИОНАЛЬНО КОЛИЧЕСТВУ: делится куча, и труд
            //     идёт за штуками;
            //   • «РАЗРЕЗАТЬ» ШТУЧНОГО объекта — ПО ЧИСЛУ ЧАСТЕЙ, поровну: сколько труда в
            //     каком куске, сказать нечем, и равные доли — единственный честный ответ;
            //   • «РАЗРЕЗАТЬ» ВЕСОВОГО (денежного) — ПО ЧИСЛОВЫМ ПОКАЗАТЕЛЯМ частей: труд
            //     идёт за массой (номиналом).
            // Массу берём ЗАДАННУЮ пользователем, а не обнулённую (zeroMass): доля считается
            // по замыслу деления, иначе весь труд достался бы первой части.
            // ШТУЧНОСТЬ — ПО ИСХОДНЫМ ЧИСЛАМ, прочитанным ДО обнуления массы, и по тому же
            // правилу, что у общего предиката Системы (масса сравнивается в хранимых долях,
            // иначе объект с массой мельче 0,0001 сошёл бы за штучный).
            // Штучный — количество есть, а прочих показателей нет ни в одной хранимой доле (этап 3,
            // 27.09.2026: по всем измерителям; у весового прежде — MassUnits, у денежного — точное сравнение).
            var srcIsPiece = srcQty != 0 && Measures.All.All(m => m.IsPiece || StoredZero(m, srcAmounts[m]));
            var workWeights = new double[parts.Count];
            for (var wi = 0; wi < parts.Count; wi++)
            {
                var pp = parts[wi];
                workWeights[wi] = byCount
                    ? pp.Quantity ?? 0
                    : srcIsPiece
                        ? 1d
                        // Вес — все показатели части, кроме количества (прежде масса + номинал).
                        : pp.Amounts.With(Measures.Qty, null).WorkWeight;
            }

            // ПЛЮС ТРУД, ВЛОЖЕННЫЙ В САМОЙ ЭТОЙ ОПЕРАЦИИ (строка «Работа выполнена»). Исходный объект
            // здесь один, и прибавка идёт ему — а дальше расходится по частям тем же правилом,
            // что и прежний труд: как если бы объект уже имел этот труд к началу операции.
            var partWorkShares = SplitWork(ReadLabor(conn, tx, oid), workWeights);
            var partLabour = SplitWork(addedWork, workWeights);   // доли «Работы выполнена» – в Ов субъекта (08.10.2026)

            // Части — с величинами по всем измерителям (этап 3, 27.09.2026).
            var newIds = new List<(int Id, int Ref, Amounts A)>();
            for (var pi = 0; pi < parts.Count; pi++)
            {
                var p = parts[pi];
                var partRef = partRefs[pi].Ref;
                // Сохраняющие показатели — округлённые до хранимой доли (прежде RoundMass у массы);
                // масса при нехватке долей обнулена (см. zeroMass).
                var partAmounts = p.Amounts;
                foreach (var m in Measures.Conserved)
                {
                    partAmounts = partAmounts.With(m,
                        zeroMass.Contains(m) ? 0m : m.Round(partAmounts[m]));
                }

                var newId = InsertTx(conn, tx, TblObjects, ObjectFields(partAmounts,
                    ("Субъект", OleDbType.Integer, subj),
                    ("Объект", OleDbType.Integer, partRef),
                    ("Дата создания", OleDbType.DBTimeStamp, isPlanned ? srcCreated : opTime),
                    (WorkTimeRule.Column, OleDbType.Double, partWorkShares[pi]),
                    // ДЕЛЕНИЕ ПО КОЛИЧЕСТВУ ПРИЗНАКОВ НЕ МЕНЯЕТ: делится куча, а каждая штука
                    // в ней остаётся тем же объектом. Иначе разделив две сборки на одну и одну,
                    // мы бы молча превратили их в простые элементарные — и разобрать их стало
                    // бы нечем. При обычном разрезании (объект режется произвольно) вложенность
                    // частей неопределима — составность снимается.
                    //
                    // ВЕЩЕСТВЕННОСТЬ ЧАСТЕЙ СОСТАВНОГО — СЛОЖНАЯ (решение пользователя,
                    // 11.09.2026). Прежде она снималась вместе с составностью, но вещества при
                    // разрезании никуда не деваются: кусок механизма по-прежнему состоит из
                    // разного. А раз вещественность закреплена за названием в эталоне, ошибка
                    // здесь навсегда записала бы части простыми.
                    ("Составной", OleDbType.Boolean, byCount && srcComposite),
                    ("Сложный", OleDbType.Boolean,
                        byCount ? srcComplex : (srcComposite || srcComplex)),
                    // «НАСЛЕДУЕТ» ЗДЕСЬ НЕ ПИШЕТСЯ. Правило пользователя: наследование
                    // записывается лишь там, где связка «объект – фаза – операция» предка не
                    // даёт (разборка и разложение). У разрезания расход ровно один — предок
                    // однозначен, и деление по количеству проходится по этой связке
                    // (классификатор связей: «доля»).
                    ("Плановый", OleDbType.Boolean, isPlanned),
                    ("Контрагент", OleDbType.Integer, srcContra)));
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, incomePhaseId), ("Объект", OleDbType.Integer, newId));
                newIds.Add((newId, partRef, partAmounts));
                CreditLabour(tx, subj, newId, partLabour[pi]);
            }

            // ПАРТИИ КУЧИ РАЗДАЮТСЯ ЧАСТЯМ по методу списания (см. Lots.SplitLots). СНАЧАЛА —
            // ЧАСТЯМ С НОВЫМ НАЗВАНИЕМ, потом сохранившим название кучи (замечено пользователем,
            // 08.09.2026): разделение с переименованием — это изъятие, и вытащенным считается
            // объект под новым названием, а остаток — тот, что зовётся по-прежнему. Порядок
            // строк окна тут не показатель: исходное название окно даёт первой строке.
            // Внутри каждой группы — по порядку строк.
            var (srcMeasure, _, _) = MeasureAndValue(conn, tx, oid);
            var lotMeasure = byCount ? Measures.Qty : Measures.ByCode(srcMeasure);
            SplitLots(conn, tx, oid, newIds
                // Доля части — в мере САМОЙ КУЧИ (партии пишутся в ней же, см. MeasureAndValue):
                // у штучной кучи с массой — по количеству, а не по массе.
                .Select(n => (n.Id, n.Ref == srcRef, n.A.Value(lotMeasure)))
                .OrderBy(n => n.Item2)
                .Select(n => (n.Id, n.Item3))
                .ToList(), opTime);

            WritePhaseValues(conn, tx, TblPhaseValues, incomePhaseId, incomePhaseValues);
            WriteOperationValues(conn, tx, TblOperationValues, opId, operationValues);

            // РЕЗЕРВ – ЧАСТЯМ С ТЕМ ЖЕ НАЗВАНИЕМ, ДО АВТО-СОЕДИНЕНИЯ (решение пользователя, 01.10.2026): основание
            // делится по их величине; зарезервированные части с тёзками уже не сольются.
            ContinueReserveOnSuccessors(conn, tx, blockId, oid, opTime);

            // Авто-соединение — и у плановых частей (решение пользователя, 11.09.2026): правила те
            // же, свойства — ещё срок и контрагент (см. MergeIdentical). Величины — по всем измерителям
            // (этап 6 «новых измерителей», 02.10.2026): тройка теряла объём, длину и площадь.
            step = "авто-соединение";
            foreach (var n in newIds)
            {
                MergeIdentical(conn, tx, subj, blockId, regDate, n.Id, n.Ref, opTime,
                    n.A.NullsToZero(), isFuture: isPlanned, excludeSameDate: true);
            }

            // Кто ушёл в операцию целиком — тот больше не резерв: вторую половину
            // освобождаем здесь же (решение пользователя, 12.09.2026, п. 11 ТЗ).
            ReleaseLostReservesOfBlock(conn, tx, blockId, opTime);

            // Новые объекты операции ищут двойников для резерва (решение пользователя, 17.09.2026).
            AutoReserveOfBlock(conn, tx, blockId);

            ApplyStagedFactorsTx(conn, tx);   // пары «исходное → часть», вычисленные окном «Разрезать» (13.10.2026)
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

    /// <summary>Количество собранного операцией «Собрать» (приход операции); 0 — не прочиталось.</summary>
    private static int MergeResultQuantity(OleDbConnection conn, OleDbTransaction tx, int mergeOpId)
    {
        using var cmd = new OleDbCommand(
            "SELECT ob.[Количество] AS Q FROM ([Фаза] AS ph " +
            "INNER JOIN [Группы] AS gr ON gr.[Фаза] = ph.[ID]) " +
            "INNER JOIN [Объекты] AS ob ON ob.[ID] = gr.[Объект] " +
            "WHERE ph.[Операция] = ? AND ph.[Расход] = False ORDER BY gr.[ID]", conn, tx);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = mergeOpId;
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? 0 : Convert.ToInt32(v);
    }

    /// <summary>
    /// «Разобрать» (Номер операции 5). Изъятие из составного объекта его составных
    /// частей (возможно, с нескольких уровней). Всё одним операционным блоком:
    ///
    /// 1. Авто-разделение сверху вниз по пути каждой изымаемой части. Каждой
    ///    воссозданной **составной** части проставляется «Наследует» — ID её прежнего
    ///    «я» (объекта, израсходованного соединением), чтобы вложенность позже
    ///    восстановила её вещественный состав.
    /// 2. Обратная сборка каждого уровня без изъятых частей. Числа собранного объекта —
    ///    прежние минус изъятое (масса сохраняется, сумма изъятого правится свободно).
    ///    Уровень, где осталась одна часть, схлопывается: она поднимается наверх.
    /// 3. Регистрация изъятия (Номер 5, Создание 0): расход воссозданных изымаемых
    ///    частей, приход итоговых объектов с изменёнными суммой и названием.
    /// 4. Авто-соединение (склейка с одноимёнными) — только в самом конце, для
    ///    итоговых объектов; на промежуточных шагах не запускается.
    ///
    /// <paramref name="parts"/> — изымаемые части, каждая задана путём (индексы ветвей
    /// от корня дерева вложенности) плюс изменённые название и сумма.
    /// </summary>
    public void DisassembleObject(int sourceId, IReadOnlyList<DisassemblePartInput> parts,
        string topName, decimal topSum,
        DateTime registrationDate, DateTime operationTime, string? comment,
        IReadOnlyList<PhaseValueData> expensePhaseValues,
        IReadOnlyList<PhaseValueData> incomePhaseValues,
        IReadOnlyList<PhaseValueData> operationValues, double addedWork = 0d,
        int? replacesOperationId = null, int? initiatorSubjectId = null)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";
        const string TblPhaseValues = "Значения фазы";
        const string TblOperationValues = "Значения операции";

        var regDate = registrationDate.AddTicks(-(registrationDate.Ticks % TimeSpan.TicksPerSecond));
        var opTime = operationTime.AddTicks(-(operationTime.Ticks % TimeSpan.TicksPerSecond));
        var isPlanned = opTime > regDate;
        var step = "старт";

        if (parts is null || parts.Count == 0)
        {
            throw new InvalidOperationException("Не выбрано ни одной изымаемой части.");
        }

        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            if (replacesOperationId is int original)
                UndoLatestOperationTx(conn, tx, original, 5, initiatorSubjectId);

            step = "чтение объекта";
            int subj;
            bool composite;
            bool complexTop;
            int? topQty;
            using (var cmd = new OleDbCommand(
                $"SELECT [Субъект], [Дата выбытия], {ObjectTraits.CompositeOfObjectSql()}, {ObjectTraits.ComplexOfObjectSql()}, [Количество], [Плановый] "
                    + $"FROM {Q(TblObjects)} WHERE [ID] = ?", conn, tx))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = sourceId;
                using var r = cmd.ExecuteReader();
                if (!r.Read())
                {
                    throw new InvalidOperationException("Объект не найден.");
                }

                if (r["Дата выбытия"] is not (null or DBNull))
                {
                    throw new InvalidOperationException("Объект выбыл: операция невозможна.");
                }

                subj = r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]);
                composite = r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]);
                complexTop = r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]);
                topQty = r["Количество"] is null or DBNull ? (int?)null : Convert.ToInt32(r["Количество"]);

                // РАЗРЯД НАСЛЕДУЕТСЯ: операция над ПЛАНОВЫМ объектом сама плановая, и всё, что
                // она порождает, — тоже плановое. Прежде разряд выводился только из дат
                // (операция позже регистрации), и разрезанный «текущим моментом» плановый объект
                // давал ФАКТИЧЕСКИЕ части — объекты, которых в действительности нет.
                isPlanned = isPlanned
                    || (r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]));
            }

            if (!composite)
            {
                throw new InvalidOperationException("Объект не составной – разбирать нечего.");
            }

            // ОТКАЗА ПО КУЧЕ БОЛЬШЕ НЕТ (решение пользователя, 10.09.2026): разбирать
            // множественный объект можно. Какая штука берётся, когда берут часть, решает метод
            // выбытия — партии кучи раздаются частям по ФИФО/ЛИФО (см. SplitLots ниже).

            step = "числа объекта";
            // Величины — по всем измерителям (этап 3, 27.09.2026).
            var (srcObjRef, srcAmounts) = ReadObjectRefAmounts(conn, tx, sourceId);
            if (ObjectTraits.IsSubject(ReadTraits(conn, tx, srcObjRef).Format))
            {
                throw new AutoMergeStructureException(string.Format(SubjectSide.ObjectActionRefusal,
                    ReadCatalogName(conn, tx, srcObjRef).Trim()));
            }

            step = "блок";
            var blockId = InsertTx(conn, tx, "Операционные блоки",
                ("Дата регистрации", OleDbType.DBTimeStamp, regDate),
                ("Действие", OleDbType.Integer, 5)); // «Разобрать» (было 4)

            // Изъятые части накапливаются здесь: воссозданный объект (величины по всем измерителям)
            // + правки пользователя (название, номинал).
            var withdrawn = new List<(int LiveId, Amounts A, string Name, decimal Sum,
                bool Composite, bool Complex, int? Inherits)>();

            // Пути изъятия относительно корня.
            var targets = parts
                .Select(p => (Path: p.Path.ToList(), p.Name, p.Sum, p.Qty))
                .ToList();

            // ==== Рекурсия: разобрать узел и собрать обратно без изъятых частей ====
            // Возвращает: (ID собранного объекта или 0, если узел исчез; его «Сложный»;
            //              изъятое в поддереве по всем измерителям — для чисел родителя).
            (int ResultId, bool ResultComplex, Amounts Withdrawn) Rebuild(
                int liveId, int compositionSourceId, Amounts stored, int storedObjRef,
                List<(List<int> Path, string Name, decimal Sum, int? Qty)> targetsUnder)
            {
                step = "состав уровня";
                // Если часть сама получена разборкой (несёт «Наследует») — её состав
                // лежит в соединении прежнего «я», а не у неё самой.
                // Соединение ищем ПО ЦЕПОЧКЕ ПРЕДКОВ: между сборкой и сегодняшним днём объект
                // мог пройти правку, передачу, обмен, актуализацию — состав от этого не меняется.
                var mergeOpId = FindMergeOperationUpChain(conn, tx, compositionSourceId);
                if (mergeOpId <= 0)
                {
                    throw new InvalidOperationException(
                        // Редакция пользователя, 14.09.2026: без «составной».
                        "Не удалось определить состав части (нет операции соединения).");
                }

                // Части — с величинами по всем измерителям (этап 3, 27.09.2026): читаются по ID части.
                // Пустое количество — единица ТОЛЬКО У ШТУЧНОЙ части (ошибка пользователя, 07.10.2026, тест 170): количество
                // пишется только штучным (с 26.09.2026), и объёмная «Водка», полученная разрезанием, воссоздавалась с
                // «Количеством» 1 – по числам штучной, а эталон объёмный: «Разобрать» отказывал.
                var comps = ReadComponents(conn, tx, mergeOpId)
                    .Select(c =>
                    {
                        var a = ReadObjectAmounts(conn, tx, c.ObjectId);
                        if (a[Measures.Qty] is null && IsPieceFormatTx(conn, tx, c.ObjRef, a))
                        {
                            a = a.With(Measures.Qty, 1m);
                        }

                        return new DisassemblyComponent(c.ObjectId, c.ObjRef, a, c.Composite, c.Complex);
                    })
                    .ToList();
                if (comps.Count < 2)
                {
                    throw new InvalidOperationException("Не удалось определить составные части объекта.");
                }

                // СОСТАВ — В ДОЛЕ РАЗБИРАЕМОГО (решение пользователя, 18.09.2026). Сборка могла дать
                // кучу («Стол» 2 шт. из 8 ножек), а разбирают отделённую от неё часть (1 стол):
                // частей у него — в той же доле, 4 ножки, а не все 8. Доля — по количеству: куча
                // одинаковых составных делится только штуками.
                var mergedQty = Math.Abs(MergeResultQuantity(conn, tx, mergeOpId));
                var liveQty = Math.Abs(QuantityOf(conn, tx, liveId));
                if (mergedQty > 1 && liveQty > 0 && liveQty < mergedQty)
                {
                    // Доля по всем измерителям, с округлением каждого до своей точности (Scale).
                    var share = (decimal)liveQty / mergedQty;
                    comps = comps.Select(c => c with { A = c.A.Scale(share) }).ToList();
                }

                // ⚠️ ШАГ ЗАПИСЫВАЕТСЯ РАЗБОРКОЙ (5), А НЕ РАЗРЕЗАНИЕМ (замечание пользователя,
                // 07.09.2026): при разборке никакого разрезания нет — составной объект РАЗБИРАЕТСЯ на
                // части, и служебный шаг обязан называться тем, чем он является. Прежде писался
                // номер 3, и в истории объекта разборка выглядела чередой авто-разрезаний.
                step = "разборка уровня";
                var splitOpId = InsertTx(conn, tx, TblOperations,
                    ("Блок", OleDbType.Integer, blockId),
                    ("Номер операции", OleDbType.Integer, 5),
                    ("Создание", OleDbType.Integer, 1), // 1 — служебный шаг разборки
                    ("Плановая", OleDbType.Boolean, isPlanned),
                    ("Комментарий", OleDbType.LongVarWChar, OperationDefaults.ForService(5, "Разборка уровня", "[Объект разобран]")));

                var splitExpense = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, true));
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, splitExpense), ("Объект", OleDbType.Integer, liveId));
                SetDeparted(conn, tx, TblObjects, liveId, opTime);

                var splitIncome = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, false));

                // РАБОЧЕЕ ВРЕМЯ УЗЛА ДЕЛИТСЯ МЕЖДУ ЕГО ЧАСТЯМИ (правило «з»):
                // ПРОПОРЦИОНАЛЬНО ТРУДУ САМИХ ЧАСТЕЙ — тому, что был записан у них в момент
                // сборки, — а ЕСЛИ УСТАНОВИТЬ ЕГО НЕЛЬЗЯ (труда нет ни у одной части),
                // ПОРОВНУ ПО ЧИСЛУ ЧАСТЕЙ. Труд узла — это и труд сборки, и труд, вложенный
                // в него потом; разложить его точнее не по чему.
                var compWeights = new double[comps.Count];
                var anyCompWork = false;
                for (var i = 0; i < comps.Count; i++)
                {
                    compWeights[i] = ReadWorkTime(conn, tx, comps[i].ObjectId);
                    anyCompWork |= compWeights[i] > 0d;
                }

                if (!anyCompWork)
                {
                    for (var i = 0; i < compWeights.Length; i++)
                    {
                        compWeights[i] = 1d;
                    }
                }

                var childWork = SplitWork(ReadLabor(conn, tx, liveId), compWeights);

                // Воссоздаём части; составной — с «Наследует» на её прежнее «я».
                var childLive = new int[comps.Count];
                for (var i = 0; i < comps.Count; i++)
                {
                    var c = comps[i];
                    // Наследование — предыдущий объект в цепочке; ставим и элементарным (было
                    // только составным — ошибка). Источник однозначен: части воссоздаются по составу.
                    int? inherit = c.ObjectId;
                    childLive[i] = InsertTx(conn, tx, TblObjects, ObjectFields(c.A,
                        ("Субъект", OleDbType.Integer, subj),
                        ("Объект", OleDbType.Integer, c.ObjRef),
                        ("Дата создания", OleDbType.DBTimeStamp, opTime),
                        (WorkTimeRule.Column, OleDbType.Double, childWork[i]),
                        ("Составной", OleDbType.Boolean, c.Composite),
                        ("Сложный", OleDbType.Boolean, c.Complex),
                        ("Плановый", OleDbType.Boolean, isPlanned),
                        ("Наследует", OleDbType.Integer, inherit)));
                    InsertRowTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, childLive[i]));
                }

                // Разбираем детей: изъять, углубиться или оставить.
                var remaining = new List<(int Id, bool Complex)>();
                // Изъятое в узле — по всем измерителям (этап 3, 27.09.2026).
                var wA = Amounts.Empty;

                for (var i = 0; i < comps.Count; i++)
                {
                    var idx = i;
                    var direct = targetsUnder.FirstOrDefault(t => t.Path.Count == 1 && t.Path[0] == idx);
                    var deeper = targetsUnder
                        .Where(t => t.Path.Count > 1 && t.Path[0] == idx)
                        .Select(t => (Path: t.Path.Skip(1).ToList(), t.Name, t.Sum, t.Qty))
                        .ToList();

                    var c = comps[i];

                    if (direct.Path is not null)
                    {
                        // Наследование указывает ПРЕДЫДУЩИЙ объект в цепочке — пишем и элементарным
                        // частям (прежде ставилось только составным, что было ошибкой). В «Разобрать»
                        // часть выбирается по пути, поэтому источник (c.ObjectId) всегда однозначен.
                        int? inherit = c.ObjectId;

                        // ЧАСТЬ КУЧИ, А НЕ ВСЯ КУЧА (решение пользователя, 20.09.2026, тест 70):
                        // у множественной части можно взять несколько штук, остальные остаются в
                        // составном объекте. Масса и номинал уходят В ТОЙ ЖЕ ДОЛЕ — то же правило,
                        // что при изъятии части кучи в прочих операциях.
                        var take = direct.Qty is int q && q > 0 && q < c.Qty ? q : c.Qty;
                        if (take < c.Qty)
                        {
                            // Взятое — доля по всем измерителям (округление до точности каждого —
                            // в Scale), количество — взятые штуки; остаток — разность, не ниже нуля
                            // (этап 3, 27.09.2026).
                            var share = (double)take / c.Qty;
                            var taken = c.A.Scale((decimal)take / c.Qty).With(Measures.Qty, take);
                            var rest = FloorZero(c.A.Minus(taken));

                            // Труд части делится в той же доле: ушедшие штуки уносят свою долю.
                            var partWork = ReadLabor(conn, tx, childLive[i]);
                            var takenWork = partWork.Times(share);
                            var restWork = partWork - takenWork;

                            step = "изъятие части кучи";
                            // ОСТАЮЩИЕСЯ ШТУКИ — ОТДЕЛЬНЫМ ОБЪЕКТОМ ТОГО ЖЕ ШАГА разборки: они
                            // войдут в пересобранный остаток вместо всей кучи.
                            var restId = InsertTx(conn, tx, TblObjects, ObjectFields(rest,
                                ("Субъект", OleDbType.Integer, subj),
                                ("Объект", OleDbType.Integer, c.ObjRef),
                                ("Дата создания", OleDbType.DBTimeStamp, opTime),
                                (WorkTimeRule.Column, OleDbType.Double, restWork),
                                ("Составной", OleDbType.Boolean, c.Composite),
                                ("Сложный", OleDbType.Boolean, c.Complex),
                                ("Плановый", OleDbType.Boolean, isPlanned),
                                ("Наследует", OleDbType.Integer, inherit)));
                            InsertRowTx(conn, tx, TblRecords,
                                ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, restId));

                            // Сама куча (childLive[i]) становится изымаемой долей: числа — взятые,
                            // по всем измерителям; каждый столбец — под общим предохранителем.
                            var setCols = string.Join(", ", Measures.All.Select(m => $"[{m.Column}] = ?"));
                            using (var cut = new OleDbCommand(
                                       $"UPDATE {Q(TblObjects)} SET {setCols}, "
                                       + $"{Q(WorkTimeRule.Column)} = ?, {Q(Labor.ConsumedColumn)} = ?, {Q(Labor.SpentColumn)} = ? WHERE [ID] = ?", conn, tx))
                            {
                                foreach (var m in Measures.All)
                                {
                                    var val = m.DbValue(taken[m]);
                                    GuardNonNegative(TblObjects, m.Column, val);
                                    cut.Parameters.Add("?", m.DbType).Value = val ?? DBNull.Value;
                                }

                                cut.Parameters.Add("@work", OleDbType.Double).Value = takenWork.Work;
                                cut.Parameters.Add("@consumed", OleDbType.Double).Value = takenWork.Consumed;
                                cut.Parameters.Add("@spent", OleDbType.Double).Value = takenWork.Spent;

                                cut.Parameters.Add("@id", OleDbType.Integer).Value = childLive[i];
                                cut.ExecuteNonQuery();
                            }

                            withdrawn.Add((childLive[i], taken, direct.Name, direct.Sum,
                                c.Composite, c.Complex, inherit));
                            remaining.Add((restId, c.Complex));
                            wA = wA.Plus(taken);
                            continue;
                        }

                        withdrawn.Add((childLive[i], c.A, direct.Name, direct.Sum,
                            c.Composite, c.Complex, inherit));
                        wA = wA.Plus(c.A);
                    }
                    else if (deeper.Count > 0)
                    {
                        var sub = Rebuild(childLive[i], c.ObjectId, c.A, c.ObjRef, deeper);
                        wA = wA.Plus(sub.Withdrawn);
                        if (sub.ResultId != 0)
                        {
                            remaining.Add((sub.ResultId, sub.ResultComplex));
                        }
                    }
                    else
                    {
                        remaining.Add((childLive[i], c.Complex));
                    }
                }

                // НИЖЕ НУЛЯ НЕ УХОДИМ. Записанная масса целого и сумма масс его частей могут
                // расходиться: «Изменить» вправе задать массу целого свободно, а «Собрать»
                // пишет её по своему правилу. При изъятии части разность легко уходит в минус —
                // и тогда либо срабатывал предохранитель («Отклонена запись отрицательного
                // значения»), и объект становился неразбираемым НАВСЕГДА, либо (у планового
                // объекта, где минус разрешён как плановое выбытие) отрицательная масса молча
                // ложилась в базу и всплывала при актуализации.
                // По всем измерителям: прежние минус изъятое, не ниже нуля; количество собранного —
                // единица (как пишет и «Собрать»). Изъятое количество из массы узла не вычитается —
                // оно тут же перекрывается единицей.
                var newAmounts = FloorZero(stored.Minus(wA)).With(Measures.Qty, 1m);

                if (remaining.Count == 0)
                {
                    return (0, false, wA); // весь узел изъят
                }

                if (remaining.Count == 1)
                {
                    // Осталась одна часть — уровень схлопывается, она поднимается как есть.
                    return (remaining[0].Id, remaining[0].Complex, wA);
                }

                step = "сборка уровня";
                // Оставшиеся РАЗНЫЕ части уровня собираются обратно в составной объект (операция 2,
                // Составной=да, см. ниже) — это именно сборка, а не авто-соединение одинаковых по
                // количеству (то — служебная 20). Случай назван «Сборка уровня», чтобы не путать
                // со служебной 20 «Авто-соединение».
                var reMergeOp = InsertTx(conn, tx, TblOperations,
                    ("Блок", OleDbType.Integer, blockId),
                    ("Номер операции", OleDbType.Integer, 2),
                    ("Создание", OleDbType.Integer, 1),
                    ("Плановая", OleDbType.Boolean, isPlanned),
                    ("Комментарий", OleDbType.LongVarWChar, OperationDefaults.ForService(2, "Сборка уровня", "[Объекты соединены]")));

                var reExpense = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, reMergeOp), ("Расход", OleDbType.Boolean, true));
                foreach (var rem in remaining)
                {
                    InsertRowTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, reExpense), ("Объект", OleDbType.Integer, rem.Id));
                    SetDeparted(conn, tx, TblObjects, rem.Id, opTime);
                }

                var reIncome = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, reMergeOp), ("Расход", OleDbType.Boolean, false));

                // СОСТАВНОЙ — ВСЕГДА СЛОЖНЫЙ. Правило Системы: объект, собранный из разных
                // объектов, считается сложным условно — он состоит из разного. (Теоретически
                // названия могут быть разными, а вещество одним; этой возможностью Система
                // пренебрегает.) Прежде здесь стояло «сложный, если сложна хотя бы одна из
                // оставшихся частей» — правило было введено позже, а эта строка от него отстала:
                // пересобранный остаток из простых частей выходил составным, но НЕ сложным, и
                // «Разложить» его потом не брало.
                const bool newComplex = true;

                // Пересобранный остаток берёт труд ОСТАВШИХСЯ частей — суммой (правило «д»).
                // Ушедшие унесли свои доли с собой.
                var remainWork = Labor.Zero;
                foreach (var rem in remaining)
                {
                    remainWork += ReadLabor(conn, tx, rem.Id);
                }

                // Собран соединением → у него есть своё соединение, «Наследует» не нужен.
                var newId = InsertTx(conn, tx, TblObjects, ObjectFields(newAmounts,
                    ("Субъект", OleDbType.Integer, subj),
                    ("Объект", OleDbType.Integer, storedObjRef),
                    ("Дата создания", OleDbType.DBTimeStamp, opTime),
                    (WorkTimeRule.Column, OleDbType.Double, remainWork),
                    ("Составной", OleDbType.Boolean, true),
                    ("Сложный", OleDbType.Boolean, newComplex),
                    ("Плановый", OleDbType.Boolean, isPlanned)));
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, reIncome), ("Объект", OleDbType.Integer, newId));

                return (newId, newComplex, wA);
            }

            step = "разборка";
            var top = Rebuild(sourceId, sourceId, srcAmounts, srcObjRef, targets);

            if (withdrawn.Count == 0)
            {
                throw new InvalidOperationException("Не удалось определить составные части, подлежащие изъятию.");
            }

            // Собранный объект («исходный» в «Стало»): пользователь мог сменить ему
            // название и сумму. Масса и количество не правятся — их посчитала сборка.
            // Если весь объект изъят (top == 0), править нечего.
            if (top.ResultId != 0)
            {
                step = "правка собранного объекта";
                var topRef = EnsureCatalogRef(conn, tx,
                    string.IsNullOrWhiteSpace(topName) ? "объект" : topName.Trim());
                // Единственный «сырой» UPDATE числового столбца объекта мимо InsertTx — держим
                // его под тем же централизованным предохранителем.
                GuardNonNegative(TblObjects, "Сумма", topSum);

                using var upd = new OleDbCommand(
                    $"UPDATE {Q(TblObjects)} SET [Объект] = ?, [Сумма] = ? WHERE [ID] = ?", conn, tx);
                upd.Parameters.Add("@ref", OleDbType.Integer).Value = topRef;
                upd.Parameters.Add("@sum", OleDbType.Currency).Value = topSum;
                upd.Parameters.Add("@id", OleDbType.Integer).Value = top.ResultId;
                upd.ExecuteNonQuery();
            }

            // ==== Регистрация изъятия: Номер 5, Создание 0 (пользовательская операция) ====
            step = "операция разборки";
            var opId = InsertTx(conn, tx, TblOperations,
                ("Блок", OleDbType.Integer, blockId),
                ("Номер операции", OleDbType.Integer, 5), // «Разобрать» (было 4)
                ("Создание", OleDbType.Integer, 0),
                ("Плановая", OleDbType.Boolean, isPlanned),
                ("Комментарий", OleDbType.LongVarWChar, UserComment(comment)));

            var expensePhaseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, true));
            var incomePhaseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));

            // ТРУД, ВЛОЖЕННЫЙ В САМОЙ РАЗБОРКЕ (строка «Работа выполнена»), ДОСТАЁТСЯ ИЗЪЯТЫМ
            // ЧАСТЯМ, а не остатку: работали над тем, что вынимали, — остаток же остался тем
            // же, чем был (решение пользователя). Между частями прибавка делится по тому же
            // правилу «з», что и труд узла: пропорционально их собственному труду, а если его
            // нет ни у одной — поровну.
            var addedShares = new double[withdrawn.Count];
            if (WorkTimeRule.Units(addedWork) != 0L && withdrawn.Count > 0)
            {
                var addWeights = new double[withdrawn.Count];
                var anyAddWork = false;
                for (var i = 0; i < withdrawn.Count; i++)
                {
                    addWeights[i] = ReadWorkTime(conn, tx, withdrawn[i].LiveId);
                    anyAddWork |= addWeights[i] > 0d;
                }

                if (!anyAddWork)
                {
                    for (var i = 0; i < addWeights.Length; i++)
                    {
                        addWeights[i] = 1d;
                    }
                }

                addedShares = SplitWork(addedWork, addWeights);
            }

            var finalWithdrawn = new List<int>();
            for (var wIdx = 0; wIdx < withdrawn.Count; wIdx++)
            {
                var w = withdrawn[wIdx];
                step = "изъятие части";
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, expensePhaseId), ("Объект", OleDbType.Integer, w.LiveId));
                SetDeparted(conn, tx, TblObjects, w.LiveId, opTime);

                var name = string.IsNullOrWhiteSpace(w.Name) ? "объект" : w.Name.Trim();
                var newRef = EnsureCatalogRef(conn, tx, name);

                // Величины изъятой части — воссозданные, по всем измерителям; номинал — правка
                // пользователя (этап 3, 27.09.2026).
                var wAmounts = w.A.With(Measures.Sum, w.Sum);
                var wQty = w.A.Qty ?? 0;

                // РОВНО ОДНО ИЗМЕРЕНИЕ — но только у ЭЛЕМЕНТАРНОГО объекта. Единицу
                // подставляем лишь тому, у кого нет ни массы, ни номинала (ни иного показателя):
                // весовая часть, получив единицу, выходила из разборки с двумя заполненными
                // полями — показывалась штучной и не соединялась с прежней своей кучей («другое
                // числовое поле»). Та же правка сделана в «Разложить» (раунд 27).
                //
                // СОСТАВНАЯ часть — исключение и по правилу Системы: она «одна штука с
                // массой» (так её пишет и «Собрать», и пересборка остатка ниже), поэтому
                // количество у неё сохраняется.
                var anyValue = Measures.All.Any(m => !m.IsPiece && wAmounts.Value(m) > 0m);
                wAmounts = wAmounts.With(Measures.Qty,
                    w.Composite
                        ? (wQty <= 0 ? 1 : wQty)
                        : (anyValue ? 0 : (wQty <= 0 ? 1 : wQty)));

                var wId = InsertTx(conn, tx, TblObjects, ObjectFields(wAmounts,
                    ("Субъект", OleDbType.Integer, subj),
                    ("Объект", OleDbType.Integer, newRef),
                    ("Дата создания", OleDbType.DBTimeStamp, opTime),
                    // Изъятая часть уносит СВОЮ долю труда — ту, что досталась ей при
                    // разделении уровня (см. выше), — и свою долю труда, вложенного в самой
                    // разборке.
                    (WorkTimeRule.Column, OleDbType.Double,
                        ReadLabor(conn, tx, w.LiveId)),
                    ("Составной", OleDbType.Boolean, w.Composite),
                    ("Сложный", OleDbType.Boolean, w.Complex),
                    ("Плановый", OleDbType.Boolean, isPlanned),
                    ("Наследует", OleDbType.Integer, w.Inherits)));
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, incomePhaseId), ("Объект", OleDbType.Integer, wId));
                finalWithdrawn.Add(wId);
                CreditLabour(tx, subj, wId, addedShares[wIdx]);   // «Работа выполнена» – в Ов субъекта (08.10.2026)
            }

            WritePhaseValues(conn, tx, TblPhaseValues, expensePhaseId, expensePhaseValues);
            WritePhaseValues(conn, tx, TblPhaseValues, incomePhaseId, incomePhaseValues);
            WriteOperationValues(conn, tx, TblOperationValues, opId, operationValues);

            // ==== Склейка с одноимёнными — только теперь, для итоговых объектов ====
            // И у плановых (решение пользователя, 11.09.2026): правила те же, свойства — ещё срок
            // и контрагент (см. MergeIdentical).
            {
                step = "авто-соединение";
                var finals = new List<int>(finalWithdrawn);
                if (top.ResultId != 0)
                {
                    finals.Add(top.ResultId);
                }

                foreach (var id in finals)
                {
                    // Величины — записанные, по всем измерителям (этап 6 «новых измерителей», 02.10.2026).
                    var (objRef, a) = ReadObjectRefAmounts(conn, tx, id);
                    MergeIdentical(conn, tx, subj, blockId, regDate, id, objRef, opTime,
                        a.NullsToZero(), isFuture: isPlanned, excludeSameDate: true);
                }
            }

            // Кто ушёл в операцию целиком — тот больше не резерв: вторую половину
            // освобождаем здесь же (решение пользователя, 12.09.2026, п. 11 ТЗ).
            ReleaseLostReservesOfBlock(conn, tx, blockId, opTime);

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
    /// Часть соединения при разборке: прежний объект, запись справочника, величины по всем измерителям
    /// (этап 3, 27.09.2026; прежде тройка Qty/Mass/Sum) и признаки. Количество — числом, как прежде.
    /// </summary>
    private sealed record DisassemblyComponent(int ObjectId, int ObjRef, Amounts A, bool Composite, bool Complex)
    {
        public int Qty => decimal.ToInt32(A.Value(Measures.Qty));
    }

    /// <summary>Показатели не ниже нуля: разность «было минус изъято» легко уходит в минус (см. Rebuild).</summary>
    private static Amounts FloorZero(Amounts a)
    {
        var result = a;
        foreach (var m in Measures.All)
        {
            if (a[m] is { } x && x < 0m)
            {
                result = result.With(m, 0m);
            }
        }

        return result;
    }

    /// <summary>
    /// Пусто ли значение в хранении: у денежного — точное сравнение с нулём (как прежде у номинала),
    /// у прочих — в хранимых долях (как прежде MassUnits у массы: число мельче доли лежит нулём).
    /// </summary>
    private static bool StoredZero(Measure m, decimal? value)
        => m.IsMoney ? (value ?? 0m) == 0m : m.Units(value) == 0L;
}
