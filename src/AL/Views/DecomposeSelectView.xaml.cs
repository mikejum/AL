using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AL.Data;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// Второе окно «Разложить»: выбор веществ для извлечения.
///
/// Обращение с мышью и клавиатурой — как в «Соединить»: двойной щелчок и Enter кладут
/// вещество в выбор, строку можно перетащить в нижнюю таблицу, Delete убирает её оттуда.
/// </summary>
public partial class DecomposeSelectView : UserControl
{
    /// <summary>Свой формат переноса: чтобы не принимать чужие перетаскивания.</summary>
    private const string DragFormat = "AL.MaterialPart";

    /// <summary>Формат обратного переноса: из выбора наверх, то есть «убрать».</summary>
    private const string BackFormat = "AL.MaterialPart.Back";

    private Point _dragStart;
    private bool _isDragging;

    /// <summary>Снимок множественного выделения на момент нажатия — чтобы перетащить
    /// сразу все выбранные вещества, а не одно.</summary>
    private System.Collections.Generic.List<MaterialPart> _multiSnapshot = new();

    /// <summary>Нажали по уже выделенной (в группе) строке: выделение сохранили ради
    /// возможного перетаскивания. Если перетаскивания не будет — сведём к одной строке.</summary>
    private bool _selectionPreserved;

    private MaterialPart? _clickedPart;

    // Те же приёмы для нижней таблицы (окошко выбора): множественный перенос обратно.
    private System.Collections.Generic.List<MaterialPart> _chosenSnapshot = new();
    private bool _chosenPreserved;
    private MaterialPart? _clickedChosen;

    public DecomposeSelectView() => InitializeComponent();

    private DecomposeSelectViewModel? Vm => DataContext as DecomposeSelectViewModel;

    /// <summary>Подписка на изменение «выбранных веществ» уже настроена (чтобы не задвоить).</summary>
    private bool _flashHooked;

    /// <summary>Нижняя таблица выбора «мигает» при добавлении/удалении веществ — как в
    /// «Соединить»/«Текущих объектах»: рамка ChosenFlash коротко пульсирует зелёным.</summary>
    private void OnViewLoaded(object sender, RoutedEventArgs e)
    {
        // Тактом позже: запоминание ширин (GridStatePersistence) нижней таблицы ставит свои ширины в её собственном Loaded.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new System.Action(SyncChosenWidths));
        if (_flashHooked || Vm is null)
        {
            return;
        }

        _flashHooked = true;
        Vm.Chosen.CollectionChanged += (_, _) => FlashEffects.PulseBorder(ChosenFlash);
    }

    /// <summary>Отписки от ширин столбцов верхней таблицы (см. SyncChosenWidths).</summary>
    private readonly System.Collections.Generic.List<System.Action> _chosenWidthRelease = new();

    /// <summary>
    /// ШИРИНЫ НИЖНЕЙ ТАБЛИЦЫ ЗАДАЁТ ВЕРХНЯЯ (замечание пользователя, 15.10.2026: «как в других окнах»; образец –
    /// CurrentObjectsView.SyncChosenWidths): столбцы у них одни и те же, нижняя свои ширины не меняет, а повторяет верхнюю.
    /// </summary>
    private void SyncChosenWidths()
    {
        foreach (var release in _chosenWidthRelease)
        {
            release();
        }

        _chosenWidthRelease.Clear();
        var count = System.Math.Min(ChosenGrid.Columns.Count, PartsGrid.Columns.Count);
        var actual = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(
            DataGridColumn.ActualWidthProperty, typeof(DataGridColumn));
        for (var i = 0; i < count; i++)
        {
            var upper = PartsGrid.Columns[i];
            var lower = ChosenGrid.Columns[i];
            lower.CanUserResize = false;
            System.Windows.Data.BindingOperations.ClearBinding(lower, DataGridColumn.WidthProperty);

            void Copy(object? sender, System.EventArgs e)
            {
                if (upper.ActualWidth > 0)
                {
                    lower.Width = new DataGridLength(upper.ActualWidth);
                }
            }

            actual.AddValueChanged(upper, Copy);
            _chosenWidthRelease.Add(() => actual.RemoveValueChanged(upper, Copy));
            Copy(upper, System.EventArgs.Empty);
        }
    }

    /// <summary>Множественное выделение верхней таблицы → в модель (для стрелки и «Выбрать»).</summary>
    private void OnPartsSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Vm is null)
        {
            return;
        }

        Vm.SelectedParts.Clear();
        Vm.SelectedParts.AddRange(PartsGrid.SelectedItems.Cast<MaterialPart>());
        Vm.NotifyChosenButtons();
    }

    /// <summary>Множественное выделение окошка выбора → в модель (для стрелки «убрать»).</summary>
    private void OnChosenSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Vm is null)
        {
            return;
        }

        Vm.SelectedChosen.Clear();
        Vm.SelectedChosen.AddRange(ChosenGrid.SelectedItems.Cast<MaterialPart>());
        Vm.NotifyChosenButtons();
    }

    /// <summary>Двойной щелчок по веществу кладёт его в выбор.</summary>
    private void OnPartDoubleClick(object sender, MouseButtonEventArgs e) => Take();

    /// <summary>Enter — то же, что двойной щелчок.</summary>
    private void OnPartsKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Take();
        }
    }

    /// <summary>Delete убирает вещество из выбора.</summary>
    private void OnChosenKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete || Vm is null)
        {
            return;
        }

        e.Handled = true;
        if (Vm.RemoveFromChosenCommand.CanExecute(null))
        {
            Vm.RemoveFromChosenCommand.Execute(null);
        }
    }

    private void Take()
    {
        if (Vm is { } vm && vm.AddToChosenCommand.CanExecute(null))
        {
            vm.AddToChosenCommand.Execute(null);
        }
    }

    // ==================== Перетаскивание ====================

    private void OnPartsMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
        _isDragging = false;
        _selectionPreserved = false;
        _clickedPart = RowPartAt(e.OriginalSource as DependencyObject);

        // Нажали по строке, которая уже входит в множественное выделение? Не даём
        // DataGrid сбросить выделение до одной строки — иначе перетащить сразу несколько
        // веществ было бы нельзя. Само выделение сведём к одной строке на отпускании,
        // если перетаскивания не случится.
        if (_clickedPart is not null && PartsGrid.SelectedItems.Count > 1 &&
            PartsGrid.SelectedItems.Contains(_clickedPart))
        {
            _multiSnapshot = PartsGrid.SelectedItems.Cast<MaterialPart>().ToList();
            _selectionPreserved = true;
            e.Handled = true;
        }
        else
        {
            _multiSnapshot = new System.Collections.Generic.List<MaterialPart>();
        }
    }

    /// <summary>Отпустили кнопку без перетаскивания по уже выделенной строке —
    /// ведём себя как обычный щелчок: оставляем выделенной только её.</summary>
    private void OnPartsMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_selectionPreserved && !_isDragging && _clickedPart is not null)
        {
            PartsGrid.SelectedItems.Clear();
            if (Vm is not null)
            {
                Vm.Current = _clickedPart;
            }

            PartsGrid.SelectedItem = _clickedPart;
        }

        _selectionPreserved = false;
    }

    private void OnPartsMouseMove(object sender, MouseEventArgs e)
    {
        // Тащим только если нажали на строку (_clickedPart), а не на заголовок/границу
        // столбца — иначе изменение ширины столбца перехватывалось бы как перенос.
        if (_isDragging || _clickedPart is null || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        // Что перетаскиваем: сохранённую группу (если тащат за уже выделенную строку)
        // либо просто текущую.
        var items = _selectionPreserved && _multiSnapshot.Count > 0
            ? _multiSnapshot
            : PartsGrid.SelectedItems.Cast<MaterialPart>().ToList();
        if (items.Count == 0 && Vm?.Current is not null)
        {
            items = new System.Collections.Generic.List<MaterialPart> { Vm.Current };
        }

        if (items.Count == 0)
        {
            return;
        }

        // Начинаем перенос только после заметного движения — иначе обычный щелчок по
        // строке превращался бы в перетаскивание.
        var pos = e.GetPosition(null);
        if (Math.Abs(pos.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _isDragging = true;
        try
        {
            DragDrop.DoDragDrop(PartsGrid, new DataObject(DragFormat, items), DragDropEffects.Copy);
        }
        finally
        {
            _isDragging = false;
        }
    }

    private void OnChosenDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DragFormat) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnChosenDrop(object sender, DragEventArgs e)
    {
        if (Vm is null || e.Data.GetData(DragFormat) is not System.Collections.Generic.List<MaterialPart> parts)
        {
            return;
        }

        // Кладём именно перетащенное (одно или несколько), а не то, что выделено сейчас.
        foreach (var part in parts)
        {
            Vm.Current = part;
            Take();
        }
    }

    /// <summary>Вещество строки под указанным элементом (для попадания мышью по строке).</summary>
    private static MaterialPart? RowPartAt(DependencyObject? source)
    {
        while (source is not null and not DataGridRow)
        {
            source = System.Windows.Media.VisualTreeHelper.GetParent(source);
        }

        return (source as DataGridRow)?.Item as MaterialPart;
    }

    // ==================== Перетаскивание обратно ====================

    private void OnChosenMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
        _isDragging = false;
        _chosenPreserved = false;
        _clickedChosen = RowPartAt(e.OriginalSource as DependencyObject);

        // Как и в верхней таблице: не даём сбросить множественное выделение при нажатии
        // на уже выделенную строку — иначе обратно перетащилось бы только одно вещество.
        if (_clickedChosen is not null && ChosenGrid.SelectedItems.Count > 1 &&
            ChosenGrid.SelectedItems.Contains(_clickedChosen))
        {
            _chosenSnapshot = ChosenGrid.SelectedItems.Cast<MaterialPart>().ToList();
            _chosenPreserved = true;
            e.Handled = true;
        }
        else
        {
            _chosenSnapshot = new System.Collections.Generic.List<MaterialPart>();
        }
    }

    private void OnChosenMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_chosenPreserved && !_isDragging && _clickedChosen is not null)
        {
            ChosenGrid.SelectedItems.Clear();
            if (Vm is not null)
            {
                Vm.CurrentChosen = _clickedChosen;
            }

            ChosenGrid.SelectedItem = _clickedChosen;
        }

        _chosenPreserved = false;
    }

    /// <summary>Строки из выбора можно утащить обратно — это то же, что «убрать».</summary>
    private void OnChosenMouseMove(object sender, MouseEventArgs e)
    {
        if (_isDragging || _clickedChosen is null || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var items = _chosenPreserved && _chosenSnapshot.Count > 0
            ? _chosenSnapshot
            : ChosenGrid.SelectedItems.Cast<MaterialPart>().ToList();
        if (items.Count == 0 && Vm?.CurrentChosen is not null)
        {
            items = new System.Collections.Generic.List<MaterialPart> { Vm.CurrentChosen };
        }

        if (items.Count == 0)
        {
            return;
        }

        var pos = e.GetPosition(null);
        if (Math.Abs(pos.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _isDragging = true;
        try
        {
            DragDrop.DoDragDrop(ChosenGrid, new DataObject(BackFormat, items), DragDropEffects.Move);
        }
        finally
        {
            _isDragging = false;
        }
    }

    private void OnPartsDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(BackFormat) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnPartsDrop(object sender, DragEventArgs e)
    {
        if (Vm is null || e.Data.GetData(BackFormat) is not System.Collections.Generic.List<MaterialPart> parts)
        {
            return;
        }

        // Убираем из выбора всё перетащенное обратно (одно или несколько).
        foreach (var part in parts)
        {
            Vm.Chosen.Remove(part);
        }
    }

    /// <summary>Список кнопки «Разделить» новой кнопки «1. Объекты» (27.10.2026).</summary>
    private void OnDivideList(object sender, RoutedEventArgs e)
    {
        if (DataContext is IDivideWindow window)
        {
            DivideMenu.Open(DividePick, DivideArrow, window);
        }
    }
}
