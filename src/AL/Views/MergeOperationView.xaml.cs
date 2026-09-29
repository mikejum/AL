using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using AL.ViewModels;
using AL.Services;

namespace AL.Views;

/// <summary>
/// Встроенное окно «Соединить выбранные объекты в один». По «ОК» выполняется
/// соединение (через <see cref="MergeOperationViewModel"/>).
/// Важно: окно-оверлей ПЕРЕСОЗДАЁТСЯ при каждом показе сообщения (оверлей шелла подменяет
/// содержимое). Поэтому активную вкладку хранит ViewModel (<c>ActiveTab</c>, привязка к
/// SelectedIndex), а курсор после сообщения восстанавливается в <see cref="OnMergeLoaded"/>
/// по запомненной ячейке (<c>PendingFocusRow</c>/<c>PendingFocusField</c>).
/// Проверка ввода в «Было» выполняется во ViewModel при ЛЮБОМ изменении значения.
/// </summary>
public partial class MergeOperationView : UserControl
{
    public MergeOperationView() => InitializeComponent();

    /// <summary>
    /// При каждом создании/показе окна: если активна вкладка «Было» и запомнена правившаяся
    /// ячейка — вернуть в неё курсор и выделить значение. Иначе (по умолчанию — «Стало») —
    /// курсор в поле «Значение» первой строки нового объекта.
    /// </summary>
    private void OnMergeLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MergeOperationViewModel vm)
        {
            return;
        }

        BuildBeforePropertyColumns(vm);

        Dispatcher.BeginInvoke(new Action(() =>
        {
            // ПРОСЬБА МОДЕЛИ СТАРШЕ: после сообщения курсор ставит общий механизм (FieldFocus),
            // своим здесь лишь помешали бы (см. FieldFocus.Pending).
            if (FieldFocus.Pending)
            {
                return;
            }

            // Общий возврат на ошибку: если проверка записи пометила поле (окно
            // пересоздаётся при показе сообщения), курсор встаёт на него, а не на первое.
            if (EditFlow.FocusInvalid(this))
            {
                return;
            }

            if (vm.ActiveTab == 0)
            {
                RestoreBeforeFocus(vm);
            }
            else
            {
                FocusStaloFirst();
            }
        }), DispatcherPriority.Background);
    }

    /// <summary>
    /// Достроить в таблице «Было» столбцы пользовательских свойств справочника (только
    /// просмотр) — после столбца «Название», перед числами. Одноразово на экземпляр окна.
    /// </summary>
    private bool _beforeColumnsBuilt;

    private void BuildBeforePropertyColumns(MergeOperationViewModel vm)
    {
        if (_beforeColumnsBuilt)
        {
            return;
        }

        _beforeColumnsBuilt = true;

        var valueStyle = TryFindResource("FieldValueCell") as Style;

        // Свойства объекта справочника — после «Названия» (привязка по индексатору строки).
        var catalog = vm.CatalogPropertyColumns;
        if (catalog.Count > 0)
        {
            var nameIndex = -1;
            for (var i = 0; i < BeforeGrid.Columns.Count; i++)
            {
                if (Lang.Ru(BeforeGrid.Columns[i].Header as string) == "Название")
                {
                    nameIndex = i;
                    break;
                }
            }

            var at = (nameIndex < 0 ? BeforeGrid.Columns.Count - 3 : nameIndex) + 1;
            for (var i = 0; i < catalog.Count; i++)
            {
                BeforeGrid.Columns.Insert(at + i, new DataGridTextColumn
                {
                    Header = catalog[i],
                    Binding = new Binding($"[{catalog[i]}]"),
                    IsReadOnly = true,
                    Width = DataGridLength.Auto,
                    MinWidth = 80,
                    ElementStyle = valueStyle
                });
            }
        }
    }

    /// <summary>Курсор в поле «Значение» первой строки ярлыка «Стало», значение выделено.</summary>
    private void FocusStaloFirst()
    {
        if (FieldsGrid.Items.Count == 0)
        {
            return;
        }

        var valueColumn = FieldsGrid.Columns.Count > 1 ? FieldsGrid.Columns[1] : FieldsGrid.Columns[0];
        var first = FieldsGrid.Items[0];

        FieldsGrid.SelectedItem = first;
        FieldsGrid.CurrentCell = new DataGridCellInfo(first, valueColumn);
        FieldsGrid.ScrollIntoView(first);
        FieldsGrid.BeginEdit();
    }

    /// <summary>
    /// Вернуть курсор в правившуюся ячейку ярлыка «Было» (по запомненным строке и полю),
    /// открыть её на редактирование и выделить значение. Запрос — одноразовый.
    /// </summary>
    private void RestoreBeforeFocus(MergeOperationViewModel vm)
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

        // Нет запомненной ячейки (перешли на «Было» без ошибки) — просто первое значение.
        object item;
        DataGridColumn col;
        if (field is null)
        {
            item = formMode ? grid.Items[0] : grid.Items[0];
            col = grid.Columns.FirstOrDefault(c => !c.IsReadOnly)
                  ?? (grid.Columns.Count > 1 ? grid.Columns[1] : grid.Columns[0]);
        }
        else if (formMode)
        {
            // Форма: поле — это строка таблицы «Поле/Значение», значение — второй столбец.
            item = field;
            col = grid.Columns.Count > 1 ? grid.Columns[1] : grid.Columns[0];
        }
        else
        {
            // Таблица: строка — объект, поле — столбец с соответствующим заголовком.
            item = row ?? grid.Items[0];
            col = grid.Columns.FirstOrDefault(c => Lang.Ru(c.Header as string) == field.Name)
                  ?? (grid.Columns.Count > 1 ? grid.Columns[1] : grid.Columns[0]);
        }

        grid.SelectedItem = item;
        grid.CurrentCell = new DataGridCellInfo(item, col);
        grid.ScrollIntoView(item);
        grid.Focus();
        grid.BeginEdit(); // PreparingCellForEdit выделит значение
    }

    /// <summary>
    /// Клик по ярлыку «Стало», когда открыт «Было»: сначала фиксируем текущую правку «Было».
    /// Если ввод неверный — БЛОКИРУЕМ переключение (e.Handled): вкладка не переключается,
    /// а ViewModel откатит значение, покажет сообщение и запомнит ячейку для возврата курсора.
    /// </summary>
    private void OnStaloHeaderPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not MergeOperationViewModel vm || Tabs.SelectedIndex != 0)
        {
            return; // открыт не «Было» — блокировать нечего
        }

        BeforeGrid?.CommitEdit(DataGridEditingUnit.Row, true);
        BeforeFormGrid?.CommitEdit(DataGridEditingUnit.Row, true);

        if (vm.HasInvalidBefore)
        {
            e.Handled = true; // не даём переключиться на «Стало»
        }
    }

    /// <summary>Поля только для просмотра (числа и т.п.) редактировать нельзя.</summary>
    private void OnBeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        // Форма: строка — поле «Поле/Значение».
        if (e.Row?.Item is FieldEntry { IsReadOnly: true })
        {
            e.Cancel = true;
            return;
        }

        // Таблица «Было»: строка — объект, столбцы — Количество/Масса/Сумма.
        // Отсутствующую у объекта свойство (пустое поле) редактировать нельзя.
        if (e.Row?.Item is MergePartRowViewModel row)
        {
            var f = Lang.Ru(e.Column?.Header as string) switch
            {
                "Количество" => row.QtyField,
                "Масса" => row.MassField,
                "Номинал" => row.SumField,
                _ => null
            };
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

    /// <summary>
    /// ДО потери фокуса ячейки (Preview тунеллирует раньше ухода фокуса на кнопку) включаем
    /// режим сохранения: тогда откат неверного значения в «Было» не срабатывает — значение
    /// остаётся и помечается ошибочным.
    /// </summary>
    private void OnOkPreview(object sender, System.Windows.Input.MouseButtonEventArgs e)
        => (DataContext as MergeOperationViewModel)?.BeginSaveCommit();

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MergeOperationViewModel vm)
        {
            return;
        }

        // Режим сохранения уже включён в OnOkPreview (до потери фокуса). Подстраховка (клавиатура).
        vm.BeginSaveCommit();

        // Зафиксировать правки: при неверном вводе в «Было» проверка НЕ откатывает значение
        // (оставляет для правки), помечает поле; сообщение покажет FinishSaveCommit.
        FieldsGrid.CommitEdit(DataGridEditingUnit.Row, true);
        BeforeGrid?.CommitEdit(DataGridEditingUnit.Row, true);
        BeforeFormGrid?.CommitEdit(DataGridEditingUnit.Row, true);
        // НИЖНЯЯ ТАБЛИЦА — ТОЖЕ: в ней правятся свойства фаз и операции и стои́т строка
        // «Работа выполнена». Прочие окна свою нижнюю таблицу фиксируют, это отставало.
        OpFieldsGrid?.CommitEdit(DataGridEditingUnit.Row, true);

        if (vm.FinishSaveCommit())
        {
            // Неверный ввод — не сохраняем; курсор на ошибочную ячейку вернёт общий механизм.
            EditFlow.FocusInvalid(this);
            return;
        }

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
            // Общий механизм: вернуть курсор на ошибочное значение и выделить его.
            EditFlow.FocusInvalid(this);
        }
    }

    /// <summary>
    /// Клавиши на кнопках — как во втором окне «Добавить»: стрелка вверх и Shift+Tab
    /// возвращают В ТАБЛИЦУ, сразу на последнее значение и сразу в правку. Обычная
    /// навигация заводила по дороге на ярлыки и заголовки столбцов.
    /// </summary>
    private void OnOkKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Left:
                e.Handled = true;
                BackButton.Focus();
                break;

            case Key.Up:
                e.Handled = EditFlow.FocusLastValue(this);
                break;

            case Key.Tab when (Keyboard.Modifiers & ModifierKeys.Shift) != 0:
                e.Handled = true;
                BackButton.Focus();
                break;

            case Key.Tab:
                e.Handled = EditFlow.FocusFirstValue(this);
                break;
        }
    }

    private void OnBackKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Right:
                e.Handled = true;
                OkButton.Focus();
                break;

            case Key.Tab when (Keyboard.Modifiers & ModifierKeys.Shift) == 0:
                e.Handled = true;
                OkButton.Focus();
                break;

            case Key.Up:
            case Key.Tab:
                e.Handled = EditFlow.FocusLastValue(this);
                break;
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        if (DataContext is MergeOperationViewModel vm)
        {
            vm.Shell.CloseModal(false);
        }
    }

    /// <summary>
    /// Переключение вкладок: фиксируем возможную правку «Было». Если ввод неверный, проверка
    /// «по изменению значения» сама покажет сообщение и вернёт окно на «Было» (через ActiveTab).
    /// </summary>
    private void OnTabChanged(object sender, SelectionChangedEventArgs e)
    {
        // Игнорируем всплывающие SelectionChanged от вложенных таблиц.
        if (!ReferenceEquals(sender, e.OriginalSource))
        {
            return;
        }

        // ОТЛОЖЕННО, и это обязательно. Смена ярлыка может прийтись на проход разметки
        // (её вызывает привязка ActiveTab), а DataGrid.CommitEdit внутри работает через
        // Dispatcher.Invoke — на приостановленном диспетчере это падает исключением
        // «нельзя, пока работа диспетчера приостановлена». Фиксируем правку следующим
        // тактом, когда разметка закончена.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            BeforeGrid?.CommitEdit(DataGridEditingUnit.Row, true);
            BeforeFormGrid?.CommitEdit(DataGridEditingUnit.Row, true);
        }), DispatcherPriority.Background);
    }
}
