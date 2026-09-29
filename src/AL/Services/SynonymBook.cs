using System;
using System.Collections.Generic;

namespace AL.Services;

/// <summary>
/// АВТОЗАМЕНА СИНОНИМОВ (решение пользователя, 06.09.2026): вписанный или присланный синоним
/// заменяется ОСНОВНЫМ значением своего поля. Совпадение — целиком, без учёта регистра.
///
/// Кэш поверх таблицы «Синонимы» (см. репозиторий): читается один раз при первом обращении,
/// сбрасывается (<see cref="Invalidate"/>) при каждой правке синонимов. Поставщика данных
/// назначает запуск программы (<see cref="Provider"/>); пока его нет, замены не происходит.
///
/// Куда подключено: сеттер <c>FieldEntry.Value</c> (весь ввод в формах и таблицах окон) и
/// приём присланного (название объекта, его свойства, значения полей фаз и операции).
/// </summary>
public static class SynonymBook
{
    /// <summary>Откуда брать строки (поле, значение, синоним). Ставится при запуске.</summary>
    public static Func<IReadOnlyList<AL.Data.SynonymRow>>? Provider { get; set; }

    private static Dictionary<string, Dictionary<string, string>>? _map;

    /// <summary>Сбросить кэш — после любой правки синонимов.</summary>
    public static void Invalidate() => _map = null;

    /// <summary>Основное значение для вписанного: синоним → значение, прочее — как есть.</summary>
    public static string Resolve(string? field, string? value)
        => TryResolve(field, value, out var main) ? main : value ?? string.Empty;

    /// <summary>true — <paramref name="value"/> оказался синонимом, и <paramref name="main"/> — его основное значение.</summary>
    public static bool TryResolve(string? field, string? value, out string main)
    {
        main = value ?? string.Empty;
        var f = (field ?? string.Empty).Trim();
        var v = (value ?? string.Empty).Trim();
        if (f.Length == 0 || v.Length == 0)
        {
            return false;
        }

        var map = _map ??= Build();
        if (map.TryGetValue(f, out var byField) && byField.TryGetValue(v, out var found)
            && !string.Equals(found, v, StringComparison.Ordinal))
        {
            main = found;
            return true;
        }

        return false;
    }

    private static Dictionary<string, Dictionary<string, string>> Build()
    {
        var map = new Dictionary<string, Dictionary<string, string>>(StringComparer.CurrentCultureIgnoreCase);
        IReadOnlyList<AL.Data.SynonymRow> rows;
        try
        {
            rows = Provider?.Invoke() ?? Array.Empty<AL.Data.SynonymRow>();
        }
        catch
        {
            rows = Array.Empty<AL.Data.SynonymRow>();
        }

        foreach (var row in rows)
        {
            var field = (row.Field ?? string.Empty).Trim();
            var synonym = (row.Synonym ?? string.Empty).Trim();
            var value = (row.Value ?? string.Empty).Trim();
            if (field.Length == 0 || synonym.Length == 0 || value.Length == 0)
            {
                continue;
            }

            if (!map.TryGetValue(field, out var byField))
            {
                byField = new Dictionary<string, string>(StringComparer.CurrentCultureIgnoreCase);
                map[field] = byField;
            }

            byField[synonym] = value;
        }

        return map;
    }
}
