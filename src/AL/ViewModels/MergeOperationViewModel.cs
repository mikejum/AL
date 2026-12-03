using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// Встроенное окно «Соединить несколько объектов в один» с двумя ярлыками. «Стало» —
/// новый объект: «Название» (правится), Масса/Сумма (суммы взятых частей), свойства
/// обеих фаз и уровень операции. «Было» — исходные объекты и берущиеся от них части
/// (количество/масса/сумма, правятся). Если части не менять — соединяются целые объекты;
/// если уменьшить — сначала объекты разделяются, затем части соединяются, затем авто-соединение.
/// </summary>
public sealed partial class MergeOperationViewModel : ObservableObject, IWorkTimeAware
{
    private readonly OperationInputFeedback _inputFeedback = new();
    public const string DateFormat = "dd-MM-yyyy HH:mm";
    public const string FRegTime = "Момент регистрации";
    public const string FOpTime = "Момент операции";
    public const string FComment = "Комментарий";
    public const string FName = "Название";

    private readonly IReferenceRepository _repo;

    /// <summary>
    /// НАЗВАНИЯ ИЗ ДОПСПРАВОЧНИКА ВАЛЮТ — один запрос на окно. Название, заведённое там,
    /// означает «денежный объект» независимо от чисел (то же правило в списках объектов и в
    /// справочнике объектов); строки окна показывают по нему значок «Тип».
    /// </summary>
    private System.Collections.Generic.IReadOnlyCollection<string>? _currencyNamesCache;

    private System.Collections.Generic.IReadOnlyCollection<string> CurrencyNames
        => _currencyNamesCache ??= _repo.GetCurrencyObjectNames();
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    private readonly IReadOnlyList<int> _sourceIds;

    /// <summary>
    /// Свойства объекта справочника в «Стало» — общий приём (см. <see cref="ObjectCatalogFields"/>):
    /// новое название заводит объект в справочнике со свойствами, существующее — свойства
    /// только для чтения.
    /// </summary>
    private readonly ObjectCatalogFields _catalog;

    /// <summary>
    /// Самое позднее поступление среди участвующих объектов — для общего правила времени
    /// (<see cref="OperationTimeRule"/>): операция всегда позже поступления объекта.
    /// </summary>
    private DateTime? _latestArrival;
    private bool _sourcePlanned;

    /// <summary>Среди исходных есть фактический — плановая операция над ним запрещена.</summary>
    private bool _anySourceFact;

    private bool _mix; // меняется только окном «Соединить» (SwitchMode); «Сплавить» (иначе — «Соединить»)

    // Исходные объекты (нужны для проверки названия в режиме «Сплавить»).
    private IReadOnlyList<MergeObjectInfo> _sourceInfos = new List<MergeObjectInfo>();
    private IReadOnlyList<MergeObjectInfo> _openingSourceInfos = Array.Empty<MergeObjectInfo>();

    public MergeOperationViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, IReadOnlyList<int> sourceIds, bool mix = false)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
        _sourceIds = sourceIds;
        _mix = mix;
        _catalog = new ObjectCatalogFields(repo, dialog);

        // Режим просмотра ярлыка «Было» (таблица/форма) — как пользователь оставил в прошлый раз.
        _beforeIsFormMode = sourceIds.Count == 1 || UserSettings.Current.GetFormMode(ViewModeKey, fallback: true);
    }

    /// <summary>Ключ запоминания режима просмотра между сеансами.</summary>
    private const string ViewModeKey = "op:merge:before";

    public IShellHost Shell => _shell;

    /// <summary>
    /// ПОЛЕ «РАБОТА ВЫПОЛНЕНА» (последняя строка нижней таблицы): время, потраченное на саму сборку
    /// (сплавление). Выход здесь один — вся прибавка идёт ему.
    /// </summary>
    public LabourField Labour { get; } = new();

    /// <inheritdoc />
    public void RefreshWorkTime()
    {
        var show = AL.Services.UserSettings.Current.ShowWorkTime;
        foreach (var row in BeforeRows)
        {
            row.ShowWorkRow(show);
        }

        foreach (var lf in _laborFields ?? Array.Empty<FieldEntry>())
        {
            var at = Fields.IndexOf(lf);
            if (show && at < 0)
            {
                Fields.Add(lf);
            }
            else if (!show && at >= 0)
            {
                Fields.RemoveAt(at);
            }
        }

        Labour.SetVisible(show);

        // Труд результата — сумма долей, взятых у исходных объектов; пересчитываем сразу,
        // иначе включённая на ходу строка стояла бы пустой.
        RecalcStalo();
    }



    /// <summary>
    /// Сколько объектов нужно операции: и «Соединить», и «Сплавить» — не менее двух.
    /// (Раньше «Сплавить» принимал один объект — расплавка; сплавление одного запрещено.)
    /// </summary>
    private int MinSources => 2;

    public string HeaderText
        => CorrectionOperationId.HasValue ? "2. Исправить" : _mix
            ? "2. Сплавить (смешать) выбранные объекты в один"
            : "2. Собрать выбранные объекты в один";

    /// <summary>Текст кнопки записи — по названию операции.</summary>
    public string CommitText => CorrectionOperationId.HasValue ? "Исправить" : CanSwitchMode ? ModeText : _mix ? "Сплавить" : "Собрать";

    /// <summary>
    /// ГЛАВА ПОМОЩИ — ПО ОПЕРАЦИИ, А НЕ ПО ОКНУ. Окно одно на две операции, и тема прежде
    /// стояла в разметке одной строкой: «Собрать в целое» открывало главу «Сплавить/Смешать».
    /// </summary>
    public string HelpTopic => _mix ? "Сплавить/Смешать" : "Собрать";

    /// <summary>
    /// Ярлык «Стало»: поля нового объекта одной таблицей «Поле/Значение». НАБЛЮДАЕМЫЙ СПИСОК:
    /// строка «Рв» появляется и исчезает, пока окно открыто (Shift+Ctrl+W).
    /// </summary>
    private readonly DeferredObservableCollection<FieldEntry> _fields = new();
    public ObservableCollection<FieldEntry> Fields => _fields;

    /// <summary>Показываемые измерители окна: О, Д, П – по правилу показа (см. ShownMeasures).</summary>
    public ShownMeasures Shown { get; } = new();

    /// <summary>Ярлык «Было»: исходные объекты и берущиеся от них части.</summary>
    public ObservableCollection<MergePartRowViewModel> BeforeRows { get; } = new();

    /// <summary>Пользовательские столбцы справочника объектов — для столбцов таблицы «Было».</summary>
    public IReadOnlyList<string> CatalogPropertyColumns => _catalog.PropertyColumns();

    /// <summary>
    /// Свойства ФАЗ И ОПЕРАЦИИ — общие для «Было» и «Стало», поэтому показываются под
    /// ярлыками, а не внутри одного из них (образец — второе окно «Добавить»).
    ///
    /// Свойства самого объекта («Название», «Количество», «Масса») остаются в «Стало»:
    /// они относятся к получаемому объекту, а не к операции.
    /// </summary>
    private readonly DeferredObservableCollection<FieldEntry> _operationFields = new();
    public ObservableCollection<FieldEntry> OperationFields => _operationFields;

    /// <summary>
    /// Все поля окна: объекта и операции. Значения собираются отсюда — набор разделён
    /// только для показа, а записи касается целиком.
    /// </summary>
    // Скрытые поля измерителей итога (режим «Число» + «Единица измерения», 05.10.2026) – тоже поля окна: по ним
    // читают проверки и запись.
    private IEnumerable<FieldEntry> AllFields() => Fields.Concat(OperationFields)
        .Concat(_resultFields.Where(f => f is not null && !Fields.Contains(f))!);


    // ЧИСЛОВЫЕ ПОЛЯ РЕЗУЛЬТАТА — ПО ОДНОМУ НА КАЖДЫЙ ИЗМЕРИТЕЛЬ (этап 3 «новых измерителей»,
    // 27.09.2026): «Количество», «Масса», «Объём», «Длина», «Площадь» правятся — заполняют РОВНО
    // ОДНО, оно и есть измеритель итога (решение пользователя); «Номинал» — только просмотр.
    // Индекс — код измерителя (см. Measures.All).
    private readonly FieldEntry?[] _resultFields = new FieldEntry?[Measures.Count];

    private FieldEntry? ResultField(Measure m) => _resultFields[m.Code];

    private FieldEntry? _qtyField => ResultField(Measures.Qty);
    private FieldEntry? _sumField => ResultField(Measures.Sum);

    /// <summary>Правимые числовые поля результата в порядке измерителей: К, М, О, Д, П (без номинала).</summary>
    private IEnumerable<FieldEntry> EditableResultFields
        => Measures.All.Where(m => !m.IsMoney).Select(ResultField).Where(f => f is not null)!;

    /// <summary>Измерители, у которых поле результата задано (больше нуля), в порядке перечня.</summary>
    private List<Measure> SetResultMeasures()
        => Measures.All.Where(m => !m.IsMoney && ObjectNumericRule.IsSet(ResultField(m)?.Value)).ToList();

    /// <summary>«Рв» результата — сумма долей, взятых у исходных объектов (только просмотр).</summary>
    private FieldEntry[]? _laborFields;

    // Поле «Название» и строки-свойства «Стало»: при смене названия свойства
    // перечитываются (существующий объект → read-only из справочника, новый → ввод).
    private FieldEntry? _nameField;
    private IReadOnlyList<FieldEntry> _catalogProps = System.Array.Empty<FieldEntry>();

    /// <summary>
    /// ПОЛЬЗОВАТЕЛЬ ПРАВИЛ ПОЛЕ РЕЗУЛЬТАТА (по коду измерителя): с этого момента пересчёт по ярлыку
    /// «Было» его не трогает, и в базу пишется заданное значение, а не сумма частей (у номинала —
    /// не сумма номиналов).
    /// </summary>
    private readonly bool[] _edited = new bool[Measures.Count];

    /// <summary>Значение меняет пересчёт, а не пользователь — правкой не считается.</summary>
    private readonly bool[] _updating = new bool[Measures.Count];

    private bool _sumEdited => _edited[Measures.Sum.Code];

    /// <summary>
    /// «Сплавить»: СОХРАНЯЮЩИЙ ИЗМЕРИТЕЛЬ, ЗАДАННЫЙ У ВСЕХ ИСХОДНЫХ (масса у одних весовых — прежнее
    /// _mergeAllWeight; объём, длина, площадь — так же): по нему предлагается сумма, а количество
    /// не предлагается. null — общего измерителя нет.
    /// </summary>
    private Measure? _commonMeasure;

    /// <summary>
    /// КОЭФФИЦИЕНТЫ ПЕРЕВОДА ИСХОДНЫХ (их названий) — по номеру объекта, одно чтение
    /// на окно. По ним предлагаются масса и количество результата (решение пользователя, 13.09.2026).
    /// </summary>
    private readonly Dictionary<int, FactorValues> _factors = new();

    /// <summary>Собственный измеритель исходных – по формату эталона названия («Фт»), по номеру объекта.</summary>
    private readonly Dictionary<int, Measure?> _own = new();

    // ==================== Ярлык «Было»: режим формы и навигация ====================

    /// <summary>Режим «Форма» (по умолчанию) ярлыка «Было»: один объект + навигация.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BeforeIsTableMode))]
    private bool _beforeIsFormMode = true;

    public bool BeforeIsTableMode => !BeforeIsFormMode;

    /// <summary>Запомнить выбранный режим просмотра — восстановится при следующем открытии.</summary>
    partial void OnBeforeIsFormModeChanged(bool value)
    {
        UserSettings.Current.SetFormMode(ViewModeKey, value);
        UserSettings.Current.Save();
    }

    /// <summary>
    /// Активная вкладка (0 — «Было», 1 — «Стало»). Хранится во ViewModel, потому что окно
    /// пересоздаётся при каждом показе сообщения (оверлей подменяет содержимое). При открытии —
    /// «Станет», если у всех исходных К = 1, иначе «Было» (см. Load). При неверном вводе в «Было» переводится на 0, чтобы после сообщения окно
    /// вернулось на «Было», а не на «Стало».
    /// </summary>
    [ObservableProperty]
    private int _activeTab = 1;

    /// <summary>Строка объекта, в ячейку которой нужно вернуть курсор после сообщения (или null).</summary>
    public MergePartRowViewModel? PendingFocusRow { get; private set; }

    /// <summary>Поле, значение которого нужно выделить для повторного ввода (или null).</summary>
    public FieldEntry? PendingFocusField { get; private set; }

    /// <summary>Сбросить запрос на возврат курсора (после того как представление его выполнило).</summary>
    public void ClearPendingFocus()
    {
        PendingFocusRow = null;
        PendingFocusField = null;
    }

    /// <summary>Текущий объект в режиме формы.</summary>
    [ObservableProperty]
    private MergePartRowViewModel? _beforeCurrent;

    /// <summary>Окно фиксирует активное поле формы перед переключением исходного объекта.</summary>
    public event Action? BeforeCurrentChanging;

    private int _beforeIndex;

    /// <summary>Положение текущего объекта: «N / Всего».</summary>
    public string BeforePosition =>
        BeforeRows.Count == 0 ? "0 / 0" : $"{_beforeIndex + 1} / {BeforeRows.Count}";

    /// <summary>
    /// ПРИТУХАНИЕ КНОПОК НАВИГАЦИИ: на первой записи недоступны «первая»/«предыдущая», на
    /// последней — «следующая»/«последняя». Правило Системы общее для всех окон (образец —
    /// ReportViewModelBase): кнопка, которой сейчас нечего делать, притухает, а не отвечает
    /// молчанием на нажатие.
    /// </summary>
    private bool CanGoBackBefore() => BeforeRows.Count > 0 && _beforeIndex > 0;

    private bool CanGoForwardBefore() => BeforeRows.Count > 0 && _beforeIndex < BeforeRows.Count - 1;

    /// <summary>Пересчитать доступность кнопок навигации (после перехода и смены набора).</summary>
    private void NotifyNavBefore()
    {
        FirstBeforeCommand.NotifyCanExecuteChanged();
        PrevBeforeCommand.NotifyCanExecuteChanged();
        NextBeforeCommand.NotifyCanExecuteChanged();
        LastBeforeCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanGoBackBefore))]
    private void FirstBefore() => MoveBefore(0);

    [RelayCommand(CanExecute = nameof(CanGoBackBefore))]
    private void PrevBefore() => MoveBefore(_beforeIndex - 1);

    [RelayCommand(CanExecute = nameof(CanGoForwardBefore))]
    private void NextBefore() => MoveBefore(_beforeIndex + 1);

    [RelayCommand(CanExecute = nameof(CanGoForwardBefore))]
    private void LastBefore() => MoveBefore(BeforeRows.Count - 1);


    internal void RefreshRestoredRows() => MoveBefore(_beforeIndex);

    /// <summary>
    /// Выбросить текущий объект из операции — корзина в панели навигации, та же, что в
    /// «Добавить» и «Изменить» (решение пользователя). На ПОСЛЕДНЕМ объекте притухает:
    /// выбросить его значило бы остаться без операции, а для отказа есть «Назад».
    /// Запись идёт по строкам этой таблицы, поэтому выброшенный объект в операцию не попадёт.
    /// </summary>
    public bool CanDropBefore => BeforeRows.Count > 1;

    [RelayCommand]
    private void DropBefore()
    {
        if (!CanDropBefore || _beforeIndex < 0 || _beforeIndex >= BeforeRows.Count)
        {
            return;
        }

        var i = _beforeIndex;
        BeforeRows.RemoveAt(i);
        MoveBefore(Math.Min(i, BeforeRows.Count - 1));
        OnPropertyChanged(nameof(CanDropBefore));
    }

    private void MoveBefore(int index)
    {
        if (BeforeRows.Count == 0)
        {
            return;
        }

        var nextIndex = Math.Clamp(index, 0, BeforeRows.Count - 1);
        var next = BeforeRows[nextIndex];
        if (!ReferenceEquals(BeforeCurrent, next))
        {
            BeforeCurrentChanging?.Invoke();
        }

        _beforeIndex = nextIndex;
        BeforeCurrent = next;
        OnPropertyChanged(nameof(BeforePosition));
        NotifyNavBefore();
        OnPropertyChanged(nameof(CanDropBefore));
    }

    public bool Load() => LoadCore(preserveSources: false);

    private bool LoadCore(bool preserveSources)
    {
        IReadOnlyList<MergeObjectInfo> infos;
        try
        {
            infos = preserveSources
                ? _openingSourceInfos.Where(info => BeforeRows.Any(row => row.ObjectId == info.Id)).ToList()
                : _repo.GetObjectsInfo(_sourceIds);
            // Max по DateTime? пропускает пустые и вернёт null, если дат нет вовсе.
            _latestArrival = infos.Max(o => o.ArrivalDate);
            _sourcePlanned = infos.Any(o => o.Planned);
            _anySourceFact = infos.Any(o => !o.Planned);
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Ошибка при считывании информации. {ex.Message}");
            return false;
        }

        if (infos.Count < MinSources)
        {
            _dialog.ShowMessage("Не удалось считать информацию об объектах.");
            return false;
        }

        if (CorrectionOperationId is null && infos.Any(o => !o.Available))
        {
            _dialog.ShowMessage("Один из объектов выбыл: операция с ним невозможна.");
            return false;
        }

        if (!preserveSources)
            _openingSourceInfos = infos;
        _sourceInfos = infos; // для проверки названия в режиме «Сплавить»

        // ИЗМЕРИТЕЛЬ, ОБЩИЙ ДЛЯ ВСЕХ ИСХОДНЫХ (этап 3, 27.09.2026): у «Сплавить» из одних весовых
        // предлагалась сумма масс — то же правило для объёма, длины и площади (решение пользователя):
        // все исходные несут один сохраняющий измеритель X > 0 — итог по X, сумма по X.
        _commonMeasure = _mix
            ? Measures.Conserved.FirstOrDefault(m => infos.All(o => o.Amounts.Value(m) > 0m))
            : null;

        // НАЗВАНИЕ ПО УМОЛЧАНИЮ (решение пользователя, 25.09.2026): «Собрать» – исходные через
        // дефис («Помидор-Огурец»), «Сплавить» – то же с «расплавленный»; занятое объектом с
        // другими свойствами – с цифрой (см. DefaultObjectName). Свойства результата – те, что
        // покажут значки ниже: «Собрать» – штучный составной сложный, «Сплавить» – элементарный
        // сложный с измерителем итога по умолчанию (общий измеритель исходных, иначе весовой).
        var joined = AL.Services.DefaultObjectName.Joined(infos.Select(o => o.Name));
        var defaultName = AL.Services.DefaultObjectName.Free(_repo,
            _mix ? AL.Services.DefaultObjectName.Melted(joined) : joined,
            format: _mix ? (_commonMeasure ?? Measures.Mass).Format : Measures.Qty.Format,
            structure: _mix ? 1 : 2, matter: 2);

        _defaultName = defaultName;
        Fields.Clear();
        OperationFields.Clear();

        // Значки — какими признаки станут после операции: «Соединить» даёт составной
        // объект, «Сплавить» — сложный; сложность наследуется, если сложен хоть один источник.
        //
        // «ТИП» РЕЗУЛЬТАТА ВЫБИРАЕТ ПОЛЬЗОВАТЕЛЬ (решение пользователя, 06.09.2026): штучный
        // (заполнено «Количество») либо весовой (заполнена «Масса») — и у «Собрать», и у
        // «Сплавить». Значок следует за тем, какое из двух полей заполнено (см. RefreshType).
        // Прежде «Собрать» давал всегда штучный, «Сплавить» — всегда весовой, и запрет был снят.
        _typeField = new FieldEntry
        {
            Name = "Фт", IconKind = "ObjectType", IconValue = _mix ? 1 : 0, IsReadOnly = true
        };
        Fields.Add(_typeField);
        Fields.Add(new FieldEntry
        {
            Name = "Сч", IconKind = "Composite", IconValue = !_mix, IsReadOnly = true
        });
        Fields.Add(new FieldEntry
        {
            // Результат ВСЕГДА сложный (и «Сплавить», и «Собрать») — согласовано с записью
            // в репозитории (MergeObjectParts: anyComplex = true).
            Name = "Вщ", IconKind = "Complex", IconValue = true, IsReadOnly = true
        });

        // «Пл» результата — ПЛАНОВЫЙ, если плановым был хоть один источник (тем же признаком
        // датируется и сама операция, см. _sourcePlanned). Обязательством результат быть не
        // может: обязательства в это окно не пускает отбор (LockedPlanned = не обязательство),
        // поэтому код 3, а не 1. Просрочки у него тоже нет — срок у результата будущий.
        Fields.Add(new FieldEntry
        {
            Name = "Пл", IconKind = "Future", IconValue = _sourcePlanned ? 3 : 0, IsReadOnly = true
        });

        // «Рз» РЕЗУЛЬТАТА — всегда «свободно» (замечено пользователем: звёздочки в форме не
        // было вовсе). Собранный объект новый, и резерв на него не переходит: источники,
        // ушедшие в дело, свои резервы теряют (см. ObjectReserve).
        // Резервирование выключено в «Параметрах системы» – строки нет (17.09.2026).
        if (CurrentObjectsViewModel.ReserveEnabled)
        {
            Fields.Add(new FieldEntry
            {
                Name = AL.Data.ObjectReserve.ShortName, IconKind = "Reserve",
                IconValue = false, IsReadOnly = true
            });
        }

        // Название (правится; левый столбец подсвечен). По умолчанию — от первого объекта.
        if (_nameField is not null)
        {
            _nameField.PropertyChanged -= OnNameFieldChanged;
        }

        // Имя результата — с выпадающим списком существующих имён (общий механизм быстрого
        // ввода, как у полей фаз/операций): список + подстановка при наборе в режиме «Форма».
        _nameField = new FieldEntry
        {
            Name = FName, Value = defaultName, FieldGroup = "catalog", Highlight = true,
            Suggestions = _repo.GetObjectCatalogNames()
        };
        Fields.Add(_nameField);

        // Свойства объекта из справочника — ПОСЛЕ «Названия», перед количеством и массой
        // (общий приём). У нового имени редактируемы (уйдут в справочник при записи), у
        // существующего — только чтение из справочника. При смене названия перечитываются.
        _catalogProps = _catalog.BuildFields(defaultName);
        foreach (var prop in _catalogProps)
        {
            Fields.Add(prop);
        }

        _nameField.PropertyChanged += OnNameFieldChanged;

        // Отписка от прежних полей (окно пересоздаётся при показе сообщений).
        foreach (var m in Measures.All)
        {
            if (ResultField(m) is { } old)
            {
                old.PropertyChanged -= OnResultFieldChanged;
            }

            _edited[m.Code] = false;
            _updating[m.Code] = false;
        }

        if (!preserveSources)
        {
            _factors.Clear();
            _own.Clear();
            foreach (var info in infos)
            {
                _factors[info.Id] = _repo.FactorsOfObject(info.Id) ?? FactorValues.Empty;
                _own[info.Id] = Measures.ByCodeOrNull(_repo.MeasureOfObjectName(info.Name));
            }
        }

        // ИЗМЕРИТЕЛЬ РЕЗУЛЬТАТА — НА ВЫБОР ПОЛЬЗОВАТЕЛЯ (решение пользователя): «Количество»,
        // «Масса», «Объём», «Длина», «Площадь» открыты в обоих окнах, заполняют РОВНО ОДНО
        // (проверяется при записи). Умолчания прежние: «Собрать» — штучный (Количество = 1),
        // «Сплавить» — по общему измерителю исходных (из весовых — масса, равная сумме масс взятых
        // частей; пусто, если весовых нет — задаёт человек).
        //
        // ⚠️ Прежде «Собрать» давал ВСЕГДА штучный (разборка «Вынуть/Разобрать» работает со
        // штучным), «Сплавить» — ВСЕГДА весовой (сплав есть вещество). Оба запрета сняты:
        // как учитывать результат, решает пользователь. Номинал у обоих — только просмотр.
        //
        // ЧТО ПРЕДЛОЖИТЬ В ЧИСЛОВЫХ ПОЛЯХ РЕЗУЛЬТАТА (просьба 10.09.2026):
        //   «Собрать»                     — количество 1, как и было;
        //   «Сплавить» из ШТУЧНЫХ         — количество 1: массы у них нет, суммировать нечего;
        //   «Сплавить» из ВЕСОВЫХ         — масса, равная сумме масс взятых частей;
        //   «Сплавить» из тех и других    — И количество, И масса: измеритель выбирает человек
        //                                   (запись потребует оставить ровно одно поле);
        //   «Сплавить» из ОБЪЁМНЫХ (протяжённых, плоских) — сумма по этому измерителю (этап 3).
        // Прежде сплавление штучных не предлагало ничего, и оба поля оставались пустыми.
        // Значения ставит RecalcStalo — тем же расчётом, что и при правке «Было».
        // О, Д, П – по правилу показа: включены либо есть у исходных (см. MeasureDisplay).
        if (!preserveSources) Shown.Update(infos.Select(i => i.Amounts));
        if (UnitInput)
        {
            BuildUnitFields();
        }

        foreach (var m in Measures.All)
        {
            var field = new FieldEntry
            {
                Name = m.Field,
                Value = string.Empty,
                IsNumeric = !m.IsMoney,
                // Номинал — только просмотр: неденежный итог нельзя сделать денежным.
                IsReadOnly = m.IsMoney
            };
            field.PropertyChanged += OnResultFieldChanged;
            _resultFields[m.Code] = field;
            // Новый интерфейс величин: поля измерителей скрыты, их задают «Число» и «Единица измерения»; номинал (только просмотр) –
            // тоже скрыт (замечание пользователя, 17.10.2026: «непонятно, что он тут делает»), сумму номиналов запись берёт из поля.
            if (Shown.Has(m) && !UnitInput)
            {
                Fields.Add(field);
            }
        }

        RefreshType();

        // РАБОЧЕЕ ВРЕМЯ РЕЗУЛЬТАТА — ТОЛЬКО ПРОСМОТР и только при включённом показе.
        //
        // Прежде на стороне «Стало» его не было вовсе, и пользователь не мог узнать, сколько
        // труда войдёт в новый объект, пока не запишет операцию и не откроет его карточку.
        // Труд вошедших вещей входит в результат вместе с ними (правило «д»), поэтому число
        // здесь — сумма долей, взятых у исходных объектов; считает её RecalcStalo.
        //
        // Поле НЕ правится: его задаёт не пользователь, а сложение. Захочет изменить —
        // для этого есть своя операция «15. Рабочее время».
        // Строка готова ВСЕГДА: показ переключают и посреди операции (см. RefreshWorkTime).
        // ПВ И ОВ ВМЕСТО ТРУДА (решение пользователя, 16.10.2026: Труд – расчётный).
        _laborFields = new[]
        {
            new FieldEntry { Name = AL.Data.Labor.ConsumedShort, IsHidden = _repo.IsFieldHidden(SubjectLink.ObjectsTable, Labor.ConsumedShort), Value = string.Empty, IsReadOnly = true },
            new FieldEntry { Name = AL.Data.Labor.SpentShort, IsHidden = _repo.IsFieldHidden(SubjectLink.ObjectsTable, Labor.SpentShort), Value = string.Empty, IsReadOnly = true },
        };

        if (AL.Services.UserSettings.Current.ShowWorkTime)
        {
            foreach (var f in _laborFields)
            {
                Fields.Add(f);
            }
        }


        Fields.Add(new FieldEntry { Name = "Контрагент", IsReadOnly = true, IsObjectLevel = true });

        // Порядок: сначала даты, затем комментарий и прочие свойства операции,
        // и только потом свойства фаз.
        // ВРЕМЯ — В НИЖНЮЮ ТАБЛИЦУ: оно относится и к «Было», и к «Стало», как и прочие
        // свойства операции. Порядок строгий: дата регистрации, дата операции,
        // комментарий, прочие свойства операции, фазы по расходу, фазы по приходу.
        var now = AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture);
        OperationFields.Add(RegistrationClock.Track(new FieldEntry { Name = FRegTime, Value = now, IsReadOnly = true }));
        var opTimeField = new FieldEntry
        {
            Name = FOpTime, IsDate = true, AllowsFutureMoment = () => !_anySourceFact,
            Value = OperationTimeRule.DefaultText(AppClock.Now, _latestArrival, DateFormat, _sourcePlanned)
        };
        OperationTimeRule.RejectPlannedOnChange(opTimeField,
            () => OperationFields.First(f => f.Name == FRegTime).DateValue ?? AppClock.Now,
            () => _anySourceFact, _dialog, DateFormat);
        // Для разрешённого момента обновляем доступность итоговых коэффициентов.
        opTimeField.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.Value))
            {
                ApplyFactorLock();
            }
        };
        OperationFields.Add(opTimeField);
        // Номер операции зависит от режима: сбор (2) или плавка (6) — умолчания у
        // них свои.
        var opNumber = _mix ? 6 : 2;

        OperationFields.Add(new FieldEntry { Name = FComment, IsHidden = _repo.IsFieldHidden("Поля операции", "Комментарий"), Value = OperationDefaults.For(opNumber, FComment) });
        foreach (var of in _repo.GetOperationFields())
        {
            OperationFields.Add(new FieldEntry { Name = of.Name, Value = OperationDefaults.For(opNumber, of.Name), SourceFieldId = of.Id, FieldGroup = "operation", Suggestions = _repo.GetFieldSuggestions(of.Name, null) });
        }

        // Свойства фаз (расход/приход) — правятся; сохраняются в свою фазу.
        // Названия полей фаз уникальны, поэтому без пометок направления.
        foreach (var pf in _repo.GetPhaseFields(isExpense: true))
        {
            OperationFields.Add(new FieldEntry { Name = AL.Data.PhaseFieldRule.Named(pf.Name, true), Value = OperationDefaults.For(opNumber, pf.Name), SourceFieldId = pf.Id, FieldGroup = "phaseExpense", Suggestions = _repo.GetFieldSuggestions(pf.Name, true) });
        }

        foreach (var pf in _repo.GetPhaseFields(isExpense: false))
        {
            OperationFields.Add(new FieldEntry { Name = AL.Data.PhaseFieldRule.Named(pf.Name, false), Value = OperationDefaults.For(opNumber, pf.Name), SourceFieldId = pf.Id, FieldGroup = "phaseIncome", Suggestions = _repo.GetFieldSuggestions(pf.Name, false) });
        }

        // «РАБОТА ВЫПОЛНЕНА» — ПОСЛЕДНЕЙ СТРОКОЙ нижней таблицы, за свойствами фаз: это не
        // характеристика фазы или операции, а число самой операции (группы и номера
        // справочного поля у него нет, поэтому в сбор значений оно не попадёт).
        Labour.AddTo(OperationFields, opNumber, _repo);

        // Правка вписанного времени тут же меняет «Рв» результата на «Станет»: окно обязано
        // показывать то же число, что запишет база.
        Labour.Changed -= RecalcStalo;
        Labour.Changed += RecalcStalo;

        // Ярлык «Было»: по строке на каждый исходный объект (название + берущаяся часть).
        if (!preserveSources)
        {
            BeforeRows.Clear();
            foreach (var info in infos)
            {
                MergePartRowViewModel row = null!;
                row = new MergePartRowViewModel(
                    // Величины по всем измерителям (этап 3, 27.09.2026): и объём, длина, площадь.
                    info.Id, info.Name, info.Amounts, RecalcStalo,
                    (field, revert, message) => ShowRowInvalid(row, field, revert, message),
                    // Рабочее время исходного объекта — для столбца «Рв» (только просмотр).
                    // ТОЛЬКО ПРИ ВКЛЮЧЁННОМ ПОКАЗЕ: null — строки «Рв» в форме не будет вовсе.
                    // Столбец таблицы прячется настройкой сам, а строка формы — нет, и при
                    // выключенном показе в форме стояла бы пустая строка (та же ошибка, что была
                    // с «Контрагентом»).
                    workTime: info.WorkTime ?? 0d, showWork: AL.Services.UserSettings.Current.ShowWorkTime, currencyNames: CurrencyNames, repository: _repo, withPlanned: true);
                row.ValidNumber = _inputFeedback.Reset;
                row.SetFlags(info.Composite, info.Complex);
                row.CounterpartyField.Value = info.CounterpartyId == 0 ? string.Empty
                    : _repo.GetSubjectById(info.CounterpartyId)?.Name ?? string.Empty;
                row.SourceLabor = info.Labor;   // Пв и Ов вместо Труда (16.10.2026)
                row.ForbidCutIfComposite();   // составной при изъятии части не режется
                // «Пл» — разряд объекта: тот же расчёт, что во всех списках (у планового объекта
                // «Дата создания» — это СРОК, и прошедший срок означает просрочку).
                row.PlannedStatus = ComplectRow.PlannedCode(
                    info.Planned, info.Obligation, info.ArrivalDate ?? DateTime.MaxValue);
                // «Рз» — резервирование (решение пользователя, 12.09.2026): отложен ли объект
                // под основание (см. ObjectReserve).
                row.Reserved = info.Reserved;
                // Свойства исходного объекта из справочника — только просмотр (общий приём).
                row.SetCatalogProps(_catalog.BuildReadOnlyFields(info.Name, info.Id));
                if (UnitInput)
                {
                    // Новый интерфейс величин (05.10.2026): «Число» в единице названия либо текущей, «Ед.».
                    var own = OwnOf(row) ?? row.ObjectMeasure;
                    AttachRowUnit(row, info.Name, own);
                }
                else
                {
                    Shown.Attach(row);
                }
                BeforeRows.Add(row);
            }

            MoveBefore(0); // текущий объект для режима формы
        }
        RecalcStalo();

        // ЯРЛЫК ПРИ ОТКРЫТИИ (решение пользователя, 06.10.2026): «Станет» – только если у всех
        // исходных К = 1 (брать часть не из чего); иначе – «Было»: сперва решить, сколько взять.
        if (!preserveSources)
        {
            ActiveTab = BeforeRows.All(r => r.Orig.Qty == 1) ? 1 : 0;
        }
        return true;
    }

    // ==================== ОШИБКА → КУРСОР НА ОШИБОЧНОЕ ЗНАЧЕНИЕ ====================
    //
    // ОБЩЕЕ ПРАВИЛО (решение пользователя): после сообщения курсор стоит на неладном значении
    // (см. FieldFocus). У этого окна свой путь уже был: поле, помеченное FieldEntry.Invalid,
    // курсор находит сам при пересоздании окна после сообщения (EditFlow.FocusInvalid) — такие
    // проверки не трогаем. Ниже — для сообщений, у которых пометки не было.

    /// <summary>Сообщение и просьба поставить курсор в поле. Всегда false — для «return Fail(…)».</summary>
    private bool Fail(string message, FieldEntry? field) => OperationInputFeedback.Fail(_dialog, message, VisibleField(field));

    /// <summary>Скрытое поле измерителя итога (новый интерфейс) – курсор на «Число».</summary>
    private FieldEntry? VisibleField(FieldEntry? field)
    {
        if (UnitInput && _numberField is not null && field is not null && !Fields.Contains(field)
            && _resultFields.Contains(field))
        {
            _numberField.Invalid = true;
            return _numberField;
        }

        return field;
    }

    /// <summary>Поле окна по имени — объекта либо операции (null — нет такого).</summary>
    private FieldEntry? FieldNamed(string name) => AllFields()
        .FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// ПОКАЗАТЬ СТРОКУ «БЫЛО» ПЕРЕД ПРОСЬБОЙ О КУРСОРЕ: форма показывает один объект, и поле
    /// чужой строки окну искать негде. Заодно ярлык — «Было» (см. ActiveTab).
    /// </summary>
    private void ShowBefore(MergePartRowViewModel row)
    {
        var i = BeforeRows.IndexOf(row);
        if (i >= 0)
        {
            MoveBefore(i);
        }

        ActiveTab = 0;
    }

    /// <summary>Первое правимое числовое поле строки «Было» (null — числа заперты); по перечню измерителей.</summary>
    private static FieldEntry? NumberField(MergePartRowViewModel row)
        => Measures.All.Select(row.FieldOf).FirstOrDefault(f => !f.IsReadOnly);

    /// <summary>
    /// Поле строки «Было», о котором говорит текст проверки. Строка отдаёт только текст, а имя
    /// поля в нём стоит в «кавычках» (см. MergePartRowViewModel.Validate) — по нему и узнаём;
    /// не нашлось — первое правимое число.
    /// </summary>
    private static FieldEntry? RowFieldOf(MergePartRowViewModel row, string error)
        => Measures.All.Select(row.FieldOf)
               .FirstOrDefault(f => error.Contains($"«{f.Name}»", StringComparison.Ordinal))
           ?? NumberField(row);

    /// <summary>
    /// Проверить все значения ярлыка «Было» (не больше исходного, не отрицательное,
    /// количество целое, недопустимые свойства). Используется при «ОК» и переходе
    /// на «Стало». Возвращает false и показывает сообщение при первой ошибке.
    /// </summary>
    public bool ValidateBeforeInputs()
    {
        if (!_inputFeedback.CanCommit(_dialog)) return false;
        foreach (var row in BeforeRows)
        {
            var error = row.ValidateCurrent();
            if (error is not null)
            {
                ShowBefore(row);

                // Помечаем поле: курсор находит его и по пометке, когда окно после сообщения
                // строится заново (тест пользователя № 17, 14.09.2026).
                var field = RowFieldOf(row, error);
                if (field is not null)
                {
                    field.Invalid = true;
                }

                return Fail($"Объект «{row.Name}»: {error}", field);
            }
        }

        return true;
    }

    // ==================== Ярлык «Было»: обработка неверного ввода ====================

    private bool _hasInvalidBefore; // сейчас обрабатывается неверный ввод

    /// <summary>
    /// В ярлыке «Было» есть неисправленный неверный ввод. Пока это так, «ОК» и переход на
    /// «Стало» блокируются: обработчик <see cref="ShowRowInvalid"/> укажет на ячейку,
    /// сохранив введённое значение для исправления.
    /// </summary>
    public bool HasInvalidBefore => _hasInvalidBefore;

    /// <summary>
    /// Идёт фиксация правок перед сохранением. Включается в окне на PreviewMouseLeftButtonDown
    /// кнопки — ДО потери фокуса ячейкой. В этом режиме неверное значение НЕ откатывается
    /// (иначе ввод пользователя затирался бы, а курсор не находил ошибочную ячейку): оно
    /// остаётся, помечается <see cref="FieldEntry.Invalid"/>, а сообщение показывается один раз
    /// в <see cref="FinishSaveCommit"/>. Курсор возвращает общий механизм (EditFlow.FocusInvalid).
    /// </summary>
    private bool _saveCommitting;
    private string? _saveMessage;

    /// <summary>Начать фиксацию перед сохранением (идемпотентно).</summary>
    public void BeginSaveCommit()
    {
        if (_saveCommitting)
        {
            return;
        }

        _saveCommitting = true;
        _saveMessage = null;
    }

    /// <summary>Завершить фиксацию: показать отложенное сообщение и вернуть, был ли неверный ввод.</summary>
    public bool FinishSaveCommit()
    {
        _saveCommitting = false;
        var had = _hasInvalidBefore;
        if (_saveMessage is not null)
        {
            var m = _saveMessage;
            _saveMessage = null;
            _hasInvalidBefore = false; // сообщение показываем сами — отложенный сброс не нужен
            _inputFeedback.Show(_dialog, PendingFocusField!, m);
        }

        return had;
    }

    /// <summary>
    /// Неверный ввод в ярлыке «Было» (при любом способе — Enter, клик по «ОК» или по ярлыку
    /// «Стало»). Указание на ошибку откладывается до фиксации правки ячейки.
    /// Значение не откатывается.
    /// </summary>
    private void ShowRowInvalid(MergePartRowViewModel row, FieldEntry field, Action revert, string message)
    {
        if (_hasInvalidBefore) return;
        _hasInvalidBefore = true;
        _inputFeedback.Begin(field, message);
        ActiveTab = 0;
        PendingFocusRow = row;
        PendingFocusField = field;
        if (_saveCommitting) { _saveMessage ??= message; return; }
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            try { _inputFeedback.Show(_dialog, field, message); }
            finally { _hasInvalidBefore = false; }
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    /// Смена «Названия» нового объекта: перечитать свойства справочника. Ввели существующее
    /// имя — свойства становятся read-only со значениями из справочника (если пользователь
    /// успел их изменить — сообщение и восстановление); новое — свойства снова редактируемы.
    /// </summary>
    private void OnNameFieldChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FieldEntry.Value))
        {
            // БЕЗ СООБЩЕНИЯ (решение пользователя): свойства известного названия просто восстанавливаются.
            _catalog.Adjust(_nameField?.Value, _catalogProps, showMessage: false);

            // Коэффициенты пар зависят от итога (13.10.2026): другое название – другое предложение.
            RecalcStalo();
        }
    }

    /// <summary>
    /// ПРАВКА ЧИСЛОВОГО ПОЛЯ РЕЗУЛЬТАТА (любого измерителя): меняется значок типа (см. RefreshType),
    /// а правка пользователя снимает пересчёт этого поля по «Было» и коэффициентам. Прочие числовые
    /// поля НЕ очищаем автоматически: если пользователь заполнил и «Количество», и «Массу», проверка
    /// при сохранении попросит убрать лишнее — иначе (при «тихом» очищении) неясно, какое из
    /// значений будет записано.
    /// </summary>
    private void OnResultFieldChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FieldEntry.Value) || sender is not FieldEntry field)
        {
            return;
        }

        var m = Measures.ByColumn(field.Name);
        if (m is null)
        {
            return;
        }

        if (!m.IsMoney)
        {
            RefreshType();
        }

        if (!_updating[m.Code])
        {
            _edited[m.Code] = true;
        }
    }

    // ==================== Коэффициенты перевода (решение пользователя, 13.09.2026) ====================
    //
    // ВСЕ ПАРЫ (этап 4, вторая волна, 01.10.2026): значение коэффициента читается от СОБСТВЕННОГО
    // измерителя названия («Фт» эталона) – единиц другого измерителя пары на единицу своего. Прежние
    // правила «К↔М» (вес штуки, штук на единицу массы) – частный случай общих.

    private FactorValues FactorsOf(MergePartRowViewModel r)
        => _factors.TryGetValue(r.ObjectId, out var f) ? f : FactorValues.Empty;

    /// <summary>
    /// СОБСТВЕННЫЙ ИЗМЕРИТЕЛЬ ИСХОДНОГО – по формату эталона названия, а не по числам: у составного
    /// штучного с сопутствующей массой он – количество. Эталон молчит – первый заданный показатель.
    /// </summary>
    private Measure? OwnOf(MergePartRowViewModel r)
        => _own.TryGetValue(r.ObjectId, out var m) && m is not null ? m : r.Orig.FirstNonZero();

    /// <summary>Название итога, как вписано сейчас.</summary>
    private string ResultNameNow => (_nameField?.Value ?? string.Empty).Trim();

    /// <summary>
    /// Все исходные одного названия – только тогда пишутся и читаются КОЭФФИЦИЕНТЫ ПАР (решения пользователя, 22.10.2026: сперва
    /// К↔К, затем все пары): два стула – каждый половина «Мебельного набора», а стол и стул – не половины гарнитура, и 1 кг муки,
    /// собранный с яйцами, – не «1 торт».
    /// </summary>
    private bool SameNameSources
        => BeforeRows.Select(r => r.Name.Trim()).Distinct(StringComparer.CurrentCultureIgnoreCase).Count() == 1;

    /// <summary>Название по умолчанию, предложенное окном (DefaultObjectName).</summary>
    private string? _defaultName;

    /// <summary>
    /// КОЭФФИЦИЕНТЫ ОПРЕДЕЛЯЮТСЯ И ПИШУТСЯ ТОЛЬКО ПРИ ПОЛЬЗОВАТЕЛЬСКОМ НАЗВАНИИ ИТОГА (решение пользователя, 22.10.2026): название
    /// осталось предложенным окном – коэффициентов нет, как при снятой «Высчитывать коэффициенты перевода автоматически».
    /// </summary>
    private bool WritesFactors
        => UserSettings.Current.AutoFactors
           && !(_defaultName is not null && string.Equals(ResultNameNow, _defaultName.Trim(), StringComparison.CurrentCultureIgnoreCase));

    /// <summary>Прочитанные коэффициенты пар (исходное, итоговое, вид) – на время окна.</summary>
    private readonly Dictionary<(string, string, Factor), double?> _pairs = new();

    /// <summary>
    /// Коэффициент ПАРЫ «исходное → итог» (13.10.2026): единиц измерителя итога <paramref name="x"/> на единицу собственного
    /// измерителя исходного. Только для переводов с количеством (К↔М, К↔П, К↔О, К↔Д, К↔К); null – пары нет либо итог не назван.
    /// </summary>
    private double? PairTo(MergePartRowViewModel r, Measure x)
    {
        if (OwnOf(r) is not { IsMoney: false } own || Factors.PairBetween(own, x) is not { } kind || ResultNameNow is not { Length: > 0 } result)
        {
            return null;
        }

        // ПАРЫ – ТОЛЬКО У ОДНОИМЁННЫХ ИСХОДНЫХ (решения пользователя, 22.10.2026): два стула – каждый половина «Мебельного набора»,
        // а стол и стул, собранные в «Мебельный гарнитур», его половинами не являются.
        if (!SameNameSources)
        {
            return null;
        }

        var key = (r.Name.Trim(), result, kind);
        if (!_pairs.TryGetValue(key, out var v))
        {
            _pairs[key] = v = _repo.PairFactor(key.Item1, result, kind);
        }

        return v;
    }

    /// <summary>
    /// Множитель перевода собственной величины исходного в измеритель <paramref name="x"/> (null – нет): коэффициент названия
    /// (М↔П, М↔О, М↔Д) либо пары «исходное → итог» (с количеством, 13.10.2026).
    /// </summary>
    private double? FactorTo(MergePartRowViewModel r, Measure x)
        => OwnOf(r) is { } own && own != x
            ? Factors.Between(own, x) is not null ? FactorsOf(r).To(own, x) : PairTo(r, x)
            : null;

    /// <summary>
    /// Исходный без измерителя итога, чья собственная величина в него ПЕРЕВОДИМА: измеритель известен,
    /// не денежный, перевод с итогом есть (у названия либо у пары), номинала рядом нет (объект с номиналом прежде считался
    /// «денежным» и коэффициентов не давал – сохранено).
    /// </summary>
    private bool IsConvertibleRow(MergePartRowViewModel r, Measure x)
        => OwnOf(r) is { IsMoney: false } own && own != x
           && Factors.Kind(own, x) is not null
           && r.Orig.Value(Measures.Sum) == 0m;

    /// <summary>Взятая собственная величина исходного.</summary>
    private double TakenOwn(MergePartRowViewModel r) => OwnOf(r) is { } own ? (double)r.Taken.Value(own) : 0d;

    /// <summary>
    /// ВЕЛИЧИНА ИТОГА ПО КОЭФФИЦИЕНТАМ в сохраняющем измерителе X: взятое X у исходных с этим
    /// измерителем + собственная величина прочих × их коэффициент в X (у массы – прежнее «масса
    /// весовых + штуки × К↔М»). null – предложить нечего: исходных без X нет, у кого-то из них
    /// перевода нет (пары, значения) либо это денежный объект.
    /// </summary>
    private double? ValueByFactors(Measure x)
    {
        var others = BeforeRows.Where(r => !HasMeasure(r, x)).ToList();
        if (others.Count == 0 || others.Any(r => !IsConvertibleRow(r, x) || FactorTo(r, x) is null))
        {
            return null;
        }

        var value = BeforeRows.Where(r => HasMeasure(r, x)).Sum(r => (double)r.Taken.Value(x))
                    + others.Sum(r => TakenOwn(r) * FactorTo(r, x)!.Value);
        return Math.Round(value, 4, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// ИСХОДНЫЕ ШТУЧНОГО ИТОГА ПО НАЗВАНИЯМ (13.10.2026): название, первая строка, собственный измеритель, взятая величина.
    /// Денежные и с номиналом, без известного измерителя, с нулевым взятым – не участвуют (пары у них нет).
    /// </summary>
    private List<(string Name, MergePartRowViewModel Row, Measure Own, double Taken)> PieceSources()
        => BeforeRows
            .Where(r => OwnOf(r) is { IsMoney: false } && r.Orig.Value(Measures.Sum) == 0m)
            .GroupBy(r => r.Name.Trim(), StringComparer.CurrentCultureIgnoreCase)
            .Select(g => (g.Key, g.First(), OwnOf(g.First())!, g.Sum(TakenOwn)))
            .Where(s => s.Item4 > 0d)
            .ToList();

    /// <summary>
    /// КОЛИЧЕСТВО ШТУЧНОГО ИТОГА ПО КОЭФФИЦИЕНТАМ ПАР (решение пользователя, 13.10.2026): каждое исходное по своей паре
    /// «исходное → итог» говорит, сколько итогов из него выходит (1 кг муки → 1 торт, 2 яйца → 1 торт) – это рецепт, а не
    /// слагаемые. Предложение – их общее число (целое, не меньше 1), если пары есть у всех исходных и они согласны; иначе null.
    /// Прежде счёт складывал штуки исходных (4 ножки + столешница = 5 столов) и брал вес штуки названия.
    /// </summary>
    private int? QtyByFactors()
    {
        var sources = PieceSources();
        if (sources.Count == 0)
        {
            return null;
        }

        int? common = null;
        foreach (var s in sources)
        {
            if (PairTo(s.Row, Measures.Qty) is not { } k)
            {
                return null;
            }

            var q = Math.Max(1, (int)Math.Round(s.Taken * k, MidpointRounding.AwayFromZero));
            if (common is int c && c != q)
            {
                return null;
            }

            common = q;
        }

        return common;
    }

    /// <summary>
    /// ПАРЫ ШТУЧНОГО ИТОГА (решение пользователя, 13.10.2026; прежде при штучном итоге коэффициент не вычислялся – как раз
    /// из-за неоднозначности, которую снимают пары): у каждого исходного названия – коэффициент «исходное → итог» = количество
    /// итога ÷ взятая собственная величина (К↔К у штучных, К↔М, К↔П, К↔О, К↔Д у прочих). Новые пишутся без вопроса;
    /// изменившиеся – после вопроса о переписывании. Плановая операция и снятая «Высчитывать коэффициенты автоматически» –
    /// ничего. false – записывать нельзя (пользователь отказался).
    /// </summary>
    private bool PieceResultPairs(int qty, bool planned, FieldEntry? field, string resultName,
        List<(int ObjectId, string Name, Factor Factor, double Value)> staged)
    {
        if (planned || !WritesFactors || resultName.Length == 0)
        {
            return true;
        }

        var rewrites = new List<string>();
        var fresh = new List<(int ObjectId, string Name, Factor Factor, double Value)>();
        foreach (var s in PieceSources())
        {
            if (string.Equals(s.Name, resultName, StringComparison.CurrentCultureIgnoreCase)
                || Factors.PairBetween(s.Own, Measures.Qty) is not { } kind
                || !SameNameSources)   // пары – только у одноимённых (22.10.2026)
            {
                continue;
            }

            var value = qty / s.Taken;
            if (PairTo(s.Row, Measures.Qty) is { } old)
            {
                if (Math.Abs(Math.Round(old, 4, MidpointRounding.AwayFromZero) - Math.Round(value, 4, MidpointRounding.AwayFromZero)) < 1e-9)
                {
                    continue;
                }

                rewrites.Add(PairRewriteLine(kind, s.Name, resultName, old, value));
            }

            fresh.Add((s.Row.ObjectId, s.Name, kind, value));
        }

        if (rewrites.Count > 0 && !_dialog.Confirm(PairRewriteQuestion(rewrites)))
        {
            ActiveTab = 1;
            FieldFocus.Request(VisibleField(field));
            return false;
        }

        staged.AddRange(fresh);
        return true;
    }

    /// <summary>
    /// НОВЫЙ КОЭФФИЦИЕНТ, ОПРЕДЕЛЁННЫЙ ПОЛЬЗОВАТЕЛЕМ (обобщение веса штуки, этап 4): итог в X, среди
    /// исходных ровно одно название с собственным измерителем Y ≠ X (пара Y↔X есть), остальные – в X:
    /// коэффициент названия = (итог − сумма X остальных) / взятая собственная величина. null –
    /// определять нечего: операция плановая (величина – прогноз, не измерение), названий без X
    /// несколько (делёж между ними неизвестен), среди них денежный либо непереводимый, или итог равен
    /// предложенному по прежнему коэффициенту – он не изменился.
    /// </summary>
    private (int ObjectId, string Name, Factor Factor, double Value)? NewFactor(
        Measure x, double result, double withMeasure, bool planned)
    {
        if (planned)
        {
            return null;
        }

        var others = BeforeRows.Where(r => !HasMeasure(r, x)).ToList();
        if (others.Count == 0 || others.Any(r => !IsConvertibleRow(r, x))
            || others.Select(r => r.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != 1
            || others.Select(OwnOf).Distinct().Count() != 1)
        {
            return null;
        }

        var count = others.Sum(TakenOwn);
        if (count <= 0d)
        {
            return null;
        }

        if (FactorTo(others[0], x) is { } known
            && Math.Abs(Math.Round(result, 4, MidpointRounding.AwayFromZero)
                        - Math.Round(withMeasure + count * known, 4, MidpointRounding.AwayFromZero)) < 1e-9)
        {
            return null;
        }

        return (others[0].ObjectId, others[0].Name.Trim(), Factors.Kind(OwnOf(others[0])!, x)!,
            (result - withMeasure) / count);
    }

    /// <summary>Значок «Тип» строки «Стало» (см. Build).</summary>
    private FieldEntry? _typeField;

    /// <summary>
    /// ЗНАЧОК ТИПА СЛЕДУЕТ ЗА ЗАПОЛНЕННЫМ ЧИСЛОМ: сохраняющий измеритель без количества — его код
    /// (масса 1, объём 3, длина 4, площадь 5), иначе штучный (0). Заполнено несколько — покажем
    /// первый по перечню (при количестве — штучный), а запись попросит оставить одно.
    /// </summary>
    private void RefreshType()
    {
        if (_typeField is null)
        {
            return;
        }

        var set = SetResultMeasures();
        _typeField.IconValue = set.Count > 0 && !set[0].IsPiece ? set[0].Code : 0;
    }

    /// <summary>
    /// Сумма взятого по измерителю ТОЛЬКО У СТРОК, ГДЕ ОН ЗАДАН (исходное больше нуля): нули прочих
    /// строк сумму не меняют, а перечень «где стоит» нужен сообщению о запрете (см. TryCommit).
    /// </summary>
    private decimal TakenTotal(Measure m) => BeforeRows.Aggregate(0m, (acc, r) => acc + r.Taken.Value(m));

    /// <summary>Есть ли у строки «Было» этот измеритель (исходное больше нуля).</summary>
    private static bool HasMeasure(MergePartRowViewModel r, Measure m) => r.Orig.Value(m) > 0m;

    /// <summary>Пересчитать числа ярлыка «Стало» по взятым частям из ярлыка «Было».</summary>
    private void RecalcStalo()
    {
        var totalMass = (double)TakenTotal(Measures.Mass);
        var totalSum = TakenTotal(Measures.Sum);

        // РАБОЧЕЕ ВРЕМЯ РЕЗУЛЬТАТА — сумма долей, уходящих со взятыми частями (правило «д»).
        // Ровно то же складывает и запись в базу, только уже по созданным объектам.
        if (_laborFields is not null)
        {
            var totalWork = AL.Data.Labor.Zero;
            foreach (var r in BeforeRows)
            {
                totalWork += r.TakenLabor;
            }

            // ПЛЮС ВРЕМЯ, ВЛОЖЕННОЕ В ЭТОЙ ОПЕРАЦИИ (строка «Работа выполнена»): база прибавит его
            // к тому же итогу, и окно обязано показывать то, что будет записано.
            totalWork += Labour.Current;

            _laborFields[0].Value = AL.Data.WorkTimeRule.EditText(totalWork.Consumed);
            _laborFields[1].Value = AL.Data.WorkTimeRule.EditText(totalWork.Spent);
        }


        // Поля пересчитываем, пока их не правил пользователь (см. _edited):
        //   «Масса»      — известен «К↔М» всех штучных — масса по коэффициентам (и у «Собрать», и у
        //                  «Сплавить», решение пользователя, 13.09.2026); иначе у «Сплавить» — сумма
        //                  масс ВЗЯТЫХ весовых частей (для «все штучные» она 0 → поле пусто, массу
        //                  задаст пользователь), у «Собрать» поле пусто;
        //   «Количество» — известен «К↔М» всех весовых — количество по коэффициентам; иначе прежнее
        //                  умолчание (1, у «Сплавить» из одних весовых — пусто; так же при общем
        //                  объёме, длине, площади);
        //   «Объём», «Длина», «Площадь» (этап 3, 27.09.2026) — у «Сплавить» сумма взятого, если
        //                  измеритель у ВСЕХ исходных (решение пользователя); известны коэффициенты
        //                  всех исходных без этого измерителя — величина по ним (этап 4);
        //   «Номинал»    — сумма номиналов взятых частей (заданный пользователем не трогается —
        //                  актуально для «Сплавить»).
        foreach (var m in Measures.All)
        {
            if (ResultField(m) is not { } field || _edited[m.Code])
            {
                continue;
            }

            string value;
            if (m.IsPiece)
            {
                value = QtyByFactors() is { } byFactors
                    ? byFactors.ToString(CultureInfo.CurrentCulture)
                    : !_mix || _commonMeasure is null ? "1" : string.Empty;
            }
            else if (m.IsMoney)
            {
                value = MoneyText(totalSum);
            }
            else if (ValueByFactors(m) is { } byFactors)
            {
                // Величина по коэффициентам исходных – в любом сохраняющем измерителе (этап 4).
                value = NumberText(byFactors);
            }
            else if (m == Measures.Mass)
            {
                value = _mix && totalMass > 0d ? NumberText(totalMass) : string.Empty;
            }
            else
            {
                value = _mix && _commonMeasure == m ? NumberText((double)TakenTotal(m)) : string.Empty;
            }

            _updating[m.Code] = true;
            try
            {
                field.Value = value;
            }
            finally
            {
                _updating[m.Code] = false;
            }
        }

        SyncNumberFromHidden();
        ApplyFactorLock();
    }

    public bool TryCommit()
    {
        if (!_inputFeedback.CanCommit(_dialog)) return false;
        if (!TextLengthRule.Validate(_dialog, AllFields(), BeforeRows.SelectMany(row => row.FormFields))) return false;
        using var tool = Labour.UseTool();
        // С ЧИСТОГО ЛИСТА: старые пометки «неверно» снимаем, иначе курсор вернётся на них
        // (см. InvalidMarks).
        InvalidMarks.Clear(AllFields());
        InvalidMarks.ClearRows(BeforeRows);

        // «ЧИСЛО» И «ЕДИНИЦА ИЗМЕРЕНИЯ» (05.10.2026): величина – в скрытое поле своего измерителя (в основной единице),
        // прочие – пусто; дальше проверки и запись прежние.
        if (UnitInput && _numberField is not null)
        {
            if (string.IsNullOrWhiteSpace(_numberField.Value))
            {
                _numberField.Invalid = true;
                return Fail(NumericField.EmptyMessage, _numberField);
            }

            if (PushNumberToHidden() is { } unitError)
            {
                _numberField.Invalid = true;
                return Fail(unitError, _numberField);
            }
        }

        string Get(string n) => AllFields()
            .FirstOrDefault(f => string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase))?.Value ?? string.Empty;

        var now = AppClock.Now;
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));

        if (!TryParseDate(Get(FRegTime), out var regDate))
        {
            return Fail("Ошибочный формат «Момента регистрации»: ожидается ДД-ММ-ГГГГ ЧЧ:ММ.", FieldNamed(FRegTime));
        }

        if (!TryParseDate(Get(FOpTime), out var opTime))
        {
            return Fail("Ошибочный формат «Момента операции»: ожидается ДД-ММ-ГГГГ ЧЧ:ММ.", FieldNamed(FOpTime));
        }

        // ВЛОЖЕННЫЙ В ЭТОЙ ОПЕРАЦИИ ТРУД (строка «Работа выполнена») — читаем до записи.
        if (!Labour.TryRead(out var addedWork, out var workError))
        {
            // Ярлык здесь переключать не нужно: нижняя таблица в этом окне стои́т ПОД
            // ярлыками и видна всегда — помеченную ячейку пользователь увидит сразу.
            return OperationInputFeedback.Fail(_dialog, workError ?? "Ошибочное значение трудового времени.", Labour.Field);
        }

        if (!Labour.ToolChanged && CorrectionOperationId is int original && _originalInputs?.IsTextOnly(opTime, addedWork, CorrectionInputs()) == true)
        {
            try
            {
                LatestOperationEdit.SaveText(_repo, original, Get(FComment), OperationFields, CorrectionValues,
                    CorrectionInitiator);
                return true;
            }
            catch (Exception ex)
            {
                _dialog.ShowError($"Не удалось записать исправление. {ex.Message}");
                return false;
            }
        }

        if (!OperationTimeRule.ValidateRegistration(_repo, _sourceIds, regDate, _dialog, FieldNamed(FRegTime))) return false;

        if (regDate > now)
        {
            return Fail("Момент регистрации не может быть позже текущего момента.", FieldNamed(FRegTime));
        }

        // Общее правило: операция с объектом всегда позже его поступления.
        if (!OperationTimeRule.Validate(opTime, _latestArrival, DateFormat, _dialog, _sourcePlanned, regDate,
                AllFields().FirstOrDefault(f => string.Equals(f.Name, FOpTime, StringComparison.OrdinalIgnoreCase))))
        {
            return false;
        }

        // Время операции может быть больше текущего — тогда получится плановый объект. Но только
        // над плановыми объектами: над фактическими плановая операция запрещена (см. правило).
        if (!OperationTimeRule.ValidateNotPlannedOverFact(opTime, regDate, _anySourceFact, _dialog,
                AllFields().FirstOrDefault(f => string.Equals(f.Name, FOpTime, StringComparison.OrdinalIgnoreCase))))
        {
            return false;
        }

        if (_nameField is not null) _nameField.Invalid = false;

        var newName = Get(FName).Trim();
        if (newName.Length == 0)
        {
            if (_nameField is not null) _nameField.Invalid = true;
            _dialog.ShowMessage("Укажите название нового объекта.");
            return false;
        }

        // «Сплавить»: название нового объекта не может совпадать с названием простого
        // (несложного, «Сложный» = false) смешиваемого объекта.
        if (_mix)
        {
            var clash = _sourceInfos.FirstOrDefault(o =>
                !o.Complex && string.Equals((o.Name ?? string.Empty).Trim(), newName, StringComparison.OrdinalIgnoreCase));
            if (clash is not null)
            {
                if (_nameField is not null) _nameField.Invalid = true;
                _dialog.ShowMessage(
                    $"Название «{newName}» совпадает с названием объекта, участвующего "
                        + $"в смешивании. Укажите другое название.");
                return false;
            }
        }

        var expensePhaseValues = AllFields()
            .Where(f => f.FieldGroup == "phaseExpense" && f.SourceFieldId is int && !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value.Trim()))
            .ToList();

        var incomePhaseValues = AllFields()
            .Where(f => f.FieldGroup == "phaseIncome" && f.SourceFieldId is int && !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value.Trim()))
            .ToList();

        var operationValues = AllFields()
            .Where(f => f.FieldGroup == "operation" && f.SourceFieldId is int && !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value.Trim()))
            .ToList();

        var comment = Get(FComment).Trim();

        // Свойства нового объекта справочника — из строк-свойств «Стало» (общий приём).
        // Новое название → запись заводится с этими свойствами; существующее → репозиторий
        // берёт готовую запись и словарь игнорирует.
        var newCatalogValues = _catalog.CollectValues(_catalogProps);

        // Проверка всех значений ярлыка «Было» (в т.ч. недопустимые свойства).
        if (!ValidateBeforeInputs())
        {
            return false;
        }

        // Из ярлыка «Было» — что берётся от каждого объекта (целиком или часть).
        var parts = new List<MergePartInput>();
        foreach (var row in BeforeRows)
        {
            if (!row.IsWhole && !row.HasAnyPositive)
            {
                ShowBefore(row);
                return Fail(
                    $"Укажите, какую часть объекта «{row.Name}» взять (хотя бы один "
                        + $"показатель должен быть больше нуля).", NumberField(row));
            }

            // Взятое — по всем измерителям (этап 3, 27.09.2026).
            parts.Add(MergePartInput.Of(row.ObjectId, row.IsWhole, row.Taken));
        }

        if (parts.Count < MinSources)
        {
            _dialog.ShowMessage(_mix
                ? "Для сплавления нужно не менее двух объектов."
                : "Для сборки нужно не менее двух объектов.");
            return false;
        }

        // Сумма нового объекта: правил пользователь — пишем его значение; не правил —
        // репозиторий посчитает её сам по взятым частям (как раньше).
        decimal? newSum = null;
        if (_sumEdited)
        {
            var sumText = Get("Номинал").Trim();
            if (sumText.Length == 0)
            {
                newSum = 0m;
            }
            else if (decimal.TryParse(sumText.Replace(',', '.'), NumberStyles.Any,
                         CultureInfo.InvariantCulture, out var parsedSum) && parsedSum >= 0m)
            {
                newSum = decimal.Round(parsedSum, 2, MidpointRounding.AwayFromZero);
            }
            else
            {
                ActiveTab = 1; // «Номинал» результата — на ярлыке «Стало»
                return Fail(decimal.TryParse(sumText.Replace(',', '.'), NumberStyles.Any,
                        CultureInfo.InvariantCulture, out _)
                    ? NumericField.NonNegativeMessage
                    : NumericField.InvalidFormatMessage, _sumField);
            }
        }

        // ЧИСЛОВОЕ ПОЛЕ РЕЗУЛЬТАТА — РОВНО ОДНО (правило Системы), А КАКОЕ — РЕШАЕТ ПОЛЬЗОВАТЕЛЬ
        // (решение пользователя): «Количество» — штучный результат, «Масса» — весовой, «Объём»,
        // «Длина», «Площадь» — объёмный, протяжённый, плоский (этап 3, 27.09.2026). Так и у
        // «Собрать», и у «Сплавить»; прежние запреты (собранное — только штучное, сплав — только
        // весовой) сняты. То же правило у сплавления единиц и расплавления
        // (см. RemeltOperationViewModel).

        // ТЕКСТ В ЧИСЛОВОМ ПОЛЕ — НЕДОПУСТИМЫЙ ФОРМАТ (тест пользователя № 16, 14.09.2026). Прежде
        // «ошибка» считалась «поле не задано»: при заполненном втором поле операция молча
        // записывалась, а текст пропадал. Проверка — до счёта «сколько полей заполнено».
        if (ObjectNumericRule.FirstBad(EditableResultFields.ToArray()) is { } badField)
        {
            ActiveTab = 1;
            badField.Invalid = true;
            return Fail(ObjectNumericRule.FormatMessage(badField.Name, badField.Value), badField);
        }

        var set = SetResultMeasures();
        if (set.Count != 1)
        {
            ActiveTab = 1;
            // Заполнено несколько — курсор во второе из заполненных (его и стирать); пусто — в «Количество».
            return Fail(set.Count > 1
                    ? ResultMeasureWords.TooManyMessage(set)
                    : ResultMeasureWords.NoneMessage(),
                set.Count > 1 ? ResultField(set[1]) : _qtyField);
        }

        var measure = set[0];
        var measureField = ResultField(measure);
        var measureText = Get(measure.Field).Trim();

        // НЕСОВМЕСТИМЫЙ ИТОГ ЗАПРЕЩЁН (решение пользователя, 01.10.2026): объём, длина и площадь между
        // собой не переводятся – «штучный + объёмный ≠ протяжённый». Исходный годится, если измеритель
        // итога у него есть либо между его собственным измерителем и итогом есть прямая пара
        // коэффициента (существование пары, а не заполненность значения). То же – в базе.
        foreach (var row in BeforeRows)
        {
            if (OwnOf(row) is { } own && !MeasureConversion.Joins(own, row.Orig, measure))
            {
                ActiveTab = 1;
                return Fail(MeasureConversion.JoinMessage(row.Name, own, measure), measureField);
            }
        }

        // ВЕЛИЧИНЫ ИТОГА ПО ВСЕМ ИЗМЕРИТЕЛЯМ (этап 3): штучный — количество, сохраняющие показатели
        // нулями (как прежде масса: собранная штука сопутствующих чисел не несёт); нештучный —
        // ровно один сохраняющий измеритель, количество и прочие сохраняющие — нули (у объекта
        // один определяющий измеритель). Номинал — заданный пользователем либо пусто (репозиторий
        // возьмёт сумму номиналов частей, как прежде при newSum = null).
        Amounts newValues;
        (int ObjectId, string Name, Factor Factor, double Value)? pieceFactor = null;
        var severalFactors = new List<(int ObjectId, string Name, Factor Factor, double Value)>();
        if (measure.IsPiece)
        {
            if (!int.TryParse(measureText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var q) || q < 1)
            {
                ActiveTab = 1;
                return Fail(NumericField.PositiveIntegerMessage, _qtyField);
            }

            newValues = Amounts.Single(Measures.Qty, q);
            foreach (var cm in Measures.Conserved)
            {
                newValues = newValues.With(cm, 0m);
            }

            // ПАРЫ «ИСХОДНОЕ → ИТОГ» (решение пользователя, 13.10.2026): прежде при штучном итоге коэффициент не вычислялся.
            if (!PieceResultPairs(q, opTime > regDate || _sourcePlanned, _qtyField, newName, severalFactors))
            {
                return false;
            }
        }
        else
        {
            if (!double.TryParse(measureText.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture,
                    out var m) || Math.Round(m, 4, MidpointRounding.AwayFromZero) <= 0d)
            {
                ActiveTab = 1;
                return Fail(ResultMeasureWords.PositiveMessage(measure), measureField);
            }

            // Если в сплав или сборку вошли объекты БЕЗ ЭТОГО ИЗМЕРИТЕЛЯ (штучные — без массы), они
            // добавляют величину — итог обязан превышать сумму исходных с этим измерителем, оставить
            // его равным им нельзя. Правило массы (решение пользователя, 13.09.2026) — то же для
            // объёма, длины и площади (этап 3).
            var withMeasure = (double)TakenTotal(measure);
            if (BeforeRows.Any(r => !HasMeasure(r, measure)) && m <= withMeasure + 1e-9)
            {
                ActiveTab = 1;
                // Формат сообщения — решение пользователя, 13.09.2026: величина и строки «Было»,
                // где стоят объекты с этим измерителем.
                var rowsWith = BeforeRows
                    .Select((r, i) => (Row: r, No: i + 1))
                    .Where(x => HasMeasure(x.Row, measure))
                    .Select(x => x.No.ToString(CultureInfo.CurrentCulture));
                return Fail(ResultMeasureWords.MustExceedMessage(measure)
                    + $"величина {withMeasure.ToString("0.####", CultureInfo.CurrentCulture)}, "
                    + $"строка {string.Join(", ", rowsWith)}.", measureField);
            }

            // ИЗМЕРИТЕЛЬ ЕСТЬ У ВСЕХ ИСХОДНЫХ – ОН СОХРАНЯЕТСЯ: итог равен сумме взятого (решение пользователя, 05.10.2026:
            // «взял 1 кг помидоров и 1 кг кабачков, вписал 3 кг – Система должна была запретить»). Окно предлагает именно
            // сумму; другое число – отказ. В базе – та же страховка (MergeObjectParts).
            if (BeforeRows.All(r => HasMeasure(r, measure))
                && measure.Units((decimal)m) != measure.Units((decimal)withMeasure))
            {
                ActiveTab = 1;
                var baseUnit = Units().FirstOrDefault(u => u.Measure == measure && u.IsBase)?.Name.ToLower(CultureInfo.CurrentCulture);
                var unitText = baseUnit is null ? string.Empty : " (" + baseUnit + ")";
                return Fail(ResultMeasureWords.MustEqualMessage(measure)
                    + withMeasure.ToString("0.####", CultureInfo.CurrentCulture) + unitText + ".",
                    measureField);
            }

            // НОВЫЙ КОЭФФИЦИЕНТ – для любой пары с сохраняющим измерителем итога (этап 4, решение
            // пользователя: «коэффициенты высчитываются в операциях и для новых полей»); у весового
            // итога из штучных – прежний вес штуки «К↔М».
            // ИТОГ ПО КОЭФФИЦИЕНТАМ (решения пользователя, 12.10.2026): поправлен – запрет либо вопрос о переписывании.
            if (!CheckFactorProposal(measure, m, measureField))
            {
                return false;
            }

            pieceFactor = NewFactor(measure, m, withMeasure, planned: opTime > regDate || _sourcePlanned);

            // НЕСКОЛЬКО НАЗВАНИЙ БЕЗ ИЗМЕРИТЕЛЯ (решения пользователя, 12.10.2026): недостающие коэффициенты – вычислить либо
            // спросить величину взятого.
            if (!SeveralNameFactors(measure, m, withMeasure, opTime > regDate || _sourcePlanned, measureField, severalFactors))
            {
                return false;
            }

            newValues = Amounts.Single(measure, (decimal)m).With(Measures.Qty, 0m);
            foreach (var cm in Measures.Conserved.Where(cm => cm != measure))
            {
                newValues = newValues.With(cm, 0m);
            }
        }

        newValues = newValues.With(Measures.Sum, newSum);

        // Валюта — только номинал. Результат «Собрать»/«Сплавить» всегда натуральный (штучный,
        // весовой, объёмный …; см. выше), денежным не бывает, — значит имя валюты ему не
        // подходит: иначе после авто-соединения валюта стала бы штучной/весовой.
        var curErr = ObjectNumericRule.ValidateCurrencyName(
            _repo.GetCurrencyObjectNames(), newName, isMoney: false);
        if (curErr is not null)
        {
            if (_nameField is not null) _nameField.Invalid = true;
            _dialog.ShowMessage(curErr);
            return false;
        }

        // НОВЫЙ КОЭФФИЦИЕНТ — БЕЗ ВОПРОСА (решение пользователя, 19.09.2026; прежде спрашивали):
        // пишется, если включено «Высчитывать коэффициенты перевода автоматически». Только после
        // удачной записи операции.
        var writeFactor = pieceFactor is not null && WritesFactors;

        try
        {
            // Новое название → завести объект в справочнике со свойствами (проверенным
            // путём «Добавить»). Существующее — не трогаем. Дальше репозиторий найдёт
            // запись по имени в общем порядке. ЗАВЕДЁННОЕ ЗДЕСЬ имя передаём операции: в
            // справочнике оно уже есть, но для ЦЕНЫ это название новое (правила «в» и «г»).
            var createdNames = _catalog.EnsureRecord(newName, _catalogProps) is string made
                ? new[] { made }
                : null;

            // Коэффициент – в транзакции операции (решение пользователя, 08.10.2026: всё действие – одной транзакцией;
            // строка архива – со ссылкой на её блок).
            if (writeFactor)
            {
                StageFactor(pieceFactor!.Value.ObjectId, pieceFactor.Value.Name, newName, pieceFactor.Value.Factor, pieceFactor.Value.Value);
            }

            foreach (var (objectId, name, factor, value) in severalFactors)
            {
                StageFactor(objectId, name, newName, factor, value);
            }

            // Прежние newQty/newMass/newSum — согласованно с newValues (репозиторий при заданных
            // величинах их не читает).
            var blockId = _repo.MergeObjectParts(parts, regDate, opTime, newName, newCatalogValues,
                comment.Length == 0 ? null : comment, expensePhaseValues, incomePhaseValues, operationValues,
                _mix, newSum, newValues.Qty, newValues.Mass, createdNames, addedWork, newValues,
                CorrectionOperationId, CorrectionInitiator);

            return true;
        }
        catch (AL.Data.AutoMergeStructureException ex)
        {
            // ТЁЗКА С ДРУГИМ УСТРОЙСТВОМ ИЛИ ДРУГИМ ЧИСЛОВЫМ ПОЛЕМ. Отказ всегда про НАЗВАНИЕ
            // результата — его и правит пользователь, — поэтому курсор ставим туда (общее
            // правило Системы: сообщение об ошибке возвращает к ошибочному значению).
            return Fail(ex.Message, _nameField);
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось соединить объекты. {ex.Message}");
            return false;
        }
        finally
        {
            // Отложенное (названия, Рв на полученное) – только этой попытке записи (решение пользователя, 08.10.2026: всё действие – одной транзакцией).
            _repo.DiscardStaged();
        }
    }

    /// <summary>Денежное представление: пусто при нуле, иначе два знака после запятой.</summary>
    private static string MoneyText(decimal v)
        => v == 0 ? string.Empty : v.ToString("0.00", CultureInfo.CurrentCulture);

    private static string NumberText(object? v)
    {
        if (v is null)
        {
            return string.Empty;
        }

        return v switch
        {
            double d => d == 0 ? string.Empty : d.ToString(CultureInfo.CurrentCulture),
            decimal m => m == 0 ? string.Empty : m.ToString(CultureInfo.CurrentCulture),
            int i => i == 0 ? string.Empty : i.ToString(CultureInfo.CurrentCulture),
            _ => v.ToString() ?? string.Empty
        };
    }

    private static bool TryParseDate(string? s, out DateTime value)
    {
        if (DateTime.TryParseExact(s, DateFormat, CultureInfo.CurrentCulture, DateTimeStyles.None, out value))
        {
            return true;
        }

        return DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.None, out value);
    }
}

/// <summary>
/// СЛОВА СООБЩЕНИЙ ОБ ИЗМЕРИТЕЛЕ ИТОГА («Собрать»/«Сплавить», «Расплавить», сплавление единиц;
/// этап 3 «новых измерителей», 27.09.2026). Русские слова склоняются здесь: у перечня измерителей
/// падежей и рода нет, а сообщения о массе (решение пользователя, 13–14.09.2026) обязаны остаться
/// прежними слово в слово.
/// </summary>
internal static class ResultMeasureWords
{
    /// <summary>Пояснение к полю в скобках: «(штучный объект)», «(весовой)», «(объёмный)» …</summary>
    private static string Note(Measure m) => m.IsPiece ? "штучный объект" : m.Word;

    /// <summary>
    /// Заполнено несколько числовых полей — перечисляются ИМЕННО ЗАПОЛНЕННЫЕ (у «Количества» и «Массы» —
    /// прежний текст, редакция пользователя, 14.09.2026).
    /// </summary>
    public static string TooManyMessage(IEnumerable<Measure> filled)
        => "Заполните одно числовое поле: "
           + string.Join(", ", filled.Select(m => $"либо «{m.Field}» ({Note(m)})")) + ".";

    /// <summary>Ни одно числовое поле не заполнено — перечисляются все натуральные измерители.</summary>
    public static string NoneMessage()
    {
        var all = Measures.All.Where(m => !m.IsMoney).Select(m => $"«{m.Field}» ({Note(m)})").ToList();
        return "Впишите число результата: "
               + string.Join(", ", all.Take(all.Count - 1)) + " либо " + all[^1] + ".";
    }

    /// <summary>«„Масса“ результата должна быть положительным числом.» — с родом измерителя.</summary>
    public static string PositiveMessage(Measure m)
        => NumericField.PositiveMessage;

    /// <summary>
    /// Начало запрета «итог обязан превышать исходные с этим измерителем»: у массы — прежний текст
    /// (решение пользователя, 13.09.2026), у прочих — по его образцу.
    /// </summary>
    public static string MustExceedMessage(Measure m)
        => $"{m.Field} на выходе {Must(m)} превышать {Accusative(m)} исходных {Adjective(m)} объектов: ";

    /// <summary>Начало запрета «итог равен сумме взятого» (измеритель есть у всех исходных, 05.10.2026).</summary>
    public static string MustEqualMessage(Measure m)
        => $"{m.Field} на выходе {Must(m)} равняться {Dative(m)} взятых частей: ";

    /// <summary>
    /// Начало запрета «итог равен величине по коэффициентам перевода» (переписать коэффициент нельзя; решение пользователя,
    /// 12.10.2026). Общий окну и базе.
    /// </summary>
    public static string ByFactorsMessage(Measure m)
        => $"{m.Field} на выходе {Must(m)} равняться {Dative(m)} по коэффициентам перевода исходных объектов: ";

    /// <summary>То же у «Расплавить» и сплавления единиц: исходный один.</summary>
    public static string ByFactorOfSourceMessage(Measure m)
        => $"{m.Field} на выходе {Must(m)} равняться {Dative(m)} по коэффициенту перевода исходного объекта: ";

    /// <summary>Дательный падеж: массе, объёму, длине, площади.</summary>
    private static string Dative(Measure m) => m.Code switch
    {
        1 => "массе",
        3 => "объёму",
        4 => "длине",
        5 => "площади",
        _ => m.Field.ToLowerInvariant()
    };

    /// <summary>«должна»/«должен» — по роду слова.</summary>
    private static string Must(Measure m) => m == Measures.Volume ? "должен" : "должна";

    /// <summary>Винительный падеж: массу, объём, длину, площадь.</summary>
    private static string Accusative(Measure m) => m.Code switch
    {
        1 => "массу",
        3 => "объём",
        4 => "длину",
        5 => "площадь",
        _ => m.Field.ToLowerInvariant()
    };

    /// <summary>Родительный падеж множественного числа слова формата: весовых, объёмных, протяжённых, плоских.</summary>
    private static string Adjective(Measure m) => m.Code switch
    {
        1 => "весовых",
        3 => "объёмных",
        4 => "протяжённых",
        5 => "плоских",
        _ => m.Word
    };
}
