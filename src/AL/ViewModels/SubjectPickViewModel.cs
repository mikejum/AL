using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// Окно выбора субъектов для отчёта: справочник субъектов списком. Выбор — выделением
/// (несколько строк). По умолчанию выделены ранее выбранные (или текущий субъект).
/// По «Выбрать» выделенные возвращаются в <see cref="Result"/>.
/// </summary>
public sealed partial class SubjectPickViewModel : ObservableObject
{
    private readonly IShellHost _shell;

    public SubjectPickViewModel(IEnumerable<SubjectChoice> all, ISet<int> selectedIds, IShellHost shell)
    {
        _shell = shell;
        foreach (var s in all)
        {
            Subjects.Add(s);
        }

        InitiallySelectedIds = selectedIds;
    }

    public string HeaderText => "Выбрать субъектов (выделите нужных)";

    public ObservableCollection<SubjectChoice> Subjects { get; } = new();

    /// <summary>ID изначально выделенных — окно выделяет их при открытии.</summary>
    public ISet<int> InitiallySelectedIds { get; }

    /// <summary>Выделенные субъекты — заполняется при «Выбрать».</summary>
    public IReadOnlyList<SubjectChoice> Result { get; private set; } = new List<SubjectChoice>();

    /// <summary>Принять выделение (вызывается из разметки, где доступен список).</summary>
    public void Apply(IEnumerable<SubjectChoice> selected)
    {
        Result = selected.ToList();
        _shell.CloseModal(true);
    }

    [RelayCommand]
    private void Cancel() => _shell.CloseModal(false);
}
