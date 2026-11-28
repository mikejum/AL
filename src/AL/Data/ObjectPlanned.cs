
namespace AL.Data;

/// <summary>
/// «Пл» — СЛУЖЕБНОЕ СВОЙСТВО ОБЪЕКТА В ДЕРЕВЕ СПРАВОЧНИКА И В ОТЧЁТЕ (решение пользователя,
/// 19.09.2026): фактический объект или плановый. Живёт в поле «Плановый» таблицы «Объекты»;
/// как «Рз», у него словарь из двух значений, известный заранее, и полный замок.
/// </summary>
public static class ObjectPlanned
{
    public const string FutureDeletionRefusal = "Запрещается удаление плановых объектов будущей датой. "
        + "Если вы хотите актуализировать плановый объект или изменить срок его исполнения, используйте действие «Изменить».";

    /// <summary>Короткое имя — как столбец значков в таблицах объектов.</summary>
    public const string ShortName = "Пл";

    /// <summary>Значение словами: фактический.</summary>
    public const string FactWord = "Фактический";

    /// <summary>Значение словами: плановый.</summary>
    public const string PlannedWord = "Плановый";

    /// <summary>Оба значения — для словаря узла дерева и отбора в отчёте.</summary>
    public static IReadOnlyList<string> Values { get; } = new[] { FactWord, PlannedWord };

    /// <summary>Значение словами по признаку «плановый».</summary>
    public static string WordOf(bool planned) => planned ? PlannedWord : FactWord;

    /// <summary>Это ли поле «Пл» (по короткому имени в отчёте и дереве).</summary>
    public static bool IsField(string? name)
        => string.Equals(name, ShortName, StringComparison.OrdinalIgnoreCase);
}
