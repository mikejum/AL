using System.Globalization;
using AL.Data;

namespace AL.ViewModels;

/// <summary>
/// Одна часть в окне «Разрезать» (ярлык «Стало»): название и числовые свойства.
/// Значения хранятся в <see cref="FieldEntry"/>, поэтому одинаково работают в таблице
/// (столбцы) и в форме («Поле/Значение»). Пересчёт числовых полей ведёт родитель
/// (<see cref="SplitOperationViewModel"/>), он же подписывается на изменения значений.
/// Для составного объекта части только для просмотра; для элементарного — правятся
/// (числовые поля последней части — авто-баланс, только чтение).
///
/// ПОКАЗАТЕЛИ — ПО ПЕРЕЧНЮ ИЗМЕРИТЕЛЕЙ (этап 1 «новых измерителей», 26.09.2026): поле и последнее
/// верное значение — по одному на измеритель (<see cref="Measures.All"/>); прежние
/// <see cref="QtyField"/>/<see cref="MassField"/>/<see cref="SumField"/> и <see cref="LastQty"/>…
/// остались свойствами для окон.
/// </summary>
public sealed partial class SplitPartRowViewModel : IFieldRow, IMeasureRow, System.ComponentModel.INotifyPropertyChanged
{
    /// <summary>
    /// Строка уведомляет о «Типе» и «Пл». Прочие значения живут в <see cref="FieldEntry"/> и
    /// уведомляют сами; тип же вычисляется по числовым полям сразу, и своего хранилища у него нет.
    ///
    /// Без уведомления значок «Тип» в ТАБЛИЦЕ читался ровно один раз — при первом показе строки,
    /// когда числа ещё не расставлены, — и навсегда оставался «штучным». В ФОРМЕ тот же значок
    /// теперь живой, и таблица с формой разошлись бы на глазах у пользователя.
    /// </summary>
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// Поле за ячейкой столбца — общий признак редактируемости (см. <see cref="IFieldRow"/>).
    /// Раньше это же сопоставление было размазано по обработчикам `BeginningEdit`
    /// в каждом окне.
    /// </summary>
    public FieldEntry? FieldForColumn(string? columnHeader) => columnHeader switch
    {
        "Название" => NameField,
        // Новый интерфейс величин (05.10.2026): «Число» – посредник поля измерителя выбранной единицы.
        "Число" => UnitNumberField,
        "Ед." or "Единица измерения" or "Ед. измерения" => UnitField, // список единиц – в рамке, как прочие правимые (06.10.2026)
        // Словари свойств названия и «Рз» – тоже в рамке, когда открыты (просьба пользователя, 06.10.2026).
        "Фт" => Traits?.Format,
        "Сч" => Traits?.Structure,
        "Вщ" => Traits?.Matter,
        "Рз" => ReserveField,
        WorkTimeRule.Column or WorkTimeRule.Short => WorkField,
        Labor.ConsumedShort => ConsumedField,
        Labor.SpentShort => SpentField,
        "Контрагент" => CounterpartyField,
        _ => Measures.ByShortOrField(columnHeader) is { } m
            ? Fld(m)
            // Пользовательские свойства объекта — по имени столбца (общий приём). Нужно, чтобы
            // механизм ввода пускал их в правку или блокировал по
            // <see cref="FieldEntry.IsReadOnly"/> строки.
            : CatalogProps.FirstOrDefault(p =>
                string.Equals(p.Name, columnHeader, StringComparison.OrdinalIgnoreCase)
                || string.Equals(ObjectStorage.FieldCaption(p.Name), columnHeader, StringComparison.OrdinalIgnoreCase))
    };

    private readonly FieldEntry[] _fields = new FieldEntry[Measures.Count];
    private readonly string[] _last = Enumerable.Repeat(string.Empty, Measures.Count).ToArray();

    public SplitPartRowViewModel(string name, bool editable, bool hasQty, bool hasMass, bool hasSum,
        bool withFlags = false, IReadOnlyList<string>? nameSuggestions = null,
        bool withWork = false, bool workEditable = false, bool withCounterparty = true,
        bool withPlanned = false,
        IReadOnlyCollection<string>? currencyNames = null, IReferenceRepository? repository = null)
        : this(name, editable, HasOf(hasQty, hasMass, hasSum), withFlags, nameSuggestions, withWork, workEditable,
            withCounterparty, withPlanned, currencyNames, repository)
    {
    }

    /// <summary>Какие показатели у строки правятся (прежняя тройка признаков).</summary>
    private static IReadOnlyCollection<Measure> HasOf(bool hasQty, bool hasMass, bool hasSum)
    {
        var list = new List<Measure>();
        if (hasQty) list.Add(Measures.Qty);
        if (hasMass) list.Add(Measures.Mass);
        if (hasSum) list.Add(Measures.Sum);
        return list;
    }

    /// <param name="editableMeasures">
    /// Показатели, которые у строки правятся (при <paramref name="editable"/>). Номинал редактируем
    /// только у ДЕНЕЖНОГО объекта: штучному/весовому его задать нельзя — иначе объект превратился бы в
    /// денежный (правило: штучные/весовые не переводятся в денежные). У денежного, наоборот,
    /// недоступны прочие показатели.
    /// </param>
    public SplitPartRowViewModel(string name, bool editable, IReadOnlyCollection<Measure> editableMeasures,
        bool withFlags = false, IReadOnlyList<string>? nameSuggestions = null,
        bool withWork = false, bool workEditable = false, bool withCounterparty = true,
        bool withPlanned = false,
        IReadOnlyCollection<string>? currencyNames = null, IReferenceRepository? repository = null)
    {
        ConsumedField.IsHidden = repository?.IsFieldHidden(SubjectLink.ObjectsTable, Labor.ConsumedShort) == true;
        SpentField.IsHidden = repository?.IsFieldHidden(SubjectLink.ObjectsTable, Labor.SpentShort) == true;
        _currencyNames = currencyNames;
        // Редактируемое «Название» — с выпадающим списком существующих имён (общий механизм
        // быстрого ввода, как у полей фаз/операций): в режиме «Форма» появляется список +
        // подстановка при наборе. У нередактируемого имени список не нужен.
        NameField = new FieldEntry
        {
            Name = "Название", Value = name, IsReadOnly = !editable, Highlight = editable,
            Suggestions = editable ? nameSuggestions : null
        };
        foreach (var m in Measures.All)
        {
            _fields[m.Code] = new FieldEntry { Name = m.Field, IsReadOnly = !editable || !editableMeasures.Contains(m) };
        }

        FormFields = new System.Collections.ObjectModel.ObservableCollection<FieldEntry>();

        // «ТИП» (штучный/весовой/денежный) — первым, как и столбец таблицы, и БЕЗ УСЛОВИЙ:
        // столбец «Тип» показывают ВСЕ таблицы, которые пользуются этой строкой, а форма о типе
        // молчала (замечено пользователем). Значков «Сч»/«Вщ» это не касается: их окно ставит
        // не всегда, и они по-прежнему заводятся по withFlags.
        //
        // ЗНАЧЕНИЕ ЖИВОЕ: тип здесь считается по НАБРАННЫМ числам, а их пользователь и вписывает
        // («Добавить», «Разрезать», «Изменить» — измеритель выбирается на ходу). Поэтому не
        // разовый расчёт в конструкторе (там поля ещё пусты, и тип всегда вышел бы штучным),
        // а пересчёт при каждой правке числа.
        TypeField = new FieldEntry { Name = "Фт", IconKind = "ObjectType", IconValue = ObjectType, IsReadOnly = true };
        FormFields.Add(TypeField);
        foreach (var m in Measures.All)
        {
            Fld(m).PropertyChanged += OnTypeSourceChanged;
        }

        // НАЗВАНИЕ ТОЖЕ РЕШАЕТ ТИП: имя из допсправочника валют делает объект денежным, какие
        // бы числа в строке ни стояли (см. ObjectType). Имя здесь правится, значит и значок
        // должен успевать за ним.
        NameField.PropertyChanged += OnTypeSourceChanged;

        if (withFlags)
        {
            // «Сч» (Составной) и «Вщ» (Сложный) — только просмотр, значками. Идут перед
            // названием, как во всех списках объектов.
            CompositeField = new FieldEntry { Name = "Сч", IconKind = "Composite", IconValue = false, IsReadOnly = true };
            ComplexField = new FieldEntry { Name = "Вщ", IconKind = "Complex", IconValue = false, IsReadOnly = true };
            FormFields.Add(CompositeField);
            FormFields.Add(ComplexField);

            // «Пл» (разряд: фактический / плановый / обязательство / просроченное) — третьим,
            // как во всех списках объектов Системы, но ТОЛЬКО ПО ПРОСЬБЕ ОКНА (withPlanned).
            // Ставить его всем нельзя: разряд знает не всякое окно, а незаполненный значок
            // рисуется ПУСТЫМ — и плановый объект выглядел бы фактическим. Заводим строку
            // лишь там, где окно и разряд проставляет, и столбец «Пл» в таблице показывает
            // (иначе форма и таблица разошлись бы — та же беда, что была с «Контрагентом»).
            if (withPlanned)
            {
                PlannedField = new FieldEntry
                {
                    Name = "Пл", IconKind = "Future", IconValue = 0, IsReadOnly = true
                };
                FormFields.Add(PlannedField);

                // «Рз» — там же, где «Пл» (решение пользователя, 12.09.2026): форма и таблица
                // показывают одно и то же. Резервирование выключено в «Параметрах системы» –
                // строки нет (17.09.2026).
                if (CurrentObjectsViewModel.ReserveEnabled)
                {
                    ReserveField = new FieldEntry
                    {
                        Name = ObjectReserve.ShortName, IconKind = "Reserve",
                        IconValue = false, IsReadOnly = true
                    };
                    FormFields.Add(ReserveField);
                }
            }
        }

        FormFields.Add(NameField);
        foreach (var m in Measures.All)
        {
            FormFields.Add(Fld(m));
        }

        // РАБОЧЕЕ ВРЕМЯ — только там, где о нём просили (withWork). Правится оно НЕ везде:
        // «Изменить» открывает его лишь при включённом показе рабочего времени в параметрах,
        // прочие окна показывают для сведения. Правилу «ровно одно числовое поле» не
        // подчиняется — труд есть у объекта любого измерителя (см. WorkTimeRule).
        WorkField = new FieldEntry
        {
            Name = WorkTimeRule.Column,
            IsReadOnly = !workEditable,
            Highlight = workEditable
        };

        // ТРУД – РАСЧЁТНЫЙ (решение пользователя, 16.10.2026): в форме вместо него Пв и Ов (правятся только в «Изменить»).
        if (withWork)
        {
            FormFields.Add(ConsumedField);
            FormFields.Add(SpentField);
        }

        ConsumedField.PropertyChanged += OnLaborFieldChanged;
        SpentField.PropertyChanged += OnLaborFieldChanged;

        // Доступность «Рв» (см. ApplyWorkAllowed). Прежний запрет труда деньгам снят (решение
        // пользователя, 30.09.2026) – поле зависит только от того, правится ли оно в окне.
        _workEditable = workEditable;
        if (withWork && workEditable)
        {
            foreach (var m in Measures.All)
            {
                Fld(m).PropertyChanged += OnMeasureChanged;
            }

            ApplyWorkAllowed();
        }

        // «КОНТРАГЕНТ» — ТОЛЬКО ТАМ, ГДЕ ОН ПРАВИТСЯ, то есть в «Изменить». Форма даёт
        // выпадающий список (в таблице столбец текстовый), и без этой строки правка была бы
        // недоступна вовсе. Но ставить её ВЕЗДЕ нельзя: в прочих окнах поле пустое и запертое,
        // а пользователь видел в форме лишнюю строку «Контрагент» — у фактического объекта
        // контрагента нет, и спрашивать о нём не о чем (столбец таблицы прятался, а строка
        // формы оставалась).
        if (withCounterparty)
        {
            FormFields.Add(CounterpartyField);
        }
    }

    /// <summary>
    /// ПОКАЗЫВАТЬ ЛИ СТРОКУ «Рв» В ФОРМЕ. Зовётся, когда показ рабочего времени переключили при
    /// открытом окне: САМО ПОЛЕ живёт всегда и значения не теряет — меняется лишь то, стои́т ли
    /// оно в списке строк формы. Место у строки прежнее: сразу за последним числовым полем, перед
    /// «Контрагентом» и свойствами справочника.
    /// </summary>
    public void ShowWorkRow(bool show)
    {
        ShowWorkRowCore(show);
    }

    private void ShowWorkRowCore(bool show)
    {
        var at = FormFields.IndexOf(ConsumedField);
        if (show == (at >= 0))
        {
            return;
        }

        if (!show)
        {
            FormFields.Remove(ConsumedField);
            FormFields.Remove(SpentField);
            return;
        }

        var afterLast = ShownMeasures.LastMeasureIndex(FormFields, Fld);
        var insertAt = afterLast < 0 ? FormFields.Count : afterLast + 1;
        FormFields.Insert(insertAt, ConsumedField);
        FormFields.Insert(insertAt + 1, SpentField);
    }

    /// <summary>
    /// РАЗРЕШИТЬ ИЛИ ЗАПРЕТИТЬ ПРАВКУ «Рв» на ходу. Нужно «Изменить»: там поле правится ровно
    /// по той же галочке, что и показывается.
    /// </summary>
    public void SetWorkEditable(bool editable)
    {
        if (editable == _workEditable)
        {
            return;
        }

        _workEditable = editable;

        // Слежение за измерителем заводится только у правимого поля (см. конструктор):
        // подключаем и отключаем его вместе с правкой.
        foreach (var m in Measures.All)
        {
            Fld(m).PropertyChanged -= OnMeasureChanged;
            if (editable)
            {
                Fld(m).PropertyChanged += OnMeasureChanged;
            }
        }

        ApplyWorkAllowed();
    }

    /// <summary>Окно вообще разрешает править «Рв» (иначе слежение за измерителем не нужно).</summary>
    private bool _workEditable;

    private void OnMeasureChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FieldEntry.Value))
        {
            ApplyWorkAllowed();
        }
    }

    /// <summary>
    /// Число правилось — пересчитать значок «Тип»: и строку формы (<see cref="TypeField"/>),
    /// и столбец таблицы (он привязан к <see cref="ObjectType"/> прямо). Оба разом — иначе
    /// таблица и форма показали бы разные значки одной и той же строки.
    /// </summary>
    private void OnTypeSourceChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FieldEntry.Value))
        {
            TypeField.IconValue = ObjectType;
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(ObjectType)));
        }
    }

    /// <summary>
    /// ДОСТУПНОСТЬ «Рв» – ТОЛЬКО ПО ОКНУ. Прежде у денежного объекта (задан один номинал) поле
    /// запиралось и стиралось («деньгам труд не назначается»); запрет снят – труд на деньги
    /// относят в общем порядке (решение пользователя, 30.09.2026). Слежение за числами оставлено:
    /// оно дёшево и держит поле в согласии с окном при правке.
    /// </summary>
    private void ApplyWorkAllowed()
    {
        WorkField.IsReadOnly = !_workEditable;
        WorkField.Highlight = !WorkField.IsReadOnly;
        ConsumedField.IsReadOnly = SpentField.IsReadOnly = WorkField.IsReadOnly;
        ConsumedField.Highlight = SpentField.Highlight = WorkField.Highlight;
    }

    /// <summary>
    /// «КОНТРАГЕНТ» — лицо, перед которым обязательство. Правится ТОЛЬКО в «Изменить» (в прочих
    /// окнах поле не выводится): в хозяйственной жизни долг переуступают, и обязательство должно
    /// уметь сменить контрагента, не теряя себя. У ФАКТИЧЕСКОГО объекта поле пустое и закрыто:
    /// обязательства нет — и контрагента нет (его затирает сама запись объекта).
    /// </summary>
    public FieldEntry CounterpartyField { get; } = new() { Name = "Контрагент", IsReadOnly = true, IsObjectLevel = true };

    public FieldEntry NameField { get; }
    public FieldEntry QtyField => Fld(Measures.Qty);
    public FieldEntry MassField => Fld(Measures.Mass);
    public FieldEntry SumField => Fld(Measures.Sum);
    // Новые измерители (этап 3, 27.09.2026) — те же поля перечня, для привязок разметки.
    public FieldEntry VolumeField => Fld(Measures.Volume);
    public FieldEntry LengthField => Fld(Measures.Length);
    public FieldEntry AreaField => Fld(Measures.Area);

    /// <summary>Поле показателя по измерителю.</summary>
    public FieldEntry FieldOf(Measure m) => Fld(m);

    /// <summary>Есть ли правимое число (окно действия начинает ввод с «Было», если там оно есть; 08.10.2026).</summary>
    public bool HasEditableNumber => Measures.All.Any(m => !Fld(m).IsReadOnly);

    /// <summary>Строки формы – по показываемым измерителям окна (см. ShownMeasures).</summary>
    public void ApplyShownMeasures(Func<Measure, bool> shown) => ShownMeasures.Sync(FormFields, Fld, shown);

    private FieldEntry Fld(Measure m) => _fields[m.Code];

    /// <summary>Имя свойства-поля в разметке («QtyField», «VolumeField»…) по измерителю (этап 3, 27.09.2026).</summary>
    public static string FieldNameOf(Measure m) => m.Code switch
    {
        0 => nameof(QtyField),
        1 => nameof(MassField),
        2 => nameof(SumField),
        3 => nameof(VolumeField),
        4 => nameof(LengthField),
        _ => nameof(AreaField)
    };

    /// <summary>Измеритель по имени свойства-поля (null — не измеритель).</summary>
    public static Measure? MeasureOfFieldName(string? name) => Measures.All.FirstOrDefault(m => FieldNameOf(m) == name);

    /// <summary>Рабочее время порождаемого объекта (см. конструктор, withWork/workEditable).</summary>
    public FieldEntry WorkField { get; } = new() { Name = WorkTimeRule.Column, IsReadOnly = true };

    /// <summary>«Потребленное время» (Пв); правится, как и Ов, только там, где правился Труд («Изменить»; 16.10.2026).</summary>
    public FieldEntry ConsumedField { get; } = new() { Name = Labor.ConsumedShort, IsReadOnly = true, TimeValueInHours = true };

    /// <summary>«Отработанное время» (Ов).</summary>
    public FieldEntry SpentField { get; } = new() { Name = Labor.SpentShort, IsReadOnly = true, TimeValueInHours = true };

    public void AttachLaborTimeUnits(IReadOnlyList<MeasureUnit> units)
    {
        if (units.Count == 0) return;
        foreach (var field in new[] { ConsumedField, SpentField })
        {
            field.TimeUnits = units;
            field.TimeUnit = units.FirstOrDefault(u => u.IsBase) ?? units[0];
        }
    }

    private bool _syncingLabor;

    /// <summary>
    /// ПВ И ОВ ВМЕСТО ТРУДА (решение пользователя, 16.10.2026: Труд – расчётный, в таблицах объектов не выводится). Труд строки
    /// (<see cref="WorkField"/>, его читают окна) – их разница.
    /// </summary>
    public void ShowLabor(Labor labor)
    {
        _syncingLabor = true;
        ConsumedField.Value = WorkTimeRule.EditText(labor.Consumed);
        SpentField.Value = WorkTimeRule.EditText(labor.Spent);
        WorkField.Value = WorkTimeRule.EditText(labor.Work);
        _syncingLabor = false;
    }

    /// <summary>Пв и Ов строки (пусто либо ошибка – null).</summary>
    public Labor? CurrentLabor
        => Parse(ConsumedField.Value) is { } c && Parse(SpentField.Value) is { } s ? new Labor(c, s) : null;

    private static double? Parse(string? text)
        => string.IsNullOrWhiteSpace(text) ? 0d : WorkTimeRule.TryParse(text, out var v) ? v : null;

    // Правка Пв или Ов («Изменить») – Труд строки следом.
    private void OnLaborFieldChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_syncingLabor || e.PropertyName != nameof(FieldEntry.Value) || CurrentLabor is not { } l)
        {
            return;
        }

        _syncingLabor = true;
        WorkField.Value = WorkTimeRule.EditText(l.Work);
        _syncingLabor = false;
    }

    /// <summary>
    /// Последнее значение рабочего времени, ПРЕДЛОЖЕННОЕ САМОЙ СИСТЕМОЙ (при загрузке и при
    /// пересчёте от «Было»). По нему видно, трогал ли поле пользователь: совпадает — не
    /// трогал, и операция должна перенести труд по своим правилам, а не по числу из окна.
    /// </summary>
    public string LastWork { get; set; } = string.Empty;

    /// <summary>Пв и Ов строкой – по ней «Изменить» видит, правил ли пользователь накопители (16.10.2026).</summary>
    public string LaborText => $"{ConsumedField.Value}|{SpentField.Value}";

    /// <summary>Значок «Тип» (штучный/весовой/денежный) для формы — есть всегда.</summary>
    public FieldEntry TypeField { get; }

    /// <summary>Значок «Сч» (Составной) для формы — присутствует только при withFlags.</summary>
    public FieldEntry? CompositeField { get; }

    /// <summary>Значок «Вщ» (Сложный) для формы — присутствует только при withFlags.</summary>
    public FieldEntry? ComplexField { get; }

    /// <summary>Значок «Пл» (разряд) для формы — заводится при withFlags И withPlanned:
    /// разряд знает не всякое окно, а незаполненный значок рисуется пустым.</summary>
    public FieldEntry? PlannedField { get; }

    /// <summary>
    /// ЗАРЕЗЕРВИРОВАН ЛИ ОБЪЕКТ (решение пользователя, 12.09.2026): по нему в таблице окна
    /// рисуется значок «Рз» — звёздочка. Значение ставит окно из сведений об объекте
    /// (<c>MergeObjectInfo.Reserved</c>); у строк-результатов, которых ещё нет в базе, — «нет».
    /// </summary>
    public bool Reserved
    {
        get => _reserved;
        set
        {
            _reserved = value;

            // Строка формы показывает то же, что столбец таблицы (то же правило у «Пл»).
            // У «Станет» поле «Рз» СВОЁ — со словарём (см. AttachReserve): его не трогаем.
            if (ReserveField is not null && ReserveField.TraitChoices is null)
            {
                ReserveField.IconValue = value;
            }
        }
    }

    private bool _reserved;

    /// <summary>
    /// Разряд объекта для значка «Пл»: 0 — фактический, 1/2 — ОБЯЗАТЕЛЬСТВО в срок/просроченное,
    /// 3/4 — плановый без контрагента в срок/просроченный. Те же коды, что во всех списках
    /// (см. <c>ComplectRow.PlannedCode</c>). Значение ставит окно; по умолчанию фактический.
    ///
    /// Присваивание тянет за собой и строку формы: столбец таблицы читает это свойство прямо,
    /// а форме нужен FieldEntry — держать их порознь значило бы однажды забыть про один из двух.
    /// </summary>
    public int PlannedStatus
    {
        get => _plannedStatus;
        set
        {
            var changed = _plannedStatus != value;
            _plannedStatus = value;
            if (PlannedField is not null)
            {
                PlannedField.IconValue = value;
            }
            if (changed)
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(PlannedStatus)));
        }
    }

    private int _plannedStatus;

    /// <summary>
    /// СВОЙСТВА НАЗВАНИЯ С ВЫПАДАЮЩИМ СЛОВАРЁМ (решение пользователя, 11.09.2026; «Изменить», ярлык
    /// «Станет»): строки «Тип», «Сч», «Вщ» формы заменяются строками Фт, Сч, Вщ набора — у нового
    /// названия их выбирает пользователь. Таблица окна показывает те же поля (через <see cref="Traits"/>).
    /// </summary>
    public void AttachTraits(ObjectTraitFields traits)
    {
        Traits = traits;
        var at = Math.Max(0, FormFields.IndexOf(TypeField));
        FormFields.Remove(TypeField);
        if (CompositeField is not null)
        {
            FormFields.Remove(CompositeField);
        }

        if (ComplexField is not null)
        {
            FormFields.Remove(ComplexField);
        }

        foreach (var f in traits.All)
        {
            FormFields.Insert(Math.Min(at++, FormFields.Count), f);
        }
    }

    /// <summary>Свойства названия с выпадающим словарём (null — окно их не заводило).</summary>
    public ObjectTraitFields? Traits { get; private set; }

    /// <summary>
    /// ПОЛЕ «Рз» (решение пользователя, 12.09.2026, п. 12 ТЗ): у «Изменить» им снимают резерв.
    /// Ставится следом за свойствами названия — там же, где стои́т значок «Рз» в таблицах.
    /// </summary>
    public FieldEntry? ReserveField { get; private set; }

    /// <summary>Добавить строке поле «Рз» (см. <see cref="ReserveField"/>).</summary>
    public void AttachReserve(FieldEntry field)
    {
        // ПОЛЕ «Рз» У СТРОКИ ОДНО (замечено пользователем: в «Изменить» их стало два). Строка
        // заводит показное поле сама — со значком; окно «Изменить» подменяет его своим, со
        // словарём. Подменяем НА МЕСТЕ, чтобы порядок строк формы не менялся.
        var at = ReserveField is not null ? FormFields.IndexOf(ReserveField) : -1;
        if (at >= 0)
        {
            FormFields[at] = field;
            ReserveField = field;
            return;
        }

        ReserveField = field;
        at = Traits is not null && Traits.All.Count > 0
            ? FormFields.IndexOf(Traits.All[Traits.All.Count - 1]) + 1
            : FormFields.Count;
        FormFields.Insert(Math.Min(Math.Max(at, 0), FormFields.Count), field);
    }

    /// <summary>Составной ли объект (для значка «Сч» в таблице).</summary>
    public bool Composite { get; private set; }

    /// <summary>Сложный ли объект (для значка «Вщ» в таблице).</summary>
    public bool Complex { get; private set; }

    /// <summary>Задать признаки вложенности/вещественного состава (и синхронизировать значки формы).</summary>
    public void SetFlags(bool composite, bool complex)
    {
        Composite = composite;
        Complex = complex;
        if (CompositeField is not null) CompositeField.IconValue = composite;
        if (ComplexField is not null) ComplexField.IconValue = complex;
    }

    /// <summary>
    /// Строки формы «Поле/Значение»: [Сч, Вщ,] Название, [свойства,] числовые показатели по перечню
    /// измерителей.
    ///
    /// НАБЛЮДАЕМЫЙ СПИСОК, А НЕ ОБЫЧНЫЙ: строка «Рв» появляется и исчезает, пока окно открыто
    /// (галочка показа рабочего времени, Shift+Ctrl+W). С обычным списком таблица-форма о
    /// добавлении не узнавала, и клавиша по форме не работала вовсе.
    /// </summary>
    public System.Collections.ObjectModel.ObservableCollection<FieldEntry> FormFields { get; }

    /// <summary>
    /// Пользовательские свойства объекта из справочника (общий приём). У порождаемого
    /// объекта редактируемы, пока имени нет в справочнике; у существующего — только
    /// просмотр из справочника. Показываются в форме строками и в таблице столбцами
    /// (привязка по индексу: <c>CatalogProps[i].Value</c>).
    /// </summary>
    public IReadOnlyList<FieldEntry> CatalogProps { get; private set; } = new List<FieldEntry>();

    /// <summary>
    /// Задать свойства справочника: вставляются в форму после «Названия» (перед числами)
    /// и становятся столбцами таблицы.
    /// </summary>
    public void SetCatalogProps(IReadOnlyList<FieldEntry> props)
    {
        CatalogProps = props;
        var insertAt = FormFields.IndexOf(NameField) + 1;
        for (var i = 0; i < props.Count; i++)
        {
            FormFields.Insert(insertAt + i, props[i]);
        }
    }
    public string LastMass { get => LastOf(Measures.Mass); set => SetLast(Measures.Mass, value); }
    public string LastSum { get => LastOf(Measures.Sum); set => SetLast(Measures.Sum, value); }

    /// <summary>Последнее корректное значение показателя по измерителю.</summary>
    public string LastOf(Measure m) => _last[m.Code];

    /// <summary>Запомнить последнее корректное значение показателя.</summary>
    public void SetLast(Measure m, string value) => _last[m.Code] = value ?? string.Empty;

    /// <summary>Отображаемое название (для заголовков/сообщений).</summary>
    public string Name => NameField.Value;

    /// <summary>Названия из допсправочника валют — их окно передаёт при создании строки
    /// (один запрос на окно). null — окно о валютах не спрашивало.</summary>
    private readonly IReadOnlyCollection<string>? _currencyNames;

    /// <summary>
    /// Тип объекта для значка столбца «Тип» — код измерителя: 0 — штучный (есть количество),
    /// 1 — весовой (есть масса), 2 — денежный (есть номинал). Значения читаются из
    /// строковых полей (пусто/невалидно — ноль).
    /// </summary>
    public int ObjectType => AL.Services.AbstractNames.TypeCode(ObjectMeasure.Code, Name);

    /// <summary>Измеритель строки по набранным числам и названию (см. <see cref="ObjectType"/>).</summary>
    public Measure ObjectMeasure
    {
        get
        {
            // ВАЛЮТА ПЕРЕКРЫВАЕТ ЧИСЛА. Название, заведённое в допсправочнике валют, само по
            // себе означает «денежный» — так же считают списки объектов и справочник объектов
            // (см. CurrentObjectsViewModel.AddObjectTypeStatus и GetCatalogObjectTraits).
            // Прежде окна операций этого правила не знали, и объект «Рубль», записанный
            // количеством, был денежным в списке и штучным в операции.
            if (ObjectNumericRule.IsCurrencyName(_currencyNames, Name))
            {
                return Measures.Sum;
            }

            // ПО ВЕЛИЧИНЕ, А НЕ ПО ЗНАКУ. У части ОТРИЦАТЕЛЬНОГО объекта (планового выбытия,
            // обязательства) все числа отрицательные, но тип объекта тот же: проверка «> 0»
            // не находила ни одного заполненного поля и всем частям ставила значок штучного.
            // Точно так же исправлен отбор в CurrentObjectsViewModel.AddObjectTypeStatus.
            return Measures.All.FirstOrDefault(m => Math.Abs(ParseNum(Fld(m).Value)) > 0) ?? Measures.Qty;
        }
    }

    private static double ParseNum(string? s)
        => string.IsNullOrWhiteSpace(s)
            ? 0
            : (double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Any,
                CultureInfo.InvariantCulture, out var v) ? v : 0);
}
