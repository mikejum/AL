using System.ComponentModel;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>
/// ДЕЙСТВИЕ В СПИСКЕ ОКНА ВЫБОРА: номер (он же горячая клавиша Alt+№), подпись и первое окно
/// действия, которому оно принадлежит. <see cref="Second"/> – вторая кнопка этого окна
/// («Получить» у «Передать/Получить», «Взять в долг» у «Одолжить»).
/// </summary>
public sealed class ActionEntry
{
    public ActionEntry(int number, string text, NavItemViewModel target, bool second = false)
    {
        Number = number;
        Text = text;
        Target = target;
        Second = second;
    }

    public int Number { get; }

    /// <summary>Подпись действия – на кнопке и в списке.</summary>
    public string Text { get; }

    public NavItemViewModel Target { get; }

    public bool Second { get; }

    /// <summary>Кнопка выполняет действие; у отчётов-списков («Текущие», «Плановые», «Все объекты») – нет: отчёт – сам список.</summary>
    public bool Runs { get; init; } = true;

    /// <summary>Черта после пункта в списке кнопки (отчёты-списки 1–3 – отдельно от отчётов по объекту; решение пользователя, 08.10.2026).</summary>
    public bool SeparatorAfter { get; init; }

    /// <summary>
    /// ПУНКТ-ОТЧЁТ (объединение «Действий» и «Отчётов», решение пользователя, 09.10.2026): «Текущие», «Плановые», «Все объекты» и
    /// отчёты по объекту в «2. Выбрать объект». Разметка и правое меню у него те же, что у действий (решение пользователя, 09.10.2026).
    /// Признак оставлен для различения пунктов.
    /// </summary>
    public bool Report { get; init; }

    /// <summary>Строка выпадающего списка: «9. Передать» (клавиши Alt+№ работают, но не подписаны – решение пользователя, 07.10.2026).</summary>
    public string ListText => $"{Number}. {Lang.T(Text)}";
}

/// <summary>
/// ОБЩЕЕ ОКНО ВЫБОРА ДЕЙСТВИЯ (решение пользователя, 07.10.2026): «2. Выбрать объект» и «3. Выбрать
/// операцию» вместо двух десятков пунктов меню. ТОЛЬКО ИНТЕРФЕЙС: первые окна действий прежние – они
/// живут здесь, вне дерева меню, и показывается то, что выбрано в списке кнопки (<see cref="Active"/>);
/// их отборы, проверки, вторые окна, заголовки окон (<see cref="NavItemViewModel.Title"/> – ключи
/// настроек и тем Помощи) не менялись. Переход на скрытое окно (правое меню объектов, перетаскивание,
/// переходы из кода) MainViewModel.Navigate сам приводит сюда: подсвечен этот пункт, показано окно действия.
///
/// ПРИ СМЕНЕ ДЕЙСТВИЯ (решения пользователя, 07.10.2026) переносятся строка поиска, режим просмотра,
/// поле «Субъект:» (одно на все действия) и нижняя таблица выбора; неподходящее новому действию
/// отклоняет прежняя проверка при переходе во второе окно. Момент отбора – умолчание нового действия.
/// </summary>
public abstract class ActionHostViewModel : PageViewModel
{
    public event Action? SubjectErrorRequested;
    private object _subjectErrorKey = new();
    private (int Id, string Name) _subjectErrorValue;

    public void ReportSubjectError(IDialogService dialog, string message)
    {
        RefreshSubjectErrorKey();
        if (SubjectErrorRequested is not { } flash) dialog.ShowMessage(message);
        else FieldErrorGate.ReportForField(dialog, message, _subjectErrorKey, flash);
    }

    private void RefreshSubjectErrorKey()
    {
        var value = (HostSubjectId, SubjectName);
        if (_subjectErrorValue == value) return;
        _subjectErrorValue = value;
        _subjectErrorKey = new object();
    }

    private readonly string _title;
    private readonly string _settingsKey;

    protected ActionHostViewModel(string title, string settingsKey, IReadOnlyList<ActionEntry> entries)
    {
        _title = title;
        _settingsKey = settingsKey;
        Entries = entries;
        Actions = entries.Select(e => e.Target).Distinct().ToList();
        ExecutionActions = Actions;
        foreach (var a in Actions)
        {
            a.Host = this;
        }

        // Последнее выбранное действие помнится между сеансами.
        var remembered = UserSettings.Current.GetViewMode(_settingsKey, 1);
        _activeEntry = entries.FirstOrDefault(e => e.Number == remembered) ?? entries[0];
    }

    public override string Title => _title;

    /// <summary>Действия списка – по порядку номеров.</summary>
    public IReadOnlyList<ActionEntry> Entries { get; }

    /// <summary>Первые окна действий (без повторов: у «Передать/Получить» два действия в одном окне).</summary>
    public IReadOnlyList<NavItemViewModel> Actions { get; }

    /// <summary>Исполнители сокращённых действий, включая операции без собственного пункта меню.</summary>
    public IReadOnlyList<NavItemViewModel> ExecutionActions { get; internal set; } = Array.Empty<NavItemViewModel>();

    private ActionEntry _activeEntry;

    /// <summary>Выбранное действие – подпись кнопки и показанное окно.</summary>
    public ActionEntry ActiveEntry
    {
        get => _activeEntry;
        private set
        {
            if (ReferenceEquals(_activeEntry, value))
            {
                return;
            }

            _activeEntry = value;
            UserSettings.Current.SetViewMode(_settingsKey, value.Number);
            UserSettings.Current.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(ButtonText));
            OnPropertyChanged(nameof(CanRun));
        }
    }

    /// <summary>Показанное окно действия.</summary>
    public NavItemViewModel Active => ActiveEntry.Target;

    public string ButtonText => ActiveEntry.Text;

    /// <summary>
    /// Просьба перейти на окно действия (выбор в списке, Alt+№). Переход – обычный переход по меню
    /// (MainViewModel.Navigate): он закрывает окна, перечитывает список, ставит подсветку.
    /// </summary>
    public event Action<NavItemViewModel>? NavigateRequested;

    /// <summary>Сейчас сменится действие (до перехода): разметка списка снимает то, что перенесёт в новое окно.</summary>
    public event Action? Leaving;

    /// <summary>
    /// ПОСЛЕ ДЕЙСТВИЯ ИЛИ ОТЧЁТА – НА ПЕРВЫЙ ПУНКТ («1. Объекты» → «Текущие объекты»; решение пользователя, 15.10.2026). Уже на нём – ничего.
    /// </summary>
    public void ReturnToFirst()
    {
        if (Entries.Count > 0 && !ReferenceEquals(ActiveEntry, Entries[0]))
        {
            Select(Entries[0]);
        }
    }

    /// <summary>Действие выбрано в списке кнопки (или клавишей): сменить фильтрацию, НЕ выполнять.</summary>
    public bool Select(ActionEntry entry)
    {
        if (entry.Target.IsDimmed)
        {
            return false;
        }

        if (ReferenceEquals(entry.Target, Active))
        {
            ActiveEntry = entry;
            return true;
        }

        Leaving?.Invoke();   // окно списка снимает нижнюю таблицу и выделение, пока показан прежний список
        _pendingEntry = entry;
        CarryChosen = true;
        NavigateRequested?.Invoke(entry.Target);
        return true;
    }

    /// <summary>
    /// ПРАВОЕ МЕНЮ ВЫБРАЛО ПУНКТ СПИСКА КНОПКИ (решение пользователя, 10.10.2026): у «Передать/Получить» и «Одолжить» в одном окне
    /// два действия, и меню показывает их порознь, как список кнопки. Бросок на окно ставит на кнопке именно этот пункт.
    /// </summary>
    public void PrepareEntry(ActionEntry entry)
    {
        if (ReferenceEquals(entry.Target, Active))
        {
            ActiveEntry = entry;
        }
        else
        {
            _pendingEntry = entry;
        }
    }

    /// <summary>Пункты списка кнопки, принадлежащие окну (у «Передать/Получить» – два).</summary>
    public IReadOnlyList<ActionEntry> EntriesOf(NavItemViewModel target)
        => Entries.Where(e => ReferenceEquals(e.Target, target)).ToList();

    /// <summary>Действие по номеру (Alt+№). Нет такого или притушено – false.</summary>
    public bool SelectNumber(int number)
        => Entries.FirstOrDefault(e => e.Number == number) is { } entry && Select(entry);

    /// <summary>
    /// СОСЕДНИЙ ПУНКТ СПИСКА (Alt+↓ – следующий, Alt+↑ – предыдущий; решение пользователя, 11.10.2026): притушенные
    /// пропускаются, за последним – первый. Сменить фильтрацию, не выполнять – как выбор в списке.
    /// </summary>
    public bool SelectStep(int delta)
    {
        var list = Entries;
        var current = ActiveEntry;
        var from = 0;
        for (var k = 0; k < list.Count; k++)
        {
            if (ReferenceEquals(list[k], current))
            {
                from = k;
                break;
            }
        }

        for (var i = 1; i < list.Count; i++)
        {
            var entry = list[((from + delta * i) % list.Count + list.Count) % list.Count];
            if (Select(entry))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Есть ли действия с двузначными номерами, начинающимися на <paramref name="first"/>.</summary>
    public bool HasNumbersFrom(int first) => Entries.Any(e => e.Number >= first * 10 && e.Number < first * 10 + 10);

    private ActionEntry? _pendingEntry;

    /// <summary>
    /// Нижняя таблица выбора переносится в новое окно – только при смене действия списком или клавишей
    /// (правое меню и перетаскивание кладут в таблицу свой объект, а не прежний выбор).
    /// </summary>
    public bool CarryChosen { get; private set; }

    /// <summary>Таблица списка, общая окнам действий (см. ReportViewModelBase.Load): смена действия – как смена отбора.</summary>
    public System.Data.DataTable? SharedData { get; set; }

    /// <summary>Строки нижней таблицы, снятые при смене действия (их кладёт в новое окно разметка списка).</summary>
    public IReadOnlyList<System.Data.DataRowView>? CarriedRows { get; set; }

    /// <summary>Забрать перенесённые строки (одноразово).</summary>
    public IReadOnlyList<System.Data.DataRowView>? TakeCarried()
    {
        var rows = CarriedRows;
        CarriedRows = null;
        return rows;
    }

    /// <summary>
    /// ПРИХОДИМ НА ОКНО <paramref name="target"/> (зовёт MainViewModel.Navigate до показа). <paramref name="from"/> –
    /// открытая сейчас страница: если это окно этого же пункта, переносим состояние.
    /// </summary>
    internal void Arrive(NavItemViewModel target, NavItemViewModel? from)
    {
        var entry = _pendingEntry is { } p && ReferenceEquals(p.Target, target)
            ? p
            : ReferenceEquals(target, Active) ? ActiveEntry
            : Entries.First(e => ReferenceEquals(e.Target, target));
        _pendingEntry = null;

        // ВЫДЕЛЕНИЕ ИЗ ОБЩЕЙ ТАБЛИЦЫ УСТАРЕЛО (ошибка пользователя, 07.10.2026, тест 176): действие помнит выделенную строку с
        // прошлого захода, а общую таблицу (SharedData) с тех пор перезаполнило другое действие – строка удалена, и всякое
        // чтение её полей (запомненный «ID» при перечитывании, привязки формы) бросало RowNotInTableException.
        if (target is ReportViewModelBase { SelectedRow.Row.RowState: System.Data.DataRowState.Detached } list)
        {
            list.SelectedRow = null;
        }

        var inside = from is not null && ReferenceEquals(from.Host, this);
        if (!inside || !CarryChosen)
        {
            CarryChosen = false;
            CarriedRows = null;
        }

        if (inside && !ReferenceEquals(from, target))
        {
            if (from is ReportViewModelBase oldList && target is ReportViewModelBase newList)
            {
                if (CarryChosen && oldList is CurrentOperationsViewModel oldOperations
                    && newList is CurrentOperationsViewModel newOperations
                    && oldOperations.SelectedRow is { } selected
                    && selected.Row.RowState != System.Data.DataRowState.Detached)
                {
                    newOperations.PendingLocate = Convert.ToInt32(selected["ID"]);
                }

                newList.SearchText = oldList.SearchText;
                newList.ViewModeCode = oldList.ViewModeCode;
            }

            if (from is CurrentObjectsViewModel oldObjects && target is CurrentObjectsViewModel newObjects)
            {
                newObjects.IconSize = oldObjects.IconSize;

                // Нижняя таблица при смене действия пуста (решение пользователя, 18.10.2026): выбор, запомненный действием
                // (KeepChosen) с прошлого захода, не возвращается.
                newObjects.ChosenIds.Clear();
            }
        }

        // «Ст» по умолчанию действия – при каждом его выборе (решение пользователя, 16.10.2026; не запирается).
        if (!ReferenceEquals(from, target) && target is CurrentObjectsViewModel withArticle)
        {
            withArticle.ApplyDefaultArticle();
        }

        Watch(target);
        ActiveEntry = entry;
        AfterArrive();

        // ПОЛЕ «СУБЪЕКТ:» ОДНО НА ВСЕ ДЕЙСТВИЯ: выбранный субъект переходит в окно, где поле есть.
        if (target is ExchangeObjectsViewModel exchange && _subjectId != 0)
        {
            exchange.AdoptSubject(_subjectId, _subjectName);
        }

        OnPropertyChanged(nameof(SubjectName));
        OnPropertyChanged(nameof(SubjectEnabled));
        OnPropertyChanged(nameof(SubjectTip));
    }

    /// <summary>Окно выбора пришло на действие (наследник обновляет своё – напр. поле «Орудие:»).</summary>
    protected virtual void AfterArrive()
    {
    }

    /// <summary>Разметка списка подхватила перенос – признак снимается.</summary>
    public void CarryDone() => CarryChosen = false;

    // ==================== Поле «Субъект:» ====================

    private int _subjectId;
    private string _subjectName = string.Empty;
    private INotifyPropertyChanged? _watched;

    /// <summary>Имя субъекта в поле: у окна с полем – его выбор, у прочих – последний выбранный (притушен).</summary>
    public string SubjectName => Active is ExchangeObjectsViewModel exchange ? exchange.CounterpartyName : _subjectName;

    /// <summary>Поле нужно действию (контрагент, работник, потребитель); иначе притушено.</summary>
    public bool SubjectEnabled => Active is CurrentObjectsViewModel { ShowCounterpartyBar: true } || OwnSubjectTip is not null;

    /// <summary>
    /// ПОЛЕ НУЖНО НОВОЙ КНОПКЕ (задание пользователя, 27.10.2026; «Добавить» с субъектом – получение): подсказка поля либо null – не нужно.
    /// Тогда субъект выбирает и хранит само окно выбора (<see cref="PickOwnSubject"/>), а не окно действия.
    /// </summary>
    protected virtual string? OwnSubjectTip => null;

    /// <summary>Выбрать субъекта для новой кнопки (окно выбора без окна действия). true – выбран.</summary>
    protected virtual bool PickOwnSubject() => false;

    /// <summary>Субъект поля (0 – не выбран): у окна действия с полем – его, иначе – окна выбора.</summary>
    public int HostSubjectId => Active is ExchangeObjectsViewModel exchange ? exchange.SubjectId : _subjectId;

    /// <summary>Запомнить субъекта, выбранного окном выбора.</summary>
    protected void SetHostSubject(int id, string name)
    {
        _subjectId = id;
        _subjectName = name;
        if (Active is ExchangeObjectsViewModel exchange)
        {
            exchange.AdoptSubject(id, name);
        }

        OnPropertyChanged(nameof(SubjectName));
    }

    /// <summary>Доступность и подсказка поля пересчитать (сменился пункт новой кнопки).</summary>
    protected void RefreshSubjectField()
    {
        OnPropertyChanged(nameof(SubjectEnabled));
        OnPropertyChanged(nameof(SubjectTip));
        OnPropertyChanged(nameof(SubjectName));
    }

    /// <summary>Подсказка поля – кем субъект служит выбранному действию.</summary>
    public string SubjectTip => Active is CurrentObjectsViewModel { ShowCounterpartyBar: true } list
        ? list.CounterpartyLabel.TrimEnd(':')
        : OwnSubjectTip ?? "Выбранному действию субъект не нужен";

    /// <summary>Выбрать субъекта – выбором самого окна действия (у каждого свои правила и ярлык).</summary>
    public void PickSubject()
    {
        if (Active is CurrentObjectsViewModel { ShowCounterpartyBar: true } list)
        {
            list.PickCounterparty();
            Pull();
        }
        else if (OwnSubjectTip is not null)
        {
            PickOwnSubject();
        }
    }

    /// <summary>Поле заполнено – жёлтый фон и крестик очистки, по образцу строки поиска (решение пользователя, 27.10.2026).</summary>
    public bool HasSubject => !string.IsNullOrEmpty(SubjectName);

    /// <summary>Крестик очистки: субъект снимается у всех действий окна.</summary>
    public void ClearSubject()
    {
        if (Active is ExchangeObjectsViewModel exchange)
        {
            exchange.ClearSubject();
        }

        _subjectId = 0;
        _subjectName = string.Empty;
        OnPropertyChanged(nameof(SubjectName));
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(SubjectName))
        {
            RefreshSubjectErrorKey();
            base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(HasSubject)));
        }
    }

    private void Watch(NavItemViewModel target)
    {
        if (_watched is not null)
        {
            _watched.PropertyChanged -= OnActivePropertyChanged;
        }

        _watched = target;
        _watched.PropertyChanged += OnActivePropertyChanged;
    }

    private void OnActivePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CurrentObjectsViewModel.CounterpartyName))
        {
            Pull();
        }
    }

    /// <summary>Запомнить субъекта, выбранного (или поставленного по умолчанию) в окне действия.</summary>
    protected void Pull()
    {
        if (Active is ExchangeObjectsViewModel exchange && exchange.SubjectId != 0)
        {
            _subjectId = exchange.SubjectId;
            _subjectName = exchange.CounterpartyName;
        }

        OnPropertyChanged(nameof(SubjectName));
    }

    /// <summary>
    /// Переход на окно действия завершён: разметка окна выбора (одна на все действия, см. ObjectChooserViewModel) берёт
    /// его модель – смена действия не перестраивает разметку, а только меняет модель (как смена отбора). Субъект по
    /// умолчанию («Потребить») окно ставит при показе – его и запоминаем.
    /// </summary>
    public void Shown()
    {
        OnPropertyChanged(nameof(Active));
        Pull();
    }

    public override void RefreshTexts()
    {
        base.RefreshTexts();
        OnPropertyChanged(nameof(ButtonText));
        OnPropertyChanged(nameof(Entries));
    }

    /// <summary>
    /// Подпись окна с номером первого его пункта в списке кнопки: «10. Изменить (Пл.+)» из «7. Изменить (Пл.+)»
    /// (см. NavItemViewModel.DropMenuTitle). Окна нет в списке – null.
    /// </summary>
    public string? NumberedTitle(NavItemViewModel target, string title)
        => Entries.FirstOrDefault(e => ReferenceEquals(e.Target, target)) is { } entry
            ? $"{entry.Number}. {System.Text.RegularExpressions.Regex.Replace(title, @"^\d+\.\s*", string.Empty)}"
            : null;

    /// <summary>Окно – пункт-отчёт этого окна выбора (см. <see cref="ActionEntry.Report"/>).</summary>
    public bool IsReport(NavItemViewModel target) => Entries.Any(e => e.Report && ReferenceEquals(e.Target, target));

    // РАЗМЕТКА ОДНА ДЛЯ ВСЕХ ПУНКТОВ (решение пользователя, 09.10.2026): у отчётов – та же нижняя таблица выбора, та же верхняя
    // строка с датой-временем и полем «Субъект:» (у отчётов оно притушено, как у действий без субъекта). Прежде (08.10.2026) у
    // отчётов их не было – «смена интерфейса путает»: при выборе пункта меняются только отборы верхней таблицы.

    /// <summary>Поле «Субъект:» в верхней строке – у всех пунктов (у ненужного – притушено, см. SubjectEnabled).</summary>
    public bool ShowsSubjectFor(NavItemViewModel target) => true;

    /// <summary>Нижняя таблица выбора – у всех пунктов.</summary>
    public bool UsesChosenTableFor(NavItemViewModel target) => true;

    /// <summary>Верхняя строка (дата-время и «Субъект:») – у всех пунктов.</summary>
    public bool CompactTopFor(NavItemViewModel target) => false;

    /// <summary>
    /// Кнопка что-то выполняет: у списков «Текущие», «Плановые», «Все объекты» отчёт – сам список, кнопка притушена; притушена
    /// и тогда, когда действие не примет выделенное (решение пользователя, 09.10.2026; ставит разметка списка). Раскрытый
    /// список действий от этого не зависит – в нём доступно всё.
    /// </summary>
    public bool CanRun => ActiveEntry.Runs && SelectionAccepted;

    private bool _selectionAccepted = true;

    /// <summary>Принимает ли выбранное действие выделенные строки (нижнюю таблицу, если в ней что-то есть).</summary>
    public bool SelectionAccepted
    {
        get => _selectionAccepted;
        set
        {
            if (_selectionAccepted == value)
            {
                return;
            }

            _selectionAccepted = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanRun));
        }
    }
}

/// <summary>
/// «2. ВЫБРАТЬ ОБЪЕКТ». Свой класс – ради своего шаблона (Templates.xaml): правая панель показывает ОКНО ВЫБОРА, а не
/// окно действия, и при смене действия разметка списка остаётся той же – меняется только её модель (<see cref="ActionHostViewModel.Active"/>).
/// Прежде у каждого действия был свой класс, и панель строила разметку заново: таблица «смаргивала».
/// </summary>
public sealed class ObjectChooserViewModel : ActionHostViewModel
{
    public override string HelpTopic => "Объекты в реальности и в Системе";

    public ObjectChooserViewModel(IReadOnlyList<ActionEntry> entries)
        : base("2. Выбрать объект", "Выбрать объект: номер", entries)   // ключ новый (09.10.2026): номера сдвинулись – в начале списка отчёты-списки
    {
    }

    /// <summary>«Шаблоны» – встроенное окно по кнопке внизу слева (решение пользователя, 23.10.2026).</summary>
    public TemplatesViewModel? Templates { get; set; }

    /// <summary>Новая кнопка-список (задание пользователя, 27.10.2026; заменит прежнюю кнопку действий).</summary>
    public ObjectMenuViewModel? ObjectMenu { get; private set; }

    private IReferenceRepository? _repo;
    private IDialogService? _dialog;
    private IAppState? _appState;
    private IShellHost? _shell;
    private Func<ToolPickViewModel>? _toolPicker;

    /// <summary>Службы новой кнопки и поля «Орудие:» (ставит OperationsViewModel).</summary>
    public void Configure(IReferenceRepository repo, IAppState appState, IDialogService dialog, IShellHost shell)
    {
        _repo = repo;
        _dialog = dialog;
        _appState = appState;
        LabourTool.DisplayName = ToolName;
        ObjectMenu = new ObjectMenuViewModel(this, repo, appState, dialog, shell);
        ObjectMenu.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ObjectMenuViewModel.Chosen) or nameof(ObjectMenuViewModel.IsZeroSelected))
            {
                RefreshSubjectField();
                if (Active is CurrentObjectsViewModel list)
                {
                    list.RefreshObjectFilterAvailability();
                }
            }
        };
        _shell = shell;
        _toolPicker = () => new ToolPickViewModel(repo, appState, dialog, shell);
        appState.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IAppState.CurrentSubjectName) && ToolId is null)
            {
                LabourTool.DisplayName = ToolName;
                OnPropertyChanged(nameof(ToolName));
            }
        };
    }

    // ==================== Поле «Орудие:» (задание пользователя, 27.10.2026) ====================
    //
    // После «Субъекта:» в верхней строке, по его образцу. По умолчанию орудие – текущий субъект; выбрать можно любую фактическую вещь
    // (окно выбора ToolPickViewModel: «Выбрать», «Назад»). Одно на все пункты окна, как «Субъект:». Орудие воздействует на объекты
    // действия: его берёт служебный акт «Начислить труд» по «Работе выполнена» (LabourTool).

    /// <summary>Выбранное орудие (ключ объекта); null – по умолчанию, текущий субъект.</summary>
    public int? ToolId { get; private set; }

    private string _toolName = string.Empty;

    /// <summary>Подпись поля: выбранная вещь либо имя текущего субъекта.</summary>
    public string ToolName => ToolId is null ? _appState?.CurrentSubjectName ?? string.Empty : _toolName;

    /// <summary>Орудие выбрано (не по умолчанию) – крестик возвращает текущего субъекта.</summary>
    public bool HasOwnTool => ToolId is not null;

    /// <summary>Открыть окно выбора орудия.</summary>
    public void PickTool()
    {
        if (ChooseTool() is { } pick)
        {
            var (id, name) = pick;
            // ВЫБРАН САМ ТЕКУЩИЙ СУБЪЕКТ – это умолчание: поле без жёлтого фона и крестика (решение пользователя, 27.10.2026).
            var current = _appState?.CurrentSubjectId
                          ?? (_repo?.FindId("Справочник субъектов", "Имя", _appState?.CurrentSubjectName ?? string.Empty) is { } f and not DBNull
                              ? Convert.ToInt32(f) : 0);
            if (current != 0 && _repo is not null && _repo.SubjectsOfObjects(new[] { id }).TryGetValue(id, out var subject)
                && subject == current)
            {
                SetTool(null);
            }
            else
            {
                SetTool(id, name);
            }
        }
    }

    internal (int Id, string Name)? ChooseTool()
    {
        if (_toolPicker is null || _shell is null)
            return null;

        var pick = _toolPicker();
        return _shell.ShowModal(pick, blocksMenu: false) == true && pick.ChosenId is int id
            ? (id, pick.ChosenName)
            : null;
    }

    /// <summary>Поставить орудие (null – по умолчанию).</summary>
    public void SetTool(int? id, string name = "")
    {
        ToolId = id;
        _toolName = id is null ? string.Empty : name;
        AL.Data.LabourTool.ObjectId = id;
        LabourTool.DisplayName = ToolName;
        OnPropertyChanged(nameof(ToolId));
        OnPropertyChanged(nameof(ToolName));
        OnPropertyChanged(nameof(HasOwnTool));
    }

    internal bool ContainsSubjectObjects(IEnumerable<int> ids)
        => _repo is not null && _repo.SubjectsOfObjects(ids.ToArray()).Count > 0;

    public bool CanDropSubjectObject(int objectId)
        // Перетаскивание доступно для собственного поля субъекта и для поля контрагента.
        // Окно выбора контрагента и его порядок остаются без изменений.
        => _repo is not null && (OwnSubjectTip is not null || Active is CurrentObjectsViewModel { ShowCounterpartyBar: true })
           && _repo.SubjectsOfObjects(new[] { objectId }).ContainsKey(objectId);

    /// <summary>Принять объект-субъект, перетащенный на поле «Субъект».</summary>
    public bool TryDropSubjectObject(int objectId)
    {
        if (!CanDropSubjectObject(objectId)
            || _repo is null
            || !_repo.SubjectsOfObjects(new[] { objectId }).TryGetValue(objectId, out var subjectId)
            || _repo.GetSubjectById(subjectId) is not { } subject)
            return false;

        if (Active is ExchangeObjectsViewModel exchange)
        {
            exchange.AdoptSubjectObject(subject.Id, subject.Name);
            Pull();
        }
        else
        {
            SetHostSubject(subject.Id, subject.Name);
        }
        return true;
    }

    /// <summary>Принять орудие, перетащенное на поле «Орудие».</summary>
    public bool TryDropToolObject(int objectId)
    {
        if (_repo is null || ObjectMenu is null
            || _repo.GetObjectsInfo(new[] { objectId }).FirstOrDefault() is not { Planned: false, IsAbstract: false } info
            || string.IsNullOrWhiteSpace(info.Name)
            || ToolPickViewModel.IsMoney(info.Amounts))
            return false;

        var subjects = _repo.SubjectsOfObjects(new[] { objectId });
        if (subjects.TryGetValue(objectId, out var ownerId))
        {
            var currentId = _appState?.CurrentSubjectId
                            ?? (_appState is not null
                                && _repo.FindId("Справочник субъектов", "Имя", _appState.CurrentSubjectName) is { } raw and not DBNull
                                    ? Convert.ToInt32(raw) : 0);
            // Перетаскивание текущего субъекта означает то же умолчание, что и выбор
            // его в окне орудий: текущее лицо, без отдельного орудия и жёлтой отметки.
            if (currentId > 0 && ownerId == currentId)
            {
                SetTool(null);
                return true;
            }
        }

        var isSubject = subjects.ContainsKey(objectId);
        var isLabourTool = _repo.GetArticles(new[] { objectId }).TryGetValue(objectId, out var article)
                           && article == AL.Data.ObjectArticle.Tools;
        if (!isSubject && !isLabourTool
            && (_dialog is null || !_dialog.Confirm("Операция запишет время воздействие орудия на предметы. Вы уверены в выборе?")))
            return false;

        SetTool(objectId, info.Name);
        return true;
    }

    /// <summary>Крестик: орудие – снова текущий субъект.</summary>
    public void ResetTool() => SetTool(null);

    /// <summary>
    /// ОРУДИЕ – ЖИВОЙ ПРЕЕМНИК (перед действием и при приходе в окно): орудие меняет версию с каждым актом труда и всяким «Изменить»;
    /// ушло без преемника (удалено, передано) – снова текущий субъект.
    /// </summary>
    public void RefreshTool()
    {
        if (ToolId is not int id || _repo is null)
        {
            return;
        }

        if (_repo.FindLiveSuccessor(id) is int live)
        {
            if (live != id)
            {
                SetTool(live, _toolName);
            }
        }
        else
        {
            SetTool(null);
        }
    }

    protected override void AfterArrive()
    {
        RefreshTool();
        OnPropertyChanged(nameof(ToolName));
    }

    // ==================== «Субъект:» новой кнопки (задание пользователя, 27.10.2026) ====================

    /// <summary>«Добавить» новой кнопки: субъект не выбран – добавление, выбран – получение от него.</summary>
    protected override string? OwnSubjectTip => ObjectMenu?.OperationKind switch
    {
        ObjectMenuKind.Add => "Отправитель (не выбран – добавление)",
        ObjectMenuKind.Delete => "Получатель (не выбран – удаление)",
        _ => "Выбор субъекта учитывается при приёме и отправке с участием нулевого объекта",
    };

    protected override bool PickOwnSubject()
    {
        if (_repo is null || _shell is null || _dialog is null)
        {
            return false;
        }

        var panel = new AL.Views.SubjectPickPanel(_repo, _shell, _dialog);
        if (_shell.ShowModal(panel) != true || panel.ChosenId == 0)
        {
            return false;
        }

        SetHostSubject(panel.ChosenId, panel.ChosenName);
        return true;
    }

    public override void RefreshTexts()
    {
        base.RefreshTexts();
        ObjectMenu?.RefreshTexts();
    }

    // ==================== МЕСТА ХРАНЕНИЯ (задание пользователя, 11.10.2026; см. AL.Data.ObjectStorage) ====================
    //
    // Объекты разных мест в одной таблице не показываются: внизу верхней таблицы – ярлыки мест, первым основной (объекты с пустым
    // полем; удалить нельзя, переименовать можно). Ярлык общий для всех пунктов окна – как поле «Субъект:».

    /// <summary>Ярлыки: первым основной, затем места базы в порядке ярлыков (новый встаёт, куда добавили; 22.10.2026).</summary>
    public System.Collections.ObjectModel.ObservableCollection<StoragePlaceTab> PlaceTabs { get; } = new();

    private string _selectedPlace = string.Empty;

    /// <summary>Открытый ярлык: значение поля (пусто – основной).</summary>
    public string SelectedPlace
    {
        get => _selectedPlace;
        set
        {
            var v = AL.Data.ObjectStorage.Norm(value);
            if (AL.Data.ObjectStorage.Same(v, _selectedPlace))
            {
                return;
            }

            _selectedPlace = v;
            OnPropertyChanged();
            foreach (var t in PlaceTabs)
            {
                t.IsSelected = AL.Data.ObjectStorage.Same(t.Value, v);
            }

            PlaceChanged?.Invoke();
        }
    }

    /// <summary>Сменился открытый ярлык – список перечитывается.</summary>
    public event Action? PlaceChanged;

    /// <summary>Перестроить ярлыки по базе (только при отличии – разметка не мигает); пропавший открытый – основной.</summary>
    public void UpdatePlaceTabs(string mainName, IReadOnlyList<string> places)
    {
        var wanted = new List<StoragePlaceTab> { new(string.Empty, mainName) };
        wanted.AddRange(places.Select(p => new StoragePlaceTab(p, p)));
        if (wanted.Count == PlaceTabs.Count
            && wanted.Zip(PlaceTabs).All(x => x.First.Value == x.Second.Value && x.First.Caption == x.Second.Caption))
        {
            return;
        }

        PlaceTabs.Clear();
        foreach (var t in wanted)
        {
            t.IsSelected = AL.Data.ObjectStorage.Same(t.Value, _selectedPlace);
            PlaceTabs.Add(t);
        }

        if (!PlaceTabs.Any(t => t.IsSelected))
        {
            _selectedPlace = string.Empty;
            PlaceTabs[0].IsSelected = true;
            OnPropertyChanged(nameof(SelectedPlace));
        }
    }
}

/// <summary>Ярлык места хранения: значение поля (пусто – основное место) и подпись.</summary>
public sealed partial class StoragePlaceTab : ObservableObject
{
    public StoragePlaceTab(string value, string caption)
    {
        Value = value;
        Caption = caption;
    }

    public string Value { get; }

    public string Caption { get; }

    public bool IsMain => Value.Length == 0;

    // Подсказка – «Место» у всех ярлыков.
    public string Tip => Lang.T("Место");

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>«3. ВЫБРАТЬ ОПЕРАЦИЮ» – то же для окон выбора операции.</summary>
public sealed class OperationChooserViewModel : ActionHostViewModel
{
    public override string HelpTopic => "Операции Системы";

    public OperationChooserViewModel(IReadOnlyList<ActionEntry> entries)
        : base("3. Выбрать операцию", "Выбрать операцию: действие", entries)
    {
    }
}
