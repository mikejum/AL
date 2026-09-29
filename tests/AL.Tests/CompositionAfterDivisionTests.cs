using System;
using System.Collections.Generic;
using System.Linq;
using AL.Data;
using AL.Services;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// «СОСТАВНЫЕ ЧАСТИ» НЕ СПУСКАЮТСЯ СКВОЗЬ ДЕЛЕНИЕ КУЧИ (ошибка, найденная пользователем 14.09.2026).
/// Сценарий: «Стол» 2 шт. → «Разделить по количеству» (один стол отделён) → оставшийся «Стол» 1 шт.
/// собран со «Стулом» в «Мебельный гарнитур». В «Составных частях» гарнитура стол показывался
/// составленным из «Стола» 2 шт. — будто один стол был когда-то двумя: партии («Фифо») помнят,
/// из какой кучи отделены штуки, и спуск по ним давал лишний уровень. Деление кучи — те же штуки,
/// а не их части: уровня оно не образует. Попытка вынуть нижний «Стол» кончалась «Не удалось
/// определить состав части (нет операции соединения)».
/// </summary>
[Collection("Настройки программы")]
public sealed class CompositionAfterDivisionTests : IDisposable
{
    /// <summary>Те же обрывы, что у окна «Составные части» (ComplectViewModel.StopOperations).</summary>
    private static readonly int[] StopOperations = { 3, 4, 6, 7, 8 };

    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;
    private readonly bool _wasSingleUnit;

    public CompositionAfterDivisionTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        _wasSingleUnit = UserSettings.Current.CompositionForSingleUnit;
    }

    public void Dispose()
    {
        UserSettings.Current.CompositionForSingleUnit = _wasSingleUnit;
        _db.Dispose();
    }

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Obj(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    private void Add(string name, int qty)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
    }

    /// <summary>Сценарий пользователя: гарнитур из стола (отделённого делением кучи) и стула.</summary>
    private int Suite()
    {
        Add("Стол", 2);
        var moment = Moment();
        _db.Repo.SplitObjectElementary(Obj("Стол"),
            new[] { new SplitPartInput("Стол", 1, null, null), new SplitPartInput("Столик", 1, null, null) },
            moment, moment, null, NoValues, NoValues, NoValues, byCount: true);

        Add("Стул", 1);
        moment = Moment();
        _db.Repo.MergeObjectParts(
            new[] { new MergePartInput(Obj("Стол"), true, null, null, null), new MergePartInput(Obj("Стул"), true, null, null, null) },
            moment, moment, "Мебельный гарнитур", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 1, newMass: null);
        return Obj("Мебельный гарнитур");
    }

    private void Dump(ObjectHistoryItem item, int level = 0)
    {
        _out.WriteLine($"{new string(' ', level * 2)}{item.Name} ({item.Quantity}) — операция {item.OperationNumber}");
        foreach (var c in item.Children)
        {
            Dump(c, level + 1);
        }
    }

    [Theory]
    [InlineData(false)]   // вложенность по куче целиком
    [InlineData(true)]    // по одной штуке
    public void Части_гарнитура_стол_и_стул_без_лишнего_уровня(bool singleUnit)
    {
        UserSettings.Current.CompositionForSingleUnit = singleUnit;
        var suite = Suite();

        var tree = _db.Repo.GetObjectHistory(suite, forward: false, maxDepth: 12, stopAt: StopOperations);
        Assert.NotNull(tree);
        Dump(tree!);

        Assert.Equal(new[] { "Стол", "Стул" }, tree!.Children.Select(c => c.Name).OrderBy(n => n));
        var table = tree.Children.Single(c => c.Name == "Стол");
        Assert.Equal(1, table.Quantity);
        Assert.Empty(table.Children);   // стол — элементарный: частей у него нет
    }

    /// <summary>
    /// ДЕЛЕНИЕ КУЧИ СОСТАВНЫХ (просьба пользователя, 18.09.2026). «Стол» 2 шт. собран из 8 ножек и
    /// 2 столешниц; «Разделить по количеству» отделяет один стол («Столик»). В каждом столе –
    /// 4 ножки и 1 столешница, а не части всей кучи.
    /// </summary>
    [Theory]
    [InlineData(false)]   // вложенность по куче целиком
    [InlineData(true)]    // по одной штуке
    public void Деление_кучи_составных_части_в_доле(bool singleUnit)
    {
        UserSettings.Current.CompositionForSingleUnit = singleUnit;

        Add("Ножка", 8);
        Add("Столешница", 2);
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[] { new MergePartInput(Obj("Ножка"), true, null, null, null), new MergePartInput(Obj("Столешница"), true, null, null, null) },
            moment, moment, "Стол", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 2, newMass: null);

        moment = Moment();
        _db.Repo.SplitObjectElementary(Obj("Стол"),
            new[] { new SplitPartInput("Стол", 1, null, null), new SplitPartInput("Столик", 1, null, null) },
            moment, moment, null, NoValues, NoValues, NoValues, byCount: true);

        foreach (var name in new[] { "Стол", "Столик" })
        {
            var tree = _db.Repo.GetObjectHistory(Obj(name), forward: false, maxDepth: 12, stopAt: StopOperations)!;
            Dump(tree);

            var parts = tree.Children.ToDictionary(c => c.Name, c => c.Quantity);
            Assert.Equal(new[] { "Ножка", "Столешница" }, parts.Keys.OrderBy(n => n));
            Assert.Equal(4, parts["Ножка"]);
            Assert.Equal(1, parts["Столешница"]);
        }
    }

    /// <summary>
    /// РАЗБОРКА ОТДЕЛЁННОГО ОТ КУЧИ СОСТАВНОГО: из «Столика» (1 из 2 столов, 8 ножек на кучу)
    /// вынимаются ножки — их должно выйти 4, а не 8.
    /// </summary>
    [Fact]
    public void Разобрать_отделённый_стол_вынимает_его_ножки()
    {
        Add("Ножка", 8);
        Add("Столешница", 2);
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[] { new MergePartInput(Obj("Ножка"), true, null, null, null), new MergePartInput(Obj("Столешница"), true, null, null, null) },
            moment, moment, "Стол", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 2, newMass: null);
        moment = Moment();
        _db.Repo.SplitObjectElementary(Obj("Стол"),
            new[] { new SplitPartInput("Стол", 1, null, null), new SplitPartInput("Столик", 1, null, null) },
            moment, moment, null, NoValues, NoValues, NoValues, byCount: true);

        var table = Obj("Столик");
        var tree = _db.Repo.GetObjectHistory(table, forward: false, maxDepth: 12, stopAt: StopOperations)!;
        Dump(tree);
        var index = tree.Children.ToList().FindIndex(c => c.Name == "Ножка");

        moment = Moment();
        _db.Repo.DisassembleObject(table, new[] { new DisassemblePartInput(new[] { index }, "Ножка", 0m) },
            "Столик", 0m, moment, moment, null, NoValues, NoValues, NoValues);

        var legs = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == "Ножка").ToList();
        foreach (var l in legs)
        {
            _out.WriteLine($"Ножка: ID={l.Id}, К={l.Quantity}");
        }

        Assert.Equal(4, legs.Sum(l => l.Quantity ?? 0));
    }

    /// <summary>
    /// СЛУЖЕБНОЕ «РАЗДЕЛИТЬ» НЕ ОТЛИЧАЕТСЯ ОТ ПОЛЬЗОВАТЕЛЬСКОГО (решение пользователя, 18.09.2026):
    /// один стол из кучи в два взят в сборку «Гарнитур» (авто-разделение) – под ним 4 ножки и
    /// 1 столешница, и разборка гарнитура вынимает стол с его составом.
    /// </summary>
    [Fact]
    public void Служебное_деление_кучи_составных_части_в_доле()
    {
        Add("Ножка", 8);
        Add("Столешница", 2);
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[] { new MergePartInput(Obj("Ножка"), true, null, null, null), new MergePartInput(Obj("Столешница"), true, null, null, null) },
            moment, moment, "Стол", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 2, newMass: null);

        Add("Стул", 1);
        moment = Moment();
        _db.Repo.MergeObjectParts(
            new[] { new MergePartInput(Obj("Стол"), false, 1, null, null), new MergePartInput(Obj("Стул"), true, null, null, null) },
            moment, moment, "Гарнитур", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 1, newMass: null);

        var tree = _db.Repo.GetObjectHistory(Obj("Гарнитур"), forward: false, maxDepth: 12, stopAt: StopOperations)!;
        Dump(tree);
        var table = tree.Children.Single(c => c.Name == "Стол");
        Assert.Equal(1, table.Quantity);
        var parts = table.Children.ToDictionary(c => c.Name, c => c.Quantity);
        Assert.Equal(4, parts["Ножка"]);
        Assert.Equal(1, parts["Столешница"]);

        // Разборка: вынимаем из стола в гарнитуре его ножки – 4, а не 8.
        var path = new[] { tree.Children.ToList().IndexOf(table), table.Children.ToList().FindIndex(c => c.Name == "Ножка") };
        moment = Moment();
        _db.Repo.DisassembleObject(Obj("Гарнитур"), new[] { new DisassemblePartInput(path, "Ножка", 0m) },
            "Гарнитур", 0m, moment, moment, null, NoValues, NoValues, NoValues);

        var legs = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == "Ножка").ToList();
        Assert.Equal(4, legs.Sum(l => l.Quantity ?? 0));
    }

    [Fact]
    public void Разобрать_гарнитур_вынимает_стол()
    {
        var suite = Suite();
        var tree = _db.Repo.GetObjectHistory(suite, forward: false, maxDepth: 12, stopAt: StopOperations)!;
        var index = tree.Children.ToList().FindIndex(c => c.Name == "Стол");

        var moment = Moment();
        _db.Repo.DisassembleObject(suite, new[] { new DisassemblePartInput(new[] { index }, "Стол", 0m) },
            "Мебельный гарнитур", 0m, moment, moment, null, NoValues, NoValues, NoValues);

        Assert.Equal(1, _db.Repo.GetObjectsInfo(new[] { Obj("Стол") })[0].Quantity);
    }
}
