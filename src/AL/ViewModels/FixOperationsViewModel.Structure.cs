using AL.Data;

namespace AL.ViewModels;

public sealed partial class FixOperationsViewModel
{
    private bool? TryOpenActualizationCorrection(int operationId)
    {
        if (Repo.GetTemplateSample(operationId) is not { Operations.Count: 1, Sources.Count: > 0 } sample
            || Repo.GetOperationMoments(operationId).Moment is not { } moment
            || AppState.CurrentSubjectId is not int subject)
        {
            return null;
        }

        var negative = sample.Sources.Where(s => s.Origin.SubjectId == subject && s.Origin.Planned
            && s.Origin.Amounts.AnyNegative).ToArray();
        if (negative.Length == 1)
        {
            var plan = negative[0];
            var fact = sample.Sources.Where(s => !s.Origin.Planned && s.Origin.SubjectId == subject
                && s.Origin.NameRef == plan.Origin.NameRef).ToArray();
            if (fact.Length == 1 && Repo.GetObjectsInfo(new[] { plan.Origin.Id }).FirstOrDefault() is { } info)
            {
                var measure = Measures.All.First(m => plan.Origin.Amounts.Value(m) < 0m);
                var taken = fact[0].Taken.Value(measure);
                if (taken > 0m)
                {
                    var preview = new NegativePlanPreview(plan.Origin.Id, plan.Origin.Name, measure.Code,
                        null, null, null, info.Composite, info.Complex, true, fact[0].Origin.Id, null, null, null,
                        plan.Origin.Amounts.Negate(), fact[0].Origin.Amounts);
                    var correction = ActualizeDeleteViewModel.CreateCorrection(Repo, Dialog, _shell, preview,
                        sample, moment, taken, subject);
                    return _shell.ShowModal(correction) == true;
                }
            }
        }

        var positive = sample.Sources.Where(s => s.Origin.SubjectId == subject && s.Origin.Planned
            && !s.Origin.Amounts.AnyNegative).ToArray();
        if (positive.Length == 0 || sample.Sources.Any(s => s.Origin.SubjectId == subject && !positive.Contains(s)))
        {
            return null;
        }

        ActualizeOperationViewModel editor;
        using (Repo.ReadMemo())
        {
            editor = new ActualizeOperationViewModel(Repo, AppState, Dialog, _shell,
                positive.Select(s => s.Origin.Id).ToArray()) { CorrectionOperationId = operationId };
            if (!editor.Load())
            {
                return false;
            }

            editor.FillCorrection(sample, moment);
        }

        return _shell.ShowModal(editor) == true;
    }

    private bool? TryOpenWorkCorrection(int operationId)
    {
        if (Repo.GetTemplateSample(operationId) is not { WorkInputs: { } inputs } sample
            || AppState.CurrentSubjectId is not int subject)
        {
            return null;
        }

        var act = DoWorkTemplate.Act(sample) ?? sample.Main;
        DoWorkOperationViewModel editor;
        using (Repo.ReadMemo())
        {
            var toolIds = inputs.Tools.Select(t => t.ToolId).ToArray();
            var toolInfo = Repo.GetObjectsInfo(toolIds).ToDictionary(o => o.Id);
            var money = Repo.GetObjectsInfo(inputs.Payments.Select(p => p.MoneyId).Distinct().ToArray())
                .ToDictionary(o => o.Id);
            if (toolInfo.Count != toolIds.Length || toolInfo.Values.Any(t => t.SubjectId != subject)
                || inputs.Payments.Any(p => !money.TryGetValue(p.MoneyId, out var item) || item.SubjectId != subject))
            {
                return null;
            }

            var people = Repo.SubjectsOfObjects(toolIds);
            var tools = inputs.Tools.Select(t =>
            {
                var person = people.GetValueOrDefault(t.ToolId);
                return new WorkTool(t.ToolId, toolInfo[t.ToolId].Name, person != 0,
                    person != 0 ? person : null, null, t.ReserveUntil, false);
            }).ToArray();
            var payments = inputs.Payments.Select(p => new WorkPaymentDraft(p.WorkerId,
                tools.FirstOrDefault(t => t.WorkerId == p.WorkerId)?.Id ?? 0, p.MoneyId, money[p.MoneyId].Name,
                p.Amount)).ToArray();
            editor = new DoWorkOperationViewModel(Repo, Dialog, _shell, subject, tools, inputs.Targets, payments)
            {
                CorrectionOperationId = act.Id
            };
            if (!editor.Load())
            {
                return false;
            }

            var payouts = sample.Operations.Where(o => o.Id != act.Id && o.Number == AL.Services.OperationVerbs.Transfer)
                .Select(o => o.Id);
            editor.FillCorrection(sample with { Operations = new[] { act } }, inputs.OperationTime,
                inputs.Tools.Sum(t => t.Work), payouts.ToArray());
        }

        return _shell.ShowModal(editor) == true;
    }

    private bool? TryOpenStructureCorrection(int operationId, int action)
    {
        if (Repo.GetTemplateSample(operationId) is not { Operations.Count: 1, Sources: [var source] } sample
            || Repo.GetOperationMoments(operationId).Moment is not { } moment
            || AppState.CurrentSubjectId is not int subject || source.Origin.SubjectId != subject
            || source.Origin.CounterpartyId != 0 || source.Origin.Amounts.AnyNegative)
        {
            return null;
        }

        object? editor;
        using (Repo.ReadMemo())
        {
            editor = action switch
            {
                5 => PrepareDisassembly(sample, source.Origin.Id, moment, subject),
                8 => PrepareDecomposition(sample, source.Origin.Id, moment, subject),
                _ => PrepareMelting(sample, source.Origin.Id, moment, subject, action == 6)
            };
        }

        return editor is null ? null : _shell.ShowModal(editor) == true;
    }

    private RemeltOperationViewModel? PrepareMelting(TemplateSample sample, int sourceId, DateTime moment, int subject,
        bool meltUnits)
    {
        var editor = new RemeltOperationViewModel(Repo, AppState, Dialog, _shell, sourceId, meltUnits)
        {
            CorrectionOperationId = sample.Main.Id,
            CorrectionInitiator = subject
        };
        if (!editor.Load())
        {
            return null;
        }

        editor.FillCorrection(sample, moment);
        return editor;
    }

    private DecomposeOperationViewModel? PrepareDecomposition(TemplateSample sample, int sourceId, DateTime moment, int subject)
    {
        var composition = Repo.GetMaterialComposition(sourceId, singleUnit: false);
        var inputs = composition.Parts.Select(part => new DecomposePartInput(part.ObjectRef, part.Name, part.Mass, null,
            Chosen: sample.Main.Income.Any(item => item.InheritedId is int inherited
                ? inherited == part.SourceId
                : item.Name.Equals(part.Name, StringComparison.CurrentCultureIgnoreCase)),
            Quantity: part.Quantity, SourceId: part.SourceId)).ToList();
        if (inputs.All(p => !p.Chosen))
        {
            return null;
        }

        var editor = new DecomposeOperationViewModel(Repo, AppState, Dialog, _shell, sourceId, inputs)
        {
            CorrectionOperationId = sample.Main.Id,
            CorrectionInitiator = subject
        };
        if (!editor.Load())
        {
            return null;
        }

        editor.FillCorrection(sample, moment);
        return editor;
    }

    private DisassembleOperationViewModel? PrepareDisassembly(TemplateSample sample, int sourceId, DateTime moment, int subject)
    {
        if (Repo.GetComposition(sourceId, 0, false) is not { } root)
        {
            return null;
        }

        var parts = new List<(ComplectRow Row, IReadOnlyList<int> Path)>();
        foreach (var item in sample.Main.Income.Where(i => i.InheritedId.HasValue))
        {
            var id = item.InheritedId!.Value;
            var path = new List<int>();
            if (Find(root, id) is not { } part || !DisassemblePartsViewModel.FindPath(root, id, path) || path.Count == 0
                || parts.Any(p => p.Path.SequenceEqual(path)))
            {
                return null;
            }

            parts.Add((new ComplectRow(part), path));
        }

        if (parts.Count == 0)
        {
            return null;
        }

        var editor = new DisassembleOperationViewModel(Repo, Dialog, _shell, root, parts)
        {
            CorrectionOperationId = sample.Main.Id,
            CorrectionInitiator = subject
        };
        if (!editor.Load())
        {
            return null;
        }

        editor.FillCorrection(sample, moment);
        return editor;
    }

    private static ObjectHistoryItem? Find(ObjectHistoryItem node, int id)
    {
        if (node.ObjectId == id)
        {
            return node;
        }

        foreach (var child in node.Children)
        {
            if (Find(child, id) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
