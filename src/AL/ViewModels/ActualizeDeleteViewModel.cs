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
/// Строка сеток окна актуализации планового расхода: только показ (значки + числа),
/// одно числовое поле может быть правимым (плановый расход). Числа хранятся в
/// <see cref="FieldEntry"/> — как в остальных окнах, чтобы столбцы привязывались одинаково.
/// </summary>
public sealed class DeleteActualizeRow : IFieldRow
{
    public DeleteActualizeRow(int objectType, bool composite, bool complex, int futureStatus,
        string name, string qty, string mass, string sum, bool editableField, int typeField,
        string? work = null)
    {
        ObjectType = objectType;
        Composite = composite;
        Complex = complex;
        PlannedStatus = futureStatus;

        NameField = new FieldEntry { Name = "Название", Value = name, IsReadOnly = true };
        QtyField = new FieldEntry { Name = "Количество", Value = qty, IsReadOnly = !(editableField && typeField == 0) };
        MassField = new FieldEntry { Name = "Масса", Value = mass, IsReadOnly = !(editableField && typeField == 1) };
        SumField = new FieldEntry { Name = "Номинал", Value = sum, IsReadOnly = !(editableField && typeField == 2) };

        // РАБОЧЕЕ ВРЕМЯ — СПРАВОЧНО и только для чтения. Значение задаёт окно: где оно
        // известно — число, где нет — знак вопроса (пустая ячейка означала бы ноль).
        WorkField = new FieldEntry
        {
            Name = AL.Data.WorkTimeRule.Column,
            Value = work ?? AL.Data.WorkTimeRule.Unknown,
            IsReadOnly = true
        };

        // Значки формы — свои строки: в таблице они столбцы, а в форме такие же поля.
        FormFields.Add(new FieldEntry { Name = "Фт", IconKind = "ObjectType", IconValue = ObjectType, IsReadOnly = true });
        FormFields.Add(new FieldEntry { Name = "Сч", IconKind = "Composite", IconValue = Composite, IsReadOnly = true });
        FormFields.Add(new FieldEntry { Name = "Вщ", IconKind = "Complex", IconValue = Complex, IsReadOnly = true });
        FormFields.Add(new FieldEntry { Name = "Пл", IconKind = "Future", IconValue = PlannedStatus, IsReadOnly = true });

        // «Рз» — там же, где «Пл» (решение пользователя, 12.09.2026): в форме то же, что в таблице.
        // Резервирование выключено в «Параметрах системы» – строки нет (17.09.2026).
        if (CurrentObjectsViewModel.ReserveEnabled)
        {
            ReserveField = new FieldEntry
            {
                Name = AL.Data.ObjectReserve.ShortName, IconKind = "Reserve", IconValue = false, IsReadOnly = true
            };
            FormFields.Add(ReserveField);
        }
        FormFields.Add(NameField);
        FormFields.Add(QtyField);
        FormFields.Add(MassField);
        FormFields.Add(SumField);
        if (UserSettings.Current.ShowWorkTime)
        {
            FormFields.Add(WorkField);
        }
    }


    /// <summary>
    /// СТРОКИ ФОРМЫ — тот же объект, показанный сверху вниз. Вид «Форма» есть во всех окнах
    /// операций, а у актуализации планового расхода его не было вовсе (замечено пользователем).
    /// Поля ТЕ ЖЕ САМЫЕ, что в столбцах таблицы: правка в одном виде тут же видна в другом.
    ///
    /// Порядок как во всех списках Системы: Тип, Сч, Вщ, Пл, Название, числа, «Рв».
    /// </summary>
    public ObservableCollection<FieldEntry> FormFields { get; } = new();

    /// <summary>«Рв» строки — справочно (см. конструктор).</summary>
    public FieldEntry WorkField { get; }

    /// <summary>0 — штучный, 1 — весовой, 2 — денежный (для значка «Тип»); задаётся явно.</summary>
    public int ObjectType { get; }
    public bool Composite { get; }
    public bool Complex { get; }

    /// <summary>0 — не плановый (пусто), 1 — плановый в срок (серый «Пл»), 2 — просроченный (красный).</summary>
    public int PlannedStatus { get; }

    /// <summary>
    /// ЗАРЕЗЕРВИРОВАН ЛИ ОБЪЕКТ (решение пользователя, 12.09.2026): по нему в таблице рисуется
    /// значок «Рз». Ставит окно; строка формы держится того же значения.
    /// </summary>
    public bool Reserved
    {
        get => _reserved;
        set
        {
            _reserved = value;
            if (ReserveField is not null)
            {
                ReserveField.IconValue = value;
            }
        }
    }

    private bool _reserved;

    /// <summary>Значок «Рз» для формы.</summary>
    public FieldEntry? ReserveField { get; }

    public FieldEntry NameField { get; }
    public FieldEntry QtyField { get; }
    public FieldEntry MassField { get; }
    public FieldEntry SumField { get; }

    /// <summary>Правимое числовое поле строки (тип-определяющее) — или null, если строка только для показа.</summary>
    public FieldEntry? TypeField(int typeField) => typeField switch
    {
        0 => QtyField,
        1 => MassField,
        _ => SumField
    };

    /// <summary>Поле за ячейкой столбца — для общего механизма правки (<see cref="IFieldRow"/>):
    /// зелёная обводка редактируемой ячейки и запрет правки нередактируемых.</summary>
    public FieldEntry? FieldForColumn(string? columnHeader) => columnHeader switch
    {
        "Название" => NameField,
        // КОРОТКИЕ ЗАГОЛОВКИ таблицы («К», «М», «Н») — те же поля: в режиме таблицы столбцы
        // подписаны буквами, в форме остаются полные названия.
        "Количество" or "К" => QtyField,
        "Масса" or "М" => MassField,
        "Номинал" or "Н" => SumField,
        _ => null
    };
}

/// <summary>
/// Встроенное окно «Актуализировать плановый расход» (окно 2 после выбора объекта).
/// По образцу других операций — два ярлыка «Было»/«Станет».
///
/// «Было» — ДВА объекта: плановый расход (отрицательный, ярко-красный, значок «Пл»;
/// число ПРАВИТСЯ — какую часть списать) и фактический тёзка (только показ, без «Пл»),
/// у которого списываемое поле МЕНЯЕТСЯ вслед за плановым (частичная актуализация).
///
/// «Станет» — остатки после актуализации: остаток фактического (то, что было сверх
/// расхода) и/или недосписанный остаток расхода (снова отрицательный плановый). Полное
/// списание — оба объекта исчезают, ярлык пуст.
/// </summary>
public sealed partial class ActualizeDeleteViewModel : ObservableObject
{
    private readonly IReferenceRepository _repo;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;

    private readonly int _planId;
    private readonly int _typeField;      // 0 — количество, 1 — масса, 2 — номинал
    private readonly string _name;

    private readonly decimal _storedMagnitude; // всё запланированное к списанию (положительное)
    private readonly decimal _factAvail;       // наличие фактического тёзки (по типу)
    private readonly bool _composite;
    private readonly bool _complex;

    private DeleteActualizeRow _planRow = null!;
    private DeleteActualizeRow? _factRow;

    private decimal _magnitude;               // текущая списываемая величина (по правке плана)
    private string _lastPlanText = string.Empty;
    private bool _adjusting;

    private ActualizeDeleteViewModel(IReferenceRepository repo, IDialogService dialog, IShellHost shell,
        NegativePlanPreview preview)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;

        _planId = preview.PlanId;
        _typeField = preview.TypeField;
        _name = string.IsNullOrWhiteSpace(preview.Name) ? "без названия" : preview.Name;
        _composite = preview.Composite;
        _complex = preview.Complex;
        HasFactual = preview.HasFactual;

        _storedMagnitude = _typeField switch
        {
            0 => preview.PlanQty ?? 0,
            1 => (decimal)(preview.PlanMass ?? 0d),
            _ => preview.PlanSum ?? 0m
        };

        _factAvail = _typeField switch
        {
            0 => preview.FactQty ?? 0,
            1 => (decimal)(preview.FactMass ?? 0d),
            _ => preview.FactSum ?? 0m
        };

        _magnitude = _storedMagnitude;

        // РЕЖИМ — ПОСЛЕДНИЙ, С КОТОРОГО ВЫШЛИ (тест пользователя № 33, 15.09.2026).
        _isFormMode = AL.Services.UserSettings.Current.GetFormMode(ViewModeKey, fallback: false);
        Build();
    }

    private const string ViewModeKey = "op:actualize-delete";

    /// <summary>
    /// Открыть окно для планового расхода. null — объект не подходит (не плановый расход),
    /// окно открывать не нужно. Нет фактического тёзки — окно открывается, но предупредит
    /// и не даст актуализировать.
    /// </summary>
    public static ActualizeDeleteViewModel? TryCreate(IReferenceRepository repo, IDialogService dialog,
        IShellHost shell, object objectId)
    {
        NegativePlanPreview? preview;
        try
        {
            preview = repo.GetNegativePlanPreview(objectId);
        }
        catch (Exception ex)
        {
            dialog.ShowError($"Не удалось прочитать плановый расход.\n{ex.Message}");
            return null;
        }

        if (preview is null)
        {
            dialog.ShowMessage("Это не плановый расход: актуализировать нечего.");
            return null;
        }

        return new ActualizeDeleteViewModel(repo, dialog, shell, preview);
    }

    public const string DateFormat = "dd-MM-yyyy HH:mm";
    public const string FRegTime = "Момент регистрации";
    public const string FOpTime = "Момент операции";
    public const string FComment = "Комментарий";

    public IShellHost Shell => _shell;

    public string HeaderText => "2. Актуализировать плановый расход";
    public string BeforeHeader => "Было";
    public string AfterHeader => "Станет";
    public string CommitText => "Актуализировать";

    /// <summary>Заголовок секции нижней таблицы.</summary>
    public string FieldsSectionHeader => "Свойства операции и фазы расхода";

    /// <summary>
    /// Нижняя таблица: время операции, комментарий, свойства операции и свойства РАСХОДНОЙ
    /// фазы (у планового расхода приходной фазы нет). Как в окне «Удалить».
    /// </summary>
    public ObservableCollection<FieldEntry> Fields { get; } = new();

    /// <summary>Правимая строка (плановый расход) — по ней окно разрешает правку только её.</summary>
    public DeleteActualizeRow PlanRow => _planRow;

    /// <summary>Название правимого числового поля — для СООБЩЕНИЙ (в них буквы «К»/«М»/«Н»
    /// ничего не скажут). Со столбцами таблицы его не сверяют: правку разрешает
    /// <see cref="FieldEntry.IsReadOnly"/> самой строки.</summary>
    public string EditableHeader => _typeField switch { 0 => "Количество", 1 => "Масса", _ => "Номинал" };

    public ObservableCollection<DeleteActualizeRow> BeforeRows { get; } = new();

    // AfterRows ЗДЕСЬ БОЛЬШЕ НЕТ. Ярлык «Станет» у этой операции пуст всегда — актуализация
    // планового расхода ничего нового не создаёт, — и вместо вечно пустой таблицы объектов
    // окно показывает пустую ФОРМУ (см. ActualizeDeleteView). Коллекция, которую никто не
    // наполнял, только вводила бы в заблуждение.

    /// <summary>Есть ли фактический объект: без него актуализировать нечем.</summary>
    public bool HasFactual { get; }


    // ==================== Вид: таблица / форма ====================

    /// <summary>
    /// ВИД «ФОРМА» (по умолчанию — таблица, как открывалось окно и раньше). Вид «Форма» есть
    /// во всех окнах операций, а у актуализации планового расхода его не было вовсе — нарушение
    /// общего устройства (замечено пользователем).
    /// </summary>
    [ObservableProperty]
    private bool _isFormMode;

    /// <summary>Показывать таблицу (обе строки «Было» разом).</summary>
    public bool ShowsTable => !IsFormMode;

    /// <summary>Показывать форму (поля текущей строки сверху вниз).</summary>
    public bool ShowsForm => IsFormMode;

    partial void OnIsFormModeChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowsTable));
        OnPropertyChanged(nameof(ShowsForm));
        AL.Services.UserSettings.Current.SetFormMode(ViewModeKey, value);
        AL.Services.UserSettings.Current.Save();
        ViewModeChanged?.Invoke();
    }

    /// <summary>«Вид сменился — поставьте курсор в правку» — окну (см. ActualizeDeleteView).</summary>
    public event Action? ViewModeChanged;

    /// <summary>Строка, показанная формой: плановый расход либо фактический тёзка.</summary>
    [ObservableProperty]
    private DeleteActualizeRow? _beforeCurrent;

    private int _beforeIndex;

    /// <summary>Положение в списке строк «Было»: «1 / 2».</summary>
    public string BeforePosition =>
        BeforeRows.Count == 0 ? "0 / 0" : $"{_beforeIndex + 1} / {BeforeRows.Count}";

    /// <summary>
    /// ПРИТУХАНИЕ КНОПОК НАВИГАЦИИ: на первой строке недоступны «первая»/«предыдущая», на
    /// последней — «следующая»/«последняя». Правило Системы общее для всех окон.
    /// </summary>
    private bool CanGoBackBefore() => BeforeRows.Count > 0 && _beforeIndex > 0;

    private bool CanGoForwardBefore() => BeforeRows.Count > 0 && _beforeIndex < BeforeRows.Count - 1;

    private void NotifyNavBefore()
    {
        FirstBeforeCommand.NotifyCanExecuteChanged();
        PrevBeforeCommand.NotifyCanExecuteChanged();
        NextBeforeCommand.NotifyCanExecuteChanged();
        LastBeforeCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanGoBackBefore))] private void FirstBefore() => MoveBefore(0);
    [RelayCommand(CanExecute = nameof(CanGoBackBefore))] private void PrevBefore() => MoveBefore(_beforeIndex - 1);
    [RelayCommand(CanExecute = nameof(CanGoForwardBefore))] private void NextBefore() => MoveBefore(_beforeIndex + 1);
    [RelayCommand(CanExecute = nameof(CanGoForwardBefore))] private void LastBefore() => MoveBefore(BeforeRows.Count - 1);

    private void MoveBefore(int index)
    {
        if (BeforeRows.Count == 0)
        {
            BeforeCurrent = null;
            OnPropertyChanged(nameof(BeforePosition));
            NotifyNavBefore();
            return;
        }

        _beforeIndex = Math.Clamp(index, 0, BeforeRows.Count - 1);
        BeforeCurrent = BeforeRows[_beforeIndex];
        OnPropertyChanged(nameof(BeforePosition));
        NotifyNavBefore();
    }

    [ObservableProperty]
    private int _activeTab;

    private void Build()
    {
        // Плановый расход: отрицательное число (красным), значок «Пл», тип-поле правится.
        _planRow = new DeleteActualizeRow(_typeField, _composite, _complex, futureStatus: 1, _name,
            _typeField == 0 ? Fmt(-_storedMagnitude) : string.Empty,
            _typeField == 1 ? Fmt(-_storedMagnitude) : string.Empty,
            _typeField == 2 ? Fmt(-_storedMagnitude) : string.Empty,
            editableField: true, _typeField);

        // «Рз» (решение пользователя, 12.09.2026): отложена ли вещь под это основание. Значок
        // обязан быть виден и здесь — в форме и в таблице, как в списках объектов.
        var groundReserved = false;
        try
        {
            groundReserved = _repo.GetObjectsInfo(new[] { _planId }).FirstOrDefault()?.Reserved ?? false;
        }
        catch
        {
            // Не прочиталось — значок покажет «свободно»: сведения справочные.
        }

        _planRow.Reserved = groundReserved;

        var typeField = _planRow.TypeField(_typeField)!;
        _lastPlanText = typeField.Value;
        typeField.PropertyChanged += OnPlanFieldChanged;
        BeforeRows.Add(_planRow);

        // Фактический тёзка: списываемое поле = min(расход, наличие); без «Пл».
        if (HasFactual)
        {
            var writeoff = Math.Min(_storedMagnitude, _factAvail);
            _factRow = new DeleteActualizeRow(_typeField, _composite, _complex, futureStatus: 0, _name,
                _typeField == 0 ? Fmt(writeoff) : string.Empty,
                _typeField == 1 ? Fmt(writeoff) : string.Empty,
                _typeField == 2 ? Fmt(writeoff) : string.Empty,
                editableField: false, _typeField);
            // Фактическая строка — ЭТО И ЕСТЬ РЕЗЕРВ, когда основание отложено: актуализация
            // сперва ищет свой резерв и только потом подходящего тёзку (п. 15 ТЗ).
            _factRow.Reserved = groundReserved;
            BeforeRows.Add(_factRow);
        }

        MoveBefore(0);
        BuildBottomFields();
        // «Станет» всегда пустой: все изменения — в «Было» (плановое ↔ фактическое).
    }

    /// <summary>
    /// Нижняя таблица (по образцу окна «Удалить»): время операции (правится), комментарий,
    /// свойства операции и свойства РАСХОДНОЙ фазы. Приходной фазы у планового расхода нет,
    /// поэтому свойства прихода не показываем — их некуда записать.
    /// </summary>
    private void BuildBottomFields()
    {
        Fields.Clear();

        var now = AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture);
        Fields.Add(RegistrationClock.Track(new FieldEntry { Name = FRegTime, Value = now, IsReadOnly = true }));
        Fields.Add(new FieldEntry { Name = FOpTime, IsDate = true, Value = now });
        // Запасной текст — заводской «10 · Комментарий», тот же, которым подставляется запись
        // операции, если окно комментария не дало: иначе поле показывало бы пусто, а в журнал
        // уходило бы «[Актуализировали]» — и пользователь видел бы в журнале не то, что вводил.
        Fields.Add(new FieldEntry { Name = FComment, Value = OperationDefaults.ForComment(10) });

        foreach (var of in _repo.GetOperationFields())
        {
            Fields.Add(new FieldEntry
            {
                Name = of.Name,
                Value = OperationDefaults.For(10, of.Name),
                SourceFieldId = of.Id,
                FieldGroup = "operation", Suggestions = _repo.GetFieldSuggestions(of.Name, null)
            });
        }

        foreach (var pf in _repo.GetPhaseFields(isExpense: true))
        {
            Fields.Add(new FieldEntry
            {
                Name = AL.Data.PhaseFieldRule.Named(pf.Name, true),
                Value = OperationDefaults.For(10, pf.Name),
                SourceFieldId = pf.Id,
                FieldGroup = "phaseExpense", Suggestions = _repo.GetFieldSuggestions(pf.Name, true)
            });
        }
    }

    private void OnPlanFieldChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_adjusting || e.PropertyName != nameof(FieldEntry.Value))
        {
            return;
        }

        // МГНОВЕННО (на каждый ввод — привязка PropertyChanged): при корректном отрицательном
        // значении фактическая строка сразу зеркалит списываемую величину. Мид-тайпинг НЕ
        // ругаемся и НЕ откатываем — окончательная проверка и сообщения при «Актуализировать».
        var field = _planRow.TypeField(_typeField)!;
        if (ValidatePlan((field.Value ?? string.Empty).Trim(), out var magnitude) is null)
        {
            _lastPlanText = field.Value ?? string.Empty;
            _magnitude = magnitude;
            UpdateFact();
        }
    }

    /// <summary>Проверить введённый плановый расход. Возвращает сообщение об ошибке или null.</summary>
    private string? ValidatePlan(string text, out decimal magnitude)
    {
        magnitude = 0m;
        if (string.IsNullOrWhiteSpace(text))
        {
            return "Укажите списываемую величину (отрицательным числом – это расход).";
        }

        var norm = text.Replace(',', '.');
        if (!double.TryParse(norm, NumberStyles.Any, CultureInfo.InvariantCulture, out var v))
        {
            return $"«{EditableHeader}»: введите число.";
        }

        if (_typeField == 0 && Math.Abs(v - Math.Round(v)) > 1e-9)
        {
            return "«Количество» должно быть целым числом.";
        }

        if (v >= 0)
        {
            return "Плановый расход указывается ОТРИЦАТЕЛЬНЫМ числом (со знаком минус).";
        }

        var mag = (decimal)(-v);
        if (mag <= 0m)
        {
            return "Списываемая величина должна быть больше нуля.";
        }

        if (mag > _storedMagnitude + 0.0000001m)
        {
            return $"Нельзя списать больше запланированного ({Fmt(_storedMagnitude)}).";
        }

        magnitude = mag;
        return null;
    }

    /// <summary>
    /// Зеркалирование в фактическую строку: списываемое поле = min(|расход|, наличие).
    /// Фактическую не показываем выше плановой — превышение к актуализации не относится.
    /// </summary>
    private void UpdateFact()
    {
        if (_factRow is null)
        {
            return;
        }

        var writeoff = Math.Min(_magnitude, _factAvail);
        var factField = _factRow.TypeField(_typeField)!;
        _adjusting = true;
        try { factField.Value = Fmt(writeoff); }
        finally { _adjusting = false; }
    }

    /// <summary>Выполнить актуализацию планового расхода. true — окно можно закрыть.</summary>
    public bool TryCommit()
    {
        // С ЧИСТОГО ЛИСТА: старые пометки «неверно» снимаем (см. InvalidMarks).
        InvalidMarks.Clear(Fields);
        InvalidMarks.ClearRows(BeforeRows);

        if (!HasFactual)
        {
            _dialog.ShowMessage($"Нет фактического объекта «{_name}»: актуализировать плановый расход нечем.");
            return false;
        }

        // Проверить текущее значение плана (на случай незафиксированной правки).
        var field = _planRow.TypeField(_typeField)!;
        var err = ValidatePlan((field.Value ?? string.Empty).Trim(), out var magnitude);
        if (err is not null)
        {
            // КУРСОР НА НЕЛАДНОЕ ЧИСЛО (общее правило, см. FieldFocus): плановая строка —
            // первая на ярлыке «Было», и форма должна показывать именно её.
            MoveBefore(0);
            ActiveTab = 0;
            return FieldFocus.Fail(_dialog, err, field);
        }

        _magnitude = magnitude;

        // Нижняя таблица: время операции, комментарий, свойства операции и расходной фазы.
        FieldEntry? Field(string n) => Fields
            .FirstOrDefault(f => string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase));
        string Get(string n) => Field(n)?.Value ?? string.Empty;

        if (!TryParseDate(Get(FOpTime), out var opTime))
        {
            return FieldFocus.Fail(_dialog,
                "Ошибочный формат «Момента операции»: ожидается ДД-ММ-ГГГГ ЧЧ:ММ.", Field(FOpTime));
        }

        // Актуализация не бывает плановой (будущей): время операции не может быть больше
        // времени регистрации. Иначе получилась бы «запланированная актуализация» — бессмыслица.
        if (TryParseDate(Get(FRegTime), out var regDate) && opTime > regDate)
        {
            return FieldFocus.Fail(_dialog,
                "Плановая актуализация запрещена.", Field(FOpTime));
        }

        var comment = Get(FComment).Trim();

        var phaseValues = Fields
            .Where(f => f.FieldGroup == "phaseExpense" && f.SourceFieldId is int && !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value.Trim()))
            .ToList();

        var operationValues = Fields
            .Where(f => f.FieldGroup == "operation" && f.SourceFieldId is int && !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value.Trim()))
            .ToList();

        // Всё запланированное списываем целиком (null → репозиторий возьмёт запланированную
        // величину); иначе — затребованную часть, остаток остаётся плановым.
        decimal? requested = magnitude >= _storedMagnitude ? null : magnitude;

        // НЕ ХВАТАЕТ ФАКТИЧЕСКОГО — СПРАШИВАЕМ (требование пользователя). Спишется столько,
        // сколько есть, а остаток так и останется плановым: узнать об этом человек должен ДО
        // записи, а не по изменившемуся списку после неё.
        //
        // СРАВНИВАЕМ С НАЛИЧИЕМ, А НЕ С ПЛАНОМ. Сознательно уменьшенная в «Было» величина —
        // тоже частичная актуализация, но её задал сам пользователь, и спрашивать его о том,
        // что он только что набрал, незачем.
        if (magnitude > _factAvail + 0.0000001m
            && !_dialog.Confirm("Объектов для полной актуализации недостаточно. Провести частичную?"))
        {
            return false;
        }

        try
        {
            // ДОЛГ ПЕРЕД ЧУЖИМ ГАСИТСЯ КАК СВОЕМУ, только половина контрагента не пишется
            // (извещений о погашении с 07.09.2026 нет — решение пользователя).
            _repo.ActualizeNegativePlan(_planId, out var counterpartyPairMissing, requested,
                opTime, comment.Length == 0 ? null : comment, phaseValues, operationValues);

            // Пара у контрагента не найдена (изменил/удалил): факт получателю всё равно создан —
            // просто сообщаем инициатору.
            if (counterpartyPairMissing)
            {
                _dialog.ShowMessage(
                    "Парный плановый объект у контрагента не найден (возможно, изменён "
                        + "или удалён). Несмотря на это, фактический объект создан: актуализация "
                        + "проведена.");
            }

            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось актуализировать плановый расход.\n{ex.Message}");
            return false;
        }
    }

    private static bool TryParseDate(string? s, out DateTime value)
    {
        if (DateTime.TryParseExact(s, DateFormat, CultureInfo.CurrentCulture, DateTimeStyles.None, out value))
        {
            return true;
        }

        return DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.None, out value);
    }

    /// <summary>Формат числа по типу поля (количество — целое, масса — до 4 знаков, номинал — 0.00).</summary>
    private string Fmt(decimal value) => _typeField switch
    {
        0 => decimal.ToInt32(decimal.Round(value, 0, MidpointRounding.AwayFromZero)).ToString(CultureInfo.CurrentCulture),
        1 => decimal.Round(value, 4, MidpointRounding.AwayFromZero).ToString(CultureInfo.CurrentCulture),
        _ => value.ToString("0.00", CultureInfo.CurrentCulture)
    };
}
