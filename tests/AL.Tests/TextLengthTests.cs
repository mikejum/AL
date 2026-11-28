using AL.Data;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

public sealed class TextLengthTests
{
    [Theory]
    [InlineData("Название", 255, true)]
    [InlineData("Название", 256, false)]
    [InlineData("Цвет", 500, false)]
    [InlineData("Комментарий", 10000, true)]
    public void Shared_rule_preserves_text_and_requests_error_flash(string name, int length, bool valid)
    {
        var dialog = new MainHost.DialogStub();
        var field = new FieldEntry { Name = name, Value = new string('Я', length) };
        FieldFocus.Target? target = null;
        void Capture(FieldFocus.Target value) => target = value;
        FieldFocus.Requested += Capture;
        try
        {
            Assert.Equal(valid, TextLengthRule.Validate(dialog, new[] { field }));
            Assert.Equal(length, field.Value.Length);
            if (!valid)
            {
                Assert.Equal(TextLengthRule.Message, Assert.Single(dialog.Messages));
                Assert.True(field.Invalid);
                Assert.Same(field, target!.Field);
                Assert.True(target.Flash && target.Error);
            }
            else Assert.Empty(dialog.Messages);
        }
        finally { FieldFocus.Requested -= Capture; FieldFocus.Done(); }
    }

    [Fact]
    public void Merge_rejects_long_name_without_writing_and_allows_corrected_name_and_long_comment()
    {
        using var db = new TestBase();
        MainHost.SeedObject(db);
        var id = db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Вторая деталь" });
        var moment = new DateTime(2026, 1, 1, 10, 0, 0);
        db.Repo.AddObjectsWithMerge(db.Me, null, moment,
            new[] { new ObjectAddData(id, moment, 1, null, null) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
        var dialog = new MainHost.DialogStub();
        var vm = new MergeOperationViewModel(db.Repo, new MainHost.StateStub { CurrentSubjectId = db.Me },
            dialog, new MainHost.ShellStub(), db.LiveObjectIds());
        Assert.True(vm.Load());
        var name = vm.Fields.Single(f => f.Name == MergeOperationViewModel.FName);
        name.Value = new string('Я', 256);
        var marker = db.Repo.LastBlockId();
        Assert.False(vm.TryCommit());
        Assert.Equal(TextLengthRule.Message, Assert.Single(dialog.Messages));
        Assert.Equal(marker, db.Repo.LastBlockId());
        Assert.Equal(256, name.Value.Length);
        name.Value = new string('Я', 255);
        vm.OperationFields.Single(f => f.Name == "Комментарий").Value = new string('К', 1000);
        Assert.True(vm.TryCommit(), string.Join(" | ", dialog.Messages));
        Assert.True(db.Repo.LastBlockId() > marker);
        using var connection = new System.Data.OleDb.OleDbConnection(db.ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT [Комментарий] FROM [Операции] WHERE [Комментарий] IS NOT NULL";
        using var reader = command.ExecuteReader();
        var comments = new List<string>();
        while (reader!.Read()) comments.Add(reader.GetValue(0).ToString()!);
        Assert.Contains(new string('К', 1000), comments);
    }

    [Fact]
    public void Invalid_template_name_prevents_execution()
    {
        using var db = new TestBase();
        var dialog = new MainHost.DialogStub();
        TemplateSaving.Init(db.Repo, dialog);
        Assert.False(TemplateSaving.Begin(new string('Я', 256)).CanProceed);
        Assert.Equal(TextLengthRule.Message, Assert.Single(dialog.Messages));
        Assert.True(TemplateSaving.Begin(new string('Я', 255)).CanProceed);
    }

    [Fact]
    public void Catalog_rejects_long_name_before_insert()
    {
        using var db = new TestBase();
        var dialog = new MainHost.DialogStub();
        var vm = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(db.DbOptions), db.Repo, dialog, null!);
        vm.Load();
        var fields = vm.BuildFields(null);
        var name = fields.Single(f => f.Name == "Название");
        name.Value = new string('Я', 256);
        Assert.False(vm.SaveRecords(new[] { (IReadOnlyList<FieldEntry>)fields }));
        Assert.Contains(TextLengthRule.Message, dialog.Messages);
        Assert.Equal(256, name.Value.Length);
    }
}
