namespace AL.Data;

/// <summary>Настройки подключения к базе Access (из appsettings.json → секция "Database").</summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>OLEDB-провайдер, например Microsoft.ACE.OLEDB.12.0.</summary>
    public string Provider { get; set; } = "Microsoft.ACE.OLEDB.12.0";

    /// <summary>Путь к файлу .accdb. Относительный путь считается от папки приложения.</summary>
    public string Path { get; set; } = "base.accdb";

    /// <summary>Пароль базы (если задан). Пусто — без пароля.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Описание таблиц-справочников.</summary>
    public Dictionary<string, ReferenceTableOptions> Tables { get; set; } = new();
}

/// <summary>Описание одной таблицы-справочника и правил её использования.</summary>
public sealed class ReferenceTableOptions
{
    /// <summary>Имя таблицы в базе (например «Справочник субъектов»).</summary>
    public string TableName { get; set; } = string.Empty;

    /// <summary>Имя поля первичного ключа (AutoNumber).</summary>
    public string IdColumn { get; set; } = "ID";

    /// <summary>Поле, значения которого должны быть уникальны (например «Имя»).</summary>
    public string UniqueColumn { get; set; } = string.Empty;

    /// <summary>Таблица, где на записи справочника могут быть ссылки (например «Объекты»).</summary>
    public string ReferencedByTable { get; set; } = string.Empty;

    /// <summary>Поле-ссылка в таблице ReferencedByTable (например «Субъект»).</summary>
    public string ReferencedByColumn { get; set; } = string.Empty;

    /// <summary>Сообщение при попытке удалить используемую запись.</summary>
    public string InUseMessage { get; set; } = "Удаление запрещено: запись используется в базе";
}
