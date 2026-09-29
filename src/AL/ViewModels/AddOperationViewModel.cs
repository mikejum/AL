using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>
/// Операция «Добавить новый объект»: таблица «Справочник объектов» со всем
/// функционалом и кнопка «Добавить», открывающая модальное окно ввода.
/// По «ОК» создаются связанные записи в таблицах Операции/Фаза/Объекты/Записи.
/// </summary>
public sealed partial class AddOperationViewModel : NavItemViewModel
{
    // ==================== Приём перетаскивания ====================
    //
    // Объекты можно перетащить из любого списка на пункт меню «Добавить»: форма
    // откроется с их названиями и характеристиками. Это обратное к переходам, где
    // объект тащат в операцию.

    /// <summary>
    /// Перетащенный объект: название (по нему находится запись справочника) и числа,
    /// которые переносятся в образец как есть.
    /// </summary>
    public sealed record DroppedObject(string Name, string Quantity, string Mass, string Sum);

    /// <summary>Объекты, ждущие своего окна: бросок случается раньше, чем окно готово.</summary>
    public IReadOnlyList<DroppedObject>? PendingObjects { get; set; }

    /// <summary>Просьба к окну: открыть форму добавления по этим объектам.</summary>
    public event Action<IReadOnlyList<DroppedObject>>? ObjectsDropped;

    /// <summary>
    /// ПРОСЬБА ОТКРЫТЬ ПУСТУЮ ФОРМУ ВВОДА (Ctrl+«+» с любого экрана). Держится ПРИЗНАКОМ, а не
    /// одним событием: просьба приходит раньше, чем построен сам экран (переход по меню только
    /// начат), и слушателя ещё нет — тогда её заберёт разметка при появлении.
    /// </summary>
    public bool PendingEmptyForm { get; set; }

    /// <summary>Экран уже на месте — открыть пустую форму сразу.</summary>
    public event Action? EmptyFormRequested;

    /// <summary>Попросить пустую форму ввода: и сейчас, и на случай, если экрана ещё нет.</summary>
    public void RequestEmptyForm()
    {
        PendingEmptyForm = true;
        EmptyFormRequested?.Invoke();
    }

    /// <summary>Передать окну перетащенные объекты.</summary>
    public void RequestObjects(IReadOnlyList<DroppedObject> objects)
    {
        PendingObjects = objects;
        ObjectsDropped?.Invoke(objects);
    }

    // Таблицы базы (имена подтверждены по схеме).
    private const string TblOperations = "Операции";
    private const string TblPhase = "Фаза";
    private const string TblObjects = "Объекты";
    private const string TblRecords = "Группы";
    private const string CatalogObjects = "Справочник объектов";

    // Поля встроенного окна.
    public const string FTimeReg = "Момент регистрации";
    public const string FTimeOp = "Момент операции";
    public const string FQty = "Количество";
    public const string FMass = "Масса";
    public const string FSum = "Номинал";

    /// <summary>
    /// РАБОЧЕЕ ВРЕМЯ. Стои́т рядом с числовыми полями, но правилу «ровно одно из трёх» НЕ
    /// подчиняется: труд есть у объекта любого измерителя (см. WorkTimeRule). Поэтому поле
    /// остаётся доступным и тогда, когда измеритель уже выбран и два других поля заперты.
    /// </summary>
    public const string FWork = AL.Data.WorkTimeRule.Column;

    public const string FComment = "Комментарий";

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

    /// <summary>Служба диалогов (для сообщений формы добавления).</summary>
    public IDialogService Dialog => _dialog;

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
        list.Add(new FieldEntry { Name = OpComment, Value = OperationDefaults.For(1, "Комментарий") });

        // Словари значений полей операций/фаз — по одному запросу на группу (быстрый ввод:
        // подстановка при наборе + выбор из списка). Комментарий сюда не входит.
        var opDict = _repo.GetOperationValueDictionaries();
        var phDict = _repo.GetPhaseValueDictionaries(isExpense: false);

        // Быстрый ввод берёт значения из САМОСТОЯТЕЛЬНОГО словаря поля (если он заведён и
        // отредактирован), иначе — из значений, уже введённых в операциях (батч выше).
        IReadOnlyList<string> DictOf(string name, IReadOnlyDictionary<string, IReadOnlyList<string>> used)
            => _repo.FindFieldDictionary(name) is not null
                ? _repo.GetFieldDictionaryValues(name)
                : used.TryGetValue(name, out var v) ? v : System.Array.Empty<string>();

        _operationFields = _repo.GetOperationFields();
        foreach (var of in _operationFields)
        {
            list.Add(new FieldEntry
            {
                Name = of.Name,
                Value = OperationDefaults.For(1, of.Name),
                Suggestions = DictOf(of.Name, opDict),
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
                Value = OperationDefaults.For(1, pf.Name),
                Suggestions = DictOf(pf.Name, phDict),
            });
        }

        // «РАБОТА ВЫПОЛНЕНА» — ПОСЛЕДНЕЙ СТРОКОЙ, за свойствами фаз, как и в прочих операциях.
        // Строка НОВАЯ на каждое открытие формы: прежнее число не должно всплыть в следующем
        // добавлении. Ни группы, ни номера справочного поля у неё нет — в значения фаз и
        // операции она не попадёт (сбор идёт по ним, см. CommitObjects).
        // «Работа выполнена» — по той же галочке, что и поле объекта выше: показывать одно
        // без другого незачем, а прятать оба при выключенном показе труда — ровно то, что
        // галочка и означает.
        Labour = new LabourField();
        Labour.AddTo(list);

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

    /// <summary>В правой панели пункт читается как «Добавить новый объект».</summary>
    public override string HeaderText => "1. " + "Выбрать из справочника: Добавить";

    /// <summary>Первое окно «Добавления» — своя глава «Выбор из Справочника при добавлении».</summary>
    public override string HelpTopic => "Выбор из Справочника при добавлении";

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

    public List<FieldEntry> BuildOperationFields() => BuildOperationFieldsFor(Table.SelectedRow);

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
    /// записи (см. AddOperationView), поэтому устареть ему негде.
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
        var traits = new ObjectTraitFields();
        list.AddRange(traits.All);

        // ВЫБРАННЫЙ ФОРМАТ ЗАПИРАЕТ ЧИСЛА — так же, как формат известного названия.
        traits.FormatChanged += () =>
        {
            FieldEntry? Num(string n) => list.FirstOrDefault(
                f => string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase));

            if (Num(FQty) is { } q && Num(FMass) is { } m && Num(FSum) is { } s)
            {
                LockNumbers(q, m, s, traits.Measure);
            }
        };

        // Поля из справочника объектов (Название + добавленные поля) — из указанной строки.
        // Свойства редактируемы для НОВОГО объекта (запишутся в справочник); для
        // существующего форма делает их read-only (правка — только из справочника).
        // СКРЫТЫЕ поля из «Добавить» убираем (как и из прочих операций).
        var hidden = HiddenFields();
        list.AddRange(Table.BuildFields(row, forOperations: true).Where(f => !hidden.Contains(f.Name)));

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
                && !string.Equals(f.Name, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase))
            {
                f.Suggestions = ColumnValues(f.Name);
            }
        }

        // Количество — целое; Масса и Сумма — дробные. Комментарий вынесен на
        // уровень операции (под ярлыками), поэтому в поля объекта не входит.
        // Количество по умолчанию — 1: чаще всего добавляют по одному объекту.
        // Числовые поля по умолчанию ПУСТЫ: пользователь заполняет ровно одно (правила а/б).
        list.Add(new FieldEntry { Name = FQty, Value = string.Empty, IsNumeric = true, IsInteger = true });
        list.Add(new FieldEntry { Name = FMass, Value = string.Empty, IsNumeric = true });
        list.Add(new FieldEntry { Name = FSum, Value = string.Empty, IsNumeric = true, IsCurrency = true });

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
            list.Add(new FieldEntry { Name = FWork, Value = string.Empty, IsNumeric = true, IsReadOnly = true });
        }

        return list;
    }

    /// <summary>Обязательное поле модального окна — «Название» объекта.</summary>
    public string RequiredField => Table.UniqueColumn;

    /// <summary>
    /// Есть ли объект с таким «Названием» в справочнике; если да — значения его
    /// свойств (столбцы справочника, кроме названия). Null — объекта в справочнике нет
    /// (тогда свойства можно вводить: они запишутся в справочник при добавлении).
    /// </summary>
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
        FieldEntry? Fld(string n) => fields.FirstOrDefault(
            f => string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase));

        var qty = Fld(FQty);
        var mass = Fld(FMass);
        var sum = Fld(FSum);
        if (qty is null || mass is null || sum is null)
        {
            return null;
        }

        // 0 — количество, 1 — масса, 2 — номинал; null — измеритель СВОБОДЕН (живых объектов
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

        return LockNumbers(qty, mass, sum, type);
    }

    /// <summary>Названия валют — один запрос на заход в окно (см. ResetSuggestionCache).</summary>
    private IReadOnlyCollection<string>? _currencyCache;

    private IReadOnlyCollection<string> CurrencyNames() => _currencyCache ??= _repo.GetCurrencyObjectNames();

    /// <summary>
    /// Оставить открытым только поле измерителя (0 — количество, 1 — масса, 2 — номинал), два других
    /// запереть и очистить; null — измеритель не известен, открыты все три. Возвращает открытое поле.
    /// </summary>
    private static FieldEntry? LockNumbers(FieldEntry qty, FieldEntry mass, FieldEntry sum, int? type)
    {
        if (type is not int t)
        {
            // Новый/неизвестный объект — все три числовых поля редактируемы, курсор не переносим.
            qty.IsReadOnly = false;
            mass.IsReadOnly = false;
            sum.IsReadOnly = false;
            return null;
        }

        qty.IsReadOnly = t != 0;
        mass.IsReadOnly = t != 1;
        sum.IsReadOnly = t != 2;

        // «Чужие» поля очищаем: они больше не редактируются и не должны хранить значение
        // (иначе нарушилось бы правило «ровно одно числовое поле больше нуля»).
        if (qty.IsReadOnly) qty.Value = string.Empty;
        if (mass.IsReadOnly) mass.Value = string.Empty;
        if (sum.IsReadOnly) sum.Value = string.Empty;

        return t == 0 ? qty : t == 1 ? mass : sum;
    }

    /// <summary>Обязательное поле-название объекта на каждой вкладке.</summary>
    public bool IsObjectNameFilled(IReadOnlyList<FieldEntry> fields) =>
        !string.IsNullOrWhiteSpace(fields
            .FirstOrDefault(f => string.Equals(f.Name, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase))
            ?.Value);

    /// <summary>
    /// ВЕС ЗАПИСИ ПРИ ДЕЛЕНИИ ВЛОЖЕННОГО ТРУДА: 0 — денежный объект, 1 — всякий иной.
    ///
    /// Деньги — мера чужого труда, а не вместилище своего: вложить труд можно в вещь, но не в
    /// сумму (решение пользователя). Денежным считаем объект, у которого задан ТОЛЬКО номинал,
    /// — тем же правилом, каким Система определяет измеритель везде.
    ///
    /// Правило ОДНО НА ФОРМУ И ЗАПИСЬ: форма показывает доли в запертом поле «Рв», а запись
    /// делит труд заново, и разойдись они — пользователь увидел бы одно число, а в базу ушло
    /// бы другое.
    /// </summary>
    public static double WorkWeightOf(IReadOnlyList<FieldEntry> fields)
    {
        string Val(string n) => fields
            .FirstOrDefault(f => string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase))
            ?.Value?.Trim() ?? string.Empty;

        return ObjectNumericRule.SetField(Val(FQty), Val(FMass), Val(FSum)) == 2 ? 0d : 1d;
    }

    /// <summary>
    /// ДОЛИ ВЛОЖЕННОГО ТРУДА ПО ЗАПИСЯМ: денежные получают ноль, остальные делят труд поровну.
    ///
    /// Делим ТОЛЬКО между теми, кому труд полагается, а потом раскладываем доли по местам.
    /// Отдать WorkTimeRule.Split нулевые веса нельзя: остаток он всегда кладёт в ПОСЛЕДНЮЮ
    /// долю, каким бы ни был её вес, — и последняя запись, окажись она денежной, получила бы
    /// весь остаток труда; а при всех нулевых весах он отдал бы весь труд первой.
    ///
    /// Пустой ответ (делить не между кем) отличается от нулевого: см. проверку при записи —
    /// труд, которому некуда лечь, молча пропасть не должен.
    /// </summary>
    public static double[] WorkShares(double work, IReadOnlyList<IReadOnlyList<FieldEntry>> records)
    {
        var result = new double[records.Count];

        var eligible = new List<int>();
        for (var i = 0; i < records.Count; i++)
        {
            if (WorkWeightOf(records[i]) > 0d)
            {
                eligible.Add(i);
            }
        }

        if (eligible.Count == 0)
        {
            return result;
        }

        var shares = AL.Data.WorkTimeRule.Split(work, Enumerable.Repeat(1d, eligible.Count).ToList());
        for (var k = 0; k < eligible.Count; k++)
        {
            result[eligible[k]] = shares[k];
        }

        return result;
    }

    /// <summary>
    /// Добавить все объекты из вкладок ОДНОЙ операцией с общим комментарием.
    /// tabs — по одному элементу на вкладку: поля объекта и строка справочника, из
    /// которой вкладка предзаполнена (null — новая вкладка). Всё атомарно: либо все
    /// объекты добавляются (с авто-объединением), либо ни один.
    /// </summary>
    public bool CommitObjects(
        IReadOnlyList<(IReadOnlyList<FieldEntry> Fields, System.Data.DataRowView? Source)> tabs,
        IReadOnlyList<FieldEntry> operationFields)
    {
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

        return CommitObjects(tabs, Get(OpComment), Get(OpDate), Get(FTimeOp), phaseValues, operationValues);
    }

    /// <summary>Добавить объекты, взяв дату регистрации и общий комментарий из полей уровня операции.</summary>
    public bool CommitObjects(
        IReadOnlyList<(IReadOnlyList<FieldEntry> Fields, System.Data.DataRowView? Source)> tabs,
        string comment, string registrationDate, string operationTime,
        IReadOnlyList<PhaseValueData> phaseValues, IReadOnlyList<PhaseValueData> operationValues)
    {
        if (tabs.Count == 0)
        {
            _dialog.ShowMessage("Добавьте хотя бы один объект.");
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
            _dialog.ShowMessage(workError ?? "Ошибочное значение рабочего времени.");
            return false;
        }

        // ПОРОВНУ МЕЖДУ ЗАВОДИМЫМИ ОБЪЕКТАМИ, независимо от их числовых характеристик (решение
        // пользователя). Веса единичные; остаток от округления, как и всюду, достаётся
        // последнему — так сумма долей в точности равна вписанному числу.
        // ДЕНЕЖНЫЕ ЗАПИСИ ТРУДА НЕ ПОЛУЧАЮТ (решение пользователя, то же правило и в форме,
        // см. TabbedAddPanel.RedistributeWork). Весь труд расходится между остальными.
        var tabFields = tabs.Select(t => (IReadOnlyList<FieldEntry>)t.Fields).ToList();
        if (addedWork > 0d && tabFields.All(f => WorkWeightOf(f) == 0d))
        {
            // Курсор — на «Работа выполнена»: число там верное, но лишнее, и правят именно его.
            // Пометки Invalid у поля нет (TryRead прошёл), так что окно само его не найдёт —
            // называем поле прямо (общее правило «ошибка → курсор на значение», см. FieldFocus).
            return FieldFocus.Fail(_dialog,
                "Денежному объекту рабочее время не назначается: вложить труд можно в вещь, "
                    + "но не в сумму. Уберите «Работа выполнена» либо добавьте объект другого измерителя.",
                Labour.Field);
        }

        var workShares = WorkShares(addedWork, tabFields);

        try
        {
            var data = new List<ObjectAddData>();
            var operationDate = (DateTime)ParseDate(registrationDate); // дата регистрации всей операции
            var editDate = (DateTime)ParseDate(operationTime);         // время операции — одно на все объекты

            // Названия валют — ОДИН запрос на все вкладки (соединение с базой дорогое).
            var currencyNames = _repo.GetCurrencyObjectNames();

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
                    _dialog.ShowMessage(workErr);
                    return false;
                }

                var numErr = ObjectNumericRule.Validate(Val(FQty), Val(FMass), Val(FSum), $"(вкладка {i + 1})");
                if (numErr is not null)
                {
                    foreach (var fn in new[] { FQty, FMass, FSum })
                    {
                        var nf = Fld(fn);
                        if (nf is not null) nf.Invalid = true;
                    }

                    _dialog.ShowMessage(numErr);
                    return false;
                }

                // Валюта — только номинал. Блокировка полей по типу (ApplyNumericTypeForExisting)
                // это уже обеспечивает, но она живёт в форме и срабатывает по событию названия;
                // здесь — та же проверка при сохранении, на случай ввода в обход события.
                var curErr = ObjectNumericRule.ValidateCurrencyName(
                    currencyNames, name,
                    isMoney: ObjectNumericRule.SetField(Val(FQty), Val(FMass), Val(FSum)) == 2,
                    $"(вкладка {i + 1})");
                if (curErr is not null)
                {
                    var nf = Fld(Table.UniqueColumn);
                    if (nf is not null) nf.Invalid = true;
                    _dialog.ShowMessage(curErr);
                    return false;
                }

                // Существующий объект НЕЛЬЗЯ сохранять с ИНЫМИ свойствами: правка свойств —
                // только из «Справочника объектов». Обычно значения восстанавливаются ещё при
                // вводе названия (AdjustCharacteristics), но если это не сработало (например,
                // название сменили в обход события) — ловим здесь и запрещаем сохранение.
                var stored = LookupObjectCharacteristics(name);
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
                                + "Это действие доступно лишь из «Справочника объектов».");
                            return false;
                        }
                    }
                }

                var objectRefId = ResolveObjectRef(fields, source, name, Val);

                // Незаполненное количество у весового/денежного объекта хранится как 0
                // (правило «в»: «в базе пусть тоже значится 0»).
                data.Add(new ObjectAddData(
                    objectRefId,
                    editDate,
                    ParseInteger(Val(FQty)) ?? 0L,
                    ParseNumber(Val(FMass)),
                    ParseNumber(Val(FSum)),
                    // РАБОЧЕЕ ВРЕМЯ — ДОЛЯ ОТ ВПИСАННОГО В ОПЕРАЦИИ, а не то, что стои́т в поле
                    // объекта: поле заперто и служит показом этой самой доли. Считаем здесь,
                    // а не доверяем показанному: запись не должна зависеть от того, успела ли
                    // форма пересчитать ячейку. Ноль пишется нулём — как и «не задано».
                    workShares[i],
                    // Свойства названия, выбранные пользователем (решение пользователя, 11.09.2026).
                    Traits: ObjectTraitFields.Of(fields)?.Values ?? default));
            }

            _repo.AddObjectsWithMerge(subjectId, comment.Trim().Length == 0 ? null : comment.Trim(),
                operationDate, data, phaseValues, operationValues);

            // Автонаполнение словарей: введённые значения полей операции/фазы добавляем в их
            // словари (если словарь заведён). У полей без словаря значения и так видны из операций.
            AbsorbToDictionaries(operationValues, _operationFields);
            AbsorbToDictionaries(phaseValues, _phaseFields);

            ReloadTableSorted(); // обновить справочник (если создавали новые объекты) + сортировка
            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось добавить объекты.\n{ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Автонаполнение словарей: для каждого сохранённого значения поля добавить его в словарь
    /// этого поля (по имени поля из его определения). Метод репозитория сам пропускает поля без
    /// словаря и уже имеющиеся значения.
    /// </summary>
    private void AbsorbToDictionaries(
        IReadOnlyList<PhaseValueData> values, IReadOnlyList<PhaseFieldInfo> defs)
    {
        foreach (var v in values)
        {
            var name = defs.FirstOrDefault(d => d.Id == v.FieldId)?.Name;
            if (!string.IsNullOrWhiteSpace(name))
            {
                _repo.AbsorbIntoFieldDictionary(name, v.Value);
            }
        }
    }

    /// <summary>
    /// Определить объект справочника по названию: есть такой — используем его (при
    /// правке свойства выбранного объекта спрашиваем разрешение обновить справочник);
    /// нет — создаём новый с введёнными свойствами. Возвращает ID объекта справочника.
    /// </summary>
    private object ResolveObjectRef(IReadOnlyList<FieldEntry> fields, System.Data.DataRowView? source,
        string name, Func<string, string> val)
        => Catalog.Resolve(source, name, val);

    /// <summary>
    /// Найти или создать объект справочника — ОБЩИЙ приём (см. ObjectCatalog). Вынесен из
    /// этого окна, чтобы им могли пользоваться и прочие операции: там новый объект в
    /// справочник не попадал вовсе.
    /// </summary>
    public ObjectCatalog Catalog => _catalog ??= new ObjectCatalog(
        _repo, _dialog, CatalogObjects, Table.UniqueColumn, () => Table.ValueColumns(forOperations: true));

    private ObjectCatalog? _catalog;


    private static object ParseDate(string s)
    {
        if (DateTime.TryParseExact(s, DateFormat, CultureInfo.CurrentCulture, DateTimeStyles.None, out var exact))
        {
            return exact;
        }

        return DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.None, out var dt) ? dt : AppClock.Now;
    }

    private static object? ParseNumber(string s)
    {
        if (string.IsNullOrWhiteSpace(s))
        {
            return null;
        }

        s = s.Replace(',', '.');
        return double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    private static object? ParseInteger(string s)
    {
        if (string.IsNullOrWhiteSpace(s))
        {
            return null;
        }

        return long.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

}
