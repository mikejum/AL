using AL.Data;

namespace AL.ViewModels;

/// <summary>
/// Повтор шаблона (22.10.2026): «Собрать»/«Сплавить» – взятое в «Было», название и величина итога образца (правкой – предложение
/// окна их больше не перепишет), свойства и момент.
/// </summary>
public sealed partial class MergeOperationViewModel : ITemplateTarget
{
    internal int? CorrectionOperationId { get; init; }
    internal int? CorrectionInitiator { get; init; }
    public bool SavesTemplate => !CorrectionOperationId.HasValue;
    private LatestOperationEdit? _originalInputs;

    internal void FillCorrection(TemplateSample sample, DateTime moment)
    {
        var time = FieldNamed(FOpTime)!;
        time.Value = moment.ToString(DateFormat, System.Globalization.CultureInfo.CurrentCulture);
        ApplyTemplate(new TemplateMatch(sample with { Operations = new[] { sample.Main with { FutureOffset = null } } },
            sample.Sources.Select(s => (s, s.Origin.Id)).ToArray()));
        var result = sample.Main.Income[0];
        var props = _catalog.BuildReadOnlyFields(result.Name, result.Id);
        foreach (var field in _catalogProps.Where(f => !f.IsReadOnly))
        {
            if (props.FirstOrDefault(f => f.Name == field.Name) is { } property)
            {
                field.Value = property.Value;
            }
        }

        if (ResultField(Measures.Sum) is { IsReadOnly: false } sum && result.Amounts.Sum is decimal value)
        {
            sum.Value = MergePartRowViewModel.Format(Measures.Sum, value);
        }

        Labour.TryRead(out var work, out _);
        _originalInputs = new LatestOperationEdit(time.DateValue, work, CorrectionInputs());
        OpenOnAfterTab();
    }

    private IEnumerable<FieldEntry> CorrectionInputs()
        => BeforeRows.SelectMany(r => r.FormFields).Concat(Fields).Concat(_catalogProps);

    private IReadOnlyList<PhaseValueData> CorrectionValues(string group) => OperationFields
        .Where(f => f.FieldGroup == group && f.SourceFieldId.HasValue && !string.IsNullOrWhiteSpace(f.Value))
        .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value.Trim())).ToList();

    /// <summary>По шаблону – на «Станет» (решение пользователя, 23.10.2026).</summary>
    public void OpenOnAfterTab() => ActiveTab = 1;

    public void ApplyTemplate(TemplateMatch match)
    {
        foreach (var row in BeforeRows)
        {
            if (match.TakenOf(row.ObjectId) is { } taken)
            {
                TemplateReplay.SetTaken(row, taken);
            }
        }

        var main = match.Sample.Main;
        if (main.Income.FirstOrDefault() is { } result)
        {
            if (_nameField is not null)
            {
                _nameField.Value = result.Name;
            }

            foreach (var m in Measures.All.Where(m => !m.IsMoney))
            {
                if (ResultField(m) is { } field)
                {
                    field.Value = result.Amounts[m] is { } v && v != 0m ? MergePartRowViewModel.Format(m, v) : string.Empty;
                }
            }

            SyncNumberFromHidden();
        }

        TemplateReplay.FillProperties(OperationFields, match.Sample, main, Labour, FOpTime, DateFormat);
    }
}
