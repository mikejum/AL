using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 79 (решение пользователя, 23.09.2026). Панель «Словарь» у столбца справочника показывает
/// и значения СЛОВАРЯ ПОЛЯ, а не только проставленные записям: «+» в панели пишет новое значение
/// именно в словарь поля, а «Валюта» получает основную валюту при запуске и после очистки – прежде
/// ни то, ни другое в списке не появлялось.
/// </summary>
public sealed class DictionaryPanelFieldValuesTests : IDisposable
{
    private readonly TestBase _db;

    public DictionaryPanelFieldValuesTests() => _db = new TestBase();

    public void Dispose() => _db.Dispose();

    private sealed class Dialog : IDialogService
    {
        public void ShowMessage(string message, string title = "AL") { }
        public void ShowError(string message, string title = "Ошибка") { }
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
                public Action<object>? OnShow { get; init; }
        public bool? ShowModal(object content, bool blocksMenu = true)
        {
            OnShow?.Invoke(content);
            return true;
        }
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    private static ObjectHistoryNode Find(ObjectHistoryNode root, string name)
    {
        if (root.Name == name)
        {
            return root;
        }

        foreach (var child in root.Children)
        {
            if (Find(child, name) is { } found && found.Name == name)
            {
                return found;
            }
        }

        return root;
    }

    [Fact]
    public void Словарь_Валюты_показывает_значения_словаря_поля_и_записей()
    {
        // Словарь поля: основная валюта (как при запуске и после очистки).
        _db.Repo.AddCurrencyToDictionary("Рубли");

        // Записи: денежный объект в долларах – «Валюта» в самом справочнике объектов (05.10.2026).
        _db.Repo.InsertReturningId("Справочник объектов",
            new Dictionary<string, object?> { ["Название"] = "Наличность", ["Валюта"] = "Доллары" });

        List<string> values = new();
        UiThread.Run(() =>
        {
            var vm = new ReferenceNavViewModel(_db.Repo, new Dialog(), new Shell(),
                "Справочник объектов", "Справочник объектов", () => null!)
            {
                OpensAsPage = true
            };
            vm.Load();

            var currency = Find(vm.Roots[0], "Валюта");
            Assert.Equal("Валюта", currency.Name);
            vm.Selected = currency;
            values = vm.NodeValues.ToList();
        });

        Assert.Contains("Рубли", values);
        Assert.Contains("Доллары", values);
        Assert.Equal(values.Count, values.Distinct().Count());
    }
    [Fact]
    public void Название_позволяет_добавить_значение_через_словарь()
    {
        const string value = "Новое название из словаря";
        UiThread.Run(() =>
        {
            var opened = false;
            var shell = new Shell { OnShow = content =>
            {
                opened = true;
                var panel = Assert.IsType<AL.Views.TabbedAddPanel>(content);
                Assert.Single(panel.Records).Fields.Single(f => f.Name == "Значение").Value = value;
                typeof(AL.Views.TabbedAddPanel).GetMethod("OnOk",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(panel, new object[] { panel, new System.Windows.RoutedEventArgs() });
            } };
            var vm = new ReferenceNavViewModel(_db.Repo, new Dialog(), shell,
                "Справочник объектов", "Справочник объектов", () => null!) { OpensAsPage = true };
            vm.Load();
            vm.Selected = Find(vm.Roots[0], "Название");
            Assert.Equal("Название", vm.Selected.Name);
            vm.SetActivePanel(ReferenceNavViewModel.NavPanel.Dictionary);
            Assert.True(vm.CanAddHere);
            Assert.True(vm.AddHereCommand.CanExecute(null));
            vm.AddHereCommand.Execute(null);
            Assert.True(opened);
            Assert.Contains(value, vm.NodeValues);
        });
        Assert.Contains(value, _db.Repo.GetFieldDictionaryValues("Название"));
    }}
