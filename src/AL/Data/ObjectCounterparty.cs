namespace AL.Data;

/// <summary>
/// «КОНТРАГЕНТ» ОБЪЕКТА в дереве справочника объектов (решение пользователя, 08.09.2026):
/// столбец [Контрагент] таблицы «Объекты» показывается служебным узлом сразу за «М→К» — чтобы
/// поле было видно в устройстве справочника. Строки в «Справочнике объектов» у него нет
/// (см. OperationAction — тот же приём). Замок полный: не переименовать, не удалить, не
/// скрыть, не переместить, ветви, словаря и синонимов нет. В настройку отчёта не попадает —
/// там у контрагента своя вкладка.
/// </summary>
public static class ObjectCounterparty
{
    public const string Field = "Контрагент";

    public static bool IsField(string? name)
        => string.Equals(name?.Trim(), Field, System.StringComparison.OrdinalIgnoreCase);
}
