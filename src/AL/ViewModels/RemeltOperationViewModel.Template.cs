using AL.Data;

namespace AL.ViewModels;

/// <summary>Повтор шаблона (22.10.2026): «Расплавить» – название и величина итога образца, свойства и момент.</summary>
public sealed partial class RemeltOperationViewModel : ITemplateTarget
{
    internal int? CorrectionOperationId { get; init; }
    internal int? CorrectionInitiator { get; init; }
    public bool SavesTemplate => !CorrectionOperationId.HasValue;
    private LatestOperationEdit? _originalInputs;

    internal void FillCorrection(TemplateSample sample, DateTime moment)
    {
        var time = FieldNamed(FOpTime)!;
        time.Value = moment.ToString(DateFormat, System.Globalization.CultureInfo.CurrentCulture);
        ApplyTemplate(LatestOperationEdit.AtOriginalMoment(sample));
        Labour.TryRead(out var work, out _);
        _originalInputs = new LatestOperationEdit(time.DateValue, work, CorrectionInputs());
        OpenOnAfterTab();
    }

    private IEnumerable<FieldEntry> CorrectionInputs()
        => AfterRows.SelectMany(r => r.FormFields.Concat(r.CatalogProps));

    /// <summary>По шаблону – на «Станет» (решение пользователя, 23.10.2026).</summary>
    public void OpenOnAfterTab() => ActiveTab = 1;

    public void ApplyTemplate(TemplateMatch match)
    {
        var main = match.Sample.Main;
        TemplateReplay.FillProperties(Fields, match.Sample, main, Labour, FOpTime, DateFormat);
        if (AfterRows.Count > 0 && (match.Sample.Sources.FirstOrDefault()?.Result ?? main.Income.FirstOrDefault()) is { } result)
        {
            TemplateReplay.FillAfter(AfterRows[0], result, _ => false, null);
        }
    }
}
