using System.Windows;
using System.Windows.Controls;
using AL.Services;

namespace AL.Views;

/// <summary>
/// ДИАГРАММА В ПОЛОВИНЕ ОКНА ОТЧЁТА (решение пользователя, 23.10.2026): сетка из трёх столбцов – отчёт, граница, диаграмма. Граница
/// тянется мышью, доля диаграммы помнится между сеансами (тысячные, ключ – свой у каждого вида отчёта).
/// </summary>
public sealed class ChartPane
{
    private const int DefaultShare = 450;

    private readonly Grid _body;
    private readonly GridSplitter _splitter;
    private readonly FrameworkElement _chart;
    private readonly string _key;

    public ChartPane(Grid body, GridSplitter splitter, FrameworkElement chart, string key)
    {
        _body = body;
        _splitter = splitter;
        _chart = chart;
        _key = key;
        _splitter.ToolTip = Lang.T("Перетащите, чтобы изменить ширину диаграммы");
        _splitter.DragCompleted += (_, _) => Remember();
    }

    public void Apply(bool shown)
    {
        var c = _body.ColumnDefinitions;
        _splitter.Visibility = _chart.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        if (!shown)
        {
            c[0].Width = new GridLength(1, GridUnitType.Star);
            c[1].Width = new GridLength(0);
            c[2].Width = new GridLength(0);
            c[2].MinWidth = 0;
            return;
        }

        var share = System.Math.Clamp(UserSettings.Current.GetViewMode(_key, DefaultShare), 150, 850);
        c[0].Width = new GridLength(1000 - share, GridUnitType.Star);
        c[0].MinWidth = 200;
        c[1].Width = GridLength.Auto;
        c[2].Width = new GridLength(share, GridUnitType.Star);
        c[2].MinWidth = 280;
    }

    private void Remember()
    {
        var c = _body.ColumnDefinitions;
        var total = c[0].ActualWidth + c[2].ActualWidth;
        if (total <= 0)
        {
            return;
        }

        UserSettings.Current.SetViewMode(_key, (int)System.Math.Round(1000 * c[2].ActualWidth / total));
        UserSettings.Current.Save();
        Apply(shown: true);
    }
}
