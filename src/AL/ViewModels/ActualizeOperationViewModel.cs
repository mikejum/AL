using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// Встроенное окно «Актуализировать объект». Два ярлыка — «По расходу» (будущий объект,
/// исходные данные, только просмотр) и «По приходу» (новый объект, правимые данные).
/// У каждого ярлыка своя нижняя таблица: время операции, комментарий, свойства
/// фазы и операции. По «ОК» будущий объект выбывает, а вместо него добавляется текущий
/// с данными ярлыка «По приходу».
/// </summary>
public sealed partial class ActualizeOperationViewModel : ObservableObject, IWorkTimeAware
{
    /// <summary>Формат отображения даты-времени (как в окне добавления).</summary>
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
    private readonly IAppState _appState;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    private readonly IReadOnlyList<int> _objectIds;

    private ActualizeSideViewModel _planSide = null!;
    private ActualizeSideViewModel _incomeSide = null!;

    /// <summary>
    /// Один актуализируемый объект: его исходные данные, правимая часть и оба набора
    /// полей. Окно актуализирует несколько объектов одной операцией, поэтому наборы
    /// хранятся по объектам, а навигация подставляет нужный в стороны окна.
    ///
    /// <c>Part</c> — актуализируемая часть планового объекта. Числа ярлыка «Было»
    /// правятся через неё, поэтому работают те же правила, что и в остальных операциях:
    /// часть не больше целого, пропорциональный пересчёт при первой правке, нулевые
    /// ячейки заблокированы. Не тронули числа — объект актуализируется целиком.
    /// </summary>
    private sealed record Item(
        ActualizationSource Src,
        MergePartRowViewModel Part,
        List<FieldEntry> PlanFields,
        List<FieldEntry> PlanBottom,
        List<FieldEntry> FactFields,
        FieldEntry? FactQty,
        FieldEntry? FactMass,
        FieldEntry? FactSum);

    private readonly List<Item> _items = new();
    private int _currentIndex;

    public ActualizeOperationViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, IReadOnlyList<int> objectIds)
    {
        _repo = repo;
        _appState = appState;
        _dialog = dialog;
        _shell = shell;
        _objectIds = objectIds;

        // РЕЖИМ — ПОСЛЕДНИЙ, С КОТОРОГО ВЫШЛИ (тест пользователя № 33, 15.09.2026).
        _isFormMode = AL.Services.UserSettings.Current.GetFormMode(ViewModeKey, fallback: true);
    }

    private const string ViewModeKey = "op:actualize";

    /// <summary>Один объект — частный случай.</summary>
    public ActualizeOperationViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, object objectId)
        : this(repo, appState, dialog, shell, new[] { Convert.ToInt32(objectId) })
    {
    }

    /// <summary>Хост встроенных окон (для закрытия по «ОК»/«Отмене»).</summary>
    public IShellHost Shell => _shell;

    /// <summary>
    /// Заголовок окна. Считается по загруженным объектам, а не по выбранным: часть
    /// могла не найтись, да и выбранный объект мог смениться на своих потомков.
    /// </summary>
    public string HeaderText => "2. Актуализировать плановый приход";

    /// <summary>Положение в списке объектов для панели навигации: «2 / 5».</summary>
    public string RowPosition => _items.Count == 0 ? "0 / 0" : $"{_currentIndex + 1} / {_items.Count}";

    /// <summary>Показывать ли навигацию: при одном объекте она не нужна.</summary>
    public bool HasManyObjects => _items.Count > 1;

    /// <summary>
    /// ПРИТУХАНИЕ КНОПОК НАВИГАЦИИ: на первом объекте недоступны «первый»/«предыдущий», на
    /// последнем — «следующий»/«последний». Правило Системы общее для всех окон (образец —
    /// ReportViewModelBase): кнопка, которой сейчас нечего делать, притухает, а не отвечает
    /// молчанием на нажатие.
    /// </summary>
    private bool CanGoBack() => _items.Count > 0 && _currentIndex > 0;

    private bool CanGoForward() => _items.Count > 0 && _currentIndex < _items.Count - 1;

    /// <summary>Пересчитать доступность кнопок навигации (после перехода и смены набора).</summary>
    private void NotifyNavCommands()
    {
        FirstRowCommand.NotifyCanExecuteChanged();
        PrevRowCommand.NotifyCanExecuteChanged();
        NextRowCommand.NotifyCanExecuteChanged();
        LastRowCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))] private void FirstRow() => MoveCurrent(0);
    [RelayCommand(CanExecute = nameof(CanGoBack))] private void PrevRow() => MoveCurrent(_currentIndex - 1);
    [RelayCommand(CanExecute = nameof(CanGoForward))] private void NextRow() => MoveCurrent(_currentIndex + 1);
    [RelayCommand(CanExecute = nameof(CanGoForward))] private void LastRow() => MoveCurrent(_items.Count - 1);

    /// <summary>
    /// Выбросить текущий объект из актуализации — корзина в панели навигации, та же, что в
    /// «Изменить» и «Добавить». На последнем объекте притухает: выбросить его значило бы
    /// остаться без операции, а для отказа есть «Назад».
    /// </summary>
    public bool CanDropRow => _items.Count > 1;

    [RelayCommand]
    private void DropRow()
    {
        if (!CanDropRow || _currentIndex < 0 || _currentIndex >= _items.Count)
        {
            return;
        }

        var i = _currentIndex;
        _items.RemoveAt(i);
        SyncTableRows();

        MoveCurrent(Math.Min(i, _items.Count - 1));
        OnPropertyChanged(nameof(HasManyObjects));
    }


    /// <summary>
    /// ВИД ОБЕИХ СТОРОН: «Форма» или «Таблица» — общий переключатель окна, как в прочих окнах
    /// операций. Ярлыки показывают ОДНУ операцию, поэтому вид у них общий: переключать порознь
    /// значило бы смотреть на одно и то же двумя разными способами.
    /// </summary>
    [ObservableProperty]
    private bool _isFormMode = true;

    partial void OnIsFormModeChanged(bool value)
    {
        foreach (var side in Sides)
        {
            side.IsFormMode = value;
        }

        AL.Services.UserSettings.Current.SetFormMode(ViewModeKey, value);
        AL.Services.UserSettings.Current.Save();
        ViewModeChanged?.Invoke();
    }

    /// <summary>
    /// «Вид сменился — поставьте курсор в правку» — окну. Прежде после переключения курсора не
    /// было нигде: показанная таблица стояла мёртвой, и правку приходилось открывать щелчком
    /// (замечено пользователем). Модель о разметке не знает, курсор ставит окно общим
    /// механизмом (EditFlow.FocusFirstValue).
    /// </summary>
    public event Action? ViewModeChanged;

    /// <summary>
    /// Пересобрать строки таблицы: по строке на объект операции. Зовётся после загрузки и
    /// всякий раз, когда набор объектов меняется (выбросили корзиной), — строк должно быть
    /// ровно столько же, сколько объектов листает навигация.
    /// </summary>
    private void SyncTableRows()
    {
        if (_planSide is not null)
        {
            _planSide.Rows = AL.Views.FieldTable.Rows(_items.Select(i => (IReadOnlyList<FieldEntry>)i.PlanFields));
        }

        if (_incomeSide is not null)
        {
            _incomeSide.Rows = AL.Views.FieldTable.Rows(_items.Select(i => (IReadOnlyList<FieldEntry>)i.FactFields));
        }
    }


    /// <summary>
    /// ТЕКУЩИЙ ОБЪЕКТ ОДИН НА ОКНО. В виде «Таблица» его отмечает выделенная строка, в виде
    /// «Форма» — то, что показано; листание двигает его же. Свойство и связывает эти три
    /// способа: выбрали строку — сместился счётчик и сменилась форма, и наоборот.
    /// </summary>
    public int CurrentIndex
    {
        get => _currentIndex;
        set
        {
            if (value >= 0 && value != _currentIndex)
            {
                MoveCurrent(value);
            }
        }
    }

    /// <summary>Показать в обеих сторонах поля объекта с указанным номером.</summary>
    private void MoveCurrent(int index)
    {
        if (_items.Count == 0)
        {
            return;
        }

        _currentIndex = Math.Clamp(index, 0, _items.Count - 1);
        var item = _items[_currentIndex];

        // «Было» — данные объекта и операции, которой он был запланирован (свои у каждого).
        _planSide.ObjectFields = item.PlanFields;
        _planSide.BottomFields = item.PlanBottom;

        // «Стало» — поля объекта свои, а нижняя таблица общая на всю операцию.
        _incomeSide.ObjectFields = item.FactFields;

        OnPropertyChanged(nameof(RowPosition));
        OnPropertyChanged(nameof(CanDropRow));
        OnPropertyChanged(nameof(CurrentIndex));
        NotifyNavCommands();
    }

    /// <summary>Ярлыки: «По плану» (как планировалось, просмотр) и «По факту» (правка).</summary>
    [ObservableProperty]
    private ActualizeSideViewModel[] _sides = Array.Empty<ActualizeSideViewModel>();

    [ObservableProperty]
    private ActualizeSideViewModel? _activeSide;

    /// <summary>
    /// Загрузить исходные данные будущего объекта и построить обе стороны.
    /// Возвращает false, если объект не найден (окно открывать не нужно).
    /// </summary>
    public bool Load()
    {
        var sources = new List<ActualizationSource>();
        try
        {
            foreach (var id in _objectIds)
            {
                var src = _repo.GetActualizationSource(id);
                if (src is not null)
                {
                    sources.Add(src);
                }
            }
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Ошибка при считывании информации.\n{ex.Message}");
            return false;
        }

        if (sources.Count == 0)
        {
            _dialog.ShowMessage(_objectIds.Count > 1 ? "Объекты не найдены." : "Объект не найден.");
            return false;
        }

        _items.Clear();
        foreach (var src in sources)
        {
            // Обе стороны — это «приход» (поступление): планировавшийся и фактический.
            // «Пл» (значок, как во всех окнах Системы): сторона «Было» — плановый объект
            // (актуализируемый всегда плановый), и код считает ОБЩЕЕ правило — оно же
            // различает обязательство и обычный план, в срок и просроченный. Прежде окно
            // считало код само (1/2), и обычный план получал здесь значок обязательства, а в
            // соседних окнах — свой (3/4). Сторона «Стало» — после актуализации фактический,
            // значок пустой (0).
            var planStatus = ComplectRow.PlannedCode(planned: true, src.Obligation, src.EditDate);

            Item item = null!;
            var part = new MergePartRowViewModel(
                src.ObjectId, src.Name, src.Quantity, src.Mass, src.Sum,
                onChanged: () => SyncFactNumbers(item),
                onInvalid: (field, revert, message) => ShowInvalid(item, field, revert, message), currencyNames: CurrencyNames);

            // Составной плановый объект при изъятии части не режется (решение пользователя,
            // 11.09.2026): часть — только по количеству, иначе это авто-разрезание, теряющее структуру.
            part.SetFlags(src.Composite, src.Complex);
            part.ForbidCutIfComposite();

            var factFields = BuildObjectFields(src, 0, null);

            var planFields = BuildObjectFields(src, planStatus, part);

            item = new Item(
                src,
                part,
                planFields,
                BuildBottomFields(src, isIncome: false),
                factFields,
                factFields.FirstOrDefault(f => f.Name == "Количество"),
                factFields.FirstOrDefault(f => f.Name == "Масса"),
                factFields.FirstOrDefault(f => f.Name == "Номинал"));

            _items.Add(item);
        }

        var first = _items[0];

        _planSide = new ActualizeSideViewModel(
            "Было", isEditable: false, first.PlanFields, first.PlanBottom)
        {
            ObjectEditable = true, // числа правятся: можно актуализировать часть объекта
            BeforeSide = true      // и обводка у них янтарная: это изъятие части
        };

        // Нижняя таблица стороны «Стало» одна на всю операцию: время, комментарий и
        // свойства пишутся к операции, а не к каждому объекту.
        _incomeSide = new ActualizeSideViewModel(
            "Станет", isEditable: true, first.FactFields, BuildBottomFields(first.Src, isIncome: true));

        Sides = new[] { _planSide, _incomeSide };

        // Стороны заводятся здесь — и получают запомненный вид окна.
        foreach (var side in Sides)
        {
            side.IsFormMode = IsFormMode;
        }
        ActiveSide = _incomeSide; // сразу показываем редактируемую сторону («По факту»)

        _currentIndex = 0;
        SyncTableRows();
        NotifyNavCommands();
        OnPropertyChanged(nameof(HeaderText));
        OnPropertyChanged(nameof(RowPosition));
        OnPropertyChanged(nameof(HasManyObjects));
        return true;
    }

    /// <inheritdoc />
    public void RefreshWorkTime()
    {
        var show = AL.Services.UserSettings.Current.ShowWorkTime;

        foreach (var item in _items)
        {
            // «ПО ПЛАНУ» — вложенный труд планового объекта, «ПО ФАКТУ» — знак вопроса
            // (сколько его окажется, решает сама запись операции; см. BuildObjectFields).
            WorkRow.Toggle(item.PlanFields, show, AL.Data.WorkTimeRule.EditText(item.Src.WorkTime));
            WorkRow.Toggle(item.FactFields, show, AL.Data.WorkTimeRule.Unknown);
        }

        // ПОКАЗАННЫЕ СПИСКИ ПЕРЕПРИСВАИВАЕМ КОПИЯМИ: сами списки обычные, о добавленной
        // строке таблица не узнаёт, а вот смену списка целиком видит. Строки в копии те же
        // самые — набранное и связи полей сохраняются.
        if (_items.Count > 0 && _currentIndex >= 0 && _currentIndex < _items.Count)
        {
            var item = _items[_currentIndex];
            _planSide.ObjectFields = new List<FieldEntry>(item.PlanFields);
            _incomeSide.ObjectFields = new List<FieldEntry>(item.FactFields);
        }
    }

    /// <summary>
    /// Поля объекта (только просмотр): четыре значка («Тип», «Сч», «Вщ», «Пл») первыми, затем
    /// поля справочника и числа.
    /// <paramref name="plannedStatus"/> — код значка «Пл» по общему правилу
    /// (<see cref="ComplectRow.PlannedCode"/>): 0 — фактический, 1/2 — обязательство в
    /// срок/просроченное, 3/4 — плановый не обязательство в срок/просроченный.
    /// </summary>
    private static List<FieldEntry> BuildObjectFields(ActualizationSource src, int plannedStatus,
        MergePartRowViewModel? part)
    {
        // Порядок значков: Тип, Сч, Вщ, Пл — как в списках объектов. Все четыре —
        // только просмотр. Свойства справочника (Название, Сорт, Артикул…) тоже не правятся:
        // актуализация не переименовывает объект и не меняет его свойства. На стороне «Было»
        // правятся лишь ЧИСЛА (какую часть актуализировать), на «Стало» — нижняя таблица.
        var list = new List<FieldEntry>
        {
            // «Тип» (штучный/весовой/денежный) — первым, как столбец во всех списках объектов.
            // Прежде окно о типе молчало вовсе, хотя измеритель здесь и определяет, какое из
            // трёх чисел заполнено.
            new FieldEntry
            {
                Name = "Фт", IconKind = "ObjectType", IsReadOnly = true,
                IconValue = (src.Quantity ?? 0) != 0 ? 0 : ((src.Mass ?? 0d) != 0d ? 1 : ((src.Sum ?? 0m) != 0m ? 2 : 0))
            },
            new FieldEntry { Name = "Сч", IconKind = "Composite", IconValue = src.Composite, IsReadOnly = true },
            new FieldEntry { Name = "Вщ", IconKind = "Complex", IconValue = src.Complex, IsReadOnly = true },
            new FieldEntry { Name = "Пл", IconKind = "Future", IconValue = plannedStatus, IsReadOnly = true },
            // «Рз» — там же, где «Пл» (решение пользователя, 12.09.2026).
            new FieldEntry
            {
                Name = AL.Data.ObjectReserve.ShortName, IconKind = "Reserve",
                IconValue = src.Reserved, IsReadOnly = true
            },
        };

        // Резервирование выключено в «Параметрах системы» – строки «Рз» нет (17.09.2026).
        if (!CurrentObjectsViewModel.ReserveEnabled)
        {
            list.RemoveAll(f => f.IconKind == "Reserve");
        }

        // СЛУЖЕБНЫЕ ПОЛЯ СПРАВОЧНИКА В ОПЕРАЦИЯХ НЕ ПОКАЗЫВАЮТСЯ — ни «Цена», ни коэффициенты
        // перевода «К→М»/«М→К» (см. PriceCatalog: правило общее, и «Добавить» его соблюдает
        // через ObjectCatalogFields.PropertyColumns). Задают и правят их только в самом
        // справочнике объектов; операция ими не распоряжается, и место им не здесь.
        foreach (var kv in src.CatalogFields)
        {
            if (AL.Data.PriceCatalog.IsService(kv.Key))
            {
                continue;
            }

            list.Add(new FieldEntry { Name = kv.Key, Value = kv.Value, IsReadOnly = true });
        }

        if (part is not null)
        {
            // Те же поля, что и в «Было» остальных операций: с проверкой и пересчётом.
            list.Add(part.QtyField);
            list.Add(part.MassField);
            list.Add(part.SumField);
        }
        else
        {
            list.Add(new FieldEntry { Name = "Количество", Value = NumberText(src.Quantity), IsReadOnly = true });
            list.Add(new FieldEntry { Name = "Масса", Value = NumberText(src.Mass), IsReadOnly = true });
            list.Add(new FieldEntry { Name = "Номинал", Value = NumberText(src.Sum), IsReadOnly = true });
        }

        // РАБОЧЕЕ ВРЕМЯ — СПРАВОЧНО, при включённом показе.
        //
        // «ПО ПЛАНУ» (part задан) — сколько труда вложено в плановый объект: величина есть,
        // её и показываем. «ПО ФАКТУ» — ЗНАК ВОПРОСА: сколько труда окажется у фактического
        // объекта, решает сама операция при записи (актуализируют часть — труд делится), и к
        // мигу заполнения окна этого не знает никто. Пустая ячейка означала бы НОЛЬ — неправду.
        if (AL.Services.UserSettings.Current.ShowWorkTime)
        {
            list.Add(new FieldEntry
            {
                Name = AL.Data.WorkTimeRule.Column,
                Value = part is not null
                    ? AL.Data.WorkTimeRule.EditText(src.WorkTime)
                    : AL.Data.WorkTimeRule.Unknown,
                IsReadOnly = true
            });
        }

        return list;
    }

    /// <summary>
    /// Нижняя таблица стороны: «Время операции», «Комментарий», свойства фазы
    /// (по приходу) и операции. По расходу — исходные значения (время операции = плановое),
    /// по приходу — те же значения для правки (время операции = «сейчас», фактический приход).
    /// </summary>
    private List<FieldEntry> BuildBottomFields(ActualizationSource src, bool isIncome)
    {
        var list = new List<FieldEntry>();

        var nowStr = AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture);
        // По приходу — «сейчас» (можно изменить, напр. вчерашней датой); по расходу —
        // исходные даты будущего объекта (регистрация создания и плановое время операции).
        var regTime = isIncome ? nowStr : src.RegistrationDate.ToString(DateFormat, CultureInfo.CurrentCulture);
        var opTime = isIncome ? nowStr : src.EditDate.ToString(DateFormat, CultureInfo.CurrentCulture);

        // Порядок: сначала даты, затем комментарий и прочие свойства операции,
        // и только потом свойства фазы.
        // Момент регистрации по ПРИХОДУ идёт по часам (запись делается сейчас), по РАСХОДУ
        // это историческая дата планового объекта — её трогать нельзя.
        var regField = new FieldEntry { Name = FRegTime, Value = regTime , IsReadOnly = true };
        list.Add(isIncome ? RegistrationClock.Track(regField) : regField);
        list.Add(new FieldEntry { Name = FOpTime, IsDate = true, Value = opTime });
        // На стороне «Было» — комментарий операции, которой объект был запланирован
        // (справочно). На стороне «Стало» чужой текст вроде «[Объект добавлен]» не годится:
        // берём УМОЛЧАНИЕ актуализации («Настройка → Умолчания», 10 · Комментарий), а если
        // умолчание не задано — тот же встроенный текст, что пишет быстрая актуализация из
        // окна объектов. Поле редактируемо: стёр — уйдёт пустой комментарий.
        list.Add(new FieldEntry
        {
            Name = FComment,
            Value = isIncome
                ? OperationDefaults.ForComment(10)
                : src.Comment
        });

        foreach (var of in _repo.GetOperationFields())
        {
            // Значение планового объекта — это ввод пользователя, оно старше умолчания;
            // умолчание подставляем лишь туда, где план ничего не оставил (и только на
            // стороне «Стало»: «Было» — история, её умолчаниями не дополняют).
            var val = src.OperationValues.TryGetValue(of.Id, out var v) ? v : string.Empty;
            if (isIncome && string.IsNullOrWhiteSpace(val))
            {
                val = OperationDefaults.For(10, of.Name);
            }

            list.Add(new FieldEntry { Name = of.Name, Value = val, SourceFieldId = of.Id, FieldGroup = "operation", Suggestions = _repo.GetFieldSuggestions(of.Name, null) });
        }

        foreach (var pf in _repo.GetPhaseFields(isExpense: false))
        {
            var val = src.PhaseValues.TryGetValue(pf.Id, out var v) ? v : string.Empty;
            if (isIncome && string.IsNullOrWhiteSpace(val))
            {
                val = OperationDefaults.For(10, pf.Name);
            }

            // Актуализация читает поля ПРИХОДА (см. вызов выше) — так и подписываем.
            list.Add(new FieldEntry
            {
                Name = AL.Data.PhaseFieldRule.Named(pf.Name, false),
                Value = val,
                SourceFieldId = pf.Id,
                FieldGroup = "phase"
            });
        }

        return list;
    }

    // ==================== ОШИБКА → КУРСОР НА ОШИБОЧНОЕ ЗНАЧЕНИЕ ====================
    //
    // ОБЩЕЕ ПРАВИЛО (решение пользователя, см. FieldFocus): после сообщения курсор встаёт на
    // неладное значение. Ярлыки здесь строятся по списку сторон, и содержимое невыбранной
    // стороны в дереве окна не живёт вовсе — поэтому модель прежде сама ставит нужную сторону
    // (ActiveSide) и нужный объект (MoveCurrent), а поле называет окну.

    /// <summary>Показать сообщение и попросить курсор в неладное поле. Всегда false — для «return Fail(…)».</summary>
    private bool Fail(string message, FieldEntry? field) => FieldFocus.Fail(_dialog, message, field);

    /// <summary>Поле нижней таблицы стороны «Станет» по имени (null — нет такого).</summary>
    private FieldEntry? BottomField(string name) => _incomeSide.BottomFields
        .FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Первое правимое число части (актуализируемая часть объекта на стороне «Было»).</summary>
    private static FieldEntry? NumberField(MergePartRowViewModel part)
        => new[] { part.QtyField, part.MassField, part.SumField }.FirstOrDefault(f => !f.IsReadOnly);

    /// <summary>
    /// Проверить введённое и выполнить актуализацию по данным ярлыка «По приходу».
    /// Возвращает true при успехе (окно можно закрыть).
    /// </summary>
    public bool TryCommit()
    {
        string Get(string n) => BottomField(n)?.Value ?? string.Empty;

        var now = AppClock.Now;
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));

        var regStr = Get(FRegTime);
        var opStr = Get(FOpTime);
        var comment = Get(FComment).Trim();

        if (!TryParseDate(regStr, out var regDate))
        {
            ActiveSide = _incomeSide;
            return Fail("Ошибочный формат «Момента регистрации»: ожидается ДД-ММ-ГГГГ ЧЧ:ММ.", BottomField(FRegTime));
        }

        if (regDate > now)
        {
            ActiveSide = _incomeSide;
            return Fail("Момент регистрации не может быть позже текущего момента.", BottomField(FRegTime));
        }

        // ГРАНИЦА ПРОВЕРЯЕТСЯ ПО КАЖДОМУ ОБЪЕКТУ. Актуализировать объект раньше, чем он был
        // зарегистрирован как будущий, нельзя, а моментов у операции один на всех — значит,
        // подходит он только тогда, когда не раньше НИ ОДНОЙ из регистраций. Объектов может
        // быть несколько, и сказать «раньше регистрации планового объекта» без имени — значит
        // не сказать ничего: показываем тот объект, из-за которого отказ (сравнение с точностью
        // до минуты — поля даты-времени в минутах).
        for (var i = 0; i < _items.Count; i++)
        {
            var src = _items[i].Src;
            var lower = src.RegistrationDate.AddTicks(-(src.RegistrationDate.Ticks % TimeSpan.TicksPerMinute));
            if (regDate >= lower)
            {
                continue;
            }

            MoveCurrent(i); // показать объект, из-за которого отказ
            ActiveSide = _incomeSide;
            var when = src.RegistrationDate.ToString(DateFormat, CultureInfo.CurrentCulture);
            return Fail(_items.Count > 1
                ? $"Момент регистрации не может быть раньше момента регистрации планового объекта "
                    + $"«{src.Name}» ({when}) – объект {i + 1} из {_items.Count}. "
                    + "Либо сдвиньте момент, либо выбросьте этот объект из операции."
                : $"Момент регистрации не может быть раньше момента регистрации планового объекта ({when}).",
                BottomField(FRegTime));
        }

        if (!TryParseDate(opStr, out var opTime))
        {
            ActiveSide = _incomeSide;
            return Fail("Ошибочный формат «Момента операции»: ожидается ДД-ММ-ГГГГ ЧЧ:ММ.", BottomField(FOpTime));
        }

        // Время операции нового объекта (фактический приход) не может быть больше
        // текущего времени: приход в будущем — это план, а не факт.
        if (opTime > now)
        {
            ActiveSide = _incomeSide;
            return Fail("Момент операции нового объекта не может быть позже текущего момента.", BottomField(FOpTime));
        }

        var phaseValues = _incomeSide.BottomFields
            .Where(f => f.FieldGroup == "phase" && f.SourceFieldId is int && !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value.Trim()))
            .ToList();

        var operationValues = _incomeSide.BottomFields
            .Where(f => f.FieldGroup == "operation" && f.SourceFieldId is int && !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value.Trim()))
            .ToList();

        // Если числа в «Было» не трогали — объект актуализируется целиком; иначе
        // репозиторий сначала отделит указанную часть, а остаток оставит плановым.
        var parts = new List<MergePartInput>();
        for (var i = 0; i < _items.Count; i++)
        {
            var part = _items[i].Part;
            if (!part.IsWhole && !part.HasAnyPositive)
            {
                MoveCurrent(i); // показать объект, из-за которого отказ
                ActiveSide = _planSide; // числа части правятся на «Было»
                return Fail(_items.Count > 1
                    ? $"Укажите, какую часть объекта актуализировать (объект {i + 1} из {_items.Count})."
                    : "Укажите, какую часть объекта актуализировать.",
                    NumberField(part));
            }

            parts.Add(new MergePartInput(part.ObjectId, part.IsWhole,
                part.TakenQty, part.TakenMass, part.TakenSum, NewName: null));
        }

        try
        {
            // Инициатор нужен, чтобы отличить свою операцию от записи в чужой учёт:
            // актуализируемый объект мог уйти к другому субъекту.
            var result = _repo.ActualizeObjectsEdited(parts, regDate, opTime,
                comment.Length == 0 ? null : comment, phaseValues, operationValues,
                _appState.CurrentSubjectId ?? 0);

            if (result.PairMissing)
            {
                _dialog.ShowMessage(
                    "Парный плановый объект контрагента не найден – создан только "
                        + "ваш фактический объект. Возможно, контрагент удалил обязательство.");
            }

            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось актуализировать объекты.\n{ex.Message}");
            return false;
        }
    }

    /// <summary>Перенести взятые значения в ярлык «Стало»: актуализируется именно эта часть.</summary>
    private static void SyncFactNumbers(Item item)
    {
        if (item is null)
        {
            return;
        }

        if (item.FactQty is not null) item.FactQty.Value = item.Part.QtyField.Value;
        if (item.FactMass is not null) item.FactMass.Value = item.Part.MassField.Value;
        if (item.FactSum is not null) item.FactSum.Value = item.Part.SumField.Value;
    }

    /// <summary>
    /// Откат неверного ввода и сообщение — на очереди диспетчера, чтобы не менять
    /// источник во время фиксации правки ячейки (окно при показе сообщения пересоздаётся).
    /// После сообщения — курсор обратно в правившееся число (общее правило, см. FieldFocus):
    /// прежде оно откатывалось, а курсор пропадал.
    /// </summary>
    private void ShowInvalid(Item item, FieldEntry field, Action revert, string message)
    {
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            revert();
            SyncFactNumbers(item);
            _dialog.ShowMessage(message);
            FieldFocus.Request(field);
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private static string NumberText(object? v)
    {
        if (v is null)
        {
            return string.Empty;
        }

        return v switch
        {
            double d => d == 0 ? string.Empty : d.ToString(CultureInfo.CurrentCulture),
            decimal m => m == 0 ? string.Empty : m.ToString(CultureInfo.CurrentCulture),
            int i => i == 0 ? string.Empty : i.ToString(CultureInfo.CurrentCulture),
            _ => v.ToString() ?? string.Empty
        };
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
