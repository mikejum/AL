using AL.Data;
using AL.Services;

namespace AL.ViewModels;

internal sealed class LatestOperationEdit
{
    private readonly DateTime? _moment;
    private readonly double _work;
    private readonly FieldState[] _inputs;

    public LatestOperationEdit(DateTime? moment, double work, IEnumerable<FieldEntry> inputs)
    {
        _moment = moment;
        _work = work;
        _inputs = Capture(inputs).ToArray();
    }

    public bool IsTextOnly(DateTime moment, double work, IEnumerable<FieldEntry> inputs)
        => _moment == moment && _work == work && _inputs.SequenceEqual(Capture(inputs));

    private static IEnumerable<FieldState> Capture(IEnumerable<FieldEntry> fields)
        => fields.Where(f => !f.IsReadOnly)
            .Select(f => new FieldState(f.Name, f.Value.Trim(), f.SelectedUnit?.Path, f.IconValue));

    private sealed record FieldState(string Name, string Value, string? Unit, object? Icon);

    public static TemplateMatch AtOriginalMoment(TemplateSample sample)
        => new(sample with { Operations = new[] { sample.Main with { FutureOffset = null } } },
            sample.Sources.Select(s => (s, s.Origin.Id)).ToArray());

    public static bool TrySaveText(IReferenceRepository repo, IDialogService dialog, int operationId, string comment,
        IEnumerable<FieldEntry> fields, Func<string, IReadOnlyList<PhaseValueData>> collect, int? initiator,
        string incomeGroup = "phaseIncome")
    {
        try
        {
            SaveText(repo, operationId, comment, fields, collect, initiator, incomeGroup);
            return true;
        }
        catch (Exception ex)
        {
            dialog.ShowError($"Не удалось записать исправление. {ex.Message}");
            return false;
        }
    }

    public static void SaveText(IReferenceRepository repo, int operationId, string comment,
        IEnumerable<FieldEntry> fields, Func<string, IReadOnlyList<PhaseValueData>> collect, int? initiator,
        string incomeGroup = "phaseIncome")
    {
        var update = ReadText(repo, operationId, comment, fields, collect, incomeGroup);
        repo.CorrectOperation(operationId, comment, update.Values, update.Phases, null,
            Array.Empty<PhaseValueData>(), initiatorSubjectId: initiator);
    }

    public static OperationTextCorrection ReadText(IReferenceRepository repo, int operationId, string comment,
        IEnumerable<FieldEntry> fields, Func<string, IReadOnlyList<PhaseValueData>> collect, string incomeGroup = "phaseIncome")
    {
        var original = repo.GetOperationCorrection(operationId);
        var phases = original.Phases.Select(p =>
        {
            var group = p.IsExpense ? "phaseExpense" : incomeGroup;
            var editable = fields.Where(f => f.FieldGroup == group && f.SourceFieldId.HasValue)
                .Select(f => f.SourceFieldId!.Value).ToHashSet();
            var values = collect(group).Concat(p.Values.Where(v => !editable.Contains(v.Key))
                .Select(v => new PhaseValueData(v.Key, v.Value))).ToList();
            return new PhaseCorrection(p.PhaseId, values);
        }).ToList();
        return new OperationTextCorrection(operationId, comment, collect("operation"), phases);
    }
}
