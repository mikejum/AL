using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AL.Data;
using AL.ViewModels;
using AL.Services;

namespace AL.Views;

/// <summary>
/// Встроенное окно «Удалить объекты из базы» (без ярлыков). По «ОК» выполняется удаление
/// (через <see cref="DeleteOperationViewModel"/>). Окно-оверлей ПЕРЕСОЗДАЁТСЯ при каждом
/// показе сообщения; правившаяся ячейка верхней таблицы запоминается во ViewModel и курсор
/// восстанавливается в <see cref="OnDeleteLoaded"/>. Проверка ввода выполняется во
/// ViewModel при ЛЮБОМ изменении значения.
/// </summary>
public partial class DeleteOperationView : UserControl
{
    public DeleteOperationView() => InitializeComponent();

    /// <summary>
    /// При каждом создании/показе окна: если запомнена правившаяся ячейка (после сообщения о
    /// неверном вводе) — вернуть в неё курсор и выделить значение; иначе — курсор в первое
    /// правимое значение верхней таблицы.
    /// </summary>
    private void OnDeleteLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is ExchangeOperationViewModel exchange)
        {
            CatalogPropColumns.Insert(BeforeGrid, exchange.CatalogPropertyColumns);
            return;
        }
        if (DataContext is not DeleteOperationViewModel vm)
        {
            return;
        }

        // Свойства объекта (место хранения – первым) – столбцами и в таблице, как в прочих окнах действий (21.10.2026).
        CatalogPropColumns.Insert(BeforeGrid, vm.CatalogPropertyColumns);

        // ПРОСЬБА МОДЕЛИ СТАРШЕ: после сообщения об ошибке курсор ставит общий механизм
        // (FieldFocus) — своим здесь лишь помешали бы (см. FieldFocus.Pending).
        if (FieldFocus.Pending)
        {
            return;
        }

        Dispatcher.BeginInvoke(new Action(() => RestoreBeforeFocus(vm)), DispatcherPriority.Background);
    }

    /// <summary>
    /// Вернуть курсор в правившуюся ячейку верхней таблицы (по запомненным строке и полю),
    /// открыть её на редактирование и выделить значение. Запрос — одноразовый.
    /// </summary>
    private void RestoreBeforeFocus(DeleteOperationViewModel vm)
    {
        var field = vm.PendingFocusField;
        var row = vm.PendingFocusRow;
        vm.ClearPendingFocus();

        var formMode = vm.BeforeIsFormMode;
        DataGrid? grid = formMode ? BeforeFormGrid : BeforeGrid;
        if (grid is null || grid.Items.Count == 0)
        {
            return;
        }

        object item;
        DataGridColumn col;
        if (field is null)
        {
            item = grid.Items[0];
            col = grid.Columns.FirstOrDefault(c => !c.IsReadOnly)
                  ?? (grid.Columns.Count > 1 ? grid.Columns[1] : grid.Columns[0]);
        }
        else if (formMode)
        {
            item = field;
            col = grid.Columns.Count > 1 ? grid.Columns[1] : grid.Columns[0];
        }
        else
        {
            item = row ?? grid.Items[0];
            col = grid.Columns.FirstOrDefault(c => Lang.Ru(c.Header as string) == field.Name)
                  ?? (grid.Columns.Count > 1 ? grid.Columns[1] : grid.Columns[0]);
        }

        grid.SelectedItem = item;
        grid.CurrentCell = new DataGridCellInfo(item, col);
        grid.ScrollIntoView(item);
        grid.Focus();
        grid.BeginEdit();
    }

    /// <summary>Поля только для просмотра редактировать нельзя.</summary>
    private void OnBeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        // Форма: строка — поле «Поле/Значение».
        if (e.Row?.Item is FieldEntry { IsReadOnly: true })
        {
            e.Cancel = true;
            return;
        }

        // Таблица: строка — объект, столбцы — Количество/Масса/Сумма.
        // Отсутствующую у объекта свойство (пустое поле) редактировать нельзя.
        if (e.Row?.Item is MergePartRowViewModel row)
        {
            // Поле — по перечню измерителей (этап 3, 27.09.2026): и К, М, Н, и О, Д, П.
            var f = Measures.ByShortOrField(Lang.Ru(e.Column?.Header as string)) is { } measure ? row.FieldOf(measure) : null;
            if (f is { IsReadOnly: true })
            {
                e.Cancel = true;
            }
        }
    }

    /// <summary>При входе в правку — выделить весь текст ячейки.</summary>
    private void OnPreparingCellForEdit(object? sender, DataGridPreparingCellForEditEventArgs e)
    {
        if (e.EditingElement is TextBox tb)
        {
            tb.Focus();
            tb.SelectAll();
        }
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (DataContext is ExchangeOperationViewModel exchange)
        {
            CommitTransfer(exchange);
            return;
        }
        if (DataContext is not DeleteOperationViewModel vm)
        {
            return;
        }

        // Зафиксировать правки во всех таблицах; при неверном вводе проверка «по изменению
        // значения» выставит HasInvalidBefore (и отложит откат с сообщением).
        OpFieldsGrid.CommitEdit(DataGridEditingUnit.Row, true);
        BeforeGrid?.CommitEdit(DataGridEditingUnit.Row, true);
        BeforeFormGrid?.CommitEdit(DataGridEditingUnit.Row, true);

        if (vm.HasInvalidBefore)
        {
            return; // неверный ввод — удаление не выполняем, остаёмся в окне
        }

        // КУРСОР ОЖИДАНИЯ НА ВРЕМЯ ЗАПИСИ. Операция идёт в базу одной транзакцией и на
        // большом хозяйстве занимает заметное время; без часов окно выглядит замершим, и
        // пользователь жмёт кнопку второй раз.
        // ШАБЛОН (решение пользователя, 22.10.2026): название занято – вопрос о перезаписи до записи; «Нет» – шаблон пропускается.
        var template = TemplateSaveBox.Begin(this);
        if (!template.CanProceed) return;

        bool ok;
        AL.Data.DbCounter.WriteStarts(GetType().Name);   // счётчик обращений к базе: ввод и запись – разными строками журнала
        using (AL.Services.UiBusy.Scope())
        {
            ok = vm.TryCommit();
        }

        if (ok)
        {
            template.Complete();
            vm.Shell.CloseModal(true);
        }
        else
        {
            EditFlow.FocusInvalid(this);
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        if (DataContext is ExchangeOperationViewModel exchange) exchange.Shell.CloseModal(false);
        if (DataContext is DeleteOperationViewModel vm)
        {
            vm.Shell.CloseModal(false);
        }
    }

    private void OnOkPreview(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (DataContext is ExchangeOperationViewModel exchange) exchange.BeginSaveCommit();
    }

    private void CommitTransfer(ExchangeOperationViewModel vm)
    {
        vm.TemplateName = TemplateBox.TemplateName;
        vm.BeginSaveCommit();
        EditFlow.CommitAllEdits(this);
        if (vm.FinishSaveCommit()) { EditFlow.FocusInvalid(this); return; }
        var deferred = vm.DeferWrite || vm.GiveSwitch is { Collects: true };
        var template = !deferred || vm.FinalCommit ? TemplateSaveBox.Begin(this) : TemplateSaving.Pending.None;
        if (!template.CanProceed) return;
        bool ok;
        using (AL.Services.UiBusy.Scope()) ok = vm.TryCommit();
        if (!ok) { EditFlow.FocusInvalid(this); return; }
        FieldErrorGate.Disarm();
        if (deferred) vm.DeferredTemplate = template;
        else
        {
            template.Complete();
            AL.Services.Exchange.DealFlow.SendNew();
        }
        vm.Shell.CloseModal(true);
    }

    /// <summary>Список кнопки «Удалить» новой кнопки «1. Объекты» (27.10.2026).</summary>
    private void OnGiveList(object sender, RoutedEventArgs e)
    {
        if (DataContext is IGiveWindow window)
        {
            GiveMenu.Open(OkButton, GiveArrow, window);
        }
    }
}
