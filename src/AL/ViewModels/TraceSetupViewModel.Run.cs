using System.Data;
using System.Globalization;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// «Трассировка», образец от начала до конца (решения пользователя, 11.10.2026): объект – из «1. Объекты», обход – по
/// настройкам, итог – СВОЯ ТРЕТЬЯ СТРАНИЦА (механизм свой, интерфейс заимствован у «Составных частей»): «Дерево пути» и
/// «Сеть» – строки с отступом и раскрытием ветвей, «Плоский список» – находки, сложенные по названию; заданы уровни «г» – вывод уровнями с провалом, как «Остатки и обороты» –
/// таблица по уровням «г»; под каждым видом – детализация выделенной строки (находки, доля корня, путь от корня).
/// </summary>
public sealed partial class TraceSetupViewModel
{
    // ЧТО ДЕЙСТВУЕТ: всякое поле дерева (значение узла считает общий кусок с «Остатками и оборотами», 13.10.2026; Works,
    // KeyOf) и свои свойства «Трассировки» из этих списков; прочее (уровень «Родитель» действует с 13.10.2026; условием он не бывает) окно
    // перечисляет перед построением.
    private static readonly HashSet<string> WorkingConditions = new()
    {
        "Тип связи", "Начало ветви", "Источник",
    };

    private static readonly HashSet<string> WorkingLevels = new()
    {
        "Тип связи", "Начало ветви", "Источник",
    };


    // ===== Направление обхода (решение пользователя, 14.10.2026) =====

    /// <summary>Значения списка «Направление обхода»: 0 – вниз (в прошлое, по умолчанию), 1 – вверх (в будущее).</summary>
    public IReadOnlyList<string> Directions { get; } = new[] { "Вниз (в прошлое)", "Вверх (в будущее)" };

    /// <summary>
    /// «НАПРАВЛЕНИЕ ОБХОДА» – ярлык «Нечисловые параметры» окна «Данные»: вниз – к предкам, вверх – к потомкам; прочее одинаково
    /// (TraceRequest.Upward). «Сеть» при «Вверх» – на ярлыке «Потомки».
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DirectionDown), nameof(DirectionUp))]
    private int _direction;

    // Радиокнопки вместо списков (решение пользователя, 17.10.2026: «не смотрятся комбобоксы»).
    public bool DirectionDown { get => Direction == 0; set { if (value) Direction = 0; } }

    public bool DirectionUp { get => Direction == 1; set { if (value) Direction = 1; } }

    // Концы ветви вниз притушены при обходе вверх, выбытие – при обходе вниз (17.10.2026).
    partial void OnDirectionChanged(int value) => SelectedReportRow?.UpdateRuleStates(value == 1);

    private bool Upward => Direction == 1;

    /// <summary>
    /// «ОТСЛЕЖИВАТЬ ПО ВСЕМ НАПРАВЛЕНИЯМ ДО ВЫБРАННОГО ОБЪЕКТА» (решение пользователя, 22.10.2026; по умолчанию – нет): выбранный объект задаёт
    /// лишь момент (появление его версии), направление – обходить данные до него или после него (включительно); внутри промежутка обход
    /// идёт по связям во все стороны – материальным и трудовым (вектор трудовой связи – прежний).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FollowAllDirections))]
    private bool _allDirections;

    public bool FollowAllDirections
    {
        get => TraversalOptionsEnabled && AllDirections;
        set { if (TraversalOptionsEnabled) AllDirections = value; }
    }

    // ===== Что прослеживаем (решение пользователя, 16.10.2026; «Модель AL», Ф18.10) =====

    /// <summary>
    /// Значения «Отслеживать связи»: 0 – вещество, 1 – труд по стрелкам «Орудие→Предмет», 2 – труд против стрелок, 3 – отношения. Подписи – решение
    /// пользователя, 19.10.2026 (прежде «Приход – расход (вещество)», «Орудие – предмет (труд)», «Предмет – орудие (труд)»).
    /// </summary>
    public IReadOnlyList<string> TrackedChoices { get; } = new[] { "Расход 🡪 Приход (вещество)", "Орудие 🡪 Предмет (труд)", "Предмет 🡨 Орудие (труд)", "По отношениям с субъектами" };

    /// <summary>
    /// «ОТСЛЕЖИВАТЬ СВЯЗИ»: «Приход – расход» – рёбра вещественные; «Орудие – предмет» – и пары «орудие → предмет» актов «Начислить труд»
    /// (TraceRequest.Labor). Узлы и числа те же (17.10.2026: пересчёт часов снят).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TrackedSubstance), nameof(TrackedLabor), nameof(TrackedToTools), nameof(TrackedRelations))]
    private int _tracked;

    public bool TrackedSubstance { get => Tracked == 0; set { if (value) Tracked = 0; } }

    public bool TrackedLabor { get => Tracked == 1; set { if (value) Tracked = 1; } }

    /// <summary>
    /// «ПРЕДМЕТ – ОРУДИЕ» (решение пользователя, 18.10.2026: «двигаться можно в разных направлениях»): от предмета – к орудиям его актов;
    /// «Орудие – предмет» – от орудия к предметам. Направление обхода (вверх/вниз) – хронология, вектор связи – отдельно.
    /// </summary>
    public bool TrackedToTools { get => Tracked == 2; set { if (value) Tracked = 2; } }

    public bool TrackedRelations { get => Tracked == TraceRelations.Mode; set { if (value) Tracked = TraceRelations.Mode; } }

    public bool TraversalOptionsEnabled => !TrackedRelations;

    private bool LaborMode => Tracked is 1 or 2;

    /// <summary>Вектор трудовой связи: true – от предмета к орудиям.</summary>
    private bool LaborToTools => Tracked == 2;

    /// <summary>Заголовок столбца доли списка.</summary>
    public string ShareHeader => "Доля корня";

    /// <summary>Связи «Орудие – предмет»: измерители не притушены, Ов и Пв – в зелёной рамке (решение пользователя, 17.10.2026).</summary>
    public bool IsLaborMode => LaborMode;

    /// <summary>Шапка Ов и Пв «прирост в операции» – сокращённо: «Ов (прирост)» (решение пользователя, 18.10.2026).</summary>
    public const string GainShort = " (прирост)";

    /// <summary>
    /// Ов И ПВ – «ОБЩАЯ ВЕЛИЧИНА» (0) ЛИБО «ПРИРОСТ В ОПЕРАЦИИ» (1) (решение пользователя, 17.10.2026): по умолчанию при связях «Орудие –
    /// предмет» – прирост, при «Приход – расход» – общая величина.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SpentTotal), nameof(SpentInOperation))]
    private int _spentMode;

    public bool SpentTotal { get => SpentMode == 0; set { if (value) SpentMode = 0; } }

    public bool SpentInOperation { get => SpentMode == 1; set { if (value) SpentMode = 1; } }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConsumedTotal), nameof(ConsumedInOperation))]
    private int _consumedMode;

    public bool ConsumedTotal { get => ConsumedMode == 0; set { if (value) ConsumedMode = 0; } }

    public bool ConsumedInOperation { get => ConsumedMode == 1; set { if (value) ConsumedMode = 1; } }

    /// <summary>
    /// «ОСТАНАВЛИВАТЬ ОБХОД ПОСЛЕ ЗАБОРА ДАННЫХ» (решение пользователя, 18.10.2026; «Нечисловые параметры» окна «Данные»): забранный узел – и
    /// останов; окно «Условия останова» тогда недоступно и говорит об этом.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StopConditionsEnabled))]
    private bool _stopAfterTake = true;   // по умолчанию – да (решение пользователя, 18.10.2026)

    /// <summary>Окно «Условия останова» доступно (галочка «Останавливать обход после забора данных» снята).</summary>
    public bool StopConditionsEnabled => !StopAfterTake;

    partial void OnStopAfterTakeChanged(bool value)
    {
        if (value && ActivePane == 0)
        {
            ActivePane = 1;   // недоступное окно текущим не остаётся
        }
    }

    partial void OnTrackedChanged(int value)
    {
        OnPropertyChanged(nameof(TraversalOptionsEnabled));
        OnPropertyChanged(nameof(FollowAllDirections));
        OnPropertyChanged(nameof(CountWhole));
        OnPropertyChanged(nameof(CountShare));
        OnPropertyChanged(nameof(NameCountEnabled));
        if (!NameCountEnabled)
            UseNameCount = false;

        // Выбор трудовой связи ставит галочку на её единственном измерителе (решение пользователя, 26.10.2026); с притушенных пунктов
        // галочки снимаются, переход на вещественную связь снимает их с Ов и Пв (решения пользователя, 26.10.2026).
        if (!LaborMode)
        {
            UseSpent = UseConsumed = false;
        }
        else
        {
            UseQuantity = UseMass = UseSum = UseVolume = UseLength = UseArea = false;
            UseCost = UseCostWear = false;
            UseLabor = false;
            UseSpent = value == 1;
            UseConsumed = value == 2;
            UncheckUserMeasures();
        }

        NotifyLaborFieldsEnabled();
        OnPropertyChanged(nameof(ShareHeader));
        OnPropertyChanged(nameof(IsLaborMode));

        // ТРУДОВЫЕ СВЯЗИ – ВСЕ ОПЕРАЦИИ «ПРОЙТИ» (решение пользователя, 17.10.2026): вещественные предки нужны всегда, по ним
        // переходят Пв и Ов; возврат к «Приход – расход» – значения по умолчанию. Ов и Пв – прирост в операции либо общая величина.
        foreach (var rule in Rules.Where(r => r.IsOperation))
        {
            AL.Services.ReportBuild.Check();
            rule.Choice = LaborMode ? TraceOpRule.Pass : rule.DefaultChoice;
        }

        SpentMode = ConsumedMode = LaborMode ? 1 : 0;
    }

    // ===== Третья страница («Группы по уровням») =====

    [ObservableProperty]
    private DataView? _resultView;

    [ObservableProperty]
    private DataView? _detailView;

    [ObservableProperty]
    private DataRowView? _resultSelected;

    partial void OnResultSelectedChanged(DataRowView? value)
    {
        FillDetail(value);
        ApplyLineage(value);
        RebuildTreePath(value);   // путь в дереве – по выбранной строке (20.10.2026)
        FollowChart(null);
        NotifyNavigation();
        ShowDetailCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// «ДЕТАЛИЗАЦИЯ» – ОТДЕЛЬНЫМ ОКНОМ ПО КНОПКЕ (решение пользователя, 13.10.2026; прежде – нижняя панель итога): находки выделенной
    /// строки (DetailView считается по выделению, как прежде).
    /// </summary>
    /// <summary>
    /// «ДЕТАЛИЗАЦИЯ» ПРИТУШЕНА НА ВЕРХНЕМ УРОВНЕ СОСТАВНОГО ОТЧЁТА (решение пользователя, 14.10.2026): строка показателя (и «Итого»)
    /// сводит разные отчёты – детализировать нечего. Уровень строки – её ступень в дереве.
    /// </summary>
    public bool CanShowDetail
        // СТРОКА НЕ ВЫБРАНА – ПРИТУШЕНА (решение пользователя, 19.10.2026).
        => (ShowsGroups ? ResultSelected is not null : SelectedRow is not null)
           && !(IsComposite && ShowsGroups && (ResultSelected is { } r && r.Row.Table.Columns.Contains("__indent")
                                                   && r["__indent"] is int indent ? indent : 0) == 0)
           // Строка «Итого» – не группа: детализации у неё нет (решение пользователя, 18.10.2026).
           && !(ShowsGroups && ResultSelected is { } total && total.Row.Table.Columns.Contains("__row") && total["__row"] is int g && g < 0)
           // ПОЛЯ «ДЕТАЛИЗАЦИИ» НЕ ЗАДАНЫ – ПРИТУШЕНА (решение пользователя, 19.10.2026): у составного – поля отчёта выделенной строки.
           && HasDetailFields;

    private bool HasDetailFields
        => !IsComposite
            ? DetailFields.Count > 0
            : ShowsGroups && ResultSelected?.Row is { } sel && sel.Table.Columns.Contains("__row") && sel["__row"] is int i && i >= 0 && i < _groups.Count
                ? _groups[i].Items.Select(x => x.Item.RowIndex).Distinct().ToList() is { Count: 1 } rows && rows[0] >= 0 && rows[0] < ReportRows.Count
                  && ReportRows[rows[0]].DetailFields is { Count: > 0 }
                : ReportRows.Any(r => r.DetailFields is { Count: > 0 });

    [RelayCommand(CanExecute = nameof(CanShowDetail))]
    private void ShowDetail()
    {
        if (DetailView is not { Count: > 0 } view)
        {
            _dialog.ShowMessage(Lang.T("Выберите строку отчёта (кроме «Итого»)."));
            return;
        }

        var caption = ShowsGroups
            ? ResultSelected?["__row"] is int g && g >= 0 && g < _groups.Count
                ? string.Join(" ▸ ", _groups[g].Key.Select(NotSet))
                : string.Empty
            : SelectedRow?.Name ?? string.Empty;
        var number = RunMode ? 3 : Page + 3;
        // Окно для просмотра – меню НЕ БЛОКИРУЕТ (ошибка пользователя, 19.10.2026): переходы «Посмотреть операцию/цену/валюту» идут по меню,
        // а переход по меню закрывает стопку встроенных окон только при незаблокированном меню – «Детализация» оставалась поверх.
        _shell.ShowModal(new TraceDetailViewModel(_repo, _dialog, _shell, number + ". " + Lang.T("Детализация") + ": " + caption, view, _appState, ReportName), blocksMenu: false);
    }

    /// <summary>Ошибка формулы – окно ставит курсор в её строку (true – условия останова).</summary>
    public event Action<bool>? FormulaFocusRequested;

    [RelayCommand]
    private void Show()
    {
        NothingFound = false;
        if (MissingFieldsPreventRun()) return;
        // Составной отчёт: входящих отчётов нет (удалены либо сами составные) – они пропускаются; не осталось ни одного – не строится.
        if (IsComposite && _missingParts.Count > 0 && !Quiet)
        {
            _dialog.ShowMessage(Lang.T("В составном отчёте не найдены отчёты (пропускаются):") + "\n"
                                + string.Join("\n", _missingParts.Select(n => "– " + n)));
        }

        if (IsComposite && ReportRows.All(r => r.HeapUnit is null))
        {
            if (_missingParts.Count == 0 && !Quiet)
            {
                _dialog.ShowMessage(Lang.T("В составном отчёте нет отчётов."));
            }

            return;   // ни одного действующего входящего отчёта (осталась пустая строка-заглушка)
        }

        // ФОРМУЛЫ УСЛОВИЙ (18.10.2026): ошибка – сообщение, курсор в строку формулы, отчёт не строится. Сохранённый отчёт ошибки не несёт (её
        // ловит сохранение) – здесь остаётся страховка для несохранённой правки.
        if (FormulaFailed())
        {
            return;
        }

        var skipped = new List<string>();
        foreach (var r in ReportRows)
        {
            AL.Services.ReportBuild.Check();
            var where = ReportRows.Count > 1 ? " (строка «" + r.Name + "»)" : string.Empty;
            skipped.AddRange(r.Conditions.Where(c => !Works(c.Field, WorkingConditions)).Select(c => "условие «" + c.Field.Caption + "»" + where));
            skipped.AddRange(r.Levels.Where(l => !Works(l, WorkingLevels)).Select(l => "уровень «" + l.Caption + "»" + where));
        }

        if (skipped.Count > 0 && !Quiet)
        {
            _dialog.ShowMessage(Lang.T("В образце пока не действуют (пропускаются):") + "\n" + string.Join("\n", skipped.Select(s => "– " + s)));
        }

        _systemMessages.Clear();
        var openNet = false;
        var subjectRequired = false;
        try
        {
            using (ReportBuild.Scope())
            {
                ReportBuild.Check();
                // НЕСКОЛЬКО СТРОК ОТЧЁТА, СБОР ЗАПИСЕЙ ЖУРНАЛА ЛИБО УРОВНИ «Г» – ВЫВОД УРОВНЯМИ (как третье окно «Остатков и
                // оборотов»; строки отчёта – первым уровнем); иначе – вид с ярлыка «Вывод».
                // В ФОРМЕ (Embedded, 14.10.2026) – всегда уровнями: только у них строки и столбцы с адресом (путь, подпись), отчёт без
                // уровней даёт строку «всё» с итогами.
                ShowsGroups = Embedded || IsComposite || ReportRows.Count > 1 || ReportRows.Any(r => r.Levels.Any(l => Works(l, WorkingLevels)));
                // ОДНА ОБЛАСТЬ ЧТЕНИЯ НА ВСЁ ПОСТРОЕНИЕ (ускорение, решение пользователя, 19.10.2026): объекты, строки составного отчёта и
                // справочное – общей памятью, а не своей у каждого обхода. Только чтение.
                // ПАМЯТЬ – И ДЛЯ «СЕТИ» (21.10.2026): сеть обходит те же узлы и берёт прочитанное здесь; новое построение – новая память.
                _netMemo = new ReadMemoStore(keepRows: true);
                using (_repo.ReadMemo(_netMemo))
                {
                    if (ShowsGroups)
                    {
                        BuildReport();
                    }
                    else
                    {
                        // Несколько объектов – находки всех одним списком (решение пользователя, 14.10.2026; «Сеть» – только по одному).
                        var results = RootIds.Select(id => Trace(id)).ToList();
                        foreach (var m in results.SelectMany(r => r.Messages).Where(m => !_systemMessages.Contains(m)))
                        {
                            AL.Services.ReportBuild.Check();
                            _systemMessages.Add(m);
                        }

                        BuildRows(new TraceResult(null, results.SelectMany(r => r.Finds).ToList()));
                    }
                }

                ReportBuild.Check();
                OnPropertyChanged(nameof(ShowsRows));
                OnPropertyChanged(nameof(ShowsGroups));
                OnPropertyChanged(nameof(ResultModes));
                OnPropertyChanged(nameof(ResultMode));
                DetailView = null;
                NothingFound = ShowsGroups ? ResultView is null || ResultView.Count == 0 : Rows.Count == 0;
                subjectRequired = NothingFound && _systemMessages.Contains(TraceRelations.SubjectRequiredMessage);
                // ПУСТОЙ ИТОГ – ОКНО ИТОГА НЕ ПОКАЗЫВАЕТСЯ (ошибка пользователя, 19.10.2026: после «Ничего не найдено» оставалась пустая таблица).
                // У Сети есть собственные узлы с пометкой (?), даже если табличных находок нет.
                if (!subjectRequired && (!NothingFound || Quiet || RememberedMode == 3 && ShowsNet))
                {
                    Page = ResultPage;
                    ApplyRememberedMode();   // последний режим итога (19.10.2026)
                    // из настройки окно итога уже на экране; запуск из «1. Объекты» – после показа (RunSaved). Сеть – ПОСЛЕ сообщений Системы
                    // (21.10.2026): ShowModal ждёт закрытия сети, и сообщения прежде всплывали, когда сеть уже закрыли (и при уходе по меню).
                    openNet = !RunMode;
                }
            }

            // СООБЩЕНИЯ СИСТЕМЫ (решение пользователя, 17.10.2026): почему в итоге «[Определить невозможно]» – предел глубины, цикл, нет операции.
            if (!Quiet && _systemMessages.Count > 0)
            {
                _dialog.ShowMessage(string.Join("\n", _systemMessages.Select(m => Lang.T(m))));
            }

            // ПУСТОЙ ИТОГ – СООБЩЕНИЕ (решение пользователя, 18.10.2026): прежде – пустая таблица без строк и «Итого», без объяснения.
            if (!Quiet && NothingFound && !subjectRequired)
            {
                _dialog.ShowMessage(Lang.T(NothingFoundMessage));
            }

            if (openNet)
            {
                OpenRememberedNet();
            }
        }
        catch (OperationCanceledException)
        {
            NothingFound = true;
            ResultView = null;
            Rows.Clear();
            if (Quiet) throw;
            // ESCAPE (решение пользователя, 14.10.2026) – как у «Себестоимости» «Остатков и оборотов».
            if (!Quiet)
            {
                _dialog.ShowMessage(Lang.T(BalanceReportViewModel.EscapeCancelledMessage));
            }
        }
        catch (Exception ex)
        {
            if (Quiet)
            {
                throw;
            }

            _dialog.ShowError(Lang.T("Не удалось построить отчёт:") + "\n" + ex.Message);
        }
    }

    // Сообщения Системы последнего построения («определить невозможно»: предел глубины, цикл, нет операции-создателя).
    private readonly List<string> _systemMessages = new();

    /// <summary>Сообщение пустого итога (18.10.2026).</summary>
    public const string NothingFoundMessage = "Ничего не найдено.";

    /// <summary>Последнее построение ничего не нашло (19.10.2026): окно итога не открывается.</summary>
    public bool NothingFound { get; private set; }

    /// <summary>Память чтения последнего построения – её берёт и «Сеть» (21.10.2026).</summary>
    private ReadMemoStore _netMemo = new(keepRows: true);

    /// <summary>Обход от объекта по нынешним настройкам окна.</summary>
    /// <param name="reference">
    /// СПРАВОЧНЫЙ ОБХОД (встречный ярлык «Сети», ошибка пользователя, 27.10.2026): без условий забора и останова и без «Останавливать обход
    /// после забора данных» – вся сеть в другую сторону. Прежде встречный ярлык шёл с условиями отчёта, и у объекта-находки («Перец черный»,
    /// полученный извне, в «Поступление: источники») обход останавливался на нём самом – потомков не было.
    /// </param>
    private TraceResult Trace(int rootId, bool? upward = null, bool reference = false, int? depth = null)
    {
        // Правило – на сочетание операции и типа связи (14.10.2026).
        var rules = TraceOpRule.ToRules(Rules);
        var stopAfterTake = StopAfterTake && !reference;
        var conditions = Conditions.Where(c => SelectedReportRow!.FormulaOn || Works(c.Field, WorkingConditions))
            .Select(EngineCondition).ToList();
        var relationRoles = TrackedRelations
            ? TraceRelations.RolesOf(conditions)
            : null;

        return _repo.Trace(new TraceRequest(
            rootId,
            HeapUnit,
            rules,
            depth ?? 0,   // 0 – без ограничения глубины; явная глубина нужна только справочному чтению корня.
            reference ? Array.Empty<AL.Data.TraceCondition>() : conditions,
            ShareBySource,
            SeveralProportional,
            NotFoundShow,
            // И склеенные поля «Детализации» (ошибка пользователя, 18.10.2026: в списке они были пусты – значения у узлов не читались).
            Levels.Concat(DetailFields).Select(KeyOf).OfType<CharacteristicKey>().Distinct().ToList(),
            ReportBuild.IsCancellationRequested,
            upward ?? Upward,   // направление обхода (14.10.2026; сеть строит и встречное – 17.10.2026)
            LaborMode,   // что прослеживаем (16.10.2026)
            stopAfterTake || reference ? new List<AL.Data.TraceCondition>()   // останов – после забора (18.10.2026)
                : StopConditions.Where(c => SelectedReportRow!.StopFormulaOn || Works(c.Field, WorkingConditions)).Select(EngineCondition).ToList(),   // условия останова (17.10.2026)
            Rules.First(r => r.IsRoot).Way,
            _appState.CurrentSubjectId,
            stopAfterTake,
            reference ? null : SelectedReportRow!.ParsedFormula(stop: false, out _, FormulaFields),   // формулы условий (18.10.2026)
            stopAfterTake || reference ? null : SelectedReportRow!.ParsedFormula(stop: true, out _, FormulaFields),
            OperandSettings: OperandSettings(),
            LaborToTools: LaborToTools,   // вектор трудовой связи (18.10.2026)
            AllDirections: AllDirections,   // по всем направлениям до выбранного объекта (22.10.2026)
            Moment: Moment, RelationRoles: relationRoles));
    }

    /// <summary>Дата-время панели «1. Объекты», откуда запущен отчёт (решение пользователя, 25.10.2026); null – текущий момент.</summary>
    public DateTime? Moment { get; set; }

    /// <summary>Величины узла в доле корня; доля неизвестна – величин нет (в сети – «?», решение пользователя, 22.10.2026; прежде – собственные).</summary>
    private static Amounts InShare(TraceNode n) => n.Share is double k ? n.Own.Scale((decimal)k) : Amounts.Empty;

    /// <summary>Поля труда сети – по настройкам отчёта (окно «Данные»): что показывать и Ов, Пв узла в доле узла и в единицах отчёта.</summary>
    internal sealed record NetLabor(bool Work, bool Spent, bool Consumed, bool UseFactors, Func<TraceNode, double?> SpentOf, Func<TraceNode, double?> ConsumedOf,
        Func<Amounts, Amounts>? Scale = null);

    private NetLabor NetLaborOf()
    {
        var spentRatio = (double)RatioOf(SpentUnit);
        var consumedRatio = (double)RatioOf(ConsumedUnit);
        var spentGain = SpentMode == 1;
        var consumedGain = ConsumedMode == 1;
        return new NetLabor(LaborShownInReport, SpentShownInReport, ConsumedShownInReport, UseFactors,
            f => f.SpentShown(spentGain) is double s ? s / spentRatio : null,
            f => f.ConsumedShown(consumedGain) is double c ? c / consumedRatio : null,
            // ЧИСЛА УЗЛОВ СЕТИ – В ЕДИНИЦАХ ОКНА «ДАННЫЕ» (решение пользователя, 19.10.2026), как в итоге.
            v => Measures.All.Aggregate(v, (a, m) => a.With(m, InUnit(m, a[m]))));
    }

    private static ObjectHistoryItem ToHistory(TraceNode n, bool toFinds, NetLabor? labor)
    {
        ReportBuild.Check();
        static bool Leads(TraceNode x) => x.IsFind || x.Impossible is not null || x.Children.Any(Leads);
        var children = n.Children.Where(c => !toFinds || Leads(c)).Select(c => ToHistory(c, toFinds, labor)).ToList();
        var item = ToHistory(n);
        if (labor?.Scale is { } scale)
        {
            var v = scale(item.Amounts);
            item = item with
            {
                Values = v,
                Quantity = v[Measures.Qty] is decimal q ? (int)Math.Round(q, MidpointRounding.AwayFromZero) : null,
                Mass = v[Measures.Mass] is decimal m ? (double)m : null,
                Sum = v[Measures.Sum],
            };
        }

        return item with
        {
            Children = children,
            IsFind = toFinds && n.IsFind,
            Impossible = toFinds && n.Impossible is not null,
            Truncated = n.Impossible == "предел глубины" || n.NotFound == "предел глубины",
            ShowWork = labor?.Work,
            ShowSpent = labor?.Spent == true,
            ShowConsumed = labor?.Consumed == true,
            ShowMissingMeasures = n.Share is null || (labor?.UseFactors ?? true),
            Spent = labor is { Spent: true } ? labor.SpentOf(n) : null,
            Consumed = labor is { Consumed: true } ? labor.ConsumedOf(n) : null,
            // Трудовые связи и «Брать долю» – «Труд» узла от выбранного объекта (25.10.2026), как Ов и Пв.
            WorkTime = n.RootLabor is AL.Data.Labor r ? r.Work : item.WorkTime,
        };
    }

    private static ObjectHistoryItem ToHistory(TraceNode n)
    {
        ReportBuild.Check();
        var v = InShare(n);
        return new ObjectHistoryItem(n.ObjectId, n.Name, n.Created, ShownOperation(n.Operation), n.Composite, n.Complex,
            n.Planned, n.Subject, IsChange: false,
            v[Measures.Qty] is decimal q ? (int)Math.Round(q, MidpointRounding.AwayFromZero) : null,
            v[Measures.Mass] is decimal m ? (double)m : null,
            v[Measures.Sum],
            IsAuto: n.Creation == 1, n.Creation,
            n.Children.Select(ToHistory).ToList(),
            n.Obligation, n.Departed,
            Truncated: n.NotFound == "предел глубины",
            WorkTime: n.WorkShown,
            Reserved: n.Reserved,
            PartsUnknown: n.NotFound is not null && n.Composite,
            Values: v, ShowMissingMeasures: n.Share is null);
    }

    /// <summary>Показанные числовые поля (в образце – в основных единицах).</summary>
    private IReadOnlyList<Measure> Shown()
    {
        var list = new List<Measure>();
        if (!MaterialMeasuresEnabled)
        {
            return list;   // притушены (25.10.2026): галочки сохранены, но в итог не идут
        }

        if (UseQuantity) list.Add(Measures.Qty);
        if (UseMass) list.Add(Measures.Mass);
        if (UseVolume) list.Add(Measures.Volume);
        if (UseLength) list.Add(Measures.Length);
        if (UseArea) list.Add(Measures.Area);
        if (UseSum) list.Add(Measures.Sum);
        return list;
    }

    /// <summary>Значение уровня у узла: свойство дерева – из словаря узла (общий кусок с отчётом, 13.10.2026), своё – по узлу.</summary>
    internal static string LevelValue(string level, TraceNode f)
        => f.Props.TryGetValue(level, out var pv) ? pv : LevelValueOwn(level, f);

    private static string LevelValueOwn(string level, TraceNode f) => level switch
    {
        "Название" => f.Name,
        "Фт" => f.Format is > 0 and <= 8 ? AccessReferenceRepository.FormatWords[f.Format - 1] : "не известен",
        "Сч" => f.Composite ? "составной" : "элементарный",
        "Вщ" => f.Complex ? "сложный" : "простой",
        "Пл" => f.Planned ? "плановый" : "фактический",
        "Номер операции" => OperationCaption(f.Operation),
        "Владелец" => f.Subject,
        "Действие" => f.Action,
        "Тип связи" => f.Link is { } link ? LinkWords.Of(link) : "Корень",
        "Начало ветви" => LinkWords.Start(f.Boundary),
        _ => string.Empty,
    };

    /// <summary>
    /// Номер для показа: объект найден по приходной фазе – передача читается «Получить» (то же правило, что в «Истории»).
    /// </summary>
    internal static int ShownOperation(int op) => OperationVerbs.IsTransfer(op) ? OperationVerbs.Mirror(op) : op;

    /// <summary>Сумма величин находок в доле корня; доля хоть одной неизвестна – null («?»).</summary>
    private static decimal? SumOf(IEnumerable<TraceNode> finds, Measure m)
    {
        decimal sum = 0m;
        foreach (var f in finds)
        {
            AL.Services.ReportBuild.Check();
            var own = f.Own.Value(m);
            if (own == 0m)
            {
                continue;
            }

            if (f.Share is not double k)
            {
                return null;
            }

            sum += own * (decimal)k;
        }

        return sum;
    }

    /// <summary>
    /// ЧИСЛО СТОЛБЦА – ФОРМАТОМ «ОСТАТКОВ И ОБОРОТОВ» (решение пользователя, 19.10.2026; BalanceReportViewModel.Format): количество – целым с
    /// разделителем тысяч («3 000 000»), дробное – до 4 знаков; номинал и стоимость – два знака с разделителем;
    /// Ов, Пв, Труд – как рабочее время; масса, объём, длина, площадь, пользовательские – с разделителем, до 4 знаков (в «Остатках и
    /// оборотах» масса без разделителя – здесь по образцу пользователя «3 000 000»). В базу пишется как есть;
    /// ноль – пусто, неизвестно – «?».
    /// </summary>
    private static string PartialTotalText(decimal sum, string column) => (sum == 0m ? "0" : Text(sum, column)) + "?";

    public static string Text(decimal? v, string column)
    {
        if (v is not decimal d)
        {
            return "?";
        }

        if (d == 0m)
        {
            return string.Empty;
        }

        d = Math.Round(d, 4);
        var c = CultureInfo.CurrentCulture;
        if (column == Measures.Qty.Short || column == TraceColumns.NamesColumn)
        {
            return d == decimal.Truncate(d) ? d.ToString("N0", c) : d.ToString("#,##0.####", c);
        }

        if (column == Measures.Sum.Short || column == TraceColumns.SumColumn)
        {
            return d.ToString("N2", c);
        }

        if (column is TraceColumns.SpentColumn or TraceColumns.ConsumedColumn or TraceColumns.LaborColumn)
        {
            return d.ToString(WorkTimeRule.DisplayFormat, c);
        }

        return d.ToString("#,##0.####", c);
    }

    // ===== Дерево пути, сеть, плоский список =====

    /// <summary>Числовые столбцы плоского списка – подписи общих столбцов окна «Данные» (18.10.2026).</summary>
    [ObservableProperty]
    private IReadOnlyList<string> _rowColumns = Array.Empty<string>();

    /// <summary>Шапки числовых столбцов списка по их подписи («Ов (прирост)» в режиме прироста).</summary>
    public IReadOnlyDictionary<string, string> RowColumnTexts { get; private set; } = new Dictionary<string, string>();

    /// <summary>Видимые строки (у дерева – с учётом свёрнутых ветвей).</summary>
    public System.Collections.ObjectModel.ObservableCollection<TraceRow> Rows { get; } = new();

    private List<TraceRow> _treeRows = new();

    [ObservableProperty]
    private TraceRow? _selectedRow;

    partial void OnSelectedRowChanged(TraceRow? value)
    {
        if (value is null)
        {
            DetailView = null;
        }
        else
        {
            FillDetail(value.Finds);
        }

        ShowDetailCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Итог – строками (дерево, сеть, список), а не таблицей групп.</summary>
    public bool ShowsRows => !ShowsGroups;

    /// <summary>Итог – уровнями «г» (есть действующие уровни).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsRows), nameof(ShowsGroupNav), nameof(ShowsRowsNav))]
    private bool _showsGroups;

    private void BuildRows(TraceResult result)
    {
        _treeRows = new List<TraceRow>();
        // Плоский список – единственный вид этой страницы («Дерево» снято, «Сеть» – отдельным окном; 14.10.2026).
        {
            // Плоский список: находки, сложенные по названию (как «Вещественный состав»); ветви без находки – по причине.
            foreach (var g in result.Finds.GroupBy(f => (f.ObjRef, f.NotFound)).OrderBy(g => g.Key.NotFound is not null)
                         .ThenBy(g => g.First().Name, StringComparer.CurrentCulture))
            {
                AL.Services.ReportBuild.Check();
                _treeRows.Add(new TraceRow(g.First(), 0, g.ToList()));
            }
        }

        // СТОЛБЦЫ СПИСКА – ПО ОКНУ «ДАННЫЕ», КАК У ТАБЛИЦЫ УРОВНЕЙ (ошибка пользователя, 18.10.2026: «Тест 2» с Ов показывал «Число» и
        // «Ед.» в штуках, а Ов не было): у строки – сумма её находок; неизвестное слагаемое – «?», неприменимое – пусто.
        var columns = Columns();
        var finds = _treeRows.SelectMany(r => r.Finds).ToList();
        var values = TraceReportBuilder.ValuesOf(_repo, finds, columns, UserSettings.Current.MainCurrency);
        var at = 0;
        foreach (var r in _treeRows)
        {
            AL.Services.ReportBuild.Check();
            foreach (var caption in columns.Captions)
            {
                AL.Services.ReportBuild.Check();
                decimal sum = 0m;
                var any = false;
                var known = false;
                var unknown = false;
                for (var n = 0; n < r.Finds.Count; n++)
                {
                    AL.Services.ReportBuild.Check();
                    if (values[at + n].TryGetValue(caption, out var v))
                    {
                        any = true;
                        if (v is decimal d) { sum += d; known = true; }
                        else unknown = true;
                    }
                }

                r.Data[caption] = unknown ? (known ? PartialTotalText(sum, caption) : "?")
                    : any ? Text(sum, caption) : string.Empty;
            }

            at += r.Finds.Count;
        }

        // «НЕ ПОКАЗЫВАТЬ СТРОКИ И СТОЛБЦЫ С НУЛЕВЫМИ ЗНАЧЕНИЯМИ» (18.10.2026): как у таблицы уровней – по измерителям.
        var shownCaptions = columns.Captions.ToList();
        if (HideZeros)
        {
            _treeRows = _treeRows.Where(r => r.IsNotFound || shownCaptions.Any(c => r.Data.TryGetValue(c, out var t) && t.Length > 0)).ToList();
            shownCaptions = shownCaptions.Where(c => _treeRows.Any(r => r.Data.TryGetValue(c, out var t) && t.Length > 0)).ToList();
        }

        RowColumnTexts = columns.Captions.ToDictionary(c => c, c => c == TraceColumns.SpentColumn && columns.SpentGain || c == TraceColumns.ConsumedColumn && columns.ConsumedGain ? c + GainShort : c);
        RowColumns = shownCaptions;

        RefreshRows();
    }

    /// <summary>Свернуть/развернуть ветвь: список не сворачивается («Дерево» снято 14.10.2026) – щелчок ничего не делает.</summary>
    public void ToggleRow(TraceRow row)
    {
    }

    private void RefreshRows()
    {
        Rows.Clear();
        var hiddenBelow = int.MaxValue;
        foreach (var r in _treeRows)
        {
            AL.Services.ReportBuild.Check();
            if (r.Depth > hiddenBelow)
            {
                continue;
            }

            hiddenBelow = int.MaxValue;
            Rows.Add(r);
            if (r.HasChildren && !r.IsExpanded)
            {
                hiddenBelow = r.Depth;
            }
        }
    }

    /// <summary>Столбец пути от корня в таблице детализации – служебный: путь показывает строка состояния окна (14.10.2026).</summary>
    public const string DetailPathColumn = "__path";

    /// <summary>Столбец «№» детализации – операция, создавшая объект (19.10.2026).</summary>
    public const string DetailOperationColumn = "№";

    /// <summary>Служебный столбец детализации – ключ объекта (значки «Посмотреть…», 19.10.2026).</summary>
    public const string DetailIdColumn = "__id";

    /// <summary>Служебный столбец детализации – название объекта (прежний столбец «Объект»; значки «Посмотреть цену/валюту», 19.10.2026).</summary>
    public const string DetailNameColumn = "__name";

    /// <summary>
    /// ДЕТАЛИЗАЦИЯ (решения пользователя, 14.10.2026): «№ объекта» и «Доля корня» не выводятся; дата поступления, значки «Фт», «Сч», «Вщ»,
    /// «Пл», «Рз» (как в списках объектов), операция – «3. Разрезать», числа в доле корня и «Труд»; шапка чисел – «Остатки» / поле /
    /// единица, как в «Остатках и оборотах»; путь от корня – строкой состояния сверху (служебный столбец <see cref="DetailPathColumn"/>).
    /// </summary>
    private void FillDetail(IReadOnlyList<TraceNode> finds, IReadOnlyList<TraceField>? gluedFields = null, IReadOnlyList<int?>? valueIndexes = null,
        IReadOnlyList<IReadOnlyDictionary<string, decimal?>>? itemValues = null)
    {
        var measures = Shown();
        var table = new DataTable();
        // Значковые столбцы – слева, «Поступил» – после них (решение пользователя, 14.10.2026).
        table.Columns.Add("ТипОбъекта", typeof(int));
        table.Columns.Add("Составной", typeof(bool));
        table.Columns.Add("Сложный", typeof(bool));
        table.Columns.Add("ПлановыйСтатус", typeof(int));
        table.Columns.Add("Резерв", typeof(bool));
        table.Columns.Add("Поступил");
        // «№» – ОПЕРАЦИЯ, КОТОРОЙ СОЗДАН ОБЪЕКТ, как в «Операциях» (решение пользователя, 19.10.2026).
        table.Columns.Add(DetailOperationColumn, typeof(int));
        // «ОБЪЕКТ» – СЛУЖЕБНЫЙ (решение пользователя, 19.10.2026): вместо него – поля окна «Детализация», заданные пользователем (строка – по-прежнему
        // один объект: его характеризует не только название). Название нужно значкам «Посмотреть цену/валюту».
        table.Columns.Add(DetailNameColumn);
        // ПОЛЯ «ДЕТАЛИЗАЦИИ» (прежде «склеенные поля», 15.10.2026): строка – один объект, значение поля у него одно.
        var glued = (gluedFields ?? DetailFields).Select(d => (Key: LevelKeyOf(d), Column: GluedColumn(table, d))).ToList();
        foreach (var m in measures)
        {
            AL.Services.ReportBuild.Check();
            table.Columns.Add(m.Short);
        }

        // ПОЛЬЗОВАТЕЛЬСКИЕ ИЗМЕРИТЕЛИ И «СТОИМОСТЬ» – как в строке отчёта (ошибка пользователя, 25.10.2026: в отчёте только «Стоимость» – у
        // «Детализации» не было ни одного числового столбца, и «Не показывать строки… с нулевыми значениями» удаляло все её строки). Числа –
        // из вкладов строки отчёта (itemValues): стоимость там уже посчитана по моменту цены, эталону и износу.
        var extraUser = itemValues is not null ? _columns.User ?? Array.Empty<(Measure M, decimal Ratio)>() : Array.Empty<(Measure M, decimal Ratio)>();
        var extraCost = itemValues is not null && _columns.Cost;
        var extraColumns = extraUser.Select(u => u.M.Field).Concat(extraCost ? new[] { TraceColumns.SumColumn } : Array.Empty<string>()).ToList();
        foreach (var c in extraColumns)
        {
            AL.Services.ReportBuild.Check();
            table.Columns.Add(c);
        }

        // ПОЛЯ ТРУДА – ТОЛЬКО ВЫБРАННЫЕ В ОКНЕ «ДАННЫЕ» (замечание пользователя, 17.10.2026: «Труд» показывался всегда).
        var labor = new TraceColumns(measures, Cost: extraCost, Labor: LaborShownInReport, CostNow: false, UnitRatios(), User: extraUser,
            Spent: SpentShownInReport, Consumed: ConsumedShownInReport, SpentRatio: RatioOf(SpentUnit), ConsumedRatio: RatioOf(ConsumedUnit),
            SpentGain: SpentMode == 1, ConsumedGain: ConsumedMode == 1);
        foreach (var (shown, column) in new[]
                 {
                     (labor.Spent, TraceColumns.SpentColumn), (labor.Consumed, TraceColumns.ConsumedColumn), (labor.Labor, TraceColumns.LaborColumn),
                 })
        {
            if (shown)
            {
                table.Columns.Add(column);
            }
        }

        table.Columns.Add(DetailPathColumn);
        table.Columns.Add(DetailIdColumn, typeof(int));   // ключ объекта – значкам «Посмотреть…» (19.10.2026)
        table.ExtendedProperties[TraceColumnHead.TableKey] = ColumnHeads(labor);
        var now = AppClock.Now;
        // СТРОКА НА КАЖДОЕ ЗНАЧЕНИЕ ПОЛЯ (ошибка пользователя, 21.10.2026: при одновременном воздействии нескольких орудий поле «Название» партнёра
        // выходило одной строкой «Викентьев, Григорьев»): значение, по которому вклад уже отделён в отчёте (ValueIndex), – оно одно; прочие
        // значения – отдельными строками (числа объекта повторяются, как в отчёте). ОДИНАКОВЫЕ СТРОКИ (тот же объект, те же значения полей)
        // СКЛАДЫВАЮТСЯ – так сумма «Детализации» равна строке отчёта.
        var numberColumns = measures.Select(m => m.Short)
            .Concat(extraColumns)
            .Concat(new[] { (labor.Spent, TraceColumns.SpentColumn), (labor.Consumed, TraceColumns.ConsumedColumn), (labor.Labor, TraceColumns.LaborColumn) }
                .Where(x => x.Item1).Select(x => x.Item2))
            .ToList();
        var lines = new List<(TraceNode Node, string[] Glued, decimal?[] Numbers)>();
        var byKey = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var n = 0; n < finds.Count; n++)
        {
            AL.Services.ReportBuild.Check();
            var f = finds[n];
            var index = valueIndexes is not null && n < valueIndexes.Count ? valueIndexes[n] : null;
            // При выключенных коэффициентах отсутствующий у объекта измеритель — пустое поле; иначе «?».
            // Если собственное значение есть, но доля неизвестна, SumOf всё равно вернёт «?».
            var numbers = measures.Select(m => f.Own[m] is null
                ? UseFactors ? null : 0m
                : InUnit(m, SumOf(new[] { f }, m))).ToList();
            foreach (var c in extraColumns)
            {
                AL.Services.ReportBuild.Check();
                numbers.Add(itemValues is not null && n < itemValues.Count && itemValues[n].TryGetValue(c, out var ev) ? ev : null);
            }

            if (labor.Spent)
            {
                numbers.Add(f.SpentShown(labor.SpentGain) is double ks ? (decimal)ks / labor.SpentRatio : null);
            }

            if (labor.Consumed)
            {
                numbers.Add(f.ConsumedShown(labor.ConsumedGain) is double kc ? (decimal)kc / labor.ConsumedRatio : null);
            }

            if (labor.Labor)
            {
                numbers.Add(f.WorkShown is double kw ? labor.InUnit(Measures.Time, (decimal)kw) : null);
            }

            var raw = glued.Select(g =>
            {
                var parts = CharacteristicKey.SplitValues(LevelValue(g.Key, f));
                return index is int ix && parts.Length > 1
                    ? (ix < parts.Length ? parts[ix] : string.Empty)
                    : string.Join(CharacteristicKey.ValueSeparator.ToString(), parts);
            }).ToArray();
            foreach (var values in TraceReportBuilder.ExpandPath(raw))
            {
                AL.Services.ReportBuild.Check();
                var key = f.ObjectId + "\u001f" + string.Join("\u001f", values);
                if (byKey.TryGetValue(key, out var at))
                {
                    var sum = lines[at].Numbers;
                    for (var c = 0; c < sum.Length; c++)
                    {
                        AL.Services.ReportBuild.Check();
                        sum[c] = sum[c] is decimal a && numbers[c] is decimal b ? a + b : null;
                    }

                    continue;
                }

                byKey[key] = lines.Count;
                lines.Add((f, values, numbers.ToArray()));
            }
        }

        foreach (var (f, values, numbers) in lines)
        {
            var planned = !f.Planned ? 0 : (f.Obligation ? 1 : 3) + (f.Created < now ? 1 : 0);
            table.Rows.Add(new object?[]
                {
                    f.Format > 0 ? f.Format - 1 : DBNull.Value,
                    f.Composite, f.Complex, planned, f.Reserved,
                    f.Created == DateTime.MinValue ? string.Empty : f.Created.ToString("dd-MM-yyyy HH:mm", CultureInfo.CurrentCulture),
                    f.Operation == 0 ? DBNull.Value : (object)ShownOperation(f.Operation),
                    f.Name,
                }
                .Concat(values.Select(v => (object?)v))
                .Concat(numbers.Select((v, c) => (object?)Text(v, numberColumns[c])))
                .Append(f.Path).Append(f.ObjectId).ToArray());
        }

        // «ИТОГО» – КАК В ОТЧЁТЕ (решение пользователя, 22.10.2026: есть «Итого» в отчёте – есть и в «Детализации»): сумма каждого числового
        // столбца: известная сумма с «?» при неизвестных слагаемых, только неизвестные – «?»; подпись – в «Поступил».
        table.Columns.Add("__total", typeof(int));
        if (ShowTotal && lines.Count > 0)
        {
            var total = table.NewRow();
            total["Поступил"] = Lang.T("Итого");
            total["__total"] = 1;
            for (var c = 0; c < numberColumns.Count; c++)
            {
                AL.Services.ReportBuild.Check();
                var cells = lines.Select(l => l.Numbers[c]).ToList();
                var sum = cells.Sum(v => v ?? 0m);
                total[numberColumns[c]] = cells.Any(v => v is null)
                    ? (cells.Any(v => v is not null) ? PartialTotalText(sum, numberColumns[c]) : "?")
                    : Text(sum, numberColumns[c]);
            }

            table.Rows.Add(total);
        }

        // «НЕ ПОКАЗЫВАТЬ СТРОКИ И СТОЛБЦЫ С НУЛЕВЫМИ ЗНАЧЕНИЯМИ» (решение пользователя, 18.10.2026): по измерителям и полям труда; склеенные поля
        // и прочие столбцы не трогаются.
        if (HideZeros)
        {
            var numeric = measures.Select(m => m.Short)
                .Concat(extraColumns)
                .Concat(new[] { TraceColumns.SpentColumn, TraceColumns.ConsumedColumn, TraceColumns.LaborColumn }.Where(table.Columns.Contains))
                .Where(c => !glued.Any(g => g.Column == c)).ToList();
            static bool Filled(DataRow r, string c) => r[c] is string s && s.Length > 0;
            // Числовых столбцов нет – строки не прячутся: иначе пропала бы вся «Детализация».
            foreach (var r in table.Rows.Cast<DataRow>().Where(r => numeric.Count > 0 && !numeric.Any(c => Filled(r, c))).ToList())
            {
                AL.Services.ReportBuild.Check();
                table.Rows.Remove(r);
            }

            foreach (var c in numeric.Where(c => !table.Rows.Cast<DataRow>().Any(r => Filled(r, c))))
            {
                AL.Services.ReportBuild.Check();
                table.Columns.Remove(c);
            }
        }

        DetailView = table.DefaultView;
    }

    /// <summary>Столбец склеенного поля: имя поля; занято (другим столбцом или тёзкой из другого раздела) – «Раздел: поле».</summary>
    private static string GluedColumn(DataTable table, TraceField field)
    {
        var name = table.Columns.Contains(field.Name) || field.Name.StartsWith("__", StringComparison.Ordinal)
            ? field.Caption
            : field.Name;
        for (var i = 2; table.Columns.Contains(name); i++)
        {
            AL.Services.ReportBuild.Check();
            name = field.Caption + " " + i;
        }

        table.Columns.Add(name);
        return name;
    }

    /// <summary>Операция для показа – номер с точкой и глагол («3. Разрезать»; решение пользователя, 14.10.2026).</summary>
    internal static string OperationCaption(int operation)
        => operation == 0 ? "–" : ShownOperation(operation) + ". " + OperationVerbs.Title(ShownOperation(operation));
}
