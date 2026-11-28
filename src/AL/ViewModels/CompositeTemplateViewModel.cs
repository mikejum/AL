using System.Collections.ObjectModel;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

public sealed partial class CompositeTemplateViewModel : NavItemViewModel, IReturnableWindow
{
    private readonly IReferenceRepository _repo;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    private readonly Action<int> _saved;
    private string? _name;
    private readonly string _initialName;
    private readonly string[] _initialParts;

    public CompositeTemplateViewModel(IReferenceRepository repo, IDialogService dialog, IShellHost shell,
        OperationTemplate? existing, IEnumerable<OperationTemplate> initial, Action<int> saved)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
        _saved = saved;
        _name = existing?.Name;
        _reportName = _name ?? string.Empty;
        foreach (var name in existing?.Parts ?? Array.Empty<string>())
        {
            Rows.Add(new Step(name));
        }

        Rows.CollectionChanged += (_, _) =>
        {
            MoveUpCommand.NotifyCanExecuteChanged();
            MoveDownCommand.NotifyCanExecuteChanged();
        };
        AddTemplates(initial);
        _initialName = ReportName;
        _initialParts = Rows.Select(r => r.Report).ToArray();
    }

    public sealed class Step(string name)
    {
        public string Report { get; } = name;
    }

    public override string Title => "Шаблоны";
    public override string HeaderText => "2. " + Lang.T("Составной шаблон") + " (" + (_name ?? Lang.T("без имени")) + ")";
    public override string HelpTopic => "Шаблоны";
    public string ItemCaption => Lang.T("Шаблон");
    public string AddTip => Lang.T("Добавить шаблоны");
    public string SaveAsCaption => Lang.T("Сохранить составной шаблон как");
    public string SaveTip => Lang.T("Сохранить шаблон");
    public string NameTip => Lang.T("Перезаписать шаблон или записать новый");
    public string GridKey => "Шаблоны: составной шаблон";

    public ObservableCollection<Step> Rows { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand), nameof(MoveDownCommand), nameof(DeleteCommand))]
    private Step? _selected;

    [ObservableProperty]
    private string _reportName;

    public IReadOnlyList<string> SavedReportNames
        => _repo.GetTemplates().Where(t => t.Composite).Select(t => t.Name).ToList();

    private void AddTemplates(IEnumerable<OperationTemplate> templates)
    {
        foreach (var template in templates)
        {
            if (string.Equals(template.Name, _name, StringComparison.CurrentCultureIgnoreCase))
            {
                _dialog.ShowMessage(Lang.T("Составной шаблон не может выбрать сам себя."));
                continue;
            }

            foreach (var name in template.Parts ?? new[] { template.Name })
            {
                Rows.Add(new Step(name));
            }
        }

        Selected ??= Rows.FirstOrDefault();
    }

    [RelayCommand]
    private void Add() => _shell.ShowModal(new TemplatesViewModel(_repo, _dialog, _shell, onPick: AddTemplates), blocksMenu: false);

    private int SelectedIndex => Selected is { } row ? Rows.IndexOf(row) : -1;
    private bool CanDelete() => Selected is not null;
    private bool CanMoveUp() => SelectedIndex > 0;
    private bool CanMoveDown() => SelectedIndex >= 0 && SelectedIndex < Rows.Count - 1;

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp() => Move(-1);

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown() => Move(1);

    private void Move(int delta)
    {
        var index = SelectedIndex;
        if (index >= 0 && index + delta >= 0 && index + delta < Rows.Count)
        {
            Rows.Move(index, index + delta);
        }
    }

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void Delete()
    {
        var index = SelectedIndex;
        if (index >= 0)
        {
            Rows.RemoveAt(index);
            Selected = Rows.Count == 0 ? null : Rows[Math.Min(index, Rows.Count - 1)];
        }
    }

    [RelayCommand]
    private void Back()
    {
        var changed = ReportName != _initialName || !Rows.Select(r => r.Report).SequenceEqual(_initialParts);
        if (changed && _dialog.Confirm(Lang.T("Сохранить изменения?")))
        {
            SaveReport();
            return;
        }

        _shell.CloseModal(false);
    }

    [RelayCommand]
    private void SaveReport()
    {
        var name = TextNorm.Normalize(ReportName);
        if (name.Length == 0)
        {
            _dialog.ShowMessage(Lang.T("Введите название шаблона."));
            return;
        }

        if (Rows.Count == 0)
        {
            _dialog.ShowMessage(Lang.T("Добавьте в список хотя бы один шаблон."));
            return;
        }

        if (TextLengthRule.Error("Название шаблона", name) is { } error)
        {
            _dialog.ShowMessage(error);
            return;
        }

        var templates = _repo.GetTemplates();
        if (templates.Any(t => !t.Composite && string.Equals(t.Name, name, StringComparison.CurrentCultureIgnoreCase)))
        {
            _dialog.ShowMessage(Lang.F("Шаблон «{0}» уже существует. Выберите другое название.", name));
            return;
        }

        var parts = Rows.Select(r => r.Report).ToArray();
        var available = templates.Where(t => !t.Composite).Select(t => t.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        if (parts.FirstOrDefault(part => !available.Contains(part)) is { } missing)
        {
            _dialog.ShowMessage(Lang.F("Шаблон «{0}» не найден.", missing));
            return;
        }

        try
        {
            _repo.SaveTemplate(name, 0, parts);
        }
        catch (Exception ex)
        {
            _dialog.ShowMessage(Lang.F("Шаблон «{0}» не сохранён: {1}", name, ex.Message));
            return;
        }

        ReportName = _name = name;
        OnPropertyChanged(nameof(HeaderText));
        OnPropertyChanged(nameof(SavedReportNames));
        if (_repo.FindTemplate(name) is { } saved)
        {
            _saved(saved.Id);
        }

        _shell.CloseModal(true);
    }
}
