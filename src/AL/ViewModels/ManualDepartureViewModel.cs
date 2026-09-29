using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>
/// «Удалить», окно 2 — РУЧНОЙ ВВОД (открывается кнопкой «Удалить» при пустом выборе).
/// Пользователь вписывает название объекта (список из справочника + новое) и одно числовое
/// значение (оно задаёт тип: количество/масса/номинал).
///
/// По «Удалить»:
/// • если такой ФАКТИЧЕСКИЙ объект у субъекта есть — обычное удаление (немедленное или, при
///   будущей дате, плановое — через `DeleteObjectParts`);
/// • если объекта нет и дата операции НЕ будущая — отказ (удалять нечего);
/// • если объекта нет и дата БУДУЩАЯ — объект заводится в справочнике и регистрируется приход
///   ОТРИЦАТЕЛЬНОГО планового объекта (`RegisterPlannedDeparture`) — его затем актуализируют.
/// </summary>
public sealed partial class ManualDepartureViewModel : ObservableObject, IWorkTimeAware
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
    /// СВОЙСТВА НАЗВАНИЯ (Сорт, Марка и прочие поля справочника объектов) — тем же путём, что
    /// и в «Добавить» и «Изменить»: объект здесь описывается целиком, и без свойств описание
    /// неполно (замечено пользователем).
    /// </summary>
    private readonly ObjectCatalogFields _catalog;

    /// <summary>
    /// Свойства названия (Фт, Сч, Вщ): у нового названия их выбирает пользователь, у существующего
    /// они из эталона и заперты (решение пользователя, 11.09.2026).
    /// </summary>
    private readonly ObjectTraitFields _traits = new();

    /// <summary>Названия валют — один запрос на окно.</summary>
    private IReadOnlyCollection<string>? _currencyCache;

    private IReadOnlyCollection<string> CurrencyNames => _currencyCache ??= _repo.GetCurrencyObjectNames();

    /// <summary>Защита от повторного входа при программной правке знака.</summary>
    private bool _adjusting;

    public ManualDepartureViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
    {
        _repo = repo;
        _appState = appState;
        _dialog = dialog;
        _shell = shell;
        _catalog = new ObjectCatalogFields(repo, dialog);
        Build();
    }

    public IShellHost Shell => _shell;

    /// <summary>
    /// Заголовок и кнопка — ПО СМЫСЛУ ЗАПИСИ, как в окне «Удалить» по выбранному объекту
    /// (решение пользователя, 18.09.2026): будущий момент создаёт отрицательный плановый объект.
    /// </summary>
    public string HeaderText => _planned
        ? "2. Удалить: Создать отрицательный плановый объект"
        : "2. Удалить – вписать объект";

    public string CommitText => _planned ? "Создать" : "Удалить";

    /// <summary>Момент операции позже регистрации — плановое выбытие.</summary>
    private bool _planned;

    /// <summary>
    /// У вписанного названия есть фактический объект субъекта в ЕДИНСТВЕННОМ экземпляре
    /// (количество 1): удаляется он только целиком, и в текущем моменте «Количество» заперто
    /// единицей — как в окне по выбранному объекту (решение пользователя, 18.09.2026). В плановом
    /// выбытии величина своя, и поле открыто.
    /// </summary>
    private bool _singleUnit;

    /// <summary>Объект: название (список справочника + новое) и числа (заполняется одно — оно задаёт тип).</summary>
    public ObservableCollection<FieldEntry> ObjectFields { get; } = new();

    /// <inheritdoc />
    public void RefreshWorkTime()
        => WorkRow.Toggle(ObjectFields, UserSettings.Current.ShowWorkTime, AL.Data.WorkTimeRule.Unknown);

    /// <summary>Нижняя таблица: время операции, комментарий, свойства операции и расходной фазы.</summary>
    public ObservableCollection<FieldEntry> Fields { get; } = new();

    private void Build()
    {
        IReadOnlyList<string> names;
        try { names = _repo.GetObjectCatalogNames(); }
        catch { names = Array.Empty<string>(); }

        // СВОЙСТВА НАЗВАНИЯ — Фт, Сч, Вщ — перед названием, как во всех списках объектов. У НОВОГО
        // названия (плановое выбытие не существующего объекта) их задаёт пользователь выпадающим
        // словарём, у существующего они из эталона и заперты (решение пользователя, 11.09.2026).
        foreach (var t in _traits.All)
        {
            ObjectFields.Add(t);
        }

        // Выбранный формат запирает числа — так же, как формат известного названия.
        _traits.FormatChanged += LockMeasure;

        ObjectFields.Add(new FieldEntry { Name = FName, Suggestions = names });

        // СВОЙСТВА НАЗВАНИЯ — СРАЗУ ЗА НАЗВАНИЕМ, ДО ЧИСЕЛ: тот же порядок, что во всех окнах
        // Системы (название, его свойства, числовые измерители). Прежде они шли за числами, и
        // порядок расходился с остальными окнами (замечено пользователем).
        //
        // У существующего названия свойства подставляются из справочника и правке не подлежат
        // (они принадлежат названию, а не объекту); у нового их вписывают здесь же, и запись
        // заведёт название вместе с ними.
        foreach (var f in _catalog.BuildFields(null))
        {
            ObjectFields.Add(f);
        }

        var qtyField = new FieldEntry { Name = FQty };
        var massField = new FieldEntry { Name = FMass };
        var sumField = new FieldEntry { Name = FSum };
        ObjectFields.Add(qtyField);
        ObjectFields.Add(massField);
        ObjectFields.Add(sumField);

        // «Рв» — СПРАВОЧНО и со знаком вопроса, при включённом показе. Объект здесь
        // ОПИСЫВАЕТСЯ вручную, а находится в базе уже при записи: сколько в нём вложенного
        // труда, окну неизвестно. Пустая ячейка означала бы НОЛЬ — неправду.
        if (UserSettings.Current.ShowWorkTime)
        {
            ObjectFields.Add(new FieldEntry
            {
                Name = AL.Data.WorkTimeRule.Column,
                Value = AL.Data.WorkTimeRule.Unknown,
                IsReadOnly = true
            });
        }

        // Число показываем ОТРИЦАТЕЛЬНЫМ (красным), когда время операции больше времени
        // регистрации: это будущее выбытие — будет создан отрицательный плановый объект.
        // Знак меняем и при правке числа, и при правке времени операции.
        qtyField.PropertyChanged += OnSignSourceChanged;
        massField.PropertyChanged += OnSignSourceChanged;
        sumField.PropertyChanged += OnSignSourceChanged;

        var nameField = Field(ObjectFields, FName)!;
        nameField.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.Value))
            {
                // БЕЗ СООБЩЕНИЯ (решение пользователя): свойства известного названия просто
                // восстанавливаются из справочника.
                _catalog.Adjust(nameField.Value, PropertyFields, showMessage: false);

                // Свойства названия — по эталону (у нового открыты), измеритель — по формату.
                _traits.SetEtalonForName(_repo, nameField.Value, CurrencyNames);
                _singleUnit = IsSingleUnit(nameField.Value);
                LockMeasure();
            }
        };

        var now = AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture);
        // Момент регистрации идёт по часам, а от него зависит знак чисел (плановое выбытие =
        // операция позже регистрации) — следим и за ним.
        var regField = RegistrationClock.Track(new FieldEntry { Name = FRegTime, Value = now, IsReadOnly = true });
        regField.PropertyChanged += OnSignSourceChanged;
        Fields.Add(regField);
        var opField = new FieldEntry { Name = FOpTime, IsDate = true, Value = now };
        opField.PropertyChanged += OnSignSourceChanged;
        Fields.Add(opField);
        Fields.Add(new FieldEntry { Name = FComment, Value = OperationDefaults.For(14, FComment) });

        foreach (var of in _repo.GetOperationFields())
        {
            Fields.Add(new FieldEntry
            {
                Name = of.Name,
                Value = OperationDefaults.For(14, of.Name),
                SourceFieldId = of.Id,
                FieldGroup = "operation", Suggestions = _repo.GetFieldSuggestions(of.Name, null)
            });
        }

        foreach (var pf in _repo.GetPhaseFields(isExpense: true))
        {
            Fields.Add(new FieldEntry
            {
                Name = AL.Data.PhaseFieldRule.Named(pf.Name, true),
                Value = OperationDefaults.For(14, pf.Name),
                SourceFieldId = pf.Id,
                FieldGroup = "phaseExpense", Suggestions = _repo.GetFieldSuggestions(pf.Name, true)
            });
        }
    }

    private void OnSignSourceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FieldEntry.Value))
        {
            UpdateSign();
        }
    }

    /// <summary>
    /// Показать вписанное число со знаком МИНУС, если время операции больше времени
    /// регистрации (будущее выбытие → отрицательный плановый объект). Значение в базу уходит
    /// по МОДУЛЮ (см. TryReadNumbers). Красный цвет даёт шаблон «Значение» (NegToRed).
    /// </summary>
    private void UpdateSign()
    {
        if (_adjusting)
        {
            return;
        }

        string? Get(string n) => Fields
            .FirstOrDefault(f => string.Equals(f.Name, n, StringComparison.OrdinalIgnoreCase))?.Value;

        var planned = TryParseDate(Get(FRegTime), out var r)
                      && TryParseDate(Get(FOpTime), out var o) && o > r;

        if (planned != _planned)
        {
            _planned = planned;
            OnPropertyChanged(nameof(HeaderText));
            OnPropertyChanged(nameof(CommitText));

            // Единственная штука: в плановом выбытии «Количество» открыто, в текущем — заперто.
            LockMeasure();
        }

        _adjusting = true;
        try
        {
            foreach (var name in new[] { FQty, FMass, FSum })
            {
                var fld = ObjectFields.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
                if (fld is not null)
                {
                    fld.Value = ApplySign(fld.Value, planned);
                }
            }
        }
        finally
        {
            _adjusting = false;
        }
    }

    private static string ApplySign(string? value, bool negative)
    {
        var t = (value ?? string.Empty).Trim();
        if (t.Length == 0)
        {
            return value ?? string.Empty;
        }

        var isNeg = t.StartsWith("-", StringComparison.Ordinal);
        if (negative && !isNeg)
        {
            return "-" + t;
        }

        if (!negative && isNeg)
        {
            return t.TrimStart('-').Trim();
        }

        return value ?? string.Empty;
    }

    /// <summary>
    /// ИЗМЕРИТЕЛЬ ЗАДАЁТ НАЗВАНИЕ, А НЕ ЧЕЛОВЕК. У объекта числовое свойство ровно одно, и
    /// принадлежит оно названию: «Песок» весят все и всегда. Стоило вписать известное базе
    /// название — два лишних поля запираем и очищаем, оставляя то единственное, которое у
    /// этого названия и бывает (замечено пользователем: окно показывало все три).
    ///
    /// Название НОВОЕ (базе неизвестно) — измерителя ещё нет, и задаёт его здесь человек:
    /// все три поля открыты, а тип определит то, которое он заполнит (см. TryReadNumbers).
    /// </summary>
    private void LockMeasure()
    {
        // Измеритель — формат эталона названия (у валюты денежный) либо выбранный пользователем в
        // строке «Фт» (решение пользователя, 11.09.2026).
        var measure = _traits.Measure;

        for (var i = 0; i < 3; i++)
        {
            var field = ObjectFields.FirstOrDefault(f => string.Equals(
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

            // Единственная штука в текущем моменте удаляется целиком: количество — единица.
            if (!locked && i == 0 && _singleUnit && !_planned)
            {
                locked = true;
                field.Value = "1";
            }

            field.IsReadOnly = locked;
        }
    }

    /// <summary>У субъекта есть фактический объект с этим названием, и он — единственная штука.</summary>
    private bool IsSingleUnit(string? name)
    {
        var n = (name ?? string.Empty).Trim();
        if (n.Length == 0)
        {
            return false;
        }

        try
        {
            if (SubjectId() is not int subjectId || _repo.FindCurrentObjectByName(subjectId, n) is not int id)
            {
                return false;
            }

            var info = _repo.GetObjectsInfo(new[] { id }).FirstOrDefault();
            return info is { Planned: false, Quantity: 1 };
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// ID текущего субъекта — как в «Добавить»: из состояния либо по имени. null — не определён.
    /// </summary>
    private int? SubjectId()
    {
        var subjectObj = _appState.CurrentSubjectId is int sid
            ? (object)sid
            : _repo.FindId("Справочник субъектов", "Имя", _appState.CurrentSubjectName);
        return subjectObj is null ? null : Convert.ToInt32(subjectObj);
    }

    /// <summary>Строки-свойства названия (см. ObjectCatalogFields.Group).</summary>
    private IReadOnlyList<FieldEntry> PropertyFields
        => ObjectFields.Where(f => f.FieldGroup == ObjectCatalogFields.Group).ToList();

    // ==================== ОШИБКА → КУРСОР НА ОШИБОЧНОЕ ЗНАЧЕНИЕ ====================
    //
    // ОБЩЕЕ ПРАВИЛО (решение пользователя, см. FieldFocus): после сообщения курсор встаёт на
    // неладное значение. Обе таблицы окна — формы «Поле/Значение» без ярлыков, так что модели
    // довольно назвать поле; ячейку открывает главное окно (FieldFocusBehavior).

    /// <summary>Показать сообщение и попросить курсор в неладное поле. Всегда false — для «return Fail(…)».</summary>
    private bool Fail(string message, FieldEntry? field) => FieldFocus.Fail(_dialog, message, field);

    /// <summary>Поле набора по имени (null — нет такого).</summary>
    private static FieldEntry? Field(ObservableCollection<FieldEntry> fields, string name)
        => fields.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// ЧИСЛОВОЕ ПОЛЕ, В КОТОРОЕ СТАВИТЬ КУРСОР при ошибке чисел: заполненное (оно и неладно)
    /// либо первое открытое для правки (измеритель названия запирает лишние — см. LockMeasure).
    /// Тот же приём, что в ручном вводе обмена (ManualExchangeViewModel.NumberField).
    /// </summary>
    private FieldEntry? NumberField()
    {
        var numeric = new[] { FQty, FMass, FSum }
            .Select(n => Field(ObjectFields, n))
            .Where(f => f is not null && !f.IsReadOnly)
            .Select(f => f!)
            .ToList();

        return numeric.FirstOrDefault(f => f.Value.Trim().Length > 0) ?? numeric.FirstOrDefault();
    }

    /// <summary>Выполнить операцию. true — окно можно закрыть.</summary>
    public bool TryCommit()
    {
        string GetObj(string n) => Field(ObjectFields, n)?.Value ?? string.Empty;
        string Get(string n) => Field(Fields, n)?.Value ?? string.Empty;

        var name = GetObj(FName).Trim();
        if (name.Length == 0)
        {
            return Fail("Впишите название объекта.", Field(ObjectFields, FName));
        }

        // Ровно одно числовое поле — оно задаёт тип объекта.
        if (!TryReadNumbers(GetObj(FQty), GetObj(FMass), GetObj(FSum), out var typeField, out var magnitude, out var numErr))
        {
            return Fail(numErr!, NumberField());
        }

        if (!TryParseDate(Get(FRegTime), out var regDate))
        {
            return Fail("Неверный формат «Момента регистрации».", Field(Fields, FRegTime));
        }

        if (!TryParseDate(Get(FOpTime), out var opTime))
        {
            return Fail("Ошибочный формат «Момента операции»: ожидается ДД-ММ-ГГГГ ЧЧ:ММ.", Field(Fields, FOpTime));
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

        // ID текущего субъекта — как в «Добавить»: из состояния либо по имени. НЕ 0: у объекта
        // «Субъект» — внешний ключ на «Справочник субъектов», и субъект 0 отклонялся (объект и
        // операция не писались).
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

        // НАЗВАНИЕ ЗАВОДИТСЯ НЕ ЗДЕСЬ, А В САМОЙ ВЕТВИ ПЛАНОВОГО ВЫБЫТИЯ (ниже): запись
        // справочника идёт вне транзакции, и, случись отказ («удалять нечего»), опечатка
        // осталась бы в справочнике навсегда. Удаление существующего объекта в этом и не
        // нуждается — его название в справочнике уже есть.

        try
        {
            // Существует ли фактический тёзка?
            var existing = _repo.FindCurrentObjectByName(subjectId, name);
            if (existing is { } objId)
            {
                // Обычное удаление: немедленное или, при будущей дате, плановое (само решит DeleteObjectParts).
                var part = new MergePartInput(objId, WholeObject: false,
                    TakenQty: typeField == 0 ? (int?)decimal.ToInt32(decimal.Round(magnitude, 0, MidpointRounding.AwayFromZero)) : null,
                    TakenMass: typeField == 1 ? (double?)(double)magnitude : null,
                    TakenSum: typeField == 2 ? (decimal?)magnitude : null);
                _repo.DeleteObjectParts(new[] { part }, regDate, opTime,
                    comment.Length == 0 ? null : comment, phaseValues, operationValues);
                return true;
            }

            // Фактического нет. Удалять нечего, если дата не будущая.
            var now = AppClock.Now;
            now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
            if (opTime <= now)
            {
                // Нет вещи — неладно НАЗВАНИЕ (скорее всего опечатка), как и в ручном вводе
                // обмена (TryResolveParts): будущий момент — второй выход, о нём говорит текст.
                return Fail(
                    $"Объекта «{name}» нет: удалять нечего. Чтобы запланировать выбытие "
                        + $"не существующего объекта, укажите будущий момент операции.",
                    Field(ObjectFields, FName));
            }

            // Будущая дата: заводим объект в справочнике и регистрируем плановое выбытие (−).
            //
            // СНАЧАЛА НАЗВАНИЕ СО СВОЙСТВАМИ. Сама RegisterPlannedDeparture название тоже
            // заведёт, но голым — свойства («Сорт», «Марка» и прочие поля справочника) знает
            // только это окно. У названия, которое в справочнике уже есть, свойства не
            // трогаются: они принадлежат названию, а не объекту.
            //
            // ⚠️ Возврат EnsureRecord — ЗАВЕДЁННОЕ НАЗВАНИЕ, а не отказ. Здесь он не нужен:
            // служит он цене, а цену операции не задают.
            _catalog.EnsureRecord(name, PropertyFields);

            _repo.RegisterPlannedDeparture(subjectId, name, typeField, magnitude, opTime,
                comment.Length == 0 ? null : comment, phaseValues, operationValues, _traits.Values);
            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось выполнить операцию.\n{ex.Message}");
            return false;
        }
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

        // Непустое, но некорректное значение — ошибка (не молчаливый пропуск).
        if (IsBad(qtyText) || IsBad(massText) || IsBad(sumText))
        {
            error = "Числовое значение должно быть положительным числом.";
            return false;
        }

        var count = (haveQty ? 1 : 0) + (haveMass ? 1 : 0) + (haveSum ? 1 : 0);
        if (count == 0)
        {
            error = "Впишите одно числовое значение: количество, массу или номинал.";
            return false;
        }

        if (count > 1)
        {
            error = "Заполните РОВНО одно числовое поле – оно задаёт тип объекта.";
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

        // Значение может быть показано МИНУСОМ (будущее выбытие) — считаем по модулю,
        // поэтому минус не ошибка; ошибка — только нечисловое.
        return !double.TryParse(t.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out _);
    }

    private static bool TryPos(string? text, out double value)
    {
        value = 0;
        var t = (text ?? string.Empty).Trim();
        if (t.Length == 0)
        {
            return false;
        }

        // Величина берётся по МОДУЛЮ: при будущей дате число показано со знаком минус
        // (плановое выбытие), но в базу уходит положительная величина.
        if (double.TryParse(t.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out value)
            && value != 0)
        {
            value = Math.Abs(value);
            return true;
        }

        value = 0;
        return false;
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
