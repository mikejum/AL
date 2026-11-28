using System.Data;
using AL.Data;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 440 (решение пользователя, 22.10.2026): в отчёте «Трассировки» измеритель, который у найденного объекта не подсчитать (у штучной
/// доски без массы – «М»), – «?», а не пусто; пусто – только когда искомых объектов нет. То же в «Детализации» и её «Итого», в «Сети» (тест 441).
/// </summary>
[Collection("Настройки программы")]
public sealed class TraceUnknownValueTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public TraceUnknownValueTests(ITestOutputHelper output) => _out = output;

    public void Dispose() => _db.Dispose();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Неизвестные_части_целого_не_делают_его_долю_неизвестной(bool singleUnit)
    {
        var t = new DateTime(2026, 5, 1, 10, 0, 0);
        var catalog = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Шкаф" });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, t,
            new[] { new ObjectAddData(catalog, t, 2, null, null, Traits: new ObjectTraitValues(1, 2, 2)) }, NoValues, NoValues);
        var id = Assert.Single(_db.Repo.GetObjectsInfo(_db.LiveObjectIds()), o => o.Name.Trim() == "Шкаф").Id;
        var result = _db.Repo.Trace(new TraceRequest(id, singleUnit, new Dictionary<TraceRuleKey, TraceWay>(), 50,
            Array.Empty<AL.Data.TraceCondition>(), true, true, false,
            StopConditions: Array.Empty<AL.Data.TraceCondition>(), RootWay: TraceWay.Node, StopAfterTake: true));

        var whole = Assert.IsType<TraceNode>(result.Root);
        Assert.Equal(singleUnit ? 0.5d : 1d, whole.Share);
        Assert.Equal(singleUnit ? 1m : 2m, TraceReportBuilder.InShare(whole)!.Value[Measures.Qty]);
        Assert.True(_db.Repo.GetComposition(id, 50, false)!.PartsUnknown);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void Сломанная_структура_показывает_вопросы_с_самого_узла_при_долях(bool shares, bool mixed)
    {
        var t = new DateTime(2026, 5, 1, 10, 0, 0);
        int Live(string name) => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(o => o.Name.Trim() == name).Id;
        foreach (var (name, mass) in new[] { ("Доска", 4d), ("Ножка", 6d) })
        {
            var catalog = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
            _db.Repo.AddObjectsWithMerge(_db.Me, null, t, new[] { new ObjectAddData(catalog, t, 1, mass, null) }, NoValues, NoValues);
        }
        t = t.AddMinutes(1);
        _db.Repo.MergeObjectParts(new[] { new MergePartInput(Live("Доска"), true, null, null, null),
            new MergePartInput(Live("Ножка"), true, null, null, null) }, t, t, "Стол", new Dictionary<string, object?>(),
            null, NoValues, NoValues, NoValues, mix: false, newQty: 1, newMass: null);
        t = t.AddMinutes(1);
        _db.Repo.SplitObjectElementary(Live("Стол"), new[] { new SplitPartInput("Кусок А", 1, 4d, null),
            new SplitPartInput("Кусок Б", 1, 6d, null) }, t, t, null, NoValues, NoValues, NoValues, byCount: false);
        var piece = Live("Кусок А");
        if (mixed)
        {
            t = t.AddMinutes(1);
            var catalog = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Опора" });
            _db.Repo.AddObjectsWithMerge(_db.Me, null, t, new[] { new ObjectAddData(catalog, t, 1, 2d, null) }, NoValues, NoValues);
            t = t.AddMinutes(1);
            _db.Repo.MergeObjectParts(new[] { new MergePartInput(piece, true, null, null, null),
                new MergePartInput(Live("Опора"), true, null, null, null) }, t, t, "Новая сборка", new Dictionary<string, object?>(),
                null, NoValues, NoValues, NoValues, mix: false, newQty: 1, newMass: null);
            piece = Live("Новая сборка");
        }
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, piece, "Кусок А")
            {
                HeapMode = 0, ShareMode = shares ? 0 : 1, StopAfterTake = false,
                UseQuantity = true, UseMass = true, UseVolume = true, UseFactors = false,
                UseConsumed = true, UseSpent = true, UseLabor = true, UseNameCount = true, UseCost = true, HideZeros = true
            };
            vm.Levels.Add(mixed ? new TraceField("Имя", false) { Section = "Субъекты" }
                : new TraceField("Название", false) { Section = "Объекты" });
            vm.DetailFields.Add(new TraceField("Название", false) { Section = "Объекты" });
            vm.ShowCommand.Execute(null);
            var rows = vm.ResultView!.Cast<DataRowView>().ToList();
            if (mixed)
            {
                Assert.All(rows, r => Assert.Equal("2?", r["К"]));
                vm.ResultSelected = rows.First(r => r[0].ToString()!.Trim() != "Итого");
                vm.ShowDetailCommand.Execute(null);
                var mixedDetail = Assert.IsType<TraceDetailViewModel>(shell.Contents.Last());
                var detailRows = mixedDetail.Rows.Cast<DataRowView>().ToList();
                Assert.Equal("2?", detailRows.Single(r => r["__total"] is 1)["К"]);
                Assert.Contains(detailRows, r => Equals(r["К"], "?"));
                Assert.Equal(2, detailRows.Count(r => Equals(r["К"], "1")));
                return;
            }
            Assert.Contains(rows, r => r[0].ToString()!.Trim() == "Доска");
            var rootRow = rows.Single(r => r[0].ToString()!.Trim() == "Кусок А");
            if (shares)
                Assert.All(rows, r =>
                {
                    foreach (var column in new[] { "К", "М", "О", "Пв", "Ов", "Труд", "Сумма" })
                        Assert.Equal("?", r[column]);
                });
            else Assert.Equal("1", rootRow["К"]);

            vm.ResultSelected = rootRow;
            vm.ShowDetailCommand.Execute(null);
            var detail = Assert.IsType<TraceDetailViewModel>(shell.Contents.Last());
            Assert.All(detail.Rows.Cast<DataRowView>(), r => Assert.Equal(shares ? "?" : "1", r["К"]));
            shell.CloseModal(false);
            vm.OpenNet();
            var net = Assert.IsType<TraceHistoryViewModel>(shell.Contents.Last());
            Assert.Contains(net.ActiveSide.NetRows, n => n.Name.Trim() == "Доска");
            if (shares)
            {
                Assert.Contains(Measures.Volume, net.ReportMeasures!);
                Assert.All(net.ActiveSide.NetRows, n =>
                {
                    Assert.Equal("?", n.QuantityText);
                    Assert.Equal("?", n.MassText);
                    Assert.Equal("?", n.VolumeText);
                    Assert.Equal("?", n.WorkText);
                    Assert.Equal("?", n.ConsumedText);
                    Assert.Equal("?", n.SpentText);
                });
            }
            else Assert.Equal("1", net.ActiveSide.NetRows.Single(n => n.Name.Trim() == "Кусок А").QuantityText);
        });
    }

    [Fact]
    public void Нет_числа_вопрос()
    {
        var t = new DateTime(2026, 5, 1, 10, 0, 0);
        var name = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Доска" });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, t, new[] { new ObjectAddData(name, t, 3, null, null) }, NoValues, NoValues);
        var board = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single().Id;
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, board, "Доска");
            vm.HeapMode = 0;   // куча целиком
            vm.UseQuantity = true;
            vm.UseMass = true;
            vm.UseFactors = true;
            vm.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
            vm.DetailFields.Add(new TraceField("Название", false) { Section = "Объекты" });
            vm.ShowCommand.Execute(null);
            var rows = vm.ResultView!.Cast<DataRowView>().Select(r => $"{r[0].ToString()!.Trim()}|{r["К"]}|{r["М"]}").ToList();
            _out.WriteLine(string.Join("; ", rows));
            Assert.Contains("Доска|3|?", rows);
            Assert.Contains("Итого|3|?", rows);

            vm.ResultSelected = vm.ResultView!.Cast<DataRowView>().First(r => r[0].ToString()!.Trim() == "Доска");
            vm.ShowDetailCommand.Execute(null);
            var detail = Assert.IsType<TraceDetailViewModel>(shell.Contents.Last());
            var lines = detail.Rows.Cast<DataRowView>().Select(r => $"{r["К"]}|{r["М"]}").ToList();
            _out.WriteLine(string.Join("; ", lines));
            Assert.Equal(new[] { "3|?", "3|?" }, lines);   // объект и «Итого»
            shell.CloseModal(false);

            // ТЕСТ 441 (решение пользователя, 22.10.2026): в «Сети» – так же «?».
            vm.ResultMode = 3;
            var net = Assert.IsType<TraceHistoryViewModel>(shell.Contents.Last());
            var node = net.ActiveSide.NetRows.Single(n => n.Name!.Trim() == "Доска");
            Assert.Equal("3", node.QuantityText);
            Assert.Equal("?", node.MassText);
        });
    }
}
