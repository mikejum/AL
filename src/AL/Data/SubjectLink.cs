
namespace AL.Data;

/// <summary>
/// ССЫЛОЧНЫЕ ПОЛЯ «СВОЙСТВ» – СВЯЗЬ С СУБЪЕКТОМ (решения пользователя, 10.10.2026; тест 216 `SubjectLinkTests`). Третий вид
/// пользовательского поля наряду с текстовым и числовым; доступен во всех разделах свойств. Значение – субъект (свой,
/// чужой или работник – всё равно).
///
/// В СПРАВОЧНИКАХ ПРИЗНАК ССЫЛОЧНОГО – ТИП СТОЛБЦА (LONG, ключ субъекта): пользовательские текстовые поля – TEXT(255), числовые –
/// DOUBLE; служебные целые столбцы «Справочника объектов» («Субъект», «Фт», «Сч», «Вщ») исключены по имени.
///
/// ГДЕ ХРАНИТСЯ ЗНАЧЕНИЕ:
/// • ссылка ВЕРХНЕГО УРОВНЯ (столбец самого «Справочника объектов») – у ОБЪЕКТА, а не у названия: таблица «Связи с субъектами»
///   (<see cref="Table"/>: Свойство, Объект, Субъект); столбец справочника пуст и служит лишь пометкой поля. Такое поле есть в
///   окнах действий (выбор субъекта у итоговых объектов) и в списках объектов (имя субъекта у каждого объекта);
/// • ссылка в ЗАВИСИМОЙ ВЕТВИ (столбец допсправочника) – в самой записи ветви: столбец хранит ключ субъекта.
/// • ссылка субъекта – LONG в его записи; ссылка фазы/операции – признак TypeColumn в реестре полей,
///   уникальное имя в общем хранилище значений. Переименование субъекта каскадируется транзакционно.
///
/// Строка связи не удаляется, когда объект выбывает: она остаётся историей выбывшего, а новому объекту пишется своя строка
/// (перенос связи). Поэтому «Отменить» восстанавливает прежние связи сама – выбывший объект возвращается со своей строкой.
/// В дереве и в шапках таблиц имя поля помечено двумя звёздочками («Хозяин**»).
/// </summary>
public static class SubjectLink
{
    public const string TypeColumn = "Ссылка на субъекта";
    public const string Table = "Связи с субъектами";
    public const string Id = "ID";
    public const string Property = "Свойство";
    public const string Object = "Объект";
    public const string Subject = "Субъект";

    /// <summary>Пометка имени ссылочного поля в дереве и в шапках таблиц.</summary>
    public const string Mark = "**";

    /// <summary>
    /// ЗНАЧЕНИЯ ССЫЛОЧНОГО ПОЛЯ В ОТЧЁТЕ И СЛОВАРЕ (решение пользователя, 14.10.2026): «Свободно» – без связи, «Связано» – со связью.
    /// Служебные, не правятся.
    /// </summary>
    public const string FreeWord = "Свободно";

    /// <summary>См. <see cref="FreeWord"/>.</summary>
    public const string LinkedWord = "Связано";

    /// <summary>Словарь ссылочного поля.</summary>
    public static readonly string[] Values = { FreeWord, LinkedWord };

    /// <summary>Пояснение под таблицей, где есть ссылочное поле.</summary>
    public const string Caption = "** - ссылка на субъекта";

    /// <summary>Тип столбца Access (DDL).</summary>
    public const string DdlType = "LONG";

    /// <summary>Справочник объектов – там живут ссылки верхнего уровня.</summary>
    public const string ObjectsTable = "Справочник объектов";

    /// <summary>Ключ свойства в таблице связей: «таблица.столбец» (точка в имени поля запрещена).</summary>
    public static string KeyOf(string table, string column) => table + "." + column;

    /// <summary>Ключ ссылки верхнего уровня.</summary>
    public static string RootKey(string column) => KeyOf(ObjectsTable, column);

    /// <summary>Служебный целый столбец – не ссылка, хотя тип тот же.</summary>
    public static bool IsServiceIntColumn(string table, string column)
        => string.Equals(column, "ID", StringComparison.OrdinalIgnoreCase)
           || (table == SubjectSide.Table && (column == SubjectSide.Column || SubjectSettings.IsSettingColumn(column)))
           || (string.Equals(table, ObjectsTable, StringComparison.OrdinalIgnoreCase)
               && (ObjectTraits.IsHiddenColumn(column)
                   || PriceCatalog.IsService(column)
                   || PriceCatalog.IsCurrency(column)
                   || string.Equals(column, ObjectTraits.SubjectLink, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Вопрос при действии: перенести связь выбывающего объекта на одноимённый итоговый.</summary>
    public static string TransferQuestion(string subject, string? field)
        => $"Объект связан с субъектом «{subject}»{(field is null ? string.Empty : $" (поле «{field}»)")}. "
           + "Перенести связь на одноименный объект?";   // текст – пользователя, 10.10.2026

    /// <summary>Пункт списка выбора при соединении: связи нет.</summary>
    public const string NoLink = "(без связи)";

    /// <summary>Отказ: имя в поле не найдено среди субъектов.</summary>
    public static string UnknownSubject(string name) => $"Субъекта «{name}» нет в «Свойствах субъектов». Выберите субъекта из списка.";
}
