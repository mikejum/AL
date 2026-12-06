using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AL.Data;
using AL.Services;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// Главное окно. DataContext (MainViewModel) внедряется через DI.
/// Выбор пункта в дереве меню переключает содержимое правой панели.
/// </summary>
public partial class MainWindow : Window
{
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        // ОБЩЕЕ ПРАВИЛО «ОШИБКА → КУРСОР НА ЗНАЧЕНИЕ» слушается здесь, одним местом на все окна
        // (см. FieldFocus в моделях и FieldFocusBehavior).
        FieldFocusBehavior.Attach(this);

        ApplySavedWindowState();
        Closing += OnWindowClosing;
        Loaded += OnFirstLoaded;

        // Задержка на закрытой ветви во время перетаскивания раскрывает её.
        _expandTimer.Tick += (_, _) =>
        {
            _expandTimer.Stop();
            if (_expandCandidate is { } item)
            {
                // ЧЕРЕЗ МОДЕЛЬ, а не через строку: присваивание строке — локальное значение, и
                // оно навсегда старше привязки из стиля (см. OnNodeMouseDown). Раскрыв ветвь
                // перетаскиванием, пользователь потом не смог бы свернуть её щелчком.
                ExpandBranch(item, true);
                _expandCandidate = null;
            }
        };

        // Смена текущего субъекта не показывает сообщение — вместо него мигает зелёный
        // ободок блока «Текущий субъект» внизу левой панели.
        if (viewModel.AppState is System.ComponentModel.INotifyPropertyChanged state)
        {
            state.PropertyChanged += OnAppStateChanged;
        }

        // ЯЗЫК: ставим список в сохранённое положение ДО подписки на выбор — иначе первое же
        // выставление сошло бы за выбор пользователя.
        LanguageBox.SelectedIndex = Lang.IsEnglish ? 1 : 0;
        _languageReady = true;

        // Подписи пунктов меню приходят из кода, а не из разметки: при смене языка их надо
        // перечитать заново (сами надписи переводит привязка, см. LocConverter).
        Lang.Changed += OnLanguageSwitched;
        Closed += (_, _) => Lang.Changed -= OnLanguageSwitched;
    }

    /// <summary>
    /// ЗАГОЛОВОК ОКНА – «Оператор: [Логин]» рядом со значком программы (решение пользователя, 26.10.2026): ставится после входа и
    /// при смене языка; до входа (и без входа – тесты) заголовок пуст.
    /// </summary>
    private void ShowOperatorTitle()
        => Title = Operators.SignInEnabled && !string.IsNullOrEmpty(Operators.CurrentLogin)
            ? $"{Lang.T("Оператор:")} {Operators.CurrentLogin}"
            : string.Empty;

    /// <summary>Список языков готов принимать выбор (после первичной установки).</summary>
    private bool _languageReady;

    /// <summary>Пользователь выбрал язык в списке над меню.</summary>
    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_languageReady || LanguageBox.SelectedItem is not ComboBoxItem item)
        {
            return;
        }

        Lang.Set(item.Tag as string);
    }

    /// <summary>
    /// Язык сменился — перечитать надписи, которые живут в свойствах моделей (подписи пунктов
    /// меню и заголовок правой панели). Надписи из разметки обновляются сами.
    /// </summary>
    private void OnLanguageSwitched()
    {
        ShowOperatorTitle();
        if (DataContext is not MainViewModel vm)
        {
            return;
        }

        foreach (var node in vm.Nodes)
        {
            RefreshTexts(node);
        }

        vm.RefreshSelectedTexts();

        static void RefreshTexts(NavItemViewModel node)
        {
            node.RefreshTexts();
            foreach (var child in node.Children)
            {
                RefreshTexts(child);
            }
        }
    }

    private void OnAppStateChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IAppState.CurrentSubjectName))
        {
            FlashSubjectBox();
        }
    }

    private void OnWindowPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (UiBusy.SuppressRepeatedMouseDown(e))
        {
            e.Handled = true;
        }
    }

    private void OnWindowPreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (UiBusy.SuppressRepeatedMouseUp(e))
        {
            e.Handled = true;
        }
    }

    /// <summary>
    /// Вспышка блока «Текущий субъект»: ободок светлеет до белого и обратно, трижды; толщина
    /// прежняя. Анимация по завершении отпускает свойство (FillBehavior.Stop).
    /// </summary>
    private void FlashSubjectBox()
    {
        if (SubjectBorderBrush is null || CurrentSubjectBox is null)
        {
            return;
        }

        var beat = new Duration(System.TimeSpan.FromMilliseconds(200));
        var times = new RepeatBehavior(3);

        SubjectBorderBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation
        {
            To = Colors.White,
            Duration = beat,
            AutoReverse = true,
            RepeatBehavior = times,
            FillBehavior = FillBehavior.Stop
        });

        // Толщина ободка не меняется (решение пользователя, 26.10.2026; прежде 2 → 8 с ужатием отступа).
    }

    /// <summary>
    /// Восстановить размеры окна, ширину левого меню и развёрнутое состояние из
    /// пользовательских настроек (сохранённых в прошлом сеансе).
    /// </summary>
    private void ApplySavedWindowState()
    {
        var s = UserSettings.Current;

        if (s.WindowWidth is double w && w >= MinWidth)
        {
            Width = w;
        }

        if (s.WindowHeight is double h && h >= MinHeight)
        {
            Height = h;
        }

        if (s.MenuWidth is double mw && mw >= MenuColumn.MinWidth)
        {
            MenuColumn.Width = new GridLength(mw);
        }

        // ПОЛОЖЕНИЕ ОКНА (решение пользователя, 23.09.2026) — только если сохранённый угол виден
        // на нынешних экранах: монитор могли отключить, и окно уехало бы за край.
        if (s.WindowLeft is double left && s.WindowTop is double top && IsOnScreen(left, top))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
        }

        if (s.WindowMaximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    /// <summary>Левый верхний угол окна лежит в пределах экранов (с запасом на заголовок).</summary>
    private static bool IsOnScreen(double left, double top)
    {
        const double margin = 40;
        return left >= SystemParameters.VirtualScreenLeft - margin
            && top >= SystemParameters.VirtualScreenTop - margin
            && left + margin <= SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth
            && top + margin <= SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;
    }

    /// <summary>
    /// ПАМЯТЬ МЕНЮ ПРОШЛОГО СЕАНСА (решение пользователя, 23.09.2026; тест 84, MenuMemoryTests):
    /// после первой раскладки окна раскрыть ветви, открыть пункт и вернуть прокрутку дерева.
    /// Переход — обычный Navigate, он сам листает к пункту отложенным вызовом (ScrollMenuTo);
    /// сохранённая прокрутка ставится ПОЗЖЕ него (приоритет ContextIdle ниже), иначе он её
    /// перебил бы.
    /// </summary>
    /// <summary>Окно входа при запуске (App.ShowStartupGate); false – не вошли, программа закрывается.</summary>
    public static Func<bool>? StartupGate { get; set; }

    private void OnFirstLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnFirstLoaded;
        if (DataContext is not MainViewModel main)
        {
            return;
        }

        // ВХОД В СИСТЕМУ – ДО ВСЕГО ПРОЧЕГО (замечание пользователя, 24.10.2026): прежде окно входа открывалось после восстановления
        // страницы прошлого сеанса, и сперва мелькала её таблица. Окно – СРАЗУ ПОСЛЕ ПОКАЗА главного окна, до первой отрисовки
        // (Normal выше Render), но НЕ внутри Loaded: вложенный цикл посреди показа оставлял окно свёрнутым, а заставку – открытой.
        // Страница прошлого сеанса восстанавливается только после входа; не вошли – программа закрывается.
        if (StartupGate is { } gate)
        {
            StartupGate = null;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (gate())
                {
                    ContinueFirstLoad(main);
                }
            }), System.Windows.Threading.DispatcherPriority.Normal);
            return;
        }

        ContinueFirstLoad(main);
    }

    /// <summary>Заготовка запоминаемых окон и восстановление меню прошлого сеанса.</summary>
    private void ContinueFirstLoad(MainViewModel main)
    {
        ShowOperatorTitle();

        // ЗАПОМИНАЕМЫЕ ОКНА СТРОЯТСЯ ЗАРАНЕЕ, в простое после запуска (решение пользователя, 08.10.2026, этап 2; см. PageCache).
        PageHost.Prebuild(main.PrebuildOrder(), TimeSpan.FromSeconds(2));

        var memory = UserSettings.Current.Menu;
        main.RestoreMenu(memory);
        if (memory is null)
        {
            return;
        }

        Dispatcher.BeginInvoke(new Action(() =>
            FindChild<ScrollViewer>(Menu)?.ScrollToVerticalOffset(memory.Scroll)),
            System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    /// <summary>Сохранить размеры окна, ширину меню и состояние при закрытии.</summary>
    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        // Ожидание второй цифры (Ctrl+1 и ещё цифра) снимаем: иначе таймер тикнет уже после
        // закрытия окна и полезет открывать пункт меню в закрытой программе.
        StopSecondDigitWait();

        var s = UserSettings.Current;
        var maximized = WindowState == WindowState.Maximized;

        // В развёрнутом состоянии реальные размеры — это размеры полноэкранного окна;
        // запоминаем нормальные (восстановленные) размеры через RestoreBounds.
        var bounds = maximized ? RestoreBounds : new Rect(Left, Top, Width, Height);
        if (bounds.Width > 0 && bounds.Height > 0)
        {
            s.WindowWidth = bounds.Width;
            s.WindowHeight = bounds.Height;
            s.WindowLeft = bounds.Left;
            s.WindowTop = bounds.Top;
        }

        // Открытый пункт, раскрытые ветви и прокрутка меню — на следующий сеанс.
        if (DataContext is MainViewModel main)
        {
            var memory = main.CaptureMenu();
            memory.Scroll = FindChild<ScrollViewer>(Menu)?.VerticalOffset ?? 0d;
            s.Menu = memory;
        }

        if (MenuColumn.ActualWidth > 0)
        {
            s.MenuWidth = MenuColumn.ActualWidth;
        }

        s.WindowMaximized = maximized;
        s.Save();
    }

    /// <summary>Видимое окно объектов для общих горячих клавиш.</summary>
    private CurrentObjectsView? ZeroObjectView => VisibleObjects(PageHost) is { IsVisible: true } view
        && view.DataContext is CurrentObjectsViewModel { ShowsZeroObject: true } ? view : null;

    private static CurrentObjectsView? VisibleObjects(DependencyObject parent)
    {
        if (parent is UIElement { IsVisible: false }) return null;
        if (parent is CurrentObjectsView view && view.DataContext is CurrentObjectsViewModel { ShowsZeroObject: true }) return view;
        for (var i = VisualTreeHelper.GetChildrenCount(parent) - 1; i >= 0; i--)
            if (VisibleObjects(VisualTreeHelper.GetChild(parent, i)) is { } found) return found;
        return null;
    }

    private static HelpButton? VisibleHelp(DependencyObject parent)
    {
        if (parent is UIElement { IsVisible: false }) return null;
        if (parent is HelpButton help) return help;
        for (var i = VisualTreeHelper.GetChildrenCount(parent) - 1; i >= 0; i--)
            if (VisibleHelp(VisualTreeHelper.GetChild(parent, i)) is { } found) return found;
        return null;
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Alt
            && (e.Key == Key.System ? e.SystemKey : e.Key) == Key.Left)
        {
            DependencyObject host = ModalHost is { IsVisible: true } ? ModalHost : PageHost;
            e.Handled = e.IsRepeat || BackNavigation.Press(host);
            return;
        }

        if (DataContext is not MainViewModel vm)
        {
            return;
        }

        // Ctrl+Alt+F – ЖУРНАЛ КОНТРОЛЯ БАЗЫ (недокументированная возможность, решение пользователя, 24.10.2026; DbGuard). С Alt клавиша
        // приходит как Key.System.
        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Alt)
            && (e.Key == Key.System ? e.SystemKey : e.Key) == Key.F)
        {
            StopSecondDigitWait();
            e.Handled = true;
            vm.Shell.ShowModal(new DbJournalPanel(vm.Shell, vm.Repo.ResolvedDbPath), blocksMenu: false);
            return;
        }

        // ПОКА ОПЕРАТОР НЕ ВОШЁЛ (окно «Войти в Систему», 24.10.2026) – горячих клавиш нет: клавиши – окну входа.
        if (vm.Shell.Overlays.Any(o => o is LoginPanel))
        {
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.Escape
            && vm.Shell.OverlayContent is HelpView { DataContext: HelpViewModel helpViewModel })
        {
            e.Handled = true;
            if (!e.IsRepeat) helpViewModel.CloseCommand.Execute(null);
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.F1)
        {
            e.Handled = true;
            if (!e.IsRepeat)
            {
                var help = VisibleHelp(vm.Shell.IsModalActive ? ModalHost : PageHost)
                    ?? VisibleHelp(this);
                (help ?? new HelpButton { Topic = vm.SelectedContent?.HelpTopic ?? string.Empty }).OpenHelp();
            }
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.F2
            && vm.Shell.OverlayContent is null && ZeroObjectView is not null
            && vm.FindPage<ObjectChooserViewModel>()?.ObjectMenu is { } zeroMenu)
        {
            e.Handled = true;
            if (!e.IsRepeat) zeroMenu.IsZeroSelected = !zeroMenu.IsZeroSelected;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.F7
            && vm.Shell.OverlayContent is null
            && FindChild<CurrentObjectsView>(PageHost) is { IsVisible: true } templateObjects
            && templateObjects.FindName("TemplatesButton") is Button { IsVisible: true, IsEnabled: true } templatesButton)
        {
            e.Handled = true;
            if (!e.IsRepeat)
            {
                templatesButton.Focus();
                templatesButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, templatesButton));
            }
            return;
        }

        // Клавиши списков работают и при сером выделении: фокус может оставаться в меню или поиске.
        // Верхнее встроенное окно перекрывает страницу; его клавиши не выполняют действий под ним.
        if (ListActionKeys.TryRunIn(vm.Shell.IsModalActive ? ModalHost : PageHost,
                e.Key, Keyboard.Modifiers, e.OriginalSource as DependencyObject, e.IsRepeat))
        {
            e.Handled = true;
            return;
        }

        // Клавиши действий — только в «Объектах», вне полей ввода и открытых окон операций.
        if (Keyboard.Modifiers == ModifierKeys.None
            && e.Key is Key.Insert or Key.Delete or Key.F4 or Key.F5 or Key.F6
            && vm.Shell.OverlayContent is null
            && Keyboard.FocusedElement is not (System.Windows.Controls.Primitives.TextBoxBase or ComboBox or PasswordBox)
            && FindChild<CurrentObjectsView>(PageHost) is { IsVisible: true } objectsView
            && objectsView.DataContext is CurrentObjectsViewModel { Host: ObjectChooserViewModel })
        {
            if (e.IsRepeat || objectsView.RunObjectActionKey(e.Key))
            {
                e.Handled = true;
                return;
            }
        }

        // Ctrl+№, Ctrl+↓/↑ – пункт списка кнопки в окне выбора (07.10.2026, с 11.10.2026 – Ctrl; см. MainWindow.ActionKeys).
        if (TryActionKey(e, vm))
        {
            e.Handled = true;
            return;
        }

        // Ctrl+Enter — ОБЩАЯ КЛАВИША ДЕЙСТВИЯ: нажимает кнопку «ОК»/«Выполнить»/«Перейти»
        // того окна, что сейчас на экране. Обычный Enter для этого не годится: в таблицах
        // он ведёт курсор по ячейкам (EditFlow), в списках работает как двойной щелчок, в
        // деревьях — как «Перейти». Ctrl+Enter не занят нигде.
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (PressActionButton())
            {
                e.Handled = true;
            }

            return;
        }

        // Ctrl+← / Ctrl+→ — ЛИСТАНИЕ ЗАПИСЕЙ: то же, что кнопки «Предыдущая»/«Следующая» в
        // панели навигации того окна, что сейчас на экране. Обычные стрелки для этого не
        // годятся: в таблицах они ходят по строкам и ячейкам, а в режиме формы уже заняты
        // (там ← и → и так листают). Ctrl+стрелка свободна везде и работает в обоих режимах.
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.Left or Key.Right)
        {
            if (PressNavButton(next: e.Key == Key.Right))
            {
                e.Handled = true;
            }

            return;
        }

        // ПУСТЫЕ ФОРМЫ ВВОДА — Ctrl+«+» И Ctrl+«−», с любого экрана (решение пользователя):
        //   Ctrl+«+» — второе окно «Добавить» сразу, минуя выбор из справочника. Так заводят
        //              объект, которого в справочнике ещё нет, — самый частый случай на
        //              пустой базе.
        //   Ctrl+«−» — окно ручного выбытия («Удалить» без выбора объекта). То же, что
        //              Ctrl+щелчок по кнопке «Выбрать для удаления»: объект вписывают руками,
        //              так планируют выбытие ещё не существующего объекта.
        // Плюс заводит, минус уносит — сочетания читаются сами собой и нигде больше не заняты.
        //
        // ОБЕ РАСКЛАДКИ КЛАВИАТУРЫ. На основной клавиатуре «+» и «−» сидят на клавишах
        // OemPlus/OemMinus (там же, где «=» и «-»), и «+» набирают с Shift — поэтому Shift
        // здесь разрешён. На дополнительной у них свои клавиши (Add/Subtract).
        //
        // Ctrl+Ins И Ctrl+Del — ТО ЖЕ САМОЕ (решение пользователя): привычка старых учётных
        // программ, где вставка записи и её удаление сидели именно там. Ни с чем в Системе не
        // спорят — Insert и Delete сами по себе заняты правкой ячейки, но с Ctrl не заняты
        // ничем.
        //
        // Ctrl+0 ЭТИМ КЛАВИШАМ НЕ ЗАМЕНА: он остался за отчётом (строки с нулевыми
        // значениями) — так просил пользователь, и так написано в Помощи.
        if (Keyboard.Modifiers is ModifierKeys.Control or (ModifierKeys.Control | ModifierKeys.Shift)
            && e.Key is Key.OemPlus or Key.Add or Key.OemMinus or Key.Subtract
                or Key.Insert or Key.Delete)
        {
            var adding = e.Key is Key.OemPlus or Key.Add or Key.Insert;
            e.Handled = true;

            // АВТОПОВТОР ПРОПУСКАЕМ: клавишу держат, а вопрос «Выйти?» — один на нажатие.
            // Без этого второе же повторение приходило УЖЕ ПРИ ОТКРЫТОМ окне (его открыло
            // первое) и спрашивало, выйти ли из операции, которую пользователь только что и
            // попросил. На незаблокированном пути повторы и раньше были впустую — там их
            // гасят одноразовые признаки (_manualDepartureQueued, PendingEmptyForm).
            if (e.IsRepeat)
            {
                return;
            }

            // Правку в ячейке доводим до конца, как и прочие переходы по клавише.
            CommitOpenEditor();
            _pendingNav = null;

            // ДВУЗНАЧНЫЙ НАБОР ОТМЕНЯЕМ. Ctrl+1 ждёт вторую цифру, не отпуская Ctrl; нажатое
            // следом «+» или «−» — уже другое действие, и отпущенный потом Ctrl не должен
            // уводить с открытого окна на «Добавить» (ожидание доигрывалось бы само).
            StopSecondDigitWait();

            // МЕНЮ ЗАБЛОКИРОВАНО ОТКРЫТЫМ ОКНОМ ОПЕРАЦИИ — СПРАШИВАЕМ (решение пользователя).
            // Прежде клавиша тут молча не работала, по тому же правилу, что и мышь: уйти
            // посреди начатой операции нельзя. Теперь уйти можно, но с согласия: незавершённая
            // операция закрывается, ничего не записав.
            //
            // ПЕРЕХОД ОТКЛАДЫВАЕМ. Закрытие стопки окон лишь ПРОСИТ вложенные циклы показа
            // завершиться, а разворачиваются они уже после выхода отсюда: перейти прямо сейчас
            // значило бы открыть новое окно под ещё не закрытыми старыми.
            if (vm.Shell.IsMenuBlocked)
            {
                // СВЕРХУ СООБЩЕНИЕ, А НЕ ОКНО ОПЕРАЦИИ — не спрашиваем и не уходим. Диалог тоже
                // блокирует меню, но незавершённой операции за ним может не быть вовсе, а
                // главное: код, показавший вопрос, ПРОДОЛЖИТСЯ после ответа — и продолжится он
                // уже посреди нашего ухода. Клавиша тут по-прежнему молчит, как и раньше.
                if (vm.Shell.OverlayContent is MessagePanel)
                {
                    return;
                }

                if (!vm.Dialog.Confirm("Операция не завершена. Выйти?"))
                {
                    return;
                }

                vm.Shell.CloseAllModals();
                Dispatcher.BeginInvoke(new Action(() => QuickJump(vm, adding)),
                    System.Windows.Threading.DispatcherPriority.Background);
                return;
            }

            QuickJump(vm, adding);
            return;
        }

        // Ctrl+F — В СТРОКУ ПОИСКА (решение пользователя, 25.09.2026): курсор ставится в поиск
        // показанного окна (встроенное – первым, оно закрывает страницу), текст выделяется, чтобы
        // новый набор его заменил. Строки поиска узнаются по общему стилю («SearchBox», у словарей
        // дерева – «SearchBoxFill»): своего признака окнам заводить не нужно.
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F)
        {
            if (SearchFocus.FocusIn(ModalHost.Visibility == Visibility.Visible ? ModalHost : PageHost))
            {
                StopSecondDigitWait();
                e.Handled = true;
            }

            return;
        }

        // Ctrl+P / Ctrl+O / Ctrl+I / Ctrl+U – РЕЖИМ ПРОСМОТРА показанного окна: таблица, форма, иконки, сеть (решение пользователя, 18.10.2026;
        // ViewModeBox.SwitchIn – первый видимый переключатель, где режим есть).
        if (Keyboard.Modifiers == ModifierKeys.Control && ViewModeBox.CodeOfKey(e.Key) is { } viewMode)
        {
            if (ViewModeBox.SwitchIn(ModalHost.Visibility == Visibility.Visible ? ModalHost : PageHost, viewMode))
            {
                StopSecondDigitWait();
                e.Handled = true;
            }

            return;
        }

        // INSERT — «ДОБАВИТЬ ЗАПИСЬ» ПОКАЗАННОГО СПРАВОЧНИКА, ГДЕ БЫ НИ СТОЯЛ КУРСОР (решение пользователя, 04.10.2026):
        // выделенная запись добавлению не нужна, а без неё фокус часто вне таблицы (в меню) и до справочника клавиша
        // не доходила. В поле ввода Insert остаётся полю. F4 и Delete – у самой таблицы: им нужна строка.
        if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.Insert
            && e.OriginalSource is not (System.Windows.Controls.Primitives.TextBoxBase or ComboBox or PasswordBox)
            && ReferenceTableView.FindShown(ModalHost.Visibility == Visibility.Visible ? ModalHost : PageHost) is { } table
            && table.TryAddRecordByKey())
        {
            StopSecondDigitWait();
            e.Handled = true;
            return;
        }

        // Ctrl+O, Ctrl+D, Ctrl+P (показ полей «Объём», «Длина», «Площадь») СНЯТЫ (решение пользователя, 06.10.2026):
        // поля показываются всегда, их галочки в «Параметрах системы» скрыты.

        // ГОРЯЧИЕ КЛАВИШИ ОКНА ОТЧЁТА («Остатки и обороты», третье окно): Ctrl+0 — строки с
        // нулевыми значениями, Ctrl+Пробел — строки с пустым текстовым значением.
        //
        // ЛОВИМ ИХ ЗДЕСЬ, А НЕ В САМОМ ОКНЕ ОТЧЁТА. Обработчик окна отчёта срабатывает, только
        // если клавиатурный фокус стои́т ВНУТРИ него: щёлкнул мимо таблицы (по панели, по пути
        // провала, по кнопке) — и клавиша до отчёта уже не доходит, туннель идёт другой ветвью.
        // Здесь же, у самого окна программы, она приходит всегда, а показанное встроенное окно
        // мы и так знаем (Shell.OverlayContent).
        if (Keyboard.Modifiers == ModifierKeys.Control
            && e.Key is Key.D0 or Key.NumPad0 or Key.Space
            && vm.Shell.OverlayContent is AL.ViewModels.BalanceReportViewModel report)
        {
            e.Handled = true;

            // ДВУЗНАЧНЫЙ НАБОР ОТМЕНЯЕМ: «0» ушёл отчёту, и отпущенный следом Ctrl не должен
            // доигрывать ожидание («Ctrl+1 и больше ничего» — это операция 1).
            StopSecondDigitWait();

            if (e.Key == Key.Space)
            {
                report.ToggleHideEmptyCommand.Execute(null);
            }
            else
            {
                report.ToggleHideZeroRowsCommand.Execute(null);
            }

            return;
        }

        // Shift+Пробел — ГАЛОЧКА «Не показывать ветви с пустым значением» (решение пользователя, 12.10.2026), только в окне отчёта; в поле
        // ввода (строка поиска) клавиша остаётся за полем – там это пробел.
        if (Keyboard.Modifiers == ModifierKeys.Shift
            && e.Key == Key.Space
            && vm.Shell.OverlayContent is AL.ViewModels.BalanceReportViewModel branchReport
            && Keyboard.FocusedElement is not TextBox)
        {
            e.Handled = true;
            branchReport.ToggleHideEmptyBranchesCommand.Execute(null);
            return;
        }

        // Shift+0 — ГАЛОЧКА «Не показывать нули» (решение пользователя, 30.09.2026; с 25.09.2026 была
        // запасной клавишей Ctrl+0 – «строки и столбцы с нулевыми значениями»), только в окне отчёта.
        // Shift+0 – это ввод «)», поэтому в поле ввода (строка поиска) клавиша остаётся за полем.
        if (Keyboard.Modifiers == ModifierKeys.Shift
            && e.Key is Key.D0 or Key.NumPad0
            && vm.Shell.OverlayContent is AL.ViewModels.BalanceReportViewModel zeroReport
            && Keyboard.FocusedElement is not TextBox)
        {
            e.Handled = true;
            zeroReport.ToggleHideZeroValuesCommand.Execute(null);
            return;
        }

        // ЦИФРЫ — ПУНКТЫ МЕНЮ. Ctrl+цифра — операции, Ctrl+Shift+цифра — отчёты,
        // Ctrl+Alt+цифра — настройка; цифра это номер пункта в разделе (0 — десятый).
        //
        // ПУНКТОВ В РАЗДЕЛЕ ДЕВЯТНАДЦАТЬ, А ЦИФР ДЕСЯТЬ, поэтому у операций набор ДВУХЗНАЧНЫЙ: Ctrl+1 не
        // переходит сразу, а ЖДЁТ вторую цифру, не отпуская Ctrl: 1 и 0…9 — это
        // операции 10…19. Не дождались (время вышло, Ctrl отпущен или нажато другое) — это
        // операция 1, как и просили. Прочие цифры (2…9, 0) работают сразу: продолжения у них
        // нет. ТАК ЖЕ УСТРОЕН ЛЮБОЙ РАЗДЕЛ, где пунктов больше девяти (просьба 10.09.2026):
        // у отчётов их стало десять, и Ctrl+Shift+1, затем 0 ведёт на «10. Поставщики
        // объекта». Где пунктов меньше десяти (настройка) — ожидания нет вовсе.
        //
        // ПОЧЕМУ НЕ «Shift+цифра» И «Alt+цифра», КАК ПРОСИЛИ. Shift+цифра — это ввод знаков
        // (!, ", №, %, …): перехватив его, мы отняли бы у пользователя набор текста в любом
        // поле. Alt+цифра занята самой Windows (Alt с цифрами на дополнительной клавиатуре
        // вводит символ по коду — тем же приёмом набирают тире) и, кроме того, Alt в WPF
        // открывает доступ к подписям окна. Свободны только сочетания с Ctrl, поэтому разделы
        // различаются добавочной клавишей: Shift — отчёты, Alt — настройка.
        // РАЗДЕЛОВ ДВА (решение пользователя, 09.10.2026: «Действия» и «Отчёты» объединены): Ctrl+№ – «I. Действия», Ctrl+Alt+№ –
        // «II. Настройка»; Ctrl+Shift+№ (прежде «Отчёты») раздела больше не открывает.
        // CTRL И ALT ПОМЕНЯНЫ МЕСТАМИ (решение пользователя, 11.10.2026: «Ctrl удобнее» – им ходят внутри пункта): «I. Действия» –
        // Alt+№, «II. Настройка» – по-прежнему Ctrl+Alt+№. Alt с дополнительной клавиатурой – ввод знака по коду (тире), поэтому
        // у одного Alt – только цифры основного ряда.
        // SHIFT+№ – ТОЖЕ «II. НАСТРОЙКА» (решение пользователя, 11.10.2026; Ctrl+Alt+№ остаётся). Shift+цифра – ввод знака (!, ", №…),
        // поэтому в поле ввода клавиша остаётся полю (ShiftDigitFree), и только цифры основного ряда.
        if ((Keyboard.Modifiers == ModifierKeys.Alt ? MainRowDigitOf(e)
                : Keyboard.Modifiers == ModifierKeys.Shift && ShiftDigitFree() ? MainRowDigitOf(e)
                : Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Alt) ? DigitOf(e)
                : Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) ? DigitOf(e)   // «II. Отчёты» (28.10.2026)
                : null) is int position)
        {
            var section = Keyboard.Modifiers switch
            {
                ModifierKeys.Alt => 0,                                      // I. Действия
                ModifierKeys.Control | ModifierKeys.Shift => 1,             // II. Отчёты (решение пользователя, 28.10.2026)
                _ => 2                                                      // III. Настройка
            };

            // Автоповтор удержанной цифры – не новое нажатие (иначе Alt+1, удержанный дольше полсекунды, становился «11»;
            // ошибка пользователя с Ctrl+№, 26.10.2026, – см. DigitSequence).
            if (e.IsRepeat)
            {
                e.Handled = true;
                return;
            }

            // Правка в ячейке доводится до конца ПЕРЕД переходом — как при щелчке мышью.
            // Иначе набранное в ячейке значение не успевало уйти в привязку, и переход по
            // клавише терял его молча (у соседних горячих клавиш это уже делается).
            CommitOpenEditor();

            // Запоздавший щелчок по меню отменяем: клавиша свежее, и очередь не должна
            // перебить её своим переходом (см. _pendingNav).
            _pendingNav = null;

            // ВТОРАЯ ЦИФРА ДВУЗНАЧНОГО НАБОРА: ждали её после Ctrl+1 (или Ctrl+Shift+1).
            if (_awaitingSecondDigit)
            {
                var pending = _secondDigitSection;
                StopSecondDigitWait();

                // 0…9 — это пункты 10…19 ТОГО РАЗДЕЛА, В КОТОРОМ НАБРАНА ЕДИНИЦА (pending), а
                // не того, на который указывают добавочные клавиши СЕЙЧАС. Вторую цифру
                // набирают, не отпуская Ctrl, но Shift к этому времени обычно уже отпущен
                // (Ctrl+Shift+1, затем 0) — и требование «раздел должен совпасть» уводило набор
                // в «Операции»: открывался первый отчёт, а следом десятая операция.
                //
                // ГРАНИЦА ДВИНУЛАСЬ С 6 НА 7 вместе с появлением операции «15. Рабочее время»:
                // «Исправить» и «Отменить» сдвинулись на 16 и 17, и без этой правки до
                // последней операции нельзя было бы добраться с клавиатуры вовсе.
                // С 7 НА 9 — с пунктами «18. Корреспонденция» и «19. Принять решение»: они
                // стоят в том же разделе, и Ctrl+1, 8 / Ctrl+1, 9 должны вести на них. С
                // 19.09.2026 пункт один – «18. Одобрить/Отклонить» (Ctrl+1, 8); девятки нет.
                // ДВОЙКА ТОЖЕ ЖДЁТ ВТОРУЮ ЦИФРУ, где пунктов больше девятнадцати (05.10.2026: «20. Одобрить/Отклонить» –
                // Ctrl+2, затем 0); у единицы – пункты 10…19, у двойки – 20…29.
                var first = _secondDigitFirst;
                var target = position is >= 1 and <= 9 ? first * 10 + position
                    : position == 10 ? first * 10              // «0» после первой цифры — пункт 10 (20)
                    : 0;

                if (target > 0 && OpenMenuItem(vm, pending, target))
                {
                    e.Handled = true;
                    return;
                }

                if (OpenMenuItem(vm, pending, first))
                {
                    e.Handled = true;
                }

                // и продолжаем обычным путём — нажатая цифра сама по себе
            }

            // ПЕРВАЯ ЕДИНИЦА В РАЗДЕЛЕ С ДВУЗНАЧНЫМИ НОМЕРАМИ: не переходим, а ждём вторую
            // цифру, пока держат Ctrl (у операций — с давних пор, у отчётов — с 10.09.2026:
            // Ctrl+Shift+1, затем 0 ведёт на «10. Поставщики объекта»).
            if (position is 1 or 2 && HasSecondDigit(vm, section, position))
            {
                StartSecondDigitWait(vm, section, position);
                e.Handled = true;
                return;
            }

            if (OpenMenuItem(vm, section, position))
            {
                e.Handled = true;
            }

            return;
        }

    }

    // ==================== Двузначный набор операции (Ctrl+1 и ещё цифра) ====================

    /// <summary>Ждём вторую цифру после Ctrl+1 (пункты раздела 10…19).</summary>
    private bool _awaitingSecondDigit;

    /// <summary>Время на вторую цифру: не дождались — это первый пункт раздела.</summary>
    private System.Windows.Threading.DispatcherTimer? _secondDigitTimer;

    /// <summary>Модель, которой отдать «пункт 1», если продолжения не будет.</summary>
    private MainViewModel? _secondDigitOwner;

    /// <summary>Раздел, в котором набрана первая единица (0 — операции, 1 — отчёты, 2 — настройка).</summary>
    private int _secondDigitSection;

    /// <summary>
    /// Есть ли в разделе пункты с двузначными номерами. Раздел задаётся номером: 0 — операции,
    /// 1 — отчёты, 2 — настройка (просьба 10.09.2026: у отчётов пунктов стало десять, и до
    /// последнего нужно добираться так же — Ctrl+Shift+1, затем 0).
    /// </summary>
    /// <summary>Первая цифра двузначного набора: 1 (пункты 10…19) либо 2 (20…29).</summary>
    private int _secondDigitFirst = 1;

    private static bool HasSecondDigit(MainViewModel vm, int section, int first = 1)
        => vm.Nodes.Count > section && vm.Nodes[section].Children.Count > first * 10 - 1;

    private void StartSecondDigitWait(MainViewModel vm, int section, int first = 1)
    {
        StopSecondDigitWait();

        _awaitingSecondDigit = true;
        _secondDigitOwner = vm;
        _secondDigitSection = section;
        _secondDigitFirst = first;
        _secondDigitTimer = new System.Windows.Threading.DispatcherTimer
        {
            // ЧЕТЫРЕ СЕКУНДЫ (было одна). Пунктов с двузначными номерами много (10–19), и
            // секунды на вторую цифру не хватало: переход срывался на первую.
            Interval = TimeSpan.FromSeconds(4)
        };

        _secondDigitTimer.Tick += (_, _) =>
        {
            var owner = _secondDigitOwner;
            var pending = _secondDigitSection;
            var first = _secondDigitFirst;
            StopSecondDigitWait();

            // Время вышло — набранное считаем законченным: это первый пункт раздела.
            if (owner is not null)
            {
                OpenMenuItem(owner, pending, first);
            }
        };

        _secondDigitTimer.Start();
    }

    private void StopSecondDigitWait()
    {
        _awaitingSecondDigit = false;
        _secondDigitOwner = null;
        _secondDigitSection = 0;
        if (_secondDigitTimer is not null)
        {
            _secondDigitTimer.Stop();
            _secondDigitTimer = null;
        }
    }

    /// <summary>
    /// Alt отпустили (пункты меню с 11.10.2026 – Alt+№) — двузначного набора не будет: исполняем то, что набрано (первый
    /// пункт раздела). Ждать дольше нечего: продолжение набирают, НЕ ОТПУСКАЯ Alt.
    /// </summary>
    private void OnWindowPreviewKeyUp(object sender, KeyEventArgs e)
    {
        OnActionKeyUp(e);

        if (!_awaitingSecondDigit || (e.Key == Key.System ? e.SystemKey : e.Key) is not (Key.LeftAlt or Key.RightAlt))
        {
            return;
        }

        var owner = _secondDigitOwner;
        var pending = _secondDigitSection;
        var first = _secondDigitFirst;
        StopSecondDigitWait();
        if (owner is not null)
        {
            OpenMenuItem(owner, pending, first);
        }
    }

    /// <summary>Shift+цифра не нужна набору: курсор не в поле ввода (текст, пароль, редактируемый список).</summary>
    private static bool ShiftDigitFree()
        => Keyboard.FocusedElement is not (System.Windows.Controls.Primitives.TextBoxBase or PasswordBox)
           && Keyboard.FocusedElement is not ComboBox { IsEditable: true };

    /// <summary>Номер пункта – только по цифрам основного ряда (для одного Alt).</summary>
    private static int? MainRowDigitOf(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        return key is >= Key.D0 and <= Key.D9 ? DigitOf(e) : null;
    }

    /// <summary>
    /// Номер пункта, заданный клавишей: 1…9 — как есть, 0 — десятый. Годятся и цифры основного
    /// ряда, и дополнительной клавиатуры. Не цифра — null.
    /// </summary>
    private static int? DigitOf(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;   // с Alt клавиша приходит как System

        if (key is >= Key.D0 and <= Key.D9)
        {
            var d = key - Key.D0;
            return d == 0 ? 10 : d;
        }

        if (key is >= Key.NumPad0 and <= Key.NumPad9)
        {
            var d = key - Key.NumPad0;
            return d == 0 ? 10 : d;
        }

        return null;
    }

    /// <summary>
    /// Открыть пункт меню по номеру раздела (0 — операции, 1 — отчёты, 2 — настройка) и номеру
    /// пункта в нём. Переход — ТОТ ЖЕ, что мышью: раскрываем раздел, переходим, выделяем пункт
    /// (программную пометку ставит сам переход). Нет такого пункта — ничего не делаем и клавишу
    /// не съедаем: пусть достанется окну.
    /// </summary>
    private bool OpenMenuItem(MainViewModel vm, int section, int position)
    {
        // Меню заблокировано открытым окном операции — клавиша не работает, как не работает и
        // сама мышь по меню: уйти посреди начатой операции нельзя.
        if (vm.Shell.IsMenuBlocked || section < 0 || section >= vm.Nodes.Count)
        {
            return false;
        }

        var branch = vm.Nodes[section];
        var children = branch.Children;
        if (position < 1 || position > children.Count)
        {
            return false;
        }

        branch.IsExpanded = true;
        vm.Navigate(children[position - 1]);

        // И ПОКАЗАТЬ пункт. Обычно это уже сделано сменой выделения, но если пункт был выделен
        // и раньше (ту же клавишу нажали дважды), дерево о смене не сообщает — а пролистать
        // всё равно надо: список меню мог быть отмотан в другое место.
        ScrollMenuTo(children[position - 1]);
        return true;
    }

    /// <summary>
    /// СКРЫТЬ (ИЛИ ВЕРНУТЬ) ПРАВУЮ ПАНЕЛЬ на время перехода ко второму окну операции.
    ///
    /// ГАСИМ ПАНЕЛЬ ЦЕЛИКОМ, А НЕ ОДНУ СТРАНИЦУ (замечание пользователя). Заголовок раздела со
    /// значками «Назад» и «Помощь» живёт в ОБЩЕЙ ШАПКЕ, выше страницы: пока гасилась только
    /// страница, первое окно всё равно проступало своим заголовком.
    ///
    /// Прозрачность, а не Visibility: разметка остаётся построенной, и возврат не стоит ничего —
    /// панель просто проступает. На время перехода её закрывает снимок прежнего кадра, чтобы не было чёрной паузы.
    /// Встроенному окну (ModalHost) это не мешает: оно лежит рядом,
    /// а не внутри панели.
    ///
    /// Метод статический: зовут его представления страниц, которым до окна не дотянуться иначе.
    /// </summary>
    internal static void DimShellPage(bool on)
    {
        if (Application.Current?.MainWindow is MainWindow window && window.RightPane is not null)
        {
            // СЧИТАЕМ ВЛОЖЕННОСТЬ, А НЕ ДЕРЖИМ ПРИЗНАК. Гасят панель пять разных путей, и
            // просьбы могут перекрыться (удержанная Ctrl+«+» повторяется, пока её держат).
            // С простым признаком первый же возврат отпускал бы панель, хотя другой путь ещё
            // ждёт своего окна, — и первое окно проступило бы ровно там, где его прячут.
            if (on && window._dimDepth == 0 && window.RightPane.ActualWidth > 0 && window.RightPane.ActualHeight > 0)
            {
                var dpi = VisualTreeHelper.GetDpi(window.RightPane);
                var snapshot = new System.Windows.Media.Imaging.RenderTargetBitmap(
                    (int)Math.Ceiling(window.RightPane.ActualWidth * dpi.DpiScaleX),
                    (int)Math.Ceiling(window.RightPane.ActualHeight * dpi.DpiScaleY),
                    dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                snapshot.Render(window.RightPane);
                snapshot.Freeze();
                window.TransitionPreview.Source = snapshot;
                window.TransitionPreview.Visibility = Visibility.Visible;
            }
            window._dimDepth = on ? window._dimDepth + 1 : Math.Max(0, window._dimDepth - 1);
            if (window._dimDepth == 0)
            {
                window.TransitionPreview.Visibility = Visibility.Collapsed;
                window.TransitionPreview.Source = null;
            }

            var dim = window._dimDepth > 0;
            window.RightPane.Opacity = dim ? 0d : 1d;

            // НЕВИДИМОЕ — НЕ НАЖИМАЕТСЯ. Прозрачность сама по себе ввод не отнимает: по
            // невидимой панели можно попасть мышью и уйти в неё табуляцией, а ждать своего окна
            // она может заметно долго (список читается из базы). Возвращаем ввод вместе с видом.
            window.RightPane.IsHitTestVisible = !dim;
        }
    }

    /// <summary>Сколько путей сейчас просят спрятать правую панель (см. DimShellPage).</summary>
    private int _dimDepth;

    /// <summary>
    /// БЫСТРЫЙ ПЕРЕХОД ПО Ctrl+«+» / Ctrl+«−»: пустая форма добавления или окно ручного
    /// выбытия. Вынесено отдельно, потому что зовётся с двух сторон — сразу и отложенно,
    /// после закрытия незавершённой операции (см. вопрос «Операция не завершена. Выйти?»).
    /// </summary>
    private void QuickJump(MainViewModel vm, bool adding)
    {
        // «Добавить» – действие «1. Выбрать объект» (09.10.2026): пустая форма – тем же путём, что ручное выбытие.
        OpenManualDeparture(vm, adding);
    }

    /// <summary>Просьба открыть окно ручного выбытия уже стои́т в очереди (см. ниже).</summary>
    private bool _manualDepartureQueued;

    /// <summary>
    /// ОКНО РУЧНОГО ВЫБЫТИЯ по Ctrl+«−»: пункт «Удалить» открывается без выбранного объекта,
    /// и экран сам показывает окно ручного ввода — ровно то же, что Ctrl+щелчок по кнопке
    /// «Выбрать для удаления» (см. DeleteObjectsViewModel.RunSelectionAction без строк).
    ///
    /// ПУНКТ ИЩЕМ ПО ТИПУ, А НЕ ПО НОМЕРУ: номера пунктов меню менялись уже дважды (появление
    /// «Рабочего времени» сдвинуло «Исправить» и «Отменить»), и вписанная сюда четырнадцатая
    /// позиция при следующем таком добавлении молча открывала бы чужую операцию.
    /// </summary>
    private void OpenManualDeparture(MainViewModel vm, bool adding = false)
    {
        // ОДНА ПРОСЬБА ЗА РАЗ. Клавиша повторяется, пока её держат, а окно открывается
        // отложенно: без этого запора каждое повторение ставило бы в очередь своё окно, и
        // пользователю пришлось бы закрывать их стопкой.
        if (_manualDepartureQueued || vm.Nodes.Count == 0)
        {
            return;
        }

        // «Добавить» и «Удалить» живут в окне выбора «1. Объекты» – ищем по типу там же.
        CurrentObjectsViewModel? action = adding ? vm.FindPage<AddObjectsViewModel>() : vm.FindPage<DeleteObjectsViewModel>();
        if (action is null || vm.Shell.IsMenuBlocked)
        {
            return;
        }

        // ОКНО – СРАЗУ ПОВЕРХ ТЕКУЩЕГО ЭКРАНА, БЕЗ ПЕРЕХОДА В «1. ОБЪЕКТЫ» (решение пользователя, 15.10.2026): прежде окно выбора
        // сперва переключалось на «Добавить»/«Удалить», и под пригашенной панелью перечитывался и перестраивался список (~1 с на
        // нажатие). Теперь пользователь остаётся там, где был.
        CommitOpenEditor();
        _manualDepartureQueued = true;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _manualDepartureQueued = false;
            // ПОВЕРХ ВСТРОЕННЫХ ОКОН, НЕ БЛОКИРУЮЩИХ МЕНЮ, – тоже («Трассировка», «Формы», отчёты; ошибка пользователя, 15.10.2026):
            // окно ввода встаёт в стопку над ними, закрыв его, пользователь возвращается туда же. Окно действия (меню заблокировано) –
            // нет: о нём спрашивает «Операция не завершена. Выйти?» до сюда.
            if (DataContext is not MainViewModel now || now.Shell.IsMenuBlocked)
            {
                return;
            }

            UiBusy.UntilRendered();   // песочные часы на время открытия – как у того же действия кнопкой
            var menu = now.FindPage<ObjectChooserViewModel>()?.ObjectMenu;
            var ran = menu is not null
                ? menu.Run(null, System.Array.Empty<System.Data.DataRowView>(), blank: true,
                    menu.EntryFor(adding ? ObjectMenuKind.Add : ObjectMenuKind.Delete))
                : action.RunSelectionAction(System.Array.Empty<System.Data.DataRowView>());
            if (!ran)
            {
                return;
            }

            // ПОСЛЕ ЗАПИСИ – как после всякого действия (в «1. Объекты» – на «Текущие объекты»; см. MainViewModel.AfterManualEntry).
            // Нижнюю таблицу выбора не чистим: клавишу нажимают с любого экрана, отбора она не отменяет.
            now.AfterManualEntry(action);
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    /// Нажать кнопку действия видимого сейчас окна. Ищем в ТОМ поддереве, которое пользователь
    /// видит: открыто встроенное окно — в нём, иначе — на странице раздела. Иначе Ctrl+Enter в
    /// окне операции нажимал бы кнопку страницы под ним.
    ///
    /// Как узнаём кнопку — по двум признакам, в порядке надёжности:
    ///   1) IsDefault — так помечены кнопки записи во всех окнах операций и панелях;
    ///   2) имя «OkButton» — общее соглашение этих же окон (на случай, если IsDefault забыли).
    /// Недоступную (IsEnabled=false) и скрытую кнопку не нажимаем — ровно как мышь.
    /// Не нашли — возвращаем false, и клавиша достаётся окну (вдруг у него своё значение).
    /// </summary>
    private bool PressActionButton()
    {
        DependencyObject? host = ModalHost is { IsVisible: true } ? ModalHost : PageHost;
        if (host is null)
        {
            return false;
        }

        var button = FindActionButton(host, ActionMark.Marked)
                     ?? FindActionButton(host, ActionMark.Default)
                     ?? FindActionButton(host, ActionMark.Name);
        if (button is null)
        {
            return false;
        }

        // Правка в открытом редакторе ячейки иначе осталась бы незаписанной: кнопка читает
        // значения полей, а редактор отдаёт своё значение только при завершении правки.
        // Тот же приём, что у кнопок мышью (они получают фокус и закрывают редактор).
        button.Focus();

        // Нажимаем ВРУЧНУЮ, повторяя то, что делает штатный ButtonBase.OnClick: сначала
        // событие Click, затем привязанная КОМАНДА. Одного RaiseEvent мало — кнопки «Перейти»,
        // «Сохранить», «Дальше» работают на командах и промолчали бы, а клавиша при этом
        // считалась бы обработанной. Автоматный ButtonAutomationPeer.Invoke() тоже не годится:
        // он откладывает нажатие в очередь диспетчера, и признак ниже к моменту нажатия уже
        // снят — а нам нужно именно СИНХРОННОЕ нажатие.
        //
        // На время нажатия поднимаем признак «нажато с клавиатуры»: на некоторых экранах Ctrl
        // у кнопки означает особый режим («Добавить» без образца, ручной ввод в «Удалить»), а
        // Ctrl в этот момент как раз зажат — им и нажали клавишу.
        FromActionKey = true;
        try
        {
            EditFlow.ArmIfOkButton(button);   // ошибка поля – сперва без сообщения (07.10.2026)
            button.RaiseEvent(new RoutedEventArgs(
                System.Windows.Controls.Primitives.ButtonBase.ClickEvent, button));

            if (button.Command is { } command && command.CanExecute(button.CommandParameter))
            {
                command.Execute(button.CommandParameter);
            }
        }
        finally
        {
            FromActionKey = false;
        }

        return true;
    }

    /// <summary>
    /// Нажать кнопку листания записей («Предыдущая»/«Следующая») видимого сейчас окна.
    ///
    /// Кнопку узнаём по ПРИВЯЗКЕ команды, а не по пометке в разметке: панелей навигации в
    /// программе полтора десятка, и все они устроены одинаково — команда называется
    /// «PrevЧто-тоCommand» / «NextЧто-тоCommand» (PrevRecord, PrevRow, PrevPart, PrevBefore).
    /// Помечать каждую кнопку руками значило бы завести тридцать с лишним пометок и
    /// обязанность не забывать их впредь; имя привязки эти окна и так соблюдают.
    ///
    /// Невидимые и недоступные пропускаем — этим же отсекаются панели скрытых ярлыков и
    /// вторая панель окна, показывающая другую сторону («Было»/«Стало»).
    /// </summary>
    private bool PressNavButton(bool next)
    {
        DependencyObject? host = ModalHost is { IsVisible: true } ? ModalHost : PageHost;
        if (host is null || FindNavButton(host, next) is not { } button)
        {
            return false;
        }

        if (button.Command is not { } command || !command.CanExecute(button.CommandParameter))
        {
            return false;
        }

        // ФОКУС НЕ ТРОГАЕМ. Сначала он переносился на саму кнопку — чтобы закрыть открытый
        // редактор ячейки и не потерять набранное. Но на первой (последней) записи кнопка
        // сразу становится НЕДОСТУПНОЙ, и WPF уводит фокус с недоступного элемента на
        // соседний — листать обратно было уже нечем. Правку закрываем иначе: говорим об
        // этом самой таблице, в которой стоит курсор, а фокус остаётся где был.
        CommitOpenEditor();
        command.Execute(button.CommandParameter);
        return true;
    }

    /// <summary>
    /// Завершить правку в открытом редакторе ячейки — той таблицы, где сейчас курсор.
    /// Иначе набранное пропадёт: листание пересобирает поля формы, а редактор отдаёт своё
    /// значение только при завершении правки.
    /// </summary>
    private static void CommitOpenEditor()
    {
        // Только видимый элемент: у текстового содержимого (ContentElement) визуального
        // родителя нет, и обход по нему бросил бы исключение.
        if (Keyboard.FocusedElement is not System.Windows.Media.Visual focused)
        {
            return;
        }

        for (DependencyObject? node = focused; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is System.Windows.Controls.DataGrid grid)
            {
                grid.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Row, true);
                return;
            }
        }
    }

    /// <summary>Первая видимая доступная кнопка листания в поддереве (по имени привязки команды).</summary>
    private static System.Windows.Controls.Button? FindNavButton(DependencyObject root, bool next)
    {
        if (root is System.Windows.Controls.Button b && b.IsVisible && b.IsEnabled
            && System.Windows.Data.BindingOperations
                .GetBinding(b, System.Windows.Controls.Primitives.ButtonBase.CommandProperty)?.Path.Path
                is { Length: > 0 } path
            && path.EndsWith("Command", StringComparison.Ordinal)
            && path.StartsWith(next ? "Next" : "Prev", StringComparison.Ordinal)
            // МЕЖДУ «Next/Prev» И «Command» ОБЯЗАНО БЫТЬ СЛОВО — «Record», «Row», «Part»,
            // «Before». Ровно «NextCommand» — это не листание записей, а кнопка «Дальше»
            // в настройке отчёта, и нажимать её стрелкой не нужно.
            && path.Length > (next ? "Next" : "Prev").Length + "Command".Length)
        {
            return b;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            if (FindNavButton(VisualTreeHelper.GetChild(root, i), next) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// Кнопку действия нажали общей клавишей (Ctrl+Enter), а не мышью. Обработчикам, которые
    /// смотрят на зажатый Ctrl как на особый режим, нужно в этот момент считать, что Ctrl не
    /// нажат: он нажат ради самой клавиши.
    /// </summary>
    internal static bool FromActionKey { get; private set; }

    /// <summary>Чем помечена кнопка действия: пометкой экрана, IsDefault или именем «OkButton».</summary>
    private enum ActionMark { Marked, Default, Name }

    /// <summary>
    /// Первая подходящая кнопка в поддереве. Порядок поиска — от точного к общему: сначала
    /// явная пометка страницы (ActionButton.IsAction), затем IsDefault (кнопки записи во
    /// встроенных окнах), затем имя «OkButton» — общее соглашение тех же окон.
    /// Скрытые и недоступные пропускаем и ищем дальше: на одном экране кнопок действия бывает
    /// две (например, «Выбрать для актуализации» и «Соединить»), но видна из них всегда одна.
    /// </summary>
    private static System.Windows.Controls.Button? FindActionButton(DependencyObject root, ActionMark mark)
    {
        if (root is System.Windows.Controls.Button b
            && (mark switch
            {
                ActionMark.Marked => ActionButton.GetIsAction(b),
                ActionMark.Default => b.IsDefault,
                _ => b.Name == "OkButton"
            })
            && b.IsVisible && b.IsEnabled)
        {
            return b;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            if (FindActionButton(VisualTreeHelper.GetChild(root, i), mark) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// Пункт, на который надо перейти отложенно (см. <see cref="OnTreeSelectedItemChanged"/>).
    /// Один на всё окно: частые щелчки не копят переходы, а лишь меняют цель последнего.
    /// </summary>
    private NavItemViewModel? _pendingNav;

    /// <summary>
    /// Пролистать меню к пункту, чтобы он стал ВИДЕН. Выделения мало: при быстром переходе
    /// (горячая клавиша, перетаскивание на пункт, возврат «на прежний экран») нужный пункт может
    /// оказаться за краем списка — подсветка есть, а увидеть её нельзя, и непонятно, в какой
    /// операции находишься. Щелчку мышью это не мешает: пункт под курсором и так на виду,
    /// а видимую строку прокрутка не трогает.
    /// </summary>
    private void ScrollMenuTo(NavItemViewModel? node)
    {
        if (node is null)
        {
            return;
        }

        // СНАЧАЛА РАСКРЫТЬ ВЕТВЬ, в которой пункт лежит: у свёрнутой ветви строки детей либо не
        // созданы вовсе, либо не показаны — листать не к чему. Раскрытие идёт через МОДЕЛЬ:
        // строке присваивать нельзя (локальное значение навсегда перебивает привязку стиля,
        // см. ExpandBranch).
        if (DataContext is MainViewModel main)
        {
            foreach (var branch in main.Nodes)
            {
                foreach (var child in branch.Children)
                {
                    if (ReferenceEquals(child, node))
                    {
                        branch.IsExpanded = true;
                        break;
                    }
                }
            }
        }

        // ОДИН отложенный вызов на всё окно — как и у отложенного перехода (_pendingNav):
        // при частых щелчках листать надо к последнему пункту, а не обходить дерево на каждый.
        var first = _pendingScroll is null;
        _pendingScroll = node;
        if (!first)
        {
            return;
        }

        // ОТЛОЖЕННО. Ветвь раздела раскрывается непосредственно перед переходом, и строки дерева
        // к этому моменту ещё не разложены — двигать было бы нечего. Приоритет Loaded: раскладка
        // (она идёт по Render, приоритетом выше) уже посчитана, строки на местах.
        Dispatcher.BeginInvoke(new Action(ScrollMenuNow), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Собственно прокрутка (отложенная часть <see cref="ScrollMenuTo"/>).
    ///
    /// Двигаем полосу прокрутки САМИ, а не через BringIntoView. У строки меню свой шаблон, и её
    /// собственные размеры — это ЗАГОЛОВОК ВМЕСТЕ С ПОДДЕРЕВОМ (в шаблоне они лежат в одной
    /// стопке). «Показать целиком» для ветви означало бы показать весь раздел, то есть увести
    /// список совсем не туда. Нам нужна одна строка — её и показываем, и только если она
    /// действительно вышла за край.
    /// </summary>
    private void ScrollMenuNow()
    {
        var target = _pendingScroll;
        _pendingScroll = null;

        if (target is null || FindMenuContainer(Menu, target) is not { } item)
        {
            return;
        }

        // СТРОКА ЕЩЁ НЕ РАЗМЕЩЕНА. Ветвь раскрыли только что, и её строки могли не пройти
        // раскладку: у них нулевая высота, а место в списке ещё не определено — прокрутка ушла
        // бы наугад. Даём разложиться и пробуем ещё раз, ОДИН раз (иначе при по-настоящему
        // скрытой строке получился бы вечный круг).
        if (!item.IsVisible || item.ActualHeight <= 0)
        {
            if (_scrollRetry)
            {
                _scrollRetry = false;
                return;
            }

            _scrollRetry = true;
            _pendingScroll = target;
            Dispatcher.BeginInvoke(new Action(ScrollMenuNow),
                System.Windows.Threading.DispatcherPriority.Background);
            return;
        }

        _scrollRetry = false;

        if (FindChild<System.Windows.Controls.ScrollViewer>(Menu) is not { } scroll)
        {
            item.BringIntoView();
            return;
        }

        // Высота САМОЙ строки: первый потомок шаблона — заголовок (Grid), за ним ItemsPresenter
        // с детьми. Не нашли — берём высоту всей ветви, но не больше разумной строки.
        var rowHeight = System.Math.Min(item.ActualHeight, 48);
        if (VisualTreeHelper.GetChildrenCount(item) > 0
            && VisualTreeHelper.GetChild(item, 0) is FrameworkElement root
            && VisualTreeHelper.GetChildrenCount(root) > 0
            && VisualTreeHelper.GetChild(root, 0) is FrameworkElement header
            && header.ActualHeight > 0)
        {
            rowHeight = header.ActualHeight;
        }

        double top;
        try
        {
            top = item.TransformToAncestor(scroll).Transform(new Point(0, 0)).Y;
        }
        catch (System.InvalidOperationException)
        {
            return; // строка ещё не в визуальном дереве — двигать нечего
        }

        // Двигаем ТОЛЬКО если строка и правда вышла за край: видимую не дёргаем (иначе список
        // подпрыгивал бы на отступ при каждом переходе на и без того видимый пункт).
        const double margin = 8;
        if (top < 0)
        {
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset + top - margin);
        }
        else if (top + rowHeight > scroll.ViewportHeight)
        {
            scroll.ScrollToVerticalOffset(
                scroll.VerticalOffset + (top + rowHeight) - scroll.ViewportHeight + margin);
        }
    }

    /// <summary>Повторная попытка прокрутки уже была (см. <see cref="ScrollMenuNow"/>).</summary>
    private bool _scrollRetry;

    /// <summary>Пункт, к которому надо пролистать меню (см. <see cref="ScrollMenuTo"/>).</summary>
    private NavItemViewModel? _pendingScroll;

    /// <summary>
    /// Строка дерева меню для пункта. Ищем сверху вниз и в свёрнутые ветви заходим тоже: у
    /// НИКОГДА не раскрывавшейся ветви строк детей нет вовсе (их и не найдём — просто пойдём
    /// дальше), а у раскрывавшейся и свёрнутой они остаются. Ветвь к этому моменту уже раскрыта
    /// вызывающим, но полагаться на это не станем: невидимую строку отсечёт сама прокрутка.
    ///
    /// Опора на готовые строки (ItemContainerGenerator) верна, пока меню НЕ ВИРТУАЛИЗИРУЕТСЯ:
    /// TreeView по умолчанию строит все строки сразу, и в проекте виртуализация нигде не
    /// включена. Включат ради длинного меню — этот поиск замолчит именно на том случае, ради
    /// которого написан (пункт за краем списка), и понадобится BringIndexIntoView.
    /// </summary>
    private static TreeViewItem? FindMenuContainer(ItemsControl parent, NavItemViewModel node)
    {
        foreach (var item in parent.Items)
        {
            if (parent.ItemContainerGenerator.ContainerFromItem(item) is not TreeViewItem container)
            {
                continue;
            }

            if (ReferenceEquals(item, node))
            {
                return container;
            }

            if (FindMenuContainer(container, node) is { } deep)
            {
                return deep;
            }
        }

        return null;
    }

    private void OnTreeSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (DataContext is MainViewModel vm && e.NewValue is NavItemViewModel node)
        {
            // Показать выделенный пункт — при любом переходе, хоть мышью, хоть программном.
            ScrollMenuTo(node);

            // ВЫДЕЛЕНИЕ ПОСТАВИЛА ПРОГРАММА — переход уже сделан, второй раз не надо.
            // Без этого клик по «Текущему субъекту» открывал корневую таблицу и тут же
            // закрывал её (щелчок по текущему пункту закрывает окно), возвращая на дерево.
            if (ReferenceEquals(node, vm.ProgrammaticSelection))
            {
                vm.ProgrammaticSelection = null;

                // Программный переход СВЕЖЕЕ любого отложенного щелчка: щёлкнули по меню и тут
                // же нажали «назад» – возврат не должен быть перебит запоздавшим щелчком.
                _pendingNav = null;
                return;
            }

            // Выделили другой пункт — прежняя метка устарела и не должна съесть чужой переход.
            vm.ProgrammaticSelection = null;

            // Навигацию (и возможный вопрос «Сохранить?») запускаем ОТЛОЖЕННО — после того как
            // дерево завершит смену выделения. Модальный диалог, показанный прямо в обработчике
            // SelectedItemChanged, прокручивает очередь сообщений и ломает выделение TreeView: оно
            // откатывается на родителя раздела («Настройка»), и туда же уезжал переход (пункты
            // «Умолчания» и др.). При отложенном запуске выделение уже зафиксировано на нужном
            // пункте — диалогу нечего портить, и переход идёт куда просили.
            //
            // ОДНА ОГОВОРКА к отложенности. Пока вызов ждёт своей очереди, программа может
            // успеть открыть ВСТРОЕННОЕ ОКНО (клик по «Текущему субъекту»: сначала переход в
            // справочник субъектов, следом — корневая таблица окном). Встроенное окно держит
            // вложенный цикл сообщений, и отложенный вызов выполняется ВНУТРИ него — то есть
            // уже поверх открытого окна. Navigate в этот момент закрывает только что открытое
            // окно (щелчок по текущему пункту закрывает окно — правило NavigateCore), и окно
            // «смаргивало», возвращая на страницу-дерево.
            //
            // Поэтому запоминаем СЧЁТЧИК показов окон на момент постановки в очередь: если он
            // изменился, значит окно за это время открылось, наш переход уже отработал, и
            // повторять его не нужно. Счётчик, а не признак «окно открыто»: закрытие окна
            // снимает признак не сразу (окно разворачивается из вложенного цикла), и связка
            // «одно окно закрылось, другое открылось» выглядела бы как «ничего не менялось».
            // Клик по меню без открытия окон (счётчик не изменился) работает как прежде.
            // И ещё одно: щелчки бывают ЧАСТЫЕ. Каждый переход перечитывает справочники из базы,
            // и пять щелчков подряд — это пять полных перерисовок правой панели одна поверх
            // другой. Промежуточные страницы никому не нужны: показать надо ту, на которой
            // пользователь остановился. Поэтому в очереди держится ОДИН отложенный переход, а
            // пункт берётся самый свежий на момент исполнения.
            _pendingNav = node;

            var generation = vm.Shell.ModalGeneration;
            Dispatcher.BeginInvoke(new Action(() =>
                {
                    // СНАЧАЛА своё поколение, и только потом забираем цель: цель теперь общая, и
                    // отказавшийся вызов не вправе её съедать – она может принадлежать более
                    // позднему щелчку, чей вызов ещё впереди в очереди.
                    if (vm.Shell.ModalGeneration != generation)
                    {
                        // ПЕРЕХОД ОТМЕНЁН — ВЕРНУТЬ ПОДСВЕТКУ НА ОТКРЫТУЮ СТРАНИЦУ.
                        //
                        // Дерево меню переставляет выделение САМО, ещё до нашего отложенного
                        // вызова: выделение — дело TreeView, а переход — наше. Обычно они сходятся,
                        // но здесь переход не состоялся, и подсветка оставалась на пункте, куда
                        // так и не ушли. Виднее всего это на «Параметрах системы»: неверная «Цена
                        // рабочего времени» проверяется при потере фокуса, то есть ровно на щелчке
                        // по меню, — окно с ошибкой возвращает на страницу параметров, а подсветка
                        // уже стояла на том пункте, который человек ткнул (замечено пользователем).
                        //
                        // ЕСЛИ ЗА ЭТО ВРЕМЯ ЩЁЛКНУЛИ ЕЩЁ РАЗ — не трогаем ничего: цель в очереди
                        // чужая, её переход впереди и сам поставит выделение куда надо. Иначе мы
                        // сняли бы подсветку с пункта, куда программа как раз идёт.
                        if (_pendingNav is null || ReferenceEquals(_pendingNav, node))
                        {
                            _pendingNav = null;
                            RestoreMenuSelection(vm);
                        }

                        return;
                    }

                    var target = _pendingNav;
                    _pendingNav = null;
                    if (target is null)
                    {
                        return;
                    }

                    vm.Navigate(target);
                }),
                System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    /// <summary>
    /// ПОДСВЕТКА МЕНЮ — НА ТУ СТРАНИЦУ, ЧТО ОТКРЫТА. Зовётся, когда переход по щелчку не
    /// состоялся: выделение TreeView уже уехало на несостоявшуюся цель, и меню противоречило
    /// бы правой панели.
    ///
    /// Сначала снимаем выделение со всех прочих пунктов, и только потом ставим своё: открытая
    /// страница может в дереве меню и не лежать вовсе («О программе», встроенные окна), и
    /// одного IsSelected на ней было бы мало — подсветка осталась бы на чужом пункте.
    ///
    /// Своё выделение ставим С ПОМЕТКОЙ «выделили программой»: без неё дерево подняло бы
    /// SelectedItemChanged, а тот — ещё один переход, уже на текущую страницу; щелчок по
    /// текущему пункту закрывает встроенные окна, и окно с ошибкой «смаргивало» бы.
    /// </summary>
    private void RestoreMenuSelection(MainViewModel vm)
    {
        // Окно действия подсвечивается своим окном выбора (07.10.2026).
        if ((vm.SelectedContent?.Host ?? vm.SelectedContent?.MenuOwner ?? vm.SelectedContent) is not { } current || current.IsSelected)
        {
            return;
        }

        // ОТКРЫТАЯ СТРАНИЦА НЕ ВСЕГДА ЕСТЬ ПУНКТ МЕНЮ — тогда не трогаем НИЧЕГО.
        //
        // Пункты-справочники (ReferenceNavViewModel) показывают не себя, а свою
        // таблицу-владельца: подсвечен пункт, а SelectedContent — таблица, и это разные
        // объекты. Так же и «О программе», и встроенные окна. Сняв выделение со всех
        // «чужих» пунктов, мы погасили бы верную подсветку, а поставить её было бы некуда:
        // страницы в дереве нет, и IsSelected на ней ничего не значит. Меню осталось бы
        // вовсе без подсветки — хуже, чем неверная.
        if (!InMenu(vm.Nodes, current))
        {
            return;
        }

        ClearMenuSelection(vm.Nodes, current);

        vm.ProgrammaticSelection = current;
        current.IsSelected = true;
    }

    /// <summary>Лежит ли пункт в дереве меню (искать надо и в ветвях).</summary>
    private static bool InMenu(
        System.Collections.Generic.IEnumerable<NavItemViewModel> nodes, NavItemViewModel needle)
    {
        foreach (var node in nodes)
        {
            if (ReferenceEquals(node, needle) || InMenu(node.Children, needle))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Снять выделение со всех пунктов дерева меню, кроме одного.</summary>
    private static void ClearMenuSelection(
        System.Collections.Generic.IEnumerable<NavItemViewModel> nodes, NavItemViewModel keep)
    {
        foreach (var node in nodes)
        {
            if (!ReferenceEquals(node, keep) && node.IsSelected)
            {
                node.IsSelected = false;
            }

            ClearMenuSelection(node.Children, keep);
        }
    }

    // ==================== Быстрый переход на пункт меню ====================

    /// <summary>
    /// ПУНКТ МЕНЮ ПРИНИМАЕТ ПЕРЕНОС: пункт задан своей моделью, перенос – его
    /// данными. Так же спрашивает и правое меню окон объектов (решение пользователя, 22.09.2026):
    /// оно дублирует перетаскивание, и правила у них обязаны быть одни.
    /// </summary>
    private static CurrentObjectsViewModel? DropTargetFor(object? target, IDataObject data,
        out System.Collections.Generic.List<System.Data.DataRowView> rows,
        out System.Collections.Generic.List<DraggedObject> objects)
    {
        target = Unhost(target);

        // Тащить можно из таблицы (строки списка) и с дерева (сами объекты) — форматы
        // разные, дальше всё общее.
        // Строки из ВЕРХНЕЙ таблицы (DragFormat) и из НИЖНЕЙ таблицы выбора
        // (DragRemoveFormat) — на пункт меню принимаются одинаково: это тот же объект.
        rows = data.GetData(ChosenTableController.DragFormat)
            as System.Collections.Generic.List<System.Data.DataRowView>
            ?? data.GetData(ChosenTableController.DragRemoveFormat)
            as System.Collections.Generic.List<System.Data.DataRowView>
            ?? new System.Collections.Generic.List<System.Data.DataRowView>();

        objects = data.GetData(DraggedObject.DragFormat)
            as System.Collections.Generic.List<DraggedObject>
            ?? new System.Collections.Generic.List<DraggedObject>();

        var count = rows.Count + objects.Count;
        if (count == 0 || target is not CurrentObjectsViewModel vm
            || !vm.AcceptsDrop)
        {
            return null;
        }

        // Операция берёт только один объект — несколько на неё не бросить. Кроме окна выбора (решение пользователя, 09.10.2026):
        // брошенное ложится в нижнюю таблицу, лишнее отклоняет кнопка при нажатии.
        if (!vm.IsHosted && vm.MaxChosen > 0 && count > vm.MaxChosen)
        {
            return null;
        }

        // Минимум объектов (MinChosen у «Соединить»/«Сплавить» = 2) при перетаскивании НЕ
        // проверяем: один объект тоже принимаем — он просто ложится в нижнюю таблицу выбора,
        // а недобор до минимума пользователь дополнит сам. Требование минимума остаётся на
        // самом действии (кнопка операции), а не на перетаскивании.

        // И объекты должны подходить операции: элементарный не разобрать, фактический
        // не актуализировать. Проверяем ДО броска — курсор сразу покажет запрет, а не
        // после открытия окна сообщением.
        foreach (var row in rows)
        {
            if (!vm.AcceptsRow(row))
            {
                return null;
            }

            // ВЫБЫВШИЙ ОБЪЕКТ не принимается: операции работают с тем, что есть в наличии, и такой объект в их списке не найдётся: раньше пункт зеленел, а после
            // броска приходило «объект не подходит или уже выбыл». Столбец «Дата выбытия» есть
            // не у всякого списка (его добавляют «Все объекты» и перетаскивание операции) —
            // нет столбца, значит и выбывших там быть не может.
            if (row.Row.Table.Columns.Contains("Дата выбытия")
                && row["Дата выбытия"] is not (null or DBNull))
            {
                return null;
            }
        }

        foreach (var obj in objects)
        {
            if (!vm.Accepts(obj.Composite, obj.Complex, obj.Planned))
            {
                return null;
            }

            // Навязанный операцией разряд (LockedPlanned) — и для переноса С ДЕРЕВА: у строк
            // списка это уже проверено в AcceptsRow, а узел дерева шёл мимо, и пункт зеленел
            // там, где бросок заведомо не пройдёт.
            if (vm.LockedPlannedKind is { } lp
                && !CurrentObjectsViewModel.PlannedChoiceAccepts(lp, obj.Planned, obj.Obligation, operationRestriction: true))
            {
                return null;
            }

            // ОТРИЦАТЕЛЬНЫЙ (плановое выбытие) объект — туда же: для строк списка его отсекает
            // AcceptsRow, а узел дерева проверить было нечем. Стало заметно, когда передача и
            // обмен открылись плановому миру: до того плановые объекты на эти пункты не
            // принимались вовсе, а теперь принимаются — но только положительные.
            if (obj.Negative && !vm.AcceptsNegativeObjects)
            {
                return null;
            }

            // ВЫБЫВШИЙ УЗЕЛ ДЕРЕВА («Сеть» «Трассировки») – как выбывшая строка списка: действиям не годится.
            if (obj.Departed)
            {
                return null;
            }

            // ФОРМАТ (абстрактный, субъектный – 04–05.10.2026): «Я сам» и прочие люди, абстрактные – только туда,
            // куда вступают (замечание пользователя: «Я сам» предлагался всем действиям).
            if (!vm.AcceptsObjectName(obj.Name))
            {
                return null;
            }
        }

        // ОБЪЕКТ ДОЛЖЕН БЫТЬ ВИДЕН В ОКНЕ ДЕЙСТВИЯ (решение пользователя, 08.10.2026): не проходит его фильтрацию – пункта нет.
        // Проверки выше – быстрые, по памяти; здесь – сам список окна по навязанным отборам (CurrentObjectsViewModel.ShowsObjects).
        var ids = new System.Collections.Generic.List<int>();
        foreach (var r in rows)
        {
            if (r.Row.Table.Columns.Contains("ID") && r["ID"] is not (null or DBNull))
            {
                ids.Add(Convert.ToInt32(r["ID"]));
            }
        }

        foreach (var o in objects)
        {
            ids.Add(o.Id);
        }

        if (!vm.ShowsObjects(ids))
        {
            return null;
        }

        return vm;
    }

    /// <summary>Пункт, обведённый сейчас рамкой приёмника.</summary>
    private TreeViewItem? _dropHighlighted;

    /// <summary>
    /// Задержка на закрытой ветви раскрывает её — как в проводнике. Без этого до
    /// вложенных пунктов не добраться: отпустить кнопку, чтобы раскрыть ветвь, значит
    /// бросить записи.
    /// </summary>
    private readonly System.Windows.Threading.DispatcherTimer _expandTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(700)
    };

    private TreeViewItem? _expandCandidate;

    /// <summary>
    /// Пункт-приёмник для перетащенной ОПЕРАЦИИ («Исправить», «Отменить»).
    /// </summary>
    private static CurrentOperationsViewModel? OperationTarget(object? target, IDataObject data,
        out DraggedOperation? dragged)
    {
        target = Unhost(target);
        dragged = data.GetData(DraggedOperation.DragFormat) as DraggedOperation;

        if (dragged is null
            || target is not CurrentOperationsViewModel vm
            || !vm.AcceptsDroppedOperations)
        {
            return null;
        }

        return (!dragged.HasUndoMark || !vm.ShowActionButton) && vm.Accepts(dragged.Number) ? vm : null;
    }

    /// <summary>Щелчок по названию программы — страница помощи «О программе».</summary>
    private void OnHelpHomeClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel main)
        {
            main.ShowHelpHome();
        }
    }

    /// <summary>
    /// ПУНКТ «ВЫБРАТЬ ОБЪЕКТ» (ОПЕРАЦИЮ) ПРИНИМАЕТ ПЕРЕНОС ЗА ВЫБРАННОЕ В НЁМ ДЕЙСТВИЕ (07.10.2026): бросок на
    /// окно выбора – бросок на его показанное окно действия.
    /// </summary>
    private static object? Unhost(object? node) => node is ActionHostViewModel host ? host.Active : node;

    /// <summary>
    /// ПРИМЕТ ЛИ ПУНКТ ЭТОТ ПЕРЕНОС ОБЪЕКТОВ – зелёный ободок при перетаскивании и строка в правом
    /// меню окон объектов (решение пользователя, 22.09.2026): одно правило на оба пути. Перенос
    /// ОПЕРАЦИИ («Исправить», «Отменить») сюда не входит – его разбирает разбор операции (OperationTarget) отдельно.
    /// </summary>
    private static bool AcceptsDropOf(object? node, IDataObject data)
        => DropTargetFor(node, data, out _, out _) is not null;

    /// <summary>
    /// ПРИМЕТ ЛИ ПУНКТ ПЕРЕНОС – любой: и объектов, и ОПЕРАЦИИ. Перенос операции пункты-списки
    /// операций («Исправить», «Отменить») разбирают своим правилом (OperationTarget), прочие – как
    /// объекты, ею созданные (они лежат в том же переносе). Ровно так решает правое меню.
    /// </summary>
    private static bool MenuAccepts(object? node, IDataObject data)
        => node is AL.ViewModels.NavItemViewModel { IsDimmed: true } ? false // притушенный пункт ничего не принимает
        : data.GetDataPresent(DraggedOperation.DragFormat) && Unhost(node) is CurrentOperationsViewModel
            ? OperationTarget(node, data, out _) is not null
            : AcceptsDropOf(node, data);

    /// <summary>
    /// ПУНКТЫ МЕНЮ, ПРИНИМАЮЩИЕ ПЕРЕНОС, – в порядке меню, по разделам (ветвь и её пункты).
    /// Для правого меню окон объектов: там видны только доступные позиции (решение пользователя).
    /// </summary>
    internal System.Collections.Generic.List<(NavItemViewModel Section, NavItemViewModel Item)> DropTargetsFor(IDataObject data)
        => DataContext is MainViewModel main ? DropTargetsOf(main, data) : new();

    /// <summary>То же по модели главного окна (тест 149 зовёт без окна).</summary>
    private static System.Collections.Generic.List<(NavItemViewModel Section, NavItemViewModel Item)> DropTargetsOf(
        MainViewModel main, IDataObject data)
    {
        var result = new System.Collections.Generic.List<(NavItemViewModel, NavItemViewModel)>();

        // ПУНКТ, НА КОТОРОМ СТОИШЬ, В МЕНЮ НЕ ПОПАДАЕТ (решение пользователя, 22.09.2026): бросок
        // на свой же пункт ничего нового не открывает. КРОМЕ ДЕЙСТВИЙ (решение пользователя, 04.10.2026):
        // в окне выбора действия свой пункт кладёт строки в нижнюю таблицу выбора – как перетаскивание. Но не из окна поверх него
        // («История» – сеть: пункт «История» там лишний, ты в ней; решение пользователя, 11.10.2026).
        var here = main.SelectedContent;

        // ОДНА ОБЛАСТЬ ЧТЕНИЯ НА ВСЕ ПУНКТЫ (решение пользователя, 23.10.2026; тест 460): проба каждого действия (ShowsObjects)
        // открывала свои соединения – 48 на меню, ~480 мс; одним соединением – ~85 мс. Пробы только читают.
        using var memo = main.Repo.ReadMemo();

        void Walk(NavItemViewModel section, System.Collections.Generic.IEnumerable<NavItemViewModel> nodes)
        {
            foreach (var n in nodes)
            {
                // ОКНО ВЫБОРА – ЕГО ДЕЙСТВИЯ ПОИМЁННО (решение пользователя, 07.10.2026): правое меню объектов
                // прежнее – «Собрать», «Разрезать»…, а не «Выбрать объект».
                if (n is ActionHostViewModel host)
                {
                    Walk(section, host.Actions);
                }
                else if (n.Children.Count > 0)
                {
                    Walk(n, n.Children);
                }
                else if ((!ReferenceEquals(n, here) || section is OperationsViewModel && !main.Shell.IsModalActive) && MenuAccepts(n, data)
                         // МНОЖЕСТВЕННОЕ ВЫДЕЛЕНИЕ (решение пользователя, 09.10.2026): действие одного объекта – только при одном.
                         && !(n is CurrentObjectsViewModel one && one.ChosenLimit > 0 && CountOf(data) > one.ChosenLimit)
                         // ПРАВИЛА ВЫБОРА ЦЕЛИКОМ (решение пользователя, 11.10.2026): план с фактом, отрицательный не в одиночку.
                         && !(n is CurrentObjectsViewModel set && RowsOf(data) is { Count: > 1 } many && !set.AcceptsRowSet(many)))
                {
                    result.Add((section, n));
                }
            }
        }

        foreach (var top in main.Nodes)
        {
            if (top.Children.Count > 0)
            {
                Walk(top, top.Children);
            }
            else if (!ReferenceEquals(top, here) && MenuAccepts(top, data))
            {
                result.Add((top, top));
            }
        }

        return result;
    }

    /// <summary>Строки списка в переносе (верхняя либо нижняя таблица).</summary>
    private static System.Collections.Generic.List<System.Data.DataRowView>? RowsOf(IDataObject data)
        => data.GetData(ChosenTableController.DragFormat) as System.Collections.Generic.List<System.Data.DataRowView>
           ?? data.GetData(ChosenTableController.DragRemoveFormat) as System.Collections.Generic.List<System.Data.DataRowView>;

    /// <summary>Сколько объектов в переносе (строки списка и узлы дерева).</summary>
    private static int CountOf(IDataObject data)
        => ((data.GetData(ChosenTableController.DragFormat) as System.Collections.IList
             ?? data.GetData(ChosenTableController.DragRemoveFormat) as System.Collections.IList)?.Count ?? 0)
           + ((data.GetData(DraggedObject.DragFormat) as System.Collections.IList)?.Count ?? 0);

    /// <summary>Завести отсчёт до раскрытия ветви под курсором.</summary>
    private void ArmExpand(TreeViewItem? item)
    {
        if (ReferenceEquals(_expandCandidate, item))
        {
            return; // курсор на том же пункте — отсчёт продолжается
        }

        _expandTimer.Stop();
        _expandCandidate = item is { HasItems: true, IsExpanded: false } ? item : null;

        if (_expandCandidate is not null)
        {
            _expandTimer.Start();
        }
    }

    /// <summary>Разметка показанного списка объектов (у окна выбора – одна на все его действия).</summary>
    private CurrentObjectsView? ShownObjectsView(CurrentObjectsViewModel shown)
    {
        CurrentObjectsView? Find(DependencyObject root)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is CurrentObjectsView { IsVisible: true } v && ReferenceEquals(v.DataContext, shown))
                {
                    return v;
                }

                if (Find(child) is { } deeper)
                {
                    return deeper;
                }
            }

            return null;
        }

        return Find(PageHost);
    }

    private static T? FindChild<T>(DependencyObject? root) where T : DependencyObject
    {
        if (root is null)
        {
            return null;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed)
            {
                return typed;
            }

            if (FindChild<T>(child) is { } deeper)
            {
                return deeper;
            }
        }

        return null;
    }

    /// <summary>
    /// Перенести рамку на другой пункт (или снять совсем). <paramref name="allowed"/>
    /// решает цвет: зелёный — примет, красный — нет.
    /// </summary>
    private void Highlight(TreeViewItem? item, bool allowed = true)
    {
        var mark = item is null ? null : allowed ? "drop" : "nodrop";

        if (ReferenceEquals(_dropHighlighted, item) && (item is null || (string?)item.Tag == mark))
        {
            return;
        }

        if (_dropHighlighted is not null && !ReferenceEquals(_dropHighlighted, item))
        {
            _dropHighlighted.Tag = null;
        }

        _dropHighlighted = item;

        if (_dropHighlighted is not null)
        {
            _dropHighlighted.Tag = mark;
        }
    }

    /// <summary>
    /// БРОСОК НА ПУНКТ МЕНЮ БЕЗ МЫШИ: пункт задан моделью, объекты – данными переноса. Так
    /// бросает правое меню окон объектов (перетаскивание на меню снято 09.10.2026) (решение
    /// пользователя, 22.09.2026) – путь один, и результат один.
    /// </summary>
    internal void DropOnto(object? node, IDataObject data)
    {
        node = Unhost(node);

        // Операция: экран открывается сразу с ней.
        if (OperationTarget(node, data, out var dragged) is { } opTarget
            && DataContext is MainViewModel opMain && dragged is not null)
        {
            Highlight(null);
            ArmExpand(null);
            opMain.Navigate(opTarget);
            opTarget.IsSelected = true;
            opTarget.RequestOperation(dragged.Id);
            return;
        }

        if (DropTargetFor(node, data, out var rows, out var objects) is not { } target
            || DataContext is not MainViewModel main)
        {
            return;
        }

        // КЛЮЧИ СТРОК – ДО ПЕРЕХОДА (ошибка пользователя, 09.10.2026): у окна выбора одна таблица на все действия
        // (ActionHostViewModel.SharedData), и переход на другое действие того же окна («Собрать» из правого меню строки
        // «2. Выбрать объект») перезаполняет её – строки удалены, чтение «ID» бросало RowNotInTableException.
        //
        // Строки могут прийти ИЗ СПРАВОЧНИКА («Добавить»/экран «Объекты»): там «ID» — это
        // ссылка справочника (образец), а не сам объект. Операции нужен текущий объект —
        // находим его по образцу (единственный у субъекта). Обычные строки списка объектов
        // (у их таблицы нет имени «Справочник объектов») передаём как раньше.
        var fromCatalog = rows.Count > 0
            && string.Equals(rows[0].Row.Table.TableName, "Справочник объектов", StringComparison.OrdinalIgnoreCase);

        // Объекты передаём экрану ЧЕРЕЗ ЕГО ТАБЛИЦУ ВЫБОРА, а не напрямую в действие:
        // иначе, нажав «Назад» во втором окне, пользователь увидел бы пустой выбор.
        var ids = rows.Count > 0
            ? rows.ConvertAll(r => Convert.ToInt32(r["ID"]))
            : objects.ConvertAll(o => o.Id);

        // ДЕЙСТВИЕ ТОГО ЖЕ ОКНА ВЫБОРА – ВТОРОЕ ОКНО СРАЗУ, без перехода и перестройки списка (решение пользователя, 21.10.2026; см.
        // CurrentObjectsView.RunFromMenu). Свой пункт (строки – в нижнюю таблицу), образцы справочника, действия, которым сперва нужен
        // субъект или ещё объекты, – прежним путём. Не удалось («Назад», отказ) – тоже прежним, но без повторного запуска.
        if (!fromCatalog && main.Shell.OverlayContent is null
            && target is { AutoRunAfterChosen: true, Host: { } targetHost } && ids.Count >= target.MinChosen
            && main.SelectedContent is CurrentObjectsViewModel { Host: { } shownHost } shown
            && ReferenceEquals(targetHost, shownHost) && !ReferenceEquals(target, shown)
            && ShownObjectsView(shown) is { } view)
        {
            var direct = view.RunFromMenu(target, ids);
            if (direct == true)
            {
                return;
            }

            target.NoAutoRunOnce = direct == false;
        }

        main.Navigate(target);
        target.IsSelected = true;

        if (fromCatalog)
        {
            target.RequestChosenFromCatalog(ids);
            return;
        }

        target.RequestChosen(ids);
    }

    private void OnMenuPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (IsDimmedMenuHit(e.GetPosition(Menu))) e.Handled = true;
    }

    private bool IsDimmedMenuHit(Point position)
    {
        // InputHitTest и OriginalSource пропускают отключённую строку и возвращают
        // родителя. Геометрическая проверка видит саму строку «Извещения» и позволяет
        // погасить щелчок до того, как TreeView выделит «Действия».
        var hit = VisualTreeHelper.HitTest(Menu, position)?.VisualHit;
        return FindContainer(hit)?.DataContext is NavItemViewModel { IsDimmed: true };
    }

    private void OnNodeMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not TreeViewItem item)
        {
            return;
        }

        var ownHeaderClick = FindContainer(e.OriginalSource as DependencyObject) == item;

        // Явный клик по «Субъекты» в дереве — обычный режим «Редактировать справочник
        // субъектов» (в отличие от перехода из блока текущего субъекта).
        if (ownHeaderClick && item.DataContext is SubjectsViewModel subjects)
        {
            subjects.SetSelectMode(false);
        }

        // ЩЕЛЧОК ПО УЖЕ ОТКРЫТОМУ ПУНКТУ — ВОЗВРАТ В ЕГО ПЕРВОЕ ОКНО. Дерево о «смене»
        // выделения не сообщает (пункт и так выделен), поэтому такой щелчок не делал ничего:
        // из второго окна операции — например, из окна получения в обмене — выйти по меню было
        // нельзя, хотя меню там не заблокировано. Правило перехода («щелчок по текущему пункту
        // закрывает встроенное окно») в оболочке уже есть — сюда его просто не доносили.
        // Условие по ВЫДЕЛЕНИЮ пункта, а не по содержимому правой панели: у пунктов-справочников
        // в панели показан не сам пункт, а его таблица-владелец. Ветви (у них есть подпункты)
        // не трогаем — там щелчок раскрывает и сворачивает.
        //
        // РАБОТАЕТ И ПРИ ЗАБЛОКИРОВАННОМ МЕНЮ. Второе окно операции блокирует меню (blocksMenu
        // по умолчанию true), а заблокированная панель прежде не получала щелчка вовсе — то есть
        // именно там, где возврат и нужен, ветка ниже была недостижима. Теперь панель щелчок
        // получает, а запрет на УХОД НА ДРУГОЙ пункт обеспечивается ниже — гашением события.
        if (ownHeaderClick && !item.HasItems
            && item.DataContext is NavItemViewModel { IsSelected: true } navItem
            && DataContext is MainViewModel navVm
            && (navVm.Shell.IsModalActive || ReferenceEquals(navVm.SelectedContent?.MenuOwner, navItem)))
        {
            CommitOpenEditor();
            _pendingNav = null;
            navVm.Navigate(navItem);
            e.Handled = true;
            return;
        }

        // МЕНЮ ЗАБЛОКИРОВАНО, а щелчок не по текущему пункту — гасим. Иначе дерево сменило бы
        // выделение и увело пользователя с недозаполненного окна операции.
        //
        // ТОЛЬКО ПО СВОЕМУ ЗАГОЛОВКУ (ownHeaderClick). Событие ТУННЕЛИРУЮЩЕЕ: до строки-листа
        // обработчик отрабатывает на КАЖДОЙ строке-родителе («Отчёты» → «Остатки и обороты»).
        // У родителя щелчок не по своему заголовку — и без этой проверки он гасил событие
        // первым, лист его не получал вовсе, а возврат в первое окно не срабатывал.
        if (ownHeaderClick && DataContext is MainViewModel blockedVm && blockedVm.Shell.IsMenuBlocked)
        {
            e.Handled = true;
            return;
        }

        if (!item.HasItems || !ownHeaderClick)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            ExpandBranch(item, !item.IsExpanded);
            e.Handled = true;
        }
    }

    /// <summary>
    /// РАСКРЫТЬ/СВЕРНУТЬ ВЕТВЬ МЕНЮ — ТОЛЬКО ЧЕРЕЗ МОДЕЛЬ.
    ///
    /// «IsExpanded» строки дерева задан привязкой из СТИЛЯ (ItemContainerStyle), а присваивание
    /// прямо строке — ЛОКАЛЬНОЕ значение, которое в WPF старше стиля и не снимается ничем.
    /// После первого же такого присваивания привязка переставала доводить значение из модели до
    /// строки — и горячая клавиша (Ctrl+цифра) открывала операцию в правой панели, а ветвь в
    /// меню не раскрывалась: пункта в списке просто не появлялось, листать было не к чему.
    ///
    /// Строка следит за моделью привязкой, поэтому и триггеры шаблона (стрелка, показ детей)
    /// срабатывают как прежде — они читают свойство строки, а его теперь ставит привязка.
    /// </summary>
    private static void ExpandBranch(TreeViewItem item, bool expanded)
    {
        if (item.DataContext is NavItemViewModel nav)
        {
            nav.IsExpanded = expanded;
            return;
        }

        // Пунктов не-модели в меню нет; на всякий случай — SetCurrentValue, он привязку не рвёт.
        item.SetCurrentValue(TreeViewItem.IsExpandedProperty, expanded);
    }

    private void OnCurrentSubjectClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
        {
            return;
        }

        // ПОКА ОКНО ДЕРЖИТ МЕНЮ — БЛОК НЕ РАБОТАЕТ. Левая панель при заблокированном меню
        // только притушена, и щелчок по «Текущему субъекту» проходил: посреди операции можно
        // было сменить субъекта, от которого эта операция и ведётся. Особенно это опасно,
        // когда справочник субъектов открыт ИЗ ВЫБОРА КОНТРАГЕНТА (см. SubjectPickPanel):
        // пользователь заводит контрагента, а меняет себя.
        if (vm.Shell.IsMenuBlocked)
        {
            return;
        }

        vm.OpenSubjectSelection();
    }

    private static TreeViewItem? FindContainer(DependencyObject? source)
    {
        while (source is not null and not TreeViewItem)
        {
            source = VisualTreeHelper.GetParent(source);
        }

        return source as TreeViewItem;
    }
}
