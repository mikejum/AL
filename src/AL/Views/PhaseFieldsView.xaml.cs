using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;

namespace AL.Views;

public partial class PhaseFieldsView : UserControl
{
    public PhaseFieldsView() => InitializeComponent();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is PhaseFieldsViewModel vm)
        {
            vm.EnsureLoaded();
        }
    }

    /// <summary>
    /// Сторона, к которой относится действие: если элемент лежит внутри ярлыка
    /// (например, двойной клик по таблице) — его сторона; иначе — активный ярлык
    /// (для общих кнопок над ярлыками).
    /// </summary>
    private PhaseFieldSideViewModel? Side(object sender)
        => (sender as FrameworkElement)?.DataContext as PhaseFieldSideViewModel
           ?? (DataContext as PhaseFieldsViewModel)?.ActiveSide;

    private void OnAddRecord(object sender, RoutedEventArgs e)
    {
        var side = Side(sender);
        if (side is not null)
        {
            OpenAdd(side);
        }
    }

    private void OnSave(object sender, RoutedEventArgs e) => CurrentObjectsView.SaveReport(DataContext);

    private void OnEditRecord(object sender, RoutedEventArgs e)
    {
        var side = Side(sender);
        if (side is not null)
        {
            OpenEdit(side);
        }
    }

    /// <summary>Связать свойство с дополнительным справочником.</summary>
    /// <summary>Связать свойство фазы с дополнительным справочником.</summary>
    private void OnLink(object sender, RoutedEventArgs e) => Side(sender)?.LinkSelected();

    private void OnDeleteRecord(object sender, RoutedEventArgs e) => Side(sender)?.Delete();

    /// <summary>Скрыть/показать выбранное свойство (значок «глаз»).</summary>
    private void OnToggleVisibility(object sender, RoutedEventArgs e) => Side(sender)?.ToggleVisibility();

    private void OnMoveUp(object sender, RoutedEventArgs e) => Side(sender)?.MoveUp();

    private void OnMoveDown(object sender, RoutedEventArgs e) => Side(sender)?.MoveDown();

    /// <summary>Открыть дерево связанных таблиц (встроенным окном с «Назад»).</summary>
    private void OnTree(object sender, RoutedEventArgs e)
        => (DataContext as PhaseFieldsViewModel)?.OpenTree();

    /// <summary>Открыть встроенную форму добавления свойств (с ярлыками, как в базе).</summary>
    private static void OpenAdd(PhaseFieldSideViewModel side)
    {
        List<FieldEntry> NewFields() => new()
        {
            new() { Name = PhaseFieldSideViewModel.FieldCaption, Value = string.Empty, IsRequired = true },
        };

        var tabs = new List<ObjectTab> { new(NewFields(), null, "Запись № 1") };
        var header = side.IsExpense
            ? "Добавить свойство фазы (по расходу)"
            : "Добавить свойство фазы (по приходу)";

        var panel = new TabbedAddPanel(
            side.Shell,
            side.Dialog,
            header,
            tabs,
            NewFields,
            PhaseFieldSideViewModel.FieldCaption,
            operationFields: null,
            commit: (data, _) =>
            {
                var ok = side.AddCharacteristics(
                    data.Select(d => d.Fields
                            .FirstOrDefault(f => f.Name == PhaseFieldSideViewModel.FieldCaption)?.Value ?? string.Empty)
                        .ToList());
                if (!ok)
                {
                    // Курсор на отвергнутое имя — тем же путём, что у свойств операции.
                    OperationFieldsView.MarkRejected(data, PhaseFieldSideViewModel.FieldCaption, side.RejectedName);
                }

                return ok;
            },
            hideTabs: true, // справочник: ярлыки «Было»/«Станет» тут ни к чему

            // ПОМОЩЬ — ТА ЖЕ, ЧТО У РОДИТЕЛЬСКОГО ОКНА (тему кладёт в сторону сама страница).
            // Без этого окно берёт умолчание общей панели — «Добавить», главу совсем не о том
            // (замечено пользователем на «Отчётах пользователя»).
            helpTopic: side.HelpTopic);

        // Значок возврата в иерархию — как в окнах добавления прочих справочников.
        if (side.HasTree)
        {
            panel.GoToTree = side.OpenTree;
        }

        side.Shell.ShowModal(panel);

        // ОТЛОЖЕННЫЙ ПЕРЕХОД В ДЕРЕВО — только теперь, когда окно уже развернулось: открыть
        // его изнутри закрывающегося окна значило бы показать дерево поверх модального окна
        // (заблокированное меню, нет заголовка, отбирается фокус ввода).
        panel.RunPendingNavigation();
    }

    /// <summary>
    /// Правка свойства — той же встроенной формой, что и добавление, но с
    /// одной записью и заполненным текущим значением.
    /// </summary>
    private static void OpenEdit(PhaseFieldSideViewModel side)
    {
        var current = side.EditTarget();
        if (current is null)
        {
            return; // причина уже показана
        }

        List<FieldEntry> NewFields() => new()
        {
            new() { Name = PhaseFieldSideViewModel.FieldCaption, Value = string.Empty, IsRequired = true },
        };

        var fields = new List<FieldEntry>
        {
            new() { Name = PhaseFieldSideViewModel.FieldCaption, Value = current, IsRequired = true },
        };

        var header = side.IsExpense
            ? "Изменить свойство фазы (по расходу)"
            : "Изменить свойство фазы (по приходу)";

        var panel = new TabbedAddPanel(
            side.Shell,
            side.Dialog,
            header,
            new List<ObjectTab> { new(fields, null, "Запись № 1") },
            NewFields,
            PhaseFieldSideViewModel.FieldCaption,
            operationFields: null,
            commit: (data, _) =>
            {
                var ok = side.ApplyEdit(
                    data[0].Fields
                        .FirstOrDefault(f => f.Name == PhaseFieldSideViewModel.FieldCaption)?.Value ?? string.Empty);
                if (!ok)
                {
                    OperationFieldsView.MarkRejected(data, PhaseFieldSideViewModel.FieldCaption, side.RejectedName);
                }

                return ok;
            },
            singleRecord: true,

            // Помощь — та же, что у родительского окна (умолчание общей панели — «Добавить»).
            helpTopic: side.HelpTopic);

        // Значок возврата в иерархию — как в окнах правки прочих справочников.
        if (side.HasTree)
        {
            panel.GoToTree = side.OpenTree;
        }

        side.Shell.ShowModal(panel);

        // ОТЛОЖЕННЫЙ ПЕРЕХОД В ДЕРЕВО — только теперь, когда окно уже развернулось: открыть
        // его изнутри закрывающегося окна значило бы показать дерево поверх модального окна
        // (заблокированное меню, нет заголовка, отбирается фокус ввода).
        panel.RunPendingNavigation();
    }
}
