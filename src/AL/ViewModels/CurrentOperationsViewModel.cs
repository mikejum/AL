using System.Data;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// Отчёт «Текущие операции»: «Операции» (Дата регистрации, Тип, Комментарий).
/// Отбор: Дата регистрации ≤ заданной даты-времени И операция связана хотя бы с
/// одним объектом текущего субъекта (через Фаза → Записи → Объекты).
/// </summary>
public partial class CurrentOperationsViewModel : ReportViewModelBase
{
    public const string UndoStatusColumn = "Отмена";
    public bool IsCommentHidden => Repo.IsFieldHidden("Поля операции", "Комментарий");

    public bool SelectedOperationHasUndoMark => SelectedRow is { } row && HasUndoMark(row);

    internal static bool HasUndoMark(DataRowView row)
        => row.Row.Table.Columns.Contains(UndoStatusColumn) && row[UndoStatusColumn] is true;
    private const string TblOperations = "Операции";
    private const string TblBlocks = "Операционные блоки";
    private const string TblPhase = "Фаза";
    private const string TblRecords = "Группы";
    private const string TblObjects = "Объекты";
    private const string CatalogSubjects = "Справочник субъектов";

    private readonly IShellHost _shell;

    public CurrentOperationsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
        : base(repo, appState, dialog)
    {
        _shell = shell;
    }

    /// <summary>
    /// ВНУТРЕННЕЕ ИМЯ ПУНКТА — НЕ ТРОГАТЬ. По нему хранятся ширины столбцов
    /// (<c>GridStatePersistence</c>), и оно же обязано отличаться от «Операции»: так называется
    /// ЗАГОЛОВОК РАЗДЕЛА, а разметка главного окна по этому имени прячет значок помощи
    /// (у разделов-заглушек справки нет). Видимые подписи переопределены ниже.
    /// </summary>
    public override string Title => "Все операции";

    /// <summary>
    /// Подпись в левом меню (решение пользователя: «Все операции» → «Операции»).
    ///
    /// ЧЕРЕЗ <see cref="NavItemViewModel.MenuTitleOverride"/>, А НЕ ВМЕСТО НЕГО: подпункты
    /// «Отчётов» нумеруются автоматически (`MenuTitleOverride = "N. " + MenuTitle`), и
    /// подпись, возвращённая в обход этого поля, съедала бы номер — пункт выходил просто
    /// «Операции» вместо «4. Операции».
    /// </summary>
    public override string MenuTitle => MenuTitleOverride ?? "Операции";

    /// <summary>Заголовок правой панели — тот же, что в меню.</summary>
    public override string HeaderText => "Операции";

    /// <summary>Помощь: сам экран «Текущие операции» → своя глава; подклассы («Исправить»/«Отменить») —
    /// первые окна операций (выбор операции), у них общая глава «Окно выбора в Операциях».</summary>
    public override string HelpTopic => GetType() == typeof(CurrentOperationsViewModel)
        ? "Текущие операции"
        : "Окно выбора в Операциях";

    /// <summary>Показывать кнопку «Детализация» (на экране выбора операции она не нужна).</summary>
    public virtual bool ShowBreakdownButton => true;

    /// <summary>Показывать кнопку действия («Исправить») и справочную надпись экрана.</summary>
    public virtual bool ShowActionButton => false;

    /// <summary>Подпись кнопки действия.</summary>
    public virtual string ActionText => string.Empty;

    /// <summary>Окно живёт в «3. Выбрать операцию» (07.10.2026): вместо своей кнопки – кнопка со списком действий.</summary>
    public bool IsHosted => Host is not null;

    public bool ShowOwnActionButton => ShowActionButton && !IsHosted;

    /// <summary>
    /// Своя кнопка «Детализация»: в окне выбора у списка без действия («3. Выбрать операцию → Детализация», 09.10.2026) её делает
    /// кнопка со списком – своя не нужна.
    /// </summary>
    public bool ShowOwnBreakdownButton => ShowBreakdownButton && !(IsHosted && !ShowActionButton);

    /// <summary>Действие над выбранной операцией. true — экран нужно перечитать.</summary>
    public virtual bool RunAction() => false;

    // ==================== Перетаскивание операции на пункт меню ====================

    /// <summary>
    /// Годится ли экран как приёмник перетаскивания. Принимают все три экрана операций:
    /// «Исправить» и «Отменить» — свои действия, а «Текущие операции» — детализацию.
    /// Так к детализации есть быстрый путь, хотя пункта меню у неё нет.
    /// </summary>
    public virtual bool AcceptsDroppedOperations => true;

    /// <summary>
    /// Что делать с перетащенной операцией. По умолчанию — открыть ДЕТАЛИЗАЦИЮ: базовый
    /// экран «Текущие операции» ничего с операцией не делает, зато показывает её состав.
    /// «Исправить» и «Отменить» переопределяют на своё действие.
    /// </summary>
    public virtual bool RunDroppedAction()
    {
        var detail = BuildDetail();
        if (detail is null)
        {
            return false;
        }

        // Показывает сам экран: разметку окна детализации знает он, а не модель.
        BreakdownRequested?.Invoke(detail);
        return true;
    }

    /// <summary>Просьба показать детализацию — исполняет экран.</summary>
    public event Action<CorrectionDetailViewModel>? BreakdownRequested;

    /// <summary>
    /// Примет ли экран операцию с таким номером. Так «Исправить» отказывается от самой
    /// операции исправления (11): правка правки запутала бы цепочку «Актуальности».
    ///
    /// ДОЛЖНО СОГЛАСОВЫВАТЬСЯ с проверками внутри <see cref="RunAction"/>.
    /// </summary>
    public virtual bool Accepts(int operationNumber) => true;

    /// <summary>
    /// Операция, ждущая своего экрана: бросок случается раньше, чем экран построен.
    /// Экран, появившись, забирает её сам.
    /// </summary>
    public int? PendingOperation { get; set; }

    /// <summary>Просьба к экрану: выбрать эту операцию и выполнить своё действие.</summary>
    public event Action<int>? OperationRequested;

    /// <summary>Операция не нашлась в списке экрана — сообщение общее для всех путей.</summary>
    public void ShowOperationNotFound()
        => Dialog.ShowMessage("Операция не найдена.");

    /// <summary>
    /// Объект перетащили, операция-создатель в базе есть (её ID уже получен), но в
    /// списке она не показана. Это не ошибка базы: список — отфильтрованный срез, и
    /// операция могла выпасть из него по одной из причин ниже. Сообщение их перечисляет,
    /// чтобы пользователь понимал, почему курсор «не встал».
    /// </summary>
    public void ShowLocatedOperationHidden()
        => Dialog.ShowMessage(
            "Объект создан операцией, которой нет в текущем отборе списка. Это не "
                + "обязательно ошибка: операция может быть либо скрыта фильтром, либо оказаться "
                + "служебной (авто-операцией), при выключенном показе служебных записей "
                + "(Параметры системы).\nСбросьте фильтр (кнопка очистки) и включите "
                + "показ служебных записей. Возможно, операция появится в списке.");

    /// <summary>
    /// ВОЗВРАТ НА ЭКРАН, ОТКУДА ТАЩИЛИ. Заполняется оболочкой при броске объекта на пункт
    /// меню и нужен на случай отказа снимать отбор: бросок не удался — возвращаем
    /// пользователя туда, откуда он начал, а не оставляем в чужом списке.
    ///
    /// Действие, а не ссылка на экран: переход по меню — дело оболочки (там и подсветка
    /// пункта, и закрытие окон), и view-модель списка о нём знать не должна.
    /// </summary>
    public Action? ReturnToSource { get; set; }

    /// <summary>
    /// Вернуть пользователя туда, откуда он тащил объект, и забыть обратный путь (чтобы он
    /// не сработал во второй раз). Вызывается на КАЖДОМ исходе, где бросок не удался:
    /// операция не определилась, её так и не нашли, пользователь отказался снимать отбор.
    /// Обратный путь не запомнен (объект пришёл не перетаскиванием) — остаёмся на месте.
    /// </summary>
    public void ReturnAfterFailedDrop()
    {
        var back = ReturnToSource;
        ReturnToSource = null;
        back?.Invoke();
    }

    /// <summary>
    /// СПРОСИТЬ И СНЯТЬ ОТБОР, чтобы показать найденную операцию.
    ///
    /// Операция-создатель в БАЗЕ есть (её номер уже получен), а в списке её не видно —
    /// значит, дело в отборе самого списка. Прежде здесь просто сообщалось «не в текущем
    /// отборе» и пользователю предлагалось всё сбросить руками; теперь спрашиваем и делаем
    /// это сами. Снимаем отборы списка.
    /// true — отбор снят, список перечитан, можно искать заново.
    /// </summary>
    public bool AskClearFiltersToShow()
    {
        if (!Dialog.Confirm(
                "Для того, чтобы показать операцию, нужно очистить фильтры. Выполнить?"))
        {
            return false;
        }

        // Строку поиска — тоже: она такой же отбор, просто по тексту, и точно так же может
        // прятать искомую операцию.
        SearchText = string.Empty;

        ClearFilters(); // внутри — перечитывание списка одним проходом
        return true;
    }

    /// <summary>Передать экрану операцию, перетащенную на пункт меню.</summary>
    public void RequestOperation(int operationId)
    {
        DemandLoad();   // переход с целью – список нужен и при выборке по запросу
        PendingOperation = operationId;
        OperationRequested?.Invoke(operationId);
    }

    /// <summary>Встать на операцию по ключу (окно «Шаблоны» → «Детализация», 23.10.2026).</summary>
    public void LocateOperation(int operationId)
    {
        PendingLocate = operationId;
        DemandLoad();
        Activate();
        OperationLocateRequested?.Invoke(operationId);
    }

    protected override void AfterLoad()
    {
        base.AfterLoad();
        if (PendingLocate is int id && View is not null)
        {
            SelectedRow = View.Cast<DataRowView>().FirstOrDefault(r => Convert.ToInt32(r["ID"]) == id);
        }
    }

    /// <summary>Операция, на которую надо ВСТАТЬ (без действия) — ждёт построения экрана.</summary>
    public int? PendingLocate { get; set; }

    /// <summary>Просьба к экрану: просто встать на эту операцию (курсор), без действия.</summary>
    public event Action<int>? OperationLocateRequested;

    /// <summary>Найти операцию, которой создан объект, и встать на неё в списке.</summary>
    public bool LocateByObject(int objectId)
    {
        var opId = FindCreatingOperation(objectId);
        if (opId is null)
        {
            Dialog.ShowMessage("Не удалось определить операцию, которой создан объект.");
            ReturnAfterFailedDrop();
            return false;
        }

        LocateOperation(opId.Value);
        return true;
    }

    /// <summary>
    /// Операция-создатель объекта: та, в чьей ПРИХОДНОЙ фазе (Расход=False) объект состоит
    /// (через таблицу «Группы»). null — не нашлась.
    /// </summary>
    /// <remarks>
    /// Сам запрос живёт в репозитории (<see cref="IReferenceRepository.FindCreatingOperationOf"/>):
    /// его же спрашивают смотровые отчёты кнопкой «Показать операцию», и держать одинаковый SQL
    /// в нескольких моделях незачем.
    /// </remarks>
    private int? FindCreatingOperation(int objectId) => Repo.FindCreatingOperationOf(objectId);

    /// <summary>Хост встроенных окон (для показа «Расшифровки»).</summary>
    public IShellHost Shell => _shell;

    /// <summary>Блок выделенной операции — для подсветки операций того же блока (0 — нет).</summary>
    [ObservableProperty]
    private int _selectedBlock;

    private int? SelectedDocumentBlock
        => SelectedRow is { } row && row.Row.Table.Columns.Contains("Блок")
            && row["Блок"] is not (null or DBNull)
                ? Convert.ToInt32(row["Блок"])
                : null;

    /// <summary>Есть ли извещение у блока выбранной операции.</summary>
    public bool SelectedHasNotice
    {
        get
        {
            try
            {
                return SelectedDocumentBlock is int block && block > 0 && Repo.FindDealByBlock(block) is not null;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>
    /// К ДОКУМЕНТУ ВЫДЕЛЕННОЙ ОПЕРАЦИИ (решение пользователя): архив, открытый на документе
    /// сделки, по которому записан её блок.
    /// </summary>
    public void OpenDocument()
    {
        if (SelectedRow is null)
        {
            Dialog.ShowMessage("Выберите операцию.");
            return;
        }

        DealListViewModel.OpenBlock(Repo, AppState, Dialog, _shell, SelectedDocumentBlock);
    }

    /// <summary>
    /// ВЫДЕЛИТЬ БЛОК — переход из архива документов (см. DealListViewModel.OpenOperations):
    /// список перечитывается, строка первой операции блока становится текущей.
    /// </summary>
    public void FocusBlock(int block)
    {
        // НЕ Load, А ОТКРЫТИЕ СТРАНИЦЫ (найдено пользователем, 13.09.2026). До первого открытия
        // фильтр стоит на моменте запуска программы, и операции, записанные в этом сеансе, в
        // отбор не попадали: первый переход кончался «не попали в отбор». Activate ставит фильтр
        // так же, как при обычном входе на страницу (и перечитывает список).
        Activate();
        var rows = View?.Cast<DataRowView>().Where(r =>
            r.Row.Table.Columns.Contains("Блок") && r["Блок"] is not (null or DBNull) && Convert.ToInt32(r["Блок"]) == block)
            .ToList() ?? new List<DataRowView>();
        if (rows.Count == 0)
        {
            Dialog.ShowMessage("Операции этого блока не попали в отбор – проверьте фильтры страницы.");
            return;
        }

        // ПОЛЬЗОВАТЕЛЬСКАЯ ОПЕРАЦИЯ БЛОКА (решение пользователя, 13.09.2026): переход ведёт к той,
        // что запустил человек, а не к первой попавшейся служебной. Её не видно (скрыта отбором) —
        // первая видимая операция блока.
        var user = Repo.UserOperationOfBlock(block);
        SelectedRow = rows.FirstOrDefault(r => user is int id && Convert.ToInt32(r["ID"]) == id) ?? rows[0];
    }

    /// <summary>
    /// Единое окно детализации для ВЫБРАННОЙ операции (или null, если операция не выбрана).
    /// Само определяет вид: для операции исправления (Номер 16) — объекты исправленной операции
    /// и свойства «Было/Стало», для обычной — стандартную детализацию. Кнопки ◄ ► листают весь
    /// список, поэтому вид корректен на любой операции, к которой перешли. Данные грузятся сразу.
    /// </summary>
    public CorrectionDetailViewModel? BuildDetail()
    {
        var row = SelectedRow;
        if (row is null)
        {
            Dialog.ShowMessage("Выберите операцию.");
            return null;
        }

        if (!row.Row.Table.Columns.Contains("ID"))
        {
            return null;
        }

        var idVal = row["ID"];
        if (idVal is null or DBNull)
        {
            return null;
        }

        // Список операций текущего вида — по нему детализация ходит кнопками ◄ ►, не возвращаясь
        // в таблицу.
        var siblings = new List<int>();
        if (View is not null)
        {
            foreach (DataRowView r in View)
            {
                if (r.Row.Table.Columns.Contains("ID") && r["ID"] is not (null or DBNull))
                {
                    siblings.Add(Convert.ToInt32(r["ID"]));
                }
            }
        }

        var vm = new CorrectionDetailViewModel(Repo, AppState, Dialog, _shell,
            Convert.ToInt32(idVal), siblings);
        return vm.Load() ? vm : null;
    }

    private bool _suppressReload;

    /// <summary>Пользователь вручную менял фильтр (тогда он запоминается в пределах сеанса).</summary>
    private bool _filterUserChanged;

    /// <summary>Дата фильтра.</summary>
    [ObservableProperty]
    private DateTime? _filterDate = AppClock.Now;

    /// <summary>Время фильтра «ЧЧ:ММ».</summary>
    [ObservableProperty]
    private string _filterTime = AppClock.Now.ToString("HH:mm");

    partial void OnFilterDateChanged(DateTime? value)
    {
        OnPropertyChanged(nameof(DateFilterChanged));
        if (!_suppressReload)
        {
            _filterUserChanged = true;
            Load();
        }
    }

    partial void OnFilterTimeChanged(string value)
    {
        OnPropertyChanged(nameof(DateFilterChanged));
        if (!_suppressReload)
        {
            _filterUserChanged = true;
            Load();
        }
    }

    /// <summary>
    /// МОМЕНТ ПО УМОЛЧАНИЮ, ПОСТАВЛЕННЫЙ В ПОЛЕ (ошибка пользователя, 03.10.2026, тест 140): рамку сверяем с ним, а не
    /// с умолчанием на ЭТУ минуту. У окон с умолчанием «сейчас» оно уходит вперёд, и нетронутое поле через минуту
    /// при первой же перерисовке (возврат из второго окна) получало жёлтую рамку.
    /// </summary>
    private DateTime? _defaultShown;

    /// <summary>
    /// МОМЕНТ ОТБОРА СДВИНУТ ПРОТИВ УМОЛЧАНИЯ — поле берётся в жёлтую рамку, как значковые
    /// отборы с заданным критерием, и рядом появляется кнопка возврата. То же самое сделано в
    /// списках объектов (решение пользователя): список показан не на том моменте, на котором
    /// окно открывается, и это должно быть видно.
    /// </summary>
    public bool DateFilterChanged
    {
        get
        {
            var moment = _defaultShown ?? DefaultFilterMoment;
            return FilterDate?.Date != moment.Date
                   || !string.Equals((FilterTime ?? string.Empty).Trim(),
                       moment.ToString("HH:mm"), StringComparison.Ordinal);
        }
    }

    /// <summary>Вернуть момент отбора к умолчанию (у «Операций» это 01-01-3000 — «всё»).</summary>
    [RelayCommand]
    private void ResetDateToDefault() => ResetFilterMoment();

    /// <summary>
    /// Момент, на который встаёт фильтр при открытии экрана.
    ///
    /// У «Всех операций» это ДАЛЁКОЕ БУДУЩЕЕ (01-01-3000): экран для того и нужен, чтобы
    /// видеть всё, а отбор по моменту пользователь задаёт сам, когда он ему понадобился.
    /// Окна выбора операции («Исправить», «Отменить») переопределяют на «сейчас»: там
    /// выбирают из уже состоявшихся.
    /// </summary>
    protected virtual DateTime DefaultFilterMoment => AppClock.FarFuture;

    /// <summary>Вернуть фильтр к моменту по умолчанию и построить отчёт (при открытии, а также
    /// после записи операции — чтобы она сразу попала в список).</summary>
    public void ResetFilterMoment()
    {
        var moment = DefaultFilterMoment;
        _defaultShown = moment;
        _suppressReload = true;
        FilterDate = moment;
        FilterTime = moment.ToString("HH:mm");
        _suppressReload = false;
        _filterUserChanged = false;
        Load();
    }

    /// <summary>
    /// Открытие отчёта. При первом входе в сеансе — восстановить режим просмотра и
    /// выставить фильтр на «сейчас»; при повторных — перечитать данные, сохранив
    /// выбранную пользователем дату-время фильтра (запоминается в пределах сеанса).
    /// </summary>
    /// <summary>«Показать» (выборка по запросу): как при открытии окна – момент по умолчанию следует за «сейчас».</summary>
    public override void ShowOnDemand()
    {
        DemandLoad();
        Activate();
    }

    public void Activate()
    {
        if (FirstActivation())
        {
            RestoreFormMode();
            ResetFilterMoment();
        }
        else if (_filterUserChanged)
        {
            Load(); // пользователь задал свой фильтр — сохраняем его в пределах сеанса
        }
        else
        {
            // Фильтр по умолчанию отслеживает «сейчас», чтобы показывать вновь добавленные данные.
            ResetFilterMoment();
        }
    }

    // ==================== Отбор по номеру и типу ====================
    //
    // Пусто — не отбирать. Номер операции берётся из общего перечня, тип — значок:
    // 0 — сделана пользователем, 1 — программой, 2 — отмена.

    [ObservableProperty]
    private int? _filterNumber;

    [ObservableProperty]
    private int? _filterAction;

    partial void OnFilterActionChanged(int? value)
    {
        if (!_suppressReload) Load();
    }

    [ObservableProperty]
    private int? _filterKind;

    partial void OnFilterNumberChanged(int? value)
    {
        if (!_suppressReload)
        {
            Load();
        }
    }

    partial void OnFilterKindChanged(int? value)
    {
        if (!_suppressReload)
        {
            Load();
        }
    }

    /// <summary>
    /// Пункт выпадающего списка номеров. ЗАПИСЬ, а не кортеж: к полям кортежа привязка
    /// не работает — у него нет свойств, и список получался пустым.
    /// </summary>
    /// <summary>
    /// Пункт списка номеров. <c>Name</c> — название операции: показывается подсказкой,
    /// когда идёшь по списку, чтобы не держать соответствие номеров в голове.
    /// </summary>
    public sealed record OperationChoice(int? Number, string Text, string Name)
    {
        /// <summary>
        /// ПОДПИСЬ В РАСКРЫТОМ СПИСКЕ – ОДНОЙ СТРОКОЙ, КАК В ТЕКСТЕ (решение пользователя, 17.10.2026): «Все», «1. Добавить»…; пункт без
        /// номера («Не определено») – одним названием. Прежде номер и название стояли двумя столбцами, номер без точки.
        /// </summary>
        public string Caption => Number is null
            ? AL.Services.Lang.T("Все")
            : Text == "—" ? $"— {AL.Services.Lang.T(Name)}"
            : Text.Length > 0 && Text.All(char.IsDigit) ? $"{Text}. {AL.Services.Lang.T(Name)}" : AL.Services.Lang.T(Name);
    }

    /// <summary>Действия блоков; нулевой критерий обозначает неизвестный или пустой код.</summary>
    public IReadOnlyList<OperationChoice> ActionNumbers { get; } =
        new[] { new OperationChoice(null, string.Empty, "Без отбора") }
            .Concat(OperationAction.Current.Select(code => new OperationChoice(code,
                code.ToString(System.Globalization.CultureInfo.InvariantCulture), OperationAction.NameOf(code))))
            .Append(new OperationChoice(0, "—", OperationAction.Undefined)).ToList();

    /// <summary>Номера операций для выпадающего списка — с расшифровкой.</summary>
    // ГЛАГОЛАМИ И ПО ТЕКУЩЕМУ СОСТОЯНИЮ (решение пользователя, 12.10.2026): словарь общий с отчётной иерархией («№» операции,
    // AL.Data.OperationNumber). НА КНОПКЕ – ТОЛЬКО ЦИФРА, в раскрытом списке – номер и название (11.10.2026).
    // ⚠️ ПЕРЕДАЧА И ПОЛУЧЕНИЕ — ОДНА ОПЕРАЦИЯ, ДВА ИМЕНИ. В базе у обеих записан номер 11; какое из двух имён показать, решает
    // СТОРОНА смотрящего (см. ApplyDealSide). Поэтому отбор по 22 не может идти запросом — он доделывается после чтения
    // (FilterSideRows).
    public IReadOnlyList<OperationChoice> OperationNumbers { get; } =
        new[] { new OperationChoice(null, string.Empty, "Без отбора") }
            .Concat(AL.Data.OperationNumber.Current.Select(c =>
                new OperationChoice(c.Number, c.Number.ToString(System.Globalization.CultureInfo.InvariantCulture), c.Name)))
            .ToList();


    [ObservableProperty]
    private bool? _filterUndo;

    partial void OnFilterUndoChanged(bool? value)
    {
        if (!_suppressReload)
        {
            Load();
        }
    }

    public sealed record UndoChoice(bool? Value, string Text);

    public IReadOnlyList<UndoChoice> UndoChoices { get; } =
        new UndoChoice[]
        {
            new(null, "Все"),
            new(false, "Без отмены"),
            new(true, "Отмена или исправление"),
        };

    /// <summary>
    /// Пункт отбора по типу. Признаки нужны разметке, чтобы нарисовать тот же значок,
    /// что в столбце «Тип». Подпись – только в раскрытом списке (как у отборов списков объектов),
    /// на кнопке – один значок.
    /// </summary>
    public sealed record KindChoice(int? Value, string Text)
    {
        public bool IsUser => Value == 0;

        public bool IsAuto => Value == 1;

        public bool IsUndo => Value == 2;
    }

    public IReadOnlyList<KindChoice> KindChoices { get; } = new List<KindChoice>
    {
        new(null, "Все"), new(0, "Выполнено пользователем"), new(1, "Выполнено автоматически"),
        new(2, "Выполнено «своим»")
    };

    /// <summary>Пункты отбора плановых — те же, что в списках объектов (со значком).</summary>
    public IReadOnlyList<CurrentObjectsViewModel.IconChoice> PlannedChoices { get; } =
        new List<CurrentObjectsViewModel.IconChoice>
        {
            new(null, "Все", 2), new(true, "Плановая операция", 2), new(false, "Фактическая операция", 2)
        };

    /// <summary>Отбор по плановым операциям (у операций тоже есть этот признак).</summary>
    [ObservableProperty]
    private bool? _filterPlanned;

    partial void OnFilterPlannedChanged(bool? value)
    {
        if (!_suppressReload)
        {
            Load();
        }
    }

    /// <summary>
    /// Обнулить отборы окна текущих операций: номер, тип, планирование и дату-время
    /// (к «сейчас»). Один проход перезагрузки: пока идёт сброс, реакция сеттеров
    /// подавлена, данные читаются в самом конце.
    /// </summary>
    protected override void ClearFilters()
    {
        _suppressReload = true;
        FilterNumber = null;
        FilterAction = null;
        FilterUndo = null;
        FilterKind = null;
        FilterPlanned = null;
        // К моменту ПО УМОЛЧАНИЮ, а не к «сейчас»: у «Всех операций» это 3000 год, и очистка
        // фильтра должна возвращать экран к тому виду, в котором он открывается.
        var moment = DefaultFilterMoment;
        _defaultShown = moment;
        FilterDate = moment.Date;
        FilterTime = moment.ToString("HH:mm");
        _filterUserChanged = false;
        _suppressReload = false;
        Load();
    }

    /// <summary>Условие по номеру и типу.</summary>
    /// <summary>
    /// КАКОЙ НОМЕР ЗАПИСАН В БАЗЕ у выбранного в отборе. Совпадает с самим номером всюду,
    /// кроме передачи-получения: у неё одна операция (11) на два имени, и «Получение» (22)
    /// в базе не встречается вовсе.
    /// </summary>
    private static int StoredNumber(int number)
        => AL.Services.OperationVerbs.IsTransfer(number)
           || AL.Services.OperationVerbs.IsTransfer(AL.Services.OperationVerbs.Mirror(number))
            ? AL.Services.OperationVerbs.Transfer
            : number;

    /// <summary>
    /// Оставить в таблице строки нужной СТОРОНЫ передачи-получения. Делается ПОСЛЕ подстановки
    /// стороны (см. <see cref="ApplyDealSide"/>) и только для неё: прочие номера полностью
    /// отобраны запросом, и трогать их нечего.
    ///
    /// ⚠️ Прежде отбор шёл только запросом, по хранимому номеру, и «Получение» не находило
    /// НИЧЕГО: такого номера в базе нет. А «Передача» находила заодно и все полученные.
    /// </summary>
    private void FilterSideRows(DataTable? table)
    {
        if (table is null || FilterNumber is not { } number
            || !table.Columns.Contains("Номер операции")
            || StoredNumber(number) != AL.Services.OperationVerbs.Transfer)
        {
            return;
        }

        for (var i = table.Rows.Count - 1; i >= 0; i--)
        {
            var v = table.Rows[i]["Номер операции"];
            if (v is null or DBNull || Convert.ToInt32(v) != number)
            {
                table.Rows.RemoveAt(i);
            }
        }
    }

    private string NumberAndKindFilter()
    {
        var parts = new List<string>();

        if (FilterNumber is { } number)
        {
            // ⚠️ ОБЕ СТОРОНЫ ПЕРЕДАЧИ ХРАНЯТСЯ ОДНИМ НОМЕРОМ. Запросом отбираем то, что в базе
            // и вправду записано (11), а какая из двух сторон нужна — «Передача» или
            // «Получение», — разбирается уже по прочитанному, в FilterSideRows: сторона зависит
            // от того, чьими глазами смотрим, и в базе её нет. Тот же приём, что у отбора по
            // типу операции («на стороне» тоже не хранится).
            parts.Add($"op.[Номер операции] = {StoredNumber(number)}");
        }

        // ⚠️ ДЕЙСТВИЕ — У БЛОКА, И ОТБИРАЕТСЯ ОНО ЗАПРОСОМ. Никакой доводки по прочитанному
        // тут не нужно: хранится оно как есть, в отличие от номера операции, у которого две
        // стороны и одно хранимое значение.
        // ТИП ОПЕРАЦИИ ЗДЕСЬ НЕ ОТБИРАЕТСЯ — см. FilterKindRows. «На стороне» (2) в базе не
        // хранится вовсе: он вычисляется по инициатору, уже после чтения.

        if (FilterAction is { } action)
        {
            parts.Add(action == 0
                ? $"(blk.[Действие] IS NULL OR blk.[Действие] NOT IN ({string.Join(",", OperationAction.Current)}))"
                : $"blk.[Действие] = {action}");
        }

        if (FilterPlanned is { } planned)
        {
            parts.Add(planned
                ? "op.[Плановая] = True"
                : "(op.[Плановая] = False OR op.[Плановая] IS NULL)");
        }

        return parts.Count == 0 ? string.Empty : " AND " + string.Join(" AND ", parts);
    }

    private DateTime FilterMoment()
    {
        var date = (FilterDate ?? AppClock.Now).Date;

        // Время — ТОЛЬКО «ЧЧ:ММ» (см. ParseClockTime): общий разбор считает одинокое «14»
        // четырнадцатью СУТКАМИ, и граница отбора уезжала на две недели вперёд.
        return date + (ParseClockTime(FilterTime) ?? AppClock.Now.TimeOfDay);
    }

    /// <summary>
    /// ГРАНИЦА ОТБОРА ПО РЕГИСТРАЦИИ — ПО КОНЕЦ ЭТОЙ МИНУТЫ. Поле отбора задаёт время с точностью
    /// до минуты, а момент регистрации у части операций пишется с секундами: операция, записанная
    /// в 14:07:32, под границу «14:07:00» не попадала и до наступления 14:08 была невидима в
    /// «Исправить» и «Отменить» — даже сбросом фильтра (он ставит ту же минуту).
    /// </summary>
    private DateTime FilterMomentEnd() => EndOfMinute(FilterMoment());

    /// <summary>
    /// Режим «Форма»: полное название «№ операции» вместо «Номер операции» и значок
    /// типа (человек/машинка/стрелка) для поля «Создание».
    ///
    /// «Дата регистрации» зовётся в таблице «Зарегистрирована» — в форме должно быть так же, и
    /// формат тот же (замечено пользователем, 12.09.2026): иначе рядом стояли бы «12-09-2026
    /// 14:07» и «12.09.2026 14:07:32» — один момент в двух видах.
    /// </summary>
    protected override FieldEntry? MapFormField(DataColumn col, DataRow dr)
    {
        if (col.ColumnName == "Комментарий" && IsCommentHidden) return null;
        var v = dr[col.ColumnName];
        return col.ColumnName switch
        {
            "Номер операции" => new FieldEntry
            {
                Name = "№ операции",
                Value = FormatCell(col, v)
            },
            "Создание" => new FieldEntry
            {
                Name = "Тип",
                IconKind = "Creation",
                IconValue = v is null or DBNull ? 0 : System.Convert.ToInt32(v)
            },
            // «Плановая» — ЗНАЧКОМ, как и в столбце (замечено пользователем, 12.09.2026): прежде
            // форма ставила здесь галочку. Коды те же, что понимает FormIcon_FutureOp.
            "Плановая" => new FieldEntry
            {
                Name = "Плановая",
                IconKind = "FutureOp",
                IconValue = v is bool pb && pb ? 1 : 0,
                IsReadOnly = true
            },
            "Дата регистрации" => new FieldEntry
            {
                Name = "Зарегистрирована",
                Value = v is DateTime t
                    ? t.ToString("dd-MM-yyyy HH:mm", System.Globalization.CultureInfo.CurrentCulture)
                    : string.Empty,
                IsReadOnly = true
            },
            // «Блок» — служебный номер (в таблице он скрыт): в форме ему тоже не место.
            "Блок" => null,
            _ => base.MapFormField(col, dr)
        };
    }

    protected override DataTable? BuildData()
    {
        var subjectId = AppState.CurrentSubjectId is int sid
            ? (object)sid
            : Repo.FindId(CatalogSubjects, "Имя", AppState.CurrentSubjectName);

        if (subjectId is null)
        {
            return null;
        }

        // Читаем только фазы субъекта и последующие версии этих фаз.
        var phaseSql =
            $"SELECT DISTINCT ph.[ID], ph.[Операция], ph.[Актуальность] " +
            $"FROM ([{TblPhase}] AS ph INNER JOIN [{TblRecords}] AS rec ON rec.[Фаза] = ph.[ID]) " +
            $"INNER JOIN [{TblObjects}] AS ob ON rec.[Объект] = ob.[ID] " +
            $"WHERE ob.[Субъект] = ?";

        var idSet = new HashSet<long>();
        var visited = new HashSet<long>();
        var phases = Repo.Query(phaseSql, new object?[] { subjectId });
        while (phases.Rows.Count > 0)
        {
            var next = new HashSet<long>();
            foreach (DataRow row in phases.Rows)
            {
                if (!visited.Add(Convert.ToInt64(row[0])))
                {
                    continue;
                }

                if (row[1] is not DBNull)
                {
                    idSet.Add(Convert.ToInt64(row[1]));
                }

                if (row[2] is not DBNull)
                {
                    next.Add(Convert.ToInt64(row[2]));
                }
            }

            next.ExceptWith(visited);
            if (next.Count == 0)
            {
                break;
            }

            phases = QueryByIds(next, filter =>
                $"SELECT [ID], [Операция], [Актуальность] FROM [{TblPhase}] WHERE [ID] IN ({filter})");
        }

        // Субъект видит и операции, которые сам записал, даже если его объектов в них
        // нет: он мог актуализировать объект, уже ушедший к контрагенту. Обратное тоже
        // верно — владелец объекта видит операцию по фазам, а признак «на стороне»
        // подставляется ниже по «Инициатору».
        var ownSql = $"SELECT [ID] FROM [{TblOperations}] WHERE [Инициатор] = ?";
        var ownTable = Repo.Query(ownSql, new object?[] { subjectId });
        if (ownTable is not null)
        {
            foreach (DataRow r in ownTable.Rows)
            {
                if (r[0] is not (null or DBNull))
                {
                    idSet.Add(Convert.ToInt64(r[0]));
                }
            }
        }

        // Все типы видны по умолчанию; отбор задаётся фильтром «Тип».
        var table = QueryByIds(idSet.OrderByDescending(id => id), filter =>
            // op.[ID] и op.[Блок] — служебные (нужны для «Расшифровки» и подсветки блока),
            // в таблице скрываются. Дата регистрации теперь берётся из «Операционных блоков».
            // Порядок столбцов = порядок в SELECT: Тип (Создание), затем «№», затем время и комментарий.
            // «Инициатор» читается служебно (в таблице скрыт): по нему подставляется
            // признак «своя / на стороне» под того, чей учёт открыт.
            $"SELECT op.[ID], op.[Блок], op.[Создание], op.[Плановая], op.[Номер операции], " +
            $"blk.[Дата регистрации], op.[Комментарий], op.[Инициатор], op.[Актуальность] " +
            $"FROM [{TblOperations}] AS op INNER JOIN [{TblBlocks}] AS blk ON op.[Блок] = blk.[ID] " +
            $"WHERE blk.[Дата регистрации] <= ? AND op.[ID] IN ({filter}){NumberAndKindFilter()} " +
            // Новые записи сверху: единый порядок для всех таблиц приложения. Заодно
            // сохраняется прежнее полезное свойство — авто-соединение (больший ID)
            // показывается выше породившего его добавления.
            $"ORDER BY op.[ID] DESC", new object?[] { FilterMomentEnd() });

        // Служебные столбцы: в сетке они скрыты (номер блока — для подсветки всей операции,
        // инициатор — для значка «на стороне»), в форму и в выгрузку идти не должны.
        ServiceColumn.Mark(table, "Блок", "Инициатор");

        ApplyInitiator(table, Convert.ToInt32(subjectId));

        // СДЕЛКА — ГЛАЗАМИ СМОТРЯЩЕГО: тому, кто в операции получал, она зовётся зеркально
        // (передал ↔ получил, дал в долг ↔ взял в долг, купля ↔ продажа). База не трогается.
        ApplyDealSide(table, Convert.ToInt32(subjectId));

        // ОТБОР ПО ТИПУ — ПОСЛЕ подстановки инициатора, а не запросом. Значение «на стороне» (2)
        // в базе не встречается: там записан тот, кто операцию сделал, а «своя или чужая»
        // зависит от того, чьими глазами смотрим. Запросом выходило наоборот: отбор «на
        // стороне» не находил НИЧЕГО, а отбор «пользователь» показывал в том числе строки со
        // значком «на стороне».
        FilterKindRows(table);

        // ОТБОР ПО СТОРОНЕ — тоже после подстановки: «Передача» и «Получение» в базе записаны
        // одним номером, и различить их можно только по прочитанному (см. FilterSideRows).
        FilterSideRows(table);

        var undoStatus = new DataColumn(UndoStatusColumn, typeof(bool)) { DefaultValue = false };
        table.Columns.Add(undoStatus);
        undoStatus.SetOrdinal(table.Columns["Создание"]!.Ordinal + 1);
        if (table.Rows.Count > 0)
        {
            var undoneBlocks = Repo.GetUndoneOperationBlocks();
            foreach (DataRow row in table.Rows)
            {
                if (undoneBlocks.Contains(Convert.ToInt32(row["Блок"]))
                    || row["Номер операции"] is not DBNull && Convert.ToInt32(row["Номер операции"]) is 16 or 17)
                {
                    row[undoStatus] = true;
                }
            }
        }

        if (FilterUndo is { } undo)
        {
            for (var i = table.Rows.Count - 1; i >= 0; i--)
            {
                if ((bool)table.Rows[i][undoStatus] != undo)
                {
                    table.Rows.RemoveAt(i);
                }
            }
        }

        // Исправления: комментарий и свойства берутся из действующей версии записи
        // (по цепочке «Актуальность»), сама устаревшая строка при этом остаётся на месте.
        var actualById = ApplyOperationRelevance(table);

        AppendOperationFieldColumns(table, actualById);

        // Видимость входит в состав данных: при её смене сохранённая сетка должна
        // перестроить столбцы, даже если сами операции не изменились.
        if (IsCommentHidden && table.Columns.Contains("Комментарий"))
            table.Columns.Remove("Комментарий");

        // ⚠️ СВЁРТКИ БЛОКА БОЛЬШЕ НЕТ. Она была нужна, пока обмен считался ОДНОЙ сделкой: две
        // записи блока сворачивались в одну строку, а «Было-Стало» собиралось по всему блоку.
        // Теперь действие разбито на операции передачи-получения, и участник вправе видеть ОБЕ
        // свои: в обмене он одну вещь отдал («Передали») и одну получил («Получили»). Свернув
        // их, мы прятали бы от него половину его же обмена.
        return table;
    }

    private DataTable QueryByIds(IEnumerable<long> ids, Func<string, string> sql, IReadOnlyList<object?>? args = null)
    {
        // Ограничиваем длину запроса Access независимо от размера журнала.
        DataTable? result = null;
        foreach (var batch in ids.Chunk(500).DefaultIfEmpty(new[] { 0L }))
        {
            var page = Repo.Query(sql(string.Join(",", batch)), args ?? Array.Empty<object?>());
            if (result is null)
            {
                result = page;
                continue;
            }

            foreach (DataRow row in page.Rows)
            {
                result.ImportRow(row);
            }
        }

        return result!;
    }

    /// <summary>
    /// Оставить в таблице строки выбранного ТИПА (значок «Тип»): 0 — пользователь, 1 — Система
    /// (авто), 2 — на стороне. Считается по столбцу «Создание» УЖЕ ПОСЛЕ подстановки инициатора
    /// (см. <see cref="ApplyInitiator"/>).
    /// </summary>
    private void FilterKindRows(DataTable? table)
    {
        if (table is null || FilterKind is not { } kind || !table.Columns.Contains("Создание"))
        {
            return;
        }

        for (var i = table.Rows.Count - 1; i >= 0; i--)
        {
            var v = table.Rows[i]["Создание"];
            var creation = v is null or DBNull ? 0 : Convert.ToInt32(v);
            if (creation != kind)
            {
                table.Rows.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// Подставить признак «Создание» под того, чей учёт открыт.
    ///
    /// В базе «на стороне» (2) не хранится никогда: там записан тот, кто операцию
    /// сделал, — «Создание» = 0 и «Инициатор». Своя это операция или чужая, зависит от
    /// того, чьими глазами смотрим, поэтому вычисляется здесь: инициатор совпадает с
    /// текущим субъектом — 0, не совпадает — 2. Авто-операции (1) от субъекта не зависят.
    /// У прежних записей «Инициатор» пуст — остаётся сохранённое значение.
    /// </summary>

    /// <summary>
    /// ПОКАЗАТЬ СДЕЛКУ ГЛАЗАМИ СМОТРЯЩЕГО (решение пользователя). Учётное событие одно — вещь
    /// перешла, — а имён у него два: один передал, другой получил; один дал в долг, другой
    /// взял; купля с продажей. В базе номер записан ОДИН (её мы не трогаем), а в списке он
    /// подменяется зеркальным для того, кто в этой операции ПОЛУЧАЛ.
    ///
    /// Кто получал, узнаём по РАСХОДНОЙ фазе: чьи объекты выбыли, тот и отдавал. Смотрящего в
    /// расходе нет — значит, вещь пришла к нему, и операция для него зовётся зеркально
    /// (см. OperationVerbs.Mirror).
    ///
    /// Читаем по группам ID: список бывает длинным, запрос на каждую строку не нужен.
    /// </summary>
    private void ApplyDealSide(DataTable? table, int subjectId)
    {
        if (table is null || !table.Columns.Contains("Номер операции") || table.Rows.Count == 0)
        {
            return;
        }

        // Номера операций-сделок, где смотрящий ОТДАВАЛ (его объекты в расходной фазе).
        var givers = new HashSet<long>();
        var ids = new List<long>();
        foreach (DataRow row in table.Rows)
        {
            if (row["ID"] is not (null or DBNull)
                && row["Номер операции"] is not (null or DBNull)
                && AL.Services.OperationVerbs.IsTransfer(Convert.ToInt32(row["Номер операции"])))
            {
                ids.Add(Convert.ToInt64(row["ID"]));
            }
        }

        if (ids.Count == 0)
        {
            return;
        }

        try
        {
            // ⚠️ «ОТДАЛ» — ЭТО НЕ ТОЛЬКО РАСХОДНАЯ ФАЗА. Обязательство вернуть записывается
            // ПРИХОДОМ (оно возникает, а не расходуется), но по смыслу это будущая ПЕРЕДАЧА:
            // вещь от нас уйдёт. Отрицательный плановый объект в приходе — тот же «отдал», и
            // операция должна читаться «Передать», хотя объект стои́т в «Стало» (замечено
            // пользователем: иначе либо имя не то, либо вкладки перепутаны).
            //
            // Оба круга одним запросом: расход — как есть, приход — только отрицательный
            // плановый. Число у объекта заполнено ровно одно, поэтому проверяем все.
            var gave = QueryByIds(ids, filter =>
                "SELECT DISTINCT f.[Операция] " +
                $"FROM (([{TblRecords}] g INNER JOIN [{TblPhase}] f ON g.[Фаза] = f.[ID]) " +
                $"INNER JOIN [{TblObjects}] o ON g.[Объект] = o.[ID]) " +
                $"WHERE o.[Субъект] = ? AND f.[Операция] IN ({filter}) " +
                "AND (f.[Расход] = True OR (o.[Плановый] = True AND " +
                $"{Measures.AnyNegativeSql("o")}))", // знак – по всем измерителям (этап 6, 02.10.2026)
                new object?[] { subjectId });

            if (gave is not null)
            {
                foreach (DataRow r in gave.Rows)
                {
                    if (r[0] is not (null or DBNull))
                    {
                        givers.Add(Convert.ToInt64(r[0]));
                    }
                }
            }
        }
        catch
        {
            return; // не прочиталось — показываем как записано
        }

        foreach (DataRow row in table.Rows)
        {
            if (row["ID"] is null or DBNull || row["Номер операции"] is null or DBNull)
            {
                continue;
            }

            var number = Convert.ToInt32(row["Номер операции"]);
            if (!AL.Services.OperationVerbs.IsTransfer(number) || givers.Contains(Convert.ToInt64(row["ID"])))
            {
                continue;
            }

            // ПОЛУЧАТЕЛЬ ВИДИТ СВОЁ ИМЯ И СВОЙ КОММЕНТАРИЙ. Операция одна, и комментарий у неё
            // один — записанный отдающим («[Передали]»). Получателю он не принадлежит: у него
            // своё событие, и текст ему подставляется ИЗ УМОЛЧАНИЙ (решение пользователя).
            row["Номер операции"] = AL.Services.OperationVerbs.Mirror(number);

            if (table.Columns.Contains("Комментарий"))
            {
                row["Комментарий"] = AL.Services.OperationDefaults.ForComment(
                    AL.Services.OperationVerbs.Mirror(number));
            }
        }
    }

    private static void ApplyInitiator(DataTable? table, int subjectId)
    {
        if (table is null || !table.Columns.Contains("Создание") || !table.Columns.Contains("Инициатор"))
        {
            return;
        }

        foreach (DataRow row in table.Rows)
        {
            if (row["Инициатор"] is null or DBNull)
            {
                continue;
            }

            var creation = row["Создание"] is null or DBNull ? 0 : Convert.ToInt32(row["Создание"]);
            if (creation == 1)
            {
                continue; // авто-операция
            }

            var shownCreation = Convert.ToInt32(row["Инициатор"]) == subjectId ? 0 : 2;
            if (creation != shownCreation || row["Создание"] is DBNull)
            {
                row["Создание"] = shownCreation;
            }
        }

        // Служебный столбец в таблице не показываем.
        table.Columns.Remove("Инициатор");
    }

    /// <summary>
    /// Подставить в таблицу комментарии действующих версий операций и вернуть
    /// соответствие «показанная строка → действующая версия». Пустая «Актуальность»
    /// означает, что запись действующая; заполненная — что её заменила другая.
    /// </summary>
    private Dictionary<long, long> ApplyOperationRelevance(DataTable table)
    {
        var versions = new Dictionary<long, (long? Next, string Comment)>();
        var pending = table.Rows.Cast<DataRow>().Where(row => row["Актуальность"] is not DBNull)
            .Select(row => Convert.ToInt64(row["Актуальность"])).ToHashSet();
        while (pending.Count > 0)
        {
            var batch = QueryByIds(pending, filter =>
                $"SELECT [ID], [Актуальность], [Комментарий] FROM [{TblOperations}] WHERE [ID] IN ({filter})");
            pending.Clear();
            foreach (DataRow row in batch.Rows)
            {
                var id = Convert.ToInt64(row[0]);
                long? next = row[1] is DBNull ? null : Convert.ToInt64(row[1]);
                versions[id] = (next, row[2] as string ?? string.Empty);
                if (next.HasValue)
                {
                    pending.Add(next.Value);
                }
            }

            pending.ExceptWith(versions.Keys);
        }

        var result = new Dictionary<long, long>();
        foreach (DataRow row in table.Rows)
        {
            if (row["Актуальность"] is DBNull)
            {
                continue;
            }

            var id = Convert.ToInt64(row["ID"]);
            var actual = Convert.ToInt64(row["Актуальность"]);
            for (var guard = 0; guard < 99 && versions.TryGetValue(actual, out var version)
                && version.Next is long next && next != actual; guard++)
            {
                actual = next;
            }

            if (actual != id)
            {
                result[id] = actual;
                if (versions.TryGetValue(actual, out var version))
                {
                    row["Комментарий"] = version.Comment;
                }
            }
        }

        table.Columns.Remove("Актуальность");
        return result;
    }

    /// <summary>
    /// Добавить в таблицу операций по столбцу на каждое «Поле операции» и заполнить
    /// значениями из «Значения операции». Незаполненные ячейки — пустые.
    /// </summary>
    private void AppendOperationFieldColumns(DataTable table, Dictionary<long, long> actualById)
    {
        var fields = Repo.GetOperationFields();
        if (fields.Count == 0)
        {
            return;
        }

        // Столбец на каждое поле (имя столбца — уникальное).
        var colByField = new Dictionary<int, string>();
        foreach (var f in fields)
        {
            var name = string.IsNullOrWhiteSpace(f.Name) ? $"Поле {f.Id}" : f.Name.Trim();
            var col = name;
            var k = 1;
            while (table.Columns.Contains(col))
            {
                col = $"{name} ({++k})";
            }

            table.Columns.Add(col, typeof(string));
            colByField[f.Id] = col;
        }

        if (table.Rows.Count == 0)
        {
            return;
        }

        var ids = table.Rows.Cast<DataRow>().Select(row => Convert.ToInt64(row["ID"]))
            .Select(id => actualById.GetValueOrDefault(id, id)).Distinct();
        var valTable = QueryByIds(ids, filter =>
            "SELECT [Операция] AS Op, [Поле] AS Fld, [Значение] AS Val FROM [Значения операции] " +
            $"WHERE [Операция] IN ({filter})");

        var byOp = new Dictionary<long, Dictionary<int, string>>();
        if (valTable is not null)
        {
            foreach (DataRow r in valTable.Rows)
            {
                if (r["Op"] is null or DBNull || r["Fld"] is null or DBNull)
                {
                    continue;
                }

                var op = Convert.ToInt64(r["Op"]);
                var fld = Convert.ToInt32(r["Fld"]);
                var val = r["Val"] is null or DBNull ? string.Empty : r["Val"].ToString() ?? string.Empty;

                if (!byOp.TryGetValue(op, out var map))
                {
                    map = new Dictionary<int, string>();
                    byOp[op] = map;
                }

                map[fld] = val;
            }
        }

        foreach (DataRow row in table.Rows)
        {
            if (row["ID"] is null or DBNull)
            {
                continue;
            }

            var op = Convert.ToInt64(row["ID"]);
            if (actualById.TryGetValue(op, out var actual))
            {
                op = actual; // исправленные значения лежат в новой версии записи
            }

            if (!byOp.TryGetValue(op, out var map))
            {
                continue;
            }

            foreach (var (field, value) in map)
            {
                if (colByField.TryGetValue(field, out var column))
                {
                    row[column] = value;
                }
            }
        }
    }
}
