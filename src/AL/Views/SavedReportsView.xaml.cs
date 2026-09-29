using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AL.ViewModels;

namespace AL.Views;

public partial class SavedReportsView : UserControl
{
    public SavedReportsView()
    {
        InitializeComponent();
    }

    private SavedReportsViewModel? Vm => DataContext as SavedReportsViewModel;

    private void OnLoaded(object sender, RoutedEventArgs e) => Vm?.Reload();

    private void OnShow(object sender, MouseButtonEventArgs e)
    {
        // ТОЛЬКО ПО СТРОКЕ. Двойной щелчок всплывает и с ШАПКИ (а по ней щёлкают дважды, когда
        // меняют порядок сортировки), и с пустого места под последней строкой — и открывал отчёт
        // там, где пользователь его не просил.
        if (e.OriginalSource is not DependencyObject source
            || ItemsControl.ContainerFromElement(sender as ItemsControl, source) is not DataGridRow)
        {
            return;
        }

        if (Vm is { Selected: { } report } vm && vm.ShowCommand.CanExecute(report))
        {
            vm.ShowCommand.Execute(report);
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Vm is { Selected: { } report } vm && vm.ShowCommand.CanExecute(report))
        {
            vm.ShowCommand.Execute(report);
            e.Handled = true;
        }
    }

    /// <summary>Переименование — через тот же механизм правки записи, что и в справочниках
    /// (отдельное окно в табличной форме).</summary>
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
            commit: (data, _) =>
            {
                var newName = data.Count > 0 ? data[0].Fields.FirstOrDefault()?.Value : null;
                return vm.ApplyRename(report, newName);
            },
            singleRecord: true,
            okText: "Сохранить",

            // ПОМОЩЬ — ТА ЖЕ, ЧТО У РОДИТЕЛЬСКОГО ОКНА (замечание пользователя). Без этого
            // окно правки берёт умолчание общей панели — «Добавить», главу совсем не о том.
            // Берём тему у самой страницы, а не строкой: переименуют главу — окно не отстанет.
            helpTopic: vm.HelpTopic);

        vm.Shell.ShowModal(panel);
    }
}
