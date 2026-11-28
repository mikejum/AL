using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AL.ViewModels;

namespace AL.Views;

/// <summary>«Шаблоны» (решения пользователя, 22.10.2026; с 23.10.2026 – встроенное окно «1. Объекты»): двойной щелчок и Enter – «Повторить»; порядок – и перетаскиванием.</summary>
public partial class TemplatesView : UserControl
{
    public TemplatesView()
    {
        InitializeComponent();
    }

    private TemplatesViewModel? Vm => DataContext as TemplatesViewModel;

    private void OnLoaded(object sender, RoutedEventArgs e) => Vm?.Reload();

    private void OnBack(object sender, RoutedEventArgs e) => Vm?.Shell.CloseModal(false);

    private void OnCombine(object sender, RoutedEventArgs e)
    {
        var ctrl = !MainWindow.FromActionKey && (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        Vm?.CombineCommand.Execute(ctrl);
    }

    /// <summary>Двойной щелчок – только по строке.</summary>
    private void OnOpen(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source
            && ItemsControl.ContainerFromElement(sender as ItemsControl, source) is DataGridRow
            && Vm is { Selected: not null } vm)
        {
            vm.RepeatCommand.Execute(null);
        }
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Vm is { } vm && sender is DataGrid grid)
        {
            vm.SelectedRows = grid.SelectedItems.OfType<TemplateRow>().ToList();
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && Vm is { Selected: not null } vm)
        {
            vm.RepeatCommand.Execute(null);
            e.Handled = true;
        }
    }

    /// <summary>Переименование – окном правки записи, как в «4. Трассировка».</summary>
    private void OnEdit(object sender, RoutedEventArgs e) => OpenNameBox(copy: false);

    private void OnCopy(object sender, RoutedEventArgs e) => OpenNameBox(copy: true);

    private void OpenNameBox(bool copy)
    {
        if (Vm is not { } vm)
        {
            return;
        }

        if (vm.Selected is not { } row)
        {
            vm.Dialogs.ShowMessage(AL.Services.Lang.T("Выберите шаблон."));
            return;
        }

        var fields = new List<FieldEntry> { new() { Name = "Название", Value = copy ? string.Empty : row.Name } };
        var panel = new TabbedAddPanel(
            vm.Shell,
            vm.Dialogs,
            copy ? "Копировать шаблон" : "Переименовать шаблон",
            new List<ObjectTab> { new(fields, null, "Шаблон") },
            () => new List<FieldEntry> { new() { Name = "Название", Value = string.Empty } },
            "Название",
            operationFields: null,
            commit: (data, _) =>
            {
                var name = data.Count > 0 ? data[0].Fields.FirstOrDefault()?.Value : null;
                return copy ? vm.ApplyCopy(row.Template, name) : vm.ApplyRename(row.Template, name);
            },
            singleRecord: true,
            okText: "Сохранить",
            helpTopic: vm.HelpTopic);

        vm.Shell.ShowModal(panel);
    }

    // ==================== ПОРЯДОК ПЕРЕТАСКИВАНИЕМ (как в «4. Трассировка») ====================

    private const string DragFormat = "AL.OperationTemplate";
    private Point? _dragStart;
    private TemplateRow? _dragRow;

    private static TemplateRow? RowOf(object source, DataGrid grid)
        => source is DependencyObject d && ItemsControl.ContainerFromElement(grid, d) is DataGridRow { Item: TemplateRow r } ? r : null;

    private void OnRowDown(object sender, MouseButtonEventArgs e)
    {
        _dragRow = Vm is { IsListMode: true } ? RowOf(e.OriginalSource, Grid) : null;
        _dragStart = _dragRow is null ? null : e.GetPosition(Grid);
    }

    private void OnRowMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragStart is not { } start || _dragRow is not { } row)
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
        _dragRow = null;
        DragDrop.DoDragDrop(Grid, new DataObject(DragFormat, row), DragDropEffects.Move);
    }

    private void OnRowDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DragFormat) && RowOf(e.OriginalSource, Grid) is not null ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnRowDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DragFormat) is TemplateRow dragged && RowOf(e.OriginalSource, Grid) is { } target)
        {
            e.Handled = true;
            Vm?.MoveOnto(dragged, target);
        }
    }
}
