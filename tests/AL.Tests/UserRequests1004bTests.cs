using System.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 149 (пожелания пользователя, 04.10.2026):
/// а) правое меню строк в окне выбора ДЕЙСТВИЯ содержит и само это действие (кладёт строки в нижнюю таблицу выбора);
///    в отчётах свой пункт по-прежнему не показывается;
/// б) таблицы справочников: Insert – добавить запись, F4 – изменить, Delete – удалить; в поле ввода клавиши – полю.
/// </summary>
[Collection("Настройки программы")]
public sealed class UserRequests1004bTests : IDisposable
{
    private readonly TestBase _db = new();
    private static readonly List<string> Said = new();
    private static int _confirms;

    public void Dispose() => _db.Dispose();

    private sealed class Dialog : IDialogService
    {
        public void ShowMessage(string message, string title = "AL") => Said.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Said.Add(message);
        public bool Confirm(string message, string title = "Подтверждение") { _confirms++; return true; }
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public int Shown { get; private set; }
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) { Shown++; return false; }
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    [Fact]
    public void б_Insert_F4_Delete_в_таблице_справочника()
        => UiThread.Run(() =>
        {
            // «Болт» занят объектом – удалить нельзя.
            var boltRef = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Болт" });
            _db.Repo.AddObjectsWithMerge(_db.Me, null, new DateTime(2026, 1, 1),
                new[] { new ObjectAddData(boltRef, new DateTime(2026, 1, 1), 1, null, null) },
                Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
            _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Станок" });
            var shell = new Shell();
            var vm = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, new Dialog(), shell);
            vm.Load();
            // Таблица – мимо свойства: его смена пишет настройки пользователя.
            typeof(ReferenceTableViewModel).GetField("_isFormMode", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .SetValue(vm, false);

            var view = new ReferenceTableView { DataContext = vm };
            var window = new Window { Content = view, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var grid = (DataGrid)view.FindName("Grid");
                var row = vm.View!.Cast<DataRowView>().First(r => Equals(r["Название"], "Станок"));
                grid.SelectedItem = row;
                vm.SelectedRow = row;
                UiThread.DoEvents();

                void Press(Key key, IInputElement target)
                {
                    var source = PresentationSource.FromVisual(window)!;
                    target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
                    UiThread.DoEvents();
                }

                // В строке поиска Delete остаётся полю.
                var search = UiThread.Find<TextBox>(view).First(t => t.Style == (Style)view.FindResource("SearchBox"));
                Press(Key.Delete, search);
                Assert.NotNull(_db.Repo.FindId("Справочник объектов", "Название", "Станок"));

                // Insert ловит главное окно – и БЕЗ выделенной записи (замечание пользователя, 04.10.2026): справочник
                // находится среди показанного, добавление открывается. У самой таблицы Insert ничего не делает (не дважды).
                Press(Key.Insert, grid);
                Assert.Equal(0, shell.Shown);
                grid.SelectedItem = null;
                vm.SelectedRow = null;
                UiThread.DoEvents();
                Assert.Same(view, ReferenceTableView.FindShown(window));
                Assert.True(view.TryAddRecordByKey());
                Assert.Equal(1, shell.Shown);    // окно новой записи
                grid.SelectedItem = vm.View!.Cast<DataRowView>().First(r => Equals(r["Название"], "Станок"));
                vm.SelectedRow = (DataRowView)grid.SelectedItem;
                UiThread.DoEvents();
                Press(Key.F4, grid);
                Assert.Equal(2, shell.Shown);    // окно записи текущей строки

                // Окно записи перечитывает список – выделяем строку заново.
                var again = vm.View!.Cast<DataRowView>().First(r => Equals(r["Название"], "Станок"));
                grid.SelectedItem = again;
                UiThread.DoEvents();
                Assert.Single(grid.SelectedItems);

                // Удалить можно – сперва вопрос (решение пользователя, 04.10.2026).
                _confirms = 0;
                Press(Key.Delete, grid);
                Assert.True(Said.Count == 0, string.Join(" | ", Said));
                Assert.Null(_db.Repo.FindId("Справочник объектов", "Название", "Станок"));
                Assert.Equal(1, _confirms);

                // Нельзя (используется в базе) – только сообщение об отказе, без вопроса.
                _confirms = 0;
                grid.SelectedItem = vm.View!.Cast<DataRowView>().First(r => Equals(r["Название"], "Болт"));
                UiThread.DoEvents();
                Press(Key.Delete, grid);
                Assert.Equal(0, _confirms);
                Assert.Contains(Said, m => m.Contains("используются в базе"));
                Assert.NotNull(_db.Repo.FindId("Справочник объектов", "Название", "Болт"));
            }
            finally
            {
                window.Close();
            }
        });
}
