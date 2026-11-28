namespace AL.ViewModels;

/// <summary>
/// Операция, перетаскиваемая из списка «Текущие операции» на пункт меню.
///
/// Номер операции и отметка отмены определяют доступные действия в правом меню и при переносе.
/// </summary>
public sealed record DraggedOperation(int Id, int Number, bool HasUndoMark)
{
    /// <summary>Формат переноса — свой, отдельный от переноса объектов.</summary>
    public const string DragFormat = "AL.DraggedOperation";
}
