using System.Collections.ObjectModel;
using System.Globalization;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// «Обмен», окно 3 — РУЧНОЙ ВВОД (открывается, когда объекты для обмена не выбраны, а указан
/// только контрагент). Нужно, чтобы обменяться ПЛАНОВЫМИ объектами, которых ещё нет в списках:
/// пользователь вписывает названия и по одному числовому значению — что ОТДАЁМ (ярлык «Было»)
/// и что ПОЛУЧАЕМ (ярлык «Станет»). Снизу — ДВЕ таблицы свойств (по операции на сторону).
/// По «Обменяться» при будущей дате создаётся плановый обмен парами (−/+) у двух субъектов
/// в ЕДИНОЙ транзакции и общем блоке, но ДВУМЯ операциями (по стороне) —
/// <see cref="IReferenceRepository.ExchangePlannedByNames"/>.
/// </summary>
public sealed partial class ManualExchangeViewModel : ObservableObject, IWorkTimeAware
{
    public const string DateFormat = "dd-MM-yyyy HH:mm";
    public const string FRegTime = "Момент регистрации";
    public const string FOpTime = "Момент операции";
    public const string FComment = "Комментарий";
    private const string FName = "Название";

    // Числовые поля объекта – по одному на измеритель (К, М, Н, О, Д, П; этап 3 «новых
    // измерителей», 27.09.2026); имя поля – Measure.Field. Прежних трёх констант больше нет.

    private readonly IReferenceRepository _repo;
    private readonly IAppState _appState;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;

    /// <summary>
    /// СВОЙСТВА НАЗВАНИЯ ИЗ СПРАВОЧНИКА ОБЪЕКТОВ (решение пользователя). Прежде окно знало
    /// объект только названием и числом, и свойства, заведённые в справочнике («Сорт»,
    /// «Марка», …), в нём не показывались, а у нового названия их негде было вписать — запись
    /// заводила название голым. Теперь, как в «Добавить» и в ручном выбытии: у известного
    /// названия свойства подставляются и заперты (они принадлежат названию), у нового их
    /// вписывают здесь, и название заводится в справочнике вместе с ними (EnsureRecord).
    /// </summary>
    private readonly ObjectCatalogFields _catalog;

    private int _counterpartyId;
    private string _counterpartyName;

    /// <summary>
    /// Односторонняя ПЕРЕДАЧА (номер операции 11) — вкладки «Станет»/«Получаем» не показываются и
    /// не заполняются: передаём, ничего не получая. Обычный обмен (12) двусторонний.
    /// </summary>
    private bool _oneWay;

    /// <summary>
    /// ИМЕННО ПЕРЕДАЧА (11), а не любой односторонний вид окна: <see cref="_oneWay"/> ставится и
    /// предложению, и получению, и одалживанию, а предложение чужому по названиям должно знать,
    /// какая сделка предлагается — передача (11) или обмен (12).
    /// </summary>
    private bool _transfer;

    /// <summary>
    /// ПОЛУЧЕНИЕ ОТ ЧУЖОГО БЕЗ СИНХРОНИЗАЦИИ (замысел пользователя). Окно то же и в том же
    /// одностороннем виде, но сторона другая: не «что отдаём», а «что получили». Пришедшего
    /// объекта у нас в учёте нет, и выбрать его неоткуда — только вписать.
    ///
    /// Дата при этом НЕ обязана быть будущей: вещь могла уже прийти. Будущая означает
    /// ожидание получить — обычное плановое поступление.
    /// </summary>
    private readonly bool _receive;

    /// <summary>Разрешить выбрать отправителя прямо в окне получения.</summary>
    private readonly bool _allowCounterpartyChange;

    /// <summary>
    /// ВЗЯТЬ В ДОЛГ (замысел пользователя) — то же получение, но с обязательством вернуть.
    /// Окно то же, что у получения, плюс вторая нижняя таблица «Передача»: её «Момент операции»
    /// и есть СРОК возврата. Верхняя таблица одна: возвращают то же, что взяли.
    /// </summary>
    private readonly bool _borrow;

    /// <summary>
    /// ОДОЛЖИТЬ ПО НАЗВАНИЯМ (решение пользователя) — вещь, которой в учёте ещё нет, одолжить
    /// планово: у нас отрицательный объект со сроком, рядом обязательство контрагента вернуть.
    /// Окно то же, что у плановой передачи по названиям, плюс вторая нижняя таблица
    /// «Получение» — её «Момент операции» и есть СРОК возврата (зеркало взятия в долг).
    /// Открывается из «Одолжить» при пустом выборе либо по Ctrl+«Дать в долг».
    /// </summary>
    private readonly bool _lend;

    /// <summary>
    /// ОБРАЗЦЫ для заполнения полей (см. Sample) — ПО ОДНОМУ НА ОБЪЕКТ. Сколько строк выделили
    /// в первом окне, столько объектов и загружается сюда (решение пользователя): прежде
    /// брался лишь первый, а остальные приходилось дописывать плюсом.
    /// </summary>
    private readonly IReadOnlyList<Sample> _samples;

    private string _receivedCounterpartyName;
    private IReadOnlyList<string>? _counterpartySuggestions;
    private bool _syncingCounterparty;

    /// <summary>Показываемые измерители окна (см. MeasureDisplay).</summary>
    private readonly IReadOnlyList<Measure> _shownMeasures;

    /// <summary>Образец, с которого списаны название и числа (пусто — вписывают с нуля).</summary>
    /// <param name="Values">
    /// Величины по ВСЕМ измерителям (этап 3 «новых измерителей», 27.09.2026): задано — тройка не
    /// читается; пусто — из тройки (прежние вызовы).
    /// </param>
    public sealed record Sample(string Name, int? Qty, double? Mass, decimal? Sum, Amounts Values = default)
    {
        /// <summary>Образец по величинам.</summary>
        public static Sample Of(string name, Amounts values) => new(name, values.Qty, values.Mass, values.Sum, values);

        /// <summary>Числа образца по всем измерителям.</summary>
        public Amounts Amounts => Values.IsEmpty ? Amounts.Of(Qty, Mass, Sum) : Values;

        /// <summary>Свойства названия из полученного извещения (Фт, Сч, Вщ; 0 – не известно) – ставятся новому названию.</summary>
        public ObjectTraitValues Traits { get; init; }

        /// <summary>Пользовательские свойства из извещения (имя поля → значение) – вписываются в открытые поля.</summary>
        public IReadOnlyDictionary<string, string>? Properties { get; init; }
    }

    public ManualExchangeViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, int counterpartyId, string counterpartyName, bool oneWay = false,
        bool receive = false, IReadOnlyList<Sample>? samples = null, bool borrow = false,
        bool lend = false, bool allowCounterpartyChange = false)
    {
        _repo = repo;
        _appState = appState;
        _dialog = dialog;
        _shell = shell;
        _catalog = new ObjectCatalogFields(repo, dialog);
        _counterpartyId = counterpartyId;
        _counterpartyName = counterpartyName;
        _receivedCounterpartyName = counterpartyName;
        _allowCounterpartyChange = receive && !borrow;
        _borrow = borrow;
        _lend = lend;
        _isFormMode = UserSettings.Current.GetFormMode(ViewModeKey, fallback: true);

        // ⚠️ ВЗЯТИЕ В ДОЛГ ОТКРЫВАЕТСЯ НА «ПЕРЕДАЧЕ» (решение пользователя): сколько взято, видно
        // в верхней таблице, а дело человека здесь — назвать СРОК, к которому вещь придётся
        // отдать. Тот же приём, что в окне «Одолжить», открывающемся на «Получении», — и
        // одалживание по названиям открывается так же, на «Получении» (срок возврата).
        _activeOpTab = borrow || lend ? 1 : 0;
        _receive = receive || borrow;
        // Повтор шаблона (22.10.2026): окно без образцов берёт названия и числа образца шаблона.
        _samples = samples ?? TemplateReplay.TakeSamples(receive || borrow) ?? Array.Empty<Sample>();
        // Одалживание по названиям одностороннее по объектам: возвращают то же, что взяли.
        _oneWay = oneWay || _receive || lend;
        _transfer = oneWay && !lend;
        // О, Д, П – по правилу показа для ввода по названию (MeasureDisplay.ShownForCatalog) и у
        // участников: образцов (в том числе из полученного извещения).
        _shownMeasures = MeasureDisplay.ShownForCatalog(repo)
            .Union(MeasureDisplay.Shown(_samples.Select(s => s.Amounts)))
            .OrderBy(m => m.Code).ToList();
        // Новый интерфейс величин (05.10.2026): поля – все форматы, показ – «Число» и «Единица измерения» (UnitFieldSet).
        _unitInput = NumberUnitPreview.Enabled;
        if (_unitInput)
        {
            _shownMeasures = Measures.All;
            UnitShow.Refresh();
        }

        Build();

        // ИЗМЕРИТЕЛЬ У НАС ДРУГОЙ (замечено пользователем: у контрагента «Рожь» весовая, а в
        // документе — количество; число тихо ложилось в запертую ячейку и уходило в ответ
        // как есть). Число из документа в таком поле не показываем, а просим вписать своё —
        // сразу, с курсором в открытом поле измерителя.
        if (_measureMismatches.Count > 0)
        {
            var first = _measureMismatches[0];
            CurrentIndex = first.Index;
            ActiveTab = first.Tab;
            // Это пояснение данных извещения, а не ошибка набранного пользователем
            // числа: правило «сначала только мигание» не должно скрывать причину.
            FieldErrorGate.Disarm();
            _dialog.ShowMessage(string.Join(" ", _measureMismatches.Select(x => x.Message)));
            FieldFocus.RequestWithFlash(first.Field, error: true);
        }
    }

    /// <summary>Числа документа, не вписанные из-за другого измерителя названия у нас (см. SetNumber).</summary>
    private readonly List<(int Index, int Tab, FieldEntry? Field, string Message)> _measureMismatches = new();

    /// <summary>
    /// Вписать число образца или документа в поле измерителя. Поле ЗАПЕРТО (измеритель
    /// названия у нас другой — см. LockMeasure) — не вписываем: 40 штук и 40 килограммов не
    /// одно и то же, и подменять одно другим нельзя. Запоминаем, чтобы спросить человека.
    /// </summary>
    private void SetNumber(ObservableCollection<FieldEntry> record, int index, int tab, string fieldName,
        string text, string name)
    {
        var field = Field(record, fieldName);
        if (field is null)
        {
            return;
        }

        if (text.Length > 0 && field.IsReadOnly)
        {
            var open = Measures.All
                .Select(m => Field(record, m.Field))
                .FirstOrDefault(f => f is { IsReadOnly: false });
            _measureMismatches.Add((index, tab, open, AL.Services.Lang.F(
                "«{0}»: в извещении указано {1} ({2}), а у вас это {3} объект – впишите {4}.",
                name, MeasureWord(fieldName), text, KindWord(open?.Name), MeasureWord(open?.Name))));
            return;
        }

        field.Value = text;
    }

    /// <summary>Измеритель по имени числового поля (null — не числовое поле).</summary>
    private static Measure? MeasureOfField(string? fieldName) => Measures.ByShortOrField(fieldName);

    /// <summary>Имя показателя в винительном падеже: «впишите массу» (у перечня измерителей падежей нет).</summary>
    private static string MeasureWord(string? fieldName) => MeasureOfField(fieldName)?.Field switch
    {
        "Количество" => "количество",
        "Масса" => "массу",
        "Номинал" => "номинал",
        "Объём" => "объём",
        "Длина" => "длину",
        "Площадь" => "площадь",
        _ => "величину"
    };

    private static string KindWord(string? fieldName) => MeasureOfField(fieldName)?.Word ?? "иной";

    /// <summary>
    /// Число для поля окна: пусто либо ноль — пустая строка; целое у штучного, до двух знаков у
    /// денежного, до четырёх у прочих (как хранит база).
    /// </summary>
    private static string NumberText(decimal? value, Measure m)
        => value is { } v && v != 0m
            ? v.ToString(m.IsInteger ? "0" : m.IsMoney ? "0.##" : "0.####", CultureInfo.CurrentCulture)
            : string.Empty;

    /// <summary>Показывать сторону получения (в передаче её нет).</summary>
    public bool ShowReceiveSide => !_oneWay;

    /// <summary>
    /// ОКНА ВВОДА ПО НАЗВАНИЯМ — ПО СТАНДАРТУ ОКОН ОПЕРАЦИЙ (замечено пользователем, 11.09.2026): пара
    /// ярлыков «Было»/«Станет». Получение и взятие в долг — «Было» пустой (этих объектов у нас не было)
    /// и «Станет» с получаемыми, как в «Добавить»; передача и одалживание — «Было» с отдаваемыми и
    /// «Станет» пустой (их у нас не станет), как в «Передать» с выбранными объектами. У обмена обе
    /// стороны свои.
    /// </summary>
    public bool ShowEmptyBefore => _oneWay && _receive;

    /// <summary>Пустой ярлык «Станет» — у передачи и одалживания.</summary>
    public bool ShowEmptyAfter => _oneWay && !_receive;

    /// <summary>Полоса верхних ярлыков видна: у обмена две стороны, у прочих — пара «Было»/«Станет».</summary>
    public bool ShowObjectTabs => ShowReceiveSide || ShowEmptyBefore || ShowEmptyAfter;

    /// <summary>Открыт пустой ярлык («Было» либо «Станет»), а не ярлык объектов.</summary>
    private bool _emptyOpen;

    // Порядок ярлыков в разметке: 0 — пустой «Было», 1 — объекты (отдаваемые либо получаемые),
    // 2 — «Станет» обмена, 3 — пустой «Станет». Лишние у каждого окна свёрнуты и не выбираются.
    private const int EmptyBeforeIndex = 0;
    private const int EmptyAfterIndex = 3;

    /// <summary>
    /// Индекс ВЕРХНЕГО TabControl. Ярлыки объектов сдвинуты на единицу относительно
    /// <see cref="ActiveTab"/>: первым в разметке стоит пустой «Было».
    /// </summary>
    public int ObjectTabIndex
    {
        get => _emptyOpen ? (ShowEmptyBefore ? EmptyBeforeIndex : EmptyAfterIndex) : ActiveTab + 1;
        set
        {
            if ((value == EmptyBeforeIndex && ShowEmptyBefore) || (value == EmptyAfterIndex && ShowEmptyAfter))
            {
                _emptyOpen = true;
            }
            else if (value is 1 or 2)
            {
                _emptyOpen = false;
                ActiveTab = value - 1;
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowObjectToolbar));
        }
    }

    /// <summary>
    /// ПАНЕЛЬ ПОД ТАБЛИЦЕЙ ОБЪЕКТОВ (переключатель вида, плюс, корзина, листание) — ТОЛЬКО У
    /// ЯРЛЫКА ОБЪЕКТОВ (решение пользователя, 23.09.2026; тест 85). На пустом «Было» получения
    /// (и пустом «Станет» передачи) переключать и листать нечего: переключатель там ничего не
    /// менял, а стрелки лишь притухали.
    /// </summary>
    public bool ShowObjectToolbar => !_emptyOpen;

    public IShellHost Shell => _shell;

    /// <summary>Индекс ярлыка ВЕРХНИХ вкладок (объекты).</summary>
    [ObservableProperty]
    private int _activeTab;

    /// <summary>
    /// Индекс ярлыка НИЖНИХ вкладок (свойства).
    ///
    /// ⚠️ У ОБМЕНА ЭТО ОДИН И ТОТ ЖЕ ЯРЛЫК, У ВЗЯТИЯ В ДОЛГ — РАЗНЫЕ. В обмене вкладки идут
    /// парами («Было»/«Отдаём», «Станет»/«Получаем»), и переключать их порознь незачем. А в
    /// долге верхняя таблица ОДНА (возвращают то же, что взяли), нижних же две — «Получение» и
    /// «Передача». Общий индекс тогда уводил бы верхнюю на несуществующий ярлык, и таблица
    /// объектов пустела бы при переходе к сроку возврата.
    /// </summary>
    [ObservableProperty]
    private int _activeOpTab;

    partial void OnActiveTabChanged(int value)
    {
        if (ShowReceiveSide)
        {
            ActiveOpTab = value;
        }

        // Переход на ярлык объектов (в том числе курсором на ошибку) уводит с пустого ярлыка.
        _emptyOpen = false;
        OnPropertyChanged(nameof(ObjectTabIndex));
        OnPropertyChanged(nameof(ShowObjectToolbar));
    }

    partial void OnActiveOpTabChanged(int value)
    {
        if (ReturnOnly && value != 0)
        {
            ActiveOpTab = 0;   // ярлык один
            return;
        }

        if (ShowReceiveSide)
        {
            ActiveTab = value;
        }
    }

    /// <summary>
    /// ГЛАВА ПОМОЩИ (решение пользователя, 19.09.2026, тест 66): окно перекрывает шапку главного
    /// окна вместе с её значком, поэтому значок у него свой. Глава – своего действия.
    /// </summary>
    public string HelpTopic => AddsObjects ? "Добавить" : _lend || _borrow || _receive && DeferWrite ? "Обмен"
        : _receive ? "Принять"
        : _transfer || _oneWay ? "Отправить"
        : "Обмен";

    public bool FromNotice { get; init; }

    public string HeaderText => AddsObjects ? "2. Добавить объекты" : CorrectionOperationId.HasValue ? "2. Исправить" : ReturnOnly
        ? AL.Services.Lang.T("3. Взять в долг – срок возврата")
        : _lend
        ? AL.Services.Lang.T("2. Одолжить – вписать объект")
        : _borrow
        ? AL.Services.Lang.T("2. Взять в долг – вписать объект")
        // ТРЕТЬЕ ОКНО ОБМЕНА (без синхронизации: выбор → наша половина → получение) — номер 3;
        // само «Получить» из «Передать/Получить» — второе окно (замечено пользователем).
        : _receive && DeferWrite
        ? AL.Services.Lang.T("3. Получить (в рамках обмена)")
        : _receive && ReceiveMenu && Next == ReceiveNext.Exchange
        ? AL.Services.Lang.T("2. Получить (в рамках обмена)")
        : _receive && FromNotice
        ? AL.Services.Lang.T("2. Получить – вписать объект")
        : _receive
        ? AL.Services.Lang.T("2. Получить")
        : _oneWay
            ? AL.Services.Lang.T("2. Передать")
            : AL.Services.Lang.T("3. Обменяться – вписать объекты");

    private string ReceiveCounterpartyName => _allowCounterpartyChange
        ? _receivedCounterpartyName
        : _counterpartyName;

    public string CommitText
        // ⚠️ ОБМЕН БЕЗ СИНХРОНИЗАЦИИ ЗАВЕРШАЕТСЯ ЗДЕСЬ (решение пользователя): предыдущее окно
        // только собрало отданное, а записывается всё разом отсюда — и кнопка называет то, что
        // и вправду произойдёт.
        => AddsObjects ? "Добавить" : CorrectionOperationId.HasValue ? "Исправить" : FinalCommit ? "Выполнить"
        : TransferMenu || ReceiveMenu ? ActionChoices.First(c => c.Kind == Next).Text
        : ContinueExchange ? "Дальше"
        : DeferWrite ? "Обменять"
        : _lend ? "Одолжить"
        : _borrow ? "Взять в долг"
        : _receive ? "Получить"
        : _oneWay ? "Передать" : "Обменяться";

    /// <summary>
    /// Ярлык верхней таблицы отдаваемого объекта. В обмене их два («Было» → «Станет»),
    /// и пара говорит сама за себя; в односторонней передаче ярлык один, и «Было» без
    /// «Станет» читается непонятно — поэтому там он назван прямо.
    /// </summary>
    public string GiveObjectHeader => ShowEmptyBefore ? "Станет" : "Было";

    /// <summary>Заголовки нижних таблиц свойств (по операции на сторону).</summary>
    public string GiveOpHeader => ReturnOnly ? "Передача" : _borrow ? "Получение" : _lend ? "Передача"
        : _oneWay ? "Свойства операции" : "Отдаём";

    /// <summary>
    /// Вторая нижняя таблица. У обмена это «Получаем» — свойства встречной операции; у взятия
    /// в долг «ПЕРЕДАЧА»: возврат долга есть передача вещи, и с нашей стороны он так и
    /// называется (замечено пользователем). Там задают СРОК, к которому вещь придётся отдать.
    /// </summary>
    public string ReceiveOpHeader => _borrow ? "Передача" : _lend ? "Получение" : "Получаем";

    /// <summary>
    /// Показывать ли ВТОРУЮ НИЖНЮЮ таблицу. У обмена она идёт в паре со второй верхней; у
    /// взятия в долг и одалживания верхняя одна (возвращают то же, что взяли), а нижних две:
    /// у передачи и у возврата свои моменты.
    /// </summary>
    public bool ShowSecondOpSide => !ReturnOnly && (ShowReceiveSide || _borrow || _lend);

    /// <summary>
    /// ВЗЯТЬ В ДОЛГ ПОСЛЕ ОКНА ПОЛУЧЕНИЯ (решение пользователя, 27.10.2026): получение оформлено в предыдущем окне (его свойства –
    /// <see cref="ReceivedSide"/>, «Работа выполнена» – <see cref="ReceivedWork"/>), здесь одна нижняя таблица – «Передача» (срок
    /// возврата), как в окне обмена.
    /// </summary>
    public ExchangeSideInput? ReceivedSide
    {
        get => _receivedSide;
        init
        {
            _receivedSide = value;
            _activeOpTab = 0;
        }
    }

    private readonly ExchangeSideInput? _receivedSide;

    public double ReceivedWork { get; init; }

    internal int? ReceivedToolId { get; init; }

    private bool ReturnOnly => _borrow && _receivedSide is not null;

    /// <summary>Таблица единственного (первого) ярлыка: при <see cref="ReturnOnly"/> – «Передача».</summary>
    public ObservableCollection<FieldEntry> FirstOpFields => ReturnOnly ? ReceiveOpFields : GiveOpFields;

    /// <summary>Итоговое окно цепочки «Добавить» – кнопка «Выполнить».</summary>
    public bool FinalCommit { get; init; }

    /// <summary>
    /// ОКНО ТОЛЬКО СОБИРАЕТ, НО НЕ ПИШЕТ. Так работает второе окно обмена без синхронизации:
    /// первое собрало отданное, это собирает полученное, а пишет их ОДНОЙ транзакцией тот, кто
    /// оба окна открыл (см. IReferenceRepository.ExchangeWithoutSync). Передумать человек
    /// вправе до самого конца — до тех пор в базе не появляется ничего.
    /// </summary>
    public bool DeferWrite { get; init; }
    public bool ContinueExchange { get; init; }

    public string TemplateName { get; set; } = string.Empty;
    internal TemplateSaving.Pending DeferredTemplate { get; set; } = TemplateSaving.Pending.None;

    /// <summary>
    /// ПОЛУЧЕНИЕ ИЗ «ДОБАВИТЬ» С СУБЪЕКТОМ (задание пользователя, 27.10.2026): кнопка выполнения – кнопка-список «Получить»,
    /// «Обменять», «Взять в долг» (<see cref="Next"/>). «Получить» пишет, как прежде; «Обменять» и «Взять в долг» только собирают
    /// вписанное (<see cref="CollectedItems"/>, <see cref="CollectedSamples"/>) – дальше ведёт зовущий (ReceiveFlow).
    /// </summary>
    private bool _receiveMenu;
    public bool ReceiveMenu
    {
        get => _receiveMenu;
        init
        {
            _receiveMenu = value;
            if (value) _next = UserSettings.Current.GetViewMode("Execution.ReceiveChoice", 0) == (int)ReceiveNext.Exchange
                ? ReceiveNext.Exchange : ReceiveNext.Receive;
        }
    }

    public bool AddsObjects => ReceiveMenu && _allowCounterpartyChange && !DeferWrite
        && !CorrectionOperationId.HasValue && _receivedCounterpartyName.Length == 0;

    private bool _transferMenu;
    public bool TransferMenu
    {
        get => _transferMenu;
        init
        {
            _transferMenu = value;
            if (value) Next = UserSettings.Current.GetViewMode("Execution.TransferChoice", 0) == (int)GiveKind.Exchange
                ? ReceiveNext.Exchange : ReceiveNext.Receive;
        }
    }
    public bool ShowsReceiveMenu => TransferMenu || (ReceiveMenu && !AddsObjects);
    public IReadOnlyList<(ReceiveNext Kind, string Text)> ActionChoices => TransferMenu
        ? new[] { (ReceiveNext.Receive, "Передать"), (ReceiveNext.Exchange, "Обменять") } : NextChoices;

    partial void OnNextChanged(ReceiveNext value)
    {
        if (ReceiveMenu && value is ReceiveNext.Receive or ReceiveNext.Exchange)
        {
            UserSettings.Current.SetViewMode("Execution.ReceiveChoice", (int)value);
            UserSettings.Current.Save();
        }
        if (!TransferMenu) return;
        UserSettings.Current.SetViewMode("Execution.TransferChoice", (int)(value == ReceiveNext.Exchange ? GiveKind.Exchange : GiveKind.Transfer));
        UserSettings.Current.Save();
        _oneWay = value != ReceiveNext.Exchange;
        _transfer = _oneWay;
        _labourHost?.Remove(Labour.Field);
        _labourHost = _oneWay ? GiveOpFields : ReceiveOpFields;
        Labour.AddTo(_labourHost, _oneWay ? 11 : 12, _repo);
        ObjectTabIndex = 1;
        // Не перепривязывать таблицы объектов и их столбцы при смене варианта кнопки.
        OnPropertyChanged(nameof(ShowReceiveSide));
        OnPropertyChanged(nameof(ShowEmptyBefore));
        OnPropertyChanged(nameof(ShowEmptyAfter));
        OnPropertyChanged(nameof(ShowObjectTabs));
        OnPropertyChanged(nameof(GiveObjectHeader));
        OnPropertyChanged(nameof(GiveOpHeader));
        OnPropertyChanged(nameof(ShowSecondOpSide));
        OnPropertyChanged(nameof(HelpTopic));
    }

    /// <summary>Что делать с вписанным (выбор кнопки-списка при <see cref="ReceiveMenu"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CommitText), nameof(HeaderText))]
    private ReceiveNext _next = ReceiveNext.Receive;

    /// <summary>Пункты кнопки-списка.</summary>
    public static IReadOnlyList<(ReceiveNext Kind, string Text)> NextChoices { get; } = new[]
    {
        (ReceiveNext.Receive, "Получить"),
        (ReceiveNext.Exchange, "Обменять"),
        // «Взять в долг» снят (решение пользователя, 28.10.2026): то же – через «Обменять», да ещё с процентами. Ветка Borrow в коде осталась.
    };

    /// <summary>Вписанное как образцы следующего окна («Взять в долг»): названия, числа, свойства названия.</summary>
    public IReadOnlyList<Sample>? CollectedSamples { get; private set; }

    /// <summary>Собрать образцы следующего окна из вписанного.</summary>
    private IReadOnlyList<Sample> SamplesOf(IReadOnlyList<PlannedExchangeItem> items)
    {
        var result = new List<Sample>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var props = i < _giveRecords.Count
                ? PropertyFields(_giveRecords[i]).Where(f => !string.IsNullOrWhiteSpace(f.Value))
                    .GroupBy(f => f.Name).ToDictionary(g => g.Key, g => g.First().Value)
                : new Dictionary<string, string>();
            result.Add(Sample.Of(items[i].Name, items[i].Amounts) with { Traits = items[i].Traits, Properties = props });
        }

        return result;
    }

    // ==================== ВИД: ТАБЛИЦА / ФОРМА ====================
    //
    // ⚠️ ОБА ВИДА ЕСТЬ ВО ВСЕХ ОКНАХ ОПЕРАЦИЙ, А ЗДЕСЬ НЕ БЫЛО (замечено пользователем).
    // Окно ручного ввода — тоже окно операции, и общего устройства ему держаться так же, как
    // прочим: переключатель первым в нижней панели, ярлыки и кнопки на своих местах.
    //
    // ТАБЛИЦА — ТА ЖЕ ФОРМА, ПОВЁРНУТАЯ НАБОК: поля становятся столбцами (см. FieldTable), а
    // правка идёт в те же самые FieldEntry — вписанное в одном виде тут же видно в другом.
    //
    // ЛИСТАНИЕ — КАК В «ИЗМЕНИТЬ» И «ПЕРЕДАТЬ» (решение пользователя): панель с корзиной и
    // стрелками стоит всегда, а на единственном объекте её кнопки притухают. Прежде панель
    // появлялась лишь после плюса, и окно с несколькими объектами выглядело иначе, чем с одним.

    private const string ViewModeKey = "op:exchange:manual";

    /// <summary>Вид: форма (по умолчанию) либо таблица.</summary>
    [ObservableProperty]
    private bool _isFormMode;

    public bool ShowsForm => IsFormMode;

    public bool ShowsTable => !IsFormMode;

    partial void OnIsFormModeChanged(bool value)
    {
        UserSettings.Current.SetFormMode(ViewModeKey, value);
        OnPropertyChanged(nameof(ShowsForm));
        OnPropertyChanged(nameof(ShowsTable));
        OnPropertyChanged(nameof(HighlightObjectCount));
    }

    /// <summary>Строка таблицы отдаваемого (получаемого) объекта — одна, см. выше.</summary>
    public ObservableCollection<FieldTableRow> GiveRows { get; } = new();

    /// <summary>Строка таблицы получаемого объекта в двустороннем обмене.</summary>
    public ObservableCollection<FieldTableRow> ReceiveRows { get; } = new();

    /// <summary>Что собрано окном при <see cref="DeferWrite"/> (null — не собрано).</summary>
    public IReadOnlyList<PlannedExchangeItem>? CollectedItems { get; private set; }

    /// <summary>Свойства операции, собранные окном при <see cref="DeferWrite"/>.</summary>
    public ExchangeSideInput? CollectedSide { get; private set; }

    /// <summary>Контрагент, выбранный для получения в этом окне (null — сохранён выбор первого окна).</summary>
    public int? CollectedCounterpartyId { get; private set; }

    // ==================== НЕСКОЛЬКО ОБЪЕКТОВ В ОДНОМ ОКНЕ ====================
    //
    // ⚠️ ОДОЛЖИТЬ (ПОЛУЧИТЬ, ПЕРЕДАТЬ) НЕСКОЛЬКО ВЕЩЕЙ — ОБЫЧНОЕ ДЕЛО (решение пользователя).
    // Прежде окно описывало ровно один объект, и вписать вторую вещь той же операцией было
    // нельзя — приходилось повторять всю операцию заново.
    //
    // Каждый объект — СВОЙ набор полей; форма показывает набор ТЕКУЩЕГО, таблица — все разом,
    // по строке на объект. Листание, «ещё один» и корзина ходят по одному и тому же счётчику:
    // стороны «Было» и «Станет» идут парами, и второй объект у них общий по счёту.

    private readonly List<ObservableCollection<FieldEntry>> _giveRecords = new();
    private readonly List<ObservableCollection<FieldEntry>> _takeRecords = new();

    /// <summary>Который объект показывает форма.</summary>
    [ObservableProperty]
    private int _currentIndex;

    partial void OnCurrentIndexChanged(int value)
    {
        OnPropertyChanged(nameof(GiveFields));
        OnPropertyChanged(nameof(ReceiveFields));
        OnPropertyChanged(nameof(ShownGiveFields));
        OnPropertyChanged(nameof(ShownReceiveFields));
        RefreshRecordState();
    }

    /// <summary>
    /// ОБОДОК СЧЁТЧИКА МИГАЕТ, когда в форме показан один из нескольких объектов — тот же
    /// приём, что в «Изменить» и «Передать» (ObjectCountBlink): в таблице все объекты видны
    /// разом, а в форме о прочих напоминает только счётчик.
    /// </summary>
    public bool HighlightObjectCount => IsFormMode && HasManyObjects;

    /// <summary>Отдаваемый объект: название (список справочника + новое) и одно числовое значение.</summary>
    public ObservableCollection<FieldEntry> GiveFields
        => _giveRecords[Math.Clamp(CurrentIndex, 0, _giveRecords.Count - 1)];

    /// <summary>Получаемый объект: название и одно числовое значение.</summary>
    public ObservableCollection<FieldEntry> ReceiveFields
        => _takeRecords[Math.Clamp(CurrentIndex, 0, _takeRecords.Count - 1)];

    /// <summary>
    /// Показываемые поля отдаваемого и получаемого объекта: в новом интерфейсе величин (05.10.2026) вместо полей измерителей –
    /// «Число» и «Единица измерения» (данные – прежние записи), иначе сами записи.
    /// </summary>
    public IList<FieldEntry> ShownGiveFields => Shown(GiveFields);

    public IList<FieldEntry> ShownReceiveFields => Shown(ReceiveFields);

    private bool _unitInput;
    private readonly Dictionary<ObservableCollection<FieldEntry>, UnitFieldSet> _unitSets = new();

    /// <summary>Связь «Фт» ↔ «Единица измерения» записей получаемого (новый интерфейс величин, 06.10.2026).</summary>
    private readonly Dictionary<ObservableCollection<FieldEntry>, FormatUnitLink> _unitLinks = new();

    private IList<FieldEntry> Shown(ObservableCollection<FieldEntry> record)
        => _unitSets.TryGetValue(record, out var set) ? set.Display : record;

    /// <summary>Строка таблицы использует тот же набор отображаемых полей, что и форма.</summary>
    private FieldTableRow TableRow(ObservableCollection<FieldEntry> record)
        => _unitSets.TryGetValue(record, out var set)
            ? new FieldTableRow(set.Display)
            : new FieldTableRow(record);

    /// <summary>Сколько объектов описано (не меньше одного).</summary>
    public int RecordCount => _giveRecords.Count;

    /// <summary>Объектов больше одного — тогда и только тогда есть что листать и что бросать.</summary>
    public bool HasManyObjects => RecordCount > 1;

    /// <summary>«2 / 5» — как во всех окнах Системы.</summary>
    public string PositionText => $"{CurrentIndex + 1} / {RecordCount}";

    /// <summary>Последний объект не выбрасывают: без него операции не станет (для отказа есть «Назад»).</summary>
    public bool CanDropRecord => HasManyObjects;

    internal System.Collections.IList[] RestoreLists => new System.Collections.IList[] { _giveRecords, _takeRecords };

    internal void RefreshRestoredRows()
    {
        CurrentIndex = Math.Min(CurrentIndex, RecordCount - 1);
        OnCurrentIndexChanged(CurrentIndex);
        RefreshRecordState();
    }

    private void RefreshRecordState()
    {
        OnPropertyChanged(nameof(RecordCount));
        OnPropertyChanged(nameof(HasManyObjects));
        OnPropertyChanged(nameof(PositionText));
        OnPropertyChanged(nameof(CanDropRecord));
        OnPropertyChanged(nameof(HighlightObjectCount));

        // КНОПКИ ЛИСТАНИЯ ПРИТУХАЮТ, когда идти некуда: на первом объекте — «Первый» и
        // «Предыдущий», на последнем — «Следующий» и «Последний», на единственном — все.
        // Сами кнопки при этом на месте (образец: «Изменить»).
        FirstRecordCommand.NotifyCanExecuteChanged();
        PrevRecordCommand.NotifyCanExecuteChanged();
        NextRecordCommand.NotifyCanExecuteChanged();
        LastRecordCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Объекты добавляют и выбрасывают всегда.</summary>
    private bool CanEditRecords() => true;

    /// <summary>Добавить ещё один объект и встать на него: вписывать будут его.</summary>
    [RelayCommand(CanExecute = nameof(CanEditRecords))]
    private void AddRecord()
    {
        _giveRecords.Add(NewRecord(giving: true));
        _takeRecords.Add(NewRecord(giving: false));
        GiveRows.Add(TableRow(_giveRecords[^1]));
        ReceiveRows.Add(TableRow(_takeRecords[^1]));
        CurrentIndex = _giveRecords.Count - 1;
        RefreshRecordState();

        // КУРСОР — В ПЕРВОЕ ПОЛЕ НОВОГО ОБЪЕКТА, В ПРАВКУ (решение пользователя): тем же
        // механизмом, что ставит курсор на неладное значение (FieldFocus). Поле — той стороны,
        // чей ярлык открыт.
        FieldFocus.Request(Field(ActiveTab == 1 ? _takeRecords[^1] : _giveRecords[^1], FName));
    }

    /// <summary>Выбросить текущий объект из операции (последний не выбрасывается).</summary>
    [RelayCommand(CanExecute = nameof(CanEditRecords))]
    private void DropRecord()
    {
        if (!CanDropRecord)
        {
            return;
        }

        var at = Math.Clamp(CurrentIndex, 0, _giveRecords.Count - 1);
        _giveRecords.RemoveAt(at);
        _takeRecords.RemoveAt(at);
        GiveRows.RemoveAt(at);
        ReceiveRows.RemoveAt(at);
        CurrentIndex = Math.Min(at, _giveRecords.Count - 1);
        OnPropertyChanged(nameof(GiveFields));
        OnPropertyChanged(nameof(ReceiveFields));
        OnPropertyChanged(nameof(ShownGiveFields));
        OnPropertyChanged(nameof(ShownReceiveFields));
        RefreshRecordState();
    }

    /// <summary>
    /// ПОЛЕ ПОД КУРСОРОМ в форме (имя; null — курсор не на редактируемом поле). Ставит окно по
    /// текущей ячейке формы; нужно, чтобы при листании записей курсор шёл за записью
    /// (см. RefocusSameField).
    /// </summary>
    public string? FocusedFieldName { get; set; }

    /// <summary>
    /// КУРСОР ИДЁТ ЗА ЗАПИСЬЮ (решение пользователя): после листания — на одноимённое поле
    /// новой записи, в правку; оно недоступно — на первое редактируемое. Только в форме и только
    /// если курсор стоял на редактируемом поле.
    /// </summary>
    private void RefocusSameField()
    {
        if (!IsFormMode || FocusedFieldName is not { Length: > 0 } name)
        {
            return;
        }

        var record = ActiveTab == 1 ? ReceiveFields : GiveFields;
        var same = Field(record, name);
        var target = same is { IsReadOnly: false } ? same : record.FirstOrDefault(f => !f.IsReadOnly);
        if (target is not null)
        {
            FieldFocus.Request(target);
        }
    }

    private bool CanGoBackRecord() => CurrentIndex > 0;

    private bool CanGoForwardRecord() => CurrentIndex < RecordCount - 1;

    [RelayCommand(CanExecute = nameof(CanGoBackRecord))]
    private void FirstRecord()
    {
        CurrentIndex = 0;
        RefocusSameField();
    }

    [RelayCommand(CanExecute = nameof(CanGoBackRecord))]
    private void PrevRecord()
    {
        CurrentIndex = Math.Max(0, CurrentIndex - 1);
        RefocusSameField();
    }

    [RelayCommand(CanExecute = nameof(CanGoForwardRecord))]
    private void NextRecord()
    {
        CurrentIndex = Math.Min(RecordCount - 1, CurrentIndex + 1);
        RefocusSameField();
    }

    [RelayCommand(CanExecute = nameof(CanGoForwardRecord))]
    private void LastRecord()
    {
        CurrentIndex = RecordCount - 1;
        RefocusSameField();
    }

    /// <summary>Свойства операции ОТДАЧИ: время регистрации/операции, комментарий.</summary>
    public ObservableCollection<FieldEntry> GiveOpFields { get; } = new();

    /// <summary>Свойства операции ПОЛУЧЕНИЯ: время регистрации/операции, комментарий.</summary>
    public ObservableCollection<FieldEntry> ReceiveOpFields { get; } = new();

    /// <summary>Названия справочника для подсказки поля «Название» (один запрос на окно).</summary>
    private IReadOnlyList<string> _catalogNames = Array.Empty<string>();

    /// <summary>Названия валют (денежный формат по метке) — для эталона свойств, один запрос на окно.</summary>
    private IReadOnlyCollection<string>? _currencyCache;

    private IReadOnlyCollection<string> CurrencyNames
    {
        get
        {
            if (_currencyCache is null)
            {
                try { _currencyCache = _repo.GetCurrencyObjectNames(); }
                catch { _currencyCache = Array.Empty<string>(); }
            }

            return _currencyCache;
        }
    }

    /// <summary>
    /// НАБОР ПОЛЕЙ ОДНОГО ОБЪЕКТА. Объектов в окне бывает несколько, и у каждого набор свой:
    /// форма показывает набор текущего, таблица — все разом.
    ///
    /// <paramref name="giving"/> — сторона «Было»/«Получаем» (в одностороннем окне она
    /// единственная); false — сторона «Станет» двустороннего обмена.
    /// </summary>
    private ObservableCollection<FieldEntry> NewRecord(bool giving)
    {
        var fields = new ObservableCollection<FieldEntry>();

        // ПОЛУЧАЕМЫЙ ОБЪЕКТ — СО СВОЙСТВАМИ НАЗВАНИЯ (решение пользователя, 18.09.2026): как в
        // «Добавить», у нового названия Фт, Сч, Вщ задаёт человек выпадающим словарём, у
        // известного они из эталона и заперты. Стоят перед названием, как во всех окнах.
        if (giving && _receive)
        {
            var traits = new ObjectTraitFields();
            foreach (var t in traits.All)
            {
                fields.Add(t);
            }

            // Выбранный формат запирает числа — так же, как формат известного названия.
            traits.FormatChanged += () => LockMeasure(fields, Field(fields, FName)?.Value);
        }
        else
        {
            // ПЕРЕДАВАЕМЫЙ (И ОТДАВАЕМЫЙ В ОБМЕНЕ) – ТЕ ЖЕ СТОЛБЦЫ ЗНАЧКОВ, ЧТО ВЕЗДЕ (просьба пользователя, 06.10.2026): «Фт», «Сч»,
            // «Вщ» по эталону названия, только показ (свойства задаёт тот, кто объект заводил).
            var shown = new ObjectTraitFields { Editable = false };
            foreach (var t in shown.All)
            {
                fields.Add(t);
            }
        }

        fields.Add(new FieldEntry { Name = FName, Suggestions = _catalogNames });

        // СВОЙСТВА НАЗВАНИЯ — СРАЗУ ЗА НАЗВАНИЕМ, ДО ЧИСЕЛ: тот же порядок, что во всех окнах
        // Системы (см. ManualDepartureViewModel.Build).
        foreach (var f in _catalog.BuildFields(null))
        {
            fields.Add(f);
        }

        // Числовые поля — по одному на измеритель, в порядке перечня (К, М, Н, О, Д, П).
        foreach (var m in _shownMeasures)
        {
            fields.Add(new FieldEntry { Name = m.Field });
        }

        // ⚠️ У ПОЛУЧЕНИЯ ТРУД ИЗВЕСТЕН: он равен нулю. Вложенный труд с вещью не переходит
        // (правило «в») — он остался у того, кто его вложил. Знак вопроса тут был бы неправдой:
        // «неизвестно» и «ноль» — разные вещи, и путать их нельзя.
        if (giving && _receive)
        {
            AddZeroWorkField(fields);
        }
        else
        {
            AddWorkField(fields);
        }

        var counterpartyField = new FieldEntry
        {
            Name = "Контрагент", Value = PlannedParty(giving),
            IsReadOnly = true, IsObjectLevel = true
        };

        fields.Add(counterpartyField);

        // Измеритель задаёт название — следим за ним с самого начала (см. LockMeasure).
        TrackMeasure(fields);
        if (_unitInput)
        {
            // «ФТ» ↔ «ЕДИНИЦА ИЗМЕРЕНИЯ» (решение пользователя, 06.10.2026; общий механизм) – у получаемого объекта (у него
            // есть «Фт»): новое название – «???», единица ставит «Фт», «Фт» – единицу; «???» при записи – окно единиц.
            var traits = ObjectTraitFields.Of(fields);
            var set = new UnitFieldSet(fields, () => Field(fields, FName)?.Value, withNew: traits is { Editable: true });
            _unitSets[fields] = set;
            if (FormatUnitLink.Attach(traits is { Editable: true } ? traits : null, set.Unit, () => Field(fields, FName)?.Value, set.RebuildItems) is { } link)
            {
                _unitLinks[fields] = link;
            }
        }

        if (giving && _receive && !_borrow) ActionPriceFields.Attach(fields, _repo, _unitSets.TryGetValue(fields, out var priceUnits) ? priceUnits.Unit : null);
        return fields;
    }

    private string PlannedParty(bool giving)
    {
        // Отдаваемое показано на «Было»: будущий срок не добавляет ему контрагента.
        if (giving && !_receive) return string.Empty;
        var fields = giving ? GiveOpFields : ReceiveOpFields;
        return TryParseDate(Field(fields, FOpTime)?.Value ?? "", out var op)
            && TryParseDate(Field(fields, FRegTime)?.Value ?? "", out var reg) && op > reg
            ? giving && _receive ? _receivedCounterpartyName : _counterpartyName : string.Empty;
    }

    private void UpdatePlannedParties()
    {
        foreach (var record in _giveRecords)
            if (Field(record, "Контрагент") is { } field) field.Value = PlannedParty(true);
        foreach (var record in _takeRecords)
            if (Field(record, "Контрагент") is { } field) field.Value = PlannedParty(false);
    }

    private IReadOnlyList<string> CounterpartySuggestions()
        => _counterpartySuggestions ??= ObjectCounterpartyField.Suggestions(_repo);

    private void OnReceivedCounterpartyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_syncingCounterparty || e.PropertyName != nameof(FieldEntry.Value)
            || sender is not FieldEntry changed)
        {
            return;
        }

        var wasAdding = AddsObjects;
        _receivedCounterpartyName = ObjectCounterpartyField.ReadName(changed.Value);
        _syncingCounterparty = true;
        try
        {
            foreach (var record in _giveRecords)
            {
                var field = Field(record, "Контрагент");
                if (field is not null && !ReferenceEquals(field, changed))
                {
                    field.Value = PlannedParty(true);
                }
            }
        }
        finally
        {
            _syncingCounterparty = false;
        }

        OnPropertyChanged(nameof(HeaderText));
        if (wasAdding != AddsObjects)
        {
            if (AddsObjects)
                Next = ReceiveNext.Receive;

            ObjectCounterpartyField.UpdateReceiptDefaults(GiveOpFields, receiving: !AddsObjects);

            OnPropertyChanged(nameof(AddsObjects));
            OnPropertyChanged(nameof(ShowsReceiveMenu));
            OnPropertyChanged(nameof(CommitText));
            OnPropertyChanged(nameof(HelpTopic));
        }
    }

    private bool TryGetReceiveCounterpartyId(int subjectId, out int counterpartyId)
    {
        counterpartyId = _counterpartyId;
        if (!_allowCounterpartyChange)
        {
            return true;
        }

        var field = Field(GiveOpFields, "Отправитель");
        var name = ObjectCounterpartyField.ReadName(_receivedCounterpartyName);
        var found = name.Length == 0 ? null : _repo.FindId("Справочник субъектов", "Имя", name);
        if (found is null or DBNull)
        {
            return Fail("Выберите контрагента из списка.", field);
        }

        counterpartyId = Convert.ToInt32(found);
        if (counterpartyId == subjectId || _repo.IsOwnSubject(counterpartyId))
        {
            return Fail("Получить объекты можно только от «чужого» контрагента или работника.", field);
        }

        return true;
    }

    private void Build()
    {
        try { _catalogNames = _repo.GetObjectCatalogNames(); }
        catch { _catalogNames = Array.Empty<string>(); }

        // ПО ОБЪЕКТУ НА КАЖДЫЙ ОБРАЗЕЦ, И ПЕРВЫЙ ОБЪЕКТ ЕСТЬ ВСЕГДА: без него операции не
        // бывает. Выделили в первом окне несколько строк — все они и загружаются, как в
        // «Изменить» и «Передать» (решение пользователя).
        var count = Math.Max(1, _samples.Count);
        _isFormMode = count == 1 || UserSettings.Current.GetFormMode(ViewModeKey, fallback: true);
        for (var i = 0; i < count; i++)
        {
            _giveRecords.Add(NewRecord(giving: true));
            _takeRecords.Add(NewRecord(giving: false));
            GiveRows.Add(TableRow(_giveRecords[i]));
            ReceiveRows.Add(TableRow(_takeRecords[i]));
        }

        // ОБРАЗЦЫ: название и числа списаны с выбранных объектов (решение пользователя).
        // Привязки к ним нет и быть не может — приходит-то чужая вещь; это просто заготовка,
        // чтобы не набирать руками то, что уже есть на экране.
        for (var i = 0; i < _samples.Count; i++)
        {
            var sm = _samples[i];
            SetValue(_giveRecords[i], FName, sm.Name);

            // ИЗ ПОЛУЧЕННОГО ИЗВЕЩЕНИЯ (12.10.2026): свойства названия и пользовательские свойства – в открытые поля (у
            // нового названия); известное название их запирает своими.
            if (ObjectTraitFields.Of(_giveRecords[i]) is { Editable: true } traits)
            {
                if (sm.Traits.Format != ObjectTraits.Unknown && !traits.Format.IsReadOnly)
                {
                    traits.Format.IconValue = sm.Traits.Format;
                }

                if (sm.Traits.Structure != ObjectTraits.Unknown && !traits.Structure.IsReadOnly)
                {
                    traits.Structure.IconValue = sm.Traits.Structure;
                }

                if (sm.Traits.Matter != ObjectTraits.Unknown && !traits.Matter.IsReadOnly)
                {
                    traits.Matter.IconValue = sm.Traits.Matter;
                }
            }

            if (sm.Properties is { Count: > 0 } props)
            {
                foreach (var pf in PropertyFields(_giveRecords[i]))
                {
                    if (!pf.IsReadOnly && props.TryGetValue(pf.Name, out var value))
                    {
                        pf.Value = value;
                    }
                }
            }

            var amounts = sm.Amounts;
            foreach (var m in Measures.All)
            {
                SetNumber(_giveRecords[i], i, 0, m.Field, NumberText(amounts[m], m), sm.Name);
            }
        }

        var now = AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture);

        // Умолчание комментария берётся по НОМЕРУ операции: 11 — «Передать», 12 — «Обменять».
        // ⚠️ УМОЛЧАНИЯ — ТОЙ ОПЕРАЦИИ, КОТОРАЯ БУДЕТ ЗАПИСАНА (замечено пользователем).
        // У ПОЛУЧЕНИЯ умолчание своей стороны: «Получили», а не «Передали» (см. OperationVerbs).
        var opNumber = _receive ? AL.Services.OperationVerbs.Mirror(AL.Services.OperationVerbs.Transfer)
            : _lend || _borrow ? 13 : _oneWay ? 11 : 12;
        AddOpFields(GiveOpFields, now, opNumber);
        AddOpFields(ReceiveOpFields, now, opNumber);

        // СВОЙСТВА ОПЕРАЦИИ И СВОЕЙ ФАЗЫ (ошибка пользователя, 20.10.2026: их не было вовсе) – как в окне сделки по объектам:
        // у каждой таблицы своя операция; фаза – своя (у получения и взятия в долг первая таблица – приход, вторая – расход;
        // у передачи, обмена и одалживания – наоборот). Умолчания – по действию.
        var action = _borrow ? 25 : _receive ? 22 : _lend ? 13 : _oneWay ? 11 : 12;
        AddPropertyFields(GiveOpFields, action, isExpense: !_receive);
        AddPropertyFields(ReceiveOpFields, action, isExpense: _receive);

        if (!_borrow && !_lend)
        {
            var party = new FieldEntry
            {
                Name = _receive ? "Отправитель" : "Получатель",
                IsCounterpartyChoice = true,
                Value = _receive ? _receivedCounterpartyName : _counterpartyName,
                Suggestions = CounterpartySuggestions(),
                FieldGroup = _receive ? "phaseIncome" : "phaseExpense"
            };
            party.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(FieldEntry.Value)) return;
                if (_receive) OnReceivedCounterpartyChanged(party, e);
                else _counterpartyName = ObjectCounterpartyField.ReadName(party.Value);
                UpdatePlannedParties();
            };
            GiveOpFields.Add(party);
        }
        foreach (var field in GiveOpFields.Concat(ReceiveOpFields).Where(f => f.IsDate || f.Name == FRegTime))
            field.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(FieldEntry.Value)) UpdatePlannedParties(); };
        UpdatePlannedParties();

        // ВОЗВРАТ — СЛУЖЕБНАЯ ЗАПИСЬ, и комментарий у неё служебный: человек её не заказывал,
        // она следует из самого одалживания. Тот же текст, что у «Дать в долг» (операция 21).
        if (_borrow || _lend)
        {
            SetValue(ReceiveOpFields, FComment,
                AL.Services.OperationDefaults.ForService(21, "Авто-возврат",
                    "[Авто. Возврат одолженных объектов]"));
        }

        // «РАБОТА ВЫПОЛНЕНА» (решение пользователя, 04.10.2026) – в таблице стороны ПОЛУЧЕНИЯ: получение и взятие в
        // долг – их единственная операция, обмен и одалживание – «Получаем»/«Получение». У передачи и документов
        // (предложение, рассмотрение) строки нет.
        _labourHost = _receive || _borrow ? GiveOpFields
            : _lend || !_oneWay ? ReceiveOpFields
            // Передача (решение пользователя, 04.10.2026) – Рв на передаваемое.
            : _transfer ? GiveOpFields
            : null;
        if (_labourHost is not null)
        {
            Labour.AddTo(_labourHost, action, _repo);
        }
    }

    /// <summary>«Работа выполнена» – строка нижней таблицы стороны получения (см. выше).</summary>
    public LabourField Labour { get; } = new();

    /// <summary>Таблица, куда поставлена строка «Работа выполнена» (null – строки нет).</summary>
    private ObservableCollection<FieldEntry>? _labourHost;

    /// <summary>Прочитанное при записи Рв (для обмена без синхронизации его пишет зовущий – см. CollectedWork).</summary>
    private double _addedWork;

    /// <summary>Рв полученного, собранное при DeferWrite: зовущий пишет его после своей записи.</summary>
    public double CollectedWork => _addedWork;

    /// <summary>
    /// Вписанное Рв – на полученное сделкой: ОТКЛАДЫВАЕТСЯ ДО ЗАПИСИ и пишется в её транзакции (решение пользователя,
    /// 08.10.2026: все записи действия – одной транзакцией; прежде – отдельно после сделки). Звать перед записью сделки.
    /// </summary>
    private void StageReceivedWork(int subjectId)
        => _repo.StageReceivedWork(subjectId, _addedWork, ReturnOnly ? ReceivedToolId : LabourTool.EffectiveObjectId);

    // ==================== ОШИБКА → КУРСОР НА ОШИБОЧНОЕ ЗНАЧЕНИЕ ====================
    //
    // ОБЩЕЕ ПРАВИЛО (решение пользователя): одного сообщения мало — после него курсор должен
    // стоять на неладном значении, в правке, с выделенным значением. Модель ставит текущий
    // объект и ярлыки и называет поле (FieldFocus); ячейку открывает главное окно
    // (FieldFocusBehavior) — по всем таблицам на экране.

    /// <summary>Показать сообщение и попросить курсор в неладное поле. Всегда false — для «return Fail(…)».</summary>
    private bool Fail(string message, FieldEntry? field) => OperationInputFeedback.Fail(_dialog, message, field);

    /// <summary>Поле набора по имени (null — нет такого).</summary>
    private static FieldEntry? Field(ObservableCollection<FieldEntry> fields, string name)
        => fields.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// ЧИСЛОВОЕ ПОЛЕ, В КОТОРОЕ СТАВИТЬ КУРСОР при ошибке чисел: заполненное (оно и неладно)
    /// либо первое открытое для правки (измеритель названия запирает лишние — см. LockMeasure).
    /// </summary>
    private static FieldEntry? NumberField(ObservableCollection<FieldEntry> fields)
    {
        var numeric = Measures.All
            .Select(m => Field(fields, m.Field))
            .Where(f => f is not null && !f.IsReadOnly)
            .Select(f => f!)
            .ToList();

        return numeric.FirstOrDefault(f => f.Value.Trim().Length > 0) ?? numeric.FirstOrDefault();
    }

    /// <summary>Записать значение в поле набора, если такое поле есть.</summary>
    private static void SetValue(ObservableCollection<FieldEntry> fields, string name, string value)
    {
        var f = fields.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        if (f is not null)
        {
            f.Value = value;
        }
    }

    /// <summary>
    /// «Рв» — СПРАВОЧНО и со знаком вопроса, при включённом показе.
    ///
    /// Объект здесь ОПИСЫВАЕТСЯ вручную (название и числа), а находится он в базе уже при
    /// записи; сколько в нём вложенного труда — окну неизвестно, да и уйдёт с ним не весь
    /// труд, а доля, если передаётся часть. Пустая ячейка означала бы НОЛЬ — неправду.
    /// </summary>
    /// <inheritdoc />
    public void RefreshWorkTime()
    {
        var show = UserSettings.Current.ShowWorkTime;
        Labour.SetVisible(show);

        // ПО ВСЕМ ОБЪЕКТАМ ОКНА, а не только по показанному: настройку переключают при
        // открытом окне, и остальные наборы полей остались бы без строки «Рв».
        foreach (var record in _giveRecords)
        {
            WorkRow.Toggle(_repo, record, show,
                _receive ? string.Empty : AL.Data.WorkTimeRule.Unknown);
        }

        foreach (var record in _takeRecords)
        {
            WorkRow.Toggle(_repo, record, show, AL.Data.WorkTimeRule.Unknown);
        }
    }


    /// <summary>
    /// «Рв» = 0 — ДЛЯ ПОЛУЧЕНИЯ. Труд с вещью не переходит (правило «в»), так что величина
    /// известна и равна нулю; знак вопроса означал бы «неизвестно», а это неправда.
    /// </summary>
    private void AddZeroWorkField(ObservableCollection<FieldEntry> target)
    {
        if (!UserSettings.Current.ShowWorkTime)
        {
            return;
        }

        WorkRow.Add(_repo, target, string.Empty);   // Пв и Ов вместо Труда (18.10.2026)
    }

    /// <summary>
    /// ИЗМЕРИТЕЛЬ ЗАДАЁТ НАЗВАНИЕ, А НЕ ЧЕЛОВЕК (замечено пользователем). У объекта числовое
    /// свойство ровно одно, и принадлежит оно названию: «Песок» весят все и всегда. Стоило
    /// вписать известное базе название — два лишних поля запираются и очищаются, и обводка
    /// «правимого» сама встаёт на то единственное, которое у этого названия и бывает. Прежде
    /// окно держало открытыми все три, и отмечено оказывалось не то.
    ///
    /// Название НОВОЕ (базе неизвестно) — измерителя ещё нет, и задаёт его здесь человек: все
    /// три поля открыты, а тип определит то, которое он заполнит (см. TryReadNumbers).
    ///
    /// Правило и код — те же, что в «плановом выбытии» (ManualDepartureViewModel.LockMeasure).
    /// </summary>
    private void LockMeasure(ObservableCollection<FieldEntry> fields, string? name)
    {
        int? measure;
        try { measure = _repo.MeasureOfObjectName(name ?? string.Empty); }
        catch { measure = null; }

        // Формат, выбранный в строке «Фт» у нового названия, запирает числа так же (см. NewRecord). В НОВОМ ИНТЕРФЕЙСЕ
        // ВЕЛИЧИН – нет: единица другого формата его и меняет (FormatUnitLink, 06.10.2026), число одно.
        if (!_unitSets.ContainsKey(fields))
        {
            measure ??= ObjectTraitFields.Of(fields)?.Measure;
        }

        foreach (var mm in Measures.All)
        {
            var field = fields.FirstOrDefault(f => string.Equals(f.Name, mm.Field, StringComparison.OrdinalIgnoreCase));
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

            field.IsReadOnly = locked;
        }
    }

    /// <summary>Следить за названием: измеритель меняется вместе с ним.</summary>
    private void TrackMeasure(ObservableCollection<FieldEntry> fields)
    {
        var nameField = fields.FirstOrDefault(f =>
            string.Equals(f.Name, FName, StringComparison.OrdinalIgnoreCase));
        if (nameField is null)
        {
            return;
        }

        nameField.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.Value))
            {
                // Свойства названия — из справочника (заперты) либо для ввода (новое название).
                // БЕЗ СООБЩЕНИЯ (решение пользователя): вписанное в свойства известного
                // названия просто восстанавливается из справочника.
                _catalog.Adjust(nameField.Value, PropertyFields(fields), showMessage: false);
                ObjectTraitFields.Of(fields)?.SetEtalonForName(_repo, nameField.Value, CurrencyNames);
                LockMeasure(fields, nameField.Value);
            }
        };

        // И сразу: название могло прийти из образца (см. Sample) — тогда измеритель и
        // свойства известны ещё до того, как человек к окну прикоснулся.
        _catalog.Adjust(nameField.Value, PropertyFields(fields), showMessage: false);
        ObjectTraitFields.Of(fields)?.SetEtalonForName(_repo, nameField.Value, CurrencyNames);
        LockMeasure(fields, nameField.Value);
    }

    /// <summary>Строки-свойства названия в наборе полей объекта (см. ObjectCatalogFields.Group).</summary>
    private static IReadOnlyList<FieldEntry> PropertyFields(ObservableCollection<FieldEntry> fields)
        => fields.Where(f => f.FieldGroup == ObjectCatalogFields.Group).ToList();

    /// <summary>
    /// ЗАВЕСТИ НОВЫЕ НАЗВАНИЯ В СПРАВОЧНИКЕ — СО СВОЙСТВАМИ, до записи операции: сама запись
    /// заводит название голым (см. FindCatalogRefByName ?? InsertReturningId в репозитории), а
    /// найдя готовое, берёт его как есть. Известные названия не трогаются. false — не удалось.
    /// </summary>
    private bool EnsureCatalogRecords(IReadOnlyList<PlannedExchangeItem> give,
        IReadOnlyList<PlannedExchangeItem> take)
    {
        try
        {
            for (var i = 0; i < give.Count && i < _giveRecords.Count; i++)
            {
                _catalog.EnsureRecord(give[i].Name, PropertyFields(_giveRecords[i]));
            }

            if (!_oneWay)
            {
                for (var i = 0; i < take.Count && i < _takeRecords.Count; i++)
                {
                    _catalog.EnsureRecord(take[i].Name, PropertyFields(_takeRecords[i]));
                }
            }

            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось завести название в «Свойствах объектов». {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// «Рв» — СПРАВОЧНО и со знаком вопроса, при включённом показе (см. RefreshWorkTime).
    /// </summary>
    private void AddWorkField(ObservableCollection<FieldEntry> target)
    {
        if (!UserSettings.Current.ShowWorkTime)
        {
            return;
        }

        WorkRow.Add(_repo, target, AL.Data.WorkTimeRule.Unknown);   // Пв и Ов вместо Труда (18.10.2026)
    }

    private void AddOpFields(ObservableCollection<FieldEntry> target, string now, int opNumber)
    {
        target.Add(RegistrationClock.Track(new FieldEntry { Name = FRegTime, Value = now, IsReadOnly = true }));
        target.Add(new FieldEntry { Name = FOpTime, IsDate = true, Value = now });
        target.Add(new FieldEntry { Name = FComment, IsHidden = _repo.IsFieldHidden("Поля операции", "Комментарий"), Value = OperationDefaults.For(opNumber, FComment) });
    }

    /// <summary>Свойства операции и своей фазы – строками нижней таблицы стороны (20.10.2026).</summary>
    private void AddPropertyFields(ObservableCollection<FieldEntry> target, int action, bool isExpense)
    {
        foreach (var of in _repo.GetOperationFields())
        {
            target.Add(new FieldEntry
            {
                Name = of.Name, Value = OperationDefaults.For(action, of.Name), SourceFieldId = of.Id, FieldGroup = "operation",
                Suggestions = _repo.GetFieldSuggestions(of.Name, null)
            });
        }

        foreach (var pf in _repo.GetPhaseFields(isExpense))
        {
            target.Add(new FieldEntry
            {
                Name = AL.Data.PhaseFieldRule.Named(pf.Name, isExpense), Value = OperationDefaults.For(action, pf.Name),
                SourceFieldId = pf.Id, FieldGroup = isExpense ? "phaseExpense" : "phaseIncome",
                Suggestions = _repo.GetFieldSuggestions(pf.Name, isExpense)
            });
        }
    }

    /// <summary>Выполнить операцию. true — окно можно закрыть.</summary>
    public bool TryCommit()
    {
        if (!TextLengthRule.Validate(_dialog, _giveRecords.SelectMany(fields => fields),
                ShowReceiveSide ? _takeRecords.SelectMany(fields => fields) : Array.Empty<FieldEntry>(),
                GiveOpFields, ShowReceiveSide ? ReceiveOpFields : Array.Empty<FieldEntry>())) return false;
        using var tool = Labour.UseTool();
        // «???» – сперва единица (окно «Единицы измерения»); выбрана – запись идёт дальше (15.10.2026), «Назад» – остаёмся в окне.
        foreach (var (record, link) in _unitLinks)
        {
            if (_giveRecords.Contains(record) && link.ResolveNewUnit(_repo, _shell, _dialog))
            {
                return false;
            }
        }

        string Get(ObservableCollection<FieldEntry> src, string n) => src
            .FirstOrDefault(f => string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase))?.Value ?? string.Empty;

        // ЧИСЛО — ТОЛЬКО ИЗ ОТКРЫТОГО ПОЛЯ: запертое поле принадлежит чужому измерителю
        // (см. LockMeasure), и что бы в нём ни лежало, в запись оно идти не должно.
        string Num(ObservableCollection<FieldEntry> src, string n) => src
            .FirstOrDefault(f => string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase)) is { } f
            && !f.IsReadOnly ? f.Value : string.Empty;

        // Числа по всем измерителям в порядке перечня (см. TryReadNumbers).
        List<string?> Numbers(ObservableCollection<FieldEntry> src)
            => Measures.All.Select(m => (string?)Num(src, m.Field)).ToList();

        // ⚠️ ОБЪЕКТОВ БЫВАЕТ НЕСКОЛЬКО (решение пользователя): одолжить или получить две вещи
        // разом — обычное дело. Разбираем ВСЕ описанные, и на первом же неладном встаём, назвав
        // его номер: в форме виден один объект, и без номера человек не поймёт, о котором речь.
        //
        // Нормализуем как везде: обрезка/схлопывание пробелов, первая буква заглавная — иначе
        // «ромашка», «Ромашка » и «Ромашка» завели бы разные записи справочника.
        var giveItems = new List<PlannedExchangeItem>();
        var takeItems = new List<PlannedExchangeItem>();

        for (var i = 0; i < _giveRecords.Count; i++)
        {
            var at = _giveRecords.Count > 1 ? AL.Services.Lang.F(" (объект {0})", i + 1) : string.Empty;

            var giveName = TextNorm.Normalize(Get(_giveRecords[i], FName));
            var takeName = _oneWay ? string.Empty : TextNorm.Normalize(Get(_takeRecords[i], FName));
            if (giveName.Length == 0 || (!_oneWay && takeName.Length == 0))
            {
                CurrentIndex = i;
                ActiveTab = giveName.Length == 0 ? 0 : 1;
                return Fail((_lend
                    ? "Впишите название одалживаемого объекта."
                    : _borrow
                    ? "Впишите название объекта, взятого в долг."
                    : _receive
                    ? "Впишите название полученного объекта."
                    : _oneWay
                        ? "Впишите название передаваемого объекта."
                        : "Впишите название и отдаваемого («Было»), и получаемого («Станет») объекта.") + at,
                    Field(giveName.Length == 0 ? _giveRecords[i] : _takeRecords[i], FName));
            }

            if (!TryReadMagnitude(Numbers(_giveRecords[i]), out var giveType, out var giveMag, out var giveErr))
            {
                CurrentIndex = i;
                ActiveTab = 0;
                return Fail(giveErr!, NumberField(_giveRecords[i]));
            }

            giveItems.Add(new PlannedExchangeItem(giveName, giveType, giveMag,
                ObjectTraitFields.Of(_giveRecords[i]) is { Editable: true } chosen ? chosen.Values : default));

            if (_oneWay)
            {
                continue;
            }

            if (!TryReadMagnitude(Numbers(_takeRecords[i]), out var takeType, out var takeMag, out var takeErr))
            {
                CurrentIndex = i;
                ActiveTab = 1;
                return Fail(takeErr!, NumberField(_takeRecords[i]));
            }

            takeItems.Add(new PlannedExchangeItem(takeName, takeType, takeMag));
        }

        // Взять в долг после окна получения: получение уже оформлено – его свойства из того окна.
        ExchangeSideInput giveSide;
        if (ReturnOnly)
        {
            giveSide = _receivedSide!;
        }
        else if (!TryReadSide(GiveOpFields, _lend ? "Передача" : _oneWay ? "Свойства операции" : "Отдаём", out giveSide))
        {
            return false;
        }

        // В ОДНОСТОРОННЕЙ передаче вкладка «Получаем» скрыта, и её поля не читаются: сторона
        // получения не пишется вовсе (см. WriteSideOp — при пустом списке операция не создаётся),
        // а takeSide нужен лишь для сигнатуры. Берём его равным стороне передачи.
        var takeSide = giveSide;
        if (!_oneWay && !TryReadSide(ReceiveOpFields, "Получаем", out takeSide))
        {
            return false;
        }

        // ВЗЯТИЕ В ДОЛГ ОДНОСТОРОННЕЕ ПО ОБЪЕКТАМ, НО ДВУСТОРОННЕЕ ПО СРОКАМ: вторая нижняя
        // таблица здесь не «что получаем», а «когда вернём», и читать её надо.
        if (_borrow && !TryReadSide(ReceiveOpFields, "Передача", out takeSide))
        {
            return false;
        }

        // ОДАЛЖИВАНИЕ ПО НАЗВАНИЯМ — ТО ЖЕ ЗЕРКАЛЬНО: вторая нижняя таблица «Получение» — это
        // срок возврата, и читать её надо.
        if (_lend && !TryReadSide(ReceiveOpFields, "Получение", out takeSide))
        {
            return false;
        }

        // «Работа выполнена» (04.10.2026): строка есть – читаем; ошибка – на её ярлык.
        _addedWork = ReturnOnly ? ReceivedWork : 0d;
        if (!ReturnOnly && _labourHost is not null && !Labour.TryRead(out _addedWork, out var workError))
        {
            ActiveOpTab = ReferenceEquals(_labourHost, ReceiveOpFields) ? 1 : 0;
            return OperationInputFeedback.Fail(_dialog, workError ?? "Ошибочное значение трудового времени.", Labour.Field);
        }

        // Обмен несуществующими объектами — плановый: нужна БУДУЩАЯ дата. Достаточно указать её
        // на ОДНОЙ стороне — вторая наследует (если у неё дата не в будущем). Заданные обе
        // будущие — оставляем как есть (стороны могут иметь разный срок).
        var now = AppClock.Now;
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
        var giveFuture = giveSide.OperationTime > now;
        var takeFuture = !_oneWay && takeSide.OperationTime > now;

        // ID текущего субъекта — как в «Добавить»: из состояния либо по имени (не 0 — внешний ключ).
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
        if (!Labour.ToolChanged && !DeferWrite && CorrectionOperationId is int original && ReceiptInputsUnchanged(giveSide, _addedWork)
            && (_originalSecondSide is null || _originalSecondSide.Value.Moment == takeSide.OperationTime))
        {
            if (_originalSecondSide is { } sides)
            {
                return TrySaveTwoSideText(sides.FirstId, sides.SecondId, giveSide, takeSide, subjectId);
            }

            return LatestOperationEdit.TrySaveText(_repo, _dialog, original, giveSide.Comment ?? string.Empty,
                GiveOpFields, group => group switch
                {
                    "phaseExpense" => giveSide.ExpensePhaseValues,
                    "phaseIncome" => giveSide.IncomePhaseValues,
                    _ => giveSide.OperationValues
                }, subjectId);
        }

        if (AddsObjects)
            return CommitAsAdd(subjectId, giveItems, giveSide);

        if (!_receive && !_borrow && !_lend)
        {
            var foundParty = _repo.FindId("Справочник субъектов", "Имя", _counterpartyName);
            if (foundParty is null or DBNull) return Fail("Выберите получателя из списка.", Field(GiveOpFields, "Получатель"));
            _counterpartyId = Convert.ToInt32(foundParty);
        }
        var receiveCounterpartyId = _counterpartyId;
        if (_receive && !TryGetReceiveCounterpartyId(subjectId, out receiveCounterpartyId))
        {
            return false;
        }

        if (subjectId == (_receive ? receiveCounterpartyId : _counterpartyId))
        {
            _dialog.ShowMessage("Контрагент и субъект не могут быть одним лицом.");
            return false;
        }

        // ВОЗВРАТ ВСЕГДА ПОЗЖЕ ПЕРЕДАЧИ — та же проверка, что в окне «Одолжить» с выбранными
        // объектами; здесь — до записи, чтобы человек увидел её словами окна, а не отказом базы.
        if (_lend && takeSide.OperationTime <= giveSide.OperationTime)
        {
            // С ЯРЛЫКАМИ ПО ИМЕНИ: даты здесь на двух ярлыках, и без подсказки не видно, которую
            // из них двигать (замечено пользователем: сдвинул одну — отказ остался).
            ActiveOpTab = 1;
            return Fail("Получение должно состояться позже передачи: «Момент операции» на ярлыке "
                + "«Получение» (срок возврата) должен быть позже, чем на ярлыке «Передача».",
                Field(ReceiveOpFields, FOpTime));
        }

        // ⚠️ ПОЛУЧЕНИЕ БУДУЩЕЙ ДАТЫ НЕ ТРЕБУЕТ. Вещь могла УЖЕ прийти — тогда это обычное
        // фактическое поступление; будущая дата означает ожидание получить.
        //
        // ФАКТИЧЕСКАЯ ИЛИ ПЛАНОВАЯ — РЕШАЕТ ЧЕЛОВЕК, МОМЕНТОМ ОПЕРАЦИИ (решение пользователя).
        // Момент «сейчас» — операция фактическая: вписанное ищется В НАЛИЧИИ у владельца, и
        // при достатке идёт тем же путём, что из окна с выбранными объектами. Объекта нет —
        // просим будущий момент (плановая); есть, но меньше вписанного — просим уменьшить
        // величину либо указать будущий момент (см. CommitActualByNames). Прежде окно требовало
        // будущей даты всегда, хотя вещь могла лежать в наличии.
        if (!_receive && !giveFuture && !takeFuture)
        {
            return CommitActualByNames(giveItems, takeItems, giveSide, takeSide, subjectId);
        }

        // ⚠️ ПЕРЕНЯТЬ ЧУЖУЮ ДАТУ — ПРАВИЛО ТОЛЬКО ДЛЯ ОБМЕНА ПО НАЗВАНИЯМ. Там обе стороны
        // плановые, и хватает указать срок на одной. У получения и взятия в долг даты РАЗНЫЕ
        // ПО СМЫСЛУ: первая — когда вещь пришла, вторая — когда её вернуть. Наследование их
        // уравнивало, и взятие в долг падало с «срок возврата должен быть позже момента
        // получения», хотя срок был отодвинут (замечено пользователем). У одалживания по
        // названиям даты те же по смыслу — когда отдаём и когда вернут, — и наследовать нечего.
        // В ПРЕДЛОЖЕНИИ ДАТЫ НЕ НАСЛЕДУЮТСЯ (замечено пользователем): передача может быть
        // фактической, а получение — плановым; у контрагента обе даты становились плановыми.
        // Наследование нужно лишь плановому обмену по названиям у себя.
        if (!_receive && !_lend)
        {
            if (!giveFuture)
            {
                giveSide = giveSide with { OperationTime = takeSide.OperationTime };
            }

            if (!takeFuture)
            {
                takeSide = takeSide with { OperationTime = giveSide.OperationTime };
            }
        }

        if (_receive && !_borrow && !ActionPriceFields.Stage(_giveRecords, _repo, _dialog,
                giveSide.OperationTime > giveSide.RegistrationDate ? giveSide.RegistrationDate : giveSide.OperationTime))
        {
            var invalid = _giveRecords.FindIndex(r => r.Any(f => f.FieldGroup == ActionPriceFields.Group && f.Invalid));
            if (invalid >= 0) CurrentIndex = invalid;
            ActiveTab = 0;
            return false;
        }

        var give = giveItems;
        var take = takeItems;

        // Новые названия — в справочник, со свойствами, ДО записи (см. EnsureCatalogRecords).
        var deferred = false;   // DeferWrite: запись – у зовущего окна

        if (!EnsureCatalogRecords(give, take))
        {
            return false;
        }

        try
        {

            // ОДОЛЖИТЬ ПО НАЗВАНИЯМ: плановая передача и плановый возврат — обе записи в одном
            // блоке (см. LendObjectsByNames). Возвращают то же, что одолжили: список один.
            if (_lend)
            {
                StageReceivedWork(subjectId);   // Рв на полученное – в транзакции сделки (08.10.2026)
                _repo.LendObjectsByNames(subjectId, _counterpartyId, give, giveSide, give, takeSide, CorrectionOperationId);
                return true;
            }

            // ⚠️ ПОЛУЧЕНИЕ — СВОЯ ЗАПИСЬ, А НЕ ПОЛОВИНА ПАРЫ. Пары тут быть не может: вторая
            // её половина — расход у контрагента, а его учёт не наш. Пишется один приход
            // (см. ReceiveObjects).
            if (_borrow)
            {
                // ВОЗВРАЩАЮТ ТО ЖЕ, ЧТО ВЗЯЛИ: верхняя таблица одна, и список для обязательства
                // тот же самый. Различает записи только СРОК — «Момент операции» ярлыка
                // «Возврат» (см. BorrowObjects).
                StageReceivedWork(subjectId);   // Рв на полученное – в транзакции сделки (08.10.2026)
                _repo.BorrowObjects(subjectId, _counterpartyId, give, giveSide, give, takeSide, CorrectionOperationId);
                return true;
            }

            if (_receive)
            {
                // ⚠️ СОБРАЛИ — И ХВАТИТ (см. DeferWrite). Обмен без синхронизации пишется одной
                // транзакцией из двух окон, и пишет её зовущий.
                if (DeferWrite)
                {
                    CollectedItems = give;
                    CollectedSide = giveSide;
                    CollectedCounterpartyId = receiveCounterpartyId;
                    deferred = true;   // названия с их свойствами запишет транзакция зовущего (ExchangeWithoutSync)
                    return true;
                }

                // «Обменять» – собрали, дальше выбор отдаваемого и окно обмена (названия запишет транзакция обмена); «Взять в долг» –
                // вписанное уходит образцами в окно долга, оно и заведёт названия.
                if (ReceiveMenu && Next != ReceiveNext.Receive)
                {
                    CollectedItems = give;
                    CollectedSide = giveSide;
                    CollectedCounterpartyId = receiveCounterpartyId;
                    CollectedSamples = SamplesOf(give);
                    deferred = Next == ReceiveNext.Exchange;
                    return true;
                }

                StageReceivedWork(subjectId);   // Рв на полученное – в транзакции сделки (08.10.2026)
                _repo.ReceiveObjects(subjectId, receiveCounterpartyId, give, giveSide, CorrectionOperationId);
                ActionPriceFields.Saved(_repo);
                return true;
            }

            // 11 — «Передать» (односторонняя), 12 — «Обменять».
            // Основная валюта — для цены покупки за деньги (как у фактического обмена).
            // Плановая передача: Рв – на вещь, зарезервированную под обязательство; на отрицательный объект не
            // пишется, зарезервированной нет – отказ (решение пользователя, 04.10.2026).
            if (!_transfer)
            {
                StageReceivedWork(subjectId);   // Рв на полученное – в транзакции сделки (08.10.2026)
            }

            _repo.ExchangePlannedByNames(subjectId, _counterpartyId, give, take, giveSide, takeSide,
                _oneWay ? 11 : 12, mainCurrency: UserSettings.Current.MainCurrency,
                givenWork: _transfer ? _addedWork : 0d, replacesOperationId: CorrectionOperationId);

            return true;
        }
        catch (NoReserveForWorkException ex)
        {
            ActiveOpTab = 0;
            Labour.Field.Invalid = true;
            _dialog.ShowMessage(ex.Message);
            return false;
        }
        catch (Exception ex)
        {
            _dialog.ShowError(_lend
                ? $"Не удалось выполнить одалживание. {ex.Message}"
                : _borrow
                ? $"Не удалось записать взятие в долг. {ex.Message}"
                : _receive
                ? $"Не удалось записать получение. {ex.Message}"
                : _oneWay
                ? $"Не удалось выполнить передачу. {ex.Message}"
                : $"Не удалось выполнить обмен. {ex.Message}");
            return false;
        }
        finally
        {
            // Отложенное (названия, Рв на полученное) – только этой попытке записи (решение пользователя, 08.10.2026: всё действие – одной транзакцией).
            if (!deferred)
            {
                _repo.DiscardStaged();
            }
        }
    }

    private bool CommitAsAdd(int subjectId, IReadOnlyList<PlannedExchangeItem> items, ExchangeSideInput side)
    {
        const string catalog = "Справочник объектов";
        var names = items.Select(item => TextNorm.Normalize(item.Name)).ToArray();
        var newRows = new List<IReadOnlyDictionary<string, object?>>();
        var newRefs = new Dictionary<string, NewCatalogRef>(StringComparer.CurrentCultureIgnoreCase);
        var objects = new List<ObjectAddData>();
        var units = new List<(string Name, int UnitId)>();
        var currencies = new List<(string Name, string Currency)>();
        var shares = AddOperationViewModel.WorkShares(_addedWork, _giveRecords
            .Select(record => (IReadOnlyList<FieldEntry>)record).ToArray());
        try
        {
            var refs = _repo.FindIds(catalog, FName, names);
            for (var i = 0; i < items.Count; i++)
            {
                var name = names[i];
                var record = _giveRecords[i];
                object reference;
                if (refs.TryGetValue(name, out var existing))
                    reference = existing;
                else
                {
                    if (!newRefs.TryGetValue(name, out var pending))
                    {
                        pending = new NewCatalogRef(newRows.Count);
                        newRefs.Add(name, pending);
                        var values = _catalog.CollectValues(PropertyFields(record));
                        values[FName] = name;
                        newRows.Add(values);
                    }
                    reference = pending;
                }
                _catalog.StageRecordLinks(name, PropertyFields(record));
                if (record.FirstOrDefault(field => field.IsUnitPicker) is { SelectedUnit: { Unit: { } unit } choice } picker)
                {
                    if (unit.Id > 0) units.Add((name, unit.Id));
                    if (picker.UnitCurrency is null && choice is { Measure.IsMoney: true, Currency.Length: > 0 })
                        currencies.Add((name, choice.Currency));
                }

                var item = items[i];
                objects.Add(new ObjectAddData(reference, side.OperationTime, null, null, null,
                    shares[i], item.Traits, item.Amounts));
            }

            _repo.AddObjectsWithMerge(subjectId, side.Comment, side.RegistrationDate, objects,
                side.IncomePhaseValues, side.OperationValues,
                new CatalogNames(newRows, Array.Empty<(object, IReadOnlyDictionary<string, object?>)>()),
                new AddObjectsExtras(currencies, units));
            ActionPriceFields.Saved(_repo);
            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось добавить объекты. {ex.Message}");
            return false;
        }
        finally
        {
            _repo.DiscardStaged();
        }
    }

    // ==================== ФАКТИЧЕСКАЯ ОПЕРАЦИЯ ПО НАЗВАНИЯМ ====================
    //
    // Момент операции «сейчас» — значит, человек хочет совершить операцию, а не запланировать
    // (решение пользователя). Вписанное ищется В НАЛИЧИИ: отдаваемое — у нас, получаемое в
    // обмене — у своего контрагента (у чужого его учёт не наш: без синхронизации получаемое
    // пишется приходом по названиям, с синхронизацией его назовёт он сам). Хватает — идём тем
    // же путём, что окно с выбранными объектами; не хватает — говорим, чего именно.

    /// <summary>Совершить операцию с объектами, найденными по вписанным названиям. true — окно можно закрыть.</summary>
    private bool CommitActualByNames(IReadOnlyList<PlannedExchangeItem> give,
        IReadOnlyList<PlannedExchangeItem> take, ExchangeSideInput giveSide, ExchangeSideInput takeSide,
        int subjectId)
    {
        var given = new List<MergePartInput>();
        for (var i = 0; i < give.Count; i++)
        {
            if (!TryResolveParts(subjectId, give[i], _giveRecords[i], given, atCounterparty: false,
                    out var problem, out var field))
            {
                CurrentIndex = i;
                ActiveTab = 0;
                return Fail(problem, field ?? Field(_giveRecords[i], FName));
            }
        }

        var ownCounterparty = _repo.IsOwnSubject(_counterpartyId);

        var taken = new List<MergePartInput>();
        if (!_oneWay && ownCounterparty)
        {
            for (var i = 0; i < take.Count; i++)
            {
                if (!TryResolveParts(_counterpartyId, take[i], _takeRecords[i], taken, atCounterparty: true,
                        out var problem, out var field))
                {
                    CurrentIndex = i;
                    ActiveTab = 1;
                    return Fail(problem, field ?? Field(_takeRecords[i], FName));
                }
            }
        }

        // Названия получаемого по названиям (чужой без синхронизации) в справочник заводит
        // сама запись — но голыми; заводим со свойствами заранее (см. EnsureCatalogRecords).
        // Отдаваемое здесь всегда существует, у него EnsureRecord — пустой ход.
        if (!EnsureCatalogRecords(give, take))
        {
            return false;
        }

        var none = new List<MergePartInput>();
        var currency = UserSettings.Current.MainCurrency;

        try
        {
            if (_lend)
            {
                // Как в окне «Одолжить»: передача фактическая, возврат по названиям (тем же
                // списком — возвращают то же, что взяли).
                StageReceivedWork(subjectId);   // Рв на полученное – в транзакции сделки (08.10.2026)
                _repo.LendObjects(subjectId, _counterpartyId, given, give, giveSide, takeSide,
                    transferPlanned: false, currency, CorrectionOperationId);
                return true;
            }

            if (_transfer)
            {
                // Как в окне «Передать»: своему — переход, чужому — один расход
                // (см. ExchangeObjectsCore).
                _repo.ExchangeObjects(subjectId, _counterpartyId, given, none, giveSide, giveSide,
                    11, currency, givenWork: _addedWork, replacesOperationId: CorrectionOperationId);
                return true;
            }

            if (ownCounterparty)
            {
                StageReceivedWork(subjectId);   // Рв на полученное – в транзакции сделки (08.10.2026)
                _repo.ExchangeObjects(subjectId, _counterpartyId, given, taken, giveSide, takeSide, 12, currency);
                return true;
            }

            // Обмен с чужим: наше уходит, названное приходит — одним блоком
            // (обмен извещениями – после записи, см. DealFlow.SendNew).
            StageReceivedWork(subjectId);   // Рв на полученное – в транзакции сделки (08.10.2026)
            _repo.ExchangeWithoutSync(subjectId, _counterpartyId, given, giveSide, take, takeSide, currency);
            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError(_lend
                ? $"Не удалось выполнить одалживание. {ex.Message}"
                : _transfer
                ? $"Не удалось выполнить передачу. {ex.Message}"
                : $"Не удалось выполнить обмен. {ex.Message}");
            return false;
        }
        finally
        {
            // Отложенное (названия, Рв на полученное) – только этой попытке записи (решение пользователя, 08.10.2026: всё действие – одной транзакцией).
            _repo.DiscardStaged();
        }
    }

    /// <summary>
    /// НАЙТИ ВПИСАННОЕ В НАЛИЧИИ у владельца и собрать части операции. Одноимённых объектов
    /// бывает несколько — берём целиком от большего к меньшему, остаток — частью; не хватает
    /// в сумме — отказ с объяснением (нет вовсе либо есть частично).
    /// </summary>
    /// <param name="record">Набор полей этого объекта — чтобы назвать окну неладное поле:
    /// нет вещи — название, не хватает — число.</param>
    private bool TryResolveParts(int ownerId, PlannedExchangeItem item, ObservableCollection<FieldEntry> record,
        List<MergePartInput> parts, bool atCounterparty, out string problem, out FieldEntry? field)
    {
        problem = string.Empty;
        field = null;
        var name = item.Name.Trim();

        // Поиск в наличии — общий с исполнением сделок по документам (StockParts).
        var found = new List<MergePartInput>();
        var enough = AL.Services.Exchange.StockParts.TryResolve(_repo, ownerId, item, found, out var total);

        var where = atCounterparty
            ? AL.Services.Lang.F("у контрагента ({0})", _counterpartyName)
            : AL.Services.Lang.T("в наличии");

        // КОТОРУЮ ДАТУ ДВИГАТЬ. Плановость задаёт момент ОТДАЮЩЕЙ операции, а у одалживания и
        // обмена нижних ярлыков два, и окно одалживания к тому же открывается на «Получении»
        // (срок возврата). Сдвинув дату там, человек получал тот же отказ (замечено
        // пользователем) — называем ярлык прямо.
        var whereDate = _lend ? AL.Services.Lang.T(" на ярлыке «Передача»")
            : !_oneWay ? AL.Services.Lang.T(" на ярлыке «Отдаём»")
            : string.Empty;

        if (total <= 0m)
        {
            problem = AL.Services.Lang.F("Объекта «{0}» {1} нет. Чтобы совершить операцию с ещё не "
                + "существующим объектом, укажите будущий «Момент операции»{2} – операция будет плановой.",
                name, where, whereDate);
            field = Field(record, FName);
            return false;
        }

        if (!enough)
        {
            problem = AL.Services.Lang.F("Обнаружен недостаток запрошенного объекта. Уменьшите его величину до {0} либо укажите будущий момент операции.",
                Fmt(total, item.TypeField));
            field = NumberField(record);
            return false;
        }

        parts.AddRange(found);
        return true;
    }

    /// <summary>Величина словами окна: масса — до четырёх знаков, прочее — до двух.</summary>
    private static string Fmt(decimal value, int typeField)
        => AL.Services.Exchange.StockParts.Format(value, typeField);

    /// <summary>Разобрать нижнюю таблицу стороны: даты (операция обязательно в будущем) и комментарий.</summary>
    private bool TryReadSide(ObservableCollection<FieldEntry> fields, string who, out ExchangeSideInput side)
    {
        side = null!;

        string Get(string n) => fields
            .FirstOrDefault(f => string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase))?.Value ?? string.Empty;

        if (!TryParseDate(Get(FRegTime), out var regDate))
        {
            ActiveOpTab = ReferenceEquals(fields, ReceiveOpFields) ? 1 : 0;
            return Fail($"«{who}»: ошибочный формат «Момента регистрации».", Field(fields, FRegTime));
        }

        if (!TryParseDate(Get(FOpTime), out var opTime))
        {
            ActiveOpTab = ReferenceEquals(fields, ReceiveOpFields) ? 1 : 0;
            return Fail($"«{who}»: ошибочный формат «Момента операции». Ожидается ДД-ММ-ГГГГ ЧЧ:ММ.",
                Field(fields, FOpTime));
        }

        var comment = Get(FComment).Trim();
        List<PhaseValueData> Values(string group) => fields
            .Where(f => f.FieldGroup == group && f.SourceFieldId is int && !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value!.Trim()))
            .ToList();
        side = new ExchangeSideInput(regDate, opTime, comment.Length == 0 ? null : comment,
            Values("phaseExpense"), Values("phaseIncome"), Values("operation"));
        return true;
    }

    /// <summary>
    /// Прочитать числовые поля (в порядке перечня измерителей): должно быть заполнено РОВНО одно
    /// (>0). Оно задаёт тип — код измерителя 0…5.
    /// </summary>
    private static bool TryReadMagnitude(IReadOnlyList<string?> values,
        out int typeField, out decimal magnitude, out string? error)
    {
        var ok = TryReadNumbers(values, out var measure, out magnitude, out error);
        typeField = measure?.Code ?? 0;
        return ok;
    }

    /// <summary>То же по перечню измерителей: значения в порядке <see cref="Measures.All"/>.</summary>
    internal static bool TryReadNumbers(IReadOnlyList<string?> values, out Measure? measure, out decimal magnitude,
        out string? error)
    {
        measure = null;
        magnitude = 0m;
        error = null;

        if (Measures.All.Any(m => !string.IsNullOrWhiteSpace(At(values, m))
            && !double.TryParse(At(values, m)!.Trim().Replace(',', '.'), NumberStyles.Any,
                CultureInfo.InvariantCulture, out _)))
        {
            error = NumericField.InvalidFormatMessage;
            return false;
        }

        if (Measures.All.Any(m => IsBad(At(values, m))))
        {
            error = NumericField.PositiveMessage;
            return false;
        }

        var have = Measures.All.Where(m => TryPos(At(values, m), out _)).ToList();
        if (have.Count == 0)
        {
            error = $"впишите одно числовое значение ({ObjectNumericRule.FieldListAccusative()}).";
            return false;
        }

        if (have.Count > 1)
        {
            error = "заполните ровно одно числовое поле – оно задаёт тип объекта.";
            return false;
        }

        measure = have[0];
        TryPos(At(values, measure), out var v);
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

    private static string? At(IReadOnlyList<string?> values, Measure m) => m.Code < values.Count ? values[m.Code] : null;

    private static bool IsBad(string? text)
    {
        var t = (text ?? string.Empty).Trim();
        if (t.Length == 0)
        {
            return false;
        }

        return !double.TryParse(t.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out var v) || v < 0;
    }

    private static bool TryPos(string? text, out double value)
    {
        value = 0;
        var t = (text ?? string.Empty).Trim();
        if (t.Length == 0)
        {
            return false;
        }

        return double.TryParse(t.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out value) && value > 0;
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

/// <summary>Продолжение получения из «Добавить» с субъектом (задание пользователя, 27.10.2026).</summary>
public enum ReceiveNext
{
    Receive,
    Exchange,
    Borrow,
}
