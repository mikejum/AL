using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class OperationInputFeedbackTests
{
    [Theory]
    [InlineData("Собрать", false)]
    [InlineData("Собрать", true)]
    [InlineData("Передать", false)]
    [InlineData("Передать", true)]
    [InlineData("Разрезать", false)]
    [InlineData("Разрезать", true)]
    public void Превышение_целого_не_откатывается_и_сообщается_со_второй_попытки(string operation, bool saving)
    {
        using var db = new TestBase();
        using var reserve = TestBase.Reserve(false);
        var time = DateTime.Today.AddDays(-1);
        var name = db.Repo.InsertReturningId("Справочник объектов",
            new Dictionary<string, object?> { ["Название"] = "Песок" });
        db.Repo.AddObjectsWithMerge(db.Me, null, time,
            new[] { new ObjectAddData(name, time, null, 4d, null) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
        var id = db.Repo.GetObjectsInfo(db.LiveObjectIds()).Single(i => i.Name == "Песок").Id;
        UiThread.Run(() =>
        {
            var dialog = new MainHost.DialogStub();
            var shell = new MainHost.ShellStub();
            var state = new MainHost.StateStub { CurrentSubjectId = db.Me };
            FieldEntry field;
            Func<bool> commit, finish;
            Action begin;
            FieldEntry? secondInvalid = null;
            if (operation == "Собрать")
            {
                var secondName = db.Repo.InsertReturningId("Справочник объектов",
                    new Dictionary<string, object?> { ["Название"] = "Глина" });
                db.Repo.AddObjectsWithMerge(db.Me, null, time,
                    new[] { new ObjectAddData(secondName, time, null, 2d, null) },
                    Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
                var second = db.Repo.GetObjectsInfo(db.LiveObjectIds()).Single(i => i.Name == "Глина").Id;
                var vm = new MergeOperationViewModel(db.Repo, state, dialog, shell, new[] { id, second }, mix: false);
                Assert.True(vm.Load());
                field = vm.BeforeRows.Single(row => row.ObjectId == id).MassField;
                commit = vm.TryCommit; begin = vm.BeginSaveCommit; finish = vm.FinishSaveCommit;
            }
            else if (operation == "Передать")
            {
                var other = db.AddSubject("Павел", own: true);
                var vm = new ExchangeOperationViewModel(db.Repo, dialog, shell, db.Me, "Я сам", other, "Павел",
                    new[] { id }, Array.Empty<int>(), operationNumber: 11);
                Assert.True(vm.Load());
                field = vm.BeforeRows[0].MassField;
                commit = vm.TryCommit; begin = vm.BeginSaveCommit; finish = vm.FinishSaveCommit;
            }
            else
            {
                var vm = new SplitOperationViewModel(db.Repo, state, dialog, shell, id, byCount: false);
                Assert.True(vm.Load());
                vm.Parts[0].NameField.Value = "Песок часть";
                field = vm.Parts[0].MassField;
                if (saving)
                {
                    vm.Parts[1].NameField.Value = "Песок другая часть";
                    secondInvalid = vm.Parts[1].MassField;
                }
                commit = vm.TryCommit; begin = vm.BeginSaveCommit; finish = vm.FinishSaveCommit;
            }
            var flashes = 0;
            void Requested(FieldFocus.Target target) { if (target.Flash && target.Error) flashes++; }
            FieldFocus.Requested += Requested;
            try
            {
                if (saving) begin();
                field.Value = "20";
                if (secondInvalid is not null) secondInvalid.Value = "30";
                if (saving) Assert.True(finish());
                UiThread.DoEvents();
                Assert.Equal("20", field.Value);
                Assert.Empty(dialog.Messages);
                Assert.Equal(1, flashes);
                Assert.False(commit());
                UiThread.DoEvents();
                Assert.Single(dialog.Messages);
                Assert.Equal(2, flashes);
                Assert.Equal("20", field.Value);
                Assert.Equal("Итоговая величина не может быть больше исходной.", dialog.Messages[0]);
                Assert.Equal(4d, db.Repo.GetObjectsInfo(new[] { id }).Single().Mass);
            }
            finally { FieldFocus.Requested -= Requested; FieldFocus.Done(); }
        });
    }
}
