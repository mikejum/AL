using AL.Data;

namespace AL.ViewModels;

/// <summary>
/// Повтор шаблона (22.10.2026): «Передать», отдаваемое «Обменять» и «Дать в долг» – взятое в «Было»; свойства своей стороны – первая
/// операция образца, стороны получения (у «Дать в долг» – возврат со сроком) – вторая; моменты, «Работа выполнена».
/// </summary>
public partial class ExchangeOperationViewModel : ITemplateTarget
{
    internal int? CorrectionOperationId { get; init; }
    public bool SavesTemplate => !CorrectionOperationId.HasValue;
    private (DateTime? Moment, double Work, MergePartInput[] Parts)? _originalTransfer;

    internal void FillCorrection(TemplateSample sample, DateTime moment)
    {
        var time = Fields.First(f => f.Name == FOpTime);
        time.Value = moment.ToString(DateFormat, System.Globalization.CultureInfo.CurrentCulture);
        ApplyTemplate(LatestOperationEdit.AtOriginalMoment(sample));
        TryReadLabour(out var work);
        _originalTransfer = (time.DateValue, work, BeforeRows.Select(TransferPart).ToArray());
        OpenOnAfterTab();
    }

    private static MergePartInput TransferPart(MergePartRowViewModel row)
        => MergePartInput.Of(row.ObjectId, row.IsWhole, row.Taken, row.NewName);

    internal bool TransferInputsUnchanged(ExchangeSideInput side, double work, IReadOnlyList<MergePartInput> parts)
        => _originalTransfer is { } initial && initial.Moment == side.OperationTime
            && initial.Work == work && initial.Parts.SequenceEqual(parts);

    /// <summary>По шаблону – на «Станет» (решение пользователя, 23.10.2026).</summary>
    public void OpenOnAfterTab() => ActiveTab = DeferWrite ? 0 : 1;

    public void ApplyTemplate(TemplateMatch match)
    {
        var sample = match.Sample;
        var ops = sample.Operations;
        var deferredExchange = DeferWrite && sample.Action == 12;
        TemplateReplay.FillProperties(Fields.Concat(GiveExpenseFields).Concat(GiveIncomeFields).ToList(), sample, ops[0],
            deferredExchange ? null : Labour, FOpTime, DateFormat,
            copyComment: sample.Action != OperationAction.Receive);
        if (deferredExchange && sample.GivenLabourHours > 0d)
        {
            TemplateReplay.SetHours(Labour.Field, sample.GivenLabourHours);
        }
        if (ops.Count > 1)
        {
            TemplateReplay.FillProperties(CounterpartyFields.Concat(TakeExpenseFields).Concat(TakeIncomeFields).ToList(), sample, ops[1],
                null, FOpTime, DateFormat);
        }
        else if (sample.LatestOffset is { } back && back != ops[0].FutureOffset)
        {
            // «Дать в долг»: возврат пишет служебная операция – её срок.
            TemplateReplay.SetMoment(CounterpartyFields, back, FOpTime, DateFormat);
        }

        foreach (var row in BeforeRows)
        {
            if (match.TakenOf(row.ObjectId) is { } taken)
            {
                TemplateReplay.SetTaken(row, taken);
            }
        }
    }
}
