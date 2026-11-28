
namespace AL.Data;

/// <summary>
/// «ДЕЙСТВИЕ» — СЛУЖЕБНОЕ СВОЙСТВО ОПЕРАЦИИ (замысел пользователя).
///
/// Человек совершает ДЕЙСТВИЕ, Система записывает по нему ОПЕРАЦИИ, и одно к одному они не
/// сводятся: у обмена операций две, и ни одна из них не есть «обмен». Хранится действие в
/// БЛОКЕ («Операционные блоки».«Действие»), а не в операции.
///
/// Здесь оно объявлено СВОЙСТВОМ ОПЕРАЦИИ — ради отчёта: «Остатки и обороты» строит иерархию по
/// свойствам справочников, и без такого свойства нельзя спросить, какими действиями вызваны
/// обороты. Привязка при этом честная и однозначная: у операции ровно один блок, у блока ровно
/// одно действие.
///
/// ⚠️ ЗНАЧЕНИЯ ЕГО НЕ ХРАНЯТСЯ В «Значения операции», как у прочих свойств: они выводятся по
/// связи операции с блоком. Оттого поле и служебное — его нельзя ни задать, ни переименовать,
/// ни удалить, ни завести под ним зависимую ветвь; в самом справочнике операций оно не
/// показывается вовсе (правка ему не нужна, а место занимало бы). Тот же порядок, что у «Цены»
/// в справочнике объектов (см. <see cref="PriceCatalog"/>).
///
/// Список значений ИЗВЕСТЕН ЗАРАНЕЕ — это пункты меню действий; словарь для отбора в отчёте
/// берётся отсюда, а не из базы.
/// </summary>
public static class OperationAction
{
    /// <summary>Прежние имена служебных полей в сохранённых отчётах.</summary>
    public static string CanonicalField(string name) => name switch
    {
        "Тип (Преобразование)" => OperationTransform.Field,
        "Тип (Кем выполнено)" => OperationKind.Field,
        _ => name,
    };

    /// <summary>Справочник, которому принадлежит свойство.</summary>
    public const string OwnerTable = "Поля операции";

    /// <summary>Название свойства — оно же заголовок уровня в отчёте.</summary>
    public const string Field = "Действие";

    /// <summary>Категория свойства в настройке отчёта (та же, что у прочих свойств операции).</summary>
    public const string Category = "Операция";

    /// <summary>
    /// Значение для блока, у которого действия нет: старая запись либо извещение, о сделке
    /// которого договориться не удалось. Пустой строкой такое показывать нельзя — пустота
    /// читается как «уровень не заполнен», а он заполнен, просто действие неизвестно.
    /// </summary>
    public const string Undefined = "Не определено";

    /// <summary>Служебное ли это свойство операции (сравнение без учёта регистра).</summary>
    public static bool IsAction(string? name)
        => string.Equals((name ?? string.Empty).Trim(), Field,
            System.StringComparison.CurrentCultureIgnoreCase);

    /// <summary>
    /// Название действия по коду блока для фильтров и отчётов. Один пункт меню может выполнять
    /// разные действия (например, сплавить и расплавить). Номер не из списка — «Не определено».
    ///
    /// ⚠️ СПИСОК СВОЙ, А НЕ ИЗ OperationVerbs.Full. Там названия ОПЕРАЦИЙ, и у двух номеров они
    /// расходятся с меню: операция 11 зовётся «Передать» (получение — её вторая сторона), а
    /// пункт меню — «Передать/Получить»; операция 13 как таковая исчезла, а пункт зовётся
    /// «Одолжить». Действие и операция — разные вещи, и названия у них свои.
    /// </summary>
    public static string NameOf(int action) => action switch
    {
        1 => "Добавить",
        2 => "Собрать в целое",
        3 => "Разрезать на части",
        4 => "Разделить по количеству",
        5 => "Разобрать/Вынуть",
        6 => "Сплавить/Смешать",
        7 => "Расплавить",
        8 => "Разложить на вещества",
        9 => "Изменить",
        10 => "Актуализировать",
        // ПЕРЕДАТЬ И ПОЛУЧИТЬ, ДАТЬ В ДОЛГ И ВЗЯТЬ В ДОЛГ – РАЗНЫЕ ДЕЙСТВИЯ (решение пользователя, 12.10.2026): это разные
        // пункты меню. Прежде получение писало в блок 11 («Передать/Получить»), взятие в долг – 13 («Одолжить»); с 12.10.2026
        // у них свои коды (Receive, Borrow).
        11 => "Передать",
        12 => "Обменять",
        13 => "Дать в долг",
        Receive => "Получить",
        Borrow => "Взять в долг",
        14 => "Удалить",
        16 => "Исправить текст",
        17 => "Отменить операцию",
        // «ПОТРЕБИТЬ» (решение пользователя, 05.10.2026) – код новый, в меню пункт 17.
        Consumption.Action => "Потребить",
        // «ВЫПОЛНИТЬ РАБОТУ» (задание пользователя, 08.10.2026) – вместо прежних «Отработать самому», «Выплатить зарплату», «Начислить амортизацию».
        AccessReferenceRepository.DoWorkAction => "Выполнить работу",
        // «ВЫПЛАТИТЬ ЗАРПЛАТУ» (решение пользователя, 26.10.2026) – выделено из «Выполнить работу»; операции прежние (11, 34).
        PaySalary => "Выплатить зарплату",
        // «ПЕРЕМЕСТИТЬ» (задание пользователя, 11.10.2026) – операция «Изменить», действие блока своё.
        ObjectStorage.MoveAction => "Переместить",
        _ => Undefined
    };

    /// <summary>Действие блока «Получить» (12.10.2026; прежде получение писало 11).</summary>
    public const int Receive = 23;

    /// <summary>Действие блока «Взять в долг» (12.10.2026; прежде взятие в долг писало 13).</summary>
    public const int Borrow = 24;

    /// <summary>Действие блока «Выплатить зарплату» (26.10.2026; прежде выплаты писал блок «Выполнить работу»).</summary>
    public const int PaySalary = 25;

    /// <summary>
    /// ДЕЙСТВУЮЩИЕ ДЕЙСТВИЯ – в порядке меню (решение пользователя, 12.10.2026: отборы и словари приведены к нынешнему
    /// состоянию). Прежних действий («Рабочее время» 15, «Выплатить зарплату» 18, «Начислить амортизацию» 19) в меню нет –
    /// их блоки отбираются пунктом «Не определено», название в отчёте у них прежнее (<see cref="NameOf"/>).
    /// </summary>
    public static readonly IReadOnlyList<int> Current = new[]
    {
        1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, Receive, 12, 13, Borrow, ObjectStorage.MoveAction, 14,
        AccessReferenceRepository.DoWorkAction, PaySalary, Consumption.Action, 16, 17,
    };

    /// <summary>
    /// ВЕСЬ СЛОВАРЬ ЗНАЧЕНИЙ — для отбора в настройке отчёта: действия текущего меню и «Не определено». Служебных номеров
    /// здесь нет: авто-соединение, авто-разрезание и авто-возврат своих блоков не заводят, они ложатся в блок вызвавшего их
    /// действия.
    /// </summary>
    public static IReadOnlyList<string> Values
    {
        get
        {
            var list = new List<string>();
            foreach (var n in Current)
            {
                list.Add(NameOf(n));
            }

            list.Add(Undefined);
            return list;
        }
    }

    /// <summary>Коды блока, которые записывает действие из списка <see cref="Current"/>.</summary>
    public static IReadOnlyList<int> CodesOf(int action) => new[] { action };

    /// <summary>Служебное свойство операции, значения которого выводятся, а не хранятся: «Действие» или «№» (12.10.2026).</summary>
    public static bool IsService(string? name)
        => IsAction(name) || OperationNumber.IsNumber(name) || OperationKind.IsKind(name) || OperationTransform.IsTransform(name);

    /// <summary>Словарь служебного свойства операции (<see cref="IsService"/>).</summary>
    public static IReadOnlyList<string> ValuesOf(string? name)
        => OperationNumber.IsNumber(name) ? OperationNumber.Values
            : OperationKind.IsKind(name) ? OperationKind.Values
            : OperationTransform.IsTransform(name) ? OperationTransform.Values
            : Values;
}

/// <summary>
/// «№» – СЛУЖЕБНОЕ СВОЙСТВО ОПЕРАЦИИ В ОТЧЁТНОЙ ИЕРАРХИИ (решение пользователя, 12.10.2026): какая операция записана, тем
/// же словарём, что отбор «№» окна «2. Операции», – глаголами. Значение выводится из номера операции; у передачи-получения
/// (11) – по стороне движения: расход – «Передать», приход – «Получить» (одно событие, два имени, см. OperationVerbs).
/// </summary>
public static class OperationNumber
{
    /// <summary>Название свойства.</summary>
    public const string Field = "№";

    /// <summary>Номер «Получить» – вторая сторона передачи 11 (в базе не пишется, см. OperationVerbs.Mirror).</summary>
    public const int Received = 22;

    /// <summary>
    /// ОПЕРАЦИИ, КОТОРЫЕ СИСТЕМА ПИШЕТ СЕЙЧАС, – глаголами, в порядке номеров (передача и получение рядом). Номера 12, 13, 21,
    /// 26, 27 прежде бывали операциями – теперь всякая сделка записывается операцией 11; 18, 19 сняты давно.
    /// </summary>
    public static readonly IReadOnlyList<(int Number, string Name)> Current = new (int, string)[]
    {
        (1, "Добавить"), (2, "Собрать"), (3, "Разрезать"), (4, "Разделить"), (5, "Разобрать"), (6, "Сплавить"),
        (7, "Расплавить"), (8, "Разложить"), (9, "Изменить"), (10, "Актуализировать"), (11, "Передать"), (Received, "Получить"),
        (14, "Удалить"), (15, "Отработать"), (16, "Исправить"), (17, "Отменить"), (20, "Авто-соединить"),
        (Consumption.Operation, "Потребить"), (OperationLabor.Operation, "Начислить труд"),
    };

    public static bool IsNumber(string? name)
        => string.Equals((name ?? string.Empty).Trim(), Field, System.StringComparison.Ordinal);

    /// <summary>
    /// Значение «№» – СОБСТВЕННЫЙ НОМЕР ОПЕРАЦИИ В СИСТЕМЕ И НАЗВАНИЕ: «1. Добавить», «22. Получить», «33. Потребить» (решение пользователя,
    /// 19.10.2026; прежде – только название). Так же подписан отбор «№» окна «2. Операции».
    /// </summary>
    public static string Caption(int number, string name) => $"{number}. {name}";

    /// <summary>Значение «№»; у передачи (11) – по стороне: <paramref name="expense"/> – «11. Передать», иначе «22. Получить».</summary>
    public static string NameOf(int number, bool expense)
    {
        if (number == AL.Services.OperationVerbs.Transfer)
        {
            return expense ? Caption(number, "Передать") : Caption(Received, "Получить");
        }

        foreach (var (n, name) in Current)
        {
            if (n == number)
            {
                return Caption(n, name);
            }
        }

        // Прежние номера (обмен 12, долг 13, возврат 21 …) – глаголом из общего словаря.
        var verb = AL.Services.OperationVerbs.Title(number);
        return verb.Length > 0 ? Caption(number, verb) : OperationAction.Undefined;
    }

    public static IReadOnlyList<string> Values
    {
        get
        {
            var list = new List<string>();
            foreach (var (n, name) in Current)
            {
                list.Add(Caption(n, name));
            }

            return list;
        }
    }

}

/// <summary>
/// «ТИП (КЕМ ВЫПОЛНЕНО)» – СЛУЖЕБНОЕ СВОЙСТВО ОПЕРАЦИИ (решение пользователя, 15.10.2026): те же три значения, что у отбора «Тип» окна
/// «2. Операции». Выводится, в базе не хранится: «Автоматически» – служебная операция (Создание = 1); «"Своим"» – операцию выполнил другой
/// «свой» субъект (Инициатор не владелец объекта); иначе – «Пользователем». В деревьях – после «Действия», заперто, как «Действие» и «№».
/// </summary>
public static class OperationKind
{
    public const string Field = "Кем выполнено";

    public const string User = "Пользователем", Auto = "Автоматически", Own = "Своим";   // без кавычек (решение пользователя, 18.10.2026)

    public static readonly IReadOnlyList<string> Values = new[] { User, Auto, Own };

    public static bool IsKind(string? name)
        => string.Equals(OperationAction.CanonicalField((name ?? string.Empty).Trim()), Field, System.StringComparison.Ordinal);

    /// <param name="creation">«Создание» операции: 1 – служебная.</param>
    /// <param name="initiator">«Инициатор» операции (0 – не записан).</param>
    /// <param name="owner">Владелец объекта строки отчёта (0 – не известен).</param>
    public static string NameOf(int creation, int initiator, int owner)
        => creation == 1 ? Auto : initiator != 0 && owner != 0 && initiator != owner ? Own : User;
}

/// <summary>
/// Тип материального преобразования: ноль → объекты, несколько → один, один → несколько,
/// один → один или объекты → ноль. Независимые пары классифицируются отдельно; трудовая связь не материальная.
/// В деревьях свойство расположено сразу под «№». Названия действий для классификации не используются.
/// </summary>
public static class OperationTransform
{
    public const string Field = "Преобразование";

    // Старое имя ManyToMany оставлено для совместимости кода; в словаре этого значения нет.
    public const string Create = "Разделить нулевой", Change = "Изменить", Split = "Разделить без нулевого", Merge = "Соединить без нулевого", ManyToMany = "Многие ко многим", Delete = "Соединить с нулевым";

    public static readonly IReadOnlyList<string> Values = new[] { Create, Split, Change, Merge, Delete };

    /// <summary>Прежние подписи в сохранённых фильтрах; классификация операций не меняется.</summary>
    public static string CanonicalValue(string value) => value switch
    {
        "Принять" => Create,
        "Разделить" => Split,
        "Соединить" => Merge,
        "Отправить" => Delete,
        _ => value
    };

    public static List<string> CanonicalValues(string field, List<string> values)
    {
        if (IsTransform(field))
            for (var i = 0; i < values.Count; i++) values[i] = CanonicalValue(values[i]);
        return values;
    }

    public static bool IsTransform(string? name)
        => string.Equals(OperationAction.CanonicalField((name ?? string.Empty).Trim()), Field, System.StringComparison.Ordinal);

    /// <param name="sources">Исходных объектов (расход операции).</param>
    /// <param name="results">Итоговых объектов (приход операции).</param>
    /// <param name="rowWise">Построчная операция (OperationLabor.IsRowWise): объекты попарно.</param>
    public static string NameOf(int sources, int results, bool rowWise)
        => results == 0 ? (sources > 0 ? Delete : string.Empty)
            : sources == 0 ? Create
            : sources == results && (sources == 1 || rowWise) ? Change
            : sources == 1 ? Split
            : results == 1 ? Merge
            : string.Empty;
}
