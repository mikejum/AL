using System.Collections.ObjectModel;
using System.Globalization;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>
/// «Удалить», окно 2 — РУЧНОЙ ВВОД (открывается кнопкой «Удалить» при пустом выборе).
/// Пользователь вписывает название объекта (список из справочника + новое) и одно числовое
/// значение (оно задаёт тип: количество/масса/номинал).
///
/// По «Удалить»:
/// • если такой ФАКТИЧЕСКИЙ объект у субъекта есть — обычное удаление (немедленное или, при
///   будущей дате, плановое — через `DeleteObjectParts`);
/// • если объекта нет и дата операции НЕ будущая — отказ (удалять нечего);
/// • если объекта нет и дата БУДУЩАЯ — объект заводится в справочнике и регистрируется приход
///   ОТРИЦАТЕЛЬНОГО планового объекта (`RegisterPlannedDeparture`) — его затем актуализируют.
/// </summary>
public sealed partial class ManualDepartureViewModel : ObservableObject, IWorkTimeAware, IGiveWindow
{
    public const string DateFormat = "dd-MM-yyyy HH:mm";
    public const string FRegTime = "Момент регистрации";
    public const string FOpTime = "Момент операции";
    public const string FComment = "Комментарий";
    private const string FName = "Название";

    private readonly IReferenceRepository _repo;
    private readonly IAppState _appState;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;

    /// <summary>
    /// СВОЙСТВА НАЗВАНИЯ (Сорт, Марка и прочие поля справочника объектов) — тем же путём, что
    /// и в «Добавить» и «Изменить»: объект здесь описывается целиком, и без свойств описание
    /// неполно (замечено пользователем).
    /// </summary>
    private readonly ObjectCatalogFields _catalog;

    /// <summary>
    /// Свойства названия (Фт, Сч, Вщ): у нового названия их выбирает пользователь, у существующего
    /// они из эталона и заперты (решение пользователя, 11.09.2026).
    /// </summary>
    private readonly ObjectTraitFields _traits = new();

    /// <summary>Названия валют — один запрос на окно.</summary>
    private IReadOnlyCollection<string>? _currencyCache;

    private IReadOnlyCollection<string> CurrencyNames => _currencyCache ??= _repo.GetCurrencyObjectNames();

    /// <summary>Защита от повторного входа при программной правке знака.</summary>
    private bool _adjusting;
    private readonly OperationInputFeedback _signFeedback = new();
    private readonly FieldEntry _recipient = new() { Name = "Получатель", FieldGroup = "phaseExpense", IsCounterpartyChoice = true };
    private string RecipientName => ObjectCounterpartyField.ReadName(_recipient.Value);
    private readonly GiveSwitch _recipientSwitch = new(GiveKind.Transfer, new[] { GiveKind.Transfer, GiveKind.Exchange });
    public bool HasGiveSwitch => !_correctionOperationId.HasValue && RecipientName.Length > 0;
    public GiveSwitch? GiveSwitch => HasGiveSwitch ? _recipientSwitch : null;
    public void ChooseGive(GiveKind kind)
    {
        if (!HasGiveSwitch) return;
        _recipientSwitch.Choose(kind);
        OnPropertyChanged(nameof(CommitText));
    }

    public ManualDepartureViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
    {
        _repo = repo;
        _appState = appState;
        _dialog = dialog;
        _shell = shell;
        _catalog = new ObjectCatalogFields(repo, dialog);
        Build();
    }

    public IShellHost Shell => _shell;

    /// <summary>
    /// Заголовок и кнопка — ПО СМЫСЛУ ЗАПИСИ, как в окне «Удалить» по выбранному объекту
    /// (решение пользователя, 18.09.2026): будущий момент создаёт отрицательный плановый объект.
    /// </summary>
    public string HeaderText => _correctionOperationId.HasValue ? "2. Исправить"
        : RecipientName.Length > 0 ? Lang.T("2. Передать") : "2. Удалить объекты";

    public string CommitText => _correctionOperationId.HasValue ? "Исправить"
        : RecipientName.Length > 0 ? _recipientSwitch.ButtonText : "Удалить";

    /// <summary>«Сохранить как шаблон» – только текущим моментом: будущим «Удалить» шаблона нет (решение пользователя, 23.10.2026).</summary>
    public bool SavesTemplate => !_planned && !_correctionOperationId.HasValue;

    /// <summary>Момент операции позже регистрации — плановое выбытие.</summary>
    private bool _planned;

    /// <summary>
    /// У вписанного названия есть фактический объект субъекта в ЕДИНСТВЕННОМ экземпляре
    /// (количество 1): удаляется он только целиком, и в текущем моменте «Количество» заперто
    /// единицей — как в окне по выбранному объекту (решение пользователя, 18.09.2026). В плановом
    /// выбытии величина своя, и поле открыто.
    /// </summary>
    private bool _singleUnit;

    /// <summary>Объект: название (список справочника + новое) и числа (заполняется одно — оно задаёт тип).</summary>
    public ObservableCollection<FieldEntry> ObjectFields { get; } = new();

    /// <summary>
    /// Показываемые поля объекта: в новом интерфейсе величин (05.10.2026) вместо полей измерителей – «Число» и «Единица
    /// измерения» (данные – прежние ObjectFields), иначе сами ObjectFields.
    /// </summary>
    public IList<FieldEntry> ShownObjectFields => (IList<FieldEntry>?)_units?.Display ?? ObjectFields;

    private UnitFieldSet? _units;

    /// <summary>Связь «Фт» ↔ «Единица измерения» (новый интерфейс величин, 06.10.2026).</summary>
    private FormatUnitLink? _unitLink;

    /// <inheritdoc />
    public LabourField Labour { get; } = new();

    public void RefreshWorkTime()
    {
        WorkRow.Toggle(_repo, ObjectFields, UserSettings.Current.ShowWorkTime, AL.Data.WorkTimeRule.Unknown);
        Labour.SetVisible(UserSettings.Current.ShowWorkTime);
    }

    /// <summary>Нижняя таблица: время операции, комментарий, свойства операции и расходной фазы.</summary>
    public ObservableCollection<FieldEntry> Fields { get; } = new();

    private void Build()
    {
        IReadOnlyList<string> names;
        try { names = _repo.GetObjectCatalogNames(); }
        catch { names = Array.Empty<string>(); }

        // СВОЙСТВА НАЗВАНИЯ — Фт, Сч, Вщ — перед названием, как во всех списках объектов. У НОВОГО
        // названия (плановое выбытие не существующего объекта) их задаёт пользователь выпадающим
        // словарём, у существующего они из эталона и заперты (решение пользователя, 11.09.2026).
        foreach (var t in _traits.All)
        {
            ObjectFields.Add(t);
        }

        // Выбранный формат запирает числа — так же, как формат известного названия.
        _traits.FormatChanged += LockMeasure;

        ObjectFields.Add(new FieldEntry { Name = FName, Suggestions = names });

        // СВОЙСТВА НАЗВАНИЯ — СРАЗУ ЗА НАЗВАНИЕМ, ДО ЧИСЕЛ: тот же порядок, что во всех окнах
        // Системы (название, его свойства, числовые измерители). Прежде они шли за числами, и
        // порядок расходился с остальными окнами (замечено пользователем).
        //
        // У существующего названия свойства подставляются из справочника и правке не подлежат
        // (они принадлежат названию, а не объекту); у нового их вписывают здесь же, и запись
        // заведёт название вместе с ними.
        foreach (var f in _catalog.BuildFields(null))
        {
            ObjectFields.Add(f);
        }

        // Числа — по перечню измерителей (этап 3, 27.09.2026): К, М, Н, О, Д, П; заполняется одно.
        // О, Д, П – по правилу показа для ввода по названию (MeasureDisplay.ShownForCatalog).
        // Новый интерфейс величин (05.10.2026): поля – все форматы, показ – «Число» и «Единица измерения» (UnitFieldSet).
        var unitInput = NumberUnitPreview.Enabled;
        var numberFields = (unitInput ? Measures.All : MeasureDisplay.ShownForCatalog(_repo))
            .Select(m => new FieldEntry { Name = m.Field }).ToList();
        foreach (var f in numberFields)
        {
            ObjectFields.Add(f);
        }

        // «Рв» — СПРАВОЧНО и со знаком вопроса, при включённом показе. Объект здесь
        // ОПИСЫВАЕТСЯ вручную, а находится в базе уже при записи: сколько в нём вложенного
        // труда, окну неизвестно. Пустая ячейка означала бы НОЛЬ — неправду.
        if (UserSettings.Current.ShowWorkTime)
        {
            WorkRow.Add(_repo, ObjectFields, AL.Data.WorkTimeRule.Unknown);   // Пв и Ов вместо Труда (18.10.2026)
        }

        // Число показываем ОТРИЦАТЕЛЬНЫМ (красным), когда время операции больше времени
        // регистрации: это будущее выбытие — будет создан отрицательный плановый объект.
        // Знак меняем и при правке числа, и при правке времени операции.
        foreach (var f in numberFields)
        {
            f.PropertyChanged += OnSignSourceChanged;
        }

        var nameField = Field(ObjectFields, FName)!;
        nameField.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.Value))
            {
                // БЕЗ СООБЩЕНИЯ (решение пользователя): свойства известного названия просто
                // восстанавливаются из справочника.
                _catalog.Adjust(nameField.Value, PropertyFields, showMessage: false);

                // Свойства названия — по эталону (у нового открыты), измеритель — по формату.
                _traits.SetEtalonForName(_repo, nameField.Value, CurrencyNames);
                _singleUnit = IsSingleUnit(nameField.Value);
                LockMeasure();
            }
        };

        if (unitInput)
        {
            UnitShow.Refresh();
            _units = new UnitFieldSet(ObjectFields, () => nameField.Value, withNew: true);

            // «ФТ» ↔ «ЕДИНИЦА ИЗМЕРЕНИЯ» (решение пользователя, 06.10.2026; общий механизм): новое название – «???», единица
            // ставит «Фт», «Фт» – единицу; «???» при записи – окно «Единицы измерения» (TryCommit).
            _unitLink = FormatUnitLink.Attach(_traits, _units.Unit, () => nameField.Value, _units.RebuildItems);
        }

        var now = AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture);
        // Момент регистрации идёт по часам, а от него зависит знак чисел (плановое выбытие =
        // операция позже регистрации) — следим и за ним.
        var regField = RegistrationClock.Track(new FieldEntry { Name = FRegTime, Value = now, IsReadOnly = true });
        regField.PropertyChanged += OnSignSourceChanged;
        Fields.Add(regField);
        var opField = new FieldEntry { Name = FOpTime, IsDate = true, Value = now };
        opField.PropertyChanged += OnSignSourceChanged;
        Fields.Add(opField);
        Fields.Add(new FieldEntry { Name = FComment, IsHidden = _repo.IsFieldHidden("Поля операции", "Комментарий"), Value = OperationDefaults.For(14, FComment) });

        foreach (var of in _repo.GetOperationFields())
        {
            Fields.Add(new FieldEntry
            {
                Name = of.Name,
                Value = OperationDefaults.For(14, of.Name),
                SourceFieldId = of.Id,
                FieldGroup = "operation", Suggestions = _repo.GetFieldSuggestions(of.Name, null)
            });
        }

        foreach (var pf in _repo.GetPhaseFields(isExpense: true))
        {
            Fields.Add(new FieldEntry
            {
                Name = AL.Data.PhaseFieldRule.Named(pf.Name, true),
                Value = OperationDefaults.For(14, pf.Name),
                SourceFieldId = pf.Id,
                FieldGroup = "phaseExpense", Suggestions = _repo.GetFieldSuggestions(pf.Name, true)
            });
        }
        ObjectFields.Add(new FieldEntry { Name = "Контрагент", IsReadOnly = true, IsObjectLevel = true });
        _recipient.Suggestions = ObjectCounterpartyField.Suggestions(_repo);
        _recipient.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(FieldEntry.Value)) return;
            if (RecipientName.Length == 0) _recipientSwitch.Choose(GiveKind.Transfer);
            UpdateSign();
            OnPropertyChanged(nameof(HeaderText));
            OnPropertyChanged(nameof(CommitText));
            OnPropertyChanged(nameof(HasGiveSwitch));
        };
        Fields.Add(_recipient);
        Labour.AddTo(Fields, 14, _repo);
    }

    private void OnSignSourceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FieldEntry.Value) || _adjusting) return;
        if (_planned && sender is FieldEntry field
            && Measures.All.Any(m => ReferenceEquals(NumberField(m), field))
            && double.TryParse(field.Value.Replace(',', '.'), NumberStyles.Any,
                CultureInfo.InvariantCulture, out var number) && number >= 0)
        {
            if (_signFeedback.Pending) return;
            _signFeedback.Begin(field, OperationInputFeedback.Negative);
            // После фиксации ячейки только предупреждаем; число исправляет пользователь.
            void Reject()
            {
                _signFeedback.Show(_dialog, field, OperationInputFeedback.Negative);
            }
            if (System.Windows.Application.Current is { } app)
                app.Dispatcher.BeginInvoke(new Action(Reject), System.Windows.Threading.DispatcherPriority.Background);
            else Reject();
            return;
        }
        if (sender is FieldEntry edited && Measures.All.Any(m => ReferenceEquals(NumberField(m), edited)))
            _signFeedback.Reset(edited);
        UpdateSign();
    }

    /// <summary>
    /// Показать вписанное число со знаком МИНУС, если время операции больше времени
    /// регистрации (будущее выбытие → отрицательный плановый объект). Значение в базу уходит
    /// по МОДУЛЮ (см. TryReadNumbers). Красный цвет даёт шаблон «Значение» (NegToRed).
    /// </summary>
    private void UpdateSign()
    {
        if (_adjusting)
        {
            return;
        }

        string? Get(string n) => Fields
            .FirstOrDefault(f => string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase))?.Value;

        var planned = TryParseDate(Get(FRegTime), out var r)
                      && TryParseDate(Get(FOpTime), out var o) && o > r;

        var signChanged = planned != _planned;
        if (signChanged)
        {
            _planned = planned;
            OnPropertyChanged(nameof(HeaderText));
            OnPropertyChanged(nameof(CommitText));
            OnPropertyChanged(nameof(SavesTemplate));

            // Единственная штука: в плановом выбытии «Количество» открыто, в текущем — заперто.
            LockMeasure();
        }

        _adjusting = true;
        try
        {
            foreach (var m in Measures.All)
            {
                var fld = NumberField(m);
                if (fld is not null)
                {
                    if (signChanged) _signFeedback.Reset(fld);
                    if (!_signFeedback.IsInvalid(fld)) fld.Value = ApplySign(fld.Value, planned);
                }
            }
        }
        finally
        {
            _adjusting = false;
        }
    }

    private static string ApplySign(string? value, bool negative)
    {
        var t = (value ?? string.Empty).Trim();
        if (t.Length == 0)
        {
            return value ?? string.Empty;
        }

        var isNeg = t.StartsWith("-", StringComparison.Ordinal);
        if (negative && !isNeg)
        {
            return "-" + t;
        }

        if (!negative && isNeg)
        {
            return t.TrimStart('-').Trim();
        }

        return value ?? string.Empty;
    }

    /// <summary>
    /// ИЗМЕРИТЕЛЬ ЗАДАЁТ НАЗВАНИЕ, А НЕ ЧЕЛОВЕК. У объекта числовое свойство ровно одно, и
    /// принадлежит оно названию: «Песок» весят все и всегда. Стоило вписать известное базе
    /// название — два лишних поля запираем и очищаем, оставляя то единственное, которое у
    /// этого названия и бывает (замечено пользователем: окно показывало все три).
    ///
    /// Название НОВОЕ (базе неизвестно) — измерителя ещё нет, и задаёт его здесь человек:
    /// все три поля открыты, а тип определит то, которое он заполнит (см. TryReadNumbers).
    /// </summary>
    private void LockMeasure()
    {
        // Измеритель — формат эталона названия (у валюты денежный) либо выбранный пользователем в
        // строке «Фт» (решение пользователя, 11.09.2026).
        // В НОВОМ ИНТЕРФЕЙСЕ ВЕЛИЧИН запирает только эталон: выбранный «Фт» нового названия единиц не притушивает – единица
        // другого формата его и меняет (FormatUnitLink, 06.10.2026); число одно и лежит в поле измерителя единицы.
        var measure = _units is not null && !_traits.Format.IsReadOnly ? null : _traits.Measure;

        foreach (var mm in Measures.All)
        {
            var field = ObjectFields.FirstOrDefault(f => string.Equals(f.Name, mm.Field, StringComparison.OrdinalIgnoreCase));
            if (field is null)
            {
                continue;
            }

            var locked = measure is int m && m != mm.Code;
            if (locked && field.Value.Length > 0)
            {
                // Вписанное в чужое поле стираем: иначе оно осталось бы в запертой ячейке и
                // ушло бы в запись вторым числом (а их должно быть ровно одно).
                field.Value = string.Empty;
            }

            // Единственная штука в текущем моменте удаляется целиком: количество — единица.
            if (!locked && mm.IsPiece && _singleUnit && !_planned)
            {
                locked = true;
                field.Value = "1";
            }

            field.IsReadOnly = locked;
        }
    }

    /// <summary>У субъекта есть фактический объект с этим названием, и он — единственная штука.</summary>
    private bool IsSingleUnit(string? name)
    {
        var n = (name ?? string.Empty).Trim();
        if (n.Length == 0)
        {
            return false;
        }

        try
        {
            if (SubjectId() is not int subjectId || _repo.FindCurrentObjectByName(subjectId, n) is not int id)
            {
                return false;
            }

            var info = _repo.GetObjectsInfo(new[] { id }).FirstOrDefault();
            return info is { Planned: false, Quantity: 1 };
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// ID текущего субъекта — как в «Добавить»: из состояния либо по имени. null — не определён.
    /// </summary>
    private int? SubjectId()
    {
        var subjectObj = _appState.CurrentSubjectId is int sid
            ? (object)sid
            : _repo.FindId("Справочник субъектов", "Имя", _appState.CurrentSubjectName);
        return subjectObj is null ? null : Convert.ToInt32(subjectObj);
    }

    /// <summary>Строки-свойства названия (см. ObjectCatalogFields.Group).</summary>
    private IReadOnlyList<FieldEntry> PropertyFields
        => ObjectFields.Where(f => f.FieldGroup == ObjectCatalogFields.Group).ToList();

    // ==================== ОШИБКА → КУРСОР НА ОШИБОЧНОЕ ЗНАЧЕНИЕ ====================
    //
    // ОБЩЕЕ ПРАВИЛО (решение пользователя, см. FieldFocus): после сообщения курсор встаёт на
    // неладное значение. Обе таблицы окна — формы «Поле/Значение» без ярлыков, так что модели
    // довольно назвать поле; ячейку открывает главное окно (FieldFocusBehavior).

    /// <summary>Показать сообщение и попросить курсор в неладное поле. Всегда false — для «return Fail(…)».</summary>
    private bool Fail(string message, FieldEntry? field) => OperationInputFeedback.Fail(_dialog, message, field);

    /// <summary>Поле набора по имени (null — нет такого).</summary>
    private static FieldEntry? Field(ObservableCollection<FieldEntry> fields, string name)
        => fields.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// ЧИСЛОВОЕ ПОЛЕ, В КОТОРОЕ СТАВИТЬ КУРСОР при ошибке чисел: заполненное (оно и неладно)
    /// либо первое открытое для правки (измеритель названия запирает лишние — см. LockMeasure).
    /// Тот же приём, что в ручном вводе обмена (ManualExchangeViewModel.NumberField).
    /// </summary>
    private FieldEntry? NumberField()
    {
        var numeric = Measures.All
            .Select(NumberField)
            .Where(f => f is not null && !f.IsReadOnly)
            .Select(f => f!)
            .ToList();

        return numeric.FirstOrDefault(f => f.Value.Trim().Length > 0) ?? numeric.FirstOrDefault();
    }

    /// <summary>Числовое поле измерителя в наборе объекта (null — нет такого).</summary>
    private FieldEntry? NumberField(Measure m) => Field(ObjectFields, m.Field);

    /// <summary>Выполнить операцию. true — окно можно закрыть.</summary>
    public bool TryCommit()
    {
        if (!_signFeedback.CanCommit(_dialog)) return false;
        if (!TextLengthRule.Validate(_dialog, ObjectFields, Fields)) return false;
        using var tool = Labour.UseTool();
        // «???» – сперва единица (окно «Единицы измерения»); выбрана – запись идёт дальше (15.10.2026), «Назад» – остаёмся в окне.
        if (_unitLink?.ResolveNewUnit(_repo, _shell, _dialog) == true)
        {
            return false;
        }

        string GetObj(string n) => Field(ObjectFields, n)?.Value ?? string.Empty;
        string Get(string n) => Field(Fields, n)?.Value ?? string.Empty;

        var name = GetObj(FName).Trim();
        if (name.Length == 0)
        {
            return Fail("Впишите название объекта.", Field(ObjectFields, FName));
        }

        // Ровно одно числовое поле — оно задаёт тип объекта (по перечню измерителей).
        var numbers = Measures.All.Select(m => (string?)GetObj(m.Field)).ToArray();
        if (!TryReadNumbers(numbers, out var typeField, out var magnitude, out var numErr))
        {
            return Fail(numErr!, NumberField());
        }

        if (!TryParseDate(Get(FRegTime), out var regDate))
        {
            return Fail("Неверный формат «Момента регистрации».", Field(Fields, FRegTime));
        }

        if (!TryParseDate(Get(FOpTime), out var opTime))
        {
            return Fail("Ошибочный формат «Момента операции»: ожидается ДД-ММ-ГГГГ ЧЧ:ММ.", Field(Fields, FOpTime));
        }

        if (!Labour.TryRead(out var addedWork, out var workError))
            return Fail(workError ?? "Ошибочное значение трудового времени.", Labour.Field);

        var comment = Get(FComment).Trim();
        var phaseValues = Fields
            .Where(f => f.FieldGroup == "phaseExpense" && f.SourceFieldId is int && !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value.Trim()))
            .ToList();
        var operationValues = Fields
            .Where(f => f.FieldGroup == "operation" && f.SourceFieldId is int && !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value.Trim()))
            .ToList();

        // ID текущего субъекта — как в «Добавить»: из состояния либо по имени. НЕ 0: у объекта
        // «Субъект» — внешний ключ на «Справочник субъектов», и субъект 0 отклонялся (объект и
        // операция не писались).
        var subjectObj = _appState.CurrentSubjectId is int sid
            ? (object)sid
            : _repo.FindId("Справочник субъектов", "Имя", _appState.CurrentSubjectName);
        if (subjectObj is null)
        {
            _dialog.ShowError(
                "Не удалось определить текущего субъекта. Откройте «Настройка → Субъекты» и выберите субъекта.");
            return false;
        }

        var subjectId = Convert.ToInt32(subjectObj);
        var recipientId = 0;
        if (RecipientName.Length > 0 && !_correctionOperationId.HasValue)
        {
            var found = _repo.FindId("Справочник субъектов", "Имя", RecipientName);
            if (found is null or DBNull || Convert.ToInt32(found) == subjectId)
                return Fail("Выберите получателя, отличного от текущего субъекта.", _recipient);
            recipientId = Convert.ToInt32(found);
        }
        var side = new ExchangeSideInput(regDate, opTime, comment.Length == 0 ? null : comment,
            phaseValues, Array.Empty<PhaseValueData>(), operationValues);

        // НАЗВАНИЕ ЗАВОДИТСЯ НЕ ЗДЕСЬ, А В САМОЙ ВЕТВИ ПЛАНОВОГО ВЫБЫТИЯ (ниже): запись
        // справочника идёт вне транзакции, и, случись отказ («удалять нечего»), опечатка
        // осталась бы в справочнике навсегда. Удаление существующего объекта в этом и не
        // нуждается — его название в справочнике уже есть.

        try
        {
            if (_correctionOperationId is int original && _originalInputs is { } initial
                && initial.Moment == opTime && initial.Work == addedWork
                && initial.Fields.SequenceEqual(CorrectionInputs()))
            {
                var source = _repo.GetOperationCorrection(original);
                var editable = Fields.Where(f => f.FieldGroup == "phaseExpense" && f.SourceFieldId.HasValue)
                    .Select(f => f.SourceFieldId!.Value).ToHashSet();
                var phases = source.Phases.Where(p => !p.IsExpense)
                    .Select(p => new PhaseCorrection(p.PhaseId, phaseValues
                        .Concat(p.Values.Where(v => !editable.Contains(v.Key))
                            .Select(v => new PhaseValueData(v.Key, v.Value))).ToList())).ToList();
                _repo.CorrectOperation(original, comment, operationValues, phases, null,
                    Array.Empty<PhaseValueData>(), initiatorSubjectId: subjectId);
                return true;
            }

            var now = AppClock.Now;
            now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
            var future = opTime > now;

            // Существует ли фактический тёзка? БУДУЩИМ МОМЕНТОМ тёзка не ищется: «Удалить» без выбора
            // объекта ничего не резервирует (решение пользователя, 03.10.2026) – прежде выбытие шло
            // через найденный объект как выбранный, и при включённом резервировании вещь резервировалась.
            var existing = future ? null : _repo.FindCurrentObjectByName(subjectId, name);
            if (existing is { } objId)
            {
                // Немедленное удаление существующего объекта.
                // Взятое — в измерителе по перечню (этап 3, 27.09.2026).
                var measure = Measures.ByCode(typeField);
                var part = MergePartInput.Of(objId, wholeObject: false,
                    Amounts.Single(measure, measure.IsInteger ? measure.Round(magnitude) : magnitude));
                if (recipientId != 0 && _recipientSwitch.Chosen == GiveKind.Exchange)
                    return ExecutionExchange.Receive(_repo, _appState, _dialog, _shell, recipientId, RecipientName,
                        receive =>
                        {
                            _repo.StageReceivedWork(subjectId, receive.CollectedWork, receive.Labour.ToolId);
                            _repo.ExchangeWithoutSync(subjectId, recipientId, new[] { part }, side,
                                receive.CollectedItems!, receive.CollectedSide!, UserSettings.Current.MainCurrency,
                                givenWork: addedWork, receivedFromCounterpartyId: receive.CollectedCounterpartyId);
                        });
                if (recipientId != 0)
                    _repo.ExchangeObjects(subjectId, recipientId, new[] { part }, Array.Empty<MergePartInput>(),
                        side, side, 11, UserSettings.Current.MainCurrency, addedWork);
                else
                    _repo.DeleteObjectParts(new[] { part }, regDate, opTime,
                    comment.Length == 0 ? null : comment, phaseValues, operationValues, addedWork,
                    _correctionOperationId, subjectId);
                return true;
            }

            // Фактического нет. Удалять нечего, если дата не будущая.
            if (!future)
            {
                // Нет вещи — неладно НАЗВАНИЕ (скорее всего опечатка), как и в ручном вводе
                // обмена (TryResolveParts): будущий момент — второй выход, о нём говорит текст.
                return Fail(
                    $"Объекта «{name}» нет: удалять нечего. Чтобы запланировать выбытие "
                        + $"не существующего объекта, укажите будущий момент операции.",
                    Field(ObjectFields, FName));
            }

            // Будущая дата: заводим объект в справочнике и регистрируем плановое выбытие (−).
            //
            // СНАЧАЛА НАЗВАНИЕ СО СВОЙСТВАМИ. Сама RegisterPlannedDeparture название тоже
            // заведёт, но голым — свойства («Сорт», «Марка» и прочие поля справочника) знает
            // только это окно. У названия, которое в справочнике уже есть, свойства не
            // трогаются: они принадлежат названию, а не объекту.
            //
            // ⚠️ Возврат EnsureRecord — ЗАВЕДЁННОЕ НАЗВАНИЕ, а не отказ. Здесь он не нужен:
            // служит он цене, а цену операции не задают.
            if (recipientId != 0 && _recipientSwitch.Chosen == GiveKind.Exchange)
                return ExecutionExchange.Receive(_repo, _appState, _dialog, _shell, recipientId, RecipientName,
                    receive =>
                    {
                        _catalog.EnsureRecord(name, PropertyFields);
                        _repo.StageReceivedWork(subjectId, receive.CollectedWork, receive.Labour.ToolId);
                        _repo.ExchangePlannedByNames(subjectId, recipientId,
                            new[] { new PlannedExchangeItem(name, typeField, magnitude, _traits.Values) },
                            receive.CollectedItems!, side, receive.CollectedSide!, 12,
                            mainCurrency: UserSettings.Current.MainCurrency, givenWork: addedWork);
                    });

            _catalog.EnsureRecord(name, PropertyFields);

            if (recipientId != 0)
            {
                _repo.ExchangePlannedByNames(subjectId, recipientId,
                    new[] { new PlannedExchangeItem(name, typeField, magnitude, _traits.Values) },
                    Array.Empty<PlannedExchangeItem>(), side, side, 11,
                    mainCurrency: UserSettings.Current.MainCurrency, givenWork: addedWork);
                return true;
            }

            _repo.RegisterPlannedDeparture(subjectId, name, typeField, magnitude, opTime,
                comment.Length == 0 ? null : comment, phaseValues, operationValues, _traits.Values, addedWork,
                _correctionOperationId);
            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось выполнить операцию. {ex.Message}");
            return false;
        }
        finally
        {
            // Отложенное (названия, Рв на полученное) – только этой попытке записи (решение пользователя, 08.10.2026: всё действие – одной транзакцией).
            _repo.DiscardStaged();
        }
    }

    /// <summary>Прочитать числовые поля (в порядке перечня измерителей): должно быть заполнено РОВНО одно (>0). Оно задаёт тип.</summary>
    private static bool TryReadNumbers(IReadOnlyList<string?> values,
        out int typeField, out decimal magnitude, out string? error)
    {
        typeField = 0;
        magnitude = 0m;
        error = null;

        string? At(Measure m) => m.Code < values.Count ? values[m.Code] : null;

        // Непустое, но некорректное значение — ошибка (не молчаливый пропуск).
        if (Measures.All.Any(m => IsBad(At(m))))
        {
            error = NumericField.InvalidFormatMessage;
            return false;
        }

        var have = Measures.All.Where(m => TryPos(At(m), out _)).ToList();
        if (have.Count == 0)
        {
            error = $"Впишите одно числовое значение: {ObjectNumericRule.FieldListAccusative()}.";
            return false;
        }

        if (have.Count > 1)
        {
            error = "Заполните ровно одно числовое поле – оно задаёт тип объекта.";
            return false;
        }

        var measure = have[0];
        typeField = measure.Code;
        TryPos(At(measure), out var v);
        if (measure.IsInteger)
        {
            if (Math.Abs(v - Math.Round(v)) > 1e-9)
            {
                error = NumericField.IntegerMessage;
                return false;
            }

            magnitude = (decimal)v;
            return true;
        }

        // ДО ХРАНИМОЙ ТОЧНОСТИ (4 знака у массы, 2 у номинала). Величина меньше наименьшей доли иначе
        // округлялась бы в базе до нуля, и в плановых повисал бы объект БЕЗ ВЕЛИЧИНЫ: ни
        // актуализировать, ни отменить его нельзя — обе операции требуют отрицательного числа, а там ноль.
        magnitude = measure.Round((decimal)v);
        if (magnitude <= 0m)
        {
            error = measure.IsMoney
                ? NumericField.TwoDecimalsMessage
                : NumericField.RoundingMessage;
            return false;
        }

        return true;
    }

    private static bool IsBad(string? text)
    {
        var t = (text ?? string.Empty).Trim();
        if (t.Length == 0)
        {
            return false;
        }

        // Значение может быть показано МИНУСОМ (будущее выбытие) — считаем по модулю,
        // поэтому минус не ошибка; ошибка — только нечисловое.
        return !double.TryParse(t.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out _);
    }

    private static bool TryPos(string? text, out double value)
    {
        value = 0;
        var t = (text ?? string.Empty).Trim();
        if (t.Length == 0)
        {
            return false;
        }

        // Величина берётся по МОДУЛЮ: при будущей дате число показано со знаком минус
        // (плановое выбытие), но в базу уходит положительная величина.
        if (double.TryParse(t.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out value)
            && value != 0)
        {
            value = Math.Abs(value);
            return true;
        }

        value = 0;
        return false;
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
