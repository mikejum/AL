using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 353. ПОЛЯ СТОЛБЦАМИ – СТРЕЛКИ ПО СЕТКЕ (решение пользователя, 18.10.2026; EditFlow.GridArrow): в таблице, где строка – запись,
/// а поля – столбцы (окно цены новых названий, таблица ввода «Добавить», «Было/Станет»), ↓/↑ ведут к значению того же столбца
/// ниже/выше, ←/→ – к соседнему в строке (список единиц у числа – тоже остановка). В тексте ←/→ уходят из поля только с края.
/// Прежде ↓ шла «к следующему значению» по строке – на список единиц в той же ячейке.
/// </summary>
public sealed class GridArrowsTests
{
    private static void Settle()
    {
        for (var i = 0; i < 6; i++)
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.SystemIdle,
                new Action(() => frame.Continue = false));
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            System.Threading.Thread.Sleep(10);
        }

        if (Keyboard.FocusedElement is DataGrid grid
            && UiThread.Find<DataGridCell>(grid).FirstOrDefault(c => c.IsEditing) is { } cell
            && UiThread.Find<TextBox>(cell).FirstOrDefault() is { } box)
        {
            box.Focus();
        }
    }

    private static void Key(Key key)
    {
        var target = (UIElement)Keyboard.FocusedElement!;
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key)
            { RoutedEvent = UIElement.PreviewKeyDownEvent });
        Settle();
    }

    /// <summary>«Работа выполнена» со списком единиц времени (в тесте без базы единиц нет – задаём сами).</summary>
    private static FieldEntry Labour()
    {
        var hour = new AL.Data.MeasureUnit(1, AL.Data.Measures.Time, string.Empty, "час", 1d, true);
        var field = new LabourField().Field;
        field.TimeUnits = new List<AL.Data.MeasureUnit> { hour };
        field.TimeUnit = hour;
        return field;
    }

    [Fact]
    public void Тест353_стрелки_по_столбцу_и_по_строке()
        => UiThread.Run(() =>
        {
            var records = Enumerable.Range(0, 3).Select(i => (IReadOnlyList<FieldEntry>)new List<FieldEntry>
            {
                new() { Name = "Название", Value = "Запись " + i, IsReadOnly = true },
                new() { Name = "Число", Value = "12" },
                Labour(),
                new() { Name = "Комментарий", Value = string.Empty }
            }).ToList();

            string Where()
            {
                for (var d = Keyboard.FocusedElement as DependencyObject; d is not null; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
                {
                    if (d is DataGridCell cell && cell.DataContext is FieldTableRow row)
                    {
                        var kind = Keyboard.FocusedElement is TextBox ? "ввод" : FindCombo() ? "список" : Keyboard.FocusedElement?.GetType().Name;
                        return $"{kind}:{Lang(cell.Column.Header)}:{records.FindIndex(r => ReferenceEquals(r, row.Fields))}";
                    }
                }

                return Keyboard.FocusedElement?.GetType().Name ?? "нет";
            }

            bool FindCombo()
            {
                for (var d = Keyboard.FocusedElement as DependencyObject; d is not null; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
                {
                    if (d is ComboBox)
                    {
                        return true;
                    }
                }

                return false;
            }

            static string Lang(object? header) => AL.Services.Lang.Ru(header as string);

            void Caret(int index)
            {
                var box = (TextBox)Keyboard.FocusedElement!;
                box.Select(Math.Min(index, box.Text.Length), 0);
            }

            var ok = new Button { Content = "ОК" };
            var grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false, Height = 300 };
            FieldTable.SetFields(grid, records[0]);
            grid.ItemsSource = FieldTable.Rows(records);
            EditFlow.SetEnabled(grid, true);
            EditFlow.SetOkButton(grid, ok);
            var panel = new StackPanel();
            panel.Children.Add(grid);
            panel.Children.Add(ok);
            var window = new Window { Content = panel, Width = 1000, Height = 500, Topmost = true, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
            window.Show();
            window.Activate();
            UiThread.DoEvents();
            try
            {
                Assert.True(EditFlow.FocusFirstValue(grid));
                Settle();
                Assert.Equal("ввод:Число:0", Where());

                Key(System.Windows.Input.Key.Down);
                Assert.Equal("ввод:Число:1", Where());   // по столбцу, а не на соседнее значение строки

                Caret(1);
                Key(System.Windows.Input.Key.Right);
                Assert.Equal("ввод:Число:1", Where());   // курсор внутри текста – стрелка остаётся полю

                Caret(2);
                Key(System.Windows.Input.Key.Right);
                Assert.Equal("ввод:Работа выполнена:1", Where());
                Key(System.Windows.Input.Key.Right);
                Assert.Equal("список:Работа выполнена:1", Where());   // единицы времени – остановка в строке
                Key(System.Windows.Input.Key.Right);
                Assert.Equal("ввод:Комментарий:1", Where());

                Key(System.Windows.Input.Key.Left);
                Assert.Equal("список:Работа выполнена:1", Where());
                Key(System.Windows.Input.Key.Left);
                Assert.Equal("ввод:Работа выполнена:1", Where());
                Caret(0);
                Key(System.Windows.Input.Key.Left);
                Assert.Equal("ввод:Число:1", Where());

                Key(System.Windows.Input.Key.Up);
                Assert.Equal("ввод:Число:0", Where());
                Key(System.Windows.Input.Key.Down);
                Key(System.Windows.Input.Key.Down);
                Assert.Equal("ввод:Число:2", Where());
                Key(System.Windows.Input.Key.Down);
                Assert.True(ok.IsKeyboardFocused, Where());   // ниже значений нет – как у Enter
            }
            finally
            {
                window.Close();
            }
        });
}
