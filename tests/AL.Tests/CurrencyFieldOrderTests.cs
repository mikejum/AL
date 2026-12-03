using System.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// «Валюта» остаётся в главной ветви после места хранения. С 02.12.2026 служебная
/// «Цена» находится под «Названием», перед пользовательскими свойствами.
/// Порядок столбцов таблицы справочника при этом не меняется.
/// </summary>
public sealed class CurrencyFieldOrderTests : IDisposable
{
    private const string Objects = "Справочник объектов";
    private const string NewProperty = "Страна выпуска";

    private readonly TestBase _db;
    private readonly string _namesTable;

    public CurrencyFieldOrderTests()
    {
        _db = new TestBase();

        // Новое свойство в ветке «Название» — тем же путём, что сохранение структуры (Materialize):
        // допсправочник «Названия», столбец в нём и порядок пользовательских полей в реестре.
        var link = _db.Repo.FindExtraReference(Objects, "Название") ?? _db.Repo.CreateExtraReference(Objects, "Название");
        _namesTable = link.TableName;
        _db.Repo.AddTextColumn(new ReferenceTableOptions { TableName = _namesTable, IdColumn = "ID", UniqueColumn = NewProperty }, NewProperty);
        _db.Repo.SetFieldPositions(_namesTable, new[] { NewProperty });
    }

    public void Dispose() => _db.Dispose();

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);
        public bool Confirm(string message, string title = "Подтверждение") => false;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) => true;
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    private readonly Dialog _dialog = new();

    private ReferenceNavViewModel Tree()
    {
        var tree = new ReferenceNavViewModel(_db.Repo, _dialog, new Shell(), Objects, Objects, () => null!);
        tree.Load();
        return tree;
    }

    private static ObjectHistoryNode NameNode(ReferenceNavViewModel tree)
        => tree.Roots.Single().Children.First(c => c.Name == "Название");

    private static IReadOnlyList<string> RootNames(ReferenceNavViewModel tree)
        => tree.Roots.Single().Children.Select(c => c.Name).ToList();

    [Fact]
    public void В_дереве_Валюта_в_главной_ветви_а_Цена_под_Названием()
    {
        // С 02.12.2026 цена под названием; валюта остаётся в корне после места хранения.
        var tree = Tree();
        var names = RootNames(tree).ToList();
        Assert.Equal("Название", names[0]);
        Assert.Equal("Место хранения", names[1]);
        Assert.Equal("Валюта", names[2]);
        Assert.DoesNotContain(PriceCatalog.Price, names);
        Assert.Equal(PriceCatalog.Price, NameNode(tree).Children[0].Name);
    }

    [Fact]
    public void Под_Названием_Валюты_нет()
    {
        var names = NameNode(Tree()).Children.Select(c => c.Name).ToList();
        Assert.Equal(new[] { PriceCatalog.Price, NewProperty }, names);
        Assert.DoesNotContain("Валюта", names);
    }

    [Fact]
    public void Валюта_заперта_и_не_двигается()
    {
        var tree = Tree();
        var before = RootNames(tree).ToList().IndexOf("Валюта");
        tree.Selected = tree.Roots.Single().Children.First(c => c.Name == "Валюта");
        tree.MoveDownCommand.Execute(null);

        Assert.Equal(before, RootNames(tree).ToList().IndexOf("Валюта"));
        Assert.Contains(_dialog.Messages, m => m.Contains("Валют"));
    }

    [Fact]
    public void В_таблице_справочника_Валюта_сразу_за_Названием_перед_Ценой()
    {
        var table = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, _dialog, new Shell());
        table.Load();

        var columns = table.View!.Table!.Columns.Cast<DataColumn>().Select(c => c.ColumnName)
            .Where(n => n is not "ID" && !n.StartsWith("__")).ToList();
        Assert.Equal(new[] { "Название", "Валюта", PriceCatalog.Price }, columns.Take(3));
    }
}
