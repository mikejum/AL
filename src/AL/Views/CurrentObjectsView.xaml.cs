using System;
using System.Data;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using AL.ViewModels;
using AL.Services;

namespace AL.Views;

public partial class CurrentObjectsView : UserControl
{
    private const double DefaultColumnWidth = 133;

    /// <summary>Нижняя таблица «выбор» (для «Соединить»).</summary>
    private readonly ChosenTableController _chosen = new();

    public CurrentObjectsView()
    {
        InitializeComponent();

        // Таблица и форма показывают одну запись: при возврате в таблицу она ставится
        // заново из модели (см. GridSelectionSync).
        GridSelectionSync.Attach(Grid, () => (DataContext as CurrentObjectsViewModel)?.SelectedRow);

        // Нижняя таблица выбора «мигает» при добавлении/удалении объектов — видно, что состав менялся.
        _chosen.Changed += () => FlashEffects.PulseBorder(ChosenFlash);

        // Правое меню строк – дубль перетаскивания на пункты меню (RowDropMenu). Перенос – тот же,
        // с которым начинается перетаскивание: из таблицы – выделенные строки, из формы – её объект.
        RowDropMenu.SelectRowOnRightClick(Grid);
        RowDropMenu.Attach(Grid, () => RowsData(Grid.SelectedItems.OfType<DataRowView>().ToList()));
        RowDropMenu.Attach(FormGrid, () => RowsData((DataContext as CurrentObjectsViewModel)?.SelectedRow is { } current
            ? new System.Collections.Generic.List<DataRowView> { current }
            : new System.Collections.Generic.List<DataRowView>()));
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
        _widthsRelease = GridStatePersistence.Track(grid, (DataContext as NavItemViewModel)?.Title);

        // Для «Соединить»: пересоздать нижнюю таблицу «выбор» по схеме верхней
        // (набор данных мог смениться — прежний выбор сбрасываем).
        if (DataContext is CurrentObjectsViewModel { IsMergeable: true } mergeVm)
        {
            ChosenGrid.ItemsSource = _chosen.Bind(dv.Table, "ID");
            RestoreChosen(mergeVm, dv);
            UpdateChosenCount();
        }
    }

    /// <summary>
    /// Нижняя таблица «выбор»: ширины столбцов ей задаёт ВЕРХНЯЯ таблица (см. SyncChosenWidths),
    /// поэтому обе читаются как одна. Своей правки ширины у неё нет (CanUserResizeColumns=False):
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
    /// (CanUserResizeColumns=False — и в разметке, и заново в коде, см. ниже). Двусторонняя связь тут вредна: DataGrid пишет в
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

        // ЗАПРЕТ ПРАВКИ ШИРИНЫ — ЗДЕСЬ, А НЕ ТОЛЬКО В РАЗМЕТКЕ: общая раскладка столбцов
        // (GridColumns.Apply) включает CanUserResizeColumns у каждой таблицы, которую строит, и
        // затирала запрет, поставленный в XAML.
        ChosenGrid.CanUserResizeColumns = false;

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
        if (DataContext is CurrentObjectsViewModel vm && vm.MaxChosen > 0
            && _chosen.Count + addCount > vm.MaxChosen)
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
    private void UpdateChosenButtons()
    {
        var upper = Grid.SelectedItems.OfType<DataRowView>().Count();
        var hasChosen = _chosen.Count > 0;
        var chosenSelected = ChosenGrid?.SelectedItems.OfType<DataRowView>().Any() == true;

        if (AddToChosenBtn is not null)
        {
            // «В ВЫБОР» — есть что копировать И есть куда: у операций с пределом (напр.
            // «Разрезать» — один объект) кнопка притухает, когда предел уже набран. Прежде она
            // оставалась яркой и на нажатие отвечала отказом.
            var room = DataContext is CurrentObjectsViewModel { MaxChosen: > 0 } lim
                ? _chosen.Count + upper <= lim.MaxChosen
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

    /// <summary>Двойной щелчок по строке верхней таблицы добавляет её в «выбор».</summary>
    /// <summary>Enter по таблице — то же, что двойной щелчок.</summary>
    private void OnTopKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter)
        {
            return;
        }

        if (DataContext is CurrentObjectsViewModel { PickSingle: true } single)
        {
            e.Handled = true;
            single.PickCurrent();
            return;
        }

        // «Актуализировать»: Enter по строке открывает окно правки — то же, что кнопка.
        if (DataContext is CurrentObjectsViewModel { IsActualizable: true } actualize)
        {
            e.Handled = true;
            ActualizeSelected(actualize);
            return;
        }

        // Множественный выбор (Собрать/Смешать/Изменить/Удалить/Передать/Обмен): Enter —
        // как двойной щелчок. Достаточно набрано (MinChosen) — переходим дальше; нет —
        // строки кладутся в нижнюю таблицу выбора.
        if (DataContext is CurrentObjectsViewModel { IsMergeable: true } mergeVm && Grid.SelectedItem is DataRowView)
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
        if (DataContext is CurrentObjectsViewModel { PickSingle: true } single)
        {
            single.PickCurrent();
            return;
        }

        // «Актуализировать»: двойной щелчок по строке открывает окно правки — как кнопка.
        if (DataContext is CurrentObjectsViewModel { IsActualizable: true } actualize)
        {
            ActualizeSelected(actualize);
            return;
        }

        if (DataContext is CurrentObjectsViewModel { IsMergeable: true } mergeVm && Grid.SelectedItem is DataRowView)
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

    /// <summary>
    /// НАЧАТЬ ПЕРЕТАСКИВАНИЕ — единственным путём для всех трёх таблиц окна. Признак «тащим»
    /// ставится и снимается здесь же, а COM-отказ Windows перехватывается: даже под общим
    /// признаком остаётся щель (перетаскивание может идти из ДРУГОГО окна Системы — «Текущие
    /// операции», «Комплект»), и ронять из-за неё программу нельзя. Отказ означает лишь одно:
    /// перетаскивание уже идёт, и второе не нужно.
    /// </summary>
    private static void StartDrag(DependencyObject source, DataObject data, DragDropEffects effects)
    {
        _isDragging = true;
        try
        {
            DragDrop.DoDragDrop(source, data, effects);
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            AL.Services.DebugLog.Exception("начало перетаскивания", ex);
        }
        finally
        {
            _isDragging = false;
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
        => _dragStart = e.GetPosition(null);

    /// <summary>
    /// Перетаскивание из режима «Форма»: тащит ТЕКУЩИЙ объект (SelectedRow), на какой бы
    /// ячейке «Поле/Значение» ни был курсор. Формат тот же, что у таблицы, — объект ложится
    /// и в нижнюю таблицу выбора, и на пункт меню.
    /// </summary>
    private void OnFormGridMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_isDragging || e.LeftButton != System.Windows.Input.MouseButtonState.Pressed ||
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

    private void OnChosenDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(ChosenTableController.DragFormat) is System.Collections.Generic.List<DataRowView> rows)
        {
            if (!AllowAdd(rows.Count))
            {
                return;
            }

            _chosen.Add(rows);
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

    private void OnTopDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(ChosenTableController.DragRemoveFormat)
            ? DragDropEffects.Move
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnTopDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(ChosenTableController.DragRemoveFormat) is System.Collections.Generic.List<DataRowView> rows)
        {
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
            var needChosen = vm.IsMergeable;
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
            if (!vm.AutoRunAfterChosen)
            {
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

                    // Зарезервированный объект — вопрос, а не отказ (решение пользователя, 12.09.2026).
                    if (!vm.ConfirmReservedSelection(action))
                    {
                        return false;
                    }

                    return action.Count > 0 && vm.RunSelectionAction(action);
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
                // Операция выполнена — нижняя таблица выбора очищается.
                ClearChosen();
                vm.Load();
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
        }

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
        finally
        {
            AL.Services.ShellHost.Shown -= OnShown;
        }

        refused = !ran && message && !window && vm?.OffSelectionMessage != true;
        return ran;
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
            FlashEffects.PulseBorder(ChosenFlash);
        }
    }

    /// <summary>Накладная принята — мигнуть верхней таблицей (см. подписку в OnLoaded).</summary>
    private void OnPacketAccepted() => FlashEffects.PulseBorder(TopFlash);

    /// <summary>Переход просит выделить строку — ставим на неё фокус (см. ApplyPendingFocus).</summary>
    private void OnFocusRequested() => ApplyPendingFocus();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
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
            vm.Activate();
        }

        // Таблица появляется, когда посчитана разметка, — иначе видно, как столбцы
        // «по содержимому» встают на место. Подробности — в GridReveal.
        GridReveal.AfterLayout(Grid);

        // Пришли переходом «Посмотреть резерв» — выделяем строку, ради которой шли. Здесь же,
        // а не только при пересборке столбцов: набор столбцов мог и не измениться.
        ApplyPendingFocus();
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
        if (DataContext is CurrentObjectsViewModel vm)
        {
            vm.ChosenRequested -= OnChosenRequested;
            vm.FocusRequested -= OnFocusRequested;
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
        if (DataContext is CurrentObjectsViewModel { PickSingle: true } single)
        {
            single.PickCurrent();
            return;
        }

        if (DataContext is not CurrentObjectsViewModel vm || !vm.IsMergeable)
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

            if (vm.RunManualEntry())
            {
                _chosen.Clear();
                UpdateChosenCount();
                vm.RefreshAfterOperation();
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
                return;
            }

            rows = selected;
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

            // Зарезервированный объект — вопрос, а не отказ (решение пользователя, 12.09.2026).
            if (!vm.ConfirmReservedSelection(rows))
            {
                return false;
            }

            // После выполнения действия (Соединить/Сплавить/Удалить) очищаем отбор.
            AL.Services.UiBusy.UntilRendered();

            return vm.RunSelectionAction(rows);
        }, out var refused);

        // Отказ по составу выбора, а объекты взяты из нижней таблицы, — мигаем ею.
        if (refused && !fromSelection)
        {
            BlinkChosen();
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
        if (Grid.SelectedItem is not null && Grid.SelectedItems.Count <= 1)
        {
            Grid.ScrollIntoView(Grid.SelectedItem);
        }

        // Доступность иконок «в выбор»/«убрать»/«очистить» зависит от выделения и наполнения.
        UpdateChosenButtons();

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
        if (_savedSelection.Count == 0)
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
    /// «ЗАГРУЗИТЬ ФАЙЛ» — обычное окно открытия. Начинаем с папки ВХОДЯЩЕЙ корреспонденции:
    /// туда пользователь складывает присланное контрагентами.
    /// </summary>
    private void OnLoadPacket(object sender, RoutedEventArgs e)
    {
        if (DataContext is not AL.ViewModels.CurrentObjectsViewModel vm)
        {
            return;
        }

        var ext = AL.Services.Exchange.DealFormat.Extension;
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Загрузить документ",
            Filter = $"Документ AL (*{ext})|*{ext}|Все файлы (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
            InitialDirectory = AL.Services.DownloadFolder.Incoming
        };

        if (dlg.ShowDialog() == true)
        {
            vm.LoadPacket(dlg.FileName);
        }
    }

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

        // По умолчанию — папка «Загрузки» пользователя (а не папка проекта).
        var downloads = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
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
        // Служебные столбцы в таблице не показываем: ID (нужен для актуализации),
        // «ПлановыйСтатус» (используется только для цвета значка «Плановый») —
        // столбец прежнего механизма сделок (с 07.09.2026 его нет), в старых базах он остался.
        if (e.PropertyName is "ID" or "ПлановыйСтатус"
            or AL.Data.ObjectReserve.RowKeyColumn
            or AL.ViewModels.CurrentObjectsViewModel.CounterpartyIdColumn)
        {
            e.Cancel = true;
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

            case "Количество":
                e.Column.Header = Lang.T("К");
                e.Column.HeaderStyle = CenterHeaderWithTooltip("Количество");
                if (e.Column is DataGridTextColumn qc) qc.ElementStyle = RightAligned();
                if (binding is not null)
                {
                    // Ноль не выводим (весовой/денежный объект — количество 0 = «не задано»);
                    // ненулевое — целым числом.
                    binding.Converter = ZeroBlank;
                    binding.ConverterParameter = "0";
                }

                break;

            case "Масса":
                // «М» — КИРИЛЛИЧЕСКАЯ. Стояла латинская «M»: на глаз не отличить, но общее
                // правило ширин (GridColumns) числовой столбец по ней не узнавало и давало
                // ширину текстового.
                e.Column.Header = Lang.T("М");
                e.Column.HeaderStyle = CenterHeaderWithTooltip("Масса");
                if (e.Column is DataGridTextColumn mc) mc.ElementStyle = RightAligned();
                if (binding is not null)
                {
                    // ноль — пусто; масса показывается не более чем с четырьмя знаками
                    // после запятой (столько же и хранится).
                    binding.Converter = ZeroBlank;
                    binding.ConverterParameter = "0.####";
                }

                break;

            case "Сумма": // имя столбца в БД остаётся «Сумма»; пользователю — «Номинал» (кратко «Н»)
                e.Column.Header = Lang.T("Н");
                e.Column.HeaderStyle = CenterHeaderWithTooltip("Номинал");
                if (e.Column is DataGridTextColumn sc) sc.ElementStyle = RightAligned();
                if (binding is not null)
                {
                    // ноль — пусто; ненулевое — денежный формат N2 (без знака валюты).
                    binding.Converter = ZeroBlank;
                    binding.ConverterParameter = "N2";
                }
                break;

            case AL.Data.WorkTimeRule.Column:
                // РАБОЧЕЕ ВРЕМЯ — труд, вложенный в объект. Столбца в списке нет вовсе, пока
                // показ не включён в «Параметрах системы» (см. BuildData), так что сюда
                // попадаем только при включённом.
                //
                // ХРАНИТСЯ ЧЕТЫРЬМЯ знаками, ПОКАЗЫВАЕТСЯ ДВУМЯ (решение пользователя): время
                // делится между частями, и запас точности нужен счёту, а не глазу. Правится
                // не здесь: рабочее время задают «Добавить», «Изменить» и своя операция.
                e.Column.Header = Lang.T(AL.Data.WorkTimeRule.Short);
                e.Column.HeaderStyle = CenterHeaderWithTooltip(AL.Data.WorkTimeRule.Column);
                e.Column.IsReadOnly = true;
                if (e.Column is DataGridTextColumn wc) wc.ElementStyle = RightAligned();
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
                        "Формат: штучный, весовой, денежный"),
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
