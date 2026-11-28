using AL.Data;

namespace AL.ViewModels;

/// <summary>
/// Повтор шаблона «Разобрать» (22.10.2026): в окне выбора частей отобраны части с названиями частей, из которых образец вынул объекты
/// (узлы дерева состава по порядку обхода, каждый – раз); в окне выполнения – названия и количества изъятого и название остатка.
/// </summary>
public sealed partial class DisassemblePartsViewModel : ITemplateTarget
{
    public void ApplyTemplate(TemplateMatch match)
    {
        if (Root is null)
        {
            return;
        }

        var nodes = new List<ObjectHistoryItem>();
        void Walk(ObjectHistoryItem item)
        {
            foreach (var c in item.Children)
            {
                if (!c.IsUnknownRow && !c.IsChange)
                {
                    nodes.Add(c);
                }

                Walk(c);
            }
        }

        Walk(Root);
        var used = new HashSet<int>();
        var parts = TemplateReplay.Extracted(match.Sample);
        var matched = new Dictionary<int, ObjectHistoryItem>();
        foreach (var part in parts.OrderByDescending(p => p.Amounts.Qty ?? 0))
        {
            if (nodes.FirstOrDefault(n => !used.Contains(n.ObjectId) && TemplateReplay.CanExtract(n, part)) is { } node)
            {
                used.Add(node.ObjectId);
                matched[part.Id] = node;
            }
        }

        foreach (var part in parts)
        {
            if (matched.TryGetValue(part.Id, out var node))
            {
                TryAdd(node);
            }
        }
    }
}

public sealed partial class DisassembleOperationViewModel : ITemplateTarget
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
        var sample = match.Sample;
        var extracted = TemplateReplay.Extracted(sample);
        var rest = sample.Main.Income.FirstOrDefault(o => o.InheritedName is null);
        var first = _hasRemainder ? 1 : 0;
        if (_hasRemainder && rest is not null && AfterRows.Count > 0)
        {
            if (!AfterRows[0].NameField.IsReadOnly)
            {
                AfterRows[0].NameField.Value = rest.Name;   // числа остатка окно считает само
            }
        }

        for (var i = 0; i < extracted.Count && first + i < AfterRows.Count; i++)
        {
            var row = AfterRows[first + i];
            if (!row.NameField.IsReadOnly)
            {
                row.NameField.Value = extracted[i].Name;
            }

            // Из кучи внутри объекта – столько штук, сколько вынул образец (остальное окно пересчитывает само).
            if (!row.QtyField.IsReadOnly && extracted[i].Amounts.Qty is { } qty && qty > 0)
            {
                row.QtyField.Value = qty.ToString(System.Globalization.CultureInfo.CurrentCulture);
            }
        }

        TemplateReplay.FillProperties(Fields, sample, sample.Main, Labour, FOpTime, DateFormat);
    }
}

public sealed partial class DecomposeSelectViewModel : ITemplateTarget
{
    /// <summary>«Разложить»: отобраны вещества с названиями извлечённых образцом.</summary>
    public void ApplyTemplate(TemplateMatch match)
    {
        foreach (var item in match.Sample.Main.Income)
        {
            if (Parts.FirstOrDefault(p => !Chosen.Contains(p)
                    && string.Equals(p.Name.Trim(), item.Name.Trim(), StringComparison.CurrentCultureIgnoreCase)) is { } part)
            {
                Chosen.Add(part);
            }
        }

        NotifyChosenButtons();
    }
}

public sealed partial class DecomposeOperationViewModel : ITemplateTarget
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
        => BeforeRows.SelectMany(r => r.FormFields).Concat(Parts.SelectMany(r => r.FormFields.Concat(r.CatalogProps)));

    /// <summary>«Разложить»: величины выходов по названиям образца (запертые окно считает само), свойства и момент.</summary>
    /// <summary>По шаблону – на «Станет» (решение пользователя, 23.10.2026).</summary>
    public void OpenOnAfterTab() => ActiveTab = 1;

    public void ApplyTemplate(TemplateMatch match)
    {
        var sample = match.Sample;
        var items = sample.Main.Income.ToList();
        foreach (var row in Parts)
        {
            var at = items.FindIndex(o => string.Equals(o.Name.Trim(), row.NameField.Value?.Trim(), StringComparison.CurrentCultureIgnoreCase));
            if (at < 0)
            {
                continue;
            }

            TemplateReplay.FillAfter(row, items[at], _ => false, null);
            items.RemoveAt(at);
        }

        TemplateReplay.FillProperties(Fields, sample, sample.Main, Labour, FOpTime, DateFormat);
        foreach (var row in BeforeRows)
        {
            if (match.TakenOf(row.ObjectId) is { } taken)
            {
                TemplateReplay.SetTaken(row, taken);
            }
        }
    }
}
