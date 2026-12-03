using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// Строка сеток окна актуализации планового расхода: только показ (значки + числа),
/// одно числовое поле может быть правимым (плановый расход). Числа хранятся в
/// <see cref="FieldEntry"/> — как в остальных окнах, чтобы столбцы привязывались одинаково.
/// </summary>
public sealed class DeleteActualizeRow : IFieldRow, IMeasureRow, IUnitRow
{
    public FieldEntry CounterpartyField { get; } = new() { Name = "Контрагент", IsReadOnly = true, IsObjectLevel = true };

    private readonly int _typeField;
    private UnitProxy? _unit;

    /// <summary>Новый интерфейс величин (05.10.2026): «Число» и «Ед.» – по определяющему измерителю строки.</summary>
    public FieldEntry? UnitNumberField => _unit?.Number;

    public FieldEntry? UnitField => _unit?.Unit;

    public bool HasUnit => _unit is not null;

    public bool AttachDefaultUnit()
    {
        _unit = UnitProxy.Attach(NameField.Value, Measures.ByCode(_typeField), FieldOf, FormFields);
        return _unit is not null;
    }

    private readonly FieldEntry[] _fields = new FieldEntry[Measures.Count];

    /// <summary>Прежняя подпись тройкой — обёртка над перечнем (этап 3, 27.09.2026).</summary>
    public DeleteActualizeRow(int objectType, bool composite, bool complex, int futureStatus,
        string name, string qty, string mass, string sum, bool editableField, int typeField,
        string? work = null)
        : this(objectType, composite, complex, futureStatus, name, ValuesOf(qty, mass, sum), editableField, typeField, work)
    {
    }

    private static string[] ValuesOf(string qty, string mass, string sum)
    {
        var v = Enumerable.Repeat(string.Empty, Measures.Count).ToArray();
        v[Measures.Qty.Code] = qty;
        v[Measures.Mass.Code] = mass;
        v[Measures.Sum.Code] = sum;
        return v;
    }

    /// <param name="values">Показанные числа в порядке перечня измерителей (пусто — показателя нет).</param>
    /// <param name="typeField">Код определяющего измерителя — единственное правимое поле (при <paramref name="editableField"/>).</param>
    public DeleteActualizeRow(int objectType, bool composite, bool complex, int futureStatus,
        string name, IReadOnlyList<string> values, bool editableField, int typeField,
        string? work = null)
    {
        _typeField = typeField;
        ObjectType = objectType;
        Composite = composite;
        Complex = complex;
        PlannedStatus = futureStatus;

        NameField = new FieldEntry { Name = "Название", Value = name, IsReadOnly = true };
        foreach (var m in Measures.All)
        {
            _fields[m.Code] = new FieldEntry
            {
                Name = m.Field,
                Value = m.Code < values.Count ? values[m.Code] : string.Empty,
                IsReadOnly = !(editableField && typeField == m.Code)
            };
        }

        // РАБОЧЕЕ ВРЕМЯ — СПРАВОЧНО и только для чтения. Значение задаёт окно: где оно
        // известно — число, где нет — знак вопроса (пустая ячейка означала бы ноль).
        WorkField = new FieldEntry
        {
            Name = AL.Data.WorkTimeRule.Column,
            Value = work ?? AL.Data.WorkTimeRule.Unknown,
            IsReadOnly = true
        };

        // Значки формы — свои строки: в таблице они столбцы, а в форме такие же поля.
        FormFields.Add(new FieldEntry { Name = "Фт", IconKind = "ObjectType", IconValue = ObjectType, IsReadOnly = true });
        FormFields.Add(new FieldEntry { Name = "Сч", IconKind = "Composite", IconValue = Composite, IsReadOnly = true });
        FormFields.Add(new FieldEntry { Name = "Вщ", IconKind = "Complex", IconValue = Complex, IsReadOnly = true });
        FormFields.Add(new FieldEntry { Name = "Пл", IconKind = "Future", IconValue = PlannedStatus, IsReadOnly = true });

        // «Рз» — там же, где «Пл» (решение пользователя, 12.09.2026): в форме то же, что в таблице.
        // Резервирование выключено в «Параметрах системы» – строки нет (17.09.2026).
        if (CurrentObjectsViewModel.ReserveEnabled)
        {
            ReserveField = new FieldEntry
            {
                Name = AL.Data.ObjectReserve.ShortName, IconKind = "Reserve", IconValue = false, IsReadOnly = true
            };
            FormFields.Add(ReserveField);
        }
        FormFields.Add(NameField);
        foreach (var m in Measures.All)
        {
            FormFields.Add(_fields[m.Code]);
        }

        if (UserSettings.Current.ShowWorkTime)
        {
            FormFields.Add(ConsumedField);   // Пв и Ов вместо Труда (16.10.2026)
            FormFields.Add(SpentField);
        }
        FormFields.Add(CounterpartyField);

    }



    /// <summary>
    /// СТРОКИ ФОРМЫ — тот же объект, показанный сверху вниз. Вид «Форма» есть во всех окнах
    /// операций, а у актуализации планового расхода его не было вовсе (замечено пользователем).
    /// Поля ТЕ ЖЕ САМЫЕ, что в столбцах таблицы: правка в одном виде тут же видна в другом.
    ///
    /// Порядок как во всех списках Системы: Тип, Сч, Вщ, Пл, Название, числа, «Рв».
    /// </summary>
    public ObservableCollection<FieldEntry> FormFields { get; } = new();

    /// <summary>Строка «Место хранения» (21.10.2026; null – не показывается) – в форме после «Названия», в таблице – столбцом (CatalogProps).</summary>
    public FieldEntry? PlaceField { get; private set; }

    /// <summary>Свойства объекта для столбцов таблицы (Views.CatalogPropColumns): здесь – только место хранения.</summary>
    public IReadOnlyList<FieldEntry> CatalogProps => PlaceField is { } p ? new[] { p } : Array.Empty<FieldEntry>();

    /// <summary>Показать место хранения объекта (решение пользователя, 21.10.2026; прежде окно о нём молчало).</summary>
    public void SetPlace(string column, string value)
    {
        PlaceField = new FieldEntry { Name = column, Value = value, IsReadOnly = true, IsObjectLevel = true };
        FormFields.Insert(FormFields.IndexOf(NameField) + 1, PlaceField);
    }

    /// <summary>«Рв» строки — справочно (см. конструктор).</summary>
    public FieldEntry WorkField { get; }

    /// <summary>Пв и Ов строки – справочно (решение пользователя, 16.10.2026: Труд – расчётный); окну неизвестны – «?».</summary>
    public FieldEntry ConsumedField { get; } = new() { Name = AL.Data.Labor.ConsumedShort, Value = AL.Data.WorkTimeRule.Unknown, IsReadOnly = true };

    public FieldEntry SpentField { get; } = new() { Name = AL.Data.Labor.SpentShort, Value = AL.Data.WorkTimeRule.Unknown, IsReadOnly = true };

    /// <summary>0 — штучный, 1 — весовой, 2 — денежный (для значка «Тип»); задаётся явно.</summary>
    public int ObjectType { get; }
    public bool Composite { get; }
    public bool Complex { get; }

    /// <summary>0 — не плановый (пусто), 1 — плановый в срок (серый «Пл»), 2 — просроченный (красный).</summary>
    public int PlannedStatus { get; }

    /// <summary>
    /// ЗАРЕЗЕРВИРОВАН ЛИ ОБЪЕКТ (решение пользователя, 12.09.2026): по нему в таблице рисуется
    /// значок «Рз». Ставит окно; строка формы держится того же значения.
    /// </summary>
    public bool Reserved
    {
        get => _reserved;
        set
        {
            _reserved = value;
            if (ReserveField is not null)
            {
                ReserveField.IconValue = value;
            }
        }
    }

    private bool _reserved;

    /// <summary>Значок «Рз» для формы.</summary>
    public FieldEntry? ReserveField { get; }

    public FieldEntry NameField { get; }
    public FieldEntry QtyField => FieldOf(Measures.Qty);
    public FieldEntry MassField => FieldOf(Measures.Mass);
    public FieldEntry SumField => FieldOf(Measures.Sum);
    // Новые измерители (этап 3, 27.09.2026) — те же поля перечня, для привязок разметки.
    public FieldEntry VolumeField => FieldOf(Measures.Volume);
    public FieldEntry LengthField => FieldOf(Measures.Length);
    public FieldEntry AreaField => FieldOf(Measures.Area);

    /// <summary>Поле показателя по измерителю.</summary>
    public FieldEntry FieldOf(Measure m) => _fields[m.Code];

    /// <summary>Строки формы – по показываемым измерителям окна (см. ShownMeasures).</summary>
    public void ApplyShownMeasures(Func<Measure, bool> shown) => ShownMeasures.Sync(FormFields, FieldOf, shown);

    /// <summary>Правимое числовое поле строки (тип-определяющее) — по коду измерителя.</summary>
    public FieldEntry? TypeField(int typeField) => FieldOf(Measures.ByCode(typeField));

    /// <summary>Поле за ячейкой столбца — для общего механизма правки (<see cref="IFieldRow"/>):
    /// зелёная обводка редактируемой ячейки и запрет правки нередактируемых.</summary>
    public FieldEntry? FieldForColumn(string? columnHeader) => columnHeader switch
    {
        "Название" => NameField,
        "Контрагент" => CounterpartyField,
        "Число" => UnitNumberField,
        "Ед." or "Единица измерения" or "Ед. измерения" => UnitField, // список единиц – в рамке, как прочие правимые (06.10.2026)
        // КОРОТКИЕ ЗАГОЛОВКИ таблицы («К», «М», «Н», «О», «Д», «П») и полные — те же поля: в режиме
        // таблицы столбцы подписаны буквами, в форме остаются полные названия.
        _ => Measures.ByShortOrField(columnHeader) is { } m ? FieldOf(m) : null
    };
}

/// <summary>
/// Встроенное окно «Актуализировать плановый расход» (окно 2 после выбора объекта).
/// По образцу других операций — два ярлыка «Было»/«Станет».
///
/// «Было» — ДВА объекта: плановый расход (отрицательный, ярко-красный, значок «Пл»;
/// число ПРАВИТСЯ — какую часть списать) и фактический тёзка (только показ, без «Пл»),
/// у которого списываемое поле МЕНЯЕТСЯ вслед за плановым (частичная актуализация).
///
/// «Станет» — остатки после актуализации: остаток фактического (то, что было сверх
/// расхода) и/или недосписанный остаток расхода (снова отрицательный плановый). Полное
/// списание — оба объекта исчезают, ярлык пуст.
/// </summary>
public sealed partial class ActualizeDeleteViewModel : ObservableObject
{
    private readonly OperationInputFeedback _signFeedback = new();
    private readonly IReferenceRepository _repo;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;

    private readonly int _planId;
    private readonly int _factId;

    /// <summary>Места хранения строк «Было» (21.10.2026): пусто – основное место.</summary>
    public IReadOnlyList<string> CatalogPropertyColumns { get; private set; } = Array.Empty<string>();

    private void SetPlace(DeleteActualizeRow row, int objectId)
    {
        try
        {
            var place = AL.Data.ObjectStorage.Norm(_repo.GetObjectPlaces(new[] { objectId }).TryGetValue(objectId, out var p) ? p : null);
            row.SetPlace(_repo.StorageColumn, place.Length > 0 ? place : _repo.MainStorageName);
            row.PlaceField!.IsHidden = _repo.IsFieldHidden(ObjectStorage.Table, _repo.StorageColumn);
            CatalogPropertyColumns = new[] { _repo.StorageColumn };
        }
        catch
        {
            // не прочиталось – строки места нет (сведения справочные)
        }
    }
    private readonly int _typeField;      // код измерителя: 0 — количество, 1 — масса, 2 — номинал, дальше по перечню
    private readonly Measure _measure;    // определяющий измеритель планового расхода (по коду)
    private readonly string _name;

    private readonly decimal _storedMagnitude; // всё запланированное к списанию (положительное)
    private readonly decimal _factAvail;       // наличие фактического тёзки (по типу)
    private readonly bool _composite;
    private readonly bool _complex;

    private DeleteActualizeRow _planRow = null!;
    private DeleteActualizeRow? _factRow;

    private decimal _magnitude;               // текущая списываемая величина (по правке плана)
    private bool _adjusting;
    private (int OperationId, int Subject, DateTime Moment, decimal Amount, double Work)? _correction;

    private ActualizeDeleteViewModel(IReferenceRepository repo, IDialogService dialog, IShellHost shell,
        NegativePlanPreview preview)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;

        _planId = preview.PlanId;
        _typeField = preview.TypeField;
        _measure = Measures.ByCode(_typeField);
        _name = string.IsNullOrWhiteSpace(preview.Name) ? "без названия" : preview.Name;
        _composite = preview.Composite;
        _complex = preview.Complex;
        HasFactual = preview.HasFactual;
        _factId = preview.FactId;

        // Величины — по всем измерителям (этап 3, 27.09.2026): берём показатель определяющего.
        _storedMagnitude = preview.PlanAmounts.Value(_measure);
        _factAvail = preview.FactAmounts.Value(_measure);

        _magnitude = _storedMagnitude;

        // РЕЖИМ — ПОСЛЕДНИЙ, С КОТОРОГО ВЫШЛИ (тест пользователя № 33, 15.09.2026).
        _isFormMode = true; // На стороне всегда один объект.
        Build();
    }

    private const string ViewModeKey = "op:actualize-delete";

    internal static ActualizeDeleteViewModel CreateCorrection(IReferenceRepository repo, IDialogService dialog,
        IShellHost shell, NegativePlanPreview preview, TemplateSample sample, DateTime moment, decimal taken, int subject)
    {
        var editor = new ActualizeDeleteViewModel(repo, dialog, shell, preview);
        TemplateReplay.FillProperties(editor.Fields, sample, sample.Main with { FutureOffset = null }, editor.Labour,
            FOpTime, DateFormat);
        var time = editor.Fields.First(f => f.Name == FOpTime);
        time.Value = moment.ToString(DateFormat, CultureInfo.CurrentCulture);
        TryParseDate(time.Value, out var displayedMoment);
        editor._planRow.TypeField(editor._typeField)!.Value = editor.Fmt(-taken);
        editor.Labour.TryRead(out var work, out _);
        editor._correction = (sample.Main.Id, subject, displayedMoment, taken, work);
        return editor;
    }

    /// <summary>
    /// Открыть окно для планового расхода. null — объект не подходит (не плановый расход),
    /// окно открывать не нужно. Нет фактического тёзки — окно открывается, но предупредит
    /// и не даст актуализировать.
    /// </summary>
    public static ActualizeDeleteViewModel? TryCreate(IReferenceRepository repo, IDialogService dialog,
        IShellHost shell, object objectId)
    {
        NegativePlanPreview? preview;
        try
        {
            preview = repo.GetNegativePlanPreview(objectId);
        }
        catch (Exception ex)
        {
            dialog.ShowError($"Не удалось прочитать плановый расход. {ex.Message}");
            return null;
        }

        if (preview is null)
        {
            dialog.ShowMessage("Это не плановый расход: актуализировать нечего.");
            return null;
        }

        return new ActualizeDeleteViewModel(repo, dialog, shell, preview);
    }

    public const string DateFormat = "dd-MM-yyyy HH:mm";
    public const string FRegTime = "Момент регистрации";
    public const string FOpTime = "Момент операции";
    public const string FComment = "Комментарий";

    public IShellHost Shell => _shell;

    public string HeaderText => _correction.HasValue ? "Исправить" : "2. Актуализировать плановый расход";
    public string BeforeHeader => "Было";
    public string AfterHeader => "Станет";
    public string CommitText => _correction.HasValue ? "Исправить" : "Актуализировать";

    /// <summary>
    /// Нижняя таблица: время операции, комментарий, свойства операции и свойства РАСХОДНОЙ
    /// фазы (у планового расхода приходной фазы нет). Как в окне «Удалить».
    /// </summary>
    public ObservableCollection<FieldEntry> Fields { get; } = new();

    /// <summary>Правимая строка (плановый расход) — по ней окно разрешает правку только её.</summary>
    public DeleteActualizeRow PlanRow => _planRow;

    /// <summary>Название правимого числового поля — для СООБЩЕНИЙ (в них буквы «К»/«М»/«Н»
    /// ничего не скажут). Со столбцами таблицы его не сверяют: правку разрешает
    /// <see cref="FieldEntry.IsReadOnly"/> самой строки.</summary>
    public string EditableHeader => _measure.Field;

    public ObservableCollection<DeleteActualizeRow> BeforeRows { get; } = new();

    /// <summary>Показываемые измерители окна: О, Д, П – по правилу показа (см. ShownMeasures); строки подключены.</summary>
    public ShownMeasures Shown => _shown ??= new ShownMeasures().Track(BeforeRows);

    private ShownMeasures? _shown;

    // AfterRows ЗДЕСЬ БОЛЬШЕ НЕТ. Ярлык «Станет» у этой операции пуст всегда — актуализация
    // планового расхода ничего нового не создаёт, — и вместо вечно пустой таблицы объектов
    // окно показывает пустую ФОРМУ (см. ActualizeDeleteView). Коллекция, которую никто не
    // наполнял, только вводила бы в заблуждение.

    /// <summary>Есть ли фактический объект: без него актуализировать нечем.</summary>
    public bool HasFactual { get; }


    // ==================== Вид: таблица / форма ====================

    /// <summary>
    /// ВИД «ФОРМА» (по умолчанию — таблица, как открывалось окно и раньше). Вид «Форма» есть
    /// во всех окнах операций, а у актуализации планового расхода его не было вовсе — нарушение
    /// общего устройства (замечено пользователем).
    /// </summary>
    [ObservableProperty]
    private bool _isFormMode;

    /// <summary>Показывать таблицу (обе строки «Было» разом).</summary>
    public bool ShowsTable => !IsFormMode;

    /// <summary>Показывать форму (поля текущей строки сверху вниз).</summary>
    public bool ShowsForm => IsFormMode;

    partial void OnIsFormModeChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowsTable));
        OnPropertyChanged(nameof(ShowsForm));
        AL.Services.UserSettings.Current.SetFormMode(ViewModeKey, value);
        AL.Services.UserSettings.Current.Save();
        ViewModeChanged?.Invoke();
    }

    /// <summary>«Вид сменился — поставьте курсор в правку» — окну (см. ActualizeDeleteView).</summary>
    public event Action? ViewModeChanged;

    /// <summary>Строка, показанная формой: плановый расход либо фактический тёзка.</summary>
    [ObservableProperty]
    private DeleteActualizeRow? _beforeCurrent;

    private int _beforeIndex;

    /// <summary>Положение в списке строк «Было»: «1 / 2».</summary>
    public string BeforePosition =>
        BeforeRows.Count == 0 ? "0 / 0" : $"{_beforeIndex + 1} / {BeforeRows.Count}";

    /// <summary>
    /// ПРИТУХАНИЕ КНОПОК НАВИГАЦИИ: на первой строке недоступны «первая»/«предыдущая», на
    /// последней — «следующая»/«последняя». Правило Системы общее для всех окон.
    /// </summary>
    private bool CanGoBackBefore() => BeforeRows.Count > 0 && _beforeIndex > 0;

    private bool CanGoForwardBefore() => BeforeRows.Count > 0 && _beforeIndex < BeforeRows.Count - 1;

    private void NotifyNavBefore()
    {
        FirstBeforeCommand.NotifyCanExecuteChanged();
        PrevBeforeCommand.NotifyCanExecuteChanged();
        NextBeforeCommand.NotifyCanExecuteChanged();
        LastBeforeCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanGoBackBefore))] private void FirstBefore() => MoveBefore(0);
    [RelayCommand(CanExecute = nameof(CanGoBackBefore))] private void PrevBefore() => MoveBefore(_beforeIndex - 1);
    [RelayCommand(CanExecute = nameof(CanGoForwardBefore))] private void NextBefore() => MoveBefore(_beforeIndex + 1);
    [RelayCommand(CanExecute = nameof(CanGoForwardBefore))] private void LastBefore() => MoveBefore(BeforeRows.Count - 1);

    private void MoveBefore(int index)
    {
        if (BeforeRows.Count == 0)
        {
            BeforeCurrent = null;
            OnPropertyChanged(nameof(BeforePosition));
            NotifyNavBefore();
            return;
        }

        _beforeIndex = Math.Clamp(index, 0, BeforeRows.Count - 1);
        BeforeCurrent = BeforeRows[_beforeIndex];
        OnPropertyChanged(nameof(BeforePosition));
        NotifyNavBefore();
    }

    [ObservableProperty]
    private int _activeTab;

    private void Build()
    {
        // Участник – плановый объект своего измерителя (О, Д, П – по правилу показа, MeasureDisplay).
        Shown.Update(new[] { Amounts.Single(Measures.ByCode(_typeField), 1m) });

        // Плановый расход: отрицательное число (красным), значок «Пл», тип-поле правится.
        _planRow = new DeleteActualizeRow(_typeField, _composite, _complex, futureStatus: 1, _name,
            ValuesAt(Fmt(-_storedMagnitude)), editableField: true, _typeField);

        // «Рз» (решение пользователя, 12.09.2026): отложена ли вещь под это основание. Значок
        // обязан быть виден и здесь — в форме и в таблице, как в списках объектов.
        var groundReserved = false;
        try
        {
            groundReserved = _repo.GetObjectsInfo(new[] { _planId }).FirstOrDefault()?.Reserved ?? false;
        }
        catch
        {
            // Не прочиталось — значок покажет «свободно»: сведения справочные.
        }

        _planRow.Reserved = groundReserved;
        WorkRow.ApplyVisibility(new[] { _planRow.ConsumedField, _planRow.SpentField }, _repo);
        SetPlace(_planRow, _planId);
        _planRow.CounterpartyField.Value = ObjectCounterpartyField.Read(_repo, _planId).Value;

        var typeField = _planRow.TypeField(_typeField)!;
        typeField.PropertyChanged += OnPlanFieldChanged;
        BeforeRows.Add(_planRow);

        // Фактический тёзка: списываемое поле = min(расход, наличие); без «Пл».
        if (HasFactual)
        {
            var writeoff = Math.Min(_storedMagnitude, _factAvail);
            _factRow = new DeleteActualizeRow(_typeField, _composite, _complex, futureStatus: 0, _name,
                ValuesAt(Fmt(writeoff)), editableField: false, _typeField);
            // Фактическая строка — ЭТО И ЕСТЬ РЕЗЕРВ, когда основание отложено: актуализация
            // сперва ищет свой резерв и только потом подходящего тёзку (п. 15 ТЗ).
            _factRow.Reserved = groundReserved;
            WorkRow.ApplyVisibility(new[] { _factRow.ConsumedField, _factRow.SpentField }, _repo);
            SetPlace(_factRow, _factId);
            _factRow.CounterpartyField.Value = ObjectCounterpartyField.Read(_repo, _factId).Value;
            BeforeRows.Add(_factRow);
        }

        MoveBefore(0);
        BuildBottomFields();
        // «Станет» всегда пустой: все изменения — в «Было» (плановое ↔ фактическое).
    }

    /// <summary>
    /// Нижняя таблица (по образцу окна «Удалить»): время операции (правится), комментарий,
    /// свойства операции и свойства РАСХОДНОЙ фазы. Приходной фазы у планового расхода нет,
    /// поэтому свойства прихода не показываем — их некуда записать.
    /// </summary>
    /// <summary>«Работа выполнена» – на списываемый фактический объект (решение пользователя, 18.10.2026).</summary>
    public LabourField Labour { get; } = new();

    private void BuildBottomFields()
    {
        Fields.Clear();

        var now = AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture);
        Fields.Add(RegistrationClock.Track(new FieldEntry { Name = FRegTime, Value = now, IsReadOnly = true }));
        Fields.Add(new FieldEntry { Name = FOpTime, IsDate = true, Value = now, AllowsFutureMoment = () => false });
        // Запасной текст — заводской «10 · Комментарий», тот же, которым подставляется запись
        // операции, если окно комментария не дало: иначе поле показывало бы пусто, а в журнал
        // уходило бы «[Актуализировали]» — и пользователь видел бы в журнале не то, что вводил.
        Fields.Add(new FieldEntry { Name = FComment, IsHidden = _repo.IsFieldHidden("Поля операции", "Комментарий"), Value = OperationDefaults.ForComment(10) });

        foreach (var of in _repo.GetOperationFields())
        {
            Fields.Add(new FieldEntry
            {
                Name = of.Name,
                Value = OperationDefaults.For(10, of.Name),
                SourceFieldId = of.Id,
                FieldGroup = "operation", Suggestions = _repo.GetFieldSuggestions(of.Name, null)
            });
        }

        foreach (var pf in _repo.GetPhaseFields(isExpense: true))
        {
            Fields.Add(new FieldEntry
            {
                Name = AL.Data.PhaseFieldRule.Named(pf.Name, true),
                Value = OperationDefaults.For(10, pf.Name),
                SourceFieldId = pf.Id,
                FieldGroup = "phaseExpense", Suggestions = _repo.GetFieldSuggestions(pf.Name, true)
            });
        }

        // «РАБОТА ВЫПОЛНЕНА» (решение пользователя, 18.10.2026) – последней строкой: время вписывается на списываемый фактический
        // объект, затем он выбывает.
        Labour.AddTo(Fields, 10, _repo);
    }

    private void OnPlanFieldChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_adjusting || e.PropertyName != nameof(FieldEntry.Value))
        {
            return;
        }

        // МГНОВЕННО (на каждый ввод — привязка PropertyChanged): при корректном отрицательном
        // значении фактическая строка сразу зеркалит списываемую величину. Мид-тайпинг НЕ
        // ругаемся и НЕ откатываем — окончательная проверка и сообщения при «Актуализировать».
        var field = _planRow.TypeField(_typeField)!;
        if (ValidatePlan((field.Value ?? string.Empty).Trim(), out var magnitude) is null)
        {
            _signFeedback.Reset(field);
            _magnitude = magnitude;
            UpdateFact();
        }
    }

    /// <summary>Проверить введённый плановый расход. Возвращает сообщение об ошибке или null.</summary>
    private string? ValidatePlan(string text, out decimal magnitude)
    {
        magnitude = 0m;
        if (string.IsNullOrWhiteSpace(text))
        {
            return NumericField.EmptyMessage;
        }

        var norm = text.Replace(',', '.');
        if (!double.TryParse(norm, NumberStyles.Any, CultureInfo.InvariantCulture, out var v))
        {
            return NumericField.InvalidFormatMessage;
        }

        if (v >= 0)
        {
            return OperationInputFeedback.Negative;
        }

        if (_measure.IsInteger && Math.Abs(v - Math.Round(v)) > 1e-9)
        {
            return NumericField.IntegerMessage;
        }

        var mag = (decimal)(-v);
        if (mag <= 0m)
        {
            return NumericField.GreaterThanZeroMessage;
        }

        if (mag > _storedMagnitude + 0.0000001m)
        {
            return OperationInputFeedback.ExceedsOriginal;
        }

        magnitude = mag;
        return null;
    }

    /// <summary>
    /// Зеркалирование в фактическую строку: списываемое поле = min(|расход|, наличие).
    /// Фактическую не показываем выше плановой — превышение к актуализации не относится.
    /// </summary>
    private void UpdateFact()
    {
        if (_factRow is null)
        {
            return;
        }

        var writeoff = Math.Min(_magnitude, _factAvail);
        var factField = _factRow.TypeField(_typeField)!;
        _adjusting = true;
        try { factField.Value = Fmt(writeoff); }
        finally { _adjusting = false; }
    }

    /// <summary>Выполнить актуализацию планового расхода. true — окно можно закрыть.</summary>
    public bool TryCommit()
    {
        if (!TextLengthRule.Validate(_dialog, Fields, BeforeRows.SelectMany(row => row.FormFields))) return false;
        using var tool = Labour.UseTool();
        // С ЧИСТОГО ЛИСТА: старые пометки «неверно» снимаем (см. InvalidMarks).
        InvalidMarks.Clear(Fields);
        InvalidMarks.ClearRows(BeforeRows);

        if (!HasFactual)
        {
            _dialog.ShowMessage($"Нет фактического объекта «{_name}»: актуализировать плановый расход нечем.");
            return false;
        }

        // Проверить текущее значение плана (на случай незафиксированной правки).
        var field = _planRow.TypeField(_typeField)!;
        var err = ValidatePlan((field.Value ?? string.Empty).Trim(), out var magnitude);
        if (err is not null)
        {
            // КУРСОР НА НЕЛАДНОЕ ЧИСЛО (общее правило, см. FieldFocus): плановая строка —
            // первая на ярлыке «Было», и форма должна показывать именно её.
            MoveBefore(0);
            ActiveTab = 0;
            _signFeedback.Show(_dialog, field, err);
            return false;
        }

        _magnitude = magnitude;

        // Нижняя таблица: время операции, комментарий, свойства операции и расходной фазы.
        FieldEntry? Field(string n) => Fields
            .FirstOrDefault(f => string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase));
        string Get(string n) => Field(n)?.Value ?? string.Empty;

        if (!TryParseDate(Get(FOpTime), out var opTime))
        {
            return OperationInputFeedback.Fail(_dialog,
                "Ошибочный формат «Момента операции»: ожидается ДД-ММ-ГГГГ ЧЧ:ММ.", Field(FOpTime));
        }

        if (!TryParseDate(Get(FRegTime), out var regDate))
            return OperationInputFeedback.Fail(_dialog,
                "Ошибочный формат «Момента регистрации»: ожидается ДД-ММ-ГГГГ ЧЧ:ММ.", Field(FRegTime));
        if (!OperationTimeRule.ValidateRegistration(_repo, new[] { _planId, _factId },
                regDate, _dialog, Field(FRegTime))) return false;

        // Актуализация не бывает плановой (будущей): время операции не может быть больше
        // времени регистрации. Иначе получилась бы «запланированная актуализация» — бессмыслица.
        if (opTime > regDate)
        {
            return OperationInputFeedback.Fail(_dialog,
                "Плановая актуализация запрещена.", Field(FOpTime));
        }

        if (!Labour.TryRead(out var addedWork, out var workError))
        {
            return OperationInputFeedback.Fail(_dialog, workError ?? "Ошибочное значение трудового времени.", Labour.Field);
        }

        var comment = Get(FComment).Trim();

        var phaseValues = Fields
            .Where(f => f.FieldGroup == "phaseExpense" && f.SourceFieldId is int && !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value.Trim()))
            .ToList();

        var operationValues = Fields
            .Where(f => f.FieldGroup == "operation" && f.SourceFieldId is int && !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value.Trim()))
            .ToList();

        if (_correction is { } original && opTime == original.Moment
            && magnitude == original.Amount && addedWork == original.Work)
        {
            return LatestOperationEdit.TrySaveText(_repo, _dialog, original.OperationId, comment, Fields,
                group => group == "operation" ? operationValues : group == "phaseExpense"
                    ? phaseValues : Array.Empty<PhaseValueData>(), original.Subject);
        }

        // Всё запланированное списываем целиком (null → репозиторий возьмёт запланированную
        // величину); иначе — затребованную часть, остаток остаётся плановым.
        decimal? requested = magnitude >= _storedMagnitude ? null : magnitude;

        // НЕ ХВАТАЕТ ФАКТИЧЕСКОГО — СПРАШИВАЕМ (требование пользователя). Спишется столько,
        // сколько есть, а остаток так и останется плановым: узнать об этом человек должен ДО
        // записи, а не по изменившемуся списку после неё.
        //
        // СРАВНИВАЕМ С НАЛИЧИЕМ, А НЕ С ПЛАНОМ. Сознательно уменьшенная в «Было» величина —
        // тоже частичная актуализация, но её задал сам пользователь, и спрашивать его о том,
        // что он только что набрал, незачем.
        if (magnitude > _factAvail + 0.0000001m
            && !_dialog.Confirm("Объектов для полной актуализации недостаточно. Провести частичную?"))
        {
            return false;
        }

        try
        {
            // ДОЛГ ПЕРЕД ЧУЖИМ ГАСИТСЯ КАК СВОЕМУ, только половина контрагента не пишется
            // (извещений о погашении с 07.09.2026 нет — решение пользователя).
            _repo.ActualizeNegativePlan(_planId, out var counterpartyPairMissing, requested,
                opTime, comment.Length == 0 ? null : comment, phaseValues, operationValues, addedWork,
                _correction?.OperationId, _correction?.Subject);

            // Пара у контрагента не найдена (изменил/удалил): факт получателю всё равно создан —
            // просто сообщаем инициатору.
            if (counterpartyPairMissing)
            {
                _dialog.ShowMessage(
                    "Парный плановый объект у контрагента не найден (возможно, изменён "
                        + "или удалён). Несмотря на это, фактический объект создан: актуализация "
                        + "проведена.");
            }

            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось актуализировать плановый расход. {ex.Message}");
            return false;
        }
    }

    private static bool TryParseDate(string? s, out DateTime value)
    {
        if (DateTime.TryParseExact(s, DateFormat, CultureInfo.CurrentCulture, DateTimeStyles.None, out value))
        {
            return true;
        }

        return DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.None, out value);
    }

    /// <summary>Формат числа по измерителю (целое — количество; денежное — 0.00; прочие — до хранимой точности).</summary>
    private string Fmt(decimal value) => _measure.IsInteger
        ? decimal.ToInt32(_measure.Round(value)).ToString(CultureInfo.CurrentCulture)
        : _measure.IsMoney
            ? value.ToString("0.00", CultureInfo.CurrentCulture)
            : _measure.Round(value).ToString(CultureInfo.CurrentCulture);

    /// <summary>Показанные числа строки: значение в определяющем измерителе, прочие пусты.</summary>
    private string[] ValuesAt(string text)
    {
        var v = Enumerable.Repeat(string.Empty, Measures.Count).ToArray();
        v[_measure.Code] = text;
        return v;
    }
}
