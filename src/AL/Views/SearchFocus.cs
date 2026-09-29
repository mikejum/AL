using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AL.Views;

/// <summary>
/// Ctrl+F – В СТРОКУ ПОИСКА (решение пользователя, 25.09.2026). Строки поиска узнаются по общему
/// стилю: «SearchBox» – поиск по таблице, «SearchBoxFill» – поиск по словарю дерева; своего
/// признака окнам заводить не нужно, новое окно с поиском подхватится само.
/// </summary>
public static class SearchFocus
{
    /// <summary>
    /// Поставить курсор в строку поиска внутри <paramref name="root"/> и выделить набранное, чтобы
    /// новый набор его заменил. Сперва – поиск по таблице, нет его – по словарю. false – поиска нет.
    /// </summary>
    public static bool FocusIn(DependencyObject root)
    {
        foreach (var key in new[] { "SearchBox", "SearchBoxFill" })
        {
            if (Application.Current?.TryFindResource(key) is Style style && Find(root, style) is { } box)
            {
                box.Focus();
                Keyboard.Focus(box);
                box.SelectAll();
                return true;
            }
        }

        return false;
    }

    /// <summary>Первое видимое и доступное поле с этим стилем – по визуальному дереву.</summary>
    public static TextBox? Find(DependencyObject parent, Style style)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is UIElement { IsVisible: false })
            {
                continue;
            }

            if (child is TextBox tb && ReferenceEquals(tb.Style, style) && tb.IsEnabled)
            {
                return tb;
            }

            if (Find(child, style) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
