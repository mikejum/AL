using AL.Data;
using AL.Services;

namespace AL.ViewModels;

public sealed partial class TraceSetupViewModel
{
    /// <summary>Проверять текущую структуру при каждом запуске, включая отчёты из другой базы.</summary>
    private bool MissingFieldsPreventRun()
    {
        string Section(string section) => SectionName(section) switch
        {
            var s when s.StartsWith("Отправител", StringComparison.Ordinal) => "Отправители (приход)",
            var s when s.StartsWith("Получател", StringComparison.Ordinal) => "Получатели (расход)",
            var s when s.StartsWith("Потребител", StringComparison.Ordinal) => "Потребители (расход)",
            var s when s.StartsWith("Связанные (", StringComparison.Ordinal) && s.EndsWith(')')
                => "Связанные (" + s["Связанные (".Length..^1].TrimEnd('*') + ")",
            var s => s,
        };
        var fields = ReportRows.SelectMany(r => r.Levels
                .Concat(r.Conditions.Select(c => c.Field))
                .Concat(r.StopConditions.Select(c => c.Field))
                .Concat(r.DetailFields ?? Array.Empty<TraceField>()))
            .Concat(DetailFields)
            .Where(f => f.Section != TraceFieldGroup.OwnSection)
            .GroupBy(f => Section(f.Section));
        var missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var memo = _repo.ReadMemo();
            // Зависимые поля могли быть удалены или перенесены с последнего построения.
            _dependentColumns = null;
            foreach (var group in fields)
            {
                var trees = _sectionCaptions.Where(p => Section(p.Value) == group.Key).Select(p => p.Key).ToList();
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                void Collect(IEnumerable<ObjectHistoryNode> nodes)
                {
                    foreach (var node in nodes)
                    {
                        names.Add(node.Name);
                        Collect(node.Children);
                    }
                }
                foreach (var tree in trees)
                {
                    tree.Load();
                    Collect(tree.Roots);
                }
                foreach (var field in group)
                    if (!names.Contains(field.Name)) missing.Add(field.Caption);
            }

            var requested = (_pendingUserMeasures ?? new HashSet<string>())
                .Concat((_userMeasures ?? new()).Where(c => c.IsChecked)
                    .Select(c => CharacteristicKey.ColumnKey(c.Category, c.Name))).Distinct().ToList();
            if (requested.Count > 0)
            {
                var available = _repo.GetObjectNumericFields()
                    .Select(k => CharacteristicKey.ColumnKey(k.Category, k.Name)).ToHashSet();
                foreach (var field in requested)
                    if (!available.Contains(field)) missing.Add(field);
            }
        }
        catch (Exception ex)
        {
            // Недоступная база не означает, что поля удалены.
            Page = FindPage;
            if (Quiet) throw;
            _dialog.ShowError(Lang.T("Не удалось прочитать свойства:") + "\n" + ex.Message);
            return true;
        }
        if (missing.Count == 0) return false;
        Page = FindPage;
        if (!Quiet)
            _dialog.ShowMessage($"Отчёт «{ReportName}» настроен на свойства, которых больше нет: "
                + string.Join(", ", missing.Select(name => $"«{name}»"))
                + ". Откройте настройку, проверьте отчёт и сохраните заново.");
        return true;
    }
}
