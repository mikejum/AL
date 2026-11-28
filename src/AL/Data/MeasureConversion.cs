
namespace AL.Data;

/// <summary>
/// ПЕРЕВОДИМОСТЬ ИЗМЕРИТЕЛЕЙ В ОПЕРАЦИЯХ (этап 4 «новых измерителей», решение пользователя,
/// 01.10.2026): объём, длина и площадь между собой не переводятся – в операциях это запрещено
/// («штучный + объёмный ≠ протяжённый»). Правило и тексты отказов – здесь, одни для окон и для
/// страховок репозитория. Спрашивается СУЩЕСТВОВАНИЕ пары коэффициента (<see cref="Factors.Convertible"/>),
/// а не заполненность значения.
/// </summary>
public static class MeasureConversion
{
    /// <summary>
    /// Определяющий измеритель итога (части, вещества) по его величинам: количество больше нуля –
    /// штучный (сопутствующие числа не в счёт), иначе первый заданный сохраняющий показатель, иначе
    /// номинал; null – пусто.
    /// </summary>
    public static Measure? ResultMeasure(Amounts a)
        => a.Value(Measures.Qty) > 0m
            ? Measures.Qty
            : Measures.Conserved.FirstOrDefault(m => m.Units(a[m]) != 0L)
              ?? (a.Value(Measures.Sum) != 0m ? Measures.Sum : null);

    /// <summary>
    /// Может ли исходный объект войти в итог с таким измерителем: измеритель итога у него есть
    /// (сопутствующая масса составного) либо между его собственным измерителем и измерителем итога
    /// есть прямая пара. Собственный измеритель не известен – не мешаем. ДЕНЕЖНЫЙ ИСХОДНЫЙ НЕ
    /// ПРОВЕРЯЕТСЯ: деньги в эти операции не пускают окна выбора, а где они всё же есть, номинал
    /// уходит в номинал итога и перевода не требует (прежнее поведение сохранено).
    /// </summary>
    public static bool Joins(Measure? own, Amounts source, Measure result)
        => own is null || own.IsMoney || result.IsMoney
           || source.Value(result) != 0m || Factors.Convertible(own, result);

    /// <summary>Можно ли сменить формат (часть, вещество – получить в другом измерителе).</summary>
    public static bool Changes(Measure? own, Measure? result)
        => own is null || result is null || own.IsMoney || result.IsMoney || Factors.Convertible(own, result);

    /// <summary>«длина в объём не переводится» (без точки, со строчной).</summary>
    public static string NoConversion(Measure from, Measure to)
        => $"{Nominative(from)} в {Accusative(to)} не переводится";

    /// <summary>Отказ «Собрать»/«Сплавить»: объект не может войти в итог с таким измерителем.</summary>
    public static string JoinMessage(string name, Measure own, Measure result)
        => $"Объект «{name.Trim()}» ({own.Word}) нельзя включить в {result.Word} итог: {NoConversion(own, result)}.";

    /// <summary>Отказ «Расплавить» и сплавления единиц.</summary>
    public static string MeltMessage(string name, Measure own, Measure result)
        => $"Объект «{name.Trim()}» ({own.Word}) нельзя расплавить в {result.Word} итог: {NoConversion(own, result)}.";

    /// <summary>Отказ «Изменить»: смена формата между непереводимыми измерителями.</summary>
    public static string FormatMessage(string name, Measure own, Measure result)
        => $"{Capital(NoConversion(own, result))}: {own.Word} объект «{name.Trim()}» нельзя сделать {Instrumental(result)}.";

    /// <summary>Отказ «Разрезать»/«Разложить»: часть (вещество) в непереводимом измерителе.</summary>
    public static string PartMessage(string partName, string sourceName, Measure own, Measure part)
        => $"Часть «{partName.Trim()}» объекта «{sourceName.Trim()}» ({own.Word}) не может быть "
           + $"{Instrumental(part)}: {NoConversion(own, part)}.";

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>Именительный падеж: количество, масса, номинал, объём, длина, площадь.</summary>
    private static string Nominative(Measure m) => m.Field.ToLowerInvariant();

    /// <summary>Винительный падеж: количество, массу, номинал, объём, длину, площадь.</summary>
    private static string Accusative(Measure m) => m.Code switch
    {
        1 => "массу",
        4 => "длину",
        _ => m.Field.ToLowerInvariant()
    };

    /// <summary>Творительный падеж слова формата: штучным, весовым, денежным, объёмным, протяжённым, плоским.</summary>
    private static string Instrumental(Measure m) => m.Code switch
    {
        0 => "штучным",
        1 => "весовым",
        2 => "денежным",
        3 => "объёмным",
        4 => "протяжённым",
        5 => "плоским",
        _ => m.Word
    };
}
