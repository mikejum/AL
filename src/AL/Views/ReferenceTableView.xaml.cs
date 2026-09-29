using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;
using AL.Services;

namespace AL.Views;

public partial class ReferenceTableView : UserControl
{
    /// <summary>Ширина столбца по умолчанию.</summary>
    private const double DefaultColumnWidth = 133;

    /// <summary>Содержимое слева в нижней панели (например, кнопка операции).</summary>
    public static readonly DependencyProperty BottomBarContentProperty =
        DependencyProperty.Register(nameof(BottomBarContent), typeof(object), typeof(ReferenceTableView));

    public object? BottomBarContent
    {
        get => GetValue(BottomBarContentProperty);
        set => SetValue(BottomBarContentProperty, value);
    }

    /// <summary>Показывать кнопки редактирования и «Сохранить» (в окне выбора при добавлении — скрыты).</summary>
    public static readonly DependencyProperty ShowEditButtonsProperty =
        DependencyProperty.Register(nameof(ShowEditButtons), typeof(bool), typeof(ReferenceTableView),
            new PropertyMetadata(true));

    public bool ShowEditButtons
    {
        get => (bool)GetValue(ShowEditButtonsProperty);
        set => SetValue(ShowEditButtonsProperty, value);
    }

    /// <summary>Режим выбора из справочника (для «Добавить»): показать нижнюю таблицу
    /// «выбор». Двойной щелчок по строке копирует её вниз (а не открывает правку).</summary>
    public static readonly DependencyProperty IsPickerModeProperty =
        DependencyProperty.Register(nameof(IsPickerMode), typeof(bool), typeof(ReferenceTableView),
            new PropertyMetadata(false));

    public bool IsPickerMode
    {
        get => (bool)GetValue(IsPickerModeProperty);
        set => SetValue(IsPickerModeProperty, value);
    }

    /// <summary>
    /// Плавно проявлять верхнюю таблицу при каждом показе окна (краткое «притухание» —
    /// та же доводка появления, что у окон операций через <see cref="GridReveal"/>).
    /// Включается точечно для «Добавить»: у операций (CurrentObjectsView) это уже есть,
    /// а обычным редакторам справочников проявление ни к чему.
    /// </summary>
    public static readonly DependencyProperty RevealOnLoadProperty =
        DependencyProperty.Register(nameof(RevealOnLoad), typeof(bool), typeof(ReferenceTableView),
            new PropertyMetadata(false));

    public bool RevealOnLoad
    {
        get => (bool)GetValue(RevealOnLoadProperty);
        set => SetValue(RevealOnLoadProperty, value);
    }

    /// <summary>Нижняя таблица «выбор» (в режиме выбора из справочника).</summary>
    private readonly ChosenTableController _chosen = new();

    public ReferenceTableView()
    {
        InitializeComponent();

        // Таблица и форма показывают одну запись: при возврате в таблицу она ставится
        // заново из модели (см. GridSelectionSync).
        GridSelectionSync.Attach(Grid, () => (DataContext as ReferenceTableViewModel)?.SelectedRow);

        // Нижняя таблица выбора «мигает» при добавлении/удалении записей.
        _chosen.Changed += () => FlashEffects.PulseBorder(ChosenFlash);

        // ПРАВОЕ МЕНЮ СТРОК – ДУБЛЬ ПЕРЕТАСКИВАНИЯ (решение пользователя, 25.09.2026): там, где
        // строки тащатся на пункты меню («Справочник объектов», окно выбора «Добавить»), – и меню
        // к ним. Перенос тот же, с которым начинается перетаскивание (OnTopGridMouseMove,
        // OnFormGridMouseMove); где тащить нельзя – меню не показывается.
        RowDropMenu.SelectRowOnRightClick(Grid);
        RowDropMenu.Attach(Grid, () => CanDragRows
            ? RowsData(Grid.SelectedItems.OfType<DataRowView>().ToList())
            : null);
        RowDropMenu.Attach(FormGrid, () => IsPickerMode && (DataContext as ReferenceTableViewModel)?.SelectedRow is { } current
            ? RowsData(new List<DataRowView> { current })
            : null);

        // Окно показано заново — выделение из прошлого раза не в счёт: пользователь его
        // сейчас не видит, а «Выбрать» иначе отправит запись, которую он не выбирал.
        Loaded += (_, _) =>
        {
            if (DataContext is ReferenceTableViewModel vm)
            {
                // ПОДПИСКА НА ПРОСЬБУ ВЕРНУТЬ КУРСОР НА ОШИБОЧНОЕ ЗНАЧЕНИЕ (пункт 21) — здесь,
                // а НЕ по смене DataContext. Модели «Субъектов» и «Справочника объектов» живут
                // всё время работы программы (singleton), а вид создаётся заново при каждом
                // заходе в окно. Подписавшись по DataContext, мы бы никогда не отписались:
                // у брошенного вида контекст не сбрасывается, и модель держала бы все прошлые
                // виды — а одна просьба о фокусе уходила бы разом во все.
                vm.FocusInvalidRequested -= OnFocusInvalidRequested;
                vm.FocusInvalidRequested += OnFocusInvalidRequested;
                vm.FocusCellRequested -= OnFocusCellRequested;
                vm.FocusCellRequested += OnFocusCellRequested;

                vm.SelectionMadeByUser = false;

                // ЗАКРЕПЛЁННОГО ОТБОРА «элементарный и простой» В «ДОБАВИТЬ» БОЛЬШЕ НЕТ (решение
                // пользователя, 11.09.2026): свойства нового объекта задаются в форме добавления, и
                // составной объект добавить законно. Признак снимаем на случай, если его оставило
                // прежнее окно.
                vm.LockedSimpleOnly = false;

                // СВОЙСТВА НАЗВАНИЯ ПРАВЯТСЯ В САМОМ СПРАВОЧНИКЕ, но не в окне выбора операции:
                // модель одна на всю программу, поэтому признак ставит окно, каждое своё.
                if (vm is ObjectsRefViewModel traitsOwner)
                {
                    traitsOwner.TraitsEditable = !IsPickerMode;
                }
            }

            // Режим ФОРМЫ в окне выбора: служебную «Цену» тоже не показываем. Список полей
            // (CurrentFields) общий с самим справочником — там она нужна, поэтому фильтруем
            // здесь, в окне, а не в модели.
            if (IsPickerMode && DataContext is ObjectsRefViewModel objects
                && FormGrid.ItemsSource is not System.ComponentModel.ICollectionView)
            {
                var fields = new System.Windows.Data.CollectionViewSource { Source = objects.CurrentFields }.View;
                fields.Filter = o => o is not FieldEntry f || !AL.Data.PriceCatalog.IsService(f.Name);
                FormGrid.ItemsSource = fields;
            }

            // «Добавить»: краткое проявление верхней таблицы после перетаскивания —
            // как у окон операций. Столбцы «по содержимому» встают на место за один такт
            // разметки; проявление прячет этот скачок и читается как то самое «притухание
            // первого окна на доли секунды». Точечно (RevealOnLoad), чтобы не трогать
            // обычные редакторы справочников.
            if (RevealOnLoad)
            {
                GridReveal.AfterLayout(Grid);
            }

            // Пришли «за конкретной записью» (переход «посмотреть цену»): ставим фокус в её
            // строку. Отложенно — строки к этому мигу ещё не построены.
            if (DataContext is ReferenceTableViewModel focus && focus.FocusSelectedOnShow)
            {
                focus.FocusSelectedOnShow = false;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    SelectPendingRows();
                    FocusSelectedRow();
                }), System.Windows.Threading.DispatcherPriority.Background);
            }

            // Пришли «сразу править» (переход «изменить цену»): открываем окно правки той же
            // записи. Отложенно и после выбора строки — правится именно она.
            if (DataContext is ReferenceTableViewModel edit && edit.EditSelectedOnShow)
            {
                edit.EditSelectedOnShow = false;
                Dispatcher.BeginInvoke(new Action(() => EditRecordFromNavigation(edit)),
                    System.Windows.Threading.DispatcherPriority.Background);
            }
        };

        // ЗАКРЕПЛЁННЫЙ ОТБОР СНИМАЕТСЯ ВМЕСТЕ С ОКНОМ. Модель справочника объектов одна на
        // всю программу; если окно выбора ушло, а признак остался, отбор действовал бы и в
        // «Настройке» — и, например, переход «посмотреть цену» не нашёл бы составной объект.
        Unloaded += (_, _) =>
        {
            if (DataContext is ReferenceTableViewModel going)
            {
                // Отписка — парная к подписке в Loaded (см. там же).
                going.FocusInvalidRequested -= OnFocusInvalidRequested;
                going.FocusCellRequested -= OnFocusCellRequested;
            }

            if (IsPickerMode && DataContext is ReferenceTableViewModel leaving)
            {
                leaving.LockedSimpleOnly = false;
            }
        };
    }

    /// <summary>
    /// ОТКРЫТЬ ПРАВКУ ЗАПИСИ, ЗА КОТОРОЙ ПРИШЛИ (переходы «изменить цену» и «изменить валюту»).
    ///
    /// В режиме ТАБЛИЦЫ это обычное окно правки записи — в нём видны все поля. В режиме ФОРМЫ
    /// окна правки нет вовсе: там правится значение ТЕКУЩЕГО поля, — поэтому сперва встаём на
    /// то, за которым пришли (<see cref="ReferenceTableViewModel.EditFieldOnShow"/>). НЕТ ЕГО
    /// В ЗАПИСИ — ПРАВКУ НЕ ОТКРЫВАЕМ ВОВСЕ: первое поле формы обычно «Название», и открыть
    /// его на правку значило бы предложить переименовать запись вместо правки цены.
    /// </summary>
    private void EditRecordFromNavigation(ReferenceTableViewModel vm)
    {
        var wanted = vm.EditFieldOnShow;
        vm.EditFieldOnShow = null;

        if (vm.IsFormMode)
        {
            var field = string.IsNullOrWhiteSpace(wanted)
                ? null
                : FormGrid.Items.OfType<FieldEntry>().FirstOrDefault(
                    f => string.Equals(f.Name, wanted, StringComparison.OrdinalIgnoreCase));

            if (field is null)
            {
                FocusSelectedRow();
                return;
            }

            FormGrid.SelectedItem = field;
        }

        OnEditRecord(this, new RoutedEventArgs());
    }


    /// <summary>
    /// ВЫДЕЛИТЬ СТРОКИ, ЗА КОТОРЫМИ ПРИШЛИ из «Операций» (решение пользователя, 13.09.2026):
    /// строки архива, записанные блоком операции. Их бывает несколько, а модель держит одну
    /// текущую — остальные добавляет в выделение сетка. Текущая (первая) уже выбрана моделью.
    /// </summary>
    private void SelectPendingRows()
    {
        if (DataContext is not PriceArchiveViewModel vm || vm.PendingSelectIds.Count == 0)
        {
            return;
        }

        var wanted = new HashSet<int>(vm.PendingSelectIds);
        vm.SelectionShown();
        if (Grid.SelectionMode != DataGridSelectionMode.Extended)
        {
            return;
        }

        foreach (var item in Grid.Items.OfType<System.Data.DataRowView>()
                     .Where(r => r.Row.Table.Columns.Contains("ID") && wanted.Contains(Convert.ToInt32(r["ID"])))
                     .ToList())
        {
            if (!Grid.SelectedItems.Contains(item))
            {
                Grid.SelectedItems.Add(item);
            }
        }
    }

    /// <summary>Значок «Перейти к операции» (только «Архив цен»).</summary>
    private void OnOpenOperations(object sender, RoutedEventArgs e)
        => (DataContext as PriceArchiveViewModel)?.OpenOperations();

    /// <summary>
    /// Поставить фокус В ЯЧЕЙКУ выбранной строки: только тогда выделение синее (активное).
    /// Фокус в самой сетке (Grid.Focus) этого не даёт — выделение остаётся серым.
    /// </summary>
    private void FocusSelectedRow()
    {
        if (DataContext is not ReferenceTableViewModel vm || vm.SelectedRow is not { } row
            || Grid.Visibility != Visibility.Visible)
        {
            return;
        }

        var index = Grid.Items.IndexOf(row);
        if (index < 0)
        {
            return;
        }

        // ВЫДЕЛЕНИЕ СИНЕЕ ТОЛЬКО С ФОКУСОМ (замечено пользователем, 18.09.2026: строка из
        // «Посмотреть цену» была серой). Фокус ставим в ПЕРВЫЙ ВИДИМЫЙ столбец — нулевой бывает
        // скрыт (значок «Рз» при выключенном резервировании), и фокус в скрытую ячейку не шёл.
        // Отобрали фокус позже (дерево меню доводит свой переход) — ставим ещё раз, когда окно улеглось.
        var column = Grid.Columns
            .Where(c => c.Visibility == Visibility.Visible)
            .OrderBy(c => c.DisplayIndex)
            .FirstOrDefault();
        var columnIndex = column is null ? 0 : Grid.Columns.IndexOf(column);

        PickerNavigation.FocusCell(Grid, index, columnIndex);
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!Grid.IsKeyboardFocusWithin && Grid.IsVisible && Grid.Items.IndexOf(row) is var again and >= 0)
            {
                PickerNavigation.FocusCell(Grid, again, columnIndex);
            }
        }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    /// <summary>Строки, помещённые в нижнюю таблицу «выбор».</summary>
    public IReadOnlyList<System.Data.DataRowView> ChosenRows() => _chosen.Rows();

    /// <summary>
    /// Отобранные строки: нижняя таблица «выбор», а если она пуста — выделение в
    /// верхней. Положить объекты вниз и нажать кнопку либо выделить и нажать —
    /// равноправные способы отбора.
    /// </summary>
    /// <summary>
    /// Что берётся при нажатии «Выбрать»: содержимое нижней таблицы, а если она пуста —
    /// строка под курсором, НО ТОЛЬКО ЕСЛИ её выделил пользователь.
    ///
    /// Оговорка важна: при переходе в режим формы строка выделяется программно, и без
    /// проверки в добавление попадал объект, которого пользователь не выбирал.
    /// </summary>
    public IReadOnlyList<System.Data.DataRowView> ChosenOrSelectedRows()
    {
        var chosen = _chosen.Rows();
        if (chosen.Count > 0)
        {
            return chosen;
        }

        // Признак живёт в модели: он сбрасывается и при смене режима, и при
        // перечитывании — там выделение ставится программой и на экране не видно.
        return DataContext is ReferenceTableViewModel { SelectionMadeByUser: true }
            ? Grid.SelectedItems.OfType<DataRowView>().ToList()
            : new List<DataRowView>();
    }

    /// <summary>
    /// Клавиши, которыми ДВИГАЮТ выделение. Прочие (набор в поиске, переключение режима)
    /// выделением не считаются — иначе «Выбрать» отправит запись, которую пользователь не
    /// выбирал.
    /// </summary>
    private void OnGridUserInput(object sender, System.Windows.Input.KeyEventArgs e)
    {
        var moves = e.Key is System.Windows.Input.Key.Up or System.Windows.Input.Key.Down
            or System.Windows.Input.Key.Home or System.Windows.Input.Key.End
            or System.Windows.Input.Key.PageUp or System.Windows.Input.Key.PageDown
            or System.Windows.Input.Key.Space;

        if (moves && DataContext is ReferenceTableViewModel vm)
        {
            vm.SelectionMadeByUser = true;
        }
    }

    /// <summary>
    /// Забыть, что выделение делал пользователь. Вызывается, когда окно выбора отработало
    /// (вернулись из формы добавления — хоть по «Назад», хоть после записи): выделение на
    /// экране уже не то, что человек видел, а «Выбрать» иначе отправит его снова.
    /// </summary>
    public void ResetUserSelection()
    {
        if (DataContext is ReferenceTableViewModel vm)
        {
            vm.SelectionMadeByUser = false;
        }
    }

    /// <summary>Убрать из выбора всё разом — кнопка с корзиной.</summary>
    private void OnClearChosen(object sender, RoutedEventArgs e)
    {
        _chosen.Clear();
        UpdateChosenCount();
    }

    /// <summary>Очистить выбор (после успешного добавления).</summary>
    public void ClearChosen()
    {
        _chosen.Clear();

        // Отбор мог быть сделан выделением — снимаем и его, иначе кнопка повторит
        // добавление тех же объектов.
        Grid.UnselectAll();
        UpdateChosenCount();

        // В режиме ФОРМЫ снятие выделения обнуляет текущую запись (SelectedItem→SelectedRow),
        // и форма после добавления оставалась ПУСТОЙ (позиция «0 / N»). Таблица к этому
        // моменту уже перечитана — показываем первую запись снова, чтобы форма
        // перерисовалась. Выбором пользователя это не считается (SelectionMadeByUser уже
        // сброшен), поэтому повторного добавления не будет.
        if (DataContext is ReferenceTableViewModel { IsFormMode: true } vm &&
            vm.View is { Count: > 0 } view)
        {
            vm.SelectedRow = view[0];
        }
    }

    private void OnSave(object sender, RoutedEventArgs e) => CurrentObjectsView.SaveReport(DataContext);

    /// <summary>
    /// Первый текстовый (нечисловой) столбец растягиваем на «*», чтобы таблица
    /// занимала всю ширину окна (общее правило отображения).
    /// </summary>
    private void OnColumnsGenerated(object? sender, EventArgs e)
    {
        if (sender is not DataGrid grid || grid.ItemsSource is not DataView dv || dv.Table is null)
        {
            return;
        }

        InsertLeadingColumns(grid);

        // Раскладка столбцов — общая для всех таблиц (растягивающийся первый текстовый,
        // прочие по содержимому). В справочнике её не было вовсе: столбцы оставались
        // такими, какими их построила таблица, и ширина не менялась.
        GridColumns.Apply(grid, dv);

        // Восстановить/запоминать ширину столбцов между сеансами.
        GridStatePersistence.Track(grid, (DataContext as NavItemViewModel)?.Title);

        // В режиме выбора — пересоздать нижнюю таблицу «выбор» по схеме верхней.
        if (IsPickerMode)
        {
            var idColumn = (DataContext as ReferenceTableViewModel)?.IdColumn ?? "ID";
            ChosenGrid.ItemsSource = _chosen.Bind(dv.Table, idColumn);
            UpdateChosenCount();
        }
    }

    /// <summary>
    /// СТОЛБЦЫ-ЗНАЧКИ ПЕРЕД ПОЛЯМИ СПРАВОЧНИКА: свойства названия (Фт, Сч, Вщ) у справочника
    /// объектов, значок «Тип» у прочих. Ставятся ОБЕИМ таблицам окна выбора — верхней и нижней
    /// («выбор»): прежде нижняя их не получала, и её столбцы стояли не под столбцами верхней
    /// (замечено пользователем в «Добавить»).
    /// </summary>
    private void InsertLeadingColumns(DataGrid grid)
    {
        // СПРАВОЧНИК ОБЪЕКТОВ (и окно «Добавить») — ТРИ СТОЛБЦА СВОЙСТВ вместо одного
        // украшения. «Тип», «Сч» и «Вщ» определяются для НАЗВАНИЯ (правило единства
        // одноимённых объектов), значит, им место там, где название и заводится. Свойства
        // считаются ПО ВСЕМ объектам названия, включая выбывшие: объект, добавленный и тут же
        // израсходованный сборкой, из текущих исчезает, но название своих свойств не теряет.
        // У названия, под которым объектов не заводили, во всех трёх столбцах знак вопроса.
        if (DataContext is ObjectsRefViewModel)
        {
            InsertCatalogTraitColumns(grid);
        }

        // Первым столбцом — значок «Тип» (для вида и единообразия справочников).
        // «Субъекты» — субъект; допсправочник — три точки.
        var typeIconKey = DataContext switch
        {
            SubjectsViewModel => "SubjectTypeIcon",
            // Допсправочник (открывается не с корня) — прерывистая линия в каждой строке.
            ReferenceTableViewModel { IsExtraReference: true } => "DopCatalogLineIcon",
            _ => null
        };

        // Своя картинка окна перевешивает общий выбор: «Архив цен» — тот же допсправочник,
        // но три точки в нём ни о чём не говорят, у него свой значок (ценник).
        if ((DataContext as ReferenceTableViewModel)?.TypeIconKey is { Length: > 0 } ownKey)
        {
            typeIconKey = ownKey;
        }

        if (typeIconKey is not null
            && grid.Columns.All(c => Lang.Ru(c.Header as string) != "Тип")
            && TryFindResource(typeIconKey) is DataTemplate icon)
        {
            grid.Columns.Insert(0, new DataGridTemplateColumn
            {
                Header = Lang.T("Тип"),
                CellTemplate = icon,
                IsReadOnly = true,
                MinWidth = 34,
                Width = DataGridLength.Auto
            });
        }
    }

    /// <summary>
    /// Нижняя таблица «выбор»: те же столбцы, что у верхней, и ширины — ВСЛЕД за верхней (по
    /// образцу первых окон операций, см. CurrentObjectsView.SyncChosenWidths). Персистентность
    /// ей не нужна: её ширины и есть ширины верхней.
    /// </summary>
    private void OnChosenColumnsGenerated(object? sender, EventArgs e)
    {
        if (sender is not DataGrid grid || grid.ItemsSource is not DataView dv || dv.Table is null)
        {
            return;
        }

        InsertLeadingColumns(grid);
        GridColumns.Apply(grid, dv);
        SyncChosenWidths();
    }

    /// <summary>
    /// СИНХРОНИЗАЦИЯ ШИРИН НИЖНЕЙ ТАБЛИЦЫ С ВЕРХНЕЙ (решение пользователя, 16.09.2026; тест № 44).
    /// Тот же приём, что в первых окнах операций (CurrentObjectsView.SyncChosenWidths): следим за
    /// НАБРАННОЙ шириной (ActualWidth) столбца верхней таблицы и ставим её нижнему числом — у
    /// значковых столбцов ширина «по содержимому», и привязка к Width передала бы вниз слово
    /// «Auto», а не ширину. Сама нижняя таблица ширин не правит: они следуют за верхней.
    ///
    /// Столбцы сопоставляются ПО ЗАГОЛОВКУ: наборы у таблиц одни (нижняя строится по схеме
    /// верхней), но так связь не зависит от того, в каком порядке столбцы вставлены.
    /// </summary>
    private void SyncChosenWidths()
    {
        foreach (var release in _chosenWidthRelease)
        {
            release();
        }

        _chosenWidthRelease.Clear();

        if (ChosenGrid is null || Grid is null)
        {
            return;
        }

        // Запрет правки ширины — здесь, а не в разметке: GridColumns.Apply его включает.
        ChosenGrid.CanUserResizeColumns = false;

        var actual = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(
            DataGridColumn.ActualWidthProperty, typeof(DataGridColumn));

        foreach (var lower in ChosenGrid.Columns)
        {
            var upper = Grid.Columns.FirstOrDefault(c => Equals(c.Header, lower.Header));
            if (upper is null)
            {
                continue;
            }

            lower.CanUserResize = false;

            void Copy(object? s, EventArgs a)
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
    private readonly List<Action> _chosenWidthRelease = new();

    /// <summary>Скопировать выделенные строки верхней таблицы в нижнюю («выбор»).</summary>
    private void OnAddToChosen(object sender, RoutedEventArgs e)
    {
        _chosen.Add(Grid.SelectedItems.OfType<DataRowView>());
        UpdateChosenCount();
    }

    /// <summary>Убрать выделенные строки из нижней таблицы («выбор»).</summary>
    private void OnRemoveFromChosen(object sender, RoutedEventArgs e)
    {
        _chosen.Remove(ChosenGrid.SelectedItems.OfType<DataRowView>());
        UpdateChosenCount();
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

    // Счётчик выбранных убран из интерфейса; метод оставлен пустым, чтобы не трогать все вызовы.
    private void UpdateChosenCount()
    {
    }

    // ==================== Перетаскивание строк в «выбор» ====================

    private System.Windows.Point _dragStart;
    private bool _isDragging;

    /// <summary>
    /// Нажатие началось на ЯЧЕЙКЕ строки, а не на заголовке/границе столбца. Только тогда
    /// движение мышью тащит строку. Иначе изменение ширины столбца перехватывалось как
    /// перенос строки — курсор-запрет, столбец не тянулся.
    /// </summary>
    private bool _topDragFromCell;
    private bool _chosenDragFromCell;

    /// <summary>Строка, нажатие на которой задержали, чтобы не сбить выделение.</summary>
    private DataRowView? _pendingSelect;

    /// <summary>
    /// Нажатие на СТРОКУ, УЖЕ ВХОДЯЩУЮ в выделение, таблица сбрасывает выделение до
    /// одной строки — из-за этого в нижнее окно перетаскивался только один объект.
    /// Такое нажатие задерживаем и запоминаем: не потащили — выделим на отпускании, как
    /// сделала бы сама таблица; потащили — выделение осталось целым.
    ///
    /// То же решение, что в списках объектов; здесь его недоставало.
    /// </summary>
    private void OnTopGridMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
        _pendingSelect = null;

        _topDragFromCell = VisualTreeSearch.FindParent<DataGridCell>(e.OriginalSource as DependencyObject) is not null;

        // Отметку ставим ТОЛЬКО при попадании В СТРОКУ. Прежде она ставилась на любое
        // нажатие в таблице — по пустому месту, по заголовку, по полосе прокрутки, — и
        // «Выбрать» снова отправляло записи, которых пользователь не выделял.
        if (VisualTreeSearch.FindParent<DataGridRow>(e.OriginalSource as DependencyObject) is not null
            && DataContext is ReferenceTableViewModel clicked)
        {
            clicked.SelectionMadeByUser = true;
        }

        // Ctrl и Shift — обычные приёмы работы с выделением, вмешиваться нельзя.
        if ((System.Windows.Input.Keyboard.Modifiers &
             (System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift)) != 0)
        {
            return;
        }

        var cell = VisualTreeSearch.FindParent<DataGridCell>(e.OriginalSource as DependencyObject);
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

    /// <summary>Кнопка отпущена без переноса — выделяем строку, как сделала бы таблица.</summary>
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

    /// <summary>
    /// ОТКУДА МОЖНО ТАЩИТЬ. Из окна выбора («Добавить» и операции, IsPickerMode) — всегда: там
    /// перетаскивание и заведено. Кроме того — из КОРНЕВОЙ ТАБЛИЦЫ «Справочника объектов»
    /// (<see cref="ObjectsRefViewModel"/>) в «Настройке»: таблица там та же самая, и странно
    /// было бы, что из одного окна объект тащится, а из другого — нет. Прочие справочники
    /// (субъектов, фаз, операций) и допсправочники не тащатся: их строки — не объекты.
    ///
    /// Верхняя таблица только для просмотра (IsReadOnly), поэтому перетаскивание ничего в ней
    /// не перебивает. В режиме ФОРМЫ вне выбора значения правятся, и там перетаскивание не
    /// включается: оно мешало бы выделять текст в ячейке.
    /// </summary>
    private bool CanDragRows => IsPickerMode || DataContext is ObjectsRefViewModel;

    /// <summary>Перенос строк – тот же, что у перетаскивания; пусто – null (меню не показывается).</summary>
    private static IDataObject? RowsData(List<DataRowView> rows)
        => rows.Count == 0 ? null : new DataObject(ChosenTableController.DragFormat, rows);

    private void OnTopGridMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_isDragging || !_topDragFromCell || !CanDragRows ||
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

        var rows = Grid.SelectedItems.OfType<DataRowView>().ToList();
        if (rows.Count == 0)
        {
            return;
        }

        _isDragging = true;
        try
        {
            var data = new DataObject(ChosenTableController.DragFormat, rows);
            DragDrop.DoDragDrop(Grid, data, DragDropEffects.Copy);
        }
        finally
        {
            _isDragging = false;
        }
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
            _chosen.Add(rows);
            UpdateChosenCount();
        }
    }

    // Обратное перетаскивание: из нижней таблицы обратно в верхнюю — то же, что убрать.
    private void OnChosenGridMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
        _chosenDragFromCell = VisualTreeSearch.FindParent<DataGridCell>(e.OriginalSource as DependencyObject) is not null;
    }

    private void OnChosenGridMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_isDragging || !_chosenDragFromCell || e.LeftButton != System.Windows.Input.MouseButtonState.Pressed)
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

        _isDragging = true;
        try
        {
            var data = new DataObject(ChosenTableController.DragRemoveFormat, rows);
            DragDrop.DoDragDrop(ChosenGrid, data, DragDropEffects.Move);
        }
        finally
        {
            _isDragging = false;
        }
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
    /// Вставить в «Справочник объектов» три ведущих столбца свойств названия: «Тип», «Сч»,
    /// «Вщ». Значения лежат в служебных столбцах таблицы («__Тип», «__Сч», «__Вщ»; рядом
    /// с ними и «__Жив» — не показывается, нужен отбору окна «Добавить»), которые
    /// заполняет <see cref="ObjectsRefViewModel"/>; сами служебные столбцы сетка не
    /// показывает (их гасит OnAutoGeneratingColumn по двойному подчёркиванию).
    /// Порядок — тот же, что в таблицах объектов: Тип, Сч, Вщ, затем название.
    /// </summary>
    private void InsertCatalogTraitColumns(DataGrid grid)
    {
        var traits = new (string Header, string Key, string Tip)[]
        {
            ("Фт", "CatalogTypeIconCell", "Формат: штучный, весовой, денежный"),
            ("Сч", "CatalogCompositeIconCell", "Составные части: элементарный, составной"),
            ("Вщ", "CatalogComplexIconCell", "Вещественный состав: простой, сложный"),
        };

        // В СПИСКЕ — ТОЛЬКО ЗНАЧКИ (замечание пользователя, 11.09.2026). Неизвестное свойство задаётся
        // выпадающим словарём в форме записи и в окне добавления/правки записи (ObjectsRefViewModel).
        var at = 0;
        foreach (var t in traits)
        {
            if (grid.Columns.Any(c => Lang.Ru(c.Header as string) == t.Header)
                || TryFindResource(t.Key) is not DataTemplate icon)
            {
                continue;
            }

            grid.Columns.Insert(at++, new DataGridTemplateColumn
            {
                Header = Lang.T(t.Header),
                CellTemplate = icon,
                IsReadOnly = true,
                MinWidth = 30,
                Width = DataGridLength.Auto,
                CanUserSort = false
            });
        }
    }

    /// <summary>Скрываем столбец ID; остальным ширина по содержимому и заголовку.</summary>
    private void OnAutoGeneratingColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
    {
        if (DataContext is ReferenceTableViewModel vm &&
            string.Equals(e.PropertyName, vm.IdColumn, StringComparison.OrdinalIgnoreCase))
        {
            e.Cancel = true;
            return;
        }

        // СТОЛБЦЫ, КОТОРЫХ ПОЛЬЗОВАТЕЛЬ НЕ ВИДИТ, — не показываем. Это, во-первых, служебные
        // столбцы окна («__…»): признаки для значков и подсветки (напр. «__ЭтоВы» у первого
        // субъекта), а не поля справочника. Во-вторых — настоящие столбцы базы, у которых есть
        // ДРУГОЙ способ показа: таков «Свой» у субъектов, его показывают ярлыки. Оба случая
        // спрашиваем у модели одним вопросом (IsHiddenColumn), чтобы список не разъезжался с
        // формой и с окном записи, которые спрашивают её же.
        if (DataContext is ReferenceTableViewModel hider && hider.IsHiddenColumn(e.PropertyName))
        {
            e.Cancel = true;
            return;
        }

        // В окне ВЫБОРА (операция «Добавить») служебные «Цена» и коэффициенты перевода не
        // показываются: операция ими не распоряжается. Гасим столбец и в верхней таблице, и в
        // нижней («выбор») — обе строят столбцы этим же обработчиком.
        if (IsPickerMode && DataContext is ObjectsRefViewModel
            && AL.Data.PriceCatalog.IsService(e.PropertyName))
        {
            e.Cancel = true;
            return;
        }

        // ЗАГОЛОВОК СТОЛБЦА — ИМЯ ПОЛЯ: встроенные поля Системы переводим, заведённые
        // пользователем оставляем как есть (см. Lang.Field). В ДЕРЕВЕ СТРУКТУРЫ те же имена
        // не переводятся вовсе: там они не надписи, а данные, которые пользователь правит.
        e.Column.Header = Lang.Field(e.PropertyName);

        // Ширина = максимум из ширины заголовка и содержимого ячеек.
        e.Column.Width = DataGridLength.Auto;
        e.Column.MinWidth = 60;

        // ЛОГИЧЕСКИЙ СТОЛБЕЦ — ГАЛОЧКА БЕЗ ОБВОДКИ (решение пользователя). Разметка строит по
        // такому столбцу флажок — квадратик с обводкой; в таблице только для просмотра («Свои»
        // у субъектов) обводка лишняя: правит её нельзя, а пустые квадратики стоя́т в каждой
        // строке и зря притягивают взгляд. Заменяем столбец текстовым: есть признак – галочка,
        // нет – пусто (см. TrueToTickConverter).
        if (e.Column is DataGridCheckBoxColumn)
        {
            var centred = new Style(typeof(TextBlock));
            centred.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Center));
            centred.Setters.Add(new Setter(TextBlock.FontSizeProperty, 15d));

            e.Column = new DataGridTextColumn
            {
                Header = e.Column.Header,
                Width = DataGridLength.Auto,
                MinWidth = 60,
                // Путь сортировки задаём явно: у привязки с преобразователем он не выводится
                // сам, и щелчок по заголовку валил показ (та же беда была в выборе субъекта).
                SortMemberPath = e.PropertyName,
                Binding = new System.Windows.Data.Binding(e.PropertyName)
                {
                    Converter = new TrueToTickConverter()
                },
                ElementStyle = centred
            };

            return;
        }

        // Типизированные столбцы служебных справочников («Цены»): дату-время и деньги
        // показываем в том же виде, что и во всей программе, а не как их выводит база.
        if (e.Column is DataGridTextColumn typed && typed.Binding is System.Windows.Data.Binding tb)
        {
            if (e.PropertyType == typeof(DateTime) || e.PropertyType == typeof(DateTime?))
            {
                tb.StringFormat = AL.Services.AppClock.Format;
                // Культуру задаём явно: иначе привязка форматирует по своей (en-US), и таблица
                // расходится с формой, которая показывает то же значение по текущей культуре.
                tb.ConverterCulture = System.Globalization.CultureInfo.CurrentCulture;
            }
            // КОЭФФИЦИЕНТЫ ПЕРЕВОДА — ТОЖЕ ЧИСЛА, И ТОЖЕ ПО ПРАВОМУ КРАЮ (решение
            // пользователя): разряды под разрядами, как у денег и как во всех числовых
            // столбцах Системы. Дробные столбцы в справочниках — только они.
            else if (e.PropertyType == typeof(double) || e.PropertyType == typeof(double?))
            {
                tb.StringFormat = "0.####";
                tb.ConverterCulture = System.Globalization.CultureInfo.CurrentCulture;

                var factor = new Style(typeof(TextBlock));
                factor.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
                factor.Setters.Add(new Setter(TextBlock.PaddingProperty, new Thickness(8, 0, 8, 0)));
                typed.ElementStyle = factor;

                // НЕВОЗМОЖНЫЙ КОЭФФИЦИЕНТ – КРЕСТИК (решение пользователя, 25.09.2026): у штучного
                // «М→К», у весового «К→М» не бывает, и пустая ячейка выглядела бы как «не задан».
                // Вторая привязка – к измерителю названия, чтобы ячейка менялась вместе с ним.
                if (DataContext is ObjectsRefViewModel or PriceArchiveViewModel && AL.Data.PriceCatalog.IsFactor(e.PropertyName))
                {
                    var cell = new System.Windows.Data.MultiBinding
                    {
                        Converter = new FactorCellConverter(),
                        ConverterParameter = e.PropertyName
                    };
                    cell.Bindings.Add(new System.Windows.Data.Binding { Path = tb.Path });
                    cell.Bindings.Add(new System.Windows.Data.Binding(ObjectsRefViewModel.TraitType));
                    typed.Binding = cell;
                    typed.SortMemberPath = e.PropertyName;
                }
            }
            else if (e.PropertyType == typeof(decimal) || e.PropertyType == typeof(decimal?))
            {
                tb.StringFormat = "0.00";
                tb.ConverterCulture = System.Globalization.CultureInfo.CurrentCulture;

                // ДЕНЬГИ — ПО ПРАВОМУ КРАЮ, как все числа в программе: так разряды стоят под
                // разрядами и суммы читаются столбиком. Касается «Цены» справочника объектов и
                // «Цены» архива — других денежных столбцов в справочниках нет.
                // Своего цвета текста стиль НЕ задаёт — и не должен: тогда белый цвет
                // выделенной строки наследуется сам (SelectedText нужен только там, где
                // цвет задан своим сеттером и перекрывает наследование).
                var money = new Style(typeof(TextBlock));
                money.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
                money.Setters.Add(new Setter(TextBlock.PaddingProperty, new Thickness(8, 0, 8, 0)));
                typed.ElementStyle = money;
            }
        }

        // Заголовки столбцов-свойств: служебные («Название»/«Имя») отличаем от пользовательских
        // подсказкой (у прочих столбцов справочника подсказок по свойствам не было).
        var headerStyle = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader),
            (Style)FindResource("GridHeader"));
        // Служебные столбцы: ключ записи, «Цена» справочника объектов и «Момент регистрации»
        // журнала цен — их пользователь не заводил и в дереве структуры они заперты.
        //
        // У «Цены» подсказка своя: В КАКОЙ ВАЛЮТЕ записано число, по самому числу не увидеть,
        // а вся Система держится на том, что цены выражены в ОСНОВНОЙ валюте (в ней же ведётся
        // и архив, и через неё пересчитывается отчёт в любую другую).
        headerStyle.Setters.Add(new Setter(FrameworkElement.ToolTipProperty,
            string.Equals(e.PropertyName, AL.Data.PriceCatalog.Price, StringComparison.OrdinalIgnoreCase)
                ? "Служебное свойство: цена в основной валюте"
                : string.Equals(e.PropertyName, AL.Data.PriceCatalog.ToMass, StringComparison.OrdinalIgnoreCase)
                    ? "Служебное свойство: масса = собственный измеритель объекта × коэффициент"
                    : string.Equals(e.PropertyName, AL.Data.PriceCatalog.ToQty, StringComparison.OrdinalIgnoreCase)
                        ? "Служебное свойство: количество = собственный измеритель объекта × коэффициент"
                : e.PropertyName is "Название" or "Имя"
                    || string.Equals(e.PropertyName, AL.Data.PriceCatalog.Moment, StringComparison.OrdinalIgnoreCase)
                    ? "Служебное свойство"
                    : "Свойство: задано пользователем"));
        e.Column.HeaderStyle = headerStyle;
    }

    /// <summary>
    /// Изменить выделенную запись во встроенной форме (кнопка на панели). Правка прямо
    /// в ячейках остаётся — это второй способ, для тех, кому удобнее форма.
    /// </summary>
    private void OnEditRecord(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ReferenceTableViewModel vm)
        {
            return;
        }

        // РЕЖИМ ФОРМЫ (обычный справочник): карандаш открывает правку значения ТЕКУЩЕГО поля
        // прямо в форме — браузер + карандаш, как в «Умолчаниях». Правка не «висит» изначально:
        // сперва просмотр (синяя строка), затем правка по кнопке. В режиме ВЫБОРА форма только
        // для чтения — там карандаша нет (кнопки правки скрыты).
        if (vm.IsFormMode && !IsPickerMode && FormGrid.Columns.Count > 0)
        {
            var item = FormGrid.SelectedItem as FieldEntry
                       ?? FormGrid.Items.OfType<FieldEntry>().FirstOrDefault();
            if (item is null)
            {
                return;
            }

            FormGrid.SelectedItem = item;
            // Значение — последний столбец («Значение»).
            FormGrid.CurrentCell = new DataGridCellInfo(item, FormGrid.Columns[FormGrid.Columns.Count - 1]);
            FormGrid.Focus();
            FormGrid.BeginEdit();
            return;
        }

        // Изменять можно НЕСКОЛЬКО записей сразу — как и добавлять. Берём все выделенные
        // строки; если явного выделения нет, берём текущую.
        var rows = Grid.SelectedItems.OfType<DataRowView>().ToList();
        if (rows.Count == 0 && (Grid.SelectedItem as DataRowView ?? vm.SelectedRow) is { } single)
        {
            rows.Add(single);
        }

        if (rows.Count == 0)
        {
            vm.Dialogs.ShowMessage("Выберите запись.");
            return;
        }

        // Защищённые записи (например, «Я сам») в правку не берём. Если среди выбранных
        // есть такая, а других нет — показываем причину; иначе просто её пропускаем.
        var editable = new List<DataRowView>();
        string? firstBlock = null;
        foreach (var r in rows)
        {
            var reason = vm.GetEditBlockReason(r);
            if (reason is null)
            {
                editable.Add(r);
            }
            else
            {
                firstBlock ??= reason;
            }
        }

        if (editable.Count == 0)
        {
            vm.Dialogs.ShowMessage(firstBlock ?? "Выберите запись.");
            return;
        }

        var records = editable
            .Select((r, i) => new ObjectTab(vm.BuildFields(r), r, $"Запись № {i + 1}"))
            .Where(t => t.Fields.Count > 0)
            .ToList();

        if (records.Count == 0)
        {
            return;
        }

        var panel = new TabbedAddPanel(
            vm.Shell,
            vm.Dialogs,
            vm.EditTitle,
            records,
            () => vm.BuildFields(null),
            vm.UniqueColumn,
            operationFields: null,
            // Каждую запись сохраняем в её исходную строку. На первой же ошибке —
            // останавливаемся, панель остаётся открытой на проблемной записи.
            commit: (data, _) =>
            {
                foreach (var rec in data)
                {
                    if (!vm.SaveRecord(rec.Source, rec.Fields))
                    {
                        return false;
                    }
                }

                return true;
            },
            singleRecord: false,          // правок несколько — нужна навигация по записям
            fieldColumnHeader: "Свойства",
            okText: "Сохранить",
            hideTabs: true,               // без ярлыков «Было»/«Станет»
            allowRecordAddRemove: false,  // без «+»/«корзины» — набор задан выбором
            helpTopic: "Редактирование таблиц справочников",
            confirmDiscard: true);        // спрашивать при выходе без сохранения


        // ЗНАЧОК «ИЕРАРХИЯ» — уход в дерево связанных таблиц прямо из окна записи. Показывается
        // только там, где дерево есть; несохранённые правки панель отработает сама, как по «Назад».
        if (vm.HasTree)
        {
            panel.GoToTree = vm.OpenTree;
        }

        vm.Shell.ShowModal(panel);

        // ОТЛОЖЕННЫЙ ПЕРЕХОД В ДЕРЕВО — только теперь, когда окно уже развернулось: открыть
        // его изнутри закрывающегося окна значило бы показать дерево поверх модального окна
        // (заблокированное меню, нет заголовка, отбирается фокус ввода).
        panel.RunPendingNavigation();
    }

    /// <summary>
    /// Enter по строке — то же, что двойной щелчок: в справочнике субъектов назначает
    /// текущего субъекта, в режиме выбора копирует строку в «выбор».
    /// </summary>
    private void OnGridKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter)
        {
            return;
        }

        // В режиме правки ячейки Enter фиксирует значение — не перехватываем.
        if (e.OriginalSource is System.Windows.Controls.TextBox)
        {
            return;
        }

        e.Handled = true;
        OnRowDoubleClick(sender, e);
    }

    /// <summary>
    /// Защищённую запись («Я сам») в правку не пускаем вовсе — молча. Раньше правка
    /// начиналась, и при её завершении выскакивало сообщение о запрете, хотя двойной
    /// щелчок по этой строке означает совсем другое: назначить текущего субъекта.
    /// </summary>
    private void OnBeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        if (DataContext is ReferenceTableViewModel vm &&
            e.Row?.Item is DataRowView row &&
            vm.GetEditBlockReason(row) is not null)
        {
            e.Cancel = true;
        }
    }

    /// <summary>То же для режима формы: текущая запись защищена — правка не начинается.</summary>
    private void OnFormBeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        if (DataContext is ReferenceTableViewModel vm &&
            vm.GetEditBlockReason(vm.SelectedRow) is not null)
        {
            e.Cancel = true;
        }
    }

    /// <summary>
    /// Навигация по записям (кнопки «первая/предыдущая/…»): вернуть фокус в таблицу, чтобы
    /// текущая строка подсветилась (в неактивной таблице выделение не видно), и считать её
    /// ВЫБРАННОЙ пользователем — тогда «Выбрать» отправит именно её.
    /// </summary>
    private void OnNavClick(object sender, RoutedEventArgs e)
    {
        // Команда навигации уже сменила SelectedRow; действуем отложенно, после неё.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (DataContext is not ReferenceTableViewModel vm || vm.SelectedRow is not { } row)
            {
                return;
            }

            vm.SelectionMadeByUser = true;
            if (Grid.Visibility == Visibility.Visible)
            {
                Grid.ScrollIntoView(row);
                Grid.Focus();
            }
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>Двойной щелчок в форме — то же, что по строке таблицы: перейти дальше.</summary>
    private void OnFormRowDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!IsPickerMode)
        {
            return;
        }

        if (DataContext is ReferenceTableViewModel vm)
        {
            vm.SelectionMadeByUser = true;
        }

        OnRowDoubleClick(sender, e);
    }

    /// <summary>
    /// Клавиши в форме (режим выбора). Единый механизм (<see cref="PickerNavigation"/>):
    /// — ↑/↓ ходят ПО ФОРМЕ (между полями записи) — это делает сама таблица, мы не мешаем;
    /// — ←/→ ЛИСТАЮТ ЗАПИСИ: в форме показана одна запись;
    /// — Enter — как двойной щелчок (положить запись в выбор).
    /// В правке ячейки клавиши не перехватываем.
    /// </summary>
    private void OnFormKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!IsPickerMode || e.OriginalSource is System.Windows.Controls.TextBox ||
            DataContext is not ReferenceTableViewModel vm)
        {
            return;
        }

        if (PickerNavigation.TryRecordArrows(e, vm.PrevRecordCommand, vm.NextRecordCommand))
        {
            vm.SelectionMadeByUser = true;
            // Запись сменилась — форма перестроилась; вернуть фокус в ячейку, чтобы стрелки
            // продолжали работать без щелчка мышью.
            PickerNavigation.FocusCurrentCell(FormGrid, selectFirstIfNone: true);
            return;
        }

        if (e.Key == System.Windows.Input.Key.Enter)
        {
            vm.SelectionMadeByUser = true;
            e.Handled = true;
            OnRowDoubleClick(sender, e);
        }
    }

    /// <summary>
    /// Переключились в режим формы (или обратно на неё): фокус переходит на кнопку
    /// переключателя, и стрелки/Enter не работают, пока не встанешь мышью. Ставим фокус в
    /// ячейку формы сами — сразу можно листать с клавиатуры.
    /// </summary>
    private void OnFormVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsPickerMode && FormGrid.IsVisible)
        {
            PickerNavigation.FocusCurrentCell(FormGrid, selectFirstIfNone: true);
        }
    }

    /// <summary>Вернувшись в таблицу переключателем, дать фокус ЯЧЕЙКЕ текущей строки —
    /// тогда выделение снова активное (синее), а не серое, и стрелки сразу ходят по записям.
    /// При старте выделения нет — его не навязываем.</summary>
    private void OnTableVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsPickerMode && Grid.IsVisible)
        {
            PickerNavigation.FocusCurrentCell(Grid, selectFirstIfNone: false);
        }
    }

    /// <summary>Форма: запомнить начало возможного перетаскивания текущего объекта.</summary>
    private void OnFormGridMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
        if (IsPickerMode && DataContext is ReferenceTableViewModel { SelectedRow: not null } vm)
        {
            vm.SelectionMadeByUser = true;
        }
    }

    /// <summary>
    /// Форма: перетащить ТЕКУЩИЙ объект (в форме показан один) в нижнюю таблицу выбора или на
    /// пункт меню — тем же приёмом и форматом, что из таблицы.
    /// </summary>
    private void OnFormGridMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_isDragging || !IsPickerMode ||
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

        if (DataContext is not ReferenceTableViewModel vm || vm.SelectedRow is not { } row)
        {
            return;
        }

        _isDragging = true;
        try
        {
            var data = new DataObject(ChosenTableController.DragFormat,
                new System.Collections.Generic.List<DataRowView> { row });
            DragDrop.DoDragDrop(FormGrid, data, DragDropEffects.Copy);
        }
        finally
        {
            _isDragging = false;
        }
    }

    /// <summary>Кнопка «сделать текущим субъектом» (только в справочнике субъектов).</summary>
    private void OnSetCurrentSubject(object sender, RoutedEventArgs e)
    {
        if (DataContext is not SubjectsViewModel subjects)
        {
            return;
        }

        if (Grid.SelectedItem is DataRowView row)
        {
            subjects.SelectedRow = row;
        }

        if (subjects.SelectedRow is null)
        {
            subjects.Dialogs.ShowMessage("Выберите субъекта.");
            return;
        }

        subjects.SetAsCurrentSubject();
    }


    /// <summary>Удалить выбранные записи (одну или несколько).</summary>
    private void OnDeleteRecords(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ReferenceTableViewModel vm)
        {
            return;
        }

        var rows = Grid.SelectedItems.OfType<DataRowView>().ToList();
        if (rows.Count == 0)
        {
            return;
        }

        vm.DeleteRows(rows);
    }

    /// <summary>Прокрутить таблицу к выбранной строке (в т.ч. при навигации по записям).</summary>
    private void OnGridSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Grid.SelectedItem is not null)
        {
            Grid.ScrollIntoView(Grid.SelectedItem);
        }
    }

    /// <summary>Добавить записи через встроенную форму с ярлыками (несколько за раз).</summary>
    private void OnAddRecord(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ReferenceTableViewModel vm)
        {
            return;
        }

        var initial = vm.BuildFields(null);
        if (initial.Count == 0)
        {
            return;
        }

        var tabs = new List<ObjectTab> { new(initial, null, "Запись № 1") };

        var panel = new TabbedAddPanel(
            vm.Shell,
            vm.Dialogs,
            vm.AddTitle,
            tabs,
            () => vm.BuildFields(null),
            vm.UniqueColumn,
            operationFields: null,
            commit: (data, _) => vm.SaveRecords(data.Select(d => d.Fields).ToList()),
            hideTabs: true,
            fieldColumnHeader: "Свойства",
            okText: "Сохранить",
            helpTopic: "Редактирование таблиц справочников",
            confirmDiscard: true);


        // ЗНАЧОК «ИЕРАРХИЯ» — уход в дерево связанных таблиц прямо из окна записи. Показывается
        // только там, где дерево есть; несохранённые правки панель отработает сама, как по «Назад».
        if (vm.HasTree)
        {
            panel.GoToTree = vm.OpenTree;
        }

        vm.Shell.ShowModal(panel);

        // ОТЛОЖЕННЫЙ ПЕРЕХОД В ДЕРЕВО — только теперь, когда окно уже развернулось: открыть
        // его изнутри закрывающегося окна значило бы показать дерево поверх модального окна
        // (заблокированное меню, нет заголовка, отбирается фокус ввода).
        panel.RunPendingNavigation();
    }

    /// <summary>
    /// Двойной клик по строке. В режиме выбора — копирует строку в «выбор». В справочнике
    /// субъектов — устанавливает текущего субъекта. В остальных справочниках правка
    /// выполняется прямо в ячейках таблицы (отдельное окно не открывается).
    /// </summary>
    /// <summary>
    /// Просьба перейти к следующему окну. СЕЙЧАС не используется: двойной щелчок и Enter
    /// лишь кладут записи в нижнюю таблицу выбора (см. ниже), а переход выполняет только
    /// кнопка «Выбрать». Событие оставлено на случай, если окну-хозяину снова понадобится
    /// переход по записи.
    /// </summary>
#pragma warning disable CS0067 // оставлено на будущее (переход по записи) — см. комментарий выше
    public event EventHandler? PickRequested;
#pragma warning restore CS0067

    private void OnRowDoubleClick(object sender, RoutedEventArgs e)
    {
        if (IsPickerMode)
        {
            // Двойной щелчок и Enter ВСЕГДА помещают выделенные записи в нижнюю таблицу
            // выбора — не ведут дальше. Единственный быстрый способ перейти во второе окно:
            // выделить нужное число записей и нажать «Выбрать».
            //
            // В таблице берём всё выделение; в форме показан один объект (SelectedRow),
            // поэтому если явного множественного выделения нет — кладём текущий.
            var rows = Grid.SelectedItems.OfType<DataRowView>().ToList();
            if (rows.Count == 0 && DataContext is ReferenceTableViewModel { SelectedRow: { } cur })
            {
                rows.Add(cur);
            }

            _chosen.Add(rows);
            UpdateChosenCount();
            return;
        }

        if (DataContext is SubjectsViewModel subjects)
        {
            subjects.SetAsCurrentSubject();
        }
    }

    /// <summary>
    /// ВЕРНУТЬ КУРСОР НА ОШИБОЧНОЕ ЗНАЧЕНИЕ — общий механизм Системы (тот же, что в окнах
    /// операций). Модель помечает поле ошибочным и просит окно; окно ищет пометку у себя.
    /// </summary>
    private void OnFocusInvalidRequested() => EditFlow.FocusInvalid(this);

    /// <summary>
    /// ВЕРНУТЬ КУРСОР В ЯЧЕЙКУ ТАБЛИЦЫ и открыть правку — после отказа в правке (пустое или
    /// занятое имя, неверная цена). В таблице поля с пометкой «ошибочно» нет, поэтому модель
    /// называет место прямо: строка и имя столбца.
    ///
    /// Столбец ищется по <c>SortMemberPath</c> — по нему же его определяет и обработчик
    /// окончания правки, так что имя всегда совпадает с тем, что пришло из модели.
    /// </summary>
    private void OnFocusCellRequested(System.Data.DataRowView rowView, string column)
    {
        if (!Grid.IsVisible)
        {
            return;
        }

        var col = Grid.Columns.FirstOrDefault(c =>
            string.Equals(c.SortMemberPath, column, StringComparison.OrdinalIgnoreCase));
        if (col is null)
        {
            return;
        }

        Grid.SelectedItem = rowView;
        Grid.CurrentCell = new System.Windows.Controls.DataGridCellInfo(rowView, col);
        Grid.ScrollIntoView(rowView, col);

        if (!Grid.IsKeyboardFocusWithin)
        {
            Grid.Focus();
        }

        // Правку открываем СЛЕДУЮЩИМ тактом: строка могла быть только что прокручена в
        // видимую часть, и её ячейки к этому мигу ещё не построены (виртуализация) —
        // BeginEdit тогда открылся бы «на строке», а не в ячейке.
        Dispatcher.BeginInvoke(new Action(() => Grid.BeginEdit()),
            System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>Правка ячейки прямо в таблице справочника — сохранить сразу (без окна).</summary>
    private void OnCellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction != DataGridEditAction.Commit || DataContext is not ReferenceTableViewModel vm)
        {
            return;
        }

        var column = e.Column?.SortMemberPath;
        var rowView = e.Row?.Item as DataRowView;

        // Значение применяется к строке после выхода из режима правки — поэтому отложенно.
        Dispatcher.BeginInvoke(new Action(() => vm.CommitCellEdit(rowView, column)),
            System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>Правка значения в режиме формы — записать в текущую строку и сохранить.</summary>
    private void OnFormCellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction != DataGridEditAction.Commit || DataContext is not ReferenceTableViewModel vm)
        {
            return;
        }

        if (e.Row?.Item is not FieldEntry fe)
        {
            return;
        }

        var rowView = vm.SelectedRow;

        // Значение записывается в FieldEntry.Value после выхода из правки — поэтому отложенно.
        Dispatcher.BeginInvoke(new Action(() => vm.CommitFieldEdit(rowView, fe.Name, fe.Value)),
            System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    /// Поля справочника — встроенная панель, в которой поле добавляется,
    /// переименовывается и удаляется (отдельного модального окна больше нет).
    /// </summary>
    private void OnFields(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ReferenceTableViewModel vm)
        {
            return;
        }

        vm.Shell.ShowModal(new FieldsPanel(vm));
    }

    /// <summary>Открыть архив цен (кнопка есть только в окне цен).</summary>
    /// <summary>«Индивидуальные настройки»: папки и правила приёма для выбранного контрагента.</summary>
    private void OnSubjectSettings(object sender, RoutedEventArgs e)
    {
        if (DataContext is AL.ViewModels.SubjectsViewModel subjects)
        {
            subjects.OpenSubjectSettings();
        }
    }

    private void OnPriceArchive(object sender, RoutedEventArgs e)
    {
        if (DataContext is ReferenceTableViewModel vm)
        {
            vm.OpenPriceArchive();
        }
    }

    /// <summary>Открыть дерево связанных таблиц справочника (встроенным окном с «Назад»).</summary>
    private void OnTree(object sender, RoutedEventArgs e)
    {
        if (DataContext is ReferenceTableViewModel vm)
        {
            vm.OpenTree();
        }
    }
}
