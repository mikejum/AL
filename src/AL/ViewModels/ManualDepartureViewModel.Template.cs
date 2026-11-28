using AL.Data;

namespace AL.ViewModels;

/// <summary>
/// Повтор шаблона (22.10.2026): «Удалить» без выбора объекта – плановое выбытие по названию (и будущее «Удалить», которому исходный
/// объект не нужен). Сперва момент (будущим моментом окно открывает название и число), затем название, число, свойства.
/// </summary>
public sealed partial class ManualDepartureViewModel : ITemplateTarget
{
    private int? _correctionOperationId;
    private (DateTime? Moment, double Work, (string Name, string Value, string? Unit)[] Fields)? _originalInputs;

    internal void FillCorrection(TemplateSample sample, DateTime moment)
    {
        _correctionOperationId = sample.Main.Id;
        _recipient.IsReadOnly = true;
        _recipient.Suggestions = null;
        Field(Fields, FOpTime)!.Value = moment.ToString(DateFormat, System.Globalization.CultureInfo.CurrentCulture);
        ApplyTemplate(new TemplateMatch(sample with
        {
            Operations = new[] { sample.Main with { FutureOffset = null, ExpenseValues = sample.Main.IncomeValues } }
        }, Array.Empty<(TemplateSource, int)>()));
        if (sample.LabourHours > 0)
        {
            TemplateReplay.SetHours(Labour.Field, sample.LabourHours);
        }

        Labour.TryRead(out var work, out _);
        _originalInputs = (Field(Fields, FOpTime)!.DateValue, work, CorrectionInputs());
    }

    private (string Name, string Value, string? Unit)[] CorrectionInputs()
        => ShownObjectFields.Where(f => !f.IsReadOnly)
            .Select(f => (f.Name, f.Value.Trim(), f.SelectedUnit?.Path)).ToArray();

    public void ApplyTemplate(TemplateMatch match)
    {
        var sample = match.Sample;
        TemplateReplay.FillProperties(Fields, sample, sample.Main, null, FOpTime, DateFormat);
        var item = sample.GivenByName.FirstOrDefault() ?? sample.Main.Income.FirstOrDefault();
        if (item is null)
        {
            return;
        }

        if (ObjectFields.FirstOrDefault(f => f.Name == FName) is { IsReadOnly: false } name)
        {
            name.Value = item.Name;
        }

        var amounts = item.Amounts.Abs();
        foreach (var m in Measures.All)
        {
            if (ObjectFields.FirstOrDefault(f => f.Name == m.Field) is { IsReadOnly: false } field)
            {
                field.Value = amounts[m] is { } v && v != 0m
                    ? ApplySign(MergePartRowViewModel.Format(m, v), _planned) : string.Empty;
            }
        }
    }
}
