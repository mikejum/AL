using System.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 194 (в ветке choose – 191; номер занят; решение пользователя, 09.10.2026): «1. Выбрать шаблон» снят, «Добавить (Пл.+)» – действие окна
/// «1. Выбрать объект». Образец – объект списка; в окно добавления переносится ТОЛЬКО ЕГО НАЗВАНИЕ, число не берётся.
/// Ничего не выбрано – одна пустая вкладка. «Выбрать документ» – последним пунктом раздела.
/// </summary>
[Collection("Настройки программы")]
public sealed class AddFromObjectTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public object? Shown { get; private set; }
        public bool? ShowModal(object content, bool blocksMenu = true) { Shown = content; return false; }
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    private void Seed(string name, int qty)
    {
        var n = DateTime.Now.AddMinutes(-5);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, n.Second);
        var reference = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new AL.Data.ObjectAddData(reference, m, qty, null, null) },
            Array.Empty<AL.Data.PhaseValueData>(), Array.Empty<AL.Data.PhaseValueData>());
    }

    private static List<ObjectTab> TabsOf(TabbedAddPanel panel)
        => (List<ObjectTab>)typeof(TabbedAddPanel).GetField("_records",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(panel)!;

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void Курсор_на_числе_по_образцу_и_на_названии_без_образца(bool sample, bool tableMode)
    {
        Seed("Стол", 5);
        UiThread.Run(() =>
        {
            var oldUnits = UserSettings.Current.NumberUnitMode;
            var oldMode = UserSettings.Current.GetFormMode("op:add", false);
            UserSettings.Current.NumberUnitMode = true;
            try
            {
                var dialog = new Dialog(); var shell = new Shell();
                var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
                var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, dialog, shell);
                var engine = new AddOperationViewModel(catalog, _db.Repo, state, dialog, shell);
                Assert.False(engine.OpenAddPanel(sample ? new[] { "Стол" } : Array.Empty<string>()));
                var panel = Assert.IsType<TabbedAddPanel>(shell.Shown);
                ((ViewModeBox)panel.FindName("ModeToggle")).IsForm = !tableMode;
                var window = new System.Windows.Window { Content = panel, Width = 1000, Height = 700,
                    Left = -10000, Top = -10000, ShowInTaskbar = false };
                try
                {
                    window.Show(); UiThread.DoEvents();
                    var grid = (System.Windows.Controls.DataGrid)panel.FindName(tableMode ? "RecordTable" : "RecordGrid");
                    var field = tableMode ? Lang.Ru(grid.CurrentCell.Column.Header as string) : Assert.IsType<FieldEntry>(grid.CurrentCell.Item).Name;
                    Assert.Equal(sample ? "Число" : "Название", field);
                }
                finally { window.Close(); }
            }
            finally
            {
                UserSettings.Current.NumberUnitMode = oldUnits;
                UserSettings.Current.SetFormMode("op:add", oldMode);
            }
        });
    }

    [Fact]
    public void а_Переносится_только_название()
    {
        Seed("Стол", 5);
        Seed("Стул", 7);
        UiThread.Run(() =>
        {
            var dialog = new Dialog();
            var shell = new Shell();
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, dialog, shell: null!);
            var vm = new AddObjectsViewModel(new AddOperationViewModel(catalog, _db.Repo, state, dialog, shell), _db.Repo, state, dialog, shell);
            vm.Activate();
            var rows = vm.View!.Cast<DataRowView>().OrderBy(r => r["Название"].ToString()).ToList();
            Assert.Equal(2, rows.Count);

            Assert.False(vm.RunSelectionAction(rows));   // «Назад» в окне добавления
            var panel = Assert.IsType<TabbedAddPanel>(shell.Shown);
            var tabs = TabsOf(panel);
            Assert.Equal(new[] { "Стол", "Стул" }, tabs.Select(t => t.Title));
            foreach (var tab in tabs)
            {
                Assert.Equal(tab.Title, tab.Fields.Single(f => f.Name == "Название").Value);
                // Число не переносится – ни поля измерителей, ни «Число» нового интерфейса.
                Assert.All(tab.Fields.Where(f => f.IsNumeric && !f.IsReadOnly), f => Assert.True(string.IsNullOrEmpty(f.Value), f.Name));
            }

            // Два объекта одного названия – одна вкладка.
            Assert.False(vm.RunSelectionAction(new[] { rows[0], rows[0] }));
            Assert.Single(TabsOf(Assert.IsType<TabbedAddPanel>(shell.Shown)));

            // Ничего не выбрано – одна пустая вкладка.
            Assert.False(vm.RunSelectionAction(Array.Empty<DataRowView>()));
            var empty = Assert.Single(TabsOf(Assert.IsType<TabbedAddPanel>(shell.Shown)));
            Assert.Equal("Новый объект", empty.Title);
            Assert.True(string.IsNullOrEmpty(empty.Fields.Single(f => f.Name == "Название").Value));
        });
    }

    [Fact]
    public void б_Меню_раздела()
    {
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var ops = (OperationsViewModel)host.Main.Nodes[0];
            Assert.Equal(new[] { "1. Объекты", "2. Операции", "3. Извещения" },
                ops.Children.Select(c => c.MenuTitle).ToArray());
            Assert.DoesNotContain(ops.Children, c => c is AddOperationViewModel);
            var entry = ops.Objects.Entries[0];
            Assert.Same(ops.Add, entry.Target);
            Assert.Equal("1. Принять", entry.ListText);
            Assert.True(entry.SeparatorAfter == false);
            // Пустая база: «Добавить» доступно и открывается (окно выбора показывает его, подсвечено окно выбора).
            Assert.False(ops.Add.IsDimmed);
            host.Main.Navigate(ops.Add);
            Assert.True(ops.Objects.IsSelected);
            Assert.Same(ops.Add, host.Main.SelectedContent);
            Assert.True(ops.Add.ShowsCtrlHint);
            Assert.True(ops.Add.SupportsOnDemand);
        });
    }
}
