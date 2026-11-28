using System.Windows;
using System.Windows.Controls;
using AL.Views;
using CommunityToolkit.Mvvm.Input;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class BackNavigationTests
{
    [Fact]
    public void Возврат_нажимает_видимую_доступную_кнопку_и_её_команду()
        => UiThread.Run(() =>
        {
            var clicks = 0;
            var commands = 0;
            var panel = new StackPanel();
            var hidden = new Button { Content = "Назад", Visibility = Visibility.Collapsed };
            hidden.Click += (_, _) => throw new InvalidOperationException("Скрытая кнопка");
            panel.Children.Add(hidden);
            var back = new Button { Content = "Назад", Command = new RelayCommand(() => commands++) };
            back.Click += (_, _) => clicks++;
            panel.Children.Add(back);
            var window = new Window { Content = panel, ShowInTaskbar = false, Left = -20000, Top = -20000,
                WindowStartupLocation = WindowStartupLocation.Manual };
            window.Show();
            try
            {
                Assert.True(BackNavigation.Press(panel));
                Assert.Equal(1, clicks);
                Assert.Equal(1, commands);
                back.IsEnabled = false;
                Assert.False(BackNavigation.Press(panel));
                back.IsEnabled = true;
                back.Visibility = Visibility.Collapsed;
                Assert.False(BackNavigation.Press(panel));
            }
            finally { window.Close(); }
        });
}
