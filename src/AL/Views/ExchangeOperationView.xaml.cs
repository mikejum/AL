using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using AL.ViewModels;
using AL.Services;

namespace AL.Views;

/// <summary>
/// Окно операции «Обменять». Состояние (активный ярлык, запрошенный возврат курсора)
/// хранится во ViewModel: окно пересоздаётся при каждом показе сообщения, поэтому
/// после отката неверного ввода представление восстанавливает ярлык и ячейку само.
/// </summary>
public partial class ExchangeOperationView : UserControl
{
    public ExchangeOperationView() => InitializeComponent();

    private ExchangeOperationViewModel? Vm => DataContext as ExchangeOperationViewModel;

    private bool _propColumnsBuilt;

    private void OnExchangeLoaded(object sender, RoutedEventArgs e)
    {
        var vm = Vm;
        if (vm is null)
        {
            return;
        }

        BuildPropColumns(vm);

        // ПУСТАЯ ФОРМА «СТАНЕТ» — БЕЗ СТОЛБЦА ИМЁН (общее правило Системы). Получать в
        // односторонней передаче нечего, значений там нет и не будет, и одни малиновые имена
        // полей обещали бы человеку то, чего не случится. Ставим здесь: столбцы таблицы к
        // дереву разметки не принадлежат, и привязка к ним не доходит.
        if (AfterFormNameColumn is not null)
        {
            AfterFormNameColumn.Visibility = vm.HasAfter ? Visibility.Visible : Visibility.Collapsed;
        }
        ApplySideTabs(vm);
        Dispatcher.BeginInvoke(new Action(() =>
        {
            // ПРОСЬБА МОДЕЛИ СТАРШЕ: после сообщения курсор ставит общий механизм (FieldFocus),
            // своим здесь лишь помешали бы (см. FieldFocus.Pending).
            if (FieldFocus.Pending)
            {
                return;
            }

            // Общий возврат на ошибочную ячейку (по пометке поля) имеет приоритет; если пометок
            // нет — прежний RestoreFocus (по запомненной ячейке).
            if (!EditFlow.FocusInvalid(this))
            {
                RestoreFocus(vm);
            }
        }), DispatcherPriority.Background);
    }

    /// <summary>
    /// ПОСТАВИТЬ ЯРЛЫКИ УЧАСТНИКОВ на выбранного участника (по умолчанию — субъект).
    ///
    /// Привязка номера ярлыка односторонняя, и одной её мало: TabControl сам объявляет выбранным
    /// нулевой ярлык, когда ярлыки к нему только добавляются, — а это происходит ПОСЛЕ того, как
    /// привязка передала своё значение (в разметке свойства элемента задаются раньше его детей).
    /// Во втором действии нулевой — контрагент, и окно открывалось бы на нём.
    ///
    /// SetCurrentValue, а не присваивание: присваивание СНЯЛО БЫ одностороннюю привязку, и
    /// ярлыки перестали бы следовать друг за другом.
    /// </summary>
    private void ApplySideTabs(ExchangeOperationViewModel vm)
    {
        // ЯРЛЫКОВ УЧАСТНИКОВ БОЛЬШЕ НЕТ: свойства обеих фаз лежат в нижней таблице действия
        // (см. разметку). Метод оставлен пустым — его зовут из нескольких мест, и вернуть
        // ярлыки, если они понадобятся, проще сюда же.
    }

    /// <summary>
    /// Достроить в обеих таблицах столбцы пользовательских свойств справочника (общий приём)
    /// после «Названия» — только просмотр: в обмене обе стороны это существующие объекты
    /// (свои и контрагента), новых имён не бывает. Одноразово на окно.
    /// </summary>
    private void BuildPropColumns(ExchangeOperationViewModel vm)
    {
        if (_propColumnsBuilt)
        {
            return;
        }

        _propColumnsBuilt = true;

        // Свойства объекта справочника — после «Названия» (только просмотр).
        AddPropColumns(BeforeGrid, vm.CatalogPropertyColumns, "Название", "CatalogProps", readOnly: true);
        AddPropColumns(AfterGrid, vm.CatalogPropertyColumns, "Название", "CatalogProps", readOnly: true);
    }

    private static void AddPropColumns(DataGrid grid, IReadOnlyList<string> columns,
        string anchorHeader, string bindingRoot, bool readOnly)
    {
        if (columns.Count == 0)
        {
            return;
        }

        var anchorIndex = -1;
        for (var i = 0; i < grid.Columns.Count; i++)
        {
            var h = Lang.Ru(grid.Columns[i].Header as string);
            if (h == anchorHeader || (anchorHeader == "Номинал" && h == "Н"))
            {
                anchorIndex = i;
                break;
            }
        }

        var at = (anchorIndex < 0 ? grid.Columns.Count : anchorIndex + 1);
        var valueStyle = grid.TryFindResource("FieldValueCell") as Style;

        for (var i = 0; i < columns.Count; i++)
        {
            var column = new DataGridTextColumn
            {
                Header = columns[i],
                Binding = new Binding($"{bindingRoot}[{i}].Value")
                {
                    Mode = readOnly ? BindingMode.OneWay : BindingMode.TwoWay,
                    UpdateSourceTrigger = UpdateSourceTrigger.LostFocus
                },
                IsReadOnly = readOnly,
                // ШИРИНУ ЗДЕСЬ НЕ ЗАДАЁМ: её поставит общее правило таблиц
                // (GridColumns.Uniform) — оно ловит и столбцы, достроенные кодом.
                ElementStyle = valueStyle
            };

            grid.Columns.Insert(at + i, column);
        }
    }

    /// <summary>
    /// Вернуть курсор в правившуюся ячейку (после сообщения о неверном вводе). Если
    /// возврат не запрошен — курсор в первую строку таблицы активного ярлыка.
    /// </summary>
    private void RestoreFocus(ExchangeOperationViewModel vm)
    {
        // В режиме формы таблица скрыта: возвращать курсор в её ячейку бессмысленно.
        var formMode = vm.ActiveTab == 0 ? vm.BeforeIsFormMode : vm.AfterIsFormMode;
        var grid = vm.ActiveTab == 0 ? BeforeGrid : AfterGrid;

        if (formMode)
        {
            vm.ClearPendingFocus();
            return;
        }

        var row = vm.PendingFocusRow;
        var field = vm.PendingFocusField;
        vm.ClearPendingFocus();

        if (row is not null && field is not null && grid.Items.Contains(row))
        {
            var column = ColumnFor(grid, row, field);
            if (column is not null)
            {
                grid.SelectedItem = row;
                grid.CurrentCell = new DataGridCellInfo(row, column);
                grid.ScrollIntoView(row);
                grid.BeginEdit();
                return;
            }
        }

        if (grid.Items.Count > 0)
        {
            grid.SelectedItem = grid.Items[0];
            grid.ScrollIntoView(grid.Items[0]);
        }
    }

    /// <summary>Столбец таблицы, соответствующий правившемуся полю строки — по заголовку
    /// (устойчиво к добавленным столбцам свойств).</summary>
    private static DataGridColumn? ColumnFor(DataGrid grid, MergePartRowViewModel row, FieldEntry field)
    {
        var header = ReferenceEquals(field, row.QtyField) ? "Количество"
            : ReferenceEquals(field, row.MassField) ? "Масса"
            : ReferenceEquals(field, row.SumField) ? "Номинал"
            : null;

        return header is null ? null : grid.Columns.FirstOrDefault(c => Lang.Ru(c.Header as string) == header);
    }

    /// <summary>
    /// В режиме формы правку запрещаем для полей «только просмотр»: значки «Сч»/«Вщ»
    /// и числа, которых у объекта нет.
    /// </summary>
    private void OnFormBeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        if (e.Row?.Item is FieldEntry { IsReadOnly: true })
        {
            e.Cancel = true;
        }
    }

    /// <summary>
    /// ДО потери фокуса ячейки (Preview тунеллирует раньше ухода фокуса на кнопку) включаем
    /// режим сохранения — тогда откат неверного значения по LostFocus-привязке не срабатывает.
    /// </summary>
    private void OnOkPreview(object sender, System.Windows.Input.MouseButtonEventArgs e)
        => Vm?.BeginSaveCommit();

    private void OnOk(object sender, RoutedEventArgs e)
    {
        var vm = Vm;
        if (vm is null)
        {
            return;
        }

        // Режим сохранения (неоткатываемый ввод) уже включён в OnOkPreview — до потери фокуса
        // ячейки. Подстраховываемся идемпотентно (клавиатура).
        vm.BeginSaveCommit();

        // Зафиксировать правки: при неверном вводе проверка при сохранении НЕ откатывает
        // значение (оставляет для правки), показывает сообщение и вернёт курсор на ячейку.
        BeforeGrid?.CommitEdit(DataGridEditingUnit.Row, true);
        AfterGrid?.CommitEdit(DataGridEditingUnit.Row, true);
        BeforeFormGrid?.CommitEdit(DataGridEditingUnit.Row, true);
        AfterFormGrid?.CommitEdit(DataGridEditingUnit.Row, true);
        // Свойства фаз лежат В САМИХ нижних таблицах (отдельных таблиц у них больше нет),
        // поэтому фиксировать довольно их.
        GiveCommonGrid?.CommitEdit(DataGridEditingUnit.Row, true);
        TakeCommonGrid?.CommitEdit(DataGridEditingUnit.Row, true);

        if (vm.FinishSaveCommit())
        {
            // Неверный ввод — не сохраняем; значение оставлено, курсор на ячейку вернёт общий
            // механизм (по пометке поля) при перезагрузке окна.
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
            EditFlow.FocusInvalid(this);
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Vm?.Shell.CloseModal(false);

    /// <summary>
    /// Щелчок по ярлыку УЧАСТНИКА в «Передаче»: субъект там первый, поэтому номер ярлыка и есть
    /// номер участника. Второе действие перейдёт на ярлык того же человека само (привязка).
    /// </summary>
    private void OnGiveSideChanged(object sender, SelectionChangedEventArgs e)
        => SelectSide(sender, e, invert: false);

    /// <summary>То же в «Получении»/«Возврате», но ярлыки там в обратном порядке (первым стои́т
    /// контрагент), поэтому номер переводится в участника наоборот.</summary>
    private void OnTakeSideChanged(object sender, SelectionChangedEventArgs e)
        => SelectSide(sender, e, invert: true);

    /// <summary>
    /// Общая часть: перевести номер выбранного ярлыка в участника и сообщить модели.
    ///
    /// Привязка номера — ОДНОСТОРОННЯЯ, а обратный ход идёт через это событие. Двусторонняя
    /// привязка здесь опасна: TabControl объявляет выбранным нулевой ярлык, когда ярлыки к нему
    /// только добавляются (то есть уже ПОСЛЕ того, как привязка передала своё значение), и по
    /// обратной привязке этот нуль ушёл бы в модель — второе действие перебросило бы обоих
    /// участников на контрагента. Начальное значение ставит ApplySideTabs.
    /// </summary>
    private void SelectSide(object sender, SelectionChangedEventArgs e, bool invert)
    {
        // Всплывающие события вложенных таблиц — не наши.
        if (!ReferenceEquals(sender, e.OriginalSource) || sender is not TabControl tabs || Vm is not { } vm)
        {
            return;
        }

        // Ярлыков ещё нет (идёт построение) — участника из «ничего не выбрано» не вывести.
        if (tabs.SelectedIndex < 0)
        {
            return;
        }

        var side = tabs.SelectedIndex == 0
            ? (invert ? ExchangeOperationViewModel.SideCounterparty : ExchangeOperationViewModel.SideSubject)
            : (invert ? ExchangeOperationViewModel.SideSubject : ExchangeOperationViewModel.SideCounterparty);

        vm.SelectSide(side);

        // ФИКСИРОВАТЬ ТУТ БОЛЬШЕ НЕЧЕГО: отдельных таблиц свойств фазы нет, смена участника
        // ничего не прячет — свойства обеих фаз стоя́т в нижней таблице действия и видны всегда.
    }

    /// <summary>Переключение ярлыков: зафиксировать возможную правку в таблицах объектов.</summary>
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
            AfterGrid?.CommitEdit(DataGridEditingUnit.Row, true);
            BeforeFormGrid?.CommitEdit(DataGridEditingUnit.Row, true);
            AfterFormGrid?.CommitEdit(DataGridEditingUnit.Row, true);
        }), DispatcherPriority.Background);
    }
}
