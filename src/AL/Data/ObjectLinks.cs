
namespace AL.Data;

/// <summary>
/// ТИП СВЯЗИ «ПОТОМОК ← ПРЕДОК» (модель «Трассировки», 11–12.10.2026; вкладка «Модель» документа «Универсальный отчёт по
/// обходу объектов», раздел 2). Тип говорит, ЧТО произошло, – отчёты и операции решают по нему, что делать (идти дальше,
/// показать узел, остановиться), номеров операций они не знают.
/// </summary>
public enum LinkKind
{
    /// <summary>Т1. Тот же объект, новая версия: «Изменить», учёт труда, передача между своими, остаток актуализации.</summary>
    Continuation,

    /// <summary>Т2. Часть того же объекта: «Разделить», «Разрезать» элементарного, служебное изъятие части.</summary>
    Share,

    /// <summary>Т3. Кусок составного («Разрезать» составного): состав куска не выводится.</summary>
    CompositePiece,

    /// <summary>Т4. Штуки, сложенные в кучу (авто-соединение) либо взятые из неё по партиям «Фифо».</summary>
    HeapTerm,

    /// <summary>Т5. Часть, вошедшая в собранное целое («Собрать», служебная сборка уровня).</summary>
    Assembly,

    /// <summary>Т6. Исходный, вошедший в сплав («Сплавить», «Расплавить»): вещество – равномерно, состав утерян.</summary>
    Melt,

    /// <summary>Т7. Часть после «Разобрать» – её прежнее «я» в сборке («Наследует»).</summary>
    PreviousSelf,

    /// <summary>Т8. Вещество (и остаток), извлечённое из объекта «Разложить».</summary>
    Extraction,

    /// <summary>Т9. Факт, появившийся актуализацией плана (по правилу пользователя план и факт не связаны).</summary>
    PlanFulfilment,

    /// <summary>Связь, которую классификатор не узнал: место для разбора (так находятся новые операции).</summary>
    Unknown,

    /// <summary>
    /// ТРУДОВОЕ ВОЗДЕЙСТВИЕ – пара «орудие → предмет» акта «Начислить труд» (34): только «Трассировка» в режиме «труд» («Модель AL»,
    /// Ф18.10; 16.10.2026). Классификатор связей её не выдаёт – это не связь «приход – расход».
    /// </summary>
    Labor,

    SubjectRelation,
}

/// <summary>ПОЧЕМУ ПРЕДКОВ НЕТ (Т10 «Граница»).</summary>
public enum LinkBoundary
{
    /// <summary>Предки есть.</summary>
    None,

    /// <summary>«Добавить» (и служебное добавление): объект возник в учёте.</summary>
    Added,

    /// <summary>Получен от чужого (или работника) либо как обязательство по сделке – предка в нашем учёте нет.</summary>
    Received,

    /// <summary>«Отменить» восстанавливает объекты, но друг в друга их не превращает – связь разорвана.</summary>
    Undone,

    /// <summary>Отрицательный плановый, заведённый самим планом выбытия (будущее «Удалить», «Потребить»).</summary>
    PlanCreated,

    /// <summary>Операции-создателя не нашлось (повреждённая база, объект без приходной фазы).</summary>
    NoOperation,
}

/// <summary>
/// Связь объекта с одним предком. <see cref="Weight"/> – доля w: какая часть ПРЕДКА ушла в этот объект (1 – целиком;
/// null – не установить, «?»). Доля корня в предке – произведение w по пути.
/// </summary>
public sealed record ObjectLink(int ParentId, LinkKind Kind, double? Weight, string Note = "");

/// <summary>
/// Предки объекта: операция-создатель (номер, служебная ли), связи; пусто – граница с причиной. Отправитель – субъект из
/// поля «Отправители» приходной фазы (0 – не записан), у границы «получен» – от кого.
/// </summary>
public sealed record ObjectLinks(
    int ObjectId,
    int OperationId,
    int OperationNumber,
    bool ServiceOperation,
    IReadOnlyList<ObjectLink> Links,
    LinkBoundary Boundary,
    int SenderId = 0);

/// <summary>Слова типов связей и границ – для окон и причин конца ветви («Трассировка»).</summary>
public static class LinkWords
{
    // Названия типов связи – с заглавной (решения пользователя, 13.10.2026) (прежние – <see cref="LegacyKindWord"/>).
    public static string Of(LinkKind kind) => kind switch
    {
        LinkKind.Continuation => "Продолжение",
        LinkKind.Share => "Доля",
        LinkKind.CompositePiece => "Часть составного",
        LinkKind.HeapTerm => "Штука кучи",
        LinkKind.Assembly => "Составной объект",
        LinkKind.Melt => "Сплав",
        LinkKind.PreviousSelf => "Прежняя часть",
        LinkKind.Extraction => "Извлеченное вещество",
        LinkKind.PlanFulfilment => "Актуализация",
        LinkKind.Labor => "Трудовое воздействие",
        LinkKind.SubjectRelation => "Отношение с субъектом",
        _ => "Не узнано",
    };

    public static string Of(LinkBoundary boundary) => boundary switch
    {
        LinkBoundary.Added => "добавлен",
        LinkBoundary.Received => "получен извне",
        LinkBoundary.Undone => "связь сорвана отменой",
        LinkBoundary.PlanCreated => "заведён планом",
        LinkBoundary.NoOperation => "источник не найден",
        _ => string.Empty,
    };

    /// <summary>
    /// Значение свойства «Начало ветви» «Трассировки» (решение пользователя, 13.10.2026): «Добавлен», «Получен извне», «Заведен планом»,
    /// «Операция отменена», «Не найдено». Отметки «не найдено: …» итога – прежними словами (<see cref="Of(LinkBoundary)"/>).
    /// </summary>
    public static string Start(LinkBoundary boundary) => boundary switch
    {
        LinkBoundary.Added => "Добавлен",
        LinkBoundary.Received => "Получен извне",
        LinkBoundary.PlanCreated => "Заведен планом",
        LinkBoundary.Undone => "Операция отменена",
        LinkBoundary.NoOperation => "Не найдено",
        _ => string.Empty,
    };
}
