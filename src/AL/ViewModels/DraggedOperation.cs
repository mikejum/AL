namespace AL.ViewModels;

/// <summary>
/// Операция, перетаскиваемая из списка «Текущие операции» на пункт меню.
///
/// Кроме идентификатора несёт номер операции: по нему видно, примет ли её экран, — так,
/// операцию исправления исправлять нельзя. Проверка нужна до броска, чтобы курсор сразу
/// показал запрет.
/// </summary>
public sealed record DraggedOperation(int Id, int Number)
{
    /// <summary>Формат переноса — свой, отдельный от переноса объектов.</summary>
    public const string DragFormat = "AL.DraggedOperation";
}
