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
/// Встроенное окно «Расплавить объект» (и «Сплавить объект» — единицы одной кучи) с ярлыками
/// «Было»/«Стало». «Было» — исходный объект целиком (просмотр). «Стало» — один элементарный
/// объект (сплав).
///
/// ЧТО В «СТАНЕТ» ПРАВИТСЯ: НАЗВАНИЕ — всегда; МАССА — только когда её надо СПРОСИТЬ (результат
/// весовой, а у исходного массы нет, см. <c>NeedsMass</c>); количество и номинал не правятся
/// никогда — их определяет сама операция. Разметка общая с «Изменить»/«Разобрать»
/// (<c>ModifyOperationView</c>).
/// </summary>
public sealed partial class RemeltOperationViewModel : ObservableObject, IBeforeAfterOperation, IWorkTimeAware
{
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
    private bool _adjusting;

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

    public string CommitText => _meltUnits ? "Сплавить" : "Расплавить";

    public IReadOnlyList<string> CatalogPropertyColumns => _catalog.PropertyColumns();

    public string HeaderText => "2. " + (_meltUnits ? "Сплавить объект" : "Расплавить объект");

    /// <summary>Глава помощи: сплавление → «Сплавить/Смешать», расплавление → «Расплавить».</summary>
    public string HelpTopic => _meltUnits ? "Сплавить/Смешать" : "Расплавить";

    /// <summary>Открытый ярлык: 0 — «Было», 1 — «Стало». Открывается на «Стало» — там правят.</summary>
    [ObservableProperty]
    private int _activeTab = 1;

    public ObservableCollection<SplitPartRowViewModel> BeforeRows { get; } = new();

    public ObservableCollection<SplitPartRowViewModel> AfterRows { get; } = new();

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

    /// <summary>Счётчик «Всего объектов» в расплавке не нужен (объект один).</summary>
    public bool ShowObjectCount => false;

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
            _dialog.ShowError($"Не удалось считать информацию об объекте.\n{ex.Message}");
            return false;
        }

        if (_source is null)
        {
            _dialog.ShowMessage("Объект не найден.");
            return false;
        }

        if (!_source.Available)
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

        // «Было»: исходный объект целиком, только просмотр.
        var before = new SplitPartRowViewModel(_source.Name, editable: false,
            hasQty: true, hasMass: true, hasSum: true, withFlags: true,
            // «Рв» — СТРОКОЙ ФОРМЫ. Здесь показывается только форма (объект один), и без этого
            // рабочее время не показалось бы нигде: столбца таблицы у этого окна больше нет.
            withWork: AL.Services.UserSettings.Current.ShowWorkTime, currencyNames: CurrencyNames, withPlanned: true);
        before.SetFlags(_source.Composite, _source.Complex);
        // «Пл» — разряд объекта: тот же расчёт, что во всех списках Системы.
        before.PlannedStatus = ComplectRow.PlannedCode(_source.Planned, _source.Obligation, _source.Deadline ?? DateTime.MaxValue);
        // «Рз» — резервирование (решение пользователя, 12.09.2026).
        before.Reserved = SourceReserved;
        // Рабочее время исходного объекта — для столбца «Рв» (только просмотр).
        before.WorkField.Value = AL.Data.WorkTimeRule.EditText(_source.WorkTime);
        before.QtyField.Value = FmtInt(_source.Quantity);
        before.MassField.Value = FmtDouble(_source.Mass);
        before.SumField.Value = FmtMoney(_source.Sum);
        before.SetCatalogProps(_catalog.BuildReadOnlyFields(_source.Name));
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
        AfterRows.Add(MakeAfter(
            AL.Services.DefaultObjectName.Free(_repo, AL.Services.DefaultObjectName.Melted(_source.Name),
                format: null, structure: 1, matter: _meltUnits ? (_source.Complex ? 2 : 1) : 2),
            _source.Mass ?? 0d, _source.Sum ?? 0m));

        // Правка вписанного времени тут же меняет «Рв» на «Станет».
        Labour.Changed -= RefreshAfterWork;
        Labour.Changed += RefreshAfterWork;

        BuildCharacteristics();
        Show();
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
            AfterRows[0].WorkField.Value = AL.Data.WorkTimeRule.EditText(
                AL.Data.WorkTimeRule.Round((_source.WorkTime ?? 0d) + Labour.Current));
        }
    }

    /// <summary>
    /// Массу результата надо СПРОСИТЬ: у исходного её нет, а РЕЗУЛЬТАТ ЗДЕСЬ ВСЕГДА ВЕСОВОЙ
    /// (количество 0, число — масса). Плавление — оно и есть превращение вещи в вещество, а
    /// вещество меряется массой; это верно и для расплавления, и для сплавления единиц, и у
    /// сложного объекта, и у простого (решение пользователя). ПРОСТОТА/СЛОЖНОСТЬ при этом
    /// не меняется: простой остаётся простым.
    ///
    /// Без массы объект вышел бы либо вообще без числового значения, либо денежным (если у
    /// исходного есть номинал) — ни то, ни другое плавлению не позволено.
    ///
    /// У «Сплавить единицы» вопрос задаётся ВСЕГДА: операция требует количества больше 1, то
    /// есть исходный объект штучный, а у штучного массы не бывает вовсе.
    /// </summary>
    private bool NeedsMass => (_source.Mass ?? 0d) <= 0d;

    private SplitPartRowViewModel MakeAfter(string name, double mass, decimal sum)
    {
        var row = new SplitPartRowViewModel(name, editable: true,
            hasQty: true, hasMass: true, hasSum: true, withFlags: true,
            nameSuggestions: _repo.GetObjectCatalogNames(),
            // «Рв» — строкой формы (см. выше): таблицы у этого окна нет.
            withWork: AL.Services.UserSettings.Current.ShowWorkTime, currencyNames: CurrencyNames, withPlanned: true);
        // Результат — ЭЛЕМЕНТАРНЫЙ (Составной=нет). «Расплавить» — всегда Сложный=да;
        // «Сплавить»-единицы — Сложный как у исходного (сложный→сложный, простой→простой).
        row.SetFlags(false, _meltUnits ? _source.Complex : true);
        // «Пл» — разряд объекта: тот же расчёт, что во всех списках Системы.
        row.PlannedStatus = ComplectRow.PlannedCode(_source.Planned, _source.Obligation, _source.Deadline ?? DateTime.MaxValue);
        // «Рз» — резервирование (решение пользователя, 12.09.2026).
        row.Reserved = SourceReserved;

        row.NameField.IsReadOnly = false;

        // ИЗМЕРИТЕЛЬ РЕЗУЛЬТАТА ВЫБИРАЕТ ПОЛЬЗОВАТЕЛЬ (решение пользователя, 06.09.2026):
        // «Количество» — штучный, «Масса» — весовой; заполняют ровно одно (проверка при
        // записи). Умолчание прежнее — весовой: масса исходного, а если её нет (штучный
        // исходный, «Собрать» даёт штуку без массы) — пусто, задаёт человек. Прежде результат
        // был всегда весовым, количество не правилось никогда, масса — только когда её не было.
        row.QtyField.IsReadOnly = false;
        row.MassField.IsReadOnly = false;
        // Номинал — только для чтения: неденежный объект (а расплавляются только неденежные)
        // нельзя превратить в денежный, задав ему номинал вручную.
        row.SumField.IsReadOnly = true;

        // ПРИ РАСПЛАВЛЕНИИ ТРУД НЕ МЕНЯЕТСЯ (правило «е») — показываем его прямо здесь; плюс
        // время, вложенное в этой операции (строка «Работа выполнена»), — база прибавит именно его.
        row.WorkField.Value = AL.Data.WorkTimeRule.EditText(
            AL.Data.WorkTimeRule.Round((_source.WorkTime ?? 0d) + Labour.Current));
        row.MassField.Value = FmtDouble(mass);
        row.SumField.Value = FmtMoney(sum);
        row.LastSum = row.SumField.Value;
        row.SumField.PropertyChanged += (_, e) => OnSumChanged(row, e);

        row.SetCatalogProps(_catalog.BuildFields(name));
        row.NameField.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.Value))
            {
                _catalog.AdjustCore(row.NameField.Value, row.CatalogProps);
            }
        };
        return row;
    }

    private void BuildCharacteristics()
    {
        Fields.Clear();

        var now = AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture);
        Fields.Add(RegistrationClock.Track(new FieldEntry { Name = FRegTime, Value = now, IsReadOnly = true }));
        Fields.Add(new FieldEntry
        {
            Name = FOpTime, IsDate = true,
            Value = OperationTimeRule.DefaultText(AppClock.Now, _latestArrival, DateFormat, _sourcePlanned)
        });
        var defaultsOp = _meltUnits ? 6 : 7;
        Fields.Add(new FieldEntry { Name = FComment, Value = OperationDefaults.For(defaultsOp, FComment) });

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
        Labour.AddTo(Fields);
    }

    // ==================== Правка суммы ====================

    private void OnSumChanged(SplitPartRowViewModel row, PropertyChangedEventArgs e)
    {
        if (_adjusting || e.PropertyName != nameof(FieldEntry.Value))
        {
            return;
        }

        var text = row.SumField.Value?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            row.LastSum = string.Empty;
            return;
        }

        var normalized = text.Replace(',', '.');
        if (!double.TryParse(normalized, NumberStyles.Any, CultureInfo.InvariantCulture, out var value))
        {
            Revert(row, "Номинал должен быть числом.");
            return;
        }

        if (value < 0)
        {
            Revert(row, "Номинал не может быть отрицательным.");
            return;
        }

        var dot = normalized.IndexOf('.');
        if (dot >= 0 && normalized.Length - dot - 1 > 2)
        {
            Revert(row, "Номинал – денежное поле: не более двух знаков после запятой.");
            return;
        }

        row.LastSum = row.SumField.Value ?? string.Empty;
    }

    private void Revert(SplitPartRowViewModel row, string message)
    {
        _adjusting = true;
        try
        {
            row.SumField.Value = row.LastSum;
        }
        finally
        {
            _adjusting = false;
        }

        _dialog.ShowMessage(message);

        // Общее правило: после сообщения курсор — на неладное значение (см. FieldFocus).
        FieldFocus.Request(row.SumField);
    }

    // ==================== ОШИБКА → КУРСОР НА ОШИБОЧНОЕ ЗНАЧЕНИЕ ====================
    //
    // ОБЩЕЕ ПРАВИЛО (решение пользователя): после сообщения курсор стоит на неладном значении
    // (см. FieldFocus). Поля, помеченные FieldEntry.Invalid, курсор находит сам
    // (EditFlow.FocusInvalid в окне) — такие проверки не трогаем; ниже — для сообщений без
    // пометки.

    /// <summary>Сообщение и просьба поставить курсор в поле. Всегда false — для «return Fail(…)».</summary>
    private bool Fail(string message, FieldEntry? field) => FieldFocus.Fail(_dialog, message, field);

    /// <summary>Поле нижней таблицы по имени (null — нет такого).</summary>
    private FieldEntry? FieldNamed(string name) => Fields
        .FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    // ==================== Запись ====================

    public bool TryCommit()
    {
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
            _dialog.ShowMessage(workError ?? "Ошибочное значение рабочего времени.");
            return false;
        }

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
        var curErr = ObjectNumericRule.ValidateCurrencyName(
            _repo.GetCurrencyObjectNames(), resultName,
            isMoney: ObjectNumericRule.IsMoneyRow(
                AfterRows[0].QtyField.Value, AfterRows[0].MassField.Value, AfterRows[0].SumField.Value));
        if (curErr is not null)
        {
            AfterRows[0].NameField.Invalid = true;
            _dialog.ShowMessage(curErr);
            return false;
        }

        var resultSum = ParseMoney(AfterRows[0].SumField.Value);

        // ИЗМЕРИТЕЛЬ РЕЗУЛЬТАТА — ПО ВЫБОРУ ПОЛЬЗОВАТЕЛЯ: заполнено «Количество» — штучный,
        // «Масса» — весовой; ровно одно из двух (правило Системы: числовое поле одно).
        var qtyText = (AfterRows[0].QtyField.Value ?? string.Empty).Trim();
        var massText = (AfterRows[0].MassField.Value ?? string.Empty).Trim();

        // ТЕКСТ В ЧИСЛОВОМ ПОЛЕ — НЕДОПУСТИМЫЙ ФОРМАТ (тест пользователя № 16, 14.09.2026): прежде
        // он считался «поле не задано» и при заполненной массе молча пропадал.
        if (ObjectNumericRule.FirstBad(AfterRows[0].QtyField, AfterRows[0].MassField) is { } badField)
        {
            ActiveTab = 1;
            badField.Invalid = true;
            return Fail(ObjectNumericRule.FormatMessage(badField.Name), badField);
        }

        var hasQty = ObjectNumericRule.IsSet(qtyText);
        var hasMass = ObjectNumericRule.IsSet(massText);

        if (hasQty == hasMass)
        {
            ActiveTab = 1;
            return Fail(hasQty
                    // Редакция пользователя, 14.09.2026.
                    ? "Заполните одно числовое поле: либо «Количество» (штучный объект), либо «Масса» (весовой)."
                    : "Впишите число результата: «Количество» (штучный объект) либо «Масса» (весовой).",
                hasQty ? AfterRows[0].MassField : AfterRows[0].QtyField);
        }

        int? resultQty = null;
        double? resultMass = null;
        if (hasQty)
        {
            if (!int.TryParse(qtyText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var q) || q < 1)
            {
                ActiveTab = 1;
                return Fail("«Количество» результата – целое число не меньше 1.", AfterRows[0].QtyField);
            }

            resultQty = q;
        }
        else
        {
            if (!double.TryParse(massText.Replace(',', '.'), NumberStyles.Any,
                    CultureInfo.InvariantCulture, out var massValue)
                || Math.Round(massValue, 4, MidpointRounding.AwayFromZero) <= 0d)
            {
                ActiveTab = 1;
                return Fail("«Масса» результата должна быть положительным числом.", AfterRows[0].MassField);
            }

            resultMass = Math.Round(massValue, 4, MidpointRounding.AwayFromZero);
        }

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

            if (_meltUnits)
            {
                _repo.MeltUnits(_source.ObjectId, resultName, resultSum,
                    regDate, opTime, commentOrNull,
                    expensePhaseValues, incomePhaseValues, operationValues, createdNames, addedWork,
                    resultMass, resultQty);
            }
            else
            {
                _repo.RemeltObject(_source.ObjectId, resultName, resultSum,
                    regDate, opTime, commentOrNull,
                    expensePhaseValues, incomePhaseValues, operationValues, createdNames,
                    resultMass, addedWork, resultQty);
            }
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось {(_meltUnits ? "сплавить" : "расплавить")} объект.\n{ex.Message}");
            return false;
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
