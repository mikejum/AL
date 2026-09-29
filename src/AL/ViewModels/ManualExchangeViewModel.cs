using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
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
    private const string FQty = "Количество";
    private const string FMass = "Масса";
    private const string FSum = "Номинал";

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

    private readonly int _counterpartyId;
    private readonly string _counterpartyName;

    /// <summary>
    /// Односторонняя ПЕРЕДАЧА (номер операции 11) — вкладки «Станет»/«Получаем» не показываются и
    /// не заполняются: передаём, ничего не получая. Обычный обмен (12) двусторонний.
    /// </summary>
    private readonly bool _oneWay;

    /// <summary>
    /// ИМЕННО ПЕРЕДАЧА (11), а не любой односторонний вид окна: <see cref="_oneWay"/> ставится и
    /// предложению, и получению, и одалживанию, а предложение чужому по названиям должно знать,
    /// какая сделка предлагается — передача (11) или обмен (12).
    /// </summary>
    private readonly bool _transfer;

    /// <summary>
    /// ПРЕДЛОЖЕНИЕ ОБМЕНА ЧУЖОМУ по названиям (решение пользователя). Плановый обмен может
    /// касаться вещей, не заведённых ни в одной базе, и своему субъекту такое пишется плановой
    /// парой; чужому пары не бывает — его половина живёт в его базе.
    ///
    /// Окно то же и в том же ОДНОСТОРОННЕМ виде. В учёт не пишется ничего: уходит документ
    /// «Предложение» (см. DealFlow.Send), а сделка исполняется по «Выполнено».
    /// </summary>
    private readonly bool _offer;

    /// <summary>
    /// ПОЛУЧЕНИЕ ОТ ЧУЖОГО БЕЗ СИНХРОНИЗАЦИИ (замысел пользователя). Окно то же и в том же
    /// одностороннем виде, но сторона другая: не «что отдаём», а «что получили». Пришедшего
    /// объекта у нас в учёте нет, и выбрать его неоткуда — только вписать.
    ///
    /// Дата при этом НЕ обязана быть будущей: вещь могла уже прийти. Будущая означает
    /// ожидание получить — обычное плановое поступление.
    /// </summary>
    private readonly bool _receive;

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

    /// <summary>Образец, с которого списаны название и числа (пусто — вписывают с нуля).</summary>
    public sealed record Sample(string Name, int? Qty, double? Mass, decimal? Sum);

    public ManualExchangeViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, int counterpartyId, string counterpartyName, bool oneWay = false,
        bool offer = false, bool receive = false, IReadOnlyList<Sample>? samples = null, bool borrow = false,
        bool lend = false, AL.Data.DealRecord? review = null,
        AL.Services.Exchange.DealDocument? reviewDoc = null, bool readOnly = false)
    {
        _repo = repo;
        _appState = appState;
        _dialog = dialog;
        _shell = shell;
        _catalog = new ObjectCatalogFields(repo, dialog);
        _counterpartyId = counterpartyId;
        _counterpartyName = counterpartyName;
        _review = review;
        _reviewDoc = reviewDoc;
        _readOnly = readOnly;

        // РАССМОТРЕНИЕ ДОКУМЕНТА (решение пользователя, «Протокол обмена документами.md»):
        // окно открывается тем видом, которым мы сами составили бы такое предложение, —
        // списки документа раскладываются по нашим таблицам (см. ReviewSides), а вид окна
        // выводится из действия и из того, кто в сделке кто.
        if (reviewDoc is not null)
        {
            var (ourGive, ourWant) = ReviewSides(reviewDoc);
            var weLend = string.Equals((reviewDoc.Lender ?? string.Empty).Trim(), Us.Trim(), StringComparison.CurrentCultureIgnoreCase);
            if (reviewDoc.Action == AL.Services.Exchange.DealAction.Lending)
            {
                lend = weLend;
                borrow = !weLend;
            }
            else if (reviewDoc.Action == AL.Services.Exchange.DealAction.Transfer)
            {
                oneWay = ourGive.Items.Count > 0;
                receive = !oneWay;
            }
            else
            {
                oneWay = false;
                receive = false;
            }

            offer = false;
            samples = (lend || oneWay || (!borrow && !receive) ? ourGive : ourWant).Items
                .Select(i => new Sample(i.Name, i.Quantity, i.Mass, i.Sum)).ToList();
        }

        _borrow = borrow;
        _lend = lend;

        // ⚠️ ВЗЯТИЕ В ДОЛГ ОТКРЫВАЕТСЯ НА «ПЕРЕДАЧЕ» (решение пользователя): сколько взято, видно
        // в верхней таблице, а дело человека здесь — назвать СРОК, к которому вещь придётся
        // отдать. Тот же приём, что в окне «Одолжить», открывающемся на «Получении», — и
        // одалживание по названиям открывается так же, на «Получении» (срок возврата).
        _activeOpTab = borrow || lend ? 1 : 0;
        _receive = receive || borrow;
        _samples = samples ?? Array.Empty<Sample>();
        // С 07.09.2026 ПРЕДЛОЖЕНИЕ — ДОКУМЕНТ СДЕЛКИ (см. DealDocument): и передача, и получение,
        // и обмен, и одалживание в обе стороны предлагаются одним окном.
        _offer = offer;
        // Предложение чужому показывается тем же односторонним окном: получаемую сторону
        // называет контрагент, а не мы. Одалживание по названиям тоже одностороннее по
        // объектам: возвращают то же, что взяли.
        // Предложение обмена ДВУСТОРОННЕЕ: что просим взамен, называем мы сами («Хочу взамен»).
        _oneWay = oneWay || _receive || lend;
        _transfer = oneWay && !lend;
        Build();
        if (reviewDoc is not null)
        {
            FillFromDocument(reviewDoc);
        }

        // ИЗМЕРИТЕЛЬ У НАС ДРУГОЙ (замечено пользователем: у контрагента «Рожь» весовая, а в
        // документе — количество; число тихо ложилось в запертую ячейку и уходило в ответ
        // как есть). Число из документа в таком поле не показываем, а просим вписать своё —
        // сразу, с курсором в открытом поле измерителя.
        if (_measureMismatches.Count > 0)
        {
            var first = _measureMismatches[0];
            CurrentIndex = first.Index;
            ActiveTab = first.Tab;
            FieldFocus.Fail(_dialog, string.Join("\n", _measureMismatches.Select(x => x.Message)), first.Field);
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
            var open = new[] { FQty, FMass, FSum }
                .Select(n => Field(record, n))
                .FirstOrDefault(f => f is { IsReadOnly: false });
            _measureMismatches.Add((index, tab, open, AL.Services.Lang.F(
                "«{0}»: в документе указано {1} ({2}), а у вас это {3} объект – впишите {4}.",
                name, MeasureWord(fieldName), text, KindWord(open?.Name), MeasureWord(open?.Name))));
            return;
        }

        field.Value = text;
    }

    private static string MeasureWord(string? fieldName) => fieldName switch
    {
        FQty => "количество",
        FMass => "массу",
        FSum => "номинал",
        _ => "величину"
    };

    private static string KindWord(string? fieldName) => fieldName switch
    {
        FQty => "штучный",
        FMass => "весовой",
        FSum => "денежный",
        _ => "иной"
    };

    // ==================== РАССМОТРЕНИЕ ДОКУМЕНТА ====================
    //
    // Присланное «Предложение» одобряют (с правкой списков) либо отклоняют; присланное
    // «Одобрено» исполняют (списки уже согласованы — они заперты) либо отклоняют. Из архива
    // документ только показывается: всё заперто, кнопок ответа нет.

    private readonly AL.Data.DealRecord? _review;
    private readonly AL.Services.Exchange.DealDocument? _reviewDoc;
    private readonly bool _readOnly;

    private string Us => _appState.CurrentSubjectName;

    /// <summary>Окно открыто на документе контрагента (или архива).</summary>
    public bool IsReview => _review is not null;

    /// <summary>Списки заперты: исполнение согласованного либо просмотр из архива.</summary>
    public bool IsLocked => _readOnly || _reviewDoc?.Kind == AL.Services.Exchange.DealKind.Approved;

    /// <summary>Кнопка действия (Одобрить/Выполнить/…) — нет только при просмотре из архива.</summary>
    public bool ShowCommit => !_readOnly;

    /// <summary>«Отклонить» — только при рассмотрении присланного документа.</summary>
    public bool ShowReject => IsReview && !_readOnly;

    /// <summary>
    /// Стороны документа С НАШЕЙ ТОЧКИ ЗРЕНИЯ: списки в документе записаны от лица
    /// предложившего, и если предложил контрагент, «Предлагаю» — это то, что получаем мы.
    /// </summary>
    private (AL.Services.Exchange.DealSide OurGive, AL.Services.Exchange.DealSide OurWant) ReviewSides(
        AL.Services.Exchange.DealDocument doc)
    {
        var weProposed = string.Equals(doc.Proposer.Trim(), Us.Trim(), StringComparison.CurrentCultureIgnoreCase);
        return weProposed ? (doc.Give, doc.Want) : (doc.Want, doc.Give);
    }

    /// <summary>
    /// Заполнить окно документом: свойства незнакомых названий, моменты обеих сторон; при
    /// запертом документе — все поля только для чтения.
    /// </summary>
    private void FillFromDocument(AL.Services.Exchange.DealDocument doc)
    {
        var (ourGive, ourWant) = ReviewSides(doc);

        // Верхняя таблица: у одалживания и передачи — один список, у обмена — два.
        var top = _lend || _transfer || (!_borrow && !_receive && !_oneWay) ? ourGive : ourWant;
        FillFields(_giveRecords, top.Items);
        if (!_oneWay)
        {
            // Получаемое в обмене: образцы заполнили лишь верхний список, второй — отсюда.
            // Строк столько же, сколько отдаваемых (окно правит их парами); лишние получаемые
            // добавляют строки.
            while (_takeRecords.Count < ourWant.Items.Count)
            {
                AddRecord();
            }

            for (var i = 0; i < ourWant.Items.Count; i++)
            {
                var it = ourWant.Items[i];
                SetValue(_takeRecords[i], FName, it.Name);
                SetNumber(_takeRecords[i], i, 1, FQty, it.Quantity is { } q && q != 0
                    ? q.ToString(CultureInfo.CurrentCulture) : string.Empty, it.Name);
                SetNumber(_takeRecords[i], i, 1, FMass, it.Mass is { } m && m != 0d
                    ? m.ToString("0.####", CultureInfo.CurrentCulture) : string.Empty, it.Name);
                SetNumber(_takeRecords[i], i, 1, FSum, it.Sum is { } sm && sm != 0m
                    ? sm.ToString("0.##", CultureInfo.CurrentCulture) : string.Empty, it.Name);
            }

            FillFields(_takeRecords, ourWant.Items);
            CurrentIndex = 0;
        }

        // Моменты: первый ярлык — момент верхнего списка, второй — момент второго (возврата
        // либо получаемого).
        var first = _borrow || _receive ? ourWant.Moment : ourGive.Moment;
        var second = _borrow ? ourGive.Moment : ourWant.Moment;
        if (first is { } f)
        {
            SetValue(GiveOpFields, FOpTime, f.ToString(DateFormat, CultureInfo.CurrentCulture));
        }

        if (second is { } sc)
        {
            SetValue(ReceiveOpFields, FOpTime, sc.ToString(DateFormat, CultureInfo.CurrentCulture));
        }

        if (IsLocked)
        {
            foreach (var record in _giveRecords.Concat(_takeRecords))
            {
                foreach (var field in record)
                {
                    field.IsReadOnly = true;
                }
            }

            foreach (var field in GiveOpFields.Concat(ReceiveOpFields))
            {
                field.IsReadOnly = true;
            }
        }
    }

    /// <summary>Свойства названий из документа — в открытые для ввода поля (незнакомое название).</summary>
    private static void FillFields(IReadOnlyList<ObservableCollection<FieldEntry>> records,
        IReadOnlyList<AL.Services.Exchange.DealItem> items)
    {
        for (var i = 0; i < items.Count && i < records.Count; i++)
        {
            foreach (var pf in items[i].Fields)
            {
                var field = Field(records[i], pf.Name);
                if (field is { IsReadOnly: false, FieldGroup: ObjectCatalogFields.Group })
                {
                    field.Value = pf.Value;
                }
            }
        }
    }

    /// <summary>Что делает документ, словами заголовка.</summary>
    private string ReviewAction => _lend ? "одалживание ему"
        : _borrow ? "одалживание нам"
        : _receive ? "передача нам"
        : _transfer ? "передача ему"
        : "обмен";

    private string ReviewHeader
    {
        get
        {
            var doc = _reviewDoc!;
            var number = _review!.Number;
            if (_readOnly)
            {
                return AL.Services.Lang.F("Документ «{0}» № {1} – {2}, {3}", doc.Kind, number,
                    _counterpartyName, ReviewAction);
            }

            return doc.Kind == AL.Services.Exchange.DealKind.Approved
                ? AL.Services.Lang.F("2. Выполнить сделку с контрагентом ({0}) – он одобрил № {1}, {2}",
                    _counterpartyName, number, ReviewAction)
                : AL.Services.Lang.F("2. Рассмотреть предложение контрагента ({0}) № {1} – {2}",
                    _counterpartyName, number, ReviewAction);
        }
    }

    /// <summary>
    /// ОТКЛОНИТЬ присланный документ: ответ «Отклонено» с теми же списками. true — окно закрыть.
    /// </summary>
    public bool TryReject()
    {
        if (_review is null || _reviewDoc is null)
        {
            return false;
        }

        var reply = ReplyTo(_reviewDoc, AL.Services.Exchange.DealKind.Rejected);
        reply.Give = new AL.Services.Exchange.DealSide { Moment = _reviewDoc.Give.Moment, Items = Copy(_reviewDoc.Give.Items) };
        reply.Want = new AL.Services.Exchange.DealSide { Moment = _reviewDoc.Want.Moment, Items = Copy(_reviewDoc.Want.Items) };
        return AL.Services.Exchange.DealFlow.Send(_repo, _dialog, reply) is not null;
    }

    /// <summary>Заготовка ответа на рассматриваемый документ: та же тема, те же роли.</summary>
    private AL.Services.Exchange.DealDocument ReplyTo(AL.Services.Exchange.DealDocument doc, string kind) => new()
    {
        Theme = doc.Theme,
        Kind = kind,
        Sender = Us,
        Receiver = _counterpartyName,
        Action = doc.Action,
        Proposer = doc.Proposer,
        Lender = doc.Lender,
        ReplyTo = new AL.Services.Exchange.DealReply { Number = _review!.Number }
    };

    /// <summary>
    /// ОТВЕТИТЬ НА ДОКУМЕНТ по полям окна. «Предложение» → «Одобрено» (списки — как их
    /// поправили здесь); «Одобрено» → сначала исполнить у себя, потом «Выполнено». Нет своих
    /// объектов в наличии — исполнение не проходит и ответ не уходит. true — окно закрыть.
    /// </summary>
    private bool CommitReview(IReadOnlyList<PlannedExchangeItem> give, ExchangeSideInput giveSide,
        IReadOnlyList<PlannedExchangeItem> take, ExchangeSideInput takeSide, int subjectId)
    {
        var doc = _reviewDoc!;
        var (ourGive, ourWant) = SidesFromWindow(give, giveSide, take, takeSide);
        var weProposed = string.Equals(doc.Proposer.Trim(), Us.Trim(), StringComparison.CurrentCultureIgnoreCase);

        var approved = doc.Kind == AL.Services.Exchange.DealKind.Approved;
        var reply = ReplyTo(doc, approved ? AL.Services.Exchange.DealKind.Done : AL.Services.Exchange.DealKind.Approved);
        reply.Give = weProposed ? ourGive : ourWant;
        reply.Want = weProposed ? ourWant : ourGive;

        // ОДОБРЕНИЕ ПЕРЕДАЧИ И ОДАЛЖИВАНИЯ — УЖЕ ИСПОЛНЕНИЕ (решение пользователя,
        // 07.09.2026): своя половина записывается здесь же, а субъект запишет свою при
        // загрузке «Одобрено» — без третьего документа. Обмен по-прежнему завершается
        // «Выполнено». Нет своих объектов в наличии — не одобряем: сначала поправить.
        if (approved || AL.Services.Exchange.DealKind.Executes(reply))
        {
            var before = _repo.NewestBlockId() ?? 0;
            try
            {
                AL.Services.Exchange.DealFlow.Execute(_repo, _dialog, reply, subjectId, Us, _counterpartyId);
            }
            catch (AL.Services.Exchange.DealFailedException ex)
            {
                _dialog.ShowMessage(AL.Services.Lang.F("Сделка не исполнена: {0}", ex.Message));
                return false;
            }

            AL.Services.Exchange.DealFlow.Send(_repo, _dialog, reply);

            // Свой документ получил номер (он же ID архива) при отправке — связываем с блоком.
            if (reply.Number > 0)
            {
                AL.Services.Exchange.DealFlow.LinkBlock(_repo, reply.Number, before);
            }

            return true;
        }

        return AL.Services.Exchange.DealFlow.Send(_repo, _dialog, reply) is not null;
    }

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
        if (ShowReceiveSide)
        {
            ActiveTab = value;
        }
    }

    /// <summary>
    /// ГЛАВА ПОМОЩИ (решение пользователя, 19.09.2026, тест 66): окно перекрывает шапку главного
    /// окна вместе с её значком, поэтому значок у него свой. Рассмотрение документа – «Принять
    /// решение», прочее – глава своего действия.
    /// </summary>
    public string HelpTopic => _review is not null ? "Одобрить/Отклонить"
        : _lend || _borrow ? "Одолжить"
        : _receive && DeferWrite ? "Обменять"
        : _receive || _transfer || (_oneWay && !_offer) ? "Передать/Получить"
        : "Обменять";

    public string HeaderText => _review is not null ? ReviewHeader
        : _lend && _offer
        ? AL.Services.Lang.F("2. Предложить в долг контрагенту ({0}) – вписать объект", _counterpartyName)
        : _lend
        ? AL.Services.Lang.F("2. Одолжить контрагенту ({0}) – вписать объект", _counterpartyName)
        : _borrow && _offer
        ? AL.Services.Lang.F("2. Попросить в долг у контрагента ({0}) – вписать объект", _counterpartyName)
        : _borrow
        ? AL.Services.Lang.F("2. Взять в долг у контрагента ({0}) – вписать объект", _counterpartyName)
        : _receive && _offer
        ? AL.Services.Lang.F("2. Попросить передать контрагента ({0}) – вписать объект", _counterpartyName)
        // ТРЕТЬЕ ОКНО ОБМЕНА (без синхронизации: выбор → наша половина → получение) — номер 3;
        // само «Получить» из «Передать/Получить» — второе окно (замечено пользователем).
        : _receive && DeferWrite
        ? AL.Services.Lang.F("3. Получить от контрагента ({0}) – вписать объект", _counterpartyName)
        : _receive
        ? AL.Services.Lang.F("2. Получить от контрагента ({0}) – вписать объект", _counterpartyName)
        : _offer && _transfer
        ? AL.Services.Lang.F("2. Предложить к передаче контрагенту ({0}) – вписать объект", _counterpartyName)
        : _offer
        ? AL.Services.Lang.F("2. Предложить обмен контрагенту ({0}) – вписать объект", _counterpartyName)
        : _oneWay
            ? AL.Services.Lang.F("2. Передать контрагенту ({0}) – вписать объект", _counterpartyName)
            : AL.Services.Lang.F("3. Обменяться с контрагентом ({0}) – вписать объекты", _counterpartyName);

    public string CommitText
        // ⚠️ ОБМЕН БЕЗ СИНХРОНИЗАЦИИ ЗАВЕРШАЕТСЯ ЗДЕСЬ (решение пользователя): предыдущее окно
        // только собрало отданное, а записывается всё разом отсюда — и кнопка называет то, что
        // и вправду произойдёт.
        => _reviewDoc is not null
            ? (_reviewDoc.Kind == AL.Services.Exchange.DealKind.Approved ? "Выполнить" : "Одобрить")
        : DeferWrite ? "Обменять"
        // ЧУЖОМУ — ПРЕДЛОЖЕНИЕ ЛИБО ПРОСЬБА (документ): вещь никуда не уходит, пока он не ответит.
        : _lend ? (_offer ? "Предложить в долг" : "Одолжить")
        : _borrow ? (_offer ? "Попросить в долг" : "Взять в долг")
        : _receive ? (_offer ? "Попросить передать" : "Получить")
        // Чужому передача по названиям тоже предлагается, а не совершается — как в окне
        // «Передать» с выбранными объектами (там та же надпись).
        : _offer ? (_transfer ? "Предложить к передаче" : "Предложить для обмена")
        : _oneWay ? "Передать" : "Обменяться";

    /// <summary>
    /// Ярлык верхней таблицы отдаваемого объекта. В обмене их два («Было» → «Станет»),
    /// и пара говорит сама за себя; в односторонней передаче ярлык один, и «Было» без
    /// «Станет» читается непонятно — поэтому там он назван прямо.
    /// </summary>
    public string GiveObjectHeader => ShowEmptyBefore ? "Станет" : "Было";

    /// <summary>Заголовки нижних таблиц свойств (по операции на сторону).</summary>
    public string GiveOpHeader => _borrow ? "Получение" : _lend ? "Передача"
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
    public bool ShowSecondOpSide => ShowReceiveSide || _borrow || _lend;

    /// <summary>
    /// ОКНО ТОЛЬКО СОБИРАЕТ, НО НЕ ПИШЕТ. Так работает второе окно обмена без синхронизации:
    /// первое собрало отданное, это собирает полученное, а пишет их ОДНОЙ транзакцией тот, кто
    /// оба окна открыл (см. IReferenceRepository.ExchangeWithoutSync). Передумать человек
    /// вправе до самого конца — до тех пор в базе не появляется ничего.
    /// </summary>
    public bool DeferWrite { get; init; }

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

    /// <summary>Вид: форма (по умолчанию) либо таблица.</summary>
    [ObservableProperty]
    private bool _isFormMode = true;

    public bool ShowsForm => IsFormMode;

    public bool ShowsTable => !IsFormMode;

    partial void OnIsFormModeChanged(bool value)
    {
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

    /// <summary>Сколько объектов описано (не меньше одного).</summary>
    public int RecordCount => _giveRecords.Count;

    /// <summary>Объектов больше одного — тогда и только тогда есть что листать и что бросать.</summary>
    public bool HasManyObjects => RecordCount > 1;

    /// <summary>«2 / 5» — как во всех окнах Системы.</summary>
    public string PositionText => $"{CurrentIndex + 1} / {RecordCount}";

    /// <summary>Последний объект не выбрасывают: без него операции не станет (для отказа есть «Назад»).</summary>
    public bool CanDropRecord => HasManyObjects;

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

    /// <summary>Объекты добавляют и выбрасывают, пока списки не заперты (см. IsLocked).</summary>
    private bool CanEditRecords() => !IsLocked;

    /// <summary>Добавить ещё один объект и встать на него: вписывать будут его.</summary>
    [RelayCommand(CanExecute = nameof(CanEditRecords))]
    private void AddRecord()
    {
        _giveRecords.Add(NewRecord(giving: true));
        _takeRecords.Add(NewRecord(giving: false));
        GiveRows.Add(new FieldTableRow(_giveRecords[^1]));
        ReceiveRows.Add(new FieldTableRow(_takeRecords[^1]));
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

        fields.Add(new FieldEntry { Name = FName, Suggestions = _catalogNames });

        // СВОЙСТВА НАЗВАНИЯ — СРАЗУ ЗА НАЗВАНИЕМ, ДО ЧИСЕЛ: тот же порядок, что во всех окнах
        // Системы (см. ManualDepartureViewModel.Build).
        foreach (var f in _catalog.BuildFields(null))
        {
            fields.Add(f);
        }

        fields.Add(new FieldEntry { Name = FQty });
        fields.Add(new FieldEntry { Name = FMass });
        fields.Add(new FieldEntry { Name = FSum });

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

        // Измеритель задаёт название — следим за ним с самого начала (см. LockMeasure).
        TrackMeasure(fields);
        return fields;
    }

    private void Build()
    {
        try { _catalogNames = _repo.GetObjectCatalogNames(); }
        catch { _catalogNames = Array.Empty<string>(); }

        // ПО ОБЪЕКТУ НА КАЖДЫЙ ОБРАЗЕЦ, И ПЕРВЫЙ ОБЪЕКТ ЕСТЬ ВСЕГДА: без него операции не
        // бывает. Выделили в первом окне несколько строк — все они и загружаются, как в
        // «Изменить» и «Передать» (решение пользователя).
        var count = Math.Max(1, _samples.Count);
        for (var i = 0; i < count; i++)
        {
            _giveRecords.Add(NewRecord(giving: true));
            _takeRecords.Add(NewRecord(giving: false));
            GiveRows.Add(new FieldTableRow(_giveRecords[i]));
            ReceiveRows.Add(new FieldTableRow(_takeRecords[i]));
        }

        // ОБРАЗЦЫ: название и числа списаны с выбранных объектов (решение пользователя).
        // Привязки к ним нет и быть не может — приходит-то чужая вещь; это просто заготовка,
        // чтобы не набирать руками то, что уже есть на экране.
        for (var i = 0; i < _samples.Count; i++)
        {
            var sm = _samples[i];
            SetValue(_giveRecords[i], FName, sm.Name);
            SetNumber(_giveRecords[i], i, 0, FQty, sm.Qty is { } q && q != 0
                ? q.ToString(CultureInfo.CurrentCulture) : string.Empty, sm.Name);
            SetNumber(_giveRecords[i], i, 0, FMass, sm.Mass is { } m && m != 0d
                ? m.ToString("0.####", CultureInfo.CurrentCulture) : string.Empty, sm.Name);
            SetNumber(_giveRecords[i], i, 0, FSum, sm.Sum is { } s && s != 0m
                ? s.ToString("0.##", CultureInfo.CurrentCulture) : string.Empty, sm.Name);
        }

        var now = AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture);

        // Умолчание комментария берётся по НОМЕРУ операции: 11 — «Передать», 12 — «Обменять».
        // ⚠️ УМОЛЧАНИЯ — ТОЙ ОПЕРАЦИИ, КОТОРАЯ БУДЕТ ЗАПИСАНА (замечено пользователем).
        // У ПОЛУЧЕНИЯ умолчание своей стороны: «Получили», а не «Передали» (см. OperationVerbs).
        var opNumber = _receive ? AL.Services.OperationVerbs.Mirror(AL.Services.OperationVerbs.Transfer)
            : _lend || _borrow ? 13 : _oneWay ? 11 : 12;
        AddOpFields(GiveOpFields, now, opNumber);
        AddOpFields(ReceiveOpFields, now, opNumber);

        // ВОЗВРАТ — СЛУЖЕБНАЯ ЗАПИСЬ, и комментарий у неё служебный: человек её не заказывал,
        // она следует из самого одалживания. Тот же текст, что у «Дать в долг» (операция 21).
        if (_borrow || _lend)
        {
            SetValue(ReceiveOpFields, FComment,
                AL.Services.OperationDefaults.ForService(21, "Авто-возврат",
                    "[Авто. Возврат одолженных объектов]"));
        }
    }

    // ==================== ОШИБКА → КУРСОР НА ОШИБОЧНОЕ ЗНАЧЕНИЕ ====================
    //
    // ОБЩЕЕ ПРАВИЛО (решение пользователя): одного сообщения мало — после него курсор должен
    // стоять на неладном значении, в правке, с выделенным значением. Модель ставит текущий
    // объект и ярлыки и называет поле (FieldFocus); ячейку открывает главное окно
    // (FieldFocusBehavior) — по всем таблицам на экране.

    /// <summary>Показать сообщение и попросить курсор в неладное поле. Всегда false — для «return Fail(…)».</summary>
    private bool Fail(string message, FieldEntry? field) => FieldFocus.Fail(_dialog, message, field);

    /// <summary>Поле набора по имени (null — нет такого).</summary>
    private static FieldEntry? Field(ObservableCollection<FieldEntry> fields, string name)
        => fields.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// ЧИСЛОВОЕ ПОЛЕ, В КОТОРОЕ СТАВИТЬ КУРСОР при ошибке чисел: заполненное (оно и неладно)
    /// либо первое открытое для правки (измеритель названия запирает лишние — см. LockMeasure).
    /// </summary>
    private static FieldEntry? NumberField(ObservableCollection<FieldEntry> fields)
    {
        var numeric = new[] { FQty, FMass, FSum }
            .Select(n => Field(fields, n))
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

        // ПО ВСЕМ ОБЪЕКТАМ ОКНА, а не только по показанному: настройку переключают при
        // открытом окне, и остальные наборы полей остались бы без строки «Рв».
        foreach (var record in _giveRecords)
        {
            WorkRow.Toggle(record, show,
                _receive ? string.Empty : AL.Data.WorkTimeRule.Unknown);
        }

        foreach (var record in _takeRecords)
        {
            WorkRow.Toggle(record, show, AL.Data.WorkTimeRule.Unknown);
        }
    }


    /// <summary>
    /// «Рв» = 0 — ДЛЯ ПОЛУЧЕНИЯ. Труд с вещью не переходит (правило «в»), так что величина
    /// известна и равна нулю; знак вопроса означал бы «неизвестно», а это неправда.
    /// </summary>
    private static void AddZeroWorkField(ObservableCollection<FieldEntry> target)
    {
        if (!UserSettings.Current.ShowWorkTime)
        {
            return;
        }

        target.Add(new FieldEntry
        {
            Name = AL.Data.WorkTimeRule.Column,
            Value = string.Empty,
            IsReadOnly = true
        });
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

        // Формат, выбранный в строке «Фт» у нового названия, запирает числа так же (см. NewRecord).
        measure ??= ObjectTraitFields.Of(fields)?.Measure;

        for (var i = 0; i < 3; i++)
        {
            var field = fields.FirstOrDefault(f => string.Equals(
                f.Name, i switch { 0 => FQty, 1 => FMass, _ => FSum }, StringComparison.OrdinalIgnoreCase));
            if (field is null)
            {
                continue;
            }

            var locked = measure is int m && m != i;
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
            _dialog.ShowError($"Не удалось завести название в Справочнике объектов.\n{ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// «Рв» — СПРАВОЧНО и со знаком вопроса, при включённом показе (см. RefreshWorkTime).
    /// </summary>
    private static void AddWorkField(ObservableCollection<FieldEntry> target)
    {
        if (!UserSettings.Current.ShowWorkTime)
        {
            return;
        }

        target.Add(new FieldEntry
        {
            Name = AL.Data.WorkTimeRule.Column,
            Value = AL.Data.WorkTimeRule.Unknown,
            IsReadOnly = true
        });
    }

    private static void AddOpFields(ObservableCollection<FieldEntry> target, string now, int opNumber)
    {
        target.Add(RegistrationClock.Track(new FieldEntry { Name = FRegTime, Value = now, IsReadOnly = true }));
        target.Add(new FieldEntry { Name = FOpTime, IsDate = true, Value = now });
        target.Add(new FieldEntry { Name = FComment, Value = OperationDefaults.For(opNumber, FComment) });
    }

    /// <summary>Выполнить операцию. true — окно можно закрыть.</summary>
    public bool TryCommit()
    {
        string Get(ObservableCollection<FieldEntry> src, string n) => src
            .FirstOrDefault(f => string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase))?.Value ?? string.Empty;

        // ЧИСЛО — ТОЛЬКО ИЗ ОТКРЫТОГО ПОЛЯ: запертое поле принадлежит чужому измерителю
        // (см. LockMeasure), и что бы в нём ни лежало, в запись оно идти не должно.
        // В ЗАПЕРТОМ ЦЕЛИКОМ ОКНЕ (исполнение согласованного, см. IsLocked) заперты все поля,
        // и там числа читаются как есть: чужого измерителя в них нет (см. SetNumber).
        string Num(ObservableCollection<FieldEntry> src, string n) => src
            .FirstOrDefault(f => string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase)) is { } f
            && (!f.IsReadOnly || IsLocked) ? f.Value : string.Empty;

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
                    : _offer && !_transfer
                    ? "Впишите название объекта, предлагаемого к обмену."
                    : _oneWay
                        ? "Впишите название передаваемого объекта."
                        : "Впишите название и отдаваемого («Было»), и получаемого («Станет») объекта.") + at,
                    Field(giveName.Length == 0 ? _giveRecords[i] : _takeRecords[i], FName));
            }

            if (!TryReadNumbers(Num(_giveRecords[i], FQty), Num(_giveRecords[i], FMass),
                    Num(_giveRecords[i], FSum), out var giveType, out var giveMag, out var giveErr))
            {
                CurrentIndex = i;
                ActiveTab = 0;
                return Fail((_lend ? $"Одалживаемый объект: {giveErr}"
                    : _receive ? $"Полученный объект: {giveErr}" : _oneWay
                    ? $"Передаваемый объект: {giveErr}"
                    : $"«Было» (отдаём): {giveErr}") + at, NumberField(_giveRecords[i]));
            }

            giveItems.Add(new PlannedExchangeItem(giveName, giveType, giveMag,
                ObjectTraitFields.Of(_giveRecords[i])?.Values ?? default));

            if (_oneWay)
            {
                continue;
            }

            if (!TryReadNumbers(Num(_takeRecords[i], FQty), Num(_takeRecords[i], FMass),
                    Num(_takeRecords[i], FSum), out var takeType, out var takeMag, out var takeErr))
            {
                CurrentIndex = i;
                ActiveTab = 1;
                return Fail($"«Станет» (получаем): {takeErr}" + at, NumberField(_takeRecords[i]));
            }

            takeItems.Add(new PlannedExchangeItem(takeName, takeType, takeMag));
        }

        if (!TryReadSide(GiveOpFields, _lend ? "Передача" : _oneWay ? "Свойства операции" : "Отдаём", out var giveSide))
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
        if (subjectId == _counterpartyId)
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

        // РАССМОТРЕНИЕ: ответ документом (и исполнение согласованного) — отдельный путь.
        if (_review is not null)
        {
            return CommitReview(giveItems, giveSide, takeItems, takeSide, subjectId);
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
        if (!_offer && !_receive && !giveFuture && !takeFuture)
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
        if (!_receive && !_lend && !_offer)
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

        var give = giveItems;
        var take = takeItems;

        // ПРЕДЛОЖЕНИЕ ЧУЖОМУ — ТОЛЬКО ДОКУМЕНТ (решение пользователя, «Протокол обмена
        // документами.md»): в учёт не пишется ничего, названия в справочник не заводятся —
        // всё это случится при исполнении, когда стороны договорятся.
        if (_offer)
        {
            return SendOffer(give, giveSide, take, takeSide);
        }

        // Новые названия — в справочник, со свойствами, ДО записи (см. EnsureCatalogRecords).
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
                _repo.LendObjectsByNames(subjectId, _counterpartyId, give, giveSide, give, takeSide);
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
                _repo.BorrowObjects(subjectId, _counterpartyId, give, giveSide, give, takeSide);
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
                    return true;
                }

                _repo.ReceiveObjects(subjectId, _counterpartyId, give, giveSide);
                return true;
            }

            // 11 — «Передать» (односторонняя), 12 — «Обменять».
            // Основная валюта — для цены покупки за деньги (как у фактического обмена).
            _repo.ExchangePlannedByNames(subjectId, _counterpartyId, give, take, giveSide, takeSide,
                _oneWay ? 11 : 12, mainCurrency: UserSettings.Current.MainCurrency);
            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError(_lend
                ? $"Не удалось выполнить одалживание.\n{ex.Message}"
                : _borrow
                ? $"Не удалось записать взятие в долг.\n{ex.Message}"
                : _receive
                ? $"Не удалось записать получение.\n{ex.Message}"
                : _oneWay
                ? $"Не удалось выполнить передачу.\n{ex.Message}"
                : $"Не удалось выполнить обмен.\n{ex.Message}");
            return false;
        }
    }

    // ==================== ПРЕДЛОЖЕНИЕ — ДОКУМЕНТ СДЕЛКИ ====================
    //
    // Списки документа пишутся ОТ ЛИЦА ПРЕДЛАГАЮЩЕГО (нас): «Предлагаю» — что даём, «Хочу
    // взамен» — что получаем. Раскладка по режимам окна:
    //   • передача — «Предлагаю» = объекты окна с моментом передачи;
    //   • получить (просьба передать нам) — «Хочу взамен» = объекты окна;
    //   • обмен — «Предлагаю» = «Было», «Хочу взамен» = «Станет», у каждого свой момент;
    //   • одолжить — «Предлагаю» = объекты с моментом передачи, «Хочу взамен» = те же с
    //     моментом возврата, одалживает — мы;
    //   • попросить в долг — «Хочу взамен» = объекты с моментом получения, «Предлагаю» = те же
    //     с моментом возврата, одалживает — контрагент.

    /// <summary>Собрать документ «Предложение» из полей окна и выгрузить его в исходящие.</summary>
    private bool SendOffer(IReadOnlyList<PlannedExchangeItem> give, ExchangeSideInput giveSide,
        IReadOnlyList<PlannedExchangeItem> take, ExchangeSideInput takeSide)
    {
        var us = Us;
        var (ourGive, ourWant) = SidesFromWindow(give, giveSide, take, takeSide);
        var doc = new AL.Services.Exchange.DealDocument
        {
            Kind = AL.Services.Exchange.DealKind.Offer,
            Sender = us,
            Receiver = _counterpartyName,
            Proposer = us,
            Action = _lend || _borrow ? AL.Services.Exchange.DealAction.Lending
                : _oneWay ? AL.Services.Exchange.DealAction.Transfer
                : AL.Services.Exchange.DealAction.Exchange,
            Lender = _lend ? us : _borrow ? _counterpartyName : string.Empty,
            Give = ourGive,
            Want = ourWant
        };

        return AL.Services.Exchange.DealFlow.Send(_repo, _dialog, doc) is not null;
    }

    /// <summary>Стороны сделки С НАШЕЙ ТОЧКИ ЗРЕНИЯ из полей окна (раскладка по режимам — выше).</summary>
    private (AL.Services.Exchange.DealSide OurGive, AL.Services.Exchange.DealSide OurWant) SidesFromWindow(
        IReadOnlyList<PlannedExchangeItem> give, ExchangeSideInput giveSide,
        IReadOnlyList<PlannedExchangeItem> take, ExchangeSideInput takeSide)
    {
        var items = give.Select((it, i) => ToDealItem(it, _giveRecords[i])).ToList();
        var counter = take.Select((it, i) => ToDealItem(it, _takeRecords[i])).ToList();
        static AL.Services.Exchange.DealSide Side(DateTime moment, List<AL.Services.Exchange.DealItem> list)
            => new() { Moment = moment, Items = list };

        if (_lend)
        {
            return (Side(giveSide.OperationTime, items), Side(takeSide.OperationTime, Copy(items)));
        }

        if (_borrow)
        {
            return (Side(takeSide.OperationTime, Copy(items)), Side(giveSide.OperationTime, items));
        }

        if (_receive)
        {
            return (new AL.Services.Exchange.DealSide(), Side(giveSide.OperationTime, items));
        }

        if (_oneWay)
        {
            return (Side(giveSide.OperationTime, items), new AL.Services.Exchange.DealSide());
        }

        return (Side(giveSide.OperationTime, items), Side(takeSide.OperationTime, counter));
    }
    /// <summary>Объект документа из строки окна: название, одно число и свойства справочника.</summary>
    private AL.Services.Exchange.DealItem ToDealItem(PlannedExchangeItem item, ObservableCollection<FieldEntry> record)
    {
        // СВОЙСТВА НАЗВАНИЯ ПО НАШЕМУ ЭТАЛОНУ – по ним получатель сверяет присланное со своим
        // (правила приёма, см. IncomingRules). Названия у нас нет – «не известен».
        var traits = _repo.GetObjectTraitsByName(item.Name.Trim()) ?? default;
        return new()
        {
            Name = item.Name,
            Structure = traits.Structure,
            Matter = traits.Matter,
            Composite = traits.Structure == 2,
            Complex = traits.Matter == 2,
            Quantity = item.TypeField == 0 ? decimal.ToInt32(item.Magnitude) : null,
            Mass = item.TypeField == 1 ? (double)item.Magnitude : null,
            Sum = item.TypeField == 2 ? item.Magnitude : null,
            Fields = PropertyFields(record)
                .Where(f => !string.IsNullOrWhiteSpace(f.Value))
                .Select(f => new AL.Services.Exchange.PacketField { Name = f.Name, Value = f.Value.Trim() })
                .ToList()
        };
    }

    private static List<AL.Services.Exchange.DealItem> Copy(IEnumerable<AL.Services.Exchange.DealItem> items)
        => items.Select(i => new AL.Services.Exchange.DealItem
        {
            Name = i.Name, Quantity = i.Quantity, Mass = i.Mass, Sum = i.Sum, Composite = i.Composite,
            Complex = i.Complex, Structure = i.Structure, Matter = i.Matter, Fields = i.Fields.Select(f => new AL.Services.Exchange.PacketField { Name = f.Name, Value = f.Value }).ToList()
        }).ToList();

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
                _repo.LendObjects(subjectId, _counterpartyId, given, give, giveSide, takeSide,
                    transferPlanned: false, currency);
                return true;
            }

            if (_transfer)
            {
                // Как в окне «Передать»: своему — переход, чужому — один расход
                // (см. ExchangeObjectsCore).
                _repo.ExchangeObjects(subjectId, _counterpartyId, given, none, giveSide, giveSide,
                    11, currency);
                return true;
            }

            if (ownCounterparty)
            {
                _repo.ExchangeObjects(subjectId, _counterpartyId, given, taken, giveSide, takeSide, 12, currency);
                return true;
            }

            // Обмен с чужим: наше уходит, названное приходит — одним блоком. Чужой с
            // синхронизацией сюда не приходит — ему уходит документ (см. _offer).
            _repo.ExchangeWithoutSync(subjectId, _counterpartyId, given, giveSide, take, takeSide, currency);
            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError(_lend
                ? $"Не удалось выполнить одалживание.\n{ex.Message}"
                : _transfer
                ? $"Не удалось выполнить передачу.\n{ex.Message}"
                : $"Не удалось выполнить обмен.\n{ex.Message}");
            return false;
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
            problem = AL.Services.Lang.F("Объект «{0}» имеется {1} лишь в величине {2} из вписанных {3}: "
                + "уменьшите величину либо укажите будущий «Момент операции»{4} – операция будет плановой.",
                name, where, Fmt(total, item.TypeField), Fmt(item.Magnitude, item.TypeField), whereDate);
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
        var empty = new List<PhaseValueData>();
        side = new ExchangeSideInput(regDate, opTime, comment.Length == 0 ? null : comment, empty, empty, empty);
        return true;
    }

    /// <summary>Прочитать числовые поля: должно быть заполнено РОВНО одно (>0). Оно задаёт тип.</summary>
    private static bool TryReadNumbers(string qtyText, string massText, string sumText,
        out int typeField, out decimal magnitude, out string? error)
    {
        typeField = 0;
        magnitude = 0m;
        error = null;

        var haveQty = TryPos(qtyText, out var q);
        var haveMass = TryPos(massText, out var m);
        var haveSum = TryPos(sumText, out var s);

        if (IsBad(qtyText) || IsBad(massText) || IsBad(sumText))
        {
            error = "числовое значение должно быть положительным числом.";
            return false;
        }

        var count = (haveQty ? 1 : 0) + (haveMass ? 1 : 0) + (haveSum ? 1 : 0);
        if (count == 0)
        {
            error = "впишите одно числовое значение (количество, массу или номинал).";
            return false;
        }

        if (count > 1)
        {
            error = "заполните РОВНО одно числовое поле – оно задаёт тип объекта.";
            return false;
        }

        if (haveQty)
        {
            if (Math.Abs(q - Math.Round(q)) > 1e-9)
            {
                error = "«Количество» должно быть целым числом.";
                return false;
            }

            typeField = 0;
            magnitude = (decimal)q;
        }
        else if (haveMass)
        {
            // ДО ХРАНИМОЙ ТОЧНОСТИ (4 знака). Масса меньше наименьшей доли иначе округлялась бы
            // в базе до нуля, и в плановых повисал бы объект БЕЗ ВЕЛИЧИНЫ: ни актуализировать,
            // ни отменить его нельзя — обе операции требуют отрицательного числа, а там ноль.
            typeField = 1;
            magnitude = decimal.Round((decimal)m, 4, MidpointRounding.AwayFromZero);
            if (magnitude <= 0m)
            {
                error = "«Масса» меньше наименьшей хранимой доли (0,0001).";
                return false;
            }
        }
        else
        {
            typeField = 2;
            magnitude = decimal.Round((decimal)s, 2, MidpointRounding.AwayFromZero);
            if (magnitude <= 0m)
            {
                error = "«Номинал» меньше копейки.";
                return false;
            }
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
