using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// Встроенное окно «Расплавить объект» (и «Сплавить объект» — единицы одной кучи) с ярлыками
/// «Было»/«Стало». «Было» — исходный объект целиком (просмотр). «Стало» — один элементарный
/// объект (сплав).
///
/// ЧТО В «СТАНЕТ» ПРАВИТСЯ: НАЗВАНИЕ — всегда; ВЕЛИЧИНА — только когда её надо СПРОСИТЬ (результат
/// в сохраняющем измерителе, а у исходного такого нет, см. <c>NeedsConserved</c>); номинал не правится
/// никогда — его определяет сама операция. Разметка общая с «Изменить»/«Разобрать»
/// (<c>ModifyOperationView</c>).
/// </summary>
public sealed partial class RemeltOperationViewModel : ObservableObject, IBeforeAfterOperation, IWorkTimeAware
{
    private readonly OperationInputFeedback _inputFeedback = new();
    public const string DateFormat = "dd-MM-yyyy HH:mm";
    public const string FRegTime = "Момент регистрации";
    public const string FOpTime = "Момент операции";
    public const string FComment = "Комментарий";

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
    private readonly int _sourceId;

    private AL.Data.Labor? _sourceLabor;

    /// <summary>Накопители Труда исходного (Пв, Ов; 16.10.2026).</summary>
    private AL.Data.Labor SourceLabor => _sourceLabor ??= _repo.GetLabors(new[] { _sourceId }).GetValueOrDefault(_sourceId);

    /// <summary>
    /// ОТЛОЖЕН ЛИ ИСХОДНЫЙ ОБЪЕКТ под основание — для значка «Рз» (решение пользователя,
    /// 12.09.2026, см. ObjectReserve). Читается ОДИН раз: источник в этом окне один.
    /// </summary>
    private bool SourceReserved => _sourceReserved ??=
        _repo.GetObjectsInfo(new[] { _sourceId }).FirstOrDefault()?.Reserved ?? false;

    private bool? _sourceReserved;
    private readonly ObjectCatalogFields _catalog;


    private SplitSource _source = null!;
    private DateTime? _latestArrival;
    private bool _sourcePlanned;

    /// <summary>
    /// false — «Расплавить» (составной → сложный элементарный).
    /// true — «Сплавить» одного объекта количеством больше 1: единицы сплавляются в один
    /// элементарный, «Сложный» сохраняется (простой остаётся простым), название обязано
    /// отличаться. В обоих случаях результат ВЕСОВОЙ: количество 0, числом служит масса.
    /// </summary>
    private readonly bool _meltUnits;

    public RemeltOperationViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, int sourceId, bool meltUnits = false)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
        _sourceId = sourceId;
        _meltUnits = meltUnits;
        _catalog = new ObjectCatalogFields(repo, dialog);

    }

    public IShellHost Shell => _shell;

    /// <summary>
    /// ПОЛЕ «РАБОТА ВЫПОЛНЕНА» (последняя строка нижней таблицы): время, потраченное на само
    /// расплавление (сплавление единиц). Объект здесь один и на входе, и на выходе — вся
    /// прибавка идёт результату.
    /// </summary>
    public LabourField Labour { get; } = new();

    public string CommitText => CorrectionOperationId.HasValue ? "Исправить" : _meltUnits ? "Сплавить" : "Расплавить";

    public IReadOnlyList<string> CatalogPropertyColumns => _catalog.PropertyColumns();

    public string HeaderText => CorrectionOperationId.HasValue ? "2. Исправить" : "2. " + (_meltUnits ? "Сплавить объект" : "Расплавить объект");

    /// <summary>Глава помощи: сплавление → «Сплавить/Смешать», расплавление → «Расплавить».</summary>
    public string HelpTopic => _meltUnits ? "Сплавить/Смешать" : "Расплавить";

    /// <summary>Открытый ярлык: 0 — «Было», 1 — «Стало». Открывается на «Стало» — там правят.</summary>
    [ObservableProperty]
    private int _activeTab = 1;

    public ObservableCollection<SplitPartRowViewModel> BeforeRows { get; } = new();

    public ObservableCollection<SplitPartRowViewModel> AfterRows { get; } = new();

    /// <summary>Показываемые измерители окна: О, Д, П – по правилу показа (см. ShownMeasures); строки обеих сторон подключены.</summary>
    public ShownMeasures Shown => _shown ??= new ShownMeasures().Track(BeforeRows).Track(AfterRows);

    private ShownMeasures? _shown;

    /// <summary>
    /// НАБЛЮДАЕМЫЙ СПИСОК, А НЕ ОБЫЧНЫЙ: строка «Работа выполнена» появляется и исчезает,
    /// пока окно открыто (галочка показа рабочего времени, Shift+Ctrl+W). С обычным списком
    /// таблица о добавлении не узнавала.
    /// </summary>
    public ObservableCollection<FieldEntry> Fields { get; } = new();

    // ==================== Режим просмотра и текущая строка ====================

    /// <summary>
    /// РЕЖИМ ПРОСМОТРА ЗДЕСЬ НИ НА ЧТО НЕ ВЛИЯЕТ и не запоминается: обе стороны показывают
    /// ФОРМУ всегда (см. ниже) — объект один и там, и там. Свойство оставлено лишь потому,
    /// что разметка у этого окна общая с «Изменить», а в ней есть переключатель; на обоих
    /// ярлыках он скрыт вместе с панелью навигации.
    /// </summary>
    [ObservableProperty]
    private bool _rowsIsFormMode;

    // ==================== Обе стороны: ПО ОДНОМУ объекту ====================

    /// <summary>
    /// «РАСПЛАВИТЬ» РАБОТАЕТ С ОДНИМ ОБЪЕКТОМ и даёт один. По стандарту Системы это значит
    /// ФОРМУ на обоих ярлыках: таблица из одной строки ничего не показывает сверх формы, а
    /// переключатель и навигация предлагают то, чего нет, — вторую запись.
    /// </summary>
    public bool BeforeShowsTable => false;

    public bool BeforeShowsForm => true;

    public bool BeforeHasNav => false;

    public bool AfterShowsTable => false;

    public bool AfterShowsForm => true;

    public bool AfterHasNav => false;



    [ObservableProperty]
    private SplitPartRowViewModel? _beforeCurrent;

    [ObservableProperty]
    private SplitPartRowViewModel? _afterCurrent;

    public string RowPosition => AfterRows.Count == 0 ? "0 / 0" : $"1 / {AfterRows.Count}";

    // Строк по одной с каждой стороны — навигация тривиальна, но окну нужны команды.
    //
    // КНОПКИ ВСЕГДА ПРИТУШЕНЫ: листать нечего, объект один. Правило Системы — кнопка, которой
    // нечего делать, притухает, а не отвечает молчанием на нажатие.
    private static bool CanNavigate() => false;

    [RelayCommand(CanExecute = nameof(CanNavigate))] private void FirstRow() => Show();
    [RelayCommand(CanExecute = nameof(CanNavigate))] private void PrevRow() => Show();
    [RelayCommand(CanExecute = nameof(CanNavigate))] private void NextRow() => Show();
    [RelayCommand(CanExecute = nameof(CanNavigate))] private void LastRow() => Show();

    private void Show()
    {
        BeforeCurrent = BeforeRows.Count > 0 ? BeforeRows[0] : null;
        AfterCurrent = AfterRows.Count > 0 ? AfterRows[0] : null;
        OnPropertyChanged(nameof(RowPosition));
    }

    // ==================== Загрузка ====================

    public bool Load()
    {
        try
        {
            _source = _repo.GetSplitSource(_sourceId)!;
            _sourcePlanned = _source?.Planned ?? false;
            _latestArrival = _repo.GetLatestArrival(new[] { _sourceId });
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось считать информацию об объекте. {ex.Message}");
            return false;
        }

        if (_source is null)
        {
            _dialog.ShowMessage("Объект не найден.");
            return false;
        }

        if (!_source.Available && CorrectionOperationId is null)
        {
            _dialog.ShowMessage("Объект выбыл: операция с ним невозможна.");
            return false;
        }

        if (_meltUnits)
        {
            if ((_source.Quantity ?? 0) <= 1)
            {
                _dialog.ShowMessage(
                    "Сплавить объект одного названия возможно, только если его количество "
                        + "больше 1. Или выберите не менее двух объектов.");
                return false;
            }
        }
        else if (!_source.Composite)
        {
            _dialog.ShowMessage(
                "Объект элементарный – расплавлять нечего. У элементарных объектов "
                    + "отсутствует вложенность. Вы можете использовать операцию «Изменить».");
            return false;
        }

        BeforeRows.Clear();
        AfterRows.Clear();
        Shown.Update(new[] { _source.Amounts });   // О, Д, П – по правилу показа (MeasureDisplay)

        // «Было»: исходный объект целиком, только просмотр.
        var before = new SplitPartRowViewModel(_source.Name, editable: false,
            editableMeasures: Measures.All, withFlags: true,
            // «Рв» — СТРОКОЙ ФОРМЫ. Здесь показывается только форма (объект один), и без этого
            // рабочее время не показалось бы нигде: столбца таблицы у этого окна больше нет.
            withWork: AL.Services.UserSettings.Current.ShowWorkTime, currencyNames: CurrencyNames, repository: _repo, withPlanned: true);
        before.SetFlags(_source.Composite, _source.Complex);
        before.CounterpartyField.Value = ObjectCounterpartyField.Read(_repo, _sourceId).Value;
        // «Пл» — разряд объекта: тот же расчёт, что во всех списках Системы.
        before.PlannedStatus = ComplectRow.PlannedCode(_source.Planned, _source.Obligation, _source.Deadline ?? DateTime.MaxValue);
        // «Рз» — резервирование (решение пользователя, 12.09.2026).
        before.Reserved = SourceReserved;
        // Рабочее время исходного объекта — для столбца «Рв» (только просмотр).
        before.ShowLabor(SourceLabor);   // Пв и Ов вместо Труда (16.10.2026)
        // Числа исходного — по всем измерителям (этап 3, 27.09.2026): и объём, длина, площадь.
        foreach (var m in Measures.All)
        {
            before.FieldOf(m).Value = FmtAmount(m, _source.Amounts[m]);
        }

        before.SetCatalogProps(_catalog.BuildReadOnlyFields(_source.Name, _source.ObjectId));
        BeforeRows.Add(before);

        // «Стало»: один элементарный (Составной=нет). «Расплавить» — Сложный=да; «Сплавить»-
        // единицы — Сложный как у исходного.
        //
        // КОЛИЧЕСТВА У РЕЗУЛЬТАТА НЕТ ВОВСЕ: плавление даёт вещество, а вещество меряется
        // массой — в базу пишется количество 0 (см. RemeltObject и MeltUnits). Окно же
        // копировало количество исходного — поле нередактируемое, убрать его пользователь не
        // мог, и объект обещал в «Станет» число, которого в базе не будет. Показываем то,
        // что запишется: пусто.
        // НАЗВАНИЕ ПО УМОЛЧАНИЮ – «… расплавленный» (решение пользователя, 25.09.2026); занятое объектом
        // с другими свойствами – с цифрой (DefaultObjectName). Результат элементарный; сложный при
        // расплавлении, при сплавлении единиц – как исходный; измеритель выбирает пользователь.
        _defaultName = AL.Services.DefaultObjectName.Free(_repo, AL.Services.DefaultObjectName.Melted(_source.Name),
            format: null, structure: 1, matter: _meltUnits ? (_source.Complex ? 2 : 1) : 2);
        AfterRows.Add(MakeAfter(_defaultName, _source.Amounts));

        // Правка вписанного времени тут же меняет «Рв» на «Станет».
        Labour.Changed -= RefreshAfterWork;
        Labour.Changed += RefreshAfterWork;

        BuildCharacteristics();
        Show();
        // ВВОД НАЧИНАЕТСЯ С «БЫЛО», ЕСЛИ ТАМ ЕСТЬ ЧТО ПРАВИТЬ (запрос пользователя, 08.10.2026), иначе – «Станет».
        ActiveTab = BeforeRows.Any(r => r.HasEditableNumber) ? 0 : 1;
        return true;
    }

    /// <inheritdoc />
    public void RefreshWorkTime()
    {
        var show = AL.Services.UserSettings.Current.ShowWorkTime;
        foreach (var row in BeforeRows)
        {
            row.ShowWorkRow(show);
        }

        foreach (var row in AfterRows)
        {
            row.ShowWorkRow(show);
        }

        Labour.SetVisible(show);
        RefreshAfterWork();
    }

    /// <summary>
    /// ПОКАЗАТЬ «Рв» РЕЗУЛЬТАТА ЗАНОВО — после правки вписанного времени. Считаем тем же
    /// способом, что и запись в базу: прежний труд объекта плюс вложенный в этой операции.
    /// </summary>
    private void RefreshAfterWork()
    {
        if (AfterRows.Count > 0)
        {
            AfterRows[0].ShowLabor(SourceLabor + Labour.Current);
        }
    }

    private SplitPartRowViewModel MakeAfter(string name, Amounts source)
    {
        // Правятся все натуральные показатели: количество и каждый сохраняющий измеритель (масса,
        // объём, длина, площадь — этап 3, 27.09.2026); номинал запирается ниже.
        var row = new SplitPartRowViewModel(name, editable: true,
            editableMeasures: Measures.All.Where(m => !m.IsMoney).Append(Measures.Sum).ToList(), withFlags: true,
            nameSuggestions: _repo.GetObjectCatalogNames(),
            // «Рв» — строкой формы (см. выше): таблицы у этого окна нет.
            withWork: AL.Services.UserSettings.Current.ShowWorkTime, currencyNames: CurrencyNames, repository: _repo, withPlanned: true);
        // Результат — ЭЛЕМЕНТАРНЫЙ (Составной=нет). «Расплавить» — всегда Сложный=да;
        // «Сплавить»-единицы — Сложный как у исходного (сложный→сложный, простой→простой).
        row.SetFlags(false, _meltUnits ? _source.Complex : true);
        // «Пл» — разряд объекта: тот же расчёт, что во всех списках Системы.
        row.PlannedStatus = ComplectRow.PlannedCode(_source.Planned, _source.Obligation, _source.Deadline ?? DateTime.MaxValue);
        // «Рз» — резервирование (решение пользователя, 12.09.2026).
        row.Reserved = SourceReserved;

        row.NameField.IsReadOnly = false;

        // ИЗМЕРИТЕЛЬ РЕЗУЛЬТАТА ВЫБИРАЕТ ПОЛЬЗОВАТЕЛЬ (решение пользователя, 06.09.2026):
        // «Количество» — штучный, «Масса» — весовой, «Объём», «Длина», «Площадь» — объёмный,
        // протяжённый, плоский (этап 3, 27.09.2026); заполняют ровно одно (проверка при записи).
        // Умолчание прежнее — сохраняющий измеритель исходного (первый по перечню, у весового —
        // масса), а если его нет (штучный исходный, «Собрать» даёт штуку без массы) — пусто,
        // задаёт человек. Прежде результат был всегда весовым, количество не правилось никогда,
        // масса — только когда её не было.
        // Номинал — только для чтения: неденежный объект (а расплавляются только неденежные)
        // нельзя превратить в денежный, задав ему номинал вручную.
        row.SumField.IsReadOnly = true;

        // ПРИ РАСПЛАВЛЕНИИ ТРУД НЕ МЕНЯЕТСЯ (правило «е») — показываем его прямо здесь; плюс
        // время, вложенное в этой операции (строка «Работа выполнена»), — база прибавит именно его.
        row.ShowLabor(SourceLabor + Labour.Current);
        if (source.FirstNonZero(Measures.Conserved.ToArray()) is { } own)
        {
            row.FieldOf(own).Value = FmtAmount(own, source[own]);
        }
        else
        {
            // ПРЕДЛОЖЕНИЕ ПО КОЭФФИЦИЕНТУ ИСХОДНОГО (решения пользователя, 12.10.2026): собственная величина × коэффициент. С
            // количеством – коэффициент ПАРЫ с итогом (13.10.2026): название итога передаётся явно – строки в «Станет» ещё нет.
            ProposeByFactor(row, name);
        }

        row.SumField.Value = FmtMoney(source.Sum);
        _inputFeedback.Reset(row.SumField);
        row.LastSum = row.SumField.Value;
        row.SumField.PropertyChanged += (_, e) => OnSumChanged(row, e);

        row.SetCatalogProps(_catalog.BuildFields(name));
        row.NameField.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.Value))
            {
                _catalog.AdjustCore(row.NameField.Value, row.CatalogProps);

                // Пара зависит от итога (13.10.2026): другое название – другое предложение, если число не правили.
                if (source.FirstNonZero(Measures.Conserved.ToArray()) is null)
                {
                    ProposeByFactor(row, row.NameField.Value);
                }
            }
        };

        // НОВЫЙ ИНТЕРФЕЙС ВЕЛИЧИН (05.10.2026): измеритель результата – единицей из списка неденежных форматов (номинал
        // результата – только просмотр, скрыт).
        if (Shown.UnitInput)
        {
            row.AttachUnits(Measures.All.Where(m => !m.IsMoney).ToList());
        }

        return row;
    }

    private void BuildCharacteristics()
    {
        Fields.Clear();

        var now = AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture);
        Fields.Add(RegistrationClock.Track(new FieldEntry { Name = FRegTime, Value = now, IsReadOnly = true }));
        Fields.Add(new FieldEntry
        {
            Name = FOpTime, IsDate = true, AllowsFutureMoment = () => _sourcePlanned,
            Value = OperationTimeRule.DefaultText(AppClock.Now, _latestArrival, DateFormat, _sourcePlanned)
        });
        var defaultsOp = _meltUnits ? 6 : 7;
        Fields.Add(new FieldEntry { Name = FComment, IsHidden = _repo.IsFieldHidden("Поля операции", "Комментарий"), Value = OperationDefaults.For(defaultsOp, FComment) });

        // УМОЛЧАНИЯ СВОЙСТВ — ИЗ СТРОК ОПЕРАЦИИ (тест пользователя № 28, 14.09.2026): прежде
        // умолчание подставлялось только комментарию, а свойства операции и фаз приходили пустыми.
        foreach (var of in _repo.GetOperationFields())
        {
            Fields.Add(new FieldEntry
            {
                Name = of.Name, Value = OperationDefaults.For(defaultsOp, of.Name), SourceFieldId = of.Id, FieldGroup = "operation", Suggestions = _repo.GetFieldSuggestions(of.Name, null)
            });
        }

        foreach (var pf in _repo.GetPhaseFields(isExpense: true))
        {
            Fields.Add(new FieldEntry
            {
                Name = AL.Data.PhaseFieldRule.Named(pf.Name, true), Value = OperationDefaults.For(defaultsOp, pf.Name), SourceFieldId = pf.Id, FieldGroup = "phaseExpense", Suggestions = _repo.GetFieldSuggestions(pf.Name, true)
            });
        }

        foreach (var pf in _repo.GetPhaseFields(isExpense: false))
        {
            Fields.Add(new FieldEntry
            {
                Name = AL.Data.PhaseFieldRule.Named(pf.Name, false), Value = OperationDefaults.For(defaultsOp, pf.Name), SourceFieldId = pf.Id, FieldGroup = "phaseIncome", Suggestions = _repo.GetFieldSuggestions(pf.Name, false)
            });
        }

        // «РАБОТА ВЫПОЛНЕНА» — ПОСЛЕДНЕЙ СТРОКОЙ, за свойствами фаз: это число самой операции,
        // а не характеристика (ни группы, ни номера справочного поля у него нет, поэтому
        // в сбор значений фаз и операции оно не попадёт).
        Labour.AddTo(Fields, defaultsOp, _repo);
    }

    // ==================== Правка суммы ====================

    private void OnSumChanged(SplitPartRowViewModel row, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FieldEntry.Value))
        {
            return;
        }

        var text = row.SumField.Value?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            _inputFeedback.Reset(row.SumField);
            row.LastSum = string.Empty;
            return;
        }

        var normalized = text.Replace(',', '.');
        if (!double.TryParse(normalized, NumberStyles.Any, CultureInfo.InvariantCulture, out var value))
        {
            ReportInvalidSum(row, NumericField.InvalidFormatMessage);
            return;
        }

        if (value < 0)
        {
            ReportInvalidSum(row, NumericField.PositiveMessage);
            return;
        }

        var dot = normalized.IndexOf('.');
        if (dot >= 0 && normalized.Length - dot - 1 > 2)
        {
            ReportInvalidSum(row, NumericField.TwoDecimalsMessage);
            return;
        }

        _inputFeedback.Reset(row.SumField);
        row.LastSum = row.SumField.Value ?? string.Empty;
    }

    private void ReportInvalidSum(SplitPartRowViewModel row, string message)
    {
        _inputFeedback.RejectLater(_dialog, row.SumField, message);
    }

    // ==================== ОШИБКА → КУРСОР НА ОШИБОЧНОЕ ЗНАЧЕНИЕ ====================
    //
    // ОБЩЕЕ ПРАВИЛО (решение пользователя): после сообщения курсор стоит на неладном значении
    // (см. FieldFocus). Поля, помеченные FieldEntry.Invalid, курсор находит сам
    // (EditFlow.FocusInvalid в окне) — такие проверки не трогаем; ниже — для сообщений без
    // пометки.

    /// <summary>Сообщение и просьба поставить курсор в поле. Всегда false — для «return Fail(…)».</summary>
    private bool Fail(string message, FieldEntry? field) => OperationInputFeedback.Fail(_dialog, message, field);

    /// <summary>Поле нижней таблицы по имени (null — нет такого).</summary>
    private FieldEntry? FieldNamed(string name) => Fields
        .FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    // ==================== Запись ====================

    public bool TryCommit()
    {
        if (!_inputFeedback.CanCommit(_dialog)) return false;
        if (!TextLengthRule.Validate(_dialog, Fields, BeforeRows.SelectMany(row => row.FormFields), AfterRows.SelectMany(row => row.FormFields))) return false;
        using var tool = Labour.UseTool();
        // С ЧИСТОГО ЛИСТА: старые пометки «неверно» снимаем (см. InvalidMarks).
        InvalidMarks.Clear(Fields);
        InvalidMarks.ClearRows(BeforeRows);
        InvalidMarks.ClearRows(AfterRows);

        string Get(string name) => Fields
            .FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))?.Value
            ?? string.Empty;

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
            // Ярлык переключать не нужно: нижняя таблица стои́т ПОД ярлыками и видна
            // всегда — помеченную ячейку пользователь увидит сразу.
            return OperationInputFeedback.Fail(_dialog, workError ?? "Ошибочное значение трудового времени.", Labour.Field);
        }

        if (!Labour.ToolChanged && CorrectionOperationId is int original && _originalInputs?.IsTextOnly(opTime, addedWork, CorrectionInputs()) == true)
        {
            return LatestOperationEdit.TrySaveText(_repo, _dialog, original, Get(FComment), Fields, Collect,
                CorrectionInitiator);
        }

        if (!OperationTimeRule.ValidateRegistration(_repo, new[] { _sourceId }, regDate, _dialog, FieldNamed(FRegTime))) return false;

        if (regDate > now)
        {
            return Fail("Момент регистрации не может быть позже текущего момента.", FieldNamed(FRegTime));
        }

        if (!OperationTimeRule.Validate(opTime, _latestArrival, DateFormat, _dialog, _sourcePlanned, regDate,
                Fields.FirstOrDefault(f => string.Equals(f.Name, FOpTime, StringComparison.OrdinalIgnoreCase))))
        {
            return false;
        }

        // Плановая операция над фактическим объектом запрещена (решение пользователя, 15.09.2026).
        if (!OperationTimeRule.ValidateNotPlannedOverFact(opTime, regDate, !_sourcePlanned, _dialog,
                Fields.FirstOrDefault(f => string.Equals(f.Name, FOpTime, StringComparison.OrdinalIgnoreCase))))
        {
            return false;
        }

        if (AfterRows.Count == 0)
        {
            _dialog.ShowMessage(_meltUnits
                ? "Отсутствует результат сплавления."
                : "Отсутствует результат расплавления.");
            return false;
        }

        var resultName = AfterRows[0].NameField.Value.Trim();
        if (resultName.Length == 0)
        {
            ActiveTab = 1; // название результата — на ярлыке «Стало»
            return Fail("Название не может быть пустым.", AfterRows[0].NameField);
        }

        // Название результата обязано отличаться от исходного — и при «Сплавить»-единицах
        // (иначе результат авто-соединился бы обратно), и при «Расплавить» составного: новый
        // элементарный объект не должен носить имя прежнего объекта иной структуры.
        if (string.Equals(resultName, _source.Name.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            ActiveTab = 1;
            return Fail(
                $"Название объекта должно отличаться от исходного названия «{_source.Name.Trim()}».",
                AfterRows[0].NameField);
        }

        // Валюта — только номинал. Тип берём по самой строке результата (общее правило:
        // какое числовое поле задано, то и меряет объект).
        var after = AfterRows[0];
        var curErr = ObjectNumericRule.ValidateCurrencyName(
            _repo.GetCurrencyObjectNames(), resultName,
            isMoney: ObjectNumericRule.IsMoneyRow(Measures.All.Select(m => after.FieldOf(m).Value).ToList()));
        if (curErr is not null)
        {
            after.NameField.Invalid = true;
            _dialog.ShowMessage(curErr);
            return false;
        }

        var resultSum = ParseMoney(after.SumField.Value);

        // ИЗМЕРИТЕЛЬ РЕЗУЛЬТАТА — ПО ВЫБОРУ ПОЛЬЗОВАТЕЛЯ: заполнено «Количество» — штучный,
        // «Масса» — весовой, «Объём», «Длина», «Площадь» — объёмный, протяжённый, плоский (этап 3,
        // 27.09.2026); ровно одно (правило Системы: числовое поле одно).
        var natural = Measures.All.Where(m => !m.IsMoney).ToList();

        // ТЕКСТ В ЧИСЛОВОМ ПОЛЕ — НЕДОПУСТИМЫЙ ФОРМАТ (тест пользователя № 16, 14.09.2026): прежде
        // он считался «поле не задано» и при заполненной массе молча пропадал.
        if (ObjectNumericRule.FirstBad(natural.Select(after.FieldOf).ToArray()) is { } badField)
        {
            ActiveTab = 1;
            badField.Invalid = true;
            return Fail(ObjectNumericRule.FormatMessage(badField.Name, badField.Value), badField);
        }

        var set = natural.Where(m => ObjectNumericRule.IsSet(after.FieldOf(m).Value)).ToList();
        if (set.Count != 1)
        {
            ActiveTab = 1;
            // Заполнено несколько — курсор во второе из заполненных (его и стирать); пусто — в «Количество».
            return Fail(set.Count > 1
                    ? ResultMeasureWords.TooManyMessage(set)
                    : ResultMeasureWords.NoneMessage(),
                set.Count > 1 ? after.FieldOf(set[1]) : after.QtyField);
        }

        // ВЕЛИЧИНЫ ИТОГА ПО ВСЕМ ИЗМЕРИТЕЛЯМ (этап 3): ровно один натуральный показатель и номинал;
        // прежние resultQty/resultMass — согласованно с ними (репозиторий при заданных величинах их
        // не читает).
        var measure = set[0];
        var measureText = (after.FieldOf(measure).Value ?? string.Empty).Trim();

        // НЕСОВМЕСТИМЫЙ ИТОГ ЗАПРЕЩЁН (решение пользователя, 01.10.2026): объём, длина и площадь между
        // собой не переводятся. Итог годится, если его измеритель у исходного есть либо у собственного
        // измерителя исходного («Фт» эталона названия) есть с ним прямая пара коэффициента. То же – в базе.
        var own = Measures.ByCodeOrNull(_repo.MeasureOfObjectName(_source.Name)) ?? _source.Amounts.FirstNonZero();
        if (own is not null && !MeasureConversion.Joins(own, _source.Amounts, measure))
        {
            ActiveTab = 1;
            return Fail(MeasureConversion.MeltMessage(_source.Name, own, measure), after.FieldOf(measure));
        }

        // НОВЫЙ КОЭФФИЦИЕНТ ИСХОДНОГО НАЗВАНИЯ (этап 4): итог X из собственной величины Y – «Y↔X» = X ÷ Y.
        // Условия – как у «Собрать»: не плановая операция (величина – прогноз), у исходного нет ни
        // измерителя итога, ни номинала, значение отличается от уже записанного.
        (Factor Factor, double Value)? newFactor = null;
        int? resultQty = null;
        double? resultMass = null;
        Amounts resultValues;
        if (measure.IsPiece)
        {
            if (!int.TryParse(measureText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var q) || q < 1)
            {
                ActiveTab = 1;
                return Fail(NumericField.PositiveIntegerMessage, after.QtyField);
            }

            resultQty = q;
            resultValues = Amounts.Single(Measures.Qty, q);

            // ШТУЧНЫЙ ИТОГ – ТОЖЕ ПО ПАРЕ (13.10.2026; прежде коэффициент не вычислялся): предложение, вопрос, новая пара.
            if (!CheckMeltProposal(measure, q, after.QtyField, opTime > regDate || _sourcePlanned))
            {
                return false;
            }

            newFactor = NewMeltFactor(own, measure, q, opTime > regDate || _sourcePlanned);
        }
        else
        {
            if (!double.TryParse(measureText.Replace(',', '.'), NumberStyles.Any,
                    CultureInfo.InvariantCulture, out var value)
                || Math.Round(value, 4, MidpointRounding.AwayFromZero) <= 0d)
            {
                ActiveTab = 1;
                return Fail(ResultMeasureWords.PositiveMessage(measure), after.FieldOf(measure));
            }

            var rounded = Math.Round(value, 4, MidpointRounding.AwayFromZero);

            // ИТОГ ПО КОЭФФИЦИЕНТУ (решения пользователя, 12.10.2026): поправлен – запрет либо вопрос о переписывании.
            if (!CheckMeltProposal(measure, rounded, after.FieldOf(measure), opTime > regDate || _sourcePlanned))
            {
                return false;
            }

            resultMass = measure == Measures.Mass ? rounded : null;
            resultValues = Amounts.Single(measure, (decimal)rounded);

            newFactor = NewMeltFactor(own, measure, rounded, opTime > regDate || _sourcePlanned);
        }

        resultValues = resultValues.With(Measures.Sum, resultSum);

        var expensePhaseValues = Collect("phaseExpense");
        var incomePhaseValues = Collect("phaseIncome");
        var operationValues = Collect("operation");
        var comment = Get(FComment).Trim();
        var commentOrNull = comment.Length == 0 ? null : comment;

        try
        {
            // Новое название → завести объект в справочнике со свойствами (как в «Добавить»).
            // ЗАВЕДЁННОЕ ЗДЕСЬ имя передаём операции: в справочнике оно уже есть, но для ЦЕНЫ
            // это название новое (правила «в» и «г»).
            var createdNames =
                _catalog.EnsureRecord(AfterRows[0].NameField.Value, AfterRows[0].CatalogProps) is string made
                    ? new[] { made }
                    : null;

            // БЕЗ ВОПРОСА, если включено «Высчитывать коэффициенты перевода автоматически» (решение пользователя, 19.09.2026), –
            // в транзакции операции (решение пользователя, 08.10.2026: всё действие – одной транзакцией).
            if (newFactor is { } nf && WritesFactors)
            {
                if (nf.Factor.IsPair)
                {
                    _repo.StagePairFactor(_source.ObjectId, _source.Name.Trim(), resultName, nf.Factor, nf.Value);
                }
                else
                {
                    _repo.StageObjectFactor(_source.ObjectId, nf.Factor, nf.Value);
                }
            }

            if (_meltUnits)
            {
                _repo.MeltUnits(_source.ObjectId, resultName, resultSum,
                    regDate, opTime, commentOrNull,
                    expensePhaseValues, incomePhaseValues, operationValues, createdNames, addedWork,
                    resultMass, resultQty, resultValues, CorrectionOperationId, CorrectionInitiator);
            }
            else
            {
                _repo.RemeltObject(_source.ObjectId, resultName, resultSum,
                    regDate, opTime, commentOrNull,
                    expensePhaseValues, incomePhaseValues, operationValues, createdNames,
                    resultMass, addedWork, resultQty, resultValues, CorrectionOperationId, CorrectionInitiator);
            }
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось {(_meltUnits ? "сплавить" : "расплавить")} объект. {ex.Message}");
            return false;
        }
        finally
        {
            // Отложенное (названия, Рв на полученное) – только этой попытке записи (решение пользователя, 08.10.2026: всё действие – одной транзакцией).
            _repo.DiscardStaged();
        }

        return true;
    }

    private List<PhaseValueData> Collect(string group) => Fields
        .Where(f => f.FieldGroup == group && f.SourceFieldId is not null && !string.IsNullOrWhiteSpace(f.Value))
        .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value!.Trim()))
        .ToList();

    private static decimal ParseMoney(string? s)
    {
        if (string.IsNullOrWhiteSpace(s))
        {
            return 0m;
        }

        // РАЗДЕЛИТЕЛИ ГРУПП УБИРАЕМ. Показывается номинал форматом «N2», а он в русской
        // раскладке ставит между тысячами НЕРАЗРЫВНЫЙ пробел: «1 000,00». Без этой чистки
        // разбор такой строки проваливался, и номинал молча становился нулём.
        var normalized = new string(s.Where(c => !char.IsWhiteSpace(c)).ToArray()).Replace(',', '.');
        return decimal.TryParse(normalized,
                   NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                   CultureInfo.InvariantCulture, out var v) && v > 0
            ? v
            : 0m;
    }

    private static string FmtInt(int? v) => v is null || v.Value == 0
        ? string.Empty
        : v.Value.ToString(CultureInfo.CurrentCulture);

    private static string FmtDouble(double? v) => v is null || v.Value == 0
        ? string.Empty
        : Math.Round(v.Value, 4, MidpointRounding.AwayFromZero).ToString("0.####", CultureInfo.CurrentCulture);

    /// <summary>Показ величины по измерителю: целое у количества, деньги у номинала, дробь у прочих (пусто при нуле).</summary>
    private static string FmtAmount(Measure m, decimal? v) => m.IsPiece
        ? FmtInt(v is null ? null : decimal.ToInt32(Math.Round(v.Value, 0, MidpointRounding.AwayFromZero)))
        : m.IsMoney
            ? FmtMoney(v)
            : FmtDouble(v is null ? null : (double)v.Value);

    private static string FmtMoney(decimal? v) => v is null || v.Value == 0
        ? string.Empty
        : v.Value.ToString("N2", CultureInfo.CurrentCulture);

    private static bool TryParseDate(string? s, out DateTime value)
    {
        if (DateTime.TryParseExact(s, DateFormat, CultureInfo.CurrentCulture, DateTimeStyles.None, out value))
        {
            return true;
        }

        return DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.None, out value);
    }
}
