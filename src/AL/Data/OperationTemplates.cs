namespace AL.Data;

/// <summary>
/// ШАБЛОНЫ ОПЕРАЦИЙ (решения пользователя, 22.10.2026; пункт «6. Шаблоны»). Шаблон – название и ссылка на ОСНОВНУЮ операцию-образец
/// (первую пользовательскую операцию блока; блок устанавливается по ней, своей ссылки на блок нет). Записывается из окна выполнения
/// операции полем «Сохранить как шаблон» – после успешной записи; повтор открывает окно той же операции с подобранными объектами.
/// ПОРЯДОК В СПИСКЕ – ПОРЯДОК КЛЮЧЕЙ: перестановка переписывает содержимое строк. У составного шаблона порядок шагов
/// задаёт поле «Состав» со списком названий простых шаблонов.
/// Отмена операции-образца шаблон не трогает; «Очистить базу» удаляет и шаблоны.
/// </summary>
public static class OperationTemplates
{
    public const string Table = "Шаблоны";
    public const string Id = "ID";
    public const string Operation = "Операция";
    public const string Name = "Название";
    public const string Parts = "Состав";
}

/// <summary>Шаблон: ключ записи, операция-образец, название.</summary>
public sealed record OperationTemplate(int Id, int OperationId, string Name, IReadOnlyList<string>? Parts = null)
{
    public bool Composite => Parts is not null;
}
