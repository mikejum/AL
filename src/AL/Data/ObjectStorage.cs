
namespace AL.Data;

/// <summary>
/// «МЕСТО ХРАНЕНИЯ» ОБЪЕКТА (задание пользователя, 11.10.2026): служебное текстовое поле таблицы «Объекты» – у одноимённых
/// объектов значения бывают разными (как субъекты-владельцы). В «Свойствах» – ветка сразу под «Названием»: удалить и
/// передвинуть нельзя, переименовать и завести зависимую ветвь можно; значения – словарём поля. В таблицах объектов не
/// показывается – только в окнах выполнения действий («Станет»); в «1. Объекты» объекты разложены по ЯРЛЫКАМ мест.
///
/// ИМЯ СТОЛБЦА ПЕРЕИМЕНОВЫВАЕТСЯ пользователем, поэтому код не держит его постоянной: действующее имя – строкой реестра
/// «Порядок полей» (Таблица = <see cref="Table"/>, Поле = имя), по умолчанию – <see cref="DefaultColumn"/>. Имя основного
/// ярлыка (объекты с ПУСТЫМ полем) – строкой того же реестра с Таблица = <see cref="MainTabRegistry"/>; по умолчанию
/// «Основное» (решение пользователя: ярлык служебный, удалить нельзя, переименовать можно). «Очистить базу» реестр стирает –
/// оба имени возвращаются к умолчанию.
///
/// НАСЛЕДОВАНИЕ – общим шагом фиксации транзакции (см. AccessReferenceRepository.Storage.cs), как связи с субъектами.
/// Авто-соединение одноимённых с разными местами не соединяет (решение пользователя, 11.10.2026).
/// </summary>
public static class ObjectStorage
{
    public const string Table = "Объекты";

    /// <summary>Имя столбца по умолчанию (эталон, новая и очищенная база).</summary>
    public const string DefaultColumn = "Место хранения";

    /// <summary>Подпись поля в интерфейсе; имя столбца и пользовательские переименования сохраняются.</summary>
    public static string? FieldCaption(string? name)
        => name is DefaultColumn or "Место хранение" ? "Место" : name;

    /// <summary>Строка реестра «Порядок полей» с именем основного ярлыка.</summary>
    public const string MainTabRegistry = "Объекты: основное место";

    /// <summary>Имя основного ярлыка по умолчанию.</summary>
    /// <summary>Порядок ярлыков мест (решение пользователя, 22.10.2026): строки реестра «Порядок полей», по строке на место, «Порядок» – номер.</summary>
    public const string OrderRegistry = "Объекты: порядок мест";

    public const string DefaultMainTab = "Основное";

    /// <summary>Действие блока «Переместить» (операция – «Изменить», 9).</summary>
    public const int MoveAction = 22;

    /// <summary>Ключ умолчаний «Переместить».</summary>
    public const int DefaultsKey = 35;

    /// <summary>Значение поля к сравнению: пусто и пробелы – основное место.</summary>
    public static string Norm(string? place) => TextNorm.Normalize(place ?? string.Empty);

    public static bool Same(string? a, string? b) => string.Equals(Norm(a), Norm(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>SQL: значение поля без NULL (OLEDB не знает Nz).</summary>
    public static string ValueSql(string alias, string column) => $"IIf({alias}.[{column}] Is Null, '', Trim({alias}.[{column}]))";
}
