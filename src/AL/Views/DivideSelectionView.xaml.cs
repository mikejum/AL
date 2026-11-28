using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;

namespace AL.Views;

/// <summary>Единая рамка выбора: меняется область дерева частей/списка веществ, а не всё окно.</summary>
public partial class DivideSelectionView : UserControl
{
    private readonly Dictionary<object, UserControl> _bodies = new(ReferenceEqualityComparer.Instance);

    public DivideSelectionView(object model)
    {
        InitializeComponent();
        Show(model);
    }

    public void Show(object model)
    {
        EditFlow.CommitAllEdits(this);
        if (!_bodies.TryGetValue(model, out var body))
        {
            body = model is DisassemblePartsViewModel ? new ComplectView() : new DecomposeSelectView();
            // Используем существующие области выбора со всеми обработчиками дерева,
            // поиска и перетаскивания. Заголовок и команды принадлежат общей рамке.
            var grid = (Grid)body.Content;
            var last = grid.RowDefinitions.Count - 1;
            foreach (var child in grid.Children.Cast<UIElement>().Where(c => Grid.GetRow(c) == 0 || Grid.GetRow(c) == last).ToArray())
                grid.Children.Remove(child);
            grid.RowDefinitions[0].Height = new GridLength(0);
            grid.RowDefinitions[last].Height = new GridLength(0);
            grid.Margin = new Thickness(0);
            body.DataContext = model;
            _bodies.Add(model, body);
            Bodies.Children.Add(body);
        }
        DataContext = model;
        // Новая область готовится до скрытия прежней: пустого кадра нет и при первом выборе.
        body.Visibility = Visibility.Visible;
        OverlayStack.SetCovered(body, false);
        body.UpdateLayout();
        foreach (var other in _bodies.Values)
            if (!ReferenceEquals(other, body))
            {
                OverlayStack.SetCovered(other, true);
                other.Visibility = Visibility.Collapsed;
            }
    }

    private void OnList(object sender, RoutedEventArgs e)
    {
        if (DataContext is IDivideWindow model) DivideMenu.Open(Pick, Arrow, model);
    }
}
