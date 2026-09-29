using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using AL.Services;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// Окно отчёта «Остатки-обороты». Столбцы динамические (зависят от настроек), поэтому
/// строятся в коде по описанию из view-модели; здесь же — провал по строке и путь.
/// </summary>
public partial class BalanceReportView : UserControl
{
    /// <summary>Отрицательные числа в отчёте — ярко-красным (тот же приём, что в списках объектов).</summary>
    private static readonly NegativeToRedBrushConverter NegRed = new();

    /// <summary>Родство столбца формы с текущим → фон ячейки (цвета те же, что у строк таблицы).</summary>
    private static readonly FormRelationBrushConverter FormRel = new();

    public BalanceReportView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private BalanceReportViewModel? Vm => DataContext as BalanceReportViewModel;

    /// <summary>Отпустить подписку на ширины прежнего набора столбцов (см. BuildColumns).</summary>
    private System.Action? _widthsRelease;

    /// <summary>Номер сборки формы, по которой построены её столбцы (-1 — столбцов нет).</summary>
    private int _formVersionBuilt = -1;

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is BalanceReportViewModel oldVm)
        {
            oldVm.PropertyChanged -= OnVmPropertyChanged;
        }

        if (e.NewValue is BalanceReportViewModel newVm)
        {
            newVm.PropertyChanged += OnVmPropertyChanged;
            BuildColumns();
            BuildFormColumns();
            // При открытии отчёта — сразу активная (синяя) первая строка под фокусом.
            ActivateSelectedRow();
        }
    }

    private bool _syncing;

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BalanceReportViewModel.ColumnsVersion))
        {
            BuildColumns();
            // После перехода по уровням первая строка должна быть сразу АКТИВНОЙ (синей) и
            // под клавиатурным фокусом — чтобы ходить стрелками без предварительного клика.
            ActivateSelectedRow();
        }
        else if (e.PropertyName == nameof(BalanceReportViewModel.FormColumnsVersion)
                 || e.PropertyName == nameof(BalanceReportViewModel.IsFormMode))
        {
            BuildFormColumns();
        }
        else if (e.PropertyName == nameof(BalanceReportViewModel.Selected))
        {
            SyncGridSelection();
            SyncFormColumn();
        }
    }

    /// <summary>
    /// Сделать выбранную (первую после перехода/открытия) строку АКТИВНОЙ — синей, а не серой:
    /// отдать таблице клавиатурный фокус и поставить текущую ячейку на строку. Тогда стрелки
    /// ↑↓ работают сразу, без клика. Отложенно: строки появляются после пересбора столбцов/данных.
    /// </summary>
    private void ActivateSelectedRow()
    {
        Dispatcher.BeginInvoke(new System.Action(() =>
        {
            // Первое открытие: выбор из VM мог ещё не отразиться в сетке — выставим.
            if (Grid.SelectedItem is null && Vm?.Selected is not null)
            {
                SyncGridSelection();
            }

            // ВАЖНО: фокус ставим в САМУ ЯЧЕЙКУ (общий помощник PickerNavigation), а не в
            // контейнер сетки через Grid.Focus(). Иначе клавиатурный фокус оставался на
            // DataGrid-контейнере: стрелки ↑↓ до сетки не доходили (модальный оверлей с
            // DirectionalNavigation=Contained перехватывал их), выделение серело, а иногда
            // прыгало в конец таблицы. С фокусом в ячейке сетка сама обрабатывает стрелки,
            // выделение остаётся синим.
            if (Grid.SelectedIndex >= 0)
            {
                PickerNavigation.FocusCell(Grid, Grid.SelectedIndex, 0);
            }
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>Подсветка строки таблицы следует за выбранной строкой (навигация/провал).</summary>
    private void SyncGridSelection()
    {
        if (_syncing || Vm is null)
        {
            return;
        }

        var idx = Vm.Selected is null ? -1 : Vm.Rows.IndexOf(Vm.Selected);
        if (Grid.SelectedIndex != idx)
        {
            _syncing = true;
            Grid.SelectedIndex = idx;
            _syncing = false;
        }

        // И ПРОКРУТИТЬ К НЕЙ. Сетка сама к выбранной строке не едет: кнопки «последняя»,
        // «следующая», листание ◄► и провал меняли счётчик («200 / 200»), а на экране
        // оставались всё те же первые строки — выбранной не видно вовсе. Так же сделано во
        // всех прочих таблицах программы.
        // ТОЛЬКО ПОКА ТАБЛИЦА ВИДНА. В режиме формы ходьба по столбцам двигает ту же выбранную
        // строку, а прокрутка спрятанной сетки заставляет её пересчитывать разметку, которой у
        // неё нет, — работа впустую на каждое нажатие стрелки.
        if (idx >= 0 && idx < Grid.Items.Count && Grid.IsVisible)
        {
            Grid.ScrollIntoView(Grid.Items[idx]);
        }
    }

    /// <summary>
    /// ТЕКУЩИЙ СТОЛБЕЦ ФОРМЫ СЛЕДУЕТ ЗА ВЫБРАННОЙ СТРОКОЙ. Форма — повёрнутая таблица: строка
    /// отчёта там стала столбцом, и кнопки перехода по записям (◄ ► и счётчик «2 / 4») должны
    /// двигать именно столбец. Иначе счётчик менялся, а в форме не двигалось ничего.
    /// </summary>
    private void SyncFormColumn()
    {
        if (_formSyncing || Vm is null || !Vm.IsFormMode)
        {
            return;
        }

        var idx = Vm.Selected is null ? -1 : Vm.Rows.IndexOf(Vm.Selected);
        var colIndex = idx + FormFixedColumns;
        if (idx < 0 || colIndex >= FormGrid.Columns.Count)
        {
            return;
        }

        var column = FormGrid.Columns[colIndex];

        // Подсветку ставим ВСЕГДА: пересборка формы её сбрасывает, и вернуть надо даже тогда,
        // когда курсор и так стои́т в нужном столбце.
        Vm.SetFormColumn(idx);

        if (ReferenceEquals(FormGrid.CurrentCell.Column, column))
        {
            return;
        }

        // Строку оставляем ту же, на которой стоял курсор; её ещё нет — берём первую.
        var item = FormGrid.CurrentCell.Item;
        if (item is null || item == System.Windows.Data.CollectionView.NewItemPlaceholder
            || FormGrid.Items.IndexOf(item) < 0)
        {
            item = FormGrid.Items.Count > 0 ? FormGrid.Items[0] : null;
        }

        if (item is null)
        {
            return;
        }

        _formSyncing = true;
        try
        {
            FormGrid.CurrentCell = new DataGridCellInfo(item, column);
            FormGrid.ScrollIntoView(item, column);
        }
        finally
        {
            _formSyncing = false;
        }
    }

    /// <summary>Идёт согласование текущей ячейки формы с выбранной строкой — не зациклиться.</summary>
    private bool _formSyncing;

    /// <summary>Собрать столбцы DataGrid по описанию из view-модели (двухстрочная шапка).</summary>
    private void BuildColumns()
    {
        if (Vm is null)
        {
            return;
        }

        Grid.Columns.Clear();
        foreach (var col in Vm.Columns)
        {
            var column = new DataGridTextColumn
            {
                Binding = new Binding("[" + col.Key + "]"),
                Header = MakeHeader(col.GroupLine1, col.GroupLine2, col.FieldCaption, col.ComboLine),
                HeaderStyle = ReportHeaderStyle(),
                // Ширины в пикселях, раздвигаются мышью — как во всех таблицах (GridColumns).
                // Изменённые пользователем ширины запоминаются (GridStatePersistence, ниже).
                // Столбец свойства (первый) — пошире; числовые — обычные.
                // Приклеенное свойство — не число, а подпись рядом с уровнем («Цена» у «Названия»):
                // ширина текстовая, как у прочих текстовых столбцов приложения.
                Width = col.Key == "char"
                    ? new DataGridLength(220)
                    : new DataGridLength(col.GroupLine1.Length == 0 ? 150 : 110),
                // Минимум — ЕДИНЫЙ стандарт всех таблиц (ширина значковых столбцов «Тип»/«Пл»…),
                // чтобы столбцы ужимались до того же предела, что и везде.
                MinWidth = GridColumns.MinAny,
                // Ключ столбца для СВОЕЙ сортировки: обработчик Sorting читает SortMemberPath
                // и сортирует по скрытому числовому столбцу «ключ#n» (у «char» — по тексту),
                // отменяя штатную сортировку DataView (та рушилась на пути «[ключ]»).
                SortMemberPath = col.Key,
                // СОРТИРОВКИ В ОТЧЁТЕ НЕТ (решение пользователя). Порядок строк задаёт сама
                // иерархия — по промежуткам он календарный, по прочим уровням языковой; всякая
                // перестановка его рвёт, а по датам ещё и врёт (они текст, и «10-03» встанет
                // раньше «09-04»).
                CanUserSort = false
            };

            if (col.RightAlign)
            {
                var style = new Style(typeof(TextBlock));
                style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
                style.Setters.Add(new Setter(TextBlock.PaddingProperty, new Thickness(6, 0, 8, 0)));
                // Отрицательное значение — ярко-красным (плановый расход); для неотрицательного
                // конвертер СБРАСЫВАЕТ цвет к обычному (DependencyProperty.UnsetValue).
                style.Setters.Add(new Setter(TextBlock.ForegroundProperty,
                    new System.Windows.Data.Binding("Text")
                    {
                        RelativeSource = new System.Windows.Data.RelativeSource(
                            System.Windows.Data.RelativeSourceMode.Self),
                        Converter = NegRed
                    }));

                // На выделенной (синей) строке — белым: свой Foreground иначе перекрывает
                // белый цвет ячейки, и числа на синем оставались чёрными (левый столбец
                // белел, потому что своего цвета у него нет). См. SelectedText.
                SelectedText.WhiteOnSelection(style);
                column.ElementStyle = style;
            }

            Grid.Columns.Add(column);
        }

        // ШИРИНА ПО ЗАГОЛОВКУ И СОДЕРЖИМОМУ, но не шире предела (решение пользователя, 13.09.2026).
        // Ставится ДО подписки на запоминание: подобранная ширина не запоминается, а запомненная
        // (столбец тянули мышью) подписка тут же накладывает поверх — как было.
        FitColumnsToContent();

        // Запоминание ширин столбцов между сеансами — общий механизм всех таблиц.
        // Ключ строки — по столбцу (SortMemberPath), группа — по имени отчёта.
        //
        // ПРЕЖНЮЮ ПОДПИСКУ ОТПУСКАЕМ. Столбцы здесь пересобираются на каждый провал, подъём и
        // переключение галочек показа, а подписка сама отпускала их только при закрытии окна:
        // за долгий сеанс на сетке копились слой за слоем подписки и все брошенные столбцы
        // разом. Подписаться заново обязательно — она же и применяет запомненные ширины.
        _widthsRelease?.Invoke();
        _widthsRelease = GridStatePersistence.Track(Grid, ReportKey);

        ApplyColumnOrder();
    }

    /// <summary>
    /// ПРЕДЕЛ ПОДОБРАННОЙ ШИРИНЫ — около 35–40 знаков: длинное название («Плод хлебного дерева»)
    /// помещается целиком, а случайное очень длинное значение не растягивает столбец на полэкрана.
    /// Предел только у подбора: мышью столбец тянется шире.
    /// </summary>
    private const double MaxFitWidth = 300;

    /// <summary>Поля вокруг текста шапки и ячейки (отступы, черты, запас на округление).</summary>
    private const double HeaderPad = 18;
    private const double CellPad = 22;

    /// <summary>
    /// ПОДОГНАТЬ ШИРИНЫ ПОД ЗАГОЛОВОК И СОДЕРЖИМОЕ. Меряется текст, а не сетка: строки таблицы
    /// виртуализированы, и «по содержимому» средствами сетки учло бы лишь видимые — ширина менялась
    /// бы при прокрутке. Из значений столбца меряются несколько самых длинных: этого довольно, а
    /// большой отчёт не ждёт, пока измерится каждая ячейка.
    /// </summary>
    private void FitColumnsToContent()
    {
        if (Vm?.View is not { } view)
        {
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double Measure(string? text, FontWeight weight)
            => string.IsNullOrEmpty(text)
                ? 0d
                : new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface(Grid.FontFamily, FontStyles.Normal, weight, FontStretches.Normal),
                    Grid.FontSize, Brushes.Black, dpi).WidthIncludingTrailingWhitespace;

        var rows = view.Cast<System.Data.DataRowView>().ToList();
        for (var i = 0; i < Vm.Columns.Count && i < Grid.Columns.Count; i++)
        {
            var desc = Vm.Columns[i];

            // Шапка — те же строки, что рисует MakeHeader.
            var header = desc.GroupLine1.Length == 0
                ? Measure(Lang.Field(desc.FieldCaption), FontWeights.SemiBold)
                : new[]
                    {
                        Measure(Lang.T(desc.GroupLine1), FontWeights.SemiBold),
                        Measure(string.IsNullOrEmpty(desc.GroupLine2) ? null : Lang.T(desc.GroupLine2), FontWeights.SemiBold),
                        Measure(Abbrev(desc.FieldCaption), FontWeights.Normal)
                    }
                    .Concat((desc.ComboLine ?? string.Empty).Split('\n').Select(l => Measure(l, FontWeights.SemiBold)))
                    .Max();

            var content = view.Table?.Columns.Contains(desc.Key) == true
                ? rows.Select(r => r[desc.Key] as string ?? string.Empty)
                    .OrderByDescending(s => s.Length)
                    .Take(5)
                    .Select(s => Measure(s, FontWeights.Normal))
                    .DefaultIfEmpty(0d)
                    .Max()
                : 0d;

            var width = System.Math.Max(header + HeaderPad, content + CellPad);
            Grid.Columns[i].Width = new DataGridLength(System.Math.Clamp(width, GridColumns.MinAny, MaxFitWidth));
        }
    }

    /// <summary>
    /// ПОРЯДОК СТОЛБЦОВ, ЗАПОМНЕННЫЙ У СОХРАНЁННОГО ОТЧЁТА. Ставится после сборки столбцов —
    /// на новые столбцы прежний порядок и накладывается. Ключа нет (отчёт без имени или с
    /// заголовком) — порядок обычный, как собрали.
    /// </summary>
    private void ApplyColumnOrder()
    {
        var key = Vm?.ColumnOrderKey;
        if (key is null)
        {
            return;
        }

        var saved = new List<(DataGridColumn Column, int Index)>();
        var fresh = new List<DataGridColumn>();
        foreach (var col in Grid.Columns)
        {
            // Хранится НА ЕДИНИЦУ БОЛЬШЕ: общее хранилище (то же, что у ширин) не принимает
            // нуля, а нулевой номер — это первый столбец, и терять его нельзя.
            var index = string.IsNullOrEmpty(col.SortMemberPath)
                ? null
                : UserSettings.Current.GetColumnWidth(key, col.SortMemberPath);

            if (index is double v and > 0)
            {
                saved.Add((col, (int)v - 1));
            }
            else
            {
                fresh.Add(col);
            }
        }

        if (saved.Count == 0)
        {
            return;
        }

        // СТОЛБЦЫ, КОТОРЫХ В ЗАПОМНЕННОМ ПОРЯДКЕ НЕ БЫЛО (измеритель включили после того, как
        // порядок запомнили), УХОДЯТ В КОНЕЦ — по одному, в своём порядке. Иначе они вставали бы
        // между запомненными, куда придётся: сетка двигает соседей сама, и «не трогали» здесь
        // означает «где получится», а не «на прежнем месте».
        foreach (var column in fresh)
        {
            column.DisplayIndex = Grid.Columns.Count - 1;
        }

        // По возрастанию запомненного места: раскладка воспроизводится точно — каждый
        // следующий столбец встаёт правее уже расставленных и их не задевает.
        foreach (var (column, index) in saved.OrderBy(p => p.Index))
        {
            var place = index;
            if (place < 0)
            {
                place = 0;
            }

            if (place > Grid.Columns.Count - 1)
            {
                place = Grid.Columns.Count - 1;
            }

            column.DisplayIndex = place;
        }
    }

    /// <summary>Столбец перетащили на новое место — запомнить порядок (если отчёт сохранён).</summary>
    private void OnColumnReordered(object? sender, DataGridColumnEventArgs e)
    {
        var key = Vm?.ColumnOrderKey;
        if (key is null)
        {
            return;
        }

        // ПОРЯДОК ПИШЕТСЯ ЦЕЛИКОМ, прежний стирается. Столбец, которого сейчас нет (измеритель
        // выключили в настройке), сохранил бы номер от прежней раскладки — и, вернувшись, занял
        // бы чужое место, вытолкнув оттуда столбец, который пользователь туда поставил.
        UserSettings.Current.ColumnWidthsByReport.Remove(key);

        foreach (var col in Grid.Columns)
        {
            if (!string.IsNullOrEmpty(col.SortMemberPath))
            {
                UserSettings.Current.SetColumnWidth(key, col.SortMemberPath, col.DisplayIndex + 1);
            }
        }

        UserSettings.Current.Save();
    }

    /// <summary>Ключ отчёта для запоминания ширины столбцов (стабильный, без номера окна).</summary>
    private const string ReportKey = "Остатки и обороты";

    /// <summary>
    /// Число столбцов формы ПЕРЕД столбцами значений. Постоянных в разметке два («Фаза» и
    /// «Измеритель»), а перед ними встают столбцы значений заголовка — по одному на каждое
    /// вынесенное в заголовок свойство, приклеенные наравне с прочими. Число их зависит от
    /// отчёта, поэтому и счёт не постоянный.
    /// </summary>
    private int FormFixedColumns => 2 + _formNameColumns;

    /// <summary>Сколько столбцов значений заголовка вставлено слева (их вставляет BuildFormColumns).</summary>
    private int _formNameColumns;

    /// <summary>
    /// Столбцы ЗНАЧЕНИЙ формы: по одному на строку отчёта, подпись — значение этой строки
    /// («Я сам», «2026-08-15», …). Число их зависит от отчёта, поэтому строятся в коде — как и
    /// столбцы самой таблицы. Здесь же строятся столбцы значений ЗАГОЛОВКА (слева): их столько,
    /// сколько свойств вынесено в заголовок, считая приклеенные. Постоянных в разметке два —
    /// «Фаза» и «Измеритель».
    /// </summary>
    private void BuildFormColumns()
    {
        // Пока форма не показана, столбцы не строим: их столько же, сколько строк в отчёте, и
        // пересобирать их на каждую букву в поиске (ApplyFilter → RebuildForm) ради невидимой
        // сетки незачем. Переключились на форму — соберём тогда (см. OnVmPropertyChanged).
        if (Vm is null || !Vm.IsFormMode)
        {
            // Прежние столбцы значений убираем: они привязаны к полям УЖЕ ДРУГОЙ таблицы
            // формы, и в невидимой сетке такие привязки только сорят в отладочный вывод.
            while (FormGrid.Columns.Count > FormFixedColumns)
            {
                FormGrid.Columns.RemoveAt(FormGrid.Columns.Count - 1);
            }

            // Столбцов больше нет — собирать их заново придётся при любом возвращении в форму,
            // даже если сама форма с тех пор не менялась.
            _formVersionBuilt = -1;
            return;
        }

        // ДВАЖДЫ ОДНО И ТО ЖЕ НЕ СОБИРАЕМ. Переключение режима приходит сюда двумя вестями
        // подряд (сборка формы и сам признак режима), а столбцов здесь столько же, сколько
        // строк в отчёте: на большом отчёте вторая сборка — это тысячи столбцов впустую.
        if (Vm.FormColumnsVersion == _formVersionBuilt)
        {
            return;
        }

        _formVersionBuilt = Vm.FormColumnsVersion;

        // СТОЛБЦЫ ЗНАЧЕНИЙ ЗАГОЛОВКА. Пересобираем их вместе со столбцами значений: свойства
        // заголовка меняются при провале по уровням и при смене настроек.
        while (_formNameColumns > 0)
        {
            FormGrid.Columns.RemoveAt(0);
            _formNameColumns--;
        }

        foreach (var n in Vm.FormNameColumns)
        {
            FormGrid.Columns.Insert(_formNameColumns, new DataGridTextColumn
            {
                // Заголовок — ИМЯ СВОЙСТВА: через Lang.Field, как в шапке режима таблицы
                // (встроенные переводятся, пользовательские остаются как названы).
                Header = Lang.Field(n.Caption),
                Binding = new Binding("[" + n.Key + "]"),
                Width = DataGridLength.Auto,
                MinWidth = 140,
                ElementStyle = (Style?)TryFindResource(
                    n.RightAlign ? "FormNameCellRight" : "FormNameCell")
            });
            _formNameColumns++;
        }

        while (FormGrid.Columns.Count > FormFixedColumns)
        {
            FormGrid.Columns.RemoveAt(FormGrid.Columns.Count - 1);
        }

        var index = -1;
        foreach (var c in Vm.FormColumns)
        {
            index++;

            // Числа — вправо, отрицательные ярко-красным; на выделенной строке — белым.
            // Ровно как в самой таблице (см. BuildColumns).
            var style = new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
            style.Setters.Add(new Setter(TextBlock.PaddingProperty, new Thickness(6, 0, 8, 0)));
            style.Setters.Add(new Setter(TextBlock.ForegroundProperty,
                new Binding("Text")
                {
                    RelativeSource = new RelativeSource(RelativeSourceMode.Self),
                    Converter = NegRed
                }));
            SelectedText.WhiteOnSelection(style);

            // ПОДСВЕТКА СТОЛБЦА. Фон ячейки берётся из общего списка родства (у view-модели),
            // а НОМЕР СВОЕГО столбца передаётся параметром — он задаётся здесь, при построении,
            // и потому у каждого столбца свой. Список заменяется целиком, и по смене ссылки
            // перерисовываются сразу все ячейки.
            var cellStyle = new Style(typeof(DataGridCell));
            cellStyle.Setters.Add(new Setter(DataGridCell.BackgroundProperty,
                new Binding("DataContext.FormRelations")
                {
                    RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor)
                    {
                        AncestorType = typeof(DataGrid)
                    },
                    Converter = FormRel,
                    ConverterParameter = index
                }));

            // Свой фон перекрыл бы штатную подсветку выделения — возвращаем её триггерами.
            // Условий ДВА (как всюду в Системе, см. SelectedText): потеряв фокус, выделение из
            // синего становится светло-серым, и безусловный триггер оставил бы ячейку синей
            // под чёрным текстом — текст-то белеет только у АКТИВНОГО выделения.
            var selectedActive = new MultiTrigger();
            selectedActive.Conditions.Add(new Condition(DataGridCell.IsSelectedProperty, true));
            selectedActive.Conditions.Add(new Condition(Selector.IsSelectionActiveProperty, true));
            selectedActive.Setters.Add(new Setter(DataGridCell.BackgroundProperty,
                SystemColors.HighlightBrush));
            cellStyle.Triggers.Add(selectedActive);

            var selectedInactive = new MultiTrigger();
            selectedInactive.Conditions.Add(new Condition(DataGridCell.IsSelectedProperty, true));
            selectedInactive.Conditions.Add(new Condition(Selector.IsSelectionActiveProperty, false));
            selectedInactive.Setters.Add(new Setter(DataGridCell.BackgroundProperty,
                SystemColors.InactiveSelectionHighlightBrush));
            cellStyle.Triggers.Add(selectedInactive);

            FormGrid.Columns.Add(new DataGridTextColumn
            {
                CellStyle = cellStyle,
                Binding = new Binding("[" + c.Key + "]"),
                // Подпись переносится по словам: значение строки бывает длинным
                // («Заначка на чёрный день»), а обрезать его нельзя — по нему и читают столбец.
                Header = new TextBlock
                {
                    Text = c.Caption,
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center
                },
                Width = new DataGridLength(110),
                MinWidth = GridColumns.MinAny,
                CanUserSort = false,
                ElementStyle = style
            });
        }

        // Столбцы собраны — поставить запись и столбец. ОТЛОЖЕННО: строки формы добавляются
        // сразу после столбцов, и без задержки ставить курсор было бы некуда.
        Dispatcher.BeginInvoke(new System.Action(SyncFormPosition),
            System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    /// Поставить в форме ЗАПИСЬ (строку) и текущий столбец. Пересобрав строки, сетка сбрасывает
    /// выделение — счётчик показал бы «0 / N»; ставим первую строку, если своей нет.
    /// </summary>
    private void SyncFormPosition()
    {
        if (Vm is null || !Vm.IsFormMode)
        {
            return;
        }

        if (FormGrid.Items.Count > 0 && FormGrid.SelectedIndex < 0)
        {
            FormGrid.SelectedIndex = 0;
        }

        SyncFormColumn();
    }

    /// <summary>Запись формы сменилась (щелчком или кнопками перехода) — показать её.</summary>
    private void OnFormSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FormGrid.SelectedItem is not { } row)
        {
            return;
        }

        FormGrid.ScrollIntoView(row);

        // Курсор ЯЧЕЙКИ — на выбранную запись, столбец тот же (подсветка столбца не мигнёт).
        // Иначе после кнопок перехода стрелки ↑↓ шли бы от прежней строки: выделение по строке
        // курсор ячейки за собой не тянет.
        var column = FormGrid.CurrentCell.Column;
        if (column is not null && !ReferenceEquals(FormGrid.CurrentCell.Item, row))
        {
            _formSyncing = true;
            try
            {
                FormGrid.CurrentCell = new DataGridCellInfo(row, column);
            }
            finally
            {
                _formSyncing = false;
            }
        }
    }

    /// <summary>
    /// Текущая ячейка формы сменилась — сообщаем view-модели НОМЕР СТОЛБЦА, и та пересчитывает
    /// родство (подсветку). Именно ячейка: выделение в таблице строчное, и по нему столбец не
    /// определить. Первые столбцы формы постоянные (подписи) — на них подсветки нет.
    /// </summary>
    private void OnFormCurrentCellChanged(object? sender, System.EventArgs e)
    {
        if (_formSyncing || Vm is null)
        {
            return;
        }

        // Курсор ушёл в столбец ПОДПИСЕЙ (или сетка пересобирается) — подсветку НЕ снимаем:
        // столбец, на котором стоя́л пользователь, остаётся подсвеченным, пока он не выберет
        // другой. Снимать её на каждый заход в «Название» значило бы мигать без причины.
        var column = FormGrid.CurrentCell.Column;
        var idx = column is null ? -1 : FormGrid.Columns.IndexOf(column) - FormFixedColumns;
        if (idx >= 0)
        {
            Vm.SetFormColumn(idx);
        }
    }

    /// <summary>Стиль шапки столбцов отчёта: свой шаблон без штатных полей/гриппера (в разметке
    /// <c>ReportColHeader</c>), чтобы содержимое заполняло ячейку вплотную и черта строки-поля
    /// доходила до краёв соседних столбцов.</summary>
    private Style ReportHeaderStyle()
        => (Style?)TryFindResource("ReportColHeader")
           ?? new Style(typeof(DataGridColumnHeader));

    /// <summary>Высота ВЕРХНЕЙ области группы (Остатки/Обороты) — фиксированная, чтобы черта
    /// «строки поля» стояла на одном уровне во всех столбцах (сплошной горизонтальной линией).</summary>
    private const double GroupRowHeight = 26;

    /// <summary>Высота нижней «строки поля» — ТОЧНО как строка данных таблицы (см. RowHeight="26"
    /// у грида): название свойства и обозначения числовых полей стоят на одном уровне со строками.</summary>
    private const double FieldRowHeight = 26;

    /// <summary>
    /// Шапка столбца сверху вниз: вынесенное в заголовок свойство (только в перекрёстном
    /// отчёте) — ПО ЦЕНТРУ всего места над измерителем; группа (Остатки/Обороты) жирным
    /// малиновым — К НИЗУ, вплотную над «строкой поля»; сама «строка поля» — отдельная, вида
    /// строки данных (высота как у них), со сплошной верхней чертой во всю ширину столбца.
    /// Так измерители всех столбцов стоя́т на одной высоте независимо от длины имени над ними.
    /// Столбец свойства (первый) — только название, по центру всей шапки и БЕЗ черты.
    /// </summary>
    private static object MakeHeader(string groupLine1, string groupLine2, string field, string comboLine = "")
    {
        // ВАЖНО: у окна есть поле Grid (x:Name таблицы), которое перекрывает имя типа Grid, поэтому
        // тип и его attached-свойства указываем полным именем System.Windows.Controls.Grid.
        var grid = new System.Windows.Controls.Grid
        {
            UseLayoutRounding = true,
            SnapsToDevicePixels = true
        };

        // Столбец свойства (без группы): только название, по центру ВСЕЙ шапки, без черты. ЧЁРНЫМ
        // ЖИРНЫМ (как просил пользователь) — заголовок первого столбца («Имя»/«Контрагент»…).
        if (string.IsNullOrEmpty(groupLine1))
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = GroupRowHeight });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(FieldRowHeight) });
            // ИМЯ ПОЛЯ — через Lang.Field: встроенные («Название», «Контрагент») переводятся,
            // пользовательские остаются как их назвал человек.
            var name = HeaderLine(Lang.Field(field), bold: true, black: true, wrap: true);
            name.VerticalAlignment = VerticalAlignment.Center;
            System.Windows.Controls.Grid.SetRowSpan(name, 2);
            grid.Children.Add(name);
            return grid;
        }

        // Числовой столбец. Три уровня по вертикали:
        //   • метка комбинации (перекрёстный отчёт) — ПО ЦЕНТРУ всего места над измерителем;
        //   • измеритель (Остатки/Обороты) — ПРИЖАТ К НИЗУ, вплотную над строкой поля;
        //   • «строка поля» (Кол-во/Масса…) — самая нижняя (фиксированная высота, черта сверху).
        // СТРОКИ ЗАГОЛОВКА. Свойств в заголовке может быть несколько (два вынесенных, да ещё
        // приклеенные к ним), и каждое значение — СВОЯ строка шапки, с чертой под ней: они
        // относятся к разным свойствам, а слитым столбиком читались бы как перенос одной
        // подписи. Свойство одно — строка одна, и вид шапки прежний.
        var comboLines = string.IsNullOrEmpty(comboLine)
            ? System.Array.Empty<string>()
            : comboLine.Split('\n');
        var hasCombo = comboLines.Length > 0;
        if (hasCombo)
        {
            // СВОЙСТВО занимает ВСЁ место над измерителем (звёздная строка) и стои́т в нём по
            // центру, ИЗМЕРИТЕЛЬ — строка по содержимому, прижатая к «строке поля». Так все
            // «Остатки» стоя́т на одной высоте: раньше свойство занимало место по себе, а
            // измеритель центрировался в остатке — и у столбца с двустрочным именем он
            // оказывался ниже, чем у соседнего с однострочным.
            // Первая строка — звёздная: лишняя высота шапки уходит в неё, и подписи мер во всех
            // столбцах стоя́т на одной высоте. Остальные строки — по содержимому.
            for (var i = 0; i < comboLines.Length; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition
                {
                    Height = i == 0 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto
                });
            }

            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        else
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = GroupRowHeight });
        }

        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(FieldRowHeight) });

        var measureRow = hasCombo ? comboLines.Length : 0;
        var fieldRow = measureRow + 1;

        if (hasCombo)
        {
            // Вынесенное в заголовок свойство (метка комбинации) — ЧЁРНЫМ ЖИРНЫМ, по центру
            // своего места, перенос по словам (длинное значение уходит на вторую строку).
            // СКЛЕЙКА В ЗАГОЛОВКЕ — НЕСКОЛЬКО СТРОК ШАПКИ. Метка приходит переводами строки:
            // значение столбцового свойства, под ним — значения приклеенных к нему («Название»,
            // под ним «Цена»). Шапка вырастает ровно на число зависимых полей — строка Star
            // тянется по содержимому. Без склейки строка одна, и вид прежний.
            for (var i = 0; i < comboLines.Length; i++)
            {
                // ЗНАЧЕНИЕ ИЗ БАЗЫ — БЕЗ ПЕРЕВОДА: это данные учёта, а не надпись Системы.
                var line = HeaderLine(comboLines[i], bold: true, black: true, wrap: true);
                line.VerticalAlignment = VerticalAlignment.Center;

                // Черта под каждой строкой, кроме последней: под ней и так идёт черта «строки
                // поля», а лишняя удвоила бы линию.
                FrameworkElement comboCell = line;
                if (i < comboLines.Length - 1)
                {
                    comboCell = new Border
                    {
                        BorderBrush = new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0)),
                        BorderThickness = new Thickness(0, 0, 0, 1),
                        SnapsToDevicePixels = true,
                        UseLayoutRounding = true,
                        Child = line
                    };
                }

                System.Windows.Controls.Grid.SetRow(comboCell, i);
                grid.Children.Add(comboCell);
            }
        }

        // Измеритель — К НИЗУ: вплотную над «строкой поля», на одной высоте во всех столбцах.
        // ПО ЦЕНТРУ, А НЕ ПО НИЖНЕМУ КРАЮ. Подписи мер («←Остаток») жались к черте, а подписи
        // полей («Стоимость») стояли по центру своей строки — до одной и той же линии выходили
        // разные отступы. Обе строки теперь одной высоты (GroupRowHeight = FieldRowHeight) и обе
        // по центру: шапка читается двумя ровными полосами, и пустой полосы под мерой нет.
        var group = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        // Подписи остатков односло́жные и различаются одной стрелкой: «Остаток→» — на начало
        // периода, «←Остаток» — на конец. Если столбец сузить, стрелка обрежется первой,
        // поэтому смысл продублирован подсказкой (то же словами, что на странице настройки).
        group.ToolTip = groupLine1 switch
        {
            "Остаток→" => Lang.T("Остаток на начало периода"),
            "←Остаток" => Lang.T("Остаток на конец периода"),
            _ => null
        };
        // ПОДПИСИ МЕР — наши, из словаря.
        group.Children.Add(HeaderLine(Lang.T(groupLine1), bold: true, black: false));
        if (!string.IsNullOrEmpty(groupLine2))
        {
            group.Children.Add(HeaderLine(Lang.T(groupLine2), bold: true, black: false));
        }

        System.Windows.Controls.Grid.SetRow(group, measureRow);
        grid.Children.Add(group);

        // «Строка поля» снизу: сплошная верхняя черта (как линии таблицы), высота — по тексту.
        var field2 = HeaderLine(Abbrev(field), bold: false, black: true);
        field2.VerticalAlignment = VerticalAlignment.Center;

        var cell = new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xC0, 0xC0, 0xC0)),
            BorderThickness = new Thickness(0, 1, 0, 0),
            SnapsToDevicePixels = true,
            UseLayoutRounding = true,
            Child = field2,
            // ПОДСКАЗКА — ПОЛНОЕ НАЗВАНИЕ СОКРАЩЁННОГО ПОЛЯ (решение пользователя, 21.09.2026):
            // «К» – Количество и т. д. Фон прозрачный – подсказка ловится по всей ячейке, а не
            // только над буквой.
            Background = Brushes.Transparent,
            ToolTip = FieldTip(field)
        };
        System.Windows.Controls.Grid.SetRow(cell, fieldRow);
        grid.Children.Add(cell);

        return grid;
    }

    /// <summary>
    /// Строка шапки. ТЕКСТ ПРИХОДИТ УЖЕ ПЕРЕВЕДЁННЫМ — здесь его не трогают.
    ///
    /// Перевод одним местом отсюда пришлось убрать: через эту строку проходит вся шапка, но
    /// разного рода — наши подписи мер («Остаток→»), сокращения полей, ИМЕНА ПОЛЕЙ (а они
    /// бывают пользовательские) и ЗНАЧЕНИЯ ИЗ БАЗЫ, вынесенные в заголовок. Общий словарь
    /// переводил и последние два: поле, названное «Словарь» или «Все», в шапке отчёта
    /// становилось «Dictionary»/«All», а на странице настройки (там перевод идёт через
    /// Lang.Field) оставалось прежним — одно и то же в двух окнах звалось по-разному.
    /// Теперь каждое место переводит своё: см. вызовы MakeHeader.
    /// </summary>
    private static TextBlock HeaderLine(string text, bool bold, bool black, bool wrap = false) => new()
    {
        Text = text,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        TextAlignment = TextAlignment.Center,
        // Длинное значение, вынесенное в заголовок, ПЕРЕНОСИТСЯ на несколько строк (а не обрезается):
        // ширина столбца задаёт перенос, высоту шапки Auto/Star подстраивают под число строк.
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        Foreground = black ? Brushes.Black : new SolidColorBrush(Color.FromRgb(0xC7, 0x15, 0x85))
    };

    /// <summary>
    /// СОКРАЩЕНИЯ ЧИСЛОВЫХ ПОЛЕЙ В ШАПКЕ. В шапке отчёта они стоя́т в самой узкой строке, под
    /// каждым измерителем, и полными словами занимали бы больше места, чем сами числа. Полные
    /// названия с этими же сокращениями в скобках («Количество (К)») стоя́т в первом окне, где
    /// поля выбирают, — там и место есть, и смотрят туда осознанно.
    /// </summary>
    private static string Abbrev(string field) => field switch
    {
        // Сокращения — наши, переводятся словарём. ПРОЧЕЕ — имя поля: через Lang.Field, иначе
        // пользовательское название переписывалось бы общим словарём (см. HeaderLine).
        "Количество" => Lang.T("К"),
        "Масса" => Lang.T("М"),
        "Номинал" => Lang.T("Н"),
        "Стоимость" => Lang.T("Ст"),
        "Рабочее время" => Lang.T("Рв"),
        _ => Lang.Field(field)
    };

    /// <summary>Подсказка к сокращению поля в шапке (см. <see cref="Abbrev"/>); прочим полям – нет.</summary>
    private static string? FieldTip(string field) => field switch
    {
        "Количество" or "Масса" or "Номинал" or "Стоимость" or "Рабочее время" => Lang.T(field),
        _ => null
    };

    private void OnGridSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Выделение таблицы — это DataRowView; сопоставляем со строкой view-модели по позиции.
        if (_syncing)
        {
            return;
        }

        if (Vm is not null && Grid.SelectedIndex >= 0 && Grid.SelectedIndex < Vm.Rows.Count)
        {
            Vm.Selected = Vm.Rows[Grid.SelectedIndex];
        }
    }

    /// <summary>
    /// Двойной щелчок ПО СТРОКЕ — провал на уровень ниже.
    ///
    /// ТОЛЬКО ПО ЯЧЕЙКЕ. Событие двойного щелчка приходит и от шапки столбца, и от разделителя
    /// между столбцами: WPF отдаёт его даже тем, кто пометил щелчок обработанным. А шапку в
    /// этом окне как раз и щёлкают — по ней сортируют; два щелчка подряд (сортировка туда и
    /// обратно) попадали в двойной, и отчёт молча проваливался на уровень вниз.
    /// </summary>
    private void OnGridDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject src && !InsideCell(src))
        {
            return;
        }

        Vm?.DownCommand.Execute(null);
    }

    /// <summary>Щелчок пришёлся в ЯЧЕЙКУ таблицы (а не в шапку, разделитель или пустое поле)?</summary>
    private static bool InsideCell(DependencyObject source)
    {
        for (var node = source; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            // Строка целиком — тоже «по строке»: пустая полоса правее последнего столбца и
            // черта между строками принадлежат ей, а не ячейке, и провал по ним работал всегда.
            if (node is DataGridCell or DataGridRow)
            {
                return true;
            }

            if (node is System.Windows.Controls.Primitives.DataGridColumnHeader
                || node is System.Windows.Controls.Primitives.Thumb)
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>
    /// ГОРЯЧИЕ КЛАВИШИ ПОКАЗА СТРОК — ТОЛЬКО В ЭТОМ ОКНЕ (третьем): Ctrl+0 убирает/показывает
    /// строки с нулевыми значениями во всех числовых столбцах, Ctrl+Пробел — строки с пустым
    /// значением хотя бы в одном текстовом. Обе переставляют ТЕ ЖЕ галочки в окне настройки
    /// (см. BalanceReportViewModel.HideOptionsChanged): клавиша — это короткий путь к галочке,
    /// а не отдельный, живущий сам по себе режим показа.
    ///
    /// ЛОВИМ НА ПРЕДПРОСМОТРЕ (туннель) У КОРНЯ ОКНА. Иначе клавишу перехватила бы таблица
    /// (у Ctrl+Пробел в DataGrid своё значение — выделение столбца) или поле поиска.
    ///
    /// ЗАПАСНОЙ ПУТЬ. Главное место, где эти клавиши ловятся, — окно программы
    /// (MainWindow.OnWindowPreviewKeyDown): туда клавиша приходит ВСЕГДА, а сюда — только пока
    /// клавиатурный фокус внутри отчёта. Оттуда клавиша приходит помеченной обработанной, и
    /// сюда уже не попадает; этот обработчик остаётся на случай, когда отчёт показан не
    /// встроенным окном.
    /// </summary>
    private void OnViewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control || Vm is null)
        {
            return;
        }

        // Ноль и с основной клавиатуры, и с дополнительной: пользователь набирает цифры и там.
        if (e.Key is Key.D0 or Key.NumPad0)
        {
            e.Handled = true;
            Vm.ToggleHideZeroRowsCommand.Execute(null);
            return;
        }

        if (e.Key == Key.Space)
        {
            e.Handled = true;
            Vm.ToggleHideEmptyCommand.Execute(null);
        }
    }

    private void OnGridKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;

        // Ctrl+Стрелка вверх — подъём на уровень ВВЕРХ (как кнопка «▲»). Прежде то же делал
        // и Ctrl+Enter, но эта пара стала ОБЩЕЙ клавишей «нажать кнопку действия» на всех
        // экранах (MainWindow.OnWindowPreviewKeyDown), и держать её здесь за другое значило
        // бы завести единственное исключение из общего правила.
        if (ctrl && e.Key == Key.Up)
        {
            e.Handled = true;
            Vm?.UpCommand.Execute(null);
            return;
        }

        // Просто Enter (БЕЗ Ctrl) — провал на уровень вниз, в выбранную строку (как двойной
        // щелчок). Условие «без Ctrl» существенно: Ctrl+Enter — общая клавиша действия, и без
        // проверки она проваливалась бы вниз там, где на этом экране кнопки действия нет.
        if (!ctrl && e.Key == Key.Enter)
        {
            e.Handled = true;
            Vm?.DownCommand.Execute(null);
        }
    }

    private void OnPathClick(object sender, RoutedEventArgs e)
    {
        if (Vm is not null && sender is Button { Tag: int level })
        {
            Vm.GoToLevel(level);
        }
    }

    /// <summary>Сохранить отчёт в файл (общий механизм экспорта представления).</summary>
    private void OnSave(object sender, RoutedEventArgs e) => CurrentObjectsView.SaveReport(DataContext);
}
