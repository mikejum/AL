using System;
using System.Globalization;

namespace AL.Data;

/// <summary>
/// РАБОЧЕЕ ВРЕМЯ ОБЪЕКТА — труд, вложенный в его создание и изменение. Числовое поле
/// «Рабочее время» таблицы «Объекты» (кратко «Рв»).
///
/// ЭТО НЕ ИЗМЕРИТЕЛЬ. Количество, масса и номинал взаимно исключают друг друга: объект
/// учитывается ровно одним из них (см. <c>ObjectNumericRule</c>). Рабочее время стои́т в
/// стороне от этого правила — оно есть у любого объекта, каким бы полем тот ни мерялся, и
/// само по себе объекта не задаёт. Поэтому его нет ни в проверке единственного показателя,
/// ни в определении измерителя (<c>MeasureOfValues</c>), ни в расчёте стоимости по цене.
///
/// ХРАНЕНИЕ И ПОКАЗ РАЗЛИЧАЮТСЯ. Хранится ЧЕТЫРЬМЯ знаками после запятой, как масса: время
/// делится между частями (разрезание, разделение, разложение), и без запаса точности доли
/// накапливали бы погрешность. ПОКАЗЫВАЕТСЯ ДВУМЯ: пользователь ведёт учёт в часах, и
/// «3,25» читается, а «3,2500» только загромождает таблицу.
///
/// Правильным форматом была бы ПРОДОЛЖИТЕЛЬНОСТЬ в часах и минутах, но Access такого типа
/// не знает (его «время» — момент суток, а не длительность), поэтому поле числовое.
///
/// ЗНАЧЕНИЕ НЕ БЫВАЕТ ОТРИЦАТЕЛЬНЫМ: труд нельзя вложить в объект «наоборот». Уменьшение
/// возможно (операция «Рабочее время» принимает отрицательную поправку), но лишь до нуля.
/// </summary>
public static class WorkTimeRule
{
    /// <summary>Имя столбца в таблице «Объекты».</summary>
    public const string Column = "Рабочее время";

    /// <summary>Краткое имя — заголовок столбца в таблицах.</summary>
    public const string Short = "Рв";

    /// <summary>Формат показа: два знака после запятой, ноль не показываем.</summary>
    public const string DisplayFormat = "0.##";

    /// <summary>Формат правки: столько знаков, сколько хранится (четыре).</summary>
    public const string EditFormat = "0.####";

    /// <summary>
    /// «ВЕЛИЧИНА ПОКА НЕИЗВЕСТНА» — знак вопроса в поле «Рв».
    ///
    /// Есть окна, где к мигу заполнения стороны «Станет» труд результата ещё не определён:
    /// «Разложить» делит его по собственному труду веществ, который читается из базы уже в
    /// ходе записи; «Актуализировать» и «Отменить» получают объект записью, рабочего времени
    /// не несущей. Пустая ячейка означала бы НОЛЬ — прямую неправду; вопросительный знак
    /// говорит ровно то, что есть: значение будет, но сейчас его никто не знает.
    /// </summary>
    public const string Unknown = "?";

    /// <summary>Округление до хранимой точности (четыре знака) — как у массы.</summary>
    public static double? Round(double? value)
        => value is null ? null : Math.Round(value.Value, 4, MidpointRounding.AwayFromZero);

    /// <summary>Рабочее время в наименьших хранимых долях (0,0001) — для точных сравнений.</summary>
    public static long Units(double? value)
        => value is null ? 0L : (long)Math.Round(value.Value * 10000d, MidpointRounding.AwayFromZero);

    /// <summary>Значение для показа. Ноль и пусто — пустая строка (как у массы и номинала).</summary>
    public static string Text(double? value)
        => value is null || value.Value == 0d
            ? string.Empty
            : value.Value.ToString(DisplayFormat, CultureInfo.CurrentCulture);

    /// <summary>Значение для ПРАВКИ: показываем всё, что хранится, иначе правка теряла бы доли.</summary>
    public static string EditText(double? value)
        => value is null || value.Value == 0d
            ? string.Empty
            : value.Value.ToString(EditFormat, CultureInfo.CurrentCulture);

    /// <summary>
    /// Разбор числа — тот же, что во всех числовых полях программы: запятая приводится к
    /// точке и читается ИНВАРИАНТНОЙ культурой (иначе там, где дробная часть отделяется
    /// точкой, «3,25» прочиталось бы как разделитель тысяч).
    /// </summary>
    public static bool TryParse(string? text, out double value)
        => double.TryParse((text ?? string.Empty).Trim().Replace(',', '.'),
            NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out value);

    /// <summary>
    /// Проверить введённое значение. null — всё в порядке, иначе текст сообщения.
    /// <paramref name="allowNegative"/> — для поля «Работа выполнена» операции «Рабочее время»:
    /// поправка может быть и со знаком минус (сравнение с остатком делает сама операция).
    /// </summary>
    public static string? Validate(string? text, bool allowNegative = false, string suffix = "")
    {
        var t = (text ?? string.Empty).Trim();
        if (t.Length == 0)
        {
            return null; // не задано — это допустимо, значит нуль
        }

        var tail = suffix.Length == 0 ? string.Empty : " " + suffix;

        if (!TryParse(t, out var value))
        {
            // Редакция пользователя: сначала СУТЬ отказа («неверный формат»), потом каким
            // должно быть значение.
            return $"Неверный формат. «{Column}» – число, с четырьмя знаками после запятой.{tail}";
        }

        if (!allowNegative && value < 0d)
        {
            return $"«{Column}» не может быть отрицательным.{tail}";
        }

        return Math.Round(value, 4, MidpointRounding.AwayFromZero) != value
            ? $"У поля «{Column}» не больше четырёх знаков после запятой.{tail}"
            : null;
    }

    /// <summary>Введённый текст → значение для записи (пусто/мусор → null).</summary>
    public static double? Parse(string? text)
    {
        var t = (text ?? string.Empty).Trim();
        return t.Length > 0 && TryParse(t, out var value) ? Round(value) : null;
    }

    /// <summary>
    /// РАЗДЕЛИТЬ РАБОЧЕЕ ВРЕМЯ МЕЖДУ ЧАСТЯМИ пропорционально весам. Возвращает столько же
    /// чисел, сколько весов, и их сумма В ТОЧНОСТИ равна исходному труду: последняя часть
    /// получает остаток. Иначе округление долей (четыре знака) на каждой операции понемногу
    /// съедало бы вложенный труд или дорисовывало несуществующий.
    ///
    /// Все веса нулевые (делить не по чему) — труд достаётся ПЕРВОЙ части, а не пропадает:
    /// потерять его хуже, чем приписать не туда, и в отчёте это хотя бы видно.
    ///
    /// ЖИВЁТ ЗДЕСЬ, А НЕ В ХРАНИЛИЩЕ, нарочно. По этому же правилу окна операций показывают,
    /// сколько труда уйдёт со взятой частью и сколько окажется у результата. Пока расчёт был
    /// спрятан в репозитории, окно и база считали бы РАЗНЫМИ формулами — и рано или поздно
    /// разошлись бы, а пользователь узнал бы об этом по числу, не совпавшему с обещанным.
    /// </summary>
    public static double[] Split(double work, IReadOnlyList<double> weights)
    {
        var result = new double[weights.Count];
        if (weights.Count == 0)
        {
            return result;
        }

        var total = 0d;
        foreach (var w in weights)
        {
            total += Math.Abs(w);
        }

        if (work == 0d)
        {
            return result;
        }

        if (total <= 0d)
        {
            result[0] = Round(work) ?? 0d;
            return result;
        }

        var left = Round(work) ?? 0d;
        for (var i = 0; i < weights.Count - 1; i++)
        {
            var share = Round(work * Math.Abs(weights[i]) / total) ?? 0d;
            result[i] = share;
            left = Round(left - share) ?? 0d;
        }

        // ПОСЛЕДНЕЙ — ОСТАТОК, каким бы он ни вышел: так сумма частей равна целому.
        result[^1] = left < 0d ? 0d : left;
        return result;
    }

    /// <summary>
    /// ВЕС ЧАСТИ для деления труда — то самое число, которым объект учитывается. Объект
    /// меряется ровно одним показателем (количество ИЛИ масса ИЛИ номинал), поэтому сумма
    /// трёх и есть этот показатель: два других — нули. Тот же расчёт ведёт и хранилище.
    /// </summary>
    public static double Weight(int? quantity, double? mass, decimal? sum)
        => (double)(quantity ?? 0) + (mass ?? 0d) + (double)(sum ?? 0m);
}
