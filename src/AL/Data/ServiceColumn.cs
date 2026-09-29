using System.Data;

namespace AL.Data;

/// <summary>
/// ПОМЕТКА СЛУЖЕБНОГО СТОЛБЦА таблицы отчёта.
///
/// В таблицах экранов есть столбцы, которых пользователь видеть не должен: они несут не данные,
/// а признаки для показа — «ТипОбъекта» (каким значком рисовать), «ПлановыйСтатус» (каким цветом),
/// «Блок» (по нему подсвечивается вся операция целиком). В сетке они скрыты вручную, а вот в
/// режиме «Форма» и в ВЫГРУЗКЕ всплывали сырыми числами: файл получал рядом с данными столбец
/// «ПлановыйСтатус» со значениями 0–4.
///
/// Прежде их отличали по имени (двойное подчёркивание), и всякий новый служебный столбец
/// приходилось либо переименовывать во всех привязках, либо отлавливать по имени в трёх местах.
/// Пометка живёт при самом столбце и переезжает вместе с ним.
/// </summary>
public static class ServiceColumn
{
    private const string Key = "AL.Служебный";

    /// <summary>Пометить столбец служебным (ничего не делает, если столбца нет).</summary>
    public static void Mark(DataTable? table, params string[] names)
    {
        if (table is null)
        {
            return;
        }

        foreach (var n in names)
        {
            if (table.Columns.Contains(n))
            {
                table.Columns[n]!.ExtendedProperties[Key] = true;
            }
        }
    }

    /// <summary>Столбец служебный?</summary>
    public static bool Is(DataColumn? column) =>
        column is not null && column.ExtendedProperties.ContainsKey(Key);
}
