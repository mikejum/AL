using System.Globalization;
using System.Text.RegularExpressions;

namespace AL.Data;

/// <summary>
/// Нормализация текстовых значений, введённых пользователем, перед записью в базу:
/// обрезка пробелов по краям, схлопывание кратных пробелов в один, первая буква — заглавная.
/// Применяется к пользовательским значениям (названия/характеристики справочников, поля
/// операций и фаз, пользовательские комментарии). Системные (авто-) комментарии не трогаются.
/// </summary>
public static class TextNorm
{
    private static readonly Regex MultiSpace = new(" {2,}", RegexOptions.Compiled);

    public static string Normalize(string? value)
    {
        var s = (value ?? string.Empty).Trim();
        if (s.Length == 0)
        {
            return string.Empty;
        }

        // Двойные и более пробелы подряд — в один.
        s = MultiSpace.Replace(s, " ");

        // Первую букву значения — в верхний регистр. НО НЕ ПОСЛЕ ЦИФРЫ: в «1-ый» буква идёт за
        // числом и заглавной быть не должна — прежде значение всякий раз становилось «1-Ый», и
        // сменить регистр было нельзя (замечено пользователем). Кавычка или скобка перед
        // буквой заглавной не мешают: «ромашка» → «Ромашка».
        for (var i = 0; i < s.Length; i++)
        {
            if (char.IsDigit(s[i]))
            {
                break;
            }

            if (char.IsLetter(s[i]))
            {
                if (char.IsLower(s[i]))
                {
                    s = s[..i] + char.ToUpper(s[i], CultureInfo.CurrentCulture) + s[(i + 1)..];
                }

                break;
            }
        }

        return s;
    }
}
