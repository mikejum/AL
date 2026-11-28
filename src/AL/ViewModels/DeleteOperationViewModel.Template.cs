using AL.Data;

namespace AL.ViewModels;

/// <summary>Повтор шаблона (22.10.2026): «Удалить» и «Потребить» – свойства и момент образца, затем взятое в «Было».</summary>
public partial class DeleteOperationViewModel : ITemplateTarget
{
    internal int? CorrectionOperationId { get; init; }
    internal int? CorrectionInitiator { get; init; }
    private (DateTime? Moment, double Work, MergePartInput[] Parts)? _originalInputs;
    private int[] _correctionOperations = Array.Empty<int>();
    private bool _plannedDepartureCorrection;
    private decimal? _originalPlanCancellation;

    internal void FillCorrection(TemplateSample sample, DateTime moment)
    {
        Field(FOpTime)!.Value = moment.ToString(DateFormat, System.Globalization.CultureInfo.CurrentCulture);
        ApplyTemplate(new TemplateMatch(sample with
        {
            Operations = new[] { sample.Main with { FutureOffset = null } }
        }, sample.Sources.Select(s => (s, s.Origin.Id)).ToArray()));
        var work = 0d;
        if (LabourApplies)
        {
            Labour.TryRead(out work, out _);
        }

        _originalInputs = (Field(FOpTime)!.DateValue, work, BeforeRows.Select(PartOf).ToArray());
        _correctionOperations = sample.Operations.Select(o => o.Id).ToArray();
        _plannedDepartureCorrection = sample.Action is 14 or Consumption.Action && sample.Main.SelectedSources is not null;
        if (sample.Action == 14 && BeforeRows is [var row] && row.NegativeMode)
        {
            _originalPlanCancellation = row.CancelMagnitude;
            _plannedDepartureCorrection = sample.Main.Income.Count > 0;
            Field(FOpTime)!.IsReadOnly = true;
        }
    }

    private bool IsTextOnly(DateTime moment, double work, IReadOnlyList<MergePartInput> parts)
        => _originalInputs is { } original && original.Moment == moment && original.Work == work
            && original.Parts.SequenceEqual(parts);

    public void ApplyTemplate(TemplateMatch match)
    {
        // Сперва момент: будущим моментом знак и запирание чисел меняются (UpdatePlannedSign).
        TemplateReplay.FillProperties(Fields, match.Sample, match.Sample.Main, Labour, FOpTime, DateFormat);
        foreach (var row in BeforeRows)
        {
            if (match.TakenOf(row.ObjectId) is { } taken)
            {
                TemplateReplay.SetTaken(row, taken);
            }

            if (!row.NameField.IsReadOnly && match.SourceOf(row.ObjectId)?.SelectedName is { } name)
            {
                row.NameField.Value = name;
            }
        }
    }
}
