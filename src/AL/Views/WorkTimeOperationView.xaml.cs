using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using AL.ViewModels;
using AL.Services;

namespace AL.Views;

/// <summary>
/// Окно операции «15. Рабочее время»: «Было» → «Работа выполнена» → «Станет».
/// Правится ровно одно поле — рабочее время на среднем ярлыке; два крайних показывают
/// первоначальное положение и итог.
/// </summary>
public partial class WorkTimeOperationView : UserControl
{
    public WorkTimeOperationView()
    {
        InitializeComponent();

        // ПРОСЬБА МОДЕЛИ ВЕРНУТЬ КУРСОР НА ОШИБОЧНОЕ ЗНАЧЕНИЕ. Подписка по Loaded/Unloaded, а
        // не по DataContext: окно операции создаётся заново на каждый показ, а отписка по
        // смене контекста не случилась бы никогда (у брошенного окна он не сбрасывается).
        Loaded += (_, _) =>
        {
            if (DataContext is WorkTimeOperationViewModel vm)
            {
                vm.FocusInvalidRequested -= OnFocusInvalidRequested;
                vm.FocusInvalidRequested += OnFocusInvalidRequested;
            }
        };

        Unloaded += (_, _) =>
        {
            if (DataContext is WorkTimeOperationViewModel vm)
            {
                vm.FocusInvalidRequested -= OnFocusInvalidRequested;
            }
        };
    }

    /// <summary>
    /// Встать на помеченное ошибочным поле. Ячейка к этому мигу обычно ЕЩЁ В ПРАВКЕ (сообщение
    /// её не закрывало), и общий механизм в этом случае просто ставит курсор в редактор и
    /// ВЫДЕЛЯЕТ значение — набранное не пропадает, но и стирается одним нажатием.
    /// </summary>
    private void OnFocusInvalidRequested() => EditFlow.FocusInvalid(this);

    private bool _propColumnsBuilt;

    /// <summary>
    /// Достроить столбцы пользовательских свойств справочника — общий приём всех окон
    /// операций. ЗДЕСЬ ОНИ ВЕЗДЕ ТОЛЬКО ДЛЯ ПРОСМОТРА: операция свойств вещи не касается.
    /// </summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_propColumnsBuilt || DataContext is not IBeforeAfterOperation vm)
        {
            return;
        }

        _propColumnsBuilt = true;

        var columns = vm.CatalogPropertyColumns;
        if (columns.Count == 0)
        {
            return;
        }

        AddPropColumns(BeforeGrid, columns);
        AddPropColumns(DeltaGrid, columns);
        AddPropColumns(AfterGrid, columns);
    }

    /// <summary>Вставить столбцы свойств после «Названия». Привязка — по индексу свойства в строке.</summary>
    private void AddPropColumns(DataGrid grid, IReadOnlyList<string> columns)
    {
        var nameIndex = -1;
        for (var i = 0; i < grid.Columns.Count; i++)
        {
            if (Lang.Ru(grid.Columns[i].Header as string) == "Название")
            {
                nameIndex = i;
                break;
            }
        }

        var at = nameIndex < 0 ? grid.Columns.Count : nameIndex + 1;
        var valueStyle = TryFindResource("FieldValueCell") as Style;

        for (var i = 0; i < columns.Count; i++)
        {
            grid.Columns.Insert(at + i, new DataGridTextColumn
            {
                Header = columns[i],
                Binding = new Binding($"CatalogProps[{i}].Value") { Mode = BindingMode.OneWay },
                IsReadOnly = true,
                // ШИРИНУ ЗДЕСЬ НЕ ЗАДАЁМ: её поставит общее правило таблиц
                // (GridColumns.Uniform) — оно ловит и столбцы, достроенные кодом.
                ElementStyle = valueStyle
            });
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
        if (DataContext is not IBeforeAfterOperation vm)
        {
            return;
        }

        // Правка доводится до конца ПЕРЕД записью — как при щелчке мышью. Иначе набранное
        // в ячейке значение не успевает уйти в привязку и теряется молча.
        DeltaGrid.CommitEdit(DataGridEditingUnit.Row, true);
        DeltaFormGrid.CommitEdit(DataGridEditingUnit.Row, true);
        FieldsGrid.CommitEdit(DataGridEditingUnit.Row, true);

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
        if (DataContext is IBeforeAfterOperation vm)
        {
            vm.Shell.CloseModal(false);
        }
    }
}
