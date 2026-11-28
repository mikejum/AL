using System.Globalization;

namespace AL.Data;

/// <summary>
/// ТРУД ОБЪЕКТА (решения пользователя, 10.10.2026; столбец «Труд» таблицы «Объекты» – прежде «Трудовое время», 14.10.2026)
/// – разница двух накопителей: «Потребленного времени» (Пв) и «Отработанного времени» (Ов), см. <see cref="Labor"/>.
/// Измеритель – часы.
///
/// ТРУДОВОЕ ВОЗДЕЙСТВИЕ – ДВЕ СТОРОНЫ: орудие воздействует на предмет в течение некоторого времени – у орудия Труд
/// уменьшается, у предмета увеличивается на ту же величину. Противоположные величины у объекта ЗАЧИТЫВАЮТСЯ, как на
/// бухгалтерском счёте: остаток бывает и положительным, и отрицательным. Некомпенсируемо Труд выбывает при удалении и
/// передаче без встречного, поступает и выбывает при правке в «Изменить».
///
/// ЭТО НЕ ИЗМЕРИТЕЛЬ: Труд есть у любого объекта, каким бы полем тот ни мерялся, и само по себе объекта не задаёт. Поэтому
/// его нет ни в проверке единственного показателя, ни в определении измерителя, ни в расчёте стоимости по цене.
///
/// ХРАНЕНИЕ И ПОКАЗ РАЗЛИЧАЮТСЯ: хранится четырьмя знаками после запятой (время делится между частями, и без запаса
/// точности доли накапливали бы погрешность), показывается двумя.
/// </summary>
public static class WorkTimeRule
{
    /// <summary>Имя столбца в таблице «Объекты».</summary>
    public const string Column = "Труд";

    /// <summary>Краткое имя — заголовок столбца в таблицах.</summary>
    public const string Short = "Труд";

    /// <summary>Подсказка: что такое Труд (решение пользователя, 14.10.2026).</summary>
    public const string Tip = "Труд: потребленное время (Пв) минус отработанное (Ов)";

    /// <summary>Формат показа: два знака после запятой, ноль не показываем; тысячи – с разделителем
    /// (решение пользователя, 03.10.2026: в окнах действий «Рв» шло слитно, а прочие числа – с пробелами).</summary>
    public const string DisplayFormat = "#,##0.##";

    /// <summary>Формат правки: столько знаков, сколько хранится (четыре), тысячи – с разделителем;
    /// разбор (<see cref="TryParse"/>) пробелы убирает.</summary>
    public const string EditFormat = "#,##0.####";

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
            : value.Value.ToString(DisplayFormat, Numbers);

    /// <summary>Значение для ПРАВКИ: показываем всё, что хранится, иначе правка теряла бы доли.</summary>
    public static string EditText(double? value)
        => value is null || value.Value == 0d
            ? string.Empty
            : value.Value.ToString(EditFormat, Numbers);

    /// <summary>
    /// КУЛЬТУРА ЧИСЕЛ «Рв»: текущая, но разделитель тысяч – всегда пробельный. Запятая в роли
    /// разделителя тысяч (английская культура) спорила бы с разбором, где запятая – дробная часть.
    /// </summary>
    private static readonly NumberFormatInfo Numbers = MakeNumbers();

    private static NumberFormatInfo MakeNumbers()
    {
        var nf = (NumberFormatInfo)CultureInfo.CurrentCulture.NumberFormat.Clone();
        if (nf.NumberGroupSeparator.Trim().Length > 0)
        {
            nf.NumberGroupSeparator = " ";
        }

        return nf;
    }

    /// <summary>
    /// Разбор числа — тот же, что во всех числовых полях программы: запятая приводится к
    /// точке и читается ИНВАРИАНТНОЙ культурой (иначе там, где дробная часть отделяется
    /// точкой, «3,25» прочиталось бы как разделитель тысяч).
    /// Пробелы (и неразрывные) – разделители тысяч показа – убираются.
    /// </summary>
    public static bool TryParse(string? text, out double value)
        => double.TryParse((text ?? string.Empty).Trim().Replace(" ", string.Empty).Replace(" ", string.Empty).Replace(" ", string.Empty).Replace(',', '.'),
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

        if (!TryParse(t, out var value) || !double.IsFinite(value))
        {
            return NumericField.InvalidFormatMessage;
        }

        if (!allowNegative && value < 0d)
        {
            return NumericField.PositiveMessage;
        }

        return Math.Round(value, 4, MidpointRounding.AwayFromZero) != value
            ? NumericField.FourDecimalsMessage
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

        // ПОСЛЕДНЕЙ — ОСТАТОК, каким бы он ни вышел: так сумма частей равна целому (Труд бывает и отрицательным).
        result[^1] = left;
        return result;
    }

    /// <summary>
    /// ВЕС ЧАСТИ для деления труда — то самое число, которым объект учитывается. Объект
    /// меряется ровно одним показателем (количество ИЛИ масса ИЛИ номинал), поэтому сумма
    /// трёх и есть этот показатель: два других — нули. Тот же расчёт ведёт и хранилище.
    /// </summary>
    public static double Weight(int? quantity, double? mass, decimal? sum)
        => Weight(Amounts.Of(quantity, mass, sum));

    /// <summary>Вес части по величинам — сумма всех показателей (см. выше).</summary>
    public static double Weight(Amounts amounts) => amounts.WorkWeight;
}
