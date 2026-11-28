using AL.Data;

namespace AL.ViewModels;

/// <summary>
/// Повтор шаблона «Выполнить работу» (22.10.2026). Исходные образца делятся по акту «Начислить труд» (34): у орудия выросло Ов, у предмета –
/// Пв; прочие (деньги выплат) – выплаты. Первое окно – по орудиям; деньги и предметы кладутся в нижние таблицы своих окон выбора, суммы
/// выплат – в окно выплат, «Работа выполнена» и свойства – в окно выполнения.
/// </summary>
public static class DoWorkTemplate
{
    /// <summary>Пользовательский акт труда образца (null – не «Выполнить работу»).</summary>
    public static TemplateSampleOperation? Act(TemplateSample sample)
        => sample.Operations.FirstOrDefault(o => o.Number == OperationLabor.Operation);

    public static bool IsTool(TemplateSource s) => s.Result is { } r && r.Labor.Spent > s.Origin.Labor.Spent;

    public static bool IsTarget(TemplateSource s) => !IsTool(s) && s.Result is { } r && r.Labor.Consumed > s.Origin.Labor.Consumed;

    public static IReadOnlyList<int> Ids(TemplateMatch match, Func<TemplateSource, bool> which)
        => match.Pairs.Where(p => which(p.Source)).Select(p => p.ObjectId).ToList();

    /// <summary>Работа образца одним числом: прирост Ов орудий.</summary>
    public static double Hours(TemplateSample sample)
        => sample.Sources.Where(IsTool).Sum(s => s.Result!.Labor.Spent - s.Origin.Labor.Spent);

}

public sealed partial class WorkTargetsViewModel : ITemplateTarget
{
    public void ApplyTemplate(TemplateMatch match)
    {
        var targets = DoWorkTemplate.Ids(match, DoWorkTemplate.IsTarget);
        if (targets.Count > 0)
        {
            PendingChosen = targets;
        }
    }
}

public sealed partial class DoWorkOperationViewModel : ITemplateTarget
{
    internal int? CorrectionOperationId { get; init; }
    public bool SavesTemplate => !CorrectionOperationId.HasValue;
    private LatestOperationEdit? _originalInputs;
    private IReadOnlyList<int> _correctionPayoutIds = Array.Empty<int>();

    internal void FillCorrection(TemplateSample sample, DateTime moment, double hours, IReadOnlyList<int> payoutIds)
    {
        var time = Field(FOpTime)!;
        time.Value = moment.ToString(DateFormat, System.Globalization.CultureInfo.CurrentCulture);
        ApplyTemplate(LatestOperationEdit.AtOriginalMoment(sample));
        TemplateReplay.SetHours(_labour.Field, hours);
        _labour.TryRead(out var work, out _);
        _originalInputs = new LatestOperationEdit(time.DateValue, work, Array.Empty<FieldEntry>());
        _correctionPayoutIds = payoutIds;
        OpenOnAfterTab();
    }

    private bool SaveWorkText(int original, string comment)
    {
        try
        {
            var updates = new List<OperationTextCorrection>
            {
                LatestOperationEdit.ReadText(_repo, original, comment, Fields, Collect)
            };
            var payoutFields = Fields.Where(f => f.FieldGroup != "phaseIncome").ToList();
            updates.AddRange(_correctionPayoutIds.Select(id => LatestOperationEdit.ReadText(
                _repo, id, comment, payoutFields, group => group == "phaseIncome" ? Array.Empty<PhaseValueData>() : Collect(group))));
            _repo.CorrectOperations(updates, _subjectId);
            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось записать исправление. {ex.Message}");
            return false;
        }
    }

    /// <summary>По шаблону – на «Станет» (решение пользователя, 23.10.2026).</summary>
    public void OpenOnAfterTab() => ActiveTab = 1;

    public void ApplyTemplate(TemplateMatch match)
    {
        var sample = match.Sample;
        TemplateReplay.FillProperties(Fields, sample, DoWorkTemplate.Act(sample) ?? sample.Main, null, FOpTime, DateFormat);
        var hours = DoWorkTemplate.Hours(sample);
        if (hours > 0)
        {
            TemplateReplay.SetHours(_labour.Field, hours);
        }
    }
}
