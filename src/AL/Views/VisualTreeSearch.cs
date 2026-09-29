using System.Windows;
using System.Windows.Media;

namespace AL.Views;

/// <summary>
/// Поиск по дереву разметки. Вынесен из окон: одно и то же хождение вверх по родителям
/// понадобилось и спискам объектов, и справочнику, и механизму ввода.
/// </summary>
public static class VisualTreeSearch
{
    /// <summary>Ближайший родитель нужного вида (или null).</summary>
    public static T? FindParent<T>(DependencyObject? source) where T : DependencyObject
    {
        while (source is not null and not T)
        {
            source = VisualTreeHelper.GetParent(source);
        }

        return source as T;
    }

    /// <summary>Первый потомок нужного вида в глубину (или null).</summary>
    public static T? FindChild<T>(DependencyObject? root) where T : DependencyObject
    {
        if (root is null)
        {
            return null;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T hit)
            {
                return hit;
            }

            if (FindChild<T>(child) is { } deeper)
            {
                return deeper;
            }
        }

        return null;
    }
}
