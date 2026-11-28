using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AL.ViewModels;

namespace AL.Views;

/// <summary>«5. Формы» – список форм (решения пользователя, 14.10.2026): двойной щелчок и Enter – «Открыть».</summary>
public partial class FormsView : UserControl
{
    public FormsView()
    {
        InitializeComponent();
        RowReorder.Attach<AL.Services.SavedForm>(Grid, (dragged, target) => Vm?.MoveOnto(dragged, target));   // порядок перетаскиванием (23.10.2026)
    }

    private FormsViewModel? Vm => DataContext as FormsViewModel;

    private void OnLoaded(object sender, RoutedEventArgs e) => Vm?.Reload();

    /// <summary>«Настроить»: с Ctrl – новая форма без имени (Ctrl+Enter – обычное нажатие, как у «Отчётов пользователя»).</summary>
    private void OnConfigure(object sender, RoutedEventArgs e)
    {
        var ctrl = !MainWindow.FromActionKey && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        Vm?.Configure(unbound: ctrl);
    }

    /// <summary>Двойной щелчок – только по строке: «Показать».</summary>
    private void OnOpen(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source
            || ItemsControl.ContainerFromElement(sender as ItemsControl, source) is not DataGridRow)
        {
            return;
        }

        if (Vm is { Selected: not null } vm)
        {
            vm.Show();
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && Vm is { Selected: not null } vm)
        {
            vm.Show();
            e.Handled = true;
        }
    }

    /// <summary>«Добавить»: окно названия, затем – лист новой формы (после закрытия окна названия).</summary>
    private void OnAdd(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm)
        {
            return;
        }

        // Окно названия – общее с первым сохранением формы без имени (FormNameWindow).
        if (FormNameWindow.Ask(vm.Shell, vm.Dialogs, vm.HelpTopic) is { } accepted)
        {
            vm.StartNew(accepted);
        }
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        if (Vm is not { Selected: { } source } vm) return;
        if (FormNameWindow.Ask(vm.Shell, vm.Dialogs, vm.HelpTopic) is { } name)
            vm.StartCopy(source, name);
    }

    /// <summary>«Сохранить в PDF» – снимок выделенной формы (этап 2).</summary>
    private void OnExportPdf(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm)
        {
            return;
        }

        if (vm.Selected is not { } form)
        {
            vm.Dialogs.ShowMessage(AL.Services.Lang.T("Выберите форму."));
            return;
        }

        if (FormPdfDialog.Ask(form.Name) is { } path)
        {
            vm.ExportPdf(form, path);
        }
    }

    /// <summary>Переименование – окном правки записи.</summary>
    private void OnEdit(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm)
        {
            return;
        }

        if (vm.Selected is not { } form)
        {
            vm.Dialogs.ShowMessage(AL.Services.Lang.T("Выберите форму."));
            return;
        }

        var fields = new List<FieldEntry> { new() { Name = "Название", Value = form.Name } };
        var panel = new TabbedAddPanel(
            vm.Shell,
            vm.Dialogs,
            "Переименовать форму",
            new List<ObjectTab> { new(fields, null, "Форма") },
            () => new List<FieldEntry> { new() { Name = "Название", Value = string.Empty } },
            "Название",
            operationFields: null,
            commit: (data, _) => vm.ApplyRename(form, data.Count > 0 ? data[0].Fields.FirstOrDefault()?.Value : null),
            singleRecord: true,
            okText: "Сохранить",
            helpTopic: vm.HelpTopic);

        vm.Shell.ShowModal(panel);
    }
}
