using System.Data;

namespace AL.Data;

/// <summary>
/// СЛУЖЕБНАЯ СХЕМА БАЗЫ — таблицы и поля эталона, без которых программа не работает. По ней
/// проверяется файл при импорте базы (решение пользователя, 19.09.2026, тест 67): файл, где
/// недостаёт обязательного поля, не принимается, рабочая база остаётся прежней.
/// Отсутствие служебных полей, автоматически создаваемых при открытии, допускается.
///
/// ⚠️ ПЕРЕЧЕНЬ ПОВТОРЯЕТ ЭТАЛОН (base.accdb), и тест сверяет его с эталоном в обе стороны: поле
/// добавили в эталон — тест потребует дописать его сюда. Пользовательских полей в эталоне нет,
/// поэтому свои поля справочников импорту не мешают. Допсправочники («Доп справочник N») сюда
/// не входят: номер таблицы у каждой базы свой.
/// </summary>
public static class DatabaseSchema
{
    /// <summary>Таблица → поля эталона. При импорте допускается отсутствие полей, создаваемых при открытии.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Required = new Dictionary<string, string[]>
    {
        ["Архив документов"] = new[] { "ID", "№ у отправителя", "Момент создания", "Отправитель", "Получатель",
            "Получен", "Текст", "Блок" },
        ["Архив цен"] = new[] { "ID", "Название", "Цена", "М↔П", "М↔О", "М↔Д", "Зарегистрировано", "Блок", Operators.Column },
        ["Группы"] = new[] { "ID", "Фаза", "Объект" },
        ["Доп справочники"] = new[] { "ID", "Владелец", "Поле", "Таблица" },
        ["Значения операции"] = new[] { "ID", "Операция", "Поле", "Значение" },
        ["Значения фазы"] = new[] { "ID", "Фаза", "Поле", "Значение" },
        ["Объекты"] = new[] { "ID", "Субъект", "Дата создания", "Объект" }
            .Concat(Measures.All.Select(m => m.Column))
            .Concat(new[] { WorkTimeRule.Column, Labor.ConsumedColumn, Labor.SpentColumn, "Плановый", "Наследует", "Дата выбытия", "Контрагент", "Зарезервировано", ObjectStorage.DefaultColumn, Operators.Column })
            .ToArray(),
        ["Операции"] = new[] { "ID", "Номер операции", "Комментарий", "Создание", "Плановая", "Блок",
            "Актуальность", "Инициатор" },
        ["Операционные блоки"] = new[] { "ID", "Дата регистрации", "Действие", "Резерв до операции" },
        ["Поля операции"] = new[] { "ID", "Название поля", "Порядок", SubjectLink.TypeColumn },
        ["Поля фазы"] = new[] { "ID", "Расходы", "Название поля", "Порядок", SubjectLink.TypeColumn },
        ["Порядок полей"] = new[] { "ID", "Таблица", "Поле", "Порядок" },
        ["Синонимы"] = new[] { "ID", "Поле", "Значение", "Синоним" },
        ["Скрытые поля"] = new[] { "ID", "Таблица", "Поле" },
        ["Словари полей"] = new[] { "ID", "Поле", "Таблица" },
        ["Справочник объектов"] = new[] { "ID", "Название", "Цена", "М↔П", "М↔О", "М↔Д", "Сч", "Вщ", "Фт", PriceCatalog.Currency, "Субъект", ObjectArticle.Column },
        ["Справочник субъектов"] = new[] { "ID", "Имя", "Группа" },
        ["Фаза"] = new[] { "ID", "Операция", "Расход", "Актуальность" },
        ["Фифо"] = new[] { "ID", "Объект", "Исток", "Создан" }
            .Concat(Measures.All.Select(m => m.LotColumn))
            .Concat(new[] { "Выбыл" })
            .ToArray(),
        // «Выполненная работа» удалена из эталона (решение пользователя, 08.10.2026).
        [UserMeasureLog.Table] = new[] { UserMeasureLog.Id, UserMeasureLog.Object, UserMeasureLog.Field, UserMeasureLog.Number },
        // Связи объектов с субъектами (ссылочные поля «Свойств», 10.10.2026).
        [SubjectLink.Table] = new[] { SubjectLink.Id, SubjectLink.Property, SubjectLink.Object, SubjectLink.Subject },
        // Коэффициенты пар названий и их журнал (13.10.2026).
        [PairFactors.Table] = new[] { PairFactors.Id, PairFactors.Kind, PairFactors.Source, PairFactors.Result, PairFactors.Value },
        [PairFactors.Archive] = new[] { PairFactors.Id, PairFactors.Kind, PairFactors.Source, PairFactors.Result, PairFactors.Value,
            PairFactors.Moment, PairFactors.Block },
        // Шаблоны операций (22.10.2026).
        [OperationTemplates.Table] = new[] { OperationTemplates.Id, OperationTemplates.Operation, OperationTemplates.Name, OperationTemplates.Parts },
        // Операторы – регистрация в Системе (24.10.2026).
        [Operators.Table] = new[] { Operators.Id, Operators.Login, Operators.Password },
    };

    /// <summary>Допсправочник («Доп справочник 52»): у каждой базы свой номер, в перечень не входит.</summary>
    public static bool IsExtraReferenceTable(string table)
        => table.StartsWith("Доп справочник ", StringComparison.OrdinalIgnoreCase)
           && int.TryParse(table["Доп справочник ".Length..], out _);

    /// <summary>Таблицы и поля открытой базы (без системных таблиц Access).</summary>
    public static Dictionary<string, HashSet<string>> Read(System.Data.OleDb.OleDbConnection conn)
    {
        var map = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (DataRow r in conn.GetSchema("Tables").Rows)
        {
            if (string.Equals(r["TABLE_TYPE"]?.ToString(), "TABLE", StringComparison.OrdinalIgnoreCase)
                && r["TABLE_NAME"]?.ToString() is { Length: > 0 } name)
            {
                map[name] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }
        }

        foreach (DataRow r in conn.GetSchema("Columns").Rows)
        {
            if (r["TABLE_NAME"]?.ToString() is { } table && map.TryGetValue(table, out var cols)
                && r["COLUMN_NAME"]?.ToString() is { Length: > 0 } column)
            {
                cols.Add(column);
            }
        }

        return map;
    }

    /// <summary>
    /// Чего недостаёт базе против <see cref="Required"/> — для фразы «в файле нет …»: «таблицы
    /// „X“» либо «поля „Y“ в таблице „X“». Пусто — схема полна.
    /// </summary>
    public static List<string> Missing(System.Data.OleDb.OleDbConnection conn)
    {
        var actual = Read(conn);
        var missing = new List<string>();
        foreach (var (table, columns) in Required)
        {
            if (!actual.TryGetValue(table, out var have))
            {
                if (!CreatedOnOpen(table, null))
                {
                    missing.Add($"таблицы «{table}»");
                }

                continue;
            }

            missing.AddRange(columns.Where(c => !have.Contains(c) && !RenamedStorage(table, c) && !CreatedOnOpen(table, c))
                .Select(c => $"поля «{c}» в таблице «{table}»"));
        }

        return missing;
    }

    /// <summary>
    /// «МЕСТО ХРАНЕНИЯ» ПЕРЕИМЕНОВЫВАЕТСЯ ПОЛЬЗОВАТЕЛЕМ (11.10.2026; имя – в реестре «Порядок полей»): под прежним именем его
    /// может не быть – это не недостача.
    /// </summary>
    private static bool RenamedStorage(string table, string column)
        => string.Equals(table, ObjectStorage.Table, StringComparison.OrdinalIgnoreCase)
           && string.Equals(column, ObjectStorage.DefaultColumn, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Служебные поля шаблонов, операторов и истории резервов Система заводит при открытии базы:
    /// старый экспорт без них не отвергается. <paramref name="column"/> null – вся таблица.
    /// </summary>
    private static bool CreatedOnOpen(string table, string? column)
        => (table is "Поля операции" or "Поля фазы" && column == SubjectLink.TypeColumn)
           || (string.Equals(table, OperationTemplates.Table, StringComparison.OrdinalIgnoreCase)
            && string.Equals(column, OperationTemplates.Parts, StringComparison.OrdinalIgnoreCase))
           || (string.Equals(table, "Операционные блоки", StringComparison.OrdinalIgnoreCase)
               && string.Equals(column, "Резерв до операции", StringComparison.OrdinalIgnoreCase))
           || string.Equals(table, Operators.Table, StringComparison.OrdinalIgnoreCase)
           || (string.Equals(column, Operators.Column, StringComparison.OrdinalIgnoreCase)
               && (string.Equals(table, ObjectStorage.Table, StringComparison.OrdinalIgnoreCase)
                   || string.Equals(table, PriceCatalog.Archive, StringComparison.OrdinalIgnoreCase)));
}
