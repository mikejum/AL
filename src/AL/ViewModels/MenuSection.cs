using System.Windows.Media;

namespace AL.ViewModels;

/// <summary>
/// Цвета разделов левого меню (полоска у левого края каждого пункта). Приглушённые тона, чтобы
/// красный у «Настройки» читался как раздел, а не как ошибка. Кисти заморожены — общие на все
/// пункты, менять во время работы их не нужно.
/// </summary>
internal static class MenuSection
{
    /// <summary>«Работа с объектами» — жёлтый, как на кнопках помощи (бледно-жёлтый, не оранжевый).</summary>
    public static readonly Brush Operations = Frozen("#FFEB9E");

    /// <summary>«Отчёты» — зелёный.</summary>
    public static readonly Brush Reports = Frozen("#3FA95B");

    /// <summary>«Настройка» — розовый.</summary>
    public static readonly Brush Settings = Frozen("#DB7093");

    private static Brush Frozen(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
