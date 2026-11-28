namespace AL.Data;

/// <summary>
/// ОРУДИЕ «РАБОТЫ ВЫПОЛНЕНА» (задание пользователя, 27.10.2026): поле «Орудие:» в «1. Объекты» указывает, ЧТО воздействует на объекты
/// действия. Задано – служебный акт «Начислить труд» (34) берёт орудием этот объект (вещь либо человек), а не объект-субъект текущего
/// субъекта; null – прежнее правило (орудие – текущий субъект). Ставит окно выбора; живого преемника ищет оно же перед действием.
/// </summary>
public static class LabourTool
{
    [ThreadStatic] private static ToolScope? _operation;
    /// <summary>Объект-орудие; null – текущий субъект.</summary>
    public static int? ObjectId { get; set; }

    /// <summary>Подпись выбранного орудия либо текущего субъекта в окне объектов.</summary>
    public static string DisplayName { get; set; } = string.Empty;

    internal static int? EffectiveObjectId => _operation is null ? ObjectId : _operation.Id;

    internal static IDisposable UseForOperation(int? id)
    {
        return _operation = new ToolScope(id, _operation);
    }

    private sealed class ToolScope(int? id, ToolScope? previous) : IDisposable
    {
        public int? Id => id;
        public void Dispose() => _operation = previous;
    }
}
