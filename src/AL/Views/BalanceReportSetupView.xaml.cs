using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AL.Services;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// Окно настройки отчёта «Остатки-обороты». Здесь только то, что не выразить в разметке:
/// перетаскивание свойств из «Доступных» в «Выбор» и перестановка внутри «Выбора».
/// </summary>
public partial class BalanceReportSetupView : UserControl
{
    public BalanceReportSetupView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is BalanceReportSetupViewModel old) old.SaveNameFocusRequested -= FocusSaveName;
            if (e.NewValue is BalanceReportSetupViewModel current) current.SaveNameFocusRequested += FocusSaveName;
        };
    }

    private void FocusSaveName() => ReportNameFocus.Request(SaveReportName);

    private BalanceReportSetupViewModel? Vm => DataContext as BalanceReportSetupViewModel;

    /// <summary>Таймер «тиканья» текущего момента в поле «по» (пока конец периода = текущий момент).</summary>
    private DispatcherTimer? _nowTimer;

    /// <summary>При открытии окна: текущий субъект + перечитать доступные свойства + размеры панелей.</summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // СЛОЙ ФИГУРНЫХ СКОБОК склеек: подписка живёт, только пока окно на экране.
        LayoutUpdated -= OnLayoutUpdatedForBraces;
        LayoutUpdated += OnLayoutUpdatedForBraces;

        // Открытие 1-го окна перечитывает субъектов и свойства из базы (несколько подключений к
        // Access) — около секунды. Ускорить без переработки слоя доступа к БД трудно, поэтому
        // показываем КУРСОР ОЖИДАНИЯ и выполняем перечитку ОТЛОЖЕННО (после первой отрисовки), чтобы
        // курсор успел прорисоваться, а окно не выглядело «зависшим». Логика/порядок не меняются.
        Mouse.OverrideCursor = Cursors.Wait;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            try
            {
                Vm?.OnOpened();
                RestorePanelWidths();
                RestorePaneHeights();

                // Конец периода «текущий момент» тикает вместе с системными часами. Таймер живёт,
                // только пока окно на экране (останавливается в OnUnloaded), считает раз в секунду,
                // но поле обновляется лишь при смене минуты (SyncEndToNow сравнивает строки).
                Vm?.SyncEndToNow();
                _nowTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                _nowTimer.Tick -= OnNowTick;
                _nowTimer.Tick += OnNowTick;
                _nowTimer.Start();
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
        }));
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_nowTimer is not null)
        {
            _nowTimer.Stop();
            _nowTimer.Tick -= OnNowTick;
        }

        LayoutUpdated -= OnLayoutUpdatedForBraces;

        // НАСТРОЙКА ЗАПОМИНАЕТСЯ НА ДИСК при уходе из окна: до следующего запуска доживёт то,
        // что пользователь настроил (в памяти она обновляется на каждую правку).
        Vm?.PersistSettings();

        // Скобки убираем ВМЕСТЕ с отпечатком: иначе при следующем показе окна (уже без склеек)
        // отпечаток совпал бы с пустым, перерисовки не случилось бы — и старые скобки остались
        // бы висеть поверх нового списка.
        _braceMark = string.Empty;
        RowsBrace.Children.Clear();
        ColumnsBrace.Children.Clear();
    }

    private void OnNowTick(object? sender, EventArgs e)
    {
        // Пока пользователь печатает (в т.ч. в поле времени «по»), тик не трогает поля — иначе он
        // затёр бы ввод. Как только ввод завершён (фокус ушёл), тиканье возобновляется.
        if (Keyboard.FocusedElement is TextBox)
        {
            return;
        }

        Vm?.SyncEndToNow();
    }

    /// <summary>Ключ хранения ширин панелей настройки иерархии (левая/правая).</summary>
    private const string PanelWidthsKey = "ReportSetupHierarchy";

    private void RestorePanelWidths()
    {
        var s = UserSettings.Current;
        if (s.GetColumnWidth(PanelWidthsKey, "left") is double l and > 0
            && s.GetColumnWidth(PanelWidthsKey, "right") is double r and > 0)
        {
            // Храним как звёздные доли — панели остаются тянущимися вместе с окном.
            LeftCol.Width = new GridLength(l, GridUnitType.Star);
            RightCol.Width = new GridLength(r, GridUnitType.Star);
        }
    }

    /// <summary>Разделитель панелей отпущен — запомнить их ширины.</summary>
    private void OnPanelSplitterDragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (LeftCol.ActualWidth <= 0 || RightCol.ActualWidth <= 0)
        {
            return;
        }

        var s = UserSettings.Current;
        s.SetColumnWidth(PanelWidthsKey, "left", LeftCol.ActualWidth);
        s.SetColumnWidth(PanelWidthsKey, "right", RightCol.ActualWidth);
        s.Save();
    }

    /// <summary>Ключ хранения высот окон иерархии (строки сверху / поля снизу).</summary>
    private const string PaneHeightsKey = "ReportSetupPanes";

    private void RestorePaneHeights()
    {
        var s = UserSettings.Current;
        if (s.GetColumnWidth(PaneHeightsKey, "rows") is double top and > 0
            && s.GetColumnWidth(PaneHeightsKey, "fields") is double bottom and > 0)
        {
            // Как и лево-право: храним звёздными долями, окна тянутся вместе с высотой окна.
            RowsPaneRow.Height = new GridLength(top, GridUnitType.Star);
            FieldsPaneRow.Height = new GridLength(bottom, GridUnitType.Star);
        }
    }

    /// <summary>Горизонтальный разделитель отпущен — запомнить высоты верхнего/нижнего окон.</summary>
    private void OnPaneSplitterDragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (RowsPaneRow.ActualHeight <= 0 || FieldsPaneRow.ActualHeight <= 0)
        {
            return;
        }

        var s = UserSettings.Current;
        s.SetColumnWidth(PaneHeightsKey, "rows", RowsPaneRow.ActualHeight);
        s.SetColumnWidth(PaneHeightsKey, "fields", FieldsPaneRow.ActualHeight);
        s.Save();
    }

    private const string FromChosen = "AL.CharFromChosen";
    private const string FromColumns = "AL.CharFromColumns";

    private Point _start;
    private bool _dragging;

    /// <summary>
    /// Список, В КОТОРОМ нажали кнопку, — только его движение мыши начинает перетаскивание.
    /// Хранится не «да/нет», а сам список: списка два (иерархия и поля-столбцы), и нажатие
    /// в одном с проводкой мыши над другим утаскивало бы из второго нетронутое свойство.
    /// </summary>
    private ListBox? _pressedList;

    private void OnChosenDown(object sender, MouseButtonEventArgs e)
    {
        _start = e.GetPosition(null);
        _pressedList = sender as ListBox;
    }

    /// <summary>
    /// Кнопку отпустили (или нажали ВНЕ списка) — следующее движение перетаскиванием не считается.
    /// Нажатие ловится ТУННЕЛИРУЮЩИМ событием окна: оно приходит РАНЬШЕ обработчика списка, и тот,
    /// если нажали в списке, тут же ставит признак обратно.
    /// </summary>
    private void OnAnyMouseUp(object sender, MouseButtonEventArgs e) => _pressedList = null;

    private void OnAnyMouseDown(object sender, MouseButtonEventArgs e) => _pressedList = null;

    /// <summary>Начать перетаскивание элемента из НИЖНЕГО окна (поля-столбцы).</summary>
    private void OnColumnMove(object sender, MouseEventArgs e)
    {
        if (sender is not ListBox list || !Started(e, list) || list.SelectedItem is not CharacteristicItem item)
        {
            return;
        }

        Drag(list, FromColumns, item);
    }

    // Левая панель теперь — деревья справочников (вкладки), а не плоский список «Доступные»:
    // добавление в иерархию идёт из дерева (см. ReportTreeView + AddCharacteristicCommand),
    // поэтому прежние обработчики «Доступных» (перетаскивание/двойной клик/Enter) убраны.

    private bool Started(MouseEventArgs e, ListBox list)
    {
        if (_dragging || e.LeftButton != MouseButtonState.Pressed)
        {
            return false;
        }

        // НАЧАЛО ПЕРЕТАСКИВАНИЯ ЗАСЧИТЫВАЕТСЯ ТОЛЬКО ОТ НАЖАТИЯ В СПИСКЕ. Прежде запоминалась
        // всякая точка нажатия и не забывалась никогда: нажав кнопку где-нибудь на панели и
        // проведя мышью над списком, пользователь утаскивал выделенное свойство, которого не
        // трогал, — и роняло это, среди прочего, склейку.
        if (!ReferenceEquals(_pressedList, list))
        {
            return false;
        }

        // ВЫДЕЛЕНИЕ НЕСКОЛЬКИХ СВОЙСТВ (для склейки) идёт с Ctrl и Shift: в эту пору перетаскивание
        // не начинаем — иначе дрогнувшая рука при выделении утаскивала бы свойство с места.
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0)
        {
            return false;
        }

        var p = e.GetPosition(null);
        return Math.Abs(p.X - _start.X) > SystemParameters.MinimumHorizontalDragDistance
            || Math.Abs(p.Y - _start.Y) > SystemParameters.MinimumVerticalDragDistance;
    }

    private void OnChosenMove(object sender, MouseEventArgs e)
    {
        if (sender is not ListBox list || !Started(e, list) || list.SelectedItem is not CharacteristicItem item)
        {
            return;
        }

        Drag(list, FromChosen, item);
    }

    private void Drag(DependencyObject source, string format, CharacteristicItem item)
    {
        _dragging = true;
        try
        {
            DragDrop.DoDragDrop(source, new DataObject(format, item), DragDropEffects.Move);
        }
        finally
        {
            _dragging = false;

            // После перетаскивания «отпускание» кнопки к нам не приходит (мышь была захвачена
            // системой), и признак нажатия остался бы поднятым — следующее движение мыши над
            // списком уволокло бы выделенное свойство само собой.
            _pressedList = null;
        }
    }

    private void OnChosenDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(ReportFieldPick.Format))
        {
            // Из дерева/словаря — добавление (копия), а не перестановка.
            e.Effects = DragDropEffects.Copy;
        }
        else if (e.Data.GetDataPresent(FromChosen) || e.Data.GetDataPresent(FromColumns))
        {
            // Внутри строк — перестановка; из нижнего окна (поля) — перенос в строки.
            e.Effects = DragDropEffects.Move;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }

        e.Handled = true;
    }

    /// <summary>Двойной клик по «Иерархии» убирает свойство.</summary>
    private void OnChosenDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Vm?.ChosenSelected is { } item)
        {
            Vm.Remove(item);
        }
    }

    /// <summary>Двойной клик по «Иерархии (столбцы)» убирает свойство из заголовка.</summary>
    private void OnColumnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Vm?.ColumnSelected is { } item)
        {
            Vm.RemoveColumnItem(item);
        }
    }

    // Какое окно иерархии активно для общих стрелок ▶◀▲▼: щелчок/фокус в верхнем — строки, в
    // нижнем — столбцы. Так нижнее окно заполняется теми же кнопками, что и верхнее.
    private void OnRowsListFocus(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm)
        {
            vm.ColumnsActive = false;
        }
    }

    private void OnColumnsListFocus(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm)
        {
            vm.ColumnsActive = true;
        }
    }

    /// <summary>Перетаскивание в «Иерархию (поля)»: из дерева — добавить свойство в заголовок;
    /// из верхнего окна (строки) — перенести в поля; внутри — перестановка.</summary>
    private void OnColumnDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(ReportFieldPick.Format))
        {
            e.Effects = DragDropEffects.Copy;
        }
        else if (e.Data.GetDataPresent(FromChosen) || e.Data.GetDataPresent(FromColumns))
        {
            e.Effects = DragDropEffects.Move;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }

        e.Handled = true;
    }

    private void OnColumnDrop(object sender, DragEventArgs e)
    {
        var vm = Vm;
        if (vm is null || sender is not ListBox list)
        {
            return;
        }

        var targetIndex = IndexUnder(list, e.GetPosition(list));

        if (e.Data.GetDataPresent(ReportFieldPick.Format)
            && e.Data.GetData(ReportFieldPick.Format) is ReportFieldPick pick)
        {
            vm.ColumnsActive = true;
            vm.AddColumnFromName(pick.Name, pick.Values);
        }
        else if (e.Data.GetDataPresent(FromChosen)
                 && e.Data.GetData(FromChosen) is CharacteristicItem fromRow)
        {
            // Из верхнего окна (строки) — вынести в поля-столбцы на позицию под курсором.
            vm.ColumnsActive = true;
            vm.MoveRowToColumns(fromRow, targetIndex < 0 ? vm.ColumnChosen.Count : targetIndex);
        }
        else if (e.Data.GetDataPresent(FromColumns)
                 && e.Data.GetData(FromColumns) is CharacteristicItem move)
        {
            // Внутри полей — перестановка.
            vm.MoveColumnTo(move, targetIndex < 0 ? vm.ColumnChosen.Count - 1 : targetIndex);
        }

        e.Handled = true;
    }

    /// <summary>Перетаскивание свойства из «Иерархии» на левую панель — это удаление из иерархии.</summary>
    private void OnTreesDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(FromChosen) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnTreesDrop(object sender, DragEventArgs e)
    {
        if (Vm is { } vm && e.Data.GetDataPresent(FromChosen)
            && e.Data.GetData(FromChosen) is CharacteristicItem item)
        {
            vm.Remove(item);
        }

        e.Handled = true;
    }

    private void OnChosenDrop(object sender, DragEventArgs e)
    {
        var vm = Vm;
        if (vm is null || sender is not ListBox list)
        {
            return;
        }

        var targetIndex = IndexUnder(list, e.GetPosition(list));

        if (e.Data.GetDataPresent(ReportFieldPick.Format)
            && e.Data.GetData(ReportFieldPick.Format) is ReportFieldPick pick)
        {
            // Из дерева (лист — без фильтра) или из словаря (значения — фильтр уровня иерархии).
            vm.ApplyPick(pick.Name, pick.Values);
        }
        else if (e.Data.GetDataPresent(FromColumns)
                 && e.Data.GetData(FromColumns) is CharacteristicItem fromCol)
        {
            // Из нижнего окна (поля-столбцы) — перенести в строки на позицию под курсором.
            vm.MoveColumnToRows(fromCol, targetIndex < 0 ? vm.Chosen.Count : targetIndex);
        }
        else if (e.Data.GetDataPresent(FromChosen)
                 && e.Data.GetData(FromChosen) is CharacteristicItem move)
        {
            // Внутри «Выбора» — переставить на позицию под курсором.
            if (targetIndex < 0)
            {
                targetIndex = vm.Chosen.Count - 1;
            }

            vm.MoveTo(move, targetIndex);
        }

        e.Handled = true;
    }

    /// <summary>Индекс строки списка под точкой (или -1, если мимо строк).</summary>
    private static int IndexUnder(ListBox list, Point point)
    {
        if (VisualHitOf(list, point) is { } element)
        {
            var container = ItemsControl.ContainerFromElement(list, element) as ListBoxItem;
            if (container is not null)
            {
                return list.ItemContainerGenerator.IndexFromContainer(container);
            }
        }

        return -1;
    }

    private static DependencyObject? VisualHitOf(Visual root, Point point)
    {
        var hit = VisualTreeHelper.HitTest(root, point);
        return hit?.VisualHit;
    }

    // ==================== Склейка зависимых свойств ====================

    /// <summary>
    /// Выделено в верхнем окне — отдать модели. Списки переведены в множественный выбор ровно
    /// ради склейки: пользователь выделяет подряд идущие свойства (родителя и зависимых) и жмёт
    /// кнопку. Обычная работа окна не меняется: SelectedItem (первый выделенный) как был, так и
    /// остаётся тем, с чем работают стрелки ▶◀▲▼ и двойной щелчок.
    /// </summary>
    private void OnRowsSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Vm is { } vm && sender is ListBox list)
        {
            vm.ChosenMultiSelected = list.SelectedItems.OfType<CharacteristicItem>().ToArray();
        }
    }

    private void OnColumnsSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Vm is { } vm && sender is ListBox list)
        {
            vm.ColumnMultiSelected = list.SelectedItems.OfType<CharacteristicItem>().ToArray();
        }
    }

    /// <summary>
    /// Кнопка склейки нажата — перерисовать скобки НАВЕРНЯКА. Слой обновляется по разметке
    /// (LayoutUpdated), а склейка меняет её не всегда очевидным образом; отложенный вызов идёт
    /// ПОСЛЕ команды кнопки (Click у WPF срабатывает раньше Command) и по уже новому списку.
    /// </summary>
    private void OnAttachClick(object sender, RoutedEventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _braceMark = string.Empty;
            RowsBrace.InvalidateArrange();
            ColumnsBrace.InvalidateArrange();
            InvalidateArrange();
        }));

    /// <summary>
    /// Отпечаток нарисованных скобок: набор «окно + номер склейки + верх + низ + правый край».
    /// Перерисовываем ТОЛЬКО когда он изменился, иначе рисование само вызывало бы разметку,
    /// разметка — событие, событие — рисование, и так без конца.
    /// </summary>
    private string _braceMark = string.Empty;

    /// <summary>
    /// Перерисовать фигурные скобки склеек. Скобка идёт ЧЕРЕЗ НЕСКОЛЬКО СТРОК списка, а строка
    /// списка нарисовать что-либо за своими пределами не может — поэтому скобки живут отдельным
    /// слоем поверх списка (Canvas в той же ячейке) и пересчитываются по настоящим местам строк.
    ///
    /// Привязки к LayoutUpdated хватает на всё сразу: прокрутку, изменение размеров окна, добавление
    /// и перестановку свойств. Отдельных подписок на прокрутку и на список не нужно.
    /// </summary>
    private void OnLayoutUpdatedForBraces(object? sender, EventArgs e)
    {
        var mark = DrawBraces(ChosenList, RowsBrace, measureOnly: true)
            + "|" + DrawBraces(ColumnList, ColumnsBrace, measureOnly: true);
        if (mark == _braceMark)
        {
            return;
        }

        _braceMark = mark;
        DrawBraces(ChosenList, RowsBrace, measureOnly: false);
        DrawBraces(ColumnList, ColumnsBrace, measureOnly: false);
    }

    /// <summary>
    /// Обмерить (measureOnly) или нарисовать скобки одного списка. Возвращает отпечаток —
    /// строку, по которой видно, изменилось ли положение скобок.
    /// </summary>
    private static string DrawBraces(ListBox list, Canvas layer, bool measureOnly)
    {
        if (!measureOnly)
        {
            layer.Children.Clear();
        }

        if (list.Items.Count == 0 || !list.IsVisible)
        {
            return string.Empty;
        }

        // Правый край СОДЕРЖИМОГО (без полосы прокрутки) — скобка рисуется у него.
        var scroll = FindScroll(list);
        double right;
        if (scroll is not null && scroll.ViewportWidth > 0)
        {
            right = scroll.TranslatePoint(new Point(scroll.ViewportWidth, 0), layer).X;
        }
        else
        {
            // Полосы прокрутки ещё нет (список не построен) — берём край за вычетом того же
            // отступа, что задан списку в разметке.
            right = list.ActualWidth - 22;
        }

        var mark = new System.Text.StringBuilder();
        var index = 0;
        while (index < list.Items.Count)
        {
            if (list.Items[index] is not CharacteristicItem item || !item.IsAttached)
            {
                index++;
                continue;
            }

            // Границы склейки: подряд идущие свойства с одним номером.
            var groupId = item.GroupId;
            var top = double.MaxValue;
            var bottom = double.MinValue;
            var next = index;
            while (next < list.Items.Count
                   && list.Items[next] is CharacteristicItem c && c.GroupId == groupId)
            {
                if (list.ItemContainerGenerator.ContainerFromIndex(next) is ListBoxItem box
                    && box.ActualHeight > 0)
                {
                    var y = box.TranslatePoint(new Point(0, 0), layer).Y;
                    top = System.Math.Min(top, y);
                    bottom = System.Math.Max(bottom, y + box.ActualHeight);
                }

                next++;
            }

            index = next;

            if (bottom - top < 6)
            {
                continue;
            }

            mark.Append(groupId).Append(':')
                .Append(System.Math.Round(top)).Append(':')
                .Append(System.Math.Round(bottom)).Append(':')
                .Append(System.Math.Round(right)).Append(';');

            if (measureOnly)
            {
                continue;
            }

            var brace = new System.Windows.Shapes.Path
            {
                Stroke = new SolidColorBrush(Color.FromRgb(0xC7, 0x15, 0x85)),
                StrokeThickness = 1.4,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Data = BraceGeometry(bottom - top),
                IsHitTestVisible = false
            };

            // Скобка стои́т В ОТСТУПЕ, оставленном списку справа (Padding), — у самого края окна и
            // не поверх подписей: строки до него не дотягиваются.
            Canvas.SetLeft(brace, right + 4);
            Canvas.SetTop(brace, top);
            layer.Children.Add(brace);
        }

        return mark.ToString();
    }

    /// <summary>
    /// Фигурная скобка «}» высотой h в ширине 12: верхний крючок, средний носик, нижний крючок.
    /// Строится по НАСТОЯЩЕЙ высоте склейки, а не растягиванием готового рисунка, — иначе линия
    /// вытягивалась бы вместе с фигурой и толщина плыла.
    /// </summary>
    private static Geometry BraceGeometry(double h)
    {
        const double x = 5;      // стойка скобки
        const double tip = 11;   // носик посредине
        var mid = h / 2;
        var hook = System.Math.Min(5, System.Math.Max(2, h / 6));

        var figure = new PathFigure { StartPoint = new Point(1, 1), IsClosed = false, IsFilled = false };
        figure.Segments.Add(new QuadraticBezierSegment(new Point(x, 1), new Point(x, 1 + hook), true));
        figure.Segments.Add(new LineSegment(new Point(x, mid - hook), true));
        figure.Segments.Add(new QuadraticBezierSegment(new Point(x, mid), new Point(tip, mid), true));
        figure.Segments.Add(new QuadraticBezierSegment(new Point(x, mid), new Point(x, mid + hook), true));
        figure.Segments.Add(new LineSegment(new Point(x, h - 1 - hook), true));
        figure.Segments.Add(new QuadraticBezierSegment(new Point(x, h - 1), new Point(1, h - 1), true));

        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        geometry.Freeze();
        return geometry;
    }

    /// <summary>Полоса прокрутки списка — из неё берётся ширина видимой части (без полосы).</summary>
    private static ScrollViewer? FindScroll(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer viewer)
            {
                return viewer;
            }

            if (FindScroll(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
