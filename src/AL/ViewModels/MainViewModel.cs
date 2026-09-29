using System.Collections.ObjectModel;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;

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
        _reports = reports;

        Nodes = new ObservableCollection<NavItemViewModel>
        {
            operations,
            reports,
            settings
        };

        // Нумерация РАЗДЕЛОВ римскими цифрами (подпункты внутри — арабскими). Меняет только подпись
        // в меню (MenuTitleOverride), не заголовки окон/ключи настроек (Title).
        operations.MenuTitleOverride = "I. " + operations.MenuTitle;
        reports.MenuTitleOverride = "II. " + reports.MenuTitle;
        settings.MenuTitleOverride = "III. " + settings.MenuTitle;

        // Переход «в настройки» из «Отчётов сохранённых»: открыть «Остатки-обороты»,
        // предзаполнив выбранным отчётом (в строке сохранения — его название).
        reports.SavedReports.RequestEditSettings = OpenReportSetup;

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
        foreach (var section in Nodes)
        {
            if (ReferenceEquals(section, _settings))
            {
                continue;
            }

            foreach (var item in section.Children)
            {
                var needsPlanned = item is ActualizeObjectsViewModel || item.GetType() == typeof(FutureObjectsViewModel);
                // «17. Одобрить/Отклонить» – всегда: документ контрагента можно принять и на пустой базе
                // (решение пользователя, 26.09.2026).
                // «Передать/Получить» – тоже: первой операцией можно получить объекты от контрагента
                // (решение пользователя, 29.09.2026).
                var always = item is AddOperationViewModel || item.GetType() == typeof(DeleteObjectsViewModel)
                             || item is DealListViewModel || item is TransferObjectsViewModel;
                var dimmed = !always && (needsPlanned ? !_everPlanned : !_everObjects);
                item.IsDimmed = dimmed;
                item.DimmedTip = dimmed ? Lang.T(needsPlanned ? firstPlanned : firstObject) : null;
            }
        }
    }

    /// <summary>Раздел «Отчёты» — нужен для перехода к настройке отчёта из «Сохранённых».</summary>
    private readonly ReportsViewModel _reports;

    /// <summary>Раздел «Отчёты» — для переходов на его страницы из встроенных окон (см. DealListViewModel.OpenOperations).</summary>
    public ReportsViewModel Reports => _reports;

    /// <summary>Открыть «Остатки-обороты» с настройками выбранного сохранённого отчёта.</summary>
    private void OpenReportSetup(SavedReport report)
    {
        _reports.IsExpanded = true;         // раскрыть «Отчёты»

        // Метка «выделили программой» — как во всех программных переходах: иначе дерево
        // ответит на смену выделения ЕЩЁ ОДНИМ переходом, отложенным, и он придёт уже после
        // LoadFrom, обнулив предзаполнение (Navigate перечитывает страницу).
        ProgrammaticSelection = _reports.Setup;

        _reports.Setup.IsSelected = true;   // выделить «Остатки-обороты» в дереве
        _reports.Setup.LoadFrom(report);    // предзаполнить (в т.ч. название в строке сохранения)
        Navigate(_reports.Setup);           // показать в правой панели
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
        var all = nodes.SelectMany(n => n.Children).Concat(nodes).ToList();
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
            _history.Add(oldValue);
            if (_history.Count > HistoryLimit)
            {
                _history.RemoveAt(0);
            }

            OnPropertyChanged(nameof(CanGoBack));
        }

        switch (oldValue)
        {
            case ReferenceNavViewModel nav:
                nav.PromptSaveIfDirty();
                break;
            case PhaseStructureViewModel phase:
                phase.PromptSaveIfDirty();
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
    public bool CanGoBack => Shell.IsModalActive || _history.Count > 0;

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
            Shell.CloseModal(false);
            return;
        }

        if (_history.Count == 0)
        {
            return;
        }

        var node = _history[_history.Count - 1];
        _history.RemoveAt(_history.Count - 1);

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
    }

    /// <summary>
    /// ПОСМОТРЕТЬ ЦЕНУ ОБЪЕКТА: перейти в «Настройка → Справочник объектов» и встать на строку с
    /// этим названием. МЕНЮ ПЕРЕКЛЮЧАЕТСЯ (решение пользователя, 13.09.2026): прежде таблица
    /// открывалась окном поверх страницы операции, а в меню оставался подсвечен её пункт — ты в
    /// справочнике, а подсвечено «9. Изменить». Приём тот же, что у перехода в «Справочник
    /// субъектов» (см. OpenSubjectSelection): страница и пункт меню, затем таблица окном с «Назад».
    /// </summary>
    public void OpenObjectPrice(string? name, bool edit = false)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var nav = _settings.ObjectsNav;
        _settings.IsExpanded = true;    // раскрыть «Настройка»
        ProgrammaticSelection = nav;
        Navigate(nav);
        nav.IsSelected = true;

        nav.OpenRoot(name, edit);
    }

    /// <summary>
    /// ПОСМОТРЕТЬ (или поправить) ВАЛЮТУ ОБЪЕКТА: переход в допсправочник валют прямо на эту
    /// запись. Валюта живёт допсправочником ключевого поля справочника объектов, и ходят за
    /// ней так же, как за ценой, — значком из списка объектов. МЕНЮ ПЕРЕКЛЮЧАЕТСЯ на «Справочник
    /// объектов» — это переход в другой пункт меню, как и «Посмотреть цену» (решение пользователя,
    /// 13.09.2026).
    /// </summary>
    public void OpenObjectCurrency(string? name, bool edit = false)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var nav = _settings.ObjectsNav;
        _settings.IsExpanded = true;    // раскрыть «Настройка»
        ProgrammaticSelection = nav;
        Navigate(nav);
        nav.IsSelected = true;

        nav.OpenCurrency(name, edit);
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

        // Встроенное окно, не блокирующее меню, закрываем: помощь — обычная страница, и меню
        // при ней не блокируется.
        if (Shell.IsModalActive)
        {
            Shell.CloseModal(false);
        }

        SelectedContent = HelpHome;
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

        _inNavigate = true;
        try
        {
            NavigateCore(node);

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
            ExpandPathTo(Nodes, node);

            if (!node.IsSelected)
            {
                ProgrammaticSelection = node;
                node.IsSelected = true;
            }
        }
        finally
        {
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

    private void NavigateCore(NavItemViewModel node)
    {
        // Переход по меню — в журнал: по нему в разборе сбоя видно, куда пользователь шёл.
        DebugLog.Write($"переход: {node.Title}");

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

        // Встроенный экран, не блокирующий меню (шаг обмена, дерево связанных таблиц),
        // при уходе по меню просто закрывается — иначе он остался бы поверх новой страницы.
        // Закрываем ВСЮ стопку: из дерева можно «Перейти» в таблицу — тогда поверх дерева
        // ложится второе окно, и закрытие только верхнего оставляло дерево на экране.
        if (Shell.IsModalActive && !Shell.IsMenuBlocked)
        {
            Shell.CloseAllModals();
        }

        // «Справочник фаз» — страница с двумя деревьями (приход/расход): перечитываем обе
        // стороны из базы и показываем страницей (как прочие деревья-первым-экраном).
        if (node is PhaseStructureViewModel phaseTree)
        {
            phaseTree.Load();
            SelectedContent = phaseTree;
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
        if (node is DefaultsViewModel defaults)
        {
            defaults.Load();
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
        if (node is BalanceReportSetupViewModel report)
        {
            report.Page = 1;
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
    /// Переключить «Показывать служебные операции (в таблицах)» — то же, что галочка
    /// в «Настройка → Параметры системы», но с любого экрана (Ctrl+Shift+S). Открытая
    /// таблица операций сразу перечитывается, иначе изменение было бы не видно.
    /// Деревья («История объекта», «Вложенность») от этой настройки не зависят.
    /// </summary>
    public void ToggleServiceRecords()
    {
        AppState.ShowServiceRecords = !AppState.ShowServiceRecords;

        if (SelectedContent is CurrentOperationsViewModel operations)
        {
            operations.Load();
        }
    }

    /// <summary>
    /// Переключить «Показывать в таблицах поле Рабочего времени» — то же, что галочка
    /// в «Настройка → Параметры системы», но с любого экрана (Ctrl+Shift+W). Настройка
    /// решает два вопроса разом: выводить ли столбец «Рв» и можно ли править это поле, —
    /// а на неё смотрит едва ли не каждое окно, и ходить за ней в параметры всякий раз
    /// накладно (по образцу Ctrl+Shift+S для служебных операций).
    ///
    /// СТОЛБЦЫ ТАБЛИЦ следят за настройкой привязкой и меняются сами; открытая таблица
    /// объектов всё же перечитывается — от настройки зависит и правка поля. Деревьям и
    /// формам («История объекта», «Вложенность») настройка приходит вестью
    /// UserSettings.WorkTimeShownChanged: у них столбец прячется шириной, а строки формы
    /// собираются при чтении.
    /// </summary>
    public void ToggleWorkTime()
    {
        AppState.ShowWorkTime = !AppState.ShowWorkTime;

        if (SelectedContent is ReportViewModelBase table)
        {
            table.Load();
        }

        // СМОТРОВЫЕ ОКНА («История объекта», «Составные части», расшифровка) слушают весть о
        // переключении сами — см. UserSettings.WorkTimeShownChanged и подписки в их разметке.
        //
        // ОКНА ОПЕРАЦИЙ ПРОСИМ ОТСЮДА. У них столбец «Рв» живой, а СТРОКИ (доля «Рв» в форме
        // объекта и «Работа выполнена» в нижней таблице) собираются при открытии, и клавиша
        // по ним прежде не работала вовсе (замечено пользователем). Пересобирать окно не
        // нужно: набранное остаётся на месте, меняется лишь состав показанных строк — см.
        // IWorkTimeAware.
        //
        // Просим ТОЛЬКО ВЕРХНЕЕ окно: оно и на экране. Открытое под ним (если окна вложены)
        // соберётся заново, когда до него дойдёт очередь.
        // Встроенным окном бывает и модель, и готовый вид (форма «Добавить» — вид): спрашиваем
        // сперва само содержимое, затем его модель.
        if (Shell.OverlayContent is IWorkTimeAware aware)
        {
            aware.RefreshWorkTime();
        }
        else if (Shell.OverlayContent is System.Windows.FrameworkElement view
                 && view.DataContext is IWorkTimeAware byModel)
        {
            byModel.RefreshWorkTime();
        }
    }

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
        ProgrammaticSelection = nav;
        Navigate(nav);
        nav.IsSelected = true;

        // Поверх страницы — та же корневая таблица окном с «Назад», в режиме выбора. Вызов
        // блокирующий: возвращается по нажатию «Назад».
        nav.OpenRoot();

        // Окно закрыто — снимаем режим выбора, чтобы обычный заход по меню снова открывал
        // справочник субъектов в режиме редактирования, а не «Выбрать текущий субъект».
        subjects.SetSelectMode(false);
    }
}
