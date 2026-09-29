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
/// Встроенное окно «Разложить объект» (отмена плавки) с ярлыками «Было»/«Стало».
/// «Было» — раскладываемый объект: числа правятся, так задаётся взятая часть.
/// «Стало» — восстановленный объект (взятое минус извлечённое) и извлечённые вещества;
/// правятся название, масса и сумма. Остаток от взятия части не показывается — он не тронут.
///
/// ВСЁ, ЧТО ВЫШЛО ИЗ РАСПЛАВА, УЧИТЫВАЕТСЯ МАССОЙ (правило пользователя): количества у
/// извлечённых веществ нет ни в окне, ни в базе. Массу Система предлагает долей, а у
/// вещества, бывшего в составе штучным, доли нет — её задаёт пользователь, и он же обязан
/// дать такому веществу новое название: болты, сколько бы их ни было, выходят из сплава не
/// болтами.
///
/// Раскладывается объект на ВЕЩЕСТВА своего вещественного состава (операция «Разложить»,
/// Номер 6). Прежняя операция отменяла плавку на один шаг назад — от неё здесь ничего
/// не осталось, кроме чтения свойств самого объекта.
/// </summary>
public sealed partial class DecomposeOperationViewModel : ObservableObject, IWorkTimeAware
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
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    private readonly int _sourceId;

    /// <summary>
    /// ОТЛОЖЕН ЛИ ИСХОДНЫЙ ОБЪЕКТ под основание — для значка «Рз» (решение пользователя,
    /// 12.09.2026, см. ObjectReserve). Читается ОДИН раз: источник в этом окне один.
    /// </summary>
    private bool SourceReserved => _sourceReserved ??=
        _repo.GetObjectsInfo(new[] { _sourceId }).FirstOrDefault()?.Reserved ?? false;

    private bool? _sourceReserved;
    private readonly IReadOnlyList<DecomposePartInput> _substances;

    /// <summary>
    /// ВЕЩЕСТВА ВЗЯТЫХ ШТУК (просьба 10.09.2026). У кучи вопрос «сколько какого вещества» имеет
    /// ответ не «доля от целого», а «состав ТЕХ штук, что уходят», и уходят они по методу
    /// выбытия (ФИФО/ЛИФО). Поэтому список пересчитывается всякий раз, когда меняется взятое
    /// количество; у не-кучи и у однородной кучи он равен пришедшему из окна выбора.
    /// </summary>
    private readonly List<DecomposePartInput> _parts = new();

    /// <summary>На сколько штук пересчитаны <see cref="_parts"/> (−1 — ещё не считали).</summary>
    private int _partsForUnits = -1;

    /// <summary>Массы в <see cref="_parts"/> уже за взятые штуки — долю применять не нужно.</summary>
    private bool _partsByLots;

    private SplitPartRowViewModel? _restored;

    /// <summary>Свойства объекта справочника в «Стало»/«Было» — общий приём.</summary>
    private readonly ObjectCatalogFields _catalog;

    /// <summary>Ключ запоминания режима просмотра между сеансами.</summary>
    private const string ViewModeKey = "op:decompose:parts";

    /// <summary>
    /// Самое позднее поступление среди участвующих объектов — для общего правила времени
    /// (<see cref="OperationTimeRule"/>): операция всегда позже поступления объекта.
    /// </summary>
    private DateTime? _latestArrival;
    private bool _sourcePlanned;


    private SplitSource _source = null!;

    /// <summary>
    /// <paramref name="substances"/> — ВЕСЬ вещественный состав объекта с пометкой, что
    /// выбрано ко извлечению (приходит из окна выбора). Раскладывается объект на весь
    /// состав, иначе у собранного обратно объекта не была бы известна вещественность.
    /// </summary>
    public DecomposeOperationViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, int sourceId, IReadOnlyList<DecomposePartInput> substances)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
        _sourceId = sourceId;
        _substances = substances;
        _parts.AddRange(substances);
        _catalog = new ObjectCatalogFields(repo, dialog);

        // Режим просмотра (таблица/форма) — как пользователь оставил в прошлый раз.
        _partsIsFormMode = UserSettings.Current.GetFormMode(ViewModeKey, fallback: false);
    }

    public IShellHost Shell => _shell;

    /// <summary>
    /// ПОЛЕ «РАБОТА ВЫПОЛНЕНА» (последняя строка нижней таблицы): время, потраченное на само
    /// разложение. Вписанное время достаётся ИЗВЛЕКАЕМЫМ ВЕЩЕСТВАМ (решение пользователя),
    /// а не остатку.
    /// </summary>
    public LabourField Labour { get; } = new();

    /// <inheritdoc />
    public void RefreshWorkTime()
    {
        var show = AL.Services.UserSettings.Current.ShowWorkTime;

        // «Было» — один раскладываемый объект: строка «Рв» появляется вместе со своим
        // значением (см. MergePartRowViewModel.ShowWorkRow).
        foreach (var row in BeforeRows)
        {
            row.ShowWorkRow(show);
        }

        foreach (var row in Parts)
        {
            row.ShowWorkRow(show);
        }

        // «Рв» у выхода разложения — знак вопроса (посчитать его окну нечем, см. метод).
        ShowUnknownWork();

        Labour.SetVisible(show);
    }


    public string HeaderText => "3. " + "Разложить объект";

    /// <summary>Пользовательские столбцы справочника объектов — для столбцов свойств.</summary>
    public IReadOnlyList<string> CatalogPropertyColumns => _catalog.PropertyColumns();

    [ObservableProperty]
    private int _activeTab = 1;

    /// <summary>
    /// Ярлык «Было»: раскладываемый объект. Числа правятся — так задаётся, какую часть
    /// берут. Остаток в окне не показывается: он не тронут, как и при удалении части.
    /// </summary>
    public ObservableCollection<MergePartRowViewModel> BeforeRows { get; } = new();

    /// <summary>
    /// Ярлык «Стало»: восстановленный объект (взятое минус извлечённое) и извлечённые
    /// вещества. Правятся название, МАССА и сумма: всё, что вышло из расплава, учитывается
    /// массой, и у вещества, бывшего штучным, её задаёт пользователь.
    /// </summary>
    public ObservableCollection<SplitPartRowViewModel> Parts { get; } = new();

    /// <summary>
    /// Ярлык «Стало»: свойства фаз и операции (правятся).
    ///
    /// НАБЛЮДАЕМЫЙ СПИСОК, А НЕ ОБЫЧНЫЙ: строка «Работа выполнена» появляется и исчезает,
    /// пока окно открыто (галочка показа рабочего времени, Shift+Ctrl+W). С обычным списком
    /// таблица о добавлении не узнавала.
    /// </summary>
    public ObservableCollection<FieldEntry> Fields { get; } = new();

    // ==================== Режим формы/таблицы и навигация ====================

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PartsIsTableMode))]
    private bool _partsIsFormMode;

    public bool PartsIsTableMode => !PartsIsFormMode;

    /// <summary>Запомнить выбранный режим просмотра — восстановится при следующем открытии.</summary>
    partial void OnPartsIsFormModeChanged(bool value)
    {
        UserSettings.Current.SetFormMode(ViewModeKey, value);
        UserSettings.Current.Save();
    }

    /// <summary>
    /// Подключить свойства справочника к порождаемой строке «Стало»: у нового имени
    /// редактируемы, у существующего — read-only из справочника. Пересчёт по ходу набора
    /// (поле «Название» — с триггером PropertyChanged), синхронно.
    /// </summary>
    private void WireCatalogProps(SplitPartRowViewModel row)
    {
        row.SetCatalogProps(_catalog.BuildFields(row.NameField.Value));
        row.NameField.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.Value))
            {
                _catalog.AdjustCore(row.NameField.Value, row.CatalogProps);
            }
        };
    }

    [ObservableProperty]
    private SplitPartRowViewModel? _partCurrent;

    private int _partIndex;

    // ==================== Навигация по «Было» (как в «Изменить») ====================

    /// <summary>Текущий объект «Было» для режима формы (объект один, но окно единообразно).</summary>
    [ObservableProperty]
    private MergePartRowViewModel? _beforeCurrent;

    private int _beforeIndex;

    public string BeforePosition => BeforeRows.Count == 0 ? "0 / 0" : $"{_beforeIndex + 1} / {BeforeRows.Count}";

    /// <summary>
    /// «БЫЛО» ЗДЕСЬ — ВСЕГДА ОДИН ОБЪЕКТ (раскладываемый), поэтому показывается только ФОРМА,
    /// без переключателя и без навигации: стандарт Системы прост — объект один, значит форма.
    /// Таблица из одной строки ничего не добавляет, а стрелки и счётчик «1 / 1» предлагают
    /// перейти туда, где ничего нет.
    /// </summary>
    public bool BeforeShowsTable => false;

    public bool BeforeShowsForm => true;

    public bool BeforeHasNav => false;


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


    /// <summary>
    /// ПОКАЗАТЬ ЗАПИСЬ, В КОТОРОЙ НАШЛАСЬ ОШИБКА. Нужно только в режиме ФОРМЫ: там на экране
    /// одна запись, и общий возврат курсора (EditFlow.FocusInvalid) ошибочного поля попросту
    /// не находит — оно принадлежит другой, скрытой записи. В таблице видны все сразу, и
    /// делать ничего не надо.
    ///
    /// true — запись переключили: таблицу-форму придётся перепривязать, и курсор ставить
    /// уже после этого.
    /// </summary>
    public bool ShowInvalidRecord()
    {
        if (!PartsIsFormMode)
        {
            return false;
        }

        for (var i = 0; i < Parts.Count; i++)
        {
            if (Parts[i].FormFields.Any(f => f.Invalid))
            {
                if (ReferenceEquals(Parts[i], PartCurrent))
                {
                    return false;   // и так показана
                }

                MovePart(i);
                return true;
            }
        }

        return false;
    }

    /// <summary>Снять пометки ошибок перед новой попыткой записи (зовётся окном в OnOk).
    /// Иначе курсор мог бы вернуться на поле, помеченное прошлой неудачной попыткой.</summary>
    public void ClearInvalid()
    {
        foreach (var p in Parts)
        {
            foreach (var f in p.FormFields)
            {
                f.Invalid = false;
            }
        }
    }

    public string PartPosition => Parts.Count == 0 ? "0 / 0" : $"{_partIndex + 1} / {Parts.Count}";

    /// <summary>
    /// ПРИТУХАНИЕ КНОПОК НАВИГАЦИИ: на первой записи недоступны «первая»/«предыдущая», на
    /// последней — «следующая»/«последняя». Правило Системы общее для всех окон (образец —
    /// ReportViewModelBase): кнопка, которой сейчас нечего делать, притухает, а не отвечает
    /// молчанием на нажатие.
    /// </summary>
    private bool CanGoBackPart() => Parts.Count > 0 && _partIndex > 0;

    private bool CanGoForwardPart() => Parts.Count > 0 && _partIndex < Parts.Count - 1;

    /// <summary>Пересчитать доступность кнопок навигации (после перехода и смены набора).</summary>
    private void NotifyNavPart()
    {
        FirstPartCommand.NotifyCanExecuteChanged();
        PrevPartCommand.NotifyCanExecuteChanged();
        NextPartCommand.NotifyCanExecuteChanged();
        LastPartCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanGoBackPart))] private void FirstPart() => MovePart(0);
    [RelayCommand(CanExecute = nameof(CanGoBackPart))] private void PrevPart() => MovePart(_partIndex - 1);
    [RelayCommand(CanExecute = nameof(CanGoForwardPart))] private void NextPart() => MovePart(_partIndex + 1);
    [RelayCommand(CanExecute = nameof(CanGoForwardPart))] private void LastPart() => MovePart(Parts.Count - 1);

    private void MovePart(int index)
    {
        if (Parts.Count == 0)
        {
            PartCurrent = null;
            OnPropertyChanged(nameof(PartPosition));
            NotifyNavPart();
            return;
        }

        _partIndex = Math.Clamp(index, 0, Parts.Count - 1);
        PartCurrent = Parts[_partIndex];
        OnPropertyChanged(nameof(PartPosition));
        NotifyNavPart();
    }

    public bool Load()
    {
        SplitSource? src;
        try
        {
            src = _repo.GetDecomposeSource(_sourceId);
            _latestArrival = _repo.GetLatestArrival(new[] { _sourceId });
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось считать информацию об объекте.\n{ex.Message}");
            return false;
        }

        if (src is null)
        {
            _dialog.ShowMessage("Объект не найден.");
            return false;
        }

        if (!src.Available)
        {
            _dialog.ShowMessage("Объект выбыл: операция с ним невозможна.");
            return false;
        }

        _source = src;
        _sourcePlanned = src.Planned;

        // Проверок «нашлась ли плавка», «сколько у неё исходных объектов» и «нет ли среди
        // них составных» здесь БОЛЬШЕ НЕТ. Они остались от прежней операции, которая
        // отменяла плавку на один шаг назад. Теперь объект раскладывается на ВЕЩЕСТВА
        // своего вещественного состава: состав уже вычислен и передан из окна выбора,
        // а спуск через составные объекты — законная часть поиска, а не помеха.

        BuildBeforeFields();
        BuildCharacteristics();
        BuildParts();
        MovePart(0);
        MoveBefore(0);
        return true;
    }

    /// <summary>
    /// «Было» — одна строка: раскладываемый объект. Числа правятся, так задаётся взятая
    /// часть. При правке пересчитывается «Стало»: восстановленный объект есть взятое
    /// минус извлечённые вещества.
    /// </summary>
    private void BuildBeforeFields()
    {
        BeforeRows.Clear();

        var row = new MergePartRowViewModel(_sourceId, _source.Name,
            _source.Quantity, _source.Mass, _source.Sum, Recalc,
            // Рабочее время раскладываемого объекта — для столбца «Рв» (только просмотр).
            // Только при включённом показе (см. прочие окна): иначе в форме стояла бы пустая
            // строка «Рабочее время».
            workTime: _source.WorkTime ?? 0d, showWork: AL.Services.UserSettings.Current.ShowWorkTime, currencyNames: CurrencyNames, withPlanned: true);
        row.SetFlags(_source.Composite, _source.Complex);
        row.ForbidCutIfComposite();   // составной при изъятии части не режется
        // «Пл» — разряд объекта: тот же расчёт, что во всех списках (у планового объекта
        // «Дата создания» — это СРОК, и прошедший срок означает просрочку).
        row.PlannedStatus = ComplectRow.PlannedCode(
            _source.Planned, _source.Obligation, _source.Deadline ?? DateTime.MaxValue);
        // «Рз» — резервирование (решение пользователя, 12.09.2026).
        row.Reserved = SourceReserved;
        // Свойства раскладываемого объекта из справочника — только просмотр (общий приём).
        row.SetCatalogProps(_catalog.BuildReadOnlyFields(_source.Name));
        BeforeRows.Add(row);
    }

    private void BuildCharacteristics()
    {
        Fields.Clear();

        // Порядок: сначала даты, затем комментарий и прочие свойства операции,
        // и только потом свойства фаз.
        var now = AppClock.Now.ToString(DateFormat, CultureInfo.CurrentCulture);
        Fields.Add(RegistrationClock.Track(new FieldEntry { Name = FRegTime, Value = now , IsReadOnly = true }));
        Fields.Add(new FieldEntry
        {
            Name = FOpTime, IsDate = true,
            Value = OperationTimeRule.DefaultText(AppClock.Now, _latestArrival, DateFormat, _sourcePlanned)
        });
        Fields.Add(new FieldEntry { Name = FComment, Value = OperationDefaults.For(8, FComment) });
        foreach (var of in _repo.GetOperationFields())
        {
            Fields.Add(new FieldEntry { Name = of.Name, Value = OperationDefaults.For(8, of.Name), SourceFieldId = of.Id, FieldGroup = "operation", Suggestions = _repo.GetFieldSuggestions(of.Name, null) });
        }

        foreach (var pf in _repo.GetPhaseFields(isExpense: true))
        {
            Fields.Add(new FieldEntry { Name = AL.Data.PhaseFieldRule.Named(pf.Name, true), Value = OperationDefaults.For(8, pf.Name), SourceFieldId = pf.Id, FieldGroup = "phaseExpense", Suggestions = _repo.GetFieldSuggestions(pf.Name, true) });
        }

        foreach (var pf in _repo.GetPhaseFields(isExpense: false))
        {
            Fields.Add(new FieldEntry { Name = AL.Data.PhaseFieldRule.Named(pf.Name, false), Value = OperationDefaults.For(8, pf.Name), SourceFieldId = pf.Id, FieldGroup = "phaseIncome", Suggestions = _repo.GetFieldSuggestions(pf.Name, false) });
        }

        // «РАБОТА ВЫПОЛНЕНА» — ПОСЛЕДНЕЙ СТРОКОЙ, за свойствами фаз: это число самой операции,
        // а не характеристика (ни группы, ни номера справочного поля у него нет, поэтому
        // в сбор значений фаз и операции оно не попадёт).
        Labour.AddTo(Fields);
    }

    /// <summary>
    /// «Стало»: сначала восстановленный объект, затем извлечённые вещества. Правятся
    /// название, масса и сумма: всё, что вышло из расплава, учитывается МАССОЙ, и у
    /// вещества, бывшего в составе штучным, вычислить её не из чего — задаёт пользователь.
    /// </summary>
    private void BuildParts()
    {
        Parts.Clear();

        // Объект после извлечения. Показывается НЕ ВСЕГДА:
        // — извлекают всё → не остаётся ничего, строки нет;
        // — остаётся одно вещество → остаток и есть это вещество, под его именем;
        // — остаётся несколько → они собираются обратно в объект под прежним именем.
        var rest = _parts.Where(v => !v.Chosen).ToList();
        _restored = null;

        // Имена справочника для выпадающего списка редактируемых названий (общий механизм) —
        // читаем один раз на построение, а не на каждую строку.
        var nameSuggestions = _repo.GetObjectCatalogNames();

        if (rest.Count > 0)
        {
            // ОСТАТОК — ТОЖЕ ВЫХОД ОПЕРАЦИИ, и учитывается он МАССОЙ, как и извлечённое
            // (правило пользователя). Остаток из НЕСКОЛЬКИХ веществ сплавляется в один сложный
            // элементарный объект; остаток из ОДНОГО вещества — само это вещество, но и оно
            // выходит из расплава массой. Поэтому масса редактируема в обоих случаях:
            // предзаполняется массой оставшихся весовых как нижней границей, а вклад штучных
            // (массы у них нет) добавляет пользователь.
            var restIsBlob = rest.Count > 1;
            // У СОСТАВНОГО ИСТОЧНИКА прежнего названия остатку не предлагаем: остаток-сплав
            // элементарный, а название закреплено за составным (решение пользователя, 11.09.2026).
            var restName = rest.Count == 1 ? rest[0].Name : (_source.Composite ? string.Empty : _source.Name);
            _restored = new SplitPartRowViewModel(restName, editable: true,
                hasQty: false, hasMass: true, hasSum: false, withFlags: true,
                nameSuggestions: nameSuggestions,
                // «Рв» — СПРАВОЧНО и со знаком вопроса (см. ниже, ShowUnknownWork).
                withWork: AL.Services.UserSettings.Current.ShowWorkTime, workEditable: false, currencyNames: CurrencyNames, withPlanned: true);
            // ПРИЗНАКИ — ТЕ, ЧТО БУДУТ ЗАПИСАНЫ. Остаток из нескольких веществ сплавляется, а
            // сплав — сложный ЭЛЕМЕНТАРНЫЙ объект (так его и пишет репозиторий); остаток из
            // одного вещества — само вещество, у него признаков нет. Прежде окно показывало
            // остатку признаки ИСХОДНОГО объекта, и у составного источника «Стало» обещало
            // составной остаток, которого в базе не появлялось.
            _restored.SetFlags(false, restIsBlob);
            // «Пл» — разряд объекта: тот же расчёт, что во всех списках Системы.
            _restored.PlannedStatus = ComplectRow.PlannedCode(_source.Planned, _source.Obligation, _source.Deadline ?? DateTime.MaxValue);
            // «Рз» — резервирование (решение пользователя, 12.09.2026).
            _restored.Reserved = SourceReserved;
            WireCatalogProps(_restored);
            Parts.Add(_restored);
        }

        // ИЗВЛЕЧЁННЫЕ ВЕЩЕСТВА — ВСЕГДА ВЕСОВЫЕ (правило пользователя): разложение есть
        // расплав, и вышедшее из сплава учитывается массой, а не штуками. Поэтому количество
        // у этих строк не показывается вовсе, а МАССА РЕДАКТИРУЕМА: у вещества, бывшего в
        // составе штучным, вычислить её не из чего (доля считается по массе, а массы у него
        // нет) — её задаёт пользователь.
        foreach (var v in _parts.Where(v => v.Chosen))
        {
            // Номинал вещества — только для чтения (правило: штучные/весовые объекты нельзя
            // превращать в денежные — вручную задать номинал у физического вещества нельзя).
            // Значение по-прежнему заполняется распределением из исходного объекта (у сложного
            // объекта, а он всегда неденежный, номинала нет — то есть 0).
            var row = new SplitPartRowViewModel(v.Name, editable: true,
                hasQty: false, hasMass: true, hasSum: false, withFlags: true,
                nameSuggestions: nameSuggestions,
                // «Рв» — СПРАВОЧНО и со знаком вопроса (см. ниже, ShowUnknownWork).
                withWork: AL.Services.UserSettings.Current.ShowWorkTime, workEditable: false,
                currencyNames: CurrencyNames, withPlanned: true);
            row.SetFlags(false, false);
            // «Пл» — разряд объекта: тот же расчёт, что во всех списках Системы.
            row.PlannedStatus = ComplectRow.PlannedCode(_source.Planned, _source.Obligation, _source.Deadline ?? DateTime.MaxValue);
            // «Рз» — резервирование (решение пользователя, 12.09.2026).
            row.Reserved = SourceReserved;
            WireCatalogProps(row);
            row.SumField.PropertyChanged += (_, e) =>
            {
                // Правка суммы меняет только остаток. Пересчитывать здесь доли веществ
                // нельзя: они бы затёрли только что введённое значение.
                if (e.PropertyName == nameof(FieldEntry.Value) && !_recalculating)
                {
                    RecalcRest();
                }
            };
            Parts.Add(row);
        }

        ShowUnknownWork();
        Recalc();
    }

    /// <summary>
    /// «Рв» У ВЫХОДА РАЗЛОЖЕНИЯ — ЗНАК ВОПРОСА, а не число и не пустота.
    ///
    /// Труд раскладываемого объекта делится между веществами по ИХ СОБСТВЕННОМУ труду,
    /// записанному у объектов состава: его читают из базы поштучно уже в ходе записи, и окну
    /// эти величины не приходят вовсе. Посчитать здесь нечего, а пустая ячейка означала бы
    /// НОЛЬ — прямую неправду о том, что труд пропал. Вопросительный знак говорит ровно то,
    /// что есть: значение будет, но сейчас его никто не знает.
    /// </summary>
    private void ShowUnknownWork()
    {
        // СТАВИМ ВСЕГДА, ПОКАЗ РЕШАЕТ ГАЛОЧКА: показ включают и посреди операции
        // (Shift+Ctrl+W), и тогда клетка «Рв» оказалась бы пустой — то есть соврала бы нулём.
        foreach (var part in Parts)
        {
            part.WorkField.Value = WorkTimeRule.Unknown;
        }
    }

    /// <summary>
    /// Пересчитать восстановленный объект: взятое минус извлечённое. Масса извлечённого
    /// ПРЕДЛАГАЕТСЯ по составу (и правится пользователем), сумма — из того, что он задал.
    /// </summary>
    private bool _recalculating;

    /// <summary>
    /// Полный пересчёт «Стало» — при изменении взятой части. Вещества пересчитываются
    /// ПОД ВЗЯТУЮ ЧАСТЬ: состав вычислен для целого объекта, а извлекают долю. Взяли
    /// треть — и веществ в ней треть, и по массе, и по сумме.
    ///
    /// Без этого доли считались от целого объекта, и у остатка получались отрицательные
    /// числа: из взятых 30 вычиталось то, что приходится на все 100.
    /// </summary>
    private void Recalc()
    {
        if (BeforeRows.Count == 0 || _source is null)
        {
            return;
        }

        _recalculating = true;
        try
        {
            var taken = BeforeRows[0];

            // ВЗЯТЫЕ ШТУКИ КУЧИ — СВОЙ СОСТАВ, а не доля от целого (см. RefreshTakenParts).
            RefreshTakenParts(taken);

            var chosen = _parts.Where(v => v.Chosen).ToList();

            // Доля взятого в целом объекте — по массе, а если её нет, по количеству. Когда
            // состав уже посчитан по партиям взятых штук, доля равна единице: иначе взятое
            // уменьшилось бы дважды.
            var share = _partsByLots ? 1d : Fraction(taken);
            var totalMass = _parts.Sum(v => v.Mass ?? 0d);
            var offset = Parts.Count - chosen.Count;

            // ВЫБРАНЫ ВСЕ ВЕЩЕСТВА — остатка не будет, и поглотить невязку округления нечем.
            // (Список веществ — тот же, что и в окне выбора; меняются только их массы.)
            // Тогда последнему выбранному достаётся ОСТАТОК суммы, как это давно сделано для
            // невыбранных: иначе сумма 100,00 на три равных вещества давала 33,33 × 3 = 99,99,
            // и копейка исчезала из учёта вовсе.
            var noRest = _parts.All(v => v.Chosen);
            var givenSum = 0m;

            for (var i = 0; i < chosen.Count && i + offset < Parts.Count; i++)
            {
                var row = Parts[i + offset];

                // КОЛИЧЕСТВО У ИЗВЛЕЧЁННОГО ВЕЩЕСТВА НЕ ПОКАЗЫВАЕТСЯ И НЕ ПИШЕТСЯ: всё, что
                // вышло из расплава, учитывается массой. Массу предлагаем вычисленной долей;
                // у вещества, бывшего в составе штучным, доля равна нулю — поле остаётся
                // пустым, и его заполняет пользователь (без массы операция не пройдёт).
                row.QtyField.Value = string.Empty;

                // ПРАВКУ НЕ ЗАТИРАЕМ. Пересчёт идёт после ЛЮБОЙ правки в «Было» — в том числе
                // после правки суммы, от которой доля не меняется вовсе. Перезаписываем поле,
                // только если в нём стоит то, что мы сами и предложили в прошлый раз: иначе
                // взвешенная пользователем масса молча возвращалась бы к расчётной, а теперь
                // именно она и уходит в базу.
                var suggested = FmtDouble((chosen[i].Mass ?? 0d) * share);
                if (string.IsNullOrWhiteSpace(row.MassField.Value)
                    || string.Equals(row.MassField.Value, row.LastMass, StringComparison.Ordinal))
                {
                    row.MassField.Value = suggested;
                    row.LastMass = suggested;
                }

                // Сумма — подсказка: доля суммы ВЗЯТОЙ ЧАСТИ по массе вещества.
                var isLast = i == chosen.Count - 1;
                var sum = noRest && isLast
                    ? (taken.TakenSum ?? 0m) - givenSum
                    : totalMass > 1e-9
                        ? Math.Round((taken.TakenSum ?? 0m) * (decimal)((chosen[i].Mass ?? 0d) / totalMass), 2)
                        : 0m;

                givenSum += sum;
                row.SumField.Value = FmtMoney(sum);
            }
        }
        finally
        {
            _recalculating = false;
        }

        RecalcRest();
    }

    /// <summary>
    /// ВЕЩЕСТВА — ПО ВЗЯТЫМ ШТУКАМ (просьба 10.09.2026). Куча складывается из штук разного
    /// происхождения, и раскладывают не «долю кучи», а те штуки, что уходят по методу выбытия
    /// (ФИФО/ЛИФО). Поэтому при всяком изменении взятого количества список веществ читается
    /// заново — по партиям именно этих штук (см. GetMaterialCompositionOfUnits).
    ///
    /// Не куча (количество ≤ 1) и деление по массе сюда не идут: там прежний расчёт долей
    /// верен — вещество распределено по объекту равномерно.
    /// </summary>
    private void RefreshTakenParts(MergePartRowViewModel taken)
    {
        var whole = _source.Quantity ?? 0;
        if (whole <= 1)
        {
            return;
        }

        var units = taken.IsWhole ? whole : Math.Max(0, taken.TakenQty ?? whole);
        if (units == _partsForUnits)
        {
            return;
        }

        try
        {
            var comp = _repo.GetMaterialCompositionOfUnits(_sourceId, units);
            for (var i = 0; i < _parts.Count; i++)
            {
                // Вещества взятых штук — подмножество состава всей кучи: чего нет, того и не
                // извлечь, и такая строка получает ноль.
                var found = comp.Parts.FirstOrDefault(p => p.ObjectRef == _parts[i].ObjectRef);
                _parts[i] = _parts[i] with { Mass = found?.Mass ?? 0d };
            }

            _partsForUnits = units;
            _partsByLots = true;
        }
        catch (Exception ex)
        {
            // Не прочитали партии — остаёмся на прежнем расчёте долей.
            AL.Services.DebugLog.Write($"состав взятых штук объекта {_sourceId} не прочитан: {ex.Message}");
            _partsByLots = false;
        }
    }

    /// <summary>Пересчитать только остаток: взятое минус извлечённое.</summary>
    private void RecalcRest()
    {
        if (_restored is null || BeforeRows.Count == 0)
        {
            return;
        }

        var taken = BeforeRows[0];
        var chosen = _parts.Where(v => v.Chosen).ToList();
        var rest = _parts.Where(v => !v.Chosen).ToList();
        var offset = Parts.Count - chosen.Count;

        var sumTaken = 0m;
        for (var i = 0; i < chosen.Count && i + offset < Parts.Count; i++)
        {
            sumTaken += ParseMoney(Parts[i + offset].SumField.Value);
        }

        var share = _partsByLots ? 1d : Fraction(taken);
        _restored.SumField.Value = FmtMoney((taken.TakenSum ?? 0m) - sumTaken);

        if (rest.Count == 1)
        {
            // Остаток — само единственное невыбранное вещество, но и оно выходит из расплава
            // МАССОЙ: количества не показываем. У вещества, бывшего штучным, доли нет — поле
            // остаётся пустым, и массу задаёт пользователь.
            var v = rest[0];
            _restored.QtyField.Value = string.Empty;
            var suggested = FmtDouble((v.Mass ?? 0d) * share);
            if (string.IsNullOrWhiteSpace(_restored.MassField.Value)
                || string.Equals(_restored.MassField.Value, _restored.LastMass, StringComparison.Ordinal))
            {
                _restored.MassField.Value = suggested;
                _restored.LastMass = suggested;
            }
        }
        else
        {
            // Остаток-сплав — весовой сложный элементарный: количество пусто. Масса
            // РЕДАКТИРУЕМА; предзаполняем нижней границей — суммой масс ОСТАВШИХСЯ ВЕСОВЫХ
            // веществ (у штучных массы нет — их вклад добавит пользователь). Берём именно сумму
            // масс оставшихся, а НЕ «масса исходного − извлечённое»: у составного объекта его
            // записанная масса может не совпадать с суммой масс листьев, из-за чего прежняя
            // формула давала ОТРИЦАТЕЛЬНУЮ массу. Пред-заполняем лишь пока поле пусто, чтобы не
            // затирать введённое пользователем.
            _restored.QtyField.Value = string.Empty;
            if (string.IsNullOrWhiteSpace(_restored.MassField.Value))
            {
                var floor = rest.Sum(v => (v.Mass ?? 0d) * share);
                _restored.MassField.Value = FmtDouble(floor > 0d ? floor : (double?)null);
            }
        }
    }

    /// <summary>
    /// Какая доля объекта взята: по массе, а при её отсутствии — по количеству.
    /// Целый объект — единица.
    /// </summary>
    private double Fraction(MergePartRowViewModel taken)
    {
        if (taken.IsWhole)
        {
            return 1d;
        }

        if (_source!.Mass is double whole && whole > 1e-9 && taken.TakenMass is double part)
        {
            return part / whole;
        }

        if (_source.Quantity is int wholeQty && wholeQty > 0 && taken.TakenQty is int partQty)
        {
            return (double)partQty / wholeQty;
        }

        return 1d;
    }

    private static double ParseDouble(string? s)
        => double.TryParse((s ?? string.Empty).Replace(',', '.'),
            System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0d;

    private static decimal ParseMoney(string? s)
        => decimal.TryParse((s ?? string.Empty).Replace(',', '.'),
            System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0m;

    // ==================== ОШИБКА → КУРСОР НА ОШИБОЧНОЕ ЗНАЧЕНИЕ ====================
    //
    // ОБЩЕЕ ПРАВИЛО (решение пользователя): после сообщения курсор стоит на неладном значении
    // (см. FieldFocus). У этого окна свой путь уже есть: поля, помеченные FieldEntry.Invalid,
    // курсор находит сам, а нужную запись формы показывает ShowInvalidRecord — такие проверки
    // не трогаем. Ниже — для сообщений нижней таблицы, у которых пометки не было.

    /// <summary>Сообщение и просьба поставить курсор в поле. Всегда false — для «return Fail(…)».</summary>
    private bool Fail(string message, FieldEntry? field) => FieldFocus.Fail(_dialog, message, field);

    /// <summary>Поле нижней таблицы по имени (null — нет такого).</summary>
    private FieldEntry? FieldNamed(string name) => Fields
        .FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    public bool TryCommit()
    {
        // С ЧИСТОГО ЛИСТА: старые пометки «неверно» снимаем — у веществ (ClearInvalid), у
        // исходного и у свойств операции (см. InvalidMarks). Окно зовёт ClearInvalid и само,
        // но проверка не должна зависеть от окна.
        ClearInvalid();
        InvalidMarks.Clear(Fields);
        InvalidMarks.ClearRows(BeforeRows);

        string Get(string n) => Fields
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
            // Ярлык переключать не нужно: нижняя таблица стои́т ПОД ярлыками и видна
            // всегда — помеченную ячейку пользователь увидит сразу.
            _dialog.ShowMessage(workError ?? "Ошибочное значение рабочего времени.");
            return false;
        }

        if (regDate > now)
        {
            return Fail("Момент регистрации не может быть позже текущего момента.", FieldNamed(FRegTime));
        }

        // Общее правило: операция с объектом всегда позже его поступления.
        if (!OperationTimeRule.Validate(opTime, _latestArrival, DateFormat, _dialog, _sourcePlanned, regDate,
                Fields.FirstOrDefault(f => string.Equals(f.Name, FOpTime, StringComparison.OrdinalIgnoreCase))))
        {
            return false;
        }

        // Плановая операция над фактическим объектом запрещена (решение пользователя, 15.09.2026).
        if (!OperationTimeRule.ValidateNotPlannedOverFact(opTime, regDate, !_sourcePlanned, _dialog,
                Fields.FirstOrDefault(f => string.Equals(f.Name, FOpTime, StringComparison.OrdinalIgnoreCase))))
        {
            return false;
        }

        // ТЕКСТ В ЧИСЛОВОМ ПОЛЕ — НЕДОПУСТИМЫЙ ФОРМАТ (тесты пользователя № 16–17, 14.09.2026).
        // «Было»: прежде не было ни сообщения, ни пометки — текст читался нулём, и объект
        // раскладывался целиком. «Станет»: сообщение говорило «укажите массу», а не о формате.
        foreach (var row in BeforeRows)
        {
            if (ObjectNumericRule.FirstBad(row.QtyField, row.MassField, row.SumField) is { } badBefore)
            {
                ActiveTab = 0;
                badBefore.Invalid = true;
                return Fail($"Объект «{row.Name}»: " + ObjectNumericRule.FormatMessage(badBefore.Name), badBefore);
            }
        }

        for (var i = 0; i < Parts.Count; i++)
        {
            if (ObjectNumericRule.FirstBad(Parts[i].QtyField, Parts[i].MassField, Parts[i].SumField) is { } badAfter)
            {
                MovePart(i);
                ActiveTab = 1;
                badAfter.Invalid = true;
                return Fail(ObjectNumericRule.FormatMessage(badAfter.Name), badAfter);
            }
        }

        var expensePhaseValues = Collect("phaseExpense");
        var incomePhaseValues = Collect("phaseIncome");
        var operationValues = Collect("operation");
        var comment = Get(FComment).Trim();
        var commentOrNull = comment.Length == 0 ? null : comment;

        try
        {
            // Взятая часть и суммы, заданные пользователем.
            var taken = BeforeRows.Count > 0
                ? new MergePartInput(_sourceId, BeforeRows[0].IsWhole,
                    BeforeRows[0].TakenQty, BeforeRows[0].TakenMass, BeforeRows[0].TakenSum)
                : null;

            // МАССА ВЕЩЕСТВА НЕИЗВЕСТНА — ИЗВЛЕКАТЬ НЕЛЬЗЯ. Прежде неизвестная масса молча
            // становилась нулём, и весовое вещество записывалось ШТУЧНЫМ: отчёт показывал
            // «Олово — ?», а в базе появлялось «Олово, 1 шт».
            var unknownMass = _parts.FirstOrDefault(v => v.Chosen && v.Mass is null && v.Quantity <= 0);
            if (unknownMass is not null)
            {
                _dialog.ShowMessage(
                    $"У вещества «{unknownMass.Name}» не удалось установить массу: извлечь его нельзя.");
                return false;
            }

            // Все вещества пересчитываются ПОД ВЗЯТУЮ ЧАСТЬ: состав вычислен для целого
            // объекта, а раскладывается доля.
            var share = _partsByLots ? 1d : Fraction(BeforeRows[0]);

            // Невыбранным веществам тоже нужны суммы: объект-остаток собирается из них,
            // и его сумма есть сумма их сумм. Раздаём им то, что осталось от взятой
            // части после извлечённого, — пропорционально массе. Иначе остаток
            // записывался с нулевой суммой.
            var chosenSum = 0m;
            var chosenIdx = 0;
            foreach (var v in _parts.Where(x => x.Chosen))
            {
                var r = chosenIdx + (Parts.Count - _parts.Count(x => x.Chosen));
                if (r < Parts.Count)
                {
                    chosenSum += ParseMoney(Parts[r].SumField.Value);
                }

                chosenIdx++;
            }

            var restList = _parts.Where(x => !x.Chosen).ToList();
            var restMassTotal = restList.Sum(x => x.Mass ?? 0d);
            var restSumLeft = (BeforeRows[0].TakenSum ?? 0m) - chosenSum;
            var restGiven = 0m;

            var substances = new List<DecomposePartInput>();
            var k = 0;
            foreach (var v in _parts)
            {
                if (!v.Chosen)
                {
                    var isLast = ReferenceEquals(v, restList.Count > 0 ? restList[^1] : null);
                    var part = restMassTotal > 1e-9 && !isLast
                        ? Math.Round(restSumLeft * (decimal)((v.Mass ?? 0d) / restMassTotal), 2)
                        : restSumLeft - restGiven; // последнему — остаток, чтобы сошлось точно

                    restGiven += part;

                    // НАЗВАНИЕ ОСТАТКА ИЗ ОДНОГО ВЕЩЕСТВА. Когда невыбранное вещество одно,
                    // остаток — само это вещество, и строка остатка в «Стало» показывает его
                    // название РЕДАКТИРУЕМЫМ. Правка, однако, пропадала: сюда шло название из
                    // состава, а отдельный параметр названия остатка (restName) репозиторий
                    // читает только при сплаве нескольких веществ. Теперь правка доходит.
                    var soleName = restList.Count == 1 && _restored is not null
                        && !string.IsNullOrWhiteSpace(_restored.NameField.Value)
                            ? _restored.NameField.Value.Trim()
                            : v.Name;

                    // Невыбранные вещества, которых больше одного, — промежуточные строки:
                // их тут же поглощает обратный сплав, и числа состава им остаются.
                    // ЕДИНСТВЕННОЕ невыбранное вещество и есть ОСТАТОК — выход операции: масса
                    // из строки остатка, количества нет. Когда невыбранных несколько, они
                    // мгновенно поглощаются обратным сплавом и остаются такими, как в составе.
                    var soleRest = restList.Count == 1;
                    substances.Add(v with
                    {
                        Name = soleName,
                        Mass = soleRest && _restored is not null
                            ? ParseDouble(_restored.MassField.Value)
                            : (v.Mass ?? 0d) * share,
                        Sum = part,
                        Quantity = soleRest ? 0 : ScaleQty(v.Quantity, share),
                    });
                    continue;
                }

                // Строки веществ идут после строки остатка, если она есть.
                var shift = Parts.Count - _parts.Count(x => x.Chosen);
                var row = k + shift < Parts.Count ? Parts[k + shift] : null;
                k++;

                // МАССА — ИЗ СТРОКИ, а не из доли: она редактируема (см. BuildParts), и у
                // вещества, бывшего в составе штучным, доли попросту нет. Количество не
                // передаём вовсе: всё, что вышло из расплава, учитывается массой.
                substances.Add(v with
                {
                    Name = string.IsNullOrWhiteSpace(row?.NameField.Value) ? v.Name : row!.NameField.Value.Trim(),
                    Mass = row is null ? (v.Mass ?? 0d) * share : ParseDouble(row.MassField.Value),
                    Sum = row is null ? null : ParseMoney(row.SumField.Value),
                    Quantity = 0,
                });
            }

            // Остатка может не быть вовсе (извлекли всё) — тогда и названия нет.
            var restName = _restored?.NameField.Value?.Trim() ?? string.Empty;

            // При взятии части новые объекты не должны носить прежнее название: иначе
            // авто-соединение слило бы их с нетронутым остатком, у которого другой
            // вещественный состав.
            if (taken is not null && !taken.WholeObject)
            {
                // ПУСТОЕ НАЗВАНИЕ ОСТАТКА — то же самое, что прежнее: пустое подставляет
                // исходное название, и в базе оказались бы два живых объекта одного названия
                // с разным вещественным составом. Условие «остаётся больше одного вещества»
                // повторяет условие обратного сплава в базе: когда остаётся ровно одно
                // вещество, оно и есть остаток, и название берётся у него.
                if (_restored is not null && restList.Count > 1 && restName.Length == 0)
                {
                    _restored.NameField.Invalid = true;
                    _dialog.ShowMessage(
                        "Укажите название остатка: прежнее название осталось у нетронутой части " +
                        "объекта, а состав у остатка уже другой.");
                    return false;
                }

                var same = new List<string>();
                if (_restored is not null
                    && string.Equals(restName, _source.Name, StringComparison.OrdinalIgnoreCase))
                {
                    same.Add(restName);
                }

                foreach (var v in substances.Where(v => v.Chosen))
                {
                    if (string.Equals(v.Name, _source.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        same.Add(v.Name);
                    }
                }

                if (same.Count > 0)
                {
                    // Пометить части, чьё название совпало с исходным — курсор вернётся на них.
                    foreach (var p in Parts)
                    {
                        if (string.Equals((p.NameField.Value ?? string.Empty).Trim(),
                                _source.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            p.NameField.Invalid = true;
                        }
                    }

                    _dialog.ShowMessage(
                        $"Название «{_source.Name}» занято исходным объектом: часть его осталась " +
                        "нетронутой. Дайте новым объектам другие названия – иначе они слились бы " +
                        "с остатком, у которого другой вещественный состав.");
                    return false;
                }
            }

            // ОСТАТОК РАЗЛОЖЕННОГО СОСТАВНОГО — С НОВЫМ НАЗВАНИЕМ (решение пользователя, 11.09.2026).
            // Невыбранные вещества сплавляются в остаток — объект элементарный, а название
            // исходного закреплено за составным: под ним элементарного быть не может. Когда
            // вещество одно, остаток — само это вещество со своим названием, спрашивать нечего.
            if (_source.Composite && _restored is not null && restList.Count > 1
                && (restName.Length == 0
                    || string.Equals(restName, _source.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                _restored.NameField.Invalid = true;
                _dialog.ShowMessage(
                    $"Остаток разложения составного объекта «{_source.Name.Trim()}» – уже не составной: "
                        + "дайте ему новое название.");
                return false;
            }

            // ИЗВЛЕЧЁННОЕ ВЕЩЕСТВО ОБЯЗАНО ИМЕТЬ МАССУ. Всё, что вышло из расплава, учитывается
            // массой; у вещества, бывшего в составе штучным, доля равна нулю, и массу задаёт
            // пользователь. Без неё объект остался бы вовсе без измерителя.
            {
                var shiftM = Parts.Count - _parts.Count(x => x.Chosen);
                var km = 0;
                foreach (var v in _parts.Where(x => x.Chosen))
                {
                    var rowM = km + shiftM < Parts.Count ? Parts[km + shiftM] : null;
                    km++;
                    if (rowM is null)
                    {
                        continue;
                    }

                    if (ParseDouble(rowM.MassField.Value) <= 0d)
                    {
                        rowM.MassField.Invalid = true;
                        _dialog.ShowMessage(
                            $"Укажите массу извлекаемого вещества «{rowM.NameField.Value}»: "
                                + "всё, что вышло из расплава, учитывается массой.");
                        return false;
                    }

                    // ШТУЧНОЕ ВЕЩЕСТВО НЕ ВЫХОДИТ ИЗ РАСПЛАВА ПОД ПРЕЖНИМ НАЗВАНИЕМ (правило
                    // пользователя): болты, сколько бы их ни было, извлекаются не болтами, а
                    // куском металла. Прежнее название означало бы объект с теми же именем и
                    // иными свойствами — то самое, что Система запрещает.
                    var wasPiece = (v.Mass ?? 0d) <= 0d && (v.Sum ?? 0m) <= 0m && v.Quantity > 0;
                    var typed = (rowM.NameField.Value ?? string.Empty).Trim();

                    // ПУСТОЕ НАЗВАНИЕ — ТО ЖЕ ПРЕЖНЕЕ: при записи пустое подставляет название
                    // из состава (см. ниже), и запрет обходился бы стиранием поля.
                    if (wasPiece && (typed.Length == 0 || string.Equals(typed,
                            (v.Name ?? string.Empty).Trim(), StringComparison.CurrentCultureIgnoreCase)))
                    {
                        rowM.NameField.Invalid = true;
                        _dialog.ShowMessage(
                            $"Вещество «{v.Name}» учитывалось штучно, а из расплава выходит массой: "
                                + "прежнее название ему не подходит. Дайте новое.");
                        return false;
                    }
                }
            }

            // У КАЖДОГО ОБЪЕКТА НА ВЫХОДЕ — СВОЁ НАЗВАНИЕ (правило пользователя). Все выходы
            // теперь весовые и бесструктурные, поэтому два одноимённых прошли бы и проверку
            // измерителя, и проверку структуры — и авто-соединение слило бы их в один объект
            // молча: вместо трёх объектов вышло бы два, а происхождение одного вещества
            // потерялось бы.
            {
                var outNames = Parts
                    .Select(p => (p.NameField.Value ?? string.Empty).Trim())
                    .Where(n => n.Length > 0)
                    .ToList();
                var dup = outNames
                    .GroupBy(n => n, StringComparer.CurrentCultureIgnoreCase)
                    .FirstOrDefault(g => g.Count() > 1);
                if (dup is not null)
                {
                    foreach (var p in Parts)
                    {
                        if (string.Equals((p.NameField.Value ?? string.Empty).Trim(), dup.Key,
                                StringComparison.CurrentCultureIgnoreCase))
                        {
                            p.NameField.Invalid = true;
                        }
                    }

                    _dialog.ShowMessage(
                        $"Название «{dup.Key}» дано нескольким объектам на выходе. У каждого "
                            + "объекта разложения должно быть своё название.");
                    return false;
                }
            }

            // ВАЛЮТА — ТОЛЬКО НОМИНАЛ. Названия веществ и остатка правятся вручную, поэтому
            // неденежное вещество можно было назвать именем валюты — после авто-соединения оно
            // сделало бы валюту весовой. Денежное вещество (номинал > 0, количества и массы нет)
            // имя валюты носить вправе — его и пропускаем. Названия валют берём одним запросом.
            var currencyNames = _repo.GetCurrencyObjectNames();

            static bool IsMoney(int? qty, double? mass, decimal? sum)
                => (sum ?? 0m) != 0m && (qty ?? 0) == 0 && Math.Abs(mass ?? 0d) < 1e-9;

            // Только ВЫБРАННЫЕ вещества: строки в «Стало» заводятся лишь для них (BuildParts),
            // у невыбранных названия правит не пользователь — их отвергать нельзя, иначе
            // «Разложить» намертво заблокировалось бы объектом, в составе которого лежит
            // вещество с именем валюты.
            //
            // СТРОКУ ПОМЕЧАЕМ ПО МЕСТУ, а не по названию: у строки с пустым названием в запись
            // идёт название из состава, по нему её не найти — и курсор остался бы без поля.
            var shiftC = Parts.Count - _parts.Count(x => x.Chosen);
            var kc = 0;
            foreach (var v in substances.Where(v => v.Chosen))
            {
                var rowC = kc + shiftC < Parts.Count ? Parts[kc + shiftC] : null;
                kc++;

                var curErr = ObjectNumericRule.ValidateCurrencyName(
                    currencyNames, v.Name, IsMoney(v.Quantity, v.Mass, v.Sum));
                if (curErr is not null)
                {
                    if (rowC is not null)
                    {
                        rowC.NameField.Invalid = true;
                    }

                    _dialog.ShowMessage(curErr);
                    return false;
                }
            }

            if (_restored is not null)
            {
                // Остаток — весовой сложный элементарный объект (масса), денежным не бывает,
                // если только он не единственное денежное вещество (тогда номинал переходит ему).
                // По ВСЕМ трём полям строки: денежным остаток от одного лишь непустого
                // номинала не становится.
                var restErr = ObjectNumericRule.ValidateCurrencyName(
                    currencyNames, restName,
                    ObjectNumericRule.IsMoneyRow(_restored.QtyField.Value,
                        _restored.MassField.Value, _restored.SumField.Value));
                if (restErr is not null)
                {
                    _restored.NameField.Invalid = true;
                    _dialog.ShowMessage(restErr);
                    return false;
                }
            }

            // Новые названия веществ и восстановленного объекта → завести их в справочнике
            // со свойствами (проверенным путём «Добавить»). Существующие — не трогаем.
            // Репозиторий затем найдёт записи по имени (алгоритм «Разложить» не меняется).
            foreach (var p in Parts)
            {
                _catalog.EnsureRecord(p.NameField.Value, p.CatalogProps);
            }

            // Масса остатка-сплава — заданная пользователем. Передаётся, только когда остаток из
            // НЕСКОЛЬКИХ веществ (тогда это весовой сложный элементарный объект). Из одного
            // вещества — своя масса. Проверки: (1) масса весового объекта обязана быть
            // положительной; (2) если в остаток вошли ШТУЧНЫЕ вещества, его масса обязана
            // ПРЕВЫШАТЬ массу оставшихся весовых — штучные добавляют массу, которой у них ещё нет,
            // и оставить массу равной весовым нельзя.
            double? restMass = null;

            // ОСТАТОК ИЗ ОДНОГО ВЕЩЕСТВА тоже обязан иметь массу: он и есть выход операции.
            if (_restored is not null && restList.Count == 1)
            {
                if (ParseDouble(_restored.MassField.Value) <= 0d)
                {
                    _restored.MassField.Invalid = true;
                    _dialog.ShowMessage(
                        "Укажите массу остатка: всё, что вышло из расплава, учитывается массой.");
                    return false;
                }

                // Остаток из одного вещества — тоже ВЫХОД операции, и штучное вещество выходит
                // из расплава массой: прежнее название ему не подходит так же, как извлечённому.
                var rv = restList[0];
                var wasPieceRest = (rv.Mass ?? 0d) <= 0d && (rv.Sum ?? 0m) <= 0m && rv.Quantity > 0;
                var restTyped = (_restored.NameField.Value ?? string.Empty).Trim();
                if (wasPieceRest && (restTyped.Length == 0 || string.Equals(restTyped,
                        (rv.Name ?? string.Empty).Trim(), StringComparison.CurrentCultureIgnoreCase)))
                {
                    _restored.NameField.Invalid = true;
                    _dialog.ShowMessage(
                        $"Вещество «{rv.Name}» учитывалось штучно, а из расплава выходит массой: "
                            + "прежнее название ему не подходит. Дайте новое.");
                    return false;
                }
            }

            if (_restored is not null && restList.Count > 1)
            {
                var m = ParseDouble(_restored.MassField.Value);
                var restWeightMass = restList.Sum(v => (v.Mass ?? 0d) * share);
                var restHasPiece = restList.Any(v =>
                    (v.Mass ?? 0d) <= 0d && (v.Sum ?? 0m) <= 0m && v.Quantity > 0);

                if (m <= 0d)
                {
                    _restored.MassField.Invalid = true;
                    _dialog.ShowMessage(
                        "Масса должна быть положительной.");
                    return false;
                }

                if (restHasPiece && m <= restWeightMass + 1e-9)
                {
                    _restored.MassField.Invalid = true;
                    _dialog.ShowMessage(
                        $"Масса остатка, при наличии штучных веществ, должна превышать "
                            + $"массу оставшихся весовых веществ ({FmtDouble(restWeightMass)}).");
                    return false;
                }

                restMass = m;
            }

            _repo.DecomposeObject(_sourceId, substances, taken, restName, regDate, opTime, commentOrNull,
                expensePhaseValues, incomePhaseValues, operationValues, restMass, addedWork);
            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось разложить объект на вещества.\n{ex.Message}");
            return false;
        }
    }

    private List<PhaseValueData> Collect(string group) => Fields
        .Where(f => f.FieldGroup == group && f.SourceFieldId is int && !string.IsNullOrWhiteSpace(f.Value))
        .Select(f => new PhaseValueData(f.SourceFieldId!.Value, f.Value.Trim()))
        .ToList();

    /// <summary>
    /// Масштаб количества штучного вещества под взятую долю: у весового (0) — 0, у штучного —
    /// не меньше 1, чтобы объект не пропал при малой доле. Осталось только для НЕВЫБРАННЫХ
    /// веществ, которых больше одного: они не выход операции, а промежуточные строки, тут же
    /// поглощаемые обратным сплавом. У выходов количества нет вовсе — они весовые.
    /// </summary>
    private static int ScaleQty(int qty, double share)
    {
        if (qty <= 0) return 0;
        var scaled = (int)Math.Round(qty * share, MidpointRounding.AwayFromZero);
        return scaled > 0 ? scaled : 1;
    }

    private static string FmtDouble(double? v) => v is null || v.Value == 0
        ? string.Empty : Math.Round(v.Value, 4).ToString(CultureInfo.CurrentCulture);

    private static string FmtMoney(decimal? v) => v is null || v.Value == 0
        ? string.Empty : v.Value.ToString("0.00", CultureInfo.CurrentCulture);

    private static bool TryParseDate(string? s, out DateTime value)
    {
        if (DateTime.TryParseExact(s, DateFormat, CultureInfo.CurrentCulture, DateTimeStyles.None, out value))
        {
            return true;
        }

        return DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.None, out value);
    }
}
