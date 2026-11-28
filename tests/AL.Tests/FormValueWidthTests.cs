using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AL.Data;
using AL.ViewModels;
using AL.Views;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 318 (просьба пользователя, 16.10.2026): форма «Операций» и списков объектов – «Значение» по умолчанию до края таблицы
/// (пиксельной шириной, которую ведёт окно – `FillLastColumn`), растянутое мышью сужается обратно и держится при смене размера окна.
/// Прежде столбец был «*»: в «Операциях» выходил коротким, растянутый до края не сужался (в настоящем окне программы).
/// </summary>
[Collection("Настройки программы")]
public sealed class FormValueWidthTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;
    private static readonly DateTime T0 = new(2026, 1, 1, 10, 0, 0);
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public FormValueWidthTests(ITestOutputHelper output) => _out = output;

    public void Dispose() => _db.Dispose();

    private void Seed()
    {
        var id = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Болт" });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, T0, new[] { new ObjectAddData(id, T0, 5, null, null) }, NoValues, NoValues);
    }

    [Fact]
    public void Список_объектов() => Check(() =>
    {
        var vm = ObjectListTestFactory.All(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub());
        vm.Activate();
        return (new CurrentObjectsView { DataContext = vm }, () => vm.IsFormMode = true);
    });

    [Fact]
    public void Операции() => Check(() =>
    {
        var vm = new CurrentOperationsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub());
        vm.Activate();
        return (new CurrentOperationsView { DataContext = vm }, () => vm.IsFormMode = true);
    });

    private void Check(Func<(FrameworkElement View, Action ToForm)> make)
    {
        Seed();
        UiThread.Run(() =>
        {
            var (view, toForm) = make();
            var window = new Window { Content = view, Width = 1200, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            try
            {
                UiThread.DoEvents();
                toForm();
                UiThread.DoEvents();
                var grid = (DataGrid)view.FindName("FormGrid");
                Assert.True(grid.IsVisible);
                var value = grid.Columns[^1];
                double Free() => grid.ActualWidth - grid.Columns[0].ActualWidth - value.ActualWidth;
                _out.WriteLine($"таблица {grid.ActualWidth:0}, «Поле» {grid.Columns[0].ActualWidth:0}, «Значение» {value.ActualWidth:0}");
                Assert.Equal(DataGridLengthUnitType.Pixel, value.Width.UnitType);
                Assert.InRange(Free(), 0, 24);

                window.Width = 1500;
                UiThread.DoEvents();
                Assert.InRange(Free(), 0, 24);

                // Пользователь сузил «Значение» – ширина его, смена размера окна её не трогает.
                var header = UiThread.Find<DataGridColumnHeader>(grid).First(h => ReferenceEquals(h.Column, value));
                var gripper = UiThread.Find<Thumb>(header).First(t => t.Name == "PART_RightHeaderGripper");
                value.Width = new DataGridLength(200);
                gripper.RaiseEvent(new DragCompletedEventArgs(0, 0, false));
                window.Width = 1300;
                UiThread.DoEvents();
                Assert.Equal(200d, value.ActualWidth, 1);
            }
            finally
            {
                window.Close();
            }
        });
    }
}
