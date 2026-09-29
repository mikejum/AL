using System.Collections.Generic;
using System.Linq;
using AL.Data;

namespace AL.Services;

/// <summary>
/// НАЗВАНИЕ ИТОГОВОГО ОБЪЕКТА ПО УМОЛЧАНИЮ (решение пользователя, 25.09.2026) в окнах, где из
/// нескольких исходных объектов образуется один или наоборот:
/// <list type="bullet">
///   <item>«Собрать в целое» – названия исходных через дефис: «Помидор-Огурец»;</item>
///   <item>«Разрезать на части» – «Огурец, часть 1», «Огурец, часть 2» …;</item>
///   <item>«Расплавить/Смешать» – один объект: «Огурец расплавленный»; несколько:
///         «Помидор-Огурец расплавленный».</item>
/// </list>
/// Название, ЗАНЯТОЕ В СПРАВОЧНИКЕ ОБЪЕКТОМ С ДРУГИМИ СВОЙСТВАМИ (эталон «Фт»/«Сч»/«Вщ» известен
/// и не совпадает с тем, что получится), дополняется цифрой: «… 2», «… 3» – пока не освободится.
/// Совпадающий или ещё не известный эталон – не помеха: такое название годится, объект
/// авто-соединится с тёзкой. Прежде предлагалось название одного из исходных объектов.
/// </summary>
public static class DefaultObjectName
{
    /// <summary>Названия исходных через дефис, без повторов, в порядке выбора.</summary>
    public static string Joined(IEnumerable<string?> names)
        => string.Join("-", names
            .Select(n => (n ?? string.Empty).Trim())
            .Where(n => n.Length > 0)
            .Distinct(System.StringComparer.OrdinalIgnoreCase));

    /// <summary>«… расплавленный».</summary>
    public static string Melted(string baseName) => $"{baseName.Trim()} расплавленный";

    /// <summary>«…, часть N».</summary>
    public static string Part(string sourceName, int number) => $"{sourceName.Trim()}, часть {number}";

    /// <summary>
    /// Свободное название: <paramref name="wanted"/>, а занято объектом с другими свойствами –
    /// с цифрой 2, 3 … Свойства результата: null – не известно (не сверяется), иначе код эталона
    /// (<see cref="ObjectTraits"/>: «Фт» 1/2/3, «Сч» 1/2, «Вщ» 1/2). Не прочиталось – название как есть.
    /// </summary>
    public static string Free(IReferenceRepository repo, string wanted, int? format, int? structure, int? matter)
    {
        wanted = wanted.Trim();
        if (wanted.Length == 0)
        {
            return wanted;
        }

        for (var n = 1; n < 1000; n++)
        {
            var candidate = n == 1 ? wanted : $"{wanted} {n}";
            if (!Occupied(repo, candidate, format, structure, matter))
            {
                return candidate;
            }
        }

        return wanted;
    }

    /// <summary>Занято ли название эталоном с ИЗВЕСТНЫМИ и ДРУГИМИ свойствами.</summary>
    public static bool Occupied(IReferenceRepository repo, string name, int? format, int? structure, int? matter)
    {
        ObjectTraitValues? traits;
        try
        {
            traits = repo.GetObjectTraitsByName(name);
        }
        catch
        {
            return false; // не прочиталось – не мешаем работе, название предложим как есть
        }

        if (traits is not { } t)
        {
            return false; // названия в справочнике нет
        }

        return Differs(t.Format, format) || Differs(t.Structure, structure) || Differs(t.Matter, matter);
    }

    /// <summary>Свойство эталона известно, свойство результата задано – и они разные.</summary>
    private static bool Differs(int known, int? wanted)
        => known != ObjectTraits.Unknown && wanted is { } w && w != ObjectTraits.Unknown && known != w;
}
