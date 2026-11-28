using System.Collections.Specialized;
using System.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AL.Services;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// ВЫДЕЛЕНИЕ В ОТЧЁТЕ ПОЛОВИНЫ ОКНА – КАК В ЭКСЕЛЕ (решение пользователя, 15.10.2026; ТОЛЬКО В ФОРМАХ – окно «Остатков и оборотов»
/// не меняется): щелчок по ячейке (любого столбца, и подписи строки) – ячейка, протяжка или Shift – блок; полоса заголовков строк слева
/// – строки (протяжка, Shift – несколько); заголовок столбца – столбцы (так же). Выделенное – синим поверх таблицы (у строк – и заголовок
/// строки, у столбцов – и заголовок столбца); его перетаскивают на лист за рамку и копируют (Ctrl+C). Стрелки двигают ячейку, с Shift –
/// расширяют.
/// Двойной щелчок – как в отчёте (провал). Собственное выделение строки таблицы здесь не рисуется (прозрачные кисти выделения), а
/// фокус таблице не отдаётся – он у области отчёта, иначе текст выделенной строки белел бы на прозрачном.
/// </summary>
public partial class FormEditorView
{
    private enum SelKind
    {
        None,
        Cells,
        Rows,
        Columns
    }

    private DataGrid? _selGrid;
    private SelectionAdorner? _adorner;
    private SelKind _kind;
    private int _anchorRow;
    private int _activeRow;
    private int _anchorCol;
    private int _activeCol;
    private bool _selecting;
    private bool _dragArmed;
    private Point _pressPoint;

    /// <summary>
    /// Подключить выделение, когда таблица отчёта построится: шаблон отчёта ставится не сразу – несколько попыток в простое.
    /// </summary>
    private void AttachSelectionSoon(int attempts = 10)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
        {
            if (!AttachSelection() && attempts > 1 && Vm?.HasReport == true)
            {
                AttachSelectionSoon(attempts - 1);
            }
        }));
    }

    /// <summary>Найти таблицу отчёта половины окна и подключить к ней выделение (раз на таблицу). true – подключено.</summary>
    private bool AttachSelection()
    {
        HideReportChrome();
        var candidates = FindAll<DataGrid>(ReportArea).Where(g => g.Name is "Grid" or "GroupsGrid" or "FormGrid").ToList();
        // Смена вида отчёта («Таблица» ↔ «Форма») показывает другую таблицу – выделение переходит к ней.
        foreach (var candidate in candidates.Where(c => _watchedGrids.Add(c)))
        {
            candidate.IsVisibleChanged += (_, _) => AttachSelectionSoon(3);
        }

        var grid = candidates.FirstOrDefault(g => g.IsVisible);
        if (ReferenceEquals(grid, _selGrid))
        {
            return grid is not null;
        }

        DetachSelection();
        if (grid is null)
        {
            return false;
        }

        _selGrid = grid;
        // Перетаскивание заголовков отчёта (перестановка столбцов) здесь не нужно: заголовок – выделение столбца. Прежде оба
        // перетаскивания шли разом – тень заголовка и синяя черта оставались на экране (ошибка пользователя, 15.10.2026).
        grid.CanUserReorderColumns = false;
        // Полоса заголовков строк – выделение строк (подпись строки – обычная ячейка; решение пользователя, 15.10.2026).
        grid.HeadersVisibility = DataGridHeadersVisibility.All;
        grid.RowHeaderWidth = 14;
        grid.Resources[SystemColors.HighlightBrushKey] = Brushes.Transparent;
        grid.Resources[SystemColors.InactiveSelectionHighlightBrushKey] = Brushes.Transparent;
        grid.Resources[SystemColors.HighlightTextBrushKey] = Brushes.Black;
        grid.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey] = Brushes.Black;
        grid.PreviewMouseLeftButtonDown += OnSelDown;
        grid.PreviewMouseMove += OnSelMove;
        grid.PreviewMouseLeftButtonUp += OnSelUp;
        grid.PreviewGotKeyboardFocus += OnGridWantsFocus;
        grid.LayoutUpdated += OnGridLayoutUpdated;
        grid.Columns.CollectionChanged += OnGridShapeChanged;
        ((INotifyCollectionChanged)grid.Items).CollectionChanged += OnGridItemsChanged;
        _itemCount = grid.Items.Count;
        if (AdornerLayer.GetAdornerLayer(grid) is { } layer)
        {
            _adorner = new SelectionAdorner(grid, RenderSelection);
            layer.Add(_adorner);
        }

        _kind = SelKind.None;
        if (IsFormGrid)
        {
            grid.UnselectAll();   // своя запись формы рисуется постоянной кистью выделения – здесь она не нужна
        }

        return true;
    }

    private readonly HashSet<DataGrid> _watchedGrids = new();

    /// <summary>
    /// РЕЖИМ «ФОРМА» ОТЧЁТА (решение пользователя, 15.10.2026: перетаскивание в нём было забыто) – таблица повёрнута: строка формы –
    /// столбец отчёта, столбец «vN» – строка отчёта N. Выделение то же; ссылка – в обычной ориентации отчёта.
    /// </summary>
    private bool IsFormGrid => _selGrid?.Name == "FormGrid";

    /// <summary>Ключ данных столбца формы по его привязке («[v3]» → «v3»).</summary>
    private static string? BindingKey(DataGridColumn column)
        => (column as DataGridBoundColumn)?.Binding is System.Windows.Data.Binding b ? b.Path?.Path?.Trim('[', ']') : null;

    private static bool IsFormValue(DataGridColumn column)
        => BindingKey(column) is { Length: > 1 } key && key[0] == 'v' && key.Skip(1).All(char.IsDigit);

    /// <summary>
    /// ОТЧЁТ В ПОЛОВИНЕ ОКНА – БЕЗ «?» И «ВЕРНУТЬСЯ В ПРЕДЫДУЩЕЕ ОКНО» (решение пользователя, 15.10.2026): Помощь и возврат – у листа;
    /// отчёт убирает его «Назад» внизу либо пункт «[Убрать]» списка отчётов.
    /// </summary>
    private void HideReportChrome()
    {
        foreach (var element in FindAll<FrameworkElement>(ReportArea).Where(e => e is HelpButton or BackButton
                     || e is Button { ToolTip: string tip } && (tip == "Вернуться в предыдущее окно" || tip == AL.Services.Lang.T("Вернуться в предыдущее окно"))))
        {
            element.Visibility = Visibility.Collapsed;
        }
    }

    private void DetachSelection()
    {
        if (_selGrid is not { } grid)
        {
            return;
        }

        grid.PreviewMouseLeftButtonDown -= OnSelDown;
        grid.PreviewMouseMove -= OnSelMove;
        grid.PreviewMouseLeftButtonUp -= OnSelUp;
        grid.PreviewGotKeyboardFocus -= OnGridWantsFocus;
        grid.LayoutUpdated -= OnGridLayoutUpdated;
        grid.Columns.CollectionChanged -= OnGridShapeChanged;
        ((INotifyCollectionChanged)grid.Items).CollectionChanged -= OnGridItemsChanged;
        if (_adorner is not null)
        {
            AdornerLayer.GetAdornerLayer(grid)?.Remove(_adorner);
        }

        _adorner = null;
        _gridScroll = null;
        _selGrid = null;
        _kind = SelKind.None;
    }

    /// <summary>Таблица перестроена (провал, подъём, другие столбцы) – прежнее выделение снимается.</summary>
    private void OnGridShapeChanged(object? sender, NotifyCollectionChangedEventArgs e) => ClearSelection();

    /// <summary>
    /// Строки таблицы сменились числом (провал, подъём) – выделение снимается. Перерисовка тех же строк (подсветка родства при выборе
    /// строки обновляет таблицу) выделения не трогает.
    /// </summary>
    private void OnGridItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (IsFormGrid && _selGrid is { } form)
        {
            // Перестроенная «Форма» снова выбирает свою запись – снять (см. AttachSelection).
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(form.UnselectAll));
        }

        var count = _selGrid?.Items.Count ?? 0;
        if (count != _itemCount)
        {
            _itemCount = count;
            ClearSelection();
        }
    }

    private int _itemCount;

    /// <summary>
    /// Раскладка таблицы сменилась (прокрутка, ширины столбцов, размер) – перерисовать выделенное. Только при настоящей смене: перерисовка
    /// слоя сама даёт новую раскладку, и безусловная шла бы по кругу.
    /// </summary>
    private void OnGridLayoutUpdated(object? sender, EventArgs e)
    {
        if (_selGrid is not { } grid || _adorner is null || _kind == SelKind.None)
        {
            return;
        }

        var scroll = _gridScroll ??= FindAll<ScrollViewer>(grid).FirstOrDefault();
        var signature = (grid.ActualWidth, grid.ActualHeight, scroll?.HorizontalOffset ?? 0, scroll?.VerticalOffset ?? 0,
            grid.Columns.Sum(c => c.ActualWidth));
        if (signature != _layoutSignature)
        {
            _layoutSignature = signature;
            _adorner.InvalidateVisual();
        }
    }

    private (double, double, double, double, double) _layoutSignature;
    private ScrollViewer? _gridScroll;

    /// <summary>Фокус – области отчёта, не таблице (см. описание класса).</summary>
    private void OnGridWantsFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        e.Handled = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => ReportArea.Focus()));
    }

    private void ClearSelection()
    {
        _kind = SelKind.None;
        _selecting = false;
        _dragArmed = false;
        _adorner?.InvalidateVisual();
    }

    // ================= Столбцы и строки =================

    /// <summary>
    /// Столбцы, которые выделяются, по порядку показа – ВСЕ столбцы отчёта (решение пользователя, 15.10.2026): подпись строки, приклеенные
    /// свойства и числа.
    /// </summary>
    private List<DataGridColumn> ValueColumnsOf(DataGrid grid)
    {
        if (grid.Name == "FormGrid")
        {
            // Все столбцы формы – и значения заголовка, «Фаза», «Измеритель» (решение пользователя, 15.10.2026).
            return grid.Columns.Where(c => c.Visibility == Visibility.Visible && BindingKey(c) is not null).OrderBy(c => c.DisplayIndex).ToList();
        }

        bool IsLinked(DataGridColumn c) => Vm?.ReportPane switch
        {
            BalanceReportViewModel b => b.Columns.Any(v => v.Key == c.SortMemberPath),
            TraceSetupViewModel t => c.DisplayIndex == 0 || t.CaptionOfColumn(c.SortMemberPath) is not null,
            _ => false
        };

        return grid.Columns.Where(c => c.Visibility == Visibility.Visible && IsLinked(c)).OrderBy(c => c.DisplayIndex).ToList();
    }

    /// <summary>Ключ столбца для ссылки: у «Трассировки» столбец подписей – <see cref="FormLinks.LabelKey"/>.</summary>
    private string KeyOf(DataGridColumn column)
        => Vm?.ReportPane is TraceSetupViewModel && column.DisplayIndex == 0 ? FormLinks.LabelKey : column.SortMemberPath;

    /// <summary>У «Формы» строка −1 – заголовочная (подписи её столбцов): выделяется, как любая (решение пользователя, 15.10.2026).</summary>
    private int FirstRow => IsFormGrid ? -1 : 0;

    private (int From, int To) RowRange(DataGrid grid)
        => _kind == SelKind.Columns
            ? (FirstRow, grid.Items.Count - 1)
            : (Math.Min(_anchorRow, _activeRow), Math.Max(_anchorRow, _activeRow));

    private (int From, int To) ColRange(int count)
        => _kind == SelKind.Rows
            ? (0, count - 1)
            : (Math.Min(_anchorCol, _activeCol), Math.Max(_anchorCol, _activeCol));

    /// <summary>Строка отчёта по строке таблицы: ReportRow либо TraceResultLine.</summary>
    private object? RowObject(DataGrid grid, int index)
    {
        if (index < 0 || index >= grid.Items.Count || grid.Items[index] is not DataRowView view)
        {
            return null;
        }

        return Vm?.ReportPane switch
        {
            BalanceReportViewModel b when view.Row.Table.Columns.Contains("__id") && view["__id"] is int id
                => b.Rows.FirstOrDefault(r => r.Index == id),
            TraceSetupViewModel t => t.LineOf(view),
            _ => null
        };
    }

    /// <summary>Для проверок: выделенное в отчёте половины окна (как его возьмут Ctrl+C и перетаскивание).</summary>
    public LinkPick? SelectedPick => CurrentPick();

    /// <summary>Выделенное – ссылкой: ячейка, блок, строки, столбцы (со всеми показанными строками). null – ничего не выделено.</summary>
    private LinkPick? CurrentPick()
    {
        if (_selGrid is not { } grid || _kind == SelKind.None)
        {
            return null;
        }

        var columns = ValueColumnsOf(grid);
        var (r1, r2) = RowRange(grid);
        var (c1, c2) = ColRange(columns.Count);
        if (r2 < r1 || r1 < FirstRow || (_kind != SelKind.Rows && (c2 < c1 || c1 < 0 || c2 >= columns.Count)))
        {
            return null;
        }

        if (IsFormGrid)
        {
            return Vm?.ReportPane is BalanceReportViewModel b ? FormPick(b, columns, r1, Math.Min(r2, grid.Items.Count - 1), c1, c2) : null;
        }

        var rows = Enumerable.Range(r1, Math.Min(r2, grid.Items.Count - 1) - r1 + 1).Select(i => RowObject(grid, i)).OfType<object>().ToList();
        var keys = _kind == SelKind.Rows
            ? new List<string>()
            : columns.Skip(c1).Take(c2 - c1 + 1).Select(KeyOf).ToList();
        var kind = _kind switch
        {
            SelKind.Rows => FormElement.RowKind,
            SelKind.Columns => FormElement.ColumnKind,
            _ => rows.Count == 1 && keys.Count == 1 ? FormElement.CellKind : FormElement.BlockKind
        };
        return new LinkPick(kind, rows, keys);
    }

    /// <summary>
    /// Выделенное в «Форме» – ссылкой ПО ТАБЛИЦЕ ФОРМЫ, как на экране (решение пользователя, 15.10.2026): строки – её строки (−1 –
    /// заголовочная), столбцы – её столбцы (у строк отчёта ключ – путь строки).
    /// </summary>
    private LinkPick? FormPick(BalanceReportViewModel report, List<DataGridColumn> columns, int r1, int r2, int c1, int c2)
    {
        string KeyOfForm(DataGridColumn c)
        {
            var key = BindingKey(c)!;
            return IsFormValue(c) && int.TryParse(key.Substring(1), out var n) && n < report.Rows.Count ? FormLinks.FormRowKey(report.Rows[n]) : key;
        }

        // Строка формы k – строка k + 1 таблицы ссылок (0 – заголовочная).
        var rows = Enumerable.Range(r1, Math.Max(0, r2 - r1 + 1)).Select(i => (object)new FormLineRef(i + 1)).ToList();
        var keys = _kind == SelKind.Rows
            ? new List<string>()
            : columns.Skip(c1).Take(c2 - c1 + 1).Select(KeyOfForm).ToList();
        var kind = _kind switch
        {
            SelKind.Rows => FormElement.RowKind,
            SelKind.Columns => FormElement.ColumnKind,
            _ => rows.Count == 1 && keys.Count == 1 ? FormElement.CellKind : FormElement.BlockKind
        };
        return rows.Count == 0 ? null : new LinkPick(kind, rows, keys) { FormView = true };
    }

    // ================= Мышь =================

    private static bool IsShift => (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

    /// <summary>
    /// Нажатие. ПЕРЕНОС – ЗА РАМКУ ВЫДЕЛЕННОГО (как в Экселе; решение пользователя, 15.10.2026: нажатие внутри выделенного
    /// принималось за перенос, и протянуть блок мышью было нельзя): над рамкой указатель – стрелки во все стороны. Внутри и вне
    /// выделенного нажатие начинает новое выделение, протяжка его расширяет, Shift – расширяет от прежнего угла. Полоса слева от
    /// таблицы (заголовки строк) – строки, заголовок столбца – столбцы.
    /// </summary>
    private void OnSelDown(object sender, MouseButtonEventArgs e)
    {
        if (_selGrid is not { } grid || e.OriginalSource is not DependencyObject source)
        {
            return;
        }

        // Ручка ширины столбца и полосы прокрутки – свои; двойной щелчок – как в отчёте (провал).
        if (FindParent<Thumb>(source) is { } thumb && FindParent<DataGridRowHeader>(thumb) is null
            || FindParent<ScrollBar>(source) is not null
            || FindParent<ToggleButton>(source) is not null)   // кружок дерева отчёта – его собственное нажатие
        {
            return;
        }

        if (e.ClickCount > 1)
        {
            ClearSelection();
            return;
        }

        if (OnSelectionBorder(e.GetPosition(grid)))
        {
            e.Handled = true;
            ReportArea.Focus();
            _dragArmed = true;
            _selecting = false;
            _pressPoint = e.GetPosition(grid);
            return;
        }

        var columns = ValueColumnsOf(grid);

        // «Форма»: угол слева сверху – заголовочная строка целиком (строка −1).
        if (IsFormGrid && FindParent<Button>(source) is { } corner && corner.Command == DataGrid.SelectAllCommand)
        {
            e.Handled = true;
            ReportArea.Focus();
            if (!(IsShift && _kind == SelKind.Rows))
            {
                _kind = SelKind.Rows;
                _anchorRow = -1;
            }

            _activeRow = -1;
            StartSelecting(grid);
            return;
        }

        if (FindParent<DataGridColumnHeader>(source) is { Column: { } headerColumn })
        {
            var index = columns.IndexOf(headerColumn);
            if (index < 0)
            {
                return;
            }

            e.Handled = true;
            ReportArea.Focus();
            if (!(IsShift && _kind == SelKind.Columns))
            {
                _kind = SelKind.Columns;
                _anchorCol = index;
            }

            _activeCol = index;
            StartSelecting(grid);
            return;
        }

        if (FindParent<DataGridRowHeader>(source) is { } rowHeader && FindParent<DataGridRow>(rowHeader) is { } headerRow)
        {
            e.Handled = true;
            ReportArea.Focus();
            var rowIndex = headerRow.GetIndex();
            SyncNative(grid, rowIndex);
            if (!(IsShift && _kind == SelKind.Rows))
            {
                _kind = SelKind.Rows;
                _anchorRow = rowIndex;
            }

            _activeRow = rowIndex;
            StartSelecting(grid);
            return;
        }

        if (FindParent<DataGridCell>(source) is not { Column: { } column } cell
            || FindParent<DataGridRow>(cell) is not { } row
            || columns.IndexOf(column) is not (var colIndex and >= 0))
        {
            return;
        }

        var cellRow = row.GetIndex();
        e.Handled = true;
        ReportArea.Focus();
        SyncNative(grid, cellRow);
        if (!(IsShift && _kind == SelKind.Cells))
        {
            _kind = SelKind.Cells;
            _anchorRow = cellRow;
            _anchorCol = colIndex;
        }

        _activeRow = cellRow;
        _activeCol = colIndex;
        StartSelecting(grid);
    }

    /// <summary>Выбранная строка отчёта – и его собственная (кнопки ▼ ▲, подсветка родства), только не рисуется.</summary>
    private static void SyncNative(DataGrid grid, int rowIndex)
    {
        if (grid.Name == "FormGrid")
        {
            return;   // у «Формы» выделенная запись рисуется постоянной кистью – не трогаем
        }

        if (grid.SelectedIndex != rowIndex)
        {
            grid.SelectedIndex = rowIndex;
        }
    }

    private void StartSelecting(DataGrid grid)
    {
        _selecting = true;
        _dragArmed = false;
        grid.CaptureMouse();
        _adorner?.InvalidateVisual();
    }

    /// <summary>Рамки выделенного на последнем рисунке (ячейки, заголовки) – в точках таблицы.</summary>
    private readonly List<Rect> _selRects = new();

    /// <summary>Точка – на рамке выделенного (полоса в 4 точки по обе стороны линии).</summary>
    private bool OnSelectionBorder(Point p)
    {
        if (_kind == SelKind.None)
        {
            return false;
        }

        foreach (var rect in _selRects)
        {
            var outer = rect;
            outer.Inflate(4, 4);
            var inner = rect;
            inner.Inflate(-4, -4);
            if (outer.Contains(p) && (inner.IsEmpty || !inner.Contains(p)))
            {
                return true;
            }
        }

        return false;
    }

    private void OnSelMove(object sender, MouseEventArgs e)
    {
        if (_selGrid is not { } grid)
        {
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            // Над рамкой выделенного – указатель переноса.
            var cursor = OnSelectionBorder(e.GetPosition(grid)) ? Cursors.SizeAll : null;
            if (!ReferenceEquals(grid.Cursor, cursor))
            {
                grid.Cursor = cursor;
            }

            return;
        }

        if (_dragArmed)
        {
            var p = e.GetPosition(grid);
            if (Math.Abs(p.X - _pressPoint.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(p.Y - _pressPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            _dragArmed = false;
            if (CurrentPick() is { } pick)
            {
                DragDrop.DoDragDrop(ReportArea, new DataObject(LinkFormat, pick), DragDropEffects.Copy);
            }

            return;
        }

        if (!_selecting || grid.InputHitTest(e.GetPosition(grid)) is not DependencyObject hit)
        {
            return;
        }

        var columns = ValueColumnsOf(grid);
        if (_kind == SelKind.Columns)
        {
            var column = FindParent<DataGridColumnHeader>(hit)?.Column ?? FindParent<DataGridCell>(hit)?.Column;
            if (column is not null && columns.IndexOf(column) is var index and >= 0 && index != _activeCol)
            {
                _activeCol = index;
                _adorner?.InvalidateVisual();
            }

            return;
        }

        // «Форма»: протяжка в шапку – до заголовочной строки.
        if (IsFormGrid && FindParent<DataGridColumnHeader>(hit) is { } headHit)
        {
            var headIndex = headHit.Column is null ? -1 : columns.IndexOf(headHit.Column);
            var moved = _activeRow != -1 || (_kind == SelKind.Cells && headIndex >= 0 && headIndex != _activeCol);
            _activeRow = -1;
            if (_kind == SelKind.Cells && headIndex >= 0)
            {
                _activeCol = headIndex;
            }

            if (moved)
            {
                _adorner?.InvalidateVisual();
            }

            return;
        }

        if (FindParent<DataGridRow>(hit) is not { } row)
        {
            return;
        }

        var rowIndex = row.GetIndex();
        var changed = rowIndex != _activeRow;
        _activeRow = rowIndex;
        if (_kind == SelKind.Cells && FindParent<DataGridCell>(hit)?.Column is { } cellColumn
            && columns.IndexOf(cellColumn) is var colIndex and >= 0 && colIndex != _activeCol)
        {
            _activeCol = colIndex;
            changed = true;
        }

        if (changed)
        {
            _adorner?.InvalidateVisual();
        }
    }

    private void OnSelUp(object sender, MouseButtonEventArgs e)
    {
        if (_selGrid is not { } grid)
        {
            return;
        }

        _dragArmed = false;
        if (_selecting)
        {
            _selecting = false;
            grid.ReleaseMouseCapture();
        }

        _adorner?.InvalidateVisual();
    }

    // ================= Клавиши (зовёт OnReportKeyDown) =================

    /// <summary>Стрелки – ячейка (Shift – расширить), Escape – снять выделение. true – клавиша обработана.</summary>
    private bool SelectionKey(Key key)
    {
        if (_selGrid is not { } grid || grid.Items.Count == 0)
        {
            return false;
        }

        if (key == Key.Escape && _kind != SelKind.None)
        {
            ClearSelection();
            return true;
        }

        var (dr, dc) = key switch
        {
            Key.Up => (-1, 0),
            Key.Down => (1, 0),
            Key.Left => (0, -1),
            Key.Right => (0, 1),
            _ => (0, 0)
        };
        if (dr == 0 && dc == 0)
        {
            return false;
        }

        var columns = ValueColumnsOf(grid);
        if (columns.Count == 0)
        {
            return false;
        }

        if (_kind != SelKind.Cells)
        {
            var start = _kind == SelKind.None ? 0 : Math.Clamp(_activeRow, FirstRow, grid.Items.Count - 1);
            _kind = SelKind.Cells;
            _anchorRow = _activeRow = start;
            _anchorCol = _activeCol = 0;
        }
        else
        {
            _activeRow = Math.Clamp(_activeRow + dr, FirstRow, grid.Items.Count - 1);
            _activeCol = Math.Clamp(_activeCol + dc, 0, columns.Count - 1);
            if (!IsShift)
            {
                _anchorRow = _activeRow;
                _anchorCol = _activeCol;
            }
        }

        if (_activeRow >= 0)
        {
            grid.ScrollIntoView(grid.Items[_activeRow], columns[_activeCol]);
            SyncNative(grid, _activeRow);
        }
        _adorner?.InvalidateVisual();
        return true;
    }

    // ================= Рисунок =================

    private static readonly Brush SelFill = Frozen(new SolidColorBrush(Color.FromArgb(0x38, 0x1E, 0x88, 0xE5)));
    private static readonly Pen SelPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0)), 2));

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    /// <summary>
    /// Выделенное – синим прямоугольником поверх построенных клеток (видимая часть таблицы; у строк – и заголовок строки, у столбцов –
    /// и заголовок столбца). Рамки запоминаются – по ним узнаётся нажатие «за рамку» (перенос).
    /// </summary>
    private void RenderSelection(DrawingContext dc)
    {
        _selRects.Clear();
        if (_selGrid is not { IsVisible: true } grid || _kind == SelKind.None)
        {
            return;
        }

        var columns = ValueColumnsOf(grid);
        var (r1, r2) = RowRange(grid);
        var (c1, c2) = ColRange(columns.Count);
        var painted = columns.Skip(Math.Max(0, c1)).Take(Math.Max(0, c2 - c1 + 1)).ToList();
        if (painted.Count == 0)
        {
            return;
        }

        var cells = Rect.Empty;
        for (var i = Math.Max(0, r1); i <= r2 && i < grid.Items.Count; i++)
        {
            if (grid.ItemContainerGenerator.ContainerFromIndex(i) is not DataGridRow row)
            {
                continue;
            }

            foreach (var column in painted)
            {
                if (column.GetCellContent(row)?.Parent is DataGridCell cell && cell.IsVisible)
                {
                    cells.Union(cell.TransformToAncestor(grid).TransformBounds(new Rect(cell.RenderSize)));
                }
            }

            if (_kind == SelKind.Rows && FindAll<DataGridRowHeader>(row).FirstOrDefault() is { IsVisible: true } header)
            {
                cells.Union(header.TransformToAncestor(grid).TransformBounds(new Rect(header.RenderSize)));
            }
        }

        if (!cells.IsEmpty && FindAll<ScrollContentPresenter>(grid).FirstOrDefault() is { } body)
        {
            var clip = body.TransformToAncestor(grid).TransformBounds(new Rect(body.RenderSize));
            if (_kind == SelKind.Rows)
            {
                clip.Union(new Rect(0, clip.Top, clip.Right, clip.Height));   // полоса заголовков строк – левее области ячеек
            }

            dc.PushClip(new RectangleGeometry(clip));
            dc.DrawRectangle(SelFill, SelPen, cells);
            dc.Pop();
            var shown = Rect.Intersect(cells, clip);
            if (!shown.IsEmpty)
            {
                _selRects.Add(shown);
            }
        }

        // Шапка – у столбцов и у заголовочной строки «Формы».
        if (_kind == SelKind.Columns || r1 < 0)
        {
            var heads = Rect.Empty;
            foreach (var header in FindAll<DataGridColumnHeader>(grid).Where(h => h.Column is not null && painted.Contains(h.Column)))
            {
                heads.Union(header.TransformToAncestor(grid).TransformBounds(new Rect(header.RenderSize)));
            }

            // Шапка уехавших за край столбцов построена и правее окна – рисуем только в пределах видимой части таблицы (ошибка
            // пользователя, 15.10.2026: выделение выезжало за границу окна).
            if (!heads.IsEmpty && FindAll<ScrollContentPresenter>(grid).FirstOrDefault() is { } area)
            {
                var visible = area.TransformToAncestor(grid).TransformBounds(new Rect(area.RenderSize));
                var clip = new Rect(visible.Left, 0, visible.Width, Math.Max(0, visible.Bottom));
                var shown = Rect.Intersect(heads, clip);
                if (!shown.IsEmpty)
                {
                    dc.PushClip(new RectangleGeometry(clip));
                    dc.DrawRectangle(SelFill, SelPen, heads);
                    dc.Pop();
                    _selRects.Add(shown);
                }
            }
        }
    }

    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found)
            {
                yield return found;
            }

            foreach (var deeper in FindAll<T>(child))
            {
                yield return deeper;
            }
        }
    }

    /// <summary>Слой поверх таблицы отчёта – рисует выделенное; мышь не ловит.</summary>
    private sealed class SelectionAdorner : Adorner
    {
        private readonly Action<DrawingContext> _render;

        public SelectionAdorner(UIElement adorned, Action<DrawingContext> render) : base(adorned)
        {
            _render = render;
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext drawingContext) => _render(drawingContext);
    }
}
