using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// Встроенное окно «Разрезать объект» с ярлыками «Было»/«Стало». «Было» — разделяемый
/// объект (просмотр). «Стало» — части и свойства фаз/операции. Составной объект
/// разделяется отменой соединения (части — исходные объекты, просмотр). Элементарный
/// делится на 2+ частей. Масса делится и перераспределяется автоматически (сумма масс
/// частей строго равна массе исходного): любую строку можно править, правки запоминаются,
/// при правке последней неотредактированной — сброс и пропорциональное распределение.
/// Количество и Сумма — независимые у каждой части (Количество — целое ≥ 1; Сумма — ≥ 0);
/// у части с названием исходного объекта они не больше, чем у исходного. Ошибочный ввод
/// (отрицательное, больше допустимого, нечисло) остаётся в поле для исправления.
/// </summary>
public sealed partial class SplitOperationViewModel : ObservableObject, IWorkTimeAware
{
    private readonly OperationInputFeedback _inputFeedback = new();
    public const string DateFormat = "dd-MM-yyyy HH:mm";
    public const string FRegTime = "Момент регистрации";
    public const string FOpTime = "Момент операции";
    public const string FComment = "Комментарий";

    // ПОКАЗАТЕЛИ ЧАСТЕЙ — ПО ПЕРЕЧНЮ ИЗМЕРИТЕЛЕЙ (этап 3 «новых измерителей», 27.09.2026): прежний
    // переключатель NumField (количество/масса/номинал) заменён самим измерителем (Measure).
    // Объём, длина и площадь ведут себя как масса: делятся с сохранением суммы долей, при
    // «Разделить» идут пропорционально количеству.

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

    /// <summary>
    /// ОТЛОЖЕН ЛИ ИСХОДНЫЙ ОБЪЕКТ под основание — для значка «Рз» (решение пользователя,
    /// 12.09.2026, см. ObjectReserve). Читается ОДИН раз: источник в этом окне один.
    /// </summary>
    private bool SourceReserved => _sourceReserved ??=
        _repo.GetObjectsInfo(new[] { _sourceId }).FirstOrDefault()?.Reserved ?? false;

    private bool? _sourceReserved;

    /// <summary>Свойства объекта справочника у частей «Стало» — общий приём.</summary>
    private readonly ObjectCatalogFields _catalog;

    /// <summary>Ключ запоминания режима просмотра между сеансами.</summary>
    private const string ViewModeKey = "op:split:parts";

    /// <summary>
    /// Самое позднее поступление среди участвующих объектов — для общего правила времени
    /// (<see cref="OperationTimeRule"/>): операция всегда позже поступления объекта.
    /// </summary>
    private DateTime? _latestArrival;
    private bool _sourcePlanned;


    private SplitSource _source = null!;

    /// <summary>Есть ли у исходного объекта показатель измерителя (не ноль) — по коду измерителя.</summary>
    private readonly bool[] _has = new bool[Measures.Count];

    private bool HasQty => Has(Measures.Qty);
    private bool HasSum => Has(Measures.Sum);

    /// <summary>Есть ли у исходного хоть один сохраняющий показатель (масса, объём, длина, площадь).</summary>
    private bool AnyConserved => Measures.Conserved.Any(Has);

    /// <summary>
    /// ОПРЕДЕЛЯЮЩИЙ СОХРАНЯЮЩИЙ ИЗМЕРИТЕЛЬ исходного — первый заполненный из масса, объём, длина,
    /// площадь (у весового — масса). Null — такого нет (штучный либо денежный объект).
    /// </summary>
    private Measure? MainConserved => Measures.Conserved.FirstOrDefault(Has);

    private bool _adjusting;

    /// <summary>
    /// Режим «Разделить»: делится КОЛИЧЕСТВО (у каждой части своё, сумма количеств равна
    /// исходному), а масса и сумма — пропорционально количеству и НЕ правятся. По умолчанию
    /// false — обычное «Разрезать» (делится масса).
    /// </summary>
    private readonly bool _byCount;

    /// <summary>Части с «зафиксированной» правкой — по одному набору на измеритель (по коду).</summary>
    private readonly HashSet<SplitPartRowViewModel>[] _fixed =
        Measures.All.Select(_ => new HashSet<SplitPartRowViewModel>()).ToArray();

    private void ClearFixed()
    {
        foreach (var set in _fixed)
        {
            set.Clear();
        }
    }

    public SplitOperationViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, int sourceId, bool byCount = false)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
        _sourceId = sourceId;
        _byCount = byCount;
        _catalog = new ObjectCatalogFields(repo, dialog);

        // Режим просмотра (таблица/форма) — как пользователь оставил в прошлый раз.
        _partsIsFormMode = UserSettings.Current.GetFormMode(ViewModeKey, fallback: false);
    }

    public IShellHost Shell => _shell;

    /// <summary>
    /// ПОЛЕ «РАБОТА ВЫПОЛНЕНА» (последняя строка нижней таблицы): время, потраченное на само
    /// разрезание (деление). Прибавляется исходному объекту и расходится по частям тем же
    /// правилом, что и прежний труд (см. SplitObjectElementary).
    /// </summary>
    public LabourField Labour { get; } = new();

    /// <summary>Пользовательские столбцы справочника объектов — для столбцов свойств у частей.</summary>
    public IReadOnlyList<string> CatalogPropertyColumns => _catalog.PropertyColumns();

    public string HeaderText => CorrectionOperationId.HasValue ? "2. Исправить" : "2. " + (_byCount
        ? "Разделить объект по количеству"
        : "Разрезать объект на части");

    /// <summary>
    /// НАДПИСЬ КНОПКИ — ПО ОПЕРАЦИИ, А НЕ ПО ОКНУ (замечено пользователем). Окно одно на две
    /// операции, и постоянное «Разрезать» обещало в «Разделить по количеству» не то действие.
    /// </summary>
    public string CommitText => CorrectionOperationId.HasValue ? "Исправить" : _byCount ? "Разделить" : "Разрезать";

    /// <summary>
    /// ГЛАВА ПОМОЩИ — ПО ОПЕРАЦИИ, А НЕ ПО ОКНУ. Окно одно на две операции, и тема прежде
    /// стояла в разметке одной строкой: «Разделить по количеству» открывало главу
    /// «Разрезать». В документе пользователя это разные главы.
    /// </summary>
    public string HelpTopic => _byCount ? "Разделить по количеству" : "Разрезать";

    /// <summary>
    /// Разрезание ВСЕГДА элементарное: объект делится произвольно, а не по структуре
    /// соединения. Свойство оставлено для разметки (она прячет по нему кнопки «+»/«−»
    /// у неделимых случаев) и всегда истинно.
    /// </summary>
    public bool IsElementary => true;

    /// <summary>
    /// «Разрезать» весового объекта: части можно делать ШТУЧНЫМИ, задав им «Количество».
    /// Такая часть получает количество и Массу=0 (одно числовое поле), её масса из деления
    /// исключается и НЕ перераспределяется — поэтому сумма масс оставшихся весовых частей
    /// оказывается меньше массы исходного объекта. Только для элементарного весового
    /// источника в обычном «Разрезать» (не в «Разделить по количеству»).
    /// Объёмный, протяжённый, плоский источник — так же, как весовой (этап 3, 27.09.2026).
    /// </summary>
    private bool AllowPieceParts => IsElementary && AnyConserved && !HasQty && !_byCount;

    /// <summary>
    /// РАЗРЕЗАНИЕ СОСТАВНОГО ОБЪЕКТА: часть можно сделать ВЕСОВОЙ (просьба 10.09.2026).
    ///
    /// Составной объект учитывается штуками, и части ему прежде доставались только штучные:
    /// масса, даже вписанная в окне, в базу не шла (тип части наследовался от источника). Но
    /// разрезание составного ТЕРЯЕТ структуру — о том и предупреждение в первом окне, — и куски
    /// выходят новыми вещами: их естественно взвесить. Поэтому у части есть оба поля, а правило
    /// «ровно одно числовое поле» решает, какой она вышла: с количеством — штучная, с массой —
    /// весовая.
    ///
    /// Массу здесь НЕ ДЕЛЯТ, а задают: у составного объекта своей массы обычно нет вовсе, а
    /// если есть, она ограничивает сумму масс частей (взять больше целого нельзя).
    /// «Разделить по количеству» это не касается: там делится куча, и части остаются собой.
    /// </summary>
    private bool AllowMassParts => _source.Composite && !_byCount;

    /// <summary>Часть сделана штучной: у неё задано «Количество» больше нуля.</summary>
    private bool IsPiecePart(SplitPartRowViewModel p) => ParseNum(p.QtyField.Value) > 0;

    /// <summary>Есть ли среди частей хотя бы одна штучная (актуально для весового источника).</summary>
    private bool AnyPiecePart() => Parts.Any(IsPiecePart);

    [ObservableProperty]
    private int _activeTab = 1;

    /// <summary>
    /// Ярлык «Было»: разделяемый объект (просмотр).
    ///
    /// Ярлык «Было»: свойства исходного объекта. НАБЛЮДАЕМЫЙ СПИСОК: строка «Рв» появляется и
    /// исчезает, пока окно открыто (Shift+Ctrl+W).
    /// </summary>
    public ObservableCollection<FieldEntry> BeforeFields { get; } = new();

    /// <summary>Ярлык «Стало»: части объекта.</summary>
    public ObservableCollection<SplitPartRowViewModel> Parts { get; } = new();

    /// <summary>Показываемые измерители окна: О, Д, П – по правилу показа (см. ShownMeasures); части подключены.</summary>
    // В новом интерфейсе величин строки не подключаются: форма части показывает «Число» и «Единицу измерения», а не поля
    // измерителей (05.10.2026).
    public ShownMeasures Shown => _shown ??= UnitInput ? new ShownMeasures() : new ShownMeasures().Track(Parts);

    private ShownMeasures? _shown;

    /// <summary>
    /// Ярлык «Стало»: свойства фаз и операции (правятся).
    ///
    /// НАБЛЮДАЕМЫЙ СПИСОК, А НЕ ОБЫЧНЫЙ: строка «Работа выполнена» появляется и исчезает,
    /// пока окно открыто (галочка показа рабочего времени, Shift+Ctrl+W). С обычным списком
    /// таблица о добавлении не узнавала.
    /// </summary>
    public ObservableCollection<FieldEntry> Fields { get; } = new();

    // ==================== Режим формы/таблицы и навигация по частям ====================

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PartsIsTableMode))]
    private bool _partsIsFormMode;

    public bool PartsIsTableMode => !PartsIsFormMode;

    /// <summary>Запомнить выбранный режим просмотра — восстановится при следующем открытии.</summary>
    partial void OnPartsIsFormModeChanged(bool value)
    {
        UserSettings.Current.SetFormMode(ViewModeKey, value);
        UserSettings.Current.Save();
    }

    [ObservableProperty]
    private SplitPartRowViewModel? _partCurrent;

    private int _partIndex;

    public string PartPosition => Parts.Count == 0 ? "0 / 0" : $"{_partIndex + 1} / {Parts.Count}";

    /// <summary>
    /// ПРИТУХАНИЕ КНОПОК НАВИГАЦИИ: на первой записи недоступны «первая»/«предыдущая», на
    /// последней — «следующая»/«последняя». Правило Системы общее для всех окон (образец —
    /// ReportViewModelBase): кнопка, которой сейчас нечего делать, притухает, а не отвечает
    /// молчанием на нажатие.
    /// </summary>
    private bool CanGoBackPart() => Parts.Count > 0 && _partIndex > 0;

    private bool CanGoForwardPart() => Parts.Count > 0 && _partIndex < Parts.Count - 1;

    /// <summary>Пересчитать доступность кнопок навигации (после перехода и смены набора).</summary>
    private void NotifyNavPart()
    {
        FirstPartCommand.NotifyCanExecuteChanged();
        PrevPartCommand.NotifyCanExecuteChanged();
        NextPartCommand.NotifyCanExecuteChanged();
        LastPartCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanGoBackPart))] private void FirstPart() => MovePart(0, preserveFocus: true);
    [RelayCommand(CanExecute = nameof(CanGoBackPart))] private void PrevPart() => MovePart(_partIndex - 1, preserveFocus: true);
    [RelayCommand(CanExecute = nameof(CanGoForwardPart))] private void NextPart() => MovePart(_partIndex + 1, preserveFocus: true);
    [RelayCommand(CanExecute = nameof(CanGoForwardPart))] private void LastPart() => MovePart(Parts.Count - 1, preserveFocus: true);

    /// <summary>Форма запоминает активное поле перед перелистыванием частей.</summary>
    public event Action? PartCurrentChanging;

    internal void RefreshRestoredRows() => MovePart(_partIndex);

    private void MovePart(int index, bool preserveFocus = false)
    {
        if (Parts.Count == 0)
        {
            PartCurrent = null;
            OnPropertyChanged(nameof(PartPosition));
            NotifyNavPart();
            return;
        }

        var nextIndex = Math.Clamp(index, 0, Parts.Count - 1);
        var next = Parts[nextIndex];
        if (preserveFocus && !ReferenceEquals(PartCurrent, next))
        {
            PartCurrentChanging?.Invoke();
        }

        _partIndex = nextIndex;
        PartCurrent = next;
        OnPropertyChanged(nameof(PartPosition));
        NotifyNavPart();
    }

    public bool Load()
    {
        SplitSource? src;
        try
        {
            src = _repo.GetSplitSource(_sourceId);
            _latestArrival = _repo.GetLatestArrival(new[] { _sourceId });
            _catalog.UseSourcePlaces(new[] { _sourceId });   // умолчание места частей – место исходного (11.10.2026)
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось считать информацию об объекте. {ex.Message}");
            return false;
        }

        if (src is null)
        {
            _dialog.ShowMessage("Объект не найден.");
            return false;
        }

        if (!src.Available && CorrectionOperationId is null)
        {
            _dialog.ShowMessage("Объект выбыл: операция с ним невозможна.");
            return false;
        }

        _source = src;
        _sourcePlanned = src.Planned;
        // Составные объекты режем так же, как элементарные (произвольно, на любые части),
        // а не по структуре соединения — структурная схема осталась в «Разобрать». Частям
        // составного источника репозиторий проставит Составной=нет, Сложный=нет: разрезание
        // структуру теряет, и составного объекта после него в базе не остаётся.

        // Показатели исходного — по всем измерителям (прежде тройка признаков).
        foreach (var m in Measures.All)
        {
            _has[m.Code] = src.Amounts.Value(m) != 0m;
        }

        BuildBeforeFields();
        BuildCharacteristics();

        BuildElementaryParts();
        _partsIsFormMode = Parts.Count == 1 || UserSettings.Current.GetFormMode(ViewModeKey, fallback: false);

        MovePart(0);
        return true;
    }

    private void BuildBeforeFields()
    {
        BeforeFields.Clear();

        // Значки «Тип»/«Сч»/«Вщ»/«Пл» — перед названием, тем же порядком, что и столбцы во всех
        // списках объектов (только просмотр: операция этих свойств не меняет).
        BeforeFields.Add(new FieldEntry
        {
            Name = "Фт", IconKind = "ObjectType", IsReadOnly = true,
            // Измеритель — первый ненулевой показатель по перечню (тот же порядок, что прежде).
            IconValue = ObjectNumericRule.IsCurrencyName(CurrencyNames, _source.Name)
                ? Measures.Sum.Code
                : (_source.Amounts.FirstNonZero()?.Code ?? Measures.Qty.Code)
        });
        BeforeFields.Add(new FieldEntry { Name = "Сч", IconKind = "Composite", IconValue = _source.Composite, IsReadOnly = true });
        BeforeFields.Add(new FieldEntry { Name = "Вщ", IconKind = "Complex", IconValue = _source.Complex, IsReadOnly = true });
        BeforeFields.Add(new FieldEntry
        {
            Name = "Пл", IconKind = "Future", IsReadOnly = true,
            IconValue = ComplectRow.PlannedCode(
                _source.Planned, _source.Obligation, _source.Deadline ?? DateTime.MaxValue)
        });

        // «Рз» — там же, где «Пл» (решение пользователя, 12.09.2026): в форме то же, что в таблице.
        // Резервирование выключено в «Параметрах системы» – строки нет (17.09.2026).
        if (CurrentObjectsViewModel.ReserveEnabled)
        {
            BeforeFields.Add(new FieldEntry
            {
                Name = AL.Data.ObjectReserve.ShortName, IconKind = "Reserve",
                IconValue = SourceReserved, IsReadOnly = true
            });
        }

        // СЛУЖЕБНЫЕ ПОЛЯ СПРАВОЧНИКА В ОПЕРАЦИЯХ НЕ ПОКАЗЫВАЮТСЯ — ни «Цена», ни коэффициенты
        // перевода «К↔М» и прочие (см. PriceCatalog). Задают и правят их только в самом
        // справочнике объектов; операция ими не распоряжается.
        foreach (var kv in _source.CatalogFields)
        {
            if (AL.Data.PriceCatalog.IsHiddenInOperations(kv.Key))
            {
                continue;
            }

            BeforeFields.Add(new FieldEntry { Name = kv.Key, Value = kv.Value, IsReadOnly = true });
        }

        // МЕСТО ХРАНЕНИЯ ИСХОДНОГО – после «Названия», как в прочих окнах (решение пользователя, 21.10.2026; прежде в «Было» его не было).
        if (_catalog.SourcePlaceField(_sourceId) is { } place)
        {
            var at = BeforeFields.ToList().FindIndex(f => f.Name == "Название");
            BeforeFields.Insert(at < 0 ? BeforeFields.Count : at + 1, place);
        }

        BeforeFields.Add(ObjectCounterpartyField.Read(_repo, _sourceId));

        // Числовые показатели — по перечню измерителей: количество, масса, номинал, объём, длина, площадь.
        // О, Д, П – по правилу показа: включены либо есть у исходного (MeasureDisplay).
        Shown.Update(new[] { _source.Amounts });
        if (UnitInput)
        {
            AddBeforeUnitFields(); // «Число» и «Ед.» (05.10.2026)
        }
        else
        {
            foreach (var m in Shown.All)
            {
                BeforeFields.Add(new FieldEntry { Name = m.Field, Value = Fmt(m, _source.Amounts[m]), IsReadOnly = true });
            }
        }

        // РАБОЧЕЕ ВРЕМЯ ИСХОДНОГО — только просмотр и только при включённом показе. Без него
        // непонятно, откуда берутся доли, показанные у частей на стороне «Стало». Строка
        // готова всегда: показ переключают и посреди операции (см. RefreshWorkTime).
        // ПВ И ОВ ВМЕСТО ТРУДА (решение пользователя, 16.10.2026: Труд – расчётный).
        _sourceLabor = _repo.GetLabors(new[] { _source.ObjectId }).GetValueOrDefault(_source.ObjectId, AL.Data.Labor.Of(_source.WorkTime ?? 0d));
        _beforeLaborFields = new[]
        {
            new FieldEntry { Name = AL.Data.Labor.ConsumedShort, IsHidden = _repo.IsFieldHidden(SubjectLink.ObjectsTable, Labor.ConsumedShort), Value = AL.Data.WorkTimeRule.EditText(_sourceLabor.Consumed), IsReadOnly = true },
            new FieldEntry { Name = AL.Data.Labor.SpentShort, IsHidden = _repo.IsFieldHidden(SubjectLink.ObjectsTable, Labor.SpentShort), Value = AL.Data.WorkTimeRule.EditText(_sourceLabor.Spent), IsReadOnly = true },
        };

        if (AL.Services.UserSettings.Current.ShowWorkTime)
        {
            foreach (var f in _beforeLaborFields)
            {
                BeforeFields.Add(f);
            }
        }
    }


    /// <summary>Строки «Пв» и «Ов» стороны «Было» — держим отдельно, их показ переключается.</summary>
    private FieldEntry[]? _beforeLaborFields;

    /// <summary>Накопители Труда исходного (Пв, Ов).</summary>
    private AL.Data.Labor _sourceLabor;

    /// <summary>
    /// РАСПРЕДЕЛИТЬ ТРУД ИСХОДНОГО ОБЪЕКТА ПО ЧАСТЯМ — то же, что сделает запись в базу
    /// (<c>SplitObjectElementary</c>), тем же кодом (<see cref="AL.Data.WorkTimeRule.Split"/>).
    ///
    /// ВЕСА — ПО ЗАМЫСЛУ ДЕЛЕНИЯ: делим по количеству — по количеству части; режем ШТУЧНЫЙ
    /// объект — поровну (у штук нет доли, каждая часть равноправна); иначе — по массе с
    /// номиналом. Один в один с правилом хранилища: разойдись они, пользователь увидел бы в
    /// окне одно число, а в карточке объекта — другое.
    /// </summary>
    private void RefreshPartWork()
    {
        // СЧИТАЕМ ВСЕГДА, ПОКАЗЫВАЕМ ПО ГАЛОЧКЕ. Прежде расчёт пропускался при выключенном
        // показе, и включённая посреди операции галочка (Shift+Ctrl+W) открывала пустые
        // клетки «Рв»: число было бы, да его не посчитали.
        if (Parts.Count == 0)
        {
            return;
        }

        // ШТУЧНОСТЬ ИСХОДНОГО — по тому же предикату, что в хранилище: масса сравнивается в
        // хранимых долях, иначе объект с массой мельче 0,0001 сошёл бы за штучный.
        // Штучный — количество есть, а прочих показателей нет ни в одной хранимой доле (по всем
        // измерителям, как в SplitObjectElementary).
        var srcIsPiece = HasQty
                         && Measures.All.All(m => m.IsPiece || m.Units(_source.Amounts[m]) == 0L);

        var weights = new double[Parts.Count];
        for (var i = 0; i < Parts.Count; i++)
        {
            var row = Parts[i];
            weights[i] = _byCount
                ? ParseNum(row.QtyField.Value)
                : srcIsPiece
                    ? 1d
                    // Вес — все показатели части, кроме количества (прежде масса + номинал).
                    : Measures.All.Where(m => !m.IsPiece).Sum(m => ParseNum(row.FieldOf(m).Value));
        }

        // ВМЕСТЕ С ТРУДОМ, ВЛОЖЕННЫМ В ЭТОЙ ОПЕРАЦИИ (строка «Работа выполнена»): запись в базу
        // считает именно так (см. SplitObjectElementary), и окно обязано показывать то же —
        // иначе обещанные доли не сошлись бы с записанными.
        // Пв и Ов делятся каждое (Labor.Split), работа этой операции – в Пв.
        var shares = AL.Data.Labor.Split(_sourceLabor + Labour.Current, weights);
        for (var i = 0; i < Parts.Count; i++)
        {
            Parts[i].ShowLabor(shares[i]);
        }
    }



    private void BuildCharacteristics()
    {
        Fields.Clear();

        // Порядок: сначала даты, затем комментарий и прочие свойства операции,
        // и только потом свойства фаз.
        var now = AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture);
        Fields.Add(RegistrationClock.Track(new FieldEntry { Name = FRegTime, Value = now , IsReadOnly = true }));
        var opTimeField = new FieldEntry
        {
            Name = FOpTime, IsDate = true, AllowsFutureMoment = () => _sourcePlanned,
            Value = OperationTimeRule.DefaultText(AppClock.Now, _latestArrival, DateFormat, _sourcePlanned)
        };
        OperationTimeRule.RejectPlannedOnChange(opTimeField,
            () => Fields.First(f => f.Name == FRegTime).DateValue ?? AppClock.Now,
            () => !_sourcePlanned, _dialog, DateFormat);
        Fields.Add(opTimeField);
        // УМОЛЧАНИЯ — СВОЕЙ СТРОКИ (тест пользователя № 28, 14.09.2026): у «Разделить» (4) они свои.
        // Прежде окно брало строку «Разрезать» (3) при любом режиме, и строки 4 не работали.
        var defaultsOp = _byCount ? 4 : 3;
        Fields.Add(new FieldEntry { Name = FComment, IsHidden = _repo.IsFieldHidden("Поля операции", "Комментарий"), Value = OperationDefaults.For(defaultsOp, FComment) });
        foreach (var of in _repo.GetOperationFields())
        {
            Fields.Add(new FieldEntry { Name = of.Name, Value = OperationDefaults.For(defaultsOp, of.Name), SourceFieldId = of.Id, FieldGroup = "operation", Suggestions = _repo.GetFieldSuggestions(of.Name, null) });
        }

        foreach (var pf in _repo.GetPhaseFields(isExpense: true))
        {
            Fields.Add(new FieldEntry { Name = AL.Data.PhaseFieldRule.Named(pf.Name, true), Value = OperationDefaults.For(defaultsOp, pf.Name), SourceFieldId = pf.Id, FieldGroup = "phaseExpense", Suggestions = _repo.GetFieldSuggestions(pf.Name, true) });
        }

        foreach (var pf in _repo.GetPhaseFields(isExpense: false))
        {
            Fields.Add(new FieldEntry { Name = AL.Data.PhaseFieldRule.Named(pf.Name, false), Value = OperationDefaults.For(defaultsOp, pf.Name), SourceFieldId = pf.Id, FieldGroup = "phaseIncome", Suggestions = _repo.GetFieldSuggestions(pf.Name, false) });
        }

        // «РАБОТА ВЫПОЛНЕНА» — ПОСЛЕДНЕЙ СТРОКОЙ, за свойствами фаз: это не характеристика, а число
        // самой операции. Сбор значений (Collect) идёт по группе и номеру справочного поля,
        // которых у него нет, — значит, в свойства фаз и операции оно не попадёт.
        Labour.AddTo(Fields, defaultsOp, _repo);
        Labour.Changed -= RefreshPartWork;
        Labour.Changed += RefreshPartWork;
    }

    private void BuildElementaryParts()
    {
        Parts.Clear();
        AddPartRow();
        AddPartRow();
        if (_byCount)
        {
            // Последняя часть – исходный объект (см. AddPartRow).
            Parts[^1].NameField.Value = _source.Name;
            RecomputeCountEqual();
        }
        else
        {
            RecomputeEqual();
        }
    }

    /// <summary>Название новой части «Разделить»: «[Название] 2», «[Название] 3»…</summary>
    private string DividedName()
    {
        var baseName = _source.Name.Trim();
        for (var n = 2; n < 1000; n++)
        {
            var candidate = $"{baseName} {n}";
            if (Parts.Any(p => string.Equals(p.Name.Trim(), candidate, StringComparison.CurrentCultureIgnoreCase)))
            {
                continue;
            }

            if (!AL.Services.DefaultObjectName.Occupied(_repo, candidate, format: null,
                    structure: _source.Composite ? 2 : 1, matter: _source.Composite || _source.Complex ? 2 : 1))
            {
                return candidate;
            }
        }

        return baseName + " 2";
    }

    /// <summary>Названия частей, предложенные окном: коэффициент пары с ними не пишется (решение пользователя, 22.10.2026).</summary>
    private readonly HashSet<string> _autoNames = new(StringComparer.CurrentCultureIgnoreCase);

    private SplitPartRowViewModel AddPartRow()
    {
        // «Количество» части при разделении — всегда есть, минимум 1 (по числу частей),
        // по умолчанию 1; в отличие от Массы/Суммы не делится, а задаётся у каждой части.
        // «РАЗРЕЗАТЬ»: части зовутся «Огурец, часть 1», «Огурец, часть 2» … (решение пользователя,
        // 25.09.2026); занятое объектом с другими свойствами название – с цифрой (DefaultObjectName).
        // Часть всегда элементарная, сложная у составного или сложного источника; измеритель
        // выбирает пользователь. Это же исполняет правило «разрезание составного – только с новыми
        // названиями» (11.09.2026). «РАЗДЕЛИТЬ» (по количеству; решение пользователя, 25.09.2026):
        // новые части зовутся «Новое название» (пользователь переименует), а ПОСЛЕДНЯЯ часть – сам
        // исходный объект под своим названием с запертым количеством (она и есть «плавающий»
        // остаток, см. RecomputeCountEqual); исходное название ставит BuildElementaryParts.
        // «РАЗДЕЛИТЬ»: НОВАЯ ЧАСТЬ – «[Название] 2», следующая – «… 3» (решение пользователя, 09.10.2026; прежде «Новое название»):
        // номер – первый, не занятый другой частью окна и эталоном с другими свойствами.
        var partName = _byCount
            ? DividedName()
            : AL.Services.DefaultObjectName.Free(_repo,
                AL.Services.DefaultObjectName.Part(_source.Name, Parts.Count + 1),
                format: null, structure: 1, matter: _source.Composite || _source.Complex ? 2 : 1);
        _autoNames.Add(partName.Trim());   // коэффициент пары пишется только при пользовательском названии части (22.10.2026)
        // Количество части нужно только ШТУЧНОМУ источнику. У весового/денежного количества нет
        // (доли считаются по массе/номиналу), поэтому единицу не показываем — иначе часть выглядела
        // бы штучной («ненужные единицы»).
        // Весовой источник: «Количество» тоже редактируемо — часть можно сделать штучной.
        // Сохраняющие показатели (масса, объём, длина, площадь) правятся, когда они есть у
        // источника либо часть составного можно ими наделить (AllowMassParts); номинал — у денежного.
        var editableMeasures = new List<Measure>();
        if (HasQty || AllowPieceParts)
        {
            editableMeasures.Add(Measures.Qty);
        }

        editableMeasures.AddRange(Measures.Conserved.Where(m => Has(m) || AllowMassParts));
        if (HasSum)
        {
            editableMeasures.Add(Measures.Sum);
        }

        var row = new SplitPartRowViewModel(partName, editable: true, editableMeasures, withFlags: true,
            nameSuggestions: _repo.GetObjectCatalogNames(),
            // «Рв» у части — ТОЛЬКО ПРОСМОТР: его не задают, а получают делением труда
            // исходного объекта. Строка формы заводится лишь при включённом показе, иначе
            // в форме стояла бы вечно пустая строка (та же ошибка, что была с «Контрагентом»).
            withWork: AL.Services.UserSettings.Current.ShowWorkTime, workEditable: false, currencyNames: CurrencyNames, repository: _repo, withPlanned: true);
        // ПРИЗНАКИ — ТЕ, ЧТО БУДУТ ЗАПИСАНЫ (см. SplitObjectElementary). При делении ПО
        // КОЛИЧЕСТВУ признаки переносятся: делится куча, а каждая штука остаётся собой. При
        // обычном разрезании части всегда элементарные, а у частей СОСТАВНОГО источника —
        // сложные: вещества при разрезании никуда не деваются (решение пользователя, 11.09.2026).
        row.SetFlags(_byCount && _source.Composite,
            _byCount ? _source.Complex : (_source.Composite || _source.Complex));
        // «Пл» — разряд объекта: тот же расчёт, что во всех списках Системы.
        row.PlannedStatus = ComplectRow.PlannedCode(_source.Planned, _source.Obligation, _source.Deadline ?? DateTime.MaxValue);
        // «Рз» — резервирование (решение пользователя, 12.09.2026).
        row.Reserved = SourceReserved;
        if (HasQty)
        {
            // ЧЕРЕЗ SetVal, а не литералом: так поле и буфер отката (LastQty) заполняются
            // одним и тем же путём. Обработчики правки ещё не подключены, пересчёта эта
            // запись не вызывает.
            SetVal(row, Measures.Qty, 1);
        }
        // Свойства порождаемой части: у нового имени редактируемы (уйдут в справочник при
        // записи), у совпавшего с существующим — read-only из справочника. При смене
        // названия перечитываются ОТЛОЖЕННО (правка идёт из ячейки, сообщение о
        // восстановлении пересоздаёт окно).
        row.SetCatalogProps(_catalog.BuildFields(partName));
        row.NameField.PropertyChanged += (s, e) =>
        {
            // Название правится с триггером PropertyChanged (по букве), поэтому доступность
            // свойств пересчитывается СРАЗУ по ходу набора — к моменту перехода на свойство
            // ячейка уже редактируема (в таблице отложенный пересчёт не успевал). Диалога
            // здесь нет, значит синхронно безопасно.
            if (e.PropertyName == nameof(FieldEntry.Value))
            {
                _catalog.AdjustCore(row.NameField.Value, row.CatalogProps);
            }
        };
        foreach (var m in Measures.All)
        {
            var measure = m;
            row.FieldOf(measure).PropertyChanged += (s, e) => OnFieldChanged(row, measure, e);
        }

        if (UnitInput)
        {
            AttachPartUnit(row); // «Число» и «Единица измерения» (05.10.2026)
        }

        Parts.Add(row);
        return row;
    }

    /// <summary>Кнопка «+»: добавить часть (числовые поля пересчитываются поровну).</summary>
    [RelayCommand]
    private void AddPart()
    {
        // «Разделить»: частей не может быть больше, чем единиц в объекте — иначе какой-то
        // части досталось бы 0.
        if (_byCount)
        {
            var totalQty = (int)Total(Measures.Qty);
            if (Parts.Count >= totalQty)
            {
                _dialog.ShowMessage(NumericField.ExceedsOriginalMessage);
                return;
            }

            // Новая часть встаёт ПЕРЕД последней: последняя – исходный объект, и она остаётся
            // последней («плавающей»), что бы ни добавляли (решение пользователя, 25.09.2026).
            AddPartRow();
            Parts.Move(Parts.Count - 1, Parts.Count - 2);
            RecomputeCountEqual();
            MovePart(Parts.Count - 2);
            return;
        }

        AddPartRow();
        RecomputeEqual();
        MovePart(Parts.Count - 1);
    }

    /// <summary>Кнопка «−»: убрать последнюю часть (но не меньше двух).</summary>
    [RelayCommand]
    private void RemovePart()
    {
        if (Parts.Count <= 2)
        {
            _dialog.ShowMessage("У объекта не может остаться меньше двух частей.");
            return;
        }

        // «Разделить»: убирается последняя НОВАЯ часть – исходный объект стоит последним и остаётся.
        Parts.RemoveAt(_byCount ? Parts.Count - 2 : Parts.Count - 1);
        if (_byCount)
        {
            RecomputeCountEqual();
        }
        else
        {
            RecomputeEqual();
        }

        MovePart(_partIndex);
    }

    // ==================== Режим «Разделить»: деление по количеству ====================

    /// <summary>
    /// Равное деление количества: каждой части — по <c>total/n</c>, последней — остаток.
    /// Последняя часть «плавающая»: её количество не правится (оно добирает до целого),
    /// у остальных количество правится. Масса и сумма у всех — только чтение (пропорция).
    /// </summary>
    private void RecomputeCountEqual()
    {
        ClearFixed();

        var total = (int)Total(Measures.Qty);
        var n = Parts.Count;
        if (n == 0)
        {
            return;
        }

        _adjusting = true;
        try
        {
            var baseVal = n > 0 ? total / n : 0;
            var used = 0;
            for (var i = 0; i < n - 1; i++)
            {
                SetVal(Parts[i], Measures.Qty, baseVal);
                used += baseVal;
            }

            SetVal(Parts[n - 1], Measures.Qty, total - used);

            ApplyCountReadOnly();
            RecomputeMassSumByCount();
        }
        finally
        {
            _adjusting = false;
        }

        // Числа частей пересчитаны — вместе с ними и доли труда.
        RefreshPartWork();
    }

    /// <summary>Количество правится у всех частей, кроме последней («плавающей»); масса,
    /// сумма и прочие показатели — только чтение всегда.</summary>
    private void ApplyCountReadOnly()
    {
        for (var i = 0; i < Parts.Count; i++)
        {
            var isLast = i == Parts.Count - 1;
            Parts[i].QtyField.IsReadOnly = isLast;
            foreach (var m in Measures.All.Where(m => !m.IsPiece))
            {
                Parts[i].FieldOf(m).IsReadOnly = true;
            }
        }
    }

    /// <summary>Пользователь изменил количество части (не последней): пересчитываем
    /// «плавающую» последнюю часть и массу/сумму всех частей.</summary>
    private void HandleCountEdit(SplitPartRowViewModel row)
    {
        var last = Parts[Parts.Count - 1];
        if (ReferenceEquals(row, last))
        {
            return; // последняя — только чтение
        }

        var total = (int)Total(Measures.Qty);

        var parsed = ParseNumOrNull(GetVal(row, Measures.Qty));
        if (!parsed.HasValue || parsed.Value < 1 || parsed.Value != System.Math.Floor(parsed.Value))
        {
            ReportInvalidField(row, Measures.Qty,
                NumericField.PositiveIntegerMessage);
            return;
        }

        var v = (int)parsed.Value;

        // Сумма количеств всех частей, кроме последней (с учётом нового значения строки).
        var sumOthers = 0;
        foreach (var p in Parts)
        {
            if (ReferenceEquals(p, last))
            {
                continue;
            }

            sumOthers += ReferenceEquals(p, row) ? v : (int)System.Math.Round(ParseNum(GetVal(p, Measures.Qty)));
        }

        var lastQty = total - sumOthers;
        if (lastQty < 1)
        {
            ReportInvalidField(row, Measures.Qty,
                // БЕЗ «НЕ ХВАТАЕТ НА ПОСЛЕДНЮЮ ЧАСТЬ» (решение пользователя): там как раз
                // ИЗБЫТОК — на остальные части расписано больше, чем есть у исходного объекта.
                // ЧЕРЕЗ Lang.F: числа подставляются в переведённый шаблон, иначе сообщение с
                // числами в словаре не найти вовсе (оно у каждого набора чисел своё).
                AL.Services.Lang.F(
                    "Всего {0}, а на остальные части уже приходится {1}. Уменьшите количество "
                        + "или уберите часть.",
                    total, sumOthers));
            return;
        }

        _adjusting = true;
        try
        {
            SetVal(row, Measures.Qty, v);
            SetVal(last, Measures.Qty, lastQty);
            RecomputeMassSumByCount();
        }
        finally
        {
            _adjusting = false;
        }
    }

    /// <summary>Масса, сумма и прочие сопутствующие показатели каждой части — пропорционально
    /// её количеству; последней части — остаток (чтобы доли точно сложились в исходные величины).
    /// По всем измерителям, кроме количества (этап 3, 27.09.2026): объём, длина, площадь — как масса.</summary>
    private void RecomputeMassSumByCount()
    {
        var total = Total(Measures.Qty);
        if (total <= 0)
        {
            return;
        }

        var n = Parts.Count;
        foreach (var m in Measures.All.Where(m => !m.IsPiece && Has(m)))
        {
            var src = Total(m);
            var used = 0d;
            for (var i = 0; i < n; i++)
            {
                var q = (int)System.Math.Round(ParseNum(GetVal(Parts[i], Measures.Qty)));
                if (i < n - 1)
                {
                    // Доля — с точностью хранения измерителя (масса 4 знака, номинал 2).
                    var v = System.Math.Round(src * q / total, m.Decimals, MidpointRounding.AwayFromZero);
                    SetVal(Parts[i], m, v);
                    used += v;
                }
                else
                {
                    SetVal(Parts[i], m, src - used);
                }
            }
        }
    }

    // ==================== Пересчёт числовых полей ====================

    private void OnFieldChanged(SplitPartRowViewModel row, Measure f, PropertyChangedEventArgs e)
    {
        // «Количество» у весового источника редактируемо (часть становится штучной), хотя
        // у самого источника количества нет — поэтому обычной проверки Has(Qty) недостаточно.
        // Масса (объём, длина, площадь) части составного объекта правится, даже когда у самого
        // объекта её нет (см. AllowMassParts): часть можно сделать весовой.
        var editable = f.IsPiece
            ? Has(Measures.Qty) || AllowPieceParts
            : f.IsMoney
                ? Has(f)
                : Has(f) || AllowMassParts;
        if (_adjusting || e.PropertyName != nameof(FieldEntry.Value) || !editable)
        {
            return;
        }

        if (Parts.IndexOf(row) < 0)
        {
            return;
        }

        // СОБИРАЕМ ПЕРЕСЧИТАННОЕ на время обработки этой правки — окно мигнёт им подсветкой.
        _recalculated.Clear();
        _editedRow = row;
        _editedField = f;
        _watchRecalc = true;
        try
        {
            HandleEdit(row, f);
            RecomputeConcomitant(); // новый интерфейс: сопутствующие – по «Числу»

            // Числа части изменились — вместе с ними меняется и доля труда.
            RefreshPartWork();
        }
        finally
        {
            _watchRecalc = false;
            _editedRow = null;
        }

        if (_recalculated.Count > 0)
        {
            Recalculated?.Invoke(_recalculated.ToArray());
        }
    }

    private void HandleEdit(SplitPartRowViewModel row, Measure f)
    {
        // ТЕКСТ В ЧИСЛОВОМ ПОЛЕ — НЕДОПУСТИМЫЙ ФОРМАТ, одним сообщением во всех ветвях (тест
        // пользователя № 16, 14.09.2026): прежде ветви отвечали по-своему («целое число не меньше
        // 1», «нужно ввести число») либо молча читали текст нулём.
        var text = row.FieldOf(f).Value;
        if (!string.IsNullOrWhiteSpace(text) && ParseNumOrNull(text) is null)
        {
            ReportInvalidField(row, f, ObjectNumericRule.FormatMessage(row.FieldOf(f).Name));
            return;
        }

        // Режим «Разделить»: правится только количество; масса и сумма — read-only и
        // считаются пропорционально количеству. Количество делится (сумма = исходному).
        if (_byCount)
        {
            if (f == Measures.Qty)
            {
                HandleCountEdit(row);
            }

            return;
        }

        // Весовой источник: правка «Количества» части превращает её в штучную (Масса=0,
        // масса не перераспределяется). Пустое/0 — часть снова весовая.
        if (f == Measures.Qty && AllowPieceParts)
        {
            HandlePieceToggle(row);
            return;
        }

        // «Количество» — независимое (целое ≥ 1). Делимая мера (сумма долей строго равна
        // мере исходного объекта): МАССА у весового объекта и НОМИНАЛ у денежного. Номинал у
        // неденежного объекта (legacy, где есть и масса, и сумма) остаётся независимым.
        if (f == Measures.Qty)
        {
            HandleIndependent(row, Measures.Qty, integer: true, min: 1);
            return;
        }

        if (f == Measures.Sum && !(HasSum && !AnyConserved))
        {
            HandleIndependent(row, Measures.Sum, integer: false, min: 0.01);
            return;
        }

        // Весовой источник со штучными частями: доля штучных «ушла» в штуки и не
        // перераспределяется, поэтому масса частей больше не делится автоматически —
        // каждая масса независима и ограничена доступным остатком массы исходного.
        // Объём, длина, площадь — так же (этап 3, 27.09.2026).
        if (!f.IsMoney && AllowPieceParts && AnyPiecePart())
        {
            HandleMassIndependent(row, f);
            return;
        }

        // Составной источник: масса части ЗАДАЁТСЯ, а не делится (см. AllowMassParts). Своей
        // массы у составного объекта обычно нет, и делить нечего; есть — она и ограничивает.
        if (!f.IsMoney && AllowMassParts)
        {
            HandleMassIndependent(row, f);
            return;
        }

        // Масса (весовой), объём, длина, площадь или номинал (денежный) — делятся с сохранением
        // суммы долей.
        HandleDivide(row, f);
    }

    /// <summary>
    /// СЛОВА ИЗМЕРИТЕЛЯ ДЛЯ СООБЩЕНИЙ: подпись в кавычках, «отрицательной/отрицательным»,
    /// родительный падеж («массы»), винительный («массу»). У перечня измерителей падежей нет —
    /// склоняются здесь; у прежних трёх слова те же, что и раньше.
    /// </summary>
    private static (string Label, string Neg, string Gen, string Acc) Words(Measure m) => m.Code switch
    {
        0 => ("«Количество»", "отрицательным", "количества", "количество"),
        1 => ("«Масса»", "отрицательной", "массы", "массу"),
        2 => ("«Номинал»", "отрицательным", "номинала", "номинал"),
        3 => ("«Объём»", "отрицательным", "объёма", "объём"),
        4 => ("«Длина»", "отрицательной", "длины", "длину"),
        _ => ("«Площадь»", "отрицательной", "площади", "площадь"),
    };

    /// <summary>
    /// Правка ДЕЛИМОЙ меры части: масса у весового объекта, номинал у денежного. Сумма долей
    /// всех частей строго равна мере исходного объекта (для денег — «строго дают начальную
    /// сумму»). Отредактированные части «фиксируются», остаток раскладывается по остальным.
    /// Раньше алгоритм работал только для массы; номинал денежного теперь делится так же.
    /// </summary>
    private void HandleDivide(SplitPartRowViewModel row, Measure f)
    {
        var (label, neg, noun, _) = Words(f);
        var digits = f.Decimals;

        var fixedSet = FixedSet(f);
        var nonFixed = Parts.Where(p => !fixedSet.Contains(p)).ToList();
        var soleNonFixed = nonFixed.Count == 1 && ReferenceEquals(nonFixed[0], row);

        var total = Total(f);
        var otherFixedSum = Parts.Where(p => !ReferenceEquals(p, row) && fixedSet.Contains(p))
            .Sum(p => ParseNum(p.LastOf(f)));
        var maxAllowed = soleNonFixed ? total : Math.Max(0, total - otherFixedSum);

        var parsed = ParseNumOrNull(GetVal(row, f));
        if (!parsed.HasValue)
        {
            ReportInvalidField(row, f, NumericField.InvalidFormatMessage);
            return;
        }

        if (parsed.Value < 0)
        {
            ReportInvalidField(row, f, $"{label} не может быть {neg}.");
            return;
        }

        if (parsed.Value > maxAllowed + 1e-6)
        {
            ReportInvalidField(row, f,
                OperationInputFeedback.ExceedsOriginal);
            return;
        }

        _adjusting = true;
        try
        {
            var v = parsed!.Value;
            if (soleNonFixed && Parts.Count >= 2)
            {
                // Правится последняя неотредактированная строка: сброс всех правок меры,
                // остальные распределяются пропорционально остатку.
                SetVal(row, f, v);
                var others = Parts.Where(p => !ReferenceEquals(p, row)).ToList();
                DistributeProportional(others, f, Math.Max(0, total - v));
                fixedSet.Clear();
                fixedSet.Add(row);
            }
            else
            {
                fixedSet.Add(row);
                SetVal(row, f, v);
                var nf = Parts.Where(p => !fixedSet.Contains(p)).ToList();
                var fixedSum = Parts.Where(p => fixedSet.Contains(p)).Sum(p => ParseNum(p.LastOf(f)));
                DistributeEqual(nf, f, Math.Max(0, total - fixedSum));
            }
        }
        finally
        {
            _adjusting = false;
        }
    }

    /// <summary>Независимое числовое поле части (Количество/Сумма): проверка и установка.</summary>
    private void HandleIndependent(SplitPartRowViewModel row, Measure f, bool integer, double min)
    {
        // Ни количество, ни сумма частей не привязаны к исходному объекту: количество
        // может быть больше (из объекта изъяли несколько мелких частей), сумма
        // назначается свободно. Делится только масса.
        var parsed = ParseNumOrNull(GetVal(row, f));
        var label = f.IsPiece ? "Количество" : f.Field;

        string? err = null;
        if (!parsed.HasValue)
        {
            err = NumericField.InvalidFormatMessage;
        }
        else if (integer && Math.Abs(parsed.Value - Math.Round(parsed.Value)) > 1e-9)
        {
            err = NumericField.IntegerMessage;
        }
        else if (parsed.Value < min)
        {
            err = f == Measures.Qty
                ? NumericField.MinimumQuantityMessage
                : NumericField.GreaterThanZeroMessage;
        }

        if (err is not null)
        {
            ReportInvalidField(row, f, err);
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
    /// Весовой источник: пользователь правит «Количество» части (часть можно сделать штучной).
    /// Проверяем только формат: пусто/0 (часть весовая) либо целое ≥ 1. Второе поле («Массу»)
    /// НЕ очищаем автоматически — иначе при сохранении из незавершённой правки одно значение
    /// стиралось бы молча (как было в «Собрать»). Если заполнены и количество, и масса,
    /// проверка при сохранении попросит убрать одно.
    /// </summary>
    private void HandlePieceToggle(SplitPartRowViewModel row)
    {
        var text = row.QtyField.Value;

        // Пусто или 0 — часть весовая: нормализуем количество к «пусто». Текст сюда не доходит:
        // его ловит HandleEdit (прежде «ошибка» читалась нулём, и поле молча очищалось).
        if (string.IsNullOrWhiteSpace(text) || ParseNum(text) == 0d)
        {
            _adjusting = true;
            try
            {
                SetVal(row, Measures.Qty, 0);
            }
            finally
            {
                _adjusting = false;
            }

            return;
        }

        var parsed = ParseNumOrNull(text);
        if (!parsed.HasValue || parsed.Value < 1 || Math.Abs(parsed.Value - Math.Round(parsed.Value)) > 1e-9)
        {
            ReportInvalidField(row, Measures.Qty,
                NumericField.PositiveIntegerMessage);
            return;
        }

        _adjusting = true;
        try
        {
            SetVal(row, Measures.Qty, (int)Math.Round(parsed.Value, MidpointRounding.AwayFromZero));
        }
        finally
        {
            _adjusting = false;
        }
    }

    /// <summary>
    /// Независимая масса части (весовой источник, когда есть штучные части): проверка и
    /// установка без перераспределения. Ограничение — доступный остаток массы исходного
    /// объекта (сумма масс весовых частей не больше массы исходного).
    /// </summary>
    private void HandleMassIndependent(SplitPartRowViewModel row, Measure f)
    {
        // Измеритель — масса либо любой из новых (объём, длина, площадь): слова — по нему.
        var (label, neg, noun, _) = Words(f);
        var parsed = ParseNumOrNull(GetVal(row, f));
        if (!parsed.HasValue)
        {
            ReportInvalidField(row, f, NumericField.InvalidFormatMessage);
            return;
        }

        if (parsed.Value < 0)
        {
            ReportInvalidField(row, f,
                $"{label} не может быть {neg}.");
            return;
        }

        var srcMass = Total(f);
        var others = Parts.Where(p => !ReferenceEquals(p, row)).Sum(p => ParseNum(GetVal(p, f)));
        var maxAllowed = Math.Max(0d, srcMass - others);

        // У СОСТАВНОГО ОБЪЕКТА БЕЗ СОБСТВЕННОЙ МАССЫ ОГРАНИЧЕНИЯ НЕТ: делить нечего, массу
        // кускам задаёт человек (см. AllowMassParts). Есть масса — она и ограничивает, как
        // у весового источника.
        if ((!AllowMassParts || srcMass > 1e-9) && parsed.Value > maxAllowed + 1e-6)
        {
            ReportInvalidField(row, f,
                OperationInputFeedback.ExceedsOriginal);
            return;
        }

        _adjusting = true;
        try
        {
            SetVal(row, f, parsed.Value);
        }
        finally
        {
            _adjusting = false;
        }
    }


    /// <summary>
    /// Массы не хватает, чтобы каждой части досталось хотя бы 0,0001. Поделить её без
    /// нулевых частей нельзя, поэтому при записи она обнуляется служебной операцией
    /// «Изменить», а все части получают нуль. Окно показывает это заранее: массы частей
    /// нулевые и не правятся. ТО ЖЕ У ОБЪЁМА, ДЛИНЫ, ПЛОЩАДИ (этап 6 «новых измерителей», 02.10.2026;
    /// так пишет и база, см. TooSmallToSplit): доли сравниваются в хранимых единицах измерителя.
    /// </summary>
    private bool Indivisible(Measure m)
        => Has(m) && m.Units(_source.Amounts[m]) > 0 && m.Units(_source.Amounts[m]) < Parts.Count;

    /// <summary>Сбросить правки и разделить каждое числовое поле поровну.</summary>
    private void RecomputeEqual()
    {
        ClearFixed();

        var indivisible = Measures.Conserved.Where(Indivisible).ToList();
        foreach (var p in Parts)
        {
            // Массу штучной части не блокируем: пользователь должен иметь возможность её
            // очистить (проверка «одно поле» при сохранении попросит убрать лишнее).
            // Масса части составного объекта правится всегда (см. AllowMassParts): её задают,
            // а не получают делением. Объём, длина, площадь — как масса (и обнуление за нехваткой
            // долей, этап 6 «новых измерителей», 02.10.2026; так пишет и база, см. SplitObjectElementary).
            foreach (var m in Measures.Conserved)
            {
                p.FieldOf(m).IsReadOnly = AllowMassParts ? false : (!Has(m) || indivisible.Contains(m));
            }
        }

        _adjusting = true;
        try
        {
            // Масса (объём, длина, площадь) делится (сохраняется). Сумма — равный старт (далее
            // правится независимо). Количество — по 1 у каждой части (по числу частей).
            foreach (var m in Measures.Conserved)
            {
                if (!Has(m))
                {
                    continue;
                }

                if (indivisible.Contains(m))
                {
                    foreach (var p in Parts)
                    {
                        SetVal(p, m, 0);
                    }
                }
                else if (AllowPieceParts && AnyPiecePart())
                {
                    // Весовой источник со штучными частями: массу делим только между весовыми
                    // частями; штучные массы не несут (их доля «ушла» в штуки).
                    foreach (var p in Parts.Where(IsPiecePart))
                    {
                        SetVal(p, m, 0);
                    }

                    var weightParts = Parts.Where(p => !IsPiecePart(p)).ToList();
                    if (weightParts.Count > 0)
                    {
                        DistributeEqual(weightParts, m, Total(m));
                    }
                }
                else
                {
                    DistributeEqual(Parts.ToList(), m, Total(m));
                }
            }

            DistributeEqual(Parts.ToList(), Measures.Sum, Total(Measures.Sum));
            // Количество ставим по 1 только у ШТУЧНОГО источника; у весового/денежного его нет
            // (не показываем «ненужные единицы»).
            if (HasQty)
            {
                foreach (var p in Parts)
                {
                    SetVal(p, Measures.Qty, 1);
                }
            }
        }
        finally
        {
            _adjusting = false;
        }

        RecomputeConcomitant(); // новый интерфейс: сопутствующие – по «Числу»

        // Числа частей пересчитаны — вместе с ними и доли труда.
        RefreshPartWork();
    }

    private void DistributeEqual(List<SplitPartRowViewModel> list, Measure f, double remainder)
    {
        if (!Has(f) || list.Count == 0)
        {
            return;
        }

        var n = list.Count;
        if (f.IsPiece)
        {
            var totalInt = (int)Math.Round(remainder, MidpointRounding.AwayFromZero);
            var baseVal = totalInt / n;
            var used = 0;
            for (var i = 0; i < n - 1; i++)
            {
                SetVal(list[i], f, baseVal);
                used += baseVal;
            }

            SetVal(list[n - 1], f, totalInt - used);
        }
        else
        {
            // Сумма хранится с двумя знаками, масса (объём, длина, площадь) — с четырьмя. Делим
            // с той же точностью: иначе доли не сложатся обратно в исходное значение после
            // округления при записи в базу.
            var digits = f.Decimals;
            var share = Math.Round(remainder / n, digits, MidpointRounding.AwayFromZero);
            double used = 0;
            for (var i = 0; i < n - 1; i++)
            {
                SetVal(list[i], f, share);
                used += share;
            }

            SetVal(list[n - 1], f, remainder - used);
        }
    }

    private void DistributeProportional(List<SplitPartRowViewModel> list, Measure f, double remainder)
    {
        if (!Has(f) || list.Count == 0)
        {
            return;
        }

        var basis = list.Select(p => ParseNum(p.LastOf(f))).ToArray();
        var basisSum = basis.Sum();
        if (basisSum <= 1e-9)
        {
            DistributeEqual(list, f, remainder);
            return;
        }

        var n = list.Count;
        if (f.IsPiece)
        {
            var totalInt = (int)Math.Round(remainder, MidpointRounding.AwayFromZero);
            var used = 0;
            for (var i = 0; i < n - 1; i++)
            {
                var v = (int)Math.Round(totalInt * basis[i] / basisSum, MidpointRounding.AwayFromZero);
                SetVal(list[i], f, v);
                used += v;
            }

            SetVal(list[n - 1], f, totalInt - used);
        }
        else
        {
            // Сумма хранится с двумя знаками, масса (объём, длина, площадь) — с четырьмя. Делим
            // с той же точностью: иначе доли не сложатся обратно в исходное значение после
            // округления при записи в базу.
            var digits = f.Decimals;
            double used = 0;
            for (var i = 0; i < n - 1; i++)
            {
                var v = Math.Round(remainder * basis[i] / basisSum, digits, MidpointRounding.AwayFromZero);
                SetVal(list[i], f, v);
                used += v;
            }

            SetVal(list[n - 1], f, remainder - used);
        }
    }

    /// <summary>
    /// Есть неверный ввод (проверка «по изменению значения» отложила указание на ошибку).
    /// Ставится СИНХРОННО в <see cref="ReportInvalidField"/>, поэтому окно, зафиксировав правку
    /// перед сохранением (<c>CommitEdit</c>), успевает увидеть флаг и не записывать — иначе
    /// значение молча «исправлялось» и сохранялось без сообщения.
    /// </summary>
    public bool HasInvalid { get; private set; }


    /// <summary>
    /// ПОКАЗАТЬ ЗАПИСЬ, В КОТОРОЙ НАШЛАСЬ ОШИБКА. Нужно только в режиме ФОРМЫ: там на экране
    /// одна запись, и общий возврат курсора (EditFlow.FocusInvalid) ошибочного поля попросту
    /// не находит — оно принадлежит другой, скрытой записи. В таблице видны все сразу, и
    /// делать ничего не надо.
    ///
    /// true — запись переключили: таблицу-форму придётся перепривязать, и курсор ставить
    /// уже после этого.
    /// </summary>
    public bool ShowInvalidRecord()
    {
        if (!PartsIsFormMode)
        {
            return false;
        }

        for (var i = 0; i < Parts.Count; i++)
        {
            if (Parts[i].FormFields.Any(f => f.Invalid))
            {
                if (ReferenceEquals(Parts[i], PartCurrent))
                {
                    return false;   // и так показана
                }

                MovePart(i);
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public void RefreshWorkTime()
    {
        var show = AL.Services.UserSettings.Current.ShowWorkTime;

        foreach (var f in _beforeLaborFields ?? Array.Empty<FieldEntry>())
        {
            var at = BeforeFields.IndexOf(f);
            if (show && at < 0)
            {
                BeforeFields.Add(f);   // последними, как и при построении
            }
            else if (!show && at >= 0)
            {
                BeforeFields.RemoveAt(at);
            }
        }

        foreach (var p in Parts)
        {
            p.ShowWorkRow(show);
        }

        Labour.SetVisible(show);
        RefreshPartWork();
    }

    /// <summary>Снять пометки ошибок перед новой попыткой записи (зовётся окном в OnOk).</summary>
    public void ClearInvalid()
    {
        HasInvalid = false;
        foreach (var p in Parts)
        {
            foreach (var m in Measures.All)
            {
                p.FieldOf(m).Invalid = false;
            }

            p.NameField.Invalid = false;
        }
    }

    /// <summary>
    /// Идёт фиксация правок перед сохранением. В этом режиме неверное значение НЕ
    /// откатывается к прежнему (иначе ввод пользователя затирался бы, а курсор не находил
    /// ошибочную ячейку) — оно остаётся на месте и лишь помечается ошибочным; сообщение
    /// показывается один раз в <see cref="FinishSaveCommit"/>.
    /// </summary>
    private bool _saveCommitting;
    private string? _saveMessage;
    private FieldEntry? _saveField;

    /// <summary>
    /// Начать фиксацию правок перед сохранением. ВАЖНО: окно зовёт это на
    /// PreviewMouseLeftButtonDown кнопки — ДО того, как ячейка потеряет фокус (у числовых
    /// столбцов привязка UpdateSourceTrigger=LostFocus, и уход фокуса на кнопку иначе успел бы
    /// откатить значение раньше, чем включился режим сохранения). Идемпотентно: повторный
    /// вызов из OnOk ничего не делает, чтобы не стереть уже проставленные пометки.
    /// </summary>
    public void BeginSaveCommit()
    {
        if (_saveCommitting)
        {
            return;
        }

        _saveCommitting = true;
        _saveMessage = null;
        _saveField = null;
        ClearInvalid();
    }

    /// <summary>
    /// Завершить фиксацию: показать отложенное сообщение (если был неверный ввод) и вернуть,
    /// была ли ошибка. При ошибке окно не сохраняет; курсор на ошибочную ячейку вернёт общий
    /// механизм при перезагрузке окна (значение сохранено, пометка стоит).
    /// </summary>
    public bool FinishSaveCommit()
    {
        _saveCommitting = false;
        _inputFeedback.CompletePending();
        if (_saveMessage is not null && _saveField is not null)
        {
            var message = _saveMessage;
            var field = _saveField;
            _saveMessage = null;
            _saveField = null;
            _inputFeedback.Show(_dialog, field, message);
        }
        return HasInvalid;
    }

    private void ReportInvalidField(SplitPartRowViewModel row, Measure f, string message)
    {
        HasInvalid = true;
        var field = row.FieldOf(f);
        _inputFeedback.Begin(field, message);
        if (_saveCommitting)
        {
            _saveMessage ??= message;
            _saveField ??= field;
            return;
        }
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            _inputFeedback.Show(_dialog, field, message)), System.Windows.Threading.DispatcherPriority.Background);
    }

    private HashSet<SplitPartRowViewModel> FixedSet(Measure f) => _fixed[f.Code];

    /// <summary>Есть ли у исходного объекта показатель измерителя (не ноль).</summary>
    private bool Has(Measure f) => _has[f.Code];

    /// <summary>Числа исходного объекта — по измерителю (пусто — ноль).</summary>
    private double Total(Measure f) => (double)_source.Amounts.Value(f);

    /// <summary>
    /// ПАРА «ИСХОДНОЕ → ЧАСТЬ» ПРИ РАЗРЕЗАНИИ (решение пользователя, 13.10.2026): часть с новым названием в другом измерителе,
    /// связанном с исходным через количество (шкаф → доски кг, сыр кг → кусочки шт), даёт коэффициент пары = величина части ÷
    /// израсходованная на неё величина исходного. Израсходовано – собственная величина исходного за вычетом частей в том же
    /// измерителе (остатка под прежним названием и прочих). Такая часть должна быть одна – иначе неизвестно, сколько исходного
    /// ушло на каждую, и пары не пишутся. «Разделить» пар не пишет: деление кучи – не превращение.
    /// </summary>
    private void StageCutPairs(string sourceName, IReadOnlyList<SplitPartInput> parts)
    {
        var own = Measures.ByCodeOrNull(_repo.MeasureOfObjectName(sourceName)) ?? _source.Amounts.FirstNonZero();
        if (own is not { IsMoney: false } || sourceName.Length == 0)
        {
            return;
        }

        var other = new List<(SplitPartInput Part, Measure Measure, Factor Kind)>();
        var sameMeasure = 0d;
        foreach (var p in parts)
        {
            var name = (p.Name ?? string.Empty).Trim();
            var m = (string.Equals(name, sourceName, StringComparison.CurrentCultureIgnoreCase)
                        ? own
                        : Measures.ByCodeOrNull(_repo.MeasureOfObjectName(name))) ?? p.Amounts.FirstNonZero();
            if (m is null)
            {
                continue;
            }

            if (m == own && !(own.IsPiece && !string.Equals(name, sourceName, StringComparison.CurrentCultureIgnoreCase)))
            {
                sameMeasure += (double)p.Amounts.Value(m);
            }
            else if (!string.Equals(name, sourceName, StringComparison.CurrentCultureIgnoreCase)
                     && (m == own ? Factors.QtyQty : Factors.PairBetween(own, m)) is { } kind)
            {
                other.Add((p, m, kind));
            }
        }

        // У штучного исходного в «том же измерителе» – только остаток под прежним названием: новые штучные части – К↔К.
        var consumed = Total(own) - sameMeasure;
        if (other.Count != 1 || consumed <= 1e-12)
        {
            return;
        }

        var (part, measure, pairKind) = other[0];
        if (_autoNames.Contains(part.Name.Trim()))
        {
            return;   // название части предложено окном – коэффициента нет (решение пользователя, 22.10.2026)
        }

        var value = (double)part.Amounts.Value(measure) / consumed;
        if (value > 0d)
        {
            _repo.StagePairFactor(_sourceId, sourceName, part.Name.Trim(), pairKind, value);
        }
    }

    // ==================== ПОКАЗ ПЕРЕСЧЁТА ====================
    //
    // ЧТО ЗА БЕДА. Правишь количество одной части – система пересчитывает «плавающую»
    // последнюю (а с нею массы и суммы всех частей) и только потом выполняет операцию. По
    // экрану это незаметно: число меняется молча, и человек не видит, ЧТО именно ушло в базу
    // (замечено пользователем). Вешать пересчёт на движение мыши нельзя – мышь об уходе из
    // ячейки ничего не сообщает; на каждое нажатие клавиши тоже: набирая «12», на первом знаке
    // получишь «1», а набирая «05» – сообщение об ошибке посреди набора.
    //
    // ЧТО СДЕЛАНО. Пересчёт остался прежним, но стал ВИДНЫМ: пересчитанные ячейки окно мигает
    // подсветкой. Модель только называет их, мигание – дело окна.

    /// <summary>
    /// Система пересчитала ячейки: (номер части в списке, имя поля строки – «QtyField»,
    /// «MassField», «SumField»). Имя поля – то же, что в привязке столбца таблицы, по нему
    /// окно и находит нужный столбец.
    /// </summary>
    public event Action<IReadOnlyList<(int Part, string Field)>>? Recalculated;

    private readonly List<(int Part, string Field)> _recalculated = new();

    /// <summary>Идёт обработка правки пользователя – только тогда и собираем пересчитанное.</summary>
    private bool _watchRecalc;

    /// <summary>Ячейка, которую правил САМ пользователь: её не мигаем – он её и так видит.</summary>
    private SplitPartRowViewModel? _editedRow;

    private Measure? _editedField;

    /// <summary>Запомнить ячейку, если система МЕНЯЕТ в ней значение (и не по просьбе окна).</summary>
    private void NoteRecalculated(SplitPartRowViewModel p, Measure f, string text)
    {
        if (!_watchRecalc
            || (ReferenceEquals(p, _editedRow) && f == _editedField)
            || string.Equals(p.FieldOf(f).Value, text, StringComparison.Ordinal))
        {
            return;
        }

        var at = Parts.IndexOf(p);
        if (at >= 0)
        {
            // Имя поля — по перечню измерителей («QtyField», «VolumeField» …).
            // Новый интерфейс: видно только «Число» – и только у измерителя выбранной единицы.
            if (p.UnitMeasure is not null)
            {
                if (p.UnitMeasure == f)
                {
                    _recalculated.Add((at, nameof(SplitPartRowViewModel.UnitNumberField)));
                }

                return;
            }

            _recalculated.Add((at, SplitPartRowViewModel.FieldNameOf(f)));
        }
    }

    private static string GetVal(SplitPartRowViewModel p, Measure f) => p.FieldOf(f).Value;

    private void SetVal(SplitPartRowViewModel p, Measure f, double v)
    {
        if (_inputFeedback.IsInvalid(p.FieldOf(f))) return;
        _inputFeedback.Reset(p.FieldOf(f));
        var text = f.IsPiece
            ? FmtInt((int)Math.Round(v, MidpointRounding.AwayFromZero))
            : f.IsMoney
                ? FmtMoney((decimal)v)
                : FmtDouble(v);

        NoteRecalculated(p, f, text);
        p.FieldOf(f).Value = text;
        p.SetLast(f, text);
    }

    /// <summary>Показ величины по измерителю: количество целым, номинал с копейками, прочие — четыре знака.</summary>
    private static string Fmt(Measure m, decimal? v)
        => m.IsPiece
            ? FmtInt(v is null ? null : decimal.ToInt32(Math.Round(v.Value, 0, MidpointRounding.AwayFromZero)))
            : m.IsMoney
                ? FmtMoney(v)
                : FmtDouble(v is null ? null : (double)v.Value);

    // ==================== ОШИБКА → КУРСОР НА ОШИБОЧНОЕ ЗНАЧЕНИЕ ====================
    //
    // ОБЩЕЕ ПРАВИЛО (решение пользователя): после сообщения курсор стоит на неладном значении
    // (см. FieldFocus). У этого окна свой путь уже был: поле, помеченное FieldEntry.Invalid,
    // курсор находит сам (EditFlow.FocusInvalid) — такие проверки не трогаем, лишь показываем
    // перед сообщением НУЖНУЮ ЧАСТЬ: в форме видна одна, и поля прочих окну не видны.
    // Сообщения без пометки называют поле сами.

    /// <summary>Сообщение и просьба поставить курсор в поле. Всегда false — для «return Fail(…)».</summary>
    private bool Fail(string message, FieldEntry? field) => OperationInputFeedback.Fail(_dialog, message, field);

    /// <summary>Поле нижней таблицы по имени (null — нет такого).</summary>
    private FieldEntry? FieldNamed(string name) => Fields
        .FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Показать часть перед сообщением о ней — и ярлык «Стало», где части стоят.</summary>
    private void ShowPart(SplitPartRowViewModel? part)
    {
        var i = part is null ? -1 : Parts.IndexOf(part);
        if (i >= 0)
        {
            MovePart(i);
        }

        ActiveTab = 1;
    }

    /// <summary>Часть по названию (n-я из одноимённых; null — нет такой).</summary>
    private SplitPartRowViewModel? PartNamed(string name, int skip = 0) => Parts
        .Where(p => string.Equals(p.NameField.Value.Trim(), name, StringComparison.OrdinalIgnoreCase))
        .Skip(skip)
        .FirstOrDefault();

    public bool TryCommit()
    {
        if (!_inputFeedback.CanCommit(_dialog)) return false;
        if (!TextLengthRule.Validate(_dialog, BeforeFields, Fields, Parts.SelectMany(row => row.FormFields))) return false;
        using var tool = Labour.UseTool();
        // С ЧИСТОГО ЛИСТА: старые пометки «неверно» снимаем — и у частей, и у свойств операции,
        // и у «Работы выполнена» (см. InvalidMarks).
        ClearInvalid();
        InvalidMarks.Clear(Fields, BeforeFields, new[] { Labour.Field });

        string Get(string n) => Fields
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

        if (!OperationTimeRule.ValidateRegistration(_repo, new[] { _sourceId }, regDate, _dialog, FieldNamed(FRegTime))) return false;

        if (regDate > now)
        {
            return Fail("Момент регистрации не может быть позже текущего момента.", FieldNamed(FRegTime));
        }

        // ВЛОЖЕННЫЙ В ЭТОЙ ОПЕРАЦИИ ТРУД (строка «Работа выполнена») — читаем до записи: ошибка в
        // числе должна остановить операцию, а не пропасть молча. Денежному объекту труд относится
        // в общем порядке (прежний запрет снят, решение пользователя, 30.09.2026).
        if (!Labour.TryRead(out var addedWork, out var workError))
        {
            // Ярлык переключать не нужно: нижняя таблица стои́т ПОД ярлыками и видна
            // всегда — помеченную ячейку пользователь увидит сразу.
            return OperationInputFeedback.Fail(_dialog, workError ?? "Ошибочное значение трудового времени.", Labour.Field);
        }

        if (!Labour.ToolChanged && CorrectionOperationId is int original && _originalInputs?.IsTextOnly(opTime, addedWork, CorrectionInputs()) == true)
        {
            try
            {
                LatestOperationEdit.SaveText(_repo, original, Get(FComment), Fields, Collect, CorrectionInitiator);
                return true;
            }
            catch (Exception ex)
            {
                _dialog.ShowError($"Не удалось записать исправление. {ex.Message}");
                return false;
            }
        }

        // Общее правило: операция с объектом всегда позже его поступления.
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

        // ТЕКСТ В ЧИСЛОВОМ ПОЛЕ ЧАСТИ — НЕДОПУСТИМЫЙ ФОРМАТ (тест пользователя № 16, 14.09.2026).
        // Правка ячейки ловит его сама; здесь — страховка на случай, когда значение попало в поле
        // мимо неё (иначе оно тихо прочиталось бы нулём).
        foreach (var part in Parts)
        {
            if (ObjectNumericRule.FirstBad(Measures.All.Select(part.FieldOf).ToArray()) is { } badField)
            {
                ShowPart(part);
                badField.Invalid = true;
                return Fail(ObjectNumericRule.FormatMessage(badField.Name, badField.Value), badField);
            }
        }

        var expensePhaseValues = Collect("phaseExpense");
        var incomePhaseValues = Collect("phaseIncome");
        var operationValues = Collect("operation");
        var comment = Get(FComment).Trim();
        var commentOrNull = comment.Length == 0 ? null : comment;

        try
        {
            {
                // РАЗРЕЗАНИЕ ВСЕГДА ОДНО И ТО ЖЕ — произвольное деление объекта на части.
                // Составной источник особого пути НЕ имеет: разрезание не разборка, структура
                // при нём теряется безвозвратно, и части получаются ЭЛЕМЕНТАРНЫМИ (признаки
                // «Составной»/«Сложный» снимает репозиторий). Прежняя «отмена соединения»
                // (SplitObjectComposite) была ошибочной и удалена.
                // «Разделить»: сумма количеств частей должна равняться количеству объекта,
                // у каждой части — не меньше 1, частей не больше количества.
                if (_byCount && !ValidateCountSplit())
                {
                    return false;
                }

                // Названия валют — одним запросом на все части (соединение с базой дорогое).
                var currencyNames = _repo.GetCurrencyObjectNames();

                var parts = new List<SplitPartInput>();
                foreach (var p in Parts)
                {
                    var name = p.NameField.Value.Trim();
                    if (name.Length == 0)
                    {
                        p.NameField.Invalid = true;
                        ShowPart(p);
                        _dialog.ShowMessage("У каждой части должно быть название.");
                        return false;
                    }

                    // Валюта — только номинал. Часть наследует тип источника, и тип берётся
                    // по тому же приоритету, что ниже (количество → масса → номинал): денежной
                    // часть выходит ТОЛЬКО когда у источника нет ни количества, ни массы.
                    // Проверять по одному HasSum нельзя: у сплава номинал может стоять рядом
                    // с массой, и денежным он от этого не становится.
                    var curErr = ObjectNumericRule.ValidateCurrencyName(
                        currencyNames, name, isMoney: !HasQty && !AnyConserved);
                    if (curErr is not null)
                    {
                        p.NameField.Invalid = true;
                        ShowPart(p);
                        _dialog.ShowMessage(curErr);
                        return false;
                    }

                    // Часть НАСЛЕДУЕТ тип исходного объекта (правила: ровно одно числовое
                    // поле; штучный/весовой/денежный при разрезании не смешиваются, деньги
                    // не превращаются в штучные и наоборот). Пишем только «родное» поле
                    // источника, остальные — 0/пусто. Приоритет как у определения типа:
                    // количество → масса → номинал.
                    // ВЕЛИЧИНЫ ЧАСТИ — ПО ВСЕМ ИЗМЕРИТЕЛЯМ (этап 3, 27.09.2026): прежняя тройка
                    // считается прежним правилом, объём, длина и площадь — как масса.
                    Amounts amounts;
                    var pq = (int)Math.Round(ParseNum(p.QtyField.Value), MidpointRounding.AwayFromZero);
                    // Заполненные сохраняющие показатели части (масса, объём, длина, площадь).
                    var filled = Measures.Conserved.Where(m => ParseNum(p.FieldOf(m).Value) > 0d).ToList();
                    decimal ValueOf(Measure m) => (decimal)ParseNum(p.FieldOf(m).Value);

                    if (HasQty && AllowMassParts)
                    {
                        // СОСТАВНОЙ ИСТОЧНИК: часть выходит штучной ЛИБО весовой (объёмной,
                        // протяжённой, плоской) — как решил человек (просьба 10.09.2026, см.
                        // AllowMassParts). Правило Системы прежнее: ровно одно числовое поле.
                        if (pq > 0 && filled.Count > 0)
                        {
                            p.QtyField.Invalid = true;
                            p.FieldOf(filled[0]).Invalid = true;
                            ShowPart(p);
                            return Fail($"У части «{name}» заполнены и «Количество», и {Words(filled[0]).Label}. Оставьте только одно числовое поле.",
                                p.FieldOf(filled[0]));
                        }

                        if (filled.Count > 1)
                        {
                            p.FieldOf(filled[0]).Invalid = true;
                            p.FieldOf(filled[1]).Invalid = true;
                            ShowPart(p);
                            return Fail($"У части «{name}» заполнены и {Words(filled[0]).Label}, и {Words(filled[1]).Label}. Оставьте только одно числовое поле.",
                                p.FieldOf(filled[1]));
                        }

                        amounts = filled.Count > 0
                            ? Amounts.Of(0, null, null).With(filled[0], ValueOf(filled[0]))
                            : Amounts.Of(Math.Max(1, pq), null, null);
                    }
                    else if (HasQty)     // штучный источник → штучные части
                    {
                        // Сопутствующие показатели (масса, номинал, объём, длина, площадь) — как
                        // показаны в окне: при «Разделить» в доле количества, при «Разрезать» —
                        // как поделил пользователь (пусто — показателя нет).
                        amounts = Amounts.Of(Math.Max(1, pq), null, null);
                        foreach (var m in Measures.All.Where(m => !m.IsPiece && Has(m)))
                        {
                            var v = ValueOf(m);
                            amounts = amounts.With(m, v == 0m ? null : v);
                        }
                    }
                    else if (AnyConserved)    // весовой (объёмный, …) источник → такие же части (количество 0)
                    {
                        // Часть можно сделать штучной, задав ей «Количество»: тогда пишем
                        // количество, а масса пуста (одно числовое поле). Иначе — весовая часть.
                        var main = MainConserved!;

                        // Ровно одно числовое поле на часть: если заполнены и количество, и
                        // масса — просим убрать одно (значения НЕ очищаем молча).
                        if (AllowPieceParts && pq > 0 && filled.Count > 0)
                        {
                            p.QtyField.Invalid = true;
                            p.FieldOf(filled[0]).Invalid = true;
                            ShowPart(p);
                            return Fail($"У части «{name}» заполнены и «Количество», и {Words(filled[0]).Label}. Оставьте только одно числовое поле.",
                                p.FieldOf(filled[0]));
                        }

                        if (AllowPieceParts && pq > 0)
                        {
                            amounts = Amounts.Of(pq, null, null);
                        }
                        else
                        {
                            amounts = Amounts.Of(0, null, null);
                            foreach (var m in Measures.Conserved.Where(Has))
                            {
                                amounts = amounts.With(m, ValueOf(m));
                            }

                            if (amounts.Value(main) <= 0m)
                            {
                                p.FieldOf(main).Invalid = true;
                                ShowPart(p);
                                return Fail(NumericField.GreaterThanZeroMessage, p.FieldOf(main));
                            }
                        }
                    }
                    else                  // денежный источник → денежные части (количество 0)
                    {
                        var sum = (decimal)ParseNum(p.SumField.Value);
                        // «Хватает копеек»: номинал делится на любое число частей, пока каждой
                        // достаётся хотя бы копейка (0,01). Ноль/минус — частей больше, чем копеек.
                        if (sum < 0.01m)
                        {
                            p.SumField.Invalid = true;
                            ShowPart(p);
                            return Fail("Уменьшите число частей.", p.SumField);
                        }

                        amounts = Amounts.Of(0, null, sum);
                    }

                    // ЧАСТЬ В ДРУГОМ ИЗМЕРИТЕЛЕ – ТОЛЬКО ПРИ ПРЯМОЙ ПАРЕ КОЭФФИЦИЕНТА (решение пользователя,
                    // 01.10.2026): объём, длина и площадь между собой не переводятся. Собственный
                    // измеритель исходного – по эталону названия («Фт»). То же – в базе.
                    var ownMeasure = Measures.ByCodeOrNull(_repo.MeasureOfObjectName(_source.Name))
                                     ?? _source.Amounts.FirstNonZero();
                    if (ownMeasure is not null && MeasureConversion.ResultMeasure(amounts) is { } partMeasure
                        && !MeasureConversion.Joins(ownMeasure, _source.Amounts, partMeasure))
                    {
                        p.FieldOf(partMeasure).Invalid = true;
                        ShowPart(p);
                        _dialog.ShowMessage(MeasureConversion.PartMessage(name, _source.Name, ownMeasure, partMeasure));
                        return false;
                    }

                    parts.Add(SplitPartInput.Of(name, amounts));
                }

                // Весовой источник со штучными частями: их доля «уходит» в штуки, поэтому
                // суммарная масса весовых частей должна быть СТРОГО МЕНЬШЕ массы исходного
                // (равенство означало бы, что штучные части не забрали массы).
                if (AllowPieceParts && parts.Any(p => (p.Quantity ?? 0) > 0))
                {
                    // По определяющему сохраняющему измерителю источника: масса у весового, объём у
                    // объёмного и т. д. (этап 3, 27.09.2026).
                    var main = MainConserved!;
                    var srcMass = Total(main);
                    var weightSum = parts.Where(p => (p.Quantity ?? 0) == 0).Sum(p => (double)p.Amounts.Value(main));
                    if (weightSum >= srcMass - 1e-9)
                    {
                        // Пометить весовые части — курсор вернётся на первую из них.
                        foreach (var wp in Parts.Where(r => !IsPiecePart(r)))
                        {
                            wp.FieldOf(main).Invalid = true;
                        }

                        ShowPart(Parts.FirstOrDefault(r => !IsPiecePart(r)));
                        return Fail(NumericField.ExceedsOriginalMessage,
                            Parts.FirstOrDefault(r => !IsPiecePart(r))?.FieldOf(main));
                    }
                }

                // Название исходного объекта может сохранить не более одной части — иначе
                // одноимённые части неотличимы от исходного (и могут склеиться с ним обратно).
                var srcName = _source.Name.Trim();
                var sameName = parts
                    .Where(p => string.Equals(p.Name.Trim(), srcName, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (srcName.Length > 0 && sameName.Count > 1)
                {
                    // Неладна ВТОРАЯ одноимённая часть: первой имя исходного положено.
                    var second = PartNamed(srcName, skip: 1);
                    ShowPart(second);
                    return Fail(
                        $"Название исходного объекта «{srcName}» допускается только "
                            + $"для одной части – остальным задайте другие названия.", second?.NameField);
                }

                // ДВЕ ЧАСТИ С ОДНИМ НОВЫМ НАЗВАНИЕМ — ТОЖЕ НЕЛЬЗЯ (решение пользователя, 11.09.2026):
                // одноимённые объекты Система считает одним и тем же, и делить объект на «Половину»
                // и «Половину» — противоречие. Неладна ВТОРАЯ из одноимённых частей.
                var repeated = parts
                    .Select(p => p.Name.Trim())
                    .Where(n => n.Length > 0)
                    .GroupBy(n => n, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault(g => g.Count() > 1);
                if (repeated is not null)
                {
                    var twin = PartNamed(repeated.Key, skip: 1);
                    ShowPart(twin);
                    return Fail(
                        $"Название «{repeated.Key}» уже задано другой части – дайте этой части другое название.",
                        twin?.NameField);
                }

                // РАЗРЕЗАНИЕ СОСТАВНОГО — ТОЛЬКО С НОВЫМИ НАЗВАНИЯМИ (решение пользователя,
                // 11.09.2026). Составной объект при разрезании теряет структуру, и части выходят
                // элементарными; название же исходного закреплено за составным, и под ним
                // элементарного объекта быть не может. «Разделить по количеству» структуры не
                // трогает — там прежнее название по-прежнему можно оставить.
                if (!_byCount && _source.Composite && srcName.Length > 0 && sameName.Count > 0)
                {
                    var keeps = PartNamed(srcName);
                    ShowPart(keeps);
                    return Fail(
                        $"Составной объект при разрезании теряет структуру, поэтому части получают новые "
                            + $"названия: название «{srcName}» оставить нельзя.", keeps?.NameField);
                }

                // У части с названием исходного объекта Количество/Сумма не больше исходного.
                if (srcName.Length > 0 && sameName.Count == 1)
                {
                    var one = sameName[0];
                    var oneRow = PartNamed(srcName);
                    // Ограничение по количеству — только для ШТУЧНОГО источника. У весового
                    // источника количества нет (0), а часть могла стать штучной (её количество
                    // новое и с исходным «0» сравнивать нельзя).
                    if (HasQty && (one.Quantity ?? 0) > (int)Total(Measures.Qty))
                    {
                        ShowPart(oneRow);
                        return Fail(
                            OperationInputFeedback.ExceedsOriginal,
                            oneRow?.QtyField);
                    }

                    if ((one.Sum ?? 0m) > (decimal)Total(Measures.Sum))
                    {
                        ShowPart(oneRow);
                        return Fail(
                            OperationInputFeedback.ExceedsOriginal,
                            oneRow?.SumField);
                    }
                }

                // Новое название части → завести объект в справочнике со свойствами
                // (проверенным путём «Добавить»). Существующее — не трогаем. Репозиторий
                // затем найдёт запись по имени (алгоритм «Разделить» не меняется).
                // ЗАВЕДЁННЫЕ ЗДЕСЬ имена передаём операции: в справочнике они уже есть, но
                // для ЦЕНЫ это названия новые (правила «в» и «г»).
                var createdNames = new List<string>();
                foreach (var p in Parts)
                {
                    if (_catalog.EnsureRecord(p.NameField.Value, p.CatalogProps) is string made)
                    {
                        createdNames.Add(made);
                    }
                }

                var sourceName = _repo.GetObjectsInfo(new[] { _sourceId }).FirstOrDefault()?.Name ?? string.Empty;
                if (!_byCount && UserSettings.Current.AutoFactors && !(_source.Planned || opTime > regDate))
                {
                    StageCutPairs(sourceName.Trim(), parts);
                }

                _repo.SplitObjectElementary(_sourceId, parts, regDate, opTime, commentOrNull,
                    expensePhaseValues, incomePhaseValues, operationValues, createdNames,
                    byCount: _byCount, addedWork: addedWork, CorrectionOperationId, CorrectionInitiator);

                // КАРТИНКА ИСХОДНОГО – ЧАСТЯМ БЕЗ СВОЕЙ (решение пользователя, 11.10.2026).
                foreach (var p in Parts)
                {
                    AL.Services.ObjectPictures.CopyIfMissing(sourceName, p.NameField.Value);
                }
            }

            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось разделить объект. {ex.Message}");
            return false;
        }
        finally
        {
            // Отложенное (названия, Рв на полученное) – только этой попытке записи (решение пользователя, 08.10.2026: всё действие – одной транзакцией).
            _repo.DiscardStaged();
        }
    }

    /// <summary>Проверка деления по количеству перед записью.</summary>
    private bool ValidateCountSplit()
    {
        var total = (int)Total(Measures.Qty);
        var sum = 0;
        foreach (var p in Parts)
        {
            var q = (int)System.Math.Round(ParseNum(p.QtyField.Value), MidpointRounding.AwayFromZero);
            if (q < 1)
            {
                p.QtyField.Invalid = true;
                ShowPart(p);
                return Fail(NumericField.MinimumQuantityMessage, p.QtyField);
            }

            sum += q;
        }

        if (Parts.Count > total)
        {
            return Fail(NumericField.ExceedsOriginalMessage, Parts.FirstOrDefault()?.QtyField);
        }

        if (sum != total)
        {
            // Неладна сумма, а не одно число: правку начинают с первого ПРАВИМОГО количества
            // (последняя часть «плавающая», её количество заперто — см. RecomputeCountEqual).
            var first = Parts.FirstOrDefault(r => !r.QtyField.IsReadOnly);
            ShowPart(first);
            return Fail(NumericField.EqualOriginalMessage, first?.QtyField);
        }

        return true;
    }

    private List<PhaseValueData> Collect(string group) => Fields
        .Where(f => f.FieldGroup == group && f.SourceFieldId is int && !string.IsNullOrWhiteSpace(f.Value))
        .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value.Trim()))
        .ToList();

    // ==================== Формат/разбор ====================

    /// <summary>Отформатированное число для сообщения.</summary>
    private static string ShownNumber(double value, int digits)
        => Math.Round(value, digits).ToString(CultureInfo.CurrentCulture);

    private double ParseNum(string? s)
    {
        if (string.IsNullOrWhiteSpace(s))
        {
            return 0;
        }

        s = s.Trim().Replace(',', '.');
        return double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }

    /// <summary>То же, но «не число» отличается от нуля.</summary>
    private double? ParseNumOrNull(string? s)
    {
        if (string.IsNullOrWhiteSpace(s))
        {
            return 0;
        }

        s = s.Trim().Replace(',', '.');
        return double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var v)
            ? v
            : (double?)null;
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
