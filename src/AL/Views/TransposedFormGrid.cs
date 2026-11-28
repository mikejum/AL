using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using AL.Services;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// ТАБЛИЦА РЕЖИМА «ФОРМА» ОТЧЁТОВ (общий механизм, 15.10.2026; прежде – код окна «Остатков и оборотов»): строит столбцы повёрнутой
/// таблицы (<see cref="TransposedForm"/>) в DataGrid. В разметке у таблицы два постоянных столбца – «Фаза» и «Измеритель»; слева от них
/// встают столбцы значений заголовка, справа – по столбцу на строку отчёта. Текущий столбец ведёт выбранную строку отчёта: модель
/// окна узнаёт его через <c>setColumn</c>, обратно – <see cref="SyncColumn"/>.
/// </summary>
public sealed class TransposedFormGrid
{
    private static readonly NegativeToRedBrushConverter NegRed = new();

    /// <summary>Родство столбца с текущим → фон ячейки (цвета те же, что у строк таблицы).</summary>
    private static readonly FormRelationBrushConverter FormRel = new();

    private readonly DataGrid _grid;
    private readonly FrameworkElement _owner;
    private readonly string _relationsPath;
    private readonly Action<int> _setColumn;
    private int _versionBuilt = -1;
    private bool _syncing;
    private readonly string? _widthsKey;
    private Action? _widthsRelease;

    /// <param name="relationsPath">Свойство модели окна с родством столбцов (<see cref="TransposedForm.Relations"/>).</param>
    /// <param name="setColumn">Текущий столбец значений сменился – номер среди столбцов значений (модель пересчитывает родство и
    /// выбирает строку отчёта).</param>
    /// <param name="widthsKey">Ключ запоминания ширин столбцов (стандарт – все таблицы, кроме окон действий; замечание пользователя, 17.10.2026:
    /// в форме столбцы – строки отчёта, их ширины не запоминались). Столбец значений – по подписи своей строки.</param>
    public TransposedFormGrid(DataGrid grid, FrameworkElement owner, string relationsPath, Action<int> setColumn, string? widthsKey = null)
    {
        _grid = grid;
        _owner = owner;
        _relationsPath = relationsPath;
        _setColumn = setColumn;
        _widthsKey = widthsKey;
        grid.CurrentCellChanged += OnCurrentCellChanged;
        grid.SelectionChanged += OnSelectionChanged;
    }

    /// <summary>Сколько столбцов значений заголовка вставлено слева.</summary>
    public int NameColumns { get; private set; }

    /// <summary>Постоянные столбцы перед столбцами значений: значения заголовка, «Фаза», «Измеритель».</summary>
    public int FixedColumns => 2 + NameColumns;

    /// <summary>Форма не показана – убрать столбцы значений (они привязаны к полям уже другой таблицы), при возврате собрать заново.</summary>
    public void Clear()
    {
        while (_grid.Columns.Count > FixedColumns)
        {
            _grid.Columns.RemoveAt(_grid.Columns.Count - 1);
        }

        _versionBuilt = -1;
    }

    /// <summary>Собрать столбцы по форме (дважды одно и то же не собирает); затем – <paramref name="afterBuilt"/> отложенно.</summary>
    public void Build(TransposedForm form, Action? afterBuilt = null)
    {
        if (form.Version == _versionBuilt)
        {
            return;
        }

        _versionBuilt = form.Version;

        // СТОЛБЦЫ ЗНАЧЕНИЙ ЗАГОЛОВКА – пересобираются вместе со столбцами значений (меняются при провале и смене настроек).
        while (NameColumns > 0)
        {
            _grid.Columns.RemoveAt(0);
            NameColumns--;
        }

        foreach (var n in form.NameColumns)
        {
            _grid.Columns.Insert(NameColumns, new DataGridTextColumn
            {
                Header = Lang.Field(n.Caption),
                Binding = new Binding("[" + n.Key + "]"),
                Width = DataGridLength.Auto,
                MinWidth = 140,
                ElementStyle = (Style?)_owner.TryFindResource(n.RightAlign ? "FormNameCellRight" : "FormNameCell")
            });
            NameColumns++;
        }

        while (_grid.Columns.Count > FixedColumns)
        {
            _grid.Columns.RemoveAt(_grid.Columns.Count - 1);
        }

        var index = -1;
        foreach (var c in form.Columns)
        {
            index++;

            // Числа – вправо, отрицательные ярко-красным; на выделенной строке – белым (как в таблице).
            var style = new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
            style.Setters.Add(new Setter(TextBlock.PaddingProperty, new Thickness(6, 0, 8, 0)));
            style.Setters.Add(new Setter(TextBlock.ForegroundProperty,
                new Binding("Text") { RelativeSource = new RelativeSource(RelativeSourceMode.Self), Converter = NegRed }));
            SelectedText.WhiteOnSelection(style);

            // ПОДСВЕТКА СТОЛБЦА: фон – из общего списка родства модели окна, номер своего столбца – параметром.
            var cellStyle = new Style(typeof(DataGridCell));
            cellStyle.Setters.Add(new Setter(DataGridCell.BackgroundProperty,
                new Binding("DataContext." + _relationsPath)
                {
                    RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor) { AncestorType = typeof(DataGrid) },
                    Converter = FormRel,
                    ConverterParameter = index
                }));

            // Свой фон перекрыл бы подсветку выделения – возвращаем её (активное – синим, потерявшее фокус – светло-серым).
            var selectedActive = new MultiTrigger();
            selectedActive.Conditions.Add(new Condition(DataGridCell.IsSelectedProperty, true));
            selectedActive.Conditions.Add(new Condition(Selector.IsSelectionActiveProperty, true));
            selectedActive.Setters.Add(new Setter(DataGridCell.BackgroundProperty, SystemColors.HighlightBrush));
            cellStyle.Triggers.Add(selectedActive);

            var selectedInactive = new MultiTrigger();
            selectedInactive.Conditions.Add(new Condition(DataGridCell.IsSelectedProperty, true));
            selectedInactive.Conditions.Add(new Condition(Selector.IsSelectionActiveProperty, false));
            selectedInactive.Setters.Add(new Setter(DataGridCell.BackgroundProperty, SystemColors.InactiveSelectionHighlightBrush));
            cellStyle.Triggers.Add(selectedInactive);

            _grid.Columns.Add(new DataGridTextColumn
            {
                CellStyle = cellStyle,
                Binding = new Binding("[" + c.Key + "]"),
                // Подпись переносится по словам: значение строки бывает длинным, а обрезать его нельзя – по нему читают столбец.
                Header = new TextBlock { Text = c.Caption, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center },
                Width = new DataGridLength(110),
                SortMemberPath = "строка: " + c.Caption,   // ключ запоминаемой ширины (сортировки у формы нет)
                MinWidth = GridColumns.MinAny,
                CanUserSort = false,
                ElementStyle = style
            });
        }

        // ШИРИНЫ ЗАПОМИНАЮТСЯ (17.10.2026): применить сохранённые и следить за правкой – заново на каждый набор столбцов.
        if (_widthsKey is not null)
        {
            _widthsRelease?.Invoke();
            _widthsRelease = GridStatePersistence.Track(_grid, _widthsKey);
        }

        if (afterBuilt is not null)
        {
            // Строки формы добавляются сразу после столбцов – без задержки ставить курсор было бы некуда.
            _owner.Dispatcher.BeginInvoke(afterBuilt, System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    /// <summary>Поставить запись (первую, если своей нет) и текущий столбец значений <paramref name="index"/>.</summary>
    public void SyncPosition(int index)
    {
        if (_grid.Items.Count > 0 && _grid.SelectedIndex < 0)
        {
            _grid.SelectedIndex = 0;
        }

        SyncColumn(index);
    }

    /// <summary>Текущий столбец формы – за выбранной строкой отчёта (номер среди столбцов значений).</summary>
    public void SyncColumn(int index)
    {
        if (_syncing)
        {
            return;
        }

        var colIndex = index + FixedColumns;
        if (index < 0 || colIndex >= _grid.Columns.Count)
        {
            return;
        }

        var column = _grid.Columns[colIndex];

        // Подсветку ставим всегда: пересборка формы её сбрасывает.
        _setColumn(index);

        if (ReferenceEquals(_grid.CurrentCell.Column, column))
        {
            return;
        }

        var item = _grid.CurrentCell.Item;
        if (item is null || item == CollectionView.NewItemPlaceholder || _grid.Items.IndexOf(item) < 0)
        {
            item = _grid.Items.Count > 0 ? _grid.Items[0] : null;
        }

        if (item is null)
        {
            return;
        }

        _syncing = true;
        try
        {
            _grid.CurrentCell = new DataGridCellInfo(item, column);
            _grid.ScrollIntoView(item, column);
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>Запись формы сменилась – показать её; курсор ячейки – на неё, столбец тот же.</summary>
    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_grid.SelectedItem is not { } row)
        {
            return;
        }

        _grid.ScrollIntoView(row);
        var column = _grid.CurrentCell.Column;
        if (column is not null && !ReferenceEquals(_grid.CurrentCell.Item, row))
        {
            _syncing = true;
            try
            {
                _grid.CurrentCell = new DataGridCellInfo(row, column);
            }
            finally
            {
                _syncing = false;
            }
        }
    }

    /// <summary>Текущая ячейка сменилась – модели номер столбца значений (на столбцах подписей подсветку не снимаем).</summary>
    private void OnCurrentCellChanged(object? sender, EventArgs e)
    {
        if (_syncing)
        {
            return;
        }

        var column = _grid.CurrentCell.Column;
        var idx = column is null ? -1 : _grid.Columns.IndexOf(column) - FixedColumns;
        if (idx >= 0)
        {
            _setColumn(idx);
        }
    }
}
