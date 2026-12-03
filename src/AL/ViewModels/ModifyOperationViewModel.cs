/// (просмотр). «Стало»﻿using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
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
    private readonly OperationInputFeedback _signFeedback = new();
    public const string DateFormat = "dd-MM-yyyy HH:mm";
    public const string FRegTime = "Момент регистрации";
    public const string FOpTime = "Момент операции";
    public const string FComment = "Комментарий";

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

    /// <summary>Связь «Фт» ↔ «Единица измерения» строк «Станет» (новый интерфейс величин, 06.10.2026).</summary>
    private readonly Dictionary<SplitPartRowViewModel, FormatUnitLink> _unitLinks = new();
    private readonly IReadOnlyList<int> _ids;
    private readonly List<int> _sourceIds = new(); // соответствуют AfterRows по порядку

    /// <summary>
    /// РАБОЧЕЕ ВРЕМЯ КАЖДОГО ИСХОДНОГО ОБЪЕКТА (по порядку <see cref="AfterRows"/>). Нужно,
    /// чтобы при взятии ЧАСТИ показать в «Стало» долю труда, а не труд целого: иначе
    /// пользователь видел бы в окне одно, а в базе оказывалось другое.
    /// </summary>
    private readonly List<AL.Data.Labor> _sourceWork = new();   // Пв и Ов исходных (16.10.2026)

    /// <summary>
    /// Денежным ли был КАЖДЫЙ исходный объект (по порядку <see cref="AfterRows"/>). Хранится,
    /// чтобы проверить на записи: тип «денежный» операцией не приобретается и не теряется
    /// (см. <see cref="TryCommit"/>).
    /// </summary>
    private readonly List<bool> _sourceMoney = new();

    /// <summary>
    /// ЧИСЛОВОЙ ФОРМАТ КАЖДОГО ИСХОДНОГО ОБЪЕКТА — определяющий измеритель (количество, масса,
    /// объём, длина, площадь); null — прочее (деньги; о них своё правило). Хранится ради проверки
    /// при записи: сменить формат можно только вместе с названием (решение пользователя,
    /// 10.09.2026, см. <see cref="TryCommit"/>). С этапа 3 «новых измерителей» (27.09.2026) —
    /// по перечню, а не тройкой кодов.
    /// </summary>
    private readonly List<Measure?> _sourceMeasure = new();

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
    private readonly HashSet<FieldEntry> _plannedCounterpartyFields = new();

    /// <summary>Источник — ОТРИЦАТЕЛЬНЫЙ плановый объект (плановое выбытие): особый поток «Изменить».</summary>
    private bool _negativeSource;
    private bool _hasSubjectSource;

    private bool _adjusting;

    /// <param name="move">
    /// «18. ПЕРЕМЕСТИТЬ» (решение пользователя, 11.10.2026: окно – по образцу «Изменить»): в «Было» можно взять часть, в «Станет»
    /// правится только место хранения (первая строка свойств), внизу – даты, свойства операции и фаз, «Работа выполнена».
    /// Запись – <see cref="IReferenceRepository.MoveObjects"/> (операция «Изменить», действие блока «Переместить»).
    /// </param>
    public ModifyOperationViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, IReadOnlyList<int> ids, bool move = false)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
        _appState = appState;
        _ids = ids;
        _move = move;
        // МЕСТО ХРАНЕНИЯ – и в «Изменить» (решение пользователя, 12.10.2026; прежде строка была только у «Переместить»).
        _catalog = new ObjectCatalogFields(repo, dialog);

        // Режим просмотра (таблица/форма) — как пользователь оставил в прошлый раз.
        _rowsIsFormMode = ids.Count == 1 || UserSettings.Current.GetFormMode(ViewModeKey, fallback: false);
    }

    /// <summary>Ключ запоминания режима просмотра между сеансами.</summary>
    private const string ViewModeKey = "op:modify:rows";

    /// <summary>Окно «Переместить» (см. конструктор).</summary>
    private readonly bool _move;

    private readonly IAppState _appState;

    /// <summary>
    /// «Переместить» перетаскиванием на ярлык (решение пользователя, 11.10.2026): место в «Станет» – ярлыка, куда бросили (у всех
    /// строк). Показ – имя места (основное – имя основного ярлыка).
    /// </summary>
    public void PresetPlace(string caption)
    {
        foreach (var row in AfterRows)
        {
            if (row.CatalogProps.FirstOrDefault(f => _catalog.IsPlaceField(f.Name)) is { } place)
            {
                place.Value = caption;
            }
        }
    }

    /// <summary>Ключ умолчаний: «Изменить» – 9, «Переместить» – 35.</summary>
    private int DefaultsKey => _move ? ObjectStorage.DefaultsKey : 9;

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

        Labour.SetVisible(show && (!_negativeSource || IsActualize));
        OnPropertyChanged(nameof(ShowWorkTimeColumn));
    }


    /// <summary>Пользовательские столбцы справочника объектов — для столбцов свойств в таблицах.</summary>
    public IReadOnlyList<string> CatalogPropertyColumns => _catalog.PropertyColumns();

    public string CommitText => CorrectionOperationId.HasValue ? "Исправить" : _move ? "Переместить" : "Изменить";

    /// <summary>
    /// Заголовок выбранного действия; плановая дата показывается подсветкой строки времени.
    /// </summary>
    public string HeaderText => CorrectionOperationId.HasValue ? "2. Исправить" : UnifiedHeader ?? "2. " + (_move
        ? Lang.T(_ids.Count == 1 ? "Переместить объект" : "Переместить объекты")
        : "Изменить объекты");

    public string HelpTopic => _move ? "Переместить" : IsMelt ? "Расплавить" : IsActualize ? "Актуализировать" : "Изменить";

    private string _lastHeader = string.Empty;

    private void OnDateFieldChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FieldEntry.Value))
        {
            return;
        }

        RefreshNegativePlanMode();
        RefreshCopyLabor();
        RefreshHeader();
    }

    /// <summary>
    /// ПЛАНОВАЯ КОПИЯ ПВ И ОВ НЕ НЕСЁТ (решение пользователя, 18.10.2026): будущим моментом над фактом «Станет» показывает
    /// нули – так запишет операция; иначе – Пв и Ов исходного (взятой части).
    /// </summary>
    private Labor ShownSourceLabor(Labor labor) => IsPlannedByFields ? Labor.Zero : labor;

    /// <summary>Момент перешёл в будущее либо обратно: не правленые Пв и Ов «Станет» показать заново.</summary>
    private void RefreshCopyLabor()
    {
        for (var i = 0; i < AfterRows.Count && i < BeforeRows.Count && i < _sourceWork.Count; i++)
        {
            var row = AfterRows[i];
            if (!string.Equals(row.LaborText, row.LastWork, StringComparison.Ordinal))
            {
                continue;   // правку пользователя не трогаем
            }

            row.ShowLabor(ShownSourceLabor(_sourceWork[i].Times(TakenShare(BeforeRows[i]))));
            row.LastWork = row.LaborText;
        }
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

    /// <summary>Показываемые измерители окна: О, Д, П – по правилу показа (см. ShownMeasures); строки обеих сторон подключены.</summary>
    public ShownMeasures Shown => _shown ??= new ShownMeasures().Track(BeforeRows).Track(AfterRows);

    private ShownMeasures? _shown;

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

    public bool AfterShowsTable => !EmptyActualizedAfter && RowsIsTableMode;

    public bool AfterShowsForm => !EmptyActualizedAfter && RowsIsFormMode;

    public bool AfterHasNav => !EmptyActualizedAfter;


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

    internal System.Collections.IList[] RestoreLists => new System.Collections.IList[]
    {
        _sourceIds, _sourceWork, _sourceMoney, _sourceMeasure, _sourceNames,
    };

    internal void RefreshRestoredRows() => MoveCurrent(_currentIndex);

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

    [RelayCommand(CanExecute = nameof(CanGoBackRow))] private void FirstRow() => MoveCurrent(0, preserveFocus: true);
    [RelayCommand(CanExecute = nameof(CanGoBackRow))] private void PrevRow() => MoveCurrent(_currentIndex - 1, preserveFocus: true);
    [RelayCommand(CanExecute = nameof(CanGoForwardRow))] private void NextRow() => MoveCurrent(_currentIndex + 1, preserveFocus: true);
    [RelayCommand(CanExecute = nameof(CanGoForwardRow))] private void LastRow() => MoveCurrent(AfterRows.Count - 1, preserveFocus: true);

    /// <summary>Формы фиксируют активное поле перед перелистыванием объектов.</summary>
    public event Action? CurrentRowChanging;

    private void MoveCurrent(int index, bool preserveFocus = false)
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

        var nextIndex = Math.Clamp(index, 0, AfterRows.Count - 1);
        if (preserveFocus && nextIndex != _currentIndex)
        {
            CurrentRowChanging?.Invoke();
        }

        _currentIndex = nextIndex;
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
            _dialog.ShowError($"Ошибка при считывании информации. {ex.Message}");
            return false;
        }

        if (infos.Count < 1)
        {
            _dialog.ShowMessage("Не удалось считать информацию об объектах.");
            return false;
        }

        if (CorrectionOperationId is null && infos.Any(o => !o.Available))
        {
            _dialog.ShowMessage("Один из объектов выбыл: операция с ним невозможна.");
            return false;
        }

        BeforeRows.Clear();
        AfterRows.Clear();
        _plannedCounterpartyFields.Clear();
        _sourceIds.Clear();
        Shown.Update(infos.Select(i => i.Amounts));   // О, Д, П – по правилу показа (MeasureDisplay)
        _sourceMoney.Clear();
        _sourceMeasure.Clear();
        _sourceNames.Clear();
        _sourcePlanned = infos.Any(o => o.Planned);

        // Отрицательный (плановое выбытие) объект «Изменить» ведёт особым потоком: правится
        // название, величина и срок выбытия; измеритель неизменен. Разрешаем ровно один — и без
        // других объектов: положительные «Изменить» принимает и пачкой, а отрицательный только
        // в одиночку (формулировка уточнена пользователем, 17.09.2026).
        _negativeSource = infos.Any(o => o.Amounts.AnyNegative);
        _hasSubjectSource = infos.Any(o => AL.Services.AbstractNames.IsSubject(o.Name));
        _negativeAmountsActualize = false;
        _negativeModifyAmounts = null;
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
            var amounts = info.Amounts;
            before = new MergePartRowViewModel(
                info.Id, info.Name, amounts,
                onChanged: () => SyncAfterFromBefore(before),
                onInvalid: (field, revert, message) => ShowBeforeInvalid(before, field, revert, message),
                // Рабочее время показываем на обеих сторонах — но только когда его показ
                // включён в «Параметрах системы». Выключен — окно о нём и не заикается,
                // а прежнее значение переносится нетронутым (см. TryCommit).
                workTime: info.WorkTime ?? 0d, showWork: ShowWorkTime,
                // «Изменить» — единственное окно, где контрагент правится (долг переуступают).
                // И ТОЛЬКО У ПЛАНОВОГО ОБЪЕКТА: у фактического поле пустое и запертое —
                // строка остаётся видимой и в форме, и в таблице.
                withCounterparty: true,
                // «Изменить» делит труд ПО ИЗМЕРИТЕЛЮ (количество → масса → номинал), а не по
                // сумме показателей: так считает ModifyObjects, и так же должна считать строка.
                workByMeasure: true, lockNumbers: AL.Services.AbstractNames.IsSubject(info.Name),
                currencyNames: CurrencyNames, repository: _repo, withPlanned: true);
            before.SetFlags(info.Composite, info.Complex);
            before.SourceLabor = info.Labor;   // Пв и Ов вместо Труда (16.10.2026)
            before.ForbidCutIfComposite();   // «Было»: составной при изъятии части не режется («Станет» не запираем)
            // «Пл» — разряд объекта: тот же расчёт, что во всех списках (у планового объекта
            // «Дата создания» — это СРОК, и прошедший срок означает просрочку).
            before.PlannedStatus = ComplectRow.PlannedCode(
                info.Planned, info.Obligation, info.ArrivalDate ?? DateTime.MaxValue);
            // «Рз» — резервирование (решение пользователя, 12.09.2026).
            before.Reserved = info.Reserved;
            // Свойства исходного объекта из справочника — только просмотр (общий приём).
            before.SetCatalogProps(_catalog.BuildReadOnlyFields(info.Name, info.Id));
            BeforeRows.Add(before);
            before.ValidNumber = _signFeedback.Reset;

            // Тип источника: денежный — если задан номинал (без прочих показателей). У
            // денежного объекта правится только номинал (и стоимость) — правило 4; прочие
            // числа недоступны, чтобы деньги не превратились в натуральный объект. У неденежного
            // — наоборот: количество, масса, объём, длина, площадь (натуральные форматы переводятся
            // друг в друга), а номинал недоступен (натуральный в денежный не переводится). Ровно
            // одно поле проверяется при записи.
            var srcIsMoney = IsMoneyAmounts(amounts);
            _sourceMoney.Add(srcIsMoney);
            _sourceWork.Add(info.Labor);

            // Формат и название исходного объекта — для правила «формат меняется только вместе
            // с названием» (см. TryCommit).
            // ИЗМЕРИТЕЛЬ — ТЕМ ЖЕ ПОРЯДКОМ, ЧТО В РЕПОЗИТОРИИ (сохраняющие → номинал → количество): в
            // старых базах у весового объекта лежало и «количество», и приоритет количества принимал
            // такой объект за штучный — окно требовало переименовать его при правке массы (замечено
            // пользователем, 11.09.2026). С 26.09.2026 количество у весового не пишется, порядок
            // оставлен ради прежних записей.
            var sourceHasMassOrSum = Measures.All.Any(m => !m.IsPiece && NonZero(amounts, m));
            _sourceMeasure.Add(FormatMeasureOf(amounts));
            _sourceNames.Add(info.Name ?? string.Empty);
            var after = new SplitPartRowViewModel(info.Name, editable: true,
                editableMeasures: srcIsMoney ? new[] { Measures.Sum } : NaturalMeasures, withFlags: true,
                nameSuggestions: _repo.GetObjectCatalogNames(),
                // ПРАВКА «Рв» — НЕ ПРИ ПЛАНОВОМ ВЫБЫТИИ: там строка «Станет» лишь отражает
                // отрицательный источник, и её поля запираются ниже. Прежде запрет ставился
                // отдельной строкой уже после создания, и слежение за измерителем (денежный
                // объект труда не принимает) могло бы его снять.
                withWork: ShowWorkTime, workEditable: ShowWorkTime && !_negativeSource && !_move,
                withCounterparty: true, currencyNames: CurrencyNames, repository: _repo, withPlanned: true);
            after.SetFlags(info.Composite, info.Complex);

            // СВОЙСТВА НАЗВАНИЯ С ВЫПАДАЮЩИМ СЛОВАРЁМ (решение пользователя, 11.09.2026): у нового
            // названия их выбирает пользователь, у существующего они из эталона и заперты. «Изменить» —
            // исключение среди порождающих операций: может объявить объект составным (из одной части)
            // или сложным (из одного вещества), но не наоборот (понижение — через «Расплавить»).
            // Денежный остаётся денежным, неденежный деньгами не становится.
            // АБСТРАКТНЫЙ ОСТАЁТСЯ АБСТРАКТНЫМ, прочие абстрактными не становятся (решение пользователя,
            // 04.10.2026): перевод формата в обе стороны запрещён.
            var srcIsAbstract = AL.Services.AbstractNames.Contains(info.Name);
            // СУБЪЕКТНЫЙ – ТОЛЬКО Рв (решение пользователя, 05.10.2026): название, количество и свойства заперты.
            var srcIsSubject = AL.Services.AbstractNames.IsSubject(info.Name);
            var traits = new ObjectTraitFields(
                formats: srcIsMoney
                    ? new[] { Measures.Sum.Format }
                    : srcIsAbstract
                        ? new[] { ObjectTraits.AbstractFormat }
                    : srcIsSubject
                        ? new[] { ObjectTraits.SubjectFormat }
                        : NaturalMeasures.Where(Shown.Has).Select(m => m.Format).ToArray(),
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
            // У ОБЪЕКТА С МАССОЙ, НОМИНАЛОМ (ИЛИ ИНЫМ НЕШТУЧНЫМ ПОКАЗАТЕЛЕМ) КОЛИЧЕСТВО В «СТАНЕТ» НЕ
            // ПОДСТАВЛЯЕМ: у составного это не измеритель, а в старых базах у весового оно лежало
            // лишним, и два заполненных поля не пропустила бы проверка «ровно одно числовое поле».
            foreach (var m in Measures.All)
            {
                var text = m.IsPiece && sourceHasMassOrSum ? string.Empty : Fmt(m, amounts[m]);
                after.FieldOf(m).Value = text;
                after.SetLast(m, text);
            }

            if (!_move && !_negativeSource)
                after.AttachLaborTimeUnits(Labour.Field.TimeUnits ?? Array.Empty<MeasureUnit>());
            after.ShowLabor(ShownSourceLabor(info.Labor));   // Пв и Ов вместо Труда (16.10.2026)
            after.LastWork = after.LaborText;

            // СУБЪЕКТНЫЙ: название меняется только в «Свойствах субъектов», К = 1 – правится одно Рв (05.10.2026).
            if (srcIsSubject)
            {
                after.NameField.IsReadOnly = true;
                foreach (var m in Measures.All)
                {
                    after.FieldOf(m).IsReadOnly = true;
                }
            }

            // ОТРИЦАТЕЛЬНЫЙ ПЛАНОВЫЙ ОБЪЕКТ (плановое выбытие) правится по особым правилам: у
            // него меняют только название и срок, и рабочее время закрыто. Запрет теперь
            // передаётся В КОНСТРУКТОР (workEditable выше): строка сама следит за измерителем
            // и пересчитывает доступность «Рв», и запрет, поставленный после создания, она бы
            // однажды сняла.
            // Свойства порождаемого объекта: read-only, пока имя совпадает с существующим;
            // при переименовании в новое — редактируемы (уйдут в справочник при записи).
            // Ссылки на субъектов – нынешняя связь исходного (решение пользователя, 10.10.2026: в «Изменить» её можно сменить).
            var afterProps = _catalog.BuildFields(info.Name);
            _catalog.PresetLinks(afterProps, info.Id);
            after.SetCatalogProps(afterProps);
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
                    // Переименование сохраняет уже выбранную единицу и её формат.
                    // Известный формат другого названия по-прежнему задаётся эталоном.
                    traits.SetEtalonForName(_repo, after.NameField.Value, CurrencyNames,
                        keepFormat: after.UnitField?.SelectedUnit is { IsNewUnit: false, Unit: not null });
                    ProposeStructure(traits, info.Composite, info.Complex);
                    ApplyMeasureLock(after, srcIsMoney);
                    RefreshWorkOnRename(after);
                }
            };
            foreach (var m in Measures.All)
            {
                var measure = m;
                after.FieldOf(m).PropertyChanged += (s, e) => OnAfterChanged(after, measure, e);
            }

            ApplyMeasureLock(after, srcIsMoney);

            // ОТРИЦАТЕЛЬНОЕ (плановое выбытие). Тип неизменен: измеритель у объекта один, и
            // менять его здесь незачем — поэтому открыто РОВНО ОДНО числовое поле, то самое,
            // которым объект и задан (первый отрицательный показатель в порядке перечня).
            // Начальный режим – изменение; RefreshNegativePlanMode переключит доступную сторону
            // при явном выборе момента актуализации.
            //
            // ЧИСЛО ПРАВИТСЯ (решение пользователя): прежде у минус-объекта меняли только
            // название и срок, а величину – нет; теперь можно и её. Вписывается ОТРИЦАТЕЛЬНОЕ,
            // ноль и больше отвергаются (см. ValidateAndSet): плановое выбытие на ноль – это
            // не выбытие, а отмена, и делается она своим путём.
            if (_negativeSource)
            {
                var negative = Measures.All.FirstOrDefault(m => amounts.Value(m) < 0m);
                foreach (var m in Measures.All)
                {
                    before.FieldOf(m).IsReadOnly = true;
                    after.FieldOf(m).IsReadOnly = m != negative;
                }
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
            // Контрагент планового объекта меняется только через «Изменить».
            if (info.Planned)
            {
                _plannedCounterpartyFields.Add(after.CounterpartyField);
                after.CounterpartyField.IsReadOnly = false;
                after.CounterpartyField.Suggestions = SubjectNames();
            }

            if (info.Obligation)
            {
                HasObligation = true;
            }

            // НОВЫЙ ИНТЕРФЕЙС ВЕЛИЧИН (решение пользователя, 05.10.2026): «Станет» – «Число» и «Единица измерения» со всеми
            // форматами (денежный – только номинал): формат меняется вместе с названием, запертые измерители (ApplyMeasureLock)
            // в списке притушены. «Было» строка получит сама при подключении (ShownMeasures).
            if (Shown.UnitInput)
            {
                // Минус-план сохраняет свой измеритель. В частности, отрицательный номинал
                // должен показываться денежной единицей, а не пустым количеством.
                IReadOnlyList<Measure> unitMeasures = _negativeSource ? new[] { before.ObjectMeasure }
                    : srcIsMoney ? new[] { Measures.Sum } : Measures.All.Where(m => !m.IsMoney).ToList();
                after.AttachUnits(unitMeasures, withNew: !_move && !_negativeSource);
                if (!_move && !_negativeSource)
                {
                    AttachFactorProposal(after);
                }

                // «ФТ» ↔ «ЕДИНИЦА ИЗМЕРЕНИЯ»: переименование сохраняет выбранную единицу (27.11.2026); единица
                // ставит «Фт», «Фт» – единицу; «???» при записи – окно «Единицы измерения» (TryCommit).
                var row = after;
                if (!_move && !_negativeSource && FormatUnitLink.Attach(traits, after.UnitField, () => row.NameField.Value, row.RebuildUnitChoices) is { } link)
                {
                    _unitLinks[after] = link;
                }

                // У субъекта единица измерения только отображается: выбор единицы запрещён.
                if (srcIsSubject && after.UnitField is { } unitField)
                {
                    unitField.IsReadOnly = true;
                }
            }

            // «ПЕРЕМЕСТИТЬ»: в «Станет» правится только место хранения – прочее заперто (число следует за «Было»).
            if (_move)
            {
                after.NameField.IsReadOnly = true;
                foreach (var m in Measures.All)
                {
                    after.FieldOf(m).IsReadOnly = true;
                }

                traits.Editable = false;
                reserveField.IsReadOnly = true;
                reserveField.TraitChoices = null;
                after.CounterpartyField.IsReadOnly = true;
                foreach (var f in after.CatalogProps)
                {
                    f.IsReadOnly = !_catalog.IsPlaceField(f.Name);
                }
            }

            AfterRows.Add(after);
            _sourceIds.Add(info.Id);
        }

        BuildCharacteristics();
        RefreshNegativePlanMode();
        MoveCurrent(0);
        // ВВОД НАЧИНАЕТСЯ С «БЫЛО», ЕСЛИ ТАМ ЕСТЬ ЧТО ПРАВИТЬ (запрос пользователя, 08.10.2026), иначе – «Станет».
        ActiveTab = BeforeRows.Any(r => r.HasEditableNumber) ? 0 : 1;
        AfterLoadUnified();
        return true;
    }

    /// <summary>
    /// Среди исходных объектов есть обязательство с указанным контрагентом.
    /// </summary>
    public bool HasObligation { get; private set; }

    /// <summary>Имена субъектов для выпадающего списка «Контрагент» (читаются один раз на окно).</summary>
    private IReadOnlyList<string>? _subjectNames;

    private IReadOnlyList<string> SubjectNames()
        => _subjectNames ??= ObjectCounterpartyField.Suggestions(_repo);

    private void BuildCharacteristics()
    {        Fields.Clear();

        // Порядок: сначала даты, затем комментарий и прочие свойства операции,
        // и только потом свойства фаз.
        var nowValue = AppClock.Now;
        var now = nowValue.ToString(DateFormat, CultureInfo.CurrentCulture);

        // Даты переключают режим актуализации, заголовок и копирование труда.
        var regField = RegistrationClock.Track(new FieldEntry { Name = FRegTime, Value = now, IsReadOnly = true });
        var opField = new FieldEntry
        {
            Name = FOpTime, IsDate = true,
            Value = _sourcePlanned && _latestArrival is DateTime previousDue
                ? previousDue.ToString(DateFormat, CultureInfo.CurrentCulture)
                : OperationTimeRule.DefaultText(nowValue, _latestArrival, DateFormat)
        };
        regField.PropertyChanged += OnDateFieldChanged;
        opField.PropertyChanged += OnDateFieldChanged;
        Fields.Add(regField);
        Fields.Add(opField);
        Fields.Add(new FieldEntry { Name = FComment, IsHidden = _repo.IsFieldHidden("Поля операции", "Комментарий"), Value = OperationDefaults.For(DefaultsKey, FComment) });
        foreach (var of in _repo.GetOperationFields())
        {
            Fields.Add(new FieldEntry { Name = of.Name, Value = OperationDefaults.For(DefaultsKey, of.Name), SourceFieldId = of.Id, FieldGroup = "operation", Suggestions = _repo.GetFieldSuggestions(of.Name, null) });
        }

        foreach (var pf in _repo.GetPhaseFields(isExpense: true))
        {
            Fields.Add(new FieldEntry { Name = AL.Data.PhaseFieldRule.Named(pf.Name, true), Value = OperationDefaults.For(DefaultsKey, pf.Name), SourceFieldId = pf.Id, FieldGroup = "phaseExpense", Suggestions = _repo.GetFieldSuggestions(pf.Name, true) });
        }

        foreach (var pf in _repo.GetPhaseFields(isExpense: false))
        {
            Fields.Add(new FieldEntry { Name = AL.Data.PhaseFieldRule.Named(pf.Name, false), Value = OperationDefaults.For(DefaultsKey, pf.Name), SourceFieldId = pf.Id, FieldGroup = "phaseIncome", Suggestions = _repo.GetFieldSuggestions(pf.Name, false) });
        }

        // «РАБОТА ВЫПОЛНЕНА» — ПОСЛЕДНЕЙ СТРОКОЙ, за свойствами фаз: это число самой операции,
        // а не характеристика (ни группы, ни номера справочного поля у него нет, поэтому
        // в сбор значений фаз и операции оно не попадёт).
        //
        // У минус-плана строку показывает RefreshNegativePlanMode только при актуализации.
        Labour.AddTo(Fields, DefaultsKey, _repo);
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

    // ==================== Измерители: помощники окна ====================
    // Этап 3 «новых измерителей» (27.09.2026): окно ходит по перечню Measures.All, а не по тройке.

    /// <summary>Натуральные измерители (все, кроме номинала): их форматы переводятся друг в друга.</summary>
    private static readonly IReadOnlyList<Measure> NaturalMeasures = Measures.All.Where(m => !m.IsMoney).ToList();

    /// <summary>Показатель задан (у дробных — сверх ничтожной погрешности, как прежде у массы).</summary>
    private static bool NonZero(Amounts a, Measure m)
        => m.IsInteger ? a.Value(m) != 0m : Math.Abs(a.Value(m)) > 0.000000001m;

    /// <summary>Денежный ли объект: номинал задан (включая отрицательный план), натуральные показатели пусты.</summary>
    private static bool IsMoneyAmounts(Amounts a)
        => a.Value(Measures.Sum) != 0m && NaturalMeasures.All(m => m.IsPiece ? a.Value(m) <= 0m : !NonZero(a, m));

    /// <summary>
    /// ОПРЕДЕЛЯЮЩИЙ ФОРМАТ ОБЪЕКТА для правила «формат меняется только вместе с названием»: первый
    /// заданный СОХРАНЯЮЩИЙ показатель (масса, объём, длина, площадь), иначе деньги — null (о них
    /// своё правило), иначе количество. Порядок тот же, что был у тройки (масса → номинал → количество).
    /// </summary>
    private static Measure? FormatMeasureOf(Amounts a)
    {
        foreach (var m in Measures.Conserved)
        {
            if (NonZero(a, m))
            {
                return m;
            }
        }

        if (a.Value(Measures.Sum) != 0m)
        {
            return null;
        }

        return a.Value(Measures.Qty) != 0m ? Measures.Qty : null;
    }

    /// <summary>Показ величины в поле «Станет»: пусто/ноль — пусто (как прежние FmtInt/FmtDouble/FmtMoney).</summary>
    private static string Fmt(Measure m, decimal? v) => MergePartRowViewModel.Format(m, v);

    /// <summary>Слово для сообщения «уменьшить по …» (дательный падеж).</summary>
    private static string ByWord(Measure m) => m.Field switch
    {
        "Масса" => "массе",
        "Номинал" => "номиналу",
        "Объём" => "объёму",
        "Длина" => "длине",
        "Площадь" => "площади",
        _ => m.Field.ToLowerInvariant()
    };

    /// <summary>
    /// ФОРМАТ ЗАПИРАЕТ ЧИСЛА «СТАНЕТ» (решение пользователя, 11.09.2026): известный формат названия
    /// либо выбранный пользователем оставляет открытым своё поле, не известен — открыты все
    /// натуральные показатели. Денежный объект и плановое выбытие правятся по своим правилам и здесь
    /// не трогаются.
    /// </summary>
    private void ApplyMeasureLock(SplitPartRowViewModel row, bool srcIsMoney)
    {
        // У субъекта количественные показатели запрещены целиком. Проверяем имя внутри
        // общего обработчика, чтобы последующий пересчёт формата не открыл поле «Число».
        if (AL.Services.AbstractNames.IsSubject(row.NameField.Value))
        {
            foreach (var m in Measures.All)
            {
                row.FieldOf(m).IsReadOnly = true;
            }

            if (row.UnitNumberField is { } numberField)
            {
                numberField.IsReadOnly = true;
            }

            if (row.UnitField is { } unitField)
            {
                unitField.IsReadOnly = true;
            }

            return;
        }

        // «Переместить»: числа «Станет» заперты всегда – они следуют за взятым в «Было».
        if (_move)
        {
            foreach (var m in Measures.All)
            {
                row.FieldOf(m).IsReadOnly = true;
            }

            return;
        }

        if (_negativeSource || srcIsMoney || row.Traits is not { } traits)
        {
            return;
        }

        // Код измерителя выбранного формата, null — не известен. В НОВОМ ИНТЕРФЕЙСЕ ВЕЛИЧИН запирает только эталон
        // (известное название): выбранный у нового названия «Фт» единиц не притушивает – единица другого формата его и
        // меняет (FormatUnitLink, 06.10.2026); число одно и лежит в поле измерителя единицы.
        var measure = row.HasUnit && !traits.Format.IsReadOnly ? null : traits.Measure;
        _adjusting = true;
        try
        {
            foreach (var m in NaturalMeasures)
            {
                var field = row.FieldOf(m);
                field.IsReadOnly = measure is int code && code != m.Code;

                // Вписанное в запертое поле стираем: иначе оно ушло бы в запись вторым числом.
                if (field.IsReadOnly && field.Value.Length > 0)
                {
                    field.Value = string.Empty;
                    row.SetLast(m, string.Empty);
                }
            }
        }
        finally
        {
            _adjusting = false;
        }
    }

    private void OnAfterChanged(SplitPartRowViewModel row, Measure f, PropertyChangedEventArgs e)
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

    private void ValidateAndSet(SplitPartRowViewModel row, Measure f)
    {
        var parsed = ParseNumOrNull(GetVal(row, f));
        var label = f.Field;

        string? err = null;
        if (!parsed.HasValue)
        {
            err = NumericField.InvalidFormatMessage;
        }
        else if (_negativeSource)
        {
            // ПЛАНОВОЕ ВЫБЫТИЕ: величина ОТРИЦАТЕЛЬНА — знак и есть её смысл. Ноль и больше
            // отвергаем: выбытие на ноль — это не выбытие, а отмена, и делается она своим
            // путём («Отменить операцию»).
            if (parsed.Value >= 0)
            {
                err = OperationInputFeedback.Negative;
            }
            else if (f.IsInteger && Math.Abs(parsed.Value - Math.Round(parsed.Value)) > 1e-9)
            {
                err = NumericField.IntegerMessage;
            }
        }
        else if (parsed.Value < 0)
        {
            err = OperationInputFeedback.Positive;
        }
        else if (f.IsInteger && Math.Abs(parsed.Value - Math.Round(parsed.Value)) > 1e-9)
        {
            err = NumericField.IntegerMessage;
        }

        // Пустое/нулевое «Количество» разрешаем: 0 = «поле не задано». Это позволяет
        // переключить тип объекта (штучный → весовой): обнулить количество и задать массу.
        // Правило «ровно одно числовое поле > 0» проверяется при сохранении (ObjectNumericRule).

        if (err is not null)
        {
            ReportInvalidField(row, f, err);
            return;
        }

        _signFeedback.Reset(Field(row, f));

        _adjusting = true;
        try
        {
            SetVal(row, f, parsed!.Value);
            ShowWorkAfterAmount(row, f, parsed.Value);
        }
        finally
        {
            _adjusting = false;
        }
    }

    /// <summary>
    /// ИЗЛИШЕК УНОСИТ ДОЛЮ Труд (решение пользователя, 10.10.2026): величину в «Станет» уменьшили – показываем Труд остатка
    /// в той же доле (так считает запись, AutoRemoveExcess); увеличили – Труд прежнее (добавка приходит без труда). Только
    /// пока Труд не правили: правленое уходит в операцию само (см. TryCommit, сравнение с LastWork).
    /// </summary>
    private void ShowWorkAfterAmount(SplitPartRowViewModel row, Measure f, double value)
    {
        var index = AfterRows.IndexOf(row);
        if (index < 0 || index >= BeforeRows.Count || index >= _sourceWork.Count
            || !string.Equals(row.LaborText, row.LastWork, StringComparison.Ordinal))
        {
            return;
        }

        var before = BeforeRows[index];
        var taken = (double)(before.TakenOf(f) ?? before.Orig.Value(f));
        // ПЕРЕИМЕНОВАНИЕ – ПРЕВРАЩЕНИЕ, А НЕ УДАЛЕНИЕ ИЗЛИШКА (решение пользователя, 22.10.2026): два стула стали одним «Мебельным
        // набором» – оба вошли в него, Труд целиком.
        var share = taken > 0d && value < taken && !Renamed(index) ? value / taken : 1d;
        row.ShowLabor(ShownSourceLabor(_sourceWork[index].Times(TakenShare(before) * share)));
        row.LastWork = row.LaborText;
    }

    /// <summary>Название строки «Станет» отличается от исходного.</summary>
    private bool Renamed(int index)
        => index >= 0 && index < _sourceNames.Count && index < AfterRows.Count
           && !string.Equals((AfterRows[index].NameField.Value ?? string.Empty).Trim(), _sourceNames[index].Trim(),
               StringComparison.CurrentCultureIgnoreCase);

    /// <summary>Название сменили – Труд «Станет» пересчитывается: при переименовании уменьшенная величина Труд не делит.</summary>
    private void RefreshWorkOnRename(SplitPartRowViewModel row)
    {
        var index = AfterRows.IndexOf(row);
        if (index >= 0 && index < _sourceMeasure.Count && _sourceMeasure[index] is { } f
            && ParseNumOrNull(row.FieldOf(f).Value) is double value)
        {
            ShowWorkAfterAmount(row, f, value);
        }
    }

    /// <summary>
    /// Оставить ошибочное число для правки и отложенно указать на поле общим механизмом.
    /// </summary>
    private void ReportInvalidField(SplitPartRowViewModel row, Measure f, string message)
    {
        var field = Field(row, f);
        _signFeedback.RejectLater(_dialog, field, message);
    }

    /// <summary>
    /// Перенести взятые в «Было» числа в «Станет»: по умолчанию объект меняется на то же
    /// количество/массу/сумму, что и взято. Дальше пользователь правит «Станет» свободно.
    /// </summary>
    private void SyncAfterFromBefore(MergePartRowViewModel before)
    {
        if (_refreshingNegativeMode)
        {
            return;
        }
        var index = BeforeRows.IndexOf(before);
        if (index < 0 || index >= AfterRows.Count)
        {
            return;
        }

        var after = AfterRows[index];
        _adjusting = true;
        try
        {
            foreach (var m in Measures.All)
            {
                after.FieldOf(m).Value = before.FieldOf(m).Value;
                after.SetLast(m, after.FieldOf(m).Value);
            }

            // РАБОЧЕЕ ВРЕМЯ ДОЛЕЙ. Взяли часть объекта — вместе с ней уходит и часть труда,
            // пропорционально измерителю (то же правило, что в самой операции). Показываем
            // это сразу: иначе в «Стало» стояло бы время ЦЕЛОГО, и пользователь читал бы с
            // экрана неправду. Само деление всё равно считает операция — окно лишь
            // показывает; поэтому не тронутое пользователем поле в неё и не уходит
            // (см. TryCommit, сравнение с LastWork).
            if (index < _sourceWork.Count)
            {
                after.ShowLabor(ShownSourceLabor(_sourceWork[index].Times(TakenShare(before))));
                after.LastWork = after.LaborText;
            }

        }
        finally
        {
            _adjusting = false;
        }

        // Перенесённое из «Было» число могло лечь в поле, запертое форматом.
        ApplyMeasureLock(after, index < _sourceMoney.Count && _sourceMoney[index]);
        RefreshNegativePlanMode();
    }

    /// <summary>
    /// КАКАЯ ДОЛЯ ОБЪЕКТА ВЗЯТА в изменение — по тому показателю, которым объект учитывается
    /// (первый заданный в порядке перечня: количество → масса → номинал → …). Целое не задано —
    /// берётся всё (доля 1).
    /// </summary>
    private static double TakenShare(MergePartRowViewModel before)
    {
        foreach (var m in Measures.All)
        {
            var orig = before.Orig.Value(m);
            if (orig != 0m)
            {
                if (before.NegativeMode)
                {
                    return (double)(before.CancelMagnitude / Math.Abs(orig));
                }
                return (double)((before.TakenOf(m) ?? orig) / orig);
            }
        }

        return 1d;
    }

    /// <summary>
    /// Откат неверного ввода в «Было» и сообщение — на очереди диспетчера, чтобы не
    /// менять источник во время фиксации правки ячейки.
    /// </summary>
    private void ShowBeforeInvalid(MergePartRowViewModel before, FieldEntry field, Action revert, string message)
    {
        _signFeedback.RejectLater(_dialog, field, message);
    }

    // ==================== ОШИБКА → КУРСОР НА ОШИБОЧНОЕ ЗНАЧЕНИЕ ====================
    //
    // ОБЩЕЕ ПРАВИЛО (решение пользователя): после сообщения курсор стоит на неладном значении
    // (см. FieldFocus). У этого окна свой путь уже был: поле, помеченное FieldEntry.Invalid,
    // курсор находит сам (EditFlow.FocusInvalid в окне) — такие проверки не трогаем, лишь
    // показываем перед сообщением НУЖНУЮ ЗАПИСЬ: в форме видна одна, и поля прочих окну не
    // видны. Сообщения без пометки называют поле сами.

    /// <summary>Сообщение и просьба поставить курсор в поле. Всегда false — для «return Fail(…)».</summary>
    private bool Fail(string message, FieldEntry? field) => OperationInputFeedback.Fail(_dialog, message, field);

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

    /// <summary>Проверить значения ярлыка «Было» (для «ОК»).</summary>
    public bool ValidateBeforeInputs()
    {
        if (!_signFeedback.CanCommit(_dialog)) return false;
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

    /// <summary>Разобрать выбор контрагента одинаково для положительного и отрицательного плана.</summary>
    private bool TryReadCounterparty(FieldEntry field, int record, out int? id, out string? newName)
    {
        id = null;
        newName = null;
        if (field.IsReadOnly) return true;
        var name = ObjectCounterpartyField.ReadName(field.Value);
        if (name.Length == 0) { id = 0; return true; }
        if (_repo.FindId("Справочник субъектов", "Имя", name) is { } found)
        {
            id = Convert.ToInt32(found);
            return true;
        }
        if (_dialog.Confirm($"Контрагента «{name}» нет в «Свойствах субъектов». Добавить его туда?"))
        {
            newName = name; // Создаётся при записи, внутри той же транзакции.
            _subjectNames = null;
            return true;
        }
        field.Value = string.Empty;
        field.Invalid = true;
        ShowRecord(record, tab: 1);
        return false;
    }

    /// <summary>
    /// «Изменить» отрицательного планового объекта: старый выбывает «сейчас», регистрируется
    /// новый с новым названием (из «Стало») и новым сроком (<paramref name="newPlanDate"/> =
    /// время операции). Величина берётся из «Станет», измеритель остаётся прежним.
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
            isMoney: after is not null && ObjectNumericRule.IsMoneyRow(ValuesOf(after)));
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
            var text = Measures.All.Select(after.FieldOf).FirstOrDefault(f => !f.IsReadOnly)?.Value;

            if (ParseNumOrNull(text) is { } v && v < 0)
            {
                newMagnitude = Math.Abs((decimal)v);
            }
        }

        if (after is null || !TryReadCounterparty(after.CounterpartyField, 0, out var contra, out var newContra))
            return false;

        var comment = Get(FComment).Trim();
        var phaseValues = Collect("phaseIncome");
        var operationValues = Collect("operation");

        try
        {
            _repo.ModifyNegativePlan(_sourceIds[0], newName, newPlanDate,
                comment.Length == 0 ? null : comment, newMagnitude, phaseValues, operationValues, contra, newContra,
                CorrectionOperationId, CorrectionOperationId.HasValue ? _appState.CurrentSubjectId : null);
            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось записать изменения. {ex.Message}");
            return false;
        }
    }

    public bool TryCommit()
    {
        if (!_signFeedback.CanCommit(_dialog)) return false;
        if (!TextLengthRule.Validate(_dialog, Fields, BeforeRows.SelectMany(row => row.FormFields), AfterRows.SelectMany(row => row.FormFields))) return false;
        using var tool = Labour.UseTool();
        // «???» – сперва единица (окно «Единицы измерения»); выбрана – запись идёт дальше (15.10.2026), «Назад» – остаёмся в окне.
        foreach (var link in AfterRows.Select(r => _unitLinks.TryGetValue(r, out var l) ? l : null).OfType<FormatUnitLink>())
        {
            if (link.ResolveNewUnit(_repo, _shell, _dialog))
            {
                return false;
            }
        }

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

        if (CorrectionOperationId is int original && _originalInputs is { } initial
            && !Labour.ToolChanged && Labour.TryRead(out var work, out _) && initial.IsTextOnly(opTime, work, CorrectionInputs()))
        {
            return SaveTextCorrection(original);
        }

        if (!OperationTimeRule.ValidateRegistration(_repo, _sourceIds, regDate, _dialog, FieldNamed(FRegTime))) return false;

        if (regDate > now)
        {
            return Fail("Момент регистрации не может быть позже текущего момента.", FieldNamed(FRegTime));
        }

        // У субъектного объекта разрешён выбор более раннего момента, но операцию нельзя
        // датировать будущим временем. Проверяем при выполнении, чтобы поле оставалось доступным.
        if (_hasSubjectSource && opTime > now)
        {
            return Fail("Момент операции с объектом-субъектом не может быть позже текущего момента.",
                FieldNamed(FOpTime));
        }

        // Отрицательный (плановое выбытие) объект: особый поток — правка названия и/или срока
        // выбытия. Старый минус-объект выбывает «сейчас», регистрируется новый. Правило «а» и
        // «не раньше поступления» к нему не применяем (срок — любой, это спец-операция).
        // «Изменить» новой кнопки: один плановый с моментом не позже текущего – актуализация (27.10.2026).
        if (IsActualize)
        {
            if (!Labour.TryRead(out var actualWork, out var actualWorkError))
            {
                _dialog.ShowMessage(actualWorkError ?? "Ошибочное значение трудового времени.");
                return false;
            }

            var actualComment = Get(FComment).Trim();
            return TryCommitActualize(regDate, opTime, actualComment.Length == 0 ? null : actualComment, actualWork,
                Collect("phaseExpense"), Collect("phaseIncome"), Collect("operation")) == true;
        }

        if (_negativeSource)
        {
            return TryCommitNegative(opTime);
        }

        // «Переместить» – только текущим моментом и только туда, где объектов ещё нет.
        if (_move)
        {
            if (opTime > regDate)
            {
                return Fail("Переместить можно только текущим моментом: момент операции не может быть позже момента регистрации.",
                    FieldNamed(FOpTime));
            }

            var places = _repo.GetObjectPlaces(_sourceIds);
            var unchanged = true;
            for (var k = 0; k < AfterRows.Count && k < _sourceIds.Count; k++)
            {
                var shown = AfterRows[k].CatalogProps.FirstOrDefault(f => _catalog.IsPlaceField(f.Name))?.Value;
                var chosen = ObjectStorage.Norm(shown);
                if (ObjectStorage.Same(chosen, _repo.MainStorageName))
                {
                    chosen = string.Empty;
                }

                if (!places.TryGetValue(_sourceIds[k], out var current) || !ObjectStorage.Same(chosen, current))
                {
                    unchanged = false;
                }
            }

            if (unchanged)
            {
                ShowRecord(0, tab: 1);
                return Fail("Объекты уже находятся в этом месте хранения: укажите другое.",
                    AfterRows[0].CatalogProps.FirstOrDefault(f => _catalog.IsPlaceField(f.Name)));
            }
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
            return OperationInputFeedback.Fail(_dialog, workError ?? "Ошибочное значение трудового времени.", Labour.Field);
        }

        // Снять прежние пометки ошибок с полей «Стало» перед проверкой.
        foreach (var r in AfterRows)
        {
            foreach (var m in Measures.All)
            {
                r.FieldOf(m).Invalid = false;
            }

            r.NameField.Invalid = false;
            r.WorkField.Invalid = r.ConsumedField.Invalid = r.SpentField.Invalid = false;
        }

        // Названия валют — ОДНИМ запросом на всю проверку (соединение с базой дорогое).
        var currencyNames = _repo.GetCurrencyObjectNames();

        var items = new List<ModifyObjectInput>();
        for (var i = 0; i < AfterRows.Count; i++)
        {
            var row = AfterRows[i];

            // РАБОЧЕЕ ВРЕМЯ проверяется ОТДЕЛЬНО: оно не измеритель и в счёт «ровно одного
            // заполненного» не идёт (см. WorkTimeRule). Требование одно — число не более чем
            // с четырьмя знаками; Труд бывает и отрицательным (10.10.2026).
            // ПВ И ОВ (решение пользователя, 16.10.2026: Труд – расчётный) – каждое не отрицательно.
            var badLabor = !ShowWorkTime ? null
                : AL.Data.WorkTimeRule.Validate(row.ConsumedField.Value, suffix: $"(запись {i + 1})") is not null ? row.ConsumedField
                : AL.Data.WorkTimeRule.Validate(row.SpentField.Value, suffix: $"(запись {i + 1})") is not null ? row.SpentField
                : null;
            if (badLabor is not null
                && AL.Data.WorkTimeRule.Validate(badLabor.Value, suffix: $"(запись {i + 1})") is { } workErr)
            {
                badLabor.Invalid = true;
                ShowRecord(i, tab: 1);
                return Fail(workErr, badLabor);
            }


            // Правило типа (а/б/в): у изменённого объекта заполнено ровно одно числовое поле
            // (> 0). Натуральный не переводится в денежный и наоборот (редактируемость
            // полей это уже ограничивает); здесь — проверка при сохранении.
            var values = ValuesOf(row);
            var numErr = ObjectNumericRule.Validate(values, $"(запись {i + 1})");
            if (numErr is not null)
            {
                // Пометить числовые поля — общий механизм вернёт курсор на редактируемое из них.
                MarkNumbersInvalid(row);
                ShowRecord(i, tab: 1);
                var bad = ObjectNumericRule.BadMeasure(values);
                return Fail(numErr, bad is not null ? row.FieldOf(bad)
                    : Measures.All.Select(row.FieldOf).FirstOrDefault(f => !f.IsReadOnly));
            }

            // Пишем только «родное» поле (остальные пусты). Приоритет — порядок перечня
            // измерителей: количество → масса → номинал → объём → длина → площадь.
            var setMeasure = ObjectNumericRule.SetMeasure(values) ?? Measures.Qty;
            var parsedValue = ParseNum(row.FieldOf(setMeasure).Value);
            var amounts = Amounts.Single(setMeasure, (decimal)(setMeasure.IsInteger
                ? Math.Round(parsedValue, MidpointRounding.AwayFromZero)
                : parsedValue));

            // ДЕНЬГАМИ НЕ СТАНОВЯТСЯ И ДЕНЬГАМИ БЫТЬ НЕ ПЕРЕСТАЮТ. Натуральные объекты (штучный,
            // весовой, объёмный, протяжённый, плоский) переводятся друг в друга — это осмысленно:
            // одно и то же вещество можно считать штуками, а можно взвешивать. Денежный же объект —
            // не вещь: у него номинал, курс и цена, на которых держатся обмен и стоимость.
            // Превращение вещи в деньги (и обратно) смысла не имеет, а исключений порождает много,
            // поэтому запрещено.
            //
            // В окне недоступное поле это уже не даёт заполнить (у неденежного заперт «Номинал»,
            // у денежного — натуральные показатели), но запертое поле — удобство, а правило —
            // здесь: проверка на записи не зависит от того, каким путём значение попало в окно.
            var willBeMoney = amounts.Value(Measures.Sum) > 0m;
            if (i < _sourceMoney.Count && willBeMoney != _sourceMoney[i])
            {
                MarkNumbersInvalid(row);
                ShowRecord(i, tab: 1);
                _dialog.ShowMessage(willBeMoney
                    ? "Неденежный объект нельзя сделать денежным: заполните одно из полей – "
                      + $"{NaturalFieldList()} (запись {i + 1})."
                    : "Денежный объект нельзя сделать неденежным: заполните «Номинал» "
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
            if (i < _sourceMeasure.Count && _sourceMeasure[i] is { } sourceMeasure)
            {
                var newMeasure = FormatMeasureOf(amounts);

                // СМЕНА ФОРМАТА – ТОЛЬКО МЕЖДУ ИЗМЕРИТЕЛЯМИ С ПРЯМОЙ ПАРОЙ КОЭФФИЦИЕНТА (решение пользователя,
                // 01.10.2026): объём, длина и площадь между собой не переводятся, и новое название тут
                // не поможет. Собственный измеритель исходного – по эталону названия («Фт»).
                var ownMeasure = i < _sourceNames.Count
                    ? Measures.ByCodeOrNull(_repo.MeasureOfObjectName(_sourceNames[i])) ?? sourceMeasure
                    : sourceMeasure;
                if (newMeasure is not null && newMeasure != sourceMeasure && !MeasureConversion.Changes(ownMeasure, newMeasure))
                {
                    row.FieldOf(newMeasure).Invalid = true;
                    ShowRecord(i, tab: 1);
                    _dialog.ShowMessage(MeasureConversion.FormatMessage(_sourceNames[i], ownMeasure, newMeasure)
                        + (AfterRows.Count > 1 ? $" (Запись {i + 1}.)" : string.Empty));
                    return false;
                }

                if (newMeasure is not null && newMeasure != sourceMeasure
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
                currencyNames, name, isMoney: willBeMoney, $"(запись {i + 1})");
            if (curErr is not null)
            {
                row.NameField.Invalid = true;
                ShowRecord(i, tab: 1);
                _dialog.ShowMessage(curErr);
                return false;
            }

            // Взятая часть: не тронули числа в «Было» — объект берётся целиком.
            var before = i < BeforeRows.Count ? BeforeRows[i] : null;

            // СОСТАВНОЙ НЕ УМЕНЬШАЕТСЯ ПО МАССЕ, НОМИНАЛУ И ПРОЧИМ НЕШТУЧНЫМ ПОКАЗАТЕЛЯМ (решение
            // пользователя, 11.09.2026): излишек «Изменить» удаляет изъятием части, а часть массы или
            // номинала у составного объекта — разрезание. Уменьшить по количеству (целыми штуками) можно.
            if (before is { Composite: true } && !_negativeSource)
            {
                var cut = Measures.All.FirstOrDefault(m => !m.IsPiece
                    && amounts.Value(m) > 0m && before.TakenOf(m) is { } was
                    && m.Round(amounts.Value(m)) < was);
                if (cut is not null)
                {
                    row.FieldOf(cut).Invalid = true;
                    ShowRecord(i, tab: 1);
                    _dialog.ShowMessage($"Составной объект «{before.Name}» нельзя уменьшить по "
                        + ByWord(cut)
                        + ": излишек пришлось бы от него отрезать. Уменьшить его можно только по количеству"
                        + (AfterRows.Count > 1 ? $" (запись {i + 1})." : "."));
                    return false;
                }
            }

            // «ИЗМЕНИТЬ» УСТРОЙСТВО НЕ ПОНИЖАЕТ (решение пользователя, 11.09.2026): составной не
            // становится элементарным, сложный простым — для этого объект расплавляют. Словарь такого
            // выбора не даёт; остаётся существующее название, которое значится ниже исходного.
            var traitValues = row.Traits?.Values ?? default;
            var lowersComposite = before is { Composite: true } && traitValues.Structure == 1 && !IsMelt;   // плавка понижает законно
            var lowersComplex = before is { Complex: true } && traitValues.Matter == 1;
            if (lowersComposite || lowersComplex)
            {
                row.NameField.Invalid = true;
                ShowRecord(i, tab: 1);
                _dialog.ShowMessage($"Объект «{name}» значится в «Свойствах объектов» "
                    + (lowersComposite ? "элементарным, а изменяемый объект – составной" : "простым, а изменяемый объект – сложный")
                    + ". «Изменить» не делает "
                    + (lowersComposite ? "составной объект элементарным" : "сложный объект простым")
                    + " – для этого объект нужно расплавить.");
                return false;
            }

            // КОНТРАГЕНТ. Поле закрыто (фактический объект) — не трогаем вовсе (null).
            // Открыто и стёрто — очищаем (0). Открыто и вписано — разбираем имя в субъекта;
            // незнакомое имя отвергаем, а не заводим молча нового субъекта.
            if (!TryReadCounterparty(row.CounterpartyField, i, out var contra, out var newContra))
                return false;

            // Взятая часть — по всем измерителям (этап 3, 27.09.2026); прежняя тройка — для
            // старых читателей записи.
            var taken = before?.Taken ?? default;
            items.Add(new ModifyObjectInput(
                _sourceIds[i], amounts.Qty ?? 0, amounts.Mass ?? 0d, amounts.Sum ?? 0m, name,
                WholeObject: before?.IsWhole ?? true,
                TakenQty: taken.Qty,
                TakenMass: taken.Mass,
                TakenSum: taken.Sum,
                Values: amounts,
                TakenValues: taken,
                Counterparty: contra,
                NewCounterpartyName: newContra,
                // null — «не трогать»: при выключенном показе окно рабочего времени не
                // спрашивало, и стирать вложенный труд ему не за что.
                // ТОЛЬКО ЕСЛИ ПОЛЬЗОВАТЕЛЬ ЕГО ПРАВИЛ. Не тронул — посылаем null («не
                // трогать»), и операция переносит труд сама: при взятии части она делит его
                // пропорционально, и её счёт точнее показанного в окне (там округление для
                // глаза). Пошли бы мы своим числом всегда — доля досталась бы И остатку, И
                // изменённой части, то есть труд удвоился бы.
                Labor: ShowWorkTime && !string.Equals(row.LaborText, row.LastWork, StringComparison.Ordinal) ? row.CurrentLabor : null,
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
        // Взятие части задаёт объём изменения, но само по себе изменением не является:
        // «Станет» сравнивается с уже взятой частью в «Было».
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
        var changed = copyToPlannedWorld || reserveFreed || IsMelt;
        var placeOnly = false;
        for (var i = 0; i < AfterRows.Count && i < BeforeRows.Count && !changed; i++)
        {
            var a = AfterRows[i];
            var b = BeforeRows[i];
            if (!string.Equals((a.NameField.Value ?? string.Empty).Trim(),
                    (b.NameField.Value ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase)
                || Measures.All.Any(m => ParseNum(a.FieldOf(m).Value) != ParseNum(b.FieldOf(m).Value))
                // РАБОЧЕЕ ВРЕМЯ — тоже свойство объекта: изменили один только вложенный труд,
                // и операция состоялась. Без этой строки «Изменить» отвечало бы «изменять
                // нечего» на единственную осмысленную правку.
                || (ShowWorkTime && (ParseNum(a.ConsumedField.Value) != ParseNum(b.ConsumedField.Value)
                                     || ParseNum(a.SpentField.Value) != ParseNum(b.SpentField.Value)))
                // СВЯЗЬ С СУБЪЕКТОМ – тоже свойство объекта (решение пользователя, 10.10.2026: «в Изменить можно установить связь
                // с другим субъектом»): сменили одну её – операция состоялась.
                || LinkChanged(a.CatalogProps, b.CatalogProps))
            {
                changed = true;
                break;
            }
        }

        // «ВЫПОЛНИТЬ РАБОТУ» новой кнопки (27.10.2026): ничего не изменено, вписана работа – только акт «Начислить труд».
        // Работа с частью остаётся изменением взятой части. CommitWork работает с целыми объектами.
        var workOnly = !changed && addedWork > 0d && BeforeRows.All(r => r.IsWhole);
        if (Unified && workOnly)
        {
            try
            {
                return CommitWork(addedWork, regDate, opTime, commentOrNull, expensePhaseValues, incomePhaseValues, operationValues);
            }
            catch (Exception ex)
            {
                _dialog.ShowError($"Не удалось выполнить работу. {ex.Message}");
                return false;
            }
        }

        changed |= addedWork > 0d;
        if (!changed)
        {
            _dialog.ShowMessage("Свойства объекта не изменены: изменять нечего.");
            return false;
        }

        // «ПЕРЕМЕСТИТЬ» новой кнопки (27.10.2026): изменено только место хранения – действие «Переместить».
        placeOnly = Unified && !IsMelt && !copyToPlannedWorld && !reserveFreed && BeforeRows.All(r => r.IsWhole) && PlaceOnlyChanged();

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
            // его на входе было бы навязчиво. Перед записью предупреждаем и при снятии резерва.
            // Резервирование выключено – не спрашиваем (решение пользователя, 17.09.2026).
            if (CurrentObjectsViewModel.ReserveEnabled
                && AfterRows.Any(r => r.ReserveField is { TraitChoices: not null })
                && !_dialog.Confirm(CurrentObjectsViewModel.ReserveWarningText(_repo, _repo.GetObjectsInfo(_ids))))
            {
                return false;
            }

            // СМЕНА ФОРМАТА – ВЕЛИЧИНА ПО КОЭФФИЦИЕНТУ (решения пользователя, 12.10.2026): поправлена – отказ либо вопрос.
            if (!CheckFactorProposals(items, ResultIsPlanned(regDate, opTime)))
            {
                return false;
            }

            // НОВЫЕ КОЭФФИЦИЕНТЫ ПЕРЕВОДА — БЕЗ ВОПРОСА (решение пользователя, 19.09.2026; прежде
            // спрашивали): пишутся после записи операции, если включено «Высчитывать коэффициенты
            // перевода автоматически».
            var factors = UserSettings.Current.AutoFactors
                ? NewFormatFactors(items, ResultIsPlanned(regDate, opTime)).ToList()
                : new List<(string Source, string Target, Factor Factor, double SourceValue, double TargetValue)>();

            // ПЕРЕИМЕНОВАНИЕ В ТОМ ЖЕ ФОРМАТЕ (22.10.2026): «К↔К» штучного и копия коэффициентов названия; изменившаяся пара – по вопросу.
            var renamed = UserSettings.Current.AutoFactors
                ? RenameFactors(items, ResultIsPlanned(regDate, opTime))
                : (Pairs: new List<(string Source, string Target, double Value)>(),
                    Copies: new List<(string Target, Factor Factor, double Value)>(), Rewrites: new List<string>());
            if (renamed.Rewrites.Count > 0 && !_dialog.Confirm(MergeOperationViewModel.PairRewriteQuestion(renamed.Rewrites)))
            {
                return false;
            }

            foreach (var p in renamed.Pairs)
            {
                _repo.StagePairFactor(null, p.Source, p.Target, Factors.QtyQty, p.Value);
            }

            foreach (var c in renamed.Copies)
            {
                _repo.StageNameFactor(c.Target, c.Factor, c.Value);
            }

            // Коэффициенты – в транзакции операции (решение пользователя, 08.10.2026: всё действие – одной транзакцией; строки
            // архива – со ссылкой на её блок). Одно поле пары, значение – от собственного измерителя названия: у «К↔М» штучному –
            // масса штуки, весовому – штук на единицу массы; так же у прочих пар.
            foreach (var f in factors)
            {
                // С количеством – одна пара «прежнее → новое» (13.10.2026); прочие – обоим названиям, как прежде.
                if (f.Factor.IsPair)
                {
                    _repo.StagePairFactor(null, f.Source, f.Target, f.Factor, f.SourceValue);
                }
                else
                {
                    _repo.StageNameFactor(f.Source, f.Factor, f.SourceValue);
                    _repo.StageNameFactor(f.Target, f.Factor, f.TargetValue);
                }
            }

            // «Переместить»: места выбраны строками «Станет» (отложены по названию в EnsureRecord).
            if (IsMelt)
            {
                return CommitMelt(items[0], regDate, opTime, commentOrNull, addedWork, expensePhaseValues, incomePhaseValues,
                    operationValues, createdNames);
            }

            var blockId = _move || placeOnly
                ? _repo.MoveObjects(items, null, regDate, opTime, commentOrNull,
                    expensePhaseValues, incomePhaseValues, operationValues, addedWork,
                    CorrectionOperationId, CorrectionOperationId.HasValue ? _appState.CurrentSubjectId : null)
                : _repo.ModifyObjects(items, regDate, opTime, commentOrNull,
                    expensePhaseValues, incomePhaseValues, operationValues, createdNames, addedWork,
                    CorrectionOperationId, CorrectionOperationId.HasValue ? _appState.CurrentSubjectId : null);

            // КАРТИНКА ИСХОДНОГО – НОВОМУ НАЗВАНИЮ БЕЗ СВОЕЙ (решение пользователя, 11.10.2026; у прежнего названия она та же –
            // картинка принадлежит названию).
            for (var k = 0; k < AfterRows.Count && k < _sourceNames.Count; k++)
            {
                ObjectPictures.CopyIfMissing(_sourceNames[k], AfterRows[k].NameField.Value);
            }

            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось записать изменения. {ex.Message}");
            return false;
        }
        finally
        {
            // Отложенное (названия, Рв на полученное) – только этой попытке записи (решение пользователя, 08.10.2026: всё действие – одной транзакцией).
            _repo.DiscardStaged();
        }
    }

    /// <summary>
    /// КОЭФФИЦИЕНТЫ ИЗ СМЕНЫ ФОРМАТА (тесты пользователя № 11–12, 13.09.2026) – ДЛЯ ЛЮБОЙ ПАРЫ (этап 4,
    /// решение пользователя, 01.10.2026): прежнему названию (собственный Y, величина y) – «Y↔X» = x ÷ y,
    /// новому (собственный X) – y ÷ x. Ниже – прежнее описание пары «К↔М». Штучный переведён в
    /// весовой либо весовой в штучный: масса при изменении сохраняется, значит известны и штуки,
    /// и масса одного и того же — вес штуки («К↔М» штучного названия) = масса / штуки, штук на
    /// единицу массы («К↔М» весового) = штуки / масса. Штуки и масса исходного — ВЗЯТЫЕ в «Было».
    /// Не определяются: у планового результата (масса — замысел, а не взвешивание) и когда оба
    /// коэффициента в справочнике уже такие же (как в «Собрать»: не изменилось — не спрашиваем).
    /// </summary>
    private List<(string Source, string Target, Factor Factor, double SourceValue, double TargetValue)> NewFormatFactors(
        IReadOnlyList<ModifyObjectInput> items, bool planned)
    {
        var result = new List<(string, string, Factor, double, double)>();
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

            // Формат результата — определяющий измеритель (как _sourceMeasure). Пара — любая из семи
            // (этап 4, вторая волна): прежний формат Y с величиной y, новый X с величиной x.
            var newMeasure = FormatMeasureOf(item.Amounts);
            if (_sourceMeasure[i] is not { } oldMeasure || newMeasure is null || oldMeasure == newMeasure
                || Factors.Kind(oldMeasure, newMeasure) is not { } pair)
            {
                continue;
            }

            // Прежняя величина — ВЗЯТАЯ в «Было», новая — вписанная в «Станет».
            var y = (double)before.Taken.Value(oldMeasure);
            var x = (double)item.Amounts.Value(newMeasure);
            if (y <= 0d || x <= 0d || source.Length == 0 || target.Length == 0)
            {
                continue;
            }

            // Значение — от собственного измерителя названия: прежнему — x на единицу y, новому — наоборот.
            var sourceValue = x / y;
            var targetValue = y / x;
            if (pair.IsPair
                    ? Same(_repo.PairFactor(source, target, pair), sourceValue)
                    : Same(_repo.FactorsOfName(source)?[pair], sourceValue) && Same(_repo.FactorsOfName(target)?[pair], targetValue))
            {
                continue;
            }

            result.Add((source, target, pair, sourceValue, targetValue));
        }

        return result;
    }

    /// <summary>
    /// КОЭФФИЦИЕНТЫ ПЕРЕИМЕНОВАНИЯ В ТОМ ЖЕ ФОРМАТЕ (решения пользователя, 22.10.2026): а) штучный – пара «К↔К» «прежнее → новое» =
    /// новое количество ÷ взятое (два стула – один «Мебельный набор»: 0,5; простое переименование – 1; один стул – две «Скамьи»: 2 –
    /// переименование всегда превращение, без «Добавить»); б) коэффициенты НАЗВАНИЯ исходного («М↔П», «М↔О», «М↔Д» –
    /// вещество то же) копируются новому, если у него своего значения нет (своё остаётся молча). Пары исходного не копируются: они
    /// описывают конкретное превращение («Мука → Пирожок» неверно для «Теста»). Изменившаяся пара «К↔К» – в Rewrites (вопрос).
    /// </summary>
    private (List<(string Source, string Target, double Value)> Pairs, List<(string Target, Factor Factor, double Value)> Copies,
        List<string> Rewrites) RenameFactors(IReadOnlyList<ModifyObjectInput> items, bool planned)
    {
        var pairs = new List<(string, string, double)>();
        var copies = new List<(string, Factor, double)>();
        var rewrites = new List<string>();
        if (planned)
        {
            return (pairs, copies, rewrites);
        }

        for (var i = 0; i < items.Count && i < _sourceMeasure.Count && i < BeforeRows.Count && i < _sourceNames.Count; i++)
        {
            var item = items[i];
            var source = _sourceNames[i].Trim();
            var target = (item.Name ?? string.Empty).Trim();
            if (source.Length == 0 || target.Length == 0 || string.Equals(source, target, StringComparison.CurrentCultureIgnoreCase)
                || _sourceMeasure[i] is not { } measure || FormatMeasureOf(item.Amounts) != measure)
            {
                continue;
            }

            if (measure.IsPiece)
            {
                var y = (double)BeforeRows[i].Taken.Value(measure);
                var x = (double)item.Amounts.Value(measure);
                if (y > 0d && x > 0d)
                {
                    var value = x / y;
                    var old = _repo.PairFactor(source, target, Factors.QtyQty);
                    if (old is double o && Math.Abs(o - value) <= 1e-9 * Math.Max(1d, value))
                    {
                        continue;
                    }

                    if (old is double known)
                    {
                        rewrites.Add(MergeOperationViewModel.PairRewriteLine(Factors.QtyQty, source, target, known, value));
                    }

                    pairs.Add((source, target, value));
                }

                continue;
            }

            var from = _repo.FactorsOfName(source);
            var to = _repo.FactorsOfName(target);
            foreach (var f in Factors.All.Where(f => !f.IsPair))
            {
                if (from?[f] is double v && to?[f] is null && !copies.Any(c => c.Item1 == target && c.Item2 == f))
                {
                    copies.Add((target, f, v));
                }
            }
        }

        return (pairs, copies, rewrites);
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

    private static FieldEntry Field(SplitPartRowViewModel p, Measure f) => p.FieldOf(f);

    private static string GetVal(SplitPartRowViewModel p, Measure f) => Field(p, f).Value;

    private static string GetLast(SplitPartRowViewModel p, Measure f) => p.LastOf(f);

    private static void SetVal(SplitPartRowViewModel p, Measure f, double v)
    {
        var text = Fmt(f, f.IsInteger
            ? Math.Round((decimal)v, 0, MidpointRounding.AwayFromZero)
            : (decimal)v);

        Field(p, f).Value = text;
        p.SetLast(f, text);
    }

    /// <summary>Значения числовых полей строки «Станет» в порядке перечня измерителей.</summary>
    private static string?[] ValuesOf(SplitPartRowViewModel row)
        => Measures.All.Select(m => (string?)row.FieldOf(m).Value).ToArray();

    /// <summary>Пометить все числовые поля строки ошибочными — курсор встанет на правимое из них.</summary>
    private static void MarkNumbersInvalid(SplitPartRowViewModel row)
    {
        foreach (var m in Measures.All)
        {
            row.FieldOf(m).Invalid = true;
        }
    }

    /// <summary>Натуральные поля в «ёлочках» для сообщения: «Количество», «Масса», … .</summary>
    private static string NaturalFieldList()
        => string.Join(", ", NaturalMeasures.Select(m => $"«{m.Field}»"));

    /// <summary>Неразрывный пробел – разделитель тысяч в показанных числах (номинал, «Рв»): разбор его убирает.</summary>
    private const string NoBreakSpace = " ";

    /// <summary>Связь с субъектом (поля-ссылки, 10.10.2026) или место хранения (12.10.2026) в «Станет» другие, чем у объекта в «Было».</summary>
    private bool LinkChanged(IReadOnlyList<FieldEntry> after, IReadOnlyList<FieldEntry> before)
        => after.Where(f => _catalog.IsLinkField(f.Name) || _catalog.IsPlaceField(f.Name)).Any(f => !string.Equals(
            TextNorm.Normalize(f.Value),
            TextNorm.Normalize(before.FirstOrDefault(x => string.Equals(x.Name, f.Name, StringComparison.OrdinalIgnoreCase))?.Value),
            StringComparison.CurrentCultureIgnoreCase));

    private static double ParseNum(string? s)
    {
        if (string.IsNullOrWhiteSpace(s))
        {
            return 0;
        }

        s = s.Trim().Replace(" ", string.Empty).Replace(NoBreakSpace, string.Empty).Replace(',', '.');
        return double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }

    private static double? ParseNumOrNull(string? s)
    {
        if (string.IsNullOrWhiteSpace(s))
        {
            return 0;
        }

        s = s.Trim().Replace(" ", string.Empty).Replace(NoBreakSpace, string.Empty).Replace(',', '.');
        return double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : (double?)null;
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
