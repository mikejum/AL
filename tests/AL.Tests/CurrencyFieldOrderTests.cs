using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// «ВАЛЮТА» — ВСЕГДА ПОД «НАЗВАНИЕМ» (решение пользователя, 15.09.2026). В «Справочнике объектов»
/// служебное поле «Валюта» (второй уровень, допсправочник «Названия») стоит первым под «Названием»
/// — в том числе после добавления нового свойства в эту ветку. Прежде сохранение структуры писало
/// порядок пользовательских полей в реестр, «Валюты» (служебной) там не было, и она уезжала в конец.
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
        _db.Repo.EnsureObjectCurrencyField();
        _namesTable = _db.Repo.FindExtraReference(Objects, "Название")?.TableName
                      ?? throw new InvalidOperationException("нет допсправочника «Названия»");

        // Новое свойство в ветке «Название» — тем же путём, что сохранение структуры (Materialize):
        // столбец в допсправочнике и порядок пользовательских полей в реестре.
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

    [Fact]
    public void В_дереве_структуры_Валюта_первой_под_Названием()
    {
        var names = NameNode(Tree()).Children.Select(c => c.Name).ToList();
        Assert.Equal(new[] { "Валюта", NewProperty }, names);
    }

    [Fact]
    public void Поле_не_поднимается_выше_Валюты()
    {
        var tree = Tree();
        tree.Selected = NameNode(tree).Children.First(c => c.Name == NewProperty);
        tree.MoveUpCommand.Execute(null);

        Assert.Equal(new[] { "Валюта", NewProperty }, NameNode(tree).Children.Select(c => c.Name));
        Assert.Contains(_dialog.Messages, m => m.Contains("Валют"));
    }

    [Fact]
    public void В_таблице_допсправочника_Валюта_сразу_за_Названием()
    {
        var table = ReferenceTableViewModel.ForExtra("Допсправочник: Название",
            new ReferenceTableOptions { TableName = _namesTable, IdColumn = "ID", UniqueColumn = "Название" },
            _db.Repo, _dialog, new Shell(), level: 2);
        table.Load();

        var columns = table.View!.Table!.Columns.Cast<DataColumn>().Select(c => c.ColumnName)
            .Where(n => n is not "ID" && !n.StartsWith("__")).ToList();
        Assert.Equal(new[] { "Название", "Валюта", NewProperty }, columns);
    }
}
