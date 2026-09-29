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
/// Встроенное окно «Соединить несколько объектов в один» с двумя ярлыками. «Стало» —
/// новый объект: «Название» (правится), Масса/Сумма (суммы взятых частей), свойства
/// обеих фаз и уровень операции. «Было» — исходные объекты и берущиеся от них части
/// (количество/масса/сумма, правятся). Если части не менять — соединяются целые объекты;
/// если уменьшить — сначала объекты разделяются, затем части соединяются, затем авто-соединение.
/// </summary>
public sealed partial class MergeOperationViewModel : ObservableObject, IWorkTimeAware
{
    public const string DateFormat = "dd-MM-yyyy HH:mm";
    public const string FRegTime = "Момент регистрации";
    public const string FOpTime = "Момент операции";
    public const string FComment = "Комментарий";
    public const string FName = "Название";

    private const string CatalogObjects = "Справочник объектов";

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
    private readonly IReadOnlyList<int> _sourceIds;

    /// <summary>
    /// Свойства объекта справочника в «Стало» — общий приём (см. <see cref="ObjectCatalogFields"/>):
    /// новое название заводит объект в справочнике со свойствами, существующее — свойства
    /// только для чтения.
    /// </summary>
    private readonly ObjectCatalogFields _catalog;

    /// <summary>
    /// Самое позднее поступление среди участвующих объектов — для общего правила времени
    /// (<see cref="OperationTimeRule"/>): операция всегда позже поступления объекта.
    /// </summary>
    private DateTime? _latestArrival;
    private bool _sourcePlanned;

    /// <summary>Среди исходных есть фактический — плановая операция над ним запрещена.</summary>
    private bool _anySourceFact;

    private readonly bool _mix; // «Сплавить» (иначе — «Соединить»)

    // Исходные объекты (нужны для проверки названия в режиме «Сплавить»).
    private IReadOnlyList<MergeObjectInfo> _sourceInfos = new List<MergeObjectInfo>();

    public MergeOperationViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, IReadOnlyList<int> sourceIds, bool mix = false)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
        _sourceIds = sourceIds;
        _mix = mix;
        _catalog = new ObjectCatalogFields(repo, dialog);

        // Режим просмотра ярлыка «Было» (таблица/форма) — как пользователь оставил в прошлый раз.
        _beforeIsFormMode = UserSettings.Current.GetFormMode(ViewModeKey, fallback: true);
    }

    /// <summary>Ключ запоминания режима просмотра между сеансами.</summary>
    private const string ViewModeKey = "op:merge:before";

    public IShellHost Shell => _shell;

    /// <summary>
    /// ПОЛЕ «РАБОТА ВЫПОЛНЕНА» (последняя строка нижней таблицы): время, потраченное на саму сборку
    /// (сплавление). Выход здесь один — вся прибавка идёт ему.
    /// </summary>
    public LabourField Labour { get; } = new();

    /// <inheritdoc />
    public void RefreshWorkTime()
    {
        var show = AL.Services.UserSettings.Current.ShowWorkTime;
        foreach (var row in BeforeRows)
        {
            row.ShowWorkRow(show);
        }

        if (_workField is not null)
        {
            var at = Fields.IndexOf(_workField);
            if (show && at < 0)
            {
                Fields.Add(_workField);
            }
            else if (!show && at >= 0)
            {
                Fields.RemoveAt(at);
            }
        }

        Labour.SetVisible(show);

        // Труд результата — сумма долей, взятых у исходных объектов; пересчитываем сразу,
        // иначе включённая на ходу строка стояла бы пустой.
        RecalcStalo();
    }


    /// <summary>
    /// Сколько объектов нужно операции: и «Соединить», и «Сплавить» — не менее двух.
    /// (Раньше «Сплавить» принимал один объект — расплавка; сплавление одного запрещено.)
    /// </summary>
    private int MinSources => 2;

    public string HeaderText
        => _mix
            ? "2. Сплавить (смешать) выбранные объекты в один"
            : "2. Собрать выбранные объекты в один";

    /// <summary>Текст кнопки записи — по названию операции.</summary>
    public string CommitText => _mix ? "Сплавить" : "Собрать";

    /// <summary>
    /// ГЛАВА ПОМОЩИ — ПО ОПЕРАЦИИ, А НЕ ПО ОКНУ. Окно одно на две операции, и тема прежде
    /// стояла в разметке одной строкой: «Собрать в целое» открывало главу «Сплавить/Смешать».
    /// </summary>
    public string HelpTopic => _mix ? "Сплавить/Смешать" : "Собрать";

    /// <summary>
    /// Ярлык «Стало»: поля нового объекта одной таблицей «Поле/Значение». НАБЛЮДАЕМЫЙ СПИСОК:
    /// строка «Рв» появляется и исчезает, пока окно открыто (Shift+Ctrl+W).
    /// </summary>
    public ObservableCollection<FieldEntry> Fields { get; } = new();

    /// <summary>Ярлык «Было»: исходные объекты и берущиеся от них части.</summary>
    public ObservableCollection<MergePartRowViewModel> BeforeRows { get; } = new();

    /// <summary>Пользовательские столбцы справочника объектов — для столбцов таблицы «Было».</summary>
    public IReadOnlyList<string> CatalogPropertyColumns => _catalog.PropertyColumns();

    /// <summary>
    /// Свойства ФАЗ И ОПЕРАЦИИ — общие для «Было» и «Стало», поэтому показываются под
    /// ярлыками, а не внутри одного из них (образец — второе окно «Добавить»).
    ///
    /// Свойства самого объекта («Название», «Количество», «Масса») остаются в «Стало»:
    /// они относятся к получаемому объекту, а не к операции.
    /// </summary>
    public ObservableCollection<FieldEntry> OperationFields { get; } = new();

    /// <summary>
    /// Все поля окна: объекта и операции. Значения собираются отсюда — набор разделён
    /// только для показа, а записи касается целиком.
    /// </summary>
    private IEnumerable<FieldEntry> AllFields() => Fields.Concat(OperationFields);


    // Ссылки на поля «Количество»/«Масса»/«Сумма» ярлыка «Стало» — для пересчёта по частям из «Было».
    private FieldEntry? _qtyField;
    private FieldEntry? _massField;
    private FieldEntry? _sumField;

    /// <summary>«Рв» результата — сумма долей, взятых у исходных объектов (только просмотр).</summary>
    private FieldEntry? _workField;

    // Поле «Название» и строки-свойства «Стало»: при смене названия свойства
    // перечитываются (существующий объект → read-only из справочника, новый → ввод).
    private FieldEntry? _nameField;
    private IReadOnlyList<FieldEntry> _catalogProps = System.Array.Empty<FieldEntry>();

    /// <summary>
    /// Пользователь задал сумму нового объекта сам. С этого момента пересчёт по ярлыку
    /// «Было» её не трогает, и в базу пишется заданное значение, а не сумма частей.
    /// </summary>
    private bool _sumEdited;

    /// <summary>Значение суммы меняет пересчёт, а не пользователь — правкой не считается.</summary>
    private bool _sumUpdating;

    /// <summary>
    /// «Собрать»/«Сплавить»: тип результата зависит от типов исходных объектов.
    /// _mergeAllWeight — все исходные весовые (показываем общую массу).
    /// </summary>
    private bool _mergeAllWeight;

    /// <summary>«Сплавить»/«Собрать»: среди исходных есть ШТУЧНЫЕ (у них нет массы) — тогда масса результата
    /// должна ПРЕВЫШАТЬ массу весовых исходных (штучные добавляют массу).</summary>
    private bool _mergeHasPiece;

    /// <summary>«Собрать»/смешанный: пользователь правил «Массу» — пересчёт по «Было» её не трогает.</summary>
    private bool _massEdited;

    /// <summary>Значение массы меняет пересчёт, а не пользователь — правкой не считается.</summary>
    private bool _massUpdating;

    /// <summary>Пользователь правил «Количество» — пересчёт по коэффициентам его не трогает.</summary>
    private bool _qtyEdited;

    /// <summary>Значение количества меняет пересчёт, а не пользователь — правкой не считается.</summary>
    private bool _qtyUpdating;

    /// <summary>
    /// КОЭФФИЦИЕНТЫ ПЕРЕВОДА ИСХОДНЫХ («К→М», «М→К» их названий) — по номеру объекта, одно чтение
    /// на окно. По ним предлагаются масса и количество результата (решение пользователя, 13.09.2026).
    /// </summary>
    private readonly Dictionary<int, (double? ToMass, double? ToQty)> _factors = new();

    // ==================== Ярлык «Было»: режим формы и навигация ====================

    /// <summary>Режим «Форма» (по умолчанию) ярлыка «Было»: один объект + навигация.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BeforeIsTableMode))]
    private bool _beforeIsFormMode = true;

    public bool BeforeIsTableMode => !BeforeIsFormMode;

    /// <summary>Запомнить выбранный режим просмотра — восстановится при следующем открытии.</summary>
    partial void OnBeforeIsFormModeChanged(bool value)
    {
        UserSettings.Current.SetFormMode(ViewModeKey, value);
        UserSettings.Current.Save();
    }

    /// <summary>
    /// Активная вкладка (0 — «Было», 1 — «Стало»). Хранится во ViewModel, потому что окно
    /// пересоздаётся при каждом показе сообщения (оверлей подменяет содержимое). По умолчанию —
    /// «Стало». При неверном вводе в «Было» переводится на 0, чтобы после сообщения окно
    /// вернулось на «Было», а не на «Стало».
    /// </summary>
    [ObservableProperty]
    private int _activeTab = 1;

    /// <summary>Строка объекта, в ячейку которой нужно вернуть курсор после сообщения (или null).</summary>
    public MergePartRowViewModel? PendingFocusRow { get; private set; }

    /// <summary>Поле, значение которого нужно выделить для повторного ввода (или null).</summary>
    public FieldEntry? PendingFocusField { get; private set; }

    /// <summary>Сбросить запрос на возврат курсора (после того как представление его выполнило).</summary>
    public void ClearPendingFocus()
    {
        PendingFocusRow = null;
        PendingFocusField = null;
    }

    /// <summary>Текущий объект в режиме формы.</summary>
    [ObservableProperty]
    private MergePartRowViewModel? _beforeCurrent;

    private int _beforeIndex;

    /// <summary>Положение текущего объекта: «N / Всего».</summary>
    public string BeforePosition =>
        BeforeRows.Count == 0 ? "0 / 0" : $"{_beforeIndex + 1} / {BeforeRows.Count}";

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

    [RelayCommand(CanExecute = nameof(CanGoBackBefore))]
    private void FirstBefore() => MoveBefore(0);

    [RelayCommand(CanExecute = nameof(CanGoBackBefore))]
    private void PrevBefore() => MoveBefore(_beforeIndex - 1);

    [RelayCommand(CanExecute = nameof(CanGoForwardBefore))]
    private void NextBefore() => MoveBefore(_beforeIndex + 1);

    [RelayCommand(CanExecute = nameof(CanGoForwardBefore))]
    private void LastBefore() => MoveBefore(BeforeRows.Count - 1);


    /// <summary>
    /// Выбросить текущий объект из операции — корзина в панели навигации, та же, что в
    /// «Добавить» и «Изменить» (решение пользователя). На ПОСЛЕДНЕМ объекте притухает:
    /// выбросить его значило бы остаться без операции, а для отказа есть «Назад».
    /// Запись идёт по строкам этой таблицы, поэтому выброшенный объект в операцию не попадёт.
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

    public bool Load()
    {
        IReadOnlyList<MergeObjectInfo> infos;
        try
        {
            infos = _repo.GetObjectsInfo(_sourceIds);
            // Max по DateTime? пропускает пустые и вернёт null, если дат нет вовсе.
            _latestArrival = infos.Max(o => o.ArrivalDate);
            _sourcePlanned = infos.Any(o => o.Planned);
            _anySourceFact = infos.Any(o => !o.Planned);
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Ошибка при считывании информации.\n{ex.Message}");
            return false;
        }

        if (infos.Count < MinSources)
        {
            _dialog.ShowMessage("Не удалось считать информацию об объектах.");
            return false;
        }

        if (infos.Any(o => !o.Available))
        {
            _dialog.ShowMessage("Один из объектов выбыл: операция с ним невозможна.");
            return false;
        }

        _sourceInfos = infos; // для проверки названия в режиме «Сплавить»

        var totalMass = infos.Sum(o => o.Mass ?? 0d);
        var totalSum = infos.Aggregate(0m, (acc, o) => acc + (o.Sum ?? 0m));
        // НАЗВАНИЕ ПО УМОЛЧАНИЮ (решение пользователя, 25.09.2026): «Собрать» – исходные через
        // дефис («Помидор-Огурец»), «Сплавить» – то же с «расплавленный»; занятое объектом с
        // другими свойствами – с цифрой (см. DefaultObjectName). Свойства результата – те, что
        // покажут значки ниже: «Собрать» – штучный составной сложный, «Сплавить» – весовой
        // элементарный сложный.
        var joined = AL.Services.DefaultObjectName.Joined(infos.Select(o => o.Name));
        var defaultName = AL.Services.DefaultObjectName.Free(_repo,
            _mix ? AL.Services.DefaultObjectName.Melted(joined) : joined,
            format: _mix ? 2 : 1, structure: _mix ? 1 : 2, matter: 2);

        Fields.Clear();
        OperationFields.Clear();

        // Значки — какими признаки станут после операции: «Соединить» даёт составной
        // объект, «Сплавить» — сложный; сложность наследуется, если сложен хоть один источник.
        //
        // «ТИП» РЕЗУЛЬТАТА ВЫБИРАЕТ ПОЛЬЗОВАТЕЛЬ (решение пользователя, 06.09.2026): штучный
        // (заполнено «Количество») либо весовой (заполнена «Масса») — и у «Собрать», и у
        // «Сплавить». Значок следует за тем, какое из двух полей заполнено (см. RefreshType).
        // Прежде «Собрать» давал всегда штучный, «Сплавить» — всегда весовой, и запрет был снят.
        _typeField = new FieldEntry
        {
            Name = "Фт", IconKind = "ObjectType", IconValue = _mix ? 1 : 0, IsReadOnly = true
        };
        Fields.Add(_typeField);
        Fields.Add(new FieldEntry
        {
            Name = "Сч", IconKind = "Composite", IconValue = !_mix, IsReadOnly = true
        });
        Fields.Add(new FieldEntry
        {
            // Результат ВСЕГДА сложный (и «Сплавить», и «Собрать») — согласовано с записью
            // в репозитории (MergeObjectParts: anyComplex = true).
            Name = "Вщ", IconKind = "Complex", IconValue = true, IsReadOnly = true
        });

        // «Пл» результата — ПЛАНОВЫЙ, если плановым был хоть один источник (тем же признаком
        // датируется и сама операция, см. _sourcePlanned). Обязательством результат быть не
        // может: обязательства в это окно не пускает отбор (LockedPlanned = не обязательство),
        // поэтому код 3, а не 1. Просрочки у него тоже нет — срок у результата будущий.
        Fields.Add(new FieldEntry
        {
            Name = "Пл", IconKind = "Future", IconValue = _sourcePlanned ? 3 : 0, IsReadOnly = true
        });

        // «Рз» РЕЗУЛЬТАТА — всегда «свободно» (замечено пользователем: звёздочки в форме не
        // было вовсе). Собранный объект новый, и резерв на него не переходит: источники,
        // ушедшие в дело, свои резервы теряют (см. ObjectReserve).
        // Резервирование выключено в «Параметрах системы» – строки нет (17.09.2026).
        if (CurrentObjectsViewModel.ReserveEnabled)
        {
            Fields.Add(new FieldEntry
            {
                Name = AL.Data.ObjectReserve.ShortName, IconKind = "Reserve",
                IconValue = false, IsReadOnly = true
            });
        }

        // Название (правится; левый столбец подсвечен). По умолчанию — от первого объекта.
        if (_nameField is not null)
        {
            _nameField.PropertyChanged -= OnNameFieldChanged;
        }

        // Имя результата — с выпадающим списком существующих имён (общий механизм быстрого
        // ввода, как у полей фаз/операций): список + подстановка при наборе в режиме «Форма».
        _nameField = new FieldEntry
        {
            Name = FName, Value = defaultName, FieldGroup = "catalog", Highlight = true,
            Suggestions = _repo.GetObjectCatalogNames()
        };
        Fields.Add(_nameField);

        // Свойства объекта из справочника — ПОСЛЕ «Названия», перед количеством и массой
        // (общий приём). У нового имени редактируемы (уйдут в справочник при записи), у
        // существующего — только чтение из справочника. При смене названия перечитываются.
        _catalogProps = _catalog.BuildFields(defaultName);
        foreach (var prop in _catalogProps)
        {
            Fields.Add(prop);
        }

        _nameField.PropertyChanged += OnNameFieldChanged;

        // Отписка от прежних полей (окно пересоздаётся при показе сообщений).
        if (_sumField is not null)
        {
            _sumField.PropertyChanged -= OnSumFieldChanged;
        }

        if (_massField is not null)
        {
            _massField.PropertyChanged -= OnMassFieldChanged;
        }

        _sumEdited = false;
        _massEdited = false;
        _qtyEdited = false;
        _mergeAllWeight = false;

        _factors.Clear();
        foreach (var info in infos)
        {
            _factors[info.Id] = _repo.FactorsOfObject(info.Id) ?? (null, null);
        }

        // ИЗМЕРИТЕЛЬ РЕЗУЛЬТАТА — НА ВЫБОР ПОЛЬЗОВАТЕЛЯ (решение пользователя): «Количество» и
        // «Масса» открыты в обоих окнах, заполняют РОВНО ОДНО (проверяется при записи).
        // Умолчания прежние: «Собрать» — штучный (Количество = 1), «Сплавить» — весовой (масса
        // равна сумме масс взятых весовых частей; пусто, если весовых нет — задаёт человек).
        //
        // ⚠️ Прежде «Собрать» давал ВСЕГДА штучный (разборка «Вынуть/Разобрать» работает со
        // штучным), «Сплавить» — ВСЕГДА весовой (сплав есть вещество). Оба запрета сняты:
        // как учитывать результат, решает пользователь. Номинал у обоих — только просмотр.
        _mergeAllWeight = _mix && infos.Count > 0 && infos.All(o => (o.Mass ?? 0d) > 0);
        // Правило массы — общее для «Сплавить» и «Собрать» (решение пользователя, 13.09.2026).
        _mergeHasPiece = infos.Any(o => (o.Mass ?? 0d) <= 0d);

        if (_qtyField is not null)
        {
            _qtyField.PropertyChanged -= OnQtyFieldChanged;
        }

        // ЧТО ПРЕДЛОЖИТЬ В ЧИСЛОВЫХ ПОЛЯХ РЕЗУЛЬТАТА (просьба 10.09.2026):
        //   «Собрать»                     — количество 1, как и было;
        //   «Сплавить» из ШТУЧНЫХ         — количество 1: массы у них нет, суммировать нечего;
        //   «Сплавить» из ВЕСОВЫХ         — масса, равная сумме масс взятых частей;
        //   «Сплавить» из тех и других    — И количество, И масса: измеритель выбирает человек
        //                                   (запись потребует оставить ровно одно поле).
        // Прежде сплавление штучных не предлагало ничего, и оба поля оставались пустыми.
        _qtyField = new FieldEntry
        {
            Name = "Количество",
            Value = !_mix || !_mergeAllWeight ? "1" : string.Empty,
            IsNumeric = true,
            IsReadOnly = false
        };
        _qtyField.PropertyChanged += OnQtyFieldChanged;
        Fields.Add(_qtyField);

        _massField = new FieldEntry
        {
            Name = "Масса",
            Value = _mix && totalMass > 0d ? NumberText(totalMass) : string.Empty,
            IsNumeric = true,
            IsReadOnly = false
        };
        _massField.PropertyChanged += OnMassFieldChanged;
        Fields.Add(_massField);

        _sumField = new FieldEntry { Name = "Номинал", Value = string.Empty, IsReadOnly = true };
        Fields.Add(_sumField);

        RefreshType();

        // РАБОЧЕЕ ВРЕМЯ РЕЗУЛЬТАТА — ТОЛЬКО ПРОСМОТР и только при включённом показе.
        //
        // Прежде на стороне «Стало» его не было вовсе, и пользователь не мог узнать, сколько
        // труда войдёт в новый объект, пока не запишет операцию и не откроет его карточку.
        // Труд вошедших вещей входит в результат вместе с ними (правило «д»), поэтому число
        // здесь — сумма долей, взятых у исходных объектов; считает её RecalcStalo.
        //
        // Поле НЕ правится: его задаёт не пользователь, а сложение. Захочет изменить —
        // для этого есть своя операция «15. Рабочее время».
        // Строка готова ВСЕГДА: показ переключают и посреди операции (см. RefreshWorkTime).
        _workField = new FieldEntry
        {
            Name = AL.Data.WorkTimeRule.Column,
            Value = string.Empty,
            IsReadOnly = true
        };

        if (AL.Services.UserSettings.Current.ShowWorkTime)
        {
            Fields.Add(_workField);
        }

        // Порядок: сначала даты, затем комментарий и прочие свойства операции,
        // и только потом свойства фаз.
        // ВРЕМЯ — В НИЖНЮЮ ТАБЛИЦУ: оно относится и к «Было», и к «Стало», как и прочие
        // свойства операции. Порядок строгий: дата регистрации, дата операции,
        // комментарий, прочие свойства операции, фазы по расходу, фазы по приходу.
        var now = AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture);
        OperationFields.Add(RegistrationClock.Track(new FieldEntry { Name = FRegTime, Value = now, IsReadOnly = true }));
        OperationFields.Add(new FieldEntry
        {
            Name = FOpTime, IsDate = true,
            Value = OperationTimeRule.DefaultText(AppClock.Now, _latestArrival, DateFormat, _sourcePlanned)
        });
        // Номер операции зависит от режима: сбор (2) или плавка (6) — умолчания у
        // них свои.
        var opNumber = _mix ? 6 : 2;

        OperationFields.Add(new FieldEntry { Name = FComment, Value = OperationDefaults.For(opNumber, FComment) });
        foreach (var of in _repo.GetOperationFields())
        {
            OperationFields.Add(new FieldEntry { Name = of.Name, Value = OperationDefaults.For(opNumber, of.Name), SourceFieldId = of.Id, FieldGroup = "operation", Suggestions = _repo.GetFieldSuggestions(of.Name, null) });
        }

        // Свойства фаз (расход/приход) — правятся; сохраняются в свою фазу.
        // Названия полей фаз уникальны, поэтому без пометок направления.
        foreach (var pf in _repo.GetPhaseFields(isExpense: true))
        {
            OperationFields.Add(new FieldEntry { Name = AL.Data.PhaseFieldRule.Named(pf.Name, true), Value = OperationDefaults.For(opNumber, pf.Name), SourceFieldId = pf.Id, FieldGroup = "phaseExpense", Suggestions = _repo.GetFieldSuggestions(pf.Name, true) });
        }

        foreach (var pf in _repo.GetPhaseFields(isExpense: false))
        {
            OperationFields.Add(new FieldEntry { Name = AL.Data.PhaseFieldRule.Named(pf.Name, false), Value = OperationDefaults.For(opNumber, pf.Name), SourceFieldId = pf.Id, FieldGroup = "phaseIncome", Suggestions = _repo.GetFieldSuggestions(pf.Name, false) });
        }

        // «РАБОТА ВЫПОЛНЕНА» — ПОСЛЕДНЕЙ СТРОКОЙ нижней таблицы, за свойствами фаз: это не
        // характеристика фазы или операции, а число самой операции (группы и номера
        // справочного поля у него нет, поэтому в сбор значений оно не попадёт).
        Labour.AddTo(OperationFields);

        // Правка вписанного времени тут же меняет «Рв» результата на «Станет»: окно обязано
        // показывать то же число, что запишет база.
        Labour.Changed -= RecalcStalo;
        Labour.Changed += RecalcStalo;

        // Ярлык «Было»: по строке на каждый исходный объект (название + берущаяся часть).
        BeforeRows.Clear();
        foreach (var info in infos)
        {
            MergePartRowViewModel row = null!;
            row = new MergePartRowViewModel(
                info.Id, info.Name, info.Quantity, info.Mass, info.Sum, RecalcStalo,
                (field, revert, message) => ShowRowInvalid(row, field, revert, message),
                // Рабочее время исходного объекта — для столбца «Рв» (только просмотр).
                // ТОЛЬКО ПРИ ВКЛЮЧЁННОМ ПОКАЗЕ: null — строки «Рв» в форме не будет вовсе.
                // Столбец таблицы прячется настройкой сам, а строка формы — нет, и при
                // выключенном показе в форме стояла бы пустая строка (та же ошибка, что была
                // с «Контрагентом»).
                workTime: info.WorkTime ?? 0d, showWork: AL.Services.UserSettings.Current.ShowWorkTime, currencyNames: CurrencyNames, withPlanned: true);
            row.SetFlags(info.Composite, info.Complex);
            row.ForbidCutIfComposite();   // составной при изъятии части не режется
            // «Пл» — разряд объекта: тот же расчёт, что во всех списках (у планового объекта
            // «Дата создания» — это СРОК, и прошедший срок означает просрочку).
            row.PlannedStatus = ComplectRow.PlannedCode(
                info.Planned, info.Obligation, info.ArrivalDate ?? DateTime.MaxValue);
            // «Рз» — резервирование (решение пользователя, 12.09.2026): отложен ли объект
            // под основание (см. ObjectReserve).
            row.Reserved = info.Reserved;
            // Свойства исходного объекта из справочника — только просмотр (общий приём).
            row.SetCatalogProps(_catalog.BuildReadOnlyFields(info.Name));
            BeforeRows.Add(row);
        }

        MoveBefore(0); // текущий объект для режима формы
        RecalcStalo();
        return true;
    }

    // ==================== ОШИБКА → КУРСОР НА ОШИБОЧНОЕ ЗНАЧЕНИЕ ====================
    //
    // ОБЩЕЕ ПРАВИЛО (решение пользователя): после сообщения курсор стоит на неладном значении
    // (см. FieldFocus). У этого окна свой путь уже был: поле, помеченное FieldEntry.Invalid,
    // курсор находит сам при пересоздании окна после сообщения (EditFlow.FocusInvalid) — такие
    // проверки не трогаем. Ниже — для сообщений, у которых пометки не было.

    /// <summary>Сообщение и просьба поставить курсор в поле. Всегда false — для «return Fail(…)».</summary>
    private bool Fail(string message, FieldEntry? field) => FieldFocus.Fail(_dialog, message, field);

    /// <summary>Поле окна по имени — объекта либо операции (null — нет такого).</summary>
    private FieldEntry? FieldNamed(string name) => AllFields()
        .FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// ПОКАЗАТЬ СТРОКУ «БЫЛО» ПЕРЕД ПРОСЬБОЙ О КУРСОРЕ: форма показывает один объект, и поле
    /// чужой строки окну искать негде. Заодно ярлык — «Было» (см. ActiveTab).
    /// </summary>
    private void ShowBefore(MergePartRowViewModel row)
    {
        var i = BeforeRows.IndexOf(row);
        if (i >= 0)
        {
            MoveBefore(i);
        }

        ActiveTab = 0;
    }

    /// <summary>Первое правимое числовое поле строки «Было» (null — числа заперты).</summary>
    private static FieldEntry? NumberField(MergePartRowViewModel row)
        => new[] { row.QtyField, row.MassField, row.SumField }.FirstOrDefault(f => !f.IsReadOnly);

    /// <summary>
    /// Поле строки «Было», о котором говорит текст проверки. Строка отдаёт только текст, а имя
    /// поля в нём стоит в «кавычках» (см. MergePartRowViewModel.Validate) — по нему и узнаём;
    /// не нашлось — первое правимое число.
    /// </summary>
    private static FieldEntry? RowFieldOf(MergePartRowViewModel row, string error)
        => new[] { row.QtyField, row.MassField, row.SumField }
               .FirstOrDefault(f => error.Contains($"«{f.Name}»", StringComparison.Ordinal))
           ?? NumberField(row);

    /// <summary>
    /// Проверить все значения ярлыка «Было» (не больше исходного, не отрицательное,
    /// количество целое, недопустимые свойства). Используется при «ОК» и переходе
    /// на «Стало». Возвращает false и показывает сообщение при первой ошибке.
    /// </summary>
    public bool ValidateBeforeInputs()
    {
        foreach (var row in BeforeRows)
        {
            var error = row.ValidateCurrent();
            if (error is not null)
            {
                ShowBefore(row);

                // Помечаем поле: курсор находит его и по пометке, когда окно после сообщения
                // строится заново (тест пользователя № 17, 14.09.2026).
                var field = RowFieldOf(row, error);
                if (field is not null)
                {
                    field.Invalid = true;
                }

                return Fail($"Объект «{row.Name}»: {error}", field);
            }
        }

        return true;
    }

    // ==================== Ярлык «Было»: обработка неверного ввода ====================

    private bool _hasInvalidBefore; // сейчас обрабатывается неверный ввод (откат отложен)

    /// <summary>
    /// В ярлыке «Было» есть неисправленный неверный ввод. Пока это так, «ОК» и переход на
    /// «Стало» блокируются: обработчик <see cref="ShowRowInvalid"/> сам откатит значение,
    /// покажет сообщение и вернёт курсор в правившуюся ячейку.
    /// </summary>
    public bool HasInvalidBefore => _hasInvalidBefore;

    /// <summary>
    /// Идёт фиксация правок перед сохранением. Включается в окне на PreviewMouseLeftButtonDown
    /// кнопки — ДО потери фокуса ячейкой. В этом режиме неверное значение НЕ откатывается
    /// (иначе ввод пользователя затирался бы, а курсор не находил ошибочную ячейку): оно
    /// остаётся, помечается <see cref="FieldEntry.Invalid"/>, а сообщение показывается один раз
    /// в <see cref="FinishSaveCommit"/>. Курсор возвращает общий механизм (EditFlow.FocusInvalid).
    /// </summary>
    private bool _saveCommitting;
    private string? _saveMessage;

    /// <summary>Начать фиксацию перед сохранением (идемпотентно).</summary>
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
        var had = _hasInvalidBefore;
        if (_saveMessage is not null)
        {
            var m = _saveMessage;
            _saveMessage = null;
            _hasInvalidBefore = false; // сообщение показываем сами — отложенный сброс не нужен
            _dialog.ShowMessage(m);
        }

        return had;
    }

    /// <summary>
    /// Неверный ввод в ярлыке «Было» (при любом способе — Enter, клик по «ОК» или по ярлыку
    /// «Стало»). Откат значения и сообщение откладываются на очередь диспетчера, чтобы не
    /// менять источник прямо во время фиксации правки ячейки (иначе — исключение представления).
    /// При сохранении значение НЕ откатывается: помечаем поле ошибочным, сообщение — потом.
    /// </summary>
    private void ShowRowInvalid(MergePartRowViewModel row, FieldEntry field, Action revert, string message)
    {
        if (_hasInvalidBefore)
        {
            return; // уже обрабатывается — второе сообщение не показываем
        }

        _hasInvalidBefore = true;
        field.Invalid = true;

        // Запомнить, куда вернуть пользователя (представление считает это в OnMergeLoaded).
        ActiveTab = 0;
        PendingFocusRow = row;
        PendingFocusField = field;

        // При сохранении значение не откатываем и сообщение не шлём отложенно — оставляем ввод,
        // сообщение покажет FinishSaveCommit, курсор вернёт EditFlow.FocusInvalid.
        if (_saveCommitting)
        {
            _saveMessage ??= message;
            return;
        }

        System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                revert();          // вернуть прежнее (корректное) значение
                ActiveTab = 0;     // подтвердить «Было» уже ПОСЛЕ обработки клика (до пересоздания окна)
                _dialog.ShowMessage(message); // сообщение (окно пересоздастся, вернётся на «Было»)
            }
            finally
            {
                _hasInvalidBefore = false;
            }
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    /// Смена «Названия» нового объекта: перечитать свойства справочника. Ввели существующее
    /// имя — свойства становятся read-only со значениями из справочника (если пользователь
    /// успел их изменить — сообщение и восстановление); новое — свойства снова редактируемы.
    /// </summary>
    private void OnNameFieldChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FieldEntry.Value))
        {
            // БЕЗ СООБЩЕНИЯ (решение пользователя): свойства известного названия просто восстанавливаются.
            _catalog.Adjust(_nameField?.Value, _catalogProps, showMessage: false);
        }
    }

    /// <summary>Правка суммы пользователем: дальше пересчёт по «Было» её не меняет.</summary>
    private void OnSumFieldChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_sumUpdating && e.PropertyName == nameof(FieldEntry.Value))
        {
            _sumEdited = true;
        }
    }

    /// <summary>
    /// «Собрать» (смешанные исходные): пользователь правит «Массу». Дальше пересчёт по «Было»
    /// массу не трогает. Второе числовое поле НЕ очищаем автоматически: если пользователь
    /// заполнил и «Количество», и «Массу», проверка при сохранении попросит убрать одно —
    /// иначе (при «тихом» очищении) неясно, какое из значений будет записано.
    /// </summary>
    private void OnMassFieldChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FieldEntry.Value))
        {
            return;
        }

        RefreshType();

        if (!_massUpdating)
        {
            _massEdited = true;
        }
    }

    /// <summary>
    /// Правка «Количества» результата: меняется значок типа (см. RefreshType), а правка
    /// пользователя снимает пересчёт количества по коэффициентам.
    /// </summary>
    private void OnQtyFieldChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FieldEntry.Value))
        {
            return;
        }

        RefreshType();

        if (!_qtyUpdating)
        {
            _qtyEdited = true;
        }
    }

    // ==================== Коэффициенты перевода (решение пользователя, 13.09.2026) ====================

    /// <summary>Штучный исходный: количество без массы и номинала.</summary>
    private static bool IsPieceRow(MergePartRowViewModel r)
        => (r.OrigQty ?? 0) > 0 && (r.OrigMass ?? 0d) <= 0d && (r.OrigSum ?? 0m) == 0m;

    /// <summary>Весовой исходный: есть масса.</summary>
    private static bool IsWeightRow(MergePartRowViewModel r) => (r.OrigMass ?? 0d) > 0d;

    private (double? ToMass, double? ToQty) FactorsOf(MergePartRowViewModel r)
        => _factors.TryGetValue(r.ObjectId, out var f) ? f : (null, null);

    /// <summary>
    /// МАССА РЕЗУЛЬТАТА ПО «К→М» ШТУЧНЫХ: масса взятых весовых + взятые штуки × «К→М». null —
    /// предложить нечего: штучных нет, у кого-то из них коэффициент не задан, либо среди исходных
    /// есть ни штучный, ни весовой (денежный).
    /// </summary>
    private double? MassByFactors()
    {
        if (BeforeRows.Any(r => !IsPieceRow(r) && !IsWeightRow(r)))
        {
            return null;
        }

        var pieces = BeforeRows.Where(IsPieceRow).ToList();
        if (pieces.Count == 0 || pieces.Any(r => FactorsOf(r).ToMass is null))
        {
            return null;
        }

        var mass = BeforeRows.Where(IsWeightRow).Sum(r => r.TakenMass ?? 0d)
                   + pieces.Sum(r => (r.TakenQty ?? 0) * FactorsOf(r).ToMass!.Value);
        return Math.Round(mass, 4, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// КОЛИЧЕСТВО РЕЗУЛЬТАТА ПО «М→К» ВЕСОВЫХ: взятые штуки + масса взятых весовых × «М→К»
    /// (целое, не меньше 1). null — весовых нет либо у кого-то из них коэффициент не задан.
    /// </summary>
    private int? QtyByFactors()
    {
        if (BeforeRows.Any(r => !IsPieceRow(r) && !IsWeightRow(r)))
        {
            return null;
        }

        var weights = BeforeRows.Where(IsWeightRow).ToList();
        if (weights.Count == 0 || weights.Any(r => FactorsOf(r).ToQty is null))
        {
            return null;
        }

        var qty = BeforeRows.Where(IsPieceRow).Sum(r => (double)(r.TakenQty ?? 0))
                  + weights.Sum(r => (r.TakenMass ?? 0d) * FactorsOf(r).ToQty!.Value);
        return Math.Max(1, (int)Math.Round(qty, MidpointRounding.AwayFromZero));
    }

    /// <summary>
    /// НОВЫЙ ВЕС ШТУКИ, ОПРЕДЕЛЁННЫЙ ПОЛЬЗОВАТЕЛЕМ: (масса результата − масса весовых) / число
    /// взятых штук. null — определять нечего: операция плановая (масса — прогноз, не взвешивание),
    /// штучные разных названий (делёж массы между ними неизвестен), среди исходных есть денежный,
    /// либо масса равна предложенной по прежнему «К→М» — коэффициент не изменился.
    /// </summary>
    private (int ObjectId, string Name, double Value)? NewPieceFactor(double mass, double weightMass, bool planned)
    {
        if (planned || BeforeRows.Any(r => !IsPieceRow(r) && !IsWeightRow(r)))
        {
            return null;
        }

        var pieces = BeforeRows.Where(IsPieceRow).ToList();
        if (pieces.Count == 0
            || pieces.Select(r => r.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != 1)
        {
            return null;
        }

        var count = pieces.Sum(r => r.TakenQty ?? 0);
        if (count <= 0)
        {
            return null;
        }

        if (FactorsOf(pieces[0]).ToMass is { } known
            && Math.Abs(Math.Round(mass, 4, MidpointRounding.AwayFromZero)
                        - Math.Round(weightMass + count * known, 4, MidpointRounding.AwayFromZero)) < 1e-9)
        {
            return null;
        }

        return (pieces[0].ObjectId, pieces[0].Name.Trim(), (mass - weightMass) / count);
    }

    /// <summary>Значок «Тип» строки «Стало» (см. Build).</summary>
    private FieldEntry? _typeField;

    /// <summary>
    /// ЗНАЧОК ТИПА СЛЕДУЕТ ЗА ЗАПОЛНЕННЫМ ЧИСЛОМ: масса без количества — весовой (1), иначе
    /// штучный (0). Заполнены оба — покажем штучный, а запись попросит оставить одно.
    /// </summary>
    private void RefreshType()
    {
        if (_typeField is null)
        {
            return;
        }

        var hasQty = ObjectNumericRule.IsSet(_qtyField?.Value);
        var hasMass = ObjectNumericRule.IsSet(_massField?.Value);
        _typeField.IconValue = hasMass && !hasQty ? 1 : 0;
    }

    /// <summary>Пересчитать Масса/Сумма ярлыка «Стало» по взятым частям из ярлыка «Было».</summary>
    private void RecalcStalo()
    {
        var totalMass = BeforeRows.Sum(r => r.TakenMass ?? 0d);
        var totalSum = BeforeRows.Aggregate(0m, (acc, r) => acc + (r.TakenSum ?? 0m));

        // РАБОЧЕЕ ВРЕМЯ РЕЗУЛЬТАТА — сумма долей, уходящих со взятыми частями (правило «д»).
        // Ровно то же складывает и запись в базу, только уже по созданным объектам.
        if (_workField is not null)
        {
            var totalWork = 0d;
            foreach (var r in BeforeRows)
            {
                totalWork += r.TakenWork ?? 0d;
            }

            // ПЛЮС ВРЕМЯ, ВЛОЖЕННОЕ В ЭТОЙ ОПЕРАЦИИ (строка «Работа выполнена»): база прибавит его
            // к тому же итогу, и окно обязано показывать то, что будет записано.
            totalWork += Labour.Current;

            _workField.Value = AL.Data.WorkTimeRule.EditText(AL.Data.WorkTimeRule.Round(totalWork));
        }

        // «Массу» пересчитываем, пока её не правил пользователь. Известен «К→М» всех штучных —
        // масса по коэффициентам (и у «Собрать», и у «Сплавить», решение пользователя, 13.09.2026).
        // Иначе у «Сплавить» — сумма масс ВЗЯТЫХ весовых частей (для «все штучные» она 0 → поле
        // пусто, массу задаст пользователь), у «Собрать» поле пусто.
        if (_massField is not null && !_massEdited)
        {
            _massUpdating = true;
            try
            {
                _massField.Value = MassByFactors() is { } byFactors
                    ? NumberText(byFactors)
                    : _mix && totalMass > 0d ? NumberText(totalMass) : string.Empty;
            }
            finally
            {
                _massUpdating = false;
            }
        }

        // «Количество» — так же: известен «М→К» всех весовых — количество по коэффициентам; иначе
        // прежнее умолчание (1, у «Сплавить» из одних весовых — пусто).
        if (_qtyField is not null && !_qtyEdited)
        {
            _qtyUpdating = true;
            try
            {
                _qtyField.Value = QtyByFactors() is { } byFactors
                    ? byFactors.ToString(CultureInfo.CurrentCulture)
                    : !_mix || !_mergeAllWeight ? "1" : string.Empty;
            }
            finally
            {
                _qtyUpdating = false;
            }
        }

        // Сумму, заданную пользователем, пересчёт не трогает (актуально для «Сплавить»).
        if (_sumField is not null && !_sumEdited)
        {
            _sumUpdating = true;
            try
            {
                _sumField.Value = MoneyText(totalSum);
            }
            finally
            {
                _sumUpdating = false;
            }
        }
    }

    public bool TryCommit()
    {
        // С ЧИСТОГО ЛИСТА: старые пометки «неверно» снимаем, иначе курсор вернётся на них
        // (см. InvalidMarks).
        InvalidMarks.Clear(AllFields());
        InvalidMarks.ClearRows(BeforeRows);

        string Get(string n) => AllFields()
            .FirstOrDefault(f => string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase))?.Value ?? string.Empty;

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
            // Ярлык здесь переключать не нужно: нижняя таблица в этом окне стои́т ПОД
            // ярлыками и видна всегда — помеченную ячейку пользователь увидит сразу.
            _dialog.ShowMessage(workError ?? "Ошибочное значение рабочего времени.");
            return false;
        }

        if (regDate > now)
        {
            return Fail("Момент регистрации не может быть позже текущего момента.", FieldNamed(FRegTime));
        }

        // Общее правило: операция с объектом всегда позже его поступления.
        if (!OperationTimeRule.Validate(opTime, _latestArrival, DateFormat, _dialog, _sourcePlanned, regDate,
                AllFields().FirstOrDefault(f => string.Equals(f.Name, FOpTime, StringComparison.OrdinalIgnoreCase))))
        {
            return false;
        }

        // Время операции может быть больше текущего — тогда получится плановый объект. Но только
        // над плановыми объектами: над фактическими плановая операция запрещена (см. правило).
        if (!OperationTimeRule.ValidateNotPlannedOverFact(opTime, regDate, _anySourceFact, _dialog,
                AllFields().FirstOrDefault(f => string.Equals(f.Name, FOpTime, StringComparison.OrdinalIgnoreCase))))
        {
            return false;
        }

        if (_nameField is not null) _nameField.Invalid = false;

        var newName = Get(FName).Trim();
        if (newName.Length == 0)
        {
            if (_nameField is not null) _nameField.Invalid = true;
            _dialog.ShowMessage("Укажите название нового объекта.");
            return false;
        }

        // «Сплавить»: название нового объекта не может совпадать с названием простого
        // (несложного, «Сложный» = false) смешиваемого объекта.
        if (_mix)
        {
            var clash = _sourceInfos.FirstOrDefault(o =>
                !o.Complex && string.Equals((o.Name ?? string.Empty).Trim(), newName, StringComparison.OrdinalIgnoreCase));
            if (clash is not null)
            {
                if (_nameField is not null) _nameField.Invalid = true;
                _dialog.ShowMessage(
                    $"Название «{newName}» совпадает с названием объекта, участвующего "
                        + $"в смешивании. Укажите другое название.");
                return false;
            }
        }

        var expensePhaseValues = AllFields()
            .Where(f => f.FieldGroup == "phaseExpense" && f.SourceFieldId is int && !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value.Trim()))
            .ToList();

        var incomePhaseValues = AllFields()
            .Where(f => f.FieldGroup == "phaseIncome" && f.SourceFieldId is int && !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value.Trim()))
            .ToList();

        var operationValues = AllFields()
            .Where(f => f.FieldGroup == "operation" && f.SourceFieldId is int && !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value.Trim()))
            .ToList();

        var comment = Get(FComment).Trim();

        // Свойства нового объекта справочника — из строк-свойств «Стало» (общий приём).
        // Новое название → запись заводится с этими свойствами; существующее → репозиторий
        // берёт готовую запись и словарь игнорирует.
        var newCatalogValues = _catalog.CollectValues(_catalogProps);

        // Проверка всех значений ярлыка «Было» (в т.ч. недопустимые свойства).
        if (!ValidateBeforeInputs())
        {
            return false;
        }

        // Из ярлыка «Было» — что берётся от каждого объекта (целиком или часть).
        var parts = new List<MergePartInput>();
        foreach (var row in BeforeRows)
        {
            if (!row.IsWhole && !row.HasAnyPositive)
            {
                ShowBefore(row);
                return Fail(
                    $"Укажите, какую часть объекта «{row.Name}» взять (хотя бы один "
                        + $"показатель должен быть больше нуля).", NumberField(row));
            }

            parts.Add(new MergePartInput(row.ObjectId, row.IsWhole, row.TakenQty, row.TakenMass, row.TakenSum));
        }

        if (parts.Count < MinSources)
        {
            _dialog.ShowMessage(_mix
                ? "Для сплавления нужно не менее двух объектов."
                : "Для сборки нужно не менее двух объектов.");
            return false;
        }

        // Сумма нового объекта: правил пользователь — пишем его значение; не правил —
        // репозиторий посчитает её сам по взятым частям (как раньше).
        decimal? newSum = null;
        if (_sumEdited)
        {
            var sumText = Get("Номинал").Trim();
            if (sumText.Length == 0)
            {
                newSum = 0m;
            }
            else if (decimal.TryParse(sumText.Replace(',', '.'), NumberStyles.Any,
                         CultureInfo.InvariantCulture, out var parsedSum) && parsedSum >= 0m)
            {
                newSum = decimal.Round(parsedSum, 2, MidpointRounding.AwayFromZero);
            }
            else
            {
                ActiveTab = 1; // «Номинал» результата — на ярлыке «Стало»
                return Fail("Ошибочное значение поля «Номинал». Ожидается неотрицательное число.", _sumField);
            }
        }

        // ЧИСЛОВОЕ ПОЛЕ РЕЗУЛЬТАТА — РОВНО ОДНО (правило Системы), А КАКОЕ — РЕШАЕТ ПОЛЬЗОВАТЕЛЬ
        // (решение пользователя): «Количество» — штучный результат, «Масса» — весовой. Так и у
        // «Собрать», и у «Сплавить»; прежние запреты (собранное — только штучное, сплав — только
        // весовой) сняты. То же правило у сплавления единиц и расплавления
        // (см. RemeltOperationViewModel).
        var qtyText = Get("Количество").Trim();
        var massText = Get("Масса").Trim();

        // ТЕКСТ В ЧИСЛОВОМ ПОЛЕ — НЕДОПУСТИМЫЙ ФОРМАТ (тест пользователя № 16, 14.09.2026). Прежде
        // «ошибка» считалась «поле не задано»: при заполненном втором поле операция молча
        // записывалась, а текст пропадал. Проверка — до счёта «сколько полей заполнено».
        if (ObjectNumericRule.FirstBad(_qtyField, _massField) is { } badField)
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
                hasQty ? _massField : _qtyField);
        }

        int? newQty;
        double? newMass;
        (int ObjectId, string Name, double Value)? pieceFactor = null;
        if (hasQty)
        {
            if (!int.TryParse(qtyText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var q) || q < 1)
            {
                ActiveTab = 1;
                return Fail("«Количество» результата – целое число не меньше 1.", _qtyField);
            }

            newQty = q;
            newMass = 0d;
        }
        else
        {
            if (!double.TryParse(massText.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture,
                    out var m) || Math.Round(m, 4, MidpointRounding.AwayFromZero) <= 0d)
            {
                ActiveTab = 1;
                return Fail("«Масса» результата должна быть положительным числом.", _massField);
            }

            // Если в сплав или сборку вошли ШТУЧНЫЕ объекты, они добавляют массу — итог обязан
            // превышать массу весовых исходных, оставить его равным весовым нельзя. Вес штуки
            // репозиторий запишет в «К→М» её названия.
            var weightMass = BeforeRows.Sum(r => r.TakenMass ?? 0d);
            if (_mergeHasPiece && m <= weightMass + 1e-9)
            {
                ActiveTab = 1;
                // Формат сообщения — решение пользователя, 13.09.2026: величина и строки «Было»,
                // где стоят весовые объекты.
                var weightRows = BeforeRows
                    .Select((r, i) => (Row: r, No: i + 1))
                    .Where(x => IsWeightRow(x.Row))
                    .Select(x => x.No.ToString(CultureInfo.CurrentCulture));
                return Fail("Масса на выходе должна превышать массу исходных весовых объектов: "
                    + $"величина {weightMass.ToString("0.####", CultureInfo.CurrentCulture)}, "
                    + $"строка {string.Join(", ", weightRows)}.", _massField);
            }

            pieceFactor = NewPieceFactor(m, weightMass, planned: opTime > regDate || _sourcePlanned);
            newQty = 0;
            newMass = m;
        }

        // Валюта — только номинал. Результат «Собрать»/«Сплавить» всегда штучный или весовой
        // (см. выше: newQty либо newMass), денежным не бывает, — значит имя валюты ему не
        // подходит: иначе после авто-соединения валюта стала бы штучной/весовой.
        var curErr = ObjectNumericRule.ValidateCurrencyName(
            _repo.GetCurrencyObjectNames(), newName, isMoney: false);
        if (curErr is not null)
        {
            if (_nameField is not null) _nameField.Invalid = true;
            _dialog.ShowMessage(curErr);
            return false;
        }

        // НОВЫЙ КОЭФФИЦИЕНТ — БЕЗ ВОПРОСА (решение пользователя, 19.09.2026; прежде спрашивали):
        // пишется, если включено «Высчитывать коэффициенты перевода автоматически». Только после
        // удачной записи операции.
        var writeFactor = pieceFactor is not null && UserSettings.Current.AutoFactors;

        try
        {
            // Новое название → завести объект в справочнике со свойствами (проверенным
            // путём «Добавить»). Существующее — не трогаем. Дальше репозиторий найдёт
            // запись по имени в общем порядке. ЗАВЕДЁННОЕ ЗДЕСЬ имя передаём операции: в
            // справочнике оно уже есть, но для ЦЕНЫ это название новое (правила «в» и «г»).
            var createdNames = _catalog.EnsureRecord(newName, _catalogProps) is string made
                ? new[] { made }
                : null;

            var blockId = _repo.MergeObjectParts(parts, regDate, opTime, newName, newCatalogValues,
                comment.Length == 0 ? null : comment, expensePhaseValues, incomePhaseValues, operationValues,
                _mix, newSum, newQty, newMass, createdNames, addedWork);

            if (writeFactor)
            {
                // Строка архива — со ссылкой на блок операции: коэффициент определила она.
                _repo.SetObjectFactor(pieceFactor!.Value.ObjectId, toMass: true, pieceFactor.Value.Value, blockId);
            }

            return true;
        }
        catch (AL.Data.AutoMergeStructureException ex)
        {
            // ТЁЗКА С ДРУГИМ УСТРОЙСТВОМ ИЛИ ДРУГИМ ЧИСЛОВЫМ ПОЛЕМ. Отказ всегда про НАЗВАНИЕ
            // результата — его и правит пользователь, — поэтому курсор ставим туда (общее
            // правило Системы: сообщение об ошибке возвращает к ошибочному значению).
            return Fail(ex.Message, _nameField);
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось соединить объекты.\n{ex.Message}");
            return false;
        }
    }

    /// <summary>Денежное представление: пусто при нуле, иначе два знака после запятой.</summary>
    private static string MoneyText(decimal v)
        => v == 0 ? string.Empty : v.ToString("0.00", CultureInfo.CurrentCulture);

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
