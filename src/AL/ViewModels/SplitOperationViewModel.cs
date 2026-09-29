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
/// Встроенное окно «Разрезать объект» с ярлыками «Было»/«Стало». «Было» — разделяемый
/// объект (просмотр). «Стало» — части и свойства фаз/операции. Составной объект
/// разделяется отменой соединения (части — исходные объекты, просмотр). Элементарный
/// делится на 2+ частей. Масса делится и перераспределяется автоматически (сумма масс
/// частей строго равна массе исходного): любую строку можно править, правки запоминаются,
/// при правке последней неотредактированной — сброс и пропорциональное распределение.
/// Количество и Сумма — независимые у каждой части (Количество — целое ≥ 1; Сумма — ≥ 0);
/// у части с названием исходного объекта они не больше, чем у исходного. Ошибочный ввод
/// (отрицательное, больше допустимого, нечисло) откатывается к прежнему значению.
/// </summary>
public sealed partial class SplitOperationViewModel : ObservableObject, IWorkTimeAware
{
    public const string DateFormat = "dd-MM-yyyy HH:mm";
    public const string FRegTime = "Момент регистрации";
    public const string FOpTime = "Момент операции";
    public const string FComment = "Комментарий";

    private enum NumField { Qty, Mass, Sum }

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
    private bool _hasQty, _hasMass, _hasSum;
    private bool _adjusting;

    /// <summary>
    /// Режим «Разделить»: делится КОЛИЧЕСТВО (у каждой части своё, сумма количеств равна
    /// исходному), а масса и сумма — пропорционально количеству и НЕ правятся. По умолчанию
    /// false — обычное «Разрезать» (делится масса).
    /// </summary>
    private readonly bool _byCount;

    private readonly HashSet<SplitPartRowViewModel> _fixedQty = new();
    private readonly HashSet<SplitPartRowViewModel> _fixedMass = new();
    private readonly HashSet<SplitPartRowViewModel> _fixedSum = new();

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

    public string HeaderText => "2. " + (_byCount
        ? "Разделить объект по количеству"
        : "Разрезать объект на части");

    /// <summary>
    /// НАДПИСЬ КНОПКИ — ПО ОПЕРАЦИИ, А НЕ ПО ОКНУ (замечено пользователем). Окно одно на две
    /// операции, и постоянное «Разрезать» обещало в «Разделить по количеству» не то действие.
    /// </summary>
    public string CommitText => _byCount ? "Разделить" : "Разрезать";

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
    /// </summary>
    private bool AllowPieceParts => IsElementary && _hasMass && !_hasQty && !_byCount;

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

    [RelayCommand(CanExecute = nameof(CanGoBackPart))] private void FirstPart() => MovePart(0);
    [RelayCommand(CanExecute = nameof(CanGoBackPart))] private void PrevPart() => MovePart(_partIndex - 1);
    [RelayCommand(CanExecute = nameof(CanGoForwardPart))] private void NextPart() => MovePart(_partIndex + 1);
    [RelayCommand(CanExecute = nameof(CanGoForwardPart))] private void LastPart() => MovePart(Parts.Count - 1);

    private void MovePart(int index)
    {
        if (Parts.Count == 0)
        {
            PartCurrent = null;
            OnPropertyChanged(nameof(PartPosition));
            NotifyNavPart();
            return;
        }

        _partIndex = Math.Clamp(index, 0, Parts.Count - 1);
        PartCurrent = Parts[_partIndex];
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
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось считать информацию об объекте.\n{ex.Message}");
            return false;
        }

        if (src is null)
        {
            _dialog.ShowMessage("Объект не найден.");
            return false;
        }

        if (!src.Available)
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

        _hasQty = (src.Quantity ?? 0) != 0;
        _hasMass = src.Mass is not null && src.Mass.Value != 0d;
        _hasSum = src.Sum is not null && src.Sum.Value != 0m;

        BuildBeforeFields();
        BuildCharacteristics();

        BuildElementaryParts();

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
            IconValue = ObjectNumericRule.IsCurrencyName(CurrencyNames, _source.Name)
                ? 2
                : ((_source.Quantity ?? 0) != 0 ? 0 : ((_source.Mass ?? 0d) != 0d ? 1 : ((_source.Sum ?? 0m) != 0m ? 2 : 0)))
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
        // перевода «К→М»/«М→К» (см. PriceCatalog). Задают и правят их только в самом
        // справочнике объектов; операция ими не распоряжается.
        foreach (var kv in _source.CatalogFields)
        {
            if (AL.Data.PriceCatalog.IsService(kv.Key))
            {
                continue;
            }

            BeforeFields.Add(new FieldEntry { Name = kv.Key, Value = kv.Value, IsReadOnly = true });
        }

        BeforeFields.Add(new FieldEntry { Name = "Количество", Value = FmtInt(_source.Quantity), IsReadOnly = true });
        BeforeFields.Add(new FieldEntry { Name = "Масса", Value = FmtDouble(_source.Mass), IsReadOnly = true });
        BeforeFields.Add(new FieldEntry { Name = "Номинал", Value = FmtMoney(_source.Sum), IsReadOnly = true });

        // РАБОЧЕЕ ВРЕМЯ ИСХОДНОГО — только просмотр и только при включённом показе. Без него
        // непонятно, откуда берутся доли, показанные у частей на стороне «Стало». Строка
        // готова всегда: показ переключают и посреди операции (см. RefreshWorkTime).
        _beforeWorkField = new FieldEntry
        {
            Name = AL.Data.WorkTimeRule.Column,
            Value = AL.Data.WorkTimeRule.EditText(_source.WorkTime),
            IsReadOnly = true
        };

        if (AL.Services.UserSettings.Current.ShowWorkTime)
        {
            BeforeFields.Add(_beforeWorkField);
        }
    }

    /// <summary>Строка «Рв» стороны «Было» — держим отдельно, её показ переключается.</summary>
    private FieldEntry? _beforeWorkField;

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
        var srcIsPiece = (_source.Quantity ?? 0) != 0
                         && MassUnits(_source.Mass) == 0L
                         && (_source.Sum ?? 0m) == 0m;

        var weights = new double[Parts.Count];
        for (var i = 0; i < Parts.Count; i++)
        {
            var row = Parts[i];
            weights[i] = _byCount
                ? ParseNum(row.QtyField.Value)
                : srcIsPiece
                    ? 1d
                    : ParseNum(row.MassField.Value) + ParseNum(row.SumField.Value);
        }

        // ВМЕСТЕ С ТРУДОМ, ВЛОЖЕННЫМ В ЭТОЙ ОПЕРАЦИИ (строка «Работа выполнена»): запись в базу
        // считает именно так (см. SplitObjectElementary), и окно обязано показывать то же —
        // иначе обещанные доли не сошлись бы с записанными.
        var shares = AL.Data.WorkTimeRule.Split((_source.WorkTime ?? 0d) + Labour.Current, weights);
        for (var i = 0; i < Parts.Count; i++)
        {
            Parts[i].WorkField.Value = AL.Data.WorkTimeRule.EditText(shares[i]);
        }
    }



    private void BuildCharacteristics()
    {
        Fields.Clear();

        // Порядок: сначала даты, затем комментарий и прочие свойства операции,
        // и только потом свойства фаз.
        var now = AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture);
        Fields.Add(RegistrationClock.Track(new FieldEntry { Name = FRegTime, Value = now , IsReadOnly = true }));
        Fields.Add(new FieldEntry
        {
            Name = FOpTime, IsDate = true,
            Value = OperationTimeRule.DefaultText(AppClock.Now, _latestArrival, DateFormat, _sourcePlanned)
        });
        // УМОЛЧАНИЯ — СВОЕЙ СТРОКИ (тест пользователя № 28, 14.09.2026): у «Разделить» (4) они свои.
        // Прежде окно брало строку «Разрезать» (3) при любом режиме, и строки 4 не работали.
        var defaultsOp = _byCount ? 4 : 3;
        Fields.Add(new FieldEntry { Name = FComment, Value = OperationDefaults.For(defaultsOp, FComment) });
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
        Labour.AddTo(Fields);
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
        var partName = _byCount
            ? AL.Services.Lang.T("Новое название")
            : AL.Services.DefaultObjectName.Free(_repo,
                AL.Services.DefaultObjectName.Part(_source.Name, Parts.Count + 1),
                format: null, structure: 1, matter: _source.Composite || _source.Complex ? 2 : 1);
        // Количество части нужно только ШТУЧНОМУ источнику. У весового/денежного количества нет
        // (доли считаются по массе/номиналу), поэтому единицу не показываем — иначе часть выглядела
        // бы штучной («ненужные единицы»).
        // Весовой источник: «Количество» тоже редактируемо — часть можно сделать штучной.
        var row = new SplitPartRowViewModel(partName, editable: true,
            hasQty: _hasQty || AllowPieceParts, _hasMass || AllowMassParts, _hasSum, withFlags: true,
            nameSuggestions: _repo.GetObjectCatalogNames(),
            // «Рв» у части — ТОЛЬКО ПРОСМОТР: его не задают, а получают делением труда
            // исходного объекта. Строка формы заводится лишь при включённом показе, иначе
            // в форме стояла бы вечно пустая строка (та же ошибка, что была с «Контрагентом»).
            withWork: AL.Services.UserSettings.Current.ShowWorkTime, workEditable: false, currencyNames: CurrencyNames, withPlanned: true);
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
        if (_hasQty)
        {
            // ЧЕРЕЗ SetVal, а не литералом: так поле и буфер отката (LastQty) заполняются
            // одним и тем же путём. Обработчики правки ещё не подключены, пересчёта эта
            // запись не вызывает.
            SetVal(row, NumField.Qty, 1);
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
        row.QtyField.PropertyChanged += (s, e) => OnFieldChanged(row, NumField.Qty, e);
        row.MassField.PropertyChanged += (s, e) => OnFieldChanged(row, NumField.Mass, e);
        row.SumField.PropertyChanged += (s, e) => OnFieldChanged(row, NumField.Sum, e);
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
            var totalQty = (int)Total(NumField.Qty);
            if (Parts.Count >= totalQty)
            {
                _dialog.ShowMessage(
                    $"Частей не может быть больше количества объекта ({totalQty}): " +
                    "каждой части нужна хотя бы одна единица.");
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
        _fixedQty.Clear();
        _fixedMass.Clear();
        _fixedSum.Clear();

        var total = (int)Total(NumField.Qty);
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
                SetVal(Parts[i], NumField.Qty, baseVal);
                used += baseVal;
            }

            SetVal(Parts[n - 1], NumField.Qty, total - used);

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

    /// <summary>Количество правится у всех частей, кроме последней («плавающей»); масса и
    /// сумма — только чтение всегда.</summary>
    private void ApplyCountReadOnly()
    {
        for (var i = 0; i < Parts.Count; i++)
        {
            var isLast = i == Parts.Count - 1;
            Parts[i].QtyField.IsReadOnly = isLast;
            Parts[i].MassField.IsReadOnly = true;
            Parts[i].SumField.IsReadOnly = true;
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

        var total = (int)Total(NumField.Qty);

        var parsed = ParseNumOrNull(GetVal(row, NumField.Qty));
        if (!parsed.HasValue || parsed.Value < 1 || parsed.Value != System.Math.Floor(parsed.Value))
        {
            RevertField(row, NumField.Qty,
                "«Количество» части – целое число не меньше 1. Значение возвращено к прежнему.");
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

            sumOthers += ReferenceEquals(p, row) ? v : (int)System.Math.Round(ParseNum(GetVal(p, NumField.Qty)));
        }

        var lastQty = total - sumOthers;
        if (lastQty < 1)
        {
            RevertField(row, NumField.Qty,
                // БЕЗ «НЕ ХВАТАЕТ НА ПОСЛЕДНЮЮ ЧАСТЬ» (решение пользователя): там как раз
                // ИЗБЫТОК — на остальные части расписано больше, чем есть у исходного объекта.
                // ЧЕРЕЗ Lang.F: числа подставляются в переведённый шаблон, иначе сообщение с
                // числами в словаре не найти вовсе (оно у каждого набора чисел своё).
                AL.Services.Lang.F(
                    "Всего {0}, а на остальные части уже приходится {1}. Уменьшите количество "
                        + "или уберите часть. Значение возвращено к прежнему.",
                    total, sumOthers));
            return;
        }

        _adjusting = true;
        try
        {
            SetVal(row, NumField.Qty, v);
            SetVal(last, NumField.Qty, lastQty);
            RecomputeMassSumByCount();
        }
        finally
        {
            _adjusting = false;
        }
    }

    /// <summary>Масса и сумма каждой части — пропорционально её количеству; последней
    /// части — остаток (чтобы доли точно сложились в исходные массу и сумму).</summary>
    private void RecomputeMassSumByCount()
    {
        var total = Total(NumField.Qty);
        if (total <= 0)
        {
            return;
        }

        var n = Parts.Count;
        var srcMass = Total(NumField.Mass);
        var srcSum = Total(NumField.Sum);
        double massUsed = 0, sumUsed = 0;

        for (var i = 0; i < n; i++)
        {
            var q = (int)System.Math.Round(ParseNum(GetVal(Parts[i], NumField.Qty)));

            if (i < n - 1)
            {
                if (_hasMass)
                {
                    var m = System.Math.Round(srcMass * q / total, 4, MidpointRounding.AwayFromZero);
                    SetVal(Parts[i], NumField.Mass, m);
                    massUsed += m;
                }

                if (_hasSum)
                {
                    var s = System.Math.Round(srcSum * q / total, 2, MidpointRounding.AwayFromZero);
                    SetVal(Parts[i], NumField.Sum, s);
                    sumUsed += s;
                }
            }
            else
            {
                if (_hasMass)
                {
                    SetVal(Parts[i], NumField.Mass, srcMass - massUsed);
                }

                if (_hasSum)
                {
                    SetVal(Parts[i], NumField.Sum, srcSum - sumUsed);
                }
            }
        }
    }

    // ==================== Пересчёт числовых полей ====================

    private void OnFieldChanged(SplitPartRowViewModel row, NumField f, PropertyChangedEventArgs e)
    {
        // «Количество» у весового источника редактируемо (часть становится штучной), хотя
        // у самого источника количества нет — поэтому обычной проверки Has(Qty) недостаточно.
        var editable = f switch
        {
            NumField.Qty => Has(NumField.Qty) || AllowPieceParts,
            // Масса части составного объекта правится, даже когда у самого объекта её нет
            // (см. AllowMassParts): часть можно сделать весовой.
            NumField.Mass => Has(NumField.Mass) || AllowMassParts,
            _ => Has(f)
        };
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

    private void HandleEdit(SplitPartRowViewModel row, NumField f)
    {
        // ТЕКСТ В ЧИСЛОВОМ ПОЛЕ — НЕДОПУСТИМЫЙ ФОРМАТ, одним сообщением во всех ветвях (тест
        // пользователя № 16, 14.09.2026): прежде ветви отвечали по-своему («целое число не меньше
        // 1», «нужно ввести число») либо молча читали текст нулём.
        var text = Field(row, f).Value;
        if (!string.IsNullOrWhiteSpace(text) && ParseNumOrNull(text) is null)
        {
            RevertField(row, f, ObjectNumericRule.FormatMessage(Field(row, f).Name));
            return;
        }

        // Режим «Разделить»: правится только количество; масса и сумма — read-only и
        // считаются пропорционально количеству. Количество делится (сумма = исходному).
        if (_byCount)
        {
            if (f == NumField.Qty)
            {
                HandleCountEdit(row);
            }

            return;
        }

        // Весовой источник: правка «Количества» части превращает её в штучную (Масса=0,
        // масса не перераспределяется). Пустое/0 — часть снова весовая.
        if (f == NumField.Qty && AllowPieceParts)
        {
            HandlePieceToggle(row);
            return;
        }

        // «Количество» — независимое (целое ≥ 1). Делимая мера (сумма долей строго равна
        // мере исходного объекта): МАССА у весового объекта и НОМИНАЛ у денежного. Номинал у
        // неденежного объекта (legacy, где есть и масса, и сумма) остаётся независимым.
        if (f == NumField.Qty)
        {
            HandleIndependent(row, NumField.Qty, integer: true, min: 1);
            return;
        }

        if (f == NumField.Sum && !(_hasSum && !_hasMass))
        {
            HandleIndependent(row, NumField.Sum, integer: false, min: 0.01);
            return;
        }

        // Весовой источник со штучными частями: доля штучных «ушла» в штуки и не
        // перераспределяется, поэтому масса частей больше не делится автоматически —
        // каждая масса независима и ограничена доступным остатком массы исходного.
        if (f == NumField.Mass && AllowPieceParts && AnyPiecePart())
        {
            HandleMassIndependent(row);
            return;
        }

        // Составной источник: масса части ЗАДАЁТСЯ, а не делится (см. AllowMassParts). Своей
        // массы у составного объекта обычно нет, и делить нечего; есть — она и ограничивает.
        if (f == NumField.Mass && AllowMassParts)
        {
            HandleMassIndependent(row);
            return;
        }

        // Масса (весовой) или номинал (денежный) — делятся с сохранением суммы долей.
        HandleDivide(row, f);
    }

    /// <summary>
    /// Правка ДЕЛИМОЙ меры части: масса у весового объекта, номинал у денежного. Сумма долей
    /// всех частей строго равна мере исходного объекта (для денег — «строго дают начальную
    /// сумму»). Отредактированные части «фиксируются», остаток раскладывается по остальным.
    /// Раньше алгоритм работал только для массы; номинал денежного теперь делится так же.
    /// </summary>
    private void HandleDivide(SplitPartRowViewModel row, NumField f)
    {
        var label = f == NumField.Sum ? "«Номинал»" : "«Масса»";
        var neg = f == NumField.Sum ? "отрицательным" : "отрицательной";
        var noun = f == NumField.Sum ? "номинала" : "массы";
        var digits = f == NumField.Sum ? 2 : 4;

        var fixedSet = FixedSet(f);
        var nonFixed = Parts.Where(p => !fixedSet.Contains(p)).ToList();
        var soleNonFixed = nonFixed.Count == 1 && ReferenceEquals(nonFixed[0], row);

        var total = Total(f);
        var otherFixedSum = Parts.Where(p => !ReferenceEquals(p, row) && fixedSet.Contains(p))
            .Sum(p => ParseNum(GetLast(p, f)));
        var maxAllowed = soleNonFixed ? total : Math.Max(0, total - otherFixedSum);

        var parsed = ParseNumOrNull(GetVal(row, f));
        if (!parsed.HasValue)
        {
            RevertField(row, f, $"{label}: нужно ввести число. Значение возвращено к прежнему.");
            return;
        }

        if (parsed.Value < 0)
        {
            RevertField(row, f, $"{label} не может быть {neg}. Значение возвращено к прежнему.");
            return;
        }

        if (parsed.Value > maxAllowed + 1e-6)
        {
            var capText = Shown(maxAllowed, digits);
            RevertField(row, f,
                $"{label} части не может превышать доступный остаток {noun} исходного объекта ({capText}). Значение возвращено к прежнему.");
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
                var fixedSum = Parts.Where(p => fixedSet.Contains(p)).Sum(p => ParseNum(GetLast(p, f)));
                DistributeEqual(nf, f, Math.Max(0, total - fixedSum));
            }
        }
        finally
        {
            _adjusting = false;
        }
    }

    /// <summary>Независимое числовое поле части (Количество/Сумма): проверка и установка.</summary>
    private void HandleIndependent(SplitPartRowViewModel row, NumField f, bool integer, double min)
    {
        // Ни количество, ни сумма частей не привязаны к исходному объекту: количество
        // может быть больше (из объекта изъяли несколько мелких частей), сумма
        // назначается свободно. Делится только масса.
        var parsed = ParseNumOrNull(GetVal(row, f));
        var label = f == NumField.Qty ? "Количество" : "Номинал";

        string? err = null;
        if (!parsed.HasValue)
        {
            err = $"«{label}»: нужно ввести число. Значение возвращено к прежнему.";
        }
        else if (integer && Math.Abs(parsed.Value - Math.Round(parsed.Value)) > 1e-9)
        {
            err = "«Количество» должно быть целым числом. Значение возвращено к прежнему.";
        }
        else if (parsed.Value < min)
        {
            err = f == NumField.Qty
                ? "«Количество» части не может быть меньше 1. Значение возвращено к прежнему."
                : "«Номинал» части должен быть больше нуля. Значение возвращено к прежнему.";
        }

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
                SetVal(row, NumField.Qty, 0);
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
            RevertField(row, NumField.Qty,
                "«Количество» части – целое число не меньше 1. Значение возвращено к прежнему.");
            return;
        }

        _adjusting = true;
        try
        {
            SetVal(row, NumField.Qty, (int)Math.Round(parsed.Value, MidpointRounding.AwayFromZero));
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
    private void HandleMassIndependent(SplitPartRowViewModel row)
    {
        var parsed = ParseNumOrNull(GetVal(row, NumField.Mass));
        if (!parsed.HasValue)
        {
            RevertField(row, NumField.Mass, "«Масса»: нужно ввести число. Значение возвращено к прежнему.");
            return;
        }

        if (parsed.Value < 0)
        {
            RevertField(row, NumField.Mass,
                "«Масса» не может быть отрицательной. Значение возвращено к прежнему.");
            return;
        }

        var srcMass = Total(NumField.Mass);
        var others = Parts.Where(p => !ReferenceEquals(p, row)).Sum(p => ParseNum(GetVal(p, NumField.Mass)));
        var maxAllowed = Math.Max(0d, srcMass - others);

        // У СОСТАВНОГО ОБЪЕКТА БЕЗ СОБСТВЕННОЙ МАССЫ ОГРАНИЧЕНИЯ НЕТ: делить нечего, массу
        // кускам задаёт человек (см. AllowMassParts). Есть масса — она и ограничивает, как
        // у весового источника.
        if ((!AllowMassParts || srcMass > 1e-9) && parsed.Value > maxAllowed + 1e-6)
        {
            var capText = Shown(maxAllowed, 4);
            RevertField(row, NumField.Mass,
                $"«Масса» части не может превышать доступный остаток массы исходного объекта ({capText}). Значение возвращено к прежнему.");
            return;
        }

        _adjusting = true;
        try
        {
            SetVal(row, NumField.Mass, parsed.Value);
        }
        finally
        {
            _adjusting = false;
        }
    }


    /// <summary>
    /// Масса в наименьших хранимых долях (0,0001) — как в репозитории. Целые доли
    /// сравниваются точно, без погрешности двоичной дроби.
    /// </summary>
    private static long MassUnits(double? value)
        => value is null ? 0L : (long)Math.Round(value.Value * 10000d, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Массы не хватает, чтобы каждой части досталось хотя бы 0,0001. Поделить её без
    /// нулевых частей нельзя, поэтому при записи она обнуляется служебной операцией
    /// «Изменить», а все части получают нуль. Окно показывает это заранее: массы частей
    /// нулевые и не правятся.
    /// </summary>
    private bool MassIndivisible
        => _hasMass && MassUnits(Total(NumField.Mass)) > 0 && MassUnits(Total(NumField.Mass)) < Parts.Count;

    /// <summary>Сбросить правки и разделить каждое числовое поле поровну.</summary>
    private void RecomputeEqual()
    {
        _fixedQty.Clear();
        _fixedMass.Clear();
        _fixedSum.Clear();

        var indivisible = MassIndivisible;
        foreach (var p in Parts)
        {
            // Массу штучной части не блокируем: пользователь должен иметь возможность её
            // очистить (проверка «одно поле» при сохранении попросит убрать лишнее).
            // Масса части составного объекта правится всегда (см. AllowMassParts): её задают,
            // а не получают делением.
            p.MassField.IsReadOnly = AllowMassParts ? false : (!_hasMass || indivisible);
        }

        _adjusting = true;
        try
        {
            // Масса делится (сохраняется). Сумма — равный старт (далее правится независимо).
            // Количество — по 1 у каждой части (по числу частей).
            if (indivisible)
            {
                foreach (var p in Parts)
                {
                    SetVal(p, NumField.Mass, 0);
                }
            }
            else if (AllowPieceParts && AnyPiecePart())
            {
                // Весовой источник со штучными частями: массу делим только между весовыми
                // частями; штучные массы не несут (их доля «ушла» в штуки).
                foreach (var p in Parts.Where(IsPiecePart))
                {
                    SetVal(p, NumField.Mass, 0);
                }

                var weightParts = Parts.Where(p => !IsPiecePart(p)).ToList();
                if (weightParts.Count > 0)
                {
                    DistributeEqual(weightParts, NumField.Mass, Total(NumField.Mass));
                }
            }
            else
            {
                DistributeEqual(Parts.ToList(), NumField.Mass, Total(NumField.Mass));
            }

            DistributeEqual(Parts.ToList(), NumField.Sum, Total(NumField.Sum));
            // Количество ставим по 1 только у ШТУЧНОГО источника; у весового/денежного его нет
            // (не показываем «ненужные единицы»).
            if (_hasQty)
            {
                foreach (var p in Parts)
                {
                    SetVal(p, NumField.Qty, 1);
                }
            }
        }
        finally
        {
            _adjusting = false;
        }

        // Числа частей пересчитаны — вместе с ними и доли труда.
        RefreshPartWork();
    }

    private void DistributeEqual(List<SplitPartRowViewModel> list, NumField f, double remainder)
    {
        if (!Has(f) || list.Count == 0)
        {
            return;
        }

        var n = list.Count;
        if (f == NumField.Qty)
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
            // Сумма хранится с двумя знаками, масса — с четырьмя. Делим с той же
            // точностью: иначе доли не сложатся обратно в исходное значение после
            // округления при записи в базу.
            var digits = f == NumField.Sum ? 2 : 4;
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

    private void DistributeProportional(List<SplitPartRowViewModel> list, NumField f, double remainder)
    {
        if (!Has(f) || list.Count == 0)
        {
            return;
        }

        var basis = list.Select(p => ParseNum(GetLast(p, f))).ToArray();
        var basisSum = basis.Sum();
        if (basisSum <= 1e-9)
        {
            DistributeEqual(list, f, remainder);
            return;
        }

        var n = list.Count;
        if (f == NumField.Qty)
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
            // Сумма хранится с двумя знаками, масса — с четырьмя. Делим с той же
            // точностью: иначе доли не сложатся обратно в исходное значение после
            // округления при записи в базу.
            var digits = f == NumField.Sum ? 2 : 4;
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
    /// Есть неверный ввод (проверка «по изменению значения» отложила откат и сообщение).
    /// Ставится СИНХРОННО в <see cref="RevertField"/>, поэтому окно, зафиксировав правку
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

        if (_beforeWorkField is not null)
        {
            var at = BeforeFields.IndexOf(_beforeWorkField);
            if (show && at < 0)
            {
                BeforeFields.Add(_beforeWorkField);   // последней, как и при построении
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
            p.QtyField.Invalid = false;
            p.MassField.Invalid = false;
            p.SumField.Invalid = false;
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
        _saveReverts.Clear();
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

        // ВОЗВРАТ ЗНАЧЕНИЙ — ДО СООБЩЕНИЯ И ПОСЛЕ НЕГО, по той же причине, что и при обычной
        // правке: окно с сообщением забирает фокус и вынуждает редактор ячейки дописать в поле
        // набранный текст поверх возвращённого.
        RestoreSaveReverts();

        if (_saveMessage is not null)
        {
            var m = _saveMessage;
            _saveMessage = null;
            _dialog.ShowMessage(m);
        }

        RestoreSaveReverts();
        _saveReverts.Clear();

        return HasInvalid;
    }

    /// <summary>Ячейки, которые надо вернуть к прежнему значению после сообщения о записи.</summary>
    private readonly List<(SplitPartRowViewModel Row, NumField Field, string Last)> _saveReverts = new();

    private void RestoreSaveReverts()
    {
        if (_saveReverts.Count == 0)
        {
            return;
        }

        _adjusting = true;
        try
        {
            foreach (var (row, f, last) in _saveReverts)
            {
                // ЗНАЧЕНИЕ ВЕРНУЛИ, А ПОМЕТКУ ОСТАВЛЯЕМ: по ней курсор встанет на эту ячейку.
                // Пометка снимается сама, как только человек впишет туда новое значение.
                var field = Field(row, f);
                field.Value = last;
                field.Invalid = true;
            }
        }
        finally
        {
            _adjusting = false;
        }
    }

    private void RevertField(SplitPartRowViewModel row, NumField f, string message)
    {
        // СИНХРОННО: пометить поле и общий флаг — до отложенного отката/сообщения. По ним
        // окно вернёт курсор на ошибочное значение и не выполнит запись.
        HasInvalid = true;
        Field(row, f).Invalid = true;

        // ПРИ СОХРАНЕНИИ ЗНАЧЕНИЕ ТОЖЕ ВОЗВРАЩАЕМ К ПРЕЖНЕМУ (решение пользователя). Прежде
        // ошибочное число оставалось в ячейке: курсор на неё вставал, но исправлять её человеку
        // приходилось руками, хотя сообщение обещало возврат. Ошибочную ячейку курсор находит
        // ПО ПОМЕТКЕ (FieldEntry.Invalid), а не по значению, — поэтому возврат ему не мешает.
        //
        // Сам возврат — после сообщения (см. FinishSaveCommit): окно с сообщением забирает
        // фокус, и редактор ячейки успевает дописать в поле набранный текст поверх нашего.
        if (_saveCommitting)
        {
            _saveMessage ??= message;
            _saveReverts.Add((row, f, GetLast(row, f)));
            return;
        }

        var last = GetLast(row, f);
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            void Restore()
            {
                _adjusting = true;
                try
                {
                    Field(row, f).Value = last;
                }
                finally
                {
                    _adjusting = false;
                }
            }

            // ВОЗВРАЩАЕМ ЗНАЧЕНИЕ ДВАЖДЫ — ДО СООБЩЕНИЯ И ПОСЛЕ НЕГО.
            //
            // Числовые ячейки привязаны «по уходу с поля» (UpdateSourceTrigger=LostFocus), а
            // окно с сообщением фокус как раз и забирает: открываясь, оно вынуждает редактор
            // ячейки дописать в поле НАБРАННЫЙ пользователем текст — поверх того, что мы
            // только что вернули. Пользователь читал «значение возвращено к прежнему» и видел
            // в поле своё ошибочное число (замечено им).
            //
            // Первый возврат нужен на случай, когда правку никто не дописывает (значение
            // пришло не из редактора), второй — чтобы перебить дописанное. Оба идут под
            // _adjusting: это наша правка, разбирать её как пользовательскую незачем.
            Restore();
            _dialog.ShowMessage(message);
            Restore();

            // Общее правило: после сообщения курсор — на неладное значение (см. FieldFocus).
            // Пометку возврат снял (сеттер Value), по ней окно поле не найдёт — называем сами.
            FieldFocus.Request(Field(row, f));
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private HashSet<SplitPartRowViewModel> FixedSet(NumField f) => f switch
    {
        NumField.Qty => _fixedQty,
        NumField.Mass => _fixedMass,
        _ => _fixedSum,
    };

    private bool Has(NumField f) => f switch
    {
        NumField.Qty => _hasQty,
        NumField.Mass => _hasMass,
        _ => _hasSum,
    };

    /// <summary>Числа исходного объекта.</summary>
    private double Total(NumField f) => f switch
    {
        NumField.Qty => _source.Quantity ?? 0,
        NumField.Mass => _source.Mass ?? 0d,
        _ => (double)(_source.Sum ?? 0m),
    };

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

    private NumField _editedField;

    /// <summary>Запомнить ячейку, если система МЕНЯЕТ в ней значение (и не по просьбе окна).</summary>
    private void NoteRecalculated(SplitPartRowViewModel p, NumField f, string text)
    {
        if (!_watchRecalc
            || (ReferenceEquals(p, _editedRow) && f == _editedField)
            || string.Equals(Field(p, f).Value, text, StringComparison.Ordinal))
        {
            return;
        }

        var at = Parts.IndexOf(p);
        if (at >= 0)
        {
            _recalculated.Add((at, f switch
            {
                NumField.Qty => "QtyField",
                NumField.Mass => "MassField",
                _ => "SumField"
            }));
        }
    }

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

        NoteRecalculated(p, f, text);
        Field(p, f).Value = text;
        switch (f)
        {
            case NumField.Qty: p.LastQty = text; break;
            case NumField.Mass: p.LastMass = text; break;
            default: p.LastSum = text; break;
        }
    }

    // ==================== ОШИБКА → КУРСОР НА ОШИБОЧНОЕ ЗНАЧЕНИЕ ====================
    //
    // ОБЩЕЕ ПРАВИЛО (решение пользователя): после сообщения курсор стоит на неладном значении
    // (см. FieldFocus). У этого окна свой путь уже был: поле, помеченное FieldEntry.Invalid,
    // курсор находит сам (EditFlow.FocusInvalid) — такие проверки не трогаем, лишь показываем
    // перед сообщением НУЖНУЮ ЧАСТЬ: в форме видна одна, и поля прочих окну не видны.
    // Сообщения без пометки называют поле сами.

    /// <summary>Сообщение и просьба поставить курсор в поле. Всегда false — для «return Fail(…)».</summary>
    private bool Fail(string message, FieldEntry? field) => FieldFocus.Fail(_dialog, message, field);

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

        if (regDate > now)
        {
            return Fail("Момент регистрации не может быть позже текущего момента.", FieldNamed(FRegTime));
        }

        // ВЛОЖЕННЫЙ В ЭТОЙ ОПЕРАЦИИ ТРУД (строка «Работа выполнена») — читаем до записи: ошибка в
        // числе должна остановить операцию, а не пропасть молча.
        if (!Labour.TryRead(out var addedWork, out var workError))
        {
            // Ярлык переключать не нужно: нижняя таблица стои́т ПОД ярлыками и видна
            // всегда — помеченную ячейку пользователь увидит сразу.
            _dialog.ShowMessage(workError ?? "Ошибочное значение рабочего времени.");
            return false;
        }

        // ДЕНЕЖНЫЙ ОБЪЕКТ ТРУДА НЕ ПРИНИМАЕТ (решение пользователя). Части денежного объекта
        // тоже денежные, значит вложить труд этой операцией некуда: деньги — мера чужого
        // труда, а не вместилище своего. Строку «Работа выполнена» не прячем — она общая на
        // все операции, — а объясняем отказ.
        if (addedWork > 0d && _hasSum && !_hasQty && !_hasMass)
        {
            Labour.Field.Invalid = true;
            _dialog.ShowMessage(
                "Денежному объекту рабочее время не назначается: вложить труд можно в вещь, "
                    + "но не в сумму.");
            return false;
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
            if (ObjectNumericRule.FirstBad(part.QtyField, part.MassField, part.SumField) is { } badField)
            {
                ShowPart(part);
                badField.Invalid = true;
                return Fail(ObjectNumericRule.FormatMessage(badField.Name), badField);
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
                    // Проверять по одному _hasSum нельзя: у сплава номинал может стоять рядом
                    // с массой, и денежным он от этого не становится.
                    var curErr = ObjectNumericRule.ValidateCurrencyName(
                        currencyNames, name, isMoney: !_hasQty && !_hasMass);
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
                    int? qty;
                    double? mass;
                    decimal? sum;
                    if (_hasQty && AllowMassParts)
                    {
                        // СОСТАВНОЙ ИСТОЧНИК: часть выходит штучной ЛИБО весовой — как решил
                        // человек (просьба 10.09.2026, см. AllowMassParts). Правило Системы
                        // прежнее: ровно одно числовое поле.
                        var pq = (int)Math.Round(ParseNum(p.QtyField.Value), MidpointRounding.AwayFromZero);
                        var pm = ParseNum(p.MassField.Value);

                        if (pq > 0 && pm > 0d)
                        {
                            p.QtyField.Invalid = true;
                            p.MassField.Invalid = true;
                            ShowPart(p);
                            _dialog.ShowMessage(
                                $"У части «{name}» заполнены и «Количество», и «Масса». Оставьте только одно числовое поле.");
                            return false;
                        }

                        if (pm > 0d)
                        {
                            qty = 0;
                            mass = pm;
                            sum = null;
                        }
                        else
                        {
                            qty = Math.Max(1, pq);
                            mass = null;
                            sum = null;
                        }
                    }
                    else if (_hasQty)     // штучный источник → штучные части
                    {
                        qty = Math.Max(1, (int)Math.Round(ParseNum(p.QtyField.Value), MidpointRounding.AwayFromZero));
                        mass = null;
                        sum = null;
                    }
                    else if (_hasMass)    // весовой источник → весовые части (количество 0)
                    {
                        // Часть можно сделать штучной, задав ей «Количество»: тогда пишем
                        // количество, а масса пуста (одно числовое поле). Иначе — весовая часть.
                        var pq = (int)Math.Round(ParseNum(p.QtyField.Value), MidpointRounding.AwayFromZero);
                        var pm = ParseNum(p.MassField.Value);

                        // Ровно одно числовое поле на часть: если заполнены и количество, и
                        // масса — просим убрать одно (значения НЕ очищаем молча).
                        if (AllowPieceParts && pq > 0 && pm > 0d)
                        {
                            p.QtyField.Invalid = true;
                            p.MassField.Invalid = true;
                            ShowPart(p);
                            _dialog.ShowMessage(
                                $"У части «{name}» заполнены и «Количество», и «Масса». Оставьте только одно числовое поле.");
                            return false;
                        }

                        if (AllowPieceParts && pq > 0)
                        {
                            qty = pq;
                            mass = null;
                            sum = null;
                        }
                        else
                        {
                            qty = 0;
                            mass = pm;
                            sum = null;
                            if ((mass ?? 0d) <= 0d)
                            {
                                p.MassField.Invalid = true;
                                ShowPart(p);
                                _dialog.ShowMessage(
                                    $"У части «{name}» задайте массу больше нуля либо "
                                        + $"количество.");
                                return false;
                            }
                        }
                    }
                    else                  // денежный источник → денежные части (количество 0)
                    {
                        qty = 0;
                        mass = null;
                        sum = (decimal)ParseNum(p.SumField.Value);
                        // «Хватает копеек»: номинал делится на любое число частей, пока каждой
                        // достаётся хотя бы копейка (0,01). Ноль/минус — частей больше, чем копеек.
                        if (sum < 0.01m)
                        {
                            p.SumField.Invalid = true;
                            ShowPart(p);
                            _dialog.ShowMessage(
                                $"На часть «{name}» не хватает копеек: номинал {FmtMoney(_source.Sum)} " +
                                "нельзя разделить на столько частей. Уменьшите число частей.");
                            return false;
                        }
                    }

                    parts.Add(new SplitPartInput(name, qty, mass, sum));
                }

                // Весовой источник со штучными частями: их доля «уходит» в штуки, поэтому
                // суммарная масса весовых частей должна быть СТРОГО МЕНЬШЕ массы исходного
                // (равенство означало бы, что штучные части не забрали массы).
                if (AllowPieceParts && parts.Any(p => (p.Quantity ?? 0) > 0))
                {
                    var srcMass = Total(NumField.Mass);
                    var weightSum = parts.Where(p => p.Mass is not null).Sum(p => p.Mass!.Value);
                    if (weightSum >= srcMass - 1e-9)
                    {
                        // Пометить весовые части — курсор вернётся на первую из них.
                        foreach (var wp in Parts.Where(r => !IsPiecePart(r)))
                        {
                            wp.MassField.Invalid = true;
                        }

                        ShowPart(Parts.FirstOrDefault(r => !IsPiecePart(r)));
                        _dialog.ShowMessage(
                            $"Суммарная масса весовых частей ({Shown(weightSum, 4)}) "
                                + $"должна быть меньше массы исходного объекта ({FmtDouble(_source.Mass)}).");
                        return false;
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
                    if (_hasQty && (one.Quantity ?? 0) > (int)Total(NumField.Qty))
                    {
                        ShowPart(oneRow);
                        return Fail(
                            $"У части с названием «{srcName}» количество не может превышать количество исходного объекта.",
                            oneRow?.QtyField);
                    }

                    if ((one.Sum ?? 0m) > (decimal)Total(NumField.Sum))
                    {
                        ShowPart(oneRow);
                        return Fail(
                            $"У части с названием «{srcName}» номинал не может превышать номинал исходного объекта.",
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

                _repo.SplitObjectElementary(_sourceId, parts, regDate, opTime, commentOrNull,
                    expensePhaseValues, incomePhaseValues, operationValues, createdNames,
                    byCount: _byCount, addedWork: addedWork);
            }

            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось разделить объект.\n{ex.Message}");
            return false;
        }
    }

    /// <summary>Проверка деления по количеству перед записью.</summary>
    private bool ValidateCountSplit()
    {
        var total = (int)Total(NumField.Qty);
        var sum = 0;
        foreach (var p in Parts)
        {
            var q = (int)System.Math.Round(ParseNum(p.QtyField.Value), MidpointRounding.AwayFromZero);
            if (q < 1)
            {
                p.QtyField.Invalid = true;
                ShowPart(p);
                _dialog.ShowMessage("Количество каждой части должно быть не меньше 1.");
                return false;
            }

            sum += q;
        }

        if (Parts.Count > total)
        {
            _dialog.ShowMessage(AL.Services.Lang.F(
                "Невозможно выполнить операцию: число частей ({0}) больше количества объекта ({1}).",
                Parts.Count, total));
            return false;
        }

        if (sum != total)
        {
            // Неладна сумма, а не одно число: правку начинают с первого ПРАВИМОГО количества
            // (последняя часть «плавающая», её количество заперто — см. RecomputeCountEqual).
            var first = Parts.FirstOrDefault(r => !r.QtyField.IsReadOnly);
            ShowPart(first);
            return Fail(AL.Services.Lang.F(
                "Число на выходе ({0}) не равняется числу на входе ({1}). Внесите исправления.",
                sum, total), first?.QtyField);
        }

        return true;
    }

    private List<PhaseValueData> Collect(string group) => Fields
        .Where(f => f.FieldGroup == group && f.SourceFieldId is int && !string.IsNullOrWhiteSpace(f.Value))
        .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value.Trim()))
        .ToList();

    // ==================== Формат/разбор ====================

    /// <summary>Отформатированное число для сообщения.</summary>
    private static string Shown(double value, int digits)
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
