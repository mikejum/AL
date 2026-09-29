using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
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
        Reload();
    }

    public override string Title => "Отчёты пользователя";

    /// <summary>Хост и диалоги — для правки записи через общий TabbedAddPanel (как в справочниках).</summary>
    public IShellHost Shell => _shell;

    public IDialogService Dialogs => _dialog;

    public ObservableCollection<SavedReport> Reports { get; } = new();

    [ObservableProperty]
    private SavedReport? _selected;

    /// <summary>Перечитать список (вызывается при входе в раздел).</summary>
    public void Reload()
    {
        Reports.Clear();

        // ПО НАЗВАНИЮ. Прежде список шёл в порядке записи, и пересохранённый отчёт уезжал в
        // конец — список перестраивался под пользователем без всякой причины. В выпадающем
        // списке настройки те же названия и так стоят по алфавиту.
        foreach (var r in UserSettings.Current.SavedReports
                     .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            Reports.Add(r);
        }

        Selected = Reports.Count > 0 ? Reports[0] : null;
    }

    /// <summary>Сообщение общее для всех кнопок раздела: без выбранного отчёта делать нечего.</summary>
    private const string PickReport = "Выберите отчёт.";

    [RelayCommand]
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

        // Свойства могли исчезнуть с тех пор, как отчёт сохранили: поле удалили из справочника
        // либо его исключили из отчётных (служебная «Цена», «Комментарий» операции). Настройка
        // такое чистит при открытии, а прямой показ настройку не перечитывает — старый отчёт
        // обходил бы запрет. Поэтому проверяем и отправляем пользователя пересохранить отчёт.
        var missing = _setup.MissingCharacteristics(report);
        if (missing.Count > 0)
        {
            _dialog.ShowMessage(
                $"Отчёт «{report.Name}» настроен на свойства, которых больше нет: "
                    + $"{string.Join(", ", missing.Select(m => $"«{m}»"))}. "
                    + "Открываю настройку – проверьте отчёт и сохраните заново.");
            RequestEditSettings?.Invoke(report);
            return;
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
        if (report.UseCost && !string.IsNullOrWhiteSpace(report.ReportStandard) && standard.Length == 0)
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
            _dialog.ShowMessage(
                "В этом отчёте элементы периода стоят и в строках, и в заголовке – так отчёт "
                + "построить нельзя. Откройте его настройку и уберите промежуток из строк или "
                + "из заголовка.");
            return;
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
                    LinkedExpenseCategory: h.LinkedExpenseCategory),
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
            // ИЗМЕРИТЕЛЬ «Рв» — ОБЯЗАТЕЛЬНО И ЗДЕСЬ, по той же причине: забудь его, и
            // сохранённый «в деньгах» отчёт открывался бы двойным щелчком во времени.
            WorkInMoney: report.WorkInMoney,
            UseWorkCost: report.UseWorkCost,
            HideZeroValues: report.HideZeroValues,
            ShowUnset: report.ShowUnset,
            PriceAtPeriodEnd: report.PriceAtPeriodEnd,
            // КОЭФФИЦИЕНТЫ ПЕРЕВОДА — ОБЯЗАТЕЛЬНО И ЗДЕСЬ (тесты пользователя № 3–6, 13.09.2026):
            // забытые, они давали сохранённому отчёту «не считать», и масса штучных с количеством
            // весовых стояли нулями, хотя из настройки тот же отчёт считался верно.
            // С 19.09.2026 – из «Параметров системы», а не из сохранённого отчёта.
            UseFactors: UserSettings.Current.UseFactors,
            FactorAtPeriodEnd: UserSettings.Current.FactorAtPeriodEnd,
            // Мир и прочие иконочные отборы — из сохранённого отчёта (параметр системы убран).
            FilterPlanned: report.PlannedKind(),
            FilterComposite: report.FilterComposite,
            FilterComplex: report.FilterComplex,
            FilterObjectType: report.FilterObjectType,
            FilterReserve: report.FilterReserve,
            FilterQuantity: report.FilterQuantity,
            ExcludeOverdue: report.ExcludeOverdue,
            // Тем же пропуском терялось и «плановые — по моменту операции».
            PlannedByArrival: report.PlannedByArrival,
            UseRegistrationMoment: report.UseRegistrationMoment,
            ReportCurrency: _setup.CurrencyOfStandard(standard),
            ReportCurrencyPrice: standardPrice,
            ReportStandard: standard,
            ExpandRows: report.ExpandRows,
            ColumnHierarchy: CharacteristicKey.Collapse(
                (report.ColumnHierarchy ?? new List<SavedChar>())
                    .Select(h => (new CharacteristicKey(h.Category, h.Name,
                        Resolve(h.FilterValues, -1),
                        h.LinkedExpenseName, LinkedExpenseCategory: h.LinkedExpenseCategory), h.GroupId))),
            TurnoverCumulative: report.TurnoverCumulative);

        // Восстанавливаем сохранённый провал (путь по уровням иерархии) — отчёт открывается на
        // том же уровне, где был сохранён, — и строку поиска. Если субъекта подставили текущего,
        // правим и значение провала на уровне субъекта — иначе провал искал бы прежнего субъекта.
        var drill = report.Path is { Count: > 0 }
            ? report.Path.Select(p => (p.Name, p.Value)).ToList()
            : null;

        // ЗВЕНО ПУТИ У СУБЪЕКТА — ТОТ ЖЕ НОМЕР, что и в списке настройки: путь провала пишется
        // ПО УРОВНЯМ, а склейка хоть и показана одной строкой, но уровней своих не теряет —
        // порядок и число уровней те же, что в сохранённой иерархии.
        // ЗВЕНО ПУТИ У СУБЪЕКТА тоже переводится на того, кто отчёт открыл: и когда в отчёте
        // стои́т подстановка, и когда (в старых отчётах) записано само имя с пометкой «авто».
        var subjectAuto = subjectIndex >= 0
            && (substitute
                || (hierarchyChars[subjectIndex].FilterValues ?? new List<string>())
                    .Any(v => string.Equals(v, CharacteristicKey.CurrentSubjectToken, StringComparison.Ordinal)));

        if (subjectAuto && drill is not null && !string.IsNullOrWhiteSpace(currentSubject)
            && subjectIndex < drill.Count)
        {
            drill[subjectIndex] = (drill[subjectIndex].Name, currentSubject);
        }

        var vm = new BalanceReportViewModel(_repo, _shell, _dialog, pars,
            initialDrill: drill,
            string.IsNullOrEmpty(report.SearchText) ? null : report.SearchText,
            reportName: report.Name);

        // Предел столбцов: сохранённый отчёт мог быть настроен так, что столбцов выходит
        // слишком много (данных с тех пор прибавилось). Окна не открываем — говорим почему.
        if (vm.ColumnOverflow)
        {
            _dialog.ShowMessage(BalanceReportViewModel.ColumnOverflowMessage);
            return;
        }

        // Режим «не показывать нулевые» мог включиться сам (пустых строк/столбцов вышло
        // слишком много) — говорит об этом тот, кто открывает окно.
        if (vm.ZeroModeForced)
        {
            _dialog.ShowMessage(BalanceReportViewModel.ZeroModeForcedMessage);
        }

        _shell.ShowModal(vm);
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

        report.Name = name;
        UserSettings.Current.Save();
        Reload();
        Selected = Reports.FirstOrDefault(r => ReferenceEquals(r, report));
        return true;
    }

    /// <summary>Запрос перехода в настройки отчёта (навигацией к «Остаткам-оборотам»),
    /// предзаполненные выбранным отчётом. Назначается из MainViewModel.</summary>
    public Action<SavedReport>? RequestEditSettings { get; set; }

    /// <summary>Открыть настройки отчёта (предзаполненные) для правки и повторного сохранения.</summary>
    [RelayCommand]
    private void EditSettings(SavedReport? report)
    {
        report ??= Selected;
        if (report is null)
        {
            _dialog.ShowMessage(PickReport);
            return;
        }

        RequestEditSettings?.Invoke(report);
    }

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
}
