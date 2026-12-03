using System.Data;
using System.Globalization;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// Операция «Добавить новый объект»: таблица «Справочник объектов» со всем
/// функционалом и кнопка «Добавить», открывающая модальное окно ввода.
/// По «ОК» создаются связанные записи в таблицах Операции/Фаза/Объекты/Записи.
/// </summary>
public sealed partial class AddOperationViewModel : NavItemViewModel
{
    private const string CatalogObjects = "Справочник объектов";
    public const string FTimeOp = "Момент операции";
    public const string FQty = "Количество";
    public const string FMass = "Масса";
    public const string FSum = "Номинал";

    /// <summary>Поля режима «Число + Ед.» (решение пользователя, 05.10.2026).</summary>
    public const string FNumber = "Число";
    public const string FUnit = "Единица измерения";

    /// <summary>
    /// РАБОЧЕЕ ВРЕМЯ. Стои́т рядом с числовыми полями, но правилу «ровно одно из трёх» НЕ
    /// подчиняется: труд есть у объекта любого измерителя (см. WorkTimeRule). Поэтому поле
    /// остаётся доступным и тогда, когда измеритель уже выбран и два других поля заперты.
    /// </summary>
    public const string FWork = AL.Data.Labor.ConsumedShort;

    /// <summary>
    /// «ПВ» И «ОВ» ВМЕСТО «ТРУДА» (решение пользователя, 17.10.2026; как в прочих окнах действий): «Работа выполнена» идёт в Пв
    /// заводимого объекта (FWork – его доля), Ов нового объекта – пусто.
    /// </summary>
    public const string FSpent = AL.Data.Labor.SpentShort;

    // Поля уровня операции (строки под ярлыками).
    public const string OpDate = "Момент регистрации";
    public const string OpComment = "Комментарий";

    private readonly IReferenceRepository _repo;
    private readonly IAppState _appState;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;

    public AddOperationViewModel(
        ObjectsRefViewModel table,
        IReferenceRepository repo,
        IAppState appState,
        IDialogService dialog,
        IShellHost shell)
    {
        Table = table;
        _repo = repo;
        _appState = appState;
        _dialog = dialog;
        _shell = shell;
    }

    /// <summary>Хост встроенных окон (для показа формы добавления в правом окне).</summary>
    public IShellHost Shell => _shell;

    /// <summary>Поля фазы (по приходу), показанные в текущей форме добавления.</summary>
    private IReadOnlyList<PhaseFieldInfo> _phaseFields = System.Array.Empty<PhaseFieldInfo>();

    /// <summary>Поля операции, показанные в текущей форме добавления.</summary>
    private IReadOnlyList<PhaseFieldInfo> _operationFields = System.Array.Empty<PhaseFieldInfo>();

    /// <summary>
    /// ПОЛЕ «РАБОТА ВЫПОЛНЕНА» (последняя строка нижней таблицы): труд, вложенный в это добавление.
    /// Делится ПОРОВНУ между заводимыми объектами, независимо от их числовых характеристик
    /// (решение пользователя): объекты только что заведены, делить труд между ними не по чему.
    /// Заводится заново при каждом открытии формы — вместе со строками уровня операции.
    /// </summary>
    public LabourField Labour { get; private set; } = new();

    /// <summary>
    /// Строки уровня операции (одни на всю операцию): время регистрации, время
    /// операции, поля фазы (по приходу), общий комментарий и поля операции (под комментарием).
    /// </summary>
    public List<FieldEntry> BuildOperationLevelFields()
    {
        ExchangeRequested = false;
        var now = AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture);
        var list = new List<FieldEntry>
        {
            RegistrationClock.Track(new() { Name = OpDate, Value = now, IsReadOnly = true }),
            new() { Name = FTimeOp, IsDate = true, Value = now },
        };

        // ПОРЯДОК СТРОГИЙ и одинаковый во всех окнах операций: дата регистрации, дата
        // операции, комментарий, прочие свойства операции, свойства фаз по расходу,
        // свойства фаз по приходу. Внутри пользовательских свойств порядок — из
        // справочника (там он задан кнопками «выше/ниже»).
        // «Комментарий» — свободный текст, словаря/быстрого ввода у него нет.
        list.Add(new FieldEntry { Name = OpComment, IsHidden = _repo.IsFieldHidden("Поля операции", "Комментарий"), Value = OperationDefaults.For(1, "Комментарий") });

        // Словари значений полей операций/фаз — по одному запросу на группу (быстрый ввод:
        // подстановка при наборе + выбор из списка). Комментарий сюда не входит.
        var opDict = _repo.GetOperationValueDictionaries();
        var phDict = _repo.GetPhaseValueDictionaries(isExpense: false);
        var opLinks = _repo.GetLinkColumnNames("Поля операции");
        var phaseLinks = _repo.GetLinkColumnNames("Поля фазы");

        // Быстрый ввод берёт значения из САМОСТОЯТЕЛЬНОГО словаря поля (если он заведён и
        // отредактирован), иначе — из значений, уже введённых в операциях (батч выше).
        IReadOnlyList<string> DictOf(string name, IReadOnlyDictionary<string, IReadOnlyList<string>> used, bool phase)
            => (phase ? phaseLinks : opLinks).Contains(name)
                ? _repo.GetFieldSuggestions(name, phase ? false : null)
                : _repo.FindFieldDictionary(name) is not null
                ? _repo.GetFieldDictionaryValues(name)
                : used.TryGetValue(name, out var v) ? v : System.Array.Empty<string>();

        _operationFields = _repo.GetOperationFields();
        foreach (var of in _operationFields)
        {
            list.Add(new FieldEntry
            {
                Name = of.Name,
                SourceFieldId = of.Id,
                Value = OperationDefaults.For(1, of.Name),
                Suggestions = DictOf(of.Name, opDict, phase: false),
            });
        }

        // Добавление — только приход, расходных полей у него нет. Направление всё равно
        // указываем: так подписи одинаковы во всех окнах.
        _phaseFields = _repo.GetPhaseFields(isExpense: false);
        foreach (var pf in _phaseFields)
        {
            list.Add(new FieldEntry
            {
                Name = AL.Data.PhaseFieldRule.Named(pf.Name, false),
                SourceFieldId = pf.Id,
                FieldGroup = "phaseIncome",
                Value = OperationDefaults.For(1, pf.Name),
                Suggestions = DictOf(pf.Name, phDict, phase: true),
            });
        }

        _sender = new FieldEntry { Name = "Отправитель", FieldGroup = "phaseIncome",
            IsCounterpartyChoice = _correction is null, IsReadOnly = _correction is not null,
            Suggestions = _correction is null ? ObjectCounterpartyField.Suggestions(_repo) : null };
        list.Add(_sender);

        // «РАБОТА ВЫПОЛНЕНА» — ПОСЛЕДНЕЙ СТРОКОЙ, за свойствами фаз, как и в прочих операциях.
        // Строка НОВАЯ на каждое открытие формы: прежнее число не должно всплыть в следующем
        // добавлении. Ни группы, ни номера справочного поля у неё нет — в значения фаз и
        // операции она не попадёт (сбор идёт по ним, см. CommitObjects).
        // «Работа выполнена» — по той же галочке, что и поле объекта выше: показывать одно
        // без другого незачем, а прятать оба при выключенном показе труда — ровно то, что
        // галочка и означает.
        Labour = new LabourField();
        Labour.AddTo(list, 1, _repo);

        return list;
    }

    /// <summary>
    /// ID текущего субъекта: из состояния, иначе по имени. null — субъект не определён;
    /// тогда измеритель названия не подсказывается вовсе (навязывать его по чужой базе
    /// значило бы сделать форму строже правила). Ошибку про несуществующего субъекта
    /// показывает запись операции — подсказке ввода сообщать не о чем.
    /// </summary>
    private int? CurrentSubjectId()
    {
        if (_appState.CurrentSubjectId is int sid)
        {
            return sid;
        }

        try
        {
            // FindId возвращает object? (значение ключа как его отдала база) — приводим
            // через Convert, а не «as int?»: «as» на упакованном long/decimal дал бы null.
            var v = _repo.FindId("Справочник субъектов", "Имя", _appState.CurrentSubjectName);
            return v is null or System.DBNull ? null : Convert.ToInt32(v);
        }
        catch
        {
            return null;
        }
    }

    // ОПРЕДЕЛЕНИЯ «КУДА ПОЙДЁТ ОБЪЕКТ» (AddTarget) ЗДЕСЬ БОЛЬШЕ НЕТ. Оно сужало круг тёзок до
    // своего разряда и своего момента — ровно до того круга, что проверяет авто-соединение.
    // Теперь измеритель у названия ОДИН на всех живых тёзок субъекта, независимо от разряда и
    // даты (см. GetObjectTypeByName): иначе плановый объект, заведённый другим измерителем, чем
    // одноимённый факт, нельзя было бы актуализировать.

    public override string Title => "1. Добавить";

    // В МЕНЮ ЭТОЙ МОДЕЛИ НЕТ (решение пользователя, 09.10.2026; прежде – пункт «1. Выбрать шаблон»): «Добавить (Пл.+)» –
    // действие окна «1. Выбрать объект» (AddObjectsViewModel), а эта модель – его окно добавления и запись.

    /// <summary>Глава «Добавить» (09.10.2026: глава «Выбор из Справочника при добавлении» снята вместе с окном).</summary>
    public override string HelpTopic => "Добавить";

    /// <summary>Таблица «Справочник объектов» (та же, что в подпункте «Объекты»).</summary>
    public ObjectsRefViewModel Table { get; }

    /// <summary>Перечитать справочник и восстановить сортировку списка по ID (убывание) —
    /// новые названия сверху. Вызывается при входе в окно и после добавления объекта.</summary>
    public void ReloadTableSorted()
    {
        Table.Load();
        if (Table.View is { } view)
        {
            view.Sort = $"[{Table.IdColumn}] DESC";
        }
    }

    /// <summary>Собрать поля модального окна: дата-время + поля справочника + числа/коммент.</summary>
    /// <summary>Формат отображения даты-времени.</summary>
    public const string DateFormat = "dd-MM-yyyy HH:mm";

    /// <summary>Собрать поля модального окна для конкретной строки справочника (row = null → пусто).</summary>

    // ==================== Словари быстрого ввода: кэш на один заход в окно ====================

    /// <summary>
    /// СЛОВАРИ ЧИТАЮТСЯ ОДИН РАЗ НА ЗАХОД, А НЕ НА КАЖДУЮ ВКЛАДКУ. Поля объекта строятся
    /// отдельно для каждой отобранной строки справочника, и каждая сборка читала заново: список
    /// названий, набор скрытых полей и по запросу «различных значений» на КАЖДОЕ свойство. На
    /// пяти объектах это пять одинаковых обходов справочника — секунда-другая на пустом месте
    /// (замечено пользователем: «это же скорость»).
    ///
    /// СРОК ЖИЗНИ — ОДИН ЗАХОД В ОКНО. Пока форма добавления открыта, справочник не меняется:
    /// новое название заводится только при записи. Кэш сбрасывается при входе в окно и после
    /// записи (см. OpenAddPanel), поэтому устареть ему негде.
    /// </summary>
    private IReadOnlyList<string>? _namesCache;

    private ISet<string>? _hiddenCache;

    private Dictionary<string, IReadOnlyList<string>>? _valuesCache;

    /// <summary>Забыть прочитанное: справочник мог измениться (вход в окно, запись объектов).</summary>
    public void ResetSuggestionCache()
    {
        _namesCache = null;
        _hiddenCache = null;
        _valuesCache = null;
        _currencyCache = null;
        _unitsCache = null;
        _nameUnitsCache = null;
        _links = null; // состав ссылок и список субъектов тоже кешируются только на один заход в окно
    }

    private IReadOnlyList<string> CatalogNames() => _namesCache ??= _repo.GetObjectCatalogNames();

    private ISet<string> HiddenFields() => _hiddenCache ??= _repo.GetHiddenFieldNames();

    private IReadOnlyList<string> ColumnValues(string column)
    {
        _valuesCache ??= new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        if (!_valuesCache.TryGetValue(column, out var values))
        {
            values = _repo.GetDistinctColumnValues(CatalogObjects, column);
            _valuesCache[column] = values;
        }

        return values;
    }

    public List<FieldEntry> BuildOperationFieldsFor(System.Data.DataRowView? row)
    {
        // Время регистрации, время операции и общий комментарий вынесены на уровень
        // операции (под ярлыками); в ярлыке — только поля справочника и числа.
        var list = new List<FieldEntry>();

        // СВОЙСТВА НАЗВАНИЯ — Фт, Сч, Вщ — перед названием, как во всех списках объектов. У НОВОГО
        // названия их задаёт пользователь выпадающим словарём значков, у существующего они из эталона
        // и заперты (решение пользователя, 11.09.2026; прежде добавляемый объект был всегда
        // элементарным и простым). Запирание по названию делает ApplyNumericTypeForExisting.
        // В режиме двух полей – все форматы (решение пользователя, 05.10.2026): правило показа О, Д, П прячет их
        // столбцы, а столбцов измерителей здесь нет.
        var traits = new ObjectTraitFields(UnitInput ? ObjectTraits.AllFormats : null);
        list.AddRange(traits.All);

        // ВЫБРАННЫЙ ФОРМАТ ЗАПИРАЕТ ЧИСЛА — так же, как формат известного названия.
        traits.FormatChanged += () => LockNumbers(list, traits.Measure);

        // Поля из справочника объектов (Название + добавленные поля) — из указанной строки.
        // Свойства редактируемы для НОВОГО объекта (запишутся в справочник); для
        // существующего форма делает их read-only (правка — только из справочника).
        // СКРЫТЫЕ поля из «Добавить» убираем (как и из прочих операций).
        var hidden = HiddenFields();
        list.AddRange(Table.BuildFields(row, forOperations: true).Where(f => !hidden.Contains(f.Name)));

        // ССЫЛКИ НА СУБЪЕКТОВ ВЕРХНЕГО УРОВНЯ (решение пользователя, 10.10.2026): связь – у добавляемого объекта, не у названия,
        // поэтому в таблице справочника её нет; выбор – из списка субъектов, пишется вместе с объектами.
        list.AddRange(Links.BuildLinkFields().Where(f => !hidden.Contains(f.Name)));

        // «Название» — с выпадающим списком существующих имён (общий механизм быстрого ввода,
        // как у полей фаз/операций): выбор из справочника + подстановка при наборе. У нового
        // имени список тоже работает — можно ввести своё.
        var nameField = list.FirstOrDefault(
            f => string.Equals(f.Name, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase));
        if (nameField is not null)
        {
            nameField.Suggestions = CatalogNames();
        }

        // Пользовательские свойства объекта (столбцы справочника, кроме «Названия», значков и
        // чисел) — тоже с выпадающим списком и подстановкой при наборе, по аналогии с «Названием».
        // Значения берём из уже введённых в справочнике (различные значения столбца). Для НОВОГО
        // объекта поле редактируемо → показывается комбо; у существующего оно read-only → обычный
        // текст (форма сама выбирает шаблон по IsReadOnly).
        foreach (var f in list)
        {
            if (string.IsNullOrEmpty(f.IconKind) && !f.IsNumeric
                && !string.Equals(f.Name, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase)
                && !Links.IsPlaceField(f.Name))   // место хранения – свои значения (места базы), 11.10.2026
            {
                f.Suggestions = ColumnValues(f.Name);
            }
        }

        // Количество — целое; Масса и Сумма — дробные. Комментарий вынесен на
        // уровень операции (под ярлыками), поэтому в поля объекта не входит.
        // Количество по умолчанию — 1: чаще всего добавляют по одному объекту.
        // Числовые поля по умолчанию ПУСТЫ: пользователь заполняет ровно одно (правила а/б).
        // О, Д, П – по правилу показа для ввода по названию (MeasureDisplay.ShownForCatalog).
        if (UnitInput)
        {
            // ДВА ПОЛЯ: «ЧИСЛО» И «ЕДИНИЦА ИЗМЕРЕНИЯ» (решение пользователя, 05.10.2026; галочка «Число + Ед.»):
            // число вписывается, единица – иерархический список формат / [валюта] / единица, по умолчанию – текущая.
            // Форматы – все (столбцов измерителей нет – прятать нечего); первым – «???»: новая единица.
            list.Add(new FieldEntry { Name = FNumber, IsUnitNumber = true, Value = string.Empty, IsNumeric = true });
            var unitField = new FieldEntry
            {
                Name = FUnit,
                IconKind = UnitPicker.Kind,
                UnitItems = UnitPicker.Build(Measures.All, MeasureUnitList, MainCurrency, withNew: true)
            };
            unitField.RebuildUnitItems = () =>
            {
                _unitsCache = null;
                var items = UnitPicker.Build(Measures.All, MeasureUnitList, MainCurrency, withNew: true);
                UnitPicker.Restrict(items, traits.Format.IsReadOnly ? unitField.UnitMeasure : null, unitField.UnitCurrency);
                return items;
            };
            unitField.SelectedUnit = UnitPicker.Default(unitField.UnitItems, own: null, currency: null, MainCurrency);
            list.Add(unitField);

            // «ФТ» ↔ «ЕДИНИЦА ИЗМЕРЕНИЯ» (решение пользователя, 06.10.2026; общий механизм окон действий): без выбора и у
            // нового названия – «???», единица ставит «Фт», «Фт» – единицу. «???» при записи – окно единиц (ChooseNewUnit).
            FormatUnitLink.Attach(traits, unitField, () => nameField?.Value,
                () => UnitPicker.Build(Measures.All, MeasureUnitList, MainCurrency, withNew: true));
        }
        else
        {
            foreach (var m in MeasureDisplay.ShownForCatalog(_repo))
            {
                list.Add(new FieldEntry
                {
                    Name = m.Field, Value = string.Empty, IsNumeric = true, IsInteger = m.IsInteger, IsCurrency = m.IsMoney
                });
            }
        }

        ActionPriceFields.Attach(list, _repo);

        // РАБОЧЕЕ ВРЕМЯ — ПОСЛЕДНЕЙ СТРОКОЙ И ТОЛЬКО ПО ОБЩЕЙ ГАЛОЧКЕ «Показывать в таблицах
        // поле Рабочего времени» (замечание пользователя): прежде оно стояло здесь всегда, и
        // при выключенном показе труд всё равно лез в глаза.
        //
        // ПОЛЕ ЗАПЕРТО (решение пользователя): труд задаётся ОДИН НА ОПЕРАЦИЮ — строкой
        // «Работа выполнена» в нижней таблице — и делится ПОРОВНУ между заводимыми объектами.
        // Здесь показывается доля, которая достанется этому объекту, чтобы пользователь
        // видел то самое число, которое запишется.
        if (UserSettings.Current.ShowWorkTime)
        {
            list.Add(new FieldEntry { Name = FWork, IsHidden = _repo.IsFieldHidden(SubjectLink.ObjectsTable, FWork), Value = string.Empty, IsNumeric = true, IsReadOnly = true });
            list.Add(new FieldEntry { Name = FSpent, IsHidden = _repo.IsFieldHidden(SubjectLink.ObjectsTable, FSpent), Value = string.Empty, IsNumeric = true, IsReadOnly = true });
        }

        // У нового объекта контрагента пока нет; поле показывается, как в остальных окнах выполнения.
        var counterparty = list.FirstOrDefault(f => f.Name == "Контрагент");
        if (counterparty is not null)
            list.Remove(counterparty);
        list.Add(new FieldEntry
        {
            Name = "Контрагент",
            IsReadOnly = true,
            IsObjectLevel = true,
        });

        return list;
    }

    private FieldEntry? _sender;
    internal bool ExchangeRequested { get; set; }

    /// <summary>Обязательное поле модального окна — «Название» объекта.</summary>
    public string RequiredField => Table.UniqueColumn;

    /// <summary>
    /// Есть ли объект с таким «Названием» в справочнике; если да — значения его
    /// свойств (столбцы справочника, кроме названия). Null — объекта в справочнике нет
    /// (тогда свойства можно вводить: они запишутся в справочник при добавлении).
    /// </summary>
    /// <summary>
    /// СВОЙСТВА МНОГИХ НАЗВАНИЙ СРАЗУ (ускорение, 07.10.2026): то же, что <see cref="LookupObjectCharacteristics"/>, но
    /// названия ищутся одним запросом и свойства читаются одним. Нет названия в справочнике – нет и ключа.
    /// </summary>
    private Dictionary<string, IReadOnlyDictionary<string, string>> LookupObjectCharacteristicsMany(IEnumerable<string> names)
    {
        var result = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.CurrentCultureIgnoreCase);
        var ids = _repo.FindIds(CatalogObjects, Table.UniqueColumn, names);
        if (ids.Count == 0)
        {
            return result;
        }

        var hidden = HiddenFields();
        var cols = Table.ValueColumns(forOperations: true)
            .Where(c => !string.Equals(c, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase)
                        && !hidden.Contains(c))
            .ToList();
        if (cols.Count == 0)
        {
            foreach (var name in ids.Keys)
            {
                result[name] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }

            return result;
        }

        var nameById = ids.ToDictionary(kv => kv.Value, kv => kv.Key);
        try
        {
            var colList = string.Join(", ", cols.Select(c => "[" + c + "]"));
            foreach (var chunk in nameById.Keys.Chunk(100))
            {
                var table = _repo.Query(
                    $"SELECT [{Table.IdColumn}], {colList} FROM [{CatalogObjects}] WHERE [{Table.IdColumn}] IN ({string.Join(", ", chunk)})",
                    Array.Empty<object?>());
                foreach (System.Data.DataRow row in table.Rows)
                {
                    var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var c in cols)
                    {
                        values[c] = row.Table.Columns.Contains(c) && row[c] is not (null or DBNull)
                            ? row[c].ToString()!.Trim()
                            : string.Empty;
                    }

                    result[nameById[Convert.ToInt32(row[0])]] = values;
                }
            }
        }
        catch
        {
            // не удалось прочитать — вернём пустые значения (объекты всё же существуют)
            foreach (var name in ids.Keys.Where(n => !result.ContainsKey(n)))
            {
                result[name] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }
        }

        return result;
    }

    public IReadOnlyDictionary<string, string>? LookupObjectCharacteristics(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        if (_repo.FindId(CatalogObjects, Table.UniqueColumn, name) is not { } id)
        {
            return null;
        }

        var hidden = HiddenFields();
        var cols = Table.ValueColumns(forOperations: true)
            .Where(c => !string.Equals(c, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase)
                        && !hidden.Contains(c))
            .ToList();
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (cols.Count == 0)
        {
            return result;
        }

        try
        {
            var colList = string.Join(", ", cols.Select(c => "[" + c + "]"));
            var table = _repo.Query(
                $"SELECT {colList} FROM [{CatalogObjects}] WHERE [{Table.IdColumn}] = ?",
                new object?[] { id });
            if (table.Rows.Count > 0)
            {
                var row = table.Rows[0];
                foreach (var c in cols)
                {
                    result[c] = row.Table.Columns.Contains(c) && row[c] is not (null or DBNull)
                        ? row[c].ToString()!.Trim()
                        : string.Empty;
                }
            }
        }
        catch
        {
            // не удалось прочитать — вернём пустые значения (объект всё же существует)
        }

        return result;
    }

    /// <summary>
    /// В «Добавить»: по выбранному названию сделать редактируемым только ТО числовое поле,
    /// которым объект учитывается (количество/масса/номинал), а два других — «только чтение»
    /// (и очистить их), чтобы не путаться, каким полем меряется данный объект. Для НОВОГО
    /// объекта (типа ещё нет) все три поля редактируемы. Возвращает поле, на которое поставить
    /// курсор (редактируемое числовое — у существующего объекта: название уже выбрано), либо
    /// null (новый объект — курсор оставляем как есть). Только для «Добавить».
    /// </summary>
    public FieldEntry? ApplyNumericTypeForExisting(IReadOnlyList<FieldEntry> fields, string? name)
    {
        if (UnitField(fields) is null
            && Measures.All.Any(m => !MeasureDisplay.IsHideable(m) && NumberField(fields, m) is null))
        {
            return null;
        }

        // Код измерителя; null — измеритель СВОБОДЕН (живых объектов
        // этого названия в Системе нет). Ни разряд, ни момент, ни субъект больше не в счёт:
        // измеритель у названия один на всех — и на плановых, и на фактических, и у любого
        // держателя (см. GetObjectTypeByName), иначе плановый объект нельзя было бы
        // актуализировать, а запись отвергла бы объект как тёзку с другими свойствами.
        // СВОЙСТВА НАЗВАНИЯ (решение пользователя, 11.09.2026): поля Фт, Сч, Вщ запираются по эталону,
        // а измеритель — формат эталона (у валюты денежный) либо выбранный пользователем.
        var traits = ObjectTraitFields.Of(fields);
        traits?.SetEtalonForName(_repo, name, CurrencyNames());
        var type = traits is not null
            ? traits.Measure
            : _repo.GetObjectTypeByName(name ?? string.Empty, CurrentSubjectId());

        // Валюта названия: у номинала доступны только её единицы (не известна – любые).
        if (UnitField(fields) is { } unitField)
        {
            unitField.UnitCurrency = string.IsNullOrWhiteSpace(name) ? null : _repo.CurrencyOfObjectName(name!);
        }

        var opened = LockNumbers(fields, type);

        // ЕДИНИЦА НАЗВАНИЯ (решение пользователя, 05.10.2026): известное название – в той единице, которой его
        // добавляли последний раз (если она доступна), а не в текущей единице формата.
        if (UnitField(fields) is { UnitItems: { } items } picker && !string.IsNullOrWhiteSpace(name)
            && NameUnits().TryGetValue(TextNorm.Normalize(name), out var unitId)
            && items.FirstOrDefault(i => i.Unit?.Id == unitId) is { IsSelectable: true } own)
        {
            picker.SelectedUnit = own;
        }

        return opened;
    }

    /// <summary>Единицы названий – один запрос на заход в окно (см. ResetSuggestionCache).</summary>
    private IReadOnlyDictionary<string, int>? _nameUnitsCache;

    private IReadOnlyDictionary<string, int> NameUnits()
    {
        if (_nameUnitsCache is null)
        {
            try
            {
                _nameUnitsCache = _repo.GetNameUnits();
            }
            catch
            {
                _nameUnitsCache = new Dictionary<string, int>();
            }
        }

        return _nameUnitsCache;
    }

    /// <summary>Поле «Число» (режим двух полей).</summary>
    private static FieldEntry? NumberEntry(IReadOnlyList<FieldEntry> fields)
        => fields.FirstOrDefault(f => string.Equals(f.Name, FNumber, StringComparison.OrdinalIgnoreCase));

    /// <summary>Поле «Единица измерения» (режим двух полей; null – прежние поля измерителей).</summary>
    private static FieldEntry? UnitField(IReadOnlyList<FieldEntry> fields) => fields.FirstOrDefault(f => f.IsUnitPicker);

    /// <summary>
    /// Режим двух полей «Число» и «Единица измерения» – по галочке «Число + Ед.» (05.10.2026). Читается КАЖДЫЙ РАЗ: окно
    /// «Добавить» создаётся с меню при запуске, и галочка, поставленная позже, иначе не действовала до перезапуска
    /// (замечание пользователя). Задано явно (тесты) – явное.
    /// </summary>
    public bool UnitInput
    {
        get => _unitInput ?? NumberUnitPreview.Enabled;
        set => _unitInput = value;
    }

    private bool? _unitInput;

    /// <summary>Числовое поле измерителя среди полей формы (по имени поля).</summary>
    private static FieldEntry? NumberField(IReadOnlyList<FieldEntry> fields, Measure m)
        => fields.FirstOrDefault(f => string.Equals(f.Name, m.Field, StringComparison.OrdinalIgnoreCase));

    /// <summary>Названия валют — один запрос на заход в окно (см. ResetSuggestionCache).</summary>
    private IReadOnlyCollection<string>? _currencyCache;

    private IReadOnlyCollection<string> CurrencyNames() => _currencyCache ??= _repo.GetCurrencyObjectNames();

    /// <summary>
    /// Оставить открытым только поле измерителя (0 — количество, 1 — масса, 2 — номинал), два других
    /// запереть и очистить; null — измеритель не известен, открыты все три. Возвращает открытое поле.
    /// </summary>
    private static FieldEntry? LockNumbers(IReadOnlyList<FieldEntry> fields, int? type)
    {
        var own = Measures.ByCodeOrNull(type);

        // ДВА ПОЛЯ (05.10.2026): единицы чужих форматов (и чужих валют) притушены; выбранная стала недоступной –
        // на её место текущая единица доступного формата. Курсор – в «Число» (у известного формата).
        if (UnitField(fields) is { UnitItems: { } items } unitField)
        {
            // ЧУЖИЕ ФОРМАТЫ ПРИТУШЕНЫ ТОЛЬКО У ЗАПЕРТОГО «ФТ» (известное название; решение пользователя, 06.10.2026): «Фт»,
            // выбранный у нового названия, списка не сужает – выбор единицы другого формата и меняет «Фт» (FormatUnitLink).
            var restrictTo = ObjectTraitFields.Of(fields) is { Format.IsReadOnly: false } ? null : own;
            unitField.UnitMeasure = own;
            UnitPicker.Restrict(items, restrictTo, unitField.UnitCurrency);
            if (unitField.SelectedUnit is not { IsSelectable: true })
            {
                unitField.SelectedUnit = UnitPicker.Default(items, own, unitField.UnitCurrency, MainCurrency);
            }

            return own is null ? null : NumberEntry(fields);
        }

        FieldEntry? opened = null;
        foreach (var m in Measures.All)
        {
            if (NumberField(fields, m) is not { } field)
            {
                continue;
            }

            // Новый/неизвестный объект — все числовые поля редактируемы, курсор не переносим.
            field.IsReadOnly = own is not null && m != own;

            // «Чужие» поля очищаем: они больше не редактируются и не должны хранить значение
            // (иначе нарушилось бы правило «ровно одно числовое поле больше нуля»).
            if (field.IsReadOnly)
            {
                field.Value = string.Empty;
            }
            else if (own is not null)
            {
                opened = field;
            }
        }

        return opened;
    }

    /// <summary>Значения числовых полей формы в порядке перечня измерителей (нет поля — пусто).</summary>
    private static string?[] NumberValues(IReadOnlyList<FieldEntry> fields)
    {
        // Два поля: «Число» – в ячейке измерителя выбранной единицы (набранное, в единице – для проверки знака и
        // формата; перевод в основную – BaseValue).
        if (UnitField(fields) is { } unitField)
        {
            var measure = unitField.SelectedUnit?.Measure;
            var text = NumberEntry(fields)?.Value?.Trim() ?? string.Empty;
            return Measures.All.Select(m => m == measure ? text : string.Empty).ToArray();
        }

        return Measures.All.Select(m => NumberField(fields, m)?.Value?.Trim() ?? string.Empty).ToArray();
    }

    /// <summary>Единицы измерения – один запрос на заход в окно (см. ResetSuggestionCache).</summary>
    private IReadOnlyList<MeasureUnit>? _unitsCache;

    /// <summary>Единицы измерения (пусто, если таблицу не прочесть – тогда ввод в основных единицах).</summary>
    public IReadOnlyList<MeasureUnit> MeasureUnitList
    {
        get
        {
            if (_unitsCache is null)
            {
                try
                {
                    _unitsCache = _repo.GetMeasureUnits();
                }
                catch
                {
                    _unitsCache = Array.Empty<MeasureUnit>();
                }
            }

            return _unitsCache;
        }
    }

    /// <summary>
    /// Основная валюта: в ней номинал, пока валюта названия не известна (новое название, валюта не указана в
    /// допсправочнике) – замечание пользователя, 04.10.2026: у номинала не было списка.
    /// </summary>
    private static string MainCurrency => (UserSettings.Current.MainCurrency ?? string.Empty).Trim();

    /// <summary>
    /// ВЕЛИЧИНА В ОСНОВНОЙ ЕДИНИЦЕ (решение пользователя, 04.10.2026): набранное × соотношение единицы поля.
    /// Не помещается в точность хранения (0,05 г = 0,00005 кг) – текст ошибки; пусто – null.
    /// </summary>
    private decimal? BaseValue(FieldEntry? field, Measure m, double ratio, string? unitText, out string? error)
    {
        error = null;
        var text = field?.Value?.Trim() ?? string.Empty;
        if (text.Length == 0 || field is null)
        {
            return null;
        }

        if (!decimal.TryParse(text.Replace(" ", string.Empty).Replace('.', ','), NumberStyles.Any,
                CultureInfo.GetCultureInfo("ru-RU"), out var entered))
        {
            return null; // формат проверяет ObjectNumericRule
        }

        var value = entered * (decimal)ratio;
        var rounded = m.Round(value);
        if (rounded != value)
        {
            error = NumericField.RoundingMessage;
            return null;
        }

        return value;
    }

    /// <summary>О «???» этих полей уже напомнили обводкой – следующая попытка открывает окно единиц.</summary>
    private readonly HashSet<FieldEntry> _unitWarned = new();

    /// <summary>
    /// «???» В ЗАПИСИ (решение пользователя, 05.10.2026): открыть окно «Единицы измерения» в режиме выбора (на формате и
    /// валюте названия, если они известны). После него единицы всех записей перечитываются (появилась новая единица
    /// или валюта), в запись встаёт выбранная. ЕДИНИЦА ВЫБРАНА – ЗАПИСЬ ИДЁТ ДАЛЬШЕ (решение пользователя, 15.10.2026: возврат в окно
    /// добавления – лишнее действие; затем, если нужно, окно цены – и операция выполнена); «???» у нескольких записей – окно по очереди.
    /// true – единица не выбрана («Назад») либо не подходит: запись не делается, пользователь в окне добавления.
    /// </summary>
    private bool ChooseNewUnit(IReadOnlyList<(IReadOnlyList<FieldEntry> Fields, System.Data.DataRowView? Source)> tabs)
    {
        // СПЕРВА – ЗЕЛЁНАЯ ОБВОДКА ВОКРУГ «???», ОКНО – ЛИШЬ СО ВТОРОЙ ПОПЫТКИ (решение пользователя, 27.10.2026).
        _unitWarned.RemoveWhere(f => f.SelectedUnit is not { IsNewUnit: true });
        if (tabs.Select(t => UnitField(t.Fields)).FirstOrDefault(f => f?.SelectedUnit is { IsNewUnit: true }) is { } first
            && _unitWarned.Add(first))
        {
            FieldFocus.RequestWithFlash(first, error: true);
            return true;
        }

        while (tabs.Select(t => UnitField(t.Fields)).FirstOrDefault(f => f?.SelectedUnit is { IsNewUnit: true }) is { } asking)
        {
            _unitWarned.Remove(asking);
            if (ChooseNewUnitFor(tabs, asking))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Окно единиц для одной записи с «???». true – не выбрана либо не подходит (запись остановить).</summary>
    private bool ChooseNewUnitFor(IReadOnlyList<(IReadOnlyList<FieldEntry> Fields, System.Data.DataRowView? Source)> tabs,
        FieldEntry asking)
    {
        var panel = new AL.Views.MeasureUnitsPanel(_repo, _shell, _dialog, pick: true,
            startMeasure: asking.UnitMeasure, startCurrency: asking.UnitCurrency);
        _shell.ShowModal(panel, blocksMenu: false);

        _unitsCache = null;
        foreach (var (fields, _) in tabs)
        {
            if (UnitField(fields) is not { } unitField)
            {
                continue;
            }

            var keepId = unitField.SelectedUnit?.Unit?.Id;
            var keepNew = unitField.SelectedUnit?.IsNewUnit == true;
            unitField.UnitItems = UnitPicker.Build(Measures.All, MeasureUnitList, MainCurrency, withNew: true);
            UnitPicker.Restrict(unitField.UnitItems,
                ObjectTraitFields.Of(fields) is { Format.IsReadOnly: false } ? null : unitField.UnitMeasure, unitField.UnitCurrency);
            unitField.SelectedUnit = keepNew
                ? unitField.UnitItems[0]
                : unitField.UnitItems.FirstOrDefault(i => i.Unit?.Id == keepId && i.IsSelectable)
                  ?? UnitPicker.Default(unitField.UnitItems, unitField.UnitMeasure, unitField.UnitCurrency, MainCurrency);
        }

        if (panel.Chosen is { } chosen)
        {
            var item = asking.UnitItems!.FirstOrDefault(i => i.Unit?.Id == chosen.Id);
            if (item is { IsSelectable: true })
            {
                asking.SelectedUnit = item;
            }
            else
            {
                asking.Invalid = true;
                _dialog.ShowMessage($"Единица «{chosen.Name}» не подходит названию: его величина измеряется иначе.");
                return true;
            }

            return false;
        }

        return true;   // «Назад» – единица не выбрана
    }

    /// <summary>
    /// ДОЛИ ВЛОЖЕННОГО ТРУДА ПО ЗАПИСЯМ: поровну между всеми, денежные – наравне с прочими.
    /// Прежде денежные доли не получали («деньги и труд несовместимы»); запрет снят – труд на
    /// деньги относят в общем порядке (решение пользователя, 30.09.2026).
    ///
    /// Правило ОДНО НА ФОРМУ И ЗАПИСЬ: форма показывает доли в запертом поле «Рв», а запись
    /// делит труд заново, и разойдись они — пользователь увидел бы одно число, а в базу ушло
    /// бы другое.
    /// </summary>
    public static double[] WorkShares(double work, IReadOnlyList<IReadOnlyList<FieldEntry>> records)
        => records.Count == 0
            ? Array.Empty<double>()
            : AL.Data.WorkTimeRule.Split(work, Enumerable.Repeat(1d, records.Count).ToList()).ToArray();

    /// <summary>
    /// Добавить все объекты из вкладок ОДНОЙ операцией с общим комментарием.
    /// tabs — по одному элементу на вкладку: поля объекта и строка справочника, из
    /// которой вкладка предзаполнена (null — новая вкладка). Всё атомарно: либо все
    /// объекты добавляются (с авто-объединением), либо ни один.
    /// </summary>
    public bool CommitObjects(
        IReadOnlyList<(IReadOnlyList<FieldEntry> Fields, System.Data.DataRowView? Source)> tabs,
        IReadOnlyList<FieldEntry> operationFields)
        => CommitObjects(tabs, operationFields, textOnly: false);

    private bool CommitObjects(
        IReadOnlyList<(IReadOnlyList<FieldEntry> Fields, System.Data.DataRowView? Source)> tabs,
        IReadOnlyList<FieldEntry> operationFields, bool textOnly)
    {
        if (!TextLengthRule.Validate(_dialog, tabs.SelectMany(tab => tab.Fields), operationFields)) return false;
        string Get(string n) => operationFields
            .FirstOrDefault(f => string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase))
            ?.Value ?? string.Empty;

        // Значения полей фазы (по приходу), заполненные пользователем. В форме имя поля фазы
        // показывается с пометкой « (по приходу)», поэтому ищем СНАЧАЛА по этому имени, а базовое
        // — как запас. Без учёта пометки значения полей фаз не собирались вовсе (и не сохранялись,
        // и не попадали в словарь).
        var phaseValues = new List<PhaseValueData>();
        foreach (var pf in _phaseFields)
        {
            var entry = operationFields.FirstOrDefault(f =>
                string.Equals(f.Name, AL.Data.PhaseFieldRule.Named(pf.Name, false), StringComparison.OrdinalIgnoreCase)
                || string.Equals(f.Name, pf.Name, StringComparison.OrdinalIgnoreCase));
            // Нормализуем введённое значение (обрезка, схлопывание пробелов, первая буква — заглавная),
            // как и всюду в базе, — чтобы и в операции, и в словаре лежало одно и то же значение.
            var val = TextNorm.Normalize(entry?.Value);
            if (val.Length > 0)
            {
                phaseValues.Add(new PhaseValueData(pf.Id, val));
            }
        }

        // Значения полей операции, заполненные пользователем.
        var operationValues = new List<PhaseValueData>();
        foreach (var of in _operationFields)
        {
            var entry = operationFields
                .FirstOrDefault(f => string.Equals(f.Name, of.Name, StringComparison.OrdinalIgnoreCase));
            var val = TextNorm.Normalize(entry?.Value); // та же нормализация, что и при записи
            if (val.Length > 0)
            {
                operationValues.Add(new PhaseValueData(of.Id, val));
            }
        }

        if (textOnly && _correction is { } correction)
        {
            try
            {
                var original = _repo.GetOperationCorrection(correction.Id);
                var phases = original.Phases.Where(p => !p.IsExpense)
                    .Select(p => new PhaseCorrection(p.PhaseId, phaseValues)).ToList();
                _repo.CorrectOperation(correction.Id, Get(OpComment), operationValues, phases, null,
                    Array.Empty<PhaseValueData>(), initiatorSubjectId: _appState.CurrentSubjectId);
                return true;
            }
            catch (Exception ex)
            {
                _dialog.ShowError($"Не удалось записать исправление. {ex.Message}");
                return false;
            }
        }

        return CommitObjects(tabs, Get(OpComment), Get(OpDate), Get(FTimeOp), phaseValues, operationValues);
    }

    /// <summary>Добавить объекты, взяв дату регистрации и общий комментарий из полей уровня операции.</summary>
    public bool CommitObjects(
        IReadOnlyList<(IReadOnlyList<FieldEntry> Fields, System.Data.DataRowView? Source)> tabs,
        string comment, string registrationDate, string operationTime,
        IReadOnlyList<PhaseValueData> phaseValues, IReadOnlyList<PhaseValueData> operationValues)
    {
        if (!TextLengthRule.Validate(_dialog, tabs.SelectMany(tab => tab.Fields))) return false;
        using var labourToolScope = Labour.UseTool();
        if (tabs.Count == 0)
        {
            _dialog.ShowMessage("Добавьте хотя бы один объект.");
            return false;
        }

        // «???» – НОВАЯ ЕДИНИЦА (решение пользователя, 05.10.2026): сперва окно «Единицы измерения»; выбранная там единица встаёт в
        // запись, и запись идёт дальше (15.10.2026); «Назад» – пользователь в окне добавления.
        if (UnitInput && ChooseNewUnit(tabs))
        {
            return false;
        }

        // ID текущего субъекта (из состояния или по имени).
        var subjectId = _appState.CurrentSubjectId is int sid
            ? (object)sid
            : _repo.FindId("Справочник субъектов", "Имя", _appState.CurrentSubjectName);

        if (subjectId is null)
        {
            _dialog.ShowError("Не удалось определить текущего субъекта. Откройте «Настройка → Субъекты» и выберите субъекта.");
            return false;
        }

        // ВЛОЖЕННЫЙ В ЭТОЙ ОПЕРАЦИИ ТРУД — читаем ДО записи: ошибка в числе должна остановить
        // добавление, а не пропасть молча.
        if (!Labour.TryRead(out var addedWork, out var workError))
        {
            return OperationInputFeedback.Fail(_dialog, workError ?? "Ошибочное значение трудового времени.", Labour.Field);
        }

        // ПОРОВНУ МЕЖДУ ЗАВОДИМЫМИ ОБЪЕКТАМИ, независимо от их числовых характеристик (решение
        // пользователя). Веса единичные; остаток от округления, как и всюду, достаётся
        // последнему — так сумма долей в точности равна вписанному числу. Денежные записи
        // получают долю наравне с прочими (запрет снят, решение пользователя, 30.09.2026); то же
        // правило и в форме (TabbedAddPanel.RedistributeWork).
        var tabFields = tabs.Select(t => (IReadOnlyList<FieldEntry>)t.Fields).ToList();

        var workShares = WorkShares(addedWork, tabFields);
        var counterparty = _sender is { IsCounterpartyChoice: true } sender
            && ObjectCounterpartyField.ReadName(sender.Value).Length > 0 ? sender : null;

        try
        {
            var data = new List<ObjectAddData>();
            var operationDate = (DateTime)ParseDate(registrationDate); // дата регистрации всей операции
            var editDate = (DateTime)ParseDate(operationTime);         // время операции — одно на все объекты

            // Названия валют — ОДИН запрос на все вкладки (соединение с базой дорогое).
            var currencyNames = _repo.GetCurrencyObjectNames();

            // СВОЙСТВА СУЩЕСТВУЮЩИХ НАЗВАНИЙ – тоже одним чтением на все вкладки (ускорение, 07.10.2026; прежде – два
            // запроса и два соединения на каждую запись). Названия справочника ищутся и заводятся после проверки всех
            // вкладок, пакетом (ObjectCatalog.ResolveMany): отказ на последней вкладке больше не оставляет в справочнике
            // названий от первых.
            var storedByName = LookupObjectCharacteristicsMany(tabs.Select(t => t.Fields
                .FirstOrDefault(f => string.Equals(f.Name, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase))?.Value?.Trim() ?? string.Empty));
            var pending = new List<(System.Data.DataRowView? Source, string Name, Func<string, string> Value, Func<object, ObjectAddData> Make)>();

            for (var i = 0; i < tabs.Count; i++)
            {
                var (fields, source) = tabs[i];

                FieldEntry? Fld(string n) => fields
                    .FirstOrDefault(f => string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase));

                string Val(string n) => Fld(n)?.Value?.Trim() ?? string.Empty;

                // Снять прежние пометки ошибок с полей вкладки.
                foreach (var f in fields)
                {
                    f.Invalid = false;
                }

                var name = Val(Table.UniqueColumn);
                if (name.Length == 0)
                {
                    var nf = Fld(Table.UniqueColumn);
                    if (nf is not null) nf.Invalid = true;
                    _dialog.ShowMessage($"Поле «{Table.UniqueColumn}» не может быть пустым (вкладка {i + 1}).");
                    return false;
                }

                // Правило типа объекта (а/б/в): заполнено ровно одно числовое поле —
                // количество ЛИБО масса ЛИБО номинал; количество может быть 0.
                // РАБОЧЕЕ ВРЕМЯ проверяется ОТДЕЛЬНО от правила измерителя: оно не измеритель
                // и в счёт «ровно одного заполненного» не идёт. Требование одно — число, не
                // отрицательное, не более четырёх знаков.
                var workErr = AL.Data.WorkTimeRule.Validate(Val(FWork), suffix: $"(вкладка {i + 1})");
                if (workErr is not null)
                {
                    var wf = Fld(FWork);
                    if (wf is not null) wf.Invalid = true;
                    return OperationInputFeedback.Fail(_dialog, workErr, wf);
                }

                // ДВА ПОЛЯ (05.10.2026): число обязательно, единица – выбрана и доступна.
                var unitField = UnitField(fields);
                var numberEntry = NumberEntry(fields);
                if (unitField is not null)
                {
                    if (unitField.SelectedUnit is not { IsSelectable: true })
                    {
                        unitField.Invalid = true;
                        _dialog.ShowMessage($"Выберите единицу измерения (вкладка {i + 1}).");
                        return false;
                    }

                    if (string.IsNullOrWhiteSpace(numberEntry?.Value))
                    {
                        if (numberEntry is not null) numberEntry.Invalid = true;
                        return OperationInputFeedback.Fail(_dialog, NumericField.EmptyMessage, numberEntry);
                    }
                }

                var numErr = ObjectNumericRule.Validate(NumberValues(fields), $"(вкладка {i + 1})");
                if (numErr is not null)
                {
                    foreach (var m in Measures.All)
                    {
                        var nf = NumberField(fields, m);
                        if (nf is not null) nf.Invalid = true;
                    }

                    if (numberEntry is not null) numberEntry.Invalid = true;

                    var bad = ObjectNumericRule.BadMeasure(NumberValues(fields));
                    var target = numberEntry ?? (bad is not null ? NumberField(fields, bad)
                        : fields.FirstOrDefault(f => f.Invalid && !f.IsReadOnly));
                    return OperationInputFeedback.Fail(_dialog, numErr, target);
                }

                // Валюта — только номинал. Блокировка полей по типу (ApplyNumericTypeForExisting)
                // это уже обеспечивает, но она живёт в форме и срабатывает по событию названия;
                // здесь — та же проверка при сохранении, на случай ввода в обход события.
                var curErr = ObjectNumericRule.ValidateCurrencyName(
                    currencyNames, name,
                    isMoney: ObjectNumericRule.SetMeasure(NumberValues(fields)) is { IsMoney: true },
                    $"(вкладка {i + 1})");
                if (curErr is not null)
                {
                    var nf = Fld(Table.UniqueColumn);
                    if (nf is not null) nf.Invalid = true;
                    _dialog.ShowMessage(curErr);
                    return false;
                }

                // ВЕЛИЧИНЫ – В ОСНОВНЫХ ЕДИНИЦАХ (решение пользователя, 04.10.2026): набранное в единице поля ×
                // её соотношение; единица, в которой величина не помещается в точность хранения, – отказ.
                var values = Amounts.Empty;
                foreach (var m in Measures.All)
                {
                    // Два поля: число – в измерителе выбранной единицы, соотношение – её; прежние поля – без единиц.
                    var chosen = unitField?.SelectedUnit;
                    var nf = unitField is null ? NumberField(fields, m) : chosen?.Measure == m ? numberEntry : null;
                    var v = BaseValue(nf, m, unitField is null ? 1d : unitField.UnitRatio, chosen?.Unit?.Name.ToLower(CultureInfo.CurrentCulture), out var unitErr);
                    if (unitErr is not null)
                    {
                        nf!.Invalid = true;
                        return OperationInputFeedback.Fail(_dialog, unitErr, nf);
                    }

                    // Количество пустым не бывает (как прежде: незаполненное – 0).
                    values = v is { } bv ? values.With(m, bv) : m.IsPiece ? values.With(m, 0m) : values;
                }

                // Существующий объект НЕЛЬЗЯ сохранять с ИНЫМИ свойствами: правка свойств —
                // только из «Справочника объектов». Обычно значения восстанавливаются ещё при
                // вводе названия (AdjustCharacteristics), но если это не сработало (например,
                // название сменили в обход события) — ловим здесь и запрещаем сохранение.
                var stored = storedByName.TryGetValue(name, out var storedValues) ? storedValues : null;
                if (stored is not null)
                {
                    foreach (var kv in stored)
                    {
                        var entered = TextNorm.Normalize(Val(kv.Key));
                        if (entered.Length == 0)
                        {
                            continue; // свойство не задавали — это не противоречие
                        }

                        if (!string.Equals(entered, TextNorm.Normalize(kv.Value), StringComparison.OrdinalIgnoreCase))
                        {
                            var cf = Fld(kv.Key);
                            if (cf is not null) cf.Invalid = true;
                            _dialog.ShowMessage(
                                "Вы пытаетесь сохранить уже существующий объект с иными свойствами. "
                                + "Это действие доступно лишь из «Свойств объектов».");
                            return false;
                        }
                    }
                }

                // Незаполненное количество у весового/денежного объекта хранится как 0
                // (правило «в»: «в базе пусть тоже значится 0»).
                var share = workShares[i];
                var traits = ObjectTraitFields.Of(fields)?.Values ?? default;
                pending.Add((source, name, Val, objectRefId => new ObjectAddData(
                    objectRefId,
                    editDate,
                    (long)(values[Measures.Qty] ?? 0m),
                    values.Mass,
                    values.Sum,
                    // РАБОЧЕЕ ВРЕМЯ — ДОЛЯ ОТ ВПИСАННОГО В ОПЕРАЦИИ, а не то, что стои́т в поле
                    // объекта: поле заперто и служит показом этой самой доли. Считаем здесь,
                    // а не доверяем показанному: запись не должна зависеть от того, успела ли
                    // форма пересчитать ячейку. Ноль пишется нулём — как и «не задано».
                    share,
                    // Свойства названия, выбранные пользователем (решение пользователя, 11.09.2026).
                    Traits: traits,
                    // Величины по всем измерителям (этап 3): тройка — как прежде (количество пустым не
                    // бывает), объём, длина и площадь — из своих полей; без этого окно их не записывало.
                    Values: values)));
            }

            // Названия справочника – пакетом: найденные одним запросом; новые и правка свойств – ПЛАНОМ, а пишутся вместе с
            // объектами одной транзакцией (решение пользователя, 08.10.2026): отказ сверки при записи прежде оставлял новое
            // название в справочнике.
            if (!ActionPriceFields.Stage(tabs.Select(t => t.Fields), _repo, _dialog,
                    editDate > operationDate ? operationDate : editDate)) return false;

            var (refIds, catalogPlan) = Catalog.PlanMany(pending.Select(p => (p.Source, p.Name, p.Value)).ToList());
            for (var k = 0; k < pending.Count; k++)
            {
                data.Add(pending[k].Make(refIds[k]));
            }

            if (counterparty is not null)
            {
                if (_repo.FindId("Справочник субъектов", "Имя", counterparty.Value) is not { } found || found is DBNull)
                    return OperationInputFeedback.Fail(_dialog, "Выберите контрагента из списка.", counterparty);
                var partyId = Convert.ToInt32(found);
                if (partyId == Convert.ToInt32(subjectId) || _repo.IsOwnSubject(partyId))
                    return OperationInputFeedback.Fail(_dialog, "Получить объекты можно только от «чужого» контрагента или работника.", counterparty);

                var items = new List<PlannedExchangeItem>();
                for (var i = 0; i < data.Count; i++)
                {
                    var item = data[i];
                    var name = TextNorm.Normalize(pending[i].Name);
                    if (item.Amounts.FirstNonZero() is not { } measure || item.Amounts[measure] is not decimal magnitude || magnitude <= 0)
                    {
                        var number = tabs[i].Fields.FirstOrDefault(f => f.IsUnitNumber);
                        return OperationInputFeedback.Fail(_dialog, NumericField.GreaterThanZeroMessage, number);
                    }
                    if (item.ObjectRefId is NewCatalogRef newRef)
                        _repo.StageCatalogRecord(name, catalogPlan.NewRows[newRef.Index]);
                    Links.StageRecordLinks(name, tabs[i].Fields);
                    items.Add(new PlannedExchangeItem(name, measure.Code, magnitude, item.Traits));
                }

                if (ExchangeRequested)
                    return new ReceiveFlow(_repo, _appState, _dialog, _shell).Exchange(
                        Convert.ToInt32(subjectId), partyId, counterparty.Value, items,
                        new ExchangeSideInput(operationDate, editDate, comment,
                            Array.Empty<PhaseValueData>(), phaseValues, operationValues),
                        addedWork, Labour.ToolId, TemplateSaving.DraftName ?? string.Empty) == true;

                _repo.StageReceivedWork(Convert.ToInt32(subjectId), addedWork);
                _repo.ReceiveObjects(Convert.ToInt32(subjectId), partyId, items,
                    new ExchangeSideInput(operationDate, editDate, comment,
                        Array.Empty<PhaseValueData>(), phaseValues, operationValues));
                ActionPriceFields.Saved(_repo);
                ReloadTableSorted();
                return true;
            }

            var currencies = new List<(string Name, string Currency)>();
            var usedUnits = new List<(string Name, int UnitId)>();
            var mainCurrencyMoneyNames = new List<string>();

            // ВАЛЮТА ДЕНЕЖНОГО НАЗВАНИЯ – ИЗ ВЫБРАННОЙ ЕДИНИЦЫ (решение пользователя, 05.10.2026): у названия без
            // валюты она записывается в допсправочник сама – окно «Валюта» после добавления не открывается.
            foreach (var (fields, _) in tabs)
            {
                if (UnitField(fields)?.SelectedUnit is { Measure.IsMoney: true, Currency.Length: > 0 } moneyUnit
                    && string.Equals(moneyUnit.Currency, MainCurrency, StringComparison.CurrentCultureIgnoreCase)
                    && fields.FirstOrDefault(f => string.Equals(f.Name, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase))
                        ?.Value?.Trim() is { Length: > 0 } mainMoneyName)
                    mainCurrencyMoneyNames.Add(TextNorm.Normalize(mainMoneyName));

                if (UnitField(fields) is { UnitCurrency: null, SelectedUnit: { Measure.IsMoney: true, Currency.Length: > 0 } chosen }
                    && fields.FirstOrDefault(f => string.Equals(f.Name, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase))
                        ?.Value?.Trim() is { Length: > 0 } moneyName)
                {
                    currencies.Add((TextNorm.Normalize(moneyName), chosen.Currency));
                }

                // ЕДИНИЦА НАЗВАНИЯ (решение пользователя, 05.10.2026): единица, которой название добавили, – теперь его
                // единица (прежняя перезаписывается): в ней его предложит «Добавить» и покажут таблицы.
                if (UnitField(fields)?.SelectedUnit?.Unit is { Id: > 0 } usedUnit
                    && fields.FirstOrDefault(f => string.Equals(f.Name, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase))
                        ?.Value?.Trim() is { Length: > 0 } addedName)
                {
                    usedUnits.Add((TextNorm.Normalize(addedName), usedUnit.Id));
                }
            }

            // Объекты, новые названия, правка свойств, валюта и единица названия, автонаполнение словарей полей операции и фазы –
            // ОДНОЙ ТРАНЗАКЦИЕЙ (решение пользователя, 08.10.2026); неизменённые единицы не переписываются. У полей без словаря
            // значения и так видны из операций.
            var dictionaryValues = DictionaryValues(operationValues, _operationFields)
                .Concat(DictionaryValues(phaseValues, _phaseFields)).ToList();

            // Связи с субъектами – той же транзакцией (10.10.2026): выбор вкладки откладывается по её названию.
            foreach (var (fields, _) in tabs)
            {
                Links.StageRecordLinks(fields.FirstOrDefault(f => string.Equals(f.Name, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase))
                    ?.Value ?? string.Empty, fields);
            }

            _repo.AddObjectsWithMerge(subjectId, comment.Trim().Length == 0 ? null : comment.Trim(),
                operationDate, data, phaseValues, operationValues, catalogPlan,
                new AddObjectsExtras(currencies, usedUnits, dictionaryValues, mainCurrencyMoneyNames), _correction?.Id);
            ActionPriceFields.Saved(_repo);

            foreach (var (name, currency) in currencies)
            {
                ObjectPictures.AdoptCurrency(name, currency);
            }

            _nameUnitsCache = null;

            ReloadTableSorted(); // обновить справочник (если создавали новые объекты) + сортировка
            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError(counterparty is null ? $"Не удалось добавить объекты. {ex.Message}"
                : $"Не удалось записать получение. {ex.Message}");
            return false;
        }
        finally
        {
            _repo.DiscardStaged();   // невыбранное отложенное (связи) не достаётся следующему действию
        }
    }

    /// <summary>Поля-ссылки на субъектов (решение пользователя, 10.10.2026; общий механизм окон действий).</summary>
    private ObjectCatalogFields Links => _links ??= new ObjectCatalogFields(_repo, _dialog);

    private ObjectCatalogFields? _links;

    /// <summary>
    /// Автонаполнение словарей: введённые значения полей с именами полей (по их определениям). Пишет их запись «Добавить» в
    /// своей транзакции; поля без словаря и уже имеющиеся значения она пропускает сама.
    /// </summary>
    private static IEnumerable<(string Field, string Value)> DictionaryValues(
        IReadOnlyList<PhaseValueData> values, IReadOnlyList<PhaseFieldInfo> defs)
    {
        foreach (var v in values)
        {
            var name = defs.FirstOrDefault(d => d.Id == v.FieldId)?.Name;
            if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(v.Value))
            {
                yield return (name, v.Value);
            }
        }
    }

    /// <summary>
    /// Найти или создать объект справочника — ОБЩИЙ приём (см. ObjectCatalog). Вынесен из
    /// этого окна, чтобы им могли пользоваться и прочие операции: там новый объект в
    /// справочник не попадал вовсе.
    /// </summary>
    public ObjectCatalog Catalog => _catalog ??= new ObjectCatalog(
        _repo, _dialog, CatalogObjects, Table.UniqueColumn, () => Table.ValueColumns(forOperations: true));

    private ObjectCatalog? _catalog;


    // ==================== Окно добавления (09.10.2026: из «2. Выбрать объект») ====================

    /// <summary>
    /// ОТКРЫТЬ ОКНО ДОБАВЛЕНИЯ ПО НАЗВАНИЯМ (решение пользователя, 09.10.2026): «Добавить (Пл.+)» – действие окна
    /// «2. Выбрать объект», образец – объект списка, и в окно переносится ТОЛЬКО НАЗВАНИЕ (числа не берутся). По вкладке на
    /// название; известное название – со свойствами своей записи справочника. Нет названий – одна пустая вкладка (Ctrl).
    /// Прежде то же делало окно «1. Выбрать шаблон» по строкам справочника. Возвращает true, если объекты записаны.
    /// </summary>
    public bool OpenAddPanel(IReadOnlyList<string> names)
    {
        // Песочные часы – сразу: вкладки читают справочник (названия, словари быстрого ввода).
        UiBusy.UntilRendered();

        // Справочник мог измениться с прошлого раза (операции дописывают названия) – читаем заново.
        ResetSuggestionCache();
        Table.Load();

        var tabs = new List<AL.Views.ObjectTab>();
        foreach (var name in names)
        {
            tabs.Add(MakeTab(FindCatalogRow(name), name));
        }

        if (tabs.Count == 0)
        {
            tabs.Add(MakeTab(null, null));
        }

        // Строки уровня операции – заранее: там же заводится «Работа выполнена» (панели она передаётся объектом).
        var operationLevel = BuildOperationLevelFields();
        ApplyTemplate(tabs, operationLevel);   // повтор шаблона (22.10.2026); без образца – ничего
        (string Name, string Value, string? Unit)[]? initialObjects = null;
        var initialMoment = operationLevel.First(f => f.Name == FTimeOp).DateValue;
        Labour.TryRead(out var initialWork, out _);

        bool TextOnly(IReadOnlyList<(IReadOnlyList<FieldEntry> Fields, DataRowView? Source)> entries,
            IReadOnlyList<FieldEntry> fields)
            => !Labour.ToolChanged && initialObjects is not null && entries.Count == names.Count
                && initialObjects.SequenceEqual(entries.SelectMany(t => CorrectionFields(t.Fields)))
                && fields.First(f => f.Name == FTimeOp).DateValue == initialMoment
                && Labour.TryRead(out var work, out _) && work == initialWork;

        var panel = new AL.Views.TabbedAddPanel(
            _shell,
            _dialog,
            _correction is null ? "2. Добавить объекты" : "2. Исправить",
            tabs,
            () => BuildOperationFieldsFor(null),
            RequiredField,
            operationLevel,
            (entries, opFields) => CommitObjects(entries, opFields, TextOnly(entries, opFields)),
            catalogLookup: n => LookupObjectCharacteristics(n),
            applyNumericType: (fields, n) => ApplyNumericTypeForExisting(fields, n),
            labourField: Labour.Field,
            labour: Labour,
            okText: _correction is null ? null : "Исправить",
            viewModeKey: _correction is null ? "op:add" : null,
            exchangeChanged: value => ExchangeRequested = value,
            focusNumber: _correction is null && (names.Count > 0 || _templateSample is not null));
        if (_correction is not null)
        {
            initialObjects = tabs.SelectMany(t => CorrectionFields(t.Fields)).ToArray();
        }

        panel.ShowRestoreButton = true;
        panel.SavesTemplate = _correction is null;

        var committed = _shell.ShowModal(panel) == true;

        // Напоминания о валюте и цене – после закрытия формы, чтобы не лечь поверх неё.
        if (committed)
        {
            ResetSuggestionCache();
            DbCounter.ReportWhenIdle("после действия: Добавить");
            MoneyObjectNotice.Check();
            NewNamePriceNotice.Check();
        }

        return committed;
    }

    private static IEnumerable<(string Name, string Value, string? Unit)> CorrectionFields(
        IEnumerable<FieldEntry> fields)
        => fields.Where(f => !f.IsReadOnly).Select(f => (f.Name, f.Value.Trim(), f.SelectedUnit?.Path));

    /// <summary>Вкладка по записи справочника (null – новое название либо пустая вкладка).</summary>
    private AL.Views.ObjectTab MakeTab(DataRowView? row, string? name)
    {
        var fields = BuildOperationFieldsFor(row);

        // Нового названия в справочнике нет – вписываем его сами; свойства сверит форма при правке названия.
        if (row is null && !string.IsNullOrWhiteSpace(name)
            && fields.FirstOrDefault(f => string.Equals(f.Name, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase)) is { } nameField)
        {
            nameField.Value = name;
        }

        // Таблица показывает и те записи, которые ещё не открывали в форме.
        ApplyNumericTypeForExisting(fields, name);

        return new AL.Views.ObjectTab(fields, row, string.IsNullOrWhiteSpace(name) ? "Новый объект" : name!);
    }

    /// <summary>
    /// Запись справочника с таким названием (null – нет). Ищем по всей таблице, а не по показанному виду: справочник общий
    /// со «Свойствами объектов», и там его могли отфильтровать строкой поиска.
    /// </summary>
    private DataRowView? FindCatalogRow(string name)
    {
        if (Table.View?.Table is not { } table || !table.Columns.Contains(Table.UniqueColumn))
        {
            return null;
        }

        var all = new DataView(table);
        foreach (DataRowView row in all)
        {
            if (string.Equals(row[Table.UniqueColumn]?.ToString()?.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return row;
            }
        }

        return null;
    }

    private static object ParseDate(string s)
    {
        if (DateTime.TryParseExact(s, DateFormat, CultureInfo.CurrentCulture, DateTimeStyles.None, out var exact))
        {
            return exact;
        }

        return DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.None, out var dt) ? dt : AppClock.Now;
    }


}
