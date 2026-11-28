using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 354. ГОРЯЧИЕ КЛАВИШИ РЕЖИМА ПРОСМОТРА (решение пользователя, 18.10.2026): Ctrl+P – таблица, Ctrl+O – форма, Ctrl+I – иконки.
/// Переключается первый видимый переключатель показанного окна, где режим есть (ViewModeBox.SwitchIn), тем же путём, что выбор в
/// списке; режима нет – клавиша не обрабатывается. Главное окно в тестах не строится – вызов закреплён исходником.
/// </summary>
public sealed class ViewModeKeysTests
{
    [Fact]
    public void Тест354_Ctrl_P_O_I_переключают_режим()
        => UiThread.Run(() =>
        {
            Assert.Equal(0, ViewModeBox.CodeOfKey(Key.P));
            Assert.Equal(1, ViewModeBox.CodeOfKey(Key.O));
            Assert.Equal(4, ViewModeBox.CodeOfKey(Key.I));
            Assert.Null(ViewModeBox.CodeOfKey(Key.F));

            var hidden = new ViewModeBox { Modes = "0,1,4", Visibility = Visibility.Collapsed };
            var box = new ViewModeBox { Modes = "0,1" };
            var panel = new StackPanel();
            panel.Children.Add(hidden);
            panel.Children.Add(box);
            var window = new Window { Content = panel, Width = 300, Height = 200, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                Assert.True(ViewModeBox.SwitchIn(panel, 1));   // Ctrl+O – форма
                UiThread.DoEvents();
                Assert.Equal(1, box.Mode);
                Assert.True(box.IsForm);
                Assert.Equal(0, hidden.Mode);                   // скрытый переключатель не трогается

                Assert.False(ViewModeBox.SwitchIn(panel, 4));  // иконок у видимого нет
                Assert.True(ViewModeBox.SwitchIn(panel, 0));   // Ctrl+P – таблица
                UiThread.DoEvents();
                Assert.Equal(0, box.Mode);
            }
            finally
            {
                window.Close();
            }

            var dir = System.AppContext.BaseDirectory;
            while (dir is not null && !System.IO.File.Exists(System.IO.Path.Combine(dir, "src", "AL", "AL.csproj")))
            {
                dir = System.IO.Path.GetDirectoryName(dir);
            }

            var code = System.IO.File.ReadAllText(System.IO.Path.Combine(dir!, "src", "AL", "Views", "MainWindow.xaml.cs"));
            Assert.Matches(@"Keyboard\.Modifiers == ModifierKeys\.Control && ViewModeBox\.CodeOfKey\(e\.Key\)", code);
        });
}
