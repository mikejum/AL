using System.Collections.ObjectModel;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// View-модель главного окна. Хранит дерево навигации (левое меню) и
/// содержимое выбранного пункта, показываемое в правой панели.
/// </summary>
public partial class MainViewModel : ObservableObject
{
    public MainViewModel(
        OperationsViewModel operations,
        ReportsViewModel reports,
        SettingsViewModel settings,
        IAppState appState,
        IShellHost shell,
        IDialogService dialog,
        IReferenceRepository repo)
    {
        AppState = appState;
        _repo = repo;
        Shell = shell;
        Dialog = dialog;
        _settings = settings;
        // Значок «дерево» из таблицы раздела ведёт на страницу «Свойства» (07.10.2026).
        settings.Properties.RevealRequested += GoToProperties;
        _reports = reports;

        Nodes = new ObservableCollection<NavItemViewModel>
        {
            // «I. ДЕЙСТВИЯ», «II. ОТЧЁТЫ», «III. НАСТРОЙКА» (решение пользователя, 28.10.2026; с 09.10.2026 отчёты были в «Действиях»).
            operations,
            reports,
            settings
        };

        // Те же разделы и номера, что в MainWindow.OnWindowPreviewKeyDown.
        string[] menuModifiers = ["Alt", "Ctrl+Shift", "Ctrl+Alt"];
        for (int section = 0; section < Nodes.Count; section++)
        {
            var items = Nodes[section].Children;
            for (int position = 0; position < items.Count; position++)
                items[position].MenuShortcut = $"{menuModifiers[section]}+{position + 1}";
        }

        // Нумерация РАЗДЕЛОВ римскими цифрами (подпункты внутри — арабскими). Меняет только подпись
        // в меню (MenuTitleOverride), не заголовки окон/ключи настроек (Title).
        // БЕЗ ПОДПИСИ КЛАВИШ (решение пользователя, 07.10.2026; с 06.10.2026 были «(Ctrl+№)» и т. д.) – клавиши работают.
        operations.MenuTitleOverride = "I. " + operations.MenuTitle;
        reports.MenuTitleOverride = "II. " + reports.MenuTitle;   // «II. Отчёты» – свой раздел (28.10.2026)
        settings.MenuTitleOverride = "III. " + settings.MenuTitle;

        // «Умолчания» и «Коэффициенты» – кнопками в «Свойствах» (решение пользователя, 28.10.2026).
        settings.Properties.OpenDefaults = () => GoToSettingsPage(settings.Defaults);
        settings.Objects.OpenFactors = GoToPricePage;
        // У обоих – «Назад» слева внизу, навигация следом (решение пользователя, 28.10.2026): в предыдущее окно.
        settings.Defaults.PageBack = GoBack;
        settings.PriceObjects.PageBack = GoBack;
        settings.PriceObjects.ShowBackButton = true;

        // Переход «в настройки» из «Отчётов сохранённых»: открыть «Остатки-обороты»,
        // предзаполнив выбранным отчётом (в строке сохранения — его название).
        reports.SavedReports.RequestEditSettings = OpenReportSetup;

        // «ОТЧЁТЫ ПОЛЬЗОВАТЕЛЯ» – ПЕРВОЕ ОКНО «ОСТАТКОВ И ОБОРОТОВ» (решение пользователя, 12.10.2026): «Настроить» с Ctrl – без
        // привязки, «Добавить» – новый отчёт; «Назад» с первой страницы настройки – обратно в список.
        reports.SavedReports.RequestUnboundSettings = () => OpenSetup(s => s.StartUnbound());
        reports.Setup.BackToList = () => Navigate(reports.SavedReports);

        // Синхронизацию с «чужими» включили или сняли – «4. Выбрать документ» оживает или притухает (07.10.2026).
        appState.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IAppState.SyncWithCounterparties))
            {
                RefreshAvailability();
            }
        };

        // Смена действия в окне выбора (список у кнопки, Alt+№) – обычный переход по меню.
        operations.Objects.NavigateRequested += target => Navigate(target);
        operations.OperationsHost.NavigateRequested += target => Navigate(target);

        // Кнопка «назад» доступна, пока есть куда возвращаться: открыто окно поверх страницы
        // либо в истории есть страница. Признак окна живёт в хосте — слушаем его.
        if (shell is System.ComponentModel.INotifyPropertyChanged watched)
        {
            watched.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(IShellHost.IsModalActive))
                {
                    OnPropertyChanged(nameof(CanGoBack));

                    // Окно действия закрылось – объект мог появиться: пункты меню оживают.
                    if (!shell.IsModalActive)
                    {
                        RefreshAvailability();
                    }
                }
            };
        }

        // ДОСТУПНОСТЬ ПУНКТОВ – по базе (решение пользователя, 26.09.2026); очистка базы возвращает
        // меню в начальное положение.
        DataEvents.DatabaseCleared += () =>
        {
            _everObjects = false;
            _everPlanned = false;
            RefreshAvailability();
        };
        RefreshAvailability();

        // При запуске показывается ПОМОЩЬ «О программе»: с неё удобно начать, а пункты
        // меню при этом не выделены — пользователь выбирает сам.
        SelectedContent = HelpHome;
    }

    private readonly IReferenceRepository _repo;

    /// <summary>Репозиторий – для области чтения при сборке правого меню (MainWindow.DropTargetsOf).</summary>
    public IReferenceRepository Repo => _repo;

    /// <summary>
    /// Объекты (и плановые объекты) в базе уже были. ПРИЗНАКИ ТОЛЬКО ВЗВОДЯТСЯ – до очистки базы
    /// (решение пользователя: пункты не должны притухать случайно, во время работы). Строки
    /// «Объектов» и так удаляет только очистка, а сбой чтения базы пункты не гасит.
    /// </summary>
    private bool _everObjects;
    private bool _everPlanned;

    /// <summary>
    /// ПРИТУШИТЬ ПУНКТЫ, С КОТОРЫМИ НА ЭТОЙ БАЗЕ ЕЩЁ НЕЧЕГО ДЕЛАТЬ (решение пользователя,
    /// 26.09.2026). На пустой базе доступны «Добавить», «Удалить» (в т.ч. отрицательный плановый
    /// объект), «Передать/Получить» (29.09.2026), «Одобрить/Отклонить» и вся «Настройка»; прочие пункты оживают с первым объектом, «Актуализировать» и
    /// «Плановые объекты» – с первым плановым.
    /// </summary>
    public void RefreshAvailability()
    {
        if (!_everObjects || !_everPlanned)
        {
            try
            {
                var (any, planned) = _repo.ObjectPresence();
                _everObjects |= any;
                _everPlanned |= planned;
            }
            catch (Exception ex)
            {
                // ПЕРЕСТРАХОВКА: база не ответила – ничего не гасим.
                DebugLog.Write($"доступность пунктов меню не проверена: {ex.Message}");
                _everObjects = true;
                _everPlanned = true;
            }
        }

        const string firstObject = "Пункт станет доступен после добавления первого объекта";
        const string firstPlanned = "Пункт станет доступен после появления первого планового объекта";
        const string noSync = "Пункт доступен при включённом обмене извещениями с «чужими» (Параметры системы)";
        foreach (var section in Nodes)
        {
            if (ReferenceEquals(section, _settings))
            {
                continue;
            }

            // Окна действий живут в окнах выбора (07.10.2026): притушенные – пункты их списка.
            foreach (var item in section.Children.SelectMany(c => c is ActionHostViewModel h ? h.ExecutionActions : new[] { c }))
            {
                var needsPlanned = item is ActualizeObjectsViewModel;
                // «7. Извещения» – всегда: извещение контрагента можно принять и на пустой базе
                // (решение пользователя, 26.09.2026).
                // «Передать/Получить» – тоже: первой операцией можно получить объекты от контрагента
                // (решение пользователя, 29.09.2026).
                var always = item is AddObjectsViewModel || item.GetType() == typeof(DeleteObjectsViewModel)
                             || item is FormsViewModel   // «5. Формы» – лист можно готовить и на пустой базе (14.10.2026)
                             || item is DealListViewModel || item is TransferObjectsViewModel;
                var dimmed = !always && (needsPlanned ? !_everPlanned : !_everObjects);
                item.IsDimmed = dimmed;
                item.DimmedTip = dimmed ? Lang.T(needsPlanned ? firstPlanned : firstObject) : null;

                // «4. ВЫБРАТЬ ДОКУМЕНТ» – ТОЛЬКО ПРИ СИНХРОНИЗАЦИИ С «ЧУЖИМИ» (решение пользователя, 07.10.2026): документы
                // ходят лишь при синхронизированном учёте (галочка «Параметров системы»).
                if (item is DealListViewModel && !AppState.SyncWithCounterparties)
                {
                    item.IsDimmed = true;
                    item.DimmedTip = Lang.T(noSync);
                }
            }

            // Окно выбора притушено, только когда притушены все его действия.
            foreach (var host in section.Children.OfType<ActionHostViewModel>())
            {
                var dimmed = host.Actions.All(a => a.IsDimmed);
                host.IsDimmed = dimmed;
                host.DimmedTip = dimmed ? Lang.T(firstObject) : null;
            }
        }

        // Окно под пунктом меню (настройка «Остатков и оборотов», 12.10.2026) доступно, когда доступен его пункт.
        _reports.Setup.IsDimmed = _reports.Setup.MenuOwner?.IsDimmed ?? false;
        _reports.Setup.DimmedTip = _reports.Setup.MenuOwner?.DimmedTip;
    }

    /// <summary>Раздел «Отчёты» — нужен для перехода к настройке отчёта из «Сохранённых».</summary>
    private readonly ReportsViewModel _reports;

    /// <summary>Раздел «Отчёты» — для переходов на его страницы из встроенных окон (см. DealListViewModel.OpenOperations).</summary>
    public ReportsViewModel Reports => _reports;

    /// <summary>
    /// Режим фильтрации по требованию (см. ReportViewModelBase.LoadOnDemandMode):
    /// запоминается между сеансами; включение очищает таблицы всех таких окон – дальше они заполняются по «Показать».
    /// </summary>
    public bool OnDemandLoad
    {
        get => UserSettings.Current.LoadOnDemand;
        set
        {
            if (UserSettings.Current.LoadOnDemand == value)
            {
                return;
            }

            UserSettings.Current.LoadOnDemand = value;
            UserSettings.Current.Save();
            OnPropertyChanged();
            if (value)
            {
                foreach (var page in OnDemandPages())
                {
                    page.ClearForDemand();
                }
            }
            else if (SelectedContent is { SupportsOnDemand: true } and IOnDemandPage shown)
            {
                // Сняли флажок – показанная таблица заполняется по установленным отборам сразу (решение пользователя,
                // 09.10.2026); прочие окна прочтут список сами при открытии, как прежде.
                shown.ShowOnDemand();
            }
        }
    }

    /// <summary>Окна с выборкой по запросу – действия окон выбора и прочие пункты меню.</summary>
    private IEnumerable<IOnDemandPage> OnDemandPages()
        => Nodes.SelectMany(n => n.Children)
            .SelectMany(c => c is ActionHostViewModel host ? host.Actions : new[] { c })
            .Where(p => p.SupportsOnDemand)
            .OfType<IOnDemandPage>()
            .Distinct();

    /// <summary>«Показать» в шапке: прочитать список показанного окна по его отборам.</summary>
    [RelayCommand]
    private void ShowOnDemand()
    {
        if (SelectedContent is { SupportsOnDemand: true } and IOnDemandPage page)
        {
            page.ShowOnDemand();
        }
    }

    /// <summary>
    /// ПОРЯДОК ПОСТРОЕНИЯ ЗАПОМИНАЕМЫХ ОКОН ЗАРАНЕЕ (этап 2, 08.10.2026; см. Views/PageCache): сперва самые ходовые –
    /// «1. Выбрать объект», «2. Выбрать операцию», «3. Остатки и обороты»; затем остальные запоминаемые.
    /// </summary>
    public IEnumerable<NavItemViewModel> PrebuildOrder()
    {
        var ops = (OperationsViewModel)Nodes[0];
        var first = new NavItemViewModel[]
        {
            ops.Objects, ops.OperationsHost,
            _reports.Setup,
            _settings.Defaults, _settings.PriceObjects,   // окна без пункта меню (28.10.2026)
        };
        var rest = Nodes.SelectMany(n => n.Children).Where(c => c.KeepsView && !first.Contains(c));
        return first.Concat(rest).ToList();
    }

    /// <summary>Открыть настройку «Остатков и оборотов» (второе окно) с настройками выбранного отчёта, привязанную к нему.</summary>
    private void OpenReportSetup(SavedReport report) => OpenSetup(s => s.BindTo(report));

    /// <summary>
    /// ВО ВТОРОЕ ОКНО «ОСТАТКОВ И ОБОРОТОВ» (12.10.2026): своего пункта у настройки нет – подсвечен «3. Остатки и обороты»
    /// (MenuOwner). Подготовка – ДО перехода: переход ставит первую страницу, а LoadFrom страницу не трогает.
    /// </summary>
    private void OpenSetup(Action<BalanceReportSetupViewModel> prepare)
    {
        _reports.IsExpanded = true;   // раскрыть «Отчёты»
        ProgrammaticSelection = _reports.SavedReports;
        prepare(_reports.Setup);
        Navigate(_reports.Setup);
    }

    /// <summary>Раздел «Настройка» — нужен для перехода к «Субъектам» из левой панели.</summary>
    private readonly SettingsViewModel _settings;

    /// <summary>Общее состояние приложения (в т.ч. текущий субъект).</summary>
    public IAppState AppState { get; }

    /// <summary>
    /// Диалоги окна. Нужны немногим: сама оболочка вопросов не задаёт, их задают экраны. Но
    /// быстрым переходам по клавише спросить некого — экран, с которого уходят, о переходе не
    /// знает (см. вопрос «Операция не завершена. Выйти?» в MainWindow).
    /// </summary>
    public IDialogService Dialog { get; }

    /// <summary>Хост встроенных окон правой панели (форма добавления, сообщения).</summary>
    public IShellHost Shell { get; }

    /// <summary>Корневые пункты дерева меню.</summary>
    public ObservableCollection<NavItemViewModel> Nodes { get; }

    /// <summary>Страница меню по типу — для переходов из других окон (архив ↔ операции).</summary>
    public T? FindPage<T>() where T : NavItemViewModel => FindPageIn<T>(Nodes);

    /// <summary>
    /// СТРАНИЦА ТОЧНО ЭТОГО ТИПА, А НЕ НАСЛЕДНИКА. «16. Исправить» и «17. Отменить» — наследники
    /// «Операций» и стоят в меню раньше (раздел «I. Действия»): поиск «первого подходящего» уводил
    /// переход «Перейти к операциям» в «Исправить» (найдено 13.09.2026).
    /// </summary>
    public static T? FindPageIn<T>(IEnumerable<NavItemViewModel> nodes) where T : NavItemViewModel
    {
        // Окна действий живут в окнах выбора, вне дерева (07.10.2026) – ищем и там.
        var all = nodes.SelectMany(n => n.Children)
            .SelectMany(c => c is ActionHostViewModel host ? host.ExecutionActions.Prepend(c) : new[] { c })
            .Concat(nodes).ToList();
        return all.OfType<T>().FirstOrDefault(p => p.GetType() == typeof(T)) ?? all.OfType<T>().FirstOrDefault();
    }

    /// <summary>Содержимое выбранного пункта (показывается в правой панели).</summary>
    [ObservableProperty]
    private NavItemViewModel? _selectedContent;

    /// <summary>
    /// Перечитать надписи открытой страницы после смены языка. Дерево меню обходит окно
    /// (см. MainWindow.OnLanguageSwitched); открытая страница может в дереве и не лежать —
    /// «О программе», встроенные окна, — поэтому ей уведомление шлём отдельно.
    /// </summary>
    public void RefreshSelectedTexts()
    {
        SelectedContent?.RefreshTexts();
        OnPropertyChanged(nameof(SelectedContent));
    }

    /// <summary>
    /// ПОДСВЕТКА «AL» ХОДИТ ВМЕСТЕ СО СТРАНИЦЕЙ (решение пользователя, 23.09.2026; тест 82,
    /// HelpHomeSelectionTests). Название программы в шапке левой панели — такой же пункт, как
    /// пункты меню: показана «О программе» — выделен «AL», а пункты дерева погашены; открыт пункт
    /// меню — «AL» гаснет. Ставится при ЛЮБОЙ смене правой панели (щелчок по «AL», запуск,
    /// «Назад»), а не только в ShowHelpHome. Снятие выделения с пункта дерево сообщает как
    /// «выбрано ничего» — обработчик оболочки такое не трогает.
    /// </summary>
    partial void OnSelectedContentChanged(NavItemViewModel? value)
    {
        OnPropertyChanged(nameof(CanGoBack));   // у страницы со своим «Назад» (IBackStep) возврат есть всегда
        var home = ReferenceEquals(value, HelpHome);
        HelpHome.IsSelected = home;
        if (home)
        {
            Deselect(Nodes);
        }
    }

    private static void Deselect(IEnumerable<NavItemViewModel> nodes)
    {
        foreach (var node in nodes)
        {
            if (node.IsSelected)
            {
                node.IsSelected = false;
            }

            Deselect(node.Children);
        }
    }

    // ==================== Память меню между сеансами ====================

    /// <summary>
    /// СНИМОК МЕНЮ ДЛЯ СЛЕДУЮЩЕГО СЕАНСА (решение пользователя, 23.09.2026; тест 84,
    /// MenuMemoryTests): выделенный пункт и раскрытые ветви — путями от корня по Title. Выделение
    /// берём у ДЕРЕВА, а не у правой панели: у пунктов-справочников там показана таблица-владелец,
    /// а не сам пункт. Ничего не выделено — открыта «О программе», путь пуст. Прокрутку в снимок
    /// вписывает окно (см. MainWindow.OnWindowClosing).
    /// </summary>
    public MenuMemory CaptureMenu()
    {
        var memory = new MenuMemory();
        CollectMenu(Nodes, new List<string>(), memory);
        return memory;
    }

    private static void CollectMenu(IEnumerable<NavItemViewModel> nodes, List<string> path, MenuMemory memory)
    {
        foreach (var node in nodes)
        {
            path.Add(node.Title);
            if (node.IsSelected)
            {
                memory.Selected = new List<string>(path);
            }

            if (node.IsExpanded && node.Children.Count > 0)
            {
                memory.Expanded.Add(new List<string>(path));
            }

            CollectMenu(node.Children, path, memory);
            path.RemoveAt(path.Count - 1);
        }
    }

    /// <summary>
    /// ВОССТАНОВИТЬ МЕНЮ ПРОШЛОГО СЕАНСА: раскрыть ветви и перейти к пункту тем же путём, что и
    /// щелчок по нему (Navigate — страница, выделение, предки). Пути, которых в дереве больше нет,
    /// молча пропускаются; нет пункта — остаёмся на «О программе» (как при первом запуске).
    /// </summary>
    public void RestoreMenu(MenuMemory? memory)
    {
        if (memory is null)
        {
            foreach (var branch in Nodes.Where(node => node.Children.Count > 0))
                branch.IsExpanded = true;
            return;
        }

        foreach (var path in memory.Expanded)
        {
            if (FindByPath(path) is { } branch)
            {
                branch.IsExpanded = true;
            }
        }

        if (memory.Selected.Count > 0 && FindByPath(memory.Selected) is { } node)
        {
            Navigate(node);
        }
    }

    private NavItemViewModel? FindByPath(IReadOnlyList<string> path)
    {
        IReadOnlyList<NavItemViewModel> level = Nodes;
        NavItemViewModel? found = null;
        foreach (var title in path)
        {
            found = level.FirstOrDefault(n => string.Equals(n.Title, title, StringComparison.Ordinal));
            if (found is null)
            {
                return null;
            }

            level = found.Children;
        }

        return found;
    }

    /// <summary>
    /// Перед сменой правой панели: если уходим С ДЕРЕВА структуры с несохранёнными правками —
    /// спросить, сохранять ли (пользователь просил напоминание). Здесь, а не в Navigate, чтобы
    /// срабатывало при ЛЮБОЙ смене панели (меню, «О программе» и т. п.). Уход через «Назад»
    /// самого дерева обрабатывается в его команде Back.
    /// </summary>
    partial void OnSelectedContentChanging(NavItemViewModel? oldValue, NavItemViewModel? newValue)
    {
        if (ReferenceEquals(oldValue, newValue))
        {
            return;
        }

        // ИСТОРИЯ СТРАНИЦ — здесь, в единственном месте смены правой панели (переходов по меню
        // несколько, и все они проходят через это свойство). Возврат по истории сам в неё не
        // пишет (_goingBack), иначе «назад» ходило бы между двумя последними страницами.
        if (!_goingBack && oldValue is not null)
        {
            // Открытые на странице окна, не блокирующие меню (уход по меню их закрывает), – запомнить для возврата.
            var windows = Shell.IsMenuBlocked ? Array.Empty<object>()
                : Shell.Overlays.TakeWhile(w => w is IReturnableWindow).ToArray();
            if (windows.Length > 0)
            {
                _historyWindows[oldValue] = windows;
            }
            else
            {
                _historyWindows.Remove(oldValue);
            }

            _history.Add(oldValue);
            if (_history.Count > HistoryLimit)
            {
                _history.RemoveAt(0);
            }

            OnPropertyChanged(nameof(CanGoBack));
        }

        switch (oldValue)
        {
            case BalanceReportSetupViewModel reportSetup:
                reportSetup.DiscardUnsavedChanges();
                break;
            case ReferenceNavViewModel nav:
                nav.PromptSaveIfDirty();
                break;
            case PropertiesViewModel properties:
                properties.PromptSaveIfDirty();
                break;
            case DefaultsViewModel defaults:
                defaults.PromptSaveIfDirty();
                break;
        }
    }

    /// <summary>Перейти к пункту меню.</summary>
    /// <summary>Страница помощи «О программе» — она же показывается при запуске.</summary>
    public HelpPageViewModel HelpHome { get; } = new();

    // ==================== Возврат в предыдущее окно ====================

    /// <summary>Сколько страниц помним. Больше и не нужно: возврат — шаг назад, а не журнал.</summary>
    private const int HistoryLimit = 32;

    /// <summary>Показанные страницы, последняя — предыдущая (см. OnSelectedContentChanging).</summary>
    private readonly List<NavItemViewModel> _history = new();

    /// <summary>Идёт возврат: такой переход в историю не пишется.</summary>
    private bool _goingBack;

    /// <summary>
    /// Есть ли куда вернуться. ОКНО СЧИТАЕТСЯ ПЕРВЫМ: пока поверх страницы открыто встроенное
    /// окно, «назад» закрывает его, а не уводит со страницы.
    /// </summary>
    public bool CanGoBack => Shell.IsModalActive || SelectedContent is IBackStep || _history.Count > 0;

    /// <summary>
    /// ВЕРНУТЬСЯ В ПРЕДЫДУЩЕЕ ОКНО. Открыто встроенное окно — закрываем его (под ним и есть то,
    /// откуда пришли: показ окон блокирующий, вызвавший код ждёт под ними). Окна нет — возвращаем
    /// прежнюю страницу тем же приёмом, что и все программные переходы: пометка «выделили
    /// программой», переход, выделение пункта в меню.
    /// </summary>
    public void GoBack()
    {
        if (Shell.IsModalActive)
        {
            // Окно со своим «Назад» (IBackStep) – тот же шаг, иначе окно закрывается.
            var top = Shell.OverlayContent;
            var correspondence = top as CorrespondenceViewModel
                ?? (top as System.Windows.FrameworkElement)?.DataContext as CorrespondenceViewModel;
            if (correspondence?.ReturnToPreviousPageOnBack == true)
            {
                correspondence.PreviousPageReturnRequested = true;
            }

            if ((top as IBackStep ?? (top as System.Windows.FrameworkElement)?.DataContext as IBackStep) is { } window)
            {
                window.StepBack();
            }
            else
            {
                Shell.CloseModal(false);
            }

            return;
        }

        // Страница с окнами внутри (настройка «Остатков и оборотов») – её «Назад», а не история меню.
        if (SelectedContent is IBackStep page)
        {
            page.StepBack();
            return;
        }

        if (_history.Count == 0)
        {
            return;
        }

        var node = _history[_history.Count - 1];
        _history.RemoveAt(_history.Count - 1);
        var windows = _historyWindows.TryGetValue(node, out var kept) ? kept : null;
        _historyWindows.Remove(node);

        _goingBack = true;
        try
        {
            ProgrammaticSelection = node;
            Navigate(node);
        }
        finally
        {
            _goingBack = false;
            OnPropertyChanged(nameof(CanGoBack));
        }

        // ОКНА, ОТКРЫТЫЕ НА СТРАНИЦЕ ПРИ УХОДЕ (20.10.2026) – снова поверх неё, тем же экземпляром и на том же месте.
        if (windows is { Count: > 0 } && ReferenceEquals(SelectedContent, node))
        {
            ReopenWindows(windows, 0);
        }
    }

    /// <summary>
    /// Открыть окна по очереди снизу вверх: каждое следующее – изнутри предыдущего (показ окна ждёт его закрытия), отложенно, когда
    /// страница выбрана. Приоритет Send восстанавливает всю стопку до отрисовки нижнего окна.
    /// </summary>
    private void ReopenWindows(IReadOnlyList<object> windows, int index)
    {
        if (index >= windows.Count)
        {
            return;
        }

        System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (index > 0 && !ReferenceEquals(Shell.OverlayContent, windows[index - 1]))
            {
                return;   // нижнее окно уже закрыли – верхние не открываем
            }

            ReopenWindows(windows, index + 1);
            Shell.ShowModal(windows[index], blocksMenu: false);
        }), System.Windows.Threading.DispatcherPriority.Send);
    }

    /// <summary>
    /// Встроенные окна, открытые на странице при уходе с неё по меню (снизу вверх, до первого без признака IReturnableWindow): возврат на
    /// страницу открывает их снова (замечание пользователя, 20.10.2026).
    /// </summary>
    private readonly Dictionary<NavItemViewModel, IReadOnlyList<object>> _historyWindows = new();

    /// <summary>
    /// ПОСМОТРЕТЬ ЦЕНУ ОБЪЕКТА: перейти в «Настройка → Цены и коэффициенты» и встать на строку с
    /// этим названием. МЕНЮ ПЕРЕКЛЮЧАЕТСЯ (решение пользователя, 13.09.2026): прежде таблица
    /// открывалась окном поверх страницы операции, а в меню оставался подсвечен её пункт — ты в
    /// справочнике, а подсвечено «9. Изменить». Приём тот же, что у перехода в «Справочник
    /// субъектов» (см. OpenSubjectSelection): страница и пункт меню.
    /// </summary>
    public void OpenObjectPrice(string? name, bool edit = false)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        // ЦЕНА – В «ЦЕНАХ И КОЭФФИЦИЕНТАХ» (решение пользователя, 06.10.2026): свой пункт меню «Настройки»; с 07.10.2026
        // пункт – сама таблица (дерева нет), запись открывается в ней, а не встроенным окном.
        GoToPriceRecord(name, edit, AL.Data.PriceCatalog.Price);
    }

    /// <summary>
    /// ПОСМОТРЕТЬ (или поправить) ВАЛЮТУ ОБЪЕКТА: «Валюта» – столбец справочника объектов, показанный в «Ценах и
    /// коэффициентах», – переход туда же, что и за ценой, на запись этого названия. МЕНЮ ПЕРЕКЛЮЧАЕТСЯ (решение
    /// пользователя, 13.09.2026); вернуться – «Назад» главного окна.
    /// </summary>
    public void OpenObjectCurrency(string? name, bool edit = false)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        GoToPriceRecord(name, edit, AL.Data.PriceCatalog.Currency);
    }

    /// <summary>
    /// Перейти на пункт «Настройка → Цены и коэффициенты» и встать на запись названия; <paramref name="edit"/> – сразу
    /// правка записи (в форме – поле <paramref name="field"/>). Фокус и правку ставит окно таблицы при показе.
    /// </summary>
    private void GoToPriceRecord(string name, bool edit, string field)
    {
        var table = _settings.PriceObjects;

        // Пришли «за конкретной записью» – отбор прошлого захода снимаем: под ним нужной записи могло не оказаться.
        table.SearchText = string.Empty;
        GoToPricePage();   // переход перечитывает таблицу – встаём на запись после него

        table.SelectByUnique(name);
        table.FocusSelectedOnShow = table.SelectedRow is not null;
        table.EditSelectedOnShow = edit && table.SelectedRow is not null;
        table.EditFieldOnShow = edit ? field : null;
    }

    /// <summary>Перейти на пункт «Настройка → 1. Свойства» (уже на нём – ничего не перечитываем).</summary>
    private void GoToProperties()
    {
        var page = _settings.Properties;
        if (ReferenceEquals(SelectedContent, page))
        {
            return;
        }

        _settings.IsExpanded = true;    // раскрыть «Настройка»
        ProgrammaticSelection = page;
        Navigate(page);
        if (ReferenceEquals(SelectedContent, page)) page.IsSelected = true;
    }

    /// <summary>Перейти в «Коэффициенты» (с 28.10.2026 – окно под «Настройка → 1. Свойства», своего пункта нет).</summary>
    private void GoToPricePage()
    {
        if (ReferenceEquals(Shell.OverlayContent, _settings.Objects))
        {
            // Справочник открыт поверх дерева. Сохраняем его в стопке, чтобы обе
            // кнопки «Назад» возвращали именно в него, с прежним выделением и отбором.
            var prices = _settings.PriceObjects;
            var pageBack = prices.PageBack;
            var showBack = prices.ShowBackButton;
            try
            {
                prices.PageBack = null;
                prices.ShowBackButton = true;
                prices.Load();
                Shell.ShowModal(prices, blocksMenu: false);
            }
            finally
            {
                prices.PageBack = pageBack;
                prices.ShowBackButton = showBack;
            }
            return;
        }

        GoToSettingsPage(_settings.PriceObjects);
    }

    /// <summary>Перейти на окно «Настройки» – пункт либо окно без своего пункта (MenuOwner).</summary>
    private void GoToSettingsPage(NavItemViewModel page)
    {
        _settings.IsExpanded = true;    // раскрыть «Настройка»
        ProgrammaticSelection = page;
        Navigate(page);
        if (ReferenceEquals(SelectedContent, page)) page.IsSelected = true;
    }

    /// <summary>Показать помощь (щелчок по названию программы в левом верхнем углу).</summary>
    public void ShowHelpHome()
    {
        // МЕНЮ ЗАБЛОКИРОВАНО (окно операции) — «AL» заперт наравне с пунктами меню (решение
        // пользователя, 23.09.2026; тест 82): уходить с начатой операции по нему нельзя, как и
        // по дереву. Кнопка в шапке при этом и так выключена — здесь страховка для переходов
        // из кода.
        if (Shell.IsMenuBlocked)
        {
            return;
        }

        Navigate(HelpHome);
    }

    /// <summary>Идёт переход по меню — защита от РЕ-ВХОДА (см. Navigate).</summary>
    /// <summary>
    /// ПУНКТ, ВЫДЕЛЕННЫЙ ПРОГРАММОЙ. Дерево меню сообщает о смене выделения событием, а
    /// оболочка на это событие делает переход — и правильно, когда выделение сменил человек.
    /// Но выделение ставим и мы сами, сразу после перехода («Navigate, затем IsSelected» —
    /// приём всех программных переходов), и тогда переход происходил ВТОРОЙ раз, уже поверх
    /// открытого окна: щелчок по текущему пункту закрывает окно — и оно «смаргивало».
    ///
    /// Метка снимает эту вторую волну. Именно метка, а не расчёт по времени: событие может
    /// прийти сколько угодно позже — ветку меню сначала надо раскрыть, а строки дерева
    /// создаются не сразу (потому и «сразу после запуска» вело себя иначе, чем потом).
    /// </summary>
    public NavItemViewModel? ProgrammaticSelection { get; set; }

    private bool _inNavigate;

    public void Navigate(NavItemViewModel? node)
    {
        // ЗАЩИТА ОТ РЕ-ВХОДА. Во время перехода может открыться модальный диалог («Сохранить
        // дерево?» при уходе с дерева) или встроенное окно (корневая таблица по клику на текущего
        // субъекта). Пока диалог/окно на экране, дерево меню успевает синхронно поднять ПОВТОРНЫЙ
        // выбор — обычно на родителя раздела («Настройка») — и повторный Navigate. Из-за этого
        // подсветка уезжала на «Настройку», а корневая таблица не показывалась. Вложенный переход
        // игнорируем, а по завершении — переспрашиваем выделение нужного пункта в меню.
        // ПРИТУШЕННЫЙ ПУНКТ НЕ ОТКРЫВАЕТСЯ НИЧЕМ – ни щелчком, ни клавишей, ни восстановлением меню
        // при запуске (решение пользователя, 26.09.2026; см. RefreshAvailability).
        if (node is null || node.IsDimmed || _inNavigate)
        {
            return;
        }

        // ОКНО ВЫБОРА И ЕГО ДЕЙСТВИЯ (решение пользователя, 07.10.2026): пункт меню – окно выбора, показывается
        // выбранное в нём окно действия; переход прямо на окно действия (правое меню, перетаскивание, код)
        // показывает его же, а подсвечивает окно выбора.
        var menuNode = node;
        if (node is ActionHostViewModel chooser)
        {
            node = chooser.Active.IsDimmed
                ? chooser.Actions.FirstOrDefault(a => !a.IsDimmed) ?? chooser.Active
                : chooser.Active;
        }

        // ЗАМЕР ПЕРЕХОДА (07.10.2026, см. NavTiming): правая панель строит окно заново, если сменился тип показанного
        // (окно действия показывается своим окном выбора – PageContentConverter).
        var shownBefore = SelectedContent?.Host ?? SelectedContent;
        var shownAfter = node.Host ?? node;
        NavTiming.Begin($"переход: {node.Title}"
            + (node.Host is { } via ? $" в «{via.Title}»" : string.Empty)
            + (ReferenceEquals(shownBefore, shownAfter) ? ", разметка прежняя"
                : shownAfter is { KeepsView: true, ViewBuilt: true } ? ", разметка запомнена"
                : shownBefore?.GetType() == shownAfter.GetType() && !shownAfter.KeepsView && shownBefore is not { KeepsView: true }
                    ? ", разметка прежняя" : ", разметка новая"));

        if (node.MenuOwner is { } owner)
        {
            menuNode = owner;
        }

        _inNavigate = true;
        try
        {
            // Проверить сохранение до изменения окна назначения и подсветки меню.
            if (!PromptSaveReportsBeforeLeave(node))
            {
                if (SelectedContent is { } current)
                {
                    var selected = current.Host ?? current.MenuOwner ?? current;
                    Deselect(Nodes);
                    ProgrammaticSelection = selected;
                    ExpandPathTo(Nodes, selected);
                    selected.IsSelected = true;
                }
                return;
            }

            if (node.Host is { } host)
            {
                menuNode = host;
                using (NavTiming.Scope("перенос в окно выбора"))
                {
                    host.Arrive(node, SelectedContent);
                }
            }

            using (NavTiming.Scope("смена страницы"))
            {
                NavigateCore(node);
            }

            // ВЕРНУТЬ ПОДСВЕТКУ на нужный пункт — но только если она и вправду ушла, и ОБЯЗАТЕЛЬНО
            // с пометкой «выделили программой». Без пометки получалась незатухающая качка: переход
            // ставит выделение → дерево поднимает SelectedItemChanged → обработчик ставит в очередь
            // ЕЩЁ ОДИН переход на тот же пункт → тот снова ставит выделение… Пока переход в очереди
            // один, качка гаснет сама (выделение уже стоит, событие не поднимается), но при быстрых
            // щелчках их в очереди два и больше — и каждый сбивает выделение другого. Два пункта
            // начинали перевыбирать друг друга без конца, окна мигали до закрытия программы.
            // ВЕТВИ-ПРЕДКИ РАСКРЫВАЕМ (найдено пользователем, 22.09.2026): в свёрнутой ветви у пункта
            // нет своего элемента дерева, и пометка «выделен» до дерева не доходила – страница
            // открывалась, а подсветка оставалась на прежнем пункте. Перетаскивание этого не знало
            // лишь потому, что ветвь раскрывает задержка курсора над ней; правое меню окон объектов
            // и переходы из кода («Посмотреть операцию») – нет. Безусловно: пометку ставят и до
            // перехода, а у видимого пункта предки и так раскрыты.
            ExpandPathTo(Nodes, menuNode);

            if (!menuNode.IsSelected)
            {
                ProgrammaticSelection = menuNode;
                menuNode.IsSelected = true;
            }

            using (NavTiming.Scope("модель в разметку окна выбора"))
            {
                (node.Host)?.Shown();
            }
        }
        finally
        {
            NavTiming.SyncDone();
            _inNavigate = false;
        }
    }

    /// <summary>Раскрыть ветви, в которых лежит пункт (true – пункт найден в этих ветвях).</summary>
    private static bool ExpandPathTo(IEnumerable<NavItemViewModel> nodes, NavItemViewModel needle)
    {
        foreach (var n in nodes)
        {
            if (ReferenceEquals(n, needle))
            {
                return true;
            }

            if (n.Children.Count > 0 && ExpandPathTo(n.Children, needle))
            {
                n.IsExpanded = true;
                return true;
            }
        }

        return false;
    }

    private bool PromptSaveReportsBeforeLeave(NavItemViewModel node)
    {
        if (SelectedContent is BalanceReportSetupViewModel balance && !ReferenceEquals(balance, node)
            && !balance.PromptSaveBeforeLeave()) return false;
        // История хранит экземпляры окон: обработать правки до закрытия по меню.
        foreach (var window in Shell.Overlays.Reverse().ToArray())
        {
            if (window is TraceSetupViewModel { RunMode: false } setup && !setup.PromptSaveBeforeLeave()) return false;
            if (window is TraceCompositeViewModel composite && !composite.PromptSaveBeforeLeave()) return false;
        }
        return true;
    }

    private void NavigateCore(NavItemViewModel node)
    {
        // Переход по меню — в журнал: по нему в разборе сбоя видно, куда пользователь шёл.
        DebugLog.Write($"переход: {node.Title}");
        AL.Data.DbCounter.ReportWhenIdle($"переход: {node.Title}");

        // Щелчок по УЖЕ ОТКРЫТОМУ пункту закрывает встроенные окна и возвращает в ПЕРВОЕ окно
        // пункта. Прежде такой щелчок не делал ничего: страница уже текущая, а окно поверх неё
        // оставалось — выглядело как «меню не работает».
        //
        // ЗАКРЫВАЕМ ВСЮ СТОПКУ, а не верхнее окно. Окон над первым бывает несколько (выбор →
        // ввод → подтверждение), и закрытие одного возвращало не в первое окно, а на шаг назад.
        // Ниже есть такое же закрытие, но оно работает лишь при незаблокированном меню, а
        // возврат нужен как раз из окон ввода — они меню блокируют.
        if (ReferenceEquals(node, SelectedContent) && Shell.IsModalActive)
        {
            Shell.CloseAllModals();
        }

        // Курсор задумчивости на всё время перехода: справочники/деревья перечитываются из базы,
        // это может занять секунду-другую — пусть видно, что система работает, а не зависла.
        using var busy = UiBusy.Scope();

        // Примечание: запрос «Сохранить дерево?» при уходе с дерева перенесён в
        // OnSelectedContentChanging — тогда он срабатывает при ЛЮБОЙ смене правой панели
        // (меню, «О программе», прочее), а не только на этом переходе по меню.

        // Уход на ДРУГОЙ пункт меню очищает нижнюю таблицу выбора прежнего экрана
        // операции: выбор не переносится на следующую операцию, при возврате сюда он
        // начинается заново. Повторный щелчок по тому же пункту (ReferenceEquals) выбор
        // сохраняет — это не переход на другой пункт.
        if (SelectedContent is CurrentObjectsViewModel leaving && !ReferenceEquals(leaving, node))
        {
            leaving.ChosenIds.Clear();
        }

        // ВЫБОРКА ПО ЗАПРОСУ (решение пользователя, 09.10.2026): уход на другой пункт очищает таблицу; смена действия в том же
        // окне выбора – не уход (таблица прежняя, «ничего не происходит»).
        if (OnDemandLoad && SelectedContent is { SupportsOnDemand: true } left and IOnDemandPage leftPage
            && !ReferenceEquals(left, node) && !(left.Host is { } leftHost && ReferenceEquals(leftHost, node.Host)))
        {
            leftPage.ClearForDemand();
        }

        // Встроенный экран, не блокирующий меню (шаг обмена, дерево связанных таблиц),
        // при уходе по меню просто закрывается — иначе он остался бы поверх новой страницы.
        // Закрываем ВСЮ стопку: из дерева можно «Перейти» в таблицу — тогда поверх дерева
        // ложится второе окно, и закрытие только верхнего оставляло дерево на экране.
        if (Shell.IsModalActive && !Shell.IsMenuBlocked)
        {
            Shell.CloseAllModals();
        }

        // «1. Свойства» — одно дерево всех разделов (07.10.2026): перечитываем разделы из базы и показываем страницей.
        if (node is PropertiesViewModel properties)
        {
            properties.Load();
            SelectedContent = properties;
            return;
        }

        // Справочники перечитываются при каждом открытии: операции («Соединить»,
        // «Сплавить», «Изменить») могут дописать в справочник объектов новое название,
        // и показывать вместо него старую копию таблицы нельзя.
        if (node is ReferenceTableViewModel table)
        {
            table.Load();
        }

        // «Умолчания» строятся из справочников свойств: их могли только что поправить,
        // и число строк должно быть свежим.
        // «Единицы измерения» – окно одно (09.10.2026): при заходе единицы перечитываются в нём же.
        if (node is MeasureUnitsViewModel units)
        {
            units.Refresh();
        }

        if (node is DefaultsViewModel defaults)
        {
            // СТРОКИ УЖЕ ЕСТЬ – ПЕРЕЧИТАТЬ ПОСЛЕ ПОКАЗА (09.10.2026): окно встаёт сразу с прежними строками, а сверка с базой
            // (~60 мс) – следом; изменилось – строки заменятся (DefaultsViewModel.ReplaceIfChanged), нет – таблица не тронута.
            if (defaults.UserRows.Count > 0)
            {
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(
                    System.Windows.Threading.DispatcherPriority.Background,
                    new Action(() => { if (ReferenceEquals(SelectedContent, defaults) && !defaults.HasChanges) defaults.Load(); }));   // начатую правку не трогаем
            }
            else
            {
                defaults.Load();
            }
        }

        // «ПРИНЯТЬ РЕШЕНИЕ»: ПОВТОРНЫЙ ЩЕЛЧОК ПО ОТКРЫТОМУ ПУНКТУ ПЕРЕЧИТЫВАЕТ СПИСОК и
        // принимает новую почту (решение пользователя). Первый вход делает то же сам
        // (см. DealListView.OnLoaded); при повторном щелчке Loaded не наступает.
        // Автоприём — отложенно: он показывает окна сообщений, а переход ещё не завершён.
        if (node is DealListViewModel deals && ReferenceEquals(node, SelectedContent))
        {
            deals.Reload();
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority.Background,
                new Action(deals.AutoLoadMailIfEnabled));
        }

        // Пункт меню справочника ведёт СРАЗУ в корневую таблицу (owner), а не в дерево:
        // дерево связанных таблиц вызывается иконкой из самого окна. Так проще — обычная
        // работа идёт с таблицей, а иерархия под рукой, когда нужна.
        if (node is ReferenceNavViewModel nav)
        {
            // Дерево — ПЕРВЫЙ экран пункта (Справочник объектов): показываем саму модель
            // дерева страницей, а не таблицу-владельца. Таблицы — из дерева по «Перейти».
            if (nav.OpensAsPage)
            {
                nav.Load();
                SelectedContent = nav;
                return;
            }

            var owner = nav.Owner;

            if (owner is ReferenceTableViewModel ownerTable)
            {
                ownerTable.ShowBackButton = false; // это страница меню, не окно
                ownerTable.Load();
            }
            else if (owner is OperationFieldsViewModel opFields)
            {
                opFields.Load();
            }
            else if (owner is PhaseFieldsViewModel phFields)
            {
                phFields.EnsureLoaded();
            }

            SelectedContent = owner;
            return;
        }

        // Отчёт «Остатки и обороты» всегда открывается с 1-й страницы. Сбрасываем СИНХРОННО (до
        // показа): иначе первый кадр рисует 2-ю страницу, оставшуюся с прошлого раза, и лишь
        // отложенный OnOpened переводит на 1-ю — заметное мигание.
        // Возврат «Назад» – на ту же страницу, где ушли (замечание пользователя, 20.10.2026).
        if (node is BalanceReportSetupViewModel report)
        {
            if (_goingBack)
            {
                report.KeepPageOnOpen = true;
            }
            else
            {
                report.Page = 1;
            }
        }

        // «Параметры системы»: словарь валют читается при входе на страницу (при старте
        // программы это были бы лишние обращения к базе), там же основная валюта при нужде
        // дописывается в словарь — на базе, очищенной или доставшейся от прежней версии,
        // дописать её больше негде.
        if (node is SystemParametersViewModel systemParameters)
        {
            systemParameters.OnOpened();
        }

        SelectedContent = node;
    }

    /// <summary>
    /// ПОСЛЕ ЗАПИСИ ОКНОМ Ctrl+Insert / Ctrl+Delete (окно поверх текущего экрана, см. MainWindow.OpenManualDeparture). Показано окно
    /// «1. Объекты» – как после всякого действия, на «Текущие объекты» (ошибка пользователя, 21.10.2026: после Ctrl+Insert на
    /// «Передать/Получить» окно выбора оставалось на действии); показанный список объектов перечитывается (с извещениями и
    /// напоминаниями о цене и валюте). Список операций обновляется при обычной выборке:
    /// автоматический момент следует за «сейчас», ручные отборы сохраняются.
    /// </summary>
    public void AfterManualEntry(CurrentObjectsViewModel action)
    {
        if (SelectedContent is CurrentObjectsViewModel { Host: ObjectChooserViewModel chooser })
        {
            chooser.ReturnToFirst();
        }

        if (SelectedContent is CurrentObjectsViewModel shown)
        {
            shown.RefreshAfterOperation();
        }
        else
        {
            action.RefreshAfterOperation(reload: false);
            if (SelectedContent is CurrentOperationsViewModel operations && !ReportViewModelBase.LoadOnDemandMode)
            {
                operations.Activate();
            }
        }
    }

    /// <summary>Прежнее переключение отключено: трудовое время показывается всегда.</summary>
    public void ToggleWorkTime() { }

    /// <summary>
    /// Переход к «Настройка → Справочник субъектов» из блока текущего субъекта (низ левой
    /// панели). Пункт меню «Справочник субъектов» — это ДЕРЕВО навигации, а сама таблица
    /// открывается из его корня встроенным окном с кнопкой «Назад». Раньше отсюда таблица
    /// открывалась напрямую, минуя дерево: в меню оставался выделенным прежний пункт
    /// (пункта-таблицы там больше нет), а кнопки «Назад» не было — отсюда ошибки.
    ///
    /// Открываем КОРЕНЬ справочника субъектов сразу окном с «Назад» (в режиме выбора).
    /// </summary>
    public void OpenSubjectSelection()
    {
        var nav = _settings.SubjectsNav;
        var subjects = _settings.Subjects;

        _settings.IsExpanded = true;    // раскрыть «Настройка»
        subjects.SetSelectMode(true);   // заголовок «Выбрать текущий субъект»

        // Клик по «Текущий субъект» должен ПЕРЕХОДИТЬ в «Справочник субъектов»: раньше
        // открывалась только корневая таблица окном, а в меню оставался выделенным прежний
        // пункт — «парадокс» (ты в субъектах, а подсвечено другое). Поэтому теперь сначала
        // детерминированно показываем страницу справочника и выделяем её пункт в меню (тот же
        // приём, что при программном переходе в других местах: Navigate, затем IsSelected).
        // Установка IsSelected синхронно поднимает SelectedItemChanged → Navigate(nav); всё
        // это происходит ДО открытия модального окна, поэтому оно ничего не закрывает.
        // Страница – общее дерево «1. Свойства» (07.10.2026), выбран корень «Субъектов».
        GoToProperties();
        _settings.Properties.Reveal(nav);

        // Поверх страницы — та же корневая таблица окном с «Назад», в режиме выбора. Вызов
        // блокирующий: возвращается по нажатию «Назад».
        nav.OpenRoot();

        // Окно закрыто — снимаем режим выбора, чтобы обычный заход по меню снова открывал
        // справочник субъектов в режиме редактирования, а не «Выбрать текущий субъект».
        subjects.SetSelectMode(false);
    }
}
