using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// «Обмен», окно 3 — ручной ввод (открывается при пустом выборе объектов, указан только
/// контрагент). Пользователь вписывает названия и по одному числу — что отдаём и что получаем;
/// по «Обменяться» при будущей дате создаётся плановый обмен парами (−/+) у двух субъектов.
///
/// Курсор на ошибочное значение после сообщения ставит общий механизм (FieldFocusBehavior в
/// главном окне) по просьбе модели — окну для этого подключать ничего не нужно.
/// </summary>
public partial class ManualExchangeView : UserControl
{
    public ManualExchangeView() => InitializeComponent();

    private ManualExchangeViewModel? Vm => DataContext as ManualExchangeViewModel;

    private void OnOk(object sender, RoutedEventArgs e)
    {
        var vm = Vm;
        if (vm is null)
        {
            return;
        }

        // Зафиксировать правку текущих ячеек перед чтением значений.
        // ⚠️ И ТАБЛИЦЫ ТОЖЕ: вид «Таблица» правит те же поля, и незафиксированная ячейка в нём
        // пропала бы так же, как в форме.
        GiveTable?.CommitEdit(DataGridEditingUnit.Row, true);
        ReceiveTable?.CommitEdit(DataGridEditingUnit.Row, true);
        GiveGrid?.CommitEdit(DataGridEditingUnit.Row, true);
        ReceiveGrid?.CommitEdit(DataGridEditingUnit.Row, true);
        GiveOpGrid?.CommitEdit(DataGridEditingUnit.Row, true);
        ReceiveOpGrid?.CommitEdit(DataGridEditingUnit.Row, true);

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
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Vm?.Shell.CloseModal(false);

    /// <summary>Поле под курсором формы — модели, чтобы при листании курсор шёл за записью.</summary>
    private void OnFormCellChanged(object? sender, EventArgs e)
    {
        if (Vm is { } vm && sender is DataGrid grid)
        {
            vm.FocusedFieldName = grid.CurrentCell.Item is FieldEntry { IsReadOnly: false } f ? f.Name : null;
        }
    }

    /// <summary>
    /// Ins — добавить объект, как плюсик (решение пользователя; в «Добавить» так же). Ловится
    /// туннелем на всём окне, поэтому работает и из ячейки таблицы; в правке ячейки Ins ничего
    /// осмысленного не делает, так что перехват безопасен. Автоповтор пропускаем.
    /// </summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Insert || Keyboard.Modifiers != ModifierKeys.None || e.IsRepeat || Vm is not { } vm)
        {
            return;
        }

        if (!vm.AddRecordCommand.CanExecute(null))
        {
            return;
        }

        e.Handled = true;
        vm.AddRecordCommand.Execute(null);
    }

    /// <summary>Отклонить документ контрагента (режим рассмотрения): ответ «Отклонено» и закрыть окно.</summary>
    private void OnReject(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && vm.TryReject())
        {
            vm.Shell.CloseModal(true);
        }
    }
}
