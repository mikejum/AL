using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 258 – «НАПРАВЛЕНИЕ ОБХОДА» «ТРАССИРОВКИ» (решения пользователя, 14.10.2026): «Вниз (в прошлое)» – по умолчанию, «Вверх (в
/// будущее)» – те же связи классификатора, обращённые. Доска 2 шт. (получена от АА) и гвозди 10 шт. собраны в «Стол».
/// а) вверх от доски: потомок – «Стол» (сборка); путь – «Доска → Стол»; вниз от доски – граница «получен извне»;
/// б) доля потомка с одним предком – весь от него (1), сборки из двух названий без массы – «?»;
/// в) «Сеть» при «Вверх» – на ярлыке «Потомки», «Предки» притушен; при «Вниз» – наоборот;
/// г) направление сохраняется с отчётом, умолчание – «Вниз».
/// </summary>
[Collection("Настройки программы")]
public sealed class TraceDirectionTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;
    private static readonly DateTime T0 = new(2026, 5, 1, 10, 0, 0);
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public TraceDirectionTests(ITestOutputHelper output)
    {
        _out = output;
        AppClock.UseSystemTime = false;
        AppClock.Custom = T0.AddDays(10);
    }

    public void Dispose()
    {
        AppClock.UseSystemTime = true;
        _db.Dispose();
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name && !i.Planned).Max(i => i.Id);

    /// <summary>Возвращает ключ доски (до сборки).</summary>
    private int Seed()
    {
        var aa = _db.AddSubject("АА");
        CatalogRef("Доска");
        CatalogRef("Гвоздь");
        var t1 = T0.AddHours(1);
        _db.Repo.ReceiveObjects(_db.Me, aa, new[] { new PlannedExchangeItem("Доска", 0, 2m) },
            new ExchangeSideInput(t1, t1, null, NoValues, NoValues, NoValues));
        _db.Repo.AddObjectsWithMerge(_db.Me, null, t1,
            new[] { new ObjectAddData(CatalogRef("Гвоздь"), t1, 10, null, null) }, NoValues, NoValues);
        var board = Live("Доска");

        var t2 = T0.AddHours(2);
        _db.Repo.MergeObjectParts(
            new[] { new MergePartInput(board, WholeObject: true, null, null, null),
                    new MergePartInput(Live("Гвоздь"), WholeObject: true, null, null, null) },
            t2, t2, "Стол", new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: false, newSum: null, newQty: 1, newMass: null);
        return board;
    }

    private TraceResult Run(int root, bool upward)
        => _db.Repo.Trace(new TraceRequest(root, false, new Dictionary<TraceRuleKey, TraceWay>(), 50,
            Array.Empty<AL.Data.TraceCondition>(), true, true, false, Upward: upward));

    [Fact]
    public void Вверх_и_вниз()
    {
        var board = Seed();
        var table = Live("Стол");

        // а) Вверх от доски – стол; путь со стрелкой вперёд.
        var up = Run(board, upward: true);
        var names = up.Finds.Select(f => $"{f.Name}|{f.Share?.ToString() ?? "?"}|{f.Path}").ToList();
        _out.WriteLine("вверх: " + string.Join("; ", names));
        var found = Assert.Single(up.Finds, f => f.ObjectId == table);
        Assert.Equal("Доска → Стол", found.Path);
        // б) у стола два предка разных названий без массы – доля «?».
        Assert.Null(found.Share);

        // Вниз от доски – дальше идти некуда (получена извне); от стола – доска и гвозди.
        Assert.Empty(Run(board, upward: false).Root!.Children);
        var down = Run(table, upward: false);
        Assert.Contains(down.Finds, f => f.ObjectId == board && f.Share == 1d);

        // Вверх от гвоздей до стола и обратно вниз от стола – одни и те же рёбра (обращённые).
        var nails = down.Finds.Single(f => f.Name == "Гвоздь").ObjectId;
        Assert.Contains(Run(nails, upward: true).Finds, f => f.ObjectId == table);
    }

    [Fact]
    public void Окно_направление_сеть_и_сохранение()
    {
        var board = Seed();
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, board, "Доска");

            // г) умолчание – «Вниз»; сохраняется.
            Assert.Equal(0, vm.Direction);
            Assert.Equal(new[] { "Вниз (в прошлое)", "Вверх (в будущее)" }, vm.Directions);
            vm.Direction = 1;
            var saved = vm.BuildSaved("Вперёд");
            Assert.Equal(1, saved.Direction);
            var other = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, board, "Доска");
            other.LoadFrom(saved);
            Assert.Equal(1, other.Direction);

            // в) «Сеть» при «Вверх» – ярлык «Потомки»; оба ярлыка доступны (17.10.2026).
            vm.ApplySample("История");
            vm.Direction = 1;
            vm.ShowCommand.Execute(null);
            vm.ResultMode = 3;   // «Сеть» – в переключателе режима (19.10.2026)
            var net = Assert.IsType<TraceHistoryViewModel>(shell.Contents.Last());
            Assert.Equal(1, net.ActiveTab);
            Assert.True(net.DescendantsEnabled);
            Assert.True(net.AncestorsEnabled);
            Assert.NotEmpty(net.Descendants.Roots);

            vm.BackCommand.Execute(null);
            vm.Direction = 0;
            vm.ShowCommand.Execute(null);
            vm.ResultMode = 3;
            var back = Assert.IsType<TraceHistoryViewModel>(shell.Contents.Last());
            Assert.Equal(0, back.ActiveTab);
            Assert.True(back.AncestorsEnabled);
            Assert.True(back.DescendantsEnabled);
        });
    }
}
