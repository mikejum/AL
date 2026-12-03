using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AL.Services;
using AL.Data;
using AL.ViewModels;

namespace AL.Views;

/// <summary>Одна добавляемая запись: поля записи и строка справочника-источник.</summary>
public sealed class ObjectTab : INotifyPropertyChanged
{
    private string _title;

    public ObjectTab(List<FieldEntry> fields, DataRowView? source, string title, bool isAdd = false)
    {
        Fields = fields;
        Source = source;
        _title = title;
        IsAdd = isAdd;
    }


    public List<FieldEntry> Fields { get; }

    /// <summary>
    /// Строка справочника, из которой запись создана (null — запись новая). По ней при
    /// записи находят объект справочника.
    /// </summary>
    public DataRowView? Source { get; }

    /// <summary>
    /// Запись добавлена пользователем прямо в панели, а не пришла из справочника.
    /// Сейчас нигде не читается, но хранится вместе с записью: панель одна на добавление
    /// и на правку, и различать их приходится.
    /// </summary>
    public bool IsAdd { get; }

    public string Title
    {
        get => _title;
        set
        {
            if (_title != value)
            {
                _title = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// Встроенная форма добавления записей: одна запись показывается формой (таблица
/// «Поле/Значение») с навигацией по записям и кнопкой добавления новой. Необязательный
/// «уровень операции» (строки под формой) используется при добавлении объектов
/// (дата регистрации, общий комментарий и т.п.). Показывается в правом окне через
/// <see cref="IShellHost"/>; по «ОК»/«Отмене» окно закрывается.
/// </summary>
public partial class TabbedAddPanel : UserControl, AL.ViewModels.IWorkTimeAware, IGiveWindow
{
    private readonly IShellHost _host;
    private readonly IDialogService _dialog;
    private readonly List<ObjectTab> _records = new();

    /// <summary>Спрашивать ли подтверждение при выходе с несохранёнными изменениями (справочники).</summary>
    private bool _confirmDiscard;

    /// <summary>Снимок значений полей на момент открытия — для сравнения при выходе.</summary>
    private string _initialSnapshot = string.Empty;
    private readonly Func<List<FieldEntry>> _newFields;
    private readonly string _requiredField;
    private readonly IReadOnlyList<FieldEntry> _opFields;
    private readonly IReadOnlyList<FieldEntry> _extraFields;
    private readonly bool _readOnlyObjects;

    /// <summary>Что делать по «ОК»: записи и свойства уровня операции.</summary>
    private readonly Func<IReadOnlyList<(IReadOnlyList<FieldEntry> Fields, DataRowView? Source)>,
        IReadOnlyList<FieldEntry>, bool> _commit;

    /// <summary>
    /// Одна запись: правка, а не добавление. Тогда нет ни навигации по записям, ни
    /// ярлыка «Было» (у переименования нет ни расхода, ни прихода), а в сообщениях не
    /// нумеруются записи.
    /// </summary>
    private readonly bool _singleRecord;

    /// <summary>
    /// Разрешены ли добавление/удаление записей прямо в панели (кнопки «+»/«корзина» и
    /// клавиша Ins). При множественной ПРАВКЕ они не нужны: набор записей задан выбором
    /// в таблице, панель только листает их и правит. Навигация при этом остаётся.
    /// </summary>
    private readonly bool _allowRecordAddRemove;

    /// <summary>
    /// Поиск объекта в справочнике по названию: если объект уже есть, его свойства
    /// показываются только для чтения. Null — проверка не нужна.
    /// </summary>
    private readonly Func<string, IReadOnlyDictionary<string, string>?>? _catalogLookup;

    /// <summary>
    /// ТОЛЬКО «Добавить»: по выбранному названию оставить редактируемым лишь то числовое поле,
    /// которым учитывается объект, остальные — «только чтение». Возвращает поле для установки
    /// курсора (редактируемое числовое у существующего объекта) либо null. Null-колбэк — приём
    /// не нужен (справочники и прочие окна панели).
    /// </summary>
    private readonly Func<IReadOnlyList<FieldEntry>, string, FieldEntry?>? _applyNumericType;

    /// <summary>
    /// Строка «Работа выполнена» уровня операции (null — её нет: справочники, правка записи).
    /// Хранится САМИМ ОБЪЕКТОМ: искать её по имени нельзя, у пользователя может быть
    /// свойство операции с тем же названием.
    /// </summary>
    private readonly FieldEntry? _labourField;

    /// <summary>Строка «Работа выполнена» целиком — её показ переключается на ходу
    /// (Shift+Ctrl+W). Пусто — окно к рабочему времени отношения не имеет (справочники).</summary>
    private readonly AL.ViewModels.LabourField? _labour;

    /// <summary>Текущая запись.</summary>
    private int _index;
    private FormFieldFocus _recordFormFocus = null!;
    private readonly string? _viewModeKey;

    public TabbedAddPanel(
        IShellHost host,
        IDialogService dialog,
        string header,
        List<ObjectTab> records,
        Func<List<FieldEntry>> newFields,
        string requiredField,
        IReadOnlyList<FieldEntry>? operationFields,
        Func<IReadOnlyList<(IReadOnlyList<FieldEntry> Fields, DataRowView? Source)>,
            IReadOnlyList<FieldEntry>, bool> commit,
        bool singleRecord = false,
        Func<string, IReadOnlyDictionary<string, string>?>? catalogLookup = null,
        string? fieldColumnHeader = null,
        string? okText = null,
        bool hideTabs = false,
        bool allowRecordAddRemove = true,
        Func<IReadOnlyList<FieldEntry>, string, FieldEntry?>? applyNumericType = null,
        string helpTopic = "Добавить",
        bool confirmDiscard = false,
        FieldEntry? focusField = null,
        FieldEntry? labourField = null,
        AL.ViewModels.LabourField? labour = null,
        bool tableView = false,
        string? viewModeKey = null,
        Action<bool>? exchangeChanged = null,
        string? valueColumnHeader = null,
        OperationBreakdownViewModel? readOnlyObjects = null,
        IReadOnlyList<FieldEntry>? extraFields = null,
        bool focusNumber = false)
    {
        InitializeComponent();
        _focusNumber = focusNumber;
        _exchangeChanged = exchangeChanged;
        _recordFormFocus = new FormFieldFocus(RecordGrid);

        // Тема помощи: у операции «Добавить» — «Добавить», у справочников — «Редактирование
        // таблиц справочников» (задаётся вызывающей стороной).
        HelpIcon.Topic = helpTopic;
        if (!singleRecord && !hideTabs) ConfigureAddColors();
        _confirmDiscard = confirmDiscard;
        _viewModeKey = viewModeKey;

        _host = host;
        _dialog = dialog;
        _newFields = newFields;
        _requiredField = requiredField;
        _opFields = operationFields ?? Array.Empty<FieldEntry>();
        _extraFields = extraFields ?? Array.Empty<FieldEntry>();
        _readOnlyObjects = readOnlyObjects is not null;
        _commit = commit;
        _singleRecord = singleRecord;
        _allowRecordAddRemove = allowRecordAddRemove;
        _catalogLookup = catalogLookup;
        _applyNumericType = applyNumericType;
        _focusField = focusField;

        _baseHeader = header;
        HeaderText.Text = Lang.T(header);

        _records.AddRange(records);
        foreach (var rec in _records)
        {
            HookObjectNameField(rec); // мгновенная реакция на смену «Названия» (см. метод)
            HookCounterparty(rec);
        }

        // ОТКРЫТЬСЯ НА ЗАПИСИ ПОЛЯ КУРСОРА. Окно, открытое ради одного поля, может получить его
        // не из первой записи (синонимы: «Изменить» ведёт к выбранному, «Добавить» — к новой,
        // последней) — тогда показываем ту запись, где это поле и лежит.
        if (focusField is not null)
        {
            var at = _records.FindIndex(r => r.Fields.Contains(focusField));
            if (at > 0)
            {
                _index = at;
            }
        }

        // Исходные значения — чтобы при выходе понять, были ли изменения (для справочников).
        _initialSnapshot = Snapshot();

        OpGrid.ItemsSource = _opFields;
        HookSender();
        OpGrid.Visibility = _opFields.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ExtraGrid.ItemsSource = _extraFields;
        ExtraFieldsHost.Visibility = _extraFields.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (readOnlyObjects is not null)
        {
            BeforeTab.Content = new CurrentObjectsView { DataContext = readOnlyObjects.Expense.Objects };
            AfterTab.Content = new CurrentObjectsView { DataContext = readOnlyObjects.Income.Objects };
        }

        // Заголовок столбца полей задаётся снаружи: в справочниках это «Свойства».
        if (!string.IsNullOrEmpty(fieldColumnHeader) && RecordGrid.Columns.Count > 0)
        {
            RecordGrid.Columns[0].Header = Lang.T(fieldColumnHeader);
        }
        if (!string.IsNullOrEmpty(valueColumnHeader) && RecordGrid.Columns.Count > 1)
        {
            RecordGrid.Columns[1].Header = Lang.T(valueColumnHeader);
        }

        // Надпись кнопки записи задаётся снаружи: при правке — «Изменить», а не «Добавить».
        if (!string.IsNullOrEmpty(okText))
        {
            OkButton.Content = Lang.T(okText);
        }

        // Ярлыки «Было»/«Станет» уместны, когда панель работает КАК ОКНО ОПЕРАЦИИ —
        // добавляет объекты. При правке одной записи они бессмысленны, как и навигация
        // по записям.
        // Убрать полосу ярлыков «Было»/«Станет» (для записи справочника они лишние).
        // singleRecord дополнительно убирает панель записей (правка одной записи);
        // hideTabs её ОСТАВЛЯЕТ — множественное добавление с плюсиком/корзиной и навигацией.
        if (singleRecord || hideTabs)
        {
            Tabs.Items.Remove(BeforeTab);
            Tabs.SelectedIndex = 0;
            Tabs.Template = (ControlTemplate)FindResource("HeaderlessTabs");
        }

        if (singleRecord)
        {
            RecordBar.Visibility = Visibility.Collapsed;
        }
        else if (Tabs.Items.Contains(BeforeTab))
        {
            // «БЫЛО» В «ДОБАВИТЬ» ВСЕГДА ПУСТО (решение пользователя, 25.09.2026): кнопки записей
            // и навигация там ни к чему – на этом ярлыке полоса записей прячется. Смена ярлыка
            // приходит и от таблиц внутри (их SelectionChanged всплывает) – слушаем только сами ярлыки.
            Tabs.SelectionChanged += (_, e) =>
            {
                if (ReferenceEquals(e.OriginalSource, Tabs))
                {
                    RecordBar.Visibility = _readOnlyObjects || ReferenceEquals(Tabs.SelectedItem, BeforeTab)
                        ? Visibility.Collapsed
                        : Visibility.Visible;
                }
            };
        }

        // Множественная правка: полоса записей есть (навигация нужна), но добавлять и
        // удалять записи нельзя — их набор задан выбором в таблице.
        if (!_allowRecordAddRemove)
        {
            RecordEditButtons.Visibility = Visibility.Collapsed;
        }

        // От дат зависит контрагент плановых объектов; подпись добавления сохраняется.
        foreach (var f in _opFields)
        {
            if (string.Equals(f.Name, "Момент регистрации", StringComparison.OrdinalIgnoreCase)
                || string.Equals(f.Name, "Момент операции", StringComparison.OrdinalIgnoreCase))
            {
                f.PropertyChanged += OnDateFieldChanged;
            }
        }

        // ВЛОЖЕННЫЙ ТРУД: строка уровня операции «Работа выполнена» делится ПОРОВНУ между записями,
        // и доля показывается в запертом поле «Рабочее время» каждой записи. Строку получаем
        // САМИМ ОБЪЕКТОМ, а не ищем по имени: пользователь волен завести свойство операции с
        // тем же названием, и по имени нашлось бы оно, а не наша строка.
        _labourField = labourField;
        _labour = labour;
        if (_labourField is not null)
        {
            _labourField.PropertyChanged += OnLabourFieldChanged;
        }

        ShowCurrent();
        RedistributeWork();
        UpdatePlannedHeader();

        // Начальный курсор при открытии окна: у существующего объекта — на его редактируемое
        // числовое поле (название уже выбрано), у нового — на первое доступное поле. Отложено
        // на Loaded: до показа окна таблица ещё не готова принять курсор.
        // ⚠️ НЕ ПОСЛЕ СООБЩЕНИЯ ОБ ОШИБКЕ. Сообщение показывается тем же встроенным окном, и по
        // его закрытии панель загружается заново — Loaded приходит ещё раз. Начальный курсор
        // тогда мелькал на первом поле и лишь потом уступал ошибочному (замечено пользователем:
        // «фокус становится, но соскакивает»). Пока висит просьба встать на ошибочное поле,
        // начального курсора не ставим.
        Loaded += (_, _) =>
        {
            if (!_focusPending)
            {
                FocusCurrent();
            }
        };

        // При открытии с НЕСКОЛЬКИМИ записями мигнуть счётчиком (как мигают таблицы) —
        // сразу видно, что добавляется не одна запись. У правки одной записи полосы нет.
        if (!_singleRecord && _records.Count > 1)
        {
            Loaded += (_, _) => FlashEffects.PulseHighlight(CountFlashBox);
        }

        // НАЧАЛЬНЫЙ ВИД – ТАБЛИЦА, если о ней просили (окно цены новых названий при нескольких записях).
        ModeToggle.IsForm = (viewModeKey == "op:add" && _records.Count == 1)
            || (viewModeKey is null ? !tableView
                : UserSettings.Current.GetFormMode(viewModeKey, fallback: !tableView));
        _ready = true;
        if (!ModeToggle.IsForm)
            ApplyMode();
    }

    /// <summary>
    /// ПЕРЕКЛЮЧАТЕЛЬ «ТАБЛИЦА/ФОРМА». Нажат — форма (поля записи сверху вниз), отжат —
    /// таблица (записи строками, поля столбцами), как во всех окнах операций.
    ///
    /// Правка идёт в ТЕ ЖЕ поля: строки таблицы держат те же <c>FieldEntry</c>, что показывает
    /// форма, — переключение вида ничего не переносит и ничего не теряет.
    /// </summary>
    private void OnModeChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready)
            return;

        ApplyMode();
        if (_viewModeKey is { } key)
            UserSettings.Current.SetFormMode(key, ModeToggle.IsForm);
    }

    /// <summary>
    /// ⚠️ ПАНЕЛЬ ГОТОВА? Начальное <c>IsChecked="True"</c> переключателя поднимает событие
    /// ПРЯМО ВО ВРЕМЯ РАЗБОРА РАЗМЕТКИ — раньше, чем тело конструктора наполнит список
    /// записей. Обработчик тогда лез в пустой список и валил окно
    /// (ArgumentOutOfRangeException при открытии второго окна «Добавить»).
    /// </summary>
    private bool _ready;

    private void ConfigureAddColors()
    {
        ExecutionPalette.SetSide(BeforeTab, ExecutionSide.Before);
        ExecutionPalette.SetSide(AfterTab, ExecutionSide.After);
    }

    private void ApplyMode()
    {
        // ОТКРЫТЫЙ РЕДАКТОР ЗАКРЫВАЕМ ДО СМЕНЫ ВИДА: набранное в ячейке должно попасть в поле,
        // а не пропасть вместе со спрятанной таблицей.
        CommitRecordEdit();

        var form = ModeToggle.IsForm;
        if (!form)
        {
            // НАПОЛНЯЕМ ДО ПОКАЗА: столбцы и строки задаются, пока таблица ещё скрыта.
            // Менять состав столбцов у показанной, но ни разу не размеченной таблицы WPF не
            // любит — на этом он и спотыкается.
            FillTable(force: true);
        }

        RecordGrid.Visibility = form ? Visibility.Visible : Visibility.Collapsed;
        RecordTable.Visibility = form ? Visibility.Collapsed : Visibility.Visible;

        if (form)
        {
            // Возвращаемся в форму — курсор на то же поле, где стояли: вид сменился, а
            // запись та же.
            FocusCurrent();
            return;
        }

        // ТАБЛИЦА: курсор в правку, как и в форме. ОТЛОЖЕННО — только что показанная таблица
        // к этому мигу ещё не размечена, и ставить в неё курсор некуда.
        Dispatcher.BeginInvoke(
            new Action(() => { if (_focusNumber) FocusCurrent(); else EditFlow.FocusFirstValue(this); }),
            DispatcherPriority.Background);
    }

    /// <summary>
    /// Наполнить таблицу: столбцы — по полям текущей записи (у всех записей они одни и те же),
    /// строки — по записи на строку. Зовётся при каждом изменении набора записей: добавили
    /// запись или выбросили — в таблице должно стать столько же строк.
    ///
    /// <paramref name="force"/> — наполнить, даже пока таблица скрыта: так её готовят к показу
    /// (см. ApplyMode). Без него в виде «Форма» работы не делается: показывать нечему.
    /// </summary>
    private void FillTable(bool force = false)
    {
        if (!_ready || _records.Count == 0)
        {
            return;
        }

        if (!force && RecordTable.Visibility != Visibility.Visible)
        {
            return;
        }

        var at = Math.Clamp(_index, 0, _records.Count - 1);
        FieldTable.SetFields(RecordTable, _records[at].Fields);
        RecordTable.ItemsSource = FieldTable.Rows(
            _records.Select(r => (IReadOnlyList<FieldEntry>)r.Fields));

        // Текущая запись — она же выделенная строка: листание внизу и таблица показывают
        // одно и то же, и разойтись им нельзя.
        RecordTable.SelectedIndex = at;
    }

    /// <summary>
    /// Выбрали строку в таблице — это и есть переход к другой записи: счётчик внизу и
    /// таблица показывают одно и то же, и разойтись им нельзя. Полного ShowCurrent здесь не
    /// делаем: он перезаполнил бы таблицу и сбросил бы только что сделанный выбор.
    /// </summary>
    private void OnRecordTableSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RecordTable.SelectedIndex < 0 || RecordTable.SelectedIndex >= _records.Count)
        {
            return;
        }

        _index = RecordTable.SelectedIndex;
        PositionText.Text = $"{_index + 1} / {_records.Count}";
        UpdateNavButtons();
    }


    /// <summary>
    /// ПРИТУХАНИЕ КНОПОК НАВИГАЦИИ: на первой записи недоступны «первая»/«предыдущая», на
    /// последней — «следующая»/«последняя». Правило Системы общее для всех окон; здесь
    /// доступность задаётся прямо, а не через CanExecute: кнопки полосы записей — обработчики
    /// нажатия, а не команды (панель работает без модели).
    /// </summary>
    private void UpdateNavButtons()
    {
        var back = _records.Count > 0 && _index > 0;
        var forward = _records.Count > 0 && _index < _records.Count - 1;
        FirstBtn.IsEnabled = back;
        PrevBtn.IsEnabled = back;
        NextBtn.IsEnabled = forward;
        LastBtn.IsEnabled = forward;
    }

    private void ShowCurrent()
    {
        if (_readOnlyObjects)
        {
            RecordBar.Visibility = Visibility.Collapsed;
            return;
        }
        if (_index < 0)
        {
            _index = 0;
        }

        if (_index >= _records.Count)
        {
            _index = _records.Count - 1;
        }

        var fields = _records[_index].Fields;
        SizeRecordLabelColumn(fields);
        RecordGrid.ItemsSource = fields;
        PositionText.Text = $"{_index + 1} / {_records.Count}";
        AdjustCharacteristics(_records[_index], showMessage: false);
        // Доступность числовых полей по типу выбранного объекта — но без переноса курсора
        // (просто показываем запись, пользователь ещё не «выбирал» название вручную).
        ApplyNumericType(_records[_index], focus: false);
        FillTable();
        UpdateNavButtons();
    }

    private void SizeRecordLabelColumn(IEnumerable<FieldEntry> fields)
    {
        if (RecordGrid.Columns[0] is not DataGridTextColumn { Width.IsAuto: true } column)
            return;

        // Звёздочный столбец получает остаток ширины уже при первой раскладке формы.
        var label = new TextBlock
        {
            Style = column.ElementStyle,
            FontFamily = RecordGrid.FontFamily,
            FontSize = RecordGrid.FontSize
        };
        var space = new Size(double.PositiveInfinity, double.PositiveInfinity);
        var width = column.MinWidth;
        foreach (var text in fields.Select(field => Lang.Field(TraitTooltipConverter.ShortOf(field.Name))
                         + (ExecutionRequiredFields.IsRequired(field.Name, UserSettings.Current.ForceCostCalculation) ? " *" : string.Empty))
                     .Prepend(column.Header?.ToString() ?? string.Empty))
        {
            label.Text = text;
            label.Measure(space);
            width = Math.Max(width, label.DesiredSize.Width + 1);
        }
        column.Width = new DataGridLength(Math.Ceiling(width));
    }

    /// <summary>
    /// ТОЛЬКО «Добавить»: сделать редактируемым лишь «своё» числовое поле объекта (по типу
    /// существующего), остальные — «только чтение». При <paramref name="focus"/> курсор
    /// переносится на редактируемое числовое поле (название уже выбрано).
    /// </summary>
    private FieldEntry? ApplyNumericType(ObjectTab tab, bool focus, bool afterUserEdit = false)
    {
        if (_applyNumericType is null)
        {
            return null;
        }

        var nameField = tab.Fields.FirstOrDefault(
            f => string.Equals(f.Name, _requiredField, StringComparison.OrdinalIgnoreCase));
        var name = nameField?.Value?.Trim() ?? string.Empty;

        var focusField = _applyNumericType(tab.Fields, name);

        if (focus && focusField is not null)
        {
            // Курсор ставим тем же надёжным путём, что и обычно (с RecordGrid.Focus()):
            // без фокуса на таблице BeginEdit открывался «вхолостую», и курсор оставался на «Названии».
            FocusRecordValueCell(focusField, afterUserEdit);
        }

        return focusField;
    }

    /// <summary>
    /// Поставить курсор для текущей записи: у СУЩЕСТВУЮЩЕГО объекта — на его редактируемое
    /// числовое поле (его возвращает ApplyNumericType; «Стоимость» туда не входит), у нового
    /// объекта / записи справочника — на первое доступное поле.
    /// </summary>
    private void FocusCurrent()
    {
        if (_readOnlyObjects)
        {
            if (_opFields.FirstOrDefault(f => !f.IsReadOnly) is { } field)
                FocusOperationField(field);
            return;
        }
        // ВИД «ТАБЛИЦА»: форма скрыта, и ставить курсор в неё некуда. Отмечаем текущую
        // запись строкой таблицы — курсор пользователь ставит сам, щелчком по нужной ячейке.
        if (RecordTable.Visibility == Visibility.Visible)
        {
            RecordTable.SelectedIndex = Math.Clamp(_index, 0, Math.Max(0, _records.Count - 1));
            if (_focusNumber)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    var column = RecordTable.Columns.FirstOrDefault(c => Lang.Ru(c.Header as string) == "Число");
                    if (column is not null) EditFlow.FocusCell(RecordTable, RecordTable.SelectedItem, column);
                }), DispatcherPriority.Background);
            return;
        }

        // ApplyNumericType(focus:false) только выставляет доступность полей и ВОЗВРАЩАЕТ поле-
        // измеритель (или null). Сам курсор ставит FocusRecordValueCell (с фокусом на таблице).
        // Поле курсора, заданное СНАРУЖИ, старше: окно могли открыть ради одного определённого
        // поля (валюта нового денежного объекта, его цена) — на него и встаём.
        var numeric = ApplyNumericType(_records[_index], focus: false);
        FocusRecordValueCell(_focusField ?? (_focusNumber
            ? _records[_index].Fields.FirstOrDefault(f => f.IsUnitNumber && !f.IsReadOnly && !f.IsHidden) ?? numeric
            : numeric));
    }

    /// <summary>
    /// Поле, на которое ставится курсор при открытии окна, если оно задано снаружи. Нужно
    /// окнам, открытым РАДИ ОДНОГО ПОЛЯ: правка валюты только что созданного денежного объекта
    /// и его цены. Пусто — курсор по общему правилу (первое доступное поле).
    /// </summary>
    private readonly FieldEntry? _focusField;
    private readonly bool _focusNumber;

    /// <summary>Поле — пользовательская свойство объекта (столбец справочника,
    /// кроме названия, значков «Сч»/«Вщ» и числовых полей).</summary>
    private bool IsCharacteristic(FieldEntry f)
        => string.IsNullOrEmpty(f.IconKind) && !f.IsNumeric && !f.IsObjectLevel   // место хранения – у объекта (11.10.2026)
           && !string.Equals(f.Name, _requiredField, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Привести свойства к состоянию по «Названию»: если объект уже есть в
    /// справочнике — они read-only и берутся из справочника (правка только оттуда);
    /// если объекта нет — редактируемы (запишутся при добавлении). Если пользователь
    /// успел изменить свойство, а затем ввёл существующее название —
    /// <paramref name="showMessage"/> выводит уведомление о восстановлении значений.
    /// </summary>
    private void AdjustCharacteristics(ObjectTab tab, bool showMessage)
    {
        if (_catalogLookup is null)
        {
            return;
        }

        var chars = tab.Fields.Where(IsCharacteristic).ToList();
        if (chars.Count == 0)
        {
            return;
        }

        var nameField = tab.Fields.FirstOrDefault(
            f => string.Equals(f.Name, _requiredField, StringComparison.OrdinalIgnoreCase));
        var name = nameField?.Value?.Trim() ?? string.Empty;

        var catalog = name.Length > 0 ? _catalogLookup(name) : null;

        if (catalog is not null)
        {
            // Объект есть в справочнике — свойства только для чтения.
            var edited = false;
            foreach (var f in chars)
            {
                var catalogValue = catalog.TryGetValue(f.Name, out var v) ? v : string.Empty;
                if (showMessage && !string.Equals((f.Value ?? string.Empty).Trim(), catalogValue,
                        StringComparison.OrdinalIgnoreCase))
                {
                    edited = true;
                }

                f.Value = catalogValue;
                f.IsReadOnly = true;
            }

            if (edited)
            {
                // Модальное сообщение — ОТЛОЖЕННО: этот метод вызывается синхронно во время
                // CommitEdit таблицы (мгновенная реакция на смену «Названия»), а модальное окно
                // там запустило бы вложенный цикл сообщений посреди фиксации правки. Отпускаем поток.
                Dispatcher.BeginInvoke(new Action(() => _dialog.ShowMessage(
                    "Свойства существующих объектов доступны для редактирования лишь "
                        + "из Справочника. Первоначальные значения восстановлены.")), DispatcherPriority.Background);
            }
        }
        else
        {
            // Нового объекта в справочнике нет — свойства можно вводить.
            foreach (var f in chars)
            {
                f.IsReadOnly = false;
            }
        }
    }

    /// <summary>
    /// Реагировать на смену «Названия» СРАЗУ — по изменению значения поля, а не по завершению
    /// правки ячейки. EditFlow, шагая вниз, вычисляет следующее редактируемое поле сразу после
    /// CommitEdit; отложенная (Background) настройка доступности не успевала — свойства
    /// оставались «только чтение», и курсор перескакивал через них на число. Значение «Названия»
    /// фиксируется в CommitEdit СИНХРОННО (UpdateSource), поэтому здесь доступность свойств
    /// выставляется ДО того, как EditFlow выберет следующее поле. Только для «Добавить»
    /// (там, где свойства зависят от справочника).
    /// </summary>
    private void HookObjectNameField(ObjectTab tab)
    {
        if (_catalogLookup is null)
        {
            return;
        }

        var nameField = tab.Fields.FirstOrDefault(
            f => string.Equals(f.Name, _requiredField, StringComparison.OrdinalIgnoreCase));
        if (nameField is null)
        {
            return;
        }

        nameField.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(FieldEntry.Value))
            {
                return;
            }

            // Только для показываемой сейчас записи (у прочих название не меняется).
            if (_index < 0 || _index >= _records.Count || !ReferenceEquals(_records[_index], tab))
            {
                return;
            }

            AdjustCharacteristics(tab, showMessage: false); // без сообщения (решение пользователя)
            ApplyNumericType(tab, focus: false); // доступность чисел без переноса курсора
        };
    }

    /// <summary>Правка «Названия» завершена — пересчитать доступность свойств.</summary>
    private void OnRecordCellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
    {
        // Пересчёт долей труда по правке чисел снят: денежная запись получает долю наравне с
        // прочими (запрет снят, решение пользователя, 30.09.2026), и от чисел доля не зависит.
        if (e.EditAction == DataGridEditAction.Commit
            && e.Row?.Item is FieldEntry f
            && string.Equals(f.Name, _requiredField, StringComparison.OrdinalIgnoreCase))
        {
            var tab = _records[_index];
            Dispatcher.BeginInvoke(new Action(() =>
            {
                AdjustCharacteristics(tab, showMessage: false); // без сообщения (решение пользователя)
                // Название выбрано → доступность числовых полей по типу объекта + курсор на
                // редактируемое числовое поле (только «Добавить»). afterUserEdit: правку
                // закончил сам пользователь (Enter), и курсор надо ставить ПОСЛЕ того, как
                // таблица доработает свой Enter.
                ApplyNumericType(tab, focus: true, afterUserEdit: true);
            }), DispatcherPriority.Background);
        }
    }

    private void CommitRecordEdit() => RecordGrid.CommitEdit(DataGridEditingUnit.Row, true);

    private void OnFirst(object sender, RoutedEventArgs e) => MoveTo(0);

    private void OnPrev(object sender, RoutedEventArgs e) => MoveTo(_index - 1);

    private void OnNext(object sender, RoutedEventArgs e) => MoveTo(_index + 1);

    private void OnLast(object sender, RoutedEventArgs e) => MoveTo(_records.Count - 1);

    private void MoveTo(int index)
    {
        // Берём поле, на котором фактически был фокус. У редактируемого комбобокса
        // CurrentCell может отставать от поля ввода, поэтому значение ведёт трекер формы.
        var under = RecordGrid.Visibility == Visibility.Visible ? _recordFormFocus.Capture() : null;

        CommitRecordEdit();
        _index = Math.Clamp(index, 0, _records.Count - 1);
        ShowCurrent();

        if (under is not null)
        {
            var fields = _records[_index].Fields;
            var target = FormFieldFocusKey.Resolve(under, fields);
            if (target is not null)
            {
                FocusRecordValueCell(target);
                return;
            }
        }

        FocusCurrent();
    }

    /// <summary>Добавить новую запись и перейти на неё.</summary>
    /// <summary>
    /// Ins — добавить запись, как кнопка «+». Ловится туннелем на всей панели, поэтому
    /// работает и когда фокус в ячейке таблицы. В режиме правки ячейки Ins ничего
    /// осмысленного не делает (текст не вставляет), так что перехват безопасен.
    /// </summary>
    private void OnPanelPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Insert || Keyboard.Modifiers != ModifierKeys.None || !_allowRecordAddRemove)
        {
            return;
        }

        e.Handled = true;
        OnAddRecord(this, new RoutedEventArgs());
    }

    private string _baseHeader = string.Empty;
    private string _receiveCounterparty = string.Empty;
    private readonly Action<bool>? _exchangeChanged;
    private readonly GiveSwitch _receiptSwitch = new(GiveKind.Transfer, new[] { GiveKind.Transfer, GiveKind.Exchange }) { MemoryKey = null };
    public GiveSwitch? GiveSwitch => _exchangeChanged is not null && _receiveCounterparty.Length > 0 ? _receiptSwitch : null;

    public void ChooseGive(GiveKind kind)
    {
        if (GiveSwitch is null) return;
        _receiptSwitch.Choose(kind);
        UserSettings.Current.SetViewMode("Execution.ReceiveChoice",
            (int)(kind == GiveKind.Exchange ? ReceiveNext.Exchange : ReceiveNext.Receive));
        UserSettings.Current.Save();
        _exchangeChanged?.Invoke(kind == GiveKind.Exchange);
        SetReceiveCounterparty(true);
    }

    private void OnReceiveList(object sender, RoutedEventArgs e)
        => GiveMenu.Open(OkButton, ReceiveArrow, this, receiving: true);

    private void HookCounterparty(ObjectTab record)
    {
        UpdatePlannedHeader();
    }

    private void HookSender()
    {
        if (_opFields.FirstOrDefault(field => field.IsCounterpartyChoice) is not { } choice)
            return;

        choice.Value = _receiveCounterparty;
        choice.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(FieldEntry.Value) || choice.Value == _receiveCounterparty)
                return;

            var wasReceiving = _receiveCounterparty.Length > 0;
            _receiveCounterparty = ObjectCounterpartyField.ReadName(choice.Value);
            choice.Value = _receiveCounterparty;

            var receiving = _receiveCounterparty.Length > 0;
            if (receiving != wasReceiving)
            {
                ObjectCounterpartyField.UpdateReceiptDefaults(_opFields, receiving);
                if (receiving)
                {
                    _receiptSwitch.Choose(UserSettings.Current.GetViewMode("Execution.ReceiveChoice", 0) == (int)ReceiveNext.Exchange
                        ? GiveKind.Exchange : GiveKind.Transfer);
                    _exchangeChanged?.Invoke(_receiptSwitch.Chosen == GiveKind.Exchange);
                }
            }
            SetReceiveCounterparty(receiving);
        };
    }

    private void SetReceiveCounterparty(bool receiving)
    {
        if (!receiving)
        {
            _receiptSwitch.Choose(GiveKind.Transfer);
            _exchangeChanged?.Invoke(false);
        }
        ReceiveArrow.Visibility = GiveSwitch is not null ? Visibility.Visible : Visibility.Collapsed;
        OkButton.Content = Lang.T(receiving ? _receiptSwitch.Chosen == GiveKind.Exchange ? "Обменять" : "Получить" : "Добавить");
        HelpIcon.Topic = receiving ? "Принять" : "Добавить";
        UpdatePlannedHeader();
    }

    /// <summary>Правка строки «Работа выполнена» — сразу пересчитать доли записей.</summary>
    private void OnLabourFieldChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(FieldEntry.Value) or nameof(FieldEntry.TimeUnit))   // и смена единицы времени (09.10.2026)
        {
            RedistributeWork();
        }
    }

    /// <summary>
    /// ПОКАЗ РАБОЧЕГО ВРЕМЕНИ ПЕРЕКЛЮЧИЛИ, ПОКА ФОРМА ОТКРЫТА (Shift+Ctrl+W). В форме
    /// «Добавить» рабочее время живёт двумя строками: доля объекта («Рв», последняя строка
    /// записи, только просмотр) и «Работа выполнена» в нижней таблице. Обе появляются и
    /// исчезают, набранное в прочих строках остаётся нетронутым.
    ///
    /// СТРОКИ ЗАПИСЕЙ — ОБЫЧНЫЕ СПИСКИ, и таблица о добавлении в них не узнаёт: показываем их
    /// заново, переприсвоив источник. Курсор при этом не трогаем — правку человек не начинал
    /// (клавиша нажата, а не ячейка).
    /// </summary>
    public void RefreshWorkTime()
    {
        // ЭТУ ЖЕ ФОРМУ ПОКАЗЫВАЮТ СПРАВОЧНИКИ И ПРАВКА ЗАПИСИ — рабочего времени там нет
        // вовсе, и вписывать им строку «Рв» нельзя: она и на экране лишняя, и при выходе
        // выглядела бы несохранённой правкой.
        if (_labour is null)
        {
            return;
        }

        var show = AL.Services.UserSettings.Current.ShowWorkTime;

        foreach (var rec in _records)
        {
            // «Пв» и «Ов» (17.10.2026; прежде одно «Труд»): «Работа выполнена» – в Пв.
            var at = rec.Fields.FindIndex(
                f => string.Equals(f.Name, AL.ViewModels.AddOperationViewModel.FWork, StringComparison.OrdinalIgnoreCase));

            if (show && at < 0)
            {
                // Место строки прежнее — последняя в записи, за «Номиналом» и свойствами.
                rec.Fields.Add(new FieldEntry { Name = AL.ViewModels.AddOperationViewModel.FWork, Value = string.Empty, IsNumeric = true, IsReadOnly = true });
                rec.Fields.Add(new FieldEntry { Name = AL.ViewModels.AddOperationViewModel.FSpent, Value = string.Empty, IsNumeric = true, IsReadOnly = true });
            }
            else if (!show && at >= 0)
            {
                rec.Fields.RemoveAll(f => f.Name == AL.ViewModels.AddOperationViewModel.FWork || f.Name == AL.ViewModels.AddOperationViewModel.FSpent);
            }
        }

        // Строка «Работа выполнена» — в нижней таблице. Список здесь обычный, поэтому ниже
        // показываем его заново, переприсвоив источник.
        _labour.SetVisible(show);

        RedistributeWork();

        OpGrid.ItemsSource = null;
        OpGrid.ItemsSource = _opFields;
        OpGrid.Visibility = _opFields.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        if (_records.Count > 0 && _index >= 0 && _index < _records.Count)
        {
            RecordGrid.ItemsSource = null;
            RecordGrid.ItemsSource = _records[_index].Fields;
        }
    }

    /// <summary>
    /// РАЗДЕЛИТЬ ВЛОЖЕННЫЙ ТРУД ПОРОВНУ МЕЖДУ ЗАПИСЯМИ и показать долю в запертом поле
    /// «Рабочее время» каждой из них.
    ///
    /// Считаем ТЕМ ЖЕ правилом, что и запись (<c>WorkTimeRule.Split</c> с единичными весами):
    /// разойдись расчёты, пользователь увидел бы в форме одно число, а в карточке объекта —
    /// другое. Ошибочный ввод показываем нулями молча: пока человек набирает «1,», в долях
    /// этого «1,» быть не должно, а разберёт ввод проверка при записи.
    ///
    /// Строки «Работа выполнена» нет (справочники, правка записи) — метод не делает ничего.
    /// </summary>
    private void RedistributeWork()
    {
        if (_labourField is null || _records.Count == 0)
        {
            return;
        }

        // В часах: число вписано в выбранной единице времени (09.10.2026).
        var total = AL.ViewModels.LabourField.HoursOf(_labourField) ?? 0d;

        // Доли – ТЕМ ЖЕ кодом, что и запись операции, иначе форма показывала бы одно число, а в
        // базу шло другое. Денежная запись получает долю наравне с прочими (30.09.2026).
        var fields = _records.Select(r => (IReadOnlyList<FieldEntry>)r.Fields).ToList();
        var shares = AL.ViewModels.AddOperationViewModel.WorkShares(total, fields);
        for (var i = 0; i < _records.Count; i++)
        {
            var field = _records[i].Fields.FirstOrDefault(
                f => string.Equals(f.Name, AL.ViewModels.AddOperationViewModel.FWork, StringComparison.OrdinalIgnoreCase));
            if (field is not null)
            {
                field.Value = AL.Data.WorkTimeRule.EditText(shares[i]);
            }
        }
    }

    private void OnDateFieldChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FieldEntry.Value))
        {
            return;
        }

        UpdatePlannedHeader();

        // ПЕРЕСЧЁТА БЛОКИРОВКИ ЧИСЛОВЫХ ПОЛЕЙ ПО ДАТАМ ЗДЕСЬ БОЛЬШЕ НЕТ. Он стоял потому, что
        // круг объектов, по которому определяется измеритель названия, зависел от момента
        // операции (разряд и верхняя граница по дате создания). Теперь измеритель у названия
        // ОДИН на всех живых тёзок субъекта — и на плановых, и на фактических, и на любую дату
        // (см. GetObjectTypeByName), поэтому от дат ответ не меняется, а запрос к базе на каждую
        // правку даты (да ещё и раз в минуту, пока идут часы регистрации) был бы даровой тратой.
    }

    /// <summary>
    /// Обновить контрагента и подпись действия. Будущая дата не меняет заголовок.
    /// </summary>
    private void UpdatePlannedHeader()
    {
        string Value(string name) => _opFields
            .FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))?.Value
            ?? string.Empty;

        var planned =
            DateTime.TryParseExact(Value("Момент регистрации"), "dd-MM-yyyy HH:mm",
                CultureInfo.CurrentCulture, DateTimeStyles.None, out var reg)
            && DateTime.TryParseExact(Value("Момент операции"), "dd-MM-yyyy HH:mm",
                CultureInfo.CurrentCulture, DateTimeStyles.None, out var op)
            && op > reg;

        // ПЕРЕВОДИМ ЗДЕСЬ ЖЕ. Заголовок ставится в поле напрямую (а не привязкой), и сравнивать
        // надо ПОКАЗАННОЕ с ПОКАЗЫВАЕМЫМ: сравни мы русский подлинник с переведённой надписью,
        // они не совпали бы никогда, и этот метод возвращал бы заголовок в русский вид.
        var text = _receiveCounterparty.Length == 0
            ? Lang.T(_baseHeader)
            : Lang.F(_receiptSwitch.Chosen == GiveKind.Exchange
                ? "2. Получить (в рамках обмена) от контрагента «{0}»"
                : "2. Получить от контрагента «{0}»", _receiveCounterparty);
        if (_opFields.Any(f => f.IsCounterpartyChoice))
            foreach (var field in _records.SelectMany(record => record.Fields)
                         .Where(field => field.Name == "Контрагент"))
                field.Value = planned ? _receiveCounterparty : string.Empty;
        if (HeaderText.Text == text)
        {
            return;
        }

        HeaderText.Text = text;
    }

    private void OnAddRecord(object sender, RoutedEventArgs e)
    {
        CommitRecordEdit();
        var rec = new ObjectTab(_newFields(), null, "Новая запись");
        // Плюс продолжает выбор субъекта предыдущего объекта той же операции.
        if (_records.Count > 0)
        {
            var previous = _records[Math.Clamp(_index, 0, _records.Count - 1)];
            foreach (var field in rec.Fields.Where(f => f.IsLinkChoice))
            {
                if (previous.Fields.FirstOrDefault(f => f.IsLinkChoice
                        && string.Equals(f.Name, field.Name, StringComparison.OrdinalIgnoreCase)) is { } old)
                    field.Value = old.Value;
            }
        }
        HookObjectNameField(rec); // та же мгновенная реакция на смену «Названия»
        HookCounterparty(rec);
        _records.Add(rec);
        RestoreButton.QueueRefresh();
        _index = _records.Count - 1;
        ShowCurrent();
        FlashEffects.PulseHighlight(CountFlashBox);   // счётчик записей мигает (решение пользователя, 09.10.2026)
        RedistributeWork();       // записей стало больше — доли труда пересчитываются
        FocusCurrent();
    }

    /// <summary>Удалить текущую запись (последнюю — как «Отмена»).</summary>
    private void OnRemoveRecord(object sender, RoutedEventArgs e)
    {
        if (_records.Count <= 1)
        {
            _host.CloseModal(false);
            return;
        }

        _records.RemoveAt(_index);
        RestoreButton.QueueRefresh();
        ShowCurrent();
        RedistributeWork();       // записей стало меньше — доли труда пересчитываются
        FocusCurrent();
    }

    /// <param name="afterUserEdit">
    /// Курсор ставится ПОСЛЕ ПРАВКИ, законченной самим пользователем (Enter в «Названии»).
    /// Такую постановку приходится откладывать ниже обычного: Enter в таблице сначала
    /// доводит правку до конца и САМ переводит текущую ячейку, и наш BeginEdit, выполненный
    /// вровень с ним, тут же отменялся — курсор оставался на строке, но правка не
    /// открывалась (замечено пользователем). ApplicationIdle идёт последним, когда таблица
    /// со своим Enter уже закончила.
    /// </param>
    private void FocusRecordValueCell(FieldEntry? target = null, bool afterUserEdit = false)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (RecordGrid.Items.Count == 0)
            {
                return;
            }

            var valueColumn = RecordGrid.Columns.Count > 1 ? RecordGrid.Columns[1] : RecordGrid.Columns[0];

            // ПРАВКА УЖЕ ОТКРЫТА НА ГОДНОМ ПОЛЕ – НЕ ТРОГАЕМ ЕЁ (ошибка пользователя, 30.09.2026).
            // Стрелка вниз с «Названия» ведёт курсор общим механизмом ввода (EditFlow) на ближайшее
            // редактируемое число и открывает там правку; эта постановка шла следом и переводила
            // фокус на таблицу – открытая правка закрывалась, фокус пропадал, и приходилось
            // щёлкать ещё раз. Теперь только возвращаем курсор в редактор с выделенным значением.
            if (afterUserEdit && RecordGrid.CurrentCell.Item is FieldEntry { IsReadOnly: false, IsChooser: false } current
                && !string.Equals(current.Name, _requiredField, StringComparison.OrdinalIgnoreCase)
                && EditingCell(current, valueColumn) is { } editing)
            {
                if (FindTextBox(editing) is { } box)
                {
                    box.Focus();
                    Keyboard.Focus(box);
                    box.SelectAll();
                }

                return;
            }

            // Задано целевое поле (у существующего объекта — его поле-измеритель, «Стоимость»
            // сюда не входит) и оно доступно для правки — ставим курсор на него. Иначе — первое
            // доступное поле (сверху идут значки «Сч»/«Вщ», курсору там делать нечего).
            // Свойства названия (Фт, Сч, Вщ) правятся выпадающим словарём, курсору там делать нечего.
            object first = target is not null && !target.IsReadOnly && RecordGrid.Items.Contains(target)
                ? target
                : RecordGrid.Items.OfType<FieldEntry>().FirstOrDefault(f => !f.IsReadOnly && !f.IsChooser)
                  ?? RecordGrid.Items[0];

            if (first is FieldEntry field)
            {
                FormGridEditorFocus.Focus(RecordGrid, field);
            }
        }), afterUserEdit ? DispatcherPriority.ApplicationIdle : DispatcherPriority.Background);
    }

    /// <summary>Ячейка поля <paramref name="item"/> в столбце, если она сейчас в правке (иначе null).</summary>
    private DataGridCell? EditingCell(object item, DataGridColumn column)
    {
        if (RecordGrid.ItemContainerGenerator.ContainerFromItem(item) is not DataGridRow row)
        {
            return null;
        }

        return column.GetCellContent(row)?.Parent is DataGridCell { IsEditing: true } cell ? cell : null;
    }

    /// <summary>Найти текстовое поле внутри редактора ячейки.</summary>
    private static TextBox? FindTextBox(DependencyObject? root)
    {
        if (root is null)
        {
            return null;
        }

        if (root is TextBox box)
        {
            return box;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var found = FindTextBox(VisualTreeHelper.GetChild(root, i));
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// Стрелка влево с кнопки «Добавить» ведёт на «Назад»: кнопки стоят рядом, и ходить
    /// между ними стрелками естественнее, чем табуляцией.
    /// </summary>
    private void OnOkKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Left:
                e.Handled = true;
                BackButton.Focus();
                break;

            // Вверх и Shift+Tab возвращают В ТАБЛИЦУ — сразу на последнее значение и
            // сразу в правку. Обычная навигация заводила по дороге на заголовок столбца.
            case Key.Up:
                e.Handled = EditFlow.FocusLastValue(this);
                break;

            case Key.Tab when (Keyboard.Modifiers & ModifierKeys.Shift) != 0:
                e.Handled = true;
                BackButton.Focus();
                break;

            // Tab с последней кнопки идёт по кругу — в начало окна.
            case Key.Tab:
                e.Handled = EditFlow.FocusFirstValue(this);
                break;
        }
    }

    /// <summary>
    /// Стрелка вправо с «Назад» возвращает на «Добавить». Обычная навигация стрелками
    /// уводила куда попало — в заголовок нижней таблицы, а оттуда и вовсе за пределы окна.
    /// </summary>
    private void OnBackKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Right:
                e.Handled = true;
                OkButton.Focus();
                break;

            case Key.Tab when (Keyboard.Modifiers & ModifierKeys.Shift) == 0:
                e.Handled = true;
                OkButton.Focus();
                break;

            // Вверх и Shift+Tab — обратно в таблицу, на последнее значение.
            case Key.Up:
            case Key.Tab:
                e.Handled = EditFlow.FocusLastValue(this);
                break;
        }
    }

    /// <summary>Сцепка всех значений полей записей — для сравнения «изменилось ли».</summary>
    private string Snapshot()
    {
        var s = new System.Text.StringBuilder();
        foreach (var rec in _records)
        {
            foreach (var f in rec.Fields)
            {
                // Свойство названия живёт в значке, а не в тексте: выбор в словаре — тоже правка.
                if (f.IsTrait)
                {
                    s.Append(f.Name).Append(':').Append(f.IconValue).Append(';');
                }

                // Выбор единицы измерения – тоже правка.
                if (f.IsUnitPicker)
                {
                    s.Append(f.Name).Append(':').Append(f.SelectedUnit?.Path).Append(';');
                }

                s.Append(f.Name).Append('=').Append(f.Value ?? string.Empty).Append('');
            }
        }

        return s.ToString();
    }

    /// <summary>
    /// Куда уходить по значку «Иерархия» (null — дерева нет, значок скрыт). Задаётся окном,
    /// открывшим добавление/правку: само окно знает, есть ли у справочника дерево.
    /// </summary>
    public System.Action? GoToTree
    {
        get => _goToTree;
        set
        {
            _goToTree = value;
            TreeIcon.Visibility = value is null ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private System.Action? _goToTree;

    /// <summary>
    /// ПЕРЕХОД, ОТЛОЖЕННЫЙ ДО ЗАКРЫТИЯ ОКНА. Выполняется вызывающим сразу после того, как
    /// <c>ShowModal</c> вернул управление, — см. <see cref="RunPendingNavigation"/>.
    /// </summary>
    private System.Action? _pendingNavigation;

    /// <summary>Окно ПОПРОСИЛО закрыться (CloseModal позван). Не то же, что «уже закрылось».</summary>
    private bool _closeRequested;

    /// <summary>
    /// Уход в дерево: сперва — тот же разговор о несохранённых правках, что и по «Назад»
    /// (иначе правки пропали бы молча), затем закрытие окна и переход.
    ///
    /// ПЕРЕХОД ВЫПОЛНЯЕТСЯ НЕ ЗДЕСЬ, А ПОСЛЕ ЗАКРЫТИЯ. CloseModal только просит вложенный цикл
    /// сообщений завершиться — само окно живо до тех пор, пока обработчик не вернёт управление.
    /// Открыв дерево прямо отсюда, мы показали бы его ВНУТРИ закрывающегося окна: дерево
    /// оказывалось поверх модального окна, а значит с ЗАБЛОКИРОВАННЫМ меню и без заголовка
    /// (заголовок страницы рисует главное окно, а его-то и не было), да ещё и теряло фокус
    /// ввода — только что заведённая ветка тут же отменялась сама собой.
    ///
    /// И ТОЛЬКО ЕСЛИ ОКНО ДЕЙСТВИТЕЛЬНО ЗАКРЫВАЕТСЯ: на вопрос о сохранении можно ответить
    /// «Сохранить», а запись — не пройти проверку; тогда окно остаётся, и никакого перехода.
    /// </summary>
    private void OnGoToTree(object sender, RoutedEventArgs e)
    {
        var go = _goToTree;
        if (go is null)
        {
            return;
        }

        _closeRequested = false;
        OnCancel(sender, e);

        if (_closeRequested)
        {
            _pendingNavigation = go;
        }
    }

    /// <summary>
    /// Выполнить отложенный переход. Зовётся ВЫЗЫВАЮЩИМ сразу после <c>ShowModal</c>: к этому
    /// мигу вложенный цикл сообщений уже развернулся, окна нет, и новое окно откроется на своём
    /// месте — на странице, а не поверх закрывающегося окна.
    /// </summary>
    public void RunPendingNavigation()
    {
        var go = _pendingNavigation;
        _pendingNavigation = null;
        go?.Invoke();
    }

    /// <summary>Закрыть окно, пометив, что закрытие ЗАПРОШЕНО (см. <see cref="OnGoToTree"/>).</summary>
    private void Close(bool? result)
    {
        _closeRequested = true;
        _host.CloseModal(result);
    }

    /// <summary>
    /// СТРОКА СОСТОЯНИЯ ПОД ТАБЛИЦЕЙ, СПРАВА (решение пользователя, 21.10.2026; образец – «Остатки и обороты»): части через «, »;
    /// части с <c>Flash</c> мигают зелёным при открытии окна (как счётчик записей). Пусто – строки нет.
    /// </summary>
    /// <summary>Поле «Сохранить как шаблон» (решение пользователя, 22.10.2026): только у окна операции «Добавить».</summary>
    public bool SavesTemplate
    {
        get => TemplateBox.Visibility == Visibility.Visible;
        set => TemplateBox.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    internal bool ShowRestoreButton
    {
        set => RestoreButton.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Записи окна (проверки).</summary>
    public IReadOnlyList<ObjectTab> Records => _records;

    internal List<ObjectTab> EditableRecords => _records;
    internal IReadOnlyList<FieldEntry> EditableOperationFields => _extraFields.Count == 0
        ? _opFields : _opFields.Concat(_extraFields).ToArray();

    internal void ShowExtraFields() => ExtraFieldsHost.IsExpanded = true;

    internal void RefreshRestoredRecords()
    {
        ShowCurrent();
        RedistributeWork();
    }

    public void SetStatus(IReadOnlyList<(string Text, bool Flash)> parts)
    {
        Status = parts;
        StatusBar.Children.Clear();
        StatusBar.Visibility = parts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        // Пояснения есть – таблица ужимается по строкам, и они стоят сразу под ней (решение пользователя, 24.10.2026); строк больше,
        // чем помещается, – таблица прокручивается, пояснения у нижнего края.
        StatusHost.VerticalAlignment = parts.Count > 0 ? VerticalAlignment.Top : VerticalAlignment.Stretch;
        var flashes = new List<Border>();
        for (var i = 0; i < parts.Count; i++)
        {
            var (text, flash) = parts[i];
            var box = new Border { CornerRadius = new CornerRadius(3), Opacity = 0, IsHitTestVisible = false,
                Background = (Brush)new BrushConverter().ConvertFromString("#B34CD964")! };
            var cell = new Grid();
            cell.Children.Add(box);
            cell.Children.Add(new TextBlock
            {
                Text = Lang.T(text) + (i < parts.Count - 1 ? "," : string.Empty),
                FontSize = 13, Margin = new Thickness(i == 0 ? 0 : 6, 0, 0, 0), Padding = new Thickness(2, 0, 2, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            ((TextBlock)cell.Children[1]).SetResourceReference(TextBlock.ForegroundProperty, "App.Foreground");
            box.Margin = ((TextBlock)cell.Children[1]).Margin;
            StatusBar.Children.Add(cell);
            if (flash)
            {
                flashes.Add(box);
            }
        }

        if (flashes.Count > 0)
        {
            FlashWhenShown(() =>
            {
                _statusFlashed = true;
                flashes.ForEach(b => FlashEffects.PulseHighlight(b));
            });
        }
    }

    /// <summary>
    /// МИГНУТЬ, КОГДА ОКНО ВИДНО (ошибка пользователя, 23.10.2026: «** – для субъектов…» у «Я сам» не мигало): прежде – по Loaded, а
    /// окно цены после «Добавить» загружается, пока стопка встроенных окон ещё не показана, и мигание отыгрывало невидимым. Теперь – при
    /// первом появлении окна на экране, после раскладки и отрисовки (приоритет Loaded).
    /// </summary>
    private void FlashWhenShown(Action flash)
    {
        var done = false;
        void Run()
        {
            if (done || !IsVisible)
            {
                return;
            }

            done = true;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, flash);
        }

        IsVisibleChanged += (_, _) => Run();
        Loaded += (_, _) => Run();
    }

    /// <summary>Мигание строки состояния запущено (тесты).</summary>
    public bool StatusFlashed => _statusFlashed;

    private bool _statusFlashed;

    /// <summary>Части строки состояния и мигают ли они (для тестов).</summary>
    public IReadOnlyList<(string Text, bool Flash)> Status { get; private set; } = Array.Empty<(string, bool)>();

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        // В справочниках при несохранённых изменениях спрашиваем подтверждение выхода.
        if (_confirmDiscard)
        {
            try
            {
                CommitRecordEdit();
                OpGrid?.CommitEdit(DataGridEditingUnit.Row, true);
            }
            catch (InvalidOperationException)
            {
                // Идёт закрытие/диспетчер занят — снимок берём как есть.
            }

            if (Snapshot() != _initialSnapshot && _dialog.Confirm("Сохранить изменения?", "Выход"))
            {
                // «Да» — сохраняем обычным путём (проверка + запись): при успехе окно закроется
                // само, при ошибке останется на проблемном поле. «Нет» — выходим без сохранения.
                OnOk(sender, e);
                return;
            }
        }

        Close(false);
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        CommitRecordEdit();
        OpGrid.CommitEdit(DataGridEditingUnit.Row, true);
        ExtraGrid.CommitEdit(DataGridEditingUnit.Row, true);

        // Свойства уровня операции (нижняя таблица) — тоже проверяем: там живут даты, и
        // именно они уходили в базу нечитаемыми.
        if (_opFields.Count > 0 && !ValidateOperationFields())
        {
            return;
        }

        for (var i = 0; i < _records.Count; i++)
        {
            if (!ValidateTab(_records[i].Fields, i + 1))
            {
                _index = i;
                ShowCurrent();

                // Курсор ставит сама проверка — на ошибочное поле.
                return;
            }
        }

        var data = _records
            .Select(t => ((IReadOnlyList<FieldEntry>)t.Fields, t.Source))
            .ToList();

        // КУРСОР ОЖИДАНИЯ НА ВРЕМЯ ЗАПИСИ — как во всех прочих окнах операций: запись идёт в
        // базу одной транзакцией, на большом хозяйстве это заметная пауза, и без часов окно
        // выглядит замершим (замечено пользователем).
        // ШАБЛОН (решение пользователя, 22.10.2026; поле видно только в «Добавить»): название занято – вопрос о перезаписи до записи.
        var template = TemplateSaveBox.Begin(this);
        if (!template.CanProceed) return;

        bool written;
        AL.Data.DbCounter.WriteStarts(GetType().Name);   // счётчик обращений к базе: ввод и запись – разными строками журнала
        using (AL.Services.UiBusy.Scope())
        {
            written = _commit(data, _opFields);
        }

        if (!written)
        {
            // Ошибка показана обработчиком; ошибочное поле помечено Invalid и может быть на
            // ДРУГОЙ вкладке (напр. незаполненное числовое поле у одного из объектов). Ищем
            // помеченное поле по ВСЕМ вкладкам и через FocusField переключаемся на его вкладку
            // и ставим курсор в ячейку. Если пометки нет — общий механизм по текущей вкладке.
            //
            // СНАЧАЛА — ПОМЕЧЕННОЕ И РЕДАКТИРУЕМОЕ. Правило измерителя помечает ошибкой ВСЕ ТРИ
            // числовых поля разом («заполнено должно быть ровно одно»), а два из них у
            // известного названия заперты: курсор вставал на первое помеченное — запертое
            // «Количество», — и правка не открывалась вовсе (замечено пользователем). Ставим
            // его туда, где пользователь и вправду может исправить.
            var all = _records.SelectMany(r => r.Fields).ToList();
            var invalid = all.FirstOrDefault(f => f.Invalid && !f.IsReadOnly)
                          ?? all.FirstOrDefault(f => f.Invalid);
            if (invalid is not null)
            {
                FocusField(invalid);
            }
            else
            {
                EditFlow.FocusInvalid(this);
            }

            return;
        }

        template.Complete();
        Close(true);
    }

    /// <summary>
    /// Вернуть курсор на ошибочное поле и выделить его значение: пользователю надо
    /// исправить именно его, а не искать, куда программа поставила курсор.
    /// </summary>
    /// <summary>Просьба встать на ошибочное поле ещё не исполнена — начальный курсор при Loaded не ставим.</summary>
    private bool _focusPending;

    private void FocusField(FieldEntry field)
    {
        // Поле может быть в ДРУГОЙ записи — сперва показываем её.
        var index = _records.FindIndex(r => r.Fields.Contains(field));
        if (index >= 0 && index != _index)
        {
            _index = index;
            ShowCurrent();
        }

        // ПОЗЖЕ сообщения: пока окно с сообщением открыто, курсор ставить бесполезно —
        // при его закрытии фокус вернётся туда, откуда пришёл (на кнопку). Поэтому
        // откладываем до простоя.
        _focusPending = true;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _focusPending = false;
            var column = RecordGrid.Columns.Count > 1 ? RecordGrid.Columns[1] : null;
            if (column is null)
            {
                return;
            }

            RecordGrid.Focus();
            RecordGrid.SelectedItem = field;
            RecordGrid.CurrentCell = new DataGridCellInfo(field, column);
            RecordGrid.ScrollIntoView(field, column);
            RecordGrid.BeginEdit();
        }), DispatcherPriority.ApplicationIdle);
    }

    /// <summary>Поставить курсор на поле нижней таблицы — после закрытия сообщения.</summary>
    private void FocusOperationField(FieldEntry field)
    {
        _focusPending = true;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _focusPending = false;
            var column = OpGrid.Columns.Count > 1 ? OpGrid.Columns[1] : null;
            if (column is null)
            {
                return;
            }

            OpGrid.Focus();
            OpGrid.SelectedItem = field;
            OpGrid.CurrentCell = new DataGridCellInfo(field, column);
            OpGrid.BeginEdit();
        }), DispatcherPriority.ApplicationIdle);
    }

    /// <summary>Проверить свойства уровня операции и встать на ошибочное поле.</summary>
    private bool ValidateOperationFields()
    {
        if (!TextLengthRule.Validate(_dialog, _opFields)) return false;
        foreach (var field in _opFields)
        {
            if (!field.IsDate)
            {
                continue;
            }

            // ПУСТАЯ дата — тоже отказ: без неё операцию не записать, и прежде пустое
            // значение уходило в базу, возвращаясь её сообщением про несовпадение типов.
            if (string.IsNullOrWhiteSpace(field.Value))
            {
                return OperationInputFeedback.Fail(_dialog, $"Поле «{field.Name}» не может быть пустым.", field);
            }

            if (DateTime.TryParseExact(field.Value.Trim(), "dd-MM-yyyy HH:mm",
                    CultureInfo.CurrentCulture, DateTimeStyles.None, out _))
            {
                continue;
            }

            return OperationInputFeedback.Fail(_dialog, $"Поле «{field.Name}»: момент в виде ДД-ММ-ГГГГ ЧЧ:ММ.", field);
        }

        return true;
    }

    private bool ReportFieldError(string message, FieldEntry? field)
    {
        if (field is not null) FocusField(field);
        return OperationInputFeedback.Fail(_dialog, message, field);
    }

    private bool ValidateTab(IReadOnlyList<FieldEntry> fields, int recordNo)
    {
        if (!TextLengthRule.Validate(_dialog, fields)) return false;
        // При одной записи нумерация в сообщениях только мешает.
        var lead = _singleRecord ? "Поле" : $"Запись № {recordNo}: поле";

        var required = fields.FirstOrDefault(f =>
            string.Equals(f.Name, _requiredField, StringComparison.OrdinalIgnoreCase));

        if (required is null || string.IsNullOrWhiteSpace(required.Value))
        {
            return ReportFieldError( $"{lead} «{_requiredField}» не может быть пустым.", required);
        }

        foreach (var field in fields)
        {
            // Дата: разбираем ЗДЕСЬ, до отсева нечисловых. Прежде нечисловое значение
            // уходило в базу и возвращалось её сообщением («Data type mismatch»), которое
            // пользователю ничего не говорит.
            if (field.IsDate && !string.IsNullOrWhiteSpace(field.Value)
                && !DateTime.TryParseExact(field.Value.Trim(), "dd-MM-yyyy HH:mm",
                    CultureInfo.CurrentCulture, DateTimeStyles.None, out _))
            {
                return ReportFieldError(
                    $"{lead} «{field.Name}»: момент в виде ДД-ММ-ГГГГ ЧЧ:ММ.", field);
            }

            if (!field.IsNumeric || string.IsNullOrWhiteSpace(field.Value))
            {
                continue;
            }

            var s = field.Value.Trim().Replace(',', '.');

            if (field.IsInteger)
            {
                if (!long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
                {
                    return ReportFieldError(
                        double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out _)
                            ? NumericField.IntegerMessage
                            : NumericField.InvalidFormatMessage, field);
                }

                if (n < 0)
                {
                    return ReportFieldError(NumericField.PositiveMessage, field);
                }
            }
            else
            {
                if (!double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d))
                {
                    return ReportFieldError(NumericField.InvalidFormatMessage, field);
                }

                if (d < 0)
                {
                    return ReportFieldError(NumericField.PositiveMessage, field);
                }
            }

            // Знаки после запятой: у денежных полей два, у прочих числовых (масса)
            // четыре. Прежде лишние знаки у массы молча ОБРЕЗАЛИСЬ при записи — человек
            // видел одно, а в базу попадало другое.
            var maxDecimals = field.IsCurrency ? 2 : 4;
            if (!field.IsInteger)
            {
                var dot = s.IndexOf('.');
                if (dot >= 0 && s.Length - dot - 1 > maxDecimals)
                {
                    return ReportFieldError(
                        Lang.F("Допускается не более {0} знаков после запятой.", maxDecimals), field);
                }
            }
        }

        return true;
    }
}
