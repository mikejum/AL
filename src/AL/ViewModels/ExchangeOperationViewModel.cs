using System.Collections.ObjectModel;
using System.Globalization;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// Встроенное окно операции «Обменять» (Номер 8) с двумя ярлыками. «Было» — объекты
/// текущего субъекта, которые передаются; «Стало» — объекты контрагента, которые
/// получаются, и свойства (даты, комментарий, поля операции и обеих фаз).
/// В обоих ярлыках правятся числовые поля: если уменьшить показатель, объект сначала
/// разделяется, и в обмен уходит только указанная часть (логика — как в ярлыке «Было»
/// операции «Соединить»). Любая из сторон может быть пустой — это односторонняя
/// передача или получение.
/// </summary>
public partial class ExchangeOperationViewModel : ObservableObject, IWorkTimeAware, IGiveWindow
{
    private readonly OperationInputFeedback _inputFeedback = new();
    public const string DateFormat = "dd-MM-yyyy HH:mm";
    public const string FRegTime = "Момент регистрации";
    public const string FOpTime = "Момент операции";
    public const string FComment = "Комментарий";

    protected readonly IReferenceRepository _repo;

    /// <summary>
    /// НАЗВАНИЯ ИЗ ДОПСПРАВОЧНИКА ВАЛЮТ — один запрос на окно. Название, заведённое там,
    /// означает «денежный объект» независимо от чисел (то же правило в списках объектов и в
    /// справочнике объектов); строки окна показывают по нему значок «Тип».
    /// </summary>
    private System.Collections.Generic.IReadOnlyCollection<string>? _currencyNamesCache;

    private System.Collections.Generic.IReadOnlyCollection<string> CurrencyNames
        => _currencyNamesCache ??= _repo.GetCurrencyObjectNames();
    protected readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    protected readonly int _subjectId;
    protected int _counterpartyId;
    protected string _counterpartyName;
    private readonly string _subjectName;
    private readonly IReadOnlyList<int> _givenIds;
    private readonly IReadOnlyList<int> _takenIds;

    /// <summary>Номер операции: 12 «Обменять» (двусторонний) или 11 «Передать» (односторонний).</summary>
    private readonly int _operationNumber;

    /// <summary>Свойства объектов справочника в обоих ярлыках — общий приём (только просмотр).</summary>
    private readonly ObjectCatalogFields _catalog;

    /// <summary>Ключи запоминания режима просмотра каждого ярлыка между сеансами.</summary>
    private const string BeforeModeKey = "op:exchange:before";
    private const string AfterModeKey = "op:exchange:after";

    /// <summary>
    /// Самое позднее поступление среди участвующих объектов — для общего правила времени
    /// (<see cref="OperationTimeRule"/>): операция всегда позже поступления объекта.
    /// </summary>
    private DateTime? _latestArrival;
    private bool _sourcePlanned;

    /// <summary>
    /// Подставленное по умолчанию «Время операции» каждой стороны — чтобы отличить его от
    /// СОЗНАТЕЛЬНО заданного пользователем будущего. Если время операции не правили, а оно
    /// оказалось позже регистрации (авто-сдвиг по правилу «операция не раньше поступления»),
    /// регистрацию подтягиваем вверх, чтобы операция осталась ФАКТИЧЕСКОЙ, а не плановой.
    /// </summary>
    protected string _ownOpBaseline = string.Empty;
    protected string _counterpartyOpBaseline = string.Empty;


    public ExchangeOperationViewModel(IReferenceRepository repo, IDialogService dialog, IShellHost shell,
        int subjectId, string subjectName, int counterpartyId, string counterpartyName,
        IReadOnlyList<int> givenIds, IReadOnlyList<int> takenIds, int operationNumber = 12)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
        _subjectId = subjectId;
        _subjectName = subjectName;
        _counterpartyId = counterpartyId;
        _counterpartyName = counterpartyName;
        _givenIds = givenIds;
        _takenIds = takenIds;
        _operationNumber = operationNumber;
        _catalog = new ObjectCatalogFields(repo, dialog);
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(HeaderText)) OnPropertyChanged(nameof(ShownHeaderText));
            if (e.PropertyName == nameof(CommitText)) OnPropertyChanged(nameof(ShownOkText));
        };

        // Режим просмотра каждого ярлыка — как пользователь оставил в прошлый раз.
        _beforeIsFormMode = givenIds.Count == 1 || UserSettings.Current.GetFormMode(BeforeModeKey, fallback: true);
        _afterIsFormMode = takenIds.Count == 1 || UserSettings.Current.GetFormMode(AfterModeKey, fallback: true);
    }

    public IShellHost Shell => _shell;

    /// <summary>Пользовательские столбцы справочника объектов — для столбцов свойств в таблицах.</summary>
    public IReadOnlyList<string> CatalogPropertyColumns => _catalog.PropertyColumns();

    /// <summary>Передаются ли объекты (иначе ярлык «Было» пуст и не показывается).</summary>
    public bool HasBefore => _givenIds.Count > 0;

    /// <summary>Получаются ли объекты (иначе ярлык «Стало» пуст и не показывается).</summary>
    public bool HasAfter => _takenIds.Count > 0;

    /// <summary>
    /// Надпись окна: обмен — когда заполнены обе стороны; иначе односторонняя
    /// передача или получение, с указанием того, чьи объекты участвуют.
    /// </summary>
    // Передача — второе окно (объекты и контрагент выбраны в одном окне); обмен — третье
    // (свои объекты → объекты контрагента → это).
    private bool DeletesInstead => IsOneWayTransfer && !DeferWrite && GiveSwitch is not { Collects: true }
        && !CorrectionOperationId.HasValue && _counterpartyName.Length == 0;

    public virtual string HeaderText => DeletesInstead ? "2. Удалить объекты" : CorrectionOperationId.HasValue ? "2. Исправить" : FinalCommit
        ? AL.Services.Lang.T("4. Передать (в рамках обмена)")
        : DeferWrite || GiveSwitch?.Chosen == GiveKind.Exchange
        ? AL.Services.Lang.T("2. Передать (в рамках обмена)")
        : IsOneWayTransfer
        ? AL.Services.Lang.T("2. Передать")
        : AL.Services.Lang.T("3. Обменяться");


    /// <summary>Глава помощи: передача (11) → «Передать», обмен (12) → «Обменять».</summary>
    public virtual string HelpTopic => IsOneWayTransfer ? "Передать" : "Обменять";

    /// <summary>Односторонняя передача (операция 11): получаемой стороны нет.</summary>
    public bool IsOneWayTransfer => _operationNumber == 11;

    /// <summary>
    /// НАДПИСЬ КНОПКИ ГОВОРИТ, ЧТО ПРОИЗОЙДЁТ НА ДЕЛЕ: сама сделка («Передать», «Обменяться»).
    /// </summary>
    public virtual string CommitText
        // ⚠️ «ДАЛЬШЕ», А НЕ «ПЕРЕДАТЬ» (решение пользователя). При отложенной записи это окно
        // ничего не совершает — оно первое из двух, и надпись обязана говорить правду: за ним
        // идёт окно полученного, и только там обмен состоится.
        => DeletesInstead ? "Удалить" : CorrectionOperationId.HasValue ? "Исправить" : GiveSwitch is { } give ? give.ButtonText
            : FinalCommit ? "Выполнить"
            : DeferWrite ? "Дальше"
            : IsOneWayTransfer ? "Передать"
            : "Обменяться";

    /// <summary>
    /// ОКНО ТОЛЬКО СОБИРАЕТ, НО НЕ ПИШЕТ (обмен с чужим без синхронизации).
    ///
    /// ⚠️ ПЕРЕДУМАТЬ ЧЕЛОВЕК ВПРАВЕ ДО САМОГО КОНЦА (замечено пользователем). Обмен без
    /// синхронизации складывается из двух окон — что отдали и что получили взамен, — и
    /// записывать первое сразу нельзя: отказавшись от второго, человек остался бы с половиной
    /// обмена, которой не заказывал. Собранное отсюда пишется вместе со вторым окном, одной
    /// транзакцией (см. IReferenceRepository.ExchangeWithoutSync).
    ///
    /// Здесь же меняются надпись окна и кнопки: в этом ходе человек и вправду ПЕРЕДАЁТ, а
    /// обменом дело станет, когда он назовёт полученное (решение пользователя).
    /// </summary>
    public bool DeferWrite { get; init; }

    public string TemplateName { get; set; } = string.Empty;
    internal TemplateSaving.Pending DeferredTemplate { get; set; } = TemplateSaving.Pending.None;

    /// <summary>Итоговое окно обмена из «Добавить» (получение уже собрано).</summary>
    public bool FinalCommit { get; init; }

    /// <summary>
    /// ОКНО ПЕРЕДАЧИ «УДАЛИТЬ» НОВОЙ КНОПКИ (27.10.2026): кнопка-список «Передать», «Обменять», «Дать в долг» (и другие окна – «Выплатить
    /// зарплату», «Потребить»). «Обменять», «Дать в долг» – окно только собирает отдаваемое (как <see cref="DeferWrite"/>).
    /// </summary>
    private GiveSwitch? _giveSwitch;
    public GiveSwitch? GiveSwitch
    {
        get => _giveSwitch;
        set
        {
            if (!SetProperty(ref _giveSwitch, value)) return;
            OnPropertyChanged(nameof(HasGiveSwitch));
            OnPropertyChanged(nameof(CommitText));
            OnPropertyChanged(nameof(HeaderText));
        }
    }

    /// <summary>Стрелка кнопки-списка «Удалить» видна.</summary>
    public bool HasGiveSwitch => GiveSwitch is not null;
    // Общая форма выбытия использует те же таблицы для передачи, зарплаты и потребления.
    public string ShownHeaderText => HeaderText;
    public string ShownOkText => CommitText;

    public void ChooseGive(GiveKind kind)
    {
        if (GiveSwitch is not { } sw)
        {
            return;
        }

        if (sw.Choose(kind))
        {
            _shell.CloseModal(false);
            return;
        }

        OnPropertyChanged(nameof(CommitText));
        OnPropertyChanged(nameof(HeaderText));
    }

    /// <summary>
    /// ПЕРЕДАЧА УЖЕ ОФОРМЛЕНА ПРЕДЫДУЩИМ ОКНОМ («Дать в долг» новой кнопки, 27.10.2026): её свойства – отсюда, внизу один ярлык – второе
    /// действие (срок возврата), как в окне обмена.
    /// </summary>
    public ExchangeSideInput? PresetOwnSide { get; init; }
    internal double PresetGivenWork { get; init; }
    internal int? PresetGivenToolId { get; init; }

    /// <summary>Таблица первого (единственного при <see cref="PresetOwnSide"/>) ярлыка действия.</summary>
    public List<FieldEntry> FirstFields => PresetOwnSide is null ? Fields : CounterpartyFields;

    /// <summary>Что собрано окном при <see cref="DeferWrite"/> (null — не собрано).</summary>
    public int RecipientId => _counterpartyId;
    public string RecipientName => _counterpartyName;

    public IReadOnlyList<MergePartInput>? CollectedGiven { get; private set; }

    /// <summary>Свойства передающей стороны, собранные окном при <see cref="DeferWrite"/>.</summary>
    public ExchangeSideInput? CollectedGiveSide { get; private set; }

    /// <summary>
    /// Показывать ярлык «Станет». В обмене — когда что-то получается; в передаче —
    /// всегда (пустым), для единообразия с обменом (ярлык есть, но объектов в нём нет).
    /// В ОТЛОЖЕННОМ ОКНЕ обмена с чужим (<see cref="DeferWrite"/>) — тоже всегда, пустым, как в
    /// передаче (решение пользователя, 23.09.2026; тест 85): это окно и есть передача.
    /// </summary>
    public bool ShowAfterTab => HasAfter || IsOneWayTransfer || DeferWrite;

    // Признаки ShowSideFields/ShowSingleFields убраны: нижняя часть теперь устроена
    // ЕДИНООБРАЗНО для всех трёх операций (ярлык действия → ярлыки участников → общая
    // таблица), а второе действие показывается по ShowTakeTab.

    /// <summary>Заголовок раздела свойств под ярлыками «Было»/«Станет».</summary>
    public string FieldsSectionHeader => "Свойства действия";

    /// <summary>Пояснение над свойствами больше не показываем (ни в передаче, ни в обмене):
    /// таблица свойств и так понятна.</summary>
    public bool ShowFieldsSectionHeader => false;

    /// <summary>Ярлык «Было»: передаваемые объекты текущего субъекта.</summary>
    public ObservableCollection<MergePartRowViewModel> BeforeRows { get; } = new();

    /// <summary>Показываемые измерители окна: О, Д, П – по правилу показа (см. ShownMeasures).</summary>
    public ShownMeasures Shown { get; } = new();

    /// <inheritdoc />
    public void RefreshWorkTime()
    {
        var show = AL.Services.UserSettings.Current.ShowWorkTime;
        Labour.SetVisible(show);
        foreach (var row in BeforeRows)
        {
            row.ShowWorkRow(show);
        }

        foreach (var row in AfterRows)
        {
            row.ShowWorkRow(show);
        }
    }


    /// <summary>Ярлык «Стало»: получаемые объекты контрагента.</summary>
    public ObservableCollection<MergePartRowViewModel> AfterRows { get; } = new();

    /// <summary>
    /// ОБЩАЯ ТАБЛИЦА ДЕЙСТВИЯ «ПЕРЕДАЧА»: даты, комментарий и свойства самой операции.
    /// Свойства ФАЗ сюда не входят — они разделены по участникам (см. ниже).
    /// </summary>
    public List<FieldEntry> Fields { get; } = new();

    /// <summary>
    /// ОБЩАЯ ТАБЛИЦА ВТОРОГО ДЕЙСТВИЯ — «Получение» в обмене, «Возврат» в одалживании: тоже
    /// даты, комментарий и свойства операции. У передачи второго действия нет, и набор этот
    /// в базу не идёт (записывать нечего) — он существует ради единообразия окна.
    /// </summary>
    public List<FieldEntry> CounterpartyFields { get; } = new();

    /// <summary>«Работа выполнена» – строка нижней таблицы стороны получения (см. Load).</summary>
    public LabourField Labour { get; } = new();

    /// <summary>Строка «Работа выполнена» поставлена.</summary>
    public bool LabourShown => _labourHost is not null;

    /// <summary>Таблица строки «Работа выполнена»: у чистой передачи – своя («Передача»), иначе – получения.</summary>
    private List<FieldEntry>? _labourHost;

    /// <summary>Чистая передача: получать нечего – Рв на передаваемое (решение пользователя, 04.10.2026).</summary>
    public bool GivesOnly => (IsOneWayTransfer || DeferWrite) && _takenIds.Count == 0;

    /// <summary>Рв передаваемого – для записи передачи (WriteActual, ExchangePlanned).</summary>
    protected internal double GivenWork { get; private set; }

    /// <summary>Прочитать «Работа выполнена» (строки нет – ноль); ошибка – на ярлык получения, сообщение.</summary>
    protected bool TryReadLabour(out double work)
    {
        work = 0d;
        if (!LabourShown)
        {
            return true;
        }

        if (Labour.TryRead(out work, out var error))
        {
            return true;
        }

        ShowActionOf(_labourHost ?? CounterpartyFields);
        _dialog.ShowMessage(error ?? "Ошибочное значение трудового времени.");
        return false;
    }

    /// <summary>
    /// Вписанное Рв – на полученное сделкой: ОТКЛАДЫВАЕТСЯ ДО ЗАПИСИ и пишется в её транзакции (решение пользователя,
    /// 08.10.2026: все записи действия – одной транзакцией; прежде – отдельно после сделки). Звать перед записью сделки.
    /// </summary>
    protected void StageReceivedWork(double work) => _repo.StageReceivedWork(_subjectId, work);

    // ==================== СВОЙСТВА ФАЗ — ПО УЧАСТНИКАМ ====================
    //
    // УСТРОЙСТВО НИЖНЕЙ ЧАСТИ ОКНА (решение пользователя). Одно действие — одна запись в базе,
    // и у неё ДВЕ фазы: расход у того, кто отдаёт, приход у того, кто получает. Поэтому:
    //
    //   ярлык действия («Передача», а в обмене ещё «Получение», в одалживании «Возврат»)
    //     ├── ярлык «Субъект»     — свойства ЕГО фазы
    //     ├── ярлык «Контрагент»  — свойства ЕГО фазы
    //     └── общая таблица       — даты, комментарий и свойства самой операции
    //
    // В «Получении» участники меняются местами: отдаёт контрагент, получает субъект, — поэтому
    // и ярлыки там идут в обратном порядке. Даты и свойства операции общие ДЛЯ ЭТОГО ДЕЙСТВИЯ:
    // операция в базе одна, и комментарий у неё один.

    /// <summary>«Передача», ярлык субъекта: свойства фазы РАСХОДА (субъект отдаёт).</summary>
    public List<FieldEntry> GiveExpenseFields { get; } = new();

    /// <summary>«Передача», ярлык контрагента: свойства фазы ПРИХОДА (контрагент получает).</summary>
    public List<FieldEntry> GiveIncomeFields { get; } = new();

    /// <summary>«Получение»/«Возврат», ярлык контрагента: свойства фазы РАСХОДА (отдаёт он).</summary>
    public List<FieldEntry> TakeExpenseFields { get; } = new();

    /// <summary>«Получение»/«Возврат», ярлык субъекта: свойства фазы ПРИХОДА (получает он).</summary>
    public List<FieldEntry> TakeIncomeFields { get; } = new();

    /// <summary>
    /// Заголовки ярлыков ДЕЙСТВИЯ (верхний ряд нижней части): «Передача» — то, что субъект
    /// отдаёт; второе действие есть только в обмене («Получение») и одалживании («Возврат»).
    ///
    /// Показывается ЗАМЕНА, если она назначена (см. <see cref="ApplyPaymentHeaders"/>): в обмене
    /// «деньги за вещь» одно из действий называется «Оплата». Замена — только надпись ярлыка:
    /// набор полей, разбор и запись остаются теми же.
    /// </summary>
    public string OwnFieldsHeader => PresetOwnSide is null ? _ownHeaderOverride ?? OwnFieldsBaseHeader : CounterpartyFieldsHeader;

    public string CounterpartyFieldsHeader => _counterpartyHeaderOverride ?? CounterpartyFieldsBaseHeader;

    /// <summary>Собственное (незаменённое) название первого действия — «Передача» во всех трёх
    /// операциях окна.</summary>
    protected virtual string OwnFieldsBaseHeader => "Передача";

    /// <summary>Собственное (незаменённое) название второго действия: обмен — «Получение»,
    /// одалживание — «Возврат» (см. LendOperationViewModel).</summary>
    protected virtual string CounterpartyFieldsBaseHeader => "Получение";

    /// <summary>Назначенные замены надписей действия (null — надпись своя).</summary>
    private string? _ownHeaderOverride;
    private string? _counterpartyHeaderOverride;

    /// <summary>
    /// Есть ли второе действие (обмен и одалживание — да, передача — нет).
    ///
    /// У ОТЛОЖЕННОГО ОКНА (<see cref="DeferWrite"/>, обмен с чужим без синхронизации) второго
    /// действия тоже НЕТ (ошибка, найденная пользователем 23.09.2026; тест 85,
    /// DeferredExchangeTabsTests): полученное вписывается в следующем окне, а здесь — только
    /// передача. Прежде внизу показывались ярлыки «Передача»/«Получение», и щелчок по «Получению»
    /// переводил верх на скрытый «Станет» — пустая область без подписи.
    /// </summary>
    public bool ShowTakeTab => !IsOneWayTransfer && !DeferWrite && PresetOwnSide is null;

    /// <summary>
    /// Числа стороны «Станет» не правятся. У «Одолжить» — потому что возвращают ровно то, что
    /// одолжено.
    /// </summary>
    protected virtual bool LockAfterNumbers => _operationNumber == 13;

    /// <summary>
    /// ПОКАЗЫВАТЬ ЛИ ЯРЛЫКИ ДЕЙСТВИЙ (верхний ряд нижней части) — ТОЛЬКО КОГДА ДЕЙСТВИЙ ДВА.
    ///
    /// Ряд из одного ярлыка ничего не сообщает: «Передача» над свойствами передачи — надпись
    /// ради надписи (решение пользователя). Ярлыки участников при этом остаются: они про то,
    /// ЧЬИ свойства, и когда сторон две, выбор есть.
    /// </summary>
    public bool ShowActionTabs => ShowTakeTab;

    /// <summary>Подписи ярлыков — стандартные «Было»/«Станет».</summary>
    public string BeforeHeader => "Было";

    public string AfterHeader => "Станет";

    /// <summary>Пояснение над таблицей передачи.</summary>
    public string BeforeHint => BeforeRows.Count == 0
        ? "Объекты не передаются – только получение."
        : $"Объекты субъекта «{_subjectName}», уходят контрагенту. " +
          "Уменьшите показатель, чтобы передать часть объекта.";

    /// <summary>Пояснение над таблицей получения.</summary>
    public string AfterHint => AfterRows.Count == 0
        ? "Объекты не получаются – только передача."
        : $"Получаются от контрагента «{_counterpartyName}». Уменьшите показатель, чтобы получить часть объекта.";

    /// <summary>
    /// Активный ярлык (0 — «Было», 1 — «Стало»). Хранится во ViewModel: окно
    /// пересоздаётся при каждом показе сообщения (оверлей подменяет содержимое).
    /// </summary>
    [ObservableProperty]
    private int _activeTab;

    partial void OnActiveTabChanged(int value)
    {
        // Верхний ярлык ведёт нижний: наверху объекты действия, внизу его свойства.
        _actionTab = value;
        OnPropertyChanged(nameof(ActionTab));
    }

    /// <summary>
    /// Номер открытого ярлыка ДЕЙСТВИЯ. Своё поле, а не пересчёт из ActiveTab: при ОТКРЫТИИ
    /// окна ярлыки могут расходиться — одалживание показывает наверху «Было» (там правят
    /// величину), а внизу сразу «Получение» (там назначают срок возврата). Дальше они снова
    /// идут вместе: щелчок по любому переводит оба.
    /// </summary>
    private int _actionTab;

    /// <summary>
    /// АКТИВНЫЙ ЯРЛЫК ДЕЙСТВИЯ в нижней части (0 — «Передача», 1 — «Получение»/«Возврат»).
    ///
    /// ОТДЕЛЬНО ОТ <see cref="ActiveTab"/>, ХОТЯ И СЛЕДУЕТ ЗА НИМ. Наверху ярлык «Станет»
    /// показывается и в ПЕРЕДАЧЕ — пустым, для единообразия; второго же действия у передачи
    /// нет вовсе, и его ярлык внизу скрыт. Отдай мы вниз номер ярлыка как есть, щелчок по
    /// верхнему «Станет» выбирал бы СКРЫТЫЙ ярлык: WPF показал бы его содержимое (второе
    /// действие со своими датами и комментарием), а сам ярлык остался бы невидимым — и
    /// заполненная в нём дата увела бы передачу на плановый путь.
    /// </summary>
    public int ActionTab
    {
        get => ShowTakeTab ? _actionTab : 0;
        set
        {
            if (ShowTakeTab)
            {
                ActiveTab = value;
            }

            OnPropertyChanged();
        }
    }

    // ЧУЖОЙ ВЕДЁТ СЕБЯ КАК СВОЙ (решение пользователя): вещь уходит сразу, окно говорит
    // «Передать». Разница со своим прячется в записи: половина контрагента не пишется, потому
    // что его базы у нас нет (см. MirrorlessSkip). Согласование с чужим — документами, из окна
    // ввода по названиям (DealDocument); сюда он приходит уже с договорённой сделкой.

    /// <summary>
    /// ID ЗАПИСАННОЙ ОПЕРАЦИИ (0 — окно ещё ничего не записало либо запись была плановой).
    /// Нужен зовущему: у обмена без синхронизации следом пишется получение, и лечь оно должно
    /// в ТОТ ЖЕ блок — иначе одно действие человека разъедется по двум группам.
    /// </summary>
    public int WrittenOperationId { get; private set; }

    /// <summary>
    /// НОМЕР ВТОРОГО ДЕЙСТВИЯ (0 — тот же, что у первого). У обмена второе действие — получение,
    /// и записано оно тем же номером; у одалживания это «Возврат» (21) — СВОЯ операция, и
    /// умолчания у неё свои.
    /// </summary>
    protected virtual int SecondActionNumber => 0;

    /// <summary>
    /// Заводской комментарий второго действия (пусто — берётся обычным путём, по номеру).
    /// Нужен «Возврату»: он операция СЛУЖЕБНАЯ, и текст у неё в другой части «Умолчаний».
    /// </summary>
    protected virtual string SecondActionComment => string.Empty;

    /// <summary>
    /// ЗА КОНТРАГЕНТА НЕ ПИШЕТ НИКТО — ДАЖЕ ЗА СВОЕГО (правило пользователя). Оттого ВСЕГДА
    /// false: фазы контрагента в окне нет ни у чужого, ни у своего. Чужой заполнит её у себя;
    /// свой — своим же окном получения. Значения его фазы берутся из «Умолчаний».
    ///
    /// Свойство оставлено, а не выброшено: от него зависит ряд ярлыков действия
    /// (см. ShowActionTabs), и наследники о нём знают.
    /// </summary>
    public virtual bool ShowCounterpartySide => false;

    /// <summary>Строка, в ячейку которой нужно вернуть курсор после сообщения (или null).</summary>
    public MergePartRowViewModel? PendingFocusRow { get; private set; }

    /// <summary>Поле, значение которого нужно выделить для повторного ввода (или null).</summary>
    public FieldEntry? PendingFocusField { get; private set; }

    public void ClearPendingFocus()
    {
        PendingFocusRow = null;
        PendingFocusField = null;
    }

    // ==================== ОШИБКА → КУРСОР НА ОШИБОЧНОЕ ЗНАЧЕНИЕ ====================
    //
    // ОБЩЕЕ ПРАВИЛО (решение пользователя): одного сообщения мало — после него курсор должен
    // стоять на неладном значении, в правке, с выделенным значением. Модель ставит текущий
    // объект и ярлыки и называет поле (FieldFocus); ячейку открывает главное окно
    // (FieldFocusBehavior) — по всем таблицам на экране.
    //
    // PendingFocusRow/PendingFocusField выше — другой путь: возврат курсора в ячейку после
    // неверного ввода ПРЯМО В ТАБЛИЦЕ (ShowRowInvalid). Он остаётся как был; здесь — проверки
    // при нажатии кнопки.

    /// <summary>Показать сообщение и попросить курсор в неладное поле. Всегда false — для «return Fail(…)».</summary>
    protected bool Fail(string message, FieldEntry? field) => OperationInputFeedback.Fail(_dialog, message, field);

    /// <summary>Поле нижней таблицы по имени (null — нет такого).</summary>
    protected static FieldEntry? Field(List<FieldEntry> fields, string name)
        => fields.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// ЧИСЛОВОЕ ПОЛЕ СТРОКИ, В КОТОРОЕ СТАВИТЬ КУРСОР при ошибке чисел: заполненное из
    /// правимых (оно и неладно) либо первое правимое. У объекта правится ровно тот показатель,
    /// который у него есть; запертые (сторона возврата) не в счёт.
    /// </summary>
    protected static FieldEntry? NumberField(MergePartRowViewModel row)
    {
        // По перечню измерителей (К, М, Н, О, Д, П; этап 3 «новых измерителей», 27.09.2026).
        var numeric = Measures.All.Select(row.FieldOf)
            .Where(f => !f.IsReadOnly)
            .ToList();

        return numeric.FirstOrDefault(f => (f.Value ?? string.Empty).Trim().Length > 0) ?? numeric.FirstOrDefault();
    }

    /// <summary>
    /// СДЕЛАТЬ СТРОКУ ТЕКУЩЕЙ ПЕРЕД ПРОСЬБОЙ О КУРСОРЕ: форма «Поле/Значение» показывает один
    /// объект, и поле другой строки окну искать негде. Ярлык — той стороны, где строка лежит.
    /// </summary>
    protected void MakeCurrent(MergePartRowViewModel row)
    {
        var at = BeforeRows.IndexOf(row);
        if (at >= 0)
        {
            ActiveTab = 0;
            MoveBefore(at);
            return;
        }

        at = AfterRows.IndexOf(row);
        if (at >= 0)
        {
            ActiveTab = 1;
            MoveAfter(at);
        }
    }

    /// <summary>Ярлык действия нижних таблиц — тот, где лежит набор полей.</summary>
    protected void ShowActionOf(List<FieldEntry> fields)
        => ActionTab = ReferenceEquals(fields, CounterpartyFields) ? 1 : 0;


    // ============ Режим формы и навигация по объектам (оба ярлыка) ============

    /// <summary>Режим «Форма» ярлыка «Было» (по умолчанию): один объект + навигация.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BeforeIsTableMode))]
    private bool _beforeIsFormMode = true;

    public bool BeforeIsTableMode => !BeforeIsFormMode;

    /// <summary>Запомнить режим просмотра ярлыка «Было» — восстановится при следующем открытии.</summary>
    partial void OnBeforeIsFormModeChanged(bool value)
    {
        UserSettings.Current.SetFormMode(BeforeModeKey, value);
        UserSettings.Current.Save();
    }

    /// <summary>Режим «Форма» ярлыка «Стало».</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AfterIsTableMode))]
    [NotifyPropertyChangedFor(nameof(AfterShowsTable))]
    [NotifyPropertyChangedFor(nameof(AfterShowsForm))]
    private bool _afterIsFormMode = true;

    public bool AfterIsTableMode => !AfterIsFormMode;

    /// <summary>
    /// ПУСТОЙ ЯРЛЫК «СТАНЕТ» — ПУСТАЯ ФОРМА «Поле | Значение», А НЕ ПУСТАЯ ТАБЛИЦА ОБЪЕКТОВ.
    /// В передаче ярлык есть, а объектов в нём нет и не бывает: назад ничего не идёт. Прежде
    /// показывалась таблица объектов со всеми своими столбцами (Тип, Сч, Вщ, Пл, Название,
    /// К, М, Н) — вечно пустая шеренга заголовков обещала данные, которых не будет
    /// (замечено пользователем: «пустая таблица нестандартная, где Поле?»). Два столбца
    /// «Поле | Значение» ничего не обещают — то же решение, что в «Добавить» и в
    /// актуализации планового расхода.
    /// </summary>
    public bool ShowAfterEmpty => !HasAfter;

    /// <summary>Таблица объектов ярлыка «Станет» — только когда объекты там есть.</summary>
    public bool AfterShowsTable => HasAfter && AfterIsTableMode;

    /// <summary>Форма объекта ярлыка «Станет» — только когда объекты там есть.</summary>
    public bool AfterShowsForm => HasAfter && AfterIsFormMode;

    /// <summary>Запомнить режим просмотра ярлыка «Стало» — восстановится при следующем открытии.</summary>
    partial void OnAfterIsFormModeChanged(bool value)
    {
        UserSettings.Current.SetFormMode(AfterModeKey, value);
        UserSettings.Current.Save();
    }

    /// <summary>Текущий объект ярлыка «Было» в режиме формы.</summary>
    [ObservableProperty]
    private MergePartRowViewModel? _beforeCurrent;

    /// <summary>Текущий объект ярлыка «Стало» в режиме формы.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AfterFormFields))]
    private MergePartRowViewModel? _afterCurrent;

    /// <summary>
    /// СТРОКИ ФОРМЫ ЯРЛЫКА «СТАНЕТ». Обычно это поля текущего объекта; но у ОДНОСТОРОННЕЙ
    /// ПЕРЕДАЧИ получаемых объектов нет вовсе, и ярлык оставался пустым насквозь — ни таблицы,
    /// ни формы (замечено пользователем). Показываем ПУСТУЮ ФОРМУ: состав полей виден, значений
    /// нет — образец тот же, что у ярлыка «Было» в «Добавить».
    /// </summary>
    public System.Collections.Generic.IEnumerable<FieldEntry> AfterFormFields
        => AfterCurrent?.FormFields
           ?? (System.Collections.Generic.IEnumerable<FieldEntry>)(_emptyAfterForm ??= BuildEmptyAfterForm());

    private System.Collections.Generic.List<FieldEntry>? _emptyAfterForm;

    /// <summary>
    /// Пустая форма «Станет»: те же поля, что у объекта, и в том же порядке — но без значений.
    /// Только для чтения: получать в односторонней передаче нечего, и правка тут бессмысленна.
    /// </summary>
    private System.Collections.Generic.List<FieldEntry> BuildEmptyAfterForm()
    {
        var names = new System.Collections.Generic.List<string>
        {
            "Фт", "Составной", "Сложный", "Плановый", "Название"
        };

        // Числовые поля – показываемые измерители окна (этап 6 «новых измерителей», 02.10.2026):
        // К, М, Н всегда, О, Д, П – по правилу показа; имена – как у полей строк (Номинал, не Сумма).
        names.AddRange(Shown.All.Select(m => m.Field));

        if (AL.Services.UserSettings.Current.ShowWorkTime)
        {
            names.Add(AL.Data.Labor.ConsumedShort);   // Пв и Ов вместо Труда (16.10.2026)
            names.Add(AL.Data.Labor.SpentShort);
        }

        names.Add("Контрагент");
        names.AddRange(CatalogPropertyColumns);

        return names
            .Select(n => new FieldEntry { Name = n, Value = string.Empty, IsReadOnly = true })
            .ToList();
    }

    private int _beforeIndex;
    private int _afterIndex;

    public string BeforePosition =>
        BeforeRows.Count == 0 ? "0 / 0" : $"{_beforeIndex + 1} / {BeforeRows.Count}";

    public string AfterPosition =>
        AfterRows.Count == 0 ? "0 / 0" : $"{_afterIndex + 1} / {AfterRows.Count}";

    /// <summary>
    /// ПРИТУХАНИЕ КНОПОК НАВИГАЦИИ: на первой записи недоступны «первая»/«предыдущая», на
    /// последней — «следующая»/«последняя». Правило Системы общее для всех окон (образец —
    /// ReportViewModelBase): кнопка, которой сейчас нечего делать, притухает, а не отвечает
    /// молчанием на нажатие.
    /// </summary>
    private bool CanGoBackBefore() => BeforeRows.Count > 0 && _beforeIndex > 0;

    private bool CanGoForwardBefore() => BeforeRows.Count > 0 && _beforeIndex < BeforeRows.Count - 1;

    /// <summary>Пересчитать доступность кнопок навигации (после перехода и смены набора).</summary>
    private void NotifyNavBefore()
    {
        FirstBeforeCommand.NotifyCanExecuteChanged();
        PrevBeforeCommand.NotifyCanExecuteChanged();
        NextBeforeCommand.NotifyCanExecuteChanged();
        LastBeforeCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// ПРИТУХАНИЕ КНОПОК НАВИГАЦИИ: на первой записи недоступны «первая»/«предыдущая», на
    /// последней — «следующая»/«последняя». Правило Системы общее для всех окон (образец —
    /// ReportViewModelBase): кнопка, которой сейчас нечего делать, притухает, а не отвечает
    /// молчанием на нажатие.
    /// </summary>
    private bool CanGoBackAfter() => AfterRows.Count > 0 && _afterIndex > 0;

    private bool CanGoForwardAfter() => AfterRows.Count > 0 && _afterIndex < AfterRows.Count - 1;

    /// <summary>Пересчитать доступность кнопок навигации (после перехода и смены набора).</summary>
    private void NotifyNavAfter()
    {
        FirstAfterCommand.NotifyCanExecuteChanged();
        PrevAfterCommand.NotifyCanExecuteChanged();
        NextAfterCommand.NotifyCanExecuteChanged();
        LastAfterCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanGoBackBefore))]
    private void FirstBefore() => MoveBefore(0);

    [RelayCommand(CanExecute = nameof(CanGoBackBefore))]
    private void PrevBefore() => MoveBefore(_beforeIndex - 1);

    [RelayCommand(CanExecute = nameof(CanGoForwardBefore))]
    private void NextBefore() => MoveBefore(_beforeIndex + 1);

    [RelayCommand(CanExecute = nameof(CanGoForwardBefore))]
    private void LastBefore() => MoveBefore(BeforeRows.Count - 1);

    [RelayCommand(CanExecute = nameof(CanGoBackAfter))]
    private void FirstAfter() => MoveAfter(0);

    [RelayCommand(CanExecute = nameof(CanGoBackAfter))]
    private void PrevAfter() => MoveAfter(_afterIndex - 1);

    [RelayCommand(CanExecute = nameof(CanGoForwardAfter))]
    private void NextAfter() => MoveAfter(_afterIndex + 1);

    [RelayCommand(CanExecute = nameof(CanGoForwardAfter))]
    private void LastAfter() => MoveAfter(AfterRows.Count - 1);


    internal void RefreshRestoredRows()
    {
        MoveBefore(_beforeIndex);
        MoveAfter(_afterIndex);
    }

    /// <summary>
    /// Выбросить текущий объект из операции — корзина в панели навигации, та же, что в
    /// «Добавить» и «Изменить» (решение пользователя). На ПОСЛЕДНЕМ объекте притухает:
    /// выбросить его значило бы остаться без операции, а для отказа есть «Назад».
    /// Сторона «Было» — то, что отдают.
    /// </summary>
    public bool CanDropBefore => BeforeRows.Count > 1;

    [RelayCommand]
    private void DropBefore()
    {
        if (!CanDropBefore || _beforeIndex < 0 || _beforeIndex >= BeforeRows.Count)
        {
            return;
        }

        var i = _beforeIndex;
        BeforeRows.RemoveAt(i);
        MoveBefore(Math.Min(i, BeforeRows.Count - 1));
        OnPropertyChanged(nameof(CanDropBefore));
    }

    private void MoveBefore(int index)
    {
        if (BeforeRows.Count == 0)
        {
            return;
        }

        _beforeIndex = Math.Clamp(index, 0, BeforeRows.Count - 1);
        BeforeCurrent = BeforeRows[_beforeIndex];
        OnPropertyChanged(nameof(BeforePosition));
        NotifyNavBefore();
        OnPropertyChanged(nameof(CanDropBefore));
    }


    /// <summary>
    /// Выбросить текущий объект из операции — корзина в панели навигации, та же, что в
    /// «Добавить» и «Изменить» (решение пользователя). На ПОСЛЕДНЕМ объекте притухает:
    /// выбросить его значило бы остаться без операции, а для отказа есть «Назад».
    /// Сторона «Станет» — то, что получают.
    /// </summary>
    public bool CanDropAfter => AfterRows.Count > 1;

    [RelayCommand]
    private void DropAfter()
    {
        if (!CanDropAfter || _afterIndex < 0 || _afterIndex >= AfterRows.Count)
        {
            return;
        }

        var i = _afterIndex;
        AfterRows.RemoveAt(i);
        MoveAfter(Math.Min(i, AfterRows.Count - 1));
        OnPropertyChanged(nameof(CanDropAfter));
    }

    private void MoveAfter(int index)
    {
        if (AfterRows.Count == 0)
        {
            return;
        }

        _afterIndex = Math.Clamp(index, 0, AfterRows.Count - 1);
        AfterCurrent = AfterRows[_afterIndex];
        OnPropertyChanged(nameof(AfterPosition));
        NotifyNavAfter();
        OnPropertyChanged(nameof(CanDropAfter));
    }

    public virtual bool Load()
    {
        IReadOnlyList<MergeObjectInfo> givenInfos;
        IReadOnlyList<MergeObjectInfo> takenInfos;
        try
        {
            givenInfos = _givenIds.Count == 0
                ? new List<MergeObjectInfo>()
                : _repo.GetObjectsInfo(_givenIds);

            takenInfos = _takenIds.Count == 0
                ? new List<MergeObjectInfo>()
                : _repo.GetObjectsInfo(_takenIds);

            // Обе стороны разом: операция должна быть позже поступления любого участника.
            // Max по DateTime? пропускает пустые и вернёт null, если дат нет вовсе.
            _latestArrival = givenInfos.Concat(takenInfos).Max(o => o.ArrivalDate);
            _sourcePlanned = givenInfos.Concat(takenInfos).Any(o => o.Planned);
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Ошибка при считывании информации. {ex.Message}");
            return false;
        }

        if (givenInfos.Count != _givenIds.Count || takenInfos.Count != _takenIds.Count)
        {
            _dialog.ShowMessage("Не удалось прочитать выбранные объекты. Обновите таблицу и повторите.");
            return false;
        }

        if (CorrectionOperationId is null && givenInfos.Concat(takenInfos).Any(o => !o.Available))
        {
            _dialog.ShowMessage("Один из объектов выбыл: операция с ним невозможна.");
            return false;
        }

        // О, Д, П – по правилу показа: включены либо есть у объектов обеих сторон (MeasureDisplay).
        Shown.Update(givenInfos.Concat(takenInfos).Select(i => i.Amounts));
        FillRows(BeforeRows, givenInfos);

        // «ОДОЛЖИТЬ»: СТОРОНА «СТАНЕТ» — ЭТО ВОЗВРАТ, и числа там не правятся. Объекты те же
        // самые, что одолжены, и сколько их вернётся, решается на стороне «Было» (там
        // отделяют часть). Правимые числа возврата означали бы, что вернуть можно не то, что
        // взято, — противоречие в одном окне (замечено пользователем). У «Обменять» сторона
        // «Станет» — ЧУЖИЕ объекты, от них часть отделяют, и там правка законна.
        FillRows(AfterRows, takenInfos, lockNumbers: LockAfterNumbers);

        // Надписи ярлыков действия — до сборки полей: в сообщениях разбора действие называется
        // тем же словом, что и ярлык (см. ReadSide).
        ApplyPaymentHeaders(givenInfos, takenInfos);

        // Порядок свойств: сначала даты, затем комментарий и поля операции,
        // и только потом свойства фаз (расход, приход).
        var now = AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture);
        var defaultOp = OperationTimeRule.DefaultText(AppClock.Now, _latestArrival, DateFormat, _sourcePlanned);

        // Наборы одинаковые по составу, но независимые: у каждой стороны своя операция.
        // УМОЛЧАНИЯ — ПОД СВОИМ НОМЕРОМ ОПЕРАЦИИ. Окно обслуживает три операции: «Обменять»
        // (12), «Передать» (11) и «Одолжить» (13). Номер был вписан числом 12, поэтому
        // умолчания, заданные для 11 и 13, не применялись вовсе, а умолчания обмена
        // подставлялись в чужие окна.
        var op = _operationNumber;

        // ⚠️ УМОЛЧАНИЯ ОПЕРАЦИИ — ПО СТОРОНЕ, А НЕ ПО ДЕЙСТВИЮ (замечено пользователем).
        // «Обменять» — это ДЕЙСТВИЕ человека; операций Система записывает две, и каждая своя:
        // одна передача, одна получение. Прежде обе таблицы брали умолчания действия, и в
        // передаче стоял комментарий «[Обменяли]» — слово о действии в записи об операции.
        //
        // Возврата это не касается: он и есть своя операция.
        int SideOp(bool gave) => AL.Services.OperationVerbs.IsDeal(op)
            ? (gave
                ? AL.Services.OperationVerbs.Transfer
                : AL.Services.OperationVerbs.Mirror(AL.Services.OperationVerbs.Transfer))
            : op;

        // УМОЛЧАНИЯ СВОЙСТВ — ПО ДЕЙСТВИЮ (решение пользователя, 14.09.2026, тест № 28). Строки
        // «Умолчаний» заполняет человек для ДЕЙСТВИЯ, которое выполняет, и окно действия берёт свою
        // строку для всего, что заполняет субъект: свойства обеих операций и свои фазы. Фазы
        // контрагента — зеркальная строка: «Получить» (22) у «Передать» и «Обменять», «Взять в долг»
        // (25) у «Дать в долг». Прежде свойства операции брались по стороне (11/22), фазы — то от
        // действия, то по стороне, и строки «Обменять», «Дать в долг» частью не работали вовсе.
        // КОММЕНТАРИЙ — прежним порядком (по стороне и второму действию, см. выше): его правило
        // решено отдельно.
        var ownDefaults = op;
        var counterpartyDefaults = op switch
        {
            11 or 12 => 22,
            13 => 25,
            _ => AL.Services.OperationVerbs.Mirror(op)
        };

        // ОБЩАЯ ТАБЛИЦА ДЕЙСТВИЯ: даты, комментарий и свойства самой операции. Одно действие —
        // одна операция в базе, и комментарий у неё один; поэтому здесь набор ОДИН, а по
        // участникам делятся только свойства ФАЗ (см. ниже).
        void FillCommon(List<FieldEntry> target, int forOp, string? commentText = null)
        {
            target.Clear();
            target.Add(RegistrationClock.Track(new FieldEntry { Name = FRegTime, Value = now , IsReadOnly = true }));
            var opTimeField = new FieldEntry { Name = FOpTime, IsDate = true, Value = defaultOp };

            // ЗВЁЗДОЧКА ВПЕРЁД СОБЫТИЙ (решение пользователя, 12.09.2026): будущий момент
            // операции делает передачу ПЛАНОВОЙ, а отдаваемую вещь — отложенной под
            // обязательство. «Рз» обязан сказать об этом до записи.
            opTimeField.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(FieldEntry.Value))
                {
                    UpdateReserveMark();
                }
            };

            target.Add(opTimeField);
            // ЗАВОДСКОЙ ТЕКСТ, ЕСЛИ УМОЛЧАНИЕ НЕ ЗАДАВАЛИ (то же правило, что на экране «Умолчания»):
            // иначе комментарий новой операции приходил пустым.
            target.Add(new FieldEntry { Name = FComment, IsHidden = _repo.IsFieldHidden("Поля операции", "Комментарий"), Value = commentText ?? OperationDefaults.ForComment(forOp) });

            foreach (var of in _repo.GetOperationFields())
            {
                target.Add(new FieldEntry
                {
                    Name = of.Name, Value = OperationDefaults.For(ownDefaults, of.Name), SourceFieldId = of.Id, FieldGroup = "operation",
                    Suggestions = _repo.GetFieldSuggestions(of.Name, null)
                });
            }
        }

        // СВОЙСТВА ОДНОЙ ФАЗЫ. Пометка стороны в имени («(по расходу)») остаётся: по ней поле
        // узнаётся в сообщениях и в детализации, а разбор идёт по группе.
        //
        // УМОЛЧАНИЯ — ОТ ТОЙ ОПЕРАЦИИ, ЧЬЯ ЭТО ФАЗА. Своя фаза берёт умолчания своей операции,
        // фаза контрагента — умолчания ЕГО операции (зеркальной: передал ↔ получил, дал в долг ↔
        // взял в долг). Прежде обе брались от своей, и у получателя в приходной фазе стояли
        // значения, заданные для «Передать», — а он такой операции не делал.
        void FillPhase(List<FieldEntry> target, bool isExpense, int forOp)
        {
            target.Clear();
            foreach (var pf in _repo.GetPhaseFields(isExpense))
            {
                target.Add(new FieldEntry
                {
                    Name = AL.Data.PhaseFieldRule.Named(pf.Name, isExpense),
                    Value = OperationDefaults.For(forOp, pf.Name),
                    SourceFieldId = pf.Id,
                    FieldGroup = isExpense ? "phaseExpense" : "phaseIncome",
                    Suggestions = _repo.GetFieldSuggestions(pf.Name, isExpense)
                });
            }
        }

        FillCommon(Fields, SideOp(gave: true));
        UpdateReserveMark();

        // ВТОРОЕ ДЕЙСТВИЕ — СВОЯ ОПЕРАЦИЯ, СВОИ УМОЛЧАНИЯ. У одалживания это «Возврат» (21), и
        // его комментарий брался от передачи: в журнал шло «[Выдвинули предложение]» у операции
        // возврата (замечено пользователем). У обмена второе действие — то же самое получение,
        // и номер у него тот же.
        FillCommon(CounterpartyFields, SecondActionNumber != 0 ? SecondActionNumber : SideOp(gave: false),
            SecondActionComment.Length > 0 ? SecondActionComment : null);

        // «РАБОТА ВЫПОЛНЕНА» (решение пользователя, 04.10.2026) – на стороне ПОЛУЧЕНИЯ: Рв относится на полученное
        // (фактическое либо обязательство). У чистой передачи получать нечего – строки нет; у первого окна обмена с
        // чужим без синхронизации (DeferWrite) полученное вписывается следующим окном – строка там.
        // ЧИСТАЯ ПЕРЕДАЧА (решение пользователя, 04.10.2026) – строка в таблице «Передача», Рв – на передаваемое. Строка ставится ниже, после свойств фазы.

        // «Передача»: отдаёт субъект (расход), получает контрагент (приход). Умолчания приходной
        // фазы — от ЕГО операции (зеркальной): за контрагента здесь не пишут.
        FillPhase(GiveExpenseFields, isExpense: true, ownDefaults);
        FillPhase(GiveIncomeFields, isExpense: false, counterpartyDefaults);

        // «Получение»/«Возврат»: отдаёт контрагент (его операция), получает субъект (наша).
        FillPhase(TakeExpenseFields, isExpense: true, counterpartyDefaults);
        FillPhase(TakeIncomeFields, isExpense: false, ownDefaults);

        // ⚠️ ЗА КОНТРАГЕНТА НЕ ПИШЕТ НИКТО — ДАЖЕ ЗА СВОЕГО (правило пользователя). Чужой
        // ведёт операции в своей базе; свой ведёт их в этой же, но своими окнами. Поэтому в
        // таблице действия стои́т ТОЛЬКО СВОЯ фаза:
        //
        //   «Передача»            — субъект ОТДАЁТ  → только свойства РАСХОДА;
        //   «Получение»/«Возврат» — субъект ПОЛУЧАЕТ → только свойства ПРИХОДА.
        //
        // Прежде своему субъекту показывались обе фазы разом, и выходило, что человек
        // заполняет чужую сторону операции.
        //
        // ФАЗА КОНТРАГЕНТА ВСЁ РАВНО ЗАПОЛНЯЕТСЯ — УМОЛЧАНИЯМИ. Списки GiveIncomeFields и
        // TakeExpenseFields строятся по-прежнему (FillPhase кладёт в них значения из
        // «Умолчаний») и по-прежнему уходят в запись (см. ReadSide) — их просто не показывают
        // и не дают править.
        if (IsOneWayTransfer || DeferWrite)
        {
            var party = new FieldEntry { Name = "Получатель", Value = _counterpartyName,
                IsCounterpartyChoice = true,
                Suggestions = ObjectCounterpartyField.Suggestions(_repo), FieldGroup = "phaseExpense" };
            party.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(FieldEntry.Value)) return;
                _counterpartyName = ObjectCounterpartyField.ReadName(party.Value);
                UpdateReserveMark();
                OnPropertyChanged(nameof(HeaderText));
                OnPropertyChanged(nameof(CommitText));
            };
            GiveExpenseFields.Add(party);
        }
        Fields.AddRange(GiveExpenseFields);
        CounterpartyFields.AddRange(TakeIncomeFields);

        // «Работа выполнена» – ПОСЛЕДНЕЙ строкой, за свойствами операции и фазы (решение пользователя, 07.10.2026; прежде
        // стояла перед ними).
        _labourHost = GivesOnly ? Fields : CounterpartyFields;
        Labour.AddTo(_labourHost, ownDefaults, _repo);

        // Базовые (подставленные) значения времени операции — для распознавания «пользователь
        // не правил» при выравнивании регистрации (см. ReadSide).
        _ownOpBaseline = defaultOp;
        _counterpartyOpBaseline = defaultOp;


        MoveBefore(0);
        MoveAfter(0);

        // Начальный ярлык выбирает механизм ввода (EditFlow): открывается первый, где
        // есть что править, — обычно «Было». Здесь оставляем первый ярлык.
        ActiveTab = InitialTab;

        // ЯРЛЫК ДЕЙСТВИЯ — СВОЙ: у одалживания наверху «Было» (правят величину), а внизу сразу
        // «Получение» (назначают срок возврата). Присваиваем ПОСЛЕ ActiveTab: тот ведёт нижний
        // за собой и затёр бы это значение.
        _actionTab = InitialActionTab;
        OnPropertyChanged(nameof(ActionTab));
        return true;
    }

    /// <summary>
    /// КАКОЙ ЯРЛЫК ОТКРЫТ ПРИ ПОЯВЛЕНИИ ОКНА. Обычно первый — «Было»: там выбранные объекты и
    /// там же правят части. Одалживание открывается на втором (см. LendOperationViewModel).
    /// </summary>
    protected virtual int InitialTab => 0;

    /// <summary>Ярлык ДЕЙСТВИЯ при появлении окна (по умолчанию тот же, что и верхний).</summary>
    protected virtual int InitialActionTab => InitialTab;

    /// <summary>
    /// Пользователь изменил числа в строке. В передаче и обмене отзываться не на что: стороны
    /// независимы. В одалживании — есть (см. LendOperationViewModel).
    /// </summary>
    protected virtual void OnRowNumbersChanged(MergePartRowViewModel row)
    {
    }

    /// <summary>
    /// ПОКАЗАТЬ БУДУЩИЙ РЕЗЕРВ (решение пользователя, 12.09.2026). Момент операции позже
    /// регистрации — передача плановая: фактическая вещь останется у владельца, но будет
    /// отложена под обязательство отдать (см. ObjectReserve). Значок «Рз» показывает это сразу,
    /// не дожидаясь записи; вернули текущий момент — вернулся и признак из базы.
    ///
    /// Плановый источник не трогаем: он не откладывается, а исчезает (обещание заменяет его).
    /// </summary>
    private void UpdateReserveMark()
    {
        string Value(string name) => Fields
            .FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))?.Value ?? string.Empty;

        var planned = TryParseDate(Value(FRegTime), out var reg)
                      && TryParseDate(Value(FOpTime), out var op)
                      && op > reg;

        foreach (var row in BeforeRows)
        {
            row.Reserved = row.ReservedInBase || (planned && row.PlannedStatus == 0);
            // «Было» показывает контрагента исходного объекта, а не будущего обязательства.
        }
    }

    private void FillRows(ObservableCollection<MergePartRowViewModel> target,
        IReadOnlyList<MergeObjectInfo> infos, bool lockNumbers = false)
    {
        target.Clear();
        foreach (var info in infos)
        {
            MergePartRowViewModel row = null!;
            row = new MergePartRowViewModel(
                // Величины по всем измерителям (К, М, Н, О, Д, П).
                info.Id, info.Name, info.Amounts,
                // Пересчитывать при правке нечего: стоимость отменена, цена считается при записи.
                // А вот СЛЕДИТЬ за правкой нужно: в «Одолжить» сторона возврата повторяет взятую
                // часть (см. OnRowNumbersChanged). Обмену и передаче отзываться не на что.
                () => OnRowNumbersChanged(row),
                (field, revert, message) => ShowRowInvalid(row, field, revert, message),
                // «Название» в передаче/обмене НЕ правится (объект уходит под своим именем);
                // отделить часть можно и от единственного экземпляра (по массе/сумме).
                allowNameEdit: false, allowPartFromSingle: true,
                // Рабочее время исходного объекта — для столбца «Рв» (только просмотр).
                // У получателя оно обнулится: труд при передаче не переходит (правило «в»).
                // ТОЛЬКО ПРИ ВКЛЮЧЁННОМ ПОКАЗЕ: null — строки «Рв» в форме не будет вовсе.
                // Столбец таблицы прячется настройкой сам, а строка формы — нет, и при
                // выключенном показе в форме стояла бы пустая строка (та же ошибка, что была
                // с «Контрагентом»).
                workTime: info.WorkTime ?? 0d, showWork: AL.Services.UserSettings.Current.ShowWorkTime,
                lockNumbers: lockNumbers, currencyNames: CurrencyNames, repository: _repo, withPlanned: true);
            row.ValidNumber = _inputFeedback.Reset;
                row.SetFlags(info.Composite, info.Complex);
            row.CounterpartyField.Value = info.CounterpartyId == 0 ? string.Empty
                : _repo.GetSubjectById(info.CounterpartyId)?.Name ?? string.Empty;
            row.SourceLabor = info.Labor;   // Пв и Ов вместо Труда (16.10.2026)
            row.ForbidCutIfComposite();   // составной при изъятии части не режется
            // «Пл» — разряд объекта: тот же расчёт, что во всех списках (у планового объекта
            // «Дата создания» — это СРОК, и прошедший срок означает просрочку).
            row.PlannedStatus = ComplectRow.PlannedCode(
                info.Planned, info.Obligation, info.ArrivalDate ?? DateTime.MaxValue);
            // «Рз» — резервирование (решение пользователя, 12.09.2026): отложен ли объект
            // под основание (см. ObjectReserve).
            row.ReservedInBase = info.Reserved;
            row.Reserved = info.Reserved;
            // Обе стороны — существующие объекты (свои и контрагента): свойства из
            // справочника, только просмотр. Новых имён здесь не бывает, поэтому запись в
            // справочник не нужна.
            row.SetCatalogProps(_catalog.BuildReadOnlyFields(info.Name, info.Id));
            target.Add(Shown.Attach(row));
        }
    }

    /// <summary>
    /// «ОПЛАТА» ВМЕСТО «ПЕРЕДАЧИ» ИЛИ «ПОЛУЧЕНИЯ» (решение пользователя, раунд 149).
    ///
    /// Обмен, в котором с одной стороны идут ТОЛЬКО деньги, а с другой денег нет вовсе, — это
    /// не мена, а покупка или продажа. Называть в таком окне действие «Передачей» значит
    /// заставлять человека переводить с языка учёта: он платит, а ярлык говорит про передачу.
    ///
    /// УСЛОВИЯ (все три сразу, как заданы пользователем):
    ///   а) денежный объект в обмене есть;
    ///   б) он заполняет свою сторону ЦЕЛИКОМ — неденежных объектов там нет;
    ///   в) с другой стороны денежного объекта нет вовсе, даже одного из нескольких.
    ///
    /// Субъект отдаёт деньги — «Передача» становится «Оплатой»; получает — «Оплатой»
    /// становится «Получение». Обе стороны деньгами (обмен валюты) под условие «в» не подходит:
    /// это по-прежнему мена, и надписи остаются своими.
    ///
    /// ТОЛЬКО ОБМЕН (12). У передачи (11) второго действия нет и менять там нечего, а возврат
    /// одалживания (13) возвращает то же самое, что взято, — оплатой он не бывает.
    ///
    /// МЕНЯЕТСЯ ТОЛЬКО НАДПИСЬ. Набор полей, разбор дат, запись фаз и операции — те же самые,
    /// как если бы ярлык остался «Передачей»: ни одно решение в коде на эту надпись не
    /// смотрит (она уходит лишь в сообщения о неверных датах, чтобы человек нашёл ярлык).
    /// </summary>
    private void ApplyPaymentHeaders(IReadOnlyList<MergeObjectInfo> given, IReadOnlyList<MergeObjectInfo> taken)
    {
        _ownHeaderOverride = null;
        _counterpartyHeaderOverride = null;

        // ДЕНЕЖНЫЙ ОБЪЕКТ — по тому же признаку, что и везде (см. SplitObjectsViewModel.IsMoneyInfo):
        // есть номинал и нет ни одного натурального показателя (количество, масса, объём, длина,
        // площадь). Номинал сверяется с нулём на неравенство: у обязательства он отрицательный.
        static bool IsMoney(MergeObjectInfo o) => ObjectNumericRule.IsMoneyAmounts(o.Amounts);

        _dealNumber = _operationNumber;

        if (_operationNumber != 12)
        {
            return;
        }

        // ⚠️ ТОЛЬКО НАДПИСЬ, И БОЛЬШЕ НИЧЕГО. Прежде это же правило назначало ВИД СДЕЛКИ —
        // куплю (26) или продажу (27), — и они уходили в запись отдельными операциями. Понятий
        // «Купля» и «Продажа» как операций больше нет (решение пользователя): «отдали деньги,
        // получили товар — это купля, а наоборот — продажа» видно и без записи. Операция одна,
        // действие — «Обменять».
        if (given.Count > 0 && given.All(IsMoney) && taken.Count > 0 && !taken.Any(IsMoney))
        {
            _ownHeaderOverride = "Оплата";
        }
        else if (taken.Count > 0 && taken.All(IsMoney) && given.Count > 0 && !given.Any(IsMoney))
        {
            _counterpartyHeaderOverride = "Оплата";
        }

        OnPropertyChanged(nameof(OwnFieldsHeader));
        OnPropertyChanged(nameof(CounterpartyFieldsHeader));
    }


    // ==================== Неверный ввод в таблицах объектов ====================

    private bool _hasInvalid;

    /// <summary>
    /// Идёт фиксация правок перед сохранением. Включается в окне на PreviewMouseLeftButtonDown
    /// кнопки — ДО потери фокуса ячейкой (у числовых столбцов привязка LostFocus). В этом режиме
    /// неверное значение НЕ откатывается: оно остаётся для правки, а курсор вернётся на ячейку
    /// (по <see cref="PendingFocusRow"/>/<see cref="PendingFocusField"/>).
    /// </summary>
    private bool _saveCommitting;
    private string? _saveMessage;

    /// <summary>Начать фиксацию правок перед сохранением (идемпотентно).</summary>
    public void BeginSaveCommit()
    {
        if (_saveCommitting)
        {
            return;
        }

        _saveCommitting = true;
        _saveMessage = null;
    }

    /// <summary>Завершить фиксацию: показать отложенное сообщение и вернуть, был ли неверный ввод.</summary>
    public bool FinishSaveCommit()
    {
        _saveCommitting = false;
        var had = _hasInvalid;
        if (_saveMessage is not null)
        {
            var m = _saveMessage;
            _saveMessage = null;
            _hasInvalid = false;
            _inputFeedback.Show(_dialog, PendingFocusField!, m);
        }

        return had;
    }

    /// <summary>
    /// Указание на ошибку откладывается до фиксации правки ячейки. Ярлык и ячейка запоминаются: окно
    /// пересоздаётся при показе сообщения, и новое представление вернёт по ним курсор.
    /// При сохранении значение НЕ откатывается (иначе ввод пользователя затирался бы): поле
    /// помечается ошибочным, сообщение покажет <see cref="FinishSaveCommit"/>, курсор —
    /// общий механизм (EditFlow.FocusInvalid).
    /// </summary>
    private void ShowRowInvalid(MergePartRowViewModel row, FieldEntry field, Action revert, string message)
    {
        if (_hasInvalid) return;
        _hasInvalid = true;
        _inputFeedback.Begin(field, message);
        ActiveTab = AfterRows.Contains(row) ? 1 : 0;
        PendingFocusRow = row;
        PendingFocusField = field;
        if (_saveCommitting) { _saveMessage ??= message; return; }
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            try { _inputFeedback.Show(_dialog, field, message); }
            finally { _hasInvalid = false; }
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    /// Разобрать одно ДЕЙСТВИЕ (передачу, получение либо возврат) в <see cref="ExchangeSideInput"/>.
    /// Возвращает false и показывает сообщение, если даты заданы неверно; в сообщении
    /// называется само действие (<paramref name="who"/>) — по нему видно, какой ярлык поправить.
    /// </summary>
    /// <param name="fields">Общая таблица действия: даты, комментарий, свойства операции.</param>
    /// <param name="expenseFields">Ярлык того, кто ОТДАЁТ: свойства фазы расхода.</param>
    /// <param name="incomeFields">Ярлык того, кто ПОЛУЧАЕТ: свойства фазы прихода.</param>
    protected bool ReadSide(List<FieldEntry> fields, List<FieldEntry> expenseFields,
        List<FieldEntry> incomeFields, string who, out ExchangeSideInput side,
        string? opBaseline = null)
    {
        side = null!;

        string Get(string n) => fields
            .FirstOrDefault(f => string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase))?.Value ?? string.Empty;

        static List<PhaseValueData> Values(List<FieldEntry> from) => from
            .Where(f => f.SourceFieldId is int && !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value.Trim()))
            .ToList();

        List<PhaseValueData> Group(string group) => fields
            .Where(f => f.FieldGroup == group && f.SourceFieldId is int && !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value.Trim()))
            .ToList();

        var now = AppClock.Now;
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));

        if (!TryParseDate(Get(FRegTime), out var regDate))
        {
            ShowActionOf(fields);
            return Fail($"«{who}»: ошибочный формат «Момента регистрации». Ожидается ДД-ММ-ГГГГ ЧЧ:ММ.",
                Field(fields, FRegTime));
        }

        if (!TryParseDate(Get(FOpTime), out var opTime))
        {
            ShowActionOf(fields);
            return Fail($"«{who}»: ошибочный формат «Момента операции». Ожидается ДД-ММ-ГГГГ ЧЧ:ММ.",
                Field(fields, FOpTime));
        }

        // Авто-сдвиг «Времени операции» (правило «операция не раньше поступления объекта») не
        // должен превращать ФАКТИЧЕСКУЮ операцию в плановую. Если пользователь время операции
        // не правил (оно равно подставленному по умолчанию), а оно оказалось позже времени
        // регистрации — подтягиваем регистрацию вверх, к времени операции. Действует на обеих
        // вкладках. Сознательно заданное будущее (пользователь правил поле) не выравнивается.
        //
        // ПЛАНОВЫЙ ИСТОЧНИК ИСКЛЮЧЁН: у него время операции — его СРОК, то есть будущее, и
        // подтягивать к нему регистрацию нельзя — она бы оказалась позже текущего момента и
        // операция уткнулась бы в запрет. Операция над планом и должна быть плановой.
        if (!_sourcePlanned && opBaseline is not null &&
            string.Equals(Get(FOpTime).Trim(), opBaseline.Trim(), StringComparison.Ordinal) &&
            opTime > regDate)
        {
            regDate = opTime;
        }

        var sourceIds = ReferenceEquals(fields, Fields) ? _givenIds : _takenIds;
        if (!OperationTimeRule.ValidateRegistration(_repo, sourceIds, regDate, _dialog, Field(fields, FRegTime)))
        {
            ShowActionOf(fields);
            return false;
        }

        if (regDate > now)
        {
            _dialog.ShowMessage(
                $"«{who}»: регистрация не может быть позже текущего момента.");
            return false;
        }

        // Общее правило: операция с объектом всегда позже его поступления.
        if (!OperationTimeRule.Validate(opTime, _latestArrival, DateFormat, _dialog, _sourcePlanned, regDate,
                fields.FirstOrDefault(f => string.Equals(f.Name, FOpTime, StringComparison.OrdinalIgnoreCase))))
        {
            return false;
        }

        var comment = Get(FComment).Trim();

        // СВОЙСТВА ФАЗ — С ЯРЛЫКОВ УЧАСТНИКОВ (расход у того, кто отдаёт, приход у того, кто
        // получает); свойства операции и комментарий — из общей таблицы действия.
        side = new ExchangeSideInput(regDate, opTime, comment.Length == 0 ? null : comment,
            Values(expenseFields), Values(incomeFields), Group("operation"));
        return true;
    }

    public virtual bool TryCommit()
    {
        if (!_inputFeedback.CanCommit(_dialog)) return false;
        if (!TextLengthRule.Validate(_dialog, Fields, CounterpartyFields,
                BeforeRows.SelectMany(row => row.FormFields), AfterRows.SelectMany(row => row.FormFields))) return false;
        using var tool = Labour.UseTool();
        ClearInvalidMarks();
        if ((IsOneWayTransfer || DeferWrite) && !DeletesInstead)
        {
            var party = _repo.FindId("Справочник субъектов", "Имя", _counterpartyName);
            if (party is null or DBNull || Convert.ToInt32(party) == _subjectId)
            {
                _dialog.ShowMessage("Выберите получателя, отличного от текущего субъекта.");
                return false;
            }
            _counterpartyId = Convert.ToInt32(party);
        }

        var now = AppClock.Now;
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));

        // У каждого действия своя операция, поэтому даты и свойства разбираются раздельно.
        if (!ReadSide(Fields, GiveExpenseFields, GiveIncomeFields, OwnFieldsHeader,
                out var giveSide, _ownOpBaseline)
            || !ReadSide(CounterpartyFields, TakeExpenseFields, TakeIncomeFields, CounterpartyFieldsHeader,
                out var takeSide, _counterpartyOpBaseline))
        {
            return false;
        }

        if (!ValidateSide(BeforeRows, "передаваемого") || !ValidateSide(AfterRows, "получаемого"))
        {
            return false;
        }

        if (!TryReadLabour(out var addedWork))
        {
            return false;
        }

        // Чистая передача – Рв на передаваемое (в запись передачи), иначе – на полученное (после записи).
        GivenWork = GivesOnly ? addedWork : 0d;
        var receivedWork = GivesOnly ? 0d : addedWork;

        // Название, если его правили, не должно оказаться пустым.
        foreach (var r in BeforeRows.Concat(AfterRows))
        {
            var nameError = r.ValidateName();
            if (nameError is not null)
            {
                MakeCurrent(r);
                return Fail(nameError, r.NameField);
            }
        }

        // Части — по величинам всех измерителей (К, М, Н, О, Д, П).
        var given = BeforeRows.Select(TransferPart).ToList();

        var taken = AfterRows
            .Select(r => MergePartInput.Of(r.ObjectId, r.IsWhole, r.Taken, r.NewName))
            .ToList();

        if (!Labour.ToolChanged && !DeferWrite && CorrectionOperationId is int original && TransferInputsUnchanged(giveSide, addedWork, given))
        {
            var fields = Fields.Concat(GiveExpenseFields).Concat(GiveIncomeFields);
            return LatestOperationEdit.TrySaveText(_repo, _dialog, original, giveSide.Comment ?? string.Empty, fields,
                group => group switch
                {
                    "phaseExpense" => giveSide.ExpensePhaseValues,
                    "phaseIncome" => giveSide.IncomePhaseValues,
                    _ => giveSide.OperationValues
                }, _subjectId);
        }

        // ПЛАНОВАЯ Передача/Обмен (будущая дата: время операции больше регистрации хотя бы у
        // одной стороны) идёт ОТДЕЛЬНЫМ путём — ПАРЫ плановых объектов (−/+) у двух субъектов,
        // датированные ВРЕМЕНЕМ ОПЕРАЦИИ (а не регистрации), а не перемещение фактического.
        // Немедленная (обе стороны «сейчас») передача/обмен — прежним фактическим путём.
        var planned = giveSide.OperationTime > giveSide.RegistrationDate
                      // У ПЕРЕДАЧИ ВТОРОГО ДЕЙСТВИЯ НЕТ: его набор полей существует ради
                      // единообразия, в базу не идёт (записывать нечего), и решать по его
                      // датам, плановая операция или нет, было бы неверно.
                      || (!IsOneWayTransfer && takeSide.OperationTime > takeSide.RegistrationDate)
                      // ПЛАНОВЫЙ ИСТОЧНИК — всегда плановый путь, какими бы ни были даты.
                      // Просроченный план (его срок уже прошёл) дал бы «операция не позже
                      // регистрации», и передача пошла бы фактическим путём — то есть плановый
                      // объект переехал бы к контрагенту, а обязательство не возникло бы вовсе.
                      || _sourcePlanned;

        // ⚠️ СОБРАЛИ — И ХВАТИТ (см. DeferWrite). Пишет за нас тот, кто окно открыл: у обмена
        // без синхронизации следом идёт окно полученного, и обе половины ложатся разом.
        if (DeferWrite || GiveSwitch is { Collects: true })
        {
            if (GiveSwitch is { } switcher)
            {
                switcher.TemplateName = TemplateName;
            }

            CollectedGiven = given;
            CollectedGiveSide = giveSide;
            return true;
        }

        try
        {
            if (DeletesInstead)
            {
                _repo.DeleteObjectParts(given, giveSide.RegistrationDate, giveSide.OperationTime,
                    giveSide.Comment, giveSide.ExpensePhaseValues, giveSide.OperationValues, addedWork);
                return true;
            }
            StageReceivedWork(receivedWork);   // пишется в транзакции сделки (08.10.2026)
            if (planned)
            {
                _repo.ExchangePlanned(_subjectId, _counterpartyId, given, taken, giveSide, takeSide,
                    _operationNumber, UserSettings.Current.MainCurrency, GivenWork, CorrectionOperationId);
            }
            else
            {
                WrittenOperationId = WriteActual(given, taken, giveSide, takeSide);
            }

            return true;
        }
        catch (AL.Data.NoReserveForWorkException ex)
        {
            // Плановая передача без зарезервированного объекта – ничего не записано (решение пользователя, 04.10.2026).
            ShowActionOf(_labourHost ?? Fields);
            Labour.Field.Invalid = true;
            _dialog.ShowMessage(ex.Message);
            return false;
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

    /// <summary>
    /// С ЧИСТОГО ЛИСТА: старые пометки «неверно» снимаем перед проверкой — иначе курсор
    /// вернулся бы на них (см. InvalidMarks). Зовут обе проверки: своя и наследника «Одолжить».
    /// </summary>
    protected void ClearInvalidMarks()
    {
        InvalidMarks.Clear(Fields, CounterpartyFields, GiveExpenseFields, GiveIncomeFields,
            TakeExpenseFields, TakeIncomeFields);
        InvalidMarks.ClearRows(BeforeRows);
        InvalidMarks.ClearRows(AfterRows);
    }

    /// <summary>
    /// ЗАПИСАТЬ ФАКТИЧЕСКУЮ ОПЕРАЦИЮ и вернуть ID главной (0 — операций не записано).
    ///
    /// Отдельным методом — чтобы наследники писали своё, не переписывая весь разбор окна.
    /// </summary>
    protected virtual int WriteActual(IReadOnlyList<MergePartInput> given, IReadOnlyList<MergePartInput> taken,
        ExchangeSideInput giveSide, ExchangeSideInput takeSide)
        => _repo.ExchangeObjects(_subjectId, _counterpartyId, given, taken, giveSide, takeSide,
            DealNumber, UserSettings.Current.MainCurrency, GivenWork, CorrectionOperationId);

    /// <summary>
    /// ДЕЙСТВИЕ, которое записывается блоком: «Передать» (11), «Обменять» (12), «Дать в долг»
    /// (13). Прежде здесь мог оказаться «вид сделки» — купля (26) или продажа (27), — но их как
    /// понятий больше нет (решение пользователя): операция одна, а купля с продажей видны и без
    /// записи. Поле оставлено, чтобы наследники могли назвать своё действие.
    /// </summary>
    protected int DealNumber => _dealNumber != 0 ? _dealNumber : _operationNumber;

    /// <summary>Назначенный вид сделки (0 — ещё не считали; см. ApplyPaymentHeaders).</summary>
    private int _dealNumber;

    /// <summary>У каждого объекта должна быть указана хотя бы одна ненулевая часть.</summary>
    protected bool ValidateSide(IReadOnlyList<MergePartRowViewModel> rows, string what)
    {
        foreach (var row in rows)
        {
            if (!row.IsWhole && !row.HasAnyPositive)
            {
                MakeCurrent(row);
                return Fail(
                    $"Укажите, какую часть {what} объекта «{row.Name}» взять (хотя "
                        + $"бы один показатель должен быть больше нуля).",
                    NumberField(row));
            }
        }

        return true;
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
