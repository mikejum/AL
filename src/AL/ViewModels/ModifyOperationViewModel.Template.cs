using AL.Data;

namespace AL.ViewModels;

/// <summary>
/// Повтор шаблона (22.10.2026): «Изменить» и «Переместить» – взятое в «Было»; в «Станет» той же строки – название, величины и место
/// итога образца; свойства и момент.
/// </summary>
public sealed partial class ModifyOperationViewModel : ITemplateTarget
{
    internal int? CorrectionOperationId { get; init; }
    public bool SavesTemplate => !CorrectionOperationId.HasValue;
    private LatestOperationEdit? _originalInputs;

    internal void FillCorrection(TemplateSample sample, DateTime moment)
    {
        FieldNamed(FOpTime)!.Value = moment.ToString(DateFormat, System.Globalization.CultureInfo.CurrentCulture);
        var match = new TemplateMatch(sample with { Operations = new[] { sample.Main with { FutureOffset = null } } },
            sample.Sources.Select(s => (s, s.Origin.Id)).ToArray());
        ApplyTemplate(match);
        var shares = WorkTimeRule.Split(sample.LabourHours, Enumerable.Repeat(1d, BeforeRows.Count).ToList());
        for (var i = 0; i < BeforeRows.Count; i++)
        {
            var result = match.SourceOf(BeforeRows[i].ObjectId)!.Result!;
            var row = AfterRows[i];
            if (!row.CounterpartyField.IsReadOnly)
            {
                row.CounterpartyField.Value = result.CounterpartyId > 0
                    ? _repo.GetSubjectById(result.CounterpartyId)?.Name ?? string.Empty : string.Empty;
            }

            var properties = _catalog.BuildReadOnlyFields(result.Name, result.Id);
            foreach (var field in row.CatalogProps.Where(f => f.IsLinkChoice && !f.IsReadOnly))
            {
                field.Value = properties.FirstOrDefault(f => f.Name == field.Name)?.Value ?? string.Empty;
            }

            if (!row.ConsumedField.IsReadOnly)
            {
                row.ConsumedField.Value = Math.Max(0d, result.Labor.Consumed - shares[i])
                    .ToString(System.Globalization.CultureInfo.CurrentCulture);
            }

            if (!row.SpentField.IsReadOnly)
            {
                row.SpentField.Value = result.Labor.Spent.ToString(System.Globalization.CultureInfo.CurrentCulture);
            }
        }

        Labour.TryRead(out var work, out _);
        _originalInputs = new LatestOperationEdit(FieldNamed(FOpTime)!.DateValue, work, CorrectionInputs());
        OpenOnAfterTab();
    }

    private IEnumerable<FieldEntry> CorrectionInputs()
        => BeforeRows.SelectMany(r => r.FormFields)
            .Concat(AfterRows.SelectMany(r => r.FormFields.Concat(r.CatalogProps)));

    private bool SaveTextCorrection(int operationId)
    {
        try
        {
            LatestOperationEdit.SaveText(_repo, operationId, Get(FComment), Fields, Collect, _appState.CurrentSubjectId);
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
        TemplateReplay.FillProperties(Fields, match.Sample, match.Sample.Main, Labour, FOpTime, DateFormat);
        for (var i = 0; i < BeforeRows.Count; i++)
        {
            var before = BeforeRows[i];
            var source = match.SourceOf(before.ObjectId);
            if (source is null)
            {
                continue;
            }

            TemplateReplay.SetTaken(before, source.Taken);
            if (i < AfterRows.Count && source.Result is { } result)
            {
                TemplateReplay.FillAfter(AfterRows[i], result, _catalog.IsPlaceField,
                    string.IsNullOrEmpty(result.Place) ? _repo.MainStorageName : result.Place);
            }
        }
    }
}
