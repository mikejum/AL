using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AL.ViewModels;

namespace AL.Views;

/// <summary>«Настройка → Умолчания»: значения по умолчанию для свойств операций.</summary>
public partial class DefaultsView : UserControl
{
    /// <summary>
    /// Прокрутка колёсиком мыши — ПОСТРОЧНО (одна строка за щелчок), как при ходьбе стрелками.
    /// Штатное колёсико прыгает сразу на три строки одним скачком, и на этой таблице такой скачок
    /// визуально «рвал» столбцы (соседние столбцы будто ехали в разные стороны); построчная
    /// прокрутка, как у стрелок, рисуется чисто. На небольшом списке умолчаний скорость не страдает.
    /// </summary>
    private void OnTableWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not DataGrid grid || FindScrollViewer(grid) is not { } sv)
        {
            return;
        }

        if (e.Delta > 0)
        {
            sv.LineUp();
        }
        else if (e.Delta < 0)
        {
            sv.LineDown();
        }

        e.Handled = true;
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        if (root is ScrollViewer found)
        {
            return found;
        }

        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            if (FindScrollViewer(VisualTreeHelper.GetChild(root, i)) is { } sv)
            {
                return sv;
            }
        }

        return null;
    }

    public DefaultsView()
    {
        InitializeComponent();

        // Ширина столбцов запоминается между сеансами — как во всех таблицах. Здесь
        // столбцы заданы разметкой, поэтому подключаем при загрузке, а не при их
        // построении.
        Loaded += (_, _) =>
        {
            if (DataContext is not NavItemViewModel vm)
            {
                return;
            }

            GridStatePersistence.Track(UserGrid, vm.Title + ": операции пользователя");
            GridStatePersistence.Track(ServiceGrid, vm.Title + ": служебные операции");
        };
    }

    /// <summary>«Сохранить в файл» — тот же стандартный приём, что в справочниках/отчётах.</summary>
    private void OnSave(object sender, RoutedEventArgs e) => CurrentObjectsView.SaveReport(DataContext);

    /// <summary>Видимая таблица активной вкладки (в режиме формы — null).</summary>
    private DataGrid? ActiveTableGrid()
        => DataContext is DefaultsViewModel { IsFormMode: false } vm
            ? vm.ActiveTab switch { 1 => ServiceGrid, _ => UserGrid }
            : null;

    /// <summary>Видимая форма активной вкладки (запоминается при показе — см. OnFormVisibleChanged).</summary>
    private DataGrid? _activeFormGrid;

    /// <summary>
    /// Карандаш: открыть правку значения у ТЕКУЩЕЙ строки. Работает и в таблице, и в форме:
    /// сначала пользователь гуляет по строкам (текущая синяя), затем правит — как в справочниках.
    /// </summary>
    private void OnEditRecord(object sender, RoutedEventArgs e)
    {
        // Режим формы: правится единственное редактируемое поле (значение).
        if (DataContext is DefaultsViewModel { IsFormMode: true } && _activeFormGrid is { } form
            && form.Columns.Count > 0)
        {
            var valueItem = form.Items.OfType<FieldEntry>().FirstOrDefault(f => !f.IsReadOnly);
            if (valueItem is null)
            {
                return;
            }

            form.SelectedItem = valueItem;
            form.CurrentCell = new DataGridCellInfo(valueItem, form.Columns[form.Columns.Count - 1]);
            form.Focus();
            form.BeginEdit();
            return;
        }

        if (ActiveTableGrid() is not { SelectedItem: not null } grid || grid.Columns.Count == 0)
        {
            return;
        }

        // Значение — последний столбец («Вставлять по умолчанию»).
        grid.CurrentCell = new DataGridCellInfo(grid.SelectedItem, grid.Columns[grid.Columns.Count - 1]);
        grid.Focus();
        grid.BeginEdit();
    }

    /// <summary>Форма стала видимой: запомнить её и поставить фокус в ячейку (синее выделение,
    /// работают стрелки) — единый механизм.</summary>
    private void OnFormVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is DataGrid grid && grid.IsVisible)
        {
            _activeFormGrid = grid;
            // preferEditable: встаём на первое РЕДАКТИРУЕМОЕ поле (значение), а не на «Тип».
            PickerNavigation.FocusCurrentCell(grid, selectFirstIfNone: true, preferEditable: true);
        }
    }

    /// <summary>Вернулись в таблицу (переключатель/после формы): дать фокус ячейке текущей
    /// строки, чтобы выделение снова стало активным (синим). Единый механизм.</summary>
    private void OnTableVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is DataGrid grid && grid.IsVisible)
        {
            PickerNavigation.FocusCurrentCell(grid, selectFirstIfNone: false);
        }
    }

    /// <summary>
    /// Клавиши в форме. ВНЕ правки ←/→ листают записи (PrevRow/NextRow), ↑/↓ ходят по полям
    /// (сама таблица). Во время правки (фокус в редакторе) не мешаем: Enter завершает правку
    /// и, если поле последнее, выходит из неё — тогда снова доступна навигация.
    /// </summary>
    private void OnFormKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not DefaultsViewModel vm || e.OriginalSource is TextBox)
        {
            return; // редактируем — клавиши уходят в редактор
        }

        var cmd = e.Key switch
        {
            Key.Left => vm.PrevRowCommand,
            Key.Right => vm.NextRowCommand,
            _ => (System.Windows.Input.ICommand?)null
        };

        if (cmd is null)
        {
            return;
        }

        e.Handled = true;
        if (cmd.CanExecute(null))
        {
            cmd.Execute(null);
        }

        if (sender is DataGrid grid)
        {
            // Встаём на первое редактируемое поле (значение), а не на «Тип».
            PickerNavigation.FocusCurrentCell(grid, selectFirstIfNone: true, preferEditable: true);
        }
    }

    /// <summary>Навигация по строкам кнопками. В ТАБЛИЦЕ — вернуть фокус в ячейку (синее
    /// выделение). В ФОРМЕ — при листании по записям сразу встать на редактируемое поле
    /// (значение) в положении готовности к вводу, как по «карандашу», чтобы не жать его каждый раз.</summary>
    private void OnNavClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is DefaultsViewModel { IsFormMode: true })
        {
            FocusFormEditor();
            return;
        }

        if (ActiveTableGrid() is { } grid)
        {
            PickerNavigation.FocusCurrentCell(grid, selectFirstIfNone: false);
        }
    }

    /// <summary>
    /// Форма: поставить курсор в единственное редактируемое поле (значение) и ОТКРЫТЬ правку —
    /// «положение готовности». Отложенно (Background): сперва команда First/Prev/Next/Last сменит
    /// запись и форма перепривяжется, затем берём уже НОВОЕ значение.
    /// </summary>
    private void FocusFormEditor()
    {
        if (_activeFormGrid is not { } form)
        {
            return;
        }

        form.Dispatcher.BeginInvoke(new System.Action(() =>
        {
            if (!form.IsVisible || form.Columns.Count == 0)
            {
                return;
            }

            var valueItem = form.Items.OfType<FieldEntry>().FirstOrDefault(f => !f.IsReadOnly);
            if (valueItem is null)
            {
                return;
            }

            form.SelectedItem = valueItem;
            form.CurrentCell = new DataGridCellInfo(valueItem, form.Columns[form.Columns.Count - 1]);
            form.Focus();
            form.BeginEdit();
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    /// Enter В РЕЖИМЕ ПРАВКИ: зафиксировать значение и открыть на правку значение НИЖНЕЙ
    /// строки. Так значения по умолчанию удобно вводить подряд. Выход из правки — Esc или
    /// щелчок по другому элементу (штатное поведение таблицы).
    /// </summary>
    private void OnTableKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        // Только когда открыт редактор ячейки (фокус в TextBox) и нажата одна из трёх клавиш.
        // ENTER И СТРЕЛКА ВНИЗ — ОДНО И ТО ЖЕ. Стрелка привычнее для хода по списку, Enter —
        // для подтверждения; отличать их пользователю незачем, и во всех прочих таблицах
        // Системы (EditFlow) они уже равнозначны.
        //
        // СТРЕЛКА ВВЕРХ — ТУДА ЖЕ, ТОЛЬКО НАЗАД. Ход вниз без хода вверх — половина умения:
        // проскочив строку, пользователь вынужден выходить из правки и возвращаться мышью.
        var step = e.Key switch
        {
            System.Windows.Input.Key.Enter => 1,
            System.Windows.Input.Key.Down => 1,
            System.Windows.Input.Key.Up => -1,
            _ => 0
        };

        if (step == 0
            || e.OriginalSource is not TextBox
            || sender is not DataGrid grid
            || grid.Columns.Count == 0)
        {
            return;
        }

        var next = grid.SelectedIndex + step;
        grid.CommitEdit(DataGridEditingUnit.Row, true);
        e.Handled = true;

        // На крайней строке — просто выходим из правки (дальше некуда).
        if (next < 0 || next >= grid.Items.Count)
        {
            return;
        }

        var item = grid.Items[next];
        grid.SelectedItem = item;
        grid.CurrentCell = new DataGridCellInfo(item, grid.Columns[grid.Columns.Count - 1]);
        grid.ScrollIntoView(item);
        grid.BeginEdit();
    }
}
