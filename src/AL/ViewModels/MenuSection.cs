using System.Windows.Media;

namespace AL.ViewModels;

/// <summary>
/// Цвета разделов левого меню (полоска у левого края каждого пункта). Приглушённые тона, чтобы
/// красный у «Настройки» читался как раздел, а не как ошибка. Кисти заморожены — общие на все
/// пункты, менять во время работы их не нужно.
/// </summary>
internal static class MenuSection
{
    /// <summary>«II. Отчёты» — жёлтый, как на кнопках помощи (бледно-жёлтый, не оранжевый; решение пользователя, 28.10.2026).</summary>
    public static readonly Brush Reports = Frozen("#FFEB9E");

    /// <summary>«I. Действия» — зелёный.</summary>
    public static readonly Brush Actions = Frozen("#3FA95B");

    /// <summary>«Настройка» — розовый.</summary>
    public static readonly Brush Settings = Frozen("#DB7093");

    private static Brush Frozen(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
