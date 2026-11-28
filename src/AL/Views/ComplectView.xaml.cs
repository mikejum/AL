using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AL.Data;
using AL.ViewModels;

namespace AL.Views;

/// <summary>Окно «Вложенность»: иерархия предков таблицей, с переходом по уровням.</summary>
public partial class ComplectView : UserControl
{
    public ComplectView()
    {
        InitializeComponent();

        // Запас под вертикальную полосу дерева — по системной ширине. В разметке этого не
        // задать: {x:Static} отдаёт число, а столбцу нужна GridLength (см. ColScrollPad).
        ColScrollPad.Width = new System.Windows.GridLength(
            System.Windows.SystemParameters.VerticalScrollBarWidth);

        // ПРАВОЕ МЕНЮ УЗЛА ДЕРЕВА – дубль перетаскивания на пункты левого меню (решение
        // пользователя, 25.09.2026), как у строк в таблицах; только в смотровом окне (в окошке
        // выбора «Разобрать» узел тащат вниз, а не в меню – там переноса нет и меню не будет).
        RowDropMenu.SelectNodeOnRightClick(Tree);
        RowDropMenu.Attach(Tree, TreeNodeData);

        // Ширины столбцов дерева переживают закрытие окна — как в таблицах.
        // СНАЧАЛА ОТПИСКА от вести о показе «Рв»: Loaded приходит и после возврата окна на
        // экран, а Unloaded между ними может и не быть — иначе подписка удвоилась бы.
        Loaded += (_, _) =>
        {
            RestoreTreeWidths();
            AL.Services.UserSettings.WorkTimeShownChanged -= OnWorkTimeShownChanged;
            AL.Services.UserSettings.WorkTimeShownChanged += OnWorkTimeShownChanged;
            if (Vm is { } vm)
            {
                // Показ О, Д, П известен после чтения состава (этап 6 «новых измерителей»).
                vm.Shown.PropertyChanged -= OnShownMeasuresChanged;
                vm.Shown.PropertyChanged += OnShownMeasuresChanged;
            }
        };

        Unloaded += (_, _) =>
        {
            SaveTreeWidths();
            AL.Services.UserSettings.WorkTimeShownChanged -= OnWorkTimeShownChanged;
            if (Vm is { } vm)
            {
                vm.Shown.PropertyChanged -= OnShownMeasuresChanged;
            }
        };
    }

    private ComplectViewModel? Vm => DataContext as ComplectViewModel;

    /// <summary>
    /// ПОКАЗ «Рв» ПЕРЕКЛЮЧИЛИ, ПОКА ОКНО ОТКРЫТО (галочка в параметрах или Ctrl+Shift+W).
    /// Таблица следит за настройкой привязкой, а шапке дерева нужна ширина столбца, форме —
    /// своя строка; и то и другое ставится один раз при чтении. Ширину применяем заново,
    /// узлы перечитываем: строки формы собираются вместе с ними.
    /// </summary>
    private void OnWorkTimeShownChanged()
    {
        // ЧЕРЕЗ RestoreTreeWidths, А НЕ ЧЕРЕЗ ApplyWorkColumn: тот ставит ШИРИНУ ПО УМОЛЧАНИЮ,
        // и ширина, выставленная пользователем, пропадала бы при каждом переключении — а
        // следом её затирала бы и запись при закрытии окна.
        RestoreTreeWidths();

        // ПОМЕТКИ СНИМАЕМ ПЕРЕД ПЕРЕСБОРКОЙ, как и на всех прочих её путях: дерево строится
        // из НОВЫХ узлов, и к ним прежние пометки не относятся — галочки исчезли бы с экрана,
        // а список помеченных остался бы прежним («Разобрать» брал бы части, которых человек
        // уже не видит помеченными).
        ClearMarks();

        // Состав из базы не перечитываем: настройка показа к данным отношения не имеет, а
        // Load — это путь открытия окна (он вернул бы пользователя на верхний уровень).
        Vm?.RefreshWorkTimeRow();
    }

    private void OnDown(object sender, RoutedEventArgs e)
    {
        // Смена уровня пересобирает дерево — прежние пометки к новым узлам не относятся.
        ClearMarks();
        Vm?.GoDown(Grid.SelectedItem as ComplectRow);
    }

    private void OnUp(object sender, RoutedEventArgs e)
    {
        ClearMarks();
        Vm?.GoUp();
    }

    /// <summary>Ключ, под которым запоминаются ширины столбцов этого окна.</summary>
    private const string WidthsKey = "Вложенность";

    /// <summary>Столбцы шапки, ширина которых правится ручкой и запоминается между сеансами.</summary>
    private (string Key, System.Windows.Controls.ColumnDefinition Column)[] SizedColumns => new[]
    {
        ("Время", ColTime),
        ("Номер", ColOp),
        ("Кем", ColType),
        ("Фт", ColObjType),
        ("Сч", ColKp),
        ("Вщ", ColVsh),
        ("Пл", ColPl),
        ("Иерархия", ColTree),
        // «Число» и «Ед.» – новый интерфейс величин (10.10.2026).
        ("Число", ColNum),
        ("Ед.", ColUnit),
        ("Кол-во", ColQty),
        ("Масса", ColMass),
        ("Номинал", ColSum),
        // О, Д, П (этап 6 «новых измерителей», 02.10.2026).
        ("Объём", ColVol),
        ("Длина", ColLen),
        ("Площадь", ColArea),
        ("Труд", ColWork),
        ("Субъект", ColSubj),
    };

    /// <summary>Столбцы шапки дерева для О, Д, П (этап 6 «новых измерителей», 02.10.2026).</summary>
    private (AL.Data.Measure M, ColumnDefinition Column)[] MeasureColumns => new[]
    {
        (AL.Data.Measures.Volume, ColVol),
        (AL.Data.Measures.Length, ColLen),
        (AL.Data.Measures.Area, ColArea),
    };

    /// <summary>Показывается ли измеритель: по правилу окна, а без модели – по флажку показа.</summary>
    private bool MeasureShown(AL.Data.Measure m) => Vm?.Shown.Has(m) ?? AL.Services.MeasureDisplay.IsOn(m);

    /// <summary>Спрятан ли столбец сейчас: «Рв» без показа либо О, Д, П без величин и флажка.</summary>
    private bool IsHiddenColumn(ColumnDefinition column)
        => (ReferenceEquals(column, ColWork) && !AL.Services.UserSettings.Current.ShowWorkTime)
           || MeasureColumns.Any(x => ReferenceEquals(x.Column, column) && !MeasureShown(x.M))
           || IsUnitModeHidden(column);

    /// <summary>
    /// О, Д, П ПРЯЧУТСЯ НУЛЕВОЙ ШИРИНОЙ – тем же порядком, что «Рв» (см. ApplyWorkColumn): у столбца
    /// сетки видимости нет, а строки дерева берут ширину из этой же шапки.
    /// </summary>
    private void ApplyMeasureColumns()
    {
        foreach (var (m, column) in MeasureColumns)
        {
            var shown = MeasureShown(m);
            column.MinWidth = shown ? 40 : 0;
            column.Width = new GridLength(shown ? 80 : 0);
        }

        ApplyUnitColumns();
    }

    /// <summary>
    /// НОВЫЙ ИНТЕРФЕЙС ВЕЛИЧИН (ошибка пользователя, 10.10.2026): в нём вместо К, М, Н, О, Д, П – «Число» и «Ед.» (список
    /// единиц), как в таблицах; в прежнем – наоборот. Лишние столбцы – нулевой шириной, их заголовки, черты и ручки – прочь.
    /// </summary>
    private bool IsUnitModeHidden(ColumnDefinition column)
        => AL.ViewModels.NumberUnitPreview.Enabled
            ? ReferenceEquals(column, ColQty) || ReferenceEquals(column, ColMass) || ReferenceEquals(column, ColSum)
              || MeasureColumns.Any(x => ReferenceEquals(x.Column, column))
            : ReferenceEquals(column, ColNum) || ReferenceEquals(column, ColUnit);

    private void ApplyUnitColumns()
    {
        if (ColTree.Parent is not System.Windows.Controls.Grid header)
        {
            return;
        }

        foreach (var column in header.ColumnDefinitions.Where(IsUnitModeHidden))
        {
            column.MinWidth = 0;
            column.Width = new GridLength(0);
        }

        foreach (UIElement child in header.Children)
        {
            var index = System.Windows.Controls.Grid.GetColumn(child);
            if (index < header.ColumnDefinitions.Count && IsUnitModeHidden(header.ColumnDefinitions[index]))
            {
                child.Visibility = Visibility.Collapsed;
            }
        }
    }

    /// <summary>Набор показываемых измерителей сменился (окно прочитало объекты) – ширины заново.</summary>
    private void OnShownMeasuresChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        => RestoreTreeWidths();

    /// <summary>Вернуть ширины, запомненные в прошлых сеансах.</summary>
    private void RestoreTreeWidths()
    {
        ApplyWorkColumn();
        ApplyMeasureColumns();

        foreach (var (key, column) in SizedColumns)
        {
            // СПРЯТАННЫЙ СТОЛБЕЦ ШИРИНЫ НЕ БЕРЁТ: запомненные точки вернули бы ему место, и в
            // шапке зияла бы пустая полоса без заголовка (заголовок, черта и ручка спрятаны
            // видимостью). Так же устроена «История объекта».
            if (IsHiddenColumn(column))
            {
                continue;
            }

            var saved = AL.Services.UserSettings.Current.GetColumnWidth(WidthsKey, key);
            if (saved is > 0)
            {
                column.Width = new System.Windows.GridLength(saved.Value);
            }
        }
    }

    /// <summary>
    /// СТОЛБЕЦ «Рв» ПРЯЧЕТСЯ НУЛЕВОЙ ШИРИНОЙ, а не видимостью: видимость есть у заголовка,
    /// у черты и у ручки, а у столбца сетки её нет вовсе — сетка держала бы под него пустое
    /// место. Вместе с шириной снимается и наименьшая ширина: иначе столбец упёрся бы в свои
    /// 40 точек. Значения столбца в строках прячутся своей видимостью (общий шаблон строки в
    /// App.xaml), но ширину строке задаёт эта же шапка — они в одной группе размеров.
    /// </summary>
    private void ApplyWorkColumn()
    {
        if (AL.Services.UserSettings.Current.ShowWorkTime)
        {
            ColWork.MinWidth = 40;
            ColWork.Width = new System.Windows.GridLength(80);
        }
        else
        {
            ColWork.MinWidth = 0;
            ColWork.Width = new System.Windows.GridLength(0);
        }
    }

    /// <summary>Запомнить ширины: пользователь мог потянуть ручку столбца.</summary>
    private void SaveTreeWidths()
    {
        foreach (var (key, column) in SizedColumns)
        {
            // СПРЯТАННЫЙ «Рв» СВОЮ ШИРИНУ НЕ ПЕРЕЗАПИСЫВАЕТ: сейчас она нулевая, и запись
            // затёрла бы ту, что пользователь выставил при включённом показе.
            if (IsHiddenColumn(column))
            {
                continue;
            }

            var width = column.ActualWidth > 0 ? column.ActualWidth : column.Width.Value;
            if (width > 0)
            {
                AL.Services.UserSettings.Current.SetColumnWidth(WidthsKey, key, width);
            }
        }

        AL.Services.UserSettings.Current.Save();
    }

    /// <summary>
    /// Ручку отпустили — СРАЗУ запоминаем ширины. Ждать закрытия окна нельзя: при выходе из
    /// программы Unloaded может и не прийти вовсе, и правка пропадала бы молча. Таблицы
    /// (GridStatePersistence) запоминают ширину тем же порядком — по окончании перетаскивания.
    /// </summary>
    private void OnColumnDragDone(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
        => SaveTreeWidths();

    /// <summary>
    /// ШИРИНА СТОЛБЦА — ручкой у его правого края, как граница заголовка в таблице.
    ///
    /// ПОЧЕМУ НЕ РАЗДЕЛИТЕЛЬ. GridSplitter работает В ЗАЧЁТ СОСЕДА: сколько прибавил одному
    /// столбцу, столько отнял у другого, и общей ширины сетки не меняет. Числовые столбцы
    /// поэтому не давались вовсе (соседи упирались в свой наименьший размер), а иерархию
    /// удавалось раздвинуть на считанные точки. Ручка двигает ТОЛЬКО свой столбец: сетка
    /// становится шире, а дальше работает горизонтальная прокрутка — как в таблице.
    ///
    /// Столбец берётся по номеру ручки в сетке, поэтому обработчик один на все столбцы.
    /// Наименьшая ширина — своя у столбца, а где не задана, общая: 26 точек (по значку).
    /// </summary>
    private void OnColumnDrag(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        if (sender is not System.Windows.Controls.Primitives.Thumb grip
            || grip.Parent is not System.Windows.Controls.Grid grid)
        {
            return;
        }

        var index = System.Windows.Controls.Grid.GetColumn(grip);
        if (index < 0 || index >= grid.ColumnDefinitions.Count)
        {
            return;
        }

        var column = grid.ColumnDefinitions[index];
        var least = column.MinWidth > 0 ? column.MinWidth : 26d;
        column.Width = new System.Windows.GridLength(
            Math.Max(least, column.ActualWidth + e.HorizontalChange));
    }

    /// <summary>
    /// ДЕРЕВО ПРОКРУТИЛИ ВБОК — ведём за ним шапку. Столбцы дерева, как и столбцы таблиц,
    /// имеют собственную ширину и под окно не подгоняются: их сумма может окна и не уместиться.
    /// Тогда дерево едет вбок, а шапка — отдельная сетка над ним — сама по себе не двинулась бы,
    /// и заголовки оказались бы не над своими столбцами. Свою прокрутку шапки пропускаем,
    /// иначе она гоняла бы сама себя.
    /// </summary>
    private void OnTreeScrolled(object sender, System.Windows.Controls.ScrollChangedEventArgs e)
    {
        if (HeaderScroll is null || ReferenceEquals(e.OriginalSource, HeaderScroll))
        {
            return;
        }

        // ТОЛЬКО ПРОКРУТКА САМОГО ДЕРЕВА. В той же рамке живут таблица и форма (у них своя
        // прокрутка), и без этой проверки шапка дерева ездила бы вслед за ними.
        if (e.OriginalSource is System.Windows.Controls.ScrollViewer viewer
            && viewer.TemplatedParent is System.Windows.Controls.TreeView)
        {
            HeaderScroll.ScrollToHorizontalOffset(viewer.HorizontalOffset);
        }
    }

    /// <summary>
    /// Выбор в дереве: от него зависят «Вниз» и подсветка родства. Пустое значение
    /// пропускается — оно приходит, когда дерево пересобирается (переход по уровням
    /// или щелчок по звену пути), и иначе сбрасывало бы только что выбранный корень.
    /// </summary>
    private void OnTreeSelectionChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (Vm is not null && e.NewValue is ObjectHistoryNode node)
        {
            Vm.SelectedTreeNode = node;
        }
    }

    /// <summary>Щелчок по звену пути — переход к уровню либо к объекту в дереве.</summary>
    private void OnPathClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: PathItem item })
        {
            ClearMarks();
            Vm?.GoToPath(item);
        }
    }

    /// <summary>
    /// Enter: при разборке добавляет выбранную часть (строку или узел дерева) в окошко
    /// выбора; в обычной вложенности — переходит на уровень ниже, как раньше.
    /// </summary>
    private void OnGridKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter)
        {
            return;
        }

        e.Handled = true;

        if (Picker is not null)
        {
            Picker.AddToChosenCommand.Execute(null);
            ClearMarks();
        }
        else
        {
            OnDown(sender, e);
        }
    }

    // ===== Перетаскивание частей в окошко выбора (только при разборке) =====
    //
    // Строку можно перетащить из таблицы вниз, в окошко выбора, и вытащить обратно
    // наверх — как в «Соединить». Кнопки со стрелками делают то же самое и остаются
    // единственным способом в режимах формы и дерева.

    /// <summary>Формат перетаскиваемых данных: строка вложенности.</summary>
    private const string RowFormat = "AL.ComplectRow";

    /// <summary>Формат обратного переноса НЕСКОЛЬКИХ строк из окошка выбора (удаление).</summary>
    private const string RowsFormat = "AL.ComplectRows";

    /// <summary>Формат перетаскивания объекта из дерева (у дерева нет строки-обёртки).</summary>
    private const string ItemFormat = "AL.ObjectItem";

    /// <summary>Формат перетаскивания НЕСКОЛЬКИХ объектов (множественный отбор из дерева).</summary>
    private const string ItemsFormat = "AL.ObjectItems";

    private DisassemblePartsViewModel? Picker => DataContext as DisassemblePartsViewModel;

    /// <summary>Точка нажатия: перетаскивание начинается только после сдвига мыши.</summary>
    private Point _dragStart;

    private bool _dragging;

    /// <summary>Узлы дерева, помеченные Ctrl+щелчком для множественного отбора.</summary>
    private readonly System.Collections.Generic.List<ObjectHistoryNode> _markedNodes = new();

    // Сохранение множественного выделения при захвате мышью (дерево и таблица),
    // чтобы перетащить сразу группу, а не свести выделение к одной строке.
    private bool _treePreserved;
    private ObjectHistoryNode? _treeClicked;

    private System.Collections.Generic.List<ComplectRow> _rowsSnapshot = new();
    private bool _rowsPreserved;
    private ComplectRow? _clickedRow;

    private System.Collections.Generic.List<ComplectRow> _chosenSnapshot = new();
    private bool _chosenPreserved;
    private ComplectRow? _clickedChosen;

    /// <summary>Множественное выделение окошка выбора → в модель (для стрелки «убрать»).</summary>
    private void OnChosenSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Picker is null)
        {
            return;
        }

        Picker.SelectedChosen.Clear();
        Picker.SelectedChosen.AddRange(ChosenGrid.SelectedItems.Cast<ComplectRow>());
        Picker.NotifyChosenButtons();
    }

    /// <summary>Нажатие в таблице вложенности (режим «Таблица»). Поддерживает множественный
    /// выбор: нажатие по уже выделенной (в группе) строке не сбрасывает группу — её можно
    /// перетащить целиком; если перетаскивания не будет, на отпускании сводим к одной строке.</summary>
    private void OnRowsMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
        _rowsPreserved = false;
        _clickedRow = RowAt(e.OriginalSource as DependencyObject);

        if (_clickedRow is not null && Grid.SelectedItems.Count > 1 &&
            Grid.SelectedItems.Contains(_clickedRow))
        {
            _rowsSnapshot = Grid.SelectedItems.Cast<ComplectRow>().ToList();
            _rowsPreserved = true;
            e.Handled = true;
        }
        else
        {
            _rowsSnapshot = new System.Collections.Generic.List<ComplectRow>();
        }
    }

    private void OnRowsMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_rowsPreserved && !_dragging && _clickedRow is not null)
        {
            Grid.SelectedItems.Clear();
            Grid.SelectedItem = _clickedRow;
        }

        _rowsPreserved = false;
    }

    /// <summary>
    /// Нажатие в дереве. Ctrl+щелчок помечает/снимает узел для множественного отбора,
    /// не сбрасывая прочие пометки. Нажатие по узлу из группы пометок сохраняет группу
    /// для перетаскивания. Обычный щелчок — снимает все пометки (начинаем заново).
    /// </summary>
    private void OnTreeMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
        _treePreserved = false;
        _treeClicked = null;

        if (Picker is null)
        {
            return;
        }

        var node = NodeAt(e.OriginalSource as DependencyObject);
        if (node is null)
        {
            return;
        }

        // Ctrl+щелчок — добавить/убрать узел из множественного выделения (синий фон).
        if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            // Первый Ctrl+щелчок подхватывает и уже выделенный узел — чтобы группа
            // включала его, а не только доклацанные.
            if (_markedNodes.Count == 0 && Vm?.SelectedTreeNode is { } current
                && !ReferenceEquals(current, node) && !current.IsMarked)
            {
                ToggleMark(current);
            }

            ToggleMark(node);
            e.Handled = true;
            return;
        }

        // Нажатие по любому помеченному узлу — сохраняем группу для перетаскивания мышью.
        if (node.IsMarked)
        {
            _treePreserved = true;
            _treeClicked = node;
            e.Handled = true;
            return;
        }

        // Прочее нажатие без Ctrl — снимаем пометки, выделяем как обычно.
        ClearMarks();
    }

    private void OnTreeMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_treePreserved && !_dragging && _treeClicked is not null)
        {
            var node = _treeClicked;
            ClearMarks();
            node.IsSelectedNode = true;
        }

        _treePreserved = false;
        _treeClicked = null;
    }

    /// <summary>Строка таблицы под указанным визуальным элементом.</summary>
    private static ComplectRow? RowAt(DependencyObject? source)
    {
        while (source is not null and not DataGridRow)
        {
            source = source is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                ? System.Windows.Media.VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }

        return (source as DataGridRow)?.Item as ComplectRow;
    }

    /// <summary>Пометить/снять пометку узла для множественного отбора.</summary>
    private void ToggleMark(ObjectHistoryNode node)
    {
        if (Picker is null)
        {
            return;
        }

        if (node.IsMarked)
        {
            node.IsMarked = false;
            _markedNodes.Remove(node);
            Picker.MarkedIds.Remove(node.Id);
        }
        else
        {
            node.IsMarked = true;
            _markedNodes.Add(node);
            if (!Picker.MarkedIds.Contains(node.Id))
            {
                Picker.MarkedIds.Add(node.Id);
            }
        }

        Picker.NotifyChosenButtons();
    }

    /// <summary>Снять все пометки множественного отбора.</summary>
    private void ClearMarks()
    {
        foreach (var n in _markedNodes)
        {
            n.IsMarked = false;
        }

        _markedNodes.Clear();
        Picker?.MarkedIds.Clear();
        Picker?.NotifyChosenButtons();
    }

    /// <summary>Узел дерева под указанным визуальным элементом.</summary>
    private static ObjectHistoryNode? NodeAt(DependencyObject? source)
    {
        while (source is not null and not TreeViewItem)
        {
            source = source is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                ? System.Windows.Media.VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }

        return (source as TreeViewItem)?.DataContext as ObjectHistoryNode;
    }

    /// <summary>Кнопка «стрелка вниз»: добавить помеченные (или выбранную) части и снять пометки.</summary>
    private void OnPickerAdd(object sender, RoutedEventArgs e)
    {
        if (Picker is null)
        {
            return;
        }

        if (Picker.AddToChosenCommand.CanExecute(null))
        {
            Picker.AddToChosenCommand.Execute(null);
        }

        ClearMarks();
    }

    private void OnChosenMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
        _chosenPreserved = false;
        _clickedChosen = RowAt(e.OriginalSource as DependencyObject);

        if (_clickedChosen is not null && ChosenGrid.SelectedItems.Count > 1 &&
            ChosenGrid.SelectedItems.Contains(_clickedChosen))
        {
            _chosenSnapshot = ChosenGrid.SelectedItems.Cast<ComplectRow>().ToList();
            _chosenPreserved = true;
            e.Handled = true;
        }
        else
        {
            _chosenSnapshot = new System.Collections.Generic.List<ComplectRow>();
        }
    }

    private void OnChosenMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_chosenPreserved && !_dragging && _clickedChosen is not null)
        {
            ChosenGrid.SelectedItems.Clear();
            ChosenGrid.SelectedItem = _clickedChosen;
        }

        _chosenPreserved = false;
    }

    /// <summary>Сдвинулась ли мышь настолько, что это уже перетаскивание, а не щелчок.</summary>
    private bool IsDragStarted(MouseEventArgs e)
    {
        if (_dragging || e.LeftButton != MouseButtonState.Pressed)
        {
            return false;
        }

        var point = e.GetPosition(null);
        return Math.Abs(point.X - _dragStart.X) > SystemParameters.MinimumHorizontalDragDistance
            || Math.Abs(point.Y - _dragStart.Y) > SystemParameters.MinimumVerticalDragDistance;
    }

    /// <summary>Потащили строку(и) таблицы — несём их в окошко выбора. Если выделено
    /// несколько строк — тащим все.</summary>
    private void OnRowsMouseMove(object sender, MouseEventArgs e)
    {
        // Тащим только если нажали на строку (_clickedRow), а не на заголовок/границу
        // столбца — иначе изменение ширины столбца перехватывалось бы как перенос.
        if (Picker is null || _clickedRow is null || !IsDragStarted(e))
        {
            return;
        }

        var rows = _rowsPreserved && _rowsSnapshot.Count > 0
            ? _rowsSnapshot
            : Grid.SelectedItems.Cast<ComplectRow>().ToList();
        if (rows.Count == 0)
        {
            return;
        }

        var items = rows.Select(r => r.Item).ToList();

        _dragging = true;
        try
        {
            // Тот же множественный формат, что и у дерева — обрабатывается в OnChosenDrop.
            var data = new DataObject(ItemsFormat, items);
            data.SetData(ItemFormat, items[0]);
            DragDrop.DoDragDrop(Grid, data, DragDropEffects.Move);
        }
        finally
        {
            _dragging = false;
        }
    }

    /// <summary>Потащили строку(и) из окошка выбора — вынимаем их обратно (удаляем).
    /// Если выделено несколько — тащим все.</summary>
    private void OnChosenMouseMove(object sender, MouseEventArgs e)
    {
        if (Picker is null || _clickedChosen is null || !IsDragStarted(e))
        {
            return;
        }

        var rows = _chosenPreserved && _chosenSnapshot.Count > 0
            ? _chosenSnapshot
            : ChosenGrid.SelectedItems.Cast<ComplectRow>().ToList();
        if (rows.Count == 0)
        {
            return;
        }

        _dragging = true;
        try
        {
            var data = new DataObject(RowsFormat, rows);
            data.SetData(RowFormat, rows[0]);
            DragDrop.DoDragDrop(ChosenGrid, data, DragDropEffects.Move);
        }
        finally
        {
            _dragging = false;
        }
    }

    /// <summary>Потащили узел(ы) из дерева — несём соответствующие объекты в окошко выбора.
    /// Если помечено несколько узлов (Ctrl+щелчок) — тащим все, иначе — выделенный.
    /// В СМОТРОВОМ ОКНЕ («Составные части», без окошка выбора) узел тащится на пункт левого
    /// меню — как из дерева «Истории объекта» (решение пользователя, 24.09.2026).</summary>
    private void OnTreeMouseMove(object sender, MouseEventArgs e)
    {
        if (!IsDragStarted(e))
        {
            return;
        }

        if (Picker is null)
        {
            return;   // в отчёте дерево тащили только на пункты меню – это снято (решение пользователя, 09.10.2026)
        }

        var items = MarkedItems();
        if (items.Count == 0)
        {
            return;
        }

        _dragging = true;
        try
        {
            // Кладём в перенос форматы: множественный и одиночный (для нижней таблицы выбора)
            // и общий формат объектов — им пользуется левое меню для быстрого перехода.
            var data = new DataObject(ItemsFormat, items);
            data.SetData(ItemFormat, items[0]);
            data.SetData(DraggedObject.DragFormat, items
                .Select(i => new DraggedObject(i.ObjectId, i.Composite, i.Complex, i.Planned,
                    i.Amounts.AnyNegative,
                    // ОБЯЗАТЕЛЬСТВО несём с собой: операции, которым обещанное запрещено,
                    // проверяют признак ещё при наведении — иначе пункт зеленел бы, а бросок
                    // заканчивался отказом.
                    i.Obligation, Name: i.Name, Money: ToolPickViewModel.IsMoney(i.Amounts)))
                .ToList());

            DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Move | DragDropEffects.Copy);
        }
        finally
        {
            _dragging = false;
        }
    }

    /// <summary>
    /// Перенос выделенного узла дерева смотрового окна (тот же, что у «Истории объекта»); в
    /// окошке выбора, без выделенного узла и у строки вопросов – null.
    /// </summary>
    private IDataObject? TreeNodeData()
        => Picker is null && Vm?.SelectedTreeNode is { } node && !node.IsUnknownRow && node.Id > 0
            ? HistoryTree.DragData(node)
            : null;

    /// <summary>Объекты для перетаскивания из дерева: помеченные Ctrl+щелчком либо один выбранный.</summary>
    private System.Collections.Generic.List<ObjectHistoryItem> MarkedItems()
    {
        var result = new System.Collections.Generic.List<ObjectHistoryItem>();
        if (Picker is null)
        {
            return result;
        }

        if (Picker.MarkedIds.Count > 0)
        {
            foreach (var id in Picker.MarkedIds)
            {
                var it = Picker.ItemById(id);
                if (it is not null)
                {
                    result.Add(it);
                }
            }
        }
        else
        {
            var single = Picker.TreeCandidate();
            if (single is not null)
            {
                result.Add(single);
            }
        }

        return result;
    }

    /// <summary>Строка из перетаскиваемых данных, если она оттуда, откуда ждём.</summary>
    private static ComplectRow? DraggedRow(DragEventArgs e)
        => e.Data.GetDataPresent(RowFormat) ? e.Data.GetData(RowFormat) as ComplectRow : null;

    /// <summary>Объект из перетаскиваемых данных — из строки таблицы или из узла дерева.</summary>
    private static ObjectHistoryItem? DraggedItem(DragEventArgs e)
    {
        if (e.Data.GetDataPresent(RowFormat))
        {
            return (e.Data.GetData(RowFormat) as ComplectRow)?.Item;
        }

        if (e.Data.GetDataPresent(ItemFormat))
        {
            return e.Data.GetData(ItemFormat) as ObjectHistoryItem;
        }

        return null;
    }

    private void OnChosenDragOver(object sender, DragEventArgs e)
    {
        // Множественный перенос из дерева: принимаем, если хоть один объект ещё не в окошке.
        if (e.Data.GetData(ItemsFormat) is System.Collections.Generic.List<ObjectHistoryItem> many)
        {
            var acceptMany = Picker is not null
                && many.Any(it => Picker.Chosen.All(c => c.Id != it.ObjectId));
            e.Effects = acceptMany ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
            return;
        }

        // Принимаем любой объект (строку таблицы или узел дерева), которого ещё нет в окошке.
        var item = DraggedItem(e);
        var accept = Picker is not null && item is not null
            && !Picker.Chosen.Any(c => c.Id == item.ObjectId);

        e.Effects = accept ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnChosenDrop(object sender, DragEventArgs e)
    {
        if (Picker is null)
        {
            return;
        }

        // Множественный перенос из дерева: кладём все помеченные части.
        if (e.Data.GetData(ItemsFormat) is System.Collections.Generic.List<ObjectHistoryItem> many)
        {
            foreach (var it in many)
            {
                Picker.TryAdd(it);
            }

            ClearMarks();
            e.Handled = true;
            return;
        }

        var item = DraggedItem(e);
        if (item is null)
        {
            return;
        }

        // Проверки те же, что у кнопки: и повтор, и вложенность одной части в другую.
        Picker.TryAdd(item);
        e.Handled = true;
    }

    private void OnRowsDragOver(object sender, DragEventArgs e)
    {
        // Множественный обратный перенос из окошка выбора.
        if (e.Data.GetData(RowsFormat) is System.Collections.Generic.List<ComplectRow> rows)
        {
            var okMany = Picker is not null && rows.Any(r => Picker.Chosen.Contains(r));
            e.Effects = okMany ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
            return;
        }

        // Наверх принимаем только то, что вытащили из окошка выбора.
        var row = DraggedRow(e);
        var accept = Picker is not null && row is not null && Picker.Chosen.Contains(row);

        e.Effects = accept ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnRowsDrop(object sender, DragEventArgs e)
    {
        if (Picker is null)
        {
            return;
        }

        // Множественный обратный перенос: убираем все перетащенные строки.
        if (e.Data.GetData(RowsFormat) is System.Collections.Generic.List<ComplectRow> rows)
        {
            foreach (var r in rows.ToList())
            {
                if (Picker.Chosen.Contains(r))
                {
                    Picker.Remove(r);
                }
            }

            e.Handled = true;
            return;
        }

        var row = DraggedRow(e);
        if (row is null || !Picker.Chosen.Contains(row))
        {
            return;
        }

        Picker.Remove(row);
        e.Handled = true;
    }

    /// <summary>Список кнопки «Разделить» новой кнопки «1. Объекты» (27.10.2026).</summary>
    private void OnDivideList(object sender, RoutedEventArgs e)
    {
        if (DataContext is IDivideWindow window)
        {
            DivideMenu.Open(DividePick, DivideArrow, window);
        }
    }
}
