using System.Globalization;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>
/// Звено строки пути под заголовком: название и номер уровня. Одно на оба окна —
/// в «Комплектности» это уровень вложенности, в «Истории объекта» — объект, через
/// который проходили кнопкой «Перейти».
/// </summary>
public sealed class PathItem
{
    public PathItem(string name, int level, bool isLast, ObjectHistoryNode? node = null)
    {
        Name = name;
        Level = level;
        IsLast = isLast;
        Node = node;
    }

    public string Name { get; }

    /// <summary>Номер уровня: 0 — исходный объект.</summary>
    public int Level { get; }

    /// <summary>Последнее звено — текущее положение, разделитель после него не нужен.</summary>
    public bool IsLast { get; }

    /// <summary>
    /// Узел дерева, если звено показывает положение внутри показанной иерархии
    /// (хвост пути). Пусто — звено означает уровень, на который нужно перейти.
    /// </summary>
    public ObjectHistoryNode? Node { get; }
}

/// <summary>
/// Узел истории — один объект.
///
/// История разнесена по двум ярлыкам. «Предки» — из чего объект собран, «Потомки» —
/// во что он превратился. Оба дерева обычные: узел и его <see cref="Children"/>,
/// поэтому и линии связи в них рисуются одинаково.
/// </summary>
public sealed partial class ObjectHistoryNode : ObservableObject
{
    public ObjectHistoryNode(int id, string name, DateTime editDate, int operationNumber,
        bool composite, bool complex, int plannedStatus, string subject = "", bool isChange = false,
        int? quantity = null, double? mass = null, decimal? sum = null, bool isAuto = false,
        int creation = 0, bool obligation = false, DateTime? departed = null, bool truncated = false,
        double? workTime = null, bool reserved = false, bool negative = false)
    {
        // ОТРИЦАТЕЛЬНЫЙ — по всем измерителям (признак узла истории, этап 6 «новых измерителей»,
        // 02.10.2026) либо по тройке, которую узел несёт сам.
        Negative = negative || quantity < 0 || mass < 0d || sum < 0m;
        Reserved = reserved;
        WorkTime = workTime;
        Obligation = obligation;
        Departed = departed;
        Truncated = truncated;
        Id = id;
        Name = name;
        EditDate = editDate;
        OperationNumber = operationNumber;
        Composite = composite;
        Complex = complex;
        PlannedStatus = plannedStatus;
        Subject = subject;
        IsChange = isChange;
        Quantity = quantity;
        Mass = mass;
        Sum = sum;
        IsAuto = isAuto;
        Creation = creation;
    }

    /// <summary>Отрицательный объект (плановое выбытие): хоть один показатель меньше нуля.</summary>
    public bool Negative { get; }

    public int Id { get; }

    public string Name { get; }

    public DateTime EditDate { get; }

    public int OperationNumber { get; }

    /// <summary>Объект создан служебной (авто-) операцией: соединение/склейка или разделение.</summary>
    public bool IsAuto { get; }

    /// <summary>Как создан объект: 0 — пользователем, 1 — автоматически, 2 — контрагентом.
    /// Используется для значка в столбце «Тип» (как в «Текущих операциях»).</summary>
    public int Creation { get; }

    /// <summary>Тип операции (для столбца «Тип» в истории).</summary>
    public string OperationTypeText => OperationNumber switch
    {
        1 => "Добавление",
        2 => "Сбор",
        3 => "Разрезание",
        4 => "Разделение",
        5 => "Разборка",
        6 => "Плавка",
        7 => "Расплавка",
        8 => "Разложение",
        9 => "Изменение",
        10 => "Актуализация",
        // ⚠️ ПЕРЕДАЧА И ПОЛУЧЕНИЕ — ОДНА ОПЕРАЦИЯ, ДВА ИМЕНИ. В базе у обеих записан номер 11;
        // какое из имён показать, решает СТОРОНА смотрящего, и номер сюда приходит уже
        // подставленный (см. AccessReferenceRepository.History). Номеров «Взять в долг»,
        // «Купля», «Продажа», «Возврат» как ОПЕРАЦИЙ больше нет: это либо действия человека,
        // либо взгляд одной из сторон на одну и ту же передачу.
        11 => "Передача",
        22 => "Получение",
        14 => "Удаление",
        15 => "Рабочее время",
        16 => "Исправление",
        17 => "Отмена",
        33 => "Потребление",   // «Потребить» (05.10.2026; см. Consumption)
        34 => "Начисление труда",   // «Начислить труд» (15.10.2026; см. OperationLabor)
        20 => "Автосоединение", // служебная: авто-соединение одинаковых объектов
        _ => string.Empty
    };

    public bool Composite { get; }

    public bool Complex { get; }

    /// <summary>
    /// Значок «Пл»: 0 — фактический; 1/2 — ОБЯЗАТЕЛЬСТВО в срок/просроченное; 3/4 — плановый
    /// БЕЗ контрагента в срок/просроченный. Те же коды, что в списках объектов.
    /// </summary>
    public int PlannedStatus { get; }

    /// <summary>
    /// ЗАРЕЗЕРВИРОВАН ЛИ ОБЪЕКТ (решение пользователя, 12.09.2026): по нему в дереве рисуется
    /// значок «Рз» — там же, где «Пл» (см. ObjectReserve).
    /// </summary>
    public bool Reserved { get; }

    /// <summary>
    /// ОБЯЗАТЕЛЬСТВО — плановый объект с контрагентом. Нужен перетаскиванию: операции,
    /// запрещающие обязательства, спрашивают именно его. Прежде узел его не нёс вовсе, и
    /// обязательство утекало из дерева истории в «Разобрать» и «Разрезать» мимо запрета.
    /// </summary>
    public bool Obligation { get; }

    /// <summary>Дата выбытия (пусто — объект жив). По дереву это надо видеть.</summary>
    public DateTime? Departed { get; }

    /// <summary>Объект выбыл: операции с ним невозможны.</summary>
    public bool IsDeparted => Departed is not null;

    /// <summary>Дата выбытия для столбца.</summary>
    public string DepartedText => IsUnknownRow ? "?" : Departed is DateTime d
        ? d.ToString("dd-MM-yyyy HH:mm", System.Globalization.CultureInfo.CurrentCulture)
        : string.Empty;

    /// <summary>Ветвь обрезана глубиной — не то же, что «предков больше нет».</summary>
    public bool Truncated { get; }

    /// <summary>Субъект, у которого числился объект.</summary>
    public string Subject { get; }

    /// <summary>Тот же объект до правки (операция «Изменить»): связь идёт от значка к значку.</summary>
    public bool IsChange { get; }

    /// <summary>Количество: в дереве не показывается, нужно режимам «Таблица» и «Форма».</summary>
    public int? Quantity { get; }

    public double? Mass { get; }

    public decimal? Sum { get; }

    private Amounts _values;

    /// <summary>
    /// ВЕЛИЧИНЫ ПО ВСЕМ ИЗМЕРИТЕЛЯМ (этап 6 «новых измерителей», 02.10.2026): прежняя тройка не
    /// знала объёма, длины и площади. Не заданы – из тройки.
    /// </summary>
    public Amounts Values
    {
        get => _values.IsEmpty ? Amounts.Of(Quantity, Mass, Sum) : _values;
        init => _values = value;
    }

    /// <summary>
    /// ПОКАЗЫВАЕМЫЕ ИЗМЕРИТЕЛИ ОКНА (этап 6 «новых измерителей», 02.10.2026): строки О, Д, П формы
    /// – по правилу окна (см. MeasureDisplay); не задано – показ включён либо величина есть у узла.
    /// </summary>
    public Func<Measure, bool>? MeasureShown { get; set; }

    /// <summary>
    /// Тип объекта для значка столбца «Фт» – код измерителя (0 штучный … 5 плоский; см. Measures).
    /// </summary>
    // ПО НЕНУЛЕВОМУ ПОЛЮ, а не «> 0»: у планового удаления величина отрицательная,
    // но тип объекта тот же. Ровно так считают и списки объектов.
    public int ObjectType => AL.Services.AbstractNames.TypeCode(Values.FirstNonZero()?.Code ?? 0, Name);

    /// <summary>Ветвь: предки узла либо, в половине потомков, его потомки.</summary>
    public List<ObjectHistoryNode> Children { get; } = new();

    /// <summary>Узел из дерева потомков (ярлык «Потомки») — влияет только на подсветку родства.</summary>
    public bool IsForward { get; set; }

    /// <summary>Объект, в который этот вошёл (для подсветки родства).</summary>
    public ObjectHistoryNode? Consumer { get; set; }

    /// <summary>Уровень вложенности (0 — выбранный объект).</summary>
    public int Depth { get; set; }

    /// <summary>Последний среди соседей — вертикаль от него дальше не продолжается.</summary>
    public bool IsLastChild { get; set; } = true;

    /// <summary>Шаг уровня — он же ширина значка раскрытия. Целый, чтобы линии были ровно в пиксель.</summary>
    public const double Step = 16;

    /// <summary>Половина шага: на ней стоят вертикали столбца.</summary>
    public const double Half = 8;

    /// <summary>
    /// СТРОКА ВОПРОСОВ «Составных частей» (решение пользователя, 18.09.2026): не объект, а признание,
    /// что состав узла не установить. Во всех столбцах — вопрос.
    /// </summary>
    public bool IsUnknownRow { get; init; }

    public string TimeText => IsUnknownRow ? "?" : EditDate.ToString("dd-MM-yyyy HH:mm", CultureInfo.CurrentCulture);

    public string OperationText => IsUnknownRow ? "?" : OperationNumber > 0
        ? OperationNumber.ToString(CultureInfo.CurrentCulture)
        : string.Empty;

    /// <summary>Новый интерфейс величин (05.10.2026): число и единица (см. UnitShow). Выбрана единица в списке «Ед.» –
    /// число в ней (деревья «Составных частей», «Разобрать», сеть «Истории»; 10.10.2026).</summary>
    public string NumberText
    {
        get
        {
            if (IsUnknownRow || ChosenUnit?.Unit is not { } unit || Values.FirstNonZero() is not { } own)
            {
                return UnitShow.Number(Name, Values, IsUnknownRow);
            }

            var value = Values.Value(own);
            var shown = unit.Ratio == 1d ? value : Math.Round(value / (decimal)unit.Ratio, 4, MidpointRounding.AwayFromZero);
            return shown != 0m ? shown.ToString("#,##0.####", CultureInfo.CurrentCulture) : string.Empty;
        }
    }

    public string UnitText => UnitShow.Unit(Name, Values, IsUnknownRow);

    private IReadOnlyList<UnitChoice>? _unitChoices;
    private UnitChoice? _chosenUnit;
    private bool _chosenSet;

    /// <summary>
    /// «ЕД.» ДЕРЕВА – СПИСОК ЕДИНИЦ СВОЕГО ФОРМАТА (у денег – валюты названия; решение пользователя, 10.10.2026: как в
    /// таблицах). Выбор меняет только показ «Числа» строки.
    /// </summary>
    public IReadOnlyList<UnitChoice> UnitChoices
        => _unitChoices ??= IsUnknownRow || Values.FirstNonZero() is not { } own
            ? Array.Empty<UnitChoice>()
            : UnitPicker.OfMeasure(own, UnitShow.Units, UnitShow.CurrencyOf(Name));

    /// <summary>Выбирать есть из чего – список отзывается на мышь (иначе галочки нет).</summary>
    public bool CanChooseUnit => UnitChoices.Count > 1;

    /// <summary>Выбранная единица: по умолчанию – единица названия, иначе текущая, иначе основная (как в таблицах).</summary>
    public UnitChoice? ChosenUnit
    {
        get
        {
            if (!_chosenSet)
            {
                _chosenSet = true;
                if (Values.FirstNonZero() is { } own && !IsUnknownRow)
                {
                    var preferred = UnitPicker.Preferred(UnitShow.Units, UnitShow.NameUnitOf(Name), own, UnitShow.CurrencyOf(Name));
                    _chosenUnit = UnitChoices.FirstOrDefault(c => c.Unit?.Id == preferred?.Id);
                }
            }

            return _chosenUnit;
        }
        set
        {
            if (value is null || ReferenceEquals(value, _chosenUnit))
            {
                return;
            }

            _chosenSet = true;
            _chosenUnit = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(NumberText));
        }
    }

    /// <summary>Количество (пусто, если у объекта его нет); дробное («Трассировка»: в единице отчёта, например в сотнях – 19.10.2026) – как прочие измерители.</summary>
    public string QuantityText => IsUnknownRow || MissingInTrace(Measures.Qty) ? "?"
        : Values[Measures.Qty] is decimal q && q != decimal.Truncate(q) ? FormatMeasure(q) : FormatNum(Quantity);

    /// <summary>Масса — не более четырёх знаков после запятой.</summary>
    public string MassText => IsUnknownRow || MissingInTrace(Measures.Mass) ? "?" : FormatMass(Mass);

    /// <summary>Сумма — денежный формат.</summary>
    public string SumText => IsUnknownRow || MissingInTrace(Measures.Sum) ? "?" : FormatMoney(Sum);

    /// <summary>Объём, длина, площадь – не более четырёх знаков (этап 6 «новых измерителей»).</summary>
    public string VolumeText => MeasureText(Measures.Volume);

    public string LengthText => MeasureText(Measures.Length);

    public string AreaText => MeasureText(Measures.Area);

    /// <summary>Величина измерителя для показа: пусто – нет либо ноль.</summary>
    public string MeasureText(Measure m) => IsUnknownRow || MissingInTrace(m) ? "?" : FormatMeasure(Values[m]);

    /// <summary>
    /// СЕТЬ «ТРАССИРОВКИ» – «?» ВМЕСТО ПУСТОТЫ (решение пользователя, 22.10.2026, как в отчёте): измерителя у объекта нет либо доля узла
    /// неизвестна. Показываются только выбранные в окне «Данные» – прочие столбцы спрятаны.
    /// </summary>
    private bool MissingInTrace(Measure m) => IsTraceNet && ShowMissingMeasures && Values[m] is null;

    /// <summary>Показывать ли «?» у пустого измерителя в сети трассировки.</summary>
    public bool ShowMissingMeasures { get; init; } = true;

    /// <summary>Дробная величина: не более четырёх знаков, ноль – пусто (как масса).</summary>
    public static string FormatMeasure(decimal? value)
        => value is null || value.Value == 0m ? string.Empty
            : Math.Round(value.Value, 4, MidpointRounding.AwayFromZero).ToString("#,##0.####", CultureInfo.CurrentCulture);

    /// <summary>Рабочее время объекта (столбец «Рв»).</summary>
    public double? WorkTime { get; }

    /// <summary>Рабочее время — два знака после запятой.</summary>
    public string WorkText => IsUnknownRow || IsTraceNet && WorkTime is null ? "?" : AL.Data.WorkTimeRule.Text(WorkTime);

    private static string FormatNum(int? value)
        => value is null or 0 ? string.Empty : value.Value.ToString("#,##0", CultureInfo.CurrentCulture);

    private static string FormatMass(double? value)
        => value is null || value.Value == 0 ? string.Empty
            : Math.Round(value.Value, 4, MidpointRounding.AwayFromZero)
                .ToString("#,##0.####", CultureInfo.CurrentCulture);

    private static string FormatMoney(decimal? value)
        => value is null || value.Value == 0 ? string.Empty
            : value.Value.ToString("N2", CultureInfo.CurrentCulture);

    private List<FieldEntry>? _formFields;

    /// <summary>
    /// Те же поля построчно — для режима «Форма». Набор и порядок совпадают с
    /// «Вложенностью»: окна должны выглядеть одинаково.
    /// </summary>
    public List<FieldEntry> FormFields => _formFields ??= BuildFormFields();

    /// <summary>
    /// Собрать строки формы. Отдельным методом, а не одним списком: строка «Рабочее время»
    /// появляется не всегда — она живёт по той же галочке «Показывать в таблицах поле
    /// Рабочего времени», что и одноимённый столбец таблицы и дерева. Прежде поле «Рв» было
    /// в таблице, но ни в форме, ни в дереве его не было вовсе — три режима одного окна
    /// показывали разное (замечено пользователем).
    /// </summary>
    private List<FieldEntry> BuildFormFields()
    {
        var fields = new List<FieldEntry>
    {
        // «Тип» — значок ИЗМЕРИТЕЛЯ (штучный/весовой/денежный), первым, как и столбец таблицы.
        // Со строкой «Тип операции» ниже они не спорят: та подписана полностью именно поэтому.
        new() { Name = "Фт", IconKind = "ObjectType", IconValue = ObjectType, IsReadOnly = true },
        new() { Name = "Сч", IconKind = "Composite", IconValue = Composite, IsReadOnly = true },
        new() { Name = "Вщ", IconKind = "Complex", IconValue = Complex, IsReadOnly = true },
        new() { Name = "Пл", IconKind = "Future", IconValue = PlannedStatus, IsReadOnly = true },
        // «Рз» — там же, где «Пл» (решение пользователя, 12.09.2026).
        new()
        {
            Name = AL.Data.ObjectReserve.ShortName, IconKind = "Reserve",
            IconValue = Reserved, IsReadOnly = true
        },
        new() { Name = "Объект", Value = Name, IsReadOnly = true },
        new() { Name = "Поступил", Value = TimeText, IsReadOnly = true },
        new() { Name = "Выбыл", Value = DepartedText, IsReadOnly = true },
        new() { Name = "№ операции", Value = OperationText, IsReadOnly = true },
        // «ТИП ОПЕРАЦИИ», а не «Тип»: в таблице и в дереве столбец «Тип» — это значок
        // измерителя (штучный/весовой/денежный), и одно слово означало в одном окне разное.
        new() { Name = "Тип операции", Value = OperationTypeText, IsReadOnly = true },
        new()
        {
            Name = "Кем",
            // Три значения, как и в столбце «Кем» таблицы: 0 — пользователь, 1 — автоматически,
            // 2 — контрагент. Прежде форма знала два, и объект контрагента подписывался
            // «пользователем» — форма и таблица противоречили друг другу на одной строке.
            Value = Creation switch { 1 => "автоматически", 2 => "контрагентом", _ => "пользователем" },
            IsReadOnly = true
        },
        new() { Name = "Количество", Value = QuantityText, IsReadOnly = true },
        new() { Name = "Масса", Value = MassText, IsReadOnly = true },
        new() { Name = "Номинал", Value = SumText, IsReadOnly = true },
    };

        // О, Д, П – по правилу показа окна (этап 6 «новых измерителей», 02.10.2026).
        foreach (var m in MeasureDisplay.Hideable)
        {
            if (MeasureShown?.Invoke(m) ?? MeasureDisplay.IsShown(m, new[] { Values }))
            {
                fields.Add(new FieldEntry { Name = m.Field, Value = MeasureText(m), IsReadOnly = true });
            }
        }

        // МЕСТО СТРОКИ — то же, что у столбца: между «Номиналом» и «Субъектом». Форма и
        // дерево должны читаться одинаково, иначе одно окно в двух режимах перечисляет
        // одни и те же числа в разном порядке.
        if (UserSettings.Current.ShowWorkTime)
        {
            fields.Add(new FieldEntry
            {
                // Имя поля в модели полное; ПОКАЗЫВАЕТСЯ «Рв» с подсказкой, как в таблице
                // (LocField, решение пользователя, 29.09.2026).
                Name = AL.Data.WorkTimeRule.Column,
                Value = WorkText,
                IsReadOnly = true
            });
        }

        fields.Add(new FieldEntry { Name = "Субъект", Value = Subject, IsReadOnly = true });
        return fields;
    }

    /// <summary>
    /// ЗАБЫТЬ СОБРАННЫЕ СТРОКИ ФОРМЫ. Строка «Рабочее время» появляется в них по галочке
    /// показа, а собираются они однажды и запоминаются; галочку же переключают и при
    /// открытом окне (Ctrl+Shift+W). Пересобирать узлы ради этого незачем — довольно
    /// забыть готовое, и следующее обращение сложит форму заново.
    /// </summary>
    internal void ForgetFormFields() => _formFields = null;

    /// <summary>Отступ ветви; табличные столбцы при этом не смещаются.</summary>
    /// <summary>
    /// Отступ ветви: в дереве — по уровню, в сети — за самой широкой дорожкой (см. ObjectNetwork).
    /// В сети «столбцы связи» шаблона пустуют (линий у строки нет, ветвей нет), поэтому отступ
    /// сети уменьшен на них — иначе между дорожками и названием зиял бы разрыв.
    /// </summary>
    public System.Windows.Thickness BranchIndent => IsNetworkRow
        ? new(Math.Max(0, NetIndent - Step), 0, 0, 0)
        : new(Depth * Step, 0, 0, 0);

    // ===== Сеть (четвёртый вид «Истории объекта», см. ObjectNetwork) =====

    /// <summary>Строка сети: связи рисуются дорожками (NetLines), а не ветвями.</summary>
    public bool IsNetworkRow { get; set; }

    /// <summary>Отрезки дорожек внутри строки (координаты в пикселях строки).</summary>
    public List<NetSegment> NetLines { get; } = new();

    /// <summary>Положение кружка узла на его дорожке (кружок 8×8).</summary>
    public System.Windows.Thickness NetNodeMargin { get; set; }

    /// <summary>Отступ названия за дорожками — один на все строки сети.</summary>
    public double NetIndent { get; set; }

    /// <summary>Из чего объект получен (в сети — ближайшие предки; для подсветки родства).</summary>
    public List<ObjectHistoryNode> NetParents { get; } = new();

    /// <summary>Во что объект вошёл (в сети — ближайшие потомки).</summary>
    public List<ObjectHistoryNode> NetChildren { get; } = new();

    /// <summary>Ветвь раскрыта (хранится в узле, а не в контейнере дерева).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SquareDown))]
    [NotifyPropertyChangedFor(nameof(LineDown))]
    private bool _isExpanded = true;

    /// <summary>Есть ли что раскрывать — от этого зависит значок.</summary>
    public bool HasBranches => Children.Count > 0;

    /// <summary>
    /// Найденная вещественная часть (только в дереве «Вещественного состава»): простой
    /// элементарный объект, на котором поиск остановился. Такие строки подсвечиваются —
    /// они и есть ответ, остальные узлы лишь путь к нему. В «Истории объекта» всегда
    /// false: там такого понятия нет.
    /// </summary>
    public bool IsMaterialPart { get; init; }

    /// <summary>
    /// Последнее звено в строке пути. Нужно, чтобы у него не рисовалась стрелка: она
    /// разделяет звенья, а не завершает строку (в «Истории объекта» так же).
    /// </summary>
    [ObservableProperty]
    private bool _isLastPathItem;

    /// <summary>
    /// Вид ветви в ДЕРЕВЕ НАВИГАЦИИ по справочникам: 0 — справочник, 1 — свойство,
    /// 2 — свойство с дополнительным справочником. В остальных деревьях не используется.
    ///
    /// Геометрия строки (линии, отступы, квадратики) у всех деревьев одна, поэтому и узел
    /// один: заводить третий тип со своей копией геометрии нельзя.
    /// </summary>
    public int NavKind { get; init; }

    /// <summary>Куда ведёт ветвь (для дерева навигации). Null — переход не предусмотрен.</summary>
    public object? NavTarget { get; init; }

    /// <summary>
    /// Номер окна из общей схемы нумерации — показывается отдельным столбцом дерева
    /// навигации: корневой справочник = «1», допсправочник = его номер в реестре.
    /// </summary>
    public string NavNumber { get; init; } = string.Empty;

    /// <summary>
    /// Дерево структуры: ЧИСЛОВОЕ поле (решение пользователя, 05.10.2026) – имя показывается со
    /// звёздочкой («Калории*»), см. AL.Data.NumericField.
    /// </summary>
    public bool NavNumeric { get; init; }

    /// <summary>Дерево структуры: ССЫЛОЧНОЕ поле – связь с субъектом (10.10.2026), имя с двумя звёздочками («Хозяин**»).</summary>
    public bool NavLink { get; init; }

    /// <summary>Подпись строки дерева структуры: имя, у числового поля – со звёздочкой, у ссылочного – с двумя.</summary>
    public string NavCaption => NavCaptionOverride
                                ?? (NavLink ? Name + AL.Data.SubjectLink.Mark : NavNumeric ? Name + AL.Data.NumericField.Mark : Name);

    /// <summary>Подпись строки вместо имени поля (ветвь «Контрагенты (обязательства)» – это поле «Имя», 07.10.2026).</summary>
    public string? NavCaptionOverride { get; set; }

    /// <summary>Раздел первого уровня общего дерева свойств.</summary>
    [ObservableProperty]
    private bool _navSection;

    /// <summary>Своя подсказка строки дерева (разделы вкладки «Отношения с…», 07.10.2026); null – подсказка по имени поля.</summary>
    public string? NavTip { get; set; }

    /// <summary>Дерево структуры: поле скрыто (перечёркнутый глаз в столбце «Вид»).</summary>
    public bool NavHidden { get; set; }

    /// <summary>Дерево структуры: рисовать открытый глаз (видимое поле; у корня-таблицы — нет).</summary>
    public bool NavShowOpenEye { get; set; }

    /// <summary>Дерево структуры: строка в режиме ввода имени (показывается поле ввода).</summary>
    [ObservableProperty]
    private bool _isEditing;

    /// <summary>Дерево структуры: правимое имя поля (в режиме ввода).</summary>
    [ObservableProperty]
    private string _editingName = string.Empty;

    /// <summary>
    /// Подсветка НАЙДЕННОГО ВЕЩЕСТВА — на весь столбец иерархии, бледно-жёлтым. Так
    /// видно ответ целиком, а не одно название.
    /// </summary>
    public System.Windows.Media.Brush MaterialPartBrush => IsMaterialPart
        ? MaterialPartFill
        : System.Windows.Media.Brushes.Transparent;

    private static readonly System.Windows.Media.Brush MaterialPartFill = Freeze("#FFF6C8");

    /// <summary>
    /// Сквозные вертикали: связи соседних уровней, проходящие через эту строку насквозь.
    /// </summary>
    public List<System.Windows.Thickness> Guides { get; } = new();

    // ===== Линии связи =====
    //
    // Связь всегда идёт от значка родителя к столбцу потомка. В половине потомков всё
    // то же самое, только верх и низ поменяны местами — там дерево растёт вверх.

    /// <summary>
    /// Приходящая связь от родителя: только у составных частей. Изменение — тот же
    /// объект, а не часть, и связывается отдельно (см. <see cref="ChangeUp"/>).
    /// </summary>
    // В СЕТИ ЛИНИЙ ДЕРЕВА НЕТ: связи там рисуют дорожки (NetLines), а ветвей, поперечин и
    // хвостиков быть не должно (остатки дерева замечены пользователем на строках «изменения»).
    private bool HasParentLink => !IsNetworkRow && Depth > 0 && !IsChange;

    private bool HasSiblingTrunk => !IsNetworkRow && !IsLastChild && !IsChange;


    /// <summary>Вертикаль столбца сверху до перелома — приход связи от родителя.</summary>
    public bool LineUp => HasParentLink;

    /// <summary>Вертикаль столбца от перелома вниз — продолжение к следующим соседям.</summary>
    public bool LineDown => HasSiblingTrunk;

    /// <summary>Поперечина от вертикали столбца к своему значку.</summary>
    public bool LineAcross => HasParentLink;

    /// <summary>
    /// Вертикаль вниз от значка — к своим ветвям. У свёрнутого узла не рисуется.
    /// Годится и для составных частей, и для изменения: у объекта одна создавшая
    /// операция, поэтому вместе они не встречаются и линии не спорят.
    /// </summary>
    public bool SquareDown => IsExpanded && Children.Count > 0;

    /// <summary>
    /// Вертикаль сверху к своему значку — приход связи по изменению. Изменение стоит
    /// на уровне родителя, поэтому линия идёт от центра его значка прямо вниз.
    /// </summary>
    public bool ChangeUp => IsChange && !IsNetworkRow;

    /// <summary>
    /// Хвостик от конца связи к названию объекта.
    ///
    /// Связь — и поперечина составной части, и вертикаль изменения — доводится до
    /// центра значка раскрытия. У объекта без ветвей значка нет, и линия обрывалась
    /// на полпути, не доходя до названия: у нижних строк дерева казалось, что
    /// горизонтальной линии нет вовсе. Хвостик достаёт от центра значка до ячейки
    /// названия и ставится только там, где значка нет, а связь есть.
    /// </summary>
    public bool TailAcross => !IsNetworkRow && !HasBranches && (HasParentLink || IsChange);

    // ===== Подсветка родства =====

    /// <summary>0 — обычная строка, 1 — предок текущей, 2 — потомок текущей.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowBrush))]
    private int _relation;

    /// <summary>Фон строки в столбце иерархии: предки бледно-зелёные, потомки бледно-розовые.</summary>
    public System.Windows.Media.Brush RowBrush => Relation switch
    {
        1 => GreenBrush,
        2 => PinkBrush,
        _ => System.Windows.Media.Brushes.Transparent
    };

    /// <summary>Текущая (выделенная) строка — ячейка названия выделяется как в таблицах.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameBackground))]
    [NotifyPropertyChangedFor(nameof(NameForeground))]
    private bool _isCurrent;

    /// <summary>Фон ячейки названия: и текущая, и помеченные Ctrl+щелчком строки — синие,
    /// как обычное множественное выделение в таблицах.</summary>
    public System.Windows.Media.Brush NameBackground =>
        IsCurrent || IsMarked ? SelectedBrush : IsFind ? FindBrush : System.Windows.Media.Brushes.Transparent;

    /// <summary>
    /// «ТРАССИРОВКА», СЕТЬ (решения пользователя, 17.10.2026): итоговый объект – отвечает условиям забора; подсвечен жёлтым, название
    /// полужирным.
    /// </summary>
    public bool IsFind { get; init; }

    public System.Windows.FontWeight NameWeight => IsFind ? System.Windows.FontWeights.SemiBold : System.Windows.FontWeights.Normal;

    /// <summary>За узлом искомое определить невозможно («Трассировка», 17.10.2026) – после названия пометка.</summary>
    public bool Impossible { get; init; }

    /// <summary>
    /// «ТРАССИРОВКА», СЕТЬ (решение пользователя, 17.10.2026): Ов, Пв и «Труд» – по настройкам отчёта. <see cref="ShowWork"/> = null – прочие
    /// окна «Истории»: «Труд» по галочке «Параметров системы» (стиль строки берёт привязку к ней).
    /// </summary>
    public bool? ShowWork { get; init; }

    public bool IsTraceNet => ShowWork is not null;

    public System.Windows.Visibility TraceWorkVisibility => ShowWork == true ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

    public bool ShowSpent { get; init; }

    public bool ShowConsumed { get; init; }

    public double? Spent { get; init; }

    public double? Consumed { get; init; }

    public string SpentText => IsUnknownRow || IsTraceNet && Spent is null ? "?" : AL.Data.WorkTimeRule.Text(Spent);

    public string ConsumedText => IsUnknownRow || IsTraceNet && Consumed is null ? "?" : AL.Data.WorkTimeRule.Text(Consumed);

    private static readonly System.Windows.Media.Brush FindBrush = Freeze("#FFE98A");

    /// <summary>Цвет названия: на синем фоне — белый.</summary>
    public System.Windows.Media.Brush NameForeground =>
        IsCurrent || IsMarked ? System.Windows.Media.Brushes.White : System.Windows.Media.Brushes.Black;

    private static readonly System.Windows.Media.Brush SelectedBrush = Freeze("#0078D7");
    private static readonly System.Windows.Media.Brush GreenBrush = Freeze("#E6F4E6");
    private static readonly System.Windows.Media.Brush PinkBrush = Freeze("#FBE9EF");

    private static System.Windows.Media.Brush Freeze(string color)
    {
        var brush = new System.Windows.Media.SolidColorBrush(
            (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// Строка выделена в дереве. Связано с <c>TreeViewItem.IsSelected</c> в обе
    /// стороны, поэтому выделение можно задать из view-модели — например, щелчком
    /// по звену строки пути.
    /// </summary>
    [ObservableProperty]
    private bool _isSelectedNode;

    /// <summary>
    /// Узел помечен для МНОЖЕСТВЕННОГО отбора (Ctrl+щелчок в дереве «Разобрать»): такие
    /// узлы можно перетащить в окошко выбора все разом. Обычное выделение (одна строка)
    /// живёт отдельно — через <see cref="IsSelectedNode"/>/<see cref="IsCurrent"/>.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameBackground))]
    [NotifyPropertyChangedFor(nameof(NameForeground))]
    private bool _isMarked;

    /// <summary>
    /// Цепочка от корня дерева до узла, сам корень не включается: у корня
    /// <see cref="Consumer"/> пуст, остальным его проставляет разбор дерева.
    /// </summary>
    public static List<ObjectHistoryNode> ChainFromRoot(ObjectHistoryNode? node)
    {
        var chain = new List<ObjectHistoryNode>();

        var current = node;
        var guard = 0;
        while (current is { Consumer: not null } && guard++ < 64)
        {
            chain.Add(current);
            current = current.Consumer;
        }

        chain.Reverse();
        return chain;
    }

    /// <summary>
    /// Подсветить родство относительно выбранной строки: предки — то, из чего объект
    /// получен, потомки — то, во что он вошёл. Общая для истории и вложенности:
    /// разметка строки у них одна, значит и правила подсветки одни.
    /// </summary>
    public static void ApplyHighlight(IEnumerable<ObjectHistoryNode> rows, ObjectHistoryNode? current)
    {
        foreach (var node in rows)
        {
            node.Relation = 0;
            node.IsCurrent = false;
        }

        if (current is null)
        {
            return;
        }

        current.IsCurrent = true;

        // В СЕТИ РОДСТВО — ПО СВЯЗЯМ, НО ТОЛЬКО БЛИЖАЙШЕЕ (решение пользователя): родители —
        // то, из чего объект получен, дети — во что вошёл; как в дереве, а не насквозь.
        if (current.IsNetworkRow)
        {
            foreach (var parent in current.NetParents)
            {
                parent.Relation = 1;
            }

            foreach (var child in current.NetChildren)
            {
                child.Relation = 2;
            }

            return;
        }

        foreach (var child in current.Children)
        {
            child.Relation = current.IsForward ? 2 : 1;
        }

        if (current.Consumer is not null)
        {
            current.Consumer.Relation = current.IsForward ? 1 : 2;
        }
    }

    // ===== Субъект =====

    /// <summary>Субъект пишется в каждой строке — так проще и читается однозначно.</summary>
    public string SubjectText => Subject;
}

/// <summary>
/// ДЕРЕВО УЗЛОВ – построение, разметка (уровни, сквозные линии) и перенос узла. Общее для «Трассировки», окна частей
/// «Разобрать» и дерева веществ «Разложить»; прежде жило в окне отчёта «История объекта» (снят 20.10.2026).
/// </summary>
public static class HistoryTree
{
    /// <summary>Величины всех узлов дерева.</summary>
    public static void CollectAmounts(ObjectHistoryItem node, List<Amounts> into)
    {
        if (!node.IsUnknownRow)
        {
            into.Add(node.Amounts);
        }

        foreach (var child in node.Children)
        {
            CollectAmounts(child, into);
        }
    }

    /// <summary>
    /// Построить дерево из данных репозитория: узлы, уровни, сквозные линии и отметки
    /// смены субъекта. Используется и историей объекта, и вложенностью.
    /// Служебные (авто-) узлы показываются ВСЕГДА: настройка «Показывать служебные
    /// операции» относится только к таблицам. Скрывать их в дереве нельзя — при
    /// выброшенных узлах иерархия отображается неверно, а верно её не построить.
    /// </summary>
    public static List<ObjectHistoryNode> BuildTree(ObjectHistoryItem item, bool forward,
        out List<ObjectHistoryNode> rows)
    {
        var roots = new List<ObjectHistoryNode> { ToNode(item) };

        rows = new List<ObjectHistoryNode>();
        foreach (var r in roots)
        {
            Prepare(r, 0, forward);
            Flatten(r, rows);
        }

        AddGuides(rows);
        return roots;
    }

    /// <summary>Перевести данные репозитория в узлы дерева.</summary>
    private static ObjectHistoryNode ToNode(ObjectHistoryItem item)
    {
        var node = new ObjectHistoryNode(
            item.ObjectId, item.Name, item.EditDate, item.OperationNumber,
            item.Composite, item.Complex,
            // ЗНАЧОК «Пл» СЧИТАЕТСЯ ОДНИМ РАСЧЁТОМ НА ВСЮ СИСТЕМУ. Прежде здесь стояло
            // «плановый → 1», то есть всякий плановый объект — даже собственный замысел без
            // контрагента — рисовался значком ОБЯЗАТЕЛЬСТВА, а просрочка не показывалась
            // никогда: код 2 не выставлялся ни разу.
            ComplectRow.PlannedCode(item.Planned, item.Obligation, item.EditDate),
            item.Subject, item.IsChange,
            item.Quantity, item.Mass, item.Sum, item.IsAuto, item.Creation,
            item.Obligation, item.Departed, item.Truncated, item.WorkTime, item.Reserved, item.Negative)
        {
            IsUnknownRow = item.IsUnknownRow,
            Values = item.Amounts,
            ShowMissingMeasures = item.ShowMissingMeasures
        };

        foreach (var child in item.Children)
        {
            node.Children.Add(ToNode(child));
        }

        return node;
    }

    /// <summary>
    /// Разметить дерево: уровни, соседство, сквозные вертикали. Вынесено наружу, потому
    /// что этим же пользуется дерево вещественного состава: рисование строки (линии,
    /// квадратики, отступы) выверено здесь, и второй копии быть не должно.
    /// </summary>
    public static void LayoutTree(IEnumerable<ObjectHistoryNode> roots, bool forward = false)
    {
        var flat = new List<ObjectHistoryNode>();
        foreach (var root in roots)
        {
            Prepare(root, 0, forward);
            Flatten(root, flat);
        }

        AddGuides(flat);
    }

    /// <summary>Уровни, соседство и признак ярлыка.</summary>
    private static void Prepare(ObjectHistoryNode node, int depth, bool forward)
    {
        node.Depth = depth;
        node.IsForward = forward;

        for (var i = 0; i < node.Children.Count; i++)
        {
            var child = node.Children[i];
            child.IsLastChild = i == node.Children.Count - 1;
            child.Consumer = node;

            // Изменение — тот же объект, остаётся на уровне родителя.
            Prepare(child, child.IsChange ? depth : depth + 1, forward);
        }
    }

    private static void Flatten(ObjectHistoryNode node, List<ObjectHistoryNode> into)
    {
        into.Add(node);
        foreach (var child in node.Children)
        {
            Flatten(child, into);
        }
    }

    /// <summary>
    /// Сквозные вертикали: связь родителя с потомком может перекрываться строками,
    /// вклинившимися между ними, — по ним линию нужно провести насквозь.
    /// </summary>
    private static void AddGuides(List<ObjectHistoryNode> flat)
    {
        var rowOf = new Dictionary<ObjectHistoryNode, int>();
        for (var i = 0; i < flat.Count; i++)
        {
            rowOf[flat[i]] = i;
        }

        foreach (var node in flat)
        {
            if (!rowOf.TryGetValue(node, out var pi))
            {
                continue;
            }

            foreach (var child in node.Children)
            {
                if (!rowOf.TryGetValue(child, out var ci))
                {
                    continue;
                }

                // Изменение связывается по значку родителя, часть — по своему столбцу.
                var x = child.IsChange
                    ? child.Depth * ObjectHistoryNode.Step + ObjectHistoryNode.Step + ObjectHistoryNode.Half
                    : child.Depth * ObjectHistoryNode.Step + ObjectHistoryNode.Half;

                for (var r = pi + 1; r < ci; r++)
                {
                    // Промежуточная строка ТОГО ЖЕ уровня — это сосед по тому же стволу: она
                    // сама рисует свою вертикаль (LineUp+LineDown) на этом же x. Направляющая
                    // легла бы поверх, двумя прямоугольниками в разных контейнерах разметки на
                    // одном x, и ствол выглядел бы толще горизонталей. Пропускаем — линию уже
                    // рисует сама строка. Направляющая нужна лишь там, где строка ГЛУБЖE
                    // (проходит сквозь чужой подствол).
                    if (!child.IsChange && !flat[r].IsChange && flat[r].Depth == child.Depth)
                    {
                        continue;
                    }

                    flat[r].Guides.Add(new System.Windows.Thickness(x, 0, 0, 0));
                }
            }
        }
    }


    /// <summary>
    /// ПЕРЕНОС УЗЛА ДЕРЕВА – сам объект, а не строка списка: у дерева её нет. Общий для дерева
    /// «Истории», её сети и дерева «Составных частей».
    /// </summary>
    internal static System.Windows.DataObject DragData(ObjectHistoryNode node)
        => new(DraggedObject.DragFormat,
            new System.Collections.Generic.List<DraggedObject>
            {
                // «Пл» здесь — состояние показа (0…4), плановым считается ненулевое.
                // Отрицательность (плановое выбытие) считаем по числам узла: операции,
                // кроме «Удалить»/«Изменить»/«Актуализировать», такие объекты не принимают.
                //
                // ОБЯЗАТЕЛЬСТВО ПЕРЕДАЁТСЯ ШЕСТЫМ ПРИЗНАКОМ. Прежде он не передавался
                // вовсе и всегда был «нет», и обязательство, брошенное из дерева истории
                // на «Разобрать» или «Разрезать», проходило мимо запрета: пункт меню
                // зеленел, операция принимала объект.
                new(node.Id, node.Composite, node.Complex, node.PlannedStatus != 0,
                    node.Values.AnyNegative,
                    node.Obligation,
                    // ВЫБЫВШИЙ (есть потомки) – только в смотровые окна, не в действия.
                    node.IsDeparted,
                    Name: node.Name)
            });
}
