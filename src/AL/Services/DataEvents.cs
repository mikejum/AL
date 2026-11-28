
namespace AL.Services;

/// <summary>
/// СОБЫТИЯ БАЗЫ ДЛЯ ОКОН, КОТОРЫМ О НИХ НЕКОМУ СКАЗАТЬ. Очистку базы делают «Параметры системы», а
/// возвращать меню в начальное положение (притушенные пункты) – главному окну (решение
/// пользователя, 26.09.2026).
/// </summary>
public static class DataEvents
{
    /// <summary>База очищена («Параметры системы» → «Очистить базу»).</summary>
    public static event Action? DatabaseCleared;

    public static void RaiseDatabaseCleared() => DatabaseCleared?.Invoke();

    /// <summary>
    /// Название в «Справочнике объектов» переименовано (прежнее, новое): картинка объекта переезжает следом
    /// (ObjectPictures; решение пользователя, 06.10.2026).
    /// </summary>
    public static event Action<string, string>? ObjectNameRenamed;

    public static void RaiseObjectNameRenamed(string oldName, string newName) => ObjectNameRenamed?.Invoke(oldName, newName);
}
