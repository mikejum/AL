using System.Data;
using AL.Data;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 221 (просьбы пользователя, 11.10.2026):
/// а) «Очистить базу» удаляет и «Единицы измерения» (свои единицы, валюты, пользовательские поля), умолчания – заново;
/// б) кнопка окна выбора и правое меню отслеживают правила набора: план с фактом («В одной операции нельзя объединять
///    плановые (уже созданные) и фактические объекты.»), отрицательный не в одиночку («Изменить»);
/// в) Alt+↓/↑ – соседний пункт списка кнопки окна выбора (притушенные пропускаются, по кругу);
/// г) «Тв» зовётся «Труд».
/// </summary>
[Collection("Настройки программы")]
public sealed class UserRequests1011Tests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;

    public UserRequests1011Tests(ITestOutputHelper output) => _out = output;

    public void Dispose() => _db.Dispose();

    [Fact]
    public void а_Очистка_базы_удаляет_единицы_измерения()
    {
        var before = _db.Repo.GetMeasureUnits().Count;
        _db.Repo.AddMeasureUnit(Measures.Mass, string.Empty, "пуд", 16.38);
        _db.Repo.AddMeasureUnit(Measures.Sum, "Тугрики", "Тугрики", 1);
        Assert.Contains(_db.Repo.GetMeasureUnits(), u => u.Name == "пуд");

        _db.Repo.ClearAllData();

        var after = _db.Repo.GetMeasureUnits();
        _out.WriteLine($"до: {before}, после очистки: {after.Count}");
        Assert.DoesNotContain(after, u => u.Name == "пуд");
        Assert.DoesNotContain(after, u => u.Currency == "Тугрики");
        // Умолчания заведены заново: у каждого измерителя основная единица используется по умолчанию.
        Assert.All(Measures.WithTime.Where(m => !m.IsMoney), m =>
            Assert.Contains(after, u => u.Measure == m && u.IsBase));
    }

    /// <summary>Строки с признаками плана и знаком – правило набора смотрит только на них.</summary>
    private static List<DataRowView> Rows(params (bool Planned, int Qty)[] items)
    {
        var t = new DataTable();
        t.Columns.Add("ID", typeof(int));
        t.Columns.Add("Плановый", typeof(bool));
        t.Columns.Add(Measures.Qty.Column, typeof(int));
        var id = 1;
        foreach (var (planned, qty) in items)
        {
            t.Rows.Add(id++, planned, qty);
        }

        return t.DefaultView.Cast<DataRowView>().ToList();
    }

    [Fact]
    public void б_Правила_набора_у_кнопки_и_меню()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var actions = ((OperationsViewModel)host.Main.Nodes[0]).AllActions.OfType<CurrentObjectsViewModel>().ToList();
            var mixed = Rows((true, 1), (false, 1));
            var factual = Rows((false, 1), (false, 2));
            var negPair = Rows((true, -1), (true, 1));
            var negOne = Rows((true, -1));

            foreach (var vm in actions.Where(a => a is MergeObjectsViewModel or ModifyObjectsViewModel or DeleteObjectsViewModel
                                                      or TransferObjectsViewModel or LendObjectsViewModel))
            {
                Assert.False(vm.AcceptsRowSet(mixed), vm.Title);
                Assert.True(vm.AcceptsRowSet(factual), vm.Title);
            }

            var modify = actions.OfType<ModifyObjectsViewModel>().Single();
            Assert.False(modify.AcceptsRowSet(negPair));
            Assert.True(modify.AcceptsRowSet(negOne));

            // Действия без правила – набор не мешает (правило строки решают свои проверки).
            var split = actions.First(a => a.GetType() == typeof(SplitObjectsViewModel));
            Assert.True(split.AcceptsRowSet(mixed));
        });
    }

    [Fact]
    public void в_Alt_вниз_вверх_соседний_пункт()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = ((OperationsViewModel)host.Main.Nodes[0]).Objects;
            Assert.True(chooser.SelectNumber(2));
            var at = chooser.ActiveEntry.Number;
            Assert.True(chooser.SelectStep(1));
            Assert.True(chooser.ActiveEntry.Number > at);
            Assert.False(chooser.ActiveEntry.Target.IsDimmed);
            Assert.True(chooser.SelectStep(-1));
            Assert.Equal(at, chooser.ActiveEntry.Number);

            // По кругу: с первого назад – последний доступный.
            Assert.True(chooser.SelectNumber(1));
            Assert.True(chooser.SelectStep(-1));
            var last = chooser.Entries.Last(e => !e.Target.IsDimmed);
            Assert.Equal(last.Number, chooser.ActiveEntry.Number);
        });
    }

    [Fact]
    public void г_Тв_зовётся_Труд()
    {
        Assert.Equal("Труд", WorkTimeRule.Short);
        Assert.Equal("Труд", AL.Views.TraitTooltipConverter.ShortOf(WorkTimeRule.Column));
    }
}
