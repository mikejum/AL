using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 94 (решение пользователя, 25.09.2026). Ctrl+F – курсор в строку поиска показанного окна:
/// строка узнаётся по общему стилю («SearchBox», у словарей дерева – «SearchBoxFill»); скрытая и
/// недоступная пропускаются; поиск по таблице – раньше поиска по словарю; набранное выделяется.
/// </summary>
public sealed class SearchFocusTests
{
    [Fact]
    public void Курсор_в_видимую_строку_поиска()
        => UiThread.Run(() =>
        {
            var search = (Style)Application.Current.FindResource("SearchBox");
            var fill = (Style)Application.Current.FindResource("SearchBoxFill");

            var hidden = new TextBox { Style = search, Visibility = Visibility.Collapsed };
            var plain = new TextBox();
            var dictionary = new TextBox { Style = fill };
            var table = new TextBox { Style = search, Text = "болт" };
            var panel = new StackPanel { Children = { hidden, plain, dictionary, table } };
            var window = new Window { Content = panel, Width = 300, Height = 300, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                Assert.True(SearchFocus.FocusIn(window));
                Assert.Same(table, FocusManager.GetFocusedElement(window));
                Assert.Equal("болт", table.SelectedText);

                // Поиска по таблице нет – поиск по словарю.
                table.Visibility = Visibility.Collapsed;
                UiThread.DoEvents();
                Assert.True(SearchFocus.FocusIn(window));
                Assert.Same(dictionary, FocusManager.GetFocusedElement(window));

                // Поиска нет вовсе – клавиша ничего не делает.
                dictionary.IsEnabled = false;
                Assert.False(SearchFocus.FocusIn(window));
            }
            finally
            {
                window.Close();
            }
        });
}
