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
        bool byCount = false, double addedWork = 0d)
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
        using var tx = conn.BeginTransaction();
        try
        {
            step = "чтение объекта";
            int subj;
            bool srcComplex;
            bool srcComposite;
            double? srcMass;
            int srcQty;
            decimal srcSum;
            int srcRef;
            int? srcContra;
            DateTime srcCreated;
            using (var cmd = new OleDbCommand(
                $"SELECT [Субъект], [Дата выбытия], {ObjectTraits.CompositeOfObjectSql()}, {ObjectTraits.ComplexOfObjectSql()}, [Количество], [Масса], [Сумма], [Объект], [Плановый], [Контрагент], [Дата создания] FROM {Q(TblObjects)} WHERE [ID] = ?", conn, tx))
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
                srcMass = ToDoubleOrNull(r["Масса"]);
                srcQty = r["Количество"] is null or DBNull ? 0 : Convert.ToInt32(r["Количество"]);
                srcSum = r["Сумма"] is null or DBNull ? 0m : Convert.ToDecimal(r["Сумма"]);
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

            // Названия частей заводятся ДО всех прочих записей: с них начинается ЦЕНА, а она
            // пишется первой. Заодно раньше первой записи обнаруживается и часть без названия.
            step = "названия частей";

            // Массы может не хватить, чтобы каждой части досталось хотя бы 0,0001 (наименьшая
            // хранимая доля): тогда она обнуляется целиком (см. ниже). Знать об этом нужно уже
            // здесь — от массы зависит цена, а её мы пишем первой.
            var zeroMass = MassUnits(srcMass) > 0 && MassUnits(srcMass) < parts.Count;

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
                var srcKind = NumericTypeOf(srcQty, srcMass ?? 0d, srcSum);
                var sameKind = 0d;
                foreach (var p in parts)
                {
                    var q = p.Quantity ?? 0;
                    var m = p.Mass ?? 0d;
                    var sm = p.Sum ?? 0m;
                    if (NumericTypeOf(q, m, sm) == srcKind)
                    {
                        sameKind += srcKind == 0 ? q : srcKind == 1 ? m : (double)sm;
                    }
                }

                var whole = srcKind == 0 ? srcQty : srcKind == 1 ? srcMass ?? 0d : (double)srcSum;
                if (sameKind <= whole + 1e-9
                    && ReadPriceInfo(conn, tx, partRefs.Select(r => r.Ref).Append(srcRef).ToList()) is { } priceInfo)
                {
                    WriteOperationPrices(conn, tx, priceInfo,
                        new[] { (srcRef, srcQty, srcMass ?? 0d, srcSum) },
                        parts.Select((p, i) => (partRefs[i].Ref, partRefs[i].Created,
                            p.Quantity ?? 0, p.Mass ?? 0d, p.Sum ?? 0m)).ToList(),
                        inheritPrice: true, regDate, blockId);
                }
            }

            // Масса хранится с четырьмя знаками, поэтому наименьшая ненулевая доля —
            // 0,0001. Если массы не хватает даже на такую долю каждой части, поделить её
            // так, чтобы ни одна часть не осталась нулевой, нельзя. Тогда масса обнуляется —
            // но не втихую внутри разрезания: свободно менять массу вправе только операция
            // «Изменить», поэтому обнуление оформляется отдельной служебной операцией,
            // а разрезается уже объект с нулевой массой (все части получают нуль).
            if (zeroMass)
            {
                step = "авто-изменение (обнуление массы)";
                oid = AutoZeroMass(conn, tx, blockId, oid, opTime, isPlanned);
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
            InsertTx(conn, tx, TblRecords,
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
            var srcIsPiece = srcQty != 0 && MassUnits(srcMass) == 0L && srcSum == 0m;
            var workWeights = new double[parts.Count];
            for (var wi = 0; wi < parts.Count; wi++)
            {
                var pp = parts[wi];
                workWeights[wi] = byCount
                    ? pp.Quantity ?? 0
                    : srcIsPiece
                        ? 1d
                        : (pp.Mass ?? 0d) + (double)(pp.Sum ?? 0m);
            }

            // ПЛЮС ТРУД, ВЛОЖЕННЫЙ В САМОЙ ЭТОЙ ОПЕРАЦИИ (строка «Работа выполнена»). Исходный объект
            // здесь один, и прибавка идёт ему — а дальше расходится по частям тем же правилом,
            // что и прежний труд: как если бы объект уже имел этот труд к началу операции.
            var partWorkShares = SplitWork(ReadWorkTime(conn, tx, oid) + addedWork, workWeights);

            var newIds = new List<(int Id, int Ref, int Qty, double Mass, decimal Sum)>();
            for (var pi = 0; pi < parts.Count; pi++)
            {
                var p = parts[pi];
                var partRef = partRefs[pi].Ref;
                var partMass = zeroMass ? 0d : RoundMass(p.Mass);
                var newId = InsertTx(conn, tx, TblObjects,
                    ("Субъект", OleDbType.Integer, subj),
                    ("Объект", OleDbType.Integer, partRef),
                    ("Дата создания", OleDbType.DBTimeStamp, isPlanned ? srcCreated : opTime),
                    ("Количество", OleDbType.Integer, p.Quantity),
                    ("Масса", OleDbType.Double, partMass),
                    ("Сумма", OleDbType.Currency, p.Sum),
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
                    // (см. SplitKeepsComposition).
                    ("Плановый", OleDbType.Boolean, isPlanned),
                    ("Контрагент", OleDbType.Integer, srcContra));
                InsertTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, incomePhaseId), ("Объект", OleDbType.Integer, newId));
                newIds.Add((newId, partRef, p.Quantity ?? 0, partMass ?? 0d, p.Sum ?? 0m));
            }

            // ПАРТИИ КУЧИ РАЗДАЮТСЯ ЧАСТЯМ по методу списания (см. Lots.SplitLots). СНАЧАЛА —
            // ЧАСТЯМ С НОВЫМ НАЗВАНИЕМ, потом сохранившим название кучи (замечено пользователем,
            // 08.09.2026): разделение с переименованием — это изъятие, и вытащенным считается
            // объект под новым названием, а остаток — тот, что зовётся по-прежнему. Порядок
            // строк окна тут не показатель: исходное название окно даёт первой строке.
            // Внутри каждой группы — по порядку строк.
            var (srcMeasure, _, _) = MeasureAndValue(conn, tx, oid);
            SplitLots(conn, tx, oid, newIds
                // Доля части — в мере САМОЙ КУЧИ (партии пишутся в ней же, см. MeasureAndValue):
                // у штучной кучи с массой — по количеству, а не по массе.
                .Select(n => (n.Id, n.Ref == srcRef, byCount || srcMeasure == 0 ? (decimal)n.Qty
                    : srcMeasure == 1 ? (decimal)n.Mass : n.Sum))
                .OrderBy(n => n.Item2)
                .Select(n => (n.Id, n.Item3))
                .ToList(), opTime);

            WritePhaseValues(conn, tx, TblPhaseValues, incomePhaseId, incomePhaseValues);
            WriteOperationValues(conn, tx, TblOperationValues, opId, operationValues);

            // Авто-соединение — и у плановых частей (решение пользователя, 11.09.2026): правила те
            // же, свойства — ещё срок и контрагент (см. MergeIdentical).
            step = "авто-соединение";
            foreach (var n in newIds)
            {
                MergeIdentical(conn, tx, subj, blockId, regDate, n.Id, n.Ref, opTime,
                    n.Qty, n.Mass, n.Sum, isFuture: isPlanned, excludeSameDate: true);
            }

            // Кто ушёл в операцию целиком — тот больше не резерв: вторую половину
            // освобождаем здесь же (решение пользователя, 12.09.2026, п. 11 ТЗ).
            ReleaseLostReservesOfBlock(conn, tx, blockId, opTime);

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
        IReadOnlyList<PhaseValueData> operationValues, double addedWork = 0d)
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
        using var tx = conn.BeginTransaction();
        try
        {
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
            var (srcObjRef, _, srcMass, srcSum) = ReadObjectNumbers(conn, tx, sourceId);

            step = "блок";
            var blockId = InsertTx(conn, tx, "Операционные блоки",
                ("Дата регистрации", OleDbType.DBTimeStamp, regDate),
                ("Действие", OleDbType.Integer, 5)); // «Разобрать» (было 4)

            // Изъятые части накапливаются здесь: воссозданный объект + правки пользователя.
            var withdrawn = new List<(int LiveId, int Qty, double Mass, string Name, decimal Sum,
                bool Composite, bool Complex, int? Inherits)>();

            // Пути изъятия относительно корня.
            var targets = parts
                .Select(p => (Path: p.Path.ToList(), p.Name, p.Sum, p.Qty))
                .ToList();

            // ==== Рекурсия: разобрать узел и собрать обратно без изъятых частей ====
            // Возвращает: (ID собранного объекта или 0, если узел исчез; его «Сложный»;
            //              изъятая масса и сумма в поддереве — для чисел родителя).
            (int ResultId, bool ResultComplex, double WithdrawnMass, decimal WithdrawnSum) Rebuild(
                int liveId, int compositionSourceId, double storedMass, decimal storedSum, int storedObjRef,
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

                var comps = ReadComponents(conn, tx, mergeOpId);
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
                    var share = (double)liveQty / mergedQty;
                    comps = comps
                        .Select(c => (c.ObjectId, c.ObjRef,
                            (int)Math.Round(c.Qty * share, MidpointRounding.AwayFromZero),
                            Math.Round(c.Mass * share, 4, MidpointRounding.AwayFromZero),
                            Math.Round(c.Sum * (decimal)share, 2, MidpointRounding.AwayFromZero),
                            c.Composite, c.Complex))
                        .ToList();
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
                InsertTx(conn, tx, TblRecords,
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

                var childWork = SplitWork(ReadWorkTime(conn, tx, liveId), compWeights);

                // Воссоздаём части; составной — с «Наследует» на её прежнее «я».
                var childLive = new int[comps.Count];
                for (var i = 0; i < comps.Count; i++)
                {
                    var c = comps[i];
                    // Наследование — предыдущий объект в цепочке; ставим и элементарным (было
                    // только составным — ошибка). Источник однозначен: части воссоздаются по составу.
                    int? inherit = c.ObjectId;
                    childLive[i] = InsertTx(conn, tx, TblObjects,
                        ("Субъект", OleDbType.Integer, subj),
                        ("Объект", OleDbType.Integer, c.ObjRef),
                        ("Дата создания", OleDbType.DBTimeStamp, opTime),
                        ("Количество", OleDbType.Integer, c.Qty),
                        ("Масса", OleDbType.Double, RoundMass(c.Mass)),
                        ("Сумма", OleDbType.Currency, c.Sum),
                        (WorkTimeRule.Column, OleDbType.Double, childWork[i]),
                        ("Составной", OleDbType.Boolean, c.Composite),
                        ("Сложный", OleDbType.Boolean, c.Complex),
                        ("Плановый", OleDbType.Boolean, isPlanned),
                        ("Наследует", OleDbType.Integer, inherit));
                    InsertTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, childLive[i]));
                }

                // Разбираем детей: изъять, углубиться или оставить.
                var remaining = new List<(int Id, bool Complex)>();
                var wMass = 0d;
                var wSum = 0m;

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
                            var share = (double)take / c.Qty;
                            var takenMass = Math.Round(c.Mass * share, 4, MidpointRounding.AwayFromZero);
                            var takenSum = Math.Round(c.Sum * (decimal)share, 2, MidpointRounding.AwayFromZero);
                            var restQty = c.Qty - take;
                            var restMass = Math.Max(0d, c.Mass - takenMass);
                            var restSum = Math.Max(0m, c.Sum - takenSum);

                            // Труд части делится в той же доле: ушедшие штуки уносят свою долю.
                            var partWork = ReadWorkTime(conn, tx, childLive[i]);
                            var takenWork = WorkTimeRule.Round(partWork * share) ?? 0d;
                            var restWork = Math.Max(0d, WorkTimeRule.Round(partWork - takenWork) ?? 0d);

                            step = "изъятие части кучи";
                            // ОСТАЮЩИЕСЯ ШТУКИ — ОТДЕЛЬНЫМ ОБЪЕКТОМ ТОГО ЖЕ ШАГА разборки: они
                            // войдут в пересобранный остаток вместо всей кучи.
                            var restId = InsertTx(conn, tx, TblObjects,
                                ("Субъект", OleDbType.Integer, subj),
                                ("Объект", OleDbType.Integer, c.ObjRef),
                                ("Дата создания", OleDbType.DBTimeStamp, opTime),
                                ("Количество", OleDbType.Integer, restQty),
                                ("Масса", OleDbType.Double, RoundMass(restMass)),
                                ("Сумма", OleDbType.Currency, restSum),
                                (WorkTimeRule.Column, OleDbType.Double, restWork),
                                ("Составной", OleDbType.Boolean, c.Composite),
                                ("Сложный", OleDbType.Boolean, c.Complex),
                                ("Плановый", OleDbType.Boolean, isPlanned),
                                ("Наследует", OleDbType.Integer, inherit));
                            InsertTx(conn, tx, TblRecords,
                                ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, restId));

                            // Сама куча (childLive[i]) становится изымаемой долей: числа — взятые.
                            GuardNonNegative(TblObjects, "Количество", take);
                            GuardNonNegative(TblObjects, "Сумма", takenSum);
                            using (var cut = new OleDbCommand(
                                       $"UPDATE {Q(TblObjects)} SET [Количество] = ?, [Масса] = ?, [Сумма] = ?, "
                                       + $"{Q(WorkTimeRule.Column)} = ? WHERE [ID] = ?", conn, tx))
                            {
                                cut.Parameters.Add("@qty", OleDbType.Integer).Value = take;
                                cut.Parameters.Add("@mass", OleDbType.Double).Value = RoundMass(takenMass) ?? 0d;
                                cut.Parameters.Add("@sum", OleDbType.Currency).Value = takenSum;
                                cut.Parameters.Add("@work", OleDbType.Double).Value = takenWork;
                                cut.Parameters.Add("@id", OleDbType.Integer).Value = childLive[i];
                                cut.ExecuteNonQuery();
                            }

                            withdrawn.Add((childLive[i], take, takenMass, direct.Name, direct.Sum,
                                c.Composite, c.Complex, inherit));
                            remaining.Add((restId, c.Complex));
                            wMass += takenMass;
                            wSum += takenSum;
                            continue;
                        }

                        withdrawn.Add((childLive[i], c.Qty, c.Mass, direct.Name, direct.Sum,
                            c.Composite, c.Complex, inherit));
                        wMass += c.Mass;
                        wSum += c.Sum;
                    }
                    else if (deeper.Count > 0)
                    {
                        var sub = Rebuild(childLive[i], c.ObjectId, c.Mass, c.Sum, c.ObjRef, deeper);
                        wMass += sub.WithdrawnMass;
                        wSum += sub.WithdrawnSum;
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
                var newMass = Math.Max(0d, storedMass - wMass);
                var newSum = Math.Max(0m, storedSum - wSum);

                if (remaining.Count == 0)
                {
                    return (0, false, wMass, wSum); // весь узел изъят
                }

                if (remaining.Count == 1)
                {
                    // Осталась одна часть — уровень схлопывается, она поднимается как есть.
                    return (remaining[0].Id, remaining[0].Complex, wMass, wSum);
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
                    InsertTx(conn, tx, TblRecords,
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
                var remainWork = 0d;
                foreach (var rem in remaining)
                {
                    remainWork += ReadWorkTime(conn, tx, rem.Id);
                }

                // Собран соединением → у него есть своё соединение, «Наследует» не нужен.
                var newId = InsertTx(conn, tx, TblObjects,
                    ("Субъект", OleDbType.Integer, subj),
                    ("Объект", OleDbType.Integer, storedObjRef),
                    ("Дата создания", OleDbType.DBTimeStamp, opTime),
                    ("Количество", OleDbType.Integer, 1),
                    ("Масса", OleDbType.Double, RoundMass(newMass)),
                    ("Сумма", OleDbType.Currency, newSum),
                    (WorkTimeRule.Column, OleDbType.Double, WorkTimeRule.Round(remainWork) ?? 0d),
                    ("Составной", OleDbType.Boolean, true),
                    ("Сложный", OleDbType.Boolean, newComplex),
                    ("Плановый", OleDbType.Boolean, isPlanned));
                InsertTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, reIncome), ("Объект", OleDbType.Integer, newId));

                return (newId, newComplex, wMass, wSum);
            }

            step = "разборка";
            var top = Rebuild(sourceId, sourceId, srcMass, srcSum, srcObjRef, targets);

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
                InsertTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, expensePhaseId), ("Объект", OleDbType.Integer, w.LiveId));
                SetDeparted(conn, tx, TblObjects, w.LiveId, opTime);

                var name = string.IsNullOrWhiteSpace(w.Name) ? "объект" : w.Name.Trim();
                var newRef = EnsureCatalogRef(conn, tx, name);

                var wId = InsertTx(conn, tx, TblObjects,
                    ("Субъект", OleDbType.Integer, subj),
                    ("Объект", OleDbType.Integer, newRef),
                    ("Дата создания", OleDbType.DBTimeStamp, opTime),
                    // РОВНО ОДНО ИЗМЕРЕНИЕ — но только у ЭЛЕМЕНТАРНОГО объекта. Единицу
                    // подставляем лишь тому, у кого нет ни массы, ни номинала: весовая часть,
                    // получив единицу, выходила из разборки с двумя заполненными полями —
                    // показывалась штучной и не соединялась с прежней своей кучей («другое
                    // числовое поле»). Та же правка сделана в «Разложить» (раунд 27).
                    //
                    // СОСТАВНАЯ часть — исключение и по правилу Системы: она «одна штука с
                    // массой» (так её пишет и «Собрать», и пересборка остатка ниже), поэтому
                    // количество у неё сохраняется.
                    ("Количество", OleDbType.Integer,
                        w.Composite
                            ? (w.Qty <= 0 ? 1 : w.Qty)
                            : (w.Mass > 0d || w.Sum > 0m ? 0 : (w.Qty <= 0 ? 1 : w.Qty))),
                    ("Масса", OleDbType.Double, RoundMass(w.Mass)),
                    ("Сумма", OleDbType.Currency, w.Sum),
                    // Изъятая часть уносит СВОЮ долю труда — ту, что досталась ей при
                    // разделении уровня (см. выше), — и свою долю труда, вложенного в самой
                    // разборке.
                    (WorkTimeRule.Column, OleDbType.Double,
                        WorkTimeRule.Round(ReadWorkTime(conn, tx, w.LiveId) + addedShares[wIdx]) ?? 0d),
                    ("Составной", OleDbType.Boolean, w.Composite),
                    ("Сложный", OleDbType.Boolean, w.Complex),
                    ("Плановый", OleDbType.Boolean, isPlanned),
                    ("Наследует", OleDbType.Integer, w.Inherits));
                InsertTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, incomePhaseId), ("Объект", OleDbType.Integer, wId));
                finalWithdrawn.Add(wId);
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
                    var (objRef, qty, mass, sum) = ReadObjectNumbers(conn, tx, id);
                    MergeIdentical(conn, tx, subj, blockId, regDate, id, objRef, opTime,
                        qty, mass, sum, isFuture: isPlanned, excludeSameDate: true);
                }
            }

            // Кто ушёл в операцию целиком — тот больше не резерв: вторую половину
            // освобождаем здесь же (решение пользователя, 12.09.2026, п. 11 ТЗ).
            ReleaseLostReservesOfBlock(conn, tx, blockId, opTime);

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
}
