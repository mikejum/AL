using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// Одна часть в окне «Разрезать» (ярлык «Стало»): название и числовые свойства.
/// Значения хранятся в <see cref="FieldEntry"/>, поэтому одинаково работают в таблице
/// (столбцы) и в форме («Поле/Значение»). Пересчёт числовых полей ведёт родитель
/// (<see cref="SplitOperationViewModel"/>), он же подписывается на изменения значений.
/// Для составного объекта части только для просмотра; для элементарного — правятся
/// (числовые поля последней части — авто-баланс, только чтение).
/// </summary>
public sealed class SplitPartRowViewModel : IFieldRow, System.ComponentModel.INotifyPropertyChanged
{
    /// <summary>
    /// СТРОКА УВЕДОМЛЯЕТ ТОЛЬКО О «ТИПЕ». Все прочие значения живут в <see cref="FieldEntry"/> и
    /// уведомляют сами; тип же вычисляется по трём полям сразу, и своего хранилища у него нет.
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
        "Количество" or "К" => QtyField,
        "Масса" or "М" => MassField,
        "Номинал" or "Н" => SumField,
        AL.Data.WorkTimeRule.Column or AL.Data.WorkTimeRule.Short => WorkField,
        "Контрагент" => CounterpartyField,
        // Пользовательские свойства объекта — по имени столбца (общий приём). Нужно, чтобы
        // механизм ввода пускал их в правку или блокировал по
        // <see cref="FieldEntry.IsReadOnly"/> строки.
        _ => CatalogProps.FirstOrDefault(p =>
                 string.Equals(p.Name, columnHeader, StringComparison.OrdinalIgnoreCase))
    };

    public SplitPartRowViewModel(string name, bool editable, bool hasQty, bool hasMass, bool hasSum,
        bool withFlags = false, System.Collections.Generic.IReadOnlyList<string>? nameSuggestions = null,
        bool withWork = false, bool workEditable = false, bool withCounterparty = false,
        bool withPlanned = false,
        System.Collections.Generic.IReadOnlyCollection<string>? currencyNames = null)
    {
        _currencyNames = currencyNames;
        // Редактируемое «Название» — с выпадающим списком существующих имён (общий механизм
        // быстрого ввода, как у полей фаз/операций): в режиме «Форма» появляется список +
        // подстановка при наборе. У нередактируемого имени список не нужен.
        NameField = new FieldEntry
        {
            Name = "Название", Value = name, IsReadOnly = !editable, Highlight = editable,
            Suggestions = editable ? nameSuggestions : null
        };
        QtyField = new FieldEntry { Name = "Количество", IsReadOnly = !editable || !hasQty };
        MassField = new FieldEntry { Name = "Масса", IsReadOnly = !editable || !hasMass };
        // Номинал редактируем только у ДЕНЕЖНОГО объекта (hasSum). Штучному/весовому его
        // задать нельзя — иначе объект превратился бы в денежный (правило: штучные/весовые
        // не переводятся в денежные). У денежного qty/mass, наоборот, недоступны.
        SumField = new FieldEntry { Name = "Номинал", IsReadOnly = !editable || !hasSum };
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
        QtyField.PropertyChanged += OnTypeSourceChanged;
        MassField.PropertyChanged += OnTypeSourceChanged;
        SumField.PropertyChanged += OnTypeSourceChanged;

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
                        Name = AL.Data.ObjectReserve.ShortName, IconKind = "Reserve",
                        IconValue = false, IsReadOnly = true
                    };
                    FormFields.Add(ReserveField);
                }
            }
        }

        FormFields.Add(NameField);
        FormFields.Add(QtyField);
        FormFields.Add(MassField);
        FormFields.Add(SumField);

        // РАБОЧЕЕ ВРЕМЯ — только там, где о нём просили (withWork). Правится оно НЕ везде:
        // «Изменить» открывает его лишь при включённом показе рабочего времени в параметрах,
        // прочие окна показывают для сведения. Правилу «ровно одно числовое поле» не
        // подчиняется — труд есть у объекта любого измерителя (см. WorkTimeRule).
        WorkField = new FieldEntry
        {
            Name = AL.Data.WorkTimeRule.Column,
            IsReadOnly = !workEditable,
            Highlight = workEditable
        };

        if (withWork)
        {
            FormFields.Add(WorkField);
        }

        // ДЕНЬГИ И ТРУД НЕСОВМЕСТИМЫ (решение пользователя). Операция «15. Рабочее время»
        // денежные объекты не принимает вовсе, а вот «Добавить», «Разрезать» и «Изменить»
        // денежный объект берут — и труд ему до сих пор вписать было можно: одно и то же
        // правило действовало в одном окне и не действовало в трёх соседних.
        //
        // Измеритель здесь не задан наперёд: в «Добавить» пользователь выбирает его на ходу,
        // вписывая одно из трёх чисел. Поэтому не разовая проверка в конструкторе, а слежение
        // за самими числами — доступность «Рв» пересчитывается при каждой правке.
        _workEditable = workEditable;
        if (withWork && workEditable)
        {
            QtyField.PropertyChanged += OnMeasureChanged;
            MassField.PropertyChanged += OnMeasureChanged;
            SumField.PropertyChanged += OnMeasureChanged;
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
    /// оно в списке строк формы. Место у строки прежнее: сразу за «Номиналом», перед
    /// «Контрагентом» и свойствами справочника.
    /// </summary>
    public void ShowWorkRow(bool show)
    {
        var at = FormFields.IndexOf(WorkField);
        if (show == (at >= 0))
        {
            return;
        }

        if (!show)
        {
            FormFields.RemoveAt(at);
            return;
        }

        var afterSum = FormFields.IndexOf(SumField);
        FormFields.Insert(afterSum < 0 ? FormFields.Count : afterSum + 1, WorkField);
    }

    /// <summary>
    /// РАЗРЕШИТЬ ИЛИ ЗАПРЕТИТЬ ПРАВКУ «Рв» на ходу. Нужно «Изменить»: там поле правится ровно
    /// по той же галочке, что и показывается. Запрет денежному объекту остаётся за
    /// <see cref="ApplyWorkAllowed"/> — он сильнее и проверяется тут же.
    /// </summary>
    public void SetWorkEditable(bool editable)
    {
        if (editable == _workEditable)
        {
            return;
        }

        _workEditable = editable;

        // Слежение за измерителем заводится только у правимого поля (см. конструктор):
        // подключаем и отключаем его вместе с правкой, иначе после включения запрет
        // «деньгам труд не назначается» перестал бы срабатывать.
        QtyField.PropertyChanged -= OnMeasureChanged;
        MassField.PropertyChanged -= OnMeasureChanged;
        SumField.PropertyChanged -= OnMeasureChanged;

        if (editable)
        {
            QtyField.PropertyChanged += OnMeasureChanged;
            MassField.PropertyChanged += OnMeasureChanged;
            SumField.PropertyChanged += OnMeasureChanged;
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
    /// ДЕНЕЖНОМУ ОБЪЕКТУ РАБОЧЕЕ ВРЕМЯ НЕ НАЗНАЧАЕТСЯ. Деньги — мера чужого труда, а не
    /// вместилище своего: вложить труд можно в вещь, но не в сумму. Денежным считается объект,
    /// у которого задан ТОЛЬКО номинал, — тот же признак, по которому Система определяет
    /// измеритель везде.
    ///
    /// УЖЕ ВПИСАННОЕ ЧИСЛО СТИРАЕМ: пользователь мог вписать труд, а потом набрать номинал —
    /// молча оставить число значило бы записать в базу то, что окно запрещает.
    /// </summary>
    private void ApplyWorkAllowed()
    {
        var money = HasNumber(SumField) && !HasNumber(QtyField) && !HasNumber(MassField);

        WorkField.IsReadOnly = !_workEditable || money;
        WorkField.Highlight = !WorkField.IsReadOnly;

        if (money && !string.IsNullOrWhiteSpace(WorkField.Value))
        {
            WorkField.Value = string.Empty;
            LastWork = string.Empty;
        }
    }

    /// <summary>Задано ли в поле ненулевое число (пустое и «0» — не задано).</summary>
    private static bool HasNumber(FieldEntry field)
    {
        var text = (field.Value ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return false;
        }

        return !double.TryParse(text.Replace('.', ','), NumberStyles.Any,
                   CultureInfo.CurrentCulture, out var v)
               || v != 0d;
    }

    /// <summary>
    /// «КОНТРАГЕНТ» — лицо, перед которым обязательство. Правится ТОЛЬКО в «Изменить» (в прочих
    /// окнах поле не выводится): в хозяйственной жизни долг переуступают, и обязательство должно
    /// уметь сменить контрагента, не теряя себя. У ФАКТИЧЕСКОГО объекта поле пустое и закрыто:
    /// обязательства нет — и контрагента нет (его затирает сама запись объекта).
    /// </summary>
    public FieldEntry CounterpartyField { get; } = new() { Name = "Контрагент", IsReadOnly = true };

    public FieldEntry NameField { get; }
    public FieldEntry QtyField { get; }
    public FieldEntry MassField { get; }
    public FieldEntry SumField { get; }

    /// <summary>Рабочее время порождаемого объекта (см. конструктор, withWork/workEditable).</summary>
    public FieldEntry WorkField { get; } = new() { Name = AL.Data.WorkTimeRule.Column, IsReadOnly = true };

    /// <summary>
    /// Последнее значение рабочего времени, ПРЕДЛОЖЕННОЕ САМОЙ СИСТЕМОЙ (при загрузке и при
    /// пересчёте от «Было»). По нему видно, трогал ли поле пользователь: совпадает — не
    /// трогал, и операция должна перенести труд по своим правилам, а не по числу из окна.
    /// </summary>
    public string LastWork { get; set; } = string.Empty;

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
    /// Разряд объекта для значка «Пл»: 0 — фактический, 1/2 — ОБЯЗАТЕЛЬСТВО в срок/просроченное,
    /// 3/4 — плановый без контрагента в срок/просроченный. Те же коды, что во всех списках
    /// (см. <c>ComplectRow.PlannedCode</c>). Значение ставит окно; по умолчанию фактический.
    ///
    /// Присваивание тянет за собой и строку формы: столбец таблицы читает это свойство прямо,
    /// а форме нужен FieldEntry — держать их порознь значило бы однажды забыть про один из двух.
    /// </summary>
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

    public int PlannedStatus
    {
        get => _plannedStatus;
        set
        {
            _plannedStatus = value;
            if (PlannedField is not null)
            {
                PlannedField.IconValue = value;
            }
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
    /// Строки формы «Поле/Значение»: [Сч, Вщ,] Название, [свойства,] Количество, Масса, Сумма.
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

    /// <summary>Последние корректные значения числовых полей (для возврата при ошибке ввода).</summary>
    public string LastQty { get; set; } = string.Empty;
    public string LastMass { get; set; } = string.Empty;
    public string LastSum { get; set; } = string.Empty;

    /// <summary>Отображаемое название (для заголовков/сообщений).</summary>
    public string Name => NameField.Value;

    /// <summary>Названия из допсправочника валют — их окно передаёт при создании строки
    /// (один запрос на окно). null — окно о валютах не спрашивало.</summary>
    private readonly System.Collections.Generic.IReadOnlyCollection<string>? _currencyNames;

    /// <summary>
    /// Тип объекта для значка столбца «Тип»: 0 — штучный (есть количество),
    /// 1 — весовой (есть масса), 2 — денежный (есть номинал). Значения читаются из
    /// строковых полей (пусто/невалидно — ноль).
    /// </summary>
    public int ObjectType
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
                return 2;
            }

            // ПО ВЕЛИЧИНЕ, А НЕ ПО ЗНАКУ. У части ОТРИЦАТЕЛЬНОГО объекта (планового выбытия,
            // обязательства) все числа отрицательные, но тип объекта тот же: проверка «> 0»
            // не находила ни одного заполненного поля и всем частям ставила значок штучного.
            // Точно так же исправлен отбор в CurrentObjectsViewModel.AddObjectTypeStatus.
            var quantity = Math.Abs(ParseNum(QtyField.Value));
            var mass = Math.Abs(ParseNum(MassField.Value));
            var nominal = Math.Abs(ParseNum(SumField.Value));
            return quantity > 0 ? 0 : (mass > 0 ? 1 : (nominal > 0 ? 2 : 0));
        }
    }

    private static double ParseNum(string? s)
        => string.IsNullOrWhiteSpace(s)
            ? 0
            : (double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Any,
                CultureInfo.InvariantCulture, out var v) ? v : 0);
}
