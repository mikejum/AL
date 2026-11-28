using System.Collections.ObjectModel;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>Строка составного отчёта: входящий отчёт и показатель – как строка называется в составном отчёте.</summary>
public sealed partial class TraceCompositeRow : ObservableObject
{
    public TraceCompositeRow(string report, string indicator)
    {
        _report = report;
        _indicator = indicator;
    }

    [ObservableProperty]
    private string _report;

    [ObservableProperty]
    private string _indicator;
}

/// <summary>
/// СОСТАВНОЙ ОТЧЁТ «ТРАССИРОВКИ» (решения пользователя, 14.10.2026): объединяет уже настроенные отчёты в один. Своих настроек нет –
/// окно содержит список входящих отчётов в порядке вывода. Показатели ранее сохранённых отчётов сохраняются.
/// </summary>
public sealed partial class TraceCompositeViewModel : NavItemViewModel, IReturnableWindow, IBackStep
{
    private readonly IReferenceRepository _repo;
    private readonly IAppState _appState;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    private readonly Action? _saved;

    /// <summary>Название сохранённого составного отчёта; null – новый (название спрашивается при «Сохранить»).</summary>
    private string? _name;

    private readonly bool _hidden;
    private SavedTraceReport _savedSetup;
    private SavedTraceReport? _sourceReport;

    public TraceCompositeViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog, IShellHost shell,
        SavedTraceReport? existing, IEnumerable<SavedTraceReport>? reports = null, Action? saved = null)
    {
        _repo = repo;
        _appState = appState;
        _dialog = dialog;
        _shell = shell;
        _saved = saved;
        _name = existing?.Name;
        _sourceReport = existing;
        _reportName = existing?.Name ?? string.Empty;
        _hidden = existing?.Hidden ?? false;
        foreach (var p in existing?.Parts ?? new List<SavedTracePart>())
        {
            Rows.Add(new TraceCompositeRow(p.Report, p.Indicator));
        }

        Rows.CollectionChanged += (_, _) =>
        {
            MoveUpCommand.NotifyCanExecuteChanged();
            MoveDownCommand.NotifyCanExecuteChanged();
        };
        _savedSetup = new SavedTraceReport
        {
            Name = ReportName,
            Parts = Rows.Select(r => new SavedTracePart { Report = r.Report, Indicator = r.Indicator }).ToList()
        };
        AddReports(reports ?? Array.Empty<SavedTraceReport>());
    }

    private bool HasUnsavedChanges => ReportName != _savedSetup.Name
        || !Rows.Select(r => (r.Report, r.Indicator)).SequenceEqual(_savedSetup.Parts.Select(p => (p.Report, p.Indicator)));
    public bool PromptSaveBeforeLeave()
    {
        if (!HasUnsavedChanges) return true;
        if (_dialog.Confirm("Сохранить изменения?"))
        {
            SaveReport();
            return !HasUnsavedChanges;
        }
        DiscardUnsavedChanges();
        return true;
    }
    public void DiscardUnsavedChanges()
    {
        ReportName = _savedSetup.Name;
        Rows.Clear();
        foreach (var part in _savedSetup.Parts)
            Rows.Add(new TraceCompositeRow(part.Report, part.Indicator));
        Selected = null;
    }

    public override string Title => "Трассировка";

    public override string HeaderText => "2. " + Lang.T("Составной отчёт") + " (" + (_name ?? Lang.T("без имени")) + ")";

    public override string HelpTopic => "Трассировка";

    public string ItemCaption => Lang.T("Отчёт");
    public string AddTip => Lang.T("Добавить отчёты");
    public string SaveAsCaption => Lang.T("Сохранить трассировочный отчет как");
    public string SaveTip => Lang.T("Сохранить отчет");
    public string NameTip => Lang.T("Перезаписать отчет или записать новый");
    public string GridKey => "Трассировка: составной отчёт";

    public ObservableCollection<TraceCompositeRow> Rows { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand), nameof(MoveDownCommand))]
    private TraceCompositeRow? _selected;

    private int SelectedIndex => Selected is { } row ? Rows.IndexOf(row) : -1;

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

    /// <summary>
    /// Добавить строки по отчётам: показатель по умолчанию – название отчёта. ВЫБРАН ДРУГОЙ СОСТАВНОЙ – КОПИРУЕТСЯ ЕГО НАБОР ВХОДЯЩИХ
    /// ОТЧЁТОВ с показателями (решение пользователя, 14.10.2026): изменить и сохранить под другим именем. Сам себя составной отчёт
    /// выбрать не может – сообщение о запрете.
    /// </summary>
    public void AddReports(IEnumerable<SavedTraceReport> reports)
    {
        var self = false;
        foreach (var r in reports)
        {
            if (_name is not null && string.Equals(r.Name, _name, StringComparison.CurrentCultureIgnoreCase))
            {
                self = true;
                continue;
            }

            if (r.Composite)
            {
                foreach (var p in r.Parts ?? new List<SavedTracePart>())
                {
                    Rows.Add(new TraceCompositeRow(p.Report, p.Indicator));
                }
            }
            else
            {
                Rows.Add(new TraceCompositeRow(r.Name, r.Name));
            }
        }

        if (self)
        {
            _dialog.ShowMessage(Lang.T("Составной отчёт не может выбрать сам себя."));
        }

        Selected ??= Rows.FirstOrDefault();
    }

    /// <summary>«Добавить» – первое окно в режиме выбора («Выбрать», «Назад»).</summary>
    [RelayCommand]
    private void Add()
        => _shell.ShowModal(new TraceReportsViewModel(_repo, _appState, _dialog, _shell, onPick: AddReports), blocksMenu: false);

    [RelayCommand]
    private void Delete()
    {
        if (Selected is not { } row)
        {
            _dialog.ShowMessage(Lang.T("Выберите строку."));
            return;
        }

        var i = Rows.IndexOf(row);
        Rows.Remove(row);
        Selected = Rows.Count == 0 ? null : Rows[Math.Min(i, Rows.Count - 1)];
    }

    [RelayCommand]
    private void Back()
    {
        if (PromptSaveBeforeLeave()) _shell.CloseModal(false);
    }

    public void StepBack() => Back();

    /// <summary>Название в поле «Сохранить трассировочный отчет как» (у сохранённого – его название).</summary>
    [ObservableProperty]
    private string _reportName = string.Empty;

    /// <summary>Составные отчёты – для выпадающего списка поля (перезаписать либо набрать новое название).</summary>
    public IReadOnlyList<string> SavedReportNames
        => TraceReportStore.Loaded().Where(r => r.Composite).Select(r => r.Name).ToList();

    /// <summary>
    /// «СОХРАНИТЬ КАК ТРАССИРОВОЧНЫЙ ОТЧЁТ» (решение пользователя, 14.10.2026; механизм – «Сохранить отчёт как пользовательский» «Остатков и
    /// оборотов»): название из поля, отчёт с тем же названием заменяется; окно остаётся, успех – зелёная вспышка. Пустой составной не
    /// сохраняется; название обычного (не составного) отчёта занять нельзя – он бы пропал.
    /// </summary>
    [RelayCommand]
    private void SaveReport()
    {
        if (_sourceReport is not null && string.Equals(ReportName, _name, StringComparison.OrdinalIgnoreCase))
            ReportName = _sourceReport.Name;
        var name = TextNorm.Normalize(ReportName ?? string.Empty);
        if (name.Length == 0)
        {
            _dialog.ShowMessage(Lang.T("Введите название отчёта."));
            return;
        }

        if (Rows.Count == 0)
        {
            _dialog.ShowMessage(Lang.T("Добавьте в список хотя бы один отчёт."));
            return;
        }

        if (TraceReportStore.Find(name) is { Composite: false })
        {
            _dialog.ShowMessage(Lang.F("Отчёт «{0}» – не составной: выберите другое название.", name));
            return;
        }

        ReportName = name;
        _name = name;
        OnPropertyChanged(nameof(HeaderText));
        var report = new SavedTraceReport
        {
            Name = name,
            Composite = true,
            Hidden = _hidden,
            Parts = Rows.Select(r => new SavedTracePart { Report = r.Report, Indicator = r.Indicator }).ToList(),
        };
        _savedSetup = report;
        _sourceReport = report;
        if (!TraceReportStore.Save(report))
        {
            _dialog.ShowMessage(Lang.T("Отчёт сохранён только до конца работы программы: файл настроек недоступен "
                                       + "(или не прочитался при запуске). Проверьте папку настроек."));
        }
        else
        {
            AL.Views.UiFlash.Ok();
        }

        OnPropertyChanged(nameof(SavedReportNames));
        _saved?.Invoke();
    }
}
