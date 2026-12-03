using AL.Data;
using AL.Services;
using AL.Views;

namespace AL.ViewModels;

/// <summary>Выбор участника из справочника без выхода из окна выполнения.</summary>
public static class SubjectSelection
{
    public static Action<FieldEntry>? Show { get; set; }

    public static void Open(FieldEntry field, IReferenceRepository repo, IShellHost shell, IDialogService dialog)
    {
        if (field.IsReadOnly || !field.IsSubjectChoice) return;
        var panel = new SubjectPickPanel(repo, shell, dialog);
        if (shell.ShowModal(panel) != true || panel.ChosenId == 0) return;

        field.Suggestions = field.Suggestions is SubjectChoiceSuggestions
            ? new SubjectChoiceSuggestions(repo.GetSubjectNameMap().Values)
            : field.IsLinkChoice
            ? new[] { Lang.T(SubjectLink.NoLink) }.Concat(repo.GetSubjectNameMap().Values
                .Where(n => n.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase)
                .OrderBy(n => n, StringComparer.CurrentCulture)).ToList()
            : ObjectCounterpartyField.Suggestions(repo);
        field.Value = panel.ChosenName;
    }
}
