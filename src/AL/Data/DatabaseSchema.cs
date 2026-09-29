using System;
using System.Collections.Generic;
using System.Data;
using System.Data.OleDb;
using System.Linq;

namespace AL.Data;

/// <summary>
/// СЛУЖЕБНАЯ СХЕМА БАЗЫ — таблицы и поля эталона, без которых программа не работает. По ней
/// проверяется файл при импорте базы (решение пользователя, 19.09.2026, тест 67): файл, где
/// недостаёт хоть одного поля, не принимается, рабочая база остаётся прежней.
///
/// ⚠️ ПЕРЕЧЕНЬ ПОВТОРЯЕТ ЭТАЛОН (base.accdb), и тест сверяет его с эталоном в обе стороны: поле
/// добавили в эталон — тест потребует дописать его сюда. Пользовательских полей в эталоне нет,
/// поэтому свои поля справочников импорту не мешают. Допсправочники («Доп справочник N») сюда
/// не входят: номер таблицы у каждой базы свой.
/// </summary>
public static class DatabaseSchema
{
    /// <summary>Таблица → её обязательные поля.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Required = new Dictionary<string, string[]>
    {
        ["Архив документов"] = new[] { "ID", "Код темы", "№ у отправителя", "Момент создания", "Ответ на №",
            "Отправитель", "Получатель", "Действие", "Документ", "Получен", "Статус", "Текст", "Блок" },
        ["Архив цен"] = new[] { "ID", "Название", "Цена", "К→М", "М→К", "Зарегистрировано", "Блок" },
        ["Группы"] = new[] { "ID", "Фаза", "Объект" },
        ["Доп справочники"] = new[] { "ID", "Владелец", "Поле", "Таблица" },
        ["Значения операции"] = new[] { "ID", "Операция", "Поле", "Значение" },
        ["Значения фазы"] = new[] { "ID", "Фаза", "Поле", "Значение" },
        ["Объекты"] = new[] { "ID", "Субъект", "Дата создания", "Объект", "Количество", "Масса", "Сумма",
            "Рабочее время", "Плановый", "Наследует", "Дата выбытия", "Контрагент", "Зарезервировано" },
        ["Операции"] = new[] { "ID", "Номер операции", "Комментарий", "Создание", "Плановая", "Блок",
            "Актуальность", "Инициатор" },
        ["Операционные блоки"] = new[] { "ID", "Дата регистрации", "Действие" },
        ["Поля операции"] = new[] { "ID", "Название поля", "Порядок" },
        ["Поля фазы"] = new[] { "ID", "Расходы", "Название поля", "Порядок" },
        ["Порядок полей"] = new[] { "ID", "Таблица", "Поле", "Порядок" },
        ["Синонимы"] = new[] { "ID", "Поле", "Значение", "Синоним" },
        ["Скрытые поля"] = new[] { "ID", "Таблица", "Поле" },
        ["Словари полей"] = new[] { "ID", "Поле", "Таблица" },
        ["Справочник объектов"] = new[] { "ID", "Название", "Цена", "К→М", "М→К", "Сч", "Вщ", "Фт" },
        ["Справочник субъектов"] = new[] { "ID", "Имя", "Свой" },
        ["Фаза"] = new[] { "ID", "Операция", "Расход", "Актуальность" },
        ["Фифо"] = new[] { "ID", "Объект", "Исток", "Создан", "Количество", "Масса", "Номинал", "Выбыл" },
    };

    /// <summary>Допсправочник («Доп справочник 52»): у каждой базы свой номер, в перечень не входит.</summary>
    public static bool IsExtraReferenceTable(string table)
        => table.StartsWith("Доп справочник ", StringComparison.OrdinalIgnoreCase)
           && int.TryParse(table["Доп справочник ".Length..], out _);

    /// <summary>Таблицы и поля открытой базы (без системных таблиц Access).</summary>
    public static Dictionary<string, HashSet<string>> Read(OleDbConnection conn)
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
    public static List<string> Missing(OleDbConnection conn)
    {
        var actual = Read(conn);
        var missing = new List<string>();
        foreach (var (table, columns) in Required)
        {
            if (!actual.TryGetValue(table, out var have))
            {
                missing.Add($"таблицы «{table}»");
                continue;
            }

            missing.AddRange(columns.Where(c => !have.Contains(c)).Select(c => $"поля «{c}» в таблице «{table}»"));
        }

        return missing;
    }
}
