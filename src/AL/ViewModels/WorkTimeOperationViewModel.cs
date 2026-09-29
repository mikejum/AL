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
/// Встроенное окно операции «15. Рабочее время». Ярлыков ТРИ, а не два:
/// «Было» → «Работа выполнена» → «Станет».
///
/// ПОЧЕМУ ТРИ. Труд не задают заново — его ПРИБАВЛЯЮТ: поработал сегодня четыре часа сверх
/// вчерашних шести. Заставлять пользователя складывать в уме и вписывать итог значило бы
/// перекладывать на него счёт и его ошибки. Поэтому вписывается ПОПРАВКА, а Система тут же
/// показывает итог на «Станет» — и записывает ровно то, что человек увидел.
///
/// «БЫЛО» И «СТАНЕТ» — ТОЛЬКО ПРОСМОТР. Вещь эта операция не меняет: ни названия, ни
/// величины, ни структуры. Открывается окно на среднем ярлыке — там единственное поле,
/// которое вообще правится.
///
/// ПОПРАВКА МОЖЕТ БЫТЬ ОТРИЦАТЕЛЬНОЙ (записали лишнего — сняли), но не больше того, что
/// есть: рабочее время не бывает отрицательным.
/// </summary>
public sealed partial class WorkTimeOperationViewModel : ObservableObject, IBeforeAfterOperation
{
    public const string DateFormat = "dd-MM-yyyy HH:mm";
    public const string FRegTime = "Момент регистрации";
    public const string FOpTime = "Момент операции";
    public const string FComment = "Комментарий";

    private const string ViewModeKey = "op:worktime:rows";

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
    private readonly IReadOnlyList<int> _ids;
    private readonly ObjectCatalogFields _catalog;

    /// <summary>ID исходных объектов по порядку строк.</summary>
    private readonly List<int> _sourceIds = new();

    /// <summary>Рабочее время каждого исходного объекта — по нему считается итог.</summary>
    private readonly List<double> _sourceWork = new();

    private DateTime? _latestArrival;
    private bool _sourcePlanned;
    private int _index;

    public WorkTimeOperationViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, IReadOnlyList<int> ids)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
        _ids = ids;
        _catalog = new ObjectCatalogFields(repo, dialog);

        _rowsIsFormMode = UserSettings.Current.GetFormMode(ViewModeKey, fallback: false);
    }

    public IShellHost Shell => _shell;

    public string CommitText => "Увеличить";

    public IReadOnlyList<string> CatalogPropertyColumns => _catalog.PropertyColumns();

    public string HeaderText => "2. " + "Рабочее время";

    public string HelpTopic => "Рабочее время";

    /// <summary>
    /// Открытый ярлык: 0 — «Было», 1 — «Работа выполнена», 2 — «Станет». ОТКРЫВАЕТСЯ НА
    /// СРЕДНЕМ: два других только для просмотра, и начинать с них значило бы заставить
    /// пользователя щёлкать по ярлыку прежде, чем он сможет что-нибудь сделать.
    /// </summary>
    [ObservableProperty]
    private int _activeTab = 1;

    /// <summary>Первоначальное положение объектов (просмотр).</summary>
    public ObservableCollection<SplitPartRowViewModel> BeforeRows { get; } = new();

    /// <summary>Поправка: единственное правимое поле — рабочее время.</summary>
    public ObservableCollection<SplitPartRowViewModel> DeltaRows { get; } = new();

    /// <summary>Итог: «Было» + поправка (просмотр).</summary>
    public ObservableCollection<SplitPartRowViewModel> AfterRows { get; } = new();

    public List<FieldEntry> Fields { get; } = new();

    // ==================== Режим просмотра и текущая строка ====================

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowsIsTableMode))]
    private bool _rowsIsFormMode;

    public bool RowsIsTableMode => !RowsIsFormMode;

    partial void OnRowsIsFormModeChanged(bool value)
    {
        UserSettings.Current.SetFormMode(ViewModeKey, value);
        UserSettings.Current.Save();
    }

    [ObservableProperty]
    private SplitPartRowViewModel? _beforeCurrent;

    [ObservableProperty]
    private SplitPartRowViewModel? _deltaCurrent;

    [ObservableProperty]
    private SplitPartRowViewModel? _afterCurrent;

    public string RowPosition => AfterRows.Count == 0 ? "0 / 0" : $"{_index + 1} / {AfterRows.Count}";

    /// <summary>
    /// ПРИТУХАНИЕ КНОПОК НАВИГАЦИИ: на первой записи недоступны «первая»/«предыдущая», на
    /// последней — «следующая»/«последняя». Правило Системы общее для всех окон (образец —
    /// ReportViewModelBase): кнопка, которой сейчас нечего делать, притухает, а не отвечает
    /// молчанием на нажатие.
    /// </summary>
    private bool CanGoBackRow() => AfterRows.Count > 0 && _index > 0;

    private bool CanGoForwardRow() => AfterRows.Count > 0 && _index < AfterRows.Count - 1;

    /// <summary>Пересчитать доступность кнопок навигации (после перехода и смены набора).</summary>
    private void NotifyNavRow()
    {
        FirstRowCommand.NotifyCanExecuteChanged();
        PrevRowCommand.NotifyCanExecuteChanged();
        NextRowCommand.NotifyCanExecuteChanged();
        LastRowCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanGoBackRow))] private void FirstRow() => Show(0);
    [RelayCommand(CanExecute = nameof(CanGoBackRow))] private void PrevRow() => Show(_index - 1);
    [RelayCommand(CanExecute = nameof(CanGoForwardRow))] private void NextRow() => Show(_index + 1);
    [RelayCommand(CanExecute = nameof(CanGoForwardRow))] private void LastRow() => Show(AfterRows.Count - 1);

    private void Show(int i)
    {
        if (AfterRows.Count == 0)
        {
            BeforeCurrent = DeltaCurrent = AfterCurrent = null;
            OnPropertyChanged(nameof(RowPosition));
            NotifyNavRow();
            return;
        }

        _index = Math.Max(0, Math.Min(i, AfterRows.Count - 1));
        BeforeCurrent = _index < BeforeRows.Count ? BeforeRows[_index] : null;
        DeltaCurrent = _index < DeltaRows.Count ? DeltaRows[_index] : null;
        AfterCurrent = AfterRows[_index];
        OnPropertyChanged(nameof(RowPosition));
        NotifyNavRow();
    }

    // ==================== Загрузка ====================

    public bool Load()
    {
        IReadOnlyList<MergeObjectInfo> infos;
        try
        {
            infos = _repo.GetObjectsInfo(_ids);
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось считать сведения об объектах.\n{ex.Message}");
            return false;
        }

        if (infos.Count == 0)
        {
            _dialog.ShowMessage("Объекты не найдены.");
            return false;
        }

        if (infos.Any(o => !o.Available))
        {
            _dialog.ShowMessage("Один из выбранных объектов выбыл: операция с ним невозможна.");
            return false;
        }

        // ОБЯЗАТЕЛЬСТВО НЕ ПРИНИМАЕМ. Отбор окна выбора его и не показывает, но объект может
        // прийти перетаскиванием — а обещанное отдают в том виде, в каком обещали.
        if (infos.FirstOrDefault(o => o.Obligation) is { } obligation)
        {
            _dialog.ShowMessage(
                $"Объект «{obligation.Name}» – обязательство. Обещанное передаётся в том виде, "
                    + "в котором обещано, и учёт труда по нему не ведётся.");
            return false;
        }

        _sourcePlanned = infos.Any(o => o.Planned);
        _latestArrival = infos.Max(o => o.ArrivalDate);

        BeforeRows.Clear();
        DeltaRows.Clear();
        AfterRows.Clear();
        _sourceIds.Clear();
        _sourceWork.Clear();

        foreach (var info in infos)
        {
            _sourceIds.Add(info.Id);
            _sourceWork.Add(info.WorkTime ?? 0d);

            BeforeRows.Add(MakeRow(info, editableWork: false, work: info.WorkTime ?? 0d));

            // «УВЕЛИЧИВАЕМ НА»: пусто — значит нуль. Числовых полей объекта здесь нет вовсе
            // (их не прибавляют), только рабочее время.
            var delta = MakeRow(info, editableWork: true, work: null);
            delta.WorkField.PropertyChanged += (_, e) => OnDeltaChanged(delta, e);
            DeltaRows.Add(delta);

            AfterRows.Add(MakeRow(info, editableWork: false, work: info.WorkTime ?? 0d));
        }

        BuildCharacteristics();
        Show(0);
        return true;
    }

    /// <summary>
    /// Строка одной стороны. Всё, кроме рабочего времени, — просмотр: операция вещь не
    /// меняет. Числа исходного объекта показываем на всех трёх ярлыках, чтобы было видно,
    /// о каком объекте речь (на «Работа выполнена» они тоже нужны — иначе там стояла бы
    /// строка с одним числом и без примет).
    /// </summary>
    private SplitPartRowViewModel MakeRow(MergeObjectInfo info, bool editableWork, double? work)
    {
        var row = new SplitPartRowViewModel(info.Name, editable: false,
            hasQty: false, hasMass: false, hasSum: false, withFlags: true,
            withWork: true, workEditable: editableWork,
            // «Пл» — разряд объекта: окно его проставляет (см. ниже) и показывает столбцом.
            withPlanned: true, currencyNames: CurrencyNames);
        row.SetFlags(info.Composite, info.Complex);
        // РАЗРЯД («Пл») — тот же расчёт, что во всех списках: у планового объекта «Дата
        // создания» есть СРОК, и прошедший срок означает просрочку. Прежде столбца не было
        // вовсе, и плановый объект в этом окне ничем не отличался от фактического — а
        // операция «Рабочее время» плановых как раз и не допускает.
        row.PlannedStatus = ComplectRow.PlannedCode(
            info.Planned, info.Obligation, info.ArrivalDate ?? DateTime.MaxValue);
        // «Рз» — резервирование (решение пользователя, 12.09.2026): труд резерва не снимает.
        row.Reserved = info.Reserved;
        row.QtyField.Value = FmtInt(info.Quantity);
        row.MassField.Value = FmtDouble(info.Mass);
        row.SumField.Value = FmtMoney(info.Sum);
        row.WorkField.Value = WorkTimeRule.EditText(work);
        row.LastWork = row.WorkField.Value;
        row.SetCatalogProps(_catalog.BuildReadOnlyFields(info.Name));
        return row;
    }

    private void BuildCharacteristics()
    {
        Fields.Clear();

        var now = AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture);
        Fields.Add(RegistrationClock.Track(new FieldEntry { Name = FRegTime, Value = now, IsReadOnly = true }));
        Fields.Add(new FieldEntry
        {
            Name = FOpTime,
            IsDate = true,
            Value = OperationTimeRule.DefaultText(AppClock.Now, _latestArrival, DateFormat, _sourcePlanned)
        });
        Fields.Add(new FieldEntry { Name = FComment, Value = OperationDefaults.For(15, FComment) });

        foreach (var of in _repo.GetOperationFields())
        {
            Fields.Add(new FieldEntry
            {
                Name = of.Name, Value = OperationDefaults.For(15, of.Name),
                SourceFieldId = of.Id, FieldGroup = "operation",
                Suggestions = _repo.GetFieldSuggestions(of.Name, null)
            });
        }

        foreach (var pf in _repo.GetPhaseFields(isExpense: true))
        {
            Fields.Add(new FieldEntry
            {
                Name = AL.Data.PhaseFieldRule.Named(pf.Name, true), Value = OperationDefaults.For(15, pf.Name),
                SourceFieldId = pf.Id,
                FieldGroup = "phaseExpense", Suggestions = _repo.GetFieldSuggestions(pf.Name, true)
            });
        }

        foreach (var pf in _repo.GetPhaseFields(isExpense: false))
        {
            Fields.Add(new FieldEntry
            {
                Name = AL.Data.PhaseFieldRule.Named(pf.Name, false), Value = OperationDefaults.For(15, pf.Name),
                SourceFieldId = pf.Id,
                FieldGroup = "phaseIncome", Suggestions = _repo.GetFieldSuggestions(pf.Name, false)
            });
        }
    }

    // ==================== Поправка → итог ====================

    /// <summary>
    /// Правку поправки проверяем СРАЗУ и сразу же пересчитываем «Станет»: пользователь
    /// должен видеть итог до нажатия, а не узнавать о нём из базы. Неверное значение
    /// возвращается к прежнему — так же, как в остальных окнах Системы.
    /// </summary>
    private void OnDeltaChanged(SplitPartRowViewModel row, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FieldEntry.Value))
        {
            return;
        }

        var i = DeltaRows.IndexOf(row);
        if (i < 0 || i >= _sourceWork.Count)
        {
            return;
        }

        // ПОМЕТКУ ОШИБКИ СНИМАЕМ НА КАЖДОМ ВВОДЕ. Иначе она осталась бы висеть на поле,
        // которое пользователь уже поправил, и следующая проверка «где ошибка» привела бы
        // курсор в верную ячейку.
        row.WorkField.Invalid = false;

        var text = (row.WorkField.Value ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            row.LastWork = string.Empty;
            SetAfter(i, _sourceWork[i]);
            return;
        }

        // Поправка — ЧИСЛО СО ЗНАКОМ (allowNegative): записали лишнего — снимают.
        if (WorkTimeRule.Validate(text, allowNegative: true) is { } err)
        {
            Revert(row, err);
            return;
        }

        var delta = WorkTimeRule.Parse(text) ?? 0d;
        var result = WorkTimeRule.Round(_sourceWork[i] + delta) ?? 0d;

        // НИЖЕ НУЛЯ НЕ ПУСКАЕМ, и говорим, сколько есть: снять больше вложенного нельзя,
        // отрицательного труда не бывает.
        if (result < 0d)
        {
            Revert(row,
                $"Снять больше, чем вложено, нельзя: у объекта {WorkTimeRule.EditText(_sourceWork[i])} "
                    + $"– столько и можно снять.");
            return;
        }

        row.LastWork = row.WorkField.Value ?? string.Empty;
        SetAfter(i, result);
    }

    private void SetAfter(int i, double value)
    {
        if (i < 0 || i >= AfterRows.Count)
        {
            return;
        }

        AfterRows[i].WorkField.Value = WorkTimeRule.EditText(value);
        AfterRows[i].LastWork = AfterRows[i].WorkField.Value;
    }

    /// <summary>
    /// ОШИБОЧНЫЙ ВВОД: сказать, что не так, и вернуть пользователя к набранному числу.
    ///
    /// НАБРАННОЕ НЕ СТИРАЕТСЯ. Прежде сюда возвращалось <c>LastWork</c> — а оно ПУСТО, пока
    /// верного значения ещё не вводили: пользователь получал сообщение и чистую ячейку, и
    /// набирать приходилось с нуля, даже если ошибка была в одном знаке. Теперь текст остаётся,
    /// поле помечается ошибочным, а окно ставит курсор и ВЫДЕЛЯЕТ значение (общий приём
    /// <see cref="AL.Views.EditFlow.FocusInvalid"/>): поправить можно, а можно и набрать поверх.
    ///
    /// «СТАНЕТ» ОТКАТЫВАЕТСЯ к последнему верному: показывать итог, посчитанный по ошибочному
    /// числу, нельзя — это была бы ложь на видном месте.
    /// </summary>
    private void Revert(SplitPartRowViewModel row, string message)
    {
        row.WorkField.Invalid = true;

        var i = DeltaRows.IndexOf(row);
        if (i >= 0 && i < _sourceWork.Count)
        {
            var last = WorkTimeRule.Parse(row.LastWork) ?? 0d;
            SetAfter(i, WorkTimeRule.Round(_sourceWork[i] + last) ?? 0d);
        }

        _dialog.ShowMessage(message);

        // ПОСЛЕ сообщения И ОТЛОЖЕННО. Показ сообщения выносит окно операции из дерева, а по
        // закрытии строит его ЗАНОВО — со своей подпиской, которая встаёт в очередь диспетчера
        // (приоритет Loaded). Позови мы событие прямо здесь, слушателей не было бы ни одного:
        // старое окно уже отписалось, новое ещё не подписалось. Отпускаем поток — и попадаем
        // в уже готовое окно.
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(
            new Action(() => FocusInvalidRequested?.Invoke()),
            System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    /// «Поставьте курсор на ошибочное значение» — окну. Модель о разметке не знает, поиск
    /// помеченного поля делает окно общим механизмом (тот же, что в справочниках).
    /// </summary>
    public event Action? FocusInvalidRequested;

    // ==================== Запись ====================

    // ОШИБКА → КУРСОР НА ОШИБОЧНОЕ ЗНАЧЕНИЕ (общее правило, см. FieldFocus). Всё правимое
    // здесь — поправки и нижняя таблица — живёт на среднем ярлыке, и модель прежде ставит
    // его и нужную запись, а поле называет окну. Пометка Invalid остаётся: ею пользуется
    // и прежний путь окна (EditFlow.FocusInvalid).

    /// <summary>Показать сообщение и попросить курсор в неладное поле среднего ярлыка. Всегда false.</summary>
    private bool Fail(string message, FieldEntry? field)
    {
        ActiveTab = 1;
        return FieldFocus.Fail(_dialog, message, field);
    }

    /// <summary>Поле нижней таблицы по имени (null — нет такого).</summary>
    private FieldEntry? Field(string name)
        => Fields.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    public bool TryCommit()
    {
        // С ЧИСТОГО ЛИСТА: старые пометки «неверно» снимаем (см. InvalidMarks).
        InvalidMarks.Clear(Fields);
        InvalidMarks.ClearRows(BeforeRows);
        InvalidMarks.ClearRows(DeltaRows);
        InvalidMarks.ClearRows(AfterRows);

        string Get(string name) => Field(name)?.Value ?? string.Empty;

        var now = AppClock.Now;
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));

        if (!TryParseDate(Get(FRegTime), out var regDate))
        {
            return Fail("Ошибочный формат «Момента регистрации»: ожидается ДД-ММ-ГГГГ ЧЧ:ММ.", Field(FRegTime));
        }

        if (!TryParseDate(Get(FOpTime), out var opTime))
        {
            return Fail("Ошибочный формат «Момента операции»: ожидается ДД-ММ-ГГГГ ЧЧ:ММ.", Field(FOpTime));
        }

        if (regDate > now)
        {
            return Fail("Момент регистрации не может быть позже текущего момента.", Field(FRegTime));
        }

        // БУДУЩИМ ВРЕМЕНЕМ НЕЛЬЗЯ — но только над ФАКТИЧЕСКИМ объектом. У планового
        // «поступление» это его СРОК, и общее правило Системы («операция не раньше
        // поступления») другого момента ему не позволит; запрети мы и это, плановый объект
        // нельзя было бы выбрать вовсе — при том что окно выбора их показывает.
        // ПЛАНОВЫМ ОБЪЕКТ ОТ ЭТОГО НЕ СТАНОВИТСЯ: разряд наследуется от источника.
        if (opTime > regDate && !_sourcePlanned)
        {
            return Fail(
                "Для рабочего времени не допускаются плановые операции. Укажите момент "
                    + "операции не позже момента регистрации.",
                Field(FOpTime));
        }

        var opField = Field(FOpTime);
        if (!OperationTimeRule.Validate(opTime, _latestArrival, DateFormat, _dialog, _sourcePlanned, regDate, opField))
        {
            // Сообщение правило показало само; курсор на «Момент операции» — общим путём.
            ActiveTab = 1;
            FieldFocus.Request(opField);
            return false;
        }

        var items = new List<WorkTimeInput>();
        var anyChange = false;
        for (var i = 0; i < DeltaRows.Count && i < _sourceIds.Count; i++)
        {
            var text = (DeltaRows[i].WorkField.Value ?? string.Empty).Trim();

            if (WorkTimeRule.Validate(text, allowNegative: true, suffix: $"(запись {i + 1})") is { } err)
            {
                DeltaRows[i].WorkField.Invalid = true;
                Show(i); // форма показывает одну запись — неладную
                return Fail(err, DeltaRows[i].WorkField);
            }

            var delta = WorkTimeRule.Parse(text) ?? 0d;
            var result = WorkTimeRule.Round(_sourceWork[i] + delta) ?? 0d;
            if (result < 0d)
            {
                DeltaRows[i].WorkField.Invalid = true;
                Show(i);
                return Fail(
                    $"Снять больше, чем вложено, нельзя (запись {i + 1}): у объекта "
                        + $"{WorkTimeRule.EditText(_sourceWork[i])}.",
                    DeltaRows[i].WorkField);
            }

            // ОБЪЕКТ, КОТОРОГО НЕ КАСАЛИСЬ, В ОПЕРАЦИЮ НЕ ИДЁТ. Иначе он выбыл бы и
            // народился заново — с новым ID и, если он фактический, с сегодняшней датой
            // создания: остатки на прошедшие даты после этого показывали бы неправду.
            // Выбрали пятерых, вписали одному — работаем с одним.
            if (WorkTimeRule.Units(delta) == 0L)
            {
                continue;
            }

            anyChange = true;
            items.Add(new WorkTimeInput(_sourceIds[i], result));
        }

        // НИ ОДНОЙ ПОПРАВКИ — записывать нечего. Без этой проверки операция выбыла бы и
        // создала бы объекты заново без всякой на то причины, засоряя историю.
        if (!anyChange)
        {
            _dialog.ShowMessage("Рабочее время не изменено: записывать нечего.");
            return false;
        }

        var comment = Get(FComment).Trim();

        try
        {
            _repo.SetWorkTime(items, regDate, opTime, comment.Length == 0 ? null : comment,
                Collect("phaseExpense"), Collect("phaseIncome"), Collect("operation"));
        }
        catch (AutoMergeStructureException ex)
        {
            _dialog.ShowMessage(ex.Message);
            return false;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось записать рабочее время.\n{ex.Message}");
            return false;
        }

        return true;
    }

    private List<PhaseValueData> Collect(string group) => Fields
        .Where(f => f.FieldGroup == group && f.SourceFieldId is not null && !string.IsNullOrWhiteSpace(f.Value))
        .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value!.Trim()))
        .ToList();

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
