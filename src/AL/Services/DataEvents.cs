using System;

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
}
