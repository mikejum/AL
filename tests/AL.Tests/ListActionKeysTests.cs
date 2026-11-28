using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AL.Views;
using CommunityToolkit.Mvvm.Input;
using Xunit;

namespace AL.Tests;

public sealed class ListActionKeysTests
{
    [Theory]
    [InlineData("Остатки", true, false)]
    [InlineData("Трассировка", true, true)]
    [InlineData("Формы", true, false)]
    [InlineData("Шаблоны", false, true)]
    public void Клавиши_нажимают_кнопки_соответствующего_списка(string page, bool canAdd, bool canCombine)
        => UiThread.Run(() =>
        {
            UserControl view = page switch
            {
                "Остатки" => new SavedReportsView(),
                "Трассировка" => new TraceReportsView(),
                "Формы" => new FormsView(),
                _ => new TemplatesView()
            };
            var pageHost = new ContentControl { Content = view };
            var menu = new Button { Content = "Пункт меню" };
            var layout = new StackPanel();
            layout.Children.Add(menu);
            layout.Children.Add(pageHost);
            var window = Show(layout);
            try
            {
                Assert.True(ListActionKeys.GetEnabled(view));
                var clicks = new List<ListAction>();
                foreach (var button in UiThread.Find<Button>(view).Where(b => ListActionKeys.GetAction(b) != ListAction.None))
                {
                    button.SetCurrentValue(UIElement.IsEnabledProperty, true);
                    button.Click += (_, _) => clicks.Add(ListActionKeys.GetAction(button));
                }
                foreach (var (key, modifiers, action, available) in new[]
                {
                    (Key.Insert, ModifierKeys.None, ListAction.Add, canAdd),
                    (Key.Delete, ModifierKeys.None, ListAction.Delete, true),
                    (Key.F4, ModifierKeys.None, ListAction.Edit, true),
                    (Key.F5, ModifierKeys.None, ListAction.Copy, true),
                    (Key.Insert, ModifierKeys.Shift, ListAction.Composite, canCombine)
                })
                {
                    clicks.Clear();
                    // Клавиша приходит от меню за пределами страницы, выделение списка не активно.
                    FocusManager.SetFocusedElement(window, menu);
                    Assert.Equal(available, ListActionKeys.TryRunIn(pageHost, key, modifiers, menu));
                    if (available) Assert.Equal(action, Assert.Single(clicks));
                    else Assert.Empty(clicks);
                }

            }
            finally { window.Close(); }
        });

    [Fact]
    public void Поля_ввода_модификаторы_повторы_и_недоступные_кнопки_учитываются()
        => UiThread.Run(() =>
        {
            var clicks = 0;
            var commands = 0;
            var button = new Button { Content = "Удалить", Command = new RelayCommand(() => commands++) };
            ListActionKeys.SetAction(button, ListAction.Delete);
            button.Click += (_, _) => clicks++;
            var root = new StackPanel();
            root.Children.Add(button);
            var text = new TextBox();
            var combo = new ComboBox();
            var password = new PasswordBox();
            root.Children.Add(text);
            root.Children.Add(combo);
            root.Children.Add(password);
            var window = Show(root);
            try
            {
                foreach (var editor in new DependencyObject[] { text, combo, password })
                    Assert.False(ListActionKeys.TryRun(root, Key.Delete, ModifierKeys.None, editor));
                Assert.False(ListActionKeys.TryRun(root, Key.Delete, ModifierKeys.Control, root));
                Assert.False(ListActionKeys.TryRun(root, Key.Delete, ModifierKeys.Shift, root));
                Assert.True(ListActionKeys.TryRun(root, Key.Delete, ModifierKeys.None, root, repeat: true));
                Assert.Equal(0, clicks);
                Assert.Equal(0, commands);

                button.IsEnabled = false;
                Assert.True(ListActionKeys.TryRun(root, Key.Delete, ModifierKeys.None, root));
                Assert.Equal(0, commands);
                button.IsEnabled = true;
                Assert.True(ListActionKeys.TryRun(root, Key.Delete, ModifierKeys.None, root));
                Assert.Equal(1, clicks);
                Assert.Equal(1, commands);

                button.Visibility = Visibility.Collapsed;
                Assert.False(ListActionKeys.TryRun(root, Key.Delete, ModifierKeys.None, root));
                Assert.Equal(1, commands);
            }
            finally { window.Close(); }
        });

    [Fact]
    public void F4_F5_работают_при_сером_выделении_и_фокусе_в_поиске()
        => UiThread.Run(() =>
        {
            var edits = 0;
            var copies = 0;
            var edit = new Button { Command = new RelayCommand(() => edits++) };
            var copy = new Button { Command = new RelayCommand(() => copies++) };
            ListActionKeys.SetAction(edit, ListAction.Edit);
            ListActionKeys.SetAction(copy, ListAction.Copy);
            var grid = new DataGrid { ItemsSource = new[] { "Выбранный отчёт" } };
            grid.SelectedIndex = 0;
            var search = new TextBox { Text = "поиск" };
            var combo = new ComboBox();
            var root = new StackPanel();
            root.Children.Add(edit);
            root.Children.Add(copy);
            root.Children.Add(search);
            root.Children.Add(combo);
            root.Children.Add(grid);
            var window = Show(root);
            try
            {
                FocusManager.SetFocusedElement(window, search);
                Assert.False(grid.IsKeyboardFocusWithin);
                Assert.Equal("Выбранный отчёт", grid.SelectedItem);
                Assert.True(ListActionKeys.TryRun(root, Key.F4, ModifierKeys.None, search));
                Assert.True(ListActionKeys.TryRun(root, Key.F5, ModifierKeys.None, search));
                Assert.False(ListActionKeys.TryRun(root, Key.F4, ModifierKeys.None, combo));
                Assert.Equal(1, edits);
                Assert.Equal(1, copies);
                Assert.Equal("Выбранный отчёт", grid.SelectedItem);
                Assert.Equal("поиск", search.Text);
            }
            finally { window.Close(); }
        });

    [Fact]
    public void Верхнее_окно_не_передаёт_клавиши_списку_под_ним()
        => UiThread.Run(() =>
        {
            var calls = 0;
            var button = new Button { Command = new RelayCommand(() => calls++) };
            ListActionKeys.SetAction(button, ListAction.Copy);
            var list = new StackPanel();
            ListActionKeys.SetEnabled(list, true);
            list.Children.Add(button);
            var overlay = new ContentControl { Content = new TextBlock { Text = "Открытое окно" } };
            var layout = new StackPanel();
            layout.Children.Add(list);
            layout.Children.Add(overlay);
            var window = Show(layout);
            try
            {
                Assert.False(ListActionKeys.TryRunIn(overlay, Key.F5, ModifierKeys.None, list));
                Assert.Equal(0, calls);
                Assert.True(ListActionKeys.TryRunIn(list, Key.F5, ModifierKeys.None, overlay));
                Assert.Equal(1, calls);
                list.Visibility = Visibility.Collapsed;
                Assert.False(ListActionKeys.TryRunIn(layout, Key.F5, ModifierKeys.None, overlay));
                Assert.Equal(1, calls);
            }
            finally { window.Close(); }
        });

    [Fact]
    public void ShiftInsert_в_редакторе_остаётся_вставкой()
        => UiThread.Run(() =>
        {
            var calls = 0;
            var button = new Button { Content = "Составной", Command = new RelayCommand(() => calls++) };
            ListActionKeys.SetAction(button, ListAction.Composite);
            var editor = new TextBox();
            var root = new StackPanel();
            root.Children.Add(button);
            root.Children.Add(editor);
            var window = Show(root);
            try
            {
                Assert.False(ListActionKeys.TryRun(root, Key.Insert, ModifierKeys.Shift, editor));
                Assert.Equal(0, calls);
                Assert.True(ListActionKeys.TryRun(root, Key.Insert, ModifierKeys.Shift, root));
                Assert.Equal(1, calls);
            }
            finally { window.Close(); }
        });

    private static Window Show(FrameworkElement content)
    {
        var window = new Window
        {
            Content = content, Width = 1000, Height = 700, ShowActivated = false,
            ShowInTaskbar = false, Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual
        };
        window.Show();
        UiThread.DoEvents();
        return window;
    }
}
