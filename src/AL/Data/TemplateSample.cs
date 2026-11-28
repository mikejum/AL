namespace AL.Data;

/// <summary>
/// ОБРАЗЕЦ ШАБЛОНА (решения пользователя, 22.10.2026; см. <see cref="OperationTemplates"/>): записанный блок операции-образца, прочитанный
/// для повтора. Исходные – объекты, бывшие ДО блока и израсходованные им (сквозь служебные изъятия части), с ВЗЯТОЙ величиной: прежняя
/// величина минус куски, оставшиеся от них в блоке неизрасходованными. Итоги – приход пользовательских операций блока.
/// </summary>
public sealed record TemplateSample(
    int BlockId,
    int Action,
    DateTime Registered,
    // Момент операции минус момент регистрации (будущим моментом); null – текущим.
    TimeSpan? FutureOffset,
    IReadOnlyList<TemplateSampleOperation> Operations,
    IReadOnlyList<TemplateSource> Sources,
    // «Работа выполнена»: часы, начисленные в блоке «своему» субъекту (Ов объекта-субъекта в служебных актах 34).
    double LabourHours,
    // Наибольший срок от регистрации среди ВСЕХ операций блока (у «Дать/Взять в долг» возврат пишет служебная операция).
    TimeSpan? LatestOffset = null,
    double GivenLabourHours = 0d,
    bool ExchangeReceiptFirst = false,
    WorkCorrectionInputs? WorkInputs = null)
{
    // Основная (первая) пользовательская операция.
    public TemplateSampleOperation Main => Operations[0];

    /// <summary>Величины остатка, которые окно деления рассчитывает из текущего исходного объекта.</summary>
    internal (int PartId, IReadOnlyList<Measure> Measures)? SplitRemainder
    {
        get
        {
            if (Action is not (3 or 4) || Sources.Count != 1 || Main.Income.Count < 2)
            {
                return null;
            }

            var origin = Sources[0].Origin;
            if (Action == 4 && origin.Amounts.Value(Measures.Qty) > 0m)
            {
                return (Main.Income[^1].Id, new[] { Measures.Qty });
            }

            if (origin.Composite || Main.Income.Any(o => o.Amounts.Value(Measures.Qty) > 0m))
            {
                return null;
            }

            var matching = Main.Income.Where(o => o.NameRef == origin.NameRef).ToList();
            var remainder = matching.Count == 1 ? matching[0] : Main.Income[^1];
            var divisible = Measures.Conserved.Where(m => origin.Amounts.Value(m) > 0m).ToList();
            if (divisible.Count == 0 && origin.Amounts.Value(Measures.Sum) > 0m)
            {
                divisible.Add(Measures.Sum);
            }

            var conserved = divisible.Where(m => remainder.Amounts.Value(m) > 0m
                && Math.Abs(Main.Income.Sum(o => o.Amounts.Value(m)) - origin.Amounts.Value(m)) < m.Epsilon).ToList();
            return conserved.Count == 0 ? null : (remainder.Id, conserved);
        }
    }

    // Итоги строк исходных (не «полученное»).
    private HashSet<int> ResultIds => Sources.Where(s => s.Result is not null).Select(s => s.Result!.Id).ToHashSet();

    /// <summary>Полученное (сделки, ввод по названиям): положительный приход пользовательских операций, кроме итогов исходных.</summary>
    public IReadOnlyList<TemplateSampleObject> Received
    {
        get
        {
            var results = ResultIds;
            return Operations.SelectMany(o => o.Income).Where(o => !o.Amounts.AnyNegative && !results.Contains(o.Id)).ToList();
        }
    }

    /// <summary>Отдаваемое названиями (плановая передача, одалживание, обмен по названиям): отрицательный плановый приход.</summary>
    public IReadOnlyList<TemplateSampleObject> GivenByName
        => Operations.SelectMany(o => o.Income).Where(o => o.Planned && o.Amounts.AnyNegative).ToList();
}

public sealed record WorkCorrectionInputs(IReadOnlyList<WorkToolInput> Tools, IReadOnlyList<int> Targets,
    IReadOnlyList<WorkPayment> Payments, DateTime OperationTime);

/// <summary>Пользовательская операция образца: номер, комментарий, свойства операции и фаз (ключ – номер поля), объекты фаз.</summary>
public sealed record TemplateSampleOperation(
    int Id,
    int Number,
    string? Comment,
    IReadOnlyDictionary<int, string> OperationValues,
    IReadOnlyDictionary<int, string> ExpenseValues,
    IReadOnlyDictionary<int, string> IncomeValues,
    // Получатели расхода / отправители прихода / потребитель (ключи субъектов; 0 – нет).
    int Receiver,
    int Sender,
    int Consumer,
    IReadOnlyList<TemplateSampleObject> Expense,
    IReadOnlyList<TemplateSampleObject> Income,
    // Момент операции минус момент регистрации (будущим моментом); null – текущим.
    TimeSpan? FutureOffset = null,
    IReadOnlyDictionary<int, int>? ExpenseOrigins = null,
    IReadOnlyList<TemplateSource>? SelectedSources = null);

/// <summary>Объект образца.</summary>
public sealed record TemplateSampleObject(
    int Id,
    string Name,
    int NameRef,
    Amounts Amounts,
    bool Planned,
    int SubjectId,
    int CounterpartyId,
    string Place,
    Labor Labor,
    // «Разобрать»: часть, из которой воссоздан изъятый объект (её название – узел дерева состава); пусто – нет.
    string? InheritedName = null,
    bool Composite = false,
    int? InheritedId = null,
    bool Reserved = false);

/// <summary>Исходный объект образца: каким он был до блока и сколько из него взято.</summary>
public sealed record TemplateSource(TemplateSampleObject Origin, Amounts Taken, TemplateSampleObject? Result = null,
    string? SelectedName = null);

/// <summary>Подбор для повтора: исходный образца → найденный объект (тем же порядком, что <see cref="TemplateSample.Sources"/>).</summary>
public sealed record TemplateMatch(TemplateSample Sample, IReadOnlyList<(TemplateSource Source, int ObjectId)> Pairs)
{
    // Взятое из найденного объекта (null – объект не из подбора).
    public Amounts? TakenOf(int objectId)
        => Pairs.FirstOrDefault(p => p.ObjectId == objectId) is { Source: { } s } ? s.Taken : null;

    // Исходный образца для найденного объекта.
    public TemplateSource? SourceOf(int objectId)
        => Pairs.FirstOrDefault(p => p.ObjectId == objectId).Source;
}
