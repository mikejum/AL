using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 500 (решения пользователя, 27.10.2026): а) поле «Субъект:» окна выбора «1. Объекты» заполнено – жёлтый фон и крестик
/// очистки, по образцу строки поиска; крестик снимает субъекта у всех действий; б) отрицательное «Число» в таблицах окон
/// действий («Было/Станет», views:UnitColumns) – красным, как К, М, Н.
/// </summary>
[Collection("Настройки программы")]
public sealed class UserRequests1027Tests : IDisposable
{
    private readonly TestBase _db;

    public UserRequests1027Tests()
    {
        _db = new TestBase();
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public void а_Субъект_жёлтый_фон_и_крестик_очистки()
    {
        MainHost.SeedObject(_db);
        var stranger = _db.Repo.InsertReturningId("Справочник субъектов", new Dictionary<string, object?> { ["Имя"] = "Пётр" });
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var chooser = ((OperationsViewModel)main.Nodes[0]).Objects;
            var transfer = chooser.Actions.OfType<TransferObjectsViewModel>().Single();
            var lend = chooser.ExecutionActions.OfType<LendObjectsViewModel>().Single();
            main.Navigate(transfer);

            var view = new CurrentObjectsView { DataContext = main.SelectedContent };
            var window = new Window { Content = view, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var box = (TextBox)view.FindName("HostSubjectBox");
                var clear = (Button)view.FindName("ClearHostSubjectButton");
                Assert.Equal(Colors.White, ((SolidColorBrush)box.Background).Color);
                Assert.False(clear.IsVisible);

                transfer.AdoptSubject(stranger, "Пётр");
                UiThread.DoEvents();
                Assert.True(chooser.HasSubject);
                Assert.Equal(Color.FromRgb(0xFF, 0xF4, 0xCE), ((SolidColorBrush)box.Background).Color);
                Assert.True(clear.IsVisible);

                clear.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                UiThread.DoEvents();
                Assert.Equal(string.Empty, chooser.SubjectName);
                Assert.Equal(0, transfer.SubjectId);
                Assert.False(chooser.HasSubject);
                Assert.Equal(Colors.White, ((SolidColorBrush)box.Background).Color);
                Assert.False(clear.IsVisible);

                // Субъект снят у всех действий: в другом действии поле тоже пусто.
                main.Navigate(lend);
                Assert.Same(lend, main.SelectedContent);
                Assert.Equal(string.Empty, chooser.SubjectName);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private sealed record Row(string Value);

    [Fact]
    public void б_Отрицательное_Число_в_таблицах_окон_действий_красным()
    {
        UiThread.Run(() =>
        {
            var was = UserSettings.Current.NumberUnitMode;
            UserSettings.Current.NumberUnitMode = true;
            try
            {
                var grid = new DataGrid { AutoGenerateColumns = false, ItemsSource = new[] { new Row("-3"), new Row("5") } };
                grid.Columns.Add(new DataGridTextColumn
                {
                    Header = UnitColumns.NumberHeader,
                    Binding = new System.Windows.Data.Binding(nameof(Row.Value)),
                    Visibility = Visibility.Collapsed,
                });
                UnitColumns.SetEnabled(grid, true);
                var window = new Window { Content = grid, Width = 400, Height = 300, ShowActivated = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
                window.Show();
                UiThread.DoEvents();
                try
                {
                    var texts = Find<TextBlock>(grid).Where(t => t.Text is "-3" or "5").ToDictionary(t => t.Text);
                    Assert.Equal(Color.FromRgb(0xFF, 0x17, 0x44), ((SolidColorBrush)texts["-3"].Foreground).Color);
                    Assert.NotEqual(Color.FromRgb(0xFF, 0x17, 0x44), ((SolidColorBrush)texts["5"].Foreground).Color);
                }
                finally
                {
                    window.Close();
                }
            }
            finally
            {
                UserSettings.Current.NumberUnitMode = was;
            }
        });
    }

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t)
            {
                yield return t;
            }

            foreach (var inner in Find<T>(child))
            {
                yield return inner;
            }
        }
    }
}
