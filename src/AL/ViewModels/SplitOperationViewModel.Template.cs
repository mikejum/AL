using AL.Data;

namespace AL.ViewModels;

/// <summary>
/// Повтор шаблона (22.10.2026): «Разрезать»/«Разделить» – столько частей, сколько в образце, их названия и величины, свойства и момент.
/// Запертые поля (у «Разделить» – остаток последней части) окно считает само.
/// </summary>
public sealed partial class SplitOperationViewModel : ITemplateTarget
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
            Array.Empty<(TemplateSource, int)>()));
        for (var i = 0; i < Parts.Count && i < sample.Main.Income.Count; i++)
        {
            var result = sample.Main.Income[i];
            var props = _catalog.BuildReadOnlyFields(result.Name, result.Id);
            foreach (var field in Parts[i].CatalogProps.Where(f => !f.IsReadOnly))
            {
                if (props.FirstOrDefault(f => f.Name == field.Name) is { } property)
                {
                    field.Value = property.Value;
                }
            }
        }

        Labour.TryRead(out var work, out _);
        _originalInputs = new LatestOperationEdit(time.DateValue, work, CorrectionInputs());
        OpenOnAfterTab();
    }

    private IEnumerable<FieldEntry> CorrectionInputs()
        => Parts.SelectMany(p => p.FormFields.Concat(p.CatalogProps));

    /// <summary>По шаблону – на «Станет» (решение пользователя, 23.10.2026).</summary>
    public void OpenOnAfterTab() => ActiveTab = 1;

    public void ApplyTemplate(TemplateMatch match)
    {
        var main = match.Sample.Main;
        var parts = main.Income;
        var remainder = match.Sample.SplitRemainder;
        if (parts.Count >= 2)
        {
            for (var guard = 0; Parts.Count < parts.Count && guard < 1000; guard++)
            {
                var before = Parts.Count;
                AddPart();
                if (Parts.Count == before)
                {
                    break;   // больше частей нельзя (сообщение показано)
                }
            }

            while (Parts.Count > parts.Count && Parts.Count > 2)
            {
                RemovePart();
            }

            if (_byCount)
            {
                // Освобождаем количество для всех заданных частей до восстановления их величин.
                foreach (var row in Parts.Take(Parts.Count - 1))
                {
                    row.QtyField.Value = "1";
                }
            }

            for (var i = 0; i < Math.Min(parts.Count, Parts.Count); i++)
            {
                var row = Parts[i];
                var sample = parts[i];
                if (!row.NameField.IsReadOnly)
                {
                    row.NameField.Value = sample.Name;
                }

                foreach (var m in Measures.All.OrderBy(m => sample.Amounts.FirstNonZero() == m ? 0 : 1))
                {
                    var field = row.FieldOf(m);
                    var flexible = remainder is { } rest && rest.Measures.Contains(m);
                    if (field.IsReadOnly || (flexible && sample.Id == remainder?.PartId))
                    {
                        continue;
                    }

                    var text = sample.Amounts[m] is { } v && v != 0m ? MergePartRowViewModel.Format(m, v) : string.Empty;
                    if (!string.Equals(field.Value?.Trim(), text, StringComparison.Ordinal))
                    {
                        field.Value = text;
                    }
                    else if (flexible && !_byCount && text.Length > 0)
                    {
                        HandleDivide(row, m);
                    }
                }
            }
        }

        TemplateReplay.FillProperties(Fields, match.Sample, main, Labour, FOpTime, DateFormat);
    }
}
