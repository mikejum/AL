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
/// Встроенное окно «Удалить объекты из базы» (без ярлыков). Сверху — таблица выбранных
/// объектов и берущихся от них частей (как «Было» в Соединении: количество/масса/сумма
/// правятся; если не менять — берётся целый объект). Снизу — свойства расходной
/// фазы и операции (Время регистрации/операции, Комментарий, поля операции) одной
/// таблицей. По «ОК»: проверка, что объекты в наличии, авто-разделение частей, удаление целых
/// объектов и взятых частей (операция «Удалить», Номер 9).
/// Окно-оверлей пересоздаётся при показе сообщения, поэтому правившуюся ячейку запоминаем
/// (PendingFocusRow/PendingFocusField), а курсор восстанавливаем в OnDeleteLoaded.
/// </summary>
public sealed partial class DeleteOperationViewModel : ObservableObject, IWorkTimeAware
{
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

    /// <summary>Названия справочника — словарь поля «Название» планового выбытия.</summary>
    private IReadOnlyList<string>? _catalogNamesCache;

    private IReadOnlyList<string> CatalogNames
    {
        get
        {
            if (_catalogNamesCache is null)
            {
                try { _catalogNamesCache = _repo.GetObjectCatalogNames(); }
                catch { _catalogNamesCache = Array.Empty<string>(); }
            }

            return _catalogNamesCache;
        }
    }
    private readonly IDialogService _dialog;

    /// <summary>Свойства названия из справочника — общий помощник окон операций.</summary>
    private readonly ObjectCatalogFields _catalog;
    private readonly IShellHost _shell;
    private readonly IReadOnlyList<int> _sourceIds;

    /// <summary>
    /// Самое позднее поступление среди участвующих объектов — для общего правила времени
    /// (<see cref="OperationTimeRule"/>): операция всегда позже поступления объекта.
    /// </summary>
    private DateTime? _latestArrival;
    private bool _sourcePlanned;

    /// <summary>Среди удаляемых объектов есть обязательство (плановый объект с контрагентом).
    /// Спрашивает окно ВЫБОРА, на входе сюда: предупреждать надо до заполнения формы.</summary>
    public bool HasObligation { get; private set; }


    public DeleteOperationViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, IReadOnlyList<int> sourceIds)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
        _sourceIds = sourceIds;
        _catalog = new ObjectCatalogFields(repo, dialog);

        // РЕЖИМ — ПОСЛЕДНИЙ, С КОТОРОГО ВЫШЛИ (тест пользователя № 33, 15.09.2026).
        _beforeIsFormMode = AL.Services.UserSettings.Current.GetFormMode(ViewModeKey, fallback: true);
    }

    private const string ViewModeKey = "op:delete:before";

    partial void OnBeforeIsFormModeChanged(bool value)
    {
        AL.Services.UserSettings.Current.SetFormMode(ViewModeKey, value);
        AL.Services.UserSettings.Current.Save();
    }

    public IShellHost Shell => _shell;

    /// <summary>
    /// ЗАГОЛОВОК ПО ЧИСЛУ ОБЪЕКТОВ И ПО СМЫСЛУ ЗАПИСИ (тест пользователя № 35, 15.09.2026): будущий
    /// момент над фактом не удаляет, а создаёт отрицательный плановый объект — так окно и называется
    /// (с именем действия впереди – решение пользователя, 18.09.2026).
    /// </summary>
    public string HeaderText => "2. " + (BeforeRows.Count == 1
        ? (_plannedDelete ? "Удалить: Создать отрицательный плановый объект" : "Удалить объект из базы")
        : (_plannedDelete ? "Удалить: Создать отрицательные плановые объекты" : "Удалить объекты из базы"));

    /// <summary>Текст кнопки записи: «Удалить», а при плановом удалении — «Создать».</summary>
    public string OkText => _plannedDelete ? "Создать" : "Удалить";

    /// <summary>Будущий момент над фактом: запись создаст отрицательные плановые объекты.</summary>
    private bool _plannedDelete;

    private void NotifyTitle()
    {
        OnPropertyChanged(nameof(HeaderText));
        OnPropertyChanged(nameof(OkText));
    }

    /// <summary>Нижняя таблица «Поле/Значение»: свойства расходной фазы и операции.</summary>
    public List<FieldEntry> Fields { get; } = new();

    /// <summary>Верхняя таблица: выбранные объекты и берущиеся от них части.</summary>
    public ObservableCollection<MergePartRowViewModel> BeforeRows { get; } = new();

    /// <inheritdoc />
    public void RefreshWorkTime()
    {
        var show = AL.Services.UserSettings.Current.ShowWorkTime;
        foreach (var row in BeforeRows)
        {
            row.ShowWorkRow(show);
        }
    }


    // ==================== Верхняя таблица: режим формы и навигация ====================

    /// <summary>Режим «Форма» (по умолчанию): один объект + навигация.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BeforeIsTableMode))]
    private bool _beforeIsFormMode = true;

    public bool BeforeIsTableMode => !BeforeIsFormMode;

    /// <summary>Строка объекта, в ячейку которой нужно вернуть курсор после сообщения (или null).</summary>
    public MergePartRowViewModel? PendingFocusRow { get; private set; }

    /// <summary>Поле, значение которого нужно выделить для повторного ввода (или null).</summary>
    public FieldEntry? PendingFocusField { get; private set; }

    public void ClearPendingFocus()
    {
        PendingFocusRow = null;
        PendingFocusField = null;
    }

    [ObservableProperty]
    private MergePartRowViewModel? _beforeCurrent;

    private int _beforeIndex;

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

    [RelayCommand(CanExecute = nameof(CanGoBackBefore))] private void FirstBefore() => MoveBefore(0);
    [RelayCommand(CanExecute = nameof(CanGoBackBefore))] private void PrevBefore() => MoveBefore(_beforeIndex - 1);
    [RelayCommand(CanExecute = nameof(CanGoForwardBefore))] private void NextBefore() => MoveBefore(_beforeIndex + 1);
    [RelayCommand(CanExecute = nameof(CanGoForwardBefore))] private void LastBefore() => MoveBefore(BeforeRows.Count - 1);


    /// <summary>
    /// Выбросить текущий объект из операции — корзина в панели навигации, та же, что в
    /// «Добавить» и «Изменить» (решение пользователя). На ПОСЛЕДНЕМ объекте притухает:
    /// выбросить его значило бы остаться без операции, а для отказа есть «Назад».
    /// Запись идёт по строкам этой таблицы (не по исходному списку номеров), поэтому выброшенный объект в операцию не попадёт.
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
        NotifyTitle();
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
            _latestArrival = infos.Max(o => o.ArrivalDate);
            _sourcePlanned = infos.Any(o => o.Planned);

            // Среди удаляемых есть ОБЯЗАТЕЛЬСТВО — перед записью предупредим (см. TryCommit).
            HasObligation = infos.Any(o => o.Obligation);
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Ошибка при считывании информации.\n{ex.Message}");
            return false;
        }

        if (infos.Count < 1)
        {
            _dialog.ShowMessage("Не удалось считать информацию об объектах.");
            return false;
        }

        // Общее правило: с уже выбывшими объектами операции запрещены.
        if (infos.Any(o => !o.Available))
        {
            _dialog.ShowMessage("Один из объектов выбыл: операция с ним невозможна.");
            return false;
        }

        Fields.Clear();

        // Порядок: сначала даты, затем комментарий и прочие свойства операции,
        // и только потом свойства фаз.
        var now = AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture);
        // Момент регистрации идёт по часам, и минус в числах зависит от НЕГО тоже (плановое
        // удаление = операция позже регистрации): пока окно открыто, часы могут догнать
        // указанное время операции, и знак обязан смениться вместе с ним.
        var regField = RegistrationClock.Track(new FieldEntry { Name = FRegTime, Value = now , IsReadOnly = true });
        regField.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.Value))
            {
                UpdatePlannedSign();
            }
        };

        Fields.Add(regField);
        var opField = new FieldEntry
        {
            Name = FOpTime, IsDate = true,
            // УДАЛЕНИЕ ПЛАНА — ИСКЛЮЧЕНИЕ ИЗ ОБЩЕГО ПРАВИЛА (по решению пользователя). Прочие
            // операции над плановым объектом происходят не раньше его срока (до срока объекта
            // нет даже в планах), а отказ от плана — действие СЕГОДНЯШНЕЕ: планировали, потом
            // передумали. Поэтому здесь умолчание — «сейчас», и проверка «не раньше поступления»
            // к плановому источнику не применяется (см. вызов Validate ниже).
            Value = OperationTimeRule.DefaultText(AppClock.Now,
                _sourcePlanned ? null : _latestArrival, DateFormat, _sourcePlanned)
        };
        // Плановое удаление (время операции больше регистрации) → показываем числа минусом:
        // будет создан отрицательный плановый объект (плановое выбытие).
        opField.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.Value))
            {
                UpdatePlannedSign();
            }
        };
        Fields.Add(opField);
        Fields.Add(new FieldEntry { Name = FComment, Value = OperationDefaults.For(14, FComment) });
        foreach (var of in _repo.GetOperationFields())
        {
            Fields.Add(new FieldEntry { Name = of.Name, Value = OperationDefaults.For(14, of.Name), SourceFieldId = of.Id, FieldGroup = "operation", Suggestions = _repo.GetFieldSuggestions(of.Name, null) });
        }

        // Свойства расходной фазы.
        foreach (var pf in _repo.GetPhaseFields(isExpense: true))
        {
            Fields.Add(new FieldEntry { Name = AL.Data.PhaseFieldRule.Named(pf.Name, true), Value = OperationDefaults.For(14, pf.Name), SourceFieldId = pf.Id, FieldGroup = "phaseExpense", Suggestions = _repo.GetFieldSuggestions(pf.Name, true) });
        }

        // Верхняя таблица: по строке на каждый выбранный объект.
        BeforeRows.Clear();
        foreach (var info in infos)
        {
            MergePartRowViewModel row = null!;
            row = new MergePartRowViewModel(
                info.Id, info.Name, info.Quantity, info.Mass, info.Sum, null,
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
            row.ReservedInBase = info.Reserved;
            row.Reserved = info.Reserved;

            // ОТРИЦАТЕЛЬНЫЙ плановый объект (плановое выбытие) можно отменить ЧАСТИЧНО:
            // определяющее тип поле остаётся доступным для правки (оно показано минусом),
            // и правка означает, сколько выбытия отменить (|часть| ≤ |целое|). Проверку
            // ведёт MergePartRowViewModel в «отрицательном» режиме (NegativeMode).

            // СВОЙСТВА НАЗВАНИЯ (Сорт, Марка и прочие поля справочника) — ТОЛЬКО ПРОСМОТР, как
            // в «Изменить» и «Разрезать». Прежде окно о них молчало вовсе (замечено
            // пользователем): объект показывался числами и значками, а чем он отличается от
            // тёзки с другим сортом — не сказано. Удаление свойств не меняет, потому и
            // read-only: они принадлежат названию, а не объекту.
            row.SetCatalogProps(_catalog.BuildReadOnlyFields(info.Name));

            // Название правится только в плановом выбытии (см. SetSignedDisplay): список — из
            // справочника, как в ручном вводе. Правка названия снимает обещанную звёздочку «Рз»:
            // резервируется только одноимённый объект.
            row.NameField.Suggestions = CatalogNames;
            row.NameField.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(FieldEntry.Value))
                {
                    UpdateReserveMarks();
                }
            };

            BeforeRows.Add(row);
        }

        UpdatePlannedSign();
        MoveBefore(0);
        return true;
    }

    /// <summary>
    /// Плановое удаление (время операции больше регистрации) → числа фактических объектов
    /// показываем со знаком минуса (будет создан отрицательный плановый объект), а число и
    /// название открываются для правки; возврат к текущему моменту восстанавливает прежнее
    /// (см. MergePartRowViewModel.SetSignedDisplay). Уже отрицательные (плановые) объекты и
    /// так показаны минусом — их флаг не трогаем.
    /// </summary>
    private void UpdatePlannedSign()
    {
        var reg = Fields.FirstOrDefault(f => string.Equals(f.Name, FRegTime, StringComparison.OrdinalIgnoreCase))?.Value;
        var op = Fields.FirstOrDefault(f => string.Equals(f.Name, FOpTime, StringComparison.OrdinalIgnoreCase))?.Value;
        // ПЛАНОВЫЙ ИСТОЧНИК ЗНАКА НЕ МЕНЯЕТ. Отрицательный плановый объект возникает, когда
        // плановым числом удаляют ФАКТИЧЕСКИЙ объект: «этого не станет». Удаление же самого
        // ПЛАНА — отказ от него, никакого отрицательного объекта не появляется (репозиторий
        // так и делает: toPlannedWorld только при фактическом источнике). А момент операции над
        // плановым объектом всегда позже регистрации (его срок в будущем), и без этой оговорки
        // строки показывались бы минусом на ровном месте.
        var planned = !_sourcePlanned
                      && TryParseDate(reg, out var r) && TryParseDate(op, out var o) && o > r;

        _plannedDelete = planned;
        NotifyTitle();

        foreach (var row in BeforeRows)
        {
            // Уже отрицательные (плановые) объекты и так показаны минусом — их не трогаем.
            if (!IsNegativeRow(row))
            {
                row.SetSignedDisplay(planned);
            }
        }

        UpdateReserveMarks();
    }

    /// <summary>
    /// ЗВЁЗДОЧКА ВПЕРЁД СОБЫТИЙ (решение пользователя, 12.09.2026): плановое удаление
    /// ОТКЛАДЫВАЕТ вещь под будущее выбытие, и «Рз» обязан сказать об этом до записи. Момент
    /// снова стал текущим либо плановое выбытие названо иначе — признак возвращается к тому,
    /// что в базе.
    /// </summary>
    private void UpdateReserveMarks()
    {
        foreach (var row in BeforeRows)
        {
            row.Reserved = row.ReservedInBase
                           || (_plannedDelete && row.PlannedStatus == 0 && row.NewName is null);
        }
    }

    /// <summary>Строка — отрицательный плановый объект (плановое выбытие): удаляется целиком.</summary>
    private static bool IsNegativeRow(MergePartRowViewModel row)
        => (row.OrigQty ?? 0) < 0 || (row.OrigMass ?? 0d) < 0d || (row.OrigSum ?? 0m) < 0m;

    // ==================== ОШИБКА → КУРСОР НА ОШИБОЧНОЕ ЗНАЧЕНИЕ ====================
    //
    // ОБЩЕЕ ПРАВИЛО (решение пользователя, см. FieldFocus): после сообщения курсор встаёт на
    // неладное значение. Модель ставит текущую строку (форма показывает одну) и называет
    // поле; ячейку открывает главное окно. Неверный ввод В САМОЙ ЯЧЕЙКЕ верхней таблицы идёт
    // прежним путём (PendingFocusRow/PendingFocusField → RestoreBeforeFocus): он заведён под
    // пересоздание окна при показе сообщения и своё дело делает.

    /// <summary>Показать сообщение и попросить курсор в неладное поле. Всегда false — для «return Fail(…)».</summary>
    private bool Fail(string message, FieldEntry? field) => FieldFocus.Fail(_dialog, message, field);

    /// <summary>Поле нижней таблицы по имени (null — нет такого).</summary>
    private FieldEntry? Field(string name)
        => Fields.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// ЧИСЛОВОЕ ПОЛЕ СТРОКИ, В КОТОРОЕ СТАВИТЬ КУРСОР: названное в сообщении (проверка строки
    /// зовёт поле по имени в «ёлочках»), иначе первое правимое — у отрицательного планового
    /// объекта оно одно и определяет тип.
    /// </summary>
    private static FieldEntry? NumberField(MergePartRowViewModel row, string? message = null)
    {
        if (message is not null)
        {
            if (message.Contains("«Количество»", StringComparison.Ordinal)) return row.QtyField;
            if (message.Contains("«Масса»", StringComparison.Ordinal)) return row.MassField;
            if (message.Contains("«Номинал»", StringComparison.Ordinal)) return row.SumField;
        }

        return new[] { row.QtyField, row.MassField, row.SumField }.FirstOrDefault(f => !f.IsReadOnly);
    }

    /// <summary>Проверить все значения верхней таблицы (для «ОК»).</summary>
    public bool ValidateBeforeInputs()
    {
        foreach (var row in BeforeRows)
        {
            // Проверка строки знает свой режим: часть объекта (≤ целого), отмена планового
            // выбытия (NegativeMode) либо величина нового планового выбытия (без потолка).
            var error = row.ValidateCurrent();
            if (error is not null)
            {
                // Форма показывает один объект — прежде ставим неладный текущим.
                MoveBefore(BeforeRows.IndexOf(row));
                return Fail($"Объект «{row.Name}»: {error}", NumberField(row, error));
            }

            if (!row.ShowNegativeSign || row.NegativeMode)
            {
                continue;
            }

            // НАЗВАНИЕ ПЛАНОВОГО ВЫБЫТИЯ: не пустое и с тем же измерителем, что у объекта —
            // измеритель принадлежит названию, и запись отвергла бы чужой.
            if (row.ValidateName() is { } nameError)
            {
                MoveBefore(BeforeRows.IndexOf(row));
                return Fail($"Объект «{row.Name}»: {nameError}", row.NameField);
            }

            if (row.NewName is { } newName)
            {
                int? measure;
                try { measure = _repo.GetObjectTypeByName(newName, null); }
                catch { measure = null; }

                if (measure is int m && m != row.ObjectType)
                {
                    MoveBefore(BeforeRows.IndexOf(row));
                    return Fail(
                        $"Объект «{newName}» учитывается по полю «{MeasureLabel(m)}», а не "
                            + $"«{MeasureLabel(row.ObjectType)}»: впишите другое название.",
                        row.NameField);
                }
            }
        }

        return true;
    }

    private static string MeasureLabel(int measure) => measure switch
    {
        0 => "Количество",
        1 => "Масса",
        _ => "Номинал"
    };

    private bool _hasInvalidBefore;

    /// <summary>В верхней таблице есть неисправленный неверный ввод (блокирует «ОК»).</summary>
    public bool HasInvalidBefore => _hasInvalidBefore;

    /// <summary>
    /// Неверный ввод в верхней таблице (при любом способе — Enter, клик по «ОК»). Откат и
    /// сообщение откладываются на очередь диспетчера (чтобы не менять источник во время
    /// фиксации правки ячейки). Правившаяся ячейка запоминается: окно пересоздаётся при
    /// показе сообщения, и новое представление вернёт по ней курсор (см. OnDeleteLoaded).
    /// </summary>
    private void ShowRowInvalid(MergePartRowViewModel row, FieldEntry field, Action revert, string message)
    {
        if (_hasInvalidBefore)
        {
            return;
        }

        _hasInvalidBefore = true;
        PendingFocusRow = row;
        PendingFocusField = field;

        System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                revert();
                _dialog.ShowMessage(message);
            }
            finally
            {
                _hasInvalidBefore = false;
            }
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    public bool TryCommit()
    {
        // С ЧИСТОГО ЛИСТА: старые пометки «неверно» снимаем (см. InvalidMarks).
        InvalidMarks.Clear(Fields);
        InvalidMarks.ClearRows(BeforeRows);

        string Get(string n) => Fields
            .FirstOrDefault(f => string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase))?.Value ?? string.Empty;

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

        // Общее правило: операция с объектом всегда позже его поступления. ПЛАНОВЫЙ ИСТОЧНИК —
        // исключение (см. умолчание выше): отказ от плана датируется «сейчас», а не сроком плана.
        var opField = Field(FOpTime);
        if (!OperationTimeRule.Validate(opTime, _sourcePlanned ? null : _latestArrival,
                DateFormat, _dialog, _sourcePlanned, regDate, opField))
        {
            // Сообщение правило показало само; курсор на «Момент операции» — общим путём.
            FieldFocus.Request(opField);
            return false;
        }

        var expensePhaseValues = Fields
            .Where(f => f.FieldGroup == "phaseExpense" && f.SourceFieldId is int && !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value.Trim()))
            .ToList();

        var operationValues = Fields
            .Where(f => f.FieldGroup == "operation" && f.SourceFieldId is int && !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value.Trim()))
            .ToList();

        var comment = Get(FComment).Trim();

        // Проверка всех значений верхней таблицы (в т.ч. недопустимые свойства).
        if (!ValidateBeforeInputs())
        {
            return false;
        }

        // Что удаляется от каждого объекта (целиком или часть). Отрицательные плановые
        // объекты (плановое выбытие) идут ОТДЕЛЬНЫМ путём — отмена плана (CancelNegativePlan),
        // а не обычное удаление: у них своя механика (расход «сейчас» + остаток минусом).
        var parts = new List<MergePartInput>();
        var cancels = new List<(int ObjectId, decimal Magnitude, string Name)>();
        foreach (var row in BeforeRows)
        {
            if (row.NegativeMode)
            {
                var mag = row.CancelMagnitude;
                if (mag <= 0m)
                {
                    MoveBefore(BeforeRows.IndexOf(row));
                    return Fail(
                        $"Укажите, какую часть планового выбытия «{row.Name}» отменить (значение со знаком минус).",
                        NumberField(row));
                }

                cancels.Add((row.ObjectId, mag, row.Name));
                continue;
            }

            if (!row.IsWhole && !row.HasAnyPositive)
            {
                MoveBefore(BeforeRows.IndexOf(row));
                return Fail(
                    $"Укажите, какую часть объекта «{row.Name}» удалить (хотя бы один "
                        + $"показатель должен быть больше нуля).",
                    NumberField(row));
            }

            // Целиком → «взятую часть» НЕ передаём (null): репозиторий возьмёт полную величину.
            // Важно для планового удаления, показанного минусом (значение поля отрицательно, но
            // объект удаляется целиком) — иначе плановому миру ушёл бы нуль/минус. У планового
            // выбытия величина может превышать наличие, а название — быть другим (NewName).
            parts.Add(row.IsWhole
                ? new MergePartInput(row.ObjectId, true, null, null, null, row.NewName)
                : new MergePartInput(row.ObjectId, false, row.TakenQty, row.TakenMass, row.TakenSum, row.NewName));
        }

        if (parts.Count < 1 && cancels.Count < 1)
        {
            _dialog.ShowMessage("Выберите хотя бы один объект для удаления.");
            return false;
        }

        try
        {
            // Отмена плановых выбытий (каждое — своя операция «Удалить»: расход
            // минус-объекта «сейчас», при частичной отмене — остаток снова минусом).
            foreach (var c in cancels)
            {
                _repo.CancelNegativePlan(c.ObjectId, c.Magnitude,
                    comment.Length == 0 ? null : comment, expensePhaseValues, operationValues);
            }

            if (parts.Count > 0)
            {
                _repo.DeleteObjectParts(parts, regDate, opTime,
                    comment.Length == 0 ? null : comment, expensePhaseValues, operationValues);
            }

            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось удалить объекты.\n{ex.Message}");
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

}
