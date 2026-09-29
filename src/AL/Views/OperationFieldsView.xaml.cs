using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;

namespace AL.Views;

public partial class OperationFieldsView : UserControl
{
    public OperationFieldsView() => InitializeComponent();

    private OperationFieldsViewModel? Vm => DataContext as OperationFieldsViewModel;

    private void OnLoaded(object sender, RoutedEventArgs e) => Vm?.EnsureLoaded();

    private void OnSave(object sender, RoutedEventArgs e) => CurrentObjectsView.SaveReport(DataContext);

    /// <summary>
    /// Правка поля — той же встроенной формой, что и добавление, но с одной
    /// записью и заполненным текущим значением.
    /// </summary>
    private void OnEditRecord(object sender, RoutedEventArgs e)
    {
        var vm = Vm;
        if (vm is null)
        {
            return;
        }

        var current = vm.EditTarget();
        if (current is null)
        {
            return; // причина уже показана
        }

        var fields = new List<FieldEntry>
        {
            new() { Name = OperationFieldsViewModel.FieldCaption, Value = current, IsRequired = true },
        };

        var panel = new TabbedAddPanel(
            vm.Shell,
            vm.Dialog,
            "Изменить свойство операции",
            new List<ObjectTab> { new(fields, null, "Запись № 1") },
            () => new List<FieldEntry>
            {
                new() { Name = OperationFieldsViewModel.FieldCaption, Value = string.Empty, IsRequired = true },
            },
            OperationFieldsViewModel.FieldCaption,
            operationFields: null,
            commit: (data, _) =>
            {
                var ok = vm.ApplyEdit(
                    data[0].Fields
                        .FirstOrDefault(f => f.Name == OperationFieldsViewModel.FieldCaption)?.Value ?? string.Empty);
                if (!ok)
                {
                    MarkRejected(data, OperationFieldsViewModel.FieldCaption, vm.RejectedName);
                }

                return ok;
            },
            singleRecord: true,

            // Помощь — та же, что у родительского окна (умолчание общей панели — «Добавить»).
            helpTopic: vm.HelpTopic);

        // Значок возврата в иерархию — как в окнах правки прочих справочников.
        if (vm.HasTree)
        {
            panel.GoToTree = vm.OpenTree;
        }

        vm.Shell.ShowModal(panel);

        // ОТЛОЖЕННЫЙ ПЕРЕХОД В ДЕРЕВО — только теперь, когда окно уже развернулось: открыть
        // его изнутри закрывающегося окна значило бы показать дерево поверх модального окна
        // (заблокированное меню, нет заголовка, отбирается фокус ввода).
        panel.RunPendingNavigation();
    }

    /// <summary>Связать свойство с дополнительным справочником.</summary>
    private void OnLink(object sender, RoutedEventArgs e) => Vm?.LinkSelected();

    /// <summary>Открыть дерево связанных таблиц (встроенным окном с «Назад»).</summary>
    private void OnTree(object sender, RoutedEventArgs e) => Vm?.OpenTree();

    private void OnDeleteRecord(object sender, RoutedEventArgs e) => Vm?.Delete();

    /// <summary>Скрыть/показать выбранное свойство (значок «глаз»).</summary>
    private void OnToggleVisibility(object sender, RoutedEventArgs e) => Vm?.ToggleVisibility();

    private void OnMoveUp(object sender, RoutedEventArgs e) => Vm?.MoveUp();

    private void OnMoveDown(object sender, RoutedEventArgs e) => Vm?.MoveDown();

    private void OnAddRecord(object sender, RoutedEventArgs e)
    {
        var vm = Vm;
        if (vm is null)
        {
            return;
        }

        List<FieldEntry> NewFields() => new()
        {
            new() { Name = OperationFieldsViewModel.FieldCaption, Value = string.Empty, IsRequired = true },
        };

        var tabs = new List<ObjectTab> { new(NewFields(), null, "Запись № 1") };

        var panel = new TabbedAddPanel(
            vm.Shell,
            vm.Dialog,
            "Добавить свойство операции",
            tabs,
            NewFields,
            OperationFieldsViewModel.FieldCaption,
            operationFields: null,
            commit: (data, _) =>
            {
                var ok = vm.AddFields(
                    data.Select(d => d.Fields
                            .FirstOrDefault(f => f.Name == OperationFieldsViewModel.FieldCaption)?.Value ?? string.Empty)
                        .ToList());
                if (!ok)
                {
                    MarkRejected(data, OperationFieldsViewModel.FieldCaption, vm.RejectedName);
                }

                return ok;
            },

            // Помощь — та же, что у родительского окна (умолчание общей панели — «Добавить»).
            helpTopic: vm.HelpTopic);

        // Значок возврата в иерархию — как в окнах добавления прочих справочников.
        if (vm.HasTree)
        {
            panel.GoToTree = vm.OpenTree;
        }

        vm.Shell.ShowModal(panel);

        // ОТЛОЖЕННЫЙ ПЕРЕХОД В ДЕРЕВО — только теперь, когда окно уже развернулось: открыть
        // его изнутри закрывающегося окна значило бы показать дерево поверх модального окна
        // (заблокированное меню, нет заголовка, отбирается фокус ввода).
        panel.RunPendingNavigation();
    }

    /// <summary>
    /// КУРСОР НА ОТВЕРГНУТОЕ НАЗВАНИЕ (общее правило «ошибка → курсор на значение»). Модель
    /// получает одни строки и полей формы не знает — она лишь называет имя (RejectedName); поле
    /// по нему находит окно и помечает ошибочным, а панель записи по пометке сама показывает
    /// нужный ярлык и открывает ячейку (TabbedAddPanel.OnOk). Из одинаковых имён неладно
    /// ПОСЛЕДНЕЕ: первое из них проверка приняла. Тем же пользуется окно свойств фаз.
    /// </summary>
    internal static void MarkRejected(
        IReadOnlyList<(IReadOnlyList<FieldEntry> Fields, System.Data.DataRowView? Source)> data,
        string caption, string? rejected)
    {
        if (rejected is null)
        {
            return;
        }

        var field = data
            .Select(d => d.Fields.FirstOrDefault(f => f.Name == caption))
            .LastOrDefault(f => f is not null && string.Equals(
                (f.Value ?? string.Empty).Trim(), rejected, System.StringComparison.OrdinalIgnoreCase));

        if (field is not null)
        {
            field.Invalid = true;
        }
    }
}
