using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 148 (просьба пользователя, 04.10.2026): «Умолчания» – переход между ярлыками «Операции пользователя» и
/// «Служебные операции» долгий. Засекаем переход (с перерисовкой) и проверяем, что строки таблицы при прокрутке
/// идут вместе: каждая ячейка строки стоит на одной высоте со своей строкой.
/// </summary>
[Collection("Настройки программы")]
public sealed class DefaultsTabSwitchTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;

    public DefaultsTabSwitchTests(ITestOutputHelper output) => _out = output;

    public void Dispose() => _db.Dispose();

    private sealed class Dialog : IDialogService
    {
        public void ShowMessage(string message, string title = "AL") { }
        public void ShowError(string message, string title = "Ошибка") { }
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    [Fact]
    public void Переход_между_ярлыками_быстрый_и_строки_не_разъезжаются()
    {
        UiThread.Run(() =>
        {
            var vm = new DefaultsViewModel(_db.Repo, new Dialog());
            // Таблица – мимо свойства: его смена пишет настройки пользователя.
            typeof(DefaultsViewModel).GetField("_isFormMode", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .SetValue(vm, false);
            Assert.True(vm.Load());
            var view = new DefaultsView { DataContext = vm };
            var window = new Window { Content = view, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            var sw = Stopwatch.StartNew();
            window.Show();
            UiThread.DoEvents();
            _out.WriteLine($"открытие: {sw.ElapsedMilliseconds} мс; строк: пользователя {vm.UserRows.Count}, служебных {vm.ServiceRows.Count}");
            try
            {
                var times = new System.Collections.Generic.List<long>();
                for (var i = 0; i < 4; i++)
                {
                    sw.Restart();
                    vm.ActiveTab = 1 - vm.ActiveTab;
                    UiThread.DoEvents();
                    times.Add(sw.ElapsedMilliseconds);
                }

                _out.WriteLine("переходы: " + string.Join(", ", times) + " мс");

                // Прокрутка: ячейки каждой видимой строки – на одной высоте со строкой.
                vm.ActiveTab = 1;
                UiThread.DoEvents();
                var grid = (DataGrid)view.FindName("ServiceGrid");
                var viewer = UiThread.Find<ScrollViewer>(grid).First();
                foreach (var offset in new[] { 5d, 17d, 3d, 40d })
                {
                    viewer.ScrollToVerticalOffset(offset);
                    UiThread.DoEvents();
                    foreach (var row in UiThread.Find<DataGridRow>(grid).Where(r => r.IsVisible))
                    {
                        var y = row.TransformToAncestor(window).Transform(new Point(0, 0)).Y;
                        foreach (var cell in UiThread.Find<DataGridCell>(row))
                        {
                            var cy = cell.TransformToAncestor(window).Transform(new Point(0, 0)).Y;
                            Assert.True(Math.Abs(cy - y) < 1.5, $"ячейка столбца {cell.Column?.DisplayIndex} на {cy}, строка на {y}");
                        }
                    }
                }

                // Прежде – 330–640 мс на переход: механизм ввода (EditFlow) при каждом возврате на ярлык заново ставил стиль
                // ячеек поверх своего же; без этого – десятки миллисекунд.
                Assert.True(times.Skip(1).Average() < 250, "переход между ярлыками медленный: " + string.Join(", ", times));
            }
            finally
            {
                window.Close();
            }
        });
    }
}
