using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AL.ViewModels;

namespace AL.Views;

/// <summary>Окно операции «Исправить»: детализация справочно, свойства — на правку.</summary>
public partial class CorrectOperationView : UserControl
{
    public CorrectOperationView() => InitializeComponent();

    private CorrectOperationViewModel? Vm => DataContext as CorrectOperationViewModel;

    private void OnCorrectLoaded(object sender, RoutedEventArgs e) => BeginEditActive();

    /// <summary>Редактируемая таблица второй группы: «Станет» правится, «Было» — только чтение.</summary>
    private DataGrid? ActiveGrid => LowerTabs.SelectedIndex == 1 ? AfterGrid : null;

    /// <summary>
    /// Поставить курсор в значение верхнего поля активной («Станет») таблицы и открыть правку —
    /// тогда у редактируемого поля появляется рамка. На «Было» правки нет (только чтение).
    /// </summary>
    private void BeginEditActive()
    {
        var grid = ActiveGrid;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            // Окно могли уже закрыть («Назад») до отложенного вызова — тогда таблицы нет. А после
            // сообщения об ошибке курсор ставит общий механизм (FieldFocus) — своим помешали бы.
            if (grid is null || !grid.IsLoaded || grid.Items.Count == 0 || FieldFocus.Pending)
            {
                return;
            }

            var valueColumn = grid.Columns.Count > 1 ? grid.Columns[1] : grid.Columns[0];
            var first = grid.Items[0];

            grid.SelectedItem = first;
            grid.CurrentCell = new DataGridCellInfo(first, valueColumn);
            grid.ScrollIntoView(first);
            grid.BeginEdit();
        }), DispatcherPriority.Background);
    }

    /// <summary>
    /// Смена вкладки нижней таблицы (Было/Станет). Реагируем только на СВОЙ TabControl —
    /// событие всплывает и от вложенных таблиц. Правку прежней вкладки фиксируем, на новой —
    /// открываем (рамка редактируемого поля).
    /// </summary>
    private void OnLowerTabChanged(object sender, SelectionChangedEventArgs e)
    {
        // Реагируем только на СВОЙ TabControl (событие всплывает и от вложенных таблиц) и
        // только пока окно живо: при закрытии («Назад») индекс сбрасывается из-за отвязки
        // привязки, и правку фиксировать нельзя — диспетчер в этот момент приостановлен.
        if (!ReferenceEquals(e.OriginalSource, LowerTabs) || !IsLoaded || Vm is null)
        {
            return;
        }

        try
        {
            AfterGrid?.CommitEdit(DataGridEditingUnit.Row, true);
            CorrectionGrid?.CommitEdit(DataGridEditingUnit.Row, true);
        }
        catch (InvalidOperationException)
        {
            return; // диспетчер приостановлён (идёт закрытие окна) — правку не трогаем
        }

        BeginEditActive();
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        var vm = Vm;
        if (vm is null)
        {
            return;
        }

        // Зафиксировать правку ячейки в обеих редактируемых таблицах («Станет» и «Операция
        // исправления»), если курсор остался в ней.
        AfterGrid?.CommitEdit(DataGridEditingUnit.Row, true);
        CorrectionGrid?.CommitEdit(DataGridEditingUnit.Row, true);

        // КУРСОР ОЖИДАНИЯ НА ВРЕМЯ ЗАПИСИ. Операция идёт в базу одной транзакцией и на
        // большом хозяйстве занимает заметное время; без часов окно выглядит замершим, и
        // пользователь жмёт кнопку второй раз.
        bool ok;
        using (AL.Services.UiBusy.Scope())
        {
            ok = vm.TryCommit();
        }

        if (ok)
        {
            vm.Shell.CloseModal(true);
        }
        else
        {
            EditFlow.FocusInvalid(this);
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        // Снять правку с обеих таблиц ДО закрытия: иначе разбираемая при закрытии таблица,
        // оставшаяся в правке, роняет «диспетчер приостановлён». Отмена — не фиксируем.
        try
        {
            AfterGrid?.CancelEdit(DataGridEditingUnit.Row);
            CorrectionGrid?.CancelEdit(DataGridEditingUnit.Row);
        }
        catch (InvalidOperationException)
        {
            // Уже в процессе закрытия — не мешаем.
        }

        Vm?.Shell.CloseModal(false);
    }
}
