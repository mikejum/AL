using System.ComponentModel;
using System.Data;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>Вид пункта новой кнопки «1. Объекты»: список (отчёт) либо обобщённое действие.</summary>
public enum ObjectMenuKind
{
    List,
    Add,
    Divide,
    Join,
    Modify,
    Delete,
}

/// <summary>Пункт новой кнопки: номер, подпись, вид; у списка – его пункт прежней кнопки (<see cref="List"/>).</summary>
public sealed class ObjectMenuEntry
{
    public ObjectMenuEntry(int number, string text, ObjectMenuKind kind, ActionEntry? list = null)
    {
        Number = number;
        Text = text;
        Kind = kind;
        List = list;
    }

    public int Number { get; }

    public string Text { get; }

    public ObjectMenuKind Kind { get; }

    /// <summary>Пункт-список прежней кнопки («Текущие», «Плановые», «Все объекты»); у действий – null.</summary>
    public ActionEntry? List { get; }

    public bool SeparatorAfter { get; init; }

    public string ListText => $"{Number}. {Lang.T(Text)}";
}

/// <summary>
/// Кнопка-список «Объекты»: «Разделить», «Изменить», «Соединить».
/// Участие нулевого объекта превращает разделение в приём, а соединение — в отправку.
/// Окна выполнения и проверки остаются прежними; нулевой объект существует только в интерфейсе.
/// </summary>
public sealed class ObjectMenuViewModel : ObservableObject
{
    private const string SettingsKey = "Объекты: действие с нулевым объектом";

    private readonly ActionHostViewModel _host;
    private readonly IReferenceRepository _repo;
    private readonly IAppState _appState;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    private ObjectMenuEntry _chosen;

    public ObjectMenuViewModel(ActionHostViewModel host, IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
    {
        _host = host;
        _repo = repo;
        _appState = appState;
        _dialog = dialog;
        _shell = shell;

        var entries = new List<ObjectMenuEntry>();
        foreach (var (text, kind) in new[]
                 {
                     ("Разделить", ObjectMenuKind.Divide),
                     ("Изменить", ObjectMenuKind.Modify),
                     ("Соединить", ObjectMenuKind.Join),
                 })
        {
            entries.Add(new ObjectMenuEntry(entries.Count + 1, text, kind)
            {
                SeparatorAfter = false,
            });
        }

        Entries = entries;
        var previous = UserSettings.Current.GetViewMode("Объекты: новая кнопка: номер: действия сначала", 1);
        var migrated = previous switch { 2 or 5 => ObjectMenuKind.Join, 4 => ObjectMenuKind.Modify, _ => ObjectMenuKind.Divide };
        var remembered = UserSettings.Current.GetViewMode(SettingsKey, (int)migrated);
        _chosen = entries.FirstOrDefault(e => (int)e.Kind == remembered) ?? entries[0];
        host.PropertyChanged += OnHostChanged;
    }

    public IReadOnlyList<ObjectMenuEntry> Entries { get; }

    /// <summary>Выбранный пункт – подпись кнопки.</summary>
    public ObjectMenuEntry Chosen
    {
        get => _chosen;
        private set
        {
            if (ReferenceEquals(_chosen, value))
            {
                return;
            }

            _chosen = value;
            UserSettings.Current.SetViewMode(SettingsKey, (int)value.Kind);
            UserSettings.Current.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(OperationKind));
            OnPropertyChanged(nameof(ButtonText));
            OnPropertyChanged(nameof(CanRun));
            OnPropertyChanged(nameof(ShowsCtrlHint));
        }
    }

    public string ButtonText => Chosen.Text;

    /// <summary>
    /// «Ctrl+» СЛЕВА ОТ КНОПКИ при «Принять» и «Отправить» (решение пользователя, 28.10.2026): с Ctrl – без образцов (пустое окно
    /// ввода) либо ручной ввод.
    /// </summary>
    public bool ShowsCtrlHint => OperationKind is ObjectMenuKind.Add or ObjectMenuKind.Delete;

    /// <summary>У списка выполнять нечего – кнопка притушена (как у прежней).</summary>
    public bool CanRun => CanRunEntry(Chosen);

    private bool _isZeroSelected;
    public bool IsZeroSelected
    {
        get => _isZeroSelected;
        set
        {
            if (!SetProperty(ref _isZeroSelected, value)) return;
            OnPropertyChanged(nameof(OperationKind));
            OnPropertyChanged(nameof(CanRun));
            OnPropertyChanged(nameof(ShowsCtrlHint));
        }
    }

    public ObjectMenuKind OperationKind => EffectiveKind(Chosen.Kind);

    public ObjectMenuKind EffectiveKind(ObjectMenuKind kind) => IsZeroSelected ? kind switch
    {
        ObjectMenuKind.Divide => ObjectMenuKind.Add,
        ObjectMenuKind.Join => ObjectMenuKind.Delete,
        _ => kind
    } : kind;

    public bool CanRunEntry(ObjectMenuEntry entry) => entry.Kind != ObjectMenuKind.List;

    // Insert/Delete remain direct commands, without reintroducing their menu entries.
    public ObjectMenuEntry EntryFor(ObjectMenuKind kind) => Entries.FirstOrDefault(e => e.Kind == kind)
        ?? new ObjectMenuEntry(0, kind == ObjectMenuKind.Add ? "Принять" : "Отправить", kind);

    /// <summary>Пункт недоступен на этой базе (список «Плановые» до первого планового).</summary>
    public static bool IsDimmed(ObjectMenuEntry entry) => entry.List?.Target.IsDimmed == true;

    /// <summary>
    /// Выбор действия меняет подпись кнопки. Прямые команды приёма и отправки выбирают участие среды.
    /// </summary>
    public bool Select(ObjectMenuEntry entry)
    {
        if (entry.Kind is ObjectMenuKind.Add or ObjectMenuKind.Delete)
        {
            IsZeroSelected = true;
            entry = EntryFor(entry.Kind == ObjectMenuKind.Add ? ObjectMenuKind.Divide : ObjectMenuKind.Join);
        }
        // Новый пункт должен быть известен до навигации: при загрузке окна он определяет доступность фильтров.
        var previous = Chosen;
        Chosen = entry;
        if (previous.Kind == ObjectMenuKind.List && entry.Kind != ObjectMenuKind.List
            && _host.Active is CurrentObjectsViewModel previousList)
        {
            previousList.RefreshObjectFilterAvailability(releaseForcedFilters: true);
        }
        var list = entry.List ?? (entry.Kind == ObjectMenuKind.Add ? _host.Entries.FirstOrDefault(e => e.Target is AddObjectsViewModel) : null);
        if (list is not null && !_host.Select(list))
        {
            Chosen = previous;
            return false;
        }
        return true;
    }

    /// <summary>
    /// Выбор по видимому номеру пункта меню. Прежние горячие клавиши обрабатывает SelectShortcutNumber.
    /// </summary>
    public bool SelectNumber(int number)
        => Entries.FirstOrDefault(e => e.Number == number) is { } entry && !IsDimmed(entry) && Select(entry);

    // Ctrl+1 и Ctrl+5 выбирают приём и отправку через нулевой объект. Ctrl+4 также выбирает «Изменить».
    public bool SelectShortcutNumber(int number)
    {
        var kind = number switch
        {
            1 => ObjectMenuKind.Add, 2 => ObjectMenuKind.Modify, 3 => ObjectMenuKind.Join,
            4 => ObjectMenuKind.Modify, 5 => ObjectMenuKind.Delete, _ => (ObjectMenuKind?)null
        };
        return kind is { } k && Select(EntryFor(k));
    }

    /// <summary>Ctrl+↓ / Ctrl+↑ – соседний пункт; притушенные пропускаются, за последним – первый.</summary>
    public bool SelectStep(int delta)
    {
        var from = Math.Max(0, Entries.ToList().IndexOf(Chosen));
        for (var i = 1; i < Entries.Count; i++)
        {
            var entry = Entries[((from + delta * i) % Entries.Count + Entries.Count) % Entries.Count];
            if (!IsDimmed(entry) && Select(entry))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Нажатие кнопки без строк (проверки и тесты).</summary>
    public void Run() => Run(null, Array.Empty<DataRowView>(), blank: true);

    /// <summary>
    /// Нажатие кнопки: <paramref name="rows"/> – нижняя таблица, иначе выделенные строки показанного списка <paramref name="list"/>;
    /// <paramref name="blank"/> – с Ctrl (без образцов). true – действие состоялось.
    /// </summary>
    public bool Run(CurrentObjectsViewModel? list, IReadOnlyList<DataRowView> rows, bool blank, ObjectMenuEntry? entry = null)
    {
        using var templateDraft = TemplateSaving.RetainDraft();
        SubjectRejected = false;
        ZeroRejected = false;
        RejectedRows = Array.Empty<DataRowView>();
        foreach (var action in _host.ExecutionActions.OfType<CurrentObjectsViewModel>()) action.SubjectMissingMessage = false;
        var kind = EffectiveKind((entry ?? Chosen).Kind);
        if (kind == ObjectMenuKind.Delete && rows.Count == 0) blank = true;
        if ((kind == ObjectMenuKind.Add || (kind == ObjectMenuKind.Delete && blank))
            && SubjectChoiceRules.IsCurrent(_host.HostSubjectId, _repo, _appState))
        {
            SubjectRejected = true;
            _host.ReportSubjectError(_dialog, SubjectChoiceRules.SelfOnlyConsumption);
            return false;
        }
        if (kind == ObjectMenuKind.Modify && IsZeroSelected)
        {
            ZeroRejected = true;
            _dialog.ShowMessage("Нулевой объект не может участвовать в действии \"Изменить\". Снимите выделение.");
            return false;
        }
        try { return RunCore(list, rows, blank, entry); }
        finally { SubjectRejected |= _host.ExecutionActions.OfType<CurrentObjectsViewModel>().Any(a => a.SubjectMissingMessage); }
    }

    /// <summary>Отказ относится к выбранному субъекту: поле нужно подсветить после закрытия сообщения.</summary>
    public bool SubjectRejected { get; private set; }

    /// <summary>После закрытия сообщения нужно подсветить нулевой объект.</summary>
    public bool ZeroRejected { get; private set; }

    internal IReadOnlyList<DataRowView> RejectedRows { get; private set; } = Array.Empty<DataRowView>();

    private bool RunCore(CurrentObjectsViewModel? list, IReadOnlyList<DataRowView> rows, bool blank, ObjectMenuEntry? entry)
    {
        switch (EffectiveKind((entry ?? Chosen).Kind))
        {
            case ObjectMenuKind.List:
                return false;
            case ObjectMenuKind.Add:
                return RunAdd(list, rows, blank);
            case ObjectMenuKind.Join:
                return RunJoin(rows);
            case ObjectMenuKind.Divide:
                return RunDivide(rows);
            case ObjectMenuKind.Modify:
                return RunModify(rows);
            case ObjectMenuKind.Delete:
                return RunDelete(rows, blank);
            default:
                _dialog.ShowMessage(Lang.F("Действие «{0}» пока не работает.", Lang.T(Chosen.Text)));
                return false;
        }
    }

    private bool RunAdd(CurrentObjectsViewModel? list, IReadOnlyList<DataRowView> rows, bool blank)
    {
        if (!blank && list is not null && rows.Count > 0 && list.RejectSampleSubjects(rows))
        {
            return false;
        }

        var names = blank ? Array.Empty<string>() : AddObjectsViewModel.NamesOf(rows);
        if (_host.HostSubjectId is int subjectId and > 0)
        {
            return new ReceiveFlow(_repo, _appState, _dialog, _shell).Run(subjectId, _host.SubjectName, names);
        }

        return _host.ExecutionActions.OfType<AddObjectsViewModel>().FirstOrDefault() is { } add && add.Engine.OpenAddPanel(names);
    }

    /// <summary>
    /// «СОЕДИНИТЬ» (задание пользователя, 27.10.2026): «Собрать в целое» либо «Сплавить/Смешать» (расплавить – в «Изменить»).
    /// Объектов больше одного; есть штучный – по умолчанию «Собрать», иначе «Сплавить». Окно выполнения – прежнее окно выбранной
    /// операции (её проверки и вопросы), но с кнопкой-списком: операцию можно сменить там же.
    /// </summary>
    private bool RunJoin(IReadOnlyList<DataRowView> rows)
    {
        if (rows.Count < 2)
        {
            _dialog.ShowMessage(JoinTooFewMessage);
            return false;
        }

        var mix = !rows.Any(CurrentObjectsViewModel.IsRowPiece);
        var target = _host.ExecutionActions.OfType<MergeObjectsViewModel>()
            .FirstOrDefault(a => mix ? a is MixObjectsViewModel : a.GetType() == typeof(MergeObjectsViewModel));
        if (target is null)
        {
            _dialog.ShowMessage("Операция недоступна: не найдено окно выполнения действия.");
            return false;
        }

        if (RejectSelection(target, rows, "Соединить"))
        {
            return false;
        }
        target.SwitchableEditor = true;
        try
        {
            return target.RunSelectionActionAsked(rows);
        }
        finally
        {
            target.SwitchableEditor = false;
        }
    }

    /// <summary>
    /// «РАЗДЕЛИТЬ» (задание пользователя, 27.10.2026) – один объект:
    ///   1) штучный в количестве больше 1 – «Разделить по количеству»;
    ///   2) составной – «Разобрать/Вынуть» (по умолчанию), «Разложить на вещества», «Разрезать на части»;
    ///   3) элементарный сложный – «Разложить на вещества» (по умолчанию), «Разрезать на части»;
    ///   4) прочие – «Разрезать на части».
    /// В 2 и 3 окно выбора частей (веществ) несёт кнопку-список (<see cref="DivideSwitch"/>): «Разобрать» ↔ «Разложить» сменяют окно,
    /// «Разрезать» притушает его, нажатие – окно разрезания. Окна, их проверки и вопросы – прежних первых окон.
    /// </summary>
    private bool RunDivide(IReadOnlyList<DataRowView> rows)
    {
        if (rows.Count != 1)
        {
            _dialog.ShowMessage(DivideOneMessage);
            return false;
        }

        var row = rows[0];
        bool Flag(string column) => row.Row.Table.Columns.Contains(column) && row[column] is not (null or DBNull)
                                     && Convert.ToBoolean(row[column]);
        var qty = row.Row.Table.Columns.Contains("Количество") && row["Количество"] is not (null or DBNull)
            ? Convert.ToDecimal(row["Количество"]) : 0m;
        var choices = CurrentObjectsViewModel.IsRowPiece(row) && qty > 1m ? new[] { DivideKind.Divide }
            : Flag("Составной") ? new[] { DivideKind.Disassemble, DivideKind.Decompose, DivideKind.Cut }
            : Flag("Сложный") ? new[] { DivideKind.Decompose, DivideKind.Cut }
            : new[] { DivideKind.Cut };

        var kind = choices[0];
        // Варианты действия занимают один уровень: «Назад» всегда возвращает в окно выбора.
        using var presentation = _shell.RetainModalPresentation();
        DivideKind? previousPicker = null; // только настоящий следующий шаг «Разрезать», не смена варианта в списке
        var switches = new Dictionary<DivideKind, DivideSwitch>();
        var asked = false;   // вопрос о резерве – один раз, перед первым окном
        while (true)
        {
            CurrentObjectsViewModel? target = kind switch
            {
                DivideKind.Divide => _host.ExecutionActions.OfType<DivideObjectsViewModel>().FirstOrDefault(),
                DivideKind.Disassemble => _host.ExecutionActions.OfType<DisassembleObjectsViewModel>().FirstOrDefault(),
                DivideKind.Decompose => _host.ExecutionActions.OfType<DecomposeObjectsViewModel>().FirstOrDefault(),
                _ => _host.ExecutionActions.OfType<SplitObjectsViewModel>().FirstOrDefault(a => a.GetType() == typeof(SplitObjectsViewModel)),
            };
            if (target is null)
            {
                _dialog.ShowMessage("Операция недоступна: не найдено окно выполнения действия.");
                return false;
            }

            if (!asked && RejectSelection(target, rows, "Разделить"))
            {
                return false;
            }

            var sw = choices.Length > 1 && kind is DivideKind.Disassemble or DivideKind.Decompose
                ? switches.GetValueOrDefault(kind)
                : null;
            if (choices.Length > 1 && kind is DivideKind.Disassemble or DivideKind.Decompose)
            {
                if (sw is null) switches[kind] = sw = new DivideSwitch(kind, choices) { PresentationKey = switches };
                sw.SwitchTo = null;
                sw.Chosen = kind;
            }
            if (target is DisassembleObjectsViewModel d)
            {
                d.Switch = sw;
            }
            else if (target is DecomposeObjectsViewModel c)
            {
                c.Switch = sw;
            }

            bool ran;
            try
            {
                ran = asked ? target.RunSelectionAction(rows) : target.RunSelectionActionAsked(rows);
            }
            finally
            {
                if (target is DisassembleObjectsViewModel d2)
                {
                    d2.Switch = null;
                }
                else if (target is DecomposeObjectsViewModel c2)
                {
                    c2.Switch = null;
                }
            }

            asked = true;
            if (ran)
            {
                return true;
            }

            if (sw?.SwitchTo is { } next)
            {
                if (next == DivideKind.Cut) previousPicker = kind;
                kind = next;
                continue;
            }

            if (previousPicker is { } picker)
            {
                kind = picker;
                previousPicker = null;
                continue;
            }

            return false;
        }
    }

    /// <summary>
    /// «ИЗМЕНИТЬ» (задание пользователя, 27.10.2026) – «Изменить», «Переместить», «Расплавить», «Актуализировать», «Выполнить работу»
    /// одним окном (<see cref="ModifyOperationViewModel.Unified"/>; операцию задаёт сделанное в окне). Фактические и плановые вместе не
    /// выбираются, плановые – по одному.
    /// </summary>
    private bool RunModify(IReadOnlyList<DataRowView> rows)
    {
        if (rows.Count == 0)
        {
            _dialog.ShowMessage("Выберите объект.");
            return false;
        }

        var planned = rows.Count(IsPlannedRow);
        if (planned > 0 && planned < rows.Count)
        {
            _dialog.ShowMessage(ModifyMixedMessage);
            return false;
        }

        if (planned > 1)
        {
            _dialog.ShowMessage(ModifyPlannedOneMessage);
            return false;
        }

        if (_host.ExecutionActions.OfType<ModifyObjectsViewModel>().FirstOrDefault() is not { } target
            || RejectSelection(target, rows, "Изменить"))
        {
            return false;
        }

        target.Unified = true;
        try
        {
            return target.RunSelectionActionAsked(rows);
        }
        finally
        {
            target.Unified = false;
        }
    }

    /// <summary>
    /// «УДАЛИТЬ» (задание пользователя, 27.10.2026): субъект не выбран – «Удалить» (прежнее окно; Ctrl – ручной ввод); выбран – выбытие
    /// к нему: «Передать», «Обменять», «Дать в долг», «Выплатить зарплату», «Потребить» по правилам <see cref="GiveFlow"/>.
    /// </summary>
    private bool RunDelete(IReadOnlyList<DataRowView> rows, bool blank)
    {
        if (_host.HostSubjectId is int subjectId and > 0)
        {
            if (blank)
            {
                if (_host.ExecutionActions.OfType<TransferObjectsViewModel>().FirstOrDefault() is not { } transfer) return false;
                transfer.AdoptSubject(subjectId, _host.SubjectName);
                return transfer.RunManualEntry();
            }

            if (rows.Count == 0)
            {
                _dialog.ShowMessage("Выберите объекты.");
                return false;
            }

            return new GiveFlow(_host, _repo, _appState, _dialog, _shell).Run(subjectId, _host.SubjectName, rows);
        }

        if (_host.ExecutionActions.OfType<DeleteObjectsViewModel>().FirstOrDefault() is not { } delete)
        {
            return false;
        }

        if (blank || rows.Count == 0)
        {
            return delete.RunManualEntry();
        }

        return !RejectSelection(delete, rows, "Отправить") && delete.RunSelectionActionAsked(rows);
    }

    private bool RejectSelection(CurrentObjectsViewModel target, IReadOnlyList<DataRowView> rows, string action)
    {
        // Сначала конкретные причины (отрицательный, субъектный, абстрактный объект), затем остальные ограничения набора.
        if (target.RejectNegativeSelection(rows))
        {
            RejectedRows = rows.Where(row => !target.AcceptsRow(row)).ToList();
            return true;
        }
        if (!target.AcceptsButtonRows(rows, second: false))
        {
            RejectedRows = rows.Where(row => !target.AcceptsRow(row)).ToList();
            _dialog.ShowMessage(target is DeleteObjectsViewModel && !target.AcceptsRowSet(rows)
                ? Lang.T("Фактические и плановые объекты совместно в действиях не участвуют")
                : action == "Соединить"
                ? Lang.T(JoinInvalidSelectionMessage)
                : Lang.F("Выбранные объекты не подходят для действия «{0}». Проверьте типы объектов, плановый статус, обязательства и количество.", Lang.T(action)));
            return true;
        }
        return false;
    }
    private static bool IsPlannedRow(DataRowView row)
        => row.Row.Table.Columns.Contains("Плановый") && row["Плановый"] is not (null or DBNull) && Convert.ToBoolean(row["Плановый"]);

    /// <summary>Отказ «Изменить»: фактические и плановые вместе.</summary>
    public const string ModifyMixedMessage = "Фактические и плановые объекты вместе не выбираются.";

    /// <summary>Отказ «Изменить»: плановых несколько.</summary>
    public const string ModifyPlannedOneMessage = "Плановые объекты выбираются по одному.";

    /// <summary>Отказ «Разделить»: объект не один.</summary>
    public const string DivideOneMessage = "Для разделения выберите один объект.";

    /// <summary>Отказ «Соединить»: объектов меньше двух.</summary>
    public const string JoinTooFewMessage = "Для соединения выберите больше одного объекта.";

    public const string JoinInvalidSelectionMessage =
        "Выбранные объекты не подходят для действия «Соединить». Нельзя соединять между собой и с другими объектами, кроме нулевого, объекты:\n"
        + "а) абстрактные,\nб) субъектные,\nв) денежные,\nг) отрицательные,\nд) обязательства.";

    // Список сменили прежней кнопкой (или клавишами) – новая кнопка, стоящая на списке, показывает тот же.
    private void OnHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ActionHostViewModel.ActiveEntry)
            && Chosen.Kind == ObjectMenuKind.List
            && Entries.FirstOrDefault(m => ReferenceEquals(m.List, _host.ActiveEntry)) is { } same)
        {
            Chosen = same;
        }
    }

    public void RefreshTexts()
    {
        OnPropertyChanged(nameof(ButtonText));
        OnPropertyChanged(nameof(Entries));
    }
}
