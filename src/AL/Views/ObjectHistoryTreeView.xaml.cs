using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AL.Services;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// Окно «История объекта»: происхождение объекта в трёх режимах — таблица, форма и
/// дерево с табличными столбцами. Только просмотр. Здесь же то, что без разметки не
/// сделать: переход к объекту, щелчок по звену пути и запоминание ширины столбцов.
/// </summary>
public partial class ObjectHistoryTreeView : UserControl
{
    public ObjectHistoryTreeView()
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
        => DataContext is ObjectHistoryTreeViewModel vm && vm.ActiveSide.Selected is { } node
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
                    (node.Quantity ?? 0) < 0 || (node.Mass ?? 0d) < 0d || (node.Sum ?? 0m) < 0m,
                    node.Obligation,
                    // ВЫБЫВШИЙ (есть потомки) – только в смотровые окна, не в действия.
                    node.IsDeparted)
            });

    private ObjectHistoryTreeViewModel? Vm => DataContext as ObjectHistoryTreeViewModel;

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
        // Числовые столбцы дерева: у каждого своя ручка ширины, и она должна переживать
        // закрытие окна наравне с остальными.
        ("Кол-во", ColQty),
        ("Масса", ColMass),
        ("Номинал", ColSum),
        ("Рв", ColWork),
        ("Субъект", ColSubj),
    };

    /// <summary>Вернуть ширины, запомненные в прошлых сеансах.</summary>
    private void RestoreWidths()
    {
        ApplyWorkColumn();

        foreach (var (key, column) in SizedColumns)
        {
            // СПРЯТАННЫЙ СТОЛБЕЦ ШИРИНЫ НЕ БЕРЁТ: запомненные точки вернули бы ему место,
            // и в шапке зияла бы пустая полоса без заголовка (заголовок, черта и ручка
            // спрятаны видимостью).
            if (ReferenceEquals(column, ColWork) && !UserSettings.Current.ShowWorkTime)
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
        if (UserSettings.Current.ShowWorkTime)
        {
            ColWork.MinWidth = 40;
            ColWork.Width = new GridLength(80);
        }
        else
        {
            ColWork.MinWidth = 0;
            ColWork.Width = new GridLength(0);
        }
    }

    /// <summary>Запомнить ширины: пользователь мог потянуть ручку столбца.</summary>
    private void SaveWidths()
    {
        foreach (var (key, column) in SizedColumns)
        {
            // СПРЯТАННЫЙ «Рв» СВОЮ ШИРИНУ НЕ ПЕРЕЗАПИСЫВАЕТ: сейчас она нулевая, и запись
            // затёрла бы ту, что пользователь выставил при включённом показе.
            if (ReferenceEquals(column, ColWork) && !UserSettings.Current.ShowWorkTime)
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
        if (e.OriginalSource is System.Windows.Controls.ScrollViewer viewer
            && viewer.TemplatedParent is System.Windows.Controls.TreeView)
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

    private System.Windows.Point _dragStart;
    private bool _dragging;

    private void OnTreeMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
        _dragging = false;
    }

    /// <summary>
    /// Узел дерева можно утащить на пункт левого меню — это быстрый переход в операцию
    /// с этим объектом. Переносится сам объект, а не строка списка: у дерева её нет.
    /// </summary>
    private void OnTreeMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragging || e.LeftButton != MouseButtonState.Pressed
            || DataContext is not ObjectHistoryTreeViewModel vm
            || vm.ActiveSide.Selected is not { } node)
        {
            return;
        }

        var pos = e.GetPosition(null);
        if (System.Math.Abs(pos.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            System.Math.Abs(pos.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _dragging = true;
        try
        {
            DragDrop.DoDragDrop((DependencyObject)sender, DragData(node), DragDropEffects.Copy);
        }
        finally
        {
            _dragging = false;
        }
    }

    private void OnTreeSelectionChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (sender is TreeView { DataContext: HistorySideViewModel side }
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
