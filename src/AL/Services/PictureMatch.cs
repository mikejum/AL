namespace AL.Services;

/// <summary>
/// ПОДБОР КАРТИНКИ ПО ПОХОЖЕМУ НАЗВАНИЮ (решения пользователя, 24.10.2026). У названия своей картинки нет – ищется среди имён
/// картинок папки pics по правилам, по убыванию:
/// <list type="number">
///   <item>«ё» и «е» равнозначны, регистр не важен («Лён» – для «Лен»);</item>
///   <item>слова различаются лишь конечной «ы» («Помидор» – для «Помидоры» и наоборот), остальные слова те же;</item>
///   <item>совпадает первое слово целиком и оно не прилагательное – не кончается на «ий», «ый», «ой», «ое», «ее», «ая», «ые» («Яблоко раннее» – для
///         «Яблоко»); из нескольких – с наименьшим числом слов, затем самое короткое, затем по алфавиту.</item>
/// </list>
/// Найденная картинка копируется под названием объекта (ObjectPictures.AdoptSimilar).
/// </summary>
public static class PictureMatch
{
    private static readonly string[] AdjectiveEndings = { "ий", "ый", "ой", "ое", "ее", "ая", "ые" };

    /// <summary>Подходящее имя из <paramref name="candidates"/> (имена файлов без расширения) для <paramref name="name"/>; null – нет.</summary>
    public static string? Find(string name, IEnumerable<string> candidates)
    {
        var target = Normalize(name);
        if (target.Length == 0)
        {
            return null;
        }

        var list = candidates.Where(c => !string.IsNullOrWhiteSpace(c)).Distinct().ToList();
        var targetWords = Words(target);

        var exact = list.FirstOrDefault(c => Normalize(c) == target);
        if (exact is not null)
        {
            return exact;
        }

        var plural = list.FirstOrDefault(c => DifferByFinalY(targetWords, Words(Normalize(c))));
        if (plural is not null)
        {
            return plural;
        }

        var first = FirstWord(targetWords);
        if (first.Length == 0 || IsAdjective(first))
        {
            return null;
        }

        return list
            .Select(c => (Name: c, Words: Words(Normalize(c))))
            .Where(c => FirstWord(c.Words) == first)
            .OrderBy(c => c.Words.Length)
            .ThenBy(c => c.Name.Length)
            .ThenBy(c => c.Name, StringComparer.Ordinal)
            .Select(c => c.Name)
            .FirstOrDefault();
    }

    /// <summary>Строчные, «ё» – «е», пробелы сжаты.</summary>
    public static string Normalize(string s)
        => string.Join(" ", s.Trim().ToLowerInvariant().Replace('ё', 'е').Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static string[] Words(string normalized) => normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    // Первое слово без знаков препинания на конце («Огурец, часть 1» – «огурец»).
    private static string FirstWord(string[] words) => words.Length == 0 ? string.Empty : words[0].TrimEnd(',', '.', ';', ':');

    private static bool IsAdjective(string word) => AdjectiveEndings.Any(word.EndsWith);

    private static bool DifferByFinalY(string[] a, string[] b)
    {
        if (a.Length != b.Length || a.Length == 0)
        {
            return false;
        }

        var differs = false;
        for (var i = 0; i < a.Length; i++)
        {
            if (a[i] == b[i])
            {
                continue;
            }

            if (a[i] + "ы" != b[i] && b[i] + "ы" != a[i])
            {
                return false;
            }

            differs = true;
        }

        return differs;
    }
}
