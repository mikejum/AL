using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// «Операции → Разобрать», третье окно: ярлыки «Было» и «Стало».
/// «Было» — исходный (разбираемый) объект целиком, только просмотр.
/// «Стало» — два и более объекта: исходный (уменьшенный) и каждая изымаемая часть.
/// У всех строк «Стало» правятся **название и сумма** (количество и масса — нет:
/// они уходят/остаются такими, какими были). По умолчанию: у части — сумма, по
/// которой она вошла в объект; у исходного — текущая сумма минус суммы изъятых частей.
///
/// Разметка общая с «Изменить» (<c>ModifyOperationView</c>).
/// </summary>
public sealed partial class DisassembleOperationViewModel : ObservableObject, IBeforeAfterOperation, IWorkTimeAware
{
    private readonly OperationInputFeedback _inputFeedback = new();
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
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;

    /// <summary>Разбираемый составной объект целиком (для «Было» и чисел «исходного»).</summary>
    private readonly ObjectHistoryItem _source;

    /// <summary>Изымаемые части с их путями — в том же порядке, что строки частей.</summary>
    private readonly List<(ComplectRow Row, IReadOnlyList<int> Path)> _parts;

    /// <summary>Свойства объекта справочника в «Стало»/«Было» — общий приём.</summary>
    private readonly ObjectCatalogFields _catalog;

    /// <summary>Ключ запоминания режима просмотра между сеансами.</summary>
    private const string ViewModeKey = "op:disassemble:rows";

    private bool _adjusting;

    /// <summary>Останется ли после изъятия объект-остаток (строка 0 в «Стало»). Если изъяли
    /// всё — остатка нет, и пустую строку не показываем и не записываем.</summary>
    private bool _hasRemainder = true;

    /// <summary>
    /// ВЕЛИЧИНЫ ПО ВСЕМ ИЗМЕРИТЕЛЯМ (этап 3 «новых измерителей», 27.09.2026). Дерево вложенности
    /// (<see cref="ObjectHistoryItem"/>) с этапа 6 несёт все шесть, а окно ещё и дочитывает объекты из базы
    /// по ключам (<c>GetObjectsInfo</c> отдаёт и выбывшие). Узел дерева может быть ДОЛЕЙ кучи (см.
    /// <c>Scaled</c> в обходе): тогда прочитанное умножается на ту же долю – по первому измерителю,
    /// у которого узел и объект расходятся.
    /// </summary>
    private Amounts _sourceAmounts;

    /// <summary>Величины изымаемых частей — в порядке <see cref="_parts"/>.</summary>
    private readonly List<Amounts> _partAmounts = new();

    /// <summary>Прочитанные величины объектов по ключу (см. <see cref="AmountsOf"/>).</summary>
    private Dictionary<int, MergeObjectInfo> _infos = new();

    /// <summary>Величины узла дерева по всем измерителям — в доле, которую узел показывает.</summary>
    private Amounts AmountsOf(ObjectHistoryItem item)
    {
        if (!_infos.TryGetValue(item.ObjectId, out var info))
        {
            // Строки в базе не нашлось – величины узла.
            return item.Amounts;
        }

        // ДОЛЯ – ПО ЛЮБОМУ ИЗМЕРИТЕЛЮ (этап 6 «новых измерителей», 02.10.2026): прежде только по
        // количеству либо массе, и доля объёмной части кучи терялась. Первый измеритель, у которого
        // величина узла отличается от величины объекта, и даёт долю.
        var full = info.Amounts;
        var own = item.Amounts;
        var share = 1d;
        foreach (var m in Measures.All)
        {
            if (own[m] is decimal v && full[m] is decimal f && Math.Abs(f) > 0.000000001m
                && Math.Abs(v - f) > 0.000000001m)
            {
                share = (double)(v / f);
                break;
            }
        }

        var a = share == 1d ? full : full.Scale((decimal)share);
        // Количество — как в дереве (оно там уже в доле и целое).
        return a.With(Measures.Qty, item.Quantity);
    }

    /// <summary>Показ величины по измерителю: количество целым, номинал с копейками, прочие — четыре знака.</summary>
    private static string Fmt(Measure m, decimal? v)
        => m.IsPiece
            ? FmtInt(v is null ? null : decimal.ToInt32(Math.Round(v.Value, 0, MidpointRounding.AwayFromZero)))
            : m.IsMoney
                ? FmtMoney(v)
                : FmtDouble(v is null ? null : (double)v.Value);

    /// <summary>Показатели не ниже нуля: разность «было минус изъято» легко уходит в минус (как в Rebuild).</summary>
    private static Amounts FloorZero(Amounts a)
    {
        foreach (var m in Measures.All)
        {
            if (a[m] is decimal v && v < 0m)
            {
                a = a.With(m, 0m);
            }
        }

        return a;
    }

    public DisassembleOperationViewModel(IReferenceRepository repo, IDialogService dialog, IShellHost shell,
        ObjectHistoryItem source, IReadOnlyList<(ComplectRow Row, IReadOnlyList<int> Path)> parts)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
        _source = source;
        _parts = parts.ToList();
        _catalog = new ObjectCatalogFields(repo, dialog);

        // Режим просмотра (таблица/форма) — как пользователь оставил в прошлый раз.
        _rowsIsFormMode = UserSettings.Current.GetFormMode(ViewModeKey, fallback: false);
    }

    public IShellHost Shell => _shell;

    /// <summary>
    /// ПОЛЕ «РАБОТА ВЫПОЛНЕНА» (последняя строка нижней таблицы): время, потраченное на саму
    /// разборку. Вписанное время достаётся ИЗЪЯТЫМ ЧАСТЯМ (решение пользователя: работали
    /// над тем, что вынимали), а не пересобранному остатку.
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

        // «СТАЛО» ЗДЕСЬ «Рв» НЕ ПОКАЗЫВАЕТ ВОВСЕ (строки собираются без него, см. MakeAfter):
        // труд изъятых частей считает сама операция, и окну эти доли не приходят. Ставить
        // строку по клавише значило бы показать пустую клетку там, где её не бывает.

        Labour.SetVisible(show);
    }


    public string CommitText => CorrectionOperationId.HasValue ? "Исправить" : "Выполнить";

    /// <summary>Пользовательские столбцы справочника объектов — для столбцов свойств в таблицах.</summary>
    public IReadOnlyList<string> CatalogPropertyColumns => _catalog.PropertyColumns();

    public string HeaderText => CorrectionOperationId.HasValue ? "2. Исправить" : "3. Разобрать объект";

    /// <summary>3-е окно «Разобрать/Вынуть» — своя глава (не «Изменить»).</summary>
    public string HelpTopic => "Разобрать/Вынуть";

    /// <summary>Открытый ярлык: 0 — «Было», 1 — «Стало». Открывается на «Стало» — там правят.</summary>
    [ObservableProperty]
    private int _activeTab = 1;

    public ObservableCollection<SplitPartRowViewModel> BeforeRows { get; } = new();

    public ObservableCollection<SplitPartRowViewModel> AfterRows { get; } = new();

    /// <summary>Показываемые измерители окна: О, Д, П – по правилу показа (см. ShownMeasures); строки обеих сторон подключены.</summary>
    public ShownMeasures Shown => _shown ??= new ShownMeasures().Track(BeforeRows).Track(AfterRows);

    private ShownMeasures? _shown;

    /// <summary>
    /// Свойства операции и фаз — общей таблицей под ярлыками.
    ///
    /// НАБЛЮДАЕМЫЙ СПИСОК, А НЕ ОБЫЧНЫЙ: строка «Работа выполнена» появляется и исчезает,
    /// пока окно открыто (галочка показа рабочего времени, Shift+Ctrl+W). С обычным списком
    /// таблица о добавлении не узнавала.
    /// </summary>
    public ObservableCollection<FieldEntry> Fields { get; } = new();

    // ==================== Режим просмотра и текущая строка ====================

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowsIsTableMode))]
    [NotifyPropertyChangedFor(nameof(AfterShowsTable))]
    [NotifyPropertyChangedFor(nameof(AfterShowsForm))]
    [NotifyPropertyChangedFor(nameof(HighlightObjectCount))]
    private bool _rowsIsFormMode;

    public bool RowsIsTableMode => !RowsIsFormMode;

    /// <summary>
    /// Подсвечивать (мигать) счётчик навигации: в режиме «Форма» при нескольких строках «Стало»
    /// (остаток + части). Общая разметка с «Изменить» ждёт это свойство (ObjectCountBlink).
    /// </summary>
    public bool HighlightObjectCount => RowsIsFormMode && AfterRows.Count > 1;

    // ==================== Сторона «Было»: ОДИН объект ====================

    /// <summary>
    /// «БЫЛО» ЗДЕСЬ — ВСЕГДА ОДИН ОБЪЕКТ (разбираемый), поэтому показывается только ФОРМА:
    /// таблица из одной строки ничего не добавляет, а стандарт Системы прост — объект один,
    /// значит форма.
    ///
    /// И ГЛАВНОЕ — БЕЗ НАВИГАЦИИ. Панель навигации в разметке общая на оба ярлыка, а счётчик
    /// и переходы у неё считают по стороне «СТАНЕТ» (там строк несколько: остаток и изъятые
    /// части). На ярлыке «Было» это выглядело как «1 / 2» с листанием — и пользователь видел
    /// ОДИН И ТОТ ЖЕ объект дважды, принимая его за два одинаковых. Убираем панель с этого
    /// ярлыка вовсе: листать там нечего.
    /// </summary>
    public bool BeforeShowsTable => false;

    public bool BeforeShowsForm => true;

    public bool BeforeHasNav => false;

    /// <summary>«Станет» — остаток и изъятые части: строк несколько, оба режима уместны.</summary>
    public bool AfterShowsTable => RowsIsTableMode;

    public bool AfterShowsForm => RowsIsFormMode;

    public bool AfterHasNav => true;

    /// <summary>Запомнить выбранный режим просмотра — восстановится при следующем открытии.</summary>
    partial void OnRowsIsFormModeChanged(bool value)
    {
        UserSettings.Current.SetFormMode(ViewModeKey, value);
        UserSettings.Current.Save();
    }

    /// <summary>
    /// Строк в «Было» и «Стало» поровну и они соответствуют друг другу, поэтому
    /// текущая строка общая на оба ярлыка — как в «Изменить».
    /// </summary>
    [ObservableProperty]
    private SplitPartRowViewModel? _beforeCurrent;

    [ObservableProperty]
    private SplitPartRowViewModel? _afterCurrent;

    private int _currentIndex;

    public string RowPosition => AfterRows.Count == 0 ? "0 / 0" : $"{_currentIndex + 1} / {AfterRows.Count}";

    /// <summary>
    /// ПРИТУХАНИЕ КНОПОК НАВИГАЦИИ: на первой записи недоступны «первая»/«предыдущая», на
    /// последней — «следующая»/«последняя». Правило Системы общее для всех окон (образец —
    /// ReportViewModelBase): кнопка, которой сейчас нечего делать, притухает, а не отвечает
    /// молчанием на нажатие.
    /// </summary>
    private bool CanGoBackRow() => AfterRows.Count > 0 && _currentIndex > 0;

    private bool CanGoForwardRow() => AfterRows.Count > 0 && _currentIndex < AfterRows.Count - 1;

    /// <summary>Пересчитать доступность кнопок навигации (после перехода и смены набора).</summary>
    private void NotifyNavRow()
    {
        FirstRowCommand.NotifyCanExecuteChanged();
        PrevRowCommand.NotifyCanExecuteChanged();
        NextRowCommand.NotifyCanExecuteChanged();
        LastRowCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanGoBackRow))]
    private void FirstRow() => MoveCurrent(0);

    [RelayCommand(CanExecute = nameof(CanGoBackRow))]
    private void PrevRow() => MoveCurrent(_currentIndex - 1);

    [RelayCommand(CanExecute = nameof(CanGoForwardRow))]
    private void NextRow() => MoveCurrent(_currentIndex + 1);

    [RelayCommand(CanExecute = nameof(CanGoForwardRow))]
    private void LastRow() => MoveCurrent(AfterRows.Count - 1);

    private void MoveCurrent(int index)
    {
        if (AfterRows.Count == 0)
        {
            return;
        }

        _currentIndex = Math.Clamp(index, 0, AfterRows.Count - 1);
        AfterCurrent = AfterRows[_currentIndex];

        // «Было» — один исходный объект; при любом положении в «Стало» показываем его.
        BeforeCurrent = BeforeRows.Count > 0 ? BeforeRows[0] : null;
        OnPropertyChanged(nameof(RowPosition));
        OnPropertyChanged(nameof(HighlightObjectCount));
        NotifyNavRow();
    }

    // ==================== Загрузка ====================

    public bool Load()
    {
        if (_parts.Count == 0)
        {
            _dialog.ShowMessage("Не выбрано ни одной изымаемой части.");
            return false;
        }

        BeforeRows.Clear();
        AfterRows.Clear();

        // Величины исходного и частей — по всем измерителям (этап 3, 27.09.2026), из базы.
        var ids = _parts.Select(p => p.Row.Item.ObjectId).Append(_source.ObjectId).Distinct().ToList();
        try
        {
            _infos = _repo.GetObjectsInfo(ids).ToDictionary(i => i.Id);
        }
        catch (Exception ex)
        {
            // Не прочитали — окно покажет прежнюю тройку из дерева.
            AL.Services.DebugLog.Write($"величины частей разборки не прочитаны: {ex.Message}");
            _infos = new Dictionary<int, MergeObjectInfo>();
        }

        _sourceAmounts = AmountsOf(_source);
        _partAmounts.Clear();
        _partAmounts.AddRange(_parts.Select(p => AmountsOf(p.Row.Item)));
        Shown.Update(_partAmounts.Prepend(_sourceAmounts));   // О, Д, П – по правилу показа (MeasureDisplay)

        // Суммы, массы и прочие показатели изымаемых частей — по значениям на момент вхождения в объект.
        var withdrawn = _partAmounts.Aggregate(Amounts.Empty, (acc, a) => acc.Plus(a));

        // «Было»: исходный объект целиком, только просмотр.
        var before = new SplitPartRowViewModel(_source.Name, editable: false, Measures.All, withFlags: true,
            // «Рв» — СТРОКОЙ ФОРМЫ. На этой стороне показывается только форма (объект один),
            // и без этого рабочее время не показалось бы нигде: столбец таблицы сюда не попадает.
            withWork: AL.Services.UserSettings.Current.ShowWorkTime, currencyNames: CurrencyNames, repository: _repo, withPlanned: true);
        before.SetFlags(_source.Composite, _source.Complex);
        before.CounterpartyField.Value = ObjectCounterpartyField.Read(_repo, _source.ObjectId).Value;
        // «Пл» — разряд объекта: тот же расчёт, что во всех списках Системы.
        before.PlannedStatus = ComplectRow.PlannedCode(_source.Planned, _source.Obligation, _source.EditDate);
        // «Рз» — резервирование (решение пользователя, 12.09.2026).
        before.Reserved = _source.Reserved;
        // Рабочее время исходного объекта — для столбца «Рв» (только просмотр).
        before.ShowLabor(_repo.GetLabors(new[] { _source.ObjectId }).GetValueOrDefault(_source.ObjectId));   // Пв и Ов (16.10.2026)
        foreach (var m in Measures.All)
        {
            before.FieldOf(m).Value = Fmt(m, _sourceAmounts[m]);
        }
        // Свойства разбираемого объекта из справочника — только просмотр (общий приём).
        before.SetCatalogProps(_catalog.BuildReadOnlyFields(_source.Name, _source.ObjectId));
        BeforeRows.Add(before);

        // «Стало», строка 0 — исходный, уменьшенный на изъятое. Показывается НЕ ВСЕГДА:
        // если изъяли всё, от объекта ничего не остаётся, и пустой строки-остатка быть
        // не должно (как в «Разложить»). _hasRemainder держит это решение — по нему же
        // строится и запись в TryCommit.
        _hasRemainder = !NothingRemains();
        if (_hasRemainder)
        {
            // Масса остатка не может быть отрицательной: у составного объекта хранимая масса
            // может не совпадать с суммой масс изымаемых частей (как в «Разложить»), и разность
            // уходила в минус. Ниже нуля не опускаем — тогда FmtDouble(0) даёт пусто, и лишнего
            // (второго отрицательного) числового поля не показывается.
            // Остаток — исходное минус изъятое по всем измерителям (кроме количества), не ниже нуля.
            var srcRest = FloorZero(_sourceAmounts.Minus(withdrawn.With(Measures.Qty, null)))
                .With(Measures.Qty, _sourceAmounts[Measures.Qty]);
            // Если после изъятия остаётся ровно одна исходная часть, остаток — это она сама:
            // по умолчанию предлагаем её имя и признаки (пример: Третий = Первый + Второй;
            // изъяли Первый — остаётся Второй, а не Третий). Имя остаётся редактируемым.
            var remainder = SingleRemainder();

            // ЧИСЛА ОСТАТКА — ТОЖЕ ЕГО СОБСТВЕННЫЕ, а не исходного объекта. Прежде брались
            // название, «Сч» и «Вщ» остатка, а количество — у СОСТАВНОГО объекта, то есть
            // всегда единица: разобрав «А, 4 шт. + Б, 2 шт.» и изъяв А, окно предлагало
            // остаток «Б, 1 шт.» вместо «Б, 2 шт.». В базу при этом уходило верное число
            // (остаток пересчитывает сама операция) — врало только окно, и пользователю не по
            // чему было понять, что он получит.
            _remainderProposal = remainder?.Name ?? _source.Name;
            AfterRows.Add(MakeAfter(
                _remainderProposal,
                remainder is null ? srcRest : AmountsOf(remainder),
                remainder?.Composite ?? _source.Composite,
                remainder?.Complex ?? _source.Complex));
        }

        // Дальше — по одной строке на изымаемую часть.
        for (var pi = 0; pi < _parts.Count; pi++)
        {
            var part = _parts[pi];
            var item = part.Row.Item;
            var row = MakeAfter(item.Name, _partAmounts[pi], item.Composite, item.Complex);

            // КОЛИЧЕСТВО МНОЖЕСТВЕННОЙ ЧАСТИ ПРАВИТСЯ (решение пользователя, 20.09.2026, тест 70):
            // из кучи внутри объекта можно вынуть несколько штук, остальные останутся в нём.
            // Масса и номинал изымаемого идут в той же доле и показываются сразу — как и
            // пересчитанный остаток. Составная часть кучей не бывает в этом смысле: её числа
            // считает сборка, и резать её по количеству нельзя (общее правило Системы).
            if ((item.Quantity ?? 0) > 1 && !item.Composite)
            {
                row.QtyField.IsReadOnly = false;
                row.QtyField.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(FieldEntry.Value))
                    {
                        RecalcWithdrawn();
                    }
                };
            }

            AfterRows.Add(row);
        }

        _rowsIsFormMode = AfterRows.Count == 1 || UserSettings.Current.GetFormMode(ViewModeKey, fallback: false);
        BuildCharacteristics();
        MoveCurrent(0);
        return true;
    }

    /// <summary>
    /// «Остаток» — единственная исходная часть, уцелевшая после изъятия. Возвращает её,
    /// если изымаются ЦЕЛЫЕ непосредственные части (путь длиной 1) и остаётся ровно одна
    /// такая часть; иначе — null (остаток по-прежнему уменьшенный составной объект, чьё имя
    /// совпадает с разбираемым). Пример: Третий = Первый + Второй; изъяли Первый — здесь
    /// вернётся Второй.
    /// </summary>
    /// <summary>
    /// СОСТАВНЫЕ ЧАСТИ узла — без узлов-изменений. У объекта, прошедшего «Изменить», в дереве
    /// есть ребёнок «он же сам до правки» (<c>IsChange</c>): это не часть состава, а шаг назад
    /// по истории, и уровня он не образует. Индексы пути считаются по этому же правилу
    /// (см. <c>DisassemblePartsViewModel.FindPath</c>) — списки обязаны совпадать, иначе путь
    /// [i] и i-я часть окажутся про разное.
    /// </summary>
    private static IReadOnlyList<ObjectHistoryItem> RealParts(IReadOnlyList<ObjectHistoryItem>? children)
    {
        if (children is null || children.Count == 0)
        {
            return System.Array.Empty<ObjectHistoryItem>();
        }

        var real = new List<ObjectHistoryItem>(children.Count);
        foreach (var c in children)
        {
            if (c.IsChange)
            {
                // СКВОЗЬ узел-изменение, а не мимо него: за ним стоит тот же объект шагом
                // раньше, и СОСТАВ у него его собственный. Просто отбросить узел значило бы
                // объявить изменённый объект бессоставным — а он собран из тех же частей.
                // Ровно так же его проходит FindPath, и списки обязаны совпадать.
                real.AddRange(RealParts(c.Children));
                continue;
            }

            real.Add(c);
        }

        return real;
    }

    private ObjectHistoryItem? SingleRemainder()
    {
        var children = RealParts(_source.Children);
        if (children.Count < 2)
        {
            return null;
        }

        // Индексы непосредственных частей (путь длиной 1), которые изымаются.
        var removed = new HashSet<int>();
        foreach (var (_, path) in _parts)
        {
            if (path.Count != 1)
            {
                // Изымается вложенная часть — остаток всё ещё составной.
                return null;
            }

            removed.Add(path[0]);
        }

        // Остаётся ровно одна непосредственная часть?
        if (removed.Count != children.Count - 1)
        {
            return null;
        }

        for (var i = 0; i < children.Count; i++)
        {
            if (!removed.Contains(i))
            {
                return children[i];
            }
        }

        return null;
    }

    /// <summary>
    /// Останется ли что-нибудь на верхнем уровне после изъятия выбранных частей. Логика
    /// повторяет сборку в репозитории (<c>Rebuild</c>): узел «уцелевает», если он не изъят
    /// целиком и либо не тронут вовсе, либо уцелел хотя бы один его потомок. Если корень
    /// не уцелел — изъяли всё, объекта-остатка не будет (top.ResultId == 0).
    /// </summary>
    private bool NothingRemains()
    {
        var children = RealParts(_source.Children);
        if (children.Count == 0)
        {
            // Разбирать нечего — считаем, что остатка нет.
            return true;
        }

        // «Уцелел» ли узел по пути path с данным составом.
        bool Survives(IReadOnlyList<ObjectHistoryItem> nodeChildren, List<int> path)
        {
            // Узел изъят целиком (путь совпал ровно) — не уцелел.
            if (_parts.Any(p => PathEquals(p.Path, path)))
            {
                return false;
            }

            // Нет вложенных целей — узел не тронут, уцелел.
            var hasDeep = _parts.Any(p => p.Path.Count > path.Count && StartsWith(p.Path, path));
            if (!hasDeep)
            {
                return true;
            }

            // Есть вложенные цели — уцелел, если уцелел хотя бы один потомок.
            for (var i = 0; i < nodeChildren.Count; i++)
            {
                var childPath = new List<int>(path) { i };
                var grand = RealParts(nodeChildren[i].Children);
                if (Survives(grand, childPath))
                {
                    return true;
                }
            }

            return false;
        }

        // Корень уцелевает, если уцелел хотя бы один его непосредственный потомок.
        for (var i = 0; i < children.Count; i++)
        {
            var grand = RealParts(children[i].Children);
            if (Survives(grand, new List<int> { i }))
            {
                return false;
            }
        }

        return true;
    }

    private static bool PathEquals(IReadOnlyList<int> a, IReadOnlyList<int> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (var i = 0; i < a.Count; i++)
        {
            if (a[i] != b[i])
            {
                return false;
            }
        }

        return true;
    }

    private static bool StartsWith(IReadOnlyList<int> path, IReadOnlyList<int> prefix)
    {
        if (path.Count < prefix.Count)
        {
            return false;
        }

        for (var i = 0; i < prefix.Count; i++)
        {
            if (path[i] != prefix[i])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Строка «Стало»: правятся только название и сумма. Величины — по всем измерителям.</summary>
    private SplitPartRowViewModel MakeAfter(string name, Amounts a, bool composite, bool complex)
    {
        var row = new SplitPartRowViewModel(name, editable: true, Measures.All, withFlags: true,
            nameSuggestions: _repo.GetObjectCatalogNames(),
            // «Рв» СТРОКОЙ ФОРМЫ ЗДЕСЬ НЕ ЗАВОДИМ. Труд изымаемой части никто не считает: ни
            // окно, ни строка — величина осталась бы пустой навсегда, а пустое число читается
            // как НОЛЬ. Пустой столбец «Рв» в таблице этой стороны — та же беда, и правится
            // она расчётом доли труда, а не заведением ещё одной пустой строки.
            currencyNames: CurrencyNames, repository: _repo, withPlanned: true);
        row.SetFlags(composite, complex);

        // СЛУЖЕБНЫЕ ПОЛЯ «СТАНЕТ» (ошибка, найденная пользователем 14.09.2026): общая разметка с
        // «Изменить» показывает Фт/Сч/Вщ через набор свойств названия, а у «Разобрать» его не
        // было — ячейки стояли пустыми выпадающими словарями. Здесь свойства не выбираются: у
        // остатка и изъятых частей они известны (формат — по числу, Сч/Вщ — у самого объекта),
        // поэтому набор только показывает их и заперт.
        var traits = new ObjectTraitFields();
        traits.SetEtalon(new ObjectTraitValues(
            // Порядок — как у «Изменить»: у составного рядом с количеством лежит масса частей.
            // Сохраняющий показатель (масса, объём, длина, площадь) — его формат; иначе штучный,
            // иначе денежный.
            Measures.Conserved.FirstOrDefault(m => a.Value(m) > 0.000000001m) is { } conserved
                ? conserved.Format
                : (a.Qty ?? 0) > 0 ? 1 : a.Value(Measures.Sum) > 0m ? 3 : ObjectTraits.Unknown,
            composite ? 2 : 1,
            complex ? 2 : 1));
        traits.Editable = false;
        row.AttachTraits(traits);

        // «Пл» — разряд объекта: тот же расчёт, что во всех списках Системы.
        row.PlannedStatus = ComplectRow.PlannedCode(_source.Planned, _source.Obligation, _source.EditDate);
        // «Рз» — резервирование (решение пользователя, 12.09.2026).
        row.Reserved = _source.Reserved;

        row.NameField.IsReadOnly = false;
        // Числа — только для чтения (количество множественной части открывает Load). Номинал тоже:
        // неденежный объект (а разбираются только неденежные) нельзя превратить в денежный,
        // задав ему номинал вручную.
        foreach (var m in Measures.All)
        {
            row.FieldOf(m).IsReadOnly = true;
            row.FieldOf(m).Value = Fmt(m, a[m]);
        }

        _inputFeedback.Reset(row.SumField);
        row.LastSum = row.SumField.Value;
        row.SumField.PropertyChanged += (_, e) => OnSumChanged(row, e);

        // Свойства порождаемого объекта: у нового имени редактируемы (уйдут в справочник при
        // записи), у совпавшего с существующим — read-only из справочника. Пересчёт по ходу
        // набора (поле «Название» в общем вью — с триггером PropertyChanged), синхронно.
        row.SetCatalogProps(_catalog.BuildFields(name));
        row.NameField.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.Value))
            {
                _catalog.AdjustCore(row.NameField.Value, row.CatalogProps);
            }
        };
        return row;
    }

    private void BuildCharacteristics()
    {
        Fields.Clear();

        // Порядок общий для всех операций: сначала даты, затем комментарий и прочие
        // свойства операции, и только потом свойства фаз.
        var now = AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture);
        Fields.Add(RegistrationClock.Track(new FieldEntry { Name = FRegTime, Value = now , IsReadOnly = true }));
        Fields.Add(new FieldEntry
        {
            Name = FOpTime, IsDate = true, AllowsFutureMoment = () => _source.Planned,
            Value = OperationTimeRule.DefaultText(AppClock.Now, _source.EditDate, DateFormat, _source.Planned)
        });
        Fields.Add(new FieldEntry { Name = FComment, IsHidden = _repo.IsFieldHidden("Поля операции", "Комментарий"), Value = OperationDefaults.For(5, FComment) });

        // УМОЛЧАНИЯ СВОЙСТВ — ИЗ СТРОК «Разобрать» (тест пользователя № 28, 14.09.2026): прежде
        // умолчание подставлялось только комментарию, а свойства операции и фаз приходили пустыми.
        foreach (var of in _repo.GetOperationFields())
        {
            Fields.Add(new FieldEntry
            {
                Name = of.Name, Value = OperationDefaults.For(5, of.Name), SourceFieldId = of.Id, FieldGroup = "operation", Suggestions = _repo.GetFieldSuggestions(of.Name, null)
            });
        }

        foreach (var pf in _repo.GetPhaseFields(isExpense: true))
        {
            Fields.Add(new FieldEntry
            {
                Name = AL.Data.PhaseFieldRule.Named(pf.Name, true), Value = OperationDefaults.For(5, pf.Name), SourceFieldId = pf.Id, FieldGroup = "phaseExpense", Suggestions = _repo.GetFieldSuggestions(pf.Name, true)
            });
        }

        foreach (var pf in _repo.GetPhaseFields(isExpense: false))
        {
            Fields.Add(new FieldEntry
            {
                Name = AL.Data.PhaseFieldRule.Named(pf.Name, false), Value = OperationDefaults.For(5, pf.Name), SourceFieldId = pf.Id, FieldGroup = "phaseIncome", Suggestions = _repo.GetFieldSuggestions(pf.Name, false)
            });
        }

        // «РАБОТА ВЫПОЛНЕНА» — ПОСЛЕДНЕЙ СТРОКОЙ, за свойствами фаз: это число самой операции,
        // а не характеристика (ни группы, ни номера справочного поля у него нет, поэтому
        // в сбор значений фаз и операции оно не попадёт).
        Labour.AddTo(Fields, 5, _repo);
    }

    // ==================== Правка суммы ====================

    /// <summary>
    /// Сумма правится по тем же правилам, что во всех операциях: неотрицательное число,
    /// не более двух знаков после запятой. Ошибочный ввод откатывается к прежнему
    /// значению с сообщением.
    /// </summary>
    private void OnSumChanged(SplitPartRowViewModel row, PropertyChangedEventArgs e)
    {
        if (_adjusting || e.PropertyName != nameof(FieldEntry.Value))
        {
            return;
        }

        var text = row.SumField.Value?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            _inputFeedback.Reset(row.SumField);
            row.LastSum = string.Empty;
            return;
        }

        var normalized = text.Replace(',', '.');
        if (!double.TryParse(normalized, NumberStyles.Any, CultureInfo.InvariantCulture, out var value))
        {
            ReportInvalidSum(row, NumericField.InvalidFormatMessage);
            return;
        }

        if (value < 0)
        {
            ReportInvalidSum(row, NumericField.PositiveMessage);
            return;
        }

        var dot = normalized.IndexOf('.');
        if (dot >= 0 && normalized.Length - dot - 1 > 2)
        {
            ReportInvalidSum(row, NumericField.TwoDecimalsMessage);
            return;
        }

        _inputFeedback.Reset(row.SumField);
        row.LastSum = row.SumField.Value ?? string.Empty;
    }

    private void ReportInvalidSum(SplitPartRowViewModel row, string message)
    {
        _inputFeedback.RejectLater(_dialog, row.SumField, message);
    }

    // ==================== ОШИБКА → КУРСОР НА ОШИБОЧНОЕ ЗНАЧЕНИЕ ====================
    //
    // ОБЩЕЕ ПРАВИЛО (решение пользователя): после сообщения курсор стоит на неладном значении
    // (см. FieldFocus). Поля, помеченные FieldEntry.Invalid, курсор находит сам
    // (EditFlow.FocusInvalid в окне) — такие проверки не трогаем, лишь показываем перед
    // сообщением НУЖНУЮ СТРОКУ «Стало»: в форме видна одна, и поля прочих окну не видны.
    // Сообщения без пометки называют поле сами.

    /// <summary>Сообщение и просьба поставить курсор в поле. Всегда false — для «return Fail(…)».</summary>
    private bool Fail(string message, FieldEntry? field) => OperationInputFeedback.Fail(_dialog, message, field);

    /// <summary>Поле нижней таблицы по имени (null — нет такого).</summary>
    private FieldEntry? FieldNamed(string name) => Fields
        .FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Показать строку «Стало» перед сообщением о ней — и сам ярлык «Стало».</summary>
    private void ShowAfter(SplitPartRowViewModel row)
    {
        var i = AfterRows.IndexOf(row);
        if (i >= 0)
        {
            MoveCurrent(i);
        }

        ActiveTab = 1;
    }

    // ==================== Запись ====================

    public bool TryCommit()
    {
        if (!_inputFeedback.CanCommit(_dialog)) return false;
        if (!TextLengthRule.Validate(_dialog, Fields, BeforeRows.SelectMany(row => row.FormFields), AfterRows.SelectMany(row => row.FormFields))) return false;
        using var tool = Labour.UseTool();
        // С ЧИСТОГО ЛИСТА: старые пометки «неверно» снимаем (см. InvalidMarks).
        InvalidMarks.Clear(Fields);
        InvalidMarks.ClearRows(BeforeRows);
        InvalidMarks.ClearRows(AfterRows);

        string Get(string name) => Fields
            .FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))?.Value
            ?? string.Empty;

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

        // ВЛОЖЕННЫЙ В ЭТОЙ ОПЕРАЦИИ ТРУД (строка «Работа выполнена») — читаем до записи: ошибка в
        // числе должна остановить операцию, а не пропасть молча.
        if (!Labour.TryRead(out var addedWork, out var workError))
        {
            // Ярлык переключать не нужно: нижняя таблица стои́т ПОД ярлыками и видна
            // всегда — помеченную ячейку пользователь увидит сразу.
            return OperationInputFeedback.Fail(_dialog, workError ?? "Ошибочное значение трудового времени.", Labour.Field);
        }

        if (!Labour.ToolChanged && CorrectionOperationId is int original && _originalInputs?.IsTextOnly(opTime, addedWork, CorrectionInputs()) == true)
        {
            return LatestOperationEdit.TrySaveText(_repo, _dialog, original, Get(FComment), Fields, Collect,
                CorrectionInitiator);
        }

        if (!OperationTimeRule.ValidateRegistration(_repo, new[] { _source.ObjectId }, regDate, _dialog, FieldNamed(FRegTime))) return false;

        if (regDate > now)
        {
            return Fail("Момент регистрации не может быть позже текущего момента.", FieldNamed(FRegTime));
        }

        // Общее правило: операция с объектом всегда позже его поступления. Дата
        // поступления разбираемого объекта уже прочитана вместе с его историей.
        if (!OperationTimeRule.Validate(opTime, _source.EditDate, DateFormat, _dialog, _source.Planned, regDate,
                Fields.FirstOrDefault(f => string.Equals(f.Name, FOpTime, StringComparison.OrdinalIgnoreCase))))
        {
            return false;
        }

        // Плановая операция над фактическим объектом запрещена (решение пользователя, 15.09.2026).
        if (!OperationTimeRule.ValidateNotPlannedOverFact(opTime, regDate, !_source.Planned, _dialog,
                Fields.FirstOrDefault(f => string.Equals(f.Name, FOpTime, StringComparison.OrdinalIgnoreCase))))
        {
            return false;
        }

        // «Стало»: строка 0 — собранный (исходный) объект, но только если что-то осталось
        // (_hasRemainder). Дальше — изымаемые части. Если изъяли всё, строки-остатка нет.
        var partStart = _hasRemainder ? 1 : 0;
        if (AfterRows.Count - partStart < 1)
        {
            _dialog.ShowMessage("У объекта отсутствуют части.");
            return false;
        }

        // Названия валют — одним запросом на всю проверку (соединение с базой дорогое).
        var currencyNames = _repo.GetCurrencyObjectNames();

        foreach (var row in AfterRows)
        {
            if (string.IsNullOrWhiteSpace(row.NameField.Value))
            {
                ShowAfter(row);
                return Fail("Название не может быть пустым.", row.NameField);
            }

            // Валюта — только номинал. Тип берём ПО САМОЙ СТРОКЕ (общее правило: какое
            // числовое поле задано, то и меряет объект), а не «разбираются только неденежные»:
            // денежная часть, если она встретится, имя валюты носить вправе.
            var curErr = ObjectNumericRule.ValidateCurrencyName(
                currencyNames, row.NameField.Value,
                isMoney: ObjectNumericRule.IsMoneyRow(Measures.All.Select(m => row.FieldOf(m).Value).ToList()));
            if (curErr is not null)
            {
                row.NameField.Invalid = true;
                ShowAfter(row);
                _dialog.ShowMessage(curErr);
                return false;
            }
        }

        // Название и сумма остатка — только когда он есть. Изъяли всё → остатка нет,
        // репозиторий эти значения не использует (top.ResultId == 0).
        var topName = _hasRemainder ? AfterRows[0].NameField.Value.Trim() : string.Empty;
        var topSum = _hasRemainder ? ParseMoney(AfterRows[0].SumField.Value) : 0m;

        var inputs = new List<DisassemblePartInput>();
        var anyPartial = false;
        for (var i = partStart; i < AfterRows.Count; i++)
        {
            var row = AfterRows[i];
            var sum = ParseMoney(row.SumField.Value);
            var item = _parts[i - partStart].Row.Item;
            var full = item.Quantity ?? 0;

            // КОЛИЧЕСТВО ИЗЫМАЕМОГО (решение пользователя, 20.09.2026): целое от 1 до того, что
            // есть в объекте. Вынуть больше, чем в нём, нельзя — такой части там нет.
            int? taken = null;
            if (!row.QtyField.IsReadOnly && full > 1)
            {
                var text = (row.QtyField.Value ?? string.Empty).Trim();
                if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var q)
                    || q < 1 || q > full)
                {
                    ShowAfter(row);
                    return Fail(NumericField.AvailableIntegerMessage, row.QtyField);
                }

                taken = q;
                anyPartial |= q < full;
            }

            // Строка i в «Стало» — это часть _parts[i - partStart]
            // (строка остатка, если есть, идёт нулевой).
            inputs.Add(new DisassemblePartInput(_parts[i - partStart].Path, row.NameField.Value.Trim(), sum, taken));
        }

        // ИЗЪЯЛИ ЧАСТЬ КУЧИ — ОБЪЕКТ ОСТАЁТСЯ, даже если выбраны все его части: в нём остались
        // невзятые штуки. Строки остатка в окне при этом нет (её не показывают, когда берут всё
        // целиком), поэтому имя и сумму берём у самого разбираемого объекта.
        if (!_hasRemainder && anyPartial)
        {
            topName = _source.Name;
            topSum = Math.Max(0m, (_source.Sum ?? 0m) - inputs.Sum(p => p.Sum));
        }

        var expensePhaseValues = Collect("phaseExpense");
        var incomePhaseValues = Collect("phaseIncome");
        var operationValues = Collect("operation");
        var comment = Get(FComment).Trim();
        var commentOrNull = comment.Length == 0 ? null : comment;

        try
        {
            // Новые названия собранного объекта и изъятых частей → завести их в справочнике
            // со свойствами (проверенным путём «Добавить»). Существующие — не трогаем.
            // Репозиторий затем найдёт записи по имени (алгоритм «Разобрать» не меняется).
            foreach (var row in AfterRows)
            {
                _catalog.EnsureRecord(row.NameField.Value, row.CatalogProps);
            }

            _repo.DisassembleObject(_source.ObjectId, inputs, topName, topSum,
                regDate, opTime, commentOrNull,
                expensePhaseValues, incomePhaseValues, operationValues, addedWork,
                CorrectionOperationId, CorrectionInitiator);
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось разобрать объект. {ex.Message}");
            return false;
        }
        finally
        {
            // Отложенное (названия, Рв на полученное) – только этой попытке записи (решение пользователя, 08.10.2026: всё действие – одной транзакцией).
            _repo.DiscardStaged();
        }

        return true;
    }

    /// <summary>Разобрать сумму (денежное поле): пусто или неверно — 0.</summary>
    private static decimal ParseMoney(string? s)
    {
        if (string.IsNullOrWhiteSpace(s))
        {
            return 0m;
        }

        var normalized = s.Trim().Replace(',', '.');
        return decimal.TryParse(normalized, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) && v > 0
            ? v
            : 0m;
    }

    /// <summary>Значения свойств одной группы (операция / приход / расход).</summary>
    private List<PhaseValueData> Collect(string group) => Fields
        .Where(f => f.FieldGroup == group && f.SourceFieldId is not null)
        .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value ?? string.Empty))
        .ToList();

    // ==================== Формат ====================

    /// <summary>Имя, предложенное окном строке остатка: своё предложение можно подменять, правку
    /// пользователя — нет (см. RecalcWithdrawn).</summary>
    private string _remainderProposal = string.Empty;

    /// <summary>Берут ли у какой-нибудь части не всю кучу, а её долю.</summary>
    private bool AnyPartial()
    {
        var partStart = _hasRemainder ? 1 : 0;
        for (var i = partStart; i < AfterRows.Count; i++)
        {
            var item = _parts[i - partStart].Row.Item;
            if (TakenQty(AfterRows[i], item) < (item.Quantity ?? 0))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Сколько штук берут у изымаемой части: вписанное пользователем число, а нет его (или оно
    /// негодное) — вся часть. Проверку годности делает запись (см. TryCommit), здесь — только
    /// показ (решение пользователя, 20.09.2026, тест 70).
    /// </summary>
    private static int TakenQty(SplitPartRowViewModel row, ObjectHistoryItem item)
    {
        var full = item.Quantity ?? 0;
        if (full <= 1)
        {
            return full;
        }

        return int.TryParse((row.QtyField.Value ?? string.Empty).Trim(),
            NumberStyles.Integer, CultureInfo.CurrentCulture, out var q) && q >= 1 && q <= full
            ? q
            : full;
    }

    /// <summary>
    /// ЧИСЛА ИЗЪЯТОГО И ОСТАТКА — ПО ВПИСАННОМУ КОЛИЧЕСТВУ: взяли часть кучи — масса и номинал
    /// уходят в той же доле, остальное показывается у остатка. Окно обязано показывать то, что
    /// получится, — считает эти же доли и сама операция.
    /// </summary>
    private void RecalcWithdrawn()
    {
        if (_adjusting)
        {
            return;
        }

        _adjusting = true;
        try
        {
            var partStart = _hasRemainder ? 1 : 0;
            // Изъятое — по всем измерителям (этап 3, 27.09.2026): доля каждого показателя, с
            // округлением до его точности (Scale), как считает и сама операция.
            var takenAll = Amounts.Empty;

            for (var i = partStart; i < AfterRows.Count; i++)
            {
                var row = AfterRows[i];
                var item = _parts[i - partStart].Row.Item;
                var full = item.Quantity ?? 0;
                var taken = TakenQty(row, item);
                var share = full > 0 ? (decimal)taken / full : 1m;

                var a = _partAmounts[i - partStart].Scale(share);
                foreach (var m in Measures.All.Where(m => !m.IsPiece))
                {
                    row.FieldOf(m).Value = Fmt(m, a[m]);
                }

                _inputFeedback.Reset(row.SumField);
            row.LastSum = row.SumField.Value;
                takenAll = takenAll.Plus(a.With(Measures.Qty, null));
            }

            if (_hasRemainder)
            {
                var rest = FloorZero(_sourceAmounts.Minus(takenAll));
                foreach (var m in Measures.All.Where(m => !m.IsPiece))
                {
                    AfterRows[0].FieldOf(m).Value = Fmt(m, rest[m]);
                }

                AfterRows[0].LastSum = AfterRows[0].SumField.Value;

                // ОСТАТОК МЕНЯЕТ ЛИЦО, КОГДА БЕРУТ НЕ ВСЮ ЧАСТЬ. «Механизм = 5 болтов + 2 гайки»:
                // вынув все болты, получаем гайки (уровень схлопывается, и окно предлагает их имя),
                // а вынув два болта — по-прежнему «Механизм», в нём остались и болты, и гайки.
                // Имя, тронутое пользователем, не трогаем: предложение подменяем только своё.
                var partial = AnyPartial();
                var remainder = partial ? null : SingleRemainder();
                var proposal = remainder?.Name ?? _source.Name;
                if (string.Equals((AfterRows[0].NameField.Value ?? string.Empty).Trim(), _remainderProposal,
                        StringComparison.Ordinal))
                {
                    AfterRows[0].NameField.Value = proposal;
                    AfterRows[0].QtyField.Value = FmtInt(remainder?.Quantity ?? _source.Quantity);
                }

                _remainderProposal = proposal;
            }
        }
        finally
        {
            _adjusting = false;
        }
    }

    private static string FmtInt(int? v) => v is null || v.Value == 0
        ? string.Empty
        : v.Value.ToString(CultureInfo.CurrentCulture);

    private static string FmtDouble(double? v) => v is null || v.Value == 0
        ? string.Empty
        : Math.Round(v.Value, 4, MidpointRounding.AwayFromZero).ToString("0.####", CultureInfo.CurrentCulture);

    private static string FmtMoney(decimal? v) => v is null || v.Value == 0
        ? string.Empty
        : v.Value.ToString("N2", CultureInfo.CurrentCulture);

    private static bool TryParseDate(string? s, out DateTime value)
    {
        if (DateTime.TryParseExact(s, DateFormat, CultureInfo.CurrentCulture, DateTimeStyles.None, out value))
        {
            return true;
        }

        return DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.None, out value);
    }
}
