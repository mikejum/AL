using AL.Data;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class TraceSubjectRelationsTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Свойства_продолжения_доступны_для_условий_в_обоих_направлениях(bool upward, bool stopAfterTake)
    {
        using var db = new TestBase();
        var repo = db.Repo;
        var start = new DateTime(2026, 1, 1, 10, 0, 0);
        var subject = db.AddSubject("Иван", SubjectSide.WorkerTab);
        repo.EnsureSubjectObject(subject, start);
        var root = repo.LiveSubjectObject(subject)!.Value;
        var empty = Array.Empty<PhaseValueData>();
        ExchangeSideInput Side(DateTime at) => new(at, at, null, empty, empty, empty);
        repo.ReceiveObjects(db.Me, subject, new[] { new PlannedExchangeItem("Версия 0", Measures.Qty.Code, 1m) }, Side(start));
        int Live(string name) => repo.GetObjectsInfo(db.LiveObjectIds()).Single(o => o.Name == name).Id;
        for (var i = 1; i <= 4; i++)
            repo.ModifyObjects(new[] { new ModifyObjectInput(Live($"Версия {i - 1}"), 1, null, null, $"Версия {i}") },
                start.AddMinutes(i), start.AddMinutes(i), null, empty, empty, empty);
        repo.ExchangeObjects(db.Me, subject, new[] { new MergePartInput(Live("Версия 4"), true, null, null, null) },
            Array.Empty<MergePartInput>(), Side(start.AddMinutes(5)), Side(start.AddMinutes(5)), 11);

        var nameKey = new CharacteristicKey("Объект", "Название");
        var request = new TraceRequest(root, false, new Dictionary<TraceRuleKey, TraceWay>(), 0,
            new[] { new AL.Data.TraceCondition("Название", new[] { "Версия 2" }, nameKey) },
            false, false, false, Upward: upward, StopConditions: Array.Empty<AL.Data.TraceCondition>(),
            StopAfterTake: stopAfterTake, Moment: start.AddMinutes(6),
            RelationRoles: new[] { upward ? CharacteristicKey.SenderCategory : CharacteristicKey.ReceiverCategory });
        var result = repo.Trace(request);
        Assert.Equal("Версия 2", Assert.Single(result.Finds).Name);
        Assert.Equal(result.Visited.Count, result.Visited.Select(v => v.ObjectId).Distinct().Count());
        Assert.Empty(result.Messages);
        Assert.Empty(repo.Trace(request with
        {
            Conditions = new[] { new AL.Data.TraceCondition("Название", new[] { "Отсутствует" }, nameKey) }
        }).Finds);
    }

    [Fact]
    public void Отношения_находят_независимые_операции_и_применяют_условия_забора()
    {
        using var db = new TestBase();
        var repo = db.Repo;
        var start = new DateTime(2026, 1, 1, 10, 0, 0);
        var movement = start.AddHours(1);
        var worker = db.AddSubject("Иван", SubjectSide.WorkerTab);
        var other = db.AddSubject("Пётр", SubjectSide.WorkerTab);
        repo.EnsureSubjectObject(worker, start);
        var root = repo.LiveSubjectObject(worker)!.Value;
        var noValues = Array.Empty<PhaseValueData>();
        var noParts = Array.Empty<MergePartInput>();
        ExchangeSideInput Side(DateTime at) => new(at, at, null, noValues, noValues, noValues);

        MergePartInput Add(string name)
        {
            var catalog = repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });
            repo.AddObjectsWithMerge(db.Me, null, start, new[] { new ObjectAddData(catalog, start, 1, null, null) }, noValues, noValues);
            var id = repo.FindCurrentObjectByCatalog(db.Me, catalog, allowNegative: false)!.Value;
            return new MergePartInput(id, true, null, null, null);
        }

        void Give(string name, int recipient, DateTime at)
            => repo.ExchangeObjects(db.Me, recipient, new[] { Add(name) }, noParts, Side(at), Side(at), 11);

        Give("Стол", worker, movement);
        Give("Стул", worker, movement);
        Give("Шкаф", other, movement);
        Give("Диван", worker, movement.AddDays(1));
        repo.ReceiveObjects(db.Me, worker, new[] { new PlannedExchangeItem("Книга", Measures.Qty.Code, 1m) }, Side(movement));
        repo.ConsumeObjects(worker, new[] { Add("Хлеб") }, movement, movement, null, noValues, noValues);

        var sender = Role(CharacteristicKey.SenderCategory, 0);
        var receiver = Role(CharacteristicKey.ReceiverCategory, 1);
        var consumer = Role(CharacteristicKey.ConsumerCategory, 2);
        var conditions = new[] { sender, receiver, consumer };
        var request = new TraceRequest(root, false, new Dictionary<TraceRuleKey, TraceWay>(), 0,
            conditions, false, false, false, StopConditions: Array.Empty<AL.Data.TraceCondition>(),
            StopAfterTake: true, Moment: movement, RelationRoles: conditions.Select(c => c.Key!.Category).ToArray());

        var report = repo.Trace(request);
        Assert.Equal(new[] { "Книга", "Стол", "Стул", "Хлеб" }, Names(report));
        Assert.Equal(4, report.Root!.Children.Count);
        var withOtherOptions = repo.Trace(request with { AllDirections = true, Shares = true, HeapUnit = true });
        Assert.Equal(report.Visited, withOtherOptions.Visited);
        Assert.Empty(repo.Trace(request with { RelationRoles = null }).Finds);

        var and = repo.Trace(request with { Conditions = new[] { sender, receiver with { Group = 0 } } });
        Assert.Empty(and.Finds);
        Assert.Equal(4, and.Root!.Children.Count);

        var withoutRoles = repo.Trace(request with { RelationRoles = Array.Empty<string>() });
        Assert.Null(withoutRoles.Root);
        Assert.Contains("условия забора данных", Assert.Single(withoutRoles.Messages));
        var objectId = report.Root.Children[0].ObjectId;
        var withoutSubject = repo.Trace(request with { RootId = objectId });
        Assert.Null(withoutSubject.Root);
        Assert.Empty(withoutSubject.Visited);
        Assert.Empty(withoutSubject.Finds);
        Assert.Contains("выберите объект-субъект", Assert.Single(withoutSubject.Messages));

        UiThread.Run(() =>
        {
            var vm = new TraceSetupViewModel(repo, new MainHost.StateStub { CurrentSubjectId = db.Me },
                new MainHost.DialogStub(), new MainHost.ShellStub(), root, "Иван") { Moment = movement };
            vm.LoadTrees();
            var relations = vm.LeftTabs.OfType<ReportTreeTab>().Single(tab => tab.Header == "Отношения").Combined!;
            foreach (var caption in new[] { "Отправители (приход)", "Получатели (расход)", "Потребители (расход)" })
            {
                var branch = Assert.Single(Assert.Single(relations.TreeRoots).Children, node => node.NavCaption == caption);
                relations.Select(branch);
                Assert.Contains(CharacteristicKey.SelectedSubjectToken, relations.Active.NodeValues);
            }

            vm.AllDirections = true;
            vm.CountShare = true;
            vm.TrackedRelations = true;
            Assert.False(vm.TraversalOptionsEnabled);
            Assert.False(vm.FollowAllDirections);
            Assert.True(vm.CountWhole);
            Assert.False(vm.CountShare);
            vm.TrackedSubstance = true;
            Assert.True(vm.FollowAllDirections);
            Assert.True(vm.CountShare);
            vm.TrackedRelations = true;
            vm.Conditions.Add(new AL.ViewModels.TraceCondition(new TraceField("Имя", false)
                { Section = "Получатели (расход)" }, new[] { CharacteristicKey.SelectedSubjectToken }));
            vm.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
            vm.ShowCommand.Execute(null);
            Assert.False(vm.NothingFound);
            Assert.Contains(vm.ResultView!.Cast<System.Data.DataRowView>(), row => row[0]?.ToString()?.Trim() == "Стол");
            Assert.Contains(vm.ResultView!.Cast<System.Data.DataRowView>(), row => row[0]?.ToString()?.Trim() == "Стул");
            var saved = vm.BuildSaved("Передано Ивану");
            var reopened = new TraceSetupViewModel(repo, new MainHost.StateStub { CurrentSubjectId = db.Me },
                new MainHost.DialogStub(), new MainHost.ShellStub(), root, "Иван", saved) { Moment = movement };
            Assert.True(reopened.TrackedRelations);
            Assert.Contains(CharacteristicKey.SelectedSubjectToken, Assert.Single(reopened.Conditions).Values);

            var dialog = new MainHost.DialogStub();
            var shell = new MainHost.ShellStub();
            var rejected = new TraceSetupViewModel(repo, new MainHost.StateStub { CurrentSubjectId = db.Me },
                dialog, shell, objectId, "Объект", saved) { Moment = movement };
            Assert.True(rejected.RunSaved());
            Assert.Equal("Для обхода по отношениям выберите объект-субъект.", Assert.Single(dialog.Messages));
            Assert.Empty(shell.Contents);
        });
    }

    private static AL.Data.TraceCondition Role(string role, int group)
        => new("Имя", new[] { CharacteristicKey.SelectedSubjectToken }, new CharacteristicKey(role, "Имя")) { Group = group };

    private static string[] Names(TraceResult result)
        => result.Finds.Select(node => node.Name).Order(StringComparer.Ordinal).ToArray();
}
