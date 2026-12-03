using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AL.ViewModels;
using AL.Services;

namespace AL.Views;

/// <summary>
/// ОБЩИЙ МЕХАНИЗМ ВВОДА для всех таблиц, где пользователь вводит данные: ярлыки
/// «Было»/«Стало» в операциях, справочники, панель добавления.
///
/// Включается одной строкой на таблице:
/// <code>views:EditFlow.Enabled="True" views:EditFlow.OkButton="{Binding ElementName=OkButton}"</code>
///
/// Что делает:
/// — **правка с ПЕРВОГО щелчка** (раньше в части мест требовался второй);
/// — при открытии окна курсор встаёт на **первое редактируемое значение**, оно
///   выделено целиком и готово к вводу;
/// — **Enter** переводит на следующее редактируемое значение, а с последнего — на
///   кнопку подтверждения (<see cref="OkButtonProperty"/>);
/// — **редактируемые ячейки обведены зелёным**. Обводка, а не приглушение остальных:
///   приглушение прозрачностью пробовали — гасло всё вместе с фоном и подсветкой блока,
///   ячейка выглядела недорисованной. Обводка идёт ПО ЯЧЕЙКАМ, поэтому одинаково
///   работает и в таблице, и в форме (в форме строка — одно поле, в таблице у ячеек
///   одной строки редактируемость разная).
///
/// Какие ячейки редактируемы, механизм узнаёт единообразно: строка-поле
/// (<see cref="FieldEntry"/>) или строка, реализующая <see cref="IFieldRow"/>, отвечает
/// за себя сама. Прежде это решение принимали тринадцать почти одинаковых обработчиков
/// `BeginningEdit` в каждом окне, и поведение разъезжалось.
/// </summary>
public static class EditFlow
{
    // ==================== Присоединённые свойства ====================

    public static readonly DependencyProperty EnabledProperty =
        DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(EditFlow),
            new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(DependencyObject o) => (bool)o.GetValue(EnabledProperty);

    public static void SetEnabled(DependencyObject o, bool v) => o.SetValue(EnabledProperty, v);

    /// <summary>Кнопка подтверждения: на неё уходит фокус после последнего значения.</summary>
    public static readonly DependencyProperty OkButtonProperty =
        DependencyProperty.RegisterAttached("OkButton", typeof(Button), typeof(EditFlow),
            new PropertyMetadata(null, (_, e) => ArmGateOn(e.NewValue as Button)));

    /// <summary>Кнопки подтверждения, у которых уже есть взвод шлюза ошибок (слабо: окна создаются заново).</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Button, object> GateArmed = new();

    /// <summary>
    /// НАЖАТИЕ «ОК» ОКНА ДЕЙСТВИЯ ВЗВОДИТ ШЛЮЗ ОШИБОК ПОЛЕЙ до ближайшего простоя (решение пользователя, 07.10.2026; см.
    /// FieldErrorGate): первое сообщение об ошибке поля придерживается – поле мигает и получает курсор. Взвод – до самого
    /// нажатия (отпускание мыши, Enter, пробел), отбой – после того, как нажатие обработано.
    /// </summary>
    /// <summary>Ctrl+Enter нажимает кнопку программно – взвести шлюз, если это кнопка подтверждения окна действия.</summary>
    public static void ArmIfOkButton(Button button)
    {
        if (GateArmed.TryGetValue(button, out _))
        {
            ArmGate(button);
        }
    }

    private static void ArmGate(Button ok)
    {
        AL.ViewModels.FieldErrorGate.Arm();
        ok.Dispatcher.BeginInvoke(new Action(AL.ViewModels.FieldErrorGate.Disarm), DispatcherPriority.ApplicationIdle);
    }

    private static void ArmGateOn(Button? ok)
    {
        if (ok is null || GateArmed.TryGetValue(ok, out _))
        {
            return;
        }

        GateArmed.Add(ok, new object());
        void Arm() => ArmGate(ok);

        ok.PreviewMouseLeftButtonUp += (_, _) => Arm();
        ok.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Arm();   // Enter нажимает кнопку сразу
            }
        };
        ok.PreviewKeyUp += (_, e) =>
        {
            if (e.Key == Key.Space)
            {
                Arm();   // пробел – при отпускании
            }
        };
    }

    public static Button? GetOkButton(DependencyObject o) => (Button?)o.GetValue(OkButtonProperty);

    public static void SetOkButton(DependencyObject o, Button? v) => o.SetValue(OkButtonProperty, v);

    /// <summary>
    /// Ставить ли курсор на первое значение при открытии. По умолчанию да; выключается
    /// там, где таблица не главная в окне и перехватывать фокус не нужно.
    /// </summary>
    public static readonly DependencyProperty AutoFocusProperty =
        DependencyProperty.RegisterAttached("AutoFocus", typeof(bool), typeof(EditFlow),
            new PropertyMetadata(true));

    public static bool GetAutoFocus(DependencyObject o) => (bool)o.GetValue(AutoFocusProperty);

    public static void SetAutoFocus(DependencyObject o, bool v) => o.SetValue(AutoFocusProperty, v);

    /// <summary>
    /// ГЛАВНАЯ таблица окна: с неё начинается ввод. Указывается в разметке одной строкой
    /// (<c>views:EditFlow.Primary="True"</c>).
    ///
    /// Зачем: в окне несколько таблиц, и до сих пор курсор забирала та, что загрузилась
    /// первой. Порядок загрузки случаен — отсюда «открывается не тот ярлык» и «в
    /// „Разрезать“ курсор встаёт на нижнюю таблицу». Указание снимает случайность.
    ///
    /// Если главная не указана НИ У ОДНОЙ таблицы окна, работает прежний порядок: курсор
    /// берёт первая видимая. Так окна, до которых руки не дошли, продолжают работать.
    /// </summary>
    public static readonly DependencyProperty PrimaryProperty =
        DependencyProperty.RegisterAttached("Primary", typeof(bool), typeof(EditFlow),
            new PropertyMetadata(false));

    public static bool GetPrimary(DependencyObject o) => (bool)o.GetValue(PrimaryProperty);

    public static void SetPrimary(DependencyObject o, bool v) => o.SetValue(PrimaryProperty, v);

    /// <summary>
    /// СОХРАНЯТЬ синюю подсветку выделения (как в таблице). По умолчанию нет: в
    /// редактируемых формах подсветка мешает зелёной обводке редактируемых ячеек, поэтому
    /// выделение делается прозрачным. Но в форме-ВЫБОРЕ (окно «Добавить», только чтение)
    /// выделять строку синим нужно — ею и выбирают объект. Тогда ставится True.
    /// </summary>
    public static readonly DependencyProperty HighlightProperty =
        DependencyProperty.RegisterAttached("Highlight", typeof(bool), typeof(EditFlow),
            new PropertyMetadata(false));

    public static bool GetHighlight(DependencyObject o) => (bool)o.GetValue(HighlightProperty);

    public static void SetHighlight(DependencyObject o, bool v) => o.SetValue(HighlightProperty, v);

    /// <summary>
    /// Сторона «БЫЛО»: обводить редактируемые ячейки СИНИМ, а не зелёным. Смысл — показать
    /// иное назначение правки: в «Было» у объекта ИЗЫМАЮТ часть, а в «Станет» задают новое
    /// значение (зелёным). Ставится на грид вкладки «Было». По умолчанию нет (зелёный).
    /// </summary>
    public static readonly DependencyProperty BeforeSideProperty =
        DependencyProperty.RegisterAttached("BeforeSide", typeof(bool), typeof(EditFlow),
            new PropertyMetadata(false));

    public static bool GetBeforeSide(DependencyObject o) => (bool)o.GetValue(BeforeSideProperty);

    public static void SetBeforeSide(DependencyObject o, bool v) => o.SetValue(BeforeSideProperty, v);

    /// <summary>
    /// «ТОЛЬКО РАЗМЕТКА»: механизм лишь рисует зелёный контур редактируемых ячеек и
    /// запрещает правку «только чтение», но НЕ перехватывает клики/клавиши (правка с щелчка,
    /// переход Enter/Tab/стрелками) и не забирает фокус. Для окон со своей навигацией
    /// (браузер + карандаш), например «Умолчания». Указывать ДО <c>Enabled</c>.
    /// </summary>
    public static readonly DependencyProperty MarkOnlyProperty =
        DependencyProperty.RegisterAttached("MarkOnly", typeof(bool), typeof(EditFlow),
            new PropertyMetadata(false));

    public static bool GetMarkOnly(DependencyObject o) => (bool)o.GetValue(MarkOnlyProperty);

    public static void SetMarkOnly(DependencyObject o, bool v) => o.SetValue(MarkOnlyProperty, v);

    /// <summary>
    /// Версия разметки редактируемых рамок. Рамка каждой ячейки зависит не только от своей
    /// редактируемости, но и от соседей (общий контур группы). Когда редактируемость меняется
    /// на ходу (свойства становятся доступны по смене названия, масса блокируется при делении),
    /// сама ячейка перечитывает рамку, а СОСЕДИ — нет: их привязки не сработали. Все ячейки
    /// таблицы привязаны к этой версии, поэтому её изменение заставляет пересчитать рамки
    /// разом — и группа снова обводится общим ободком. Для строк-объектов это единственный
    /// способ: путь `DataContext.IsReadOnly` у них не разрешается.
    /// </summary>
    public static readonly DependencyProperty MarkVersionProperty =
        DependencyProperty.RegisterAttached("MarkVersion", typeof(int), typeof(EditFlow),
            new PropertyMetadata(0));

    private static void BumpMarkVersion(DataGrid grid)
        => grid.SetValue(MarkVersionProperty, (int)grid.GetValue(MarkVersionProperty) + 1);

    // ==================== Перерисовка рамок всех таблиц ====================
    //
    // ДОСТУПНОСТЬ ПОЛЯ МЕНЯЕТСЯ И ИЗ ДРУГОЙ ТАБЛИЦЫ (замечено пользователем, 18.09.2026): в
    // «Удалить» момент операции правится внизу, а открываются и запираются числа и название
    // вверху. Верхняя таблица о том не знала: рамки рисовались по клеткам (без общего контура),
    // а на возврате к текущему моменту пропадали грани на стыках — до перехода на другую ячейку.
    // Поэтому ЛЮБАЯ смена доступности поля (FieldEntry.AnyReadOnlyChanged) перерисовывает рамки
    // всех живых таблиц ввода — один раз, после того как правка доиграла.

    private static readonly List<WeakReference<DataGrid>> Grids = new();
    private static bool _repaintPending;
    private static bool _subscribed;

    private static void Register(DataGrid grid)
    {
        Grids.RemoveAll(w => !w.TryGetTarget(out _));
        Grids.Add(new WeakReference<DataGrid>(grid));

        if (!_subscribed)
        {
            _subscribed = true;
            FieldEntry.AnyReadOnlyChanged += ScheduleRepaint;
        }
    }

    private static void ScheduleRepaint()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (_repaintPending || dispatcher is null || !dispatcher.CheckAccess())
        {
            return;
        }

        _repaintPending = true;
        dispatcher.BeginInvoke(new Action(() =>
        {
            _repaintPending = false;
            foreach (var w in Grids.ToList())
            {
                if (w.TryGetTarget(out var g) && g.IsLoaded)
                {
                    BumpMarkVersion(g);
                }
            }
        }), DispatcherPriority.Background);
    }

    // ==================== Подключение ====================

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGrid grid || e.NewValue is not true)
        {
            return;
        }

        // РЕЖИМ «ТОЛЬКО РАЗМЕТКА» (MarkOnly): нужен окну, у которого своя навигация
        // (браузер + карандаш, как в «Умолчаниях»). Тогда механизм рисует зелёный контур
        // редактируемых ячеек и запрещает правку «только чтение», но НЕ перехватывает клики
        // и клавиши (правку с щелчка, переход Enter/Tab/стрелками) — это делает само окно.
        var markOnly = GetMarkOnly(grid);

        grid.Loaded += (_, _) => OperationMomentHighlight.Attach(grid.Items.OfType<FieldEntry>());
        grid.LoadingRow += (_, e) =>
        {
            if (e.Row.Item is FieldEntry { IsDate: true })
                OperationMomentHighlight.Attach(grid.Items.OfType<FieldEntry>());
        };

        grid.BeginningEdit += OnBeginningEdit;
        if (!markOnly)
        {
            grid.PreviewKeyDown += OnPreviewKeyDown;
            grid.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent,
                new MouseButtonEventHandler(OnMouseUp), handledEventsToo: true);
        }

        // Пересчитать рамки при смене ячейки и по окончании правки: к этому моменту
        // редактируемость соседей могла измениться (напр. после ввода нового названия
        // свойства стали доступны), и общий контур нужно перерисовать целиком. И при показе
        // таблицы (переключение режима таблица/форма — это смена видимости, а не перезагрузка).
        grid.CurrentCellChanged += (_, _) => BumpMarkVersion(grid);
        grid.CellEditEnding += (_, _) => BumpMarkVersion(grid);
        grid.IsVisibleChanged += (_, _) => BumpMarkVersion(grid);
        Register(grid);

        // СТИЛЬ – ДО ПЕРВОЙ РАСКЛАДКИ (ускорение открытия окон действий, 10.10.2026): поставленный в Loaded, он
        // заставлял таблицу строить уже построенные строки заново – у окна действия 100–280 мс. К инициализации
        // атрибуты разметки (в том числе явный стиль таблицы) уже применены; сменит окно стиль ячеек позже – Loaded
        // поставит наш поверх, как прежде (ApplyEditableMark сверяет, свой ли стиль стоит).
        if (!grid.IsInitialized)
        {
            grid.Initialized += (_, _) => ApplyEditableMark(grid);
        }
        else if (!grid.IsLoaded)
        {
            ApplyEditableMark(grid);
        }

        Trace($"--- механизм подключён к таблице {grid.Name}"
              + $" (только чтение: {grid.IsReadOnly}, строк: {grid.Items.Count}) ---");

        // Наблюдение: кто и когда открывает и закрывает правку (идёт в журнал сеанса).
        // Курсор в редактор ставим ЗДЕСЬ: событие приносит готовый редактор. Искать его
        // самостоятельно, через контейнер строки, не выходит — строки создаются лениво,
        // и контейнера в нужный момент ещё нет. К тому же редактором оказывается не
        // TextBox, а ContentPresenter, внутри которого поле ввода лежит глубже.
        grid.PreparingCellForEdit += (_, a) =>
        {
            Trace($"открылась правка: {Describe(a.Row?.Item, a.Column)}, редактор {a.EditingElement?.GetType().Name}");

            // Переход завершён — можно снова принимать Enter (см. _moving).
            _moving = false;

            var editor = a.EditingElement as TextBox ?? FindChild<TextBox>(a.EditingElement);
            if (editor is not null)
            {
                editor.Focus();
                editor.SelectAll();
            }
        };
        grid.CellEditEnding += (_, a) =>
            Trace($"ЗАКРЫЛАСЬ правка: {Describe(a.Row?.Item, a.Column)}, причина {a.EditAction}");

        // СЛЕЖКА ЗА ФОКУСОМ И ЗА ТЕКУЩЕЙ ЯЧЕЙКОЙ (PreviewLostKeyboardFocus,
        // CurrentCellChanged) УБРАНА НАРОЧНО. Она отвечала на вопрос одного раунда —
        // почему правка закрывается сама, — и вопрос закрыт. А цена постоянная: оба
        // события приходят на КАЖДОЕ движение по таблице (стрелка, Tab, Enter), и запись
        // из них давала по десятку обращений к диску на одно нажатие клавиши. Журнал,
        // забитый ходьбой по ячейкам, для разбора сбоя бесполезен: следа не найти.
        // Осталось то, что случается редко и говорит о деле: открытие и закрытие правки.

        var focused = false;

        // ПОКАЗ ТАБЛИЦЫ = ПОВТОРНАЯ ЗАГРУЗКА. Loaded приходит, когда таблица попадает в
        // дерево, а не когда её показывают: переключатель «Таблица/Форма» только меняет
        // Visibility, и вторая таблица к этому моменту давно загружена — с Loaded она
        // ушла ни с чем (была невидима). Поэтому на показ повторяем то же самое.
        grid.IsVisibleChanged += (_, a) =>
        {
            if (a.NewValue is not true || markOnly || !GetAutoFocus(grid))
            {
                return;
            }

            // ТОЛЬКО ПЕРЕХВАТ У СПРЯТАННОГО. Держателя нет — значит окно только открывается,
            // и курсор ставит путь загрузки со всеми своими правилами (в том числе про
            // главную таблицу). Иначе мы отняли бы курсор у той таблицы, которой он
            // предназначен: в «Добавить» главная таблица курсор берёт сама, и соседняя
            // таблица свойств операции перехватила бы его на открытии окна.
            if (ClaimHolder(grid) is not { } holder || holder.IsVisible)
            {
                return;
            }

            // Главная таблица окна имеет преимущество и здесь.
            if (HasPrimary(grid) && !GetPrimary(grid))
            {
                return;
            }

            if (!Claim(grid))
            {
                return;
            }

            focused = true;

            // Переходить в ДРУГИЕ таблицы и на другие ярлыки при показе НЕ надо: пользователь
            // всего лишь переключил режим просмотра, и уводить его из окна было бы дико.
            FocusWhenReady(grid, moveOnIfNothing: false);
        };

        grid.Loaded += (_, _) =>
        {
            // Стиль ставим ЗДЕСЬ, а не при подключении: к моменту загрузки разметка
            // окна уже применила свои стили, и наш не будет ими перекрыт. Именно на
            // этом, судя по всему, и держалась подсветка, остававшаяся в режиме формы.
            ApplyEditableMark(grid);

            // В режиме «только разметка» окно управляет фокусом само — курсор не забираем.
            if (markOnly)
            {
                return;
            }

            HookButtonsUp(grid);

            // Loaded приходит не только при открытии окна, но и при каждом возврате на
            // ярлык. Без этой защиты курсор каждый раз прыгал бы на первое поле —
            // в том числе выдёргивая пользователя из ячейки, которую он правит.
            if (!GetAutoFocus(grid) || focused)
            {
                return;
            }

            // ТОЛЬКО ВИДИМАЯ таблица и ТОЛЬКО ОДНА на окно. В окне их несколько: таблица
            // и форма одного ярлыка (видна одна из двух), таблицы других ярлыков и
            // нижняя таблица свойств. Раньше курсор забирали все разом, отнимая его друг
            // у друга, — это и выглядело как «встал в правку и вылетел».
            // ГЛАВНАЯ таблица окна имеет преимущество: пока она не загрузилась, остальные
            // курсор не берут. Иначе его забирала та, что успела первой, — а порядок
            // загрузки случаен.
            if (HasPrimary(grid) && !GetPrimary(grid))
            {
                Trace($"есть главная таблица – {grid.Name} курсор не берёт");
                return;
            }

            if (!grid.IsVisible || !Claim(grid))
            {
                return;
            }

            focused = true;
            FocusWhenReady(grid, moveOnIfNothing: true);
        };
    }

    /// <summary>
    /// Поставить курсор в первое редактируемое значение таблицы — ОТЛОЖЕННО, и это
    /// обязательно: Loaded приходит посреди прохода разметки, когда диспетчер приостановлен.
    /// Переключение ярлыка вызывает у окна обработчик, который фиксирует правку (CommitEdit),
    /// а тот пытается работать через диспетчер — и падает «нельзя, пока диспетчер приостановлен».
    ///
    /// Ввод начинается с ПЕРВОГО ярлыка, где есть что править: обычно это «Было» (там задают,
    /// какую часть объекта берут), и лишь если править там нечего — переходим дальше. Поэтому
    /// окна не задают начальный ярлык сами.
    /// </summary>
    private static void FocusWhenReady(DataGrid grid, bool moveOnIfNothing)
    {
        grid.Dispatcher.BeginInvoke(new Action(() =>
        {
            // Пока ждали очереди, таблицу могли снова спрятать (быстрое переключение режима).
            if (!grid.IsVisible)
            {
                return;
            }

            // ОБЩИЙ ВОЗВРАТ НА ОШИБКУ: если проверка записи пометила поле как ошибочное
            // (окно пересоздаётся при показе сообщения), курсор при загрузке встаёт на
            // него, а не на первое значение. Работает во всех окнах с этим механизмом.
            if (FocusInvalid(grid))
            {
                return;
            }

            if (NextEditable(grid, default) is not null)
            {
                FocusFirstEditable(grid);
            }
            // Главной таблице нечего править — например, в «Актуализировать» окно
            // открывается стороной, где правится не она, а НИЖНЯЯ таблица. Ставим курсор
            // в следующую таблицу окна, где есть что править, и лишь затем — на следующий
            // ярлык. Тот же порядок, что при движении Enter вперёд. Только при ЗАГРУЗКЕ:
            // при простом показе уходить из таблицы нельзя (см. вызов).
            else if (moveOnIfNothing && !MoveToNextGrid(grid))
            {
                MoveToNextTab(grid);
            }
        }), DispatcherPriority.Input);
    }

    /// <summary>
    /// Занять право поставить курсор — одно на окно. Кто успел первым, тот и ставит;
    /// остальные таблицы окна отказываются. Отметка вешается на корневой элемент окна,
    /// поэтому у каждого окна она своя.
    /// </summary>
    /// <summary>Есть ли в этом окне таблица, объявленная главной.</summary>
    private static bool HasPrimary(DataGrid grid) => FindPrimary(ScopeOf(grid));

    /// <summary>
    /// Область, в пределах которой курсор занимают один раз, — ВЕРХНИЙ UserControl, то
    /// есть само окно или встроенная панель.
    ///
    /// Прежде брался корень дерева, а это главное окно приложения: встроенное окно и
    /// страница под ним оказывались в одной области, и курсор в открывшемся окне не
    /// ставился вовсе — его уже забрала таблица страницы. Отсюда «при открытии курсор не
    /// на первой строке, а после нажатия плюсика — на ней».
    /// </summary>
    private static DependencyObject ScopeOf(DataGrid grid)
    {
        DependencyObject node = grid;
        DependencyObject scope = grid;

        while (VisualTreeHelper.GetParent(node) is { } parent)
        {
            node = parent;
            if (node is UserControl)
            {
                scope = node;
            }
        }

        return scope;
    }

    private static bool FindPrimary(DependencyObject node)
    {
        if (node is DataGrid g && GetPrimary(g))
        {
            return true;
        }

        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
        {
            if (FindPrimary(VisualTreeHelper.GetChild(node, i)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Кто сейчас держит право ставить курсор в этом окне (null — никто).</summary>
    private static DataGrid? ClaimHolder(DataGrid grid) => GetClaimed(ScopeOf(grid));

    private static bool Claim(DataGrid grid)
    {
        var root = ScopeOf(grid);
        var holder = GetClaimed(root);

        // Держатель ПРЯЧЕТСЯ — право освобождается. Это и есть переключение режима
        // просмотра: таблица и форма — две разные таблицы, видна всегда одна, и когда
        // пользователь щёлкает переключатель, право должно перейти к показанной.
        // Прежде признак был просто «занято/нет» и не снимался никогда, поэтому после
        // первого же переключения курсор в правку больше не вставал — приходилось
        // щёлкать по ячейке мышью.
        if (holder is not null && !ReferenceEquals(holder, grid) && holder.IsVisible)
        {
            Trace($"курсор уже занят таблицей {holder.Name} – {grid.Name} пропускает");
            return false;
        }

        SetClaimed(root, grid);
        return true;
    }

    private static readonly DependencyProperty ClaimedProperty =
        DependencyProperty.RegisterAttached("Claimed", typeof(DataGrid), typeof(EditFlow),
            new PropertyMetadata(null));

    private static DataGrid? GetClaimed(DependencyObject o) => (DataGrid?)o.GetValue(ClaimedProperty);

    private static void SetClaimed(DependencyObject o, DataGrid? v) => o.SetValue(ClaimedProperty, v);

    // ==================== ЗАПИСЬ СОБЫТИЙ ПРАВКИ ====================
    //
    // Заведена была, чтобы перестать гадать, почему правка открывается и тут же
    // закрывается, и осталась насовсем: в общем журнале сеанса (AL.log) это самый
    // говорящий след — по нему видно, в какой ячейке пользователь стоял перед сбоем.
    // Пишется РЕДКО (начало и конец правки), журнал не забивает.

    /// <summary>Отправить строку в общий журнал сеанса (<see cref="AL.Services.DebugLog"/>).</summary>
    private static void Trace(string what) => AL.Services.DebugLog.Write(what);

    /// <summary>Короткое описание ячейки для записи: строка и столбец.</summary>
    private static string Describe(object? item, DataGridColumn? column)
    {
        var col = column?.Header as string ?? column?.GetType().Name ?? "–";
        var row = item switch
        {
            FieldEntry f => $"поле «{f.Name}»" + (f.IsReadOnly ? " (только чтение)" : ""),
            IFieldRow => item.GetType().Name,
            null => "–",
            _ => item.GetType().Name
        };

        return $"{row} / столбец «{col}»";
    }

    // ==================== Пометка редактируемых ====================

    /// <summary>Цвет обводки — зелёный, ярче цвета блока «Текущий субъект».</summary>
    private static readonly SolidColorBrush EditableBrush =
        new(Color.FromRgb(0x2E, 0xCC, 0x40));

    /// <summary>
    /// Цвет обводки для стороны «Было» — ЯНТАРНЫЙ (изъятие части объекта).
    ///
    /// БЫЛ СИНИЙ, И ЭТО ОКАЗАЛОСЬ НЕВИДНО: выделенная строка заливается системным синим, и
    /// синяя обводка сливалась с ней начисто — на выделенной строке пользователь не видел,
    /// какое поле правится (замечено им). Янтарный читается и на белом, и на синем, и не
    /// спорит с зелёной обводкой стороны «Станет».
    /// </summary>
    private static readonly SolidColorBrush BeforeBrush =
        new(Color.FromRgb(0xFF, 0xB3, 0x00));

    /// <summary>
    /// Обвести редактируемые ячейки. Стиль ставится в коде, а не в разметке каждого окна:
    /// иначе «одна строка на таблицу» превратилась бы в десяток одинаковых стилей по
    /// файлам. Привязкой, а не обходом ячеек: таблица создаёт строки лениво, и обход
    /// пришлось бы повторять после каждого события.
    /// </summary>
    /// <summary>Стиль ячеек, поставленный таблице механизмом (см. ApplyEditableMark).</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DataGrid, Style> AppliedMark = new();

    /// <summary>
    /// ПОСТАВИТЬ СТИЛИ МЕХАНИЗМА ВВОДА СРАЗУ, НЕ ДОЖИДАЯСЬ Loaded (окно строится заранее, PageCache.Prebuild, 09.10.2026): смена
    /// стиля строк у таблицы с построенными строками строит их заново, а Loaded у окна, построенного заранее, приходит лишь при
    /// первом показе – и строки, построенные в простое, пропадали бы. Таблицы ищутся по логическому дереву: зрительного у окна
    /// ещё нет. Неявный стиль таблицы своих стилей ячеек и строк не задаёт – ставить раньше Loaded безопасно.
    /// </summary>
    public static void ApplyMarksNow(DependencyObject root)
    {
        if (root is DataGrid grid && GetEnabled(grid))
        {
            ApplyEditableMark(grid);
        }

        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            ApplyMarksNow(child);
        }
    }

    private static void ApplyEditableMark(DataGrid grid)
    {
        // ОДИН РАЗ НА ТАБЛИЦУ (просьба пользователя, 04.10.2026, тест 148): Loaded приходит при каждом возврате на
        // ярлык, и прежде стиль строился заново ПОВЕРХ уже поставленного нами же – стили вкладывались друг в друга, и
        // все ячейки перестраивались при каждом переходе («Умолчания»: полсекунды на ярлык при 56 строках).
        if (AppliedMark.TryGetValue(grid, out var applied) && ReferenceEquals(grid.CellStyle, applied))
        {
            return;
        }

        var style = new Style(typeof(DataGridCell), grid.CellStyle);

        style.Setters.Add(new Setter(Control.BorderBrushProperty, MarkBinding(grid, brush: true)));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, MarkBinding(grid, brush: false)));

        // ПОЧЕМУ ЯЧЕЙКА НЕ ПРАВИТСЯ (просьба пользователя, 05.10.2026: «из некоторых объектов нельзя изъять часть –
        // странная ошибка»): запертое поле с известной причиной (FieldEntry.LockTip) показывает её подсказкой.
        var tip = new MultiBinding { Converter = LockTipOf.Instance };
        tip.Bindings.Add(new Binding("DataContext") { RelativeSource = new RelativeSource(RelativeSourceMode.Self) });
        tip.Bindings.Add(new Binding("Column") { RelativeSource = new RelativeSource(RelativeSourceMode.Self) });
        tip.Bindings.Add(new Binding
        {
            Path = new PropertyPath(MarkVersionProperty),
            RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor) { AncestorType = typeof(DataGrid) }
        });
        style.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, tip));

        // Подсветки текущей ячейки НЕТ: она забивает зелёную обводку. Положение видно
        // по открытому редактору — правка открывается сразу при переходе.
        //
        // Цвет текста задаётся явно: стандартный стиль при выделении красит его белым,
        // и на прозрачной заливке названия полей пропадали вовсе. Задаётся и ячейке,
        // и строке — иначе строка перекрасит текст, а ячейка это унаследует.
        //
        // Брать App.Foreground ЗДЕСЬ НЕЛЬЗЯ: это цвет для тёмной части интерфейса
        // (#F2F3F5, почти белый). Таблицы стоят на светлом фоне, им нужен обычный
        // системный цвет текста.
        var text = SystemColors.ControlTextBrush;

        // Форма-ВЫБОР (только чтение, окно «Добавить»): выделение строки — синее, как в
        // таблице, и ВСЕГДА (триггер по IsSelected срабатывает и без фокуса, поэтому строка
        // не сереет, когда форма теряет фокус). Цвет текста на синем задают столбцы сами
        // (имя — чёрным, значение — белым), поэтому Foreground здесь не трогаем.
        // Обычная (редактируемая) форма: выделение прозрачное — не мешает зелёной обводке.
        var highlight = GetHighlight(grid);
        var selBrush = highlight ? (Brush)SystemColors.HighlightBrush : Brushes.Transparent;

        var selected = new Trigger { Property = DataGridCell.IsSelectedProperty, Value = true };
        selected.Setters.Add(new Setter(Control.BackgroundProperty, selBrush));
        if (!highlight)
        {
            selected.Setters.Add(new Setter(Control.ForegroundProperty, text));
        }

        style.Triggers.Add(selected);

        grid.CellStyle = style;
        AppliedMark.AddOrUpdate(grid, style);

        var rowStyle = new Style(typeof(DataGridRow), grid.RowStyle ?? grid.TryFindResource(typeof(DataGridRow)) as Style);
        var rowSelected = new Trigger { Property = DataGridRow.IsSelectedProperty, Value = true };
        rowSelected.Setters.Add(new Setter(Control.BackgroundProperty, selBrush));
        if (!highlight)
        {
            rowSelected.Setters.Add(new Setter(Control.ForegroundProperty, text));
        }

        rowStyle.Triggers.Add(rowSelected);
        var futureMoment = new DataTrigger { Binding = new Binding(nameof(FieldEntry.IsFutureMoment)), Value = true };
        futureMoment.Setters.Add(new Setter(Control.BackgroundProperty,
            new SolidColorBrush(Color.FromRgb(255, 248, 214))));
        rowStyle.Triggers.Add(futureMoment);
        grid.RowStyle = rowStyle;
    }

    private static MultiBinding MarkBinding(DataGrid grid, bool brush)
    {
        var b = new MultiBinding { Converter = new EditableMark(grid, brush) };
        b.Bindings.Add(new Binding("DataContext") { RelativeSource = new RelativeSource(RelativeSourceMode.Self) });
        b.Bindings.Add(new Binding("Column") { RelativeSource = new RelativeSource(RelativeSourceMode.Self) });

        // Третья привязка — на случай, когда поле становится нередактируемым по ходу дела
        // (при делении массы нулевые ячейки блокируются). Для строки-поля она сработает;
        // для строки-объекта путь не разрешится и даст UnsetValue.
        //
        // FallbackValue ЗДЕСЬ СТАВИТЬ НЕЛЬЗЯ: подставляя запасное значение, WPF вызывает
        // на нём GetType(), и на null это падает при построении ячейки.
        b.Bindings.Add(new Binding("DataContext.IsReadOnly")
        {
            RelativeSource = new RelativeSource(RelativeSourceMode.Self)
        });

        // Общий сигнал перерисовки: меняется у всей таблицы, поэтому рамки всех ячеек
        // (в т.ч. соседей и строк-объектов) пересчитываются разом. Значение не используется
        // — важен сам факт изменения.
        b.Bindings.Add(new Binding
        {
            Path = new PropertyPath(MarkVersionProperty),
            RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor) { AncestorType = typeof(DataGrid) }
        });

        // ВЫДЕЛЕНА ЛИ ЯЧЕЙКА — от этого зависит ЦВЕТ обводки (см. Convert). На синем выделении
        // синяя обводка стороны «Было» пропадала совсем: пользователь не видел, какое поле
        // редактируемо (замечено им на «Передать»).
        b.Bindings.Add(new Binding("IsSelected")
        {
            RelativeSource = new RelativeSource(RelativeSourceMode.Self)
        });

        return b;
    }

    /// <summary>Подсказка запертой ячейки – причина (FieldEntry.LockTip), иначе подсказки нет.</summary>
    private sealed class LockTipOf : IMultiValueConverter
    {
        public static readonly LockTipOf Instance = new();

        public object? Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            var item = values.Length > 0 && values[0] != DependencyProperty.UnsetValue ? values[0] : null;
            var column = values.Length > 1 ? values[1] as DataGridColumn : null;
            return FieldOf(item, column) is { IsReadOnly: true, LockTip: { Length: > 0 } text } ? Lang.T(text) : null;
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    /// <summary>Ячейка редактируема → зелёная рамка, нет → без рамки.</summary>
    private sealed class EditableMark : IMultiValueConverter
    {
        private readonly DataGrid _grid;
        private readonly bool _brush;

        public EditableMark(DataGrid grid, bool brush)
        {
            _grid = grid;
            _brush = brush;
        }

        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            // Привязка может отдать UnsetValue (путь не разрешился) — к строке это
            // отношения не имеет.
            var item = values.Length > 0 && values[0] != DependencyProperty.UnsetValue ? values[0] : null;
            var column = values.Length > 1 ? values[1] as DataGridColumn : null;

            var editable = FieldOf(item, column) is not null && IsMarked(_grid, item, column);

            if (_brush)
            {
                if (!editable)
                {
                    return Brushes.Transparent;
                }

                // НА СИНЕМ ВЫДЕЛЕНИИ — БЕЛАЯ. Выделенная строка заливается системным синим
                // (там, где выделение видимое — EditFlow.Highlight), и синяя обводка стороны
                // «Было» сливалась с ним начисто: на выделенной строке было не разобрать, какое
                // поле правится. Белая видна на синем и не спорит с зелёной обводкой соседей.
                var selected = values.Length > 4 && values[4] is bool sel && sel;
                if (selected && GetHighlight(_grid))
                {
                    return Brushes.White;
                }

                // Сторона «Было» — синим, чтобы отличать изъятие части от задания нового
                // значения в «Станет» (зелёным).
                return GetBeforeSide(_grid) ? BeforeBrush : EditableBrush;
            }

            if (!editable)
            {
                return new Thickness(0);
            }

            // Соседние редактируемые ячейки обводятся ОБЩЕЙ рамкой: грань к такому же
            // соседу не рисуется, остаётся только внешний контур группы. Иначе поля
            // выглядели бы решёткой из отдельных клеток.
            return new Thickness(
                Neighbour(item, column, -1, byColumn: true) ? 0 : 1,
                Neighbour(item, column, -1, byColumn: false) ? 0 : 1,
                Neighbour(item, column, +1, byColumn: true) ? 0 : 1,
                Neighbour(item, column, +1, byColumn: false) ? 0 : 1);
        }

        /// <summary>
        /// Редактируем ли сосед: по столбцам (влево-вправо) или по строкам (вверх-вниз).
        /// </summary>
        private bool Neighbour(object? item, DataGridColumn? column, int step, bool byColumn)
        {
            if (item is null || column is null)
            {
                return false;
            }

            if (byColumn)
            {
                var columns = _grid.Columns.OrderBy(c => c.DisplayIndex).ToList();
                var i = columns.IndexOf(column) + step;
                return i >= 0 && i < columns.Count && IsMarked(_grid, item, columns[i]);
            }

            var items = _grid.Items.Cast<object>().ToList();
            var j = items.IndexOf(item) + step;
            return j >= 0 && j < items.Count && IsMarked(_grid, items[j], column);
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    // ==================== Что редактируемо ====================

    /// <summary>
    /// Поле за ячейкой: строка-поле отвечает собой, строка-объект — через
    /// <see cref="IFieldRow"/>. null — ячейка не поле ввода.
    /// </summary>
    private static FieldEntry? FieldOf(object? item, DataGridColumn? column) => item switch
    {
        FieldEntry f => f,
        IFieldRow row => row.FieldForColumn(Lang.Ru(column?.Header as string)),
        _ => null
    };

    private static bool IsEditable(DataGrid grid, object? item, DataGridColumn? column)
        => !grid.IsReadOnly
           && column?.IsReadOnly != true
           // СВОЙСТВО НАЗВАНИЯ (Фт, Сч, Вщ) правится выпадающим словарём прямо в ячейке, а не
           // правкой ячейки (решение пользователя, 11.09.2026): курсор Enter/Tab его обходит.
           && FieldOf(item, column) is { IsReadOnly: false, IsChooser: false };

    /// <summary>
    /// ОБВОДКА – У ВСЕГО, ЧТО ПРАВИТСЯ (просьба пользователя, 06.10.2026): у полей ввода и у открытого списка «Единица
    /// измерения» / «Ед.» – он правится выбором прямо в ячейке, и механизм ввода его обходит (столбец помечен
    /// «только чтение»), но поле редактируемое – и в рамке вместе с прочими. То же у словарей «Фт», «Сч», «Вщ», «Рз» (просьба
    /// пользователя, 06.10.2026).
    /// </summary>
    private static bool IsMarked(DataGrid grid, object? item, DataGridColumn? column)
        => IsEditable(grid, item, column)
           || (!grid.IsReadOnly
               // Строка-поле (форма) отвечает за всю строку – рамка только у столбца значения, не у имени поля.
               && (item is not FieldEntry || column?.IsReadOnly != true)
               && FieldOf(item, column) is { IsChooser: true, IsReadOnly: false });

    // ==================== Списки единиц с клавиатуры (пробно, 09.10.2026) ====================

    /// <summary>
    /// СПИСОК ЕДИНИЦ – ОСТАНОВКА ПРИ ОБХОДЕ КЛАВИШАМИ (просьба пользователя, 09.10.2026; пробно – может быть откачено): прежде
    /// Enter/Tab/стрелки его пропускали, выбрать единицу можно было только мышью. Теперь курсор встаёт на список (рамка та же),
    /// Space, F4 или Alt+↓ раскрывают его, стрелки выбирают, Enter – выбрать и закрыть, Esc – закрыть; у закрытого списка
    /// Enter/Tab/↓ ведут дальше, ↑/Shift+Tab – назад. Словари «Фт», «Сч», «Вщ», «Рз» – по-прежнему мышью. С 15.10.2026 так же –
    /// список ссылки на субъекта (единый механизм, FieldEntry.IsKeyChooser; решение пользователя).
    /// </summary>
    private static bool IsKeyChooser(DataGrid grid, object? item, DataGridColumn? column)
        => !grid.IsReadOnly
           && (item is not FieldEntry || column?.IsReadOnly != true)
           && FieldOf(item, column) is { IsKeyChooser: true, IsReadOnly: false };

    /// <summary>Остановка обхода: поле ввода либо список единиц.</summary>
    private static bool IsStop(DataGrid grid, object? item, DataGridColumn? column)
        => IsEditable(grid, item, column) || IsKeyChooser(grid, item, column);

    /// <summary>Встать на список в ячейке (не открывая правки): ячейка текущая, фокус – на списке.</summary>
    private static void FocusChooser(DataGrid grid, object item, DataGridColumn column)
    {
        grid.Dispatcher.BeginInvoke(new Action(() =>
        {
            grid.SelectedItem = item;
            grid.CurrentCell = new DataGridCellInfo(item, column);
            grid.ScrollIntoView(item);

            // Фокус – тактом позже: смена текущей ячейки сама ставит фокус на ячейку и перебила бы наш.
            grid.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (ChooserIn(grid, item, column) is not { } combo)
                {
                    Trace($"список не найден: {Describe(item, column)}");
                    return;
                }

                // В разметке список нефокусируемый (мышью он не уводит курсор из правки) – на время остановки снимаем запрет.
                if (!combo.Focusable)
                {
                    combo.Focusable = true;
                    combo.IsKeyboardFocusWithinChanged += ReleaseFocusable;
                }

                combo.Focus();
            }), DispatcherPriority.ContextIdle);
        }), DispatcherPriority.Background);
    }

    /// <summary>Список ячейки: в самой ячейке, а если её контейнер не нашёлся – в строке, по полю списка.</summary>
    private static ComboBox? ChooserIn(DataGrid grid, object item, DataGridColumn column)
    {
        if (CellFor(grid, item, column) is { } cell && FindChild<ComboBox>(cell) is { } inCell)
        {
            return inCell;
        }

        if (grid.ItemContainerGenerator.ContainerFromItem(item) is not DataGridRow row)
        {
            return null;
        }

        var field = FieldOf(item, column);
        var stack = new Stack<DependencyObject>();
        stack.Push(row);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node is ComboBox { IsEditable: false } c && (ReferenceEquals(c.DataContext, field) || (field is null && ReferenceEquals(c.DataContext, item))))
            {
                return c;
            }

            for (var i = VisualTreeHelper.GetChildrenCount(node) - 1; i >= 0; i--)
            {
                stack.Push(VisualTreeHelper.GetChild(node, i));
            }
        }

        return null;
    }

    private static void ReleaseFocusable(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is ComboBox combo && e.NewValue is false && !combo.IsDropDownOpen)
        {
            combo.IsKeyboardFocusWithinChanged -= ReleaseFocusable;
            combo.Focusable = false;
        }
    }

    /// <summary>Список единиц под фокусом в этой таблице (null – фокус не на нём).</summary>
    private static ComboBox? FocusedChooser(DataGrid grid)
        => FindParent<ComboBox>(Keyboard.FocusedElement as DependencyObject) is { IsEditable: false } combo
           && combo.DataContext is FieldEntry or IFieldRow
           && FindParent<DataGrid>(combo) == grid
            ? combo
            : null;

    private static void OnBeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        if (sender is DataGrid grid && !IsEditable(grid, e.Row?.Item, e.Column))
        {
            e.Cancel = true;
        }
    }

    // ==================== Правка с первого щелчка ====================

    private static void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGrid grid)
        {
            return;
        }

        // Щелчок по кнопке внутри ячейки (календарь у поля-даты) — не повод открывать
        // правку: иначе шаблон ячейки подменяется редактором прямо во время нажатия, и
        // календарь не успевает раскрыться. Значение он вставит сам.
        if (FindParent<System.Windows.Controls.Primitives.ButtonBase>(e.OriginalSource as DependencyObject) is not null
            || FindParent<DatePicker>(e.OriginalSource as DependencyObject) is not null
            || FindParent<ComboBox>(e.OriginalSource as DependencyObject) is not null)
        {
            Trace($"щелчок по кнопке в ячейке ({e.OriginalSource?.GetType().Name}) – правку не открываем");
            return;
        }

        var cell = FindParent<DataGridCell>(e.OriginalSource as DependencyObject);
        if (cell is not { IsEditing: false } || !IsEditable(grid, cell.DataContext, cell.Column))
        {
            return;
        }

        // Таблица могла открыть правку сама (щелчок по уже текущей ячейке) — тогда
        // вмешиваться нельзя, иначе закроем только что открытое.
        if (grid.CurrentCell.Item == cell.DataContext
            && ReferenceEquals(grid.CurrentCell.Column, cell.Column)
            && grid.IsKeyboardFocusWithin)
        {
            return;
        }

        BeginEditAt(grid, cell.DataContext, cell.Column);
    }

    // ==================== Enter — к следующему значению ====================

    /// <summary>
    /// Идёт переход к следующему значению. Открытие правки отложено (иначе таблица не
    /// успевает построить ячейку), и пока оно не случилось, СЛЕДУЮЩИЕ нажатия Enter
    /// игнорируются.
    ///
    /// Без этого при быстром наборе нажатия обгоняли переходы: очередь ещё не дошла до
    /// нужной ячейки, а Enter уже считал, что значения кончились, — и уходил на кнопку.
    /// Отсюда «на четвёртом нажатии происходит добавление».
    /// </summary>
    private static bool _moving;

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not DataGrid grid)
        {
            return;
        }

        // ТОЛЬКО ЧТЕНИЕ (форма-выбор в «Добавить»): редактируемых ячеек нет, поэтому
        // перехватывать клавиши незачем. Если перехватывать — стрелки ↑/↓ гасились (искали
        // следующую редактируемую ячейку, не находили) и по форме нельзя было ходить.
        // Отдаём клавиши таблице: ↑/↓ листают поля сами, ←/→ и Enter ловит окно-хозяин.
        if (grid.IsReadOnly)
        {
            return;
        }

        // Ctrl+Tab — переключение ЯРЛЫКОВ окна (Ctrl+Shift+Tab — назад). Обрабатываем сами:
        // иначе таблица съедает Tab как переход по полю, и стандартный TabControl его не
        // видит. Прочие сочетания с Ctrl не трогаем (копирование и пр. — штатно).
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            if (e.Key == Key.Tab)
            {
                var back = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
                if (SwitchTab(grid, forward: !back))
                {
                    e.Handled = true;
                }
            }

            return;
        }

        // ЕДИНЫЙ ПОРЯДОК ДВИЖЕНИЯ. Enter, Tab и стрелка вниз ведут к следующему значению,
        // Shift+Tab и стрелка вверх — к предыдущему. Порядок один и тот же, и границы
        // таблиц он переходит: с последнего значения верхней таблицы попадаешь в нижнюю,
        // с первого значения нижней — обратно в верхнюю.
        //
        // Прежде так работал только Enter, а Tab шёл своим путём (по остановкам разметки)
        // и потому вёл себя для пользователя непредсказуемо.
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

        // СПИСОК ЕДИНИЦ ПОД ФОКУСОМ (пробно, 09.10.2026): раскрытый ведёт себя сам (стрелки, Enter, Esc), закрытый раскрывает
        // пробел (F4 и Alt+↓ – штатно у списка).
        var chooser = FocusedChooser(grid);
        if (chooser is not null)
        {
            if (chooser.IsDropDownOpen)
            {
                return;
            }

            if (e.Key == Key.Space)
            {
                chooser.IsDropDownOpen = true;
                e.Handled = true;
                return;
            }
        }

        // ПОЛЯ СТОЛБЦАМИ – СТРЕЛКИ ПО СЕТКЕ (решение пользователя, 18.10.2026).
        if (!shift && e.Key is Key.Down or Key.Up or Key.Left or Key.Right && IsColumnar(grid))
        {
            if (_moving)
            {
                e.Handled = true;
                return;
            }

            if (GridArrow(grid, e.Key, chooser))
            {
                e.Handled = true;
                return;
            }

            if (e.Key is Key.Left or Key.Right)
            {
                return;   // курсор не на краю текста либо в строке дальше править нечего – стрелка остаётся полю
            }
        }

        // Shift обращает движение и у Enter — раз он обращает его у Tab.
        var forward = (e.Key is Key.Enter && !shift) || e.Key == Key.Down
                      || (e.Key == Key.Tab && !shift);

        var backward = e.Key == Key.Up || (e.Key == Key.Tab && shift)
                       || (e.Key == Key.Enter && shift);

        if (!forward && !backward)
        {
            return;
        }

        // Enter в такой таблице ВСЕГДА наш: дальше по цепочке его получила бы сама
        // таблица, а у неё своё поведение — зафиксировать правку и перейти на строку
        // ниже, снова открыв её. По логу это и видно: та же ячейка открывалась дважды,
        // а наш переход происходил лишь с третьего нажатия.
        e.Handled = true;

        if (_moving)
        {
            Trace("нажатие Enter отброшено: предыдущий переход ещё не завершён");
            return;
        }

        // Зафиксировать значение из ФОКУСНОГО редактора в источник ДО перехода. Комбо словаря
        // (быстрый ввод) показывается прямо в строке, минуя правку ячейки, поэтому CommitEdit
        // ниже его не фиксирует, и новое значение записалось бы лишь при потере фокуса — уже
        // ПОСЛЕ выбора следующего поля. Из-за этого «Добавить» иногда перескакивал через
        // свойства (по устаревшей доступности они числились нередактируемыми). Толкаем привязку
        // заранее — тогда реакция на смену «Названия» успевает открыть свойства до перехода.
        CommitFocusedEditor();

        // Правку текущей ячейки фиксируем, иначе следующая откроется до записи значения.
        grid.CommitEdit(DataGridEditingUnit.Cell, true);

        // «РАБОТА ВЫПОЛНЕНА»: число и список единиц времени – две остановки одной ячейки (09.10.2026).
        if (FieldOf(grid.CurrentCell.Item, grid.CurrentCell.Column) is { HasTimeUnits: true } labour
            && grid.CurrentCell.Item is { } labourItem && grid.CurrentCell.Column is { } labourColumn)
        {
            if (forward && chooser is null)
            {
                FocusChooser(grid, labourItem, labourColumn);
                return;
            }

            if (backward && chooser is not null && !labour.IsReadOnly)
            {
                BeginEditAt(grid, labourItem, labourColumn);
                return;
            }
        }

        if (backward)
        {
            if (PrevEditable(grid, grid.CurrentCell) is { } back)
            {
                BeginEditAt(grid, back.Item, back.Column);
                return;
            }

            // Значений выше нет — уходим в предыдущую таблицу окна.
            if (MoveToPrevGrid(grid))
            {
                return;
            }

            // ВЫШЕ НИЧЕГО НЕТ: остаёмся на месте и ВОЗВРАЩАЕМ ПРАВКУ. Мы её только что
            // закрыли (значение фиксируется перед переходом), и без этого верхняя ячейка
            // оказывалась нередактируемой — приходилось уходить вниз и возвращаться.
            Trace("движение назад: выше ничего нет – остаёмся в ячейке");
            BeginEditAt(grid, grid.CurrentCell.Item, grid.CurrentCell.Column);
            return;
        }

        var next = NextEditable(grid, grid.CurrentCell);
        if (next is { } cell)
        {
            BeginEditAt(grid, cell.Item, cell.Column);
            return;
        }

        Trace("движение вперёд: значений в таблице больше нет");

        // Значения кончились. Если у окна есть следующий ярлык — ввод продолжается там,
        // и только с последнего ярлыка уходим на кнопку подтверждения.
        grid.CommitEdit(DataGridEditingUnit.Row, true);

        // Сначала — СЛЕДУЮЩАЯ ТАБЛИЦА этого же окна, если она есть: в окне их бывает две
        // (записи сверху, свойства операции снизу), и Enter должен пройти обе, прежде чем
        // уйти на кнопку.
        if (MoveToNextGrid(grid))
        {
            Trace("движение вперёд: перешли в следующую таблицу окна");
            return;
        }

        if (MoveToNextTab(grid))
        {
            Trace("движение вперёд: перешли на следующий ярлык");
            return;
        }

        var ok = GetOkButton(grid);
        if (ok is not null)
        {
            Trace("движение вперёд: уходим на кнопку подтверждения");
            ok.Focus();
            return;
        }

        // Кнопки нет — остаёмся в ячейке и возвращаем правку (см. движение назад).
        BeginEditAt(grid, grid.CurrentCell.Item, grid.CurrentCell.Column);
    }

    /// <summary>
    /// Перейти на следующий ярлык окна и встать на первое редактируемое значение в нём.
    /// Возвращает false, если ярлыков нет или текущий последний.
    ///
    /// Скрытые ярлыки пропускаются: в части окон одна сторона может отсутствовать
    /// («Станет» в удалении, пустая сторона обмена), и вставать там не на что.
    /// </summary>
    /// <summary>
    /// Перейти в следующую таблицу окна, где есть что править. Таблицы берутся в порядке
    /// разметки в пределах окна (см. ScopeOf), поэтому «сверху вниз» получается само.
    /// </summary>
    /// <summary>
    /// Записать значение из редактора, где сейчас фокус, в источник привязки — НЕ дожидаясь
    /// потери фокуса. Нужно перед переходом к следующему полю: редактируемый ComboBox словаря
    /// держит значение в своём Text (внутреннее текстовое поле — часть его шаблона), а обычная
    /// правка — в Text текстового поля. Без этого их значение фиксировалось бы только при уходе
    /// фокуса, уже после выбора следующего поля.
    /// </summary>
    private static void CommitFocusedEditor()
    {
        if (Keyboard.FocusedElement is not DependencyObject node)
        {
            return;
        }

        // Сначала ищем ComboBox-предок (у него в шаблоне свой TextBox — по нему нельзя судить).
        // Идём по ВИЗУАЛЬНОМУ дереву (as Visual): GetParent требует Visual, иначе бросает.
        for (var cur = node as System.Windows.Media.Visual; cur is not null;
             cur = VisualTreeHelper.GetParent(cur) as System.Windows.Media.Visual)
        {
            if (cur is System.Windows.Controls.ComboBox combo)
            {
                combo.GetBindingExpression(System.Windows.Controls.ComboBox.TextProperty)?.UpdateSource();
                return;
            }
        }

        if (node is System.Windows.Controls.TextBox tb)
        {
            tb.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty)?.UpdateSource();
        }
    }

    private static bool MoveToNextGrid(DataGrid grid)
    {
        var grids = new List<DataGrid>();
        CollectGrids(ScopeOf(grid), grids);

        var i = grids.IndexOf(grid);
        if (i < 0)
        {
            return false;
        }

        for (var k = i + 1; k < grids.Count; k++)
        {
            var next = grids[k];
            if (!next.IsVisible || next.Items.Count == 0)
            {
                continue;
            }

            if (NextEditable(next, default) is not { } cell)
            {
                continue;
            }

            next.Focus();
            BeginEditAt(next, cell.Item, cell.Column);
            return true;
        }

        return false;
    }

    /// <summary>Таблицы окна с подключённым механизмом — в порядке разметки.</summary>
    private static void CollectGrids(DependencyObject node, List<DataGrid> into)
    {
        if (node is DataGrid g && GetEnabled(g))
        {
            into.Add(g);
        }

        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
        {
            CollectGrids(VisualTreeHelper.GetChild(node, i), into);
        }
    }

    /// <summary>
    /// Переключить ЯРЛЫК окна по кругу (Ctrl+Tab вперёд, Ctrl+Shift+Tab назад) и встать на
    /// первое редактируемое значение нового ярлыка. Скрытые ярлыки пропускаются.
    /// </summary>
    private static bool SwitchTab(DataGrid grid, bool forward)
    {
        var tabs = FindParent<TabControl>(grid);
        if (tabs is null || tabs.Items.Count < 2)
        {
            return false;
        }

        var count = tabs.Items.Count;
        for (var step = 1; step <= count; step++)
        {
            var i = ((tabs.SelectedIndex + (forward ? step : -step)) % count + count) % count;
            if (tabs.ItemContainerGenerator.ContainerFromIndex(i) is TabItem { Visibility: Visibility.Visible })
            {
                tabs.SelectedIndex = i;

                // Содержимое ярлыка строится только после переключения — ставим курсор
                // на первое редактируемое значение следующим тактом.
                grid.Dispatcher.BeginInvoke(new Action(() => FocusFirstValue(tabs)),
                    DispatcherPriority.Loaded);
                return true;
            }
        }

        return false;
    }

    private static bool MoveToNextTab(DataGrid grid)
    {
        var tabs = FindParent<TabControl>(grid);
        if (tabs is null)
        {
            return false;
        }

        for (var i = tabs.SelectedIndex + 1; i < tabs.Items.Count; i++)
        {
            if (tabs.ItemContainerGenerator.ContainerFromIndex(i) is TabItem { Visibility: Visibility.Visible })
            {
                tabs.SelectedIndex = i;

                // Содержимое ярлыка строится только после переключения — ставим курсор
                // следующим тактом.
                //
                // ЧЕРЕЗ FocusFirstValue, А НЕ «ПЕРВАЯ НАЙДЕННАЯ ТАБЛИЦА». Прежде брался первый
                // DataGrid в порядке разметки — а у ярлыка их два, таблица и форма, и видна
                // всегда одна. Стои́т первой скрытая — курсор уходил в невидимое, и ярлык
                // открывался «мёртвым». FocusFirstValue перебирает ТОЛЬКО видимые (тем же
                // порядком, что и переключение ярлыков вручную, см. SwitchTab).
                grid.Dispatcher.BeginInvoke(new Action(() => FocusFirstValue(tabs)),
                    DispatcherPriority.Loaded);

                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Следующая редактируемая ячейка после указанной: сначала вправо по столбцам,
    /// затем на следующую строку. null — редактируемых больше нет.
    /// </summary>
    // ==================== Поля столбцами: стрелки по сетке ====================

    /// <summary>
    /// ПОЛЯ РАСПОЛОЖЕНЫ СТОЛБЦАМИ (решение пользователя, 18.10.2026): строка таблицы – запись (объект, название), поля – её столбцы
    /// (таблица ввода «Добавить», окно цены, «Было/Станет»…). У формы «Поле/Значение» строка – само поле: там ↓/↑ – к следующему
    /// значению, как прежде.
    /// </summary>
    private static bool IsColumnar(DataGrid grid) => grid.CurrentCell.Item is { } item and not FieldEntry && FieldOf(item, grid.CurrentCell.Column) is not null;

    /// <summary>
    /// СТРЕЛКИ ПО СЕТКЕ: ↓/↑ – ближайшее редактируемое значение в том же столбце ниже/выше (ниже нет – следующая таблица окна,
    /// ярлык, кнопка подтверждения, как у Enter; выше нет – предыдущая таблица); ←/→ – соседнее в той же строке, в том числе список
    /// единиц в ячейке числа («Работа выполнена», «Цена»). В тексте ←/→ уходят из поля, только когда курсор на краю (или выделено
    /// всё), иначе двигают курсор в тексте. Возвращает true, если клавиша обработана.
    /// </summary>
    private static bool GridArrow(DataGrid grid, Key key, ComboBox? chooser)
    {
        var item = grid.CurrentCell.Item;
        var column = grid.CurrentCell.Column;
        if (item is null || column is null)
        {
            return false;
        }

        if (key is Key.Left or Key.Right)
        {
            if (chooser is null && !AtTextEdge(key == Key.Left))
            {
                return false;
            }

            var labour = FieldOf(item, column) is { HasTimeUnits: true } f ? f : null;
            if (key == Key.Right && labour is not null && chooser is null)
            {
                CommitFocusedEditor();
                grid.CommitEdit(DataGridEditingUnit.Cell, true);
                FocusChooser(grid, item, column);
                return true;
            }

            if (key == Key.Left && labour is { IsReadOnly: false } && chooser is not null)
            {
                BeginEditAt(grid, item, column);
                return true;
            }

            var columns = grid.Columns.OrderBy(c => c.DisplayIndex).ToList();
            var at = columns.IndexOf(column);
            var step = key == Key.Right ? 1 : -1;
            for (var c = at + step; c >= 0 && c < columns.Count; c += step)
            {
                if (IsStop(grid, item, columns[c]))
                {
                    CommitFocusedEditor();
                    grid.CommitEdit(DataGridEditingUnit.Cell, true);
                    GoTo(grid, item, columns[c], toChooserOfLabour: key == Key.Left);
                    return true;
                }
            }

            return false;
        }

        CommitFocusedEditor();
        grid.CommitEdit(DataGridEditingUnit.Cell, true);

        var items = grid.Items.Cast<object>().ToList();
        var row = items.IndexOf(item);
        var down = key == Key.Down;
        for (var r = row + (down ? 1 : -1); r >= 0 && r < items.Count; r += down ? 1 : -1)
        {
            if (IsStop(grid, items[r], column))
            {
                GoTo(grid, items[r], column, toChooserOfLabour: false);
                return true;
            }
        }

        if (down)
        {
            grid.CommitEdit(DataGridEditingUnit.Row, true);
            if (MoveToNextGrid(grid) || MoveToNextTab(grid))
            {
                return true;
            }

            if (GetOkButton(grid) is { } ok)
            {
                ok.Focus();
                return true;
            }
        }
        else if (MoveToPrevGrid(grid))
        {
            return true;
        }

        // Дальше некуда – остаёмся на месте (правка закрыта фиксацией – вернуть её).
        GoTo(grid, item, column, toChooserOfLabour: chooser is not null);
        return true;
    }

    /// <summary>Встать на значение: поле ввода – правка, список – фокус на нём; у числа со списком единиц – на список, если просят.</summary>
    private static void GoTo(DataGrid grid, object item, DataGridColumn column, bool toChooserOfLabour)
    {
        if (IsKeyChooser(grid, item, column)
            || (toChooserOfLabour && FieldOf(item, column) is { HasTimeUnits: true }))
        {
            FocusChooser(grid, item, column);
            return;
        }

        BeginEditAt(grid, item, column);
    }

    /// <summary>Курсор поля ввода на краю текста (или выделено всё, или фокус не в тексте): стрелка может уйти из поля.</summary>
    private static bool AtTextEdge(bool left)
    {
        if (Keyboard.FocusedElement is not System.Windows.Controls.TextBox box)
        {
            return true;
        }

        var length = box.Text?.Length ?? 0;
        if (box.SelectionLength > 0)
        {
            return box.SelectionLength >= length;
        }

        return left ? box.CaretIndex == 0 : box.CaretIndex >= length;
    }

    private static DataGridCellInfo? NextEditable(DataGrid grid, DataGridCellInfo from)
    {
        var items = grid.Items.Cast<object>().ToList();
        var columns = grid.Columns.OrderBy(c => c.DisplayIndex).ToList();
        if (items.Count == 0 || columns.Count == 0)
        {
            return null;
        }

        var rowIndex = from.Item is null ? 0 : Math.Max(0, items.IndexOf(from.Item));
        var colIndex = from.Column is null ? -1 : columns.IndexOf(from.Column);

        for (var r = rowIndex; r < items.Count; r++)
        {
            var start = r == rowIndex ? colIndex + 1 : 0;
            for (var c = start; c < columns.Count; c++)
            {
                if (IsStop(grid, items[r], columns[c]))
                {
                    return new DataGridCellInfo(items[r], columns[c]);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Встать на ПОСЛЕДНЕЕ редактируемое значение окна и открыть правку. Нужно кнопкам:
    /// стрелка вверх с «Назад» или «Добавить» должна возвращать в таблицу, к последнему
    /// значению, а не на заголовок столбца по дороге.
    /// </summary>
    public static bool FocusLastValue(DependencyObject anyElementOfWindow)
    {
        var grids = new List<DataGrid>();
        CollectGrids(ScopeOfElement(anyElementOfWindow), grids);

        for (var i = grids.Count - 1; i >= 0; i--)
        {
            var grid = grids[i];
            if (!grid.IsVisible || grid.Items.Count == 0)
            {
                continue;
            }

            if (PrevEditable(grid, default) is not { } cell)
            {
                continue;
            }

            grid.Focus();
            BeginEditAt(grid, cell.Item, cell.Column);
            return true;
        }

        return false;
    }

    /// <summary>
    /// ОБЩИЙ МЕХАНИЗМ ВОЗВРАТА НА ОШИБКУ. После неудачной записи (проверка нашла ошибку и
    /// пометила поле <see cref="FieldEntry.Invalid"/>) вернуть курсор на это поле и выделить
    /// значение. Работает для всех окон: ищет во всех таблицах окна ячейку, за которой стоит
    /// помеченное поле (строка-поле <see cref="FieldEntry"/> или строка <see cref="IFieldRow"/>),
    /// при необходимости переключает ярлык, где эта ячейка находится, и открывает правку.
    /// Возвращает true, если ошибочное поле найдено и на него поставлен курсор.
    /// </summary>
    /// <summary>
    /// ДОВЕСТИ ДО КОНЦА ПРАВКУ ВО ВСЕХ ТАБЛИЦАХ ОКНА. Нужно перед тем, как менять СОСТАВ строк
    /// таблицы (появление и исчезновение строки «Рв» по Shift+Ctrl+W): таблица, у которой
    /// открыт редактор, менять состав строк не даёт — WPF обрывает такую правку исключением,
    /// да и набранное в ячейке пропало бы (числовые поля привязаны по уходу с поля).
    ///
    /// Одной ячейкой под курсором не обойтись: правка могла остаться открытой и в соседней
    /// таблице того же окна — ровно так и делают обработчики кнопки «ОК», перебирая свои
    /// таблицы поимённо.
    /// </summary>
    public static void CommitAllEdits(DependencyObject? anyElementOfWindow)
    {
        if (anyElementOfWindow is null)
        {
            return;
        }

        var grids = new List<DataGrid>();
        CollectGrids(ScopeOfElement(anyElementOfWindow), grids);
        foreach (var grid in grids)
        {
            grid.CommitEdit(DataGridEditingUnit.Row, true);
        }
    }

    /// <summary>Фиксация перед сменой варианта действия без обхода строк и ячеек окна.</summary>
    internal static void CommitChoiceEdits(DependencyObject scope)
    {
        // Все таблицы EditFlow уже зарегистрированы. Снимок нужен на случай перестройки
        // окна из обработчика фиксации; одну таблицу фиксируем один раз даже после повторного Enabled.
        var seen = new HashSet<DataGrid>();
        foreach (var reference in Grids.ToArray())
            if (reference.TryGetTarget(out var grid) && GetEnabled(grid) && seen.Add(grid)
                && (ReferenceEquals(grid, scope) || grid.IsDescendantOf(scope)))
                grid.CommitEdit(DataGridEditingUnit.Row, true);
    }

    public static bool FocusInvalid(DependencyObject anyElementOfWindow)
    {
        var grids = new List<DataGrid>();
        CollectGrids(ScopeOfElement(anyElementOfWindow), grids);

        // Сначала — ВИДИМЫЕ таблицы (в окне у ярлыка две таблицы: таблица и форма, видна одна;
        // курсор нужен именно в видимой, иначе он «уходит на строку» в скрытой копии). Если в
        // видимых не нашлось — ищем в скрытых (например, на другом ярлыке) и переключаем ярлык.
        // Окна, спрятанные под другим встроенным окном (OverlayStack, 20.10.2026), не трогаем: ошибка – в показанном окне.
        return TryFocusInvalidIn(grids.Where(g => g.IsVisible))
               || TryFocusInvalidIn(grids.Where(g => !g.IsVisible && !OverlayStack.IsCovered(g)));
    }

    private static bool TryFocusInvalidIn(IEnumerable<DataGrid> grids)
    {
        foreach (var grid in grids)
        {
            var items = grid.Items.Cast<object>().ToList();
            var columns = grid.Columns.OrderBy(c => c.DisplayIndex).ToList();
            foreach (var item in items)
            {
                foreach (var col in columns)
                {
                    // Нужна именно РЕДАКТИРУЕМАЯ ячейка ошибочного поля (в форме «Поле/Значение»
                    // одно и то же поле стоит за столбцом-подписью и столбцом-значением —
                    // курсор нужен на значении).
                    if (FieldOf(item, col) is not { Invalid: true } || !IsEditable(grid, item, col))
                    {
                        continue;
                    }

                    // Ячейка может быть на другом ярлыке — сначала показать его.
                    SelectContainingTab(grid);

                    // Прокрутить к строке, чтобы её контейнер построился (при виртуализации
                    // невидимые строки не созданы, и правка открылась бы «на строке», а не в
                    // ячейке). Открываем правку следующим тактом (Background — после раскладки),
                    // когда ячейка уже существует.
                    grid.ScrollIntoView(item);
                    grid.Dispatcher.BeginInvoke(new Action(() => BeginEditAt(grid, item, col)),
                        DispatcherPriority.Background);
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Показать ярлык (TabItem), внутри которого лежит таблица, если он не выбран.</summary>
    private static void SelectContainingTab(DataGrid grid)
    {
        var tabItem = FindParent<TabItem>(grid);
        if (tabItem is null)
        {
            return;
        }

        var tabs = FindParent<TabControl>(tabItem);
        if (tabs is not null && !ReferenceEquals(tabs.SelectedItem, tabItem))
        {
            tabItem.IsSelected = true;
        }
    }

    /// <summary>Встать на ПЕРВОЕ редактируемое значение окна и открыть правку.</summary>
    public static bool FocusFirstValue(DependencyObject anyElementOfWindow)
    {
        var grids = new List<DataGrid>();
        CollectGrids(ScopeOfElement(anyElementOfWindow), grids);

        foreach (var grid in grids)
        {
            if (!grid.IsVisible || grid.Items.Count == 0)
            {
                continue;
            }

            if (NextEditable(grid, default) is not { } cell)
            {
                continue;
            }

            grid.Focus();
            BeginEditAt(grid, cell.Item, cell.Column);
            return true;
        }

        return false;
    }

    /// <summary>Окно (верхний UserControl) для любого элемента, не только таблицы.</summary>
    private static DependencyObject ScopeOfElement(DependencyObject node)
    {
        var scope = node;
        while (VisualTreeHelper.GetParent(node) is { } parent)
        {
            node = parent;
            if (node is UserControl)
            {
                scope = node;
            }
        }

        return scope;
    }

    /// <summary>
    /// Предыдущее редактируемое значение — зеркало <c>NextEditable</c>. Нужно для
    /// движения назад: стрелка вверх и Shift+Tab.
    /// </summary>
    private static DataGridCellInfo? PrevEditable(DataGrid grid, DataGridCellInfo from)
    {
        var items = grid.Items.Cast<object>().ToList();
        var columns = grid.Columns.OrderBy(c => c.DisplayIndex).ToList();
        if (items.Count == 0 || columns.Count == 0)
        {
            return null;
        }

        var rowIndex = from.Item is null ? items.Count - 1 : Math.Max(0, items.IndexOf(from.Item));
        var colIndex = from.Column is null ? columns.Count : columns.IndexOf(from.Column);

        for (var r = rowIndex; r >= 0; r--)
        {
            var start = r == rowIndex ? colIndex - 1 : columns.Count - 1;
            for (var c = start; c >= 0; c--)
            {
                if (IsStop(grid, items[r], columns[c]))
                {
                    return new DataGridCellInfo(items[r], columns[c]);
                }
            }
        }

        return null;
    }

    /// <summary>Области окон, где стрелка вверх с кнопок уже подключена (см. <see cref="HookButtonsUp"/>).</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UIElement, object> ButtonsUpHooked = new();

    /// <summary>
    /// СТРЕЛКА ВВЕРХ С КНОПКИ ОКНА – НА ПОСЛЕДНЕЕ ПРАВИМОЕ ЗНАЧЕНИЕ (ошибка пользователя, 17.10.2026): Enter с последнего значения уводит на
    /// кнопку подтверждения, а обратно стрелка вверх шла штатной навигацией WPF – к ближайшему элементу выше, то есть к подписи поля
    /// («Работа выполнена») в столбце «Поле», где править нечего. Теперь с любой кнопки окна вне таблиц («Назад», «Изменить» и т. п.)
    /// стрелка вверх открывает последнее редактируемое значение последней видимой таблицы окна.
    /// </summary>
    private static void HookButtonsUp(DataGrid grid)
    {
        if (ScopeOf(grid) is not UIElement scope || ButtonsUpHooked.TryGetValue(scope, out _))
        {
            return;
        }

        ButtonsUpHooked.Add(scope, new object());
        scope.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler((_, e) =>
        {
            if (e.Key != Key.Up || Keyboard.Modifiers != ModifierKeys.None
                || e.OriginalSource is not System.Windows.Controls.Primitives.ButtonBase button
                || FindParent<DataGrid>(button) is not null || FindParent<ComboBox>(button) is not null)
            {
                return;
            }

            var grids = new List<DataGrid>();
            CollectGrids(scope, grids);
            for (var k = grids.Count - 1; k >= 0; k--)
            {
                var g = grids[k];
                if (!g.IsVisible || g.Items.Count == 0 || PrevEditable(g, default) is not { } cell)
                {
                    continue;
                }

                Trace($"стрелка вверх с кнопки «{button.Content}» – в таблицу {g.Name}");
                e.Handled = true;
                g.Focus();
                BeginEditAt(g, cell.Item, cell.Column);
                return;
            }
        }), handledEventsToo: false);
    }

    /// <summary>
    /// Перейти в ПРЕДЫДУЩУЮ таблицу окна — на её последнее значение. Зеркало
    /// <c>MoveToNextGrid</c>: из нижней таблицы возвращаемся в верхнюю.
    /// </summary>
    private static bool MoveToPrevGrid(DataGrid grid)
    {
        var grids = new List<DataGrid>();
        CollectGrids(ScopeOf(grid), grids);

        var i = grids.IndexOf(grid);
        if (i < 0)
        {
            return false;
        }

        for (var k = i - 1; k >= 0; k--)
        {
            var prev = grids[k];
            if (!prev.IsVisible || prev.Items.Count == 0)
            {
                continue;
            }

            if (PrevEditable(prev, default) is not { } cell)
            {
                continue;
            }

            prev.Focus();
            BeginEditAt(prev, cell.Item, cell.Column);
            return true;
        }

        return false;
    }

    /// <summary>Первое редактируемое значение таблицы — на него встаёт курсор при открытии.</summary>
    private static void FocusFirstEditable(DataGrid grid)
    {
        var first = NextEditable(grid, default);
        if (first is not { } cell)
        {
            return;
        }

        // При открытии окна фокус ещё вне таблицы — переводим его сюда ДО открытия
        // правки. Внутри Open фокус трогать уже нельзя, он сбил бы текущую ячейку.
        grid.Focus();
        BeginEditAt(grid, cell.Item, cell.Column);
    }

    // ==================== Общая часть: открыть ячейку и встать в неё ====================

    /// <summary>
    /// ОБЩЕЕ ПРАВИЛО (решение пользователя): после сообщения об ошибке курсор встаёт на
    /// ошибочное значение, ячейка открыта на правку, значение выделено. Окна зовут это по
    /// просьбе своей модели (см. ManualExchangeViewModel.FocusRequested): модель знает, какое
    /// поле неладно, окно — в какой таблице оно показано. Сама механика — та же, что у
    /// перехода по Enter (BeginEditAt): текущая ячейка → фокус → BeginEdit, выделение всего
    /// текста ставит PreparingCellForEdit.
    /// </summary>
    public static void FocusCell(DataGrid grid, object? item, DataGridColumn? column)
        => BeginEditAt(grid, item, column);

    /// <summary>
    /// Сделать ячейку текущей, открыть правку и поставить курсор в редактор, выделив
    /// значение целиком. Двумя тактами: редактор появляется только после BeginEdit,
    /// раньше фокусировать нечего — из-за этого прежде и требовался второй щелчок.
    /// </summary>
    private static void BeginEditAt(DataGrid grid, object? item, DataGridColumn? column)
    {
        if (item is null || column is null)
        {
            return;
        }

        // Список единиц – не правка ячейки, а фокус на списке (пробно, 09.10.2026).
        if (!IsEditable(grid, item, column) && IsKeyChooser(grid, item, column))
        {
            FocusChooser(grid, item, column);
            return;
        }

        // На время перехода нажатия Enter не принимаются: пока правка не открылась,
        // следующее нажатие ушло бы «мимо» — см. _moving.
        _moving = true;
        try
        {
            Open(grid, item, column, retry: true);
        }
        finally
        {
            // Запасной сброс: если правка почему-то не откроется (ячейка нередактируема,
            // строка не построилась), окно не должно перестать принимать Enter навсегда.
            grid.Dispatcher.BeginInvoke(new System.Action(() => _moving = false),
                DispatcherPriority.ApplicationIdle);
        }
    }

    /// <summary>
    /// Открыть правку в ячейке.
    ///
    /// Последовательность взята у кода, который в «Сплавить» работал годами
    /// (`MergeOperationView.FocusField`): текущая ячейка → ScrollIntoView →
    /// **grid.Focus()** → BeginEdit, и всё это ОДНИМ куском, синхронно. Отложить можно
    /// только вход в неё целиком — разбивать последовательность нельзя, промежуточный
    /// такт сбрасывает текущую ячейку.
    ///
    /// Если после BeginEdit ячейка всё равно не в правке, ИМИТИРУЕМ ЩЕЛЧОК по ней:
    /// таблица открывает правку по своему обработчику мыши, и этот путь надёжнее
    /// программного. Приём подсказан по опыту прошлой сессии, где им же и вылечили.
    ///
    /// ЧЕГО ДЕЛАТЬ НЕЛЬЗЯ: звать cell.Focus() перед BeginEdit (сбрасывает текущую
    /// ячейку) и UpdateLayout (может прийтись на проход разметки — исключение).
    /// </summary>
    private static void Open(DataGrid grid, object item, DataGridColumn column, bool retry)
    {
        grid.Dispatcher.BeginInvoke(new Action(() =>
        {
            // Ячейка уже правится — не трогаем её. Иначе выходит то, что и наблюдалось:
            // правка открывается и тут же закрывается. Виноват был перевод фокуса на
            // таблицу: пока правка идёт, фокус стоит на редакторе, а grid.Focus()
            // уводит его — таблица считает ввод завершённым и закрывает ячейку.
            var open = CellFor(grid, item, column);
            if (open is { IsEditing: true })
            {
                var live = FindChild<TextBox>(open);
                live?.Focus();
                live?.SelectAll();
                return;
            }

            grid.SelectedItem = item;
            grid.CurrentCell = new DataGridCellInfo(item, column);
            grid.ScrollIntoView(item);

            // Фокус переводим ТОЛЬКО если его в таблице нет: BeginEdit без фокуса не
            // работает, а с фокусом внутри — перевод сбивает уже открытую правку.
            if (!grid.IsKeyboardFocusWithin)
            {
                grid.Focus();
            }

            var started = grid.BeginEdit();

            // Курсор в редактор поставит PreparingCellForEdit — там он приходит готовым.
            // Здесь остаётся только запасной путь: если правка не открылась, пробуем ещё
            // раз тактом позже, а затем имитируем щелчок по ячейке — таблица открывает
            // правку своим обработчиком мыши, и этот путь надёжнее программного.
            if (started)
            {
                return;
            }

            grid.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (retry)
                {
                    Open(grid, item, column, retry: false);
                    return;
                }

                var cell = CellFor(grid, item, column);
                Trace($"запасной путь: ячейка {(cell is null ? "не создана" : cell.IsEditing ? "в правке" : "НЕ в правке")}");

                if (cell is { IsEditing: false })
                {
                    SimulateClick(cell);
                    Trace($"после щелчка: {(cell.IsEditing ? "в правке" : "всё ещё НЕ в правке")}");
                }
            }), DispatcherPriority.Input);
        }), DispatcherPriority.Background);
    }

    /// <summary>
    /// Имитация щелчка по ячейке: таблица открывает правку своим обработчиком мыши.
    /// Запасной путь, когда программный BeginEdit не сработал.
    /// </summary>
    private static void SimulateClick(DataGridCell cell)
    {
        var down = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonDownEvent,
            Source = cell
        };
        cell.RaiseEvent(down);

        var up = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonUpEvent,
            Source = cell
        };
        cell.RaiseEvent(up);
    }

    private static DataGridCell? CellFor(DataGrid grid, object item, DataGridColumn column)
    {
        if (grid.ItemContainerGenerator.ContainerFromItem(item) is not DataGridRow row)
        {
            return null;
        }

        var presenter = FindChild<DataGridCellsPresenter>(row);
        return presenter?.ItemContainerGenerator.ContainerFromItem(column) as DataGridCell;
    }

    // ==================== Обход визуального дерева ====================

    private static T? FindParent<T>(DependencyObject? source) where T : DependencyObject
    {
        while (source is not null and not T)
        {
            source = VisualTreeHelper.GetParent(source);
        }

        return source as T;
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

            var deeper = FindChild<T>(child);
            if (deeper is not null)
            {
                return deeper;
            }
        }

        return null;
    }
}
