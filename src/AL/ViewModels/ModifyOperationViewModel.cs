using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// Встроенное окно «Изменить объекты» с ярлыками «Было»/«Стало». «Было» — выбранные объекты
/// (просмотр). «Стало» — те же объекты с правкой числовых полей и свойства фаз/операции.
/// Добавлять/убирать объекты нельзя; количество в «Было» и «Стало» строго равно, поэтому
/// текущий объект (в режиме формы) общий: при переходе на другую вкладку остаётся тот же.
/// По «ОК» каждый объект выбывает и добавляется с новыми значениями (операция «Изменить», №6).
/// </summary>
public sealed partial class ModifyOperationViewModel : ObservableObject, IBeforeAfterOperation, IWorkTimeAware
{
    public const string DateFormat = "dd-MM-yyyy HH:mm";
    public const string FRegTime = "Момент регистрации";
    public const string FOpTime = "Момент операции";
    public const string FComment = "Комментарий";

    private enum NumField { Qty, Mass, Sum }

    /// <summary>
    /// ПОКАЗЫВАТЬ И ПРАВИТЬ ЛИ РАБОЧЕЕ ВРЕМЯ. Правило пользователя: в «Изменить» это поле
    /// доступно только при включённом чекбоксе «Параметров системы». Читаем настройку
    /// напрямую, а не через IAppState: окно операции живёт от нажатия до закрытия, состояние
    /// приложения ему больше ни для чего не нужно, а настройка пишется насквозь.
    /// </summary>
    private static bool ShowWorkTime => AL.Services.UserSettings.Current.ShowWorkTime;

    /// <summary>Столбец «Рв» в таблицах окна — по той же настройке (см. IBeforeAfterOperation).</summary>
    public bool ShowWorkTimeColumn => ShowWorkTime;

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
    private readonly IReadOnlyList<int> _ids;
    private readonly List<int> _sourceIds = new(); // соответствуют AfterRows по порядку

    /// <summary>
    /// РАБОЧЕЕ ВРЕМЯ КАЖДОГО ИСХОДНОГО ОБЪЕКТА (по порядку <see cref="AfterRows"/>). Нужно,
    /// чтобы при взятии ЧАСТИ показать в «Стало» долю труда, а не труд целого: иначе
    /// пользователь видел бы в окне одно, а в базе оказывалось другое.
    /// </summary>
    private readonly List<double> _sourceWork = new();

    /// <summary>
    /// Денежным ли был КАЖДЫЙ исходный объект (по порядку <see cref="AfterRows"/>). Хранится,
    /// чтобы проверить на записи: тип «денежный» операцией не приобретается и не теряется
    /// (см. <see cref="TryCommit"/>).
    /// </summary>
    private readonly List<bool> _sourceMoney = new();

    /// <summary>
    /// ЧИСЛОВОЙ ФОРМАТ КАЖДОГО ИСХОДНОГО ОБЪЕКТА: 1 — количество, 2 — масса, 0 — прочее
    /// (деньги; о них своё правило). Хранится ради проверки при записи: сменить формат можно
    /// только вместе с названием (решение пользователя, 10.09.2026, см. <see cref="TryCommit"/>).
    /// </summary>
    private readonly List<int> _sourceMeasure = new();

    /// <summary>Прежние названия исходных объектов — с ними сверяется правка названия.</summary>
    private readonly List<string> _sourceNames = new();

    /// <summary>Свойства объекта справочника в «Стало»/«Было» — общий приём.</summary>
    private readonly ObjectCatalogFields _catalog;

    /// <summary>
    /// Самое позднее поступление среди выбранных объектов — для общего правила времени
    /// (<see cref="OperationTimeRule"/>): операция всегда позже поступления объекта.
    /// </summary>
    private DateTime? _latestArrival;

    /// <summary>Плановыми ли были выбранные объекты (смешивать разряды нельзя).</summary>
    private bool _sourcePlanned;

    /// <summary>Источник — ОТРИЦАТЕЛЬНЫЙ плановый объект (плановое выбытие): особый поток «Изменить».</summary>
    private bool _negativeSource;

    private bool _adjusting;

    public ModifyOperationViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, IReadOnlyList<int> ids)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
        _ids = ids;
        _catalog = new ObjectCatalogFields(repo, dialog);

        // Режим просмотра (таблица/форма) — как пользователь оставил в прошлый раз.
        _rowsIsFormMode = UserSettings.Current.GetFormMode(ViewModeKey, fallback: false);
    }

    /// <summary>Ключ запоминания режима просмотра между сеансами.</summary>
    private const string ViewModeKey = "op:modify:rows";

    public IShellHost Shell => _shell;

    /// <summary>
    /// ПОЛЕ «РАБОТА ВЫПОЛНЕНА» (последняя строка нижней таблицы): труд, вложенный в само изменение.
    ///
    /// ЗДЕСЬ ОНО РАБОТАЕТ ВМЕСТЕ С «Рв» ВЕРХНЕЙ ТАБЛИЦЫ (решение пользователя), а не вместо
    /// него: «Рв» задаёт объекту его собственное рабочее время (у каждого своё), а эта строка
    /// прибавляет труд ОПЕРАЦИИ — ПОРОВНУ между всеми изменяемыми объектами, независимо от их
    /// числовых характеристик. Заполнены оба — исполняются оба указания.
    ///
    /// ПРИБАВКУ ОКНО НЕ ПОКАЗЫВАЕТ в столбце «Рв» нарочно: там стои́т СВОЁ время объекта,
    /// которое пользователь правит руками. Подмешай мы туда долю — правка поверх неё вернулась
    /// бы в базу уже вместе с долей, и труд удвоился бы.
    /// </summary>
    public LabourField Labour { get; } = new();

    /// <inheritdoc />
    public void RefreshWorkTime()
    {
        var show = ShowWorkTime;

        foreach (var row in BeforeRows)
        {
            row.ShowWorkRow(show);
        }

        foreach (var row in AfterRows)
        {
            row.ShowWorkRow(show);

            // «ИЗМЕНИТЬ» — ЕДИНСТВЕННОЕ ОКНО, ГДЕ «Рв» ПРАВИТСЯ, и правится оно ровно по той
            // же галочке. У отрицательного (планового выбытия) объекта труд не правится
            // никогда — то же условие, что и при построении строки.
            row.SetWorkEditable(show && !_negativeSource);
        }

        Labour.SetVisible(show);
        OnPropertyChanged(nameof(ShowWorkTimeColumn));
    }


    /// <summary>Пользовательские столбцы справочника объектов — для столбцов свойств в таблицах.</summary>
    public IReadOnlyList<string> CatalogPropertyColumns => _catalog.PropertyColumns();

    public string CommitText => "Изменить";

    /// <summary>В «Изменить» счётчик «Всего объектов» показываем.</summary>
    public bool ShowObjectCount => true;

    /// <summary>
    /// Заголовок окна. Когда время операции задано позже времени регистрации, операция
    /// уходит в плановый мир: исходные объекты не меняются, а по их образцу создаются
    /// плановые. Заголовок говорит об этом сразу, до нажатия «ОК».
    /// </summary>
    public string HeaderText => "2. " + (IsPlannedByFields
        ? "Создать плановые объекты по образцу"
        : "Изменить объекты");

    public string HelpTopic => "Изменить";

    /// <summary>Заголовок мигнул — иначе смена одного слова проходит мимо взгляда.</summary>
    public event Action? HeaderChanged;

    private string _lastHeader = string.Empty;

    private void OnDateFieldChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FieldEntry.Value))
        {
            return;
        }

        var header = HeaderText;
        if (header == _lastHeader)
        {
            return;
        }

        _lastHeader = header;
        OnPropertyChanged(nameof(HeaderText));
        HeaderChanged?.Invoke();
    }

    /// <summary>
    /// Переход из фактического мира в плановый — по значениям полей окна: время операции
    /// позже времени регистрации И исходные объекты фактические. Правка уже плановых
    /// объектов — обычное изменение внутри планового мира, заголовок там прежний.
    /// </summary>
    private bool IsPlannedByFields
        => !_sourcePlanned
           && TryParseDate(Get(FRegTime), out var reg)
           && TryParseDate(Get(FOpTime), out var op)
           && op > reg;

    private string Get(string name) => Fields
        .FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))?.Value
       ?? string.Empty;

    [ObservableProperty]
    private int _activeTab = 1;

    /// <summary>
    /// Ярлык «Было»: выбранные объекты. Числа правятся — так указывается, какую часть
    /// объекта изменить (остальное останется прежним). Правила те же, что в остальных
    /// операциях: часть не больше целого, пропорциональный пересчёт при первой правке,
    /// нулевые ячейки заблокированы.
    /// </summary>
    public ObservableCollection<MergePartRowViewModel> BeforeRows { get; } = new();

    /// <summary>Ярлык «Стало»: те же объекты с правкой числовых полей.</summary>
    public ObservableCollection<SplitPartRowViewModel> AfterRows { get; } = new();

    /// <summary>
    /// Ярлык «Стало»: свойства фаз и операции (правятся).
    ///
    /// НАБЛЮДАЕМЫЙ СПИСОК, А НЕ ОБЫЧНЫЙ: строка «Работа выполнена» появляется и исчезает,
    /// пока окно открыто (галочка показа рабочего времени, Shift+Ctrl+W). С обычным списком
    /// таблица о добавлении не узнавала.
    /// </summary>
    public ObservableCollection<FieldEntry> Fields { get; } = new();

    // ==================== Общий режим формы/таблицы и текущий объект ====================

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowsIsTableMode))]
    [NotifyPropertyChangedFor(nameof(BeforeShowsTable))]
    [NotifyPropertyChangedFor(nameof(BeforeShowsForm))]
    [NotifyPropertyChangedFor(nameof(AfterShowsTable))]
    [NotifyPropertyChangedFor(nameof(AfterShowsForm))]
    [NotifyPropertyChangedFor(nameof(HighlightObjectCount))]
    private bool _rowsIsFormMode;

    public bool RowsIsTableMode => !RowsIsFormMode;

    // ==================== Стороны: сколько где объектов ====================

    /// <summary>
    /// В «Изменить» на обеих сторонах СТОЛЬКО ЖЕ объектов, сколько выбрал пользователь, —
    /// значит оба ярлыка живут по общему переключателю и с общей навигацией. Свойства
    /// заведены ради общей разметки: у «Расплавить» и «Разобрать» ответы другие.
    /// </summary>
    public bool BeforeShowsTable => RowsIsTableMode;

    public bool BeforeShowsForm => RowsIsFormMode;

    public bool BeforeHasNav => true;

    public bool AfterShowsTable => RowsIsTableMode;

    public bool AfterShowsForm => RowsIsFormMode;

    public bool AfterHasNav => true;


    /// <summary>
    /// Подсветить (мигнуть зелёным) счётчик объектов при переходе на вкладку: только когда
    /// объектов несколько И включён режim «Форма» (в форме виден один объект за раз, и легко
    /// не заметить, что их несколько). В режиме таблицы все объекты видны сразу — подсветка ни к чему.
    /// </summary>
    public bool HighlightObjectCount => RowsIsFormMode && AfterRows.Count > 1;

    /// <summary>Запомнить выбранный режим просмотра — восстановится при следующем открытии.</summary>
    partial void OnRowsIsFormModeChanged(bool value)
    {
        UserSettings.Current.SetFormMode(ViewModeKey, value);
        UserSettings.Current.Save();
    }

    [ObservableProperty]
    private MergePartRowViewModel? _beforeCurrent;

    [ObservableProperty]
    private SplitPartRowViewModel? _afterCurrent;

    private int _currentIndex;

    public string RowPosition => AfterRows.Count == 0 ? "0 / 0" : $"{_currentIndex + 1} / {AfterRows.Count}";

    /// <summary>
    /// МОЖНО ЛИ ВЫБРОСИТЬ ТЕКУЩИЙ ОБЪЕКТ — пока их больше одного (решение пользователя).
    /// На последнем кнопка притухает: выбросить его значило бы остаться без операции вовсе, а
    /// для отказа есть «Назад».
    /// </summary>
    public bool CanDropRow => AfterRows.Count > 1;

    /// <summary>
    /// ВЫБРОСИТЬ ТЕКУЩИЙ ОБЪЕКТ ИЗ ОПЕРАЦИИ (решение пользователя, по образцу «Добавить»).
    /// Набор объектов задан выбором в прошлом окне, но передумать можно и здесь: возвращаться
    /// в список ради одной лишней строки — лишний ход.
    ///
    /// Выбрасываются РЯДЫ ВСЕХ ЧЕТЫРЁХ списков разом: они идут строка в строку
    /// (см. _sourceIds), и рассогласуйся они — операция записала бы правку одного объекта на
    /// счёт другого.
    /// </summary>
    [RelayCommand]
    private void DropRow()
    {
        if (!CanDropRow || _currentIndex < 0 || _currentIndex >= AfterRows.Count)
        {
            return;
        }

        var i = _currentIndex;
        BeforeRows.RemoveAt(i);
        AfterRows.RemoveAt(i);
        _sourceIds.RemoveAt(i);
        _sourceWork.RemoveAt(i);
        _sourceMoney.RemoveAt(i);
        RemoveAtIfAny(_sourceMeasure, i);
        RemoveAtIfAny(_sourceNames, i);

        // Остаёмся на том же месте списка; ушёл последний — переходим на предыдущий.
        MoveCurrent(Math.Min(i, AfterRows.Count - 1));
    }

    /// <summary>Убрать элемент списка-спутника, если он вообще есть (списки идут строка в строку).</summary>
    private static void RemoveAtIfAny<T>(List<T> list, int index)
    {
        if (index >= 0 && index < list.Count)
        {
            list.RemoveAt(index);
        }
    }

    /// <summary>
    /// ПРИТУХАНИЕ КНОПОК НАВИГАЦИИ: на первой записи недоступны «первая»/«предыдущая», на
    /// последней — «следующая»/«последняя». Правило Системы общее для всех окон (образец —
    /// ReportViewModelBase): кнопка, которой сейчас нечего делать, притухает, а не отвечает
    /// молчанием на нажатие.
    /// </summary>
    private bool CanGoBackRow() => AfterRows.Count > 0 && _currentIndex > 0;

    private bool CanGoForwardRow() => AfterRows.Count > 0 && _currentIndex < AfterRows.Count - 1;

    /// <summary>Пересчитать доступность кнопок навигации (после перехода и смены набора).</summary>
    private void NotifyNavRow()
    {
        FirstRowCommand.NotifyCanExecuteChanged();
        PrevRowCommand.NotifyCanExecuteChanged();
        NextRowCommand.NotifyCanExecuteChanged();
        LastRowCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanGoBackRow))] private void FirstRow() => MoveCurrent(0);
    [RelayCommand(CanExecute = nameof(CanGoBackRow))] private void PrevRow() => MoveCurrent(_currentIndex - 1);
    [RelayCommand(CanExecute = nameof(CanGoForwardRow))] private void NextRow() => MoveCurrent(_currentIndex + 1);
    [RelayCommand(CanExecute = nameof(CanGoForwardRow))] private void LastRow() => MoveCurrent(AfterRows.Count - 1);

    private void MoveCurrent(int index)
    {
        if (AfterRows.Count == 0)
        {
            BeforeCurrent = null;
            AfterCurrent = null;
            OnPropertyChanged(nameof(RowPosition));
            OnPropertyChanged(nameof(HighlightObjectCount));
            NotifyNavRow();
            return;
        }

        _currentIndex = Math.Clamp(index, 0, AfterRows.Count - 1);
        BeforeCurrent = BeforeRows[_currentIndex];
        AfterCurrent = AfterRows[_currentIndex];
        OnPropertyChanged(nameof(RowPosition));
        OnPropertyChanged(nameof(HighlightObjectCount));
        OnPropertyChanged(nameof(CanDropRow));
        NotifyNavRow();
    }

    public bool Load()
    {
        IReadOnlyList<MergeObjectInfo> infos;
        try
        {
            infos = _repo.GetObjectsInfo(_ids);
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Ошибка при считывании информации.\n{ex.Message}");
            return false;
        }

        if (infos.Count < 1)
        {
            _dialog.ShowMessage("Не удалось считать информацию об объектах.");
            return false;
        }

        if (infos.Any(o => !o.Available))
        {
            _dialog.ShowMessage("Один из объектов выбыл: операция с ним невозможна.");
            return false;
        }

        BeforeRows.Clear();
        AfterRows.Clear();
        _sourceIds.Clear();
        _sourceMoney.Clear();
        _sourceMeasure.Clear();
        _sourceNames.Clear();
        _sourcePlanned = infos.Any(o => o.Planned);

        // Отрицательный (плановое выбытие) объект «Изменить» ведёт особым потоком: правится
        // только название и срок выбытия (величина/тип неизменны). Разрешаем ровно один — и без
        // других объектов: положительные «Изменить» принимает и пачкой, а отрицательный только
        // в одиночку (формулировка уточнена пользователем, 17.09.2026).
        _negativeSource = infos.Any(o => (o.Quantity ?? 0) < 0 || (o.Mass ?? 0d) < 0d || (o.Sum ?? 0m) < 0m);
        if (_negativeSource && infos.Count != 1)
        {
            _dialog.ShowMessage("Операция работает с одним отрицательным объектом.");
            return false;
        }

        // Max по DateTime? сам пропускает пустые и вернёт null, если дат нет вовсе.
        _latestArrival = infos.Max(o => o.ArrivalDate);

        foreach (var info in infos)
        {
            // «Было»: сколько от объекта берём в изменение. Не тронули числа — берётся
            // объект целиком; тронули — репозиторий сначала отделит часть, а остаток
            // оставит прежним.
            MergePartRowViewModel before = null!;
            before = new MergePartRowViewModel(
                info.Id, info.Name, info.Quantity, info.Mass, info.Sum,
                onChanged: () => SyncAfterFromBefore(before),
                onInvalid: (field, revert, message) => ShowBeforeInvalid(before, field, revert, message),
                // Рабочее время показываем на обеих сторонах — но только когда его показ
                // включён в «Параметрах системы». Выключен — окно о нём и не заикается,
                // а прежнее значение переносится нетронутым (см. TryCommit).
                workTime: info.WorkTime ?? 0d, showWork: ShowWorkTime,
                // «Изменить» — единственное окно, где контрагент правится (долг переуступают).
                // И ТОЛЬКО У ПЛАНОВОГО ОБЪЕКТА: у фактического поле пустое и запертое —
                // строка в форме была бы такой же бесполезной, как и в прочих окнах.
                withCounterparty: info.Planned,
                // «Изменить» делит труд ПО ИЗМЕРИТЕЛЮ (количество → масса → номинал), а не по
                // сумме показателей: так считает ModifyObjects, и так же должна считать строка.
                workByMeasure: true, currencyNames: CurrencyNames, withPlanned: true);
            before.SetFlags(info.Composite, info.Complex);
            before.ForbidCutIfComposite();   // «Было»: составной при изъятии части не режется («Станет» не запираем)
            // «Пл» — разряд объекта: тот же расчёт, что во всех списках (у планового объекта
            // «Дата создания» — это СРОК, и прошедший срок означает просрочку).
            before.PlannedStatus = ComplectRow.PlannedCode(
                info.Planned, info.Obligation, info.ArrivalDate ?? DateTime.MaxValue);
            // «Рз» — резервирование (решение пользователя, 12.09.2026).
            before.Reserved = info.Reserved;
            // Свойства исходного объекта из справочника — только просмотр (общий приём).
            before.SetCatalogProps(_catalog.BuildReadOnlyFields(info.Name));
            BeforeRows.Add(before);

            // Тип источника: денежный — если задан номинал (без количества и массы). У
            // денежного объекта правится только номинал (и стоимость) — правило 4; количество
            // и масса недоступны, чтобы деньги не превратились в штучный/весовой. У неденежного
            // — наоборот: количество и масса (штучный↔весовой разрешён), а номинал недоступен
            // (штучный/весовой в денежный не переводится). Ровно одно поле проверяется при записи.
            var srcIsMoney = (info.Sum ?? 0m) > 0m
                             && (info.Quantity ?? 0) <= 0
                             && System.Math.Abs(info.Mass ?? 0d) < 1e-9;
            _sourceMoney.Add(srcIsMoney);
            _sourceWork.Add(info.WorkTime ?? 0d);

            // Формат и название исходного объекта — для правила «формат меняется только вместе
            // с названием» (см. TryCommit).
            // ИЗМЕРИТЕЛЬ — ТЕМ ЖЕ ПОРЯДКОМ, ЧТО В РЕПОЗИТОРИИ (масса → номинал → количество): в
            // старых базах у весового объекта лежало и «количество», и приоритет количества принимал
            // такой объект за штучный — окно требовало переименовать его при правке массы (замечено
            // пользователем, 11.09.2026). С 26.09.2026 количество у весового не пишется, порядок
            // оставлен ради прежних записей.
            var sourceHasMassOrSum = System.Math.Abs(info.Mass ?? 0d) > 1e-9 || (info.Sum ?? 0m) != 0m;
            _sourceMeasure.Add(System.Math.Abs(info.Mass ?? 0d) > 1e-9 ? 2
                : (info.Sum ?? 0m) != 0m ? 0
                : (info.Quantity ?? 0) > 0 ? 1
                : 0);
            _sourceNames.Add(info.Name ?? string.Empty);
            var after = new SplitPartRowViewModel(info.Name, editable: true,
                hasQty: !srcIsMoney, hasMass: !srcIsMoney, hasSum: srcIsMoney, withFlags: true,
                nameSuggestions: _repo.GetObjectCatalogNames(),
                // ПРАВКА «Рв» — НЕ ПРИ ПЛАНОВОМ ВЫБЫТИИ: там строка «Станет» лишь отражает
                // отрицательный источник, и её поля запираются ниже. Прежде запрет ставился
                // отдельной строкой уже после создания, и слежение за измерителем (денежный
                // объект труда не принимает) могло бы его снять.
                withWork: ShowWorkTime, workEditable: ShowWorkTime && !_negativeSource,
                withCounterparty: info.Planned, currencyNames: CurrencyNames, withPlanned: true);
            after.SetFlags(info.Composite, info.Complex);

            // СВОЙСТВА НАЗВАНИЯ С ВЫПАДАЮЩИМ СЛОВАРЁМ (решение пользователя, 11.09.2026): у нового
            // названия их выбирает пользователь, у существующего они из эталона и заперты. «Изменить» —
            // исключение среди порождающих операций: может объявить объект составным (из одной части)
            // или сложным (из одного вещества), но не наоборот (понижение — через «Расплавить»).
            // Денежный остаётся денежным, неденежный деньгами не становится.
            var traits = new ObjectTraitFields(
                formats: srcIsMoney ? new[] { 3 } : new[] { 1, 2 },
                floor: new ObjectTraitValues(ObjectTraits.Unknown,
                    info.Composite ? 2 : ObjectTraits.Unknown, info.Complex ? 2 : ObjectTraits.Unknown));
            after.AttachTraits(traits);
            traits.SetEtalonForName(_repo, info.Name, CurrencyNames);

            // Плановое выбытие правится своим путём (ModifyNegativePlan): свойства там не выбираются.
            traits.Editable = !_negativeSource;
            ProposeStructure(traits, info.Composite, info.Complex);
            traits.FormatChanged += () => ApplyMeasureLock(after, srcIsMoney);

            // ПОЛЕ «Рз» (решение пользователя, 12.09.2026, п. 12 ТЗ). «Изменить» умеет с резервом
            // ОДНО — снять его, выбрав «Свободно»: ставится резерв основанием (см. ObjectReserve),
            // а не правкой объекта. Поэтому у свободного объекта поле заперто и просто показывает
            // пустую звёздочку, а у зарезервированного открыт словарь из двух значений.
            var reserveField = new FieldEntry
            {
                Name = AL.Data.ObjectReserve.ShortName,
                IconKind = ObjectTraitFields.KindReserve,
                IconValue = info.Reserved ? ObjectTraitFields.ReserveHeld : ObjectTraitFields.ReserveFree,
                IsReadOnly = !info.Reserved || _negativeSource,
                TraitChoices = info.Reserved && !_negativeSource ? ObjectTraitFields.ReserveChoices : null
            };

            // ВЫБОР СРАЗУ ВИДЕН И В ТАБЛИЦЕ: выбрали «Свободно» — звёздочка в столбце «Рз»
            // гаснет, не дожидаясь записи (то же правило, что у прочих значков окна).
            reserveField.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(FieldEntry.IconValue))
                {
                    after.Reserved = reserveField.IconValue is int code
                        && code == ObjectTraitFields.ReserveHeld;
                }
            };

            // Резервирование выключено в «Параметрах системы» – строки «Рз» нет, снять резерв
            // здесь нечем (17.09.2026).
            if (CurrentObjectsViewModel.ReserveEnabled)
            {
                after.AttachReserve(reserveField);
            }

            // «Пл» — разряд объекта: тот же расчёт, что во всех списках Системы.
            after.PlannedStatus = ComplectRow.PlannedCode(info.Planned, info.Obligation, info.ArrivalDate ?? DateTime.MaxValue);
            // «Рз» у «Станет» — как у исходного: «Изменить» резерв сохраняет, пока не выбрано
            // «Свободно» (решение пользователя, 12.09.2026).
            after.Reserved = info.Reserved;
            // Название правится: если такого объекта в справочнике нет, он туда добавится,
            // а после изменения выполняется авто-соединение (объект может совпасть с имеющимся).
            after.NameField.IsReadOnly = false;
            // У ОБЪЕКТА С МАССОЙ ИЛИ НОМИНАЛОМ КОЛИЧЕСТВО В «СТАНЕТ» НЕ ПОДСТАВЛЯЕМ: у составного это
            // не измеритель, а в старых базах у весового оно лежало лишним, и два заполненных поля не
            // пропустила бы проверка «ровно одно числовое поле».
            after.QtyField.Value = sourceHasMassOrSum ? FmtInt(null) : FmtInt(info.Quantity);
            after.LastQty = after.QtyField.Value;
            after.MassField.Value = FmtDouble(info.Mass);
            after.LastMass = after.MassField.Value;
            after.SumField.Value = FmtMoney(info.Sum);
            after.LastSum = after.SumField.Value;
            after.WorkField.Value = AL.Data.WorkTimeRule.EditText(info.WorkTime);
            after.LastWork = after.WorkField.Value;

            // ОТРИЦАТЕЛЬНЫЙ ПЛАНОВЫЙ ОБЪЕКТ (плановое выбытие) правится по особым правилам: у
            // него меняют только название и срок, и рабочее время закрыто. Запрет теперь
            // передаётся В КОНСТРУКТОР (workEditable выше): строка сама следит за измерителем
            // и пересчитывает доступность «Рв», и запрет, поставленный после создания, она бы
            // однажды сняла.
            // Свойства порождаемого объекта: read-only, пока имя совпадает с существующим;
            // при переименовании в новое — редактируемы (уйдут в справочник при записи).
            after.SetCatalogProps(_catalog.BuildFields(info.Name));
            after.NameField.PropertyChanged += (s, e) =>
            {
                // Название правится с триггером PropertyChanged (по букве), поэтому
                // доступность свойств пересчитывается СРАЗУ по ходу набора — к моменту
                // перехода на свойство ячейка уже редактируема (в таблице отложенный
                // пересчёт не успевал). Диалога здесь нет, так что синхронно безопасно.
                if (e.PropertyName == nameof(FieldEntry.Value))
                {
                    _catalog.AdjustCore(after.NameField.Value, after.CatalogProps);

                    // Свойства названия — по эталону нового имени (у нового открыты), числа — по формату.
                    traits.SetEtalonForName(_repo, after.NameField.Value, CurrencyNames);
                    ProposeStructure(traits, info.Composite, info.Complex);
                    ApplyMeasureLock(after, srcIsMoney);
                }
            };
            after.QtyField.PropertyChanged += (s, e) => OnAfterChanged(after, NumField.Qty, e);
            after.MassField.PropertyChanged += (s, e) => OnAfterChanged(after, NumField.Mass, e);
            after.SumField.PropertyChanged += (s, e) => OnAfterChanged(after, NumField.Sum, e);
            ApplyMeasureLock(after, srcIsMoney);

            // ОТРИЦАТЕЛЬНОЕ (плановое выбытие). Тип неизменен: измеритель у объекта один, и
            // менять его здесь незачем — поэтому открыто РОВНО ОДНО числовое поле, то самое,
            // которым объект и задан. В «Было» числа закрыты по-прежнему: там они означают
            // «какую часть взять», а часть отрицательной не бывает.
            //
            // ЧИСЛО ПРАВИТСЯ (решение пользователя): прежде у минус-объекта меняли только
            // название и срок, а величину – нет; теперь можно и её. Вписывается ОТРИЦАТЕЛЬНОЕ,
            // ноль и больше отвергаются (см. ValidateAndSet): плановое выбытие на ноль – это
            // не выбытие, а отмена, и делается она своим путём.
            if (_negativeSource)
            {
                before.QtyField.IsReadOnly = true;
                before.MassField.IsReadOnly = true;
                before.SumField.IsReadOnly = true;

                var negQty = (info.Quantity ?? 0) < 0;
                var negMass = (info.Mass ?? 0d) < 0d;
                after.QtyField.IsReadOnly = !negQty;
                after.MassField.IsReadOnly = !negMass;
                after.SumField.IsReadOnly = negQty || negMass;
            }

            // «КОНТРАГЕНТ». Показываем в «Было» и даём править в «Станет» — но только у
            // ПЛАНОВОГО объекта: у фактического обязательства нет, поле пусто и закрыто
            // (его всё равно затирает сама запись объекта). Список — имена из справочника
            // субъектов; пустое значение означает «контрагента нет».
            var contraName = info.CounterpartyId == 0
                ? string.Empty
                : _repo.GetSubjectById(info.CounterpartyId)?.Name ?? string.Empty;

            before.CounterpartyField.Value = contraName;
            after.CounterpartyField.Value = contraName;
            // ОТРИЦАТЕЛЬНОЕ плановое выбытие идёт по своей ветке записи (TryCommitNegative →
            // ModifyNegativePlan), а она контрагента не пишет. Открыть поле там значило бы
            // принять правку и молча её потерять — поле остаётся закрытым.
            if (info.Planned && !_negativeSource)
            {
                after.CounterpartyField.IsReadOnly = false;
                after.CounterpartyField.Suggestions = SubjectNames();
            }

            if (info.Obligation)
            {
                HasObligation = true;
            }

            AfterRows.Add(after);
            _sourceIds.Add(info.Id);
        }

        BuildCharacteristics();
        MoveCurrent(0);
        return true;
    }

    /// <summary>
    /// СРЕДИ ИЗМЕНЯЕМЫХ ЕСТЬ ОБЯЗАТЕЛЬСТВО. Только тогда поле «Контрагент» и нужно: у
    /// фактических объектов и у плановых без контрагента оно пустое и запертое, а пустой
    /// запертый столбец в таблице — сор.
    /// </summary>
    public bool HasObligation { get; private set; }

    /// <summary>Имена субъектов для выпадающего списка «Контрагент» (читаются один раз на окно).</summary>
    private IReadOnlyList<string>? _subjectNames;

    private IReadOnlyList<string> SubjectNames()
        => _subjectNames ??= _repo.GetDistinctColumnValues("Справочник субъектов", "Имя");

    private void BuildCharacteristics()
    {        Fields.Clear();

        // Порядок: сначала даты, затем комментарий и прочие свойства операции,
        // и только потом свойства фаз.
        var nowValue = AppClock.Now;
        var now = nowValue.ToString(DateFormat, CultureInfo.CurrentCulture);

        // За датами следим: от их соотношения зависит заголовок окна (обычное изменение
        // или создание плановых объектов по образцу).
        var regField = RegistrationClock.Track(new FieldEntry { Name = FRegTime, Value = now, IsReadOnly = true });
        var opField = new FieldEntry
        {
            Name = FOpTime, IsDate = true, Value = OperationTimeRule.DefaultText(nowValue, _latestArrival, DateFormat)
        };
        regField.PropertyChanged += OnDateFieldChanged;
        opField.PropertyChanged += OnDateFieldChanged;
        Fields.Add(regField);
        Fields.Add(opField);
        Fields.Add(new FieldEntry { Name = FComment, Value = OperationDefaults.For(9, FComment) });
        foreach (var of in _repo.GetOperationFields())
        {
            Fields.Add(new FieldEntry { Name = of.Name, Value = OperationDefaults.For(9, of.Name), SourceFieldId = of.Id, FieldGroup = "operation", Suggestions = _repo.GetFieldSuggestions(of.Name, null) });
        }

        foreach (var pf in _repo.GetPhaseFields(isExpense: true))
        {
            Fields.Add(new FieldEntry { Name = AL.Data.PhaseFieldRule.Named(pf.Name, true), Value = OperationDefaults.For(9, pf.Name), SourceFieldId = pf.Id, FieldGroup = "phaseExpense", Suggestions = _repo.GetFieldSuggestions(pf.Name, true) });
        }

        foreach (var pf in _repo.GetPhaseFields(isExpense: false))
        {
            Fields.Add(new FieldEntry { Name = AL.Data.PhaseFieldRule.Named(pf.Name, false), Value = OperationDefaults.For(9, pf.Name), SourceFieldId = pf.Id, FieldGroup = "phaseIncome", Suggestions = _repo.GetFieldSuggestions(pf.Name, false) });
        }

        // «РАБОТА ВЫПОЛНЕНА» — ПОСЛЕДНЕЙ СТРОКОЙ, за свойствами фаз: это число самой операции,
        // а не характеристика (ни группы, ни номера справочного поля у него нет, поэтому
        // в сбор значений фаз и операции оно не попадёт).
        //
        // КРОМЕ ОТРИЦАТЕЛЬНОГО ПЛАНОВОГО ОБЪЕКТА (плановое выбытие): он правится особым
        // путём (ModifyNegativePlan), рабочего времени не касающимся, — строка выглядела бы
        // доступной, а вписанное в неё молча пропадало бы. По той же причине у него закрыто
        // и поле «Рв» в верхней таблице (см. выше).
        if (!_negativeSource)
        {
            Labour.AddTo(Fields);
        }
    }

    /// <summary>
    /// СЧ И ВЩ НОВОГО НАЗВАНИЯ — ПО УМОЛЧАНИЮ СО ВКЛАДКИ «БЫЛО» (решение пользователя, 14.09.2026).
    /// Заполняются только поля, которых эталон названия не знает и которые ещё не выбраны: выбор
    /// пользователя не перетирается. Фт не трогаем — «не известен» у него держит открытыми оба числа,
    /// и формат определяется введённым числом.
    /// </summary>
    private static void ProposeStructure(ObjectTraitFields traits, bool composite, bool complex)
    {
        if (!traits.Editable)
        {
            return;
        }

        if (!traits.Structure.IsReadOnly && Convert.ToInt32(traits.Structure.IconValue ?? 0) == ObjectTraits.Unknown)
        {
            traits.Structure.IconValue = composite ? 2 : 1;
        }

        if (!traits.Matter.IsReadOnly && Convert.ToInt32(traits.Matter.IconValue ?? 0) == ObjectTraits.Unknown)
        {
            traits.Matter.IconValue = complex ? 2 : 1;
        }
    }

    // ==================== Правка числовых полей ====================

    /// <summary>
    /// ФОРМАТ ЗАПИРАЕТ ЧИСЛА «СТАНЕТ» (решение пользователя, 11.09.2026): известный формат названия
    /// либо выбранный пользователем оставляет открытым своё поле, не известен — открыты количество и
    /// масса. Денежный объект и плановое выбытие правятся по своим правилам и здесь не трогаются.
    /// </summary>
    private void ApplyMeasureLock(SplitPartRowViewModel row, bool srcIsMoney)
    {
        if (_negativeSource || srcIsMoney || row.Traits is not { } traits)
        {
            return;
        }

        var measure = traits.Measure;     // 0 штучный, 1 весовой, 2 денежный, null — не известен
        row.QtyField.IsReadOnly = measure is 1 or 2;
        row.MassField.IsReadOnly = measure is 0 or 2;

        _adjusting = true;
        try
        {
            // Вписанное в запертое поле стираем: иначе оно ушло бы в запись вторым числом.
            if (row.QtyField.IsReadOnly && row.QtyField.Value.Length > 0)
            {
                row.QtyField.Value = string.Empty;
                row.LastQty = string.Empty;
            }

            if (row.MassField.IsReadOnly && row.MassField.Value.Length > 0)
            {
                row.MassField.Value = string.Empty;
                row.LastMass = string.Empty;
            }
        }
        finally
        {
            _adjusting = false;
        }
    }

    private void OnAfterChanged(SplitPartRowViewModel row, NumField f, PropertyChangedEventArgs e)
    {
        if (_adjusting || e.PropertyName != nameof(FieldEntry.Value))
        {
            return;
        }

        if (AfterRows.IndexOf(row) < 0)
        {
            return;
        }

        ValidateAndSet(row, f);
    }

    private void ValidateAndSet(SplitPartRowViewModel row, NumField f)
    {
        var parsed = ParseNumOrNull(GetVal(row, f));
        var label = f == NumField.Qty ? "Количество" : f == NumField.Mass ? "Масса" : "Номинал";

        string? err = null;
        if (!parsed.HasValue)
        {
            err = $"«{label}»: нужно ввести число. Значение возвращено к прежнему.";
        }
        else if (_negativeSource)
        {
            // ПЛАНОВОЕ ВЫБЫТИЕ: величина ОТРИЦАТЕЛЬНА — знак и есть её смысл. Ноль и больше
            // отвергаем: выбытие на ноль — это не выбытие, а отмена, и делается она своим
            // путём («Отменить операцию»).
            if (parsed.Value >= 0)
            {
                err = $"«{label}»: у планового выбытия величина отрицательна. Значение возвращено к прежнему.";
            }
            else if (f == NumField.Qty && Math.Abs(parsed.Value - Math.Round(parsed.Value)) > 1e-9)
            {
                err = "«Количество» должно быть целым числом. Значение возвращено к прежнему.";
            }
        }
        else if (parsed.Value < 0)
        {
            err = $"«{label}» не может быть отрицательным. Значение возвращено к прежнему.";
        }
        else if (f == NumField.Qty && Math.Abs(parsed.Value - Math.Round(parsed.Value)) > 1e-9)
        {
            err = "«Количество» должно быть целым числом. Значение возвращено к прежнему.";
        }

        // Пустое/нулевое «Количество» разрешаем: 0 = «поле не задано». Это позволяет
        // переключить тип объекта (штучный → весовой): обнулить количество и задать массу.
        // Правило «ровно одно числовое поле > 0» проверяется при сохранении (ObjectNumericRule).

        if (err is not null)
        {
            RevertField(row, f, err);
            return;
        }

        _adjusting = true;
        try
        {
            SetVal(row, f, parsed!.Value);
        }
        finally
        {
            _adjusting = false;
        }
    }

    /// <summary>
    /// Вернуть ошибочное число к прежнему значению, сказать почему — и ПОСТАВИТЬ КУРСОР НА ЭТО
    /// ЖЕ ПОЛЕ. Прежде после сообщения курсор вставал на первое редактируемое значение окна
    /// (замечено пользователем): ошибку показали в одном месте, а править предлагали в другом.
    /// Поле помечается ошибочным, а ищет его и открывает правку общий механизм окна
    /// (<see cref="AL.Views.EditFlow.FocusInvalid"/>).
    /// </summary>
    private void RevertField(SplitPartRowViewModel row, NumField f, string message)
    {
        var last = GetLast(row, f);
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            _adjusting = true;
            try
            {
                var field = Field(row, f);
                field.Value = last;
                // Пометку ставим ПОСЛЕ возврата значения: сеттер Value её снимает.
                field.Invalid = true;
            }
            finally
            {
                _adjusting = false;
            }

            _dialog.ShowMessage(message);

            // ПОСЛЕ сообщения И ОТЛОЖЕННО: показ сообщения выносит окно операции из дерева, а
            // по закрытии строит заново — со своей подпиской, которая ещё стои́т в очереди
            // диспетчера. Позови мы событие прямо здесь, слушателей не было бы ни одного
            // (тот же приём, что в «Рабочем времени»).
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(
                new Action(() => FocusInvalidRequested?.Invoke()),
                System.Windows.Threading.DispatcherPriority.Background);
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    /// «Поставьте курсор на ошибочное значение» — окну. Модель о разметке не знает, поиск
    /// помеченного поля делает окно общим механизмом.
    /// </summary>
    public event Action? FocusInvalidRequested;

    /// <summary>
    /// Перенести взятые в «Было» числа в «Станет»: по умолчанию объект меняется на то же
    /// количество/массу/сумму, что и взято. Дальше пользователь правит «Станет» свободно.
    /// </summary>
    private void SyncAfterFromBefore(MergePartRowViewModel before)
    {
        var index = BeforeRows.IndexOf(before);
        if (index < 0 || index >= AfterRows.Count)
        {
            return;
        }

        var after = AfterRows[index];
        _adjusting = true;
        try
        {
            after.QtyField.Value = before.QtyField.Value;
            after.LastQty = after.QtyField.Value;
            after.MassField.Value = before.MassField.Value;
            after.LastMass = after.MassField.Value;
            after.SumField.Value = before.SumField.Value;
            after.LastSum = after.SumField.Value;

            // РАБОЧЕЕ ВРЕМЯ ДОЛЕЙ. Взяли часть объекта — вместе с ней уходит и часть труда,
            // пропорционально измерителю (то же правило, что в самой операции). Показываем
            // это сразу: иначе в «Стало» стояло бы время ЦЕЛОГО, и пользователь читал бы с
            // экрана неправду. Само деление всё равно считает операция — окно лишь
            // показывает; поэтому не тронутое пользователем поле в неё и не уходит
            // (см. TryCommit, сравнение с LastWork).
            if (index < _sourceWork.Count)
            {
                after.WorkField.Value = AL.Data.WorkTimeRule.EditText(
                    AL.Data.WorkTimeRule.Round(_sourceWork[index] * TakenShare(before)));
                after.LastWork = after.WorkField.Value;
            }
        }
        finally
        {
            _adjusting = false;
        }

        // Перенесённое из «Было» число могло лечь в поле, запертое форматом.
        ApplyMeasureLock(after, index < _sourceMoney.Count && _sourceMoney[index]);
    }

    /// <summary>
    /// КАКАЯ ДОЛЯ ОБЪЕКТА ВЗЯТА в изменение — по тому показателю, которым объект учитывается
    /// (количество → масса → номинал). Целое не задано — берётся всё (доля 1).
    /// </summary>
    private static double TakenShare(MergePartRowViewModel before)
    {
        if ((before.OrigQty ?? 0) != 0)
        {
            return (double)(before.TakenQty ?? before.OrigQty!.Value) / before.OrigQty!.Value;
        }

        if ((before.OrigMass ?? 0d) != 0d)
        {
            return (before.TakenMass ?? before.OrigMass!.Value) / before.OrigMass!.Value;
        }

        if ((before.OrigSum ?? 0m) != 0m)
        {
            return (double)((before.TakenSum ?? before.OrigSum!.Value) / before.OrigSum!.Value);
        }

        return 1d;
    }

    /// <summary>
    /// Откат неверного ввода в «Было» и сообщение — на очереди диспетчера, чтобы не
    /// менять источник во время фиксации правки ячейки.
    /// </summary>
    private void ShowBeforeInvalid(MergePartRowViewModel before, FieldEntry field, Action revert, string message)
    {
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            revert();
            SyncAfterFromBefore(before);
            _dialog.ShowMessage(message);

            // Общее правило: после сообщения курсор — на неладное значение (см. FieldFocus).
            // Пометки нет — откат снял бы её сеттером Value, — поэтому поле называем сами;
            // запись и ярлык те, что правил пользователь.
            FieldFocus.Request(field);
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    // ==================== ОШИБКА → КУРСОР НА ОШИБОЧНОЕ ЗНАЧЕНИЕ ====================
    //
    // ОБЩЕЕ ПРАВИЛО (решение пользователя): после сообщения курсор стоит на неладном значении
    // (см. FieldFocus). У этого окна свой путь уже был: поле, помеченное FieldEntry.Invalid,
    // курсор находит сам (EditFlow.FocusInvalid в окне) — такие проверки не трогаем, лишь
    // показываем перед сообщением НУЖНУЮ ЗАПИСЬ: в форме видна одна, и поля прочих окну не
    // видны. Сообщения без пометки называют поле сами.

    /// <summary>Сообщение и просьба поставить курсор в поле. Всегда false — для «return Fail(…)».</summary>
    private bool Fail(string message, FieldEntry? field) => FieldFocus.Fail(_dialog, message, field);

    /// <summary>Поле нижней таблицы по имени (null — нет такого).</summary>
    private FieldEntry? FieldNamed(string name) => Fields
        .FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Показать запись перед сообщением о ней (стороны идут строка в строку) и ярлык: 0 — «Было», 1 — «Стало».</summary>
    private void ShowRecord(int index, int tab)
    {
        MoveCurrent(index);
        ActiveTab = tab;
    }

    /// <summary>Первое правимое числовое поле строки «Было» (null — числа заперты).</summary>
    private static FieldEntry? NumberField(MergePartRowViewModel row)
        => new[] { row.QtyField, row.MassField, row.SumField }.FirstOrDefault(f => !f.IsReadOnly);

    /// <summary>
    /// Поле строки «Было», о котором говорит текст проверки. Строка отдаёт только текст, а имя
    /// поля в нём стоит в «кавычках» (см. MergePartRowViewModel.Validate) — по нему и узнаём;
    /// не нашлось — первое правимое число.
    /// </summary>
    private static FieldEntry? RowFieldOf(MergePartRowViewModel row, string error)
        => new[] { row.QtyField, row.MassField, row.SumField }
               .FirstOrDefault(f => error.Contains($"«{f.Name}»", StringComparison.Ordinal))
           ?? NumberField(row);

    /// <summary>Проверить значения ярлыка «Было» (для «ОК»).</summary>
    public bool ValidateBeforeInputs()
    {
        foreach (var row in BeforeRows)
        {
            var message = row.ValidateCurrent();
            if (message is not null)
            {
                ShowRecord(BeforeRows.IndexOf(row), tab: 0);
                return Fail(message, RowFieldOf(row, message));
            }
        }

        return true;
    }

    /// <summary>
    /// «Изменить» отрицательного планового объекта: старый выбывает «сейчас», регистрируется
    /// новый с новым названием (из «Стало») и новым сроком (<paramref name="newPlanDate"/> =
    /// время операции). Величина и тип неизменны (числовые поля заблокированы).
    /// </summary>
    private bool TryCommitNegative(DateTime newPlanDate)
    {
        var after = AfterRows.Count > 0 ? AfterRows[0] : null;
        var newName = (after?.NameField.Value ?? string.Empty).Trim();
        if (newName.Length == 0)
        {
            if (after is not null)
            {
                after.NameField.Invalid = true;
            }

            _dialog.ShowMessage("Название не может быть пустым.");
            return false;
        }

        // Валюта — только номинал. У минус-объекта величина и тип неизменны, поэтому денежным
        // он остаётся ровно тогда, когда денежным был; имя валюты допустимо только в этом случае.
        var curErr = ObjectNumericRule.ValidateCurrencyName(
            _repo.GetCurrencyObjectNames(), newName,
            isMoney: ObjectNumericRule.IsMoneyRow(
                after?.QtyField.Value, after?.MassField.Value, after?.SumField.Value));
        if (curErr is not null)
        {
            if (after is not null)
            {
                after.NameField.Invalid = true;
            }

            _dialog.ShowMessage(curErr);
            return false;
        }

        // НОВАЯ ВЕЛИЧИНА — из открытого числового поля «Станет» (у минус-объекта оно одно, см.
        // Load). Правка проверена по ходу набора (ValidateAndSet: число, отрицательное, целое
        // у количества), поэтому здесь достаточно взять её по модулю. Ничего не тронули —
        // остаётся прежняя (null).
        decimal? newMagnitude = null;
        if (after is not null)
        {
            var text = after.QtyField.IsReadOnly
                ? (after.MassField.IsReadOnly ? after.SumField.Value : after.MassField.Value)
                : after.QtyField.Value;

            if (ParseNumOrNull(text) is { } v && v < 0)
            {
                newMagnitude = Math.Abs((decimal)v);
            }
        }

        var comment = Get(FComment).Trim();
        var phaseValues = Collect("phaseIncome");
        var operationValues = Collect("operation");

        try
        {
            _repo.ModifyNegativePlan(_sourceIds[0], newName, newPlanDate,
                comment.Length == 0 ? null : comment, newMagnitude, phaseValues, operationValues);
            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось записать изменения.\n{ex.Message}");
            return false;
        }
    }

    public bool TryCommit()
    {
        // С ЧИСТОГО ЛИСТА: старые пометки «неверно» снимаем (см. InvalidMarks).
        InvalidMarks.Clear(Fields);
        InvalidMarks.ClearRows(BeforeRows);
        InvalidMarks.ClearRows(AfterRows);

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

        if (regDate > now)
        {
            return Fail("Момент регистрации не может быть позже текущего момента.", FieldNamed(FRegTime));
        }

        // Отрицательный (плановое выбытие) объект: особый поток — правка названия и/или срока
        // выбытия. Старый минус-объект выбывает «сейчас», регистрируется новый. Правило «а» и
        // «не раньше поступления» к нему не применяем (срок — любой, это спец-операция).
        if (_negativeSource)
        {
            return TryCommitNegative(opTime);
        }

        // Поле «Момента операции» называем, как в прочих окнах: правило помечает его, и курсор
        // после сообщения встаёт на него (EditFlow.FocusInvalid).
        if (!OperationTimeRule.Validate(opTime, _latestArrival, DateFormat, _dialog,
                operationTimeField: FieldNamed(FOpTime)))
        {
            return false;
        }

        var expensePhaseValues = Collect("phaseExpense");
        var incomePhaseValues = Collect("phaseIncome");
        var operationValues = Collect("operation");
        var comment = Get(FComment).Trim();
        var commentOrNull = comment.Length == 0 ? null : comment;

        if (!ValidateBeforeInputs())
        {
            return false;
        }

        // ВЛОЖЕННЫЙ В ЭТОЙ ОПЕРАЦИИ ТРУД (строка «Работа выполнена») — читаем до записи: ошибка
        // в числе должна остановить операцию, а не пропасть молча.
        if (!Labour.TryRead(out var addedWork, out var workError))
        {
            _dialog.ShowMessage(workError ?? "Ошибочное значение рабочего времени.");
            return false;
        }

        // Снять прежние пометки ошибок с полей «Стало» перед проверкой.
        foreach (var r in AfterRows)
        {
            r.QtyField.Invalid = false;
            r.MassField.Invalid = false;
            r.SumField.Invalid = false;
            r.NameField.Invalid = false;
            r.WorkField.Invalid = false;
        }

        // Названия валют — ОДНИМ запросом на всю проверку (соединение с базой дорогое).
        var currencyNames = _repo.GetCurrencyObjectNames();

        var items = new List<ModifyObjectInput>();
        for (var i = 0; i < AfterRows.Count; i++)
        {
            var row = AfterRows[i];

            // РАБОЧЕЕ ВРЕМЯ проверяется ОТДЕЛЬНО: оно не измеритель и в счёт «ровно одного
            // заполненного» не идёт (см. WorkTimeRule). Требование одно — неотрицательное
            // число не более чем с четырьмя знаками.
            if (ShowWorkTime
                && AL.Data.WorkTimeRule.Validate(row.WorkField.Value, suffix: $"(запись {i + 1})") is { } workErr)
            {
                row.WorkField.Invalid = true;
                ShowRecord(i, tab: 1);
                _dialog.ShowMessage(workErr);
                return false;
            }

            // Правило типа (а/б/в): у изменённого объекта заполнено ровно одно числовое поле
            // (> 0). Штучный/весовой не переводится в денежный и наоборот (редактируемость
            // полей это уже ограничивает); здесь — проверка при сохранении.
            var numErr = ObjectNumericRule.Validate(
                row.QtyField.Value, row.MassField.Value, row.SumField.Value, $"(запись {i + 1})");
            if (numErr is not null)
            {
                // Пометить числовые поля — общий механизм вернёт курсор на редактируемое из них.
                row.QtyField.Invalid = true;
                row.MassField.Invalid = true;
                row.SumField.Invalid = true;
                ShowRecord(i, tab: 1);
                _dialog.ShowMessage(numErr);
                return false;
            }

            // Пишем только «родное» поле (остальные — 0). Приоритет: количество → масса → номинал.
            int qty;
            double mass;
            decimal sum;
            if (ObjectNumericRule.IsSet(row.QtyField.Value))
            {
                qty = (int)Math.Round(ParseNum(row.QtyField.Value), MidpointRounding.AwayFromZero);
                mass = 0d;
                sum = 0m;
            }
            else if (ObjectNumericRule.IsSet(row.MassField.Value))
            {
                qty = 0;
                mass = ParseNum(row.MassField.Value);
                sum = 0m;
            }
            else
            {
                qty = 0;
                mass = 0d;
                sum = (decimal)ParseNum(row.SumField.Value);
            }

            // ДЕНЬГАМИ НЕ СТАНОВЯТСЯ И ДЕНЬГАМИ БЫТЬ НЕ ПЕРЕСТАЮТ. Штучный и весовой объект
            // переводятся друг в друга — это осмысленно: одно и то же вещество можно считать
            // штуками, а можно взвешивать. Денежный же объект — не вещь: у него номинал, курс и
            // цена, на которых держатся обмен и стоимость. Превращение вещи в деньги (и обратно)
            // смысла не имеет, а исключений порождает много, поэтому запрещено.
            //
            // В окне недоступное поле это уже не даёт заполнить (у неденежного заперт «Номинал»,
            // у денежного — «Количество» и «Масса»), но запертое поле — удобство, а правило —
            // здесь: проверка на записи не зависит от того, каким путём значение попало в окно.
            var willBeMoney = sum > 0m;
            if (i < _sourceMoney.Count && willBeMoney != _sourceMoney[i])
            {
                row.QtyField.Invalid = true;
                row.MassField.Invalid = true;
                row.SumField.Invalid = true;
                ShowRecord(i, tab: 1);
                _dialog.ShowMessage(willBeMoney
                    ? "Штучный или весовой объект нельзя сделать денежным: заполните «Количество» "
                      + $"либо «Массу» (запись {i + 1})."
                    : "Денежный объект нельзя сделать штучным или весовым: заполните «Номинал» "
                      + $"(запись {i + 1}).");
                return false;
            }

            var name = (row.NameField.Value ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                row.NameField.Invalid = true;
                ShowRecord(i, tab: 1);
                _dialog.ShowMessage($"Название объекта не может быть пустым (запись {i + 1}).");
                return false;
            }

            // СМЕНА ЧИСЛОВОГО ФОРМАТА — ТОЛЬКО ВМЕСТЕ С НАЗВАНИЕМ (решение пользователя,
            // 10.09.2026). Штучный объект перевести в весовой (и обратно) можно — но это уже
            // ДРУГАЯ вещь: у неё другой измеритель, а в Системе одноимённые объекты считаются
            // одним и тем же и авто-соединяются. Оставь мы прежнее название — рядом оказались бы
            // две «Моркови», одна штуками, другая килограммами, и сложить их было бы нечем.
            if (i < _sourceMeasure.Count && _sourceMeasure[i] != 0)
            {
                var newMeasure = qty > 0 ? 1 : mass > 0d ? 2 : 0;
                if (newMeasure != 0 && newMeasure != _sourceMeasure[i]
                    && i < _sourceNames.Count
                    && string.Equals(name, _sourceNames[i], StringComparison.CurrentCultureIgnoreCase))
                {
                    row.NameField.Invalid = true;
                    ShowRecord(i, tab: 1);
                    _dialog.ShowMessage("При изменении числового формата должно быть изменено и"
                        + " название объекта."
                        + (AfterRows.Count > 1 ? $" (Запись {i + 1}.)" : string.Empty));
                    return false;
                }
            }

            // Валюта — только номинал: неденежный объект нельзя переименовать в валюту.
            var curErr = ObjectNumericRule.ValidateCurrencyName(
                currencyNames, name, isMoney: sum > 0m, $"(запись {i + 1})");
            if (curErr is not null)
            {
                row.NameField.Invalid = true;
                ShowRecord(i, tab: 1);
                _dialog.ShowMessage(curErr);
                return false;
            }

            // Взятая часть: не тронули числа в «Было» — объект берётся целиком.
            var before = i < BeforeRows.Count ? BeforeRows[i] : null;

            // СОСТАВНОЙ НЕ УМЕНЬШАЕТСЯ ПО МАССЕ И НОМИНАЛУ (решение пользователя, 11.09.2026):
            // излишек «Изменить» удаляет изъятием части, а часть массы или номинала у составного
            // объекта — разрезание. Уменьшить по количеству (целыми штуками) можно.
            if (before is { Composite: true } && !_negativeSource)
            {
                var cutMass = mass > 0d && before.TakenMass is double wasMass
                    && Math.Round(mass, 4, MidpointRounding.AwayFromZero) < wasMass;
                var cutSum = sum > 0m && before.TakenSum is decimal wasSum
                    && decimal.Round(sum, 2, MidpointRounding.AwayFromZero) < wasSum;
                if (cutMass || cutSum)
                {
                    (cutMass ? row.MassField : row.SumField).Invalid = true;
                    ShowRecord(i, tab: 1);
                    _dialog.ShowMessage($"Составной объект «{before.Name}» нельзя уменьшить по "
                        + (cutMass ? "массе" : "номиналу")
                        + ": излишек пришлось бы от него отрезать. Уменьшить его можно только по количеству"
                        + (AfterRows.Count > 1 ? $" (запись {i + 1})." : "."));
                    return false;
                }
            }

            // «ИЗМЕНИТЬ» УСТРОЙСТВО НЕ ПОНИЖАЕТ (решение пользователя, 11.09.2026): составной не
            // становится элементарным, сложный простым — для этого объект расплавляют. Словарь такого
            // выбора не даёт; остаётся существующее название, которое значится ниже исходного.
            var traitValues = row.Traits?.Values ?? default;
            var lowersComposite = before is { Composite: true } && traitValues.Structure == 1;
            var lowersComplex = before is { Complex: true } && traitValues.Matter == 1;
            if (lowersComposite || lowersComplex)
            {
                row.NameField.Invalid = true;
                ShowRecord(i, tab: 1);
                _dialog.ShowMessage($"Объект «{name}» значится в Справочнике объектов "
                    + (lowersComposite ? "элементарным, а изменяемый объект – составной" : "простым, а изменяемый объект – сложный")
                    + ". «Изменить» не делает "
                    + (lowersComposite ? "составной объект элементарным" : "сложный объект простым")
                    + " – для этого объект нужно расплавить.");
                return false;
            }

            // КОНТРАГЕНТ. Поле закрыто (фактический объект) — не трогаем вовсе (null).
            // Открыто и стёрто — очищаем (0). Открыто и вписано — разбираем имя в субъекта;
            // незнакомое имя отвергаем, а не заводим молча нового субъекта.
            int? contra = null;
            if (!row.CounterpartyField.IsReadOnly)
            {
                var cn = row.CounterpartyField.Value.Trim();
                if (cn.Length == 0)
                {
                    contra = 0;
                }
                else if (_repo.FindId("Справочник субъектов", "Имя", cn) is { } cid)
                {
                    contra = Convert.ToInt32(cid);
                }
                else if (_dialog.Confirm(
                    $"Контрагента «{cn}» нет в справочнике субъектов. Добавить его в справочник?"))
                {
                    // Заводим субъекта и продолжаем операцию — пользователь этого и хотел.
                    _repo.InsertReturningId("Справочник субъектов",
                        new Dictionary<string, object?> { ["Имя"] = cn });
                    _subjectNames = null; // список имён устарел
                    contra = _repo.FindId("Справочник субъектов", "Имя", cn) is { } newId
                        ? Convert.ToInt32(newId)
                        : 0;
                }
                else
                {
                    // Отказался заводить — операцию не выполняем, набранное стираем и
                    // возвращаем курсор в поле (правило пользователя).
                    row.CounterpartyField.Value = string.Empty;
                    row.CounterpartyField.Invalid = true;
                    ShowRecord(i, tab: 1);
                    return false;
                }
            }

            items.Add(new ModifyObjectInput(
                _sourceIds[i], qty, mass, sum, name,
                WholeObject: before?.IsWhole ?? true,
                TakenQty: before?.TakenQty,
                TakenMass: before?.TakenMass,
                TakenSum: before?.TakenSum,
                Counterparty: contra,
                // null — «не трогать»: при выключенном показе окно рабочего времени не
                // спрашивало, и стирать вложенный труд ему не за что.
                // ТОЛЬКО ЕСЛИ ПОЛЬЗОВАТЕЛЬ ЕГО ПРАВИЛ. Не тронул — посылаем null («не
                // трогать»), и операция переносит труд сама: при взятии части она делит его
                // пропорционально, и её счёт точнее показанного в окне (там округление для
                // глаза). Пошли бы мы своим числом всегда — доля досталась бы И остатку, И
                // изменённой части, то есть труд удвоился бы.
                WorkTime: ShowWorkTime && !string.Equals(
                        (row.WorkField.Value ?? string.Empty).Trim(),
                        (row.LastWork ?? string.Empty).Trim(), StringComparison.Ordinal)
                    ? AL.Data.WorkTimeRule.Parse(row.WorkField.Value) ?? 0d
                    : null,
                // Свойства результата, выбранные пользователем у нового названия.
                Traits: traitValues,
                // «Рз» = «Свободно» у зарезервированного объекта — снять резерв у обеих половин
                // (решение пользователя, 12.09.2026, п. 12 ТЗ). У свободного выбирать нечего.
                FreeReserve: row.ReserveField is { TraitChoices: not null } rf
                    && rf.IconValue is int rv && rv == ObjectTraitFields.ReserveFree));
        }

        // Запрет: если свойства объектов не изменились (название, количество, масса,
        // сумма совпадают с «Было» у всех объектов) — изменять нечего.
        //
        // Взятие части — само по себе изменение: объект делится, даже если у отделённой
        // части свойства остались прежними.
        //
        // Запрет действует, когда объект правда изменяют: и в фактическом мире, и внутри
        // планового (плановый объект, ничем не отличающийся от прежнего, — лишняя сущность).
        //
        // ИСКЛЮЧЕНИЕ — переход из фактического мира в плановый: там из фактического
        // объекта создаётся плановый по его образцу, и «скопировать как есть» — обычное
        // намерение, менять при этом ничего не требуется.
        // ВЛОЖЕННЫЙ ТРУД — ТОЖЕ ИЗМЕНЕНИЕ: вписали его одного, ничего больше не тронув, —
        // операция состоялась, объекты получат прибавку. Без этого окно отвечало бы
        // «изменять нечего» на единственное осмысленное указание.
        // СНЯТИЕ РЕЗЕРВА — ТОЖЕ ИЗМЕНЕНИЕ (решение пользователя, 12.09.2026): выбрали «Рз» =
        // «Свободно», ничего больше не тронув, — операция состоялась (прежде окно отвечало
        // «изменять нечего», замечено пользователем).
        var reserveFreed = AfterRows.Any(r => r.ReserveField is { TraitChoices: not null } rf
            && rf.IconValue is int rv && rv == ObjectTraitFields.ReserveFree);

        var copyToPlannedWorld = opTime > regDate && !_sourcePlanned;
        var changed = copyToPlannedWorld || addedWork > 0d || reserveFreed
            || BeforeRows.Any(r => !r.IsWhole);
        for (var i = 0; i < AfterRows.Count && i < BeforeRows.Count && !changed; i++)
        {
            var a = AfterRows[i];
            var b = BeforeRows[i];
            if (!string.Equals((a.NameField.Value ?? string.Empty).Trim(),
                    (b.NameField.Value ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase)
                || ParseNum(a.QtyField.Value) != ParseNum(b.QtyField.Value)
                || ParseNum(a.MassField.Value) != ParseNum(b.MassField.Value)
                || ParseNum(a.SumField.Value) != ParseNum(b.SumField.Value)
                // РАБОЧЕЕ ВРЕМЯ — тоже свойство объекта: изменили один только вложенный труд,
                // и операция состоялась. Без этой строки «Изменить» отвечало бы «изменять
                // нечего» на единственную осмысленную правку.
                || (ShowWorkTime && ParseNum(a.WorkField.Value) != ParseNum(b.WorkField.Value)))
            {
                changed = true;
                break;
            }
        }

        if (!changed)
        {
            _dialog.ShowMessage("Свойства объекта не изменены: изменять нечего.");
            return false;
        }

        // УСЛОЖНЕНИЕ СТРУКТУРЫ БЕЗ ОПЕРАЦИЙ (решение пользователя, 14.09.2026): пользователь сам
        // объявил элементарный объект составным или простой сложным. Спрашиваем один раз, перечисляя
        // записи; «Нет» — назад в окно. Смотрим только поля, открытые для выбора (эталон названия
        // их не знает): существующее название свои свойства диктует само. Понижения здесь не бывает —
        // «Составной» и «Сложный» заперты (см. ObjectTraitFields).
        var complicated = new List<int>();
        for (var i = 0; i < AfterRows.Count && i < BeforeRows.Count; i++)
        {
            if (AfterRows[i].Traits is not { } t)
            {
                continue;
            }

            var raisedStructure = !BeforeRows[i].Composite && t.Etalon.Structure == ObjectTraits.Unknown
                && t.Values.Structure == 2;
            var raisedMatter = !BeforeRows[i].Complex && t.Etalon.Matter == ObjectTraits.Unknown
                && t.Values.Matter == 2;
            if (raisedStructure || raisedMatter)
            {
                complicated.Add(i);
            }
        }

        if (complicated.Count > 0 && !_dialog.Confirm(
                "Вы усложнили структуру объекта, не подтвердив ее операциями (строки: "
                + string.Join(", ", complicated.Select(i => (i + 1).ToString(CultureInfo.CurrentCulture)))
                + "). Делать это без особой необходимости не рекомендуется. Продолжить?"))
        {
            ShowRecord(complicated[0], tab: 1);
            return false;
        }

        try
        {
            // Новое название порождаемого объекта → завести его в справочнике со свойствами
            // (проверенным путём «Добавить»). Существующее — не трогаем. Репозиторий затем
            // найдёт запись по имени в общем порядке (алгоритм «Изменить» не меняется).
            // ЗАВЕДЁННЫЕ ЗДЕСЬ имена передаём операции: в справочнике они уже есть, но для
            // ЦЕНЫ это названия новые (правила «в» и «г»).
            var createdNames = new List<string>();
            foreach (var row in AfterRows)
            {
                if (_catalog.EnsureRecord(row.NameField.Value, row.CatalogProps) is string made)
                {
                    createdNames.Add(made);
                }
            }

            // ПРЕДУПРЕЖДЕНИЕ О РЕЗЕРВЕ — ЗДЕСЬ, А НЕ ПРИ ВЫБОРЕ (решение пользователя,
            // 12.09.2026, п. 13 ТЗ): в «Изменить» человек как раз и снимает резерв, и спрашивать
            // его на входе было бы навязчиво. Спрашиваем только если резерв ОСТАВЛЕН как был.
            // Резервирование выключено – не спрашиваем (решение пользователя, 17.09.2026).
            if (CurrentObjectsViewModel.ReserveEnabled
                && AfterRows.Any(r => r.ReserveField is { TraitChoices: not null } f
                    && f.IconValue is int keep && keep == ObjectTraitFields.ReserveHeld)
                && !_dialog.Confirm(
                    "Вы выбрали зарезервированный объект. Операция с ним может привести к отмене "
                        + "резервирования. Продолжить?"))
            {
                return false;
            }

            // НОВЫЕ КОЭФФИЦИЕНТЫ ПЕРЕВОДА — БЕЗ ВОПРОСА (решение пользователя, 19.09.2026; прежде
            // спрашивали): пишутся после записи операции, если включено «Высчитывать коэффициенты
            // перевода автоматически».
            var factors = UserSettings.Current.AutoFactors
                ? NewFormatFactors(items, ResultIsPlanned(regDate, opTime)).ToList()
                : new List<(string Piece, string Weight, double ToMass, double ToQty)>();

            var blockId = _repo.ModifyObjects(items, regDate, opTime, commentOrNull,
                expensePhaseValues, incomePhaseValues, operationValues, createdNames, addedWork);

            // Строки архива — со ссылкой на блок операции: коэффициенты определила она.
            foreach (var f in factors)
            {
                _repo.SetNameFactor(f.Piece, toMass: true, f.ToMass, blockId);
                _repo.SetNameFactor(f.Weight, toMass: false, f.ToQty, blockId);
            }

            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось записать изменения.\n{ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// КОЭФФИЦИЕНТЫ ИЗ СМЕНЫ ФОРМАТА (тесты пользователя № 11–12, 13.09.2026). Штучный переведён в
    /// весовой либо весовой в штучный: масса при изменении сохраняется, значит известны и штуки,
    /// и масса одного и того же — вес штуки («К→М» штучного названия) = масса / штуки, штук на
    /// единицу массы («М→К» весового) = штуки / масса. Штуки и масса исходного — ВЗЯТЫЕ в «Было».
    /// Не определяются: у планового результата (масса — замысел, а не взвешивание) и когда оба
    /// коэффициента в справочнике уже такие же (как в «Собрать»: не изменилось — не спрашиваем).
    /// </summary>
    private List<(string Piece, string Weight, double ToMass, double ToQty)> NewFormatFactors(
        IReadOnlyList<ModifyObjectInput> items, bool planned)
    {
        var result = new List<(string, string, double, double)>();
        if (planned)
        {
            return result;
        }

        static bool Same(double? known, double value)
            => known is double k && Math.Abs(k - value) <= 1e-9 * Math.Max(1d, Math.Abs(value));

        for (var i = 0; i < items.Count && i < _sourceMeasure.Count && i < BeforeRows.Count; i++)
        {
            var item = items[i];
            var before = BeforeRows[i];
            var source = _sourceNames[i].Trim();
            var target = (item.Name ?? string.Empty).Trim();

            // Формат: 1 — штучный, 2 — весовой (как _sourceMeasure).
            var newMeasure = (item.Quantity ?? 0) > 0 ? 1 : (item.Mass ?? 0d) > 0d ? 2 : 0;
            int count;
            double mass;
            string piece, weight;
            if (_sourceMeasure[i] == 1 && newMeasure == 2)
            {
                count = before.TakenQty ?? 0;
                mass = item.Mass ?? 0d;
                (piece, weight) = (source, target);
            }
            else if (_sourceMeasure[i] == 2 && newMeasure == 1)
            {
                count = item.Quantity ?? 0;
                mass = before.TakenMass ?? 0d;
                (piece, weight) = (target, source);
            }
            else
            {
                continue;
            }

            if (count <= 0 || mass <= 0d || piece.Length == 0 || weight.Length == 0)
            {
                continue;
            }

            var toMass = mass / count;
            var toQty = count / mass;
            if (Same(_repo.FactorsOfName(piece)?.ToMass, toMass) && Same(_repo.FactorsOfName(weight)?.ToQty, toQty))
            {
                continue;
            }

            result.Add((piece, weight, toMass, toQty));
        }

        return result;
    }

    /// <summary>
    /// Будут ли получившиеся объекты плановыми: либо плановым был исходный, либо операция
    /// датирована будущим. Правило то же, что в репозитории при записи.
    /// </summary>
    private bool ResultIsPlanned(DateTime regDate, DateTime opTime)
        => _sourcePlanned || opTime > regDate;

    private List<PhaseValueData> Collect(string group) => Fields
        .Where(f => f.FieldGroup == group && f.SourceFieldId is int && !string.IsNullOrWhiteSpace(f.Value))
        .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value.Trim()))
        .ToList();

    // ==================== Формат/разбор ====================

    private static FieldEntry Field(SplitPartRowViewModel p, NumField f) => f switch
    {
        NumField.Qty => p.QtyField,
        NumField.Mass => p.MassField,
        _ => p.SumField,
    };

    private static string GetVal(SplitPartRowViewModel p, NumField f) => Field(p, f).Value;

    private static string GetLast(SplitPartRowViewModel p, NumField f) => f switch
    {
        NumField.Qty => p.LastQty,
        NumField.Mass => p.LastMass,
        _ => p.LastSum,
    };

    private void SetVal(SplitPartRowViewModel p, NumField f, double v)
    {
        var text = f switch
        {
            NumField.Qty => FmtInt((int)Math.Round(v, MidpointRounding.AwayFromZero)),
            NumField.Sum => FmtMoney((decimal)v),
            _ => FmtDouble(v),
        };

        Field(p, f).Value = text;
        switch (f)
        {
            case NumField.Qty: p.LastQty = text; break;
            case NumField.Mass: p.LastMass = text; break;
            default: p.LastSum = text; break;
        }
    }

    private static double ParseNum(string? s)
    {
        if (string.IsNullOrWhiteSpace(s))
        {
            return 0;
        }

        s = s.Trim().Replace(',', '.');
        return double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }

    private static double? ParseNumOrNull(string? s)
    {
        if (string.IsNullOrWhiteSpace(s))
        {
            return 0;
        }

        s = s.Trim().Replace(',', '.');
        return double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : (double?)null;
    }

    private static string FmtInt(int? v) => v is null || v.Value == 0
        ? string.Empty : v.Value.ToString(CultureInfo.CurrentCulture);

    private static string FmtDouble(double? v) => v is null || v.Value == 0
        ? string.Empty : Math.Round(v.Value, 4).ToString(CultureInfo.CurrentCulture);

    private static string FmtMoney(decimal? v) => v is null || v.Value == 0
        ? string.Empty : v.Value.ToString("0.00", CultureInfo.CurrentCulture);

    private static bool TryParseDate(string? s, out DateTime value)
    {
        if (DateTime.TryParseExact(s, DateFormat, CultureInfo.CurrentCulture, DateTimeStyles.None, out value))
        {
            return true;
        }

        return DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.None, out value);
    }
}
