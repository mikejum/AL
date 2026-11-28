using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AL.Services;
using System.Windows.Input;
using System.Windows.Threading;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// Лист формы (решения пользователя, 14.10.2026): блок выделяется щелчком, двигается перетаскиванием, растягивается уголком,
/// правится двойным щелчком (Escape или щелчок мимо – конец правки). Клавиши вне правки: Delete – удалить блок, стрелки – сдвиг на 1
/// точку (с Shift – на 10).
/// </summary>
public partial class FormEditorView : UserControl
{
    private FormElementViewModel? _dragged;
    private Point _dragStart;
    private double _startX;
    private double _startY;
    private bool _moved;

    public FormEditorView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is FormEditorViewModel old)
            {
                old.PropertyChanged -= OnVmChanged;
            }

            if (e.NewValue is FormEditorViewModel vm)
            {
                vm.PropertyChanged += OnVmChanged;
            }

            ApplySplit();
        };
    }

    private FormEditorViewModel? Vm => DataContext as FormEditorViewModel;

    private void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(FormEditorViewModel.HasReport) or nameof(FormEditorViewModel.ReportPane)
            or nameof(FormEditorViewModel.SplitSideBySide))
        {
            ApplySplit();
        }
    }

    // ================= ОТЧЁТ В ПОЛОВИНЕ ОКНА (этап 3, 14.10.2026) =================

    /// <summary>
    /// Раскладка: без отчёта – лист во всё окно; с отчётом – пополам, рядом (граница вертикальная) либо отчёт под листом
    /// (горизонтальная); граница тянется мышью.
    /// </summary>
    private void ApplySplit()
    {
        Body.RowDefinitions.Clear();
        Body.ColumnDefinitions.Clear();
        var report = Vm?.HasReport == true;
        Splitter.Visibility = ReportArea.Visibility = report ? Visibility.Visible : Visibility.Collapsed;
        foreach (var part in new FrameworkElement[] { SheetArea, Splitter, ReportArea })
        {
            Grid.SetRow(part, 0);
            Grid.SetColumn(part, 0);
        }

        if (!report)
        {
            DetachSelection();
            return;
        }

        // Выделение в отчёте – когда таблица отчёта построена (15.10.2026).
        AttachSelectionSoon();
        if (Vm!.SplitSideBySide)
        {
            Body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 120 });
            Body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 120 });
            Grid.SetColumn(Splitter, 1);
            Grid.SetColumn(ReportArea, 2);
            Splitter.Width = 6;
            Splitter.Height = double.NaN;
            Splitter.HorizontalAlignment = HorizontalAlignment.Stretch;
            Splitter.VerticalAlignment = VerticalAlignment.Stretch;
            Splitter.ResizeDirection = GridResizeDirection.Columns;
        }
        else
        {
            Body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 120 });
            Body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 120 });
            Grid.SetRow(Splitter, 1);
            Grid.SetRow(ReportArea, 2);
            Splitter.Height = 6;
            Splitter.Width = double.NaN;
            Splitter.HorizontalAlignment = HorizontalAlignment.Stretch;
            Splitter.VerticalAlignment = VerticalAlignment.Stretch;
            Splitter.ResizeDirection = GridResizeDirection.Rows;
        }
    }

    /// <summary>«Отчёт»: список отчётов пользователя «Остатков и оборотов»; выбранный – в половину окна.</summary>
    private void OnPickReport(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm)
        {
            return;
        }

        var reports = vm.SavedReports;
        var traces = vm.CanShowTrace ? vm.SavedTraceReports : new System.Collections.Generic.List<SavedTraceReport>();
        if (reports.Count == 0 && traces.Count == 0)
        {
            vm.Dialogs.ShowMessage(AL.Services.Lang.T("Сохранённых отчётов «Остатков и оборотов» нет – сохраните отчёт в его настройке."));
            return;
        }

        var menu = new ContextMenu { PlacementTarget = ReportButton, Placement = PlacementMode.Bottom };
        if (Application.Current?.TryFindResource("PlainContextMenu") is Style menuStyle)
        {
            menu.Style = menuStyle;
        }

        var itemStyle = Application.Current?.TryFindResource("PlainMenuItem") as Style;
        // Два раздела – «Остатки и обороты» и (этап 4) «Трассировка» – через черту, без подписей (решение пользователя, 15.10.2026).
        void Section()
        {
            if (menu.Items.Count > 0)
            {
                menu.Items.Add(new Separator { Style = Application.Current?.TryFindResource("PlainMenuSeparator") as Style });
            }
        }

        foreach (var report in reports)
        {
            var item = new MenuItem { Header = report.Name, Style = itemStyle };
            item.Click += (_, _) => vm.ShowReport(report);
            menu.Items.Add(item);
        }

        if (traces.Count > 0)
        {
            Section();
        }

        foreach (var trace in traces)
        {
            var item = new MenuItem { Header = trace.Name, Style = itemStyle };
            // Окно выбора объектов – после закрытия меню (из обработчика пункта встроенное окно не открывать).
            item.Click += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => vm.PickTrace(trace)));
            menu.Items.Add(item);
        }

        // «[Убрать]» – вернуть лист во всё окно, без отчёта (решение пользователя, 15.10.2026); без отчёта – притушен.
        Section();
        var remove = new MenuItem { Header = "[" + Lang.T("Убрать") + "]", Style = itemStyle, IsEnabled = vm.HasReport };
        remove.Click += (_, _) => vm.CloseReportCommand.Execute(null);
        menu.Items.Add(remove);

        menu.IsOpen = true;
    }

    /// <summary>Нажатие в области отчёта – подключить выделение к его таблице (если её ещё не нашли).</summary>
    private void OnReportMouseDown(object sender, MouseButtonEventArgs e)
    {
        // Нажатие на диаграмме отчёта – возможное перетаскивание её на лист (23.10.2026).
        _chartDragView = e.OriginalSource is DependencyObject source && FindParent<ComboBox>(source) is null
            ? FindParent<ReportChartView>(source)
            : null;
        _chartDragStart = _chartDragView is { } chart ? e.GetPosition(chart) : null;
        if (_chartDragView is not null)
        {
            return;
        }

        // Таблицу нашли только сейчас – её обработчик в маршрут этого нажатия уже не попал: передать нажатие ему.
        var was = _selGrid;
        if (AttachSelection() && !ReferenceEquals(was, _selGrid) && _selGrid is { } grid
            && e.OriginalSource is DependencyObject d && FindParent<DataGrid>(d) == grid)
        {
            OnSelDown(grid, e);
        }
    }

    /// <summary>Ctrl+C в отчёте – ссылка на выделенное (ячейка, блок, строки, столбцы); стрелки и Escape – выделение.</summary>
    private void OnReportKeyDown(object sender, KeyEventArgs e)
    {
        if (Vm is not { } vm || Keyboard.FocusedElement is TextBox)
        {
            return;
        }

        AttachSelection();
        if (e.Key == Key.C && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            if (CurrentPick() is { } pick && vm.CopyLink(pick))
            {
                e.Handled = true;
            }

            return;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0 && SelectionKey(e.Key))
        {
            e.Handled = true;
        }
    }

    private const string LinkFormat = "AL.FormLink";

    /// <summary>Перетаскивание диаграммы отчёта половины окна на лист (23.10.2026).</summary>
    private const string ChartFormat = "AL.FormChart";

    private Point? _chartDragStart;
    private ReportChartView? _chartDragView;

    private void OnReportMouseMove(object sender, MouseEventArgs e)
    {
        if (_chartDragStart is not { } start || _chartDragView is not { } chart || e.LeftButton != MouseButtonState.Pressed
            || Vm is not { IsEditMode: true })
        {
            return;
        }

        var p = e.GetPosition(chart);
        if (Math.Abs(p.X - start.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(p.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _chartDragStart = null;
        _chartDragView = null;
        DragDrop.DoDragDrop(chart, new DataObject(ChartFormat, true), DragDropEffects.Copy);
    }

    private void OnReportMouseUp(object sender, MouseButtonEventArgs e)
    {
        _chartDragStart = null;
        _chartDragView = null;
    }

    /// <summary>«Вставить диаграмму» – под последним блоком.</summary>
    private void OnAddChart(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && vm.AddChart() is null)
        {
            vm.Dialogs.ShowMessage(FormEditorViewModel.NoChartMessage);
        }

        Sheet.Focus();
    }

    private void OnSheetDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(LinkFormat) || e.Data.GetDataPresent(ChartFormat) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>Выделенное в отчёте, брошенное на лист, – ссылкой туда, куда брошено; диаграмма отчёта – диаграммой.</summary>
    private void OnSheetDrop(object sender, DragEventArgs e)
    {
        if (Vm is { } chartVm && e.Data.GetDataPresent(ChartFormat))
        {
            var at = e.GetPosition(Sheet);
            if (chartVm.AddChart(at.X, at.Y) is null)
            {
                chartVm.Dialogs.ShowMessage(FormEditorViewModel.NoChartMessage);
            }

            Sheet.Focus();
            e.Handled = true;
            return;
        }

        if (Vm is not { } vm || e.Data.GetData(LinkFormat) is not LinkPick pick)
        {
            return;
        }

        var p = e.GetPosition(Sheet);
        if (vm.AddLink(pick, p.X, p.Y) is null)
        {
            vm.Dialogs.ShowMessage(AL.Services.Lang.T("Сюда ссылку не сделать: выделите в отчёте ячейки с числами, строку (подпись строки) или столбец (заголовок)."));
        }

        Sheet.Focus();
        e.Handled = true;
    }

    private void OnAddText(object sender, RoutedEventArgs e)
    {
        Vm?.AddText();
    }

    /// <summary>«Сохранить в PDF» – снимок листа как он есть (этап 2).</summary>
    private void OnExportPdf(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && FormPdfDialog.Ask(vm.FileName) is { } path)
        {
            vm.ExportPdf(path);
        }
    }

    /// <summary>
    /// «ПЕЧАТЬ» В ПРОСМОТРЕ (решение пользователя, 15.10.2026): окно печати Windows; ссылки – свежими значениями; печатается лист как он
    /// виден (A4 при 96 точках на дюйм – ровно страница), поле печати меньше листа – лист уменьшается целиком.
    /// </summary>
    private void OnPrint(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm)
        {
            return;
        }

        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            vm.RefreshLinks();
            Sheet.UpdateLayout();
            dialog.PrintVisual(PageVisual(Sheet, dialog.PrintableAreaWidth, dialog.PrintableAreaHeight), vm.FileName);
        }
        catch (Exception ex)
        {
            DebugLog.Write("форма не напечатана: " + ex);
            vm.Dialogs.ShowMessage(Lang.F("Не удалось напечатать: {0}", ex.Message));
        }
    }

    /// <summary>Снимок листа для печати – уменьшенный под поле печати (больше натурального не растягивается).</summary>
    public static System.Windows.Media.Visual PageVisual(FrameworkElement sheet, double width, double height)
    {
        var w = sheet.ActualWidth > 0 ? sheet.ActualWidth : AL.Services.FormSheet.Width;
        var h = sheet.ActualHeight > 0 ? sheet.ActualHeight : AL.Services.FormSheet.Height;
        var scale = Math.Min(1, Math.Min(width > 0 ? width / w : 1, height > 0 ? height / h : 1));
        var visual = new System.Windows.Media.DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new System.Windows.Media.ScaleTransform(scale, scale));
            dc.DrawRectangle(new System.Windows.Media.VisualBrush(sheet) { Stretch = System.Windows.Media.Stretch.None },
                null, new Rect(0, 0, w, h));
            dc.Pop();
        }

        return visual;
    }

    /// <summary>Щелчок по пустому месту листа – снять выделение (и закончить правку).</summary>
    private void OnSheetMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (Vm is { } vm)
        {
            vm.Selected = null;
        }

        Sheet.Focus();
    }

    /// <summary>Просмотр: блок под указателем – его источник в строке состояния (15.10.2026).</summary>
    private void OnBlockMouseEnter(object sender, MouseEventArgs e)
    {
        if (Vm is { IsViewMode: true } vm && sender is FrameworkElement { DataContext: FormElementViewModel element })
        {
            vm.Status = element.Tip?.Replace(Environment.NewLine, " – ") ?? string.Empty;
        }
    }

    private void OnBlockMouseLeave(object sender, MouseEventArgs e)
    {
        if (Vm is { IsViewMode: true } vm)
        {
            vm.Status = string.Empty;
        }
    }

    private void OnBlockMouseDown(object sender, MouseButtonEventArgs e)
    {
        // В просмотре («Показать») блоки не выделяются и не двигаются (15.10.2026).
        if (Vm is not { IsEditMode: true } vm || sender is not FrameworkElement { DataContext: FormElementViewModel element } block)
        {
            return;
        }

        // В поле правки щелчок – его (курсор в тексте).
        if (element.IsEditing && e.OriginalSource is DependencyObject d && FindParent<TextBox>(d) is not null)
        {
            return;
        }

        e.Handled = true;
        if (!ReferenceEquals(vm.Selected, element))
        {
            vm.Selected = element;
        }

        if (e.ClickCount == 2)
        {
            element.IsEditing = !element.IsLink;   // у ссылки текст – из отчёта
            return;
        }

        Sheet.Focus();
        _dragged = element;
        _dragStart = e.GetPosition(Sheet);
        _startX = element.X;
        _startY = element.Y;
        _moved = false;
        block.CaptureMouse();
    }

    private void OnBlockMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragged is null || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var p = e.GetPosition(Sheet);
        var dx = p.X - _dragStart.X;
        var dy = p.Y - _dragStart.Y;
        if (!_moved && Math.Abs(dx) < 2 && Math.Abs(dy) < 2)
        {
            return;
        }

        _moved = true;
        _dragged.MoveTo(_startX + dx, _startY + dy);
    }

    private void OnBlockMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement block)
        {
            block.ReleaseMouseCapture();
        }

        _dragged = null;
    }

    private void OnResize(object sender, DragDeltaEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FormElementViewModel element })
        {
            element.ResizeTo(element.Width + e.HorizontalChange, element.Height + e.VerticalChange);
        }
    }

    /// <summary>Поле правки появилось – курсор в него, текст выделен.</summary>
    private void OnEditorVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBox box && box.IsVisible)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                box.Focus();
                box.SelectAll();
            }));
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Vm is { IsEditMode: false })
        {
            return;   // просмотр: правки нет
        }

        // Ctrl+C / Ctrl+V на листе (этап 3): копия выделенного блока, вставка скопированного (блока либо ссылки из отчёта).
        // В отчёте половины окна Ctrl+C – его (OnReportKeyDown).
        if (Vm is { } any && (Keyboard.Modifiers & ModifierKeys.Control) != 0 && !ReportArea.IsKeyboardFocusWithin
            && !(any.Selected?.IsEditing ?? false) && Keyboard.FocusedElement is not TextBox)
        {
            if (e.Key == Key.V)
            {
                any.Paste();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.C && any.Selected is not null)
            {
                any.CopySelected();
                e.Handled = true;
                return;
            }
        }

        if (ReportArea.IsKeyboardFocusWithin)
        {
            return;
        }

        if (Vm is not { Selected: { } element } vm)
        {
            return;
        }

        if (element.IsEditing)
        {
            if (e.Key == Key.Escape)
            {
                element.IsEditing = false;
                Sheet.Focus();
                e.Handled = true;
            }

            return;
        }

        // Клавиши листа – только когда курсор не в поле ввода панели (шрифт, размер).
        if (Keyboard.FocusedElement is TextBox or ComboBox)
        {
            return;
        }

        var step = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift ? 10 : 1;
        switch (e.Key)
        {
            case Key.Delete:
                vm.DeleteCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.F2:
            case Key.Enter:
                element.IsEditing = true;
                e.Handled = true;
                break;
            case Key.Left:
                element.MoveTo(element.X - step, element.Y);
                e.Handled = true;
                break;
            case Key.Right:
                element.MoveTo(element.X + step, element.Y);
                e.Handled = true;
                break;
            case Key.Up:
                element.MoveTo(element.X, element.Y - step);
                e.Handled = true;
                break;
            case Key.Down:
                element.MoveTo(element.X, element.Y + step);
                e.Handled = true;
                break;
        }
    }

    private static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d is not null)
        {
            if (d is T found)
            {
                return found;
            }

            d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                ? System.Windows.Media.VisualTreeHelper.GetParent(d)
                : LogicalTreeHelper.GetParent(d);
        }

        return null;
    }
}
