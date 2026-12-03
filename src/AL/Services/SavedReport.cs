
namespace AL.Services;

/// <summary>
/// Сохранённые НАСТРОЙКИ отчёта «Остатки-обороты» (не данные). При открытии данные
/// считаются заново на текущий момент. Период хранится либо как пресет («Текущий год»
/// и т.п. — пересчитывается при открытии), либо как явные даты (произвольный период).
/// </summary>
public sealed class SavedReport
{
    public SavedReport CopyAs(string name)
    {
        var copy = System.Text.Json.JsonSerializer.Deserialize<SavedReport>(System.Text.Json.JsonSerializer.Serialize(this))!;
        copy.Name = name;
        copy.Id = Guid.NewGuid().ToString("N");
        return copy;
    }

    public string Name { get; set; } = string.Empty;

    /// <summary>Порядковый номер в «Отчётах пользователя» (решение пользователя, 23.10.2026) – ставит список при перечитывании, в настройки не пишется.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int Number { get; set; }

    /// <summary>
    /// ПОСТОЯННЫЙ КЛЮЧ ОТЧЁТА (14.10.2026): ссылки форм держатся за отчёт, а не за его имя – переименование их не рвёт. Заводится
    /// при первой ссылке на отчёт (FormLinks.EnsureId); у прежних отчётов пуст.
    /// </summary>
    public string? Id { get; set; }

    /// <summary>Субъекты отчёта (ID — для запроса, Names — для показа в списке).</summary>
    public List<int> SubjectIds { get; set; } = new();

    public List<string> SubjectNames { get; set; } = new();

    /// <summary>Пресет периода: «Произвольный» — использовать даты ниже; иначе пересчитать.</summary>
    public string PeriodPreset { get; set; } = "Произвольный";

    /// <summary>Даты произвольного периода (текст в формате настройки; пусто — открытый край).</summary>
    public string DateFrom { get; set; } = string.Empty;

    public string DateTo { get; set; } = string.Empty;

    public bool UseQuantity { get; set; }

    public bool UseMass { get; set; }

    public bool UseSum { get; set; }

    /// <summary>Числовые поля «Объём», «Длина», «Площадь» (этап 6 «новых измерителей»); прежние отчёты – нет.</summary>
    public bool UseVolume { get; set; }

    public bool UseLength { get; set; }

    public bool UseArea { get; set; }

    /// <summary>
    /// ПОЛЬЗОВАТЕЛЬСКИЕ ИЗМЕРИТЕЛИ – отмеченные числовые поля объектов (решение пользователя, 05.10.2026).
    /// У прежних отчётов поля в файле нет – список пуст, отчёт открывается прежним.
    /// </summary>
    public List<SavedUserMeasure> UserMeasures { get; set; } = new();

    /// <summary>
    /// ЕДИНИЦЫ ОТЧЁТА (решение пользователя, 06.10.2026): ключ измерителя («qty», «mass»…) → ключ единицы «Единиц измерения».
    /// У прежних отчётов поля нет, единица удалена – текущая.
    /// </summary>
    public Dictionary<string, int>? UnitIds { get; set; }

    public bool UseCost { get; set; }

    /// <summary>Числовое поле «Рабочее время» в отчёте.</summary>
    public bool UseWorkTime { get; set; }

    /// <summary>Поля «Потребленное время» и «Отработанное время» (14.10.2026; прежние отчёты – нет).</summary>
    public bool UseConsumed { get; set; }

    /// <summary>См. <see cref="UseConsumed"/>.</summary>
    public bool UseSpent { get; set; }

    /// <summary>Числовое поле «Износ» в отчёте (решение пользователя, 01.10.2026).</summary>
    public bool UseWear { get; set; }

    /// <summary>Стоимость с учётом износа (решение пользователя, 01.10.2026).</summary>
    public bool UseCostWear { get; set; }

    /// <summary>Числовое поле «Прибыль/Убыток» (решение пользователя, 11.10.2026); его единица – в UnitIds под ключом «profit».</summary>
    public bool UseProfit { get; set; }

    /// <summary>Числовое поле «Число одноименных объектов (куч)» (решение пользователя, 12.10.2026).</summary>
    public bool UseNameCount { get; set; }

    /// <summary>
    /// Измеритель столбца «Рабочее время»: false — натуральный (само время), true —
    /// стоимостный (время × цена единицы труда из параметров системы).
    /// </summary>
    public bool WorkInMoney { get; set; }

    /// <summary>Считать стоимость с учётом вложенного труда (цена труда — в параметрах системы).</summary>
    public bool UseWorkCost { get; set; }

    /// <summary>Не показывать нули в ячейках (строка при этом остаётся).</summary>
    public bool HideZeroValues { get; set; } = true;   // по умолчанию да (решение пользователя, 21.10.2026)

    /// <summary>«Не показывать ветви с пустым значением» (12.10.2026); в прежних отчётах ключа нет – нет.</summary>
    public bool HideEmptyBranches { get; set; } = true;   // по умолчанию да (21.10.2026)

    /// <summary>Цена для «Стоимости»: false — на текущий момент Системы, true — на конец периода.</summary>
    public bool PriceAtPeriodEnd { get; set; }

    /// <summary>
    /// Считать ли «Количество» и «Массу» с переводом по коэффициентам справочника. У отчётов,
    /// сохранённых до появления переводов, поля в файле нет — и признак выходит СНЯТЫМ, то
    /// есть отчёт открывается ровно таким, каким его сохраняли.
    /// </summary>
    public bool UseFactors { get; set; }

    /// <summary>
    /// Коэффициенты перевода («К↔М» и прочие) для «Количества» и «Массы»: false — на текущий
    /// момент Системы, true — на конец периода. Своя пара, отдельная от цены: коэффициент
    /// меняется по своим причинам и в свои сроки.
    /// </summary>
    public bool FactorAtPeriodEnd { get; set; }

    // Иконочные фильтры настройки отчёта (мир «Плановый» + Составной/Сложный/Тип/Количество).
    // Мир по умолчанию — «фактические» (false), как прежний параметр системы.
    /// <summary>
    /// ОТБОР «Пл» СТАРОГО ВИДА (да/нет/все). ОСТАВЛЕН РАДИ УЖЕ СОХРАНЁННЫХ ОТЧЁТОВ: в
    /// settings.json они записаны этим полем, и убери мы его — разбор прошёл бы молча (лишние
    /// поля пропускаются), но отбор у всех сохранённых отчётов сбросился бы. Новые отчёты
    /// пишут ОБА поля согласованно; читать надо через <see cref="PlannedKind"/>.
    /// </summary>
    public bool? FilterPlanned { get; set; } = false;

    /// <summary>
    /// ОТБОР «Пл» НЫНЕШНЕГО ВИДА: 0 — фактический, 1 — плановый, 2 — обязательство,
    /// 3 — не обязательство; null — не отбирать. Пусто в файле — отчёт сохранён прежней
    /// версией, и значение берётся из <see cref="FilterPlanned"/>.
    /// </summary>
    public int? FilterPlannedKind { get; set; }

    /// <summary>
    /// Отбор «Пл» для нынешнего кода. Старое «да» — это «плановый» (1), старое «нет» —
    /// «фактический» (0), пусто — «не отбирать».
    /// </summary>
    public int? PlannedKind()
        => FilterPlannedKind ?? FilterPlanned switch { true => 1, false => 0, _ => null };

    public bool? FilterComposite { get; set; }

    public bool? FilterComplex { get; set; }

    public int? FilterObjectType { get; set; }

    /// <summary>Отбор «Рз» кодом ObjectReserve.Filter… (null – не отбирать).</summary>
    public int? FilterReserveCode { get; set; }

    public string? FilterQuantity { get; set; }
    public bool? FilterSubjectLink { get; set; }

    /// <summary>Считать без ПРОСРОЧЕННЫХ плановых объектов: плановый объект, чья плановая дата
    /// уже прошла на ТЕКУЩИЙ момент, в подсчёт не берётся (он фактически не сбылся). Действует,
    /// когда в отчёт попадают плановые объекты (мир «оба» или «плановые»).</summary>
    public bool ExcludeOverdue { get; set; }

    /// <summary>
    /// СЧИТАТЬ ПЛАНОВЫЕ ОБЪЕКТЫ ПО МОМЕНТУ НАСТУПЛЕНИЯ (решение пользователя, 10.09.2026):
    /// в отчёт идут только те плановые, чей срок НЕ ПОЗЖЕ текущего момента. False (по
    /// умолчанию) — по моменту регистрации, как прежде: план виден с того дня, как записан.
    /// </summary>
    public bool PlannedByArrival { get; set; }

    /// <summary>
    /// Принимать во внимание МОМЕНТ РЕГИСТРАЦИИ: движение считается случившимся по позднейшему
    /// из двух моментов — операции и её регистрации. По умолчанию нет.
    /// </summary>
    public bool UseRegistrationMoment { get; set; }

    /// <summary>
    /// ЭТАЛОН СТОИМОСТИ — название денежного объекта, по цене которого пересчитывается
    /// «Стоимость». Пусто — основная валюта из «Параметров системы».
    /// Коэффициент пересчёта не храним: он зависит от цены на момент и считается заново
    /// при каждом построении — сохранённый устарел бы вместе с курсом.
    /// </summary>
    public string? ReportStandard { get; set; }

    public bool UseOpening { get; set; }

    public bool UseTurnover { get; set; }

    public bool UseClosing { get; set; }

    /// <summary>Обороты промежутков — нарастающим итогом с начала отчётного периода.</summary>
    public bool TurnoverCumulative { get; set; }

    /// <summary>
    /// Не показывать строки с пустым значением характеристики («(не задано)»). По
    /// умолчанию ДА. Нули в числовых полях к «пустым» не относятся и показываются.
    /// В старых сохранённых отчётах ключа нет — десериализация оставит значение по
    /// умолчанию (true), то есть прежние отчёты откроются с включённым скрытием.
    /// </summary>
    public bool HideEmpty { get; set; } = true;

    /// <summary>Не показывать строки, где все числовые показатели нулевые. По умолчанию ДА (решение пользователя, 21.10.2026).</summary>
    public bool HideZeroRows { get; set; } = true;

    /// <summary>Обороты развёрнутые (приход/расход раздельно). false — свёрнутые.</summary>
    public bool TurnoverExpanded { get; set; }

    public bool TurnoverIncome { get; set; }

    public bool TurnoverExpense { get; set; }

    /// <summary>Иерархия характеристик СТРОК (в порядке провала).</summary>
    public List<SavedChar> Hierarchy { get; set; } = new();

    /// <summary>Свойства, вынесенные в ЗАГОЛОВОК (перекрёстный отчёт) — иерархия столбцов, ≤2.
    /// В старых отчётах ключа нет — по умолчанию пусто (обычный отчёт).</summary>
    public List<SavedChar> ColumnHierarchy { get; set; } = new();

    /// <summary>
    /// Субъект в иерархии — АВТО (следует за текущим субъектом), а не жёстко зафиксированное имя.
    /// true — при открытии отчёта в критерий «Субъект: Имя» подставляется ТЕКУЩИЙ субъект; false —
    /// используется сохранённое имя (пользователь выбрал субъекта сам). В старых отчётах ключа нет —
    /// по умолчанию true: отчёт открывается для того, кто его смотрит (как и просили).
    /// </summary>
    public bool SubjectAuto { get; set; } = true;

    /// <summary>Строка поиска на момент сохранения (если отчёт был показан).</summary>
    public string SearchText { get; set; } = string.Empty;
}

/// <summary>Характеристика иерархии: категория (справочник/фаза/операция), имя поля и, если задан,
/// допкритерий фильтрации уровня — набор выбранных значений поля («[Поле] = знач1, знач2»).</summary>
public sealed class SavedChar
{
    public string Category { get; set; } = string.Empty;

    private string _name = string.Empty;
    public string Name
    {
        get => _name;
        set => _name = AL.Data.OperationAction.CanonicalField(value ?? string.Empty);
    }

    /// <summary>Выбранные значения-фильтр уровня иерархии) (пусто — фильтра нет). В старых
    /// сохранённых отчётах ключа нет — десериализация оставит пустой список (без фильтра).</summary>
    private List<string> _filterValues = new();
    public List<string> FilterValues
    {
        get => AL.Data.OperationTransform.CanonicalValues(Name, _filterValues);
        set => _filterValues = value ?? new();
    }
    public bool FilterNegated { get; set; }

    /// <summary>Связка фаз: если задано — это ПРИХОДНАЯ фаза, связанная с РАСХОДНОЙ фазой с этим
    /// именем (один уровень отчёта). Пусто/null — обычная одиночная характеристика. В старых
    /// отчётах ключа нет — по умолчанию null (без связки).</summary>
    public string? LinkedExpenseName { get; set; }

    /// <summary>Категория расходной половины связки («Фаза (расход)», «Получатель»). null — парная
    /// приходной (отчёты, сохранённые до 09.09.2026).</summary>
    public string? LinkedExpenseCategory { get; set; }

    /// <summary>
    /// СКЛЕЙКА ЗАВИСИМЫХ СВОЙСТВ: одинаковый ненулевой номер у нескольких ПОДРЯД идущих
    /// характеристик означает, что они показываются не уровнями иерархии, а столбцами рядом
    /// (первая — родитель, остальные — зависимые от неё). 0 — свойство само по себе. В старых
    /// отчётах ключа нет — по умолчанию 0 (склеек нет), и они читаются как прежде.
    /// </summary>
    public int GroupId { get; set; }
}

/// <summary>Пользовательский измеритель сохранённого отчёта: категория-путь («Объект: Название») и имя поля.</summary>
public sealed class SavedUserMeasure
{
    public string Category { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;
}
