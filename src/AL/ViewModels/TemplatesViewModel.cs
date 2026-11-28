using System.Collections.ObjectModel;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>Строка списка шаблонов: порядковый номер и шаблон.</summary>
public sealed record TemplateRow(int Number, OperationTemplate Template)
{
    public string Name => Template.Name;
}

/// <summary>
/// ОКНО «ШАБЛОНЫ» (решения пользователя, 22.10.2026; с 23.10.2026 – встроенное окно «1. Объекты» по кнопке внизу слева, прежде пункт меню «6. Шаблоны»): единственное окно – таблица «№», «Шаблон», поиск; сверху значки
/// «Удалить», «Переименовать», «Выше», «Ниже», порядок – и перетаскиванием (как в «4. Трассировка»); «Повторить» внизу справа (и
/// двойной щелчок, Enter). Шаблоны заводятся полем «Сохранить как шаблон» окон выполнения операций (<see cref="TemplateSaving"/>).
/// </summary>
public sealed partial class TemplatesViewModel : NavItemViewModel
{
    private readonly IReferenceRepository _repo;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    private readonly Func<IEnumerable<NavItemViewModel>>? _actions;
    private readonly CurrentOperationsViewModel? _detail;
    private readonly Action<IReadOnlyList<OperationTemplate>>? _onPick;

    /// <param name="detail">«2. Операции → 3. Детализация» – куда ведёт кнопка «Детализация» (23.10.2026).</param>
    public TemplatesViewModel(IReferenceRepository repo, IDialogService dialog, IShellHost shell,
        Func<IEnumerable<NavItemViewModel>>? actions = null, CurrentOperationsViewModel? detail = null,
        Action<IReadOnlyList<OperationTemplate>>? onPick = null)
    {
        _actions = actions;
        _detail = detail;
        _onPick = onPick;
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
    }

    public override string Title => "Шаблоны";

    public override string MenuTitle => "6. Шаблоны";

    public override string HeaderText => IsPickMode ? "3. " + Lang.T("Выбрать шаблоны") : Lang.T("Шаблоны");

    public override string HelpTopic => "Шаблоны";

    public IShellHost Shell => _shell;

    public IDialogService Dialogs => _dialog;
    public bool IsPickMode => _onPick is not null;
    public bool IsListMode => !IsPickMode;

    public ObservableCollection<TemplateRow> Rows { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyCanExecuteChangedFor(nameof(DetailCommand), nameof(RepeatCommand), nameof(DeleteCommand), nameof(MoveUpCommand), nameof(MoveDownCommand), nameof(ConfigureCommand))]
    private TemplateRow? _selected;

    public bool HasSelection => Selected is not null;

    /// <summary>Записано повтором – окно «1. Объекты» перечитывает список, когда окно шаблонов закроется.</summary>
    public bool Wrote { get; set; }

    /// <summary>
    /// «ДЕТАЛИЗАЦИЯ» (решение пользователя, 23.10.2026): «2. Операции» на пункте «3. Детализация», курсор – на операции, на которую
    /// ссылается шаблон. Переход по меню закрывает окно шаблонов (меню оно не блокирует).
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanDetail))]
    private void Detail()
    {
        if (Selected is not { } row || _detail is not { } detail)
        {
            return;
        }

        if (System.Windows.Application.Current?.MainWindow?.DataContext is not MainViewModel main)
        {
            _dialog.ShowMessage(Lang.T("Страница «Операции» не найдена."));
            return;
        }

        main.Navigate(detail);
        detail.IsSelected = true;
        detail.LocateOperation(row.Template.OperationId);
    }

    private bool CanDetail() => Selected is { Template.Composite: false } && _detail is not null;

    /// <summary>Выделенные строки (удаление нескольких; ставит разметка).</summary>
    private IReadOnlyList<TemplateRow> _selectedRows = Array.Empty<TemplateRow>();
    public IReadOnlyList<TemplateRow> SelectedRows
    {
        get => _selectedRows;
        set
        {
            _selectedRows = value;
            DeleteCommand.NotifyCanExecuteChanged();
        }
    }

    private bool CanDelete() => HasSelection || SelectedRows.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchText))]
    private string _searchText = string.Empty;

    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);

    partial void OnSearchTextChanged(string value) => Reload();

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    /// <summary>Номера – по всему списку (поиск их не меняет). Выделение – только пользователя.</summary>
    public void Reload(int? selectId = null)
    {
        var keep = selectId ?? Selected?.Template.Id;
        IReadOnlyList<OperationTemplate> all;
        try
        {
            all = _repo.GetTemplates();
        }
        catch (Exception ex)
        {
            DebugLog.Write($"шаблоны не прочитаны: {ex.Message}");
            all = Array.Empty<OperationTemplate>();
        }

        var needle = (SearchText ?? string.Empty).Trim();
        SelectedRows = Array.Empty<TemplateRow>();
        Rows.Clear();
        for (var i = 0; i < all.Count; i++)
        {
            if (needle.Length == 0 || all[i].Name.IndexOf(needle, StringComparison.CurrentCultureIgnoreCase) >= 0)
            {
                Rows.Add(new TemplateRow(i + 1, all[i]));
            }
        }

        Selected = Rows.FirstOrDefault(r => r.Template.Id == keep);
    }

    /// <summary>
    /// «ПОВТОРИТЬ» – окно операции-образца с подобранными исходными объектами (см. <see cref="TemplateReplay"/>; этап 2 – операции по
    /// объектам, прочие – следующим этапом).
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Repeat()
    {
        if (Selected is null)
        {
            _dialog.ShowMessage(Lang.T("Выберите шаблон."));
            return;
        }

        var template = Selected.Template;
        if (IsPickMode)
        {
            Pick();
            return;
        }

        IReadOnlyList<OperationTemplate> steps = new[] { template };
        if (template.Parts is { } parts)
        {
            var available = _repo.GetTemplates().Where(t => !t.Composite)
                .ToLookup(t => t.Name, StringComparer.CurrentCultureIgnoreCase);
            var resolved = new List<OperationTemplate>(parts.Count);
            foreach (var name in parts)
            {
                if (available[name].FirstOrDefault() is not { } step)
                {
                    _dialog.ShowMessage(Lang.F("Шаблон «{0}» не найден.", name));
                    return;
                }

                resolved.Add(step);
            }

            steps = resolved;
        }

        using var presentation = template.Composite ? _shell.RetainModalPresentation() : null;
        var wrote = false;
        try
        {
            foreach (var step in steps)
            {
                if (!TemplateReplay.Run(step, _repo, _dialog, _actions?.Invoke() ?? Array.Empty<NavItemViewModel>()))
                {
                    break;
                }

                wrote = Wrote = true;
                AL.Services.Exchange.DealFlow.SendNew();
            }
        }
        finally
        {
            if (wrote)
            {
                _shell.CloseModal(true);
            }
        }
    }

    private IReadOnlyList<OperationTemplate> ChosenTemplates()
        => SelectedRows.Count > 0 ? Rows.Where(SelectedRows.Contains).Select(r => r.Template).ToList()
            : Selected is { } row ? new[] { row.Template } : Array.Empty<OperationTemplate>();

    [RelayCommand]
    private void Pick()
    {
        var chosen = ChosenTemplates();
        if (chosen.Count == 0)
        {
            _dialog.ShowMessage(Lang.T("Выберите шаблон."));
            return;
        }

        _shell.CloseModal(true);
        _onPick?.Invoke(chosen);
    }

    [RelayCommand]
    private void Combine(bool? empty) => OpenComposite(null, empty == true ? Array.Empty<OperationTemplate>() : ChosenTemplates());

    private bool CanConfigure() => Selected?.Template.Composite == true;

    [RelayCommand(CanExecute = nameof(CanConfigure))]
    private void Configure()
    {
        if (Selected is { Template.Composite: true } row)
        {
            OpenComposite(row.Template, Array.Empty<OperationTemplate>());
        }
    }

    private void OpenComposite(OperationTemplate? existing, IReadOnlyList<OperationTemplate> chosen)
        => _shell.ShowModal(new CompositeTemplateViewModel(_repo, _dialog, _shell, existing, chosen, id => Reload(id)), blocksMenu: false);

    public bool ApplyCopy(OperationTemplate template, string? enteredName)
    {
        if (CheckName(enteredName, null) is not { } name)
        {
            return false;
        }

        try
        {
            _repo.SaveTemplate(name, template.OperationId, template.Parts, overwrite: false);
        }
        catch (Exception ex)
        {
            _dialog.ShowMessage(Lang.F("Шаблон «{0}» не сохранён: {1}", name, ex.Message));
            return false;
        }

        Reload(_repo.FindTemplate(name)?.Id);
        return true;
    }

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void Delete()
    {
        var chosen = SelectedRows.Count > 0 ? SelectedRows : Selected is { } one ? new[] { one } : Array.Empty<TemplateRow>();
        if (chosen.Count == 0)
        {
            _dialog.ShowMessage(Lang.T("Выберите шаблон."));
            return;
        }

        if (!_dialog.Confirm(chosen.Count > 1 ? Lang.T(DeleteManyQuestion) : Lang.F(DeleteOneQuestion, chosen[0].Name)))
        {
            return;
        }

        _repo.DeleteTemplates(chosen.Select(r => r.Template.Id));
        Reload();
    }

    public const string DeleteOneQuestion = "Удалить шаблон «{0}»?";

    public const string DeleteManyQuestion = "Удалить выбранные шаблоны?";

    /// <summary>Переименовать: false – отказ с сообщением (окно правки остаётся).</summary>
    public bool ApplyRename(OperationTemplate template, string? newName)
    {
        if (CheckName(newName, template.Id) is not { } name)
        {
            return false;
        }

        _repo.RenameTemplate(template.Id, name);
        Reload(template.Id);
        return true;
    }

    private string? CheckName(string? newName, int? currentId)
    {
        var name = TextNorm.Normalize(newName ?? string.Empty);
        if (name.Length == 0)
        {
            _dialog.ShowMessage(Lang.T("Название не может быть пустым."));
            return null;
        }

        if (TextLengthRule.Error("Название шаблона", name) is { } error)
        {
            _dialog.ShowMessage(error);
            return null;
        }

        if (_repo.FindTemplate(name) is { } other && other.Id != currentId)
        {
            _dialog.ShowMessage(Lang.F("Шаблон с названием «{0}» уже имеется.", name));
            return null;
        }

        return name;
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void MoveUp() => MoveSelected(-1);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void MoveDown() => MoveSelected(1);

    private void MoveSelected(int delta)
    {
        if (Selected is not { } row)
        {
            _dialog.ShowMessage(Lang.T("Выберите шаблон."));
            return;
        }

        var ids = _repo.GetTemplates().Select(t => t.Id).ToList();
        var at = ids.IndexOf(row.Template.Id);
        var to = at + delta;
        if (at < 0 || to < 0 || to >= ids.Count)
        {
            return;
        }

        (ids[at], ids[to]) = (ids[to], ids[at]);
        Reorder(ids, to);
    }

    /// <summary>Перетаскивание (как в «4. Трассировка»): брошенный встаёт на место цели (вниз – за ней, вверх – перед ней).</summary>
    public void MoveOnto(TemplateRow dragged, TemplateRow target)
    {
        var ids = _repo.GetTemplates().Select(t => t.Id).ToList();
        var from = ids.IndexOf(dragged.Template.Id);
        var to = ids.IndexOf(target.Template.Id);
        if (from < 0 || to < 0 || from == to)
        {
            return;
        }

        ids.RemoveAt(from);
        ids.Insert(to, dragged.Template.Id);
        Reorder(ids, to);
    }

    /// <summary>Порядок – порядок ключей: строки переписываются, у перенесённого шаблона ключ становится ключом его нового места.</summary>
    private void Reorder(List<int> ids, int newIndex)
    {
        var slots = ids.OrderBy(i => i).ToList();
        _repo.ReorderTemplates(ids);
        Reload(slots[newIndex]);
    }
}
