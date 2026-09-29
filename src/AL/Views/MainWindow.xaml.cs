using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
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

    /// <summary>
    /// Вспышка блока «Текущий субъект»: ободок светлеет и вчетверо утолщается, и так
    /// трижды. Утолщение идёт ВОВНУТРЬ — внешние границы блока не меняются, а поле
    /// вокруг текста ужимается ровно на столько же, поэтому надписи не дёргаются.
    /// Все анимации по завершении отпускают свойства (FillBehavior.Stop), чтобы
    /// значения вернулись к заданным в разметке.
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

        // 2 → 8 по всем сторонам; отступ 16,12 → 10,6, чтобы содержимое осталось на месте.
        CurrentSubjectBox.BeginAnimation(Border.BorderThicknessProperty, new ThicknessAnimation
        {
            To = new Thickness(8),
            Duration = beat,
            AutoReverse = true,
            RepeatBehavior = times,
            FillBehavior = FillBehavior.Stop
        });

        CurrentSubjectBox.BeginAnimation(Border.PaddingProperty, new ThicknessAnimation
        {
            To = new Thickness(10, 6, 10, 6),
            Duration = beat,
            AutoReverse = true,
            RepeatBehavior = times,
            FillBehavior = FillBehavior.Stop
        });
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
    private void OnFirstLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnFirstLoaded;
        if (DataContext is not MainViewModel main || UserSettings.Current.Menu is not { } memory)
        {
            return;
        }

        main.RestoreMenu(memory);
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

    /// <summary>
    /// Горячая клавиша, действующая на любом экране: Ctrl+Shift+S переключает
    /// «Показывать служебные операции (в таблицах)» — ту же галочку, что в
    /// «Настройка → Параметры системы». Обрабатывается на предпросмотре (туннель),
    /// поэтому срабатывает и внутри таблиц, и во встроенных окнах операций.
    /// Сочетание не участвует в наборе текста, так что правке полей не мешает.
    /// </summary>
    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel vm)
        {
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

        // Shift+0 — ТА ЖЕ ГАЛОЧКА «Не показывать строки и столбцы с нулевыми значениями» (решение
        // пользователя, 25.09.2026), только в окне отчёта. Shift+0 – это ввод «)», поэтому в поле
        // ввода (строка поиска) клавиша остаётся за полем.
        if (Keyboard.Modifiers == ModifierKeys.Shift
            && e.Key is Key.D0 or Key.NumPad0
            && vm.Shell.OverlayContent is AL.ViewModels.BalanceReportViewModel zeroReport
            && Keyboard.FocusedElement is not TextBox)
        {
            e.Handled = true;
            zeroReport.ToggleHideZeroRowsCommand.Execute(null);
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
        if (Keyboard.Modifiers is (ModifierKeys.Control)
                or (ModifierKeys.Control | ModifierKeys.Shift)
                or (ModifierKeys.Control | ModifierKeys.Alt)
            && DigitOf(e) is int position)
        {
            var section = Keyboard.Modifiers switch
            {
                ModifierKeys.Control => 0,                                  // I. Операции
                ModifierKeys.Control | ModifierKeys.Shift => 1,             // II. Отчёты
                _ => 2                                                      // III. Настройка
            };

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
                var target = position is >= 1 and <= 9 ? 10 + position
                    : position == 10 ? 10                      // «0» после единицы — пункт 10
                    : 0;

                if (target > 0 && OpenMenuItem(vm, pending, target))
                {
                    e.Handled = true;
                    return;
                }

                if (OpenMenuItem(vm, pending, 1))
                {
                    e.Handled = true;
                }

                // и продолжаем обычным путём — нажатая цифра сама по себе
            }

            // ПЕРВАЯ ЕДИНИЦА В РАЗДЕЛЕ С ДВУЗНАЧНЫМИ НОМЕРАМИ: не переходим, а ждём вторую
            // цифру, пока держат Ctrl (у операций — с давних пор, у отчётов — с 10.09.2026:
            // Ctrl+Shift+1, затем 0 ведёт на «10. Поставщики объекта»).
            if (position == 1 && HasSecondDigit(vm, section))
            {
                StartSecondDigitWait(vm, section);
                e.Handled = true;
                return;
            }

            if (OpenMenuItem(vm, section, position))
            {
                e.Handled = true;
            }

            return;
        }

        if (Keyboard.Modifiers != (ModifierKeys.Control | ModifierKeys.Shift))
        {
            return;
        }

        // Ctrl+Shift+S — служебные операции, с любого экрана.
        if (e.Key == Key.S)
        {
            vm.ToggleServiceRecords();
            e.Handled = true;
            return;
        }

        // Ctrl+Shift+W — показ поля «Рабочее время», с любого экрана (W — work; буква Р
        // занята русской раскладкой, а сочетания берутся по латинице).
        if (e.Key == Key.W)
        {
            // ПРАВКУ ДОВОДИМ ДО КОНЦА ВО ВСЕХ ТАБЛИЦАХ ОКНА — не только в той, где курсор.
            // Показ «Рв» добавляет и убирает СТРОКИ, а таблица с открытым редактором менять
            // состав строк не даёт (см. EditFlow.CommitAllEdits).
            EditFlow.CommitAllEdits(this);

            vm.ToggleWorkTime();
            e.Handled = true;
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
    private static bool HasSecondDigit(MainViewModel vm, int section)
        => vm.Nodes.Count > section && vm.Nodes[section].Children.Count > 9;

    private void StartSecondDigitWait(MainViewModel vm, int section)
    {
        StopSecondDigitWait();

        _awaitingSecondDigit = true;
        _secondDigitOwner = vm;
        _secondDigitSection = section;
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
            StopSecondDigitWait();

            // Время вышло — набранное считаем законченным: это первый пункт раздела.
            if (owner is not null)
            {
                OpenMenuItem(owner, pending, 1);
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
    /// Ctrl отпустили — двузначного набора не будет: исполняем то, что набрано (первый пункт раздела).
    /// Ждать дольше нечего: продолжение набирают, НЕ ОТПУСКАЯ Ctrl.
    /// </summary>
    private void OnWindowPreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (!_awaitingSecondDigit || e.Key is not (Key.LeftCtrl or Key.RightCtrl))
        {
            return;
        }

        var owner = _secondDigitOwner;
        var pending = _secondDigitSection;
        StopSecondDigitWait();
        if (owner is not null)
        {
            OpenMenuItem(owner, pending, 1);
        }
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
    /// панель просто проступает. Встроенному окну (ModalHost) это не мешает: оно лежит рядом,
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
            window._dimDepth = on ? window._dimDepth + 1 : Math.Max(0, window._dimDepth - 1);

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
        if (adding)
        {
            if (vm.Nodes.Count > 0 && vm.Nodes[0].Children.Count > 0
                && vm.Nodes[0].Children[0] is AL.ViewModels.AddOperationViewModel add
                && OpenMenuItem(vm, 0, 1))
            {
                add.RequestEmptyForm();
            }
        }
        else
        {
            OpenManualDeparture(vm);
        }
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
    private void OpenManualDeparture(MainViewModel vm)
    {
        // ОДНА ПРОСЬБА ЗА РАЗ. Клавиша повторяется, пока её держат, а окно открывается
        // отложенно: без этого запора каждое повторение ставило бы в очередь своё окно, и
        // пользователю пришлось бы закрывать их стопкой (у Ctrl+«+» ту же роль играет
        // одноразовый признак PendingEmptyForm).
        if (_manualDepartureQueued || vm.Nodes.Count == 0)
        {
            return;
        }

        var children = vm.Nodes[0].Children;
        DeleteObjectsViewModel? deletion = null;
        var position = 0;
        for (var i = 0; i < children.Count; i++)
        {
            if (children[i] is DeleteObjectsViewModel found)
            {
                deletion = found;
                position = i + 1;
                break;
            }
        }

        if (deletion is null)
        {
            return;
        }

        // ПЕРВОЕ ОКНО НЕ ПОКАЗЫВАЕМ С САМОГО НАЖАТИЯ (замечание пользователя): по Ctrl+«−»
        // человек ждёт окно ручного выбытия, а видел сначала список объектов — вместе с
        // заголовком раздела, — и лишь потом окно поверх него. Гасим ДО перехода по меню:
        // после перехода список уже прорисован, и гасить поздно.
        DimShellPage(true);
        if (!OpenMenuItem(vm, 0, position))
        {
            DimShellPage(false);
            return;
        }

        _manualDepartureQueued = true;

        // ЧЕРЕЗ ОЧЕРЕДЬ СООБЩЕНИЙ: переход по меню ещё идёт, и показывать встроенное окно
        // поверх недостроенного экрана нельзя (тем же приёмом открывается пустая форма
        // «Добавить» — см. AddOperationView.OpenEmptyRequested).
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _manualDepartureQueued = false;

            // За время ожидания пользователь мог уйти с пункта или открыть другое окно —
            // тогда своего не показываем, а панель возвращаем: своего окна не будет.
            if (DataContext is not MainViewModel now
                || !ReferenceEquals(now.SelectedContent, deletion)
                || now.Shell.IsModalActive)
            {
                DimShellPage(false);
                return;
            }

            // Песочные часы на время открытия — как и у того же действия кнопкой.
            UiBusy.UntilRendered();

            // ПОСЛЕ ВЫБЫТИЯ ЭКРАН ОБНОВЛЯЕТСЯ — как и после того же действия кнопкой (см.
            // CurrentObjectsView): отбор возвращается к текущему моменту, и список
            // перечитывается. Иначе только что списанный объект остался бы на экране.
            //
            // НИЖНЮЮ ТАБЛИЦУ ВЫБОРА ЗДЕСЬ НЕ ЧИСТИМ, в отличие от пути кнопкой: там Ctrl
            // нажимают ВМЕСТО отбора, уже сделанного в таблице, и оставлять его было бы
            // странно. Клавишу же нажимают с любого экрана, отбора она не отменяет, а ручное
            // выбытие отобранных объектов и не касается — они остаются на месте.
            //
            // Панель уже скрыта (выше, до перехода по меню); возвращаем её в любом случае —
            // иначе после ошибки пользователь остался бы перед пустым местом.
            try
            {
                if (deletion.RunSelectionAction(System.Array.Empty<System.Data.DataRowView>()))
                {
                    deletion.RefreshAfterOperation();
                }
            }
            finally
            {
                DimShellPage(false);
            }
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
        if (vm.SelectedContent is not { } current || current.IsSelected)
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

    /// <summary>Одинарный клик по пункту с ветвями раскрывает/сворачивает его.</summary>
    // ==================== Быстрый переход перетаскиванием ====================

    /// <summary>
    /// Пункт меню принимает записи, если это экран выбора объектов и он согласен взять
    /// столько строк, сколько тащат. Ветви («Операции», «Отчёты») ничего не принимают.
    /// </summary>
    private static CurrentObjectsViewModel? DropTarget(object sender, DragEventArgs e,
        out System.Collections.Generic.List<System.Data.DataRowView> rows,
        out System.Collections.Generic.List<DraggedObject> objects)
        => DropTargetFor((sender as TreeViewItem)?.DataContext, e.Data, out rows, out objects);

    /// <summary>
    /// ТО ЖЕ, ЧТО <see cref="DropTarget"/>, НО БЕЗ МЫШИ: пункт задан своей моделью, перенос – его
    /// данными. Так же спрашивает и правое меню окон объектов (решение пользователя, 22.09.2026):
    /// оно дублирует перетаскивание, и правила у них обязаны быть одни.
    /// </summary>
    private static CurrentObjectsViewModel? DropTargetFor(object? target, IDataObject data,
        out System.Collections.Generic.List<System.Data.DataRowView> rows,
        out System.Collections.Generic.List<DraggedObject> objects)
    {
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

        // Операция берёт только один объект — несколько на неё не бросить.
        if (vm.MaxChosen > 0 && count > vm.MaxChosen)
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

            // ВЫБЫВШИЙ ОБЪЕКТ принимают только СМОТРОВЫЕ экраны (История, Составные части,
            // Вещественный состав) — им прошлое и интересно. Операции работают с тем, что есть
            // в наличии, и такой объект в их списке не найдётся: раньше пункт зеленел, а после
            // броска приходило «объект не подходит или уже выбыл». Столбец «Дата выбытия» есть
            // не у всякого списка (его добавляют «Все объекты» и перетаскивание операции) —
            // нет столбца, значит и выбывших там быть не может.
            if (!vm.OpensObjectViewer
                && row.Row.Table.Columns.Contains("Дата выбытия")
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
                && !CurrentObjectsViewModel.PlannedChoiceAccepts(lp, obj.Planned, obj.Obligation))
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

            // ВЫБЫВШИЙ УЗЕЛ ДЕРЕВА («История объекта», «Составные части») – как выбывшая строка списка:
            // только смотровые окна (решение пользователя, 25.09.2026). Прежде правое меню узла с
            // потомками предлагало и действия, хотя объекта в наличии уже нет.
            if (obj.Departed && !vm.OpensObjectViewer)
            {
                return null;
            }
        }

        return vm;
    }

    /// <summary>ОТРИЦАТЕЛЬНЫЙ ли объект в строке: плановое выбытие либо обязательство отдать.</summary>
    private static bool RowIsNegative(System.Data.DataRowView r)
    {
        double N(params string[] names)
        {
            foreach (var c in names)
            {
                if (r.Row.Table.Columns.Contains(c) && r[c] is not (null or DBNull))
                {
                    return Convert.ToDouble(r[c]);
                }
            }

            return 0;
        }

        return N("Количество", "К") < 0 || N("Масса", "М") < 0 || N("Сумма", "Н") < 0;
    }

    /// <summary>
    /// ПРИНИМАЕТ ЛИ «ДОБАВИТЬ» ЭТОТ БРОСОК. Отрицательный (плановое выбытие, обязательство
    /// отдать) объект — не образец для нового, а предполагаемое выбытие, и «Добавить» его не
    /// принимает. Резерв под него через «Добавить» больше не создаётся (решение пользователя,
    /// 17.09.2026): отрицательный и одноимённый положительный резервируются сами, при появлении
    /// любого из них (см. AccessReferenceRepository.AutoReserveOfBlock).
    /// </summary>
    private static bool AddAcceptsDrop(IDataObject data)
    {
        if (data.GetData(ChosenTableController.DragFormat)
            is not System.Collections.Generic.List<System.Data.DataRowView> rows || rows.Count == 0)
        {
            return false;
        }

        return !rows.Any(RowIsNegative);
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
        dragged = data.GetData(DraggedOperation.DragFormat) as DraggedOperation;

        if (dragged is null
            || target is not CurrentOperationsViewModel vm
            || !vm.AcceptsDroppedOperations)
        {
            return null;
        }

        return vm.Accepts(dragged.Number) ? vm : null;
    }

    /// <summary>
    /// Пункт-приёмник для перетащенного ОБЪЕКТА в список операций («Текущие операции»):
    /// курсор встанет на операцию, которой объект создан. Объект тащат из таблицы (строки)
    /// или с дерева (сам объект).
    /// </summary>
    private static CurrentOperationsViewModel? OperationLocateTarget(object? target, IDataObject data)
        => target is CurrentOperationsViewModel { LocatesDroppedObject: true } vm
           // Тащат ОПЕРАЦИЮ (в переносе есть и её объекты) — искать по объекту создавшую его
           // операцию незачем: она и есть то, что тащат.
           && !data.GetDataPresent(DraggedOperation.DragFormat)
           && (data.GetDataPresent(ChosenTableController.DragFormat)
               || data.GetDataPresent(DraggedObject.DragFormat))
            ? vm
            : null;

    /// <summary>
    /// Пункт-приёмник для перетащенного ОБЪЕКТА в «Отменить»: определяется операция, которой
    /// объект создан, и сразу предлагается к отмене. От предыдущего отличается тем, что
    /// операция идёт В ДЕЙСТВИЕ экрана, а не просто под курсор.
    /// </summary>
    private static CurrentOperationsViewModel? OperationUndoTarget(object? target, IDataObject data)
        => target is CurrentOperationsViewModel { UndoesDroppedObject: true } vm
           // Тащат ОПЕРАЦИЮ — её отменяют напрямую (см. OperationTarget), а не через объект.
           && !data.GetDataPresent(DraggedOperation.DragFormat)
           && (data.GetDataPresent(ChosenTableController.DragFormat)
               || data.GetDataPresent(DraggedObject.DragFormat))
            ? vm
            : null;

    /// <summary>Идентификатор ПЕРВОГО перетаскиваемого объекта (из строки списка или с дерева).</summary>
    private static bool TryGetDroppedObjectId(IDataObject data, out int id)
    {
        id = 0;

        if (data.GetData(ChosenTableController.DragFormat)
                is System.Collections.Generic.List<System.Data.DataRowView> rows
            && rows.Count > 0 && rows[0].Row.Table.Columns.Contains("ID")
            && rows[0]["ID"] is not (null or DBNull))
        {
            id = Convert.ToInt32(rows[0]["ID"]);
            return true;
        }

        if (data.GetData(DraggedObject.DragFormat)
                is System.Collections.Generic.List<DraggedObject> objects
            && objects.Count > 0)
        {
            id = objects[0].Id;
            return true;
        }

        return false;
    }

    /// <summary>Щелчок по названию программы — страница помощи «О программе».</summary>
    private void OnHelpHomeClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel main)
        {
            main.ShowHelpHome();
        }
    }

    private void OnNodeDragOver(object sender, DragEventArgs e)
    {
        // Операции и объекты тащат по-разному, но пункт меню принимает и то и другое.
        //
        // ОПЕРАЦИЮ разбираем здесь ТОЛЬКО на экранах операций («Исправить», «Отменить»): там она
        // и есть предмет работы. Больше её не принимает никто (решение пользователя, 22.09.2026):
        // созданных ею объектов в переносе больше нет, и общая ветка ниже откажет.
        if (e.Data.GetDataPresent(DraggedOperation.DragFormat)
            && sender is TreeViewItem { DataContext: CurrentOperationsViewModel })
        {
            var okOp = OperationTarget((sender as TreeViewItem)?.DataContext, e.Data, out _) is not null;
            e.Effects = okOp ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;

            var opItem = sender as TreeViewItem;
            var isOpTarget = opItem?.DataContext is CurrentOperationsViewModel { AcceptsDroppedOperations: true };
            Highlight(isOpTarget ? opItem : null, okOp);
            ArmExpand(opItem);
            AutoScroll(e);
            return;
        }

        var node = (sender as TreeViewItem)?.DataContext;
        var locateTarget = OperationLocateTarget(node, e.Data) ?? OperationUndoTarget(node, e.Data);
        var ok = AcceptsDropOf(node, e.Data);
        e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;

        // Обводим пункт под курсором — как в проводнике. Недоступный обводим ТОЖЕ, но
        // другим цветом: иначе непонятно, где находишься, и кажется, что программа не
        // отвечает. Событие DragOver приходит непрерывно, пока мышь движется, поэтому
        // подсветка успевает за курсором.
        //
        // А вот пункты, которые вообще не приёмники, не обводятся никак: ветви меню и
        // простые списки («Текущие объекты», «Плановые объекты») — бросать в них объект
        // бессмысленно, и намекать на это не нужно.
        // ОПЕРАЦИЮ окна объектов не берут вовсе (решение пользователя, 22.09.2026: только
        // «Исправить» и «Отменить») – и не обводятся над ней, даже красным.
        var item = sender as TreeViewItem;
        var operationDrag = e.Data.GetDataPresent(DraggedOperation.DragFormat);
        var isTarget = (!operationDrag
                        && (item?.DataContext is CurrentObjectsViewModel { AcceptsDroppedObjects: true }
                            || item?.DataContext is AddOperationViewModel))
                       || locateTarget is not null;
        Highlight(isTarget ? item : null, ok);

        // Ветвь под курсором раскрываем с задержкой, а прокрутку ведём по краям —
        // иначе длинное меню при перетаскивании не обойти.
        ArmExpand(sender as TreeViewItem);
        AutoScroll(e);
    }

    /// <summary>
    /// ПРИМЕТ ЛИ ПУНКТ ЭТОТ ПЕРЕНОС ОБЪЕКТОВ – зелёный ободок при перетаскивании и строка в правом
    /// меню окон объектов (решение пользователя, 22.09.2026): одно правило на оба пути. Перенос
    /// ОПЕРАЦИИ («Исправить», «Отменить») сюда не входит – его разбирает OnNodeDragOver отдельно.
    /// </summary>
    private static bool AcceptsDropOf(object? node, IDataObject data)
        => DropTargetFor(node, data, out _, out _) is not null
           || OperationLocateTarget(node, data) is not null
           || OperationUndoTarget(node, data) is not null
           || (node is AddOperationViewModel
               && data.GetDataPresent(ChosenTableController.DragFormat)
               && AddAcceptsDrop(data));

    /// <summary>
    /// ПРИМЕТ ЛИ ПУНКТ ПЕРЕНОС – любой: и объектов, и ОПЕРАЦИИ. Перенос операции пункты-списки
    /// операций («Исправить», «Отменить») разбирают своим правилом (OperationTarget), прочие – как
    /// объекты, ею созданные (они лежат в том же переносе). Ровно так решает OnNodeDragOver.
    /// </summary>
    private static bool MenuAccepts(object? node, IDataObject data)
        => node is AL.ViewModels.NavItemViewModel { IsDimmed: true } ? false // притушенный пункт ничего не принимает
        : data.GetDataPresent(DraggedOperation.DragFormat) && node is CurrentOperationsViewModel
            ? OperationTarget(node, data, out _) is not null
            : AcceptsDropOf(node, data);

    /// <summary>
    /// ПУНКТЫ МЕНЮ, ПРИНИМАЮЩИЕ ПЕРЕНОС, – в порядке меню, по разделам (ветвь и её пункты).
    /// Для правого меню окон объектов: там видны только доступные позиции (решение пользователя).
    /// </summary>
    internal System.Collections.Generic.List<(NavItemViewModel Section, NavItemViewModel Item)> DropTargetsFor(IDataObject data)
    {
        var result = new System.Collections.Generic.List<(NavItemViewModel, NavItemViewModel)>();
        if (DataContext is not MainViewModel main)
        {
            return result;
        }

        // ПУНКТ, НА КОТОРОМ СТОИШЬ, В МЕНЮ НЕ ПОПАДАЕТ (решение пользователя, 22.09.2026): бросок
        // на свой же пункт ничего нового не открывает.
        var here = main.SelectedContent;

        void Walk(NavItemViewModel section, System.Collections.Generic.IEnumerable<NavItemViewModel> nodes)
        {
            foreach (var n in nodes)
            {
                if (n.Children.Count > 0)
                {
                    Walk(n, n.Children);
                }
                else if (!ReferenceEquals(n, here) && MenuAccepts(n, data))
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

    /// <summary>
    /// Прокрутка меню, когда курсор у его края. Иначе до пунктов, не поместившихся на
    /// экран, с зажатой кнопкой не добраться.
    /// </summary>
    private void AutoScroll(DragEventArgs e)
    {
        var scroll = FindChild<System.Windows.Controls.ScrollViewer>(Menu);
        if (scroll is null)
        {
            return;
        }

        const double edge = 28;
        var y = e.GetPosition(scroll).Y;

        if (y < edge)
        {
            scroll.LineUp();
        }
        else if (y > scroll.ViewportHeight - edge)
        {
            scroll.LineDown();
        }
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

    private void OnNodeDragLeave(object sender, DragEventArgs e)
    {
        e.Handled = true;

        // Уход с пункта гасит рамку только на нём: курсор мог перейти на соседний,
        // и его подсветку снимать нельзя.
        if (ReferenceEquals(_dropHighlighted, sender))
        {
            Highlight(null);
            ArmExpand(null);
        }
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
    /// Записи брошены на пункт меню: открываем эту операцию и сразу отдаём ей объекты —
    /// окно выбора остаётся за кадром, ведь выбор уже сделан.
    /// </summary>
    private void OnNodeDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        Highlight(null);
        ArmExpand(null);
        DropOnto((sender as TreeViewItem)?.DataContext, e.Data);
    }

    /// <summary>
    /// БРОСОК НА ПУНКТ МЕНЮ БЕЗ МЫШИ: пункт задан моделью, объекты – данными переноса. Так
    /// бросает и перетаскивание (OnNodeDrop), и правое меню окон объектов (решение
    /// пользователя, 22.09.2026) – путь один, и результат один.
    /// </summary>
    internal void DropOnto(object? node, IDataObject data)
    {
        // «Добавить» принимает ОБЪЕКТЫ: форма откроется с их названиями и
        // характеристиками — обратное к переходам, где объект тащат в операцию.
        if (node is AddOperationViewModel add
            && DataContext is MainViewModel addMain
            && data.GetData(ChosenTableController.DragFormat)
                is System.Collections.Generic.List<System.Data.DataRowView> addRows
            && addRows.Count > 0)
        {
            Highlight(null);
            ArmExpand(null);

            // Отрицательный объект окно не принимает (см. AddAcceptsDrop): курсор показал
            // запрет, здесь молча выходим.
            if (!AddAcceptsDrop(data))
            {
                return;
            }

            // Переносим название И ЧИСЛА: образец должен повторять объект, а не только
            // его имя. Столбцы в списках названы коротко — «К», «М», «Н».
            var dropped = new System.Collections.Generic.List<AddOperationViewModel.DroppedObject>();
            foreach (var row in addRows)
            {
                // Имена ПОЛЕЙ, а не заголовков столбцов: в списках они показаны коротко
                // («К», «М», «Н»), но в самой таблице зовутся полностью. Читал заголовки —
                // и числа не переносились вовсе.
                string Text(params string[] names)
                {
                    foreach (var column in names)
                    {
                        if (row.Row.Table.Columns.Contains(column)
                            && row[column] is not (null or DBNull))
                        {
                            return row[column].ToString() ?? string.Empty;
                        }
                    }

                    return string.Empty;
                }

                var name = Text("Название");
                if (name.Length == 0)
                {
                    continue;
                }

                dropped.Add(new AddOperationViewModel.DroppedObject(
                    name,
                    Text("Количество", "К"),
                    Text("Масса", "М"),
                    Text("Сумма", "Н")));
            }

            addMain.Navigate(add);
            add.IsSelected = true;
            add.RequestObjects(dropped);
            return;
        }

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

        // Объект брошен на «Отменить» → операция-создатель сразу идёт в отмену.
        if (OperationUndoTarget(node, data) is { } undoTarget
            && DataContext is MainViewModel undoMain
            && TryGetDroppedObjectId(data, out var undoObjectId))
        {
            Highlight(null);
            ArmExpand(null);

            var undoSource = undoMain.SelectedContent;
            undoTarget.ReturnToSource = undoSource is null
                ? null
                : () =>
                {
                    undoMain.Navigate(undoSource);
                    undoSource.IsSelected = true;
                };

            undoMain.ProgrammaticSelection = undoTarget;
            undoMain.Navigate(undoTarget);
            undoTarget.IsSelected = true;
            undoTarget.RequestActionByObject(undoObjectId);
            return;
        }

        // Объект брошен на «Текущие операции» → встать на операцию, которой он создан.
        if (OperationLocateTarget(node, data) is { } locTarget
            && DataContext is MainViewModel locMain
            && TryGetDroppedObjectId(data, out var locObjectId))
        {
            Highlight(null);
            ArmExpand(null);

            // ОТКУДА ТАЩИЛИ — запоминаем ДО перехода. Если операция найдётся только по снятии
            // отбора, а пользователь снимать откажется, ему возвращают тот экран, с которого
            // он начал: бросок не удался, и оставлять его в чужом списке незачем.
            locMain.ProgrammaticSelection = locTarget;

            var dropSource = locMain.SelectedContent;
            locTarget.ReturnToSource = dropSource is null
                ? null
                : () =>
                {
                    locMain.Navigate(dropSource);
                    dropSource.IsSelected = true;
                };

            locMain.Navigate(locTarget);
            locTarget.IsSelected = true;
            locTarget.LocateByObject(locObjectId);
            return;
        }

        if (DropTargetFor(node, data, out var rows, out var objects) is not { } target
            || DataContext is not MainViewModel main)
        {
            return;
        }

        // Смотровые отчёты по ОДНОМУ объекту (История, Составные части, Вещественный состав)
        // открываются ПРЯМО по перетащенному объекту — в т. ч. ВЫБЫВШЕМУ (перетащенному из «Все
        // объекты»). Сам смотровой экран (первое окно выбора) не показываем — сразу открываем
        // дерево/состав по объекту.
        //
        // ПЕРЕХОД В МЕНЮ ОБЯЗАТЕЛЕН. Прежде эта ветка выходила ДО Navigate, и получался
        // парадокс: открыта «История», а в меню подсвечены «Текущие объекты» — там, откуда
        // тащили. Но и просто переставить Navigate выше нельзя: переход уничтожает таблицу
        // источника, а вместе с ней и DataRowView, из которого читается объект. Поэтому
        // сначала СНИМАЕМ КОПИЮ нужных значений (объекту-приёмнику нужны только «ID» и
        // «Название»), затем переходим, и лишь затем открываем окно — уже по копии, которая
        // ни от какой живой таблицы не зависит.
        if (target.OpensObjectViewer && rows.Count > 0
            && !string.Equals(rows[0].Row.Table.TableName, "Справочник объектов",
                StringComparison.OrdinalIgnoreCase))
        {
            var detached = DetachObjectRow(rows[0]);
            main.Navigate(target);
            target.IsSelected = true;

            if (detached is not null)
            {
                target.RunSelectionAction(new[] { detached });
            }

            return;
        }

        // ТО ЖЕ САМОЕ, НО ДЛЯ СТРОКИ СПРАВОЧНИКА («Добавить», экран «Объекты»): там «ID» — это
        // ОБРАЗЕЦ (название), а не объект, поэтому сперва находим по нему сам объект — текущий,
        // а нет такого, то последний выбывший.
        //
        // ПРЕЖДЕ ЭТА ВЕТКА ШЛА ОБЩИМ ПУТЁМ, через таблицу выбора экрана, и выбывший объект в
        // ней не находился: список смотрового окна показывает наличие. Пользователь получал
        // «объект уже выбыл» на «Историю» — окно, которое как раз про выбывших (замечено им).
        // Из «Все объекты» тот же объект открывался, потому что там строка не справочная и шла
        // веткой выше.
        if (target.OpensObjectViewer && rows.Count > 0
            && string.Equals(rows[0].Row.Table.TableName, "Справочник объектов",
                StringComparison.OrdinalIgnoreCase)
            && rows[0].Row.Table.Columns.Contains("ID") && rows[0]["ID"] is not (null or DBNull))
        {
            var objectId = target.ResolveObjectByCatalog(Convert.ToInt32(rows[0]["ID"]));

            var name = rows[0].Row.Table.Columns.Contains("Название")
                       && rows[0]["Название"] is not (null or DBNull)
                ? rows[0]["Название"].ToString() ?? string.Empty
                : string.Empty;

            main.Navigate(target);
            target.IsSelected = true;

            if (objectId > 0)
            {
                var copy = new System.Data.DataTable("Объекты");
                copy.Columns.Add("ID", typeof(int));
                copy.Columns.Add("Название", typeof(string));
                copy.Rows.Add(objectId, name);
                target.RunSelectionAction(new[] { copy.DefaultView[0] });
            }
            else
            {
                // ПРИЧИНУ НАЗЫВАЕМ ТОЧНО, теми же словами, что и общий путь через таблицу
                // выбора: «не выбран субъект» (−1) и «объектов по образцу нет» (0) — это
                // разные причины и разные действия человека. Общее «объект не подходит для
                // этой операции» здесь было бы вдобавок неправдой: смотровое окно не операция.
                target.ShowCatalogResolveFailure(objectId);
            }

            return;
        }

        // ТО ЖЕ САМОЕ, НО ДЛЯ УЗЛА ДЕРЕВА ИЛИ СТРОКИ СЕТИ (решение пользователя, 10.09.2026):
        // строки списка у такого переноса нет — есть номер объекта. Прежде он шёл общим путём,
        // через таблицу выбора смотрового окна, а она показывает НАЛИЧИЕ, и ВЫБЫВШИЙ объект в
        // ней не находился: приходило «объект уже выбыл – операция с ним невозможна». Между тем
        // вещественность и вложенность у выбывшего объекта определяются ничуть не хуже, чем у
        // текущего, — как и его история с поставщиками. Открываем отчёт прямо по объекту.
        if (target.OpensObjectViewer && rows.Count == 0 && objects.Count > 0)
        {
            main.Navigate(target);
            target.IsSelected = true;
            target.RunSelectionActionById(objects[0].Id);
            return;
        }

        main.Navigate(target);
        target.IsSelected = true;

        // Строки могут прийти ИЗ СПРАВОЧНИКА («Добавить»/экран «Объекты»): там «ID» — это
        // ссылка справочника (образец), а не сам объект. Операции нужен текущий объект —
        // находим его по образцу (единственный у субъекта). Обычные строки списка объектов
        // (у их таблицы нет имени «Справочник объектов») передаём как раньше.
        if (rows.Count > 0
            && string.Equals(rows[0].Row.Table.TableName, "Справочник объектов",
                StringComparison.OrdinalIgnoreCase))
        {
            var catalogRefs = rows.ConvertAll(r => Convert.ToInt32(r["ID"]));
            target.RequestChosenFromCatalog(catalogRefs);
            return;
        }

        // Объекты передаём экрану ЧЕРЕЗ ЕГО ТАБЛИЦУ ВЫБОРА, а не напрямую в действие:
        // иначе, нажав «Назад» во втором окне, пользователь увидел бы пустой выбор.
        var ids = rows.Count > 0
            ? rows.ConvertAll(r => Convert.ToInt32(r["ID"]))
            : objects.ConvertAll(o => o.Id);

        target.RequestChosen(ids);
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
            && navVm.Shell.IsModalActive)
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

        ExpandBranch(item, !item.IsExpanded);

        // Не помечаем e.Handled — выбор пункта продолжается штатно.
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

    /// <summary>Одинарный клик по блоку «Текущий субъект» — переход к выбору субъекта.</summary>
    /// <summary>
    /// Отвязать строку объекта от её таблицы: копия «ID» и «Название» в собственной таблице
    /// из одной строки. Нужна перед переходом по меню — переход перечитывает экран-источник,
    /// и его DataRowView становится негодным (строка удалена вместе с таблицей). Смотровым
    /// экранам («История», «Составные части», «Вещественный состав») этих двух полей хватает:
    /// остальное они читают из базы по ID. Нет «ID» — вернуть нечего.
    /// </summary>
    private static System.Data.DataRowView? DetachObjectRow(System.Data.DataRowView row)
    {
        var source = row.Row.Table;
        if (!source.Columns.Contains("ID") || row["ID"] is null or DBNull)
        {
            return null;
        }

        var copy = new System.Data.DataTable(source.TableName);
        copy.Columns.Add("ID", typeof(int));
        copy.Columns.Add("Название", typeof(string));

        var name = source.Columns.Contains("Название") && row["Название"] is not (null or DBNull)
            ? row["Название"].ToString() ?? string.Empty
            : string.Empty;

        copy.Rows.Add(Convert.ToInt32(row["ID"]), name);
        return copy.DefaultView[0];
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
