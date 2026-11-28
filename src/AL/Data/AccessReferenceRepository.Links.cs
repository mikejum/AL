
namespace AL.Data;

/// <summary>
/// КЛАССИФИКАТОР СВЯЗЕЙ (модель «Трассировки», решение пользователя 12.10.2026): у объекта – его предки, ТИП связи с каждым
/// и доля w. Единственное место, где номера операций переводятся в смысл; отчёты и операции будут спрашивать его, а не
/// читать фазы сами. Пока им никто не пользуется – поведение Системы не меняется (шаг 1 плана); прежние обходы
/// («История», «Составные части», «Вещественный состав», «Поставщики», поиск сборки) сверяются с ним тестами.
///
/// Порядок правил:
///   1) операции-создателя нет – граница; «Добавить» (1) – граница «добавлен»; «Отменить» (17) – граница «разрыв»;
///   2) «Разобрать» (5) с «Наследует» – прежнее «я» (Т7), доля – по мере названия (из кучи – по штукам);
///      «Разложить» (8) – извлечение (Т8) из разложенного, доля – по массе;
///   3) «Разрезать» (3) составного – кусок составного (Т3), и при известных партиях: что внутри куска, не выводится;
///   4) часть СМЕШАННОЙ кучи (3, 4) с партиями «Фифо» – штуки по партиям (Т4): какие именно штуки взяты, говорит метод
///      выбытия (решение пользователя, 10.09.2026); часть однородной кучи – доля непосредственного целого; будущее
///      «Удалить»/«Потребить» – граница «заведён планом»;
///   5) прочее – по фазам операции, тем же сопоставлением, что и дерево (RelatedByOperation: построчно у 9, 15, сделок, 5).
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <inheritdoc />
    public ObjectLinks GetObjectLinks(int objectId)
    {
        using var memo = ReadMemo();   // только чтение: строки объектов и справочное – раз
        using var conn = OpenConnection();
        return ObjectLinksOf(conn, objectId);
    }

    // Связи узла – раз за область чтения (19.10.2026): предварительный проход «Трассировки», обход и проверка потомков спрашивали их заново.
    private ObjectLinks ObjectLinksOf(OleDbConnection conn, int objectId)
        => ScopeRead("links", objectId.ToString(), null, () => ObjectLinksCore(conn, objectId));

    private ObjectLinks ObjectLinksCore(OleDbConnection conn, int objectId)
    {
        var created = FindPhaseOperation(conn, objectId, expense: false);
        var number = created.Number;
        var service = created.Creation == 1;
        ObjectLinks Result(IReadOnlyList<ObjectLink> links, LinkBoundary boundary = LinkBoundary.None, int sender = 0)
            => new(objectId, created.OperationId, number, service, links, boundary, sender);
        ObjectLinks Boundary(LinkBoundary why, int sender = 0) => Result(Array.Empty<ObjectLink>(), why, sender);

        if (created.OperationId == 0 || ReadHistoryObject(conn, objectId) is not { } info)
        {
            return Boundary(LinkBoundary.NoOperation);
        }

        // 1) Начала и разрывы.
        if (number == 1)
        {
            return Boundary(LinkBoundary.Added);
        }

        if (SeveringOperations.Contains(number))
        {
            return Boundary(LinkBoundary.Undone);
        }

        var expense = PhaseObjects(conn, created.OperationId, expense: true).Where(s => s != objectId).ToList();

        // 2) «Наследует»: разборка – прежнее «я»; разложение – вещество из разложенного.
        var inherits = ReadInherits(conn, objectId);
        if (number == 5 && inherits is int previous)
        {
            return Result(new[]
            {
                new ObjectLink(previous, LinkKind.PreviousSelf, ShareInSource(conn, objectId, previous, division: true)),
            });
        }

        if (number == 8)
        {
            var mass = ReadMass(conn, objectId);
            var links = expense.Select(s =>
            {
                var whole = ReadMass(conn, s);
                double? w = whole > 1e-9 && !double.IsNaN(mass) ? Math.Abs(mass) / whole : null;
                return new ObjectLink(s, LinkKind.Extraction, w, inherits is int leaf ? $"вещество листа {leaf}" : string.Empty);
            }).ToList();
            return links.Count > 0 ? Result(links) : Boundary(LinkBoundary.NoOperation);
        }

        // 3) Кусок составного – состав утерян (решение пользователя, 18.09.2026), и при партиях тоже. ДОЛЯ – ПО МАССЕ (решение
        // пользователя, 12.10.2026): по штукам обломок стола – «1 из 1»; массы нет у куска либо у целого – «?».
        if (number == 3 && expense.Count == 1 && ReadHistoryObject(conn, expense[0])?.Composite == true)
        {
            var pieceMass = ReadMass(conn, objectId);
            var wholeMass = ReadMass(conn, expense[0]);
            double? w = wholeMass > 1e-9 && pieceMass > 1e-9 ? pieceMass / wholeMass : null;
            return Result(new[] { new ObjectLink(expense[0], LinkKind.CompositePiece, w, "доля по массе") });
        }

        // 4) Часть СМЕШАННОЙ кучи (сложенной авто-соединением из разных штук) – штуки по партиям: какие именно взяты, говорит
        // метод выбытия. Часть однородной кучи – обычная доля непосредственного целого (ниже): партии увели бы её мимо
        // промежуточных версий прямо к первому «Добавить» (сверка, тест 241). Само соединение (20) – прямые слагаемые.
        if (number is 3 or 4 && expense.Count == 1 && IsMixedHeap(conn, expense[0])
            && LotOriginsOf(conn, objectId) is { Count: > 0 } lots)
        {
            return Result(lots
                .Select(l => new ObjectLink(l.Origin, LinkKind.HeapTerm, LotShareOf(conn, objectId, l.Origin), "по партиям"))
                .ToList());
        }

        // Плановый объект, заведённый самим планом выбытия (будущее «Удалить», «Потребить»): предка-вещи у него нет.
        if (number is 14 or Consumption.Operation)
        {
            return Boundary(LinkBoundary.PlanCreated);
        }

        // 5) По фазам.
        var related = RelatedByOperation(conn, objectId, info.ObjRef, created.OperationId, number, forward: false)
            .Where(s => s != objectId).ToList();

        switch (number)
        {
            case 9 or 15 or OperationLabor.Operation:   // «Начислить труд» (34) – тоже построчно (15.10.2026)
                return related.Count > 0
                    ? Result(related.Select(s => new ObjectLink(s, LinkKind.Continuation, 1d)).ToList())
                    : Boundary(LinkBoundary.NoOperation);

            case 2:
                return Result(expense.Select(s => new ObjectLink(s, LinkKind.Assembly, 1d)).ToList());

            case 6 or 7:
            {
                // ПЛАВКА – ВЕЩЕСТВО РАСПРЕДЕЛЕНО РАВНОМЕРНО, ДОЛЯ ПРОПОРЦИОНАЛЬНАЯ ВЕЗДЕ (решения пользователя, 17.09.2026 и
                // 12.10.2026): у всех источников одна доля w = величина итога ÷ сумма величин источников в том же измерителе.
                // Один источник – он весь в итоге (w = 1).
                // Единственный результат содержит источники целиком, даже при смене измерителя.
                var singleResult = PhaseObjects(conn, created.OperationId, expense: false).Count == 1;
                var w = expense.Count > 1 && !singleResult
                    ? MeltShare(conn, info.Values, info.EditDate, expense, info.ObjRef) : 1d;
                return Result(expense.Select(s => new ObjectLink(s, LinkKind.Melt, w, "пропорционально")).ToList());
            }

            case 3 or 4:
                return expense.Count == 1
                    ? Result(new[] { new ObjectLink(expense[0], LinkKind.Share, ShareInSource(conn, objectId, expense[0], division: true)) })
                    : Result(expense.Select(s => new ObjectLink(s, LinkKind.Unknown, null, "несколько источников деления")).ToList());

            case 20:
                return Result(expense.Select(s => new ObjectLink(s, LinkKind.HeapTerm, 1d)).ToList());

            case 10:
            {
                // Остаток плана либо факта того же субъекта – тот же объект; иначе факт исполнил план.
                if (related.Count > 0)
                {
                    return Result(related.Select(s => new ObjectLink(s, LinkKind.Continuation, 1d, "остаток актуализации")).ToList());
                }

                var plans = expense.Where(s => ReadHistoryObject(conn, s) is { } p && p.Planned && !info.Planned
                                               && p.ObjRef == info.ObjRef).ToList();
                return plans.Count > 0
                    ? Result(plans.Select(s => new ObjectLink(s, LinkKind.PlanFulfilment, ShareInSource(conn, objectId, s, division: true))).ToList())
                    : Boundary(LinkBoundary.NoOperation);
            }
        }

        // СДЕЛКИ: между своими – тот же объект (решение пользователя, 12.10.2026); от чужого (и работника) – граница.
        if (AL.Services.OperationVerbs.IsTransfer(number))
        {
            var self = ReadSubjectOf(conn, objectId);
            if (related.Count == 1 && IsOwnSubjectTx(conn, null, self)
                && IsOwnSubjectTx(conn, null, ReadSubjectOf(conn, related[0])))
            {
                return Result(new[] { new ObjectLink(related[0], LinkKind.Continuation, 1d, "передача между своими") });
            }

            return Boundary(LinkBoundary.Received, SenderOf(conn, objectId));
        }

        // Не узнали – отдаём, что нашли по фазам, с пометкой: так находятся операции, которых классификатор не знает.
        return related.Count > 0
            ? Result(related.Select(s => new ObjectLink(s, LinkKind.Unknown, null, $"операция {number}")).ToList())
            : Boundary(LinkBoundary.NoOperation);
    }

    /// <summary>
    /// ДОЛЯ ИСТОЧНИКА ПЛАВКИ (решения пользователя, 17.09.2026 и 12.10.2026: «пропорционально везде»): величина итога ÷ сумма
    /// величин источников в измерителе итога X. Источник без X – собственная величина × коэффициент в X на момент плавки
    /// (исторический либо современный – параметр «Считать коэффициенты перевода», как в отчётах). Величина итога или
    /// коэффициент хотя бы одного источника не известны – null («?»).
    /// </summary>
    private double? MeltShare(OleDbConnection conn, Amounts result, DateTime moment, IReadOnlyList<int> sources, int resultRef)
    {
        if (MeasureConversion.ResultMeasure(result) is not { IsMoney: false } x || result.Value(x) == 0m)
        {
            return null;
        }

        Dictionary<int, FactorValues>? factors = null;
        Dictionary<(int Source, int Result), double>? pairs = null;
        var at = AL.Services.UserSettings.Current.FactorAtPeriodEnd ? moment : AL.Services.AppClock.Now;
        var total = 0d;
        foreach (var s in sources)
        {
            if (ReadHistoryObject(conn, s) is not { } row)
            {
                return null;
            }

            if (row.Values.Value(x) != 0m)
            {
                total += Math.Abs((double)row.Values.Value(x));
                continue;
            }

            if (MeasureOfObjectTx(conn, null, row.ObjRef, row.Values) is not { IsMoney: false } own || own == x)
            {
                return null;
            }

            // С количеством – коэффициент ПАРЫ «источник → итог» (13.10.2026), иначе – названия источника.
            double? to;
            if (Factors.Between(own, x) is not null)
            {
                factors ??= LoadFactorContext(conn, at);
                to = factors.TryGetValue(row.ObjRef, out var f) ? f.To(own, x) : null;
            }
            else
            {
                pairs ??= LoadPairFactorContext(conn, at);
                to = pairs.TryGetValue((row.ObjRef, resultRef), out var pf) ? pf : null;
            }

            if (to is not double toValue || toValue <= 0d)
            {
                return null;
            }

            total += Math.Abs((double)row.Values.Value(own)) * toValue;
        }

        return total > 1e-12 ? Math.Abs((double)result.Value(x)) / total : null;
    }

    /// <summary>
    /// Куча СМЕШАННАЯ: сложена авто-соединением (20) либо её партии восходят к разным истокам. Только у такой кучи партии
    /// говорят больше, чем доля: какие именно штуки взяты.
    /// </summary>
    private bool IsMixedHeap(OleDbConnection conn, int heapId)
        => FindPhaseOperation(conn, heapId, expense: false).Number == 20
           || LotOriginsOf(conn, heapId).Select(l => l.Origin).Distinct().Count() > 1;

    /// <summary>Отправитель из приходной фазы объекта (поле «Отправители»; 0 – не записан).</summary>
    private int SenderOf(OleDbConnection conn, int objectId)
    {
        var field = GetDealPartyFieldIds().Senders;
        return field > 0
               && ReadPhaseValue(conn, ReadIncomePhase(conn, objectId), field) is { } key
               && int.TryParse(key.Trim(), out var id)
            ? id
            : 0;
    }
}
