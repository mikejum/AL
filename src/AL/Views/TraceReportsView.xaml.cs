using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// «4. Трассировка» – отчёты пользователя (решения пользователя, 13.10.2026): копия SavedReportsView без «Показать»; двойной щелчок
/// и Enter – «Настроить» выделенного отчёта.
/// </summary>
public partial class TraceReportsView : UserControl
{
    public TraceReportsView()
    {
        InitializeComponent();
    }

    private TraceReportsViewModel? Vm => DataContext as TraceReportsViewModel;

    private void OnLoaded(object sender, RoutedEventArgs e) => Vm?.Reload();

    /// <summary>Двойной щелчок – только по строке (не по шапке и не по пустому месту).</summary>
    private void OnOpen(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source
            || ItemsControl.ContainerFromElement(sender as ItemsControl, source) is not DataGridRow)
        {
            return;
        }

        if (Vm is { Selected: not null } vm)
        {
            Open(vm);
        }
    }

    /// <summary>Двойной щелчок и Enter: в режиме выбора – «Выбрать», иначе – «Настроить» (14.10.2026).</summary>
    private static void Open(TraceReportsViewModel vm)
    {
        if (vm.IsPickMode)
        {
            vm.PickCommand.Execute(null);
        }
        else
        {
            vm.Configure(unbound: false);
        }
    }

    /// <summary>Множественное выделение – в модель (для «Объединить в составной отчёт» и «Выбрать»).</summary>
    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Vm is { } vm && sender is DataGrid grid)
        {
            vm.SelectedReports = grid.SelectedItems.OfType<AL.Services.SavedTraceReport>().ToList();
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && Vm is { Selected: not null } vm)
        {
            Open(vm);
            e.Handled = true;
        }
    }

    /// <summary>«Настроить»: выделенный отчёт; Ctrl+щелчок – без привязки (Ctrl+Enter – обычное нажатие, как в «Отчётах пользователя»).</summary>
    private void OnConfigure(object sender, RoutedEventArgs e)
    {
        var ctrl = !MainWindow.FromActionKey && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        Vm?.Configure(unbound: ctrl);
    }

    private void OnCombine(object sender, RoutedEventArgs e)
    {
        var ctrl = !MainWindow.FromActionKey && (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        Vm?.CombineCommand.Execute(ctrl);
    }

    /// <summary>«Добавить»: окно названия, затем – настройка нового отчёта (сразу, поверх окна названия).</summary>
    private void OnAdd(object sender, RoutedEventArgs e) => OpenAdd(copy: false);

    private void OnCopy(object sender, RoutedEventArgs e) => OpenAdd(copy: true);

    private void OpenAdd(bool copy)
    {
        if (Vm is not { } vm)
        {
            return;
        }

        var source = copy ? vm.Selected : null;
        if (copy && source is null) return;

        var panel = new TabbedAddPanel(
            vm.Shell,
            vm.Dialogs,
            "Добавить отчёт",
            new List<ObjectTab> { new(new List<FieldEntry> { new() { Name = "Название", Value = string.Empty } }, null, "Отчёт") },
            () => new List<FieldEntry> { new() { Name = "Название", Value = string.Empty } },
            "Название",
            operationFields: null,
            commit: (data, _) =>
            {
                var accepted = vm.CheckNewName(data.Count > 0 ? data[0].Fields.FirstOrDefault()?.Value : null);
                if (accepted is null)
                {
                    return false;
                }

                // НАСТРОЙКА – СРАЗУ ПОВЕРХ ОКНА НАЗВАНИЯ (решение пользователя, 15.10.2026: прежде окно названия закрывалось, на миг
                // показывался список, и лишь затем открывалась настройка – лишнее моргание). Окно названия закроется под ней.
                if (source is null) vm.StartNew(accepted); else vm.StartCopy(source, accepted);
                return true;
            },
            singleRecord: true,
            okText: "Сохранить",
            helpTopic: vm.HelpTopic);

        // МЕНЮ НЕ БЛОКИРУЕТСЯ (ошибка пользователя, 21.10.2026): настройка открывается изнутри окна названия и наследует его блокировку –
        // меню оставалось притушенным всю настройку, хотя сама настройка меню не блокирует. Уход по меню закроет обе.
        vm.Shell.ShowModal(panel, blocksMenu: false);
    }

    /// <summary>Переименование – окном правки записи, как в «Отчётах пользователя».</summary>
    private void OnEdit(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm)
        {
            return;
        }

        if (vm.Selected is not { } report)
        {
            vm.Dialogs.ShowMessage("Выберите отчёт.");
            return;
        }

        var fields = new List<FieldEntry> { new() { Name = "Название", Value = report.Name } };
        var panel = new TabbedAddPanel(
            vm.Shell,
            vm.Dialogs,
            "Изменить отчёт",
            new List<ObjectTab> { new(fields, null, "Отчёт") },
            () => new List<FieldEntry> { new() { Name = "Название", Value = string.Empty } },
            "Название",
            operationFields: null,
            commit: (data, _) => vm.ApplyRename(report, data.Count > 0 ? data[0].Fields.FirstOrDefault()?.Value : null),
            singleRecord: true,
            okText: "Сохранить",
            helpTopic: vm.HelpTopic);

        if (vm.Shell.ShowModal(panel) == true)
            GridSelectionSync.FocusSelected(Grid);
    }

    // ==================== ПОРЯДОК ПЕРЕТАСКИВАНИЕМ (решение пользователя, 22.10.2026) ====================

    private const string DragFormat = "AL.SavedTraceReport";
    private Point? _dragStart;
    private AL.Services.SavedTraceReport? _dragReport;

    private static AL.Services.SavedTraceReport? RowReport(object source, DataGrid grid)
        => source is DependencyObject d && ItemsControl.ContainerFromElement(grid, d) is DataGridRow { Item: AL.Services.SavedTraceReport r } ? r : null;

    /// <summary>Нажатие на строку – отсюда может начаться перетаскивание (выделение не трогаем).</summary>
    private void OnRowDown(object sender, MouseButtonEventArgs e)
    {
        _dragReport = RowReport(e.OriginalSource, Grid);
        _dragStart = _dragReport is null ? null : e.GetPosition(Grid);
    }

    /// <summary>Повели с нажатой кнопкой – тащится отчёт под мышью (один).</summary>
    private void OnRowMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragStart is not { } start || _dragReport is not { } report)
        {
            return;
        }

        var at = e.GetPosition(Grid);
        if (Math.Abs(at.X - start.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(at.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _dragStart = null;
        _dragReport = null;
        DragDrop.DoDragDrop(Grid, new DataObject(DragFormat, report), DragDropEffects.Move);
    }

    private void OnRowDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DragFormat) && RowReport(e.OriginalSource, Grid) is not null ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>Брошен на строку – отчёт встаёт на её место (вниз – за ней, вверх – перед ней).</summary>
    private void OnRowDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DragFormat) is AL.Services.SavedTraceReport dragged && RowReport(e.OriginalSource, Grid) is { } target)
        {
            e.Handled = true;
            Vm?.MoveOnto(dragged, target);
        }
    }
}
