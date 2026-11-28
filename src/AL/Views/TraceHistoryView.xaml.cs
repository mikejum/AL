using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AL.Services;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// Окно «История объекта»: происхождение объекта в трёх режимах — таблица, форма и
/// дерево с табличными столбцами. Только просмотр. Здесь же то, что без разметки не
/// сделать: переход к объекту, щелчок по звену пути и запоминание ширины столбцов.
/// </summary>
public partial class TraceHistoryView : UserControl
{
    public TraceHistoryView()
    {
        InitializeComponent();

        // Запас под вертикальную полосу дерева — по системной ширине. В разметке этого не
        // задать: {x:Static} отдаёт число, а столбцу нужна GridLength (см. ColScrollPad).
        ColScrollPad.Width = new System.Windows.GridLength(
            System.Windows.SystemParameters.VerticalScrollBarWidth);

    }

    /// <summary>
    /// ПРАВОЕ МЕНЮ УЗЛА ДЕРЕВА И СТРОКИ СЕТИ – дубль перетаскивания на пункты левого меню
    /// (решение пользователя, 25.09.2026), как у строк в таблицах: только доступные позиции,
    /// без текущего окна. Перенос – тот же, с которым начинается перетаскивание. Дерево и сеть
    /// живут в шаблоне стороны (имени у них нет), поэтому меню подключается при их появлении;
    /// повторный Loaded (возврат окна на экран) меню не удваивает – оно уже стоит.
    /// </summary>
    private void OnNodeHostLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement host || host.ContextMenu is not null)
        {
            return;
        }

        switch (host)
        {
            case TreeView tree:
                RowDropMenu.SelectNodeOnRightClick(tree);
                break;
            case ListBox list:
                RowDropMenu.SelectItemOnRightClick(list);
                break;
        }

        RowDropMenu.Attach(host, NodeData);
    }

    /// <summary>Перенос выделенного узла (дерева или сети); нет выделенного – null, меню не показывается.</summary>
    private IDataObject? NodeData()
        => DataContext is TraceHistoryViewModel vm && vm.ActiveSide.Selected is { } node
            ? DragData(node)
            : null;

    /// <summary>
    /// ПЕРЕНОС УЗЛА ДЕРЕВА – сам объект, а не строка списка: у дерева её нет. Общий для дерева
    /// «Истории», её сети и дерева «Составных частей».
    /// </summary>
    internal static DataObject DragData(ObjectHistoryNode node)
        => new(DraggedObject.DragFormat,
            new System.Collections.Generic.List<DraggedObject>
            {
                // «Пл» здесь — состояние показа (0…4), плановым считается ненулевое.
                // Отрицательность (плановое выбытие) считаем по числам узла: операции,
                // кроме «Удалить»/«Изменить»/«Актуализировать», такие объекты не принимают.
                //
                // ОБЯЗАТЕЛЬСТВО ПЕРЕДАЁТСЯ ШЕСТЫМ ПРИЗНАКОМ. Прежде он не передавался
                // вовсе и всегда был «нет», и обязательство, брошенное из дерева истории
                // на «Разобрать» или «Разрезать», проходило мимо запрета: пункт меню
                // зеленел, операция принимала объект.
                new(node.Id, node.Composite, node.Complex, node.PlannedStatus != 0,
                    node.Values.AnyNegative,
                    node.Obligation,
                    // ВЫБЫВШИЙ (есть потомки) – только в смотровые окна, не в действия.
                    node.IsDeparted,
                    Name: node.Name)
            });

    private TraceHistoryViewModel? Vm => DataContext as TraceHistoryViewModel;

    /// <summary>Ключ, под которым запоминаются ширины столбцов этого окна.</summary>
    private const string WidthsKey = "История объекта";

    /// <summary>Столбцы шапки, ширина которых правится и запоминается.</summary>
    private (string Key, ColumnDefinition Column)[] SizedColumns => new[]
    {
        // «Время» — КЛЮЧ ХРАНЕНИЯ ширины в settings.json, а не надпись (надпись —
        // «Поступил»). Ключ оставлен прежним намеренно: сменив его, мы бы потеряли
        // ширины, запомненные в прошлых сеансах.
        ("Время", ColTime),
        ("Номер", ColOp),
        // «Кем» и «Тип»: у них теперь своя ручка ширины, значит и ширину надо помнить —
        // иначе правка молча пропадала бы, в отличие от соседей.
        ("Кем", ColType),
        ("Фт", ColObjType),
        ("Сч", ColKp),
        ("Вщ", ColVsh),
        ("Пл", ColPl),
        // Иерархия: теперь у столбца своя ширина (не «весь остаток»), и её тоже надо помнить.
        ("Иерархия", ColTree),
        // «Число» и «Ед.» – новый интерфейс величин (10.10.2026).
        ("Число", ColNum),
        ("Ед.", ColUnit),
        // Числовые столбцы дерева: у каждого своя ручка ширины, и она должна переживать
        // закрытие окна наравне с остальными.
        ("Кол-во", ColQty),
        ("Масса", ColMass),
        ("Номинал", ColSum),
        // О, Д, П (этап 6 «новых измерителей», 02.10.2026).
        ("Объём", ColVol),
        ("Длина", ColLen),
        ("Площадь", ColArea),
        ("Труд", ColWork),
        ("Ов", ColSpent),
        ("Пв", ColConsumed),
        ("Субъект", ColSubj),
    };

    /// <summary>Столбцы шапки дерева для О, Д, П (этап 6 «новых измерителей», 02.10.2026).</summary>
    private (AL.Data.Measure M, ColumnDefinition Column)[] MeasureColumns => new[]
    {
        (AL.Data.Measures.Volume, ColVol),
        (AL.Data.Measures.Length, ColLen),
        (AL.Data.Measures.Area, ColArea),
    };

    /// <summary>Показывается ли измеритель: по правилу окна, а без модели – по флажку показа.</summary>
    private bool MeasureShown(AL.Data.Measure m) => Vm?.ReportMeasures is { } report
        ? report.Contains(m)   // отчёт – только выбранные в окне «Данные» (19.10.2026)
        : Vm?.Shown.Has(m) ?? AL.Services.MeasureDisplay.IsOn(m);

    /// <summary>Все столбцы измерителей шапки (К, М, Н, О, Д, П).</summary>
    private (AL.Data.Measure M, ColumnDefinition Column)[] AllMeasureColumns => new[]
    {
        (AL.Data.Measures.Qty, ColQty), (AL.Data.Measures.Mass, ColMass), (AL.Data.Measures.Sum, ColSum),
        (AL.Data.Measures.Volume, ColVol), (AL.Data.Measures.Length, ColLen), (AL.Data.Measures.Area, ColArea),
    };

    /// <summary>Спрятан ли столбец сейчас: «Рв» без показа либо О, Д, П без величин и флажка.</summary>
    private bool IsHiddenColumn(ColumnDefinition column)
        => (ReferenceEquals(column, ColWork) && !WorkShown) || (ReferenceEquals(column, ColSpent) && Vm?.ShowSpent != true)
           || (ReferenceEquals(column, ColConsumed) && Vm?.ShowConsumed != true)
           || MeasureColumns.Any(x => ReferenceEquals(x.Column, column) && !MeasureShown(x.M))
           || IsUnitModeHidden(column);

    /// <summary>
    /// О, Д, П ПРЯЧУТСЯ НУЛЕВОЙ ШИРИНОЙ – тем же порядком, что «Рв» (см. ApplyWorkColumn): у столбца
    /// сетки видимости нет, а строки дерева берут ширину из этой же шапки.
    /// </summary>
    private void ApplyMeasureColumns()
    {
        foreach (var (m, column) in MeasureColumns)
        {
            var shown = MeasureShown(m);
            column.MinWidth = shown ? 40 : 0;
            column.Width = new GridLength(shown ? 80 : 0);
        }

        ApplyUnitColumns();
    }

    /// <summary>
    /// НОВЫЙ ИНТЕРФЕЙС ВЕЛИЧИН (ошибка пользователя, 10.10.2026): в нём вместо К, М, Н, О, Д, П – «Число» и «Ед.» (список
    /// единиц), как в таблицах; в прежнем – наоборот. Лишние столбцы – нулевой шириной, их заголовки, черты и ручки – прочь.
    /// </summary>
    private bool IsUnitModeHidden(ColumnDefinition column)
        => Vm?.ReportMeasures is { } report
            // ОТЧЁТ (решение пользователя, 19.10.2026): «Числа» и «Ед.» нет, измерители – только выбранные, каждый своим столбцом.
            ? ReferenceEquals(column, ColNum) || ReferenceEquals(column, ColUnit)
              || AllMeasureColumns.Any(x => ReferenceEquals(x.Column, column) && !report.Contains(x.M))
            : Vm?.ShowNumber == false && (ReferenceEquals(column, ColNum) || ReferenceEquals(column, ColUnit))   // измерителей нет (19.10.2026)
           || AL.ViewModels.NumberUnitPreview.Enabled
            ? ReferenceEquals(column, ColQty) || ReferenceEquals(column, ColMass) || ReferenceEquals(column, ColSum)
              || MeasureColumns.Any(x => ReferenceEquals(x.Column, column))
            : ReferenceEquals(column, ColNum) || ReferenceEquals(column, ColUnit);

    private void ApplyUnitColumns()
    {
        if (ColTree.Parent is not System.Windows.Controls.Grid header)
        {
            return;
        }

        foreach (var column in header.ColumnDefinitions.Where(IsUnitModeHidden))
        {
            column.MinWidth = 0;
            column.Width = new GridLength(0);
        }

        foreach (UIElement child in header.Children)
        {
            var index = System.Windows.Controls.Grid.GetColumn(child);
            if (index < header.ColumnDefinitions.Count && IsUnitModeHidden(header.ColumnDefinitions[index]))
            {
                child.Visibility = Visibility.Collapsed;
            }
        }

        ApplyReportHeader(header);
    }

    /// <summary>
    /// ШАПКА ОТЧЁТА – КАК В «ОСТАТКАХ И ОБОРОТАХ» (решение пользователя, 19.10.2026): у выбранного измерителя (и Ов, Пв) – сокращение и единица
    /// строкой ниже; заголовок столбца О, Д, П виден по выбору отчёта, а не по наличию величин.
    /// </summary>
    private void ApplyReportHeader(System.Windows.Controls.Grid header)
    {
        if (Vm?.ReportMeasures is not { } report)
        {
            return;
        }

        // ОФОРМЛЕНИЕ – КАК У «ОСТАТКОВ И ОБОРОТОВ» (решение пользователя, 19.10.2026): фон шапки #F0F0F0, черты #E0E0E0, подписи чёрные (свойства –
        // жирным), у измерителя – поле, черта и единица своей строкой.
        if (header.Parent is FrameworkElement scroll && scroll.Parent is Border frame)
        {
            frame.Background = HeadBack;
            frame.BorderBrush = HeadLine;
        }

        foreach (var line in header.Children.OfType<System.Windows.Shapes.Rectangle>())
        {
            line.Fill = HeadLine;
        }

        var units = Vm.ReportUnits ?? new System.Collections.Generic.Dictionary<string, string>();
        foreach (var block in header.Children.OfType<TextBlock>().ToList())
        {
            block.Foreground = Brushes.Black;
            var index = System.Windows.Controls.Grid.GetColumn(block);
            if (index >= header.ColumnDefinitions.Count)
            {
                continue;
            }

            var column = header.ColumnDefinitions[index];
            var measure = AllMeasureColumns.FirstOrDefault(x => ReferenceEquals(x.Column, column)).M;
            var key = measure is not null ? measure.Short
                : ReferenceEquals(column, ColSpent) ? AL.Data.Labor.SpentShort
                : ReferenceEquals(column, ColConsumed) ? AL.Data.Labor.ConsumedShort
                : ReferenceEquals(column, ColWork) && units.ContainsKey(TraceColumns.LaborColumn) ? TraceColumns.LaborColumn   // «Тр» (21.10.2026)
                : null;
            if (key is null || measure is not null && !report.Contains(measure))
            {
                block.VerticalAlignment = VerticalAlignment.Center;
                continue;
            }

            // Поле и единица – в одной ячейке шапки, единица под чертой (блок переносится в стопку; при повторном вызове его уже нет среди
            // детей шапки – оформление ставится один раз).
            block.Text = key == TraceColumns.LaborColumn ? AL.Services.Lang.T("Тр") : AL.Services.Lang.T(key);
            block.FontWeight = FontWeights.Normal;
            block.Visibility = Visibility.Visible;
            var unit = units.TryGetValue(key, out var u) ? u : string.Empty;
            header.Children.Remove(block);
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
            System.Windows.Controls.Grid.SetColumn(stack, index);
            stack.Children.Add(block);
            if (unit.Length > 0)
            {
                stack.Children.Add(new Border
                {
                    BorderBrush = HeadLine,
                    BorderThickness = new Thickness(0, 1, 0, 0),
                    Child = new TextBlock
                    {
                        Text = unit, FontSize = block.FontSize, Foreground = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center,
                        Padding = new Thickness(8, 3, 8, 3), TextTrimming = TextTrimming.CharacterEllipsis,
                    },
                });
            }

            header.Children.Insert(0, stack);
        }
    }

    private static readonly Brush HeadBack = Frozen(Color.FromRgb(0xF0, 0xF0, 0xF0));
    private static readonly Brush HeadLine = Frozen(Color.FromRgb(0xE0, 0xE0, 0xE0));

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>Набор показываемых измерителей сменился (окно прочитало объекты) – ширины заново.</summary>
    private void OnShownMeasuresChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        => RestoreWidths();

    private void OnHistoryReportMeasuresChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TraceHistoryViewModel.ReportMeasures))
        {
            RestoreWidths();
        }
    }

    /// <summary>Вернуть ширины, запомненные в прошлых сеансах.</summary>
    private void RestoreWidths()
    {
        ApplyWorkColumn();
        ApplyMeasureColumns();

        foreach (var (key, column) in SizedColumns)
        {
            // СПРЯТАННЫЙ СТОЛБЕЦ ШИРИНЫ НЕ БЕРЁТ: запомненные точки вернули бы ему место,
            // и в шапке зияла бы пустая полоса без заголовка (заголовок, черта и ручка
            // спрятаны видимостью).
            if (IsHiddenColumn(column))
            {
                continue;
            }

            var saved = UserSettings.Current.GetColumnWidth(WidthsKey, key);
            if (saved is > 0)
            {
                column.Width = new GridLength(saved.Value);
            }
        }

        // Запомненные ширины могут быть у́же нынешних — группы иначе не сузились бы.
        ResetSharedSizes();
    }

    /// <summary>
    /// СТОЛБЕЦ «Рв» ПРЯЧЕТСЯ НУЛЕВОЙ ШИРИНОЙ, а не видимостью: видимость есть у заголовка,
    /// у черты и у ручки, а у столбца сетки её нет вовсе — сетка держала бы под него
    /// пустое место. Вместе с шириной снимается и наименьшая ширина: иначе столбец
    /// упёрся бы в свои 40 точек и остался бы виден при выключенном показе.
    /// Значения столбца в строках прячутся своей видимостью (см. App.xaml), но ширину
    /// строке задаёт эта же шапка — они в одной группе размеров (SharedSizeGroup).
    /// </summary>
    private void ApplyWorkColumn()
    {
        // ПОЛЯ ТРУДА СЕТИ – ПО НАСТРОЙКАМ ОТЧЁТА (окно «Данные»; решение пользователя, 17.10.2026), а не по галочке «Параметров системы».
        foreach (var (column, shown) in new[] { (ColWork, WorkShown), (ColSpent, Vm?.ShowSpent == true), (ColConsumed, Vm?.ShowConsumed == true) })
        {
            column.MinWidth = shown ? 40 : 0;
            column.Width = new GridLength(shown ? 80 : 0);
        }
    }

    /// <summary>«Труд» сети – по настройкам отчёта; без модели – по галочке «Параметров системы».</summary>
    private bool WorkShown => Vm?.ShowWork ?? UserSettings.Current.ShowWorkTime;

    /// <summary>Запомнить ширины: пользователь мог потянуть ручку столбца.</summary>
    private void SaveWidths()
    {
        foreach (var (key, column) in SizedColumns)
        {
            // СПРЯТАННЫЙ «Рв» СВОЮ ШИРИНУ НЕ ПЕРЕЗАПИСЫВАЕТ: сейчас она нулевая, и запись
            // затёрла бы ту, что пользователь выставил при включённом показе.
            if (IsHiddenColumn(column))
            {
                continue;
            }

            var width = column.ActualWidth > 0 ? column.ActualWidth : column.Width.Value;
            if (width > 0)
            {
                UserSettings.Current.SetColumnWidth(WidthsKey, key, width);
            }
        }

        UserSettings.Current.Save();
    }

    private void OnHistoryUnloaded(object sender, RoutedEventArgs e)
    {
        SaveWidths();
        UserSettings.WorkTimeShownChanged -= OnWorkTimeShownChanged;
        if (Vm is { } vm)
        {
            vm.Shown.PropertyChanged -= OnShownMeasuresChanged;
            vm.PropertyChanged -= OnHistoryReportMeasuresChanged;
        }
    }

    /// <summary>
    /// ПОКАЗ «Рв» ПЕРЕКЛЮЧИЛИ, ПОКА ОКНО ОТКРЫТО (галочка в параметрах или Ctrl+Shift+W).
    /// Таблица следит за настройкой привязкой и меняется сама, а шапке дерева нужна ширина
    /// столбца, форме — своя строка; и то и другое ставится один раз при чтении. Поэтому
    /// ширину применяем заново, а узлы перечитываем: строки формы собираются вместе с ними.
    /// </summary>
    private void OnWorkTimeShownChanged()
    {
        // ЧЕРЕЗ RestoreWidths, А НЕ ЧЕРЕЗ ApplyWorkColumn: тот ставит ШИРИНУ ПО УМОЛЧАНИЮ,
        // и ширина, выставленная пользователем, пропадала бы при каждом переключении —
        // а следом её затирала бы и запись при закрытии окна.
        RestoreWidths();

        // Данные те же — перечитывать историю из базы незачем: перечитывание сбросило бы
        // раскрытые ветви и текущую строку. Заново складываются только строки формы.
        Vm?.RefreshWorkTimeRow();
    }

    /// <summary>
    /// Ручку отпустили — СРАЗУ запоминаем ширины. Ждать закрытия окна нельзя: при выходе из
    /// программы Unloaded может и не прийти вовсе, и правка пропадала бы молча. Таблицы
    /// (GridStatePersistence) запоминают ширину тем же порядком — по окончании перетаскивания.
    /// </summary>
    private void OnColumnDragDone(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
        => SaveWidths();

    /// <summary>
    /// ШИРИНА СТОЛБЦА — ручкой у его правого края, как граница заголовка в таблице.
    ///
    /// ПОЧЕМУ НЕ РАЗДЕЛИТЕЛЬ. GridSplitter работает В ЗАЧЁТ СОСЕДА: сколько прибавил одному
    /// столбцу, столько отнял у другого, и общей ширины сетки не меняет. Числовые столбцы
    /// поэтому не давались вовсе (соседи упирались в свой наименьший размер), а иерархию
    /// удавалось раздвинуть на считанные точки. Ручка двигает ТОЛЬКО свой столбец: сетка
    /// становится шире, а дальше работает горизонтальная прокрутка — как в таблице.
    ///
    /// Столбец берётся по номеру ручки в сетке, поэтому обработчик один на все столбцы.
    /// Наименьшая ширина — своя у столбца, а где не задана, общая: 26 точек (по значку).
    /// </summary>
    private void OnColumnDrag(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        if (sender is not System.Windows.Controls.Primitives.Thumb grip
            || grip.Parent is not System.Windows.Controls.Grid grid)
        {
            return;
        }

        var index = System.Windows.Controls.Grid.GetColumn(grip);
        if (index < 0 || index >= grid.ColumnDefinitions.Count)
        {
            return;
        }

        var column = grid.ColumnDefinitions[index];
        var least = column.MinWidth > 0 ? column.MinWidth : 26d;
        column.Width = new System.Windows.GridLength(
            Math.Max(least, column.ActualWidth + e.HorizontalChange));

        ResetSharedSizes();
    }

    /// <summary>
    /// ОБЩАЯ ГРУППА ШИРИН УМЕЕТ ТОЛЬКО РАСТИ — известная особенность WPF (SharedSizeGroup):
    /// суженный в шапке столбец меряет содержимое по новой ширине, а место ему по-прежнему
    /// отводится по старой — текст подрезался многоточием при широкой колонке, а строки не
    /// двигались (замечено пользователем). Сброс области согласования заставляет группы
    /// пересчитаться заново по нынешним ширинам шапки.
    /// </summary>
    private void ResetSharedSizes()
    {
        if (SharedArea is null)
        {
            return;
        }

        System.Windows.Controls.Grid.SetIsSharedSizeScope(SharedArea, false);
        System.Windows.Controls.Grid.SetIsSharedSizeScope(SharedArea, true);
    }

    /// <summary>
    /// ДЕРЕВО ПРОКРУТИЛИ ВБОК — ведём за ним шапку.
    ///
    /// Столбцы дерева, как и столбцы таблиц, имеют собственную ширину и под окно не
    /// подгоняются: их сумма может окна и не уместиться. Тогда дерево прокручивается по
    /// горизонтали — а шапка стои́т отдельной сеткой НАД ним и сама по себе никуда не едет.
    /// Без этой связки заголовки после первого же сдвига оказались бы не над своими столбцами.
    ///
    /// Событие прокрутки всплывает от любой прокручиваемой области внутри (у каждого ярлыка
    /// своё дерево, видно всегда одно), поэтому подписка одна — на общей рамке. Собственную
    /// прокрутку шапки пропускаем: иначе она гоняла бы сама себя.
    /// </summary>
    private void OnTreeScrolled(object sender, System.Windows.Controls.ScrollChangedEventArgs e)
    {
        if (HeaderScroll is null || ReferenceEquals(e.OriginalSource, HeaderScroll))
        {
            return;
        }

        // ТОЛЬКО ПРОКРУТКА САМОГО ДЕРЕВА. В той же рамке живут таблица и форма (у них своя
        // прокрутка), и без этой проверки шапка дерева ездила бы вслед за ними.
        // СЕТЬ – ЭТО СПИСОК (ListBox), а не дерево (ошибка пользователя, 04.10.2026, тест 147): с 29.09.2026 «История»
        // показывает только сеть, и шапка за её прокруткой не ехала – растянутая «Сеть объекта» уводила строки вбок,
        // заголовки оставались на месте.
        if (e.OriginalSource is System.Windows.Controls.ScrollViewer viewer
            && viewer.TemplatedParent is System.Windows.Controls.TreeView or System.Windows.Controls.ListBox)
        {
            HeaderScroll.ScrollToHorizontalOffset(viewer.HorizontalOffset);
        }
    }

    private void OnHistoryLoaded(object sender, RoutedEventArgs e)
    {
        RestoreWidths();

        // СНАЧАЛА ОТПИСКА: Loaded приходит и после того, как окно вернули на экран, а
        // Unloaded между ними может и не быть — иначе подписка удвоилась бы.
        UserSettings.WorkTimeShownChanged -= OnWorkTimeShownChanged;
        UserSettings.WorkTimeShownChanged += OnWorkTimeShownChanged;

        // Показ О, Д, П известен после чтения истории (и меняется переходом к другому объекту).
        if (Vm is { } vm)
        {
            vm.Shown.PropertyChanged -= OnShownMeasuresChanged;
            vm.Shown.PropertyChanged += OnShownMeasuresChanged;
            vm.PropertyChanged -= OnHistoryReportMeasuresChanged;
            vm.PropertyChanged += OnHistoryReportMeasuresChanged;
        }
    }

    /// <summary>Enter по строке — то же, что кнопка «Перейти». Работает во всех режимах.</summary>
    private void OnRowsKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter)
        {
            return;
        }

        e.Handled = true;
        OnGoTo(sender, e);
    }

    /// <summary>
    /// Кнопка «Перейти»: текущая строка открытого ярлыка становится текущим объектом.
    /// Строка одна на все режимы, поэтому и в таблице, и в форме, и в дереве переход
    /// ведёт к одному и тому же объекту.
    /// </summary>
    private void OnGoTo(object sender, RoutedEventArgs e)
    {
        var vm = Vm;
        vm?.GoTo(vm.ActiveSide.Selected);
    }

    /// <summary>
    /// Выбор в дереве. Пустое значение пропускается — оно приходит, когда дерево
    /// пересобирается, и иначе сбрасывало бы только что выбранную строку.
    /// </summary>
    // ==================== Перетаскивание узла на меню ====================


    private void OnTreeSelectionChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (sender is TreeView { DataContext: TraceHistorySideViewModel side }
            && e.NewValue is ObjectHistoryNode node)
        {
            side.Selected = node;
        }
    }

    /// <summary>Щелчок по звену пути — возврат к объекту либо переход по иерархии.</summary>
    private void OnPathClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: PathItem item })
        {
            Vm?.GoToPath(item);
        }
    }
}
