using System.Collections.ObjectModel;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// ПУНКТ МЕНЮ «5. ФОРМЫ» (решения пользователя, 14.10.2026) – список форм по образцу «4. Трассировка»: «Добавить» (название, затем
/// лист), «Переименовать», «Удалить», поиск; «Открыть» (и двойной щелчок, Enter) – лист формы (FormEditorViewModel).
/// </summary>
public sealed partial class FormsViewModel : NavItemViewModel
{
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    private readonly SavedReportsViewModel? _reports;
    private readonly IReferenceRepository? _repo;
    private readonly IAppState? _appState;

    /// <param name="reports">«Отчёты пользователя» «Остатков и оборотов» – отчёты для ссылок листа (этап 3).</param>
    /// <param name="repo">База и состояние – для «Трассировки» (этап 4).</param>
    public FormsViewModel(IDialogService dialog, IShellHost shell, SavedReportsViewModel? reports = null,
        IReferenceRepository? repo = null, IAppState? appState = null)
    {
        _dialog = dialog;
        _shell = shell;
        _reports = reports;
        _repo = repo;
        _appState = appState;
    }

    /// <summary>Лист формы со всем нужным ссылкам.</summary>
    private FormEditorViewModel EditorOf(SavedForm form, bool viewOnly = false)
        => new(_dialog, _shell, form, Reload, _reports, _repo, _appState, viewOnly);

    private void OpenEditor(SavedForm form, bool viewOnly = false)
    {
        try { _shell.ShowModal(EditorOf(form, viewOnly), blocksMenu: false); }
        catch (OperationCanceledException) { _dialog.ShowMessage(Lang.T(EscapeCancel.Message)); }
    }

    public override string Title => "Формы";

    public override string HeaderText => Lang.T("1. Формы");

    public IShellHost Shell => _shell;

    public IDialogService Dialogs => _dialog;

    /// <summary>Показанные формы – общий список (FormStore), отобранный строкой поиска.</summary>
    public ObservableCollection<SavedForm> Forms { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private SavedForm? _selected;

    public bool HasSelection => Selected is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchText))]
    private string _searchText = string.Empty;

    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);

    partial void OnSearchTextChanged(string value) => Reload();

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    /// <summary>Перечитать (вход в пункт, поиск). Список сам ничего не выделяет – выделение пользователя сохраняется.</summary>
    public void Reload()
    {
        var keep = Selected?.Name;
        FormStore.Reload();
        var needle = (SearchText ?? string.Empty).Trim();
        Forms.Clear();
        foreach (var f in FormStore.Forms.Where(f => needle.Length == 0
                                                     || f.Name.IndexOf(needle, StringComparison.CurrentCultureIgnoreCase) >= 0))
        {
            Forms.Add(f);
        }

        Selected = Forms.FirstOrDefault(f => string.Equals(f.Name, keep, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>«ВЫШЕ»/«НИЖЕ» (решение пользователя, 23.10.2026; образец – «4. Трассировка»): порядок форм пользователя.</summary>
    [RelayCommand]
    private void MoveUp() => MoveSelected(-1);

    [RelayCommand]
    private void MoveDown() => MoveSelected(1);

    private void MoveSelected(int delta)
    {
        if (Selected is not { } form)
        {
            _dialog.ShowMessage(Lang.T("Выберите форму."));
            return;
        }

        FormStore.Move(form, delta);
        Reload();
        Selected = Forms.FirstOrDefault(f => ReferenceEquals(f, form)) ?? Selected;
    }

    /// <summary>Перетаскивание (23.10.2026): форма <paramref name="dragged"/> брошена на <paramref name="target"/> – встаёт на её место.</summary>
    public void MoveOnto(SavedForm dragged, SavedForm target)
    {
        if (ReferenceEquals(dragged, target))
        {
            return;
        }

        FormStore.MoveTo(dragged, target);
        Reload();
        Selected = Forms.FirstOrDefault(f => ReferenceEquals(f, dragged)) ?? Selected;
    }

    /// <summary>«Добавить»: проверить название; годное – нормализованное, иначе null (сообщение показано).</summary>
    public string? CheckNewName(string? newName) => FormNameWindow.Check(_dialog, newName);

    /// <summary>Новая форма появляется в списке сразу (пустой лист), затем открывается.</summary>
    public void StartNew(string name) => StartForm(new SavedForm { Name = name });

    public void StartCopy(SavedForm source, string name) => StartForm(source.CopyAs(name));

    private void StartForm(SavedForm form)
    {
        if (!FormStore.Save(form))
        {
            _dialog.ShowMessage(Lang.T("Форма сохранена только до конца работы программы: файл настроек недоступен."));
        }

        Reload();
        Selected = Forms.FirstOrDefault(f => ReferenceEquals(f, form)) ?? form;
        Configure();
    }

    /// <summary>
    /// «ПОКАЗАТЬ» (решение пользователя, 15.10.2026; как в «Отчётах пользователя» «Остатков и оборотов»; и двойной щелчок, Enter) – лист
    /// выделенной формы в режиме просмотра: значения ссылок свежие, правки нет.
    /// </summary>
    [RelayCommand]
    public void Show()
    {
        if (Selected is not { } form)
        {
            _dialog.ShowMessage(Lang.T("Выберите форму."));
            return;
        }

        OpenEditor(form, viewOnly: true);
    }

    /// <summary>
    /// «НАСТРОИТЬ» (прежде «Открыть», 15.10.2026) – лист выделенной формы в правке; С CTRL либо без выделенной – новая форма БЕЗ ИМЕНИ
    /// с настройками по умолчанию (пустой лист; название спрашивается при сохранении).
    /// </summary>
    public void Configure(bool unbound = false)
    {
        if (unbound || Selected is not { } form)
        {
            OpenEditor(new SavedForm());
            return;
        }

        OpenEditor(form);
    }

    /// <summary>«Сохранить в PDF» из списка – снимок сохранённой формы (этап 2). false – не удалось (сообщение показано).</summary>
    public bool ExportPdf(SavedForm form, string path)
    {
        try
        {
            // Ссылки – свежими значениями (этапы 3–4): тем же пересчётом, что у листа.
            var links = _reports is null ? null : EditorOf(form).Links;
            FormPdf.Export(form.Name, form.Elements, path, links is null ? null : links.Resolve,
                FormEditorViewModel.ChartPictures(links));
            return true;
        }
        catch (OperationCanceledException)
        {
            _dialog.ShowMessage(Lang.T(EscapeCancel.Message));
            return false;
        }
        catch (Exception ex)
        {
            DebugLog.Write("форма в PDF не сохранена: " + ex);
            _dialog.ShowMessage(Lang.F("Не удалось сохранить файл: {0}", ex.Message));
            return false;
        }
    }

    [RelayCommand]
    private void Delete()
    {
        if (Selected is not { } form)
        {
            _dialog.ShowMessage(Lang.T("Выберите форму."));
            return;
        }

        if (!_dialog.Confirm(Lang.F("Удалить форму «{0}»?", form.Name)))
        {
            return;
        }

        FormStore.Remove(form);
        Reload();
    }

    /// <summary>Переименовать (окно правки записи); false – отказ с сообщением, окно остаётся.</summary>
    public bool ApplyRename(SavedForm form, string? newName)
    {
        if (FormStore.Rename(form, newName) is { } error)
        {
            _dialog.ShowMessage(error);
            return false;
        }

        Reload();
        Selected = form;
        return true;
    }
}
