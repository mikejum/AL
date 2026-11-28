using System.Data;
using System.Windows;
using System.Windows.Controls;
using AL.Data;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 516 (ошибка пользователя, 28.10.2026): «1. Объекты», кнопка «Посмотреть резерв» – окно переходит на «Все объекты», но вторая
/// половина резерва не выделена синим: не видно, где стоит курсор. Сценарий – как в программе: та же разметка окна выбора
/// получает модель «Все объекты» (смена действия в окне выбора), строка второй половины обязана стать выделенной.
/// </summary>
[Collection("Настройки программы")]
public sealed class ReserveJumpSelectionTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly IDisposable _reserve = TestBase.ReserveOn();

    public void Dispose()
    {
        _reserve.Dispose();
        _db.Dispose();
    }

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private static int IdOf(object? row) => row is DataRowView r ? Convert.ToInt32(r["ID"]) : 0;

    private static T? Find<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t && t.Name == name)
            {
                return t;
            }

            if (Find<T>(child, name) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    [Theory]
    [InlineData(0)]   // таблица
    [InlineData(4)]   // иконки
    public void Тест516_Посмотреть_резерв_выделяет_вторую_половину(int mode)
    {
        // Вещь и её будущее «Удалить» – необязательство, резерв на вещь.
        var now = DateTime.Now; now = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0);
        var moment = now.AddMinutes(-5);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef("Доска"), moment, 3, null, null) }, NoValues, NoValues);
        var board = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == "Доска" && !i.Planned).Max(i => i.Id);
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(board, true, null, null, null) },
            now.AddMinutes(-1), now.AddDays(30), null, NoValues, NoValues);

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var chooser = ((OperationsViewModel)main.Nodes[0]).Objects;
            var current = (CurrentObjectsViewModel)chooser.Entries[0].Target;
            main.Navigate(current);

            var view = new CurrentObjectsView { DataContext = main.SelectedContent };
            var window = new Window { Content = view, Width = 1400, Height = 800, ShowActivated = true, Topmost = true,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
            window.DataContext = main;   // переход ищет MainViewModel главного окна
            var mainWindow = Application.Current.MainWindow;
            Application.Current.MainWindow = window;
            window.Show();
            window.Activate();   // выделение синее только у таблицы с фокусом – окно теста впереди
            UiThread.DoEvents();
            current.ViewModeCode = mode;   // после показа: иначе окно ставит режим из настроек пользователя
            UiThread.DoEvents();
            try
            {
                var grid = Find<DataGrid>(view, "Grid")!;
                var thing = current.View!.Cast<DataRowView>().Single(r => Convert.ToInt32(r["ID"]) == _db.Repo
                    .GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == "Доска" && !i.Planned).Max(i => i.Id));
                current.SelectedRow = thing;
                UiThread.DoEvents();
                var key = current.SelectedReserveKey;
                Assert.NotEqual(0, key);

                current.OpenReserve();
                view.DataContext = main.Reports.Objects.Active;   // окно выбора показывает «Все объекты» той же разметкой
                for (var i = 0; i < 5; i++)
                {
                    UiThread.DoEvents();
                }

                Assert.True(main.Reports.Objects.Active is CurrentObjectsViewModel,
                    string.Join(" | ", host.Dialog.Messages) + " / " + main.SelectedContent?.GetType().Name);
                var all = (CurrentObjectsViewModel)main.Reports.Objects.Active!;
                Assert.Equal(key, IdOf(all.SelectedRow));
                // Строка выделена и с фокусом – синяя (без фокуса выделение серое).
                System.Windows.Controls.Primitives.Selector list = mode == 4 ? Find<ListBox>(view, "IconList")! : grid;
                Assert.Equal(key, IdOf(list.SelectedItem));
                Assert.True(list.IsKeyboardFocusWithin, "выделение без фокуса (серое): фокус – " + System.Windows.Input.Keyboard.FocusedElement + ", режим " + all.ViewModeCode + ", текущие " + current.ViewModeCode);
                Assert.Equal(key, IdOf((System.Windows.Input.Keyboard.FocusedElement as FrameworkElement)?.DataContext));
            }
            finally
            {
                Application.Current.MainWindow = mainWindow;
                window.Close();
            }
        });
    }
}
