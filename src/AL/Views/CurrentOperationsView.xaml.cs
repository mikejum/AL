using System.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using AL.ViewModels;
using AL.Services;

namespace AL.Views;

public partial class CurrentOperationsView : UserControl, IPageShownAgain, IPageHidden
{

    public CurrentOperationsView()
    {
        using (AL.Services.NavTiming.Scope("окно операций: создание"))
        {
            InitializeComponent();
        }

        NavTimingGrid.Attach(Grid, "таблица операций");

        // РАЗМЕТКА ПЕРЕИСПОЛЬЗУЕТСЯ (тест 143, как в списках объектов): новая модель у загруженной разметки – то же,
        // что при загрузке; иначе окно оставалось с моментом первого создания.
        DataContextChanged += (_, e) =>
        {
            if (!IsLoaded || ReferenceEquals(e.OldValue, e.NewValue))
            {
                return;
            }

            using var timing = AL.Services.NavTiming.Scope("окно операций: смена модели");
            if (e.OldValue is CurrentOperationsViewModel old)
            {
                old.PropertyChanged -= OnModelPropertyChanged;
                old.OperationRequested -= OnOperationRequested;
                old.OperationLocateRequested -= OnLocateRequested;
                old.BreakdownRequested -= OnBreakdownRequested;
            }

            OnLoaded(this, new RoutedEventArgs());
        };

        // Та же беда, что в списках объектов: скрытая таблица навязывает модели своё
        // старое выделение при возврате из формы (см. GridSelectionSync).
        GridSelectionSync.Attach(Grid, () => (DataContext as CurrentOperationsViewModel)?.SelectedRow);

        // Правое меню строк – дубль перетаскивания операции на пункты меню (RowDropMenu,
        // решение пользователя, 22.09.2026): перенос тот же, что у перетаскивания (OperationData).
        RowDropMenu.SelectRowOnRightClick(Grid);
        RowDropMenu.Attach(Grid, SelectedOperationData);
        RowDropMenu.Attach(FormGrid, SelectedOperationData);
        // «Значение» формы – до края окна и сужается мышью (решение пользователя, 16.10.2026): общий механизм FillLastColumn.
        FillLastColumn.Attach(FormGrid);
    }

    /// <summary>Перенос выделенной операции (нет выделения – null).</summary>
    private IDataObject? SelectedOperationData()
        => DataContext is CurrentOperationsViewModel { SelectedRow: { } row } ? OperationData(row) : null;

    /// <summary>
    /// Первый текстовый (нечисловой) столбец растягиваем на «*», чтобы таблица
    /// занимала всю ширину, если остаётся свободное место (только ширина).
    /// </summary>
    private void OnColumnsGenerated(object? sender, EventArgs e)
    {
        if (sender is not DataGrid grid || grid.ItemsSource is not DataView dv || dv.Table is null)
        {
            return;
        }

        GridColumns.Apply(grid, dv);



        // Восстановить/запоминать ширину столбцов между сеансами. Прежнюю подписку отпускаем —
        // столбцы пересобираются при смене их набора, а подписка держала бы все прежние.
        _widthsRelease?.Invoke();
        _widthsRelease = GridStatePersistence.Track(grid, (DataContext as NavItemViewModel)?.SettingsKey);
    }

    /// <summary>Отпустить подписку на ширины прежнего набора столбцов.</summary>
    private System.Action? _widthsRelease;

    /// <summary>
    /// ЭКРАН УХОДИТ — ОТПИСЫВАЕМСЯ ОТ МОДЕЛИ. Она живёт от старта программы, а экран строится
    /// заново на каждый приход: без отписки в её событиях копились бы мёртвые экраны.
    /// </summary>
    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is CurrentOperationsViewModel vm)
        {
            vm.PropertyChanged -= OnModelPropertyChanged;
            vm.OperationRequested -= OnOperationRequested;
            vm.OperationLocateRequested -= OnLocateRequested;
            vm.BreakdownRequested -= OnBreakdownRequested;
        }

        _widthsRelease?.Invoke();
        _widthsRelease = null;
    }

    /// <summary>
    /// ПЕРЕНОС ОПЕРАЦИИ – один на перетаскивание и правое меню строк (RowDropMenu). ТОЛЬКО САМА
    /// ОПЕРАЦИЯ (решение пользователя, 22.09.2026): её принимают «Исправить» и «Отменить», и больше
    /// ничто. Прежде в перенос клались и созданные ею объекты – операцию можно было бросить на
    /// окна объектов и отчёты по объекту; это только путало. null – у строки нет ключа.
    /// </summary>
    private static DataObject? OperationData(System.Data.DataRowView row)
    {
        if (!row.Row.Table.Columns.Contains("ID") || row["ID"] is null or DBNull)
        {
            return null;
        }

        var number = row.Row.Table.Columns.Contains("Номер операции")
                     && row["Номер операции"] is not (null or DBNull)
            ? System.Convert.ToInt32(row["Номер операции"])
            : 0;

        var operationId = System.Convert.ToInt32(row["ID"]);
        return new DataObject(DraggedOperation.DragFormat,
            new DraggedOperation(operationId, number, CurrentOperationsViewModel.HasUndoMark(row)));
    }

    /// <summary>
    /// Операция перетащена на пункт меню: выбираем её в списке и выполняем действие
    /// экрана. Выбор выставляется НЕ для вида — вернувшись «Назад», пользователь должен
    /// видеть ту операцию, с которой работал.
    /// </summary>
    /// <summary>Показать детализацию — окно знает только экран.</summary>
    private void OnBreakdownRequested(CorrectionDetailViewModel detail)
    {
        if (DataContext is CurrentOperationsViewModel vm)
        {
            // Меню не блокируется (решение пользователя, 20.10.2026): окно только для просмотра, уход по меню его закрывает.
            vm.Shell.ShowModal(new CorrectionDetailView { DataContext = detail }, blocksMenu: false);
        }
    }

    private void OnOperationRequested(int operationId)
    {
        // ЭКРАН СПИСКА НЕ ПОКАЗЫВАЕМ С САМОГО БРОСКА (замечание пользователя: первое окно не
        // убиралось при перетаскивании на «Исправить текст» и «Отменить операцию»). Прежде
        // яркость гасилась в самом конце, перед показом окна операции, — а до того список
        // успевал прорисоваться целым кадром и, если операция находилась не с первой попытки,
        // висел на виду всё ожидание. Бросок принят здесь — здесь и гасим.
        JumpDim(true);

        // retry: экран мог не показать операцию из-за собственного отбора — тогда предложим
        // его снять, как и при перетаскивании объекта в список. Прежде тут был глухой отказ
        // «Операция не найдена», хотя операция есть и дело в фильтре.
        TrySelectOperation(operationId, attemptsLeft: 12, runAction: true, retry: true);
    }

    /// <summary>
    /// Скрыть (или вернуть) первое окно на время перехода к окну операции. Гасится ВСЯ правая
    /// панель, а не только эта страница: заголовок раздела живёт в общей шапке, выше страницы,
    /// и первое окно проступало им (см. MainWindow.DimShellPage).
    /// </summary>
    private static void JumpDim(bool on) => MainWindow.DimShellPage(on);

    /// <summary>Объект брошен на список: просто встать на операцию-создателя, без действия.</summary>
    private void OnLocateRequested(int operationId)
        => TrySelectOperation(operationId, attemptsLeft: 12, runAction: false, retry: true);

    /// <summary>
    /// Встать на операцию в списке. <paramref name="retry"/> — можно ли, не найдя её,
    /// предложить снять отбор и попробовать ещё раз (второй заход идёт уже с false).
    /// </summary>
    private void TrySelectOperation(int operationId, int attemptsLeft, bool runAction, bool retry = false)
    {
        Dispatcher.BeginInvoke(new System.Action(() =>
        {
            if (DataContext is not CurrentOperationsViewModel vm)
            {
                // Гасили только на пути с открытием окна — только его и отпускаем: счётчик
                // вложенности принял бы лишний возврат за чужой (см. MainWindow.DimShellPage).
                if (runAction)
                {
                    JumpDim(false);
                }

                return;
            }

            vm.PendingOperation = null;
            vm.PendingLocate = null;

            DataRowView? found = null;
            if (vm.View is not null)
            {
                foreach (DataRowView row in vm.View)
                {
                    if (row.Row.Table.Columns.Contains("ID") && row["ID"] is not (null or DBNull)
                        && System.Convert.ToInt32(row["ID"]) == operationId)
                    {
                        found = row;
                        break;
                    }
                }
            }

            // Список мог быть ещё не прочитан — подождём такт.
            if (found is null)
            {
                if (attemptsLeft > 0)
                {
                    TrySelectOperation(operationId, attemptsLeft - 1, runAction, retry);
                }
                else if (runAction && !retry)
                {
                    // Искать перестали — окна операции не будет; экран возвращаем ДО сообщения,
                    // чтобы отказ лёг на живой список, а не на пустоту.
                    JumpDim(false);

                    // Перетащили операцию на «Исправить»/«Отменить» — общий текст.
                    vm.ShowOperationNotFound();

                    // Бросок не удался: вернуть пользователя и снять обратный путь, иначе он
                    // остался бы взведённым и сработал бы при следующем, чужом броске.
                    vm.ReturnAfterFailedDrop();
                }
                else
                {
                    // Перетащили объект: операция-создатель в базе ЕСТЬ (её номер получен), а в
                    // списке не видна — прячет отбор. Не сообщаем об этом как о беде, а
                    // спрашиваем и снимаем отбор сами; согласился — ищем ещё раз по обновлённому
                    // списку. Повтор ровно один: `retry: false` — чтобы при любой неожиданности
                    // не закружиться между вопросом и поиском.
                    // Вопрос «снять отбор?» и объяснения — тоже на живой список.
                    if (runAction)
                    {
                        JumpDim(false);
                    }

                    if (retry && vm.AskClearFiltersToShow())
                    {
                        // Согласился снять отбор — ищем заново, и экран на время нового
                        // ожидания снова прячем (для броска операции; при броске объекта
                        // прятать нечего — там окно не открывается).
                        if (runAction)
                        {
                            JumpDim(true);
                        }

                        TrySelectOperation(operationId, attemptsLeft: 12, runAction, retry: false);
                    }
                    else
                    {
                        // Отбор уже снимали, а операции всё нет — объясняем, почему.
                        // (При отказе снимать отбор объяснять нечего: пользователь сам решил.)
                        if (!retry)
                        {
                            if (runAction)
                            {
                                vm.ShowOperationNotFound();
                            }
                            else
                            {
                                vm.ShowLocatedOperationHidden();
                            }
                        }

                        // Бросок не удался — держать пользователя в чужом списке незачем:
                        // возвращаем на экран, с которого он тащил объект.
                        vm.ReturnAfterFailedDrop();
                    }
                }

                return;
            }

            // Операция найдена — бросок удался, обратный путь больше не нужен.
            vm.ReturnToSource = null;

            vm.SelectedRow = found;
            Grid.SelectedItem = found;
            Grid.ScrollIntoView(found);

            if (runAction)
            {
                // Экран уже скрыт с самого броска (см. OnOperationRequested). Показ модального
                // окна синхронный, поэтому возврат в finally срабатывает уже после его закрытия:
                // нажали «Назад» — список проступает с той же операцией под курсором.
                try
                {
                    vm.RunDroppedAction();
                }
                finally
                {
                    JumpDim(false);
                }
            }
            else
            {
                // Просто «встать» на операцию: делаем строку активной (синей) через ячейку.
                if (Grid.Columns.Count > 0)
                {
                    Grid.CurrentCell = new DataGridCellInfo(found, Grid.Columns[0]);
                }

                Grid.Focus();
            }
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>Окно выбора спрятано и показано снова (StaysAttached, 09.10.2026) – то же, что Loaded / Unloaded при снятии с экрана.</summary>
    public void OnShownAgain() => OnLoaded(this, new RoutedEventArgs());

    /// <summary>Спрятано: как Unloaded, но запоминание ширин остаётся (снова поставленное раскладывало бы ячейки заново).</summary>
    public void OnHidden()
    {
        var widths = _widthsRelease;
        _widthsRelease = null;
        OnUnloaded(this, new RoutedEventArgs());
        _widthsRelease = widths;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        using var timing = AL.Services.NavTiming.Scope("окно операций: OnLoaded (с чтением списка)");
        if (DataContext is CurrentOperationsViewModel vm)
        {
            vm.Activate();
        }
        if (DataContext is CurrentOperationsViewModel dropVm)
        {
            dropVm.PropertyChanged -= OnModelPropertyChanged;
            dropVm.PropertyChanged += OnModelPropertyChanged;
            dropVm.OperationRequested -= OnOperationRequested;
            dropVm.OperationRequested += OnOperationRequested;
            dropVm.OperationLocateRequested -= OnLocateRequested;
            dropVm.OperationLocateRequested += OnLocateRequested;
            dropVm.BreakdownRequested -= OnBreakdownRequested;
            dropVm.BreakdownRequested += OnBreakdownRequested;

            // Операция могла прилететь до того, как экран построился.
            if (dropVm.PendingOperation is { } waiting)
            {
                dropVm.PendingOperation = null;
                OnOperationRequested(waiting);
            }

            // Объект мог быть брошен до построения экрана — встаём на операцию-создателя.
            if (dropVm.PendingLocate is { } locate)
            {
                OnLocateRequested(locate);
            }
        }

        // ЗАПОМНЕННОЕ ОКНО ПОСТАВЛЕНО ОБРАТНО (PageCache, 08.10.2026): уход снял запоминание ширин (OnUnloaded), а столбцы
        // прежнего набора не пересобираются – запоминание ставим заново.
        if (_widthsRelease is null && Grid.Columns.Count > 0)
        {
            _widthsRelease = GridStatePersistence.Track(Grid, (DataContext as NavItemViewModel)?.SettingsKey);
        }

        // Таблица появляется, когда посчитана разметка, — иначе видно, как столбцы
        // «по содержимому» встают на место. Подробности — в GridReveal.
        GridReveal.AfterLayout(Grid);
        PickerNavigation.FocusCurrentCell(Grid.IsVisible ? Grid : FormGrid, selectFirstIfNone: true);
        if (DataContext is CurrentOperationsViewModel current) UpdateBlockHighlight(current);
    }

    /// <summary>
    /// Список операций стал видимым: единый механизм ставит курсор в ЯЧЕЙКУ (тогда
    /// выделение активное — синее, и стрелки ходят по записям, а не по меню). Здесь, в
    /// отличие от списков объектов, курсор при старте встаёт на ПЕРВУЮ запись.
    /// </summary>
    private void OnGridVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (Grid.IsVisible)
        {
            PickerNavigation.FocusCurrentCell(Grid, selectFirstIfNone: true);
        }
    }

    /// <summary>Переключились в форму: ставим фокус в ячейку (единый механизм).</summary>
    private void OnFormVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (FormGrid.IsVisible)
        {
            PickerNavigation.FocusCurrentCell(FormGrid, selectFirstIfNone: true);
        }
    }

    /// <summary>
    /// Клавиши в форме (единый механизм): ↑/↓ ходят по полям записи (это делает сама
    /// таблица), ←/→ листают записи. В поле ввода не мешаем.
    /// </summary>
    private void OnFormKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox || DataContext is not CurrentOperationsViewModel vm)
        {
            return;
        }

        if (PickerNavigation.TryRecordArrows(e, vm.PrevRecordCommand, vm.NextRecordCommand))
        {
            PickerNavigation.FocusCurrentCell(FormGrid, selectFirstIfNone: true);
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
    }

    private void OnModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is CurrentOperationsViewModel vm
            && e.PropertyName is nameof(CurrentOperationsViewModel.SelectedRow) or nameof(CurrentOperationsViewModel.View))
            UpdateBlockHighlight(vm);
    }

    /// <summary>Подсветка следует за текущей записью модели, включая смену действия без смены строки грида.</summary>
    private static void UpdateBlockHighlight(CurrentOperationsViewModel vm)
    {
        var block = vm.SelectedRow is { } row && row.Row.RowState is not (DataRowState.Detached or DataRowState.Deleted)
            && row.Row.Table.Columns.Contains("Блок") && row["Блок"] is not (null or DBNull)
                ? Convert.ToInt32(row["Блок"]) : 0;
        var count = 0;
        if (block != 0 && vm.View is { } view)
            foreach (DataRowView item in view)
            {
                if (item.Row.Table.Columns.Contains("Блок") && item["Блок"] is not (null or DBNull)
                    && Convert.ToInt32(item["Блок"]) == block && ++count == 2) break;
            }
        vm.SelectedBlock = count > 1 ? block : 0;
    }

    private void OnSave(object sender, RoutedEventArgs e) => CurrentObjectsView.SaveReport(DataContext);

    /// <summary>Открыть «Детализацию» по выбранной операции (кнопка «Детализировать»).</summary>
    /// <summary>Кнопка действия над выбранной операцией («Исправить»).</summary>
    private void OnAction(object sender, RoutedEventArgs e)
    {
        if (DataContext is not CurrentOperationsViewModel vm)
        {
            return;
        }

        // «3. ВЫБРАТЬ ОПЕРАЦИЮ → ДЕТАЛИЗАЦИЯ» (список операций прежних «Отчётов», 09.10.2026): своего действия нет – кнопка открывает
        // детализацию выбранной операции.
        if (!vm.ShowActionButton)
        {
            Decode();
            return;
        }

        // ЗАПОМИНАЕМ, ГДЕ СТОЯЛИ. Перечитка списка заводит строки заново, и выделение
        // сбрасывается на пустое место с прокруткой в начало: исправив операцию где-нибудь в
        // середине длинного списка, пользователь искал её заново. «Детализация» так и делает.
        var at = SelectedOperationId();

        // Часы — по щелчку, а не по готовности окна: действие тоже читает базу (см. Decode).
        AL.Services.UiBusy.UntilRendered();

        if (vm.RunAction())
        {
            vm.Load();
            if (at is { } id)
            {
                SelectOperation(id);
            }
        }
    }

    /// <summary>Номер выбранной сейчас операции (null — ничего не выбрано).</summary>
    private int? SelectedOperationId()
    {
        if (Grid.SelectedItem is DataRowView row
            && row.Row.Table.Columns.Contains("ID") && row["ID"] is not (null or DBNull))
        {
            return Convert.ToInt32(row["ID"]);
        }

        return null;
    }

    private void OnDecode(object sender, RoutedEventArgs e) => Decode();

    /// <summary>
    /// Enter по строке — ТО ЖЕ, ЧТО ДВОЙНОЙ ЩЕЛЧОК: детализация, а в «Исправить»/«Отменить» —
    /// их действие. Своего обработчика у таблицы не было, и Enter доставался ей самой: она
    /// уводила курсор на строку ниже.
    ///
    /// Ctrl+Enter не трогаем — это ОБЩАЯ клавиша действия окна (см. MainWindow). Ввод в ячейке
    /// (поля отбора над таблицей) — тоже не наш случай.
    /// </summary>
    private void OnGridKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter
            || (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) != 0
            || e.OriginalSource is System.Windows.Controls.TextBox)
        {
            return;
        }

        e.Handled = true;
        OnGridDoubleClick(sender, null!);
    }

    /// <summary>Двойной клик по строке. В обычном списке — «Детализация»; в режиме
    /// действия («Исправить») — само действие (открыть редактор), т.к. деталировка там лишняя.</summary>
    private void OnGridDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (DataContext is CurrentOperationsViewModel { ShowActionButton: true })
        {
            // Тем же путём, что и кнопка действия: там же и возвращение на прежнюю строку.
            OnAction(sender, new RoutedEventArgs());
            return;
        }

        Decode();
    }

    /// <summary>
    /// Enter в поле времени фильтра: сразу применить введённое время (привязка обновляется
    /// по LostFocus, поэтому по Enter — фиксируем источник вручную).
    /// </summary>
    private void OnFilterTimeKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter && sender is TextBox tb)
        {
            tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        }
    }

    private void Decode()
    {
        if (DataContext is not CurrentOperationsViewModel vm)
        {
            return;
        }

        // ⚠️ ПЕСОЧНЫЕ ЧАСЫ — ДО СБОРКИ, А НЕ ПОСЛЕ. Окно детализации ставит их само (см.
        // ShellHost.ShowModal), но к тому времени вся работа уже сделана: сборка ходит в базу
        // за операцией, её фазами и объектами, и на это уходит секунда-другая, в которую
        // курсор оставался обычным — щелчок выглядел пропавшим (замечено пользователем).
        // Ставим здесь, сразу по щелчку; снимутся они, как только окно отрисовано.
        AL.Services.UiBusy.UntilRendered();

        // Единое окно детализации для ЛЮБОЙ операции: для исправления — объекты исправленной
        // операции + «Было/Стало», для обычной — стандартная детализация. Кнопки ◄ ► листают
        // весь список, и вид всегда соответствует операции, к которой перешли.
        var detail = vm.BuildDetail();
        if (detail is null)
        {
            return;
        }

        // Меню не блокируется (решение пользователя, 20.10.2026): окно только для просмотра, уход по меню его закрывает.
        vm.Shell.ShowModal(new CorrectionDetailView { DataContext = detail }, blocksMenu: false);

        // Вернулись — ставим в списке ТУ операцию, которую смотрели последней. Иначе,
        // полистав детализацию кнопками, пользователь возвращается не туда, откуда ушёл.
        SelectOperation(detail.CurrentOperationId);
    }

    /// <summary>Найти операцию в списке по номеру и встать на неё.</summary>
    private void SelectOperation(int operationId)
    {
        if (DataContext is not CurrentOperationsViewModel vm || vm.View is null)
        {
            return;
        }

        foreach (DataRowView row in vm.View)
        {
            if (row.Row.Table.Columns.Contains("ID") && row["ID"] is not (null or DBNull)
                && Convert.ToInt32(row["ID"]) == operationId)
            {
                vm.SelectedRow = row;
                Grid.SelectedItem = row;
                Grid.ScrollIntoView(row);

                // Делаем строку ДЕЙСТВУЮЩЕЙ, а не просто выбранной: без текущей ячейки и
                // фокуса таблица рисует выделение блёклым, и строка не выглядит активной.
                if (Grid.Columns.Count > 0)
                {
                    Grid.CurrentCell = new DataGridCellInfo(row, Grid.Columns[0]);
                }

                Grid.Focus();
                return;
            }
        }
    }

    private static Style Aligned(HorizontalAlignment alignment)
    {
        var style = new Style(typeof(TextBlock));
        style.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, alignment));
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

    private void OnAutoGeneratingColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
    {
        if (e.PropertyName == "Комментарий" && DataContext is CurrentOperationsViewModel vm && vm.IsCommentHidden)
        {
            e.Cancel = true;
            return;
        }
        // Служебные столбцы ID (для «Детализации») и «Блок» (для подсветки) не показываем.
        if (e.PropertyName is "ID" or "Блок")
        {
            e.Cancel = true;
            return;
        }

        var binding = (e.Column as DataGridTextColumn)?.Binding as Binding;

        // ЗАГОЛОВОК СТОЛБЦА — ПО ИМЕНИ ПОЛЯ, И ЕГО НАДО ПЕРЕВЕСТИ (см. тот же приём в
        // «Текущих объектах»): встроенные поля Системы переводятся, заведённые пользователем
        // остаются как есть. Столбцы со своим заголовком (ниже) эту строку перекрывают.
        e.Column.Header = Lang.Field(e.PropertyName);

        // Ширина по содержимому и заголовку. Задавать явно НЕ надо: пробовали, стало
        // хуже — начинают промаргивать заголовки.
        e.Column.Width = DataGridLength.Auto;
        e.Column.MinWidth = 60;

        switch (e.PropertyName)
        {
            case "Дата регистрации":
                e.Column.Header = Lang.T("Зарегистрирована"); // операция — женский род
                e.Column.HeaderStyle = HeaderWithTooltip("Момент регистрации операции");
                if (binding is not null)
                {
                    binding.StringFormat = "dd-MM-yyyy HH:mm";
                }
                break;

            case "Номер операции":
                e.Column.Header = "№";
                e.Column.MinWidth = 26; // по содержимому, без припуска
                e.Column.HeaderStyle = CompactCenterHeader("Номер операции");
                // Центрирование + подсветка операций одного блока (слабый жёлтый фон).
                if (e.Column is DataGridTextColumn tc) tc.ElementStyle = (Style)FindResource("BlockNumberText");
                break;

            case "Создание":
                // Поле-код заменяем колонкой со значком (0 — человек, 1 — авто, 2 — на стороне).
                e.Column = new DataGridTemplateColumn
                {
                    Header = Lang.T("Тип"),
                    CellTemplate = (DataTemplate)FindResource("CreationIconCell"),
                    Width = DataGridLength.Auto,
                    MinWidth = 26, // по содержимому, без припуска
                    HeaderStyle = CompactCenterHeader("Тип (кем создан): пользователем, Системой, контрагентом"),
                    SortMemberPath = "Создание",
                    CanUserSort = true
                };
                break;

            case CurrentOperationsViewModel.UndoStatusColumn:
                e.Column = new DataGridTemplateColumn
                {
                    Header = Lang.IsEnglish ? "Undo" : CurrentOperationsViewModel.UndoStatusColumn,
                    CellTemplate = (DataTemplate)FindResource("UndoStatusIconCell"),
                    Width = DataGridLength.Auto,
                    HeaderStyle = CompactCenterHeader("Отменённые операции, операции отмены и исправления"),
                    SortMemberPath = CurrentOperationsViewModel.UndoStatusColumn
                };
                break;

            case "Плановая":
                // Поле-флаг заменяем колонкой со значком, как «Пл» у объектов.
                e.Column = new DataGridTemplateColumn
                {
                    Header = Lang.T("Пл"),
                    CellTemplate = (DataTemplate)FindResource("FutureOpIconCell"),
                    Width = DataGridLength.Auto,
                    MinWidth = 26, // по содержимому, без припуска
                    HeaderStyle = CompactCenterHeader(
                        "Планирование: фактическая, плановая"),
                    SortMemberPath = "Плановая",
                    CanUserSort = true
                };
                break;

            case "Комментарий":
                if (e.Column is DataGridTextColumn cc) cc.ElementStyle = Aligned(HorizontalAlignment.Left);
                break;
        }
    }

    private void OnOpenDocument(object sender, RoutedEventArgs e)
    {
        if (DataContext is AL.ViewModels.CurrentOperationsViewModel vm)
        {
            vm.OpenDocument();
        }
    }
}
