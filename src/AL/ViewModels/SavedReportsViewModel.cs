using System.Collections.ObjectModel;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// «Отчёты пользователя»: список сохранённых пользователем настроек отчёта «Остатки-обороты».
/// «Показать» открывает отчёт (данные считаются на текущий момент; период-пресет
/// пересчитывается), «Удалить» убирает из списка.
/// </summary>
public sealed partial class SavedReportsViewModel : NavItemViewModel
{
    private readonly IReferenceRepository _repo;
    private readonly IShellHost _shell;
    private readonly IDialogService _dialog;
    private readonly IAppState _appState;

    /// <summary>Настройка отчёта — у неё спрашиваем список доступных свойств (см. <see cref="Show"/>).</summary>
    private readonly BalanceReportSetupViewModel _setup;

    public SavedReportsViewModel(IReferenceRepository repo, IShellHost shell, IDialogService dialog,
        IAppState appState, BalanceReportSetupViewModel setup)
    {
        _repo = repo;
        _shell = shell;
        _dialog = dialog;
        _appState = appState;
        _setup = setup;
        Reports.CollectionChanged += (_, _) => RefreshMoveCommands();
        Reload();
    }

    public override string Title => "Отчёты пользователя";

    /// <summary>
    /// ПЕРВОЕ ОКНО «ОСТАТКОВ И ОБОРОТОВ» (решение пользователя, 12.10.2026): пункт меню «3. Остатки и обороты» открывает этот
    /// список, настройка – второе и третье окна, отчёт – четвёртое. Title прежний – ключ настроек и тема Помощи.
    /// </summary>
    public override string HeaderText => AL.Services.Lang.T("1. Отчёты пользователя: Остатки и обороты");   // вид отчётов в заголовке – не путать с «Трассировкой» (13.10.2026)

    /// <summary>Хост и диалоги — для правки записи через общий TabbedAddPanel (как в справочниках).</summary>
    public IShellHost Shell => _shell;

    public IDialogService Dialogs => _dialog;

    public ObservableCollection<SavedReport> Reports { get; } = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand), nameof(MoveDownCommand))]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private SavedReport? _selected;

    public bool HasSelection => Selected is not null;

    /// <summary>
    /// СТРОКА ПОИСКА (решение пользователя, 12.10.2026): в списке – отчёты, в названии которых есть набранное (без учёта
    /// регистра; «ё» и «е» различаются, как и в прочих поисках). Пусто – все.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchText))]
    private string _searchText = string.Empty;

    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);

    partial void OnSearchTextChanged(string value) => Reload();

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    /// <summary>Перечитать список (вызывается при входе в раздел и при наборе в строке поиска).</summary>
    public void Reload()
    {
        // Выделенный остаётся выделенным, если прошёл отбор.
        var keep = Selected;
        Reports.Clear();

        var needle = (SearchText ?? string.Empty).Trim();

        // ПОРЯДОК ПОЛЬЗОВАТЕЛЯ (решение пользователя, 23.10.2026; образец – «4. Трассировка»; прежде – по названию): порядок списка
        // в настройках, номер – Number (у всех, и не прошедших отбор); пересохранённый отчёт остаётся на своём месте (Replace).
        var all = UserSettings.Current.SavedReports.Where(r => !string.IsNullOrWhiteSpace(r.Name)).ToList();
        for (var i = 0; i < all.Count; i++)
        {
            all[i].Number = i + 1;
        }

        foreach (var r in all.Where(r => needle.Length == 0
                                         || r.Name.IndexOf(needle, StringComparison.CurrentCultureIgnoreCase) >= 0))
        {
            Reports.Add(r);
        }

        // САМ СПИСОК НИЧЕГО НЕ ВЫДЕЛЯЕТ (ошибка пользователя, 12.10.2026; тест 236): прежде при входе выделялся первый отчёт, и
        // «Настроить» загружала ЕГО настройки поверх текущих – выбранный, но не сохранённый эталон пропадал. Выделение – только
        // пользователя (оно и помнится между заходами); без него «Настроить» идёт без привязки.
        Selected = keep is not null && Reports.Contains(keep) ? keep : null;
    }

    /// <summary>«ВЫШЕ»/«НИЖЕ» (решение пользователя, 23.10.2026; образец – «4. Трассировка»): порядок отчётов пользователя.</summary>
    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp() => MoveSelected(-1);

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown() => MoveSelected(1);

    private bool CanMoveUp() => Selected is { } row && Reports.IndexOf(row) > 0;
    private bool CanMoveDown() => Selected is { } row && Reports.IndexOf(row) is var i && i >= 0 && i < Reports.Count - 1;
    private void RefreshMoveCommands()
    {
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
    }

    private void MoveSelected(int delta)
    {
        if (Selected is not { } report)
        {
            _dialog.ShowMessage("Выберите отчёт.");
            return;
        }

        if (UserOrder.Move(UserSettings.Current.SavedReports, report, delta))
        {
            UserSettings.Current.Save();
        }

        Reload();
        Selected = Reports.FirstOrDefault(r => ReferenceEquals(r, report)) ?? Selected;
    }

    /// <summary>Перетаскивание (23.10.2026): отчёт <paramref name="dragged"/> брошен на <paramref name="target"/> – встаёт на его место.</summary>
    public void MoveOnto(SavedReport dragged, SavedReport target)
    {
        if (UserOrder.MoveTo(UserSettings.Current.SavedReports, dragged, target))
        {
            UserSettings.Current.Save();
        }

        Reload();
        Selected = Reports.FirstOrDefault(r => ReferenceEquals(r, dragged)) ?? Selected;
    }

    /// <summary>Сообщение общее для всех кнопок раздела: без выбранного отчёта делать нечего.</summary>
    private const string PickReport = "Выберите отчёт.";

    /// <summary>«Показать» без выбранного отчёта притушена (решение пользователя, 21.10.2026); двойной щелчок передаёт отчёт сам.</summary>
    private bool CanShow(SavedReport? report) => report is not null || Selected is not null;

    [RelayCommand(CanExecute = nameof(CanShow))]
    private void Show(SavedReport? report)
    {
        report ??= Selected;
        if (report is null)
        {
            // Молча ничего не делать нельзя: кнопка нажата, а на экране ничего не меняется —
            // это читается как поломка. Так же отвечает и кнопка переименования.
            _dialog.ShowMessage(PickReport);
            return;
        }

        if (Build(report, _shell) is { } vm)
        {
            // Меню не блокируется (решение пользователя, 20.10.2026): отчёт только для просмотра, как смотровые окна; уход по меню его закрывает.
            _shell.ShowModal(vm, blocksMenu: false);
        }
    }

    /// <summary>
    /// ПОСТРОИТЬ СОХРАНЁННЫЙ ОТЧЁТ (вынесено из «Показать» 14.10.2026 – формы строят тем же путём): null – отчёт не построен.
    /// <paramref name="shell"/> – оболочка окна отчёта (у формы – своя: отчёт живёт в половине её окна); <paramref name="quiet"/> –
    /// без сообщений и без перехода в настройку (пересчёт ссылок формы); <paramref name="expand"/> – без строки поиска
    /// (все строки – по ним ссылка формы находит свою строку; раскрыт отчёт всегда).
    /// </summary>
    public BalanceReportViewModel? Build(SavedReport report, IShellHost shell, bool quiet = false, bool expand = false)
    {

        // Свойства могли исчезнуть с тех пор, как отчёт сохранили: поле удалили из справочника
        // либо его исключили из отчётных (служебная «Цена», «Комментарий» операции). Настройка
        // такое чистит при открытии, а прямой показ настройку не перечитывает — старый отчёт
        // обходил бы запрет. Поэтому проверяем и отправляем пользователя пересохранить отчёт.
        var missing = _setup.MissingCharacteristics(report);
        if (missing.Count > 0)
        {
            if (quiet)
            {
                return null;
            }

            _dialog.ShowMessage(
                $"Отчёт «{report.Name}» настроен на свойства, которых больше нет: "
                    + $"{string.Join(", ", missing.Select(m => $"«{m}»"))}. "
                    + "Открываю настройку – проверьте отчёт и сохраните заново.");
            RequestEditSettings?.Invoke(report);
            return null;
        }

        var (from, to) = ResolvePeriod(report);

        // ЭТАЛОН СТОИМОСТИ: цена читается ЗАНОВО, на нужный момент — сохранённая устарела бы
        // вместе с курсом. Нет цены — null, «неизвестна»: пересчитанные ячейки покажут «?»,
        // а отчёт строится. Читаем только когда отчёт показывает «Стоимость».
        // Подбор эталона — общий с настройкой (старые отчёты хранят валюту, а не эталон).
        var standard = _setup.StandardOf(report);

        // Эталон сохранённого отчёта мог перестать быть деньгами (объект удалили, переименовали
        // или сняли «Валюту»). Настройка в таком случае говорит об этом сама, а сюда пользователь
        // приходит МИМО настройки — и молча получил бы отчёт в другой валюте, ничем не отличимый
        // на вид от прежнего. Говорим.
        // ...и только если отчёт вообще показывает стоимость: без неё эталон ни на что не влияет,
        // и предупреждение говорило бы о беде, которой нет.
        if (!quiet && report.UseCost && !string.IsNullOrWhiteSpace(report.ReportStandard) && standard.Length == 0)
        {
            _dialog.ShowMessage(
                $"Объекта «{report.ReportStandard!.Trim()}» больше нет среди денежных – "
                + "стоимость в этом отчёте считается в основной валюте. "
                + "Откройте настройку отчёта и выберите эталон заново, если нужен другой.");
        }

        var standardPrice = report.UseCost
            ? _setup.StandardPriceFor(standard, report.PriceAtPeriodEnd ? to : null)
            : 1m;

        // Субъект по умолчанию — ТЕКУЩИЙ: если отчёт помечен «авто» (пользователь не фиксировал
        // конкретного субъекта), в критерий «Субъект: Имя» подставляем того, кто открывает отчёт.
        // Иначе разные пользователи видели бы отчёт, настроенный на чужого субъекта.
        var currentSubject = _appState.CurrentSubjectName;
        var hierarchyChars = report.Hierarchy ?? new List<SavedChar>();

        // ПРОМЕЖУТОК — ЛИБО В СТРОКАХ, ЛИБО В ЗАГОЛОВКЕ. Настройка добавить их в оба окна не
        // даёт, но отчёт мог быть сохранён ДО этого запрета, а сюда пользователь приходит МИМО
        // настройки. На пересечении квартала (строка) и месяца другого квартала (столбец) лежит
        // отрезок времени, которого не бывает, — такая таблица пуста наполовину и лжёт целиком.
        bool AnyPeriod(IEnumerable<SavedChar> list) => list.Any(h =>
            string.Equals(h.Category, CharacteristicKey.PeriodCategory, StringComparison.Ordinal));

        if (AnyPeriod(hierarchyChars) && AnyPeriod(report.ColumnHierarchy ?? new List<SavedChar>()))
        {
            if (quiet)
            {
                return null;
            }

            _dialog.ShowMessage(
                "В этом отчёте элементы периода стоят и в строках, и в заголовке – так отчёт "
                + "построить нельзя. Откройте его настройку и уберите промежуток из строк или "
                + "из заголовка.");
            return null;
        }
        var subjectIndex = hierarchyChars.FindIndex(h =>
            string.Equals(h.Category, "Субъект", StringComparison.OrdinalIgnoreCase)
            && string.Equals(h.Name, "Имя", StringComparison.OrdinalIgnoreCase));
        var substitute = report.SubjectAuto && subjectIndex >= 0
            && !string.IsNullOrWhiteSpace(currentSubject);

        // ПОДСТАНОВКА «[Текущий субъект]» разрешается ЗДЕСЬ, при построении: в сохранённом отчёте
        // лежит она сама, и потому отчёт один на всех — каждый видит свои данные. Старые отчёты
        // (в них записано само имя, а «авто» помечено флажком) разбираются, как и прежде, по
        // индексу уровня субъекта.
        List<string>? Resolve(IReadOnlyList<string>? values, int idx)
        {
            if (substitute && idx == subjectIndex)
            {
                return new List<string> { currentSubject };
            }

            if (values is not { Count: > 0 })
            {
                return null;
            }

            var list = new List<string>(values.Count);
            foreach (var v in values)
            {
                if (string.Equals(v, CharacteristicKey.CurrentSubjectToken, StringComparison.Ordinal))
                {
                    if (!string.IsNullOrWhiteSpace(currentSubject))
                    {
                        list.Add(currentSubject);
                    }

                    continue;
                }

                list.Add(v);
            }

            return list.Count > 0 ? list : null;
        }

        var hierarchyItems = hierarchyChars.Select((h, idx) =>
            (new CharacteristicKey(h.Category, h.Name, Resolve(h.FilterValues, idx), h.LinkedExpenseName,
                    LinkedExpenseCategory: h.LinkedExpenseCategory, FilterNegated: h.FilterNegated),
                h.GroupId));

        // Склейки — в уровни (тем же переводчиком, что и в настройке: считать их дважды нельзя).
        var hierarchy = CharacteristicKey.Collapse(hierarchyItems);

        var pars = new BalanceReportParams(
            // СУБЪЕКТЫ НЕ ОГРАНИЧИВАЕМ ЗАПРОСОМ — как и при показе из настройки: отчёт строится
            // по всем, а нужного отбирает критерий иерархии «Субъект: Имя = …». Прежде этот путь
            // ещё и резал выборку сохранённым списком субъектов (окно их выбора давно убрано), и
            // один отчёт из двух мест показывал разное.
            new List<int>(),
            from,
            to ?? AppClock.Now,
            report.UseQuantity, report.UseMass, report.UseSum,
            report.UseOpening, report.UseTurnover, report.UseClosing,
            TurnoverNet: !report.TurnoverExpanded,
            ShowIncome: report.TurnoverIncome,
            ShowExpense: report.TurnoverExpense,
            hierarchy,
            HideEmpty: report.HideEmpty,
            HideZeroRows: report.HideZeroRows,
            UseCost: report.UseCost,
            // РАБОЧЕЕ ВРЕМЯ И УЧЁТ ТРУДА В СТОИМОСТИ — ОБЯЗАТЕЛЬНО И ЗДЕСЬ. Это второй, и для
            // пользователя главный, путь открытия отчёта (двойной щелчок по сохранённому):
            // забудь их тут — отчёт открывался бы без столбца, который в нём сохранён.
            UseWorkTime: report.UseWorkTime,
            UseConsumed: report.UseConsumed,
            UseSpent: report.UseSpent,
            // Ов и его измеритель (08.10.2026) – по той же причине, что и «Рв».
            UseWear: report.UseWear,
            UseCostWear: report.UseCostWear,
            // «Прибыль/Убыток» и её единица (11.10.2026) – и здесь, иначе двойной щелчок открывал бы отчёт без неё.
            UseProfit: report.UseProfit,
            ProfitUnit: report.UseProfit ? ProfitUnitOf(report) : null,
            SpentUnit: report.UseSpent ? ProfitUnitOf(report, BalanceReportSetupViewModel.SpentUnitKey) : null,
            ConsumedUnit: report.UseConsumed ? ProfitUnitOf(report, BalanceReportSetupViewModel.ConsumedUnitKey) : null,
            PeriodPreset: report.PeriodPreset,
            UseNameCount: report.UseNameCount,
            UseVolume: report.UseVolume,
            UseLength: report.UseLength,
            UseArea: report.UseArea,
            UserMeasures: report.UserMeasures?.Select(m => new AL.Data.CharacteristicKey(m.Category, m.Name)).ToList(),
            UserUnits: UserUnitsOf(report),
            // ЕДИНИЦЫ ОТЧЁТА (06.10.2026) – и здесь: двойной щелчок по сохранённому строит его в его единицах.
            Units: UnitsOf(report),
            // ИЗМЕРИТЕЛЬ «Рв» — ОБЯЗАТЕЛЬНО И ЗДЕСЬ, по той же причине: забудь его, и
            // сохранённый «в деньгах» отчёт открывался бы двойным щелчком во времени.
            WorkInMoney: report.WorkInMoney,
            UseWorkCost: report.UseWorkCost,
            HideZeroValues: report.HideZeroValues,
            HideEmptyBranches: report.HideEmptyBranches,
            PriceAtPeriodEnd: report.PriceAtPeriodEnd,
            // КОЭФФИЦИЕНТЫ ПЕРЕВОДА — ОБЯЗАТЕЛЬНО И ЗДЕСЬ (тесты пользователя № 3–6, 13.09.2026):
            // забытые, они давали сохранённому отчёту «не считать», и масса штучных с количеством
            // весовых стояли нулями, хотя из настройки тот же отчёт считался верно.
            // Применение коэффициентов и их момент задаются в каждом отчёте.
            UseFactors: report.UseFactors,
            FactorAtPeriodEnd: report.FactorAtPeriodEnd,
            // Мир и прочие иконочные отборы — из сохранённого отчёта (параметр системы убран).
            FilterPlanned: report.PlannedKind(),
            FilterComposite: report.FilterComposite,
            FilterComplex: report.FilterComplex,
            FilterObjectType: report.FilterObjectType,
            FilterReserve: report.FilterReserveCode,
            FilterQuantity: report.FilterQuantity,
            FilterSubjectLink: report.FilterSubjectLink,
            ExcludeOverdue: report.ExcludeOverdue,
            // Тем же пропуском терялось и «плановые — по моменту операции».
            PlannedByArrival: report.PlannedByArrival,
            UseRegistrationMoment: report.UseRegistrationMoment,
            ReportCurrency: _setup.CurrencyOfStandard(standard),
            ReportCurrencyPrice: standardPrice,
            ReportStandard: standard,
            TreeAllExpanded: true,   // отчёт раскрыт (решение пользователя, 21.10.2026)
            ColumnHierarchy: CharacteristicKey.Collapse(
                (report.ColumnHierarchy ?? new List<SavedChar>())
                    .Select(h => (new CharacteristicKey(h.Category, h.Name,
                        Resolve(h.FilterValues, -1),
                        h.LinkedExpenseName, LinkedExpenseCategory: h.LinkedExpenseCategory, FilterNegated: h.FilterNegated), h.GroupId))),
            TurnoverCumulative: report.TurnoverCumulative);

        // Строка поиска сохранённого отчёта – при открытии (пересчёту ссылок форм не нужна).
        BalanceReportViewModel vm;
        try
        {
            vm = new BalanceReportViewModel(_repo, shell, _dialog, pars,
                string.IsNullOrEmpty(report.SearchText) || expand ? null : report.SearchText,
                reportName: report.Name, rememberView: !quiet);
        }
        catch (OperationCanceledException) when (!quiet)
        {
            _dialog.ShowMessage(Lang.T(EscapeCancel.Message));
            return null;
        }

        // Предел столбцов: сохранённый отчёт мог быть настроен так, что столбцов выходит
        // слишком много (данных с тех пор прибавилось). Окна не открываем — говорим почему.
        if (vm.ColumnOverflow)
        {
            if (!quiet)
            {
                _dialog.ShowMessage(BalanceReportViewModel.ColumnOverflowMessage);
            }

            return null;
        }

        // Режим «не показывать нулевые» мог включиться сам (пустых строк/столбцов вышло
        // слишком много) — говорит об этом тот, кто открывает окно.
        if (!quiet && vm.ZeroModeForced)
        {
            _dialog.ShowMessage(BalanceReportViewModel.ZeroModeForcedMessage);
        }

        return vm;
    }

    /// <summary>Применить переименование (вызывается из общей панели правки записи).
    /// Возвращает true при успехе (панель закрывается), false — при ошибке (остаётся открытой).</summary>
    public bool ApplyRename(SavedReport report, string? newName)
    {
        // НОРМАЛИЗУЕМ ТАК ЖЕ, КАК ПРИ СОХРАНЕНИИ: сохранение приводит имя к общему виду
        // (лишние пробелы, первая буква), и «Склад␣␣1», принятое здесь как есть, потом не
        // совпало бы с «Склад 1» — вместо перезаписи вышел бы второй отчёт с тем же именем.
        var name = TextNorm.Normalize(newName ?? string.Empty);
        if (name.Length == 0)
        {
            _dialog.ShowMessage("Название не может быть пустым.");
            return false;
        }

        var list = UserSettings.Current.SavedReports;
        if (list.Any(r => !ReferenceEquals(r, report)
                          && string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            _dialog.ShowMessage($"Отчёт с названием «{name}» уже имеется.");
            return false;
        }

        // ПОРЯДОК СТОЛБЦОВ ХРАНИТСЯ ПОД ИМЕНЕМ ОТЧЁТА — переносим его вместе с именем, иначе
        // отчёт после переименования открывался бы с обычным порядком, а старая запись осталась
        // бы в настройках навсегда.
        MoveColumnOrder(report.Name, name);
        ReportViewMemory.Rename(report.Name, name, ReportViewMemory.BalanceMode, ReportViewMemory.BalanceChart, ReportViewMemory.BalanceChartKind);

        var oldName = report.Name;
        report.Name = name;
        _setup.ReportRenamed(oldName, name);
        UserSettings.Current.Save();
        Reload();
        // Новое имя может перестать подходить строке поиска; переименованная строка должна остаться видимой.
        if (!Reports.Contains(report) && !string.IsNullOrWhiteSpace(SearchText)) SearchText = string.Empty;
        Selected = Reports.FirstOrDefault(r => ReferenceEquals(r, report));
        return true;
    }

    /// <summary>Запрос перехода в настройки отчёта (второе окно «Остатков и оборотов»), предзаполненные выбранным
    /// отчётом и привязанные к нему. Назначается из MainViewModel.</summary>
    public Action<SavedReport>? RequestEditSettings { get; set; }

    /// <summary>Запрос перехода в настройку без привязки к отчёту (назначается из MainViewModel).</summary>
    public Action? RequestUnboundSettings { get; set; }

    /// <summary>
    /// «НАСТРОИТЬ» (решение пользователя, 12.10.2026): при выделенном отчёте – его настройки, в поле «Сохранить отчёт как
    /// пользовательский» – его название; с Ctrl (или без выделенного) – проход дальше без привязки, сохраняют в общем порядке.
    /// </summary>
    public void Configure(bool unbound)
    {
        if (unbound || Selected is not { } report)
        {
            RequestUnboundSettings?.Invoke();
            return;
        }

        RequestEditSettings?.Invoke(report);
    }

    /// <summary>
    /// «ДОБАВИТЬ» (решение пользователя, 12.10.2026): проверить название нового отчёта (как при переименовании). Годное –
    /// нормализованное название, иначе null (сообщение уже показано).
    /// </summary>
    public string? CheckNewName(string? newName)
    {
        var name = TextNorm.Normalize(newName ?? string.Empty);
        if (name.Length == 0)
        {
            _dialog.ShowMessage("Название не может быть пустым.");
            return null;
        }

        if (UserSettings.Current.SavedReports.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            _dialog.ShowMessage($"Отчёт с названием «{name}» уже имеется.");
            return null;
        }

        return name;
    }

    public void StartNew(string name)
    {
        if (CheckNewName(name) is { } accepted)
            SaveNew(_setup.CreateDefaultReport(accepted));
    }

    public void StartCopy(SavedReport source, string name)
    {
        if (CheckNewName(name) is not { } accepted) return;
        name = accepted;
        var copy = source.CopyAs(name);
        ReportViewMemory.Copy(source.Name, name, ReportViewMemory.BalanceMode, ReportViewMemory.BalanceChart, ReportViewMemory.BalanceChartKind);
        if (UserSettings.Current.ColumnWidthsByReport.TryGetValue(ColumnOrderKey(source.Name), out var order))
            UserSettings.Current.ColumnWidthsByReport[ColumnOrderKey(name)] = new Dictionary<string, double>(order);
        SaveNew(copy);
    }

    private void SaveNew(SavedReport report)
    {
        UserSettings.Current.SavedReports.Add(report);
        if (!UserSettings.Current.Save())
            _dialog.ShowMessage(Lang.T("Отчёт сохранён только до конца работы программы: файл настроек недоступен (или не прочитался при запуске). Проверьте папку настроек."));
        Reload();
        Selected = report;
        RequestEditSettings?.Invoke(report);
    }

    internal const string DeleteOneQuestion = "Удалить отчёт «{0}»?";

    /// <summary>Ключ хранения ПОРЯДКА СТОЛБЦОВ отчёта (тот же, что строит окно отчёта).</summary>
    private static string ColumnOrderKey(string name) =>
        "Остатки и обороты · порядок · " + (name ?? string.Empty).Trim().ToUpperInvariant();

    /// <summary>Перенести запомненный порядок столбцов на новое имя отчёта (или удалить).</summary>
    private static void MoveColumnOrder(string? oldName, string? newName)
    {
        var map = UserSettings.Current.ColumnWidthsByReport;
        var from = ColumnOrderKey(oldName ?? string.Empty);
        if (!map.TryGetValue(from, out var order))
        {
            return;
        }

        map.Remove(from);
        if (!string.IsNullOrWhiteSpace(newName))
        {
            map[ColumnOrderKey(newName)] = order;
        }
    }

    [RelayCommand]
    private void Delete(SavedReport? report)
    {
        report ??= Selected;
        if (report is null)
        {
            _dialog.ShowMessage(PickReport);
            return;
        }

        if (!_dialog.Confirm(Lang.F(DeleteOneQuestion, report.Name)))
            return;

        // Заодно убираем запомненный порядок столбцов: отчёта не стало, а запись о нём осталась
        // бы в настройках навсегда — и досталась бы новому отчёту с тем же именем.
        MoveColumnOrder(report.Name, null);

        UserSettings.Current.SavedReports.RemoveAll(r => ReferenceEquals(r, report));
        UserSettings.Current.Save();
        Reload();
    }

    /// <summary>Период отчёта на текущий момент: пресет пересчитывается, произвольный — из дат.</summary>
    private static (DateTime? From, DateTime? To) ResolvePeriod(SavedReport report)
    {
        if (!string.IsNullOrEmpty(report.PeriodPreset)
            && !string.Equals(report.PeriodPreset, BalanceReportSetupViewModel.Custom, StringComparison.Ordinal))
        {
            var (f, t) = BalanceReportSetupViewModel.ComputePresetPeriod(report.PeriodPreset, AppClock.Now);
            return (f, t);
        }

        DateTime? from = null;
        DateTime? to = null;
        if (!string.IsNullOrWhiteSpace(report.DateFrom) && BalanceReportSetupViewModel.TryParse(report.DateFrom, out var fv))
        {
            from = fv;
        }

        if (!string.IsNullOrWhiteSpace(report.DateTo) && BalanceReportSetupViewModel.TryParse(report.DateTo, out var tv))
        {
            to = tv;
        }

        return (from, to);
    }

    /// <summary>Единицы пользовательских измерителей сохранённого отчёта (09.10.2026): по номеру поля; записанная, иначе текущая.</summary>
    private IReadOnlyList<AL.Data.MeasureUnit?> UserUnitsOf(SavedReport report)
    {
        var list = new List<AL.Data.MeasureUnit?>();
        IReadOnlyList<AL.Data.MeasureUnit> units;
        try { units = _repo.GetMeasureUnits(); }
        catch { return list; }

        foreach (var um in report.UserMeasures ?? new List<SavedUserMeasure>())
        {
            if (_repo.UserMeasureKeyOf(new AL.Data.CharacteristicKey(um.Category, um.Name)) is not { } key)
            {
                list.Add(null);
                continue;
            }

            var pick = new ReportUnitPick(AL.Data.Measures.UserOf(key), units);
            pick.SelectById(report.UnitIds is { } ids && ids.TryGetValue(AL.Data.ReportMeasure.Key(pick.Measure), out var id) ? id : null);
            list.Add(pick.Selected?.Unit);
        }

        return list;
    }

    /// <summary>Единицы сохранённого отчёта по коду измерителя: записанная (если ещё есть), иначе текущая (06.10.2026).</summary>
    /// <summary>Единица «Прибыли/Убытка» сохранённого отчёта (ключ «profit»); нет – текущая единица времени.</summary>
    private AL.Data.MeasureUnit? ProfitUnitOf(SavedReport report, string key = BalanceReportSetupViewModel.ProfitUnitKey)
    {
        IReadOnlyList<AL.Data.MeasureUnit> units;
        try { units = _repo.GetMeasureUnits(); }
        catch { return null; }

        var pick = new ReportUnitPick(AL.Data.Measures.Time, units);
        pick.SelectById(report.UnitIds is { } ids && ids.TryGetValue(key, out var id) ? id : null);
        return pick.Selected?.Unit;
    }

    private IReadOnlyDictionary<int, AL.Data.MeasureUnit> UnitsOf(SavedReport report)
    {
        IReadOnlyList<AL.Data.MeasureUnit> units;
        try { units = _repo.GetMeasureUnits(); }
        catch { return new Dictionary<int, AL.Data.MeasureUnit>(); }

        // И «Время» – единица «Трудового времени» (11.10.2026; прежде здесь не читалась).
        return AL.Data.Measures.All.Where(m => !m.IsMoney).Append(AL.Data.Measures.Time)
            .Select(m => new ReportUnitPick(m, units))
            .Select(p =>
            {
                p.SelectById(report.UnitIds is { } ids && ids.TryGetValue(AL.Data.ReportMeasure.Key(p.Measure), out var id) ? id : null);
                return p;
            })
            .Where(p => p.Selected is not null)
            .ToDictionary(p => p.Measure.Code, p => p.Selected!.Unit);
    }
}
