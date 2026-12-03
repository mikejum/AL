using System.Windows;
using System.Windows.Controls;

namespace AL.Views;

/// <summary>Главная раскладка: меню, разделитель фиксированной ширины, рабочее поле.</summary>
public sealed class MenuWorkspaceGrid : Grid
{
    protected override Size MeasureOverride(Size constraint)
    {
        if (ColumnDefinitions.Count == 3 && double.IsFinite(constraint.Width))
        {
            var menu = ColumnDefinitions[0];
            var splitter = ColumnDefinitions[1];
            var workspace = ColumnDefinitions[2];
            // Ограничиваем ДО измерения содержимого: ActualWidth самого Grid уже может
            // быть шире окна из-за сохранённой пиксельной ширины меню и MinWidth справа.
            var maximum = Math.Max(menu.MinWidth,
                constraint.Width - splitter.Width.Value - workspace.MinWidth);
            menu.MaxWidth = maximum;
            if (menu.Width.IsAbsolute && menu.Width.Value > maximum)
                menu.Width = new GridLength(maximum);
        }

        return base.MeasureOverride(constraint);
    }
}
