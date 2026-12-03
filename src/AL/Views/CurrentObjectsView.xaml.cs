using System.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using AL.ViewModels;
using AL.Services;

namespace AL.Views;

public partial class CurrentObjectsView : UserControl, IPageShownAgain, IPageHidden
{

    /// <summary>Нижняя таблица «выбор» (для «Соединить»).</summary>
    private readonly ChosenTableController _chosen = new();

    // ==================== Подвижная граница таблиц окна выбора (решение пользователя, 09.10.2026) ====================

    /// <summary>
    /// ГРАНИЦА ВЕРХНЕЙ И НИЖНЕЙ ТАБЛИЦ – ПО ТОЧКАМ (решение пользователя, 09.10.2026; вариант «по целым строкам» сравнен и снят):
    /// плавно, без подгонки обеих таблиц под строки (верхняя занимает всё место над границей); запоминается высота нижней
    /// таблицы в точках, общая для всех окон выбора. Нижняя – не ниже двух записей, верхней остаётся не меньше <see cref="MinTopHeight"/>.
    /// </summary>
    private const string ChosenHeightKey = "Окно выбора: высота нижней таблицы";

    private const int MinChosenRows = 2;

    private const double MinTopHeight = 140;

    /// <summary>Высота нижней таблицы при открытии – запомненная (нет – по разметке, пять строк).</summary>
    private void ApplyChosenHeight()
    {
        var height = AL.Services.UserSettings.Current.GetViewMode(ChosenHeightKey, 0);
        if (height > 0)
        {
            WholeRows.SetCount(ChosenGrid, 0);   // подгонки по строкам нет – своя высота
            ChosenGrid.Height = height;
            RowFit.Pause(Grid);
        }
    }

    private void OnChosenSplitterStarted(object sender, System.Windows.Controls.Primitives.DragStartedEventArgs e)
    {
        RowFit.Pause(Grid);   // верхняя – без подгонки под строки (иначе под ней зазор и моргание, замечание пользователя)
        if (WholeRows.GetCount(ChosenGrid) > 0)
        {
            ChosenGrid.Height = ChosenGrid.ActualHeight;
            WholeRows.SetCount(ChosenGrid, 0);
        }
    }

    private void OnChosenSplitterCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        // Заданная высота, а не фактическая: раскладка после последнего шага ещё могла не пройти.
        var height = double.IsNaN(ChosenGrid.Height) ? ChosenGrid.ActualHeight : ChosenGrid.Height;
        AL.Services.UserSettings.Current.SetViewMode(ChosenHeightKey, (int)Math.Round(height));
        AL.Services.UserSettings.Current.Save();
    }

    /// <summary>
    /// Тянут вверх – нижняя выше, вниз – ниже. Смещение Thumb – от точки, за которую взяли, в НЫНЕШНЕМ положении ручки (она едет
    /// вместе с таблицами): прибавляется к высоте целиком, не суммируется (иначе граница металась).
    /// </summary>
    private void OnChosenSplitterDrag(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        var now = double.IsNaN(ChosenGrid.Height) ? ChosenGrid.ActualHeight : ChosenGrid.Height;
        var min = MinChosenHeight();
        var max = now + Math.Max(0, ListArea.RowDefinitions[0].ActualHeight - MinTopHeight);
        ChosenGrid.Height = Math.Clamp(now - e.VerticalChange, min, Math.Max(min, max));
    }

    /// <summary>
    /// Наименьшая высота – РОВНО ДВЕ ЗАПИСИ (просьба пользователя, 09.10.2026: прежний запас давал почти три): заголовок, две строки,
    /// рамка и, если видна, горизонтальная полоса прокрутки.
    /// </summary>
    private double MinChosenHeight()
    {
        var row = double.IsNaN(ChosenGrid.RowHeight) || ChosenGrid.RowHeight <= 0 ? 26 : ChosenGrid.RowHeight;
        var header = FindVisual<System.Windows.Controls.Primitives.DataGridColumnHeadersPresenter>(ChosenGrid)?.ActualHeight ?? 28;
        var bar = FindVisual<ScrollViewer>(ChosenGrid) is { ComputedHorizontalScrollBarVisibility: Visibility.Visible }
            ? SystemParameters.HorizontalScrollBarHeight
            : 0;
        return header + MinChosenRows * row + bar + ChosenGrid.BorderThickness.Top + ChosenGrid.BorderThickness.Bottom;
    }

    private static T? FindVisual<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T found)
            {
                return found;
            }

            if (FindVisual<T>(child) is { } deeper)
            {
                return deeper;
            }
        }

        return null;
    }

    /// <summary>Фон строки по роли объекта в акте труда; вне «Детализации» операции 34 – прежний.</summary>
    private void PaintLaborRole(DataGridRow row, DataRowView? item)
    {
        if (DataContext is CurrentObjectsViewModel vm && item?.Row is { RowState: not (DataRowState.Detached or DataRowState.Deleted) } r
            && r.Table.Columns.Contains("ID") && r["ID"] is not System.DBNull
            && vm.LaborRoleOf(System.Convert.ToInt32(r["ID"])) is { } tool)
        {
            row.Background = tool ? DoWorkOperationView.ToolBrush : DoWorkOperationView.TargetBrush;
        }
        else
        {
            row.ClearValue(BackgroundProperty);
        }
    }

    public CurrentObjectsView()
    {
        using (AL.Services.NavTiming.Scope("окно объектов: создание"))
        {
            InitializeComponent();
        }

        // Строка выбора использует то же меню среды, включая подсветку и запуск с Ctrl.
        HostSubjectRow.ContextMenu = ZeroObject.ContextMenu;
        if (Application.Current?.TryFindResource("PlainContextMenu") is Style zeroMenuStyle)
            ZeroObject.ContextMenu.Style = zeroMenuStyle;
        ZeroObject.ContextMenu.Opened += (_, _) => HoldZeroMenuSelection(true);
        ZeroObject.ContextMenu.Closed += (_, _) => HoldZeroMenuSelection(false);

        NavTimingGrid.Attach(Grid, "таблица объектов");

        // ОРУДИЯ И ПРЕДМЕТЫ АКТА ТРУДА – ЦВЕТАМИ ОКНА «ВЫПОЛНИТЬ РАБОТУ» (решение пользователя, 19.10.2026): только «Детализация»
        // операции 34 (LaborRoleOf), в таблице – по строке, в форме – по текущему объекту.
        Grid.LoadingRow += (_, e) => PaintLaborRole(e.Row, e.Row.Item as System.Data.DataRowView);
        FormGrid.LoadingRow += (_, e) => PaintLaborRole(e.Row, (DataContext as CurrentObjectsViewModel)?.SelectedRow);

        // Высота нижней таблицы выбора – запомненная (подвижная граница, 09.10.2026): число строк либо высота в точках.
        ApplyChosenHeight();

        // РАЗМЕТКА ПЕРЕИСПОЛЬЗУЕТСЯ (ошибка пользователя, 04.10.2026, тест 143): окна одного шаблона («Текущие», «Все
        // объекты», «Поставщики», «Амортизация объекта», «Себестоимость»…) при переходе по меню получают
        // ту же разметку с другой моделью – Loaded не наступает, и окно оставалось с моментом первого создания
        // (жёлтая рамка на дате-времени, старый список). Новая модель – то же, что при загрузке.
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is BreakdownObjectsViewModel)
            {
                EmptyGridScroll.Attach(Grid);
                EmptyGridScroll.Attach(FormGrid);
            }
            if (!IsLoaded || ReferenceEquals(e.OldValue, e.NewValue))
            {
                return;
            }

            using var timing = AL.Services.NavTiming.Scope("окно объектов: смена модели");
            if (e.OldValue is CurrentObjectsViewModel old)
            {
                // СМЕНА ДЕЙСТВИЯ В ОКНЕ ВЫБОРА (07.10.2026): нижняя таблица выбора и выделение переходят в окно нового действия.
                TakeCarry(old, e.NewValue as CurrentObjectsViewModel);
                _sameChooser = old.Host is { } was && e.NewValue is CurrentObjectsViewModel { Host: { } now } && ReferenceEquals(was, now);

                old.ChosenRequested -= OnChosenRequested;
                old.PacketAccepted -= OnPacketAccepted;
                old.FocusRequested -= OnFocusRequested;
                if (old.Host is { } oldHost) oldHost.SubjectErrorRequested -= FlashHostSubject;
            }

            OnLoaded(this, new RoutedEventArgs());

            // ПЕРЕХОД «ПОСМОТРЕТЬ РЕЗЕРВ» В ДРУГОЕ ДЕЙСТВИЕ ОКНА ВЫБОРА (ошибка пользователя, 28.10.2026; тест 516): таблица у окна
            // выбора общая и при смене модели не перестраивается (столбцы прежние – OnColumnsGenerated не наступает), а просьба
            // перехода могла прийти раньше подписки – строку выделяем и ставим на неё фокус здесь.
            ApplyPendingFocus();
        };

        // ОТБОР «СПИСОК» (отчёты, 07.10.2026): смена «Текущие ↔ Плановые» столбцов не пересобирает – «Контрагент» показывается
        // по извещению модели.
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is System.ComponentModel.INotifyPropertyChanged was)
            {
                was.PropertyChanged -= OnScopeColumnsChanged;
                was.PropertyChanged -= OnIconSizeChanged;
            }

            if (e.NewValue is System.ComponentModel.INotifyPropertyChanged now)
            {
                now.PropertyChanged += OnScopeColumnsChanged;
                now.PropertyChanged += OnIconSizeChanged;
            }

            ApplyIconSize();

            // Сменилось действие окна выбора – кнопка по его правилам (09.10.2026); после перечитывания списка.
            Dispatcher.BeginInvoke(new Action(RefreshHostButton), System.Windows.Threading.DispatcherPriority.Background);
        };

        // Таблица и форма показывают одну запись: при возврате в таблицу она ставится
        // заново из модели (см. GridSelectionSync).
        GridSelectionSync.Attach(Grid, () => (DataContext as CurrentObjectsViewModel)?.SelectedRow);

        // Нижняя таблица выбора «мигает» при добавлении/удалении объектов — видно, что состав менялся.
        _chosen.Changed += () => UiFlash.Flash(ChosenGrid);
        _chosen.Changed += RefreshHostButton;   // кнопка окна выбора – по составу нижней таблицы (09.10.2026)

        // Правое меню строк – дубль перетаскивания на пункты меню (RowDropMenu). Перенос – тот же,
        // с которым начинается перетаскивание: из таблицы – выделенные строки, из формы – её объект.
        RowDropMenu.SelectRowOnRightClick(Grid);
        RowDropMenu.SelectRowOnRightClick(ChosenGrid);
        RowDropMenu.Attach(ChosenGrid, () => RowsData(ChosenGrid.SelectedItems.OfType<DataRowView>().ToList()), FillObjectActionMenu);
        RowDropMenu.Attach(Grid, () => RowsData(Grid.SelectedItems.OfType<DataRowView>().ToList()), FillObjectActionMenu);
        RowDropMenu.Attach(FormGrid, () => RowsData((DataContext as CurrentObjectsViewModel)?.SelectedRow is { } current
            ? new System.Collections.Generic.List<DataRowView> { current }
            : new System.Collections.Generic.List<DataRowView>()), FillObjectActionMenu);
        // «Значение» формы – до края окна и сужается мышью (решение пользователя, 16.10.2026): общий механизм FillLastColumn.
        FillLastColumn.Attach(FormGrid);
        // Режим «Иконки» (06.10.2026): правый щелчок по невыделенной иконке выделяет её одну (как в Проводнике), по
        // выделенной – выделение не трогает; меню – по всем выделенным, как у таблицы.
        IconList.PreviewMouseRightButtonDown += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(IconList, e.OriginalSource as DependencyObject) is ListBoxItem { IsSelected: false } item)
            {
                IconList.SelectedItem = item.DataContext;
            }
        };
        RowDropMenu.Attach(IconList, () => RowsData(IconList.SelectedItems.OfType<DataRowView>().ToList()), FillObjectActionMenu);
        IconList.SelectionChanged += OnIconSelectionChanged;
        IconList.PreviewMouseLeftButtonUp += OnIconMouseUp;
        ApplyIconSize();
        // Значков картинки в правом меню нет (решение пользователя, 06.10.2026) – только в нижней полосе, справа.
    }

    // ==================== Картинки объектов в режиме «Иконки» (решения пользователя, 06.10.2026) ====================

    /// <summary>
    /// Действия с картинкой – ОТЛОЖЕННО: окно масштаба и фокуса останавливает работу (встроенное окно), а звать его
    /// посреди броска из Проводника или из меню нельзя – Проводник ждал бы конца броска.
    /// </summary>
    private void Later(Action<CurrentObjectsViewModel> action)
    {
        if (DataContext is CurrentObjectsViewModel vm)
        {
            Dispatcher.BeginInvoke(new Action(() => action(vm)), DispatcherPriority.Background);
        }
    }

    private void OnPictureChoose(object sender, RoutedEventArgs e) => ChoosePicture();

    private void OnPictureCopy(object sender, RoutedEventArgs e) => CopyPicture();

    private void OnPicturePaste(object sender, RoutedEventArgs e) => PastePicture();

    private void OnPictureClear(object sender, RoutedEventArgs e) => Later(v => v.ClearPicture());

    private void ChoosePicture()
    {
        if (DataContext is not CurrentObjectsViewModel { SelectedRow: not null })
        {
            return;
        }

        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = PictureClipboard.ImageFilter(), Title = Lang.T("Картинка объекта") };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            var file = dialog.FileName;
            Later(v => v.EditPictureFromFile(file));
        }
    }

    /// <summary>Копировать: в буфер – картинка (для других программ) и пометка названия (дублирование у нас).</summary>
    private void CopyPicture()
    {
        if (DataContext is CurrentObjectsViewModel { SelectedHasPicture: true } vm)
        {
            PictureClipboard.Copy(vm.SelectedObjectName);
        }
    }

    /// <summary>
    /// Вставить: своя скопированная картинка – дублируется как есть; иначе картинка буфера (файл, PNG, рисунок) –
    /// через окно масштаба и фокуса.
    /// </summary>
    private void PastePicture()
    {
        if (DataContext is not CurrentObjectsViewModel { SelectedRow: not null })
        {
            return;
        }

        var content = PictureClipboard.Read();
        if (content.From is { } from)
        {
            Later(v => v.DuplicatePicture(from));
        }
        else if (content.File is { } file)
        {
            Later(v => v.EditPictureFromFile(file));
        }
        else
        {
            Later(v => v.EditPictureFromClipboard(content.Image));
        }
    }

    private void OnIconKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control || DataContext is not CurrentObjectsViewModel { IsIconMode: true })
        {
            return;
        }

        if (e.Key == Key.C)
        {
            e.Handled = true;
            CopyPicture();
        }
        else if (e.Key == Key.V)
        {
            e.Handled = true;
            PastePicture();
        }
    }

    /// <summary>Файл картинки из Проводника, брошенный на иконку (на пустое место – не принимается).</summary>
    private string? DroppedPicture(DragEventArgs e, out ListBoxItem? item)
    {
        item = ItemsControl.ContainerFromElement(IconList, e.OriginalSource as DependencyObject) as ListBoxItem;
        return item is not null && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files
               && ObjectPictures.IsImageFile(files[0])
            ? files[0]
            : null;
    }

    private void OnIconDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DroppedPicture(e, out _) is not null ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
            return;
        }

        // Прочее – КАК У ТАБЛИЦЫ (решение пользователя, 06.10.2026): объекты из нижней таблицы выбора, брошенные
        // обратно наверх, убираются из выбора.
        OnTopDragOver(sender, e);
    }

    private void OnIconDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            OnTopDrop(sender, e);
            return;
        }

        if (DroppedPicture(e, out var item) is not { } file || item is null)
        {
            return;
        }

        e.Handled = true;
        IconList.SelectedItem = item.DataContext; // картинка – для этой иконки, выделена она одна
        Later(v => v.EditPictureFromFile(file));
    }

    /// <summary>Нажатие в поле иконок: начало возможного перетаскивания и нажатие внутри выделенной пачки.</summary>
    private void OnIconMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
        OnIconPressInSelection(e);
    }

    /// <summary>
    /// Перетаскивание из режима «Иконки» – как из формы: тащится выделенный объект, но только если
    /// потянули за иконку (не за полосу прокрутки и не за пустое место).
    /// </summary>
    private void OnIconMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_isDragging || e.LeftButton != System.Windows.Input.MouseButtonState.Pressed
            || ItemsControl.ContainerFromElement(IconList, e.OriginalSource as DependencyObject) is not ListBoxItem
            || DataContext is not CurrentObjectsViewModel)
        {
            return;
        }

        var pos = e.GetPosition(null);
        if (Math.Abs(pos.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        // Тащатся ВСЕ выделенные иконки, как строки таблицы.
        var rows = IconList.SelectedItems.OfType<DataRowView>().ToList();
        if (rows.Count == 0)
        {
            return;
        }

        _pendingIcon = null; // потащили – выделение оставляем как есть
        StartDrag(IconList, new DataObject(ChosenTableController.DragFormat, rows), DragDropEffects.Copy,
            rows, smallPreview: _appliedIconSize != CurrentObjectsViewModel.IconSizeNormal);
    }

    // ==================== Множественное выделение иконок (решение пользователя, 06.10.2026) ====================
    // Там же, где у таблицы (MultiSelect): Ctrl и Shift, как в Проводнике. Действия окна берут выделение ТАБЛИЦЫ
    // (Grid.SelectedItems) – поле иконок держит его зеркалом в обе стороны.

    private bool _syncingIcons;

    /// <summary>Иконка, по которой нажали в выделенной пачке: выделить её одну, если так и не потащили.</summary>
    private DataRowView? _pendingIcon;

    private void OnIconSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        e.Handled = true; // не путать с выбором таблиц окна
        if (_syncingIcons || !_iconsAttached || IconList.SelectionMode != SelectionMode.Extended
            || Grid.SelectionMode != DataGridSelectionMode.Extended)
        {
            return;
        }

        _syncingIcons = true;
        try
        {
            Mirror(IconList.SelectedItems, Grid.SelectedItems);
        }
        finally
        {
            _syncingIcons = false;
        }
    }

    /// <summary>
    /// Привести выделение <paramref name="target"/> к <paramref name="source"/> РАЗНИЦЕЙ: сперва добавить недостающее, потом
    /// убрать лишнее. Очистка целиком на миг оставляла выделение пустым – привязка SelectedRow становилась пустой и
    /// стирала выделение второй стороны.
    /// </summary>
    private static void Mirror(System.Collections.IList source, System.Collections.IList target)
    {
        var want = source.OfType<DataRowView>().ToList();
        var wanted = want.ToHashSet();
        var existing = target.OfType<DataRowView>().ToHashSet();
        foreach (var row in want.Where(r => !existing.Contains(r)))
        {
            target.Add(row);
        }

        foreach (var row in existing.Where(r => !wanted.Contains(r)))
        {
            target.Remove(row);
        }
    }

    /// <summary>Плитка иконок привязана к списку (см. AttachIcons).</summary>
    private bool _iconsAttached;

    /// <summary>
    /// ПЛИТКА ИКОНОК ПРИВЯЗАНА К СПИСКУ, ТОЛЬКО ПОКА ОНА НА ЭКРАНЕ (замер, решение пользователя искать причину, 09.10.2026;
    /// тест 181): плитка не виртуализирована и строила элемент на каждую запись и скрытой, в режиме «Таблица», – 3 000
    /// объектов: показ окна 27 с вместо 0,7 с, 50 000 – полтора часа. Отвязывается и выделение: пустая плитка иначе стёрла
    /// бы двусторонней привязкой выделенную запись модели. Привязка – список, затем выделение (выделение берётся из модели).
    /// </summary>
    private void AttachIcons(bool on)
    {
        if (on == _iconsAttached)
        {
            return;
        }

        _iconsAttached = on;
        if (on)
        {
            IconList.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(CurrentObjectsViewModel.View)));
            IconList.SetBinding(System.Windows.Controls.Primitives.Selector.SelectedItemProperty,
                new Binding(nameof(CurrentObjectsViewModel.SelectedRow)) { Mode = BindingMode.TwoWay });
        }
        else
        {
            BindingOperations.ClearBinding(IconList, System.Windows.Controls.Primitives.Selector.SelectedItemProperty);
            BindingOperations.ClearBinding(IconList, ItemsControl.ItemsSourceProperty);
        }
    }

    /// <summary>Вид иконок, поставленный списку (-1 – ещё не ставился).</summary>
    private int _appliedIconSize = -1;

    private static readonly ItemsPanelTemplate RowsPanel = PanelOf(Orientation.Horizontal);
    private static readonly ItemsPanelTemplate ColumnsPanel = PanelOf(Orientation.Vertical);

    private static ItemsPanelTemplate PanelOf(Orientation orientation)
    {
        var panel = new FrameworkElementFactory(typeof(IconWrapPanel));
        panel.SetValue(IconWrapPanel.OrientationProperty, orientation);
        var template = new ItemsPanelTemplate(panel);
        template.Seal();
        return template;
    }

    private void OnIconSizeChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CurrentObjectsViewModel.IconSize))
        {
            ApplyIconSize();
        }
    }

    /// <summary>
    /// ВИД ИКОНОК – КОДОМ И ТОЛЬКО ПРИ НАСТОЯЩЕЙ СМЕНЕ (решение пользователя, 10.10.2026; тест 211 `IconRenderSpeedTests`): прежде
    /// шаблон, плитку и прокрутку ставили триггеры стиля по IconSize, и при всякой смене модели (смена действия в окне выбора)
    /// WPF пересчитывал их – генератор списка сбрасывался, все видимые иконки строились заново (замер: смена пункта 800–940 →
    /// 460–540 мс, как в «Таблице»). Крупные и мелкие – одна плитка строками: её не меняем, только шаблон.
    /// </summary>
    private void ApplyIconSize()
    {
        var size = (DataContext as CurrentObjectsViewModel)?.IconSize ?? CurrentObjectsViewModel.IconSizeNormal;
        if (size == _appliedIconSize)
        {
            return;
        }

        _appliedIconSize = size;
        var small = size != CurrentObjectsViewModel.IconSizeNormal;
        var columns = size == CurrentObjectsViewModel.IconSizeList;
        IconList.ItemTemplate = (DataTemplate)FindResource(small ? "IconItemSmall" : "IconItemNormal");
        IconList.Tag = small ? "small" : null;   // отступы строки списка (ItemContainerStyle)
        var panel = columns ? ColumnsPanel : RowsPanel;
        if (!ReferenceEquals(IconList.ItemsPanel, panel))
        {
            IconList.ItemsPanel = panel;
        }

        ScrollViewer.SetHorizontalScrollBarVisibility(IconList, columns ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(IconList, columns ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto);
    }

    /// <summary>Выделение таблицы сменилось не из иконок (переход, восстановление) – иконки за ним.</summary>
    private void SyncIconsFromGrid()
    {
        if (_syncingIcons || !_iconsAttached || IconList.SelectionMode != SelectionMode.Extended)
        {
            return;
        }

        _syncingIcons = true;
        try
        {
            Mirror(Grid.SelectedItems, IconList.SelectedItems);
        }
        finally
        {
            _syncingIcons = false;
        }
    }

    /// <summary>
    /// Нажатие без Ctrl/Shift по иконке из выделенной пачки не сбрасывает пачку сразу – иначе её не перетащить;
    /// не потащили – при отпускании остаётся выделенной она одна (как в Проводнике и в таблице).
    /// </summary>
    private void OnIconPressInSelection(MouseButtonEventArgs e)
    {
        _pendingIcon = null;
        if (IconList.SelectionMode == SelectionMode.Extended && IconList.SelectedItems.Count > 1
            && Keyboard.Modifiers == ModifierKeys.None
            && ItemsControl.ContainerFromElement(IconList, e.OriginalSource as DependencyObject) is ListBoxItem { IsSelected: true } item
            && item.DataContext is DataRowView row)
        {
            _pendingIcon = row;
            item.Focus();
            e.Handled = true;
        }
    }

    private void OnIconMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_pendingIcon is { } row)
        {
            _pendingIcon = null;
            // Присвоение уже выбранной первой строки не меняет SelectedItem и не снимает остальные.
            foreach (var other in IconList.SelectedItems.Cast<object>().Where(item => !ReferenceEquals(item, row)).ToArray())
                IconList.SelectedItems.Remove(other);
            IconList.SelectedItem = row;
        }
    }

    /// <summary>Поле иконок показано – фокус на выделенную иконку: стрелки сразу ходят по ним.</summary>
    private void OnIconsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        // СПРЯТАНО ВСЁ ОКНО (PageCache, окно остаётся на экране), а режим – «Иконки»: привязку не снимаем (09.10.2026). Снятая и
        // поставленная заново, она строила плитку при каждом заходе – ~200–250 мс; спрятанная виртуализированная плитка
        // (IconWrapPanel) не строит ничего.
        AttachIcons(IconList.IsVisible || (!IsVisible && DataContext is CurrentObjectsViewModel { IsIconMode: true }));
        if (!IconList.IsVisible)
        {
            return;
        }

        SyncIconsFromGrid(); // выделенное в таблице выделено и в иконках
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (IconList.SelectedItem is { } selected)
            {
                IconList.ScrollIntoView(selected);
                IconList.UpdateLayout();   // плитка виртуализирована: иконка строится раскладкой после прокрутки
                (IconList.ItemContainerGenerator.ContainerFromItem(selected) as ListBoxItem)?.Focus();
            }
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>Перенос строк списка – тот же, что у перетаскивания (OnTopGridMouseMove); пусто – null.</summary>
    private static IDataObject? RowsData(System.Collections.Generic.List<DataRowView> rows)
        => rows.Count == 0 ? null : new DataObject(ChosenTableController.DragFormat, rows);

    /// <summary>
    /// Первый текстовый (нечисловой) столбец растягиваем на «*», чтобы таблица
    /// занимала всю ширину, если остаётся свободное место. Только ширина — без
    /// перестановки столбцов (перестановка через DisplayIndex подвешивала интерфейс).
    /// </summary>
    /// <summary>
    /// Выделить строку, ради которой был переход, и поставить на неё НАСТОЯЩИЙ фокус: без него
    /// выделение серое, как у неактивной таблицы. Отложенно — сетке нужно закончить раскладку.
    /// </summary>
    private void ApplyPendingFocus()
    {
        if (DataContext is not AL.ViewModels.CurrentObjectsViewModel vm)
        {
            return;
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!vm.TryFocusPending())
            {
                return;
            }

            FocusSelectedRow();
            vm.FocusShown();
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private void OnColumnsGenerated(object? sender, EventArgs e)
    {
        if (sender is not DataGrid grid || grid.ItemsSource is not DataView dv || dv.Table is null)
        {
            return;
        }



        GridColumns.Apply(grid, dv);

        // ТАБЛИЦА ПЕРЕСТРОИЛАСЬ — САМОЕ ВРЕМЯ ВЫДЕЛИТЬ СТРОКУ ПЕРЕХОДА («Посмотреть резерв»).
        // Раньше нельзя: сетка, приняв новый источник, сбрасывает выделение и двусторонней
        // привязкой стирает его в модели окна — из-за этого переход в ДРУГОЕ окно строку не
        // выделял (замечено пользователем дважды).
        ApplyPendingFocus();

        // Восстановить/запоминать ширину столбцов между сеансами. Прежнюю подписку отпускаем:
        // столбцы пересобираются при каждой смене их набора («Рабочее время» в параметрах,
        // появление «Контрагента»), а подписка держала бы все прежние наборы до закрытия окна.
        _widthsRelease?.Invoke();
        _widthsRelease = GridStatePersistence.Track(grid, (DataContext as NavItemViewModel)?.SettingsKey);
        ApplyCounterpartyColumn();

        // Для «Соединить»: пересоздать нижнюю таблицу «выбор» по схеме верхней
        // (набор данных мог смениться — прежний выбор сбрасываем).
        if (DataContext is CurrentObjectsViewModel { UsesChosen: true } mergeVm)
        {
            ChosenGrid.ItemsSource = _chosen.Bind(dv.Table, "ID");
            RestoreChosen(mergeVm, dv);
            UpdateChosenCount();
        }
    }

    /// <summary>
    /// Нижняя таблица «выбор»: ширины столбцов ей задаёт ВЕРХНЯЯ таблица (см. SyncChosenWidths),
    /// поэтому обе читаются как одна. Своей правки ширины у неё нет (CanUserResizeColumns=False в XAML):
    /// столбцы растаскиваются мышью в верхней, а нижняя идёт следом. При нехватке ширины
    /// появляется горизонтальная прокрутка, как у верхней
    /// таблицы, а не сжатие полей.
    /// </summary>

    private void OnChosenColumnsGenerated(object? sender, EventArgs e)
    {
        if (sender is not DataGrid grid || grid.ItemsSource is not DataView dv || dv.Table is null)
        {
            return;
        }

        GridColumns.Apply(grid, dv);
        SyncChosenWidths();
        ApplyCounterpartyColumn();
    }

    /// <summary>
    /// «КОНТРАГЕНТ» В ОКНЕ ВЫБОРА ДЕЙСТВИЯ (07.10.2026): столбец есть в данных у всех действий окна – виден у тех, кому
    /// нужен (см. CurrentObjectsViewModel.CounterpartyColumnShown). Прячется самим столбцом, без пересборки таблицы.
    /// </summary>
    private void OnScopeColumnsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if ((e.PropertyName is nameof(CurrentObjectsViewModel.CounterpartyColumnShown)
            or nameof(CurrentObjectsViewModel.DepartureColumnShown)) && ReferenceEquals(sender, DataContext))
        {
            ApplyCounterpartyColumn();
        }
    }

    private void ApplyCounterpartyColumn()
    {
        if (DataContext is not CurrentObjectsViewModel { IsHosted: true } vm)
        {
            return;
        }

        // И «Выбыл» («Дата выбытия»): в данных у всех пунктов окна, виден у «Все объекты» (09.10.2026).
        var shown = vm.CounterpartyColumnShown ? Visibility.Visible : Visibility.Collapsed;
        var departure = vm.DepartureColumnShown ? Visibility.Visible : Visibility.Collapsed;
        foreach (var grid in new[] { Grid, ChosenGrid })
        {
            foreach (var column in grid.Columns)
            {
                if (column.SortMemberPath == "Контрагент")
                {
                    column.Visibility = shown;
                }
                else if (column.SortMemberPath == "Дата выбытия" && column.Visibility != departure)
                {
                    column.Visibility = departure;
                }
            }
        }
    }

    /// <summary>
    /// ШИРИНА СТОЛБЦОВ НИЖНЕЙ ТАБЛИЦЫ — ТА ЖЕ, ЧТО У ВЕРХНЕЙ (замечание пользователя).
    ///
    /// Таблицы стоя́т одна под другой и показывают ОДИН И ТОТ ЖЕ набор столбцов, поэтому разные
    /// ширины читаются как две разные таблицы. Расходились они по двум причинам: ширины ВЕРХНЕЙ
    /// таблицы восстанавливаются между сеансами (GridStatePersistence), а нижней — нет; и
    /// растащить мышью можно было любую из двух.
    ///
    /// ВЕДЁТ ТОЛЬКО ВЕРХНЯЯ (привязка односторонняя), а нижней правка ширины запрещена вовсе
    /// (CanUserResizeColumns=False в разметке). Двусторонняя связь тут вредна: DataGrid пишет в
    /// Width и сам, при раскладке, и такая запись из НИЖНЕЙ таблицы уходила бы в верхнюю — а за
    /// верхней следит запоминание ширин между сеансами, и файл настроек переписывался бы без
    /// участия пользователя. Заодно ширина главного списка зависела бы от таблицы выбора, где
    /// обычно ноль строк.
    ///
    /// СОПОСТАВЛЕНИЕ ПО НОМЕРУ, А НЕ ПО ЗАГОЛОВКУ: набор столбцов у таблиц один и тот же (нижняя
    /// строится по схеме верхней, тем же обработчиком), а заголовки могут и совпасть — имя
    /// пользовательской свойства справочника вправе повторить служебное.
    ///
    /// Связь заводится, когда столбцы построили ОБЕ таблицы (нижняя строится последней — её
    /// источник данных назначает OnColumnsGenerated верхней), и заводится заново при каждой
    /// пересборке столбцов; прежние подписки при этом отпускаются.
    ///
    /// НЕ ПРИВЯЗКА, А СЛЕЖЕНИЕ ЗА ActualWidth — И ЭТО ГЛАВНОЕ (замечание пользователя: у
    /// текстовых столбцов ширина повторялась, у значковых — нет).
    ///
    /// Значковые столбцы («Тип», «Сч», «Вщ», «Пл») получают ширину «по содержимому»
    /// (DataGridLength.Auto), текстовые и числовые — в точках. И вот что из этого следовало:
    ///   1) привязка к Width передавала вниз САМО СЛОВО «Auto», а не набранную ширину, и нижняя
    ///      таблица подбирала ширину по СВОЕМУ содержимому — а строк в ней обычно нет, поэтому
    ///      значковые столбцы выходили у́же верхних;
    ///   2) для таких столбцов DataGrid, посчитав раскладку, ЗАПИСЫВАЕТ результат обратно в
    ///      Width — обычным присваиванием. Локальное значение убивает привязку, и после первой
    ///      же раскладки связи не оставалось вовсе.
    /// Поэтому следим за ActualWidth (это и есть НАБРАННАЯ ширина в точках) и назначаем её
    /// нижнему столбцу числом. Число DataGrid не пересчитывает — и переписывать его ему незачем.
    /// </summary>
    private void SyncChosenWidths()
    {
        // Прежние подписки отпускаем: столбцы пересобираются, и подписка на выброшенные
        // столбцы держала бы их (и старую таблицу) до закрытия окна.
        foreach (var release in _chosenWidthRelease)
        {
            release();
        }

        _chosenWidthRelease.Clear();

        if (ChosenGrid is null || Grid is null)
        {
            return;
        }

        // ПО НАИМЕНЬШЕМУ ЧИСЛУ СТОЛБЦОВ. Наборы совпадают (нижняя таблица строится по схеме
        // верхней), но при несовпадении лучше связать столько, сколько есть, чем не связать
        // ничего: прежде такая проверка выключала синхронизацию целиком и молча.
        var count = Math.Min(ChosenGrid.Columns.Count, Grid.Columns.Count);
        var actual = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(
            DataGridColumn.ActualWidthProperty, typeof(DataGridColumn));

        for (var i = 0; i < count; i++)
        {
            var upper = Grid.Columns[i];
            var lower = ChosenGrid.Columns[i];

            lower.CanUserResize = false;
            BindingOperations.ClearBinding(lower, DataGridColumn.WidthProperty);

            void Copy(object? sender, EventArgs e)
            {
                // Ширина ещё не посчитана — ждём: событие придёт снова, уже с числом.
                if (upper.ActualWidth > 0)
                {
                    lower.Width = new DataGridLength(upper.ActualWidth);
                }
            }

            actual.AddValueChanged(upper, Copy);
            _chosenWidthRelease.Add(() => actual.RemoveValueChanged(upper, Copy));
            Copy(upper, EventArgs.Empty);
        }
    }

    /// <summary>Отписки от ширин столбцов верхней таблицы (см. SyncChosenWidths).</summary>
    private readonly System.Collections.Generic.List<Action> _chosenWidthRelease = new();

    /// <summary>
    /// Разрешено ли добавить в «выбор» ещё N объектов (ограничение MaxChosen, напр. «Разрезать» — 1).
    /// При превышении показывает сообщение и запрещает добавление.
    /// </summary>
    private bool AllowAdd(int addCount)
    {
        if (DataContext is CurrentObjectsViewModel vm && vm.AddLimit > 0
            && _chosen.Count + addCount > vm.AddLimit)
        {
            vm.ShowChosenLimitMessage();
            return false;
        }

        return true;
    }

    /// <summary>
    /// Притушить иконки выбора, когда действие недоступно: «в выбор» — без выделения в верхней
    /// таблице (и когда предел выбора уже набран); «убрать» — без выделения в НИЖНЕЙ таблице;
    /// «очистить» — когда нижняя таблица пуста.
    /// </summary>
    /// <summary>
    /// КНОПКА ОКНА ВЫБОРА ПО ВЫДЕЛЕННОМУ (решение пользователя, 09.10.2026): притушена, если выбранное действие не примет строки,
    /// которые возьмёт нажатие, – нижнюю таблицу, а если она пуста, выделение вверху. Раскрытый список действий не трогается.
    /// </summary>
    private void RefreshHostButton()
    {
        if (DataContext is not CurrentObjectsViewModel { Host: { } host } vm)
        {
            return;
        }

        var rows = _chosen.Rows();
        if (rows.Count == 0)
        {
            rows = Grid.SelectedItems.OfType<DataRowView>().Where(r => r.Row.RowState != System.Data.DataRowState.Detached).ToList();
        }

        try
        {
            host.SelectionAccepted = vm.AcceptsButtonRows(rows, host.ActiveEntry.Second);
        }
        catch (System.Data.RowNotInTableException)
        {
            host.SelectionAccepted = true;   // строки устарели (общая таблица перезаполнена) – решит нажатие
        }
    }

    private void UpdateChosenButtons()
    {
        RefreshHostButton();
        var upper = Grid.SelectedItems.OfType<DataRowView>().Count();
        var hasChosen = _chosen.Count > 0;
        var chosenSelected = ChosenGrid?.SelectedItems.OfType<DataRowView>().Any() == true;

        if (AddToChosenBtn is not null)
        {
            // «В ВЫБОР» — есть что копировать И есть куда: у операций с пределом (напр.
            // «Разрезать» — один объект) кнопка притухает, когда предел уже набран. Прежде она
            // оставалась яркой и на нажатие отвечала отказом.
            var room = DataContext is CurrentObjectsViewModel { AddLimit: > 0 } lim
                ? _chosen.Count + upper <= lim.AddLimit
                : true;
            AddToChosenBtn.IsEnabled = upper > 0 && room;
        }

        if (RemoveFromChosenBtn is not null)
        {
            // «УБРАТЬ ИЗ ВЫБОРА» убирает ВЫДЕЛЕННЫЕ строки нижней таблицы — значит, и зависит
            // от выделения в ней, а не от того, что таблица не пуста (замечено пользователем:
            // кнопка не притухала). Ничего не выделено — убирать нечего.
            RemoveFromChosenBtn.IsEnabled = chosenSelected;
        }

        if (ClearChosenBtn is not null)
        {
            // «ОЧИСТИТЬ» убирает всё разом — ей довольно непустой таблицы.
            ClearChosenBtn.IsEnabled = hasChosen;
        }
    }


    /// <summary>
    /// Выделение в НИЖНЕЙ таблице сменилось — пересчитать доступность иконок выбора: «убрать
    /// из выбора» работает по выделенным строкам, и без выделения ей делать нечего.
    /// </summary>
    private void OnChosenSelectionChanged(object sender, SelectionChangedEventArgs e)
        => UpdateChosenButtons();

    /// <summary>Скопировать выделенные строки верхней таблицы в нижнюю («выбор»).</summary>
    private void OnAddToChosen(object sender, RoutedEventArgs e)
    {
        var rows = Grid.SelectedItems.OfType<DataRowView>().ToList();
        if (!AllowAdd(rows.Count))
        {
            return;
        }

        _chosen.Add(rows);
        UpdateChosenCount();
    }

    /// <summary>Убрать выделенные строки из нижней таблицы («выбор»).</summary>
    private void OnRemoveFromChosen(object sender, RoutedEventArgs e)
    {
        _chosen.Remove(ChosenGrid.SelectedItems.OfType<DataRowView>());
        UpdateChosenCount();
    }

    /// <summary>Кнопка «Очистить выбор»: убрать из нижней таблицы все строки разом.</summary>
    private void OnClearChosen(object sender, RoutedEventArgs e) => ClearChosen();

    /// <summary>Полностью очистить нижнюю таблицу выбора (и запомненный выбор).</summary>
    private void ClearChosen()
    {
        _chosen.Clear();
        UpdateChosenCount();
    }

    /// <summary>Очистить нижнюю таблицу и выбор, запомненный окном (KeepChosen), – чтобы он не вернулся при следующем показе.</summary>
    private void ClearChosenFully(CurrentObjectsViewModel vm)
    {
        ClearChosen();
        vm.ChosenIds.Clear();
    }

    /// <summary>Двойной щелчок по строке верхней таблицы добавляет её в «выбор».</summary>
    /// <summary>Enter по таблице — то же, что двойной щелчок.</summary>
    private void OnTopKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter)
        {
            return;
        }

        if (DataContext is CurrentObjectsViewModel { PicksDirectly: true } single)
        {
            e.Handled = true;
            single.PickCurrent();
            return;
        }

        // «Актуализировать»: Enter по строке открывает окно правки — то же, что кнопка.
        if (DataContext is CurrentObjectsViewModel { ActualizesDirectly: true } actualize)
        {
            e.Handled = true;
            ActualizeSelected(actualize);
            return;
        }

        // Множественный выбор (Собрать/Смешать/Изменить/Удалить/Передать/Обмен): Enter —
        // как двойной щелчок. Достаточно набрано (MinChosen) — переходим дальше; нет —
        // строки кладутся в нижнюю таблицу выбора.
        if (DataContext is CurrentObjectsViewModel { UsesChosen: true } mergeVm && Grid.SelectedItem is DataRowView)
        {
            e.Handled = true;
            MergePickSelected(mergeVm, sender);
        }
    }

    /// <summary>
    /// Общий обработчик Enter/двойного щелчка для операций с нижней таблицей выбора
    /// («Собрать», «Смешать», «Удалить» …). Двойной клик и Enter ВСЕГДА лишь помещают
    /// выделенные строки в нижнюю таблицу выбора — без перехода в следующее окно.
    /// Единственный быстрый способ перейти дальше: выделить нужное число записей и нажать
    /// кнопку операции (см. <see cref="OnMerge"/>), которая берёт либо нижнюю таблицу, либо
    /// (если она пуста) само выделение верхней.
    /// </summary>
    private void MergePickSelected(CurrentObjectsViewModel mergeVm, object sender)
    {
        var selected = Grid.SelectedItems.OfType<DataRowView>().ToList();
        if (selected.Count == 0)
        {
            return;
        }

        if (!AllowAdd(selected.Count))
        {
            return;
        }

        _chosen.Add(selected);
        UpdateChosenCount();
    }

    private void OnTopRowDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        // Режим одиночного выбора: двойной щелчок сразу выполняет действие.
        if (DataContext is CurrentObjectsViewModel { PicksDirectly: true } single)
        {
            single.PickCurrent();
            return;
        }

        // «Актуализировать»: двойной щелчок по строке открывает окно правки — как кнопка.
        if (DataContext is CurrentObjectsViewModel { ActualizesDirectly: true } actualize)
        {
            ActualizeSelected(actualize);
            return;
        }

        if (DataContext is CurrentObjectsViewModel { UsesChosen: true } mergeVm && Grid.SelectedItem is DataRowView)
        {
            MergePickSelected(mergeVm, sender);
        }
    }

    /// <summary>Двойной щелчок по строке нижней таблицы убирает её из «выбора».</summary>
    private void OnChosenRowDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (ChosenGrid.SelectedItem is DataRowView row)
        {
            _chosen.Remove(new[] { row });
            UpdateChosenCount();
        }
    }

    // Счётчик выбранных убран из интерфейса; метод оставлен ради сохранения выбора.
    private void UpdateChosenCount()
    {
        SaveChosen();
        UpdateChosenButtons();
    }

    /// <summary>Запомнить выбор во ViewModel (экран может быть построен заново).</summary>
    private void SaveChosen()
    {
        if (DataContext is not CurrentObjectsViewModel vm || !vm.KeepChosen)
        {
            return;
        }

        vm.ChosenIds.Clear();
        foreach (var row in _chosen.Rows())
        {
            try
            {
                var v = row["ID"];
                if (v is not (null or DBNull))
                {
                    vm.ChosenIds.Add(Convert.ToInt32(v));
                }
            }
            catch
            {
                // строка уже недоступна — пропускаем
            }
        }
    }

    /// <summary>Вернуть в таблицу выбора строки, запомненные во ViewModel.</summary>
    private void RestoreChosen(CurrentObjectsViewModel vm, DataView dv)
    {
        if (!vm.KeepChosen || vm.ChosenIds.Count == 0 ||
            dv.Table is null || !dv.Table.Columns.Contains("ID"))
        {
            return;
        }

        var wanted = new System.Collections.Generic.HashSet<int>(vm.ChosenIds);
        var rows = new System.Collections.Generic.List<DataRowView>();

        foreach (DataRowView row in dv)
        {
            var v = row["ID"];
            if (v is null or DBNull)
            {
                continue;
            }

            if (wanted.Contains(Convert.ToInt32(v)))
            {
                rows.Add(row);
            }
        }

        if (rows.Count > 0)
        {
            _chosen.Add(rows);
        }
    }

    // ==================== Перетаскивание строк в «выбор» ====================

    private System.Windows.Point _dragStart;

    /// <summary>
    /// ⚠️ ПРИЗНАК «ТАЩИМ» — ОБЩИЙ НА ВСЮ ПРОГРАММУ, а не на окно (был на окно, и это роняло
    /// программу — замечено пользователем).
    ///
    /// Windows допускает ровно ОДНО перетаскивание разом: второй вызов DoDragDrop отвечает
    /// «Перетаскивание уже выполняется» — а это COM-ошибка, то есть срыв потока разметки.
    /// Списков объектов на экране может быть ДВА СРАЗУ: страница под встроенным окном и само
    /// встроенное окно. Каждый — свой снимок разметки, со своим признаком. Пока первый ведёт
    /// перетаскивание (а оно крутит собственный цикл сообщений), мышь проходит над вторым, тот
    /// получает своё «движение мыши», видит у себя «не тащим» — и начинает второе.
    ///
    /// Признак статический: перетаскивание в Системе одно, чьё бы окно его ни начало.
    /// </summary>
    private static bool _isDragging;
    private static long _dragSession;

    /// <summary>
    /// НАЧАТЬ ПЕРЕТАСКИВАНИЕ — единственным путём для всех трёх таблиц окна. Признак «тащим»
    /// ставится и снимается здесь же, а COM-отказ Windows перехватывается: даже под общим
    /// признаком остаётся щель (перетаскивание может идти из ДРУГОГО окна Системы — «Текущие
    /// операции», «Комплект»), и ронять из-за неё программу нельзя. Отказ означает лишь одно:
    /// перетаскивание уже идёт, и второе не нужно.
    /// </summary>
    private static void StartDrag(DependencyObject source, DataObject data, DragDropEffects effects,
        IReadOnlyList<DataRowView>? previewRows = null, bool smallPreview = false)
    {
        _isDragging = true;
        _dragSession++;
        try
        {
            if (previewRows is null)
            {
                DragDrop.DoDragDrop(source, data, effects);
                return;
            }

            var first = previewRows.FirstOrDefault();
            var name = first?.Row.Table.Columns.Contains("Название") == true
                ? first["Название"] as string
                : null;
            var format = first?.Row.Table.Columns.Contains("ТипОбъекта") == true
                ? first["ТипОбъекта"] as int? ?? 0
                : (int?)null;
            ObjectDragFeedback.Run(source, data, effects, name, format, Math.Max(1, previewRows.Count), smallPreview,
                blankWithControl: data.GetDataPresent(ZeroObjectDragFormat));
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            AL.Services.DebugLog.Exception("начало перетаскивания", ex);
        }
        finally
        {
            _isDragging = false;
            _dragSession++;
        }
    }

    /// <summary>
    /// Нажатие началось на ЯЧЕЙКЕ строки (а не на заголовке столбца/его границе-ползунке).
    /// Только тогда движение мышью начинает перетаскивание строк. Иначе перетаскивание
    /// границы столбца (изменение ширины) перехватывалось как перенос выделенной строки —
    /// появлялся курсор-запрет, и столбец не тянулся. Проявлялось после того, как в таблице
    /// появлялось выделение (например, при листании записей).
    /// </summary>
    private bool _topDragFromCell;
    private bool _chosenDragFromCell;

    /// <summary>Ближайший предок нужного вида — по нему находим строку под курсором.</summary>
    private static T? FindParent<T>(DependencyObject? source) where T : DependencyObject
    {
        while (source is not null and not T)
        {
            source = System.Windows.Media.VisualTreeHelper.GetParent(source);
        }

        return source as T;
    }

    /// <summary>Строка, нажатие на которой мы задержали, чтобы не сбить выделение.</summary>
    private DataRowView? _pendingSelect;

    /// <summary>То же для нижней таблицы выбора: чтобы можно было утащить обратно (удалить)
    /// сразу несколько выделенных строк.</summary>
    private DataRowView? _pendingChosen;

    /// <summary>
    /// Нажатие на СТРОКУ, УЖЕ ВХОДЯЩУЮ в выделение, таблица обрабатывает по-своему: она
    /// тут же сбрасывает выделение до одной строки. Из-за этого нельзя было ухватить
    /// несколько записей — к моменту начала переноса оставалась одна.
    ///
    /// Поэтому такое нажатие мы задерживаем (e.Handled) и запоминаем строку. Если
    /// движения не последует, на отпускании кнопки выделим её сами — обычное поведение
    /// сохраняется; а если пользователь потащил, выделение осталось целым.
    /// </summary>
    private void OnTopGridMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
        _pendingSelect = null;

        // Перетаскивать строку можно только если нажали именно на ячейку. Нажатие на
        // заголовок столбца или его границу (изменение ширины) строку не тащит.
        _topDragFromCell = FindParent<DataGridCell>(e.OriginalSource as DependencyObject) is not null;

        // Ctrl и Shift — обычные приёмы работы с выделением, вмешиваться в них нельзя.
        if ((System.Windows.Input.Keyboard.Modifiers &
             (System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift)) != 0)
        {
            return;
        }

        var cell = FindParent<DataGridCell>(e.OriginalSource as DependencyObject);
        if (cell?.DataContext is not DataRowView row || Grid.SelectedItems.Count <= 1)
        {
            return;
        }

        if (Grid.SelectedItems.Contains(row))
        {
            _pendingSelect = row;
            e.Handled = true;
        }
    }

    /// <summary>
    /// Кнопка отпущена без переноса — значит, это был обычный щелчок по строке, и её
    /// надо выделить, как сделала бы сама таблица.
    /// </summary>
    private void OnTopGridMouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (_pendingSelect is not { } row)
        {
            return;
        }

        _pendingSelect = null;
        Grid.SelectedItems.Clear();
        Grid.SelectedItem = row;
    }

    /// <summary>Начало возможного перетаскивания из режима «Форма».</summary>
    private void OnFormGridMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
        // Тащить объект – только за ячейку: нажатие на заголовок или его границу (ширина столбца) объект не тащит
        // (ошибка пользователя, 16.10.2026: «Значение» не сужалось, курсор – перетаскивание объекта).
        _formDragFromCell = FindParent<DataGridCell>(e.OriginalSource as DependencyObject) is not null;
    }

    private bool _formDragFromCell;

    /// <summary>
    /// Перетаскивание из режима «Форма»: тащит ТЕКУЩИЙ объект (SelectedRow), на какой бы
    /// ячейке «Поле/Значение» ни был курсор. Формат тот же, что у таблицы, — объект ложится
    /// и в нижнюю таблицу выбора, и на пункт меню.
    /// </summary>
    private void OnFormGridMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_isDragging || !_formDragFromCell || e.LeftButton != System.Windows.Input.MouseButtonState.Pressed ||
            DataContext is not CurrentObjectsViewModel vm || vm.SelectedRow is not { } row)
        {
            return;
        }

        var pos = e.GetPosition(null);
        if (Math.Abs(pos.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        StartDrag(FormGrid, new DataObject(ChosenTableController.DragFormat,
            new System.Collections.Generic.List<DataRowView> { row }), DragDropEffects.Copy);
    }

    private void OnTopGridMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        // Тащить можно из ЛЮБОГО списка объектов, даже без нижней таблицы выбора:
        // строки переносятся ещё и на пункты левого меню — это быстрый переход
        // в операцию с уже выбранными объектами.
        if (_isDragging || !_topDragFromCell ||
            e.LeftButton != System.Windows.Input.MouseButtonState.Pressed ||
            DataContext is not CurrentObjectsViewModel)
        {
            return;
        }

        var pos = e.GetPosition(null);
        if (Math.Abs(pos.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var rows = Grid.SelectedItems.OfType<DataRowView>().ToList();
        if (rows.Count == 0)
        {
            return;
        }

        _pendingSelect = null; // потащили — выделение оставляем как есть
        StartDrag(Grid, new DataObject(ChosenTableController.DragFormat, rows), DragDropEffects.Copy);
    }

    private void OnChosenDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(ChosenTableController.DragFormat)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private static int? SingleDraggedObjectId(DragEventArgs e)
    {
        var rows = e.Data.GetData(ChosenTableController.DragFormat) as List<DataRowView>
                   ?? e.Data.GetData(ChosenTableController.DragRemoveFormat) as List<DataRowView>;
        if (rows is { Count: 1 } && rows[0].Row.Table.Columns.Contains("ID") && rows[0]["ID"] is not (null or DBNull))
            return Convert.ToInt32(rows[0]["ID"]);
        var objects = e.Data.GetData(DraggedObject.DragFormat) as List<DraggedObject>;
        return objects is { Count: 1 } ? objects[0].Id : null;
    }

    public static readonly DependencyProperty IsSubjectDragOverProperty =
        DependencyProperty.Register(nameof(IsSubjectDragOver), typeof(bool), typeof(CurrentObjectsView),
            new PropertyMetadata(false));

    public bool IsSubjectDragOver
    {
        get => (bool)GetValue(IsSubjectDragOverProperty);
        private set => SetValue(IsSubjectDragOverProperty, value);
    }

    private void OnSubjectAreaDragLeave(object sender, DragEventArgs e)
        => IsSubjectDragOver = false;

    private object? _subjectDragPayload;
    private ObjectChooserViewModel? _subjectDragHost;
    private long _subjectDragSession;
    private bool _subjectDragContainsSubjects;

    private bool DroppedSubjectObjects(DragEventArgs e, ObjectChooserViewModel host)
    {
        object? payload = DroppedObjectRows(e)
            ?? (object?)e.Data.GetData(DraggedObject.DragFormat);
        if (payload is null) return false;
        // WPF может оборачивать IDataObject заново; список объектов остаётся тем же.
        if (!ReferenceEquals(payload, _subjectDragPayload) || !ReferenceEquals(host, _subjectDragHost)
            || _subjectDragSession != _dragSession)
        {
            var ids = payload is List<DataRowView> rows
                ? rows.Select(row => Convert.ToInt32(row["ID"]))
                : (payload as List<DraggedObject>)?.Select(obj => obj.Id);
            _subjectDragContainsSubjects = ids is not null && host.ContainsSubjectObjects(ids);
            _subjectDragPayload = payload;
            _subjectDragHost = host;
            _subjectDragSession = _dragSession;
        }
        return _subjectDragContainsSubjects;
    }

    private void OnHostSubjectDragOver(object sender, DragEventArgs e)
    {
        var host = (DataContext as CurrentObjectsViewModel)?.Host as ObjectChooserViewModel;
        if (host is null)
        {
            e.Effects = DragDropEffects.None;
        }
        else
        {
            var hasSubject = DroppedSubjectObjects(e, host);
            if (DataContext is CurrentObjectsViewModel { ShowsZeroObject: true } && !hasSubject)
            {
                OnZeroDragOver(sender, e);
                IsSubjectDragOver = e.Effects != DragDropEffects.None;
                return;
            }
            e.Effects = hasSubject && host.SubjectEnabled && SingleDraggedObjectId(e) is not null
                ? DragDropEffects.Copy : DragDropEffects.None;
        }
        IsSubjectDragOver = DataContext is CurrentObjectsViewModel { ShowsZeroObject: true }
            && e.Effects != DragDropEffects.None;
        e.Handled = true;
    }

    private void OnHostSubjectDrop(object sender, DragEventArgs e)
    {
        IsSubjectDragOver = false;
        // При отпускании проверяем базу заново: результат наведения не разрешает запись.
        _subjectDragPayload = null;
        if (DataContext is CurrentObjectsViewModel { ShowsZeroObject: true, Host: ObjectChooserViewModel chooser }
            && !DroppedSubjectObjects(e, chooser))
        {
            OnZeroDrop(sender, e);
            return;
        }

        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (SingleDraggedObjectId(e) is int id && DataContext is CurrentObjectsViewModel { Host: ObjectChooserViewModel host }
            && host.TryDropSubjectObject(id)) e.Effects = DragDropEffects.Copy;
    }

    public static readonly DependencyProperty IsToolDragOverProperty =
        DependencyProperty.Register(nameof(IsToolDragOver), typeof(bool), typeof(CurrentObjectsView),
            new PropertyMetadata(false));

    public bool IsToolDragOver
    {
        get => (bool)GetValue(IsToolDragOverProperty);
        private set
        {
            if (IsToolDragOver != value) SetValue(IsToolDragOverProperty, value);
        }
    }

    private void OnHostToolDragLeave(object sender, DragEventArgs e)
        => IsToolDragOver = false;

    private void OnHostToolDragOver(object sender, DragEventArgs e)
    {
        var rows = e.Data.GetData(ChosenTableController.DragFormat) as List<DataRowView>
                   ?? e.Data.GetData(ChosenTableController.DragRemoveFormat) as List<DataRowView>;
        var allowed = rows is { Count: 1 }
            ? !CurrentObjectsViewModel.IsRowPlanned(rows[0]) && !CurrentObjectsViewModel.IsRowAbstract(rows[0])
                && !CurrentObjectsViewModel.IsRowMoney(rows[0])
            : e.Data.GetData(DraggedObject.DragFormat) is List<DraggedObject> { Count: 1 } objects
                && !objects[0].Planned && !objects[0].Money && !AbstractNames.Contains(objects[0].Name);
        e.Effects = allowed && DataContext is CurrentObjectsViewModel { Host: ObjectChooserViewModel }
            ? DragDropEffects.Copy : DragDropEffects.None;
        IsToolDragOver = e.Effects != DragDropEffects.None;
        e.Handled = true;
    }

    private void OnHostToolDrop(object sender, DragEventArgs e)
    {
        IsToolDragOver = false;
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (SingleDraggedObjectId(e) is int id && DataContext is CurrentObjectsViewModel { Host: ObjectChooserViewModel host }
            && host.TryDropToolObject(id)) e.Effects = DragDropEffects.Copy;
    }

    private void OnChosenDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (e.Data.GetData(ChosenTableController.DragFormat) is System.Collections.Generic.List<DataRowView> rows)
        {
            if (!AllowAdd(rows.Count))
            {
                return;
            }

            _chosen.Add(rows);
            e.Effects = DragDropEffects.Copy;
            UpdateChosenCount();
        }
    }

    // Обратное перетаскивание: из нижней таблицы обратно в верхнюю — то же, что убрать.
    private void OnChosenGridMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
        _pendingChosen = null;

        // Тот же принцип, что и для верхней таблицы: тащим строку только с ячейки, а не
        // с заголовка/границы столбца (иначе ломается изменение ширины столбцов).
        _chosenDragFromCell = FindParent<DataGridCell>(e.OriginalSource as DependencyObject) is not null;

        // Ctrl и Shift — обычные приёмы работы с выделением, не вмешиваемся.
        if ((System.Windows.Input.Keyboard.Modifiers &
             (System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift)) != 0)
        {
            return;
        }

        // Нажатие по строке из множественного выделения не сбрасываем — иначе утащить
        // обратно (удалить) можно было бы только одну.
        var cell = FindParent<DataGridCell>(e.OriginalSource as DependencyObject);
        if (cell?.DataContext is not DataRowView row || ChosenGrid.SelectedItems.Count <= 1)
        {
            return;
        }

        if (ChosenGrid.SelectedItems.Contains(row))
        {
            _pendingChosen = row;
            e.Handled = true;
        }
    }

    /// <summary>Нажали по группе, но не потащили — ведём себя как обычный щелчок.</summary>
    private void OnChosenGridMouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (_pendingChosen is not { } row)
        {
            return;
        }

        _pendingChosen = null;
        ChosenGrid.SelectedItems.Clear();
        ChosenGrid.SelectedItem = row;
    }

    private void OnChosenGridMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_isDragging || !_chosenDragFromCell ||
            e.LeftButton != System.Windows.Input.MouseButtonState.Pressed)
        {
            return;
        }

        var pos = e.GetPosition(null);
        if (Math.Abs(pos.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var rows = ChosenGrid.SelectedItems.OfType<DataRowView>().ToList();
        if (rows.Count == 0)
        {
            return;
        }

        _pendingChosen = null; // потащили — выделение оставляем как есть

        // Move — для возврата в верхнюю таблицу (удаление из выбора); Copy — чтобы те же
        // объекты можно было бросить на пункт меню (запуск операции), как из верхней таблицы.
        // Без Copy пункты меню показывали «запрещено».
        StartDrag(ChosenGrid, new DataObject(ChosenTableController.DragRemoveFormat, rows),
            DragDropEffects.Move | DragDropEffects.Copy);
    }

    // ==================== Ярлыки мест хранения (задание пользователя, 11.10.2026) ====================

    /// <summary>Щелчок – открыть ярлык; двойной щелчок – окно «Изменить».</summary>
    private void OnPlaceTabMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: StoragePlaceTab tab }
            || DataContext is not CurrentObjectsViewModel { PlaceHost: { } host } vm)
        {
            return;
        }

        e.Handled = true;
        _placeTabDragStart = e.GetPosition((IInputElement)sender);   // отсюда начинается перетаскивание ярлыка (22.10.2026)
        if (e.ClickCount == 2)
        {
            // Двойной щелчок – то же окно, что «Изменить» правого меню, у любого ярлыка (решение пользователя, 23.10.2026).
            host.SelectedPlace = tab.Value;
            Dispatcher.BeginInvoke(() => vm.EditPlace(tab));
            return;
        }

        host.SelectedPlace = tab.Value;
    }

    /// <summary>Правое меню ярлыка → «Изменить»: переименовать место (окно значения словаря); пользователь остаётся здесь.</summary>
    private void OnPlaceTabEdit(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: StoragePlaceTab tab } && DataContext is CurrentObjectsViewModel vm)
        {
            // Меню закрывается раньше, чем откроется окно: иначе оно перекрыло бы его.
            Dispatcher.BeginInvoke(() => vm.EditPlace(tab));
        }
    }

    /// <summary>«+» в конце полосы ярлыков – новый ярлык в конец, как лист в Экселе (решение пользователя, 23.10.2026: вместо «Добавить» правого меню).</summary>
    private void OnPlaceTabPlus(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is CurrentObjectsViewModel vm)
        {
            e.Handled = true;
            Dispatcher.BeginInvoke(() => vm.AddPlace(null));
        }
    }

    /// <summary>Правое меню ярлыка → «Удалить»: как значение словаря в «Свойствах» (22.10.2026).</summary>
    private void OnPlaceTabDelete(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: StoragePlaceTab tab } && DataContext is CurrentObjectsViewModel vm)
        {
            Dispatcher.BeginInvoke(() => vm.DeletePlace(tab));
        }
    }

    /// <summary>Перетаскивание ярлыка (22.10.2026): формат данных – значение места.</summary>
    private const string PlaceTabDragFormat = "AL.StoragePlaceTab";

    private Point? _placeTabDragStart;

    /// <summary>
    /// ЯРЛЫКИ МЕНЯЮТСЯ МЕСТАМИ ПЕРЕТАСКИВАНИЕМ (решение пользователя, 22.10.2026): нажали на ярлык (кроме основного – он всегда первый) и
    /// повели – ярлык тащится; брошенный на другой ярлык встаёт на его место.
    /// </summary>
    private void OnPlaceTabMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _placeTabDragStart = null;
            return;
        }

        if (sender is not FrameworkElement { DataContext: StoragePlaceTab tab } element || tab.IsMain)
        {
            return;
        }

        var at = e.GetPosition(element);
        if (_placeTabDragStart is not { } start)
        {
            _placeTabDragStart = at;
            return;
        }

        if (Math.Abs(at.X - start.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(at.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _placeTabDragStart = null;
        DragDrop.DoDragDrop(element, new DataObject(PlaceTabDragFormat, tab.Value), DragDropEffects.Move);
    }

    private void OnPlaceTabDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(PlaceTabDragFormat) ? DragDropEffects.Move
            : e.Data.GetDataPresent(ChosenTableController.DragFormat) || e.Data.GetDataPresent(ChosenTableController.DragRemoveFormat)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>Строки верхней или нижней таблицы брошены на ярлык – «Переместить» туда без окна; брошен ярлык – встаёт на место этого.</summary>
    private void OnPlaceTabDrop(object sender, DragEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: StoragePlaceTab tab } || DataContext is not CurrentObjectsViewModel vm)
        {
            return;
        }

        if (e.Data.GetData(PlaceTabDragFormat) is string dragged)
        {
            e.Handled = true;
            Dispatcher.BeginInvoke(() => vm.MovePlaceTab(dragged, tab));
            return;
        }

        var rows = e.Data.GetData(ChosenTableController.DragFormat) as System.Collections.Generic.List<DataRowView>
                   ?? e.Data.GetData(ChosenTableController.DragRemoveFormat) as System.Collections.Generic.List<DataRowView>;
        if (rows is null || rows.Count == 0)
        {
            return;
        }

        e.Handled = true;
        var ids = new System.Collections.Generic.List<int>();
        foreach (var r in rows)
        {
            if (r.Row.RowState != DataRowState.Detached && r.Row.Table.Columns.Contains("ID") && r["ID"] is not (null or DBNull))
            {
                ids.Add(Convert.ToInt32(r["ID"]));
            }
        }

        // Перемещённые объекты – уже другие записи (прежние выбыли): из нижней таблицы их строки убираем.
        var moved = new System.Collections.Generic.HashSet<int>(ids);
        _chosen.Remove(_chosen.Rows().Where(r => r.Row.Table.Columns.Contains("ID") && r["ID"] is not (null or DBNull)
                                                 && moved.Contains(Convert.ToInt32(r["ID"]))).ToList());
        UpdateChosenCount();

        Dispatcher.BeginInvoke(() => vm.MoveToPlace(ids, tab.Value));
    }

    private void OnTopDragOver(object sender, DragEventArgs e)
    {
        if (IsZeroDrag(e) && DataContext is CurrentObjectsViewModel { ShowsZeroObject: true }) { e.Effects = DragDropEffects.Copy; e.Handled = true; return; }
        e.Effects = e.Data.GetDataPresent(ChosenTableController.DragRemoveFormat)
            ? DragDropEffects.Move
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnTopDrop(object sender, DragEventArgs e)
    {
        if (TryDropZero(e, Grid.SelectedItems.OfType<DataRowView>().ToList())) return;
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (e.Data.GetData(ChosenTableController.DragRemoveFormat) is System.Collections.Generic.List<DataRowView> rows)
        {
            e.Effects = DragDropEffects.Move;
            _chosen.Remove(rows);
            UpdateChosenCount();
        }
    }

    /// <summary>
    /// Объекты перетащили на пункт меню: кладём их в нижнюю таблицу выбора и запускаем
    /// действие операции. Таблица заполняется НЕ для вида: нажав «Назад» во втором окне,
    /// пользователь должен увидеть свой выбор на месте, а не пустоту.
    ///
    /// ЖДЁМ ГОТОВНОСТИ. Экран мог только что стать текущим: данные ещё не прочитаны, а
    /// нижняя таблица получает схему лишь после того, как верхняя построит столбцы
    /// (<c>OnColumnsGenerated</c>). Если начать сразу, выбор молча не заполнится, и
    /// операция откажет — «поместите хотя бы один объект». Поэтому пробуем несколько
    /// раз, отпуская поток между попытками.
    /// </summary>
    private void OnChosenRequested(System.Collections.Generic.IReadOnlyList<int> ids)
    {
        // ПЕРВОЕ ОКНО НА ВРЕМЯ ПЕРЕХОДА НЕ ПОКАЗЫВАЕМ ВОВСЕ (решение пользователя). Бросив
        // объекты на пункт меню, человек ждёт ВТОРОГО окна, а видел два: сначала первое
        // (прежде — притушенное), потом поверх него второе. Теперь первое остаётся невидимым,
        // пока второе не закроется: нажали «Назад» — оно тут же проступает с заполненным
        // выбором, как и было.
        //
        // САМО ОЖИДАНИЕ ЭТИМ НЕ УБИРАЕТСЯ: чтобы открыть второе окно, надо найти строки
        // брошенных объектов, а для этого первое окно читает свой список из базы. Открывать
        // второе прямо по номерам объектов, не читая списка, — отдельная работа.
        JumpDim(true);
        TryFillChosen(ids, attemptsLeft: 12);
    }

    /// <summary>
    /// Спрятать (или вернуть) окно на время перехода ко второму окну. ПОЛНАЯ прозрачность, а
    /// не притухание: пользователю нужно второе окно, а первое на этом пути — лишний кадр.
    /// Прозрачность, а не Visibility: разметка остаётся построенной, и возврат не стоит
    /// ничего — окно просто проступает.
    ///
    /// ГАСИМ ВСЮ ПРАВУЮ ПАНЕЛЬ, А НЕ СЕБЯ: заголовок раздела живёт в общей шапке, выше страницы,
    /// и первое окно проступало им (см. MainWindow.DimShellPage).
    /// </summary>
    private static void JumpDim(bool on) => MainWindow.DimShellPage(on);

    private void TryFillChosen(System.Collections.Generic.IReadOnlyList<int> ids, int attemptsLeft)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (DataContext is not CurrentObjectsViewModel vm)
            {
                JumpDim(false);
                return;
            }

            vm.PendingChosen = null; // просьба принята

            var rows = new System.Collections.Generic.List<DataRowView>();
            if (vm.View is not null)
            {
                foreach (DataRowView row in vm.View)
                {
                    if (row.Row.Table.Columns.Contains("ID") && row["ID"] is not (null or DBNull)
                        && ids.Contains(Convert.ToInt32(row["ID"])))
                    {
                        rows.Add(row);
                    }
                }
            }

            // Данных ещё нет или схема нижней таблицы не готова — подождём такт.
            var needChosen = vm.UsesChosen;
            var notReady = rows.Count != ids.Count || (needChosen && !_chosen.HasSchema);

            if (notReady)
            {
                if (attemptsLeft > 0)
                {
                    TryFillChosen(ids, attemptsLeft - 1);
                }
                else
                {
                    // Не дождались: объект либо не проходит отбор экрана, либо выбыл.
                    // Окно возвращаем ДО сообщения — оно и так закроет собой полокна.
                    JumpDim(false);
                    vm.NoAutoRunOnce = false;
                    vm.ShowNotSuitableMessage(ids);
                }

                return;
            }

            // Выделяем строки в верхней таблице — так виден исходный выбор. В режиме
            // одиночного выделения (экраны PickSingle: «Разрезать»/«Разделить» и т.п.)
            // трогать SelectedItems НЕЛЬЗЯ (исключение WPF) — там выделяем одну строку
            // через SelectedItem.
            if (Grid.SelectionMode == DataGridSelectionMode.Extended)
            {
                Grid.SelectedItems.Clear();
                foreach (var row in rows)
                {
                    Grid.SelectedItems.Add(row);
                }
            }
            else
            {
                Grid.SelectedItem = rows.Count > 0 ? rows[0] : null;
            }

            // Экраны с нижней таблицей выбора получают объекты через неё, остальные —
            // напрямую из выделения.
            var action = rows;
            if (needChosen)
            {
                _chosen.Clear();
                _chosen.Add(rows);
                UpdateChosenCount();
                action = _chosen.Rows();
            }

            // Экраны, где действие нельзя выполнить сразу после набора объектов
            // («Передать»: сначала нужно выбрать контрагента-получателя прямо здесь же),
            // остаются открытыми с заполненной таблицей выбора. Иначе перетаскивание
            // объектов на пункт меню тут же запускало бы действие — и упиралось в
            // сообщение «Выберите контрагента», не дав его выбрать.
            // Прямой путь правого меню не удался (отказ, «Назад») – выбор лежит, действие не запускается повторно (RunFromMenu).
            if (!vm.AutoRunAfterChosen || vm.NoAutoRunOnce)
            {
                // Субъект не выбран: мигание указывает, где его выбрать.
                if (!vm.AutoRunAfterChosen && vm.FlashesMissingSubject)
                {
                    FlashHostSubject();
                }

                vm.NoAutoRunOnce = false;
                JumpDim(false);
                return;
            }

            // ГЛАВНОЕ ПРАВИЛО. Объектов достаточно — сразу открываем второе окно
            // операции: выбор сделан, задерживать пользователя незачем.
            //
            // Единственное исключение: операции нужно больше объектов, чем перетащили
            // («Соединить» с одним объектом). Тогда остаёмся в первом окне с заполненной
            // таблицей выбора — чтобы добавить остальные. Сообщение об отказе при этом НЕ
            // показываем: пользователь ничего не нарушил, ему просто нужно дотащить
            // второй объект.
            if (action.Count < vm.MinChosen)
            {
                JumpDim(false);
                return;
            }

            // ВТОРОЕ ОКНО ОТКРЫВАЕТСЯ ЗДЕСЬ, и вызов не возвращается, пока оно не закроется
            // (вложенный цикл показа). Значит, притухание держится ровно до его появления,
            // а яркость возвращается вместе с самим первым окном.
            bool ran;
            var refused = false;
            try
            {
                ran = RunWatched(() =>
                {
                    // ОТРИЦАТЕЛЬНЫЙ (плановое выбытие) объект — та же проверка, что и в кнопочном
                    // пути (см. OnMerge). Сюда объект попадает не только строкой списка, но и
                    // подстановкой по названию (перетащили строку СПРАВОЧНИКА), а у той ни знака,
                    // ни разряда не видно: AcceptsRow пропускает, и до этой строки доезжала
                    // «обязанность отдать».
                    if (action.Count > 0 && vm.RejectNegativeSelection(action))
                    {
                        return false;
                    }

                    // Зарезервированный объект — вопрос, а не отказ (решение пользователя, 12.09.2026) – перед окном операции, после проверок
                    // (20.10.2026, см. OperationGate).
                    return action.Count > 0 && vm.RunSelectionActionAsked(action);
                }, out refused);
            }
            finally
            {
                // ЯРКОСТЬ ВОЗВРАЩАЕТСЯ ДАЖЕ ПРИ СБОЕ. Притухшее окно, оставшееся притухшим
                // навсегда, выглядит как поломка сильнее любой ошибки: вернуть его больше
                // некому — второго вызова JumpDim(false) на этом пути нет.
                JumpDim(false);
            }

            // Отказ по составу выбора — мигаем нижней таблицей, куда легли брошенные объекты.
            if (refused && needChosen)
            {
                BlinkChosen();
            }

            if (ran)
            {
                // Операция выполнена — нижняя таблица выбора очищается; список – как после всякого действия (момент – «сейчас»,
                // извещения, напоминания о цене и валюте; ошибка пользователя, 15.10.2026 – прежде простое перечитывание).
                ClearChosen();
                vm.RefreshAfterOperation();
            }
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    /// ВЫПОЛНИТЬ ДЕЙСТВИЕ И УЗНАТЬ, ОТКАЗАНО ЛИ ПО СОСТАВУ ВЫБОРА (решение пользователя,
    /// 22.09.2026). Отказ – действие не выполнено, а до второго окна было показано сообщение
    /// («Операция работает с одним отрицательным объектом.», «нужно не менее двух объектов» и
    /// т. п.; проверки живут и в первом окне, и в Load второго – следим за всеми разом, а не за
    /// каждым текстом). Сообщения внутри открывшегося второго окна не в счёт, как и помеченные
    /// моделью «не о выборе» (<see cref="CurrentObjectsViewModel.OffSelectionMessage"/>).
    /// </summary>
    private bool RunWatched(Func<bool> run, out bool refused)
    {
        var vm = DataContext as CurrentObjectsViewModel;
        if (vm is not null)
        {
            vm.OffSelectionMessage = false;
            vm.SubjectMissingMessage = false;
        }

        // ОРУДИЕ «РАБОТЫ ВЫПОЛНЕНА» – живой преемник выбранного в поле «Орудие:» (27.10.2026): прежняя версия могла уйти в прошлом действии.
        (vm?.Host as ObjectChooserViewModel)?.RefreshTool();

        // ОБЪЕКТ ДЕЙСТВИЯ – ДО ЗАПИСИ (решение пользователя, 21.10.2026: «если после выполнения операции объект не удаляется, то оставлять
        // фокус на нём»): выделенная строка верхней таблицы, без неё – первая строка нижней.
        var focusId = FocusCandidate(vm);
        // ВЫДЕЛЕНИЕ НЕ СЕРЕЕТ (замечание пользователя, 21.10.2026: «смаргивание на орудии»): окно действия забирает фокус, и после записи
        // выделенная строка до возврата фокуса рисовалась серой – синяя, серая, снова синяя. На время записи – синей, как в правом меню.
        HoldSelectionLook(true);

        var message = false;
        var window = false;
        void OnShown(object? content)
        {
            if (window)
            {
                return;
            }

            if (content is MessagePanel)
            {
                message = true;
            }
            else
            {
                window = true;
            }
        }

        AL.Services.ShellHost.Shown += OnShown;
        bool ran;
        try
        {
            ran = run();
        }
        catch
        {
            HoldSelectionLook(false);
            throw;
        }
        finally
        {
            AL.Services.ShellHost.Shown -= OnShown;
        }

        refused = !ran && message && !window && vm?.OffSelectionMessage != true;
        // СУБЪЕКТ НЕ ВЫБРАН – после сообщения мигает поле «Субъект:» (решение пользователя, 26.10.2026; образец – правое меню «Потребить»).
        if (!ran && vm?.SubjectMissingMessage == true && vm.Host is null)
        {
            FlashHostSubject();
        }

        if (ran)
        {
            // Преемник – ДО возврата на «Текущие объекты» и перечитывания: строка выделяется самим перечитыванием, без смаргивания
            // (замечание пользователя, 21.10.2026); фокус таблице – после него.
            var target = focusId is int id ? vm?.PrepareSuccessorFocus(id) : null;
            ReturnToCurrentObjects(now: true);
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() =>
            {
                target?.DeliverPendingFocus();
                // Фокус ставится тактом Background (ApplyPendingFocus) – синий вид отпускается после него.
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() => HoldSelectionLook(false)));
            }));
        }
        else
        {
            HoldSelectionLook(false);
        }

        return ran;
    }

    /// <summary>
    /// ПРАВОЕ МЕНЮ – ВТОРОЕ ОКНО СРАЗУ (решение пользователя, 21.10.2026: «по правому меню открывается вдвое дольше, чем кнопкой»):
    /// прежде переход на действие читал и строил его список под спрятанной панелью (~400 мс на 300 объектах) и лишь потом открывал
    /// второе окно. Теперь действие того же окна выбора выполняется по строкам пробы (те же навязанные отборы, что у пункта меню),
    /// с показанного экрана. true – выполнено (окно выбора уже на «Текущих объектах»); false – отказ или «Назад» (зовущий идёт
    /// прежним путём – первое окно действия с заполненной нижней таблицей, без запуска); null – строк пробы нет.
    /// </summary>
    public bool? RunFromMenu(CurrentObjectsViewModel target, IReadOnlyList<int> ids)
    {
        if (DataContext is not CurrentObjectsViewModel)
        {
            return null;
        }

        System.Data.DataTable? table;
        try
        {
            table = target.ProbeTable(ids);
        }
        catch (Exception ex)
        {
            AL.Services.DebugLog.Write($"правое меню: строки для «{target.Title}» не прочитаны – {ex.Message}");
            return null;
        }

        if (table is null || table.Rows.Count != ids.Distinct().Count())
        {
            return null;
        }

        var rows = table.DefaultView.Cast<DataRowView>().ToList();
        target.HoldLoad = true;   // общая таблица окна выбора – показанного экрана
        bool ran;
        try
        {
            ran = RunWatched(() => !target.RejectNegativeSelection(rows) && target.RunSelectionActionAsked(rows), out _);
        }
        finally
        {
            target.HoldLoad = false;
        }

        if (ran)
        {
            // Показанный список (после действия – «Текущие объекты») перечитывается, как после всякого действия.
            ClearChosen();
            (DataContext as CurrentObjectsViewModel ?? target).RefreshAfterOperation();
        }

        return ran;
    }

    /// <summary>Выделение верхней таблицы – синим и без фокуса (подмена «серых» кистей, как в RowDropMenu) либо обычным.</summary>
    private void HoldSelectionLook(bool hold)
    {
        if (hold)
        {
            Grid.Resources[SystemColors.InactiveSelectionHighlightBrushKey] = SystemColors.HighlightBrush;
            Grid.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey] = SystemColors.HighlightTextBrush;
        }
        else
        {
            Grid.Resources.Remove(SystemColors.InactiveSelectionHighlightBrushKey);
            Grid.Resources.Remove(SystemColors.InactiveSelectionHighlightTextBrushKey);
        }

        SelectionLook.SetHoldActive(Grid, hold);
    }

    /// <summary>Объект, на котором оставить курсор после действия: выделенная строка верхней таблицы, без неё – первая нижней.</summary>
    private int? FocusCandidate(CurrentObjectsViewModel? vm)
    {
        static int? IdOf(System.Data.DataRowView? row)
            => row is not null && row.Row.RowState != System.Data.DataRowState.Detached && row.Row.Table.Columns.Contains("ID")
               && row["ID"] is not (null or DBNull) ? Convert.ToInt32(row["ID"]) : null;

        return IdOf(vm?.SelectedRow) ?? IdOf(_chosen.Rows().FirstOrDefault());
    }

    /// <summary>
    /// «1. ОБЪЕКТЫ»: ПОСЛЕ ВЫПОЛНЕНИЯ ДЕЙСТВИЯ ИЛИ ОТЧЁТА – НА «ТЕКУЩИЕ ОБЪЕКТЫ» (решение пользователя, 15.10.2026). После действия – СРАЗУ
    /// (<paramref name="now"/>; «смаргивание», замечание пользователя, 19.10.2026): прежде тактом позже, и между ними отрисовывался список
    /// действия, перечитанный после записи; теперь он не показан и не перечитывается (RefreshAfterOperation). После отчёта «Трассировки» –
    /// тактом позже, как прежде. Окно «2. Операции» не переключается.
    /// </summary>
    private void ReturnToCurrentObjects(bool now = false)
    {
        if (DataContext is CurrentObjectsViewModel { Host: ObjectChooserViewModel host } vm)
        {
            // Нижняя таблица после действия или закрытого отчёта – пустая (решение пользователя, 18.10.2026).
            ClearChosenFully(vm);
            host.CarriedRows = null;
            if (now)
            {
                host.ReturnToFirst();
                return;
            }

            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(host.ReturnToFirst));
        }
    }

    /// <summary>
    /// МИГНУТЬ НИЖНЕЙ ТАБЛИЦЕЙ ВЫБОРА – как при её наполнении: отказ относится к объектам, что
    /// лежат в ней, а не к выделению вверху. Мигаем ПОСЛЕ сообщения: пока оно показано, правую
    /// панель закрывает встроенное окно, и вспышки не видно.
    /// </summary>
    private void BlinkChosen()
    {
        if (_chosen.Count > 0)
        {
            FlashEffects.PulseBorder(ChosenFlash, error: true);
        }
    }

    /// <summary>Накладная принята — мигнуть верхней таблицей (см. подписку в OnLoaded).</summary>
    private void OnPacketAccepted() => FlashEffects.PulseBorder(TopFlash);

    /// <summary>Переход просит выделить строку — ставим на неё фокус (см. ApplyPendingFocus).</summary>
    private void OnFocusRequested() => ApplyPendingFocus();

    /// <summary>Окно выбора спрятано и показано снова (StaysAttached, 09.10.2026) – то же, что Loaded / Unloaded при снятии с экрана.</summary>
    public void OnShownAgain() => OnLoaded(this, new RoutedEventArgs());

    /// <summary>
    /// Спрятано: как Unloaded, но запоминание ширин столбцов остаётся – окно не снято, а снова поставленное запоминание
    /// переприменяло бы ширины и раскладывало все ячейки заново (~250 мс).
    /// </summary>
    public void OnHidden()
    {
        var widths = _widthsRelease;
        var chosenWidths = _chosenWidthRelease.ToList();
        _widthsRelease = null;
        _chosenWidthRelease.Clear();
        OnUnloaded(this, new RoutedEventArgs());
        _widthsRelease = widths;
        _chosenWidthRelease.AddRange(chosenWidths);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        using var timing = AL.Services.NavTiming.Scope("окно объектов: OnLoaded (с чтением списка)");
        // Страница могла быть построена заранее или снята с экрана: общую высоту
        // за это время могло изменить другое окно выбора.
        ApplyChosenHeight();
        if (_reattached)
        {
            _reattached = false;
            ReattachAsFresh();
        }

        if (DataContext is CurrentObjectsViewModel jumpVm)
        {
            // Подписка одна на экран: повторное Loaded не должно её удваивать.
            jumpVm.ChosenRequested -= OnChosenRequested;
            jumpVm.ChosenRequested += OnChosenRequested;

            // ПРИНЯТАЯ НАКЛАДНАЯ — ЗЕЛЁНОЕ МИГАНИЕ ВЕРХНЕЙ ТАБЛИЦЫ. Сообщения об успехе нет
            // (решение пользователя), и вспышка — единственный знак, что список пополнился.
            // Тот же механизм, что у нижней таблицы при выборе объектов.
            jumpVm.PacketAccepted -= OnPacketAccepted;
            jumpVm.PacketAccepted += OnPacketAccepted;

            // ПЕРЕХОД «ПОСМОТРЕТЬ РЕЗЕРВ» В СВОЁМ ЖЕ ОКНЕ: таблица не перестраивается, и о
            // переходе она иначе не узнает — выделение оставалось серым, без фокуса.
            jumpVm.FocusRequested -= OnFocusRequested;
            jumpVm.FocusRequested += OnFocusRequested;

            // Окно выбора действия: перед сменой действия снять нижнюю таблицу и выделение (07.10.2026).
            if (jumpVm.Host is { } chooser)
            {
                chooser.Leaving -= OnHostLeaving;
                chooser.Leaving += OnHostLeaving;
                chooser.SubjectErrorRequested -= FlashHostSubject;
                chooser.SubjectErrorRequested += FlashHostSubject;
            }

            // Объекты могли прилететь ДО того, как экран построился: тогда просьба ждёт
            // здесь. Забираем её — иначе перетаскивание на непосещённый экран приводило
            // только в первое окно, без выбора.
            if (jumpVm.PendingChosen is { Count: > 0 } waiting)
            {
                jumpVm.PendingChosen = null;
                OnChosenRequested(waiting);
            }
        }

        if (DataContext is CurrentObjectsViewModel vm)
        {
            // Множественный выбор — для «Соединить»; иначе одиночный.
            Grid.SelectionMode = vm.MultiSelect ? DataGridSelectionMode.Extended : DataGridSelectionMode.Single;
            // Иконки – множественное выделение там же, где у таблицы (решение пользователя, 06.10.2026).
            IconList.SelectionMode = vm.MultiSelect ? SelectionMode.Extended : SelectionMode.Single;
            vm.Activate();
        }

        // Таблица появляется, когда посчитана разметка, — иначе видно, как столбцы
        // «по содержимому» встают на место. Подробности — в GridReveal.
        // СМЕНА ДЕЙСТВИЯ В ОКНЕ ВЫБОРА – КАК ФИЛЬТРАЦИЯ (решение пользователя, 07.10.2026): таблица на месте, только
        // перечитывается; плавное появление – лишь при открытии окна, иначе смена действия «смаргивала».
        if (!_sameChooser)
        {
            GridReveal.AfterLayout(Grid);
        }

        _sameChooser = false;
        ApplyCounterpartyColumn();

        // Пришли переходом «Посмотреть резерв» — выделяем строку, ради которой шли. Здесь же,
        // а не только при пересборке столбцов: набор столбцов мог и не измениться.
        ApplyPendingFocus();
    }

    /// <summary>Окно снято с экрана (Unloaded) – следующее Loaded ставит запомненную разметку обратно (см. PageCache).</summary>
    private bool _reattached;

    /// <summary>
    /// ЗАПОМНЕННОЕ ОКНО ПОСТАВЛЕНО ОБРАТНО (PageCache, решение пользователя, 08.10.2026) – КАК НОВОЕ: прежде при каждом
    /// приходе строилась новая разметка, и нижняя таблица выбора начиналась пустой (кроме окон, помнящих выбор, –
    /// KeepChosen), а ширины столбцов запоминались заново. Уход снял и запоминание ширин (OnUnloaded), а столбцы при
    /// возврате не пересобираются, если набор их прежний.
    /// </summary>
    private void ReattachAsFresh()
    {
        if (Grid.ItemsSource is not DataView dv || dv.Table is null)
        {
            return;
        }

        if (DataContext is CurrentObjectsViewModel { UsesChosen: true } vm)
        {
            ChosenGrid.ItemsSource = _chosen.Bind(dv.Table, "ID");
            RestoreChosen(vm, dv);
            UpdateChosenCount();
        }

        if (_widthsRelease is null && Grid.Columns.Count > 0)
        {
            _widthsRelease = GridStatePersistence.Track(Grid, (DataContext as NavItemViewModel)?.SettingsKey);
        }
    }

    /// <summary>Отпустить подписку на ширины прежнего набора столбцов.</summary>
    private System.Action? _widthsRelease;

    /// <summary>
    /// ЭКРАН УХОДИТ — ОТПИСЫВАЕМСЯ. Модель окна живёт от старта программы (её держит левое
    /// меню), а сам экран строится по шаблону ЗАНОВО на каждый приход сюда. Без отписки каждое
    /// посещение оставляло бы в её событиях ещё один мёртвый экран со всей его таблицей: после
    /// сорока переходов просьба «выбрать объекты» приходила бы в сорок окон разом.
    /// </summary>
    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        IsSubjectDragOver = false;
        IsToolDragOver = false;
        _reattached = true;
        if (DataContext is CurrentObjectsViewModel vm)
        {
            vm.ChosenRequested -= OnChosenRequested;
            vm.FocusRequested -= OnFocusRequested;
            if (vm.Host is { } chooser)
            {
                chooser.Leaving -= OnHostLeaving;
                chooser.SubjectErrorRequested -= FlashHostSubject;
            }
        }

        _widthsRelease?.Invoke();
        _widthsRelease = null;

        // Слежение за ширинами столбцов верхней таблицы — тоже подписка, и тоже держала бы
        // ушедший экран (см. SyncChosenWidths).
        foreach (var release in _chosenWidthRelease)
        {
            release();
        }

        _chosenWidthRelease.Clear();
    }

    /// <summary>Кнопка «Назад» — закрыть встроенный экран, ничего не выполняя.</summary>
    /// <summary>«Загрузить всю корреспонденцию»: принять всё из входящей папки (см. LoadAllMail).</summary>
    /// <summary>
    /// ПОСМОТРЕТЬ РЕЗЕРВ (решение пользователя, 12.09.2026, п. 15 ТЗ): перейти ко второй половине
    /// резерва. Порядок поиска задаёт сама модель окна (своё окно → противоположное → «Все
    /// объекты»); здесь — только вызов.
    /// </summary>
    private void OnObjectReserve(object sender, RoutedEventArgs e)
    {
        if (DataContext is AL.ViewModels.CurrentObjectsViewModel vm)
        {
            vm.OpenReserve();
        }
    }

    /// <summary>«Посмотреть операцию»: к операции, которой создан объект (см. модель).</summary>
    private void OnOpenOperation(object sender, RoutedEventArgs e)
    {
        if (DataContext is AL.ViewModels.CurrentObjectsViewModel vm)
        {
            vm.OpenOperation();
        }
    }

    private void OnOpenDocument(object sender, RoutedEventArgs e)
    {
        if (DataContext is AL.ViewModels.CurrentObjectsViewModel vm)
        {
            vm.OpenDocument();
        }
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (DataContext is CurrentObjectsViewModel vm)
        {
            vm.GoBack();
        }
    }

    /// <summary>
    /// ПОСМОТРЕТЬ ЦЕНУ выбранного объекта: открыть «Справочник объектов» прямо на нём. Цена —
    /// свойство НАЗВАНИЯ, а не экземпляра, поэтому переходим по названию; переход (со сменой
    /// пункта меню) делает оболочка (см. MainViewModel.OpenObjectPrice).
    /// </summary>
    private void OnObjectPrice(object sender, RoutedEventArgs e)
    {
        if (SelectedObjectName() is not { Length: > 0 } name)
        {
            return;
        }

        // CTRL — СРАЗУ В ПРАВКУ (решение пользователя): за ценой в справочник ходят затем,
        // чтобы её посмотреть либо вписать новую; во втором случае таблица — лишний шаг.
        (Application.Current?.MainWindow?.DataContext as MainViewModel)
            ?.OpenObjectPrice(name, edit: CtrlHeld());
    }

    /// <summary>
    /// ЗНАЧОК ВАЛЮТЫ: допсправочник валют на этой записи; с Ctrl — сразу её правка (вписать
    /// курс). У неденежного объекта кнопка притушена (см. SelectedIsMoney).
    /// </summary>
    private void OnObjectCurrency(object sender, RoutedEventArgs e)
    {
        if (SelectedObjectName() is not { Length: > 0 } name)
        {
            return;
        }

        (Application.Current?.MainWindow?.DataContext as MainViewModel)
            ?.OpenObjectCurrency(name, edit: CtrlHeld());
    }

    /// <summary>
    /// ПОДСКАЗКА ПОД CTRL. Меняем её в тот миг, когда подсказка открывается: у открытой
    /// подсказки текст уже не переписать, а нажимают Ctrl до наведения — тогда человек и
    /// читает то, что клавиша сделает.
    /// </summary>
    private void OnPriceTipOpening(object sender, ToolTipEventArgs e)
    {
        if (sender is FrameworkElement el)
        {
            el.ToolTip = Lang.T(CtrlHeld() ? "Изменить цену" : "Посмотреть цену");
        }
    }

    private void OnCurrencyTipOpening(object sender, ToolTipEventArgs e)
    {
        if (sender is FrameworkElement el)
        {
            el.ToolTip = Lang.T(CtrlHeld() ? "Изменить валюту" : "Посмотреть валюту");
        }
    }

    private static bool CtrlHeld()
        => (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;

    /// <summary>Название объекта в текущей строке (пусто — строки нет или столбца нет).</summary>
    private string SelectedObjectName()
    {
        if (DataContext is not CurrentObjectsViewModel vm || vm.SelectedRow is not { } row)
        {
            return string.Empty;
        }

        return row.Row.Table.Columns.Contains("Название") && row["Название"] is not (null or DBNull)
            ? (row["Название"].ToString() ?? string.Empty).Trim()
            : string.Empty;
    }

    /// <summary>
    /// ПЕРЕНОС ПРИ СМЕНЕ ДЕЙСТВИЯ (решения пользователя, 07.10.2026): окно выбора (нижняя таблица) не очищается, выделение
    /// верхней таблицы сохраняется. Снимок – при смене модели, вклад – ОТЛОЖЕННО, когда новое окно перечитало список и
    /// пересобрало столбцы (каждая пересборка заводит нижнюю таблицу заново – прежде перенос стирала следующая).
    /// Окно без нижней таблицы («Разрезать» и т. п.) держит перенесённое у окна выбора до следующего такого окна.
    /// </summary>
    private void TakeCarry(CurrentObjectsViewModel old, CurrentObjectsViewModel? next)
    {
        if (_carry is not { } carry || next is null || !ReferenceEquals(carry.Host, next.Host))
        {
            return;
        }

        _carry = null;
        carry.Host.CarryDone();
        Dispatcher.BeginInvoke(new Action(() => ApplyCarry(next, carry.Rows, carry.Selected)),
            System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>Снятое перед сменой действия: окно выбора, строки нижней таблицы, выделенные объекты.</summary>
    private sealed record CarryState(ActionHostViewModel Host, System.Collections.Generic.IReadOnlyList<DataRowView>? Rows,
        System.Collections.Generic.List<int> Selected);

    private CarryState? _carry;

    /// <summary>Модель сменилась внутри одного окна выбора (смена действия) – см. OnLoaded.</summary>
    private bool _sameChooser;

    /// <summary>
    /// ОКНО ВЫБОРА СЕЙЧАС СМЕНИТ ДЕЙСТВИЕ (список у кнопки, Alt+№) – снять нижнюю таблицу и выделение, пока таблица
    /// показывает прежний список.
    /// </summary>
    private void OnHostLeaving()
    {
        if (DataContext is not CurrentObjectsViewModel { Host: { } host } old)
        {
            return;
        }

        // НИЖНЯЯ ТАБЛИЦА ПРИ СМЕНЕ ДЕЙСТВИЯ ОЧИЩАЕТСЯ (решение пользователя, 18.10.2026; прежде переносилась – 07.10.2026).
        // Переносится только выделение верхней таблицы.
        System.Collections.Generic.IReadOnlyList<DataRowView>? rows = null;
        host.TakeCarried();
        ClearChosenFully(old);

        var selected = new System.Collections.Generic.List<int>();
        var source = old.IsFormMode || old.IsIconMode || !old.MultiSelect
            ? (old.SelectedRow is { } current ? new[] { current } : Array.Empty<DataRowView>())
            : Grid.SelectedItems.OfType<DataRowView>().ToArray();
        foreach (var row in source)
        {
            if (RowIdOrNull(row) is int id)
            {
                selected.Add(id);
            }
        }

        _carry = new CarryState(host, rows, selected);
    }

    private void ApplyCarry(CurrentObjectsViewModel vm, System.Collections.Generic.IReadOnlyList<DataRowView>? rows,
        System.Collections.Generic.List<int> selected)
    {
        // За это время могли уйти на другое окно – переносить некуда.
        if (!ReferenceEquals(DataContext, vm))
        {
            if (vm.Host is { } away && rows is { Count: > 0 })
            {
                away.CarriedRows = rows;
            }

            return;
        }

        if (rows is { Count: > 0 })
        {
            if (vm.UsesChosen && _chosen.HasSchema)
            {
                _chosen.Add(rows);   // целиком: лишнее для действия одного объекта отклонит кнопка
                UpdateChosenCount();
            }
            else
            {
                vm.Host!.CarriedRows = rows;
            }
        }

        if (selected.Count == 0 || vm.View is not { } view)
        {
            return;
        }

        var wanted = new System.Collections.Generic.HashSet<int>(selected);
        var found = view.Cast<DataRowView>().Where(r => RowIdOrNull(r) is int id && wanted.Contains(id)).ToList();
        if (found.Count == 0)
        {
            return;
        }

        vm.SelectedRow = found[0];
        if (Grid.SelectionMode == DataGridSelectionMode.Extended)
        {
            Grid.SelectedItems.Clear();
            foreach (var row in found)
            {
                Grid.SelectedItems.Add(row);
            }
        }
        else
        {
            Grid.SelectedItem = found[0];
        }

        Grid.ScrollIntoView(found[0]);
    }

    private static int? RowIdOrNull(DataRowView row)
    {
        try
        {
            return row.Row.Table.Columns.Contains("ID") && row["ID"] is not (null or DBNull) ? Convert.ToInt32(row["ID"]) : null;
        }
        catch
        {
            return null;
        }
    }

    private void BlinkRejectedIcons(IReadOnlyList<DataRowView> rows)
    {
        if (!IconList.IsVisible || rows.Count == 0)
        {
            return;
        }

        var ids = rows.Select(RowIdOrNull).OfType<int>().ToHashSet();
        if (ids.Count == 0)
        {
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (!IconList.IsVisible)
            {
                return;
            }

            // Строки нижней таблицы могут быть копиями. Ищем иконки по ID объекта.
            var matching = IconList.Items.OfType<DataRowView>()
                .Where(row => RowIdOrNull(row) is int id && ids.Contains(id)).ToList();
            bool Pulse(DataRowView row)
            {
                if (IconList.ItemContainerGenerator.ContainerFromItem(row) is not ListBoxItem item
                    || item.Template.FindName("IconErrorFlash", item) is not Border background)
                {
                    return false;
                }

                FlashEffects.PulseHighlight(background);
                return true;
            }

            var flashed = false;
            foreach (var row in matching)
            {
                flashed |= Pulse(row);
            }

            if (!flashed && matching.FirstOrDefault() is { } first)
            {
                IconList.ScrollIntoView(first);
                IconList.UpdateLayout();
                Pulse(first);
            }
        }));
    }

    /// <summary>Поле «Субъект:» окна выбора действия (07.10.2026) – выбор окном самого действия.</summary>
    private void OnPickHostSubject(object sender, RoutedEventArgs e)
        => (DataContext as CurrentObjectsViewModel)?.Host?.PickSubject();

    private void FlashHostSubject()
        => Dispatcher.BeginInvoke(new Action(() => UiFlash.Flash(HostSubjectBox, beats: 3, error: true)), DispatcherPriority.Background);

    private void OnClearHostSubject(object sender, RoutedEventArgs e)
        => (DataContext as CurrentObjectsViewModel)?.Host?.ClearSubject();

    // Поле «Орудие:» (задание пользователя, 27.10.2026): окно выбора вещи; крестик – снова текущий субъект.
    private void OnPickHostTool(object sender, RoutedEventArgs e)
        => ((DataContext as CurrentObjectsViewModel)?.Host as ObjectChooserViewModel)?.PickTool();

    private void OnResetHostTool(object sender, RoutedEventArgs e)
        => ((DataContext as CurrentObjectsViewModel)?.Host as ObjectChooserViewModel)?.ResetTool();

    /// <summary>Клавиши действий используют тот же обработчик и выбранные строки, что кнопка и правое меню.</summary>
    internal bool RunObjectActionKey(Key key)
    {
        var kind = key switch
        {
            Key.Insert => ObjectMenuKind.Add,
            Key.Delete => ObjectMenuKind.Delete,
            Key.F4 => ObjectMenuKind.Modify,
            Key.F5 => ObjectMenuKind.Join,
            Key.F6 => ObjectMenuKind.Divide,
            _ => (ObjectMenuKind?)null,
        };
        if (kind is null || DataContext is not CurrentObjectsViewModel
            { Host: ObjectChooserViewModel { ObjectMenu: { } menu } }) return false;
        var entry = menu.EntryFor(kind.Value);
        EditFlow.CommitAllEdits(this);
        RunObjectMenu(entry);
        return true;
    }

    private bool FillObjectActionMenu(ContextMenu context)
        => FillObjectActionMenu(context, withZero: false);

    private bool FillObjectActionMenu(ContextMenu context, bool withZero)
    {
        if (DataContext is not CurrentObjectsViewModel { Host: ObjectChooserViewModel { ObjectMenu: { } menu } })
        {
            return false;
        }

        var style = Application.Current?.TryFindResource("PlainMenuItem") as Style;
        var blankAtOpen = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        foreach (var entry in menu.Entries.Where(e => e.Kind != ObjectMenuKind.List))
        {
            var item = new MenuItem { Header = entry.ListText, Style = style,
                IsEnabled = withZero ? entry.Kind != ObjectMenuKind.Modify : menu.CanRunEntry(entry) };
            item.Click += (_, _) =>
            {
                // К моменту отложенного запуска Ctrl уже может быть отпущен.
                var blank = blankAtOpen || (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
                Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                {
                    if (!withZero) { RunObjectMenu(entry, blank); return; }
                    var wasSelected = menu.IsZeroSelected;
                    try
                    {
                        menu.IsZeroSelected = true;
                        RunObjectMenu(entry, blank);
                    }
                    finally { menu.IsZeroSelected = wasSelected; }
                }));
            };
            context.Items.Add(item);
        }
        return true;
    }

    private const string ZeroObjectDragFormat = "AL.ZeroObject";
    private Point _zeroDragStart;
    private bool _zeroDragArmed;

    private static bool IsZeroDrag(DragEventArgs e) => e.Data.GetDataPresent(ZeroObjectDragFormat);

    // Кнопки выбора и очистки сохраняют собственные щелчки; остальная строка — та же среда.
    private bool IsSubjectAreaGrip(MouseEventArgs e)
        => DataContext is CurrentObjectsViewModel { ShowsZeroObject: true }
           && FindParent<ButtonBase>(e.OriginalSource as DependencyObject) is null;

    private void OnSubjectAreaMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (IsSubjectAreaGrip(e)) OnZeroMouseDown(sender, e);
    }

    private void OnSubjectAreaMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (IsSubjectAreaGrip(e)) OnZeroMouseUp(sender, e);
    }

    private void OnSubjectAreaMouseMove(object sender, MouseEventArgs e)
    {
        if (IsSubjectAreaGrip(e)) OnZeroMouseMove(sender, e);
    }

    internal void OnZeroMouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // ToggleButton не переключается по одиночному щелчку.
        _zeroDragStart = e.GetPosition(this);
        _zeroDragArmed = e.ClickCount == 1;
        if (e.ClickCount == 2 && DataContext is CurrentObjectsViewModel { Host: ObjectChooserViewModel { ObjectMenu: { } menu } })
            menu.IsZeroSelected = !menu.IsZeroSelected;
    }

    internal void OnZeroMouseUp(object sender, MouseButtonEventArgs e) { _zeroDragArmed = false; e.Handled = true; }

    internal void OnZeroMouseMove(object sender, MouseEventArgs e)
    {
        if (_isDragging || !_zeroDragArmed || e.LeftButton != MouseButtonState.Pressed) return;
        var point = e.GetPosition(this);
        if (Math.Abs(point.X - _zeroDragStart.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(point.Y - _zeroDragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        e.Handled = true;
        _zeroDragArmed = false;
        DataRowView[]? samples = null;
        if (IconList.IsVisible)
        {
            var upper = IconList.SelectedItems.OfType<DataRowView>().ToArray();
            samples = ChosenGrid.IsVisible && (ChosenGrid.IsKeyboardFocusWithin || upper.Length == 0)
                ? ChosenGrid.SelectedItems.OfType<DataRowView>().ToArray()
                : upper;
        }
        StartDrag((DependencyObject)sender, new DataObject(ZeroObjectDragFormat, true), DragDropEffects.Copy,
            samples, smallPreview: _appliedIconSize != CurrentObjectsViewModel.IconSizeNormal);
    }

    private bool TryDropZero(DragEventArgs e, IReadOnlyList<DataRowView> samples)
    {
        if (!IsZeroDrag(e) || DataContext is not CurrentObjectsViewModel { Host: ObjectChooserViewModel { ObjectMenu: { } menu } }) return false;
        var blank = (e.KeyStates & DragDropKeyStates.ControlKey) != 0;
        e.Handled = true;
        e.Effects = DragDropEffects.Copy;
        Dispatcher.BeginInvoke(new Action(() => RunObjectMenu(menu.EntryFor(ObjectMenuKind.Add), blank, samples)), DispatcherPriority.Background);
        return true;
    }

    private void OnFormDrop(object sender, DragEventArgs e)
    {
        var rows = DataContext is CurrentObjectsViewModel { SelectedRow: { } row }
            ? new List<DataRowView> { row } : new List<DataRowView>();
        if (!TryDropZero(e, rows)) OnTopDrop(sender, e);
    }

    private static List<DataRowView>? DroppedObjectRows(DragEventArgs e)
        => e.Data.GetData(ChosenTableController.DragFormat) as List<DataRowView>
            ?? e.Data.GetData(ChosenTableController.DragRemoveFormat) as List<DataRowView>;

    internal void OnZeroDragOver(object sender, DragEventArgs e)
    {
        e.Effects = DroppedObjectRows(e) is { Count: > 0 } ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    internal void OnZeroDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (DroppedObjectRows(e) is not { Count: > 0 } rows
            || DataContext is not CurrentObjectsViewModel { Host: ObjectChooserViewModel { ObjectMenu: { } menu } }) return;
        e.Effects = DragDropEffects.Copy;
        Dispatcher.BeginInvoke(new Action(() => RunObjectMenu(menu.EntryFor(ObjectMenuKind.Delete), false, rows)), DispatcherPriority.Background);
    }

    internal void OnZeroContextOpening(object sender, ContextMenuEventArgs e)
    {
        if (DataContext is not CurrentObjectsViewModel { Host: ObjectChooserViewModel { ObjectMenu: not null } })
        {
            e.Handled = true;
            return;
        }
        var context = ((FrameworkElement)sender).ContextMenu;
        context.Items.Clear();
        FillObjectActionMenu(context, withZero: true);
    }

    internal void HoldZeroMenuSelection(bool hold)
    {
        foreach (var control in new FrameworkElement[] { Grid, IconList, ChosenGrid })
        {
            if (hold)
            {
                control.Resources[SystemColors.InactiveSelectionHighlightBrushKey] = SystemColors.HighlightBrush;
                control.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey] = SystemColors.HighlightTextBrush;
            }
            else
            {
                control.Resources.Remove(SystemColors.InactiveSelectionHighlightBrushKey);
                control.Resources.Remove(SystemColors.InactiveSelectionHighlightTextBrushKey);
            }
            SelectionLook.SetHoldActive(control, hold);
        }
    }

    private void OnObjectMenuRun(object sender, RoutedEventArgs e) => RunObjectMenu();

    private void RunObjectMenu(ObjectMenuEntry? entry = null, bool? blankOverride = null, IReadOnlyList<DataRowView>? explicitRows = null)
    {
        if (DataContext is not CurrentObjectsViewModel { Host: ObjectChooserViewModel { ObjectMenu: { } menu } host } vm)
        {
            return;
        }

        var blank = blankOverride ?? (!MainWindow.FromActionKey && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control);
        IReadOnlyList<DataRowView> rows;
        var fromSelection = false;
        if (explicitRows is not null) rows = explicitRows;
        else if (menu.IsZeroSelected && (entry ?? menu.Chosen).Kind is ObjectMenuKind.Divide or ObjectMenuKind.Join)
        {
            // Среда участвует вместе с выделенными объектами, а не со всеми строками нижней таблицы.
            rows = ChosenGrid.SelectedItems.OfType<DataRowView>().ToList();
            if (rows.Count == 0)
            {
                rows = Grid.SelectedItems.OfType<DataRowView>().ToList();
                fromSelection = true;
            }
        }
        else
        {
            rows = _chosen.Rows();
            fromSelection = rows.Count == 0;
            if (fromSelection) rows = Grid.SelectedItems.OfType<DataRowView>().ToList();
        }

        var ran = RunWatched(() =>
        {
            AL.Services.UiBusy.UntilRendered();
            return menu.Run(vm, rows, blank, entry);
        }, out var refused);

        if (!ran && menu.ZeroRejected)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                UiFlash.Flash(ZeroObject, error: true, circular: true);
            }), DispatcherPriority.Background);
        }
        else if (refused && !menu.SubjectRejected && !fromSelection)
        {
            BlinkChosen();
        }

        if (refused && !menu.SubjectRejected && !menu.ZeroRejected)
        {
            BlinkRejectedIcons(menu.RejectedRows.Count > 0 ? menu.RejectedRows : rows);
        }

        if (ran)
        {
            _chosen.Clear();
            UpdateChosenCount();
            if (fromSelection)
            {
                _savedSelection.Clear();
                Grid.UnselectAll();
            }

            host.RefreshTool();
            vm.RefreshAfterOperation();
        }
    }

    /// <summary>
    /// «ШАБЛОНЫ» (решение пользователя, 23.10.2026; прежде пункт меню «6. Шаблоны»): окно шаблонов поверх «1. Объекты», меню не блокирует;
    /// записано повтором – список перечитывается по закрытии.
    /// </summary>
    private void OnTemplates(object sender, RoutedEventArgs e)
    {
        if (DataContext is CurrentObjectsViewModel { Host: ObjectChooserViewModel { Templates: { } templates } } vm)
        {
            templates.Wrote = false;
            templates.Shell.ShowModal(templates, blocksMenu: false);
            if (templates.Wrote)
            {
                vm.RefreshAfterOperation();
            }
        }
    }

    /// <summary>
    /// Кнопка-список отчётов «Трассировки» (13.10.2026): объект – из нижней таблицы, иначе выделенная строка; ТОЛЬКО ОДИН (решение
    /// пользователя, 20.10.2026; прежде несколько – общим итогом, ничего не выбрано либо с Ctrl – все объекты окна).
    /// </summary>
    private void OnTraceRun(object? sender, AL.Services.SavedTraceReport report)
    {
        if (DataContext is CurrentObjectsViewModel vm)
        {
            var rows = _chosen.Rows();
            if (rows.Count == 0)
            {
                rows = Grid.SelectedItems.OfType<DataRowView>().ToList();
            }

            // Отчёт показан (окно, а не одно сообщение отказа) – затем «Текущие объекты» (решение пользователя, 15.10.2026).
            var shown = false;
            void OnShown(object? content) => shown |= content is not MessagePanel;
            AL.Services.ShellHost.Shown += OnShown;
            try
            {
                // «Ничего не найдено.» – тоже на «Текущие объекты» (ошибка пользователя, 19.10.2026: оставалась пустая таблица итога).
                shown |= vm.RunTrace(rows, report);
            }
            finally
            {
                AL.Services.ShellHost.Shown -= OnShown;
            }

            if (shown)
            {
                ReturnToCurrentObjects();
            }
        }
    }

    private void OnTraceDropRun(AL.Services.SavedTraceReport report, IReadOnlyList<DataRowView> rows)
    {
        if (DataContext is not CurrentObjectsViewModel vm) return;
        var shown = false;
        void OnShown(object? content) => shown |= content is not MessagePanel;
        AL.Services.ShellHost.Shown += OnShown;
        try { shown |= vm.RunTrace(rows, report); }
        finally { AL.Services.ShellHost.Shown -= OnShown; }
        if (shown) ReturnToCurrentObjects();
    }

    /// <summary>
    /// КНОПКА ОКНА ВЫБОРА ДЕЙСТВИЯ (07.10.2026): выполнить выбранное действие – тем же путём, что прежние кнопки
    /// окна («Выбрать для …», вторая кнопка «Получить»/«Взять в долг», «Выбрать для актуализации»).
    /// </summary>
    private void OnHostRun(object sender, RoutedEventArgs e)
    {
        if (DataContext is not CurrentObjectsViewModel { Host: { } host } vm)
        {
            return;
        }

        if (host.ActiveEntry.Second)
        {
            OnMergeSecond(sender, e);
        }
        else
        {
            // И «Актуализировать», и окна одного объекта – тем же путём: у окна выбора у всех нижняя таблица.
            OnMerge(sender, e);
        }
    }

    /// <summary>Кнопка «Контрагент» — выбор субъекта, с которым идёт обмен.</summary>
    private void OnPickCounterparty(object sender, RoutedEventArgs e)
    {
        if (DataContext is CurrentObjectsViewModel vm)
        {
            vm.PickCounterparty();
        }
    }

    /// <summary>
    /// «Выбрать для актуализации»: берём ВСЕ выделенные строки — окно актуализации листает
    /// объекты и правит их одной операцией (по образцу «Изменить»). Прежде кнопка была
    /// привязана к команде ActualizeCommand, а та знала только текущую строку.
    /// </summary>
    private void OnActualize(object sender, RoutedEventArgs e)
    {
        if (DataContext is CurrentObjectsViewModel { IsActualizable: true } vm)
        {
            ActualizeSelected(vm);
        }
    }

    /// <summary>
    /// Общий путь кнопки, Enter и двойного щелчка в «Актуализировать». Выделения нет —
    /// отдаём команде: она скажет «Выберите объект для актуализации» (сообщение одно на все
    /// три способа, и лежит оно там, где ему место, — в модели).
    /// </summary>
    private void ActualizeSelected(CurrentObjectsViewModel vm)
    {
        var rows = Grid.SelectedItems.OfType<DataRowView>().ToList();
        if (rows.Count == 0)
        {
            vm.ActualizeCommand.Execute(null);
            return;
        }

        // Отрицательный (плановое выбытие) объект здесь разрешён — отсекать нечего, но
        // проверка та же, что у прочих операций (см. OnMerge).
        if (vm.RejectNegativeSelection(rows))
        {
            return;
        }

        if (vm.RunSelectionAction(rows))
        {
            // Отбор использован: снимаем выделение, иначе оно вернётся при перечитывании
            // списка и кнопка сработает по тем же объектам (см. OnMerge).
            _savedSelection.Clear();
            Grid.UnselectAll();
        }
    }

    /// <summary>Кнопка действия («Соединить»/«Передать»/…): собрать выбранные строки и открыть окно.</summary>
    private void OnMerge(object sender, RoutedEventArgs e)
    {
        // ПЕСОЧНЫЕ ЧАСЫ ставятся ЗДЕСЬ, в самом обработчике нажатия, — перед каждым
        // вызовом RunSelectionAction (ниже) и внутри PickCurrent. Раньше их ставил
        // ShellHost.ShowModal, то есть уже ПОСЛЕ подготовки следующего окна (проверки и
        // запросы к базе): часы появлялись через полсекунды-секунду после щелчка.
        // Ставим после всех проверок — чтобы под часами не показывались сообщения.
        // Снимаются сами, как только следующее окно отрисовано (UiBusy.UntilRendered).

        // Одиночный выбор: кнопка делает то же, что двойной щелчок по строке.
        if (DataContext is CurrentObjectsViewModel { PicksDirectly: true } single)
        {
            single.PickCurrent();
            return;
        }

        if (DataContext is not CurrentObjectsViewModel vm || !vm.UsesChosen)
        {
            return;
        }

        // Ctrl + кнопка → ПУСТОЕ окно (ручной ввод) НЕЗАВИСИМО от выбора: удобно, когда в
        // списке уже что-то отобрано, а нужно вписать объект руками (плановое выбытие ещё не
        // существующего объекта). Работает только там, где пустой ввод осмыслен (Удалить,
        // Передать, Обменять, Одолжить).
        // Ctrl+щелчок — ручной ввод. Но не тогда, когда кнопку нажали ОБЩЕЙ КЛАВИШЕЙ
        // Ctrl+Enter: Ctrl там зажат ради самой клавиши, а не ради особого режима.
        if (vm.SupportsManualEntry && !MainWindow.FromActionKey
            && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            AL.Services.UiBusy.UntilRendered();

            vm.SubjectMissingMessage = false;
            if (vm.RunManualEntry())
            {
                _chosen.Clear();
                UpdateChosenCount();
                vm.RefreshAfterOperation();
            }
            else if (vm.SubjectMissingMessage && vm.Host is null)
            {
                FlashHostSubject();
            }

            return;
        }

        // Отобранные объекты — строки нижней таблицы. Если она пуста, отбором
        // считается выделение в верхней: положить объекты вниз и нажать кнопку либо
        // выделить и нажать — равноправные способы, проверки и дальше одни и те же.
        var rows = _chosen.Rows();
        var fromSelection = rows.Count == 0;

        if (fromSelection)
        {
            var selected = Grid.SelectedItems.OfType<DataRowView>().ToList();

            // Ограничение на число объектов (напр. «Разрезать» — один) то же самое.
            if (selected.Count > 0 && !AllowAdd(selected.Count))
            {
                BlinkRejectedIcons(selected);
                return;
            }

            rows = selected;
        }

        // ДЕЙСТВИЕ ОДНОГО ОБЪЕКТА В ОКНЕ ВЫБОРА (07.10.2026): нижняя таблица у всех действий, и перенесённое из прежнего
        // действия может превышать предел – прежде чем идти дальше, говорим об этом (лишнее не отбрасываем молча).
        if (vm.ChosenLimit > 0 && rows.Count > vm.ChosenLimit)
        {
            vm.ShowChosenLimitMessage();
            BlinkRejectedIcons(rows);
            if (!fromSelection)
            {
                BlinkChosen();
            }

            return;
        }

        var ran = RunWatched(() =>
        {
            // Отрицательный (плановое выбытие) объект операциям, кроме Удалить/Изменить/
            // Актуализировать, недоступен — отсекаем и при выборе кнопкой (перетаскивание уже
            // отсекает AcceptsRow). Пустой выбор (ручной ввод в «Удалить») не трогаем.
            if (rows.Count > 0 && vm.RejectNegativeSelection(rows))
            {
                return false;
            }

            // После выполнения действия (Соединить/Сплавить/Удалить) очищаем отбор.
            AL.Services.UiBusy.UntilRendered();

            // Зарезервированный объект — вопрос, а не отказ (решение пользователя, 12.09.2026) – перед окном операции, после проверок
            // (20.10.2026, см. OperationGate).
            return vm.RunSelectionActionAsked(rows);
        }, out var refused);

        // Отказ по составу выбора, а объекты взяты из нижней таблицы, — мигаем ею.
        if (refused && !fromSelection)
        {
            BlinkChosen();
        }

        if (refused && !vm.SubjectMissingMessage)
        {
            var rejected = rows.Where(row => !vm.AcceptsRow(row)).ToList();
            BlinkRejectedIcons(rejected.Count > 0 ? rejected : rows);
        }

        if (ran)
        {
            _chosen.Clear();
            UpdateChosenCount();

            if (fromSelection)
            {
                // Отбор использован: снимаем выделение, иначе оно вернётся при
                // перечитывании списка и кнопка сработает по тем же объектам.
                _savedSelection.Clear();
                Grid.UnselectAll();
            }

            // Операция записала объекты «на сейчас», а момент отбора остался тем, что был
            // при открытии экрана: без сдвига новые объекты в список не попадут и появятся
            // только при повторном входе. Фильтр, заданный пользователем, при этом
            // сохраняется — сдвиг делается только для фильтра по умолчанию.
            vm.RefreshAfterOperation();
        }
    }

    /// <summary>
    /// ВТОРАЯ КНОПКА ДЕЙСТВИЯ («Выбрать для получения»). Отличается от первой одним: выбранное
    /// в списке служит ОБРАЗЦОМ, а не предметом операции. Получаем-то мы чужое, и своего
    /// объекта у пришедшей вещи нет; но описывать её с нуля незачем, когда рядом лежит такая
    /// же — название, признаки и числа копируются с неё (решение пользователя).
    ///
    /// Ctrl при нажатии — начать с чистого листа, даже если что-то выбрано. То же правило и
    /// тот же смысл, что у Ctrl в первой кнопке; и то же исключение — общая клавиша действия
    /// Ctrl+Enter, где Ctrl нажат ради самой клавиши.
    /// </summary>
    private void OnMergeSecond(object sender, RoutedEventArgs e)
    {
        if (DataContext is not CurrentObjectsViewModel vm || !vm.ShowSecondAction)
        {
            return;
        }

        var blank = !MainWindow.FromActionKey
                    && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;

        // Образец — строка нижней таблицы, а если она пуста, выделение в верхней: те же два
        // равноправных способа, что и у первой кнопки.
        var rows = _chosen.Rows();
        if (rows.Count == 0)
        {
            rows = Grid.SelectedItems.OfType<DataRowView>().ToList();
        }

        var fromChosen = _chosen.Count > 0;

        var ran = RunWatched(() =>
        {
            AL.Services.UiBusy.UntilRendered();
            return vm.RunSecondSelectionAction(rows, blank);
        }, out var refused);

        if (refused && fromChosen && !blank)
        {
            BlinkChosen();
        }

        if (refused && !blank && !vm.SubjectMissingMessage)
        {
            BlinkRejectedIcons(rows);
        }

        if (ran)
        {
            _chosen.Clear();
            UpdateChosenCount();
            _savedSelection.Clear();
            Grid.UnselectAll();
            vm.RefreshAfterOperation();
        }
    }

    /// <summary>
    /// Enter в поле времени фильтра: сразу применить введённое время (привязка обновляется
    /// по LostFocus, поэтому по Enter — фиксируем источник вручную).
    /// </summary>
    private void OnFilterTimeKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TextBox tb)
        {
            tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        }
    }

    // Сохранённый множественный выбор (для «Соединить») — чтобы не терять его при
    // переключении Таблица/Форма.
    private readonly System.Collections.Generic.HashSet<int> _savedSelection = new();
    private bool _restoringSelection;

    /// <summary>
    /// ПОСТАВИТЬ НАСТОЯЩИЙ ФОКУС НА ВЫДЕЛЕННУЮ СТРОКУ. Выделение без фокуса таблица рисует
    /// серым — тем же цветом, что у неактивного окна; строка, найденная переходом, так почти не
    /// видна. Приём тот же, что в «Справочнике объектов» (см. ReferenceTableView).
    /// </summary>
    private void FocusSelectedRow()
    {
        // РЕЖИМ «ИКОНКИ» (ошибка пользователя, 28.10.2026; тест 516): фокус – на иконку выбранной строки; прежде он оставался на
        // прежней иконке, и после «Посмотреть резерв» не было видно, где стоишь.
        if (IconList.IsVisible && (DataContext as CurrentObjectsViewModel)?.SelectedRow is { } selected)
        {
            IconList.SelectedItem = selected;
            IconList.ScrollIntoView(selected);
            IconList.UpdateLayout();
            if (IconList.ItemContainerGenerator.ContainerFromItem(selected) is ListBoxItem icon)
            {
                icon.Focus();
            }

            return;
        }

        if (Grid.SelectedItem is null || Grid.Visibility != Visibility.Visible)
        {
            return;
        }

        var index = Grid.Items.IndexOf(Grid.SelectedItem);
        if (index >= 0)
        {
            PickerNavigation.FocusCell(Grid, index, 0);
        }
    }

    private void OnGridSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // ПРОКРУТКА — ТОЛЬКО ПРИ ОДИНОЧНОМ ВЫБОРЕ. У сетки SelectedItem — ПЕРВАЯ строка
        // выделенного диапазона, а не та, до которой дошли: выделяя мышью или Shift+↓ десяток
        // строк, пользователь на каждом шаге уезжал обратно к началу диапазона и не видел,
        // что выделяет.
        if (Grid.IsVisible && Grid.SelectedItem is not null && Grid.SelectedItems.Count <= 1)
        {
            Grid.ScrollIntoView(Grid.SelectedItem);
        }

        // Доступность иконок «в выбор»/«убрать»/«очистить» зависит от выделения и наполнения.
        UpdateChosenButtons();

        // Выделение таблицы – зеркалом в поле иконок (переход, восстановление выбора, выделение строк при броске).
        SyncIconsFromGrid();

        // Запоминаем множественный выбор только в режиме таблицы (в форме смена
        // «текущей записи» не должна затирать выбор пользователя).
        if (_restoringSelection || DataContext is not CurrentObjectsViewModel { MultiSelect: true } vm || vm.IsFormMode)
        {
            return;
        }

        _savedSelection.Clear();
        foreach (var row in Grid.SelectedItems.OfType<DataRowView>())
        {
            if (row.Row.Table.Columns.Contains("ID") && row["ID"] is not (null or DBNull))
            {
                _savedSelection.Add(Convert.ToInt32(row["ID"]));
            }
        }
    }

    /// <summary>Вернувшись в режим таблицы, восстановить сохранённый множественный выбор.</summary>
    private void OnGridVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!Grid.IsVisible)
        {
            return;
        }

        // Множественный выбор («Собрать» …) при возврате в таблицу восстанавливаем.
        if (_savedSelection.Count > 0 && DataContext is CurrentObjectsViewModel { MultiSelect: true })
        {
            Dispatcher.BeginInvoke(new Action(RestoreSelection), System.Windows.Threading.DispatcherPriority.Background);
        }

        // Единый механизм: дать фокус ЯЧЕЙКЕ текущей строки, чтобы выделение снова стало
        // активным (синим), а не серым, и стрелки сразу ходили по записям. Множественную
        // выборку это не сбрасывает (см. PickerNavigation.FocusCell).
        PickerNavigation.FocusCurrentCell(Grid, selectFirstIfNone: false);
    }

    /// <summary>
    /// Переключились в режим формы: фокус уходит на кнопку переключателя, и стрелки не
    /// работают, пока не встанешь мышью. Ставим фокус в ячейку формы сами (единый механизм).
    /// </summary>
    private void OnFormVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (FormGrid.IsVisible)
        {
            PickerNavigation.FocusCurrentCell(FormGrid, selectFirstIfNone: true);
        }
    }

    /// <summary>
    /// Клавиши в форме (единый механизм): ↑/↓ ходят по полям записи (это делает сама
    /// таблица), ←/→ листают записи. В правке ячейки клавиши не трогаем.
    /// </summary>
    private void OnFormKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox || DataContext is not CurrentObjectsViewModel vm)
        {
            return;
        }

        if (PickerNavigation.TryRecordArrows(e, vm.PrevRecordCommand, vm.NextRecordCommand))
        {
            // Запись сменилась — форма перестроилась; вернуть фокус в ячейку.
            PickerNavigation.FocusCurrentCell(FormGrid, selectFirstIfNone: true);
        }
    }

    private void RestoreSelection()
    {
        if (_savedSelection.Count == 0
            // ВОССТАНОВЛЕНИЕ ОТЛОЖЕНО (см. OnGridVisibleChanged): к его часу окно могло перейти к экрану с
            // ОДИНОЧНЫМ выделением, а SelectedItems там трогать нельзя (исключение WPF; ошибка пользователя,
            // 02.10.2026, при смене режима просмотра).
            || Grid.SelectionMode != DataGridSelectionMode.Extended
            || DataContext is not CurrentObjectsViewModel { MultiSelect: true })
        {
            return;
        }

        _restoringSelection = true;
        try
        {
            Grid.SelectedItems.Clear();
            foreach (var row in Grid.Items.OfType<DataRowView>())
            {
                if (row.Row.Table.Columns.Contains("ID") && row["ID"] is not (null or DBNull) &&
                    _savedSelection.Contains(Convert.ToInt32(row["ID"])))
                {
                    Grid.SelectedItems.Add(row);
                }
            }
        }
        finally
        {
            _restoringSelection = false;
        }
    }

    private void OnSave(object sender, RoutedEventArgs e) => SaveReport(DataContext);

    /// <summary>
    /// ПЕРЕТАСКИВАНИЕ ФАЙЛА ИЗ ПРОВОДНИКА. Ловится ТУННЕЛЕМ (Preview…) на всём окне: так файл
    /// принимается и над верхней таблицей, и над нижней, и мимо них — куда ни брось.
    ///
    /// ТУННЕЛЬ, А НЕ ВСПЛЫТИЕ, И ЭТО ВАЖНО: у таблиц есть СВОЁ перетаскивание — объектов на
    /// левое меню и в нижнюю таблицу. Всплывающее событие они перехватили бы первыми. Здесь же
    /// мы вмешиваемся ТОЛЬКО когда тащат файл; перетаскивание объектов идёт своим путём.
    /// </summary>
    private void OnFileDragOver(object sender, DragEventArgs e)
    {
        if (!AcceptsFileDrop(e))
        {
            return;
        }

        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    // Разрешённые цели (выбор, места хранения, кнопка действия) обрабатывают событие сами.
    // Остальные области не должны наследовать разрешение Drop от корневого окна.
    private void OnBackgroundDragOver(object sender, DragEventArgs e)
    {
        e.Effects = DragDropEffects.None;
        e.Handled = true;
    }

    private void OnBackgroundDrop(object sender, DragEventArgs e)
    {
        e.Effects = DragDropEffects.None;
        e.Handled = true;
    }

    private void OnFileDrop(object sender, DragEventArgs e)
    {
        if (!AcceptsFileDrop(e) || DataContext is not AL.ViewModels.CurrentObjectsViewModel vm)
        {
            return;
        }

        e.Handled = true;

        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            // ПРИНИМАЕМ ВСЕ БРОШЕННЫЕ ФАЙЛЫ, по очереди: накладных приходит пачками, и
            // перетаскивать их по одной — лишняя работа. Порядок сохраняем тот, в каком их
            // отдал проводник.
            var paths = files.ToArray();

            // РАБОТУ ОТКЛАДЫВАЕМ, И ЭТО ОБЯЗАТЕЛЬНО. Пока обработчик Drop не вернул управление,
            // перетаскивание для системы НЕ ЗАКОНЧЕНО, и ОКНО-ИСТОЧНИК стои́т: проводник нельзя
            // ни подвинуть, ни закрыть (замечено пользователем). А мы тут пишем в базу и
            // показываем сообщения — всё это время он и висел бы. Отпускаем перетаскивание и
            // беремся за файлы следующим ходом очереди.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                foreach (var path in paths)
                {
                    vm.LoadPacket(path);
                }
            }), System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    /// <summary>Тащат файл, и это окно умеет их принимать.</summary>
    private bool AcceptsFileDrop(DragEventArgs e)
        => DataContext is AL.ViewModels.CurrentObjectsViewModel { ShowLoadPacket: true }
           && e.Data is not null
           && e.Data.GetDataPresent(DataFormats.FileDrop);

    /// <summary>Сохранить таблицу (с учётом выборки и сортировки) в Access и Excel.</summary>
    internal static void SaveReport(object? dataContext)
    {
        if (dataContext is not IExportableView vm)
        {
            return;
        }

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = Lang.T("Сохранить таблицу"),
            FileName = vm.ExportTitle,
            // Два отдельных формата в списке; сохраняется выбранный.
            Filter = "Формат Access (*.accdb)|*.accdb|Формат Excel (*.xlsx)|*.xlsx",
            FilterIndex = 1,
            AddExtension = true
        };

        // По умолчанию — собственная папка программы.
        var downloads = UserSettings.SettingsDirectory;
        if (System.IO.Directory.Exists(downloads))
        {
            dlg.InitialDirectory = downloads;
        }

        if (dlg.ShowDialog() != true)
        {
            return;
        }

        var dir = System.IO.Path.GetDirectoryName(dlg.FileName) ?? string.Empty;
        var baseName = System.IO.Path.GetFileNameWithoutExtension(dlg.FileName);
        var basePath = System.IO.Path.Combine(dir, baseName);

        // FilterIndex: 1 — Access, 2 — Excel. Сохраняем только выбранный формат.
        if (dlg.FilterIndex == 2)
        {
            vm.ExportCurrent(string.Empty, basePath + ".xlsx");
        }
        else
        {
            vm.ExportCurrent(basePath + ".accdb", string.Empty);
        }
    }

    private static readonly NegativeToRedBrushConverter NegRed = new();

    private static Style RightAligned()
    {
        var style = new Style(typeof(TextBlock));
        style.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right));
        // Небольшие поля по краям (≈ по символу с каждой стороны), чтобы числа в
        // соседних столбцах не сливались: ширина по содержимому включает эти поля.
        style.Setters.Add(new Setter(TextBlock.PaddingProperty, new Thickness(8, 0, 8, 0)));
        // Отрицательное число — ярко-красным (плановый расход/удаление). Для неотрицательных
        // конвертер возвращает DependencyProperty.UnsetValue — то есть СБРАСЫВАЕТ цвет к
        // обычному (именно сброс, а не «не трогать»: ячейки таблицы переиспользуются, и
        // Binding.DoNothing оставил бы красный на положительном значении).
        style.Setters.Add(new Setter(TextBlock.ForegroundProperty,
            new Binding("Text")
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.Self),
                Converter = NegRed
            }));

        // На выделенной (синей) строке — белым: свой Foreground иначе перекрывает белый цвет
        // ячейки, и числа на синем оставались чёрными. См. SelectedText.
        SelectedText.WhiteOnSelection(style);
        return style;
    }

    /// <summary>Стиль заголовка по центру + всплывающая подсказка при наведении на весь заголовок.</summary>
    private Style CenterHeaderWithTooltip(string tooltip)
    {
        var style = new Style(typeof(DataGridColumnHeader), (Style)FindResource("CenterHeader"));
        style.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, Lang.T(tooltip)));
        return style;
    }

    /// <summary>Обычный (не центрированный) заголовок с всплывающей подсказкой.</summary>
    private Style HeaderWithTooltip(string tooltip)
    {
        var style = new Style(typeof(DataGridColumnHeader), (Style)FindResource("GridHeader"));
        style.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, Lang.T(tooltip)));
        return style;
    }

    /// <summary>Компактный центрированный заголовок (узкий, без «припуска» по краям).</summary>
    private Style CompactCenterHeader(string tooltip)
    {
        var style = new Style(typeof(DataGridColumnHeader), (Style)FindResource("CenterHeader"));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(2, 6, 2, 6)));
        style.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, Lang.T(tooltip)));
        return style;
    }

    private static readonly ZeroToBlankConverter ZeroBlank = new();

    private void OnAutoGeneratingColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
    {
        if (DataContext is CurrentObjectsViewModel vm && vm.IsLaborFieldHidden(e.PropertyName))
        {
            e.Cancel = true;
            return;
        }
        // Служебные столбцы в таблице не показываем: ID (нужен для актуализации),
        // «ПлановыйСтатус» (используется только для цвета значка «Плановый») —
        // столбец прежнего механизма сделок (с 07.09.2026 его нет), в старых базах он остался.
        if (e.PropertyName is "ID" or "ПлановыйСтатус"
            or AL.Data.ObjectReserve.RowKeyColumn
            or AL.ViewModels.CurrentObjectsViewModel.LinkedStatusColumn
            or AL.ViewModels.CurrentObjectsViewModel.CounterpartyIdColumn)
        {
            e.Cancel = true;
            return;
        }

        // Образчик «Число + Ед.» (см. NumberUnitPreview): столбцы измерителей заменяются двумя.
        if (NumberUnitColumns.Handle(e, ((sender as DataGrid)?.ItemsSource as System.Data.DataView)?.Table,
                RightAligned(), CenterHeaderWithTooltip, ZeroBlank))
        {
            return;
        }

        var binding = (e.Column as DataGridTextColumn)?.Binding as Binding;

        // ЗАГОЛОВОК СТОЛБЦА — ПО ИМЕНИ ПОЛЯ, И ЕГО НАДО ПЕРЕВЕСТИ. Встроенные поля Системы
        // («Название», «Комментарий») в словаре есть и переводятся; поля, заведённые самим
        // пользователем, там не значатся и остаются как есть — Lang.T возвращает незнакомую
        // надпись нетронутой. Столбцы, которым заголовок ставится ниже свой («К», «М», «Н»,
        // «Рв»…), эту строку просто перекрывают.
        e.Column.Header = Lang.Field(e.PropertyName);

        // Ширина по содержимому и заголовку.
        //
        // ЗАДАВАТЬ ШИРИНУ ЯВНО НЕ НАДО — пробовали, стало хуже: числовые столбцы стоят
        // после текстовых, ширина которых заранее неизвестна, поэтому от сдвига это не
        // спасает, зато начинают промаргивать заголовки.
        e.Column.Width = DataGridLength.Auto;
        e.Column.MinWidth = 44;

        // ЧИСЛОВЫЕ ПОКАЗАТЕЛИ — ПО ПЕРЕЧНЮ ИЗМЕРИТЕЛЕЙ: заголовок кратко (К, М, Н…) с подсказкой полным
        // именем, число справа, ноль — пусто (у объекта иного измерителя показатель «не задан»).
        // Формат — по точности измерителя: целое; масса — не более четырёх знаков (столько и хранится);
        // номинал — денежный формат N2 (без знака валюты). «М» — КИРИЛЛИЧЕСКАЯ: латинскую общее
        // правило ширин (GridColumns) не узнавало. Имя столбца базы («Сумма») пользователю не
        // показывается — везде «Номинал».
        if (AL.Data.Measures.ByColumn(e.PropertyName) is { } measure)
        {
            // О, Д, П при снятом показе и без величин в списке (см. MeasureDisplay.MarkHiddenColumns).
            if ((sender as DataGrid)?.ItemsSource is System.Data.DataView { Table: { } table }
                && table.Columns.Contains(e.PropertyName)
                && AL.Data.ServiceColumn.Is(table.Columns[e.PropertyName]))
            {
                e.Cancel = true;
                return;
            }

            e.Column.Header = Lang.T(measure.Short);
            e.Column.HeaderStyle = CenterHeaderWithTooltip(measure.Field);
            if (e.Column is DataGridTextColumn numCol) numCol.ElementStyle = RightAligned();
            if (binding is not null)
            {
                binding.Converter = ZeroBlank;
                // РАЗДЕЛИТЕЛЬ ТЫСЯЧ ПРИ ПОКАЗЕ, как в отчётах (решение пользователя, 02.10.2026): «2 000,45».
                binding.ConverterParameter = measure.IsInteger ? "#,##0"
                    : measure.IsMoney ? "N2"
                    : "#,##0." + new string('#', measure.Decimals);
            }

            return;
        }

        switch (e.PropertyName)
        {
            case "Дата создания":
                // Это ВРЕМЯ ОПЕРАЦИИ, которой объект появился, а не время её регистрации.
                e.Column.Header = Lang.T("Поступил");
                e.Column.HeaderStyle = HeaderWithTooltip("Момент поступления объекта");
                if (binding is not null)
                {
                    binding.StringFormat = "dd-MM-yyyy HH:mm";
                }
                break;

            case "Дата выбытия":
                // Только в окне «Все объекты»: время, когда объект выбыл (пусто — ещё в наличии).
                e.Column.Header = Lang.T("Выбыл");
                e.Column.HeaderStyle = HeaderWithTooltip("Момент операции, которой объект выбыл (пусто – объект в наличии)");
                e.Column.IsReadOnly = true;
                if (binding is not null)
                {
                    binding.StringFormat = "dd-MM-yyyy HH:mm";
                }
                break;

            case AL.Data.WorkTimeRule.Column:
                // ТРУД – РАСЧЁТНАЯ ВЕЛИЧИНА (Пв − Ов), В ТАБЛИЦАХ ОБЪЕКТОВ НЕ ВЫВОДИТСЯ (решение пользователя, 16.10.2026): остаётся
                // числовым показателем отчётов. Столбец в данных есть (служебный, BuildData) – им пользуются переносы и окна.
                e.Cancel = true;
                return;

            case AL.Data.Labor.ConsumedColumn:
            case AL.Data.Labor.SpentColumn:
                // НАКОПИТЕЛИ ТРУДА (решение пользователя, 14.10.2026): Пв – принятый объектом труд, Ов – отданный; Труд – их
                // разница. Видны вместе с Трудом, тем же видом.
                e.Column.Header = Lang.T(e.PropertyName == AL.Data.Labor.ConsumedColumn
                    ? AL.Data.Labor.ConsumedShort : AL.Data.Labor.SpentShort);
                e.Column.HeaderStyle = CenterHeaderWithTooltip(e.PropertyName);
                e.Column.IsReadOnly = true;
                if (e.Column is DataGridTextColumn lc) lc.ElementStyle = RightAligned();
                if (binding is not null)
                {
                    binding.Converter = ZeroBlank;
                    binding.ConverterParameter = AL.Data.WorkTimeRule.DisplayFormat;
                }

                break;

            case "Контрагент":
                // Имя субъекта-контрагента (поле «Контрагент» у плановых объектов Передачи/Обмена).
                // Текстовый столбец, крайний справа (последний в SELECT), только чтение.
                e.Column.Header = Lang.T("Контрагент");
                e.Column.HeaderStyle = HeaderWithTooltip(
                    "Контрагент");
                e.Column.IsReadOnly = true;
                break;

            case "ТипОбъекта":
                // Тип объекта: пирамидка из кружков — штучный (учёт по количеству); гирька —
                // весовой (по массе); монетка — денежный (по номиналу). Значок всегда виден
                // (это основной тип объекта, а не «неосновной» значок с настройкой показа).
                e.Column = new DataGridTemplateColumn
                {
                    // «ФР» — ФОРМАТ (решение пользователя, 11.09.2026): прежнее «Тип» путалось с
                    // «Типом объекта» (фактический, обязательство…) и «Типом операции».
                    Header = Lang.T("Фт"),
                    CellTemplate = (DataTemplate)FindResource("ObjectTypeIconCell"),
                    Width = DataGridLength.Auto,
                    MinWidth = 26,
                    HeaderStyle = CompactCenterHeader(
                        "Формат: " + AL.Data.ObjectTraits.FormatWordsList),
                    SortMemberPath = "ТипОбъекта",
                    CanUserSort = true
                };
                break;

            case "Составной":
                // Составные части: элементарный, составной.
                e.Column = new DataGridTemplateColumn
                {
                    Header = Lang.T("Сч"),
                    CellTemplate = (DataTemplate)FindResource("CompositeIconCell"),
                    Width = DataGridLength.Auto,
                    MinWidth = 26, // по содержимому, без припуска
                    HeaderStyle = CompactCenterHeader("Составные части: элементарный, составной"),
                    SortMemberPath = "Составной",
                    CanUserSort = true
                };
                break;

            case "Сложный":
                // Вещественный состав: простой, сложный.
                e.Column = new DataGridTemplateColumn
                {
                    Header = Lang.T("Вщ"),
                    CellTemplate = (DataTemplate)FindResource("ComplexIconCell"),
                    Width = DataGridLength.Auto,
                    MinWidth = 26, // по содержимому, без припуска
                    HeaderStyle = CompactCenterHeader("Вещественный состав: простой, сложный"),
                    SortMemberPath = "Сложный",
                    CanUserSort = true
                };
                break;

            case "Плановый":
                // Плановый объект (требует актуализации): знак вопроса — плановый; пусто — текущий.
                e.Column = new DataGridTemplateColumn
                {
                    Header = Lang.T("Пл"),
                    CellTemplate = (DataTemplate)FindResource("FutureIconCell"),
                    Width = DataGridLength.Auto,
                    MinWidth = 26, // по содержимому, без припуска
                    HeaderStyle = CompactCenterHeader("Планирование: фактический, обязательство, плановый не обязательство"),
                    SortMemberPath = "Плановый",
                    CanUserSort = true
                };
                break;

            case "Резерв":
                // РЕЗЕРВИРОВАНИЕ (решение пользователя, 12.09.2026): звёздочка — пустая у
                // свободного объекта, закрашенная у зарезервированного.
                e.Column = new DataGridTemplateColumn
                {
                    Header = Lang.T("Рз"),
                    CellTemplate = (DataTemplate)FindResource("ReserveIconCell"),
                    Width = DataGridLength.Auto,
                    MinWidth = 26, // по содержимому, без припуска
                    HeaderStyle = CompactCenterHeader("Резервирование: свободно, зарезервировано"),
                    SortMemberPath = "Резерв",
                    CanUserSort = true
                };
                break;

            default:
                // Прочие столбцы — это СВОЙСТВА объекта. Служебные («Название»/«Имя») отличаем от
                // пользовательских подсказкой в заголовке.
                e.Column.HeaderStyle = HeaderWithTooltip(
                    e.PropertyName is "Название" or "Имя"
                        ? "Служебное свойство"
                        : "Свойство: задано пользователем");
                break;
        }
    }
}
