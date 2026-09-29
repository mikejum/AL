using System.Collections.Generic;

namespace AL.Services;

/// <summary>
/// ПАМЯТЬ ЛЕВОГО МЕНЮ МЕЖДУ СЕАНСАМИ (решение пользователя, 23.09.2026; тест 84,
/// MenuMemoryTests): открытый пункт, раскрытые ветви и прокрутка. Хранится в настройках
/// (<see cref="UserSettings.Menu"/>), снимается при закрытии окна и восстанавливается при
/// запуске. Пункты названы ПУТЯМИ ОТ КОРНЯ по <c>Title</c> («Отчёты» → «Остатки и обороты»):
/// заголовок — ключ настроек пункта, он не зависит ни от языка, ни от нумерации в меню.
/// </summary>
public sealed class MenuMemory
{
    /// <summary>Путь открытого пункта; пусто — «О программе».</summary>
    public List<string> Selected { get; set; } = new();

    /// <summary>Пути раскрытых ветвей.</summary>
    public List<List<string>> Expanded { get; set; } = new();

    /// <summary>Вертикальная прокрутка дерева меню (в единицах ScrollViewer).</summary>
    public double Scroll { get; set; }
}
