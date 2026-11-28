namespace AL.Data;

/// <summary>
/// ОТПЕЧАТОК ДАННЫХ БАЗЫ (решение пользователя, 24.10.2026: «число по данным таблиц»): по каждой таблице – число строк и две суммы
/// хэшей строк. Сам файл Access для этого не годится: движок меняет служебные страницы при всяком открытии.
///
/// Хэш строки – по парам «поле = значение» НЕПУСТЫХ значений, поля по имени: заведение пустого столбца или пустой таблицы
/// (схему при открытии дополняет сама Система) отпечатка не меняет. Суммы не зависят от порядка строк – ORDER BY не нужен.
/// </summary>
public sealed class DbFingerprint
{
    public Dictionary<string, TableFingerprint> Tables { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Чем этот отпечаток отличается от прежнего: по строке на таблицу (пусто – ничем).</summary>
    public List<string> DifferencesFrom(DbFingerprint before)
    {
        var lines = new List<string>();
        foreach (var name in Tables.Keys.Concat(before.Tables.Keys).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n))
        {
            var was = before.Tables.GetValueOrDefault(name) ?? TableFingerprint.Empty;
            var now = Tables.GetValueOrDefault(name) ?? TableFingerprint.Empty;
            if (was.Same(now))
            {
                continue;
            }

            lines.Add(was.Count == now.Count
                ? $"«{name}»: изменены значения (строк {now.Count})"
                : $"«{name}»: строк было {was.Count}, стало {now.Count}");
        }

        return lines;
    }
}

/// <summary>Отпечаток таблицы: число непустых строк и суммы хэшей (сложение и «исключающее или»).</summary>
public sealed class TableFingerprint
{
    public static readonly TableFingerprint Empty = new();

    public long Count { get; set; }
    public ulong Sum { get; set; }
    public ulong Xor { get; set; }

    public bool Same(TableFingerprint other) => Count == other.Count && Sum == other.Sum && Xor == other.Xor;
}
