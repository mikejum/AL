using System.Globalization;
using AL.Data;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class OperationTimeInputTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Будущий_момент_отклоняется_при_вводе_и_выборе_даты(bool split)
    {
        using var db = new TestBase();
        var arrival = new DateTime(2026, 1, 1, 10, 0, 0);
        foreach (var name in new[] { "Первый", "Второй" })
        {
            var reference = db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });
            db.Repo.AddObjectsWithMerge(db.Me, null, arrival,
                new[] { new ObjectAddData(reference, arrival, 6, null, null) },
                Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
        }
        var ids = db.Repo.GetObjectsInfo(db.LiveObjectIds()).Where(i => i.Name is "Первый" or "Второй")
            .Select(i => i.Id).ToArray();
        var state = new MainHost.StateStub { CurrentSubjectId = db.Me };
        var dialog = new MainHost.DialogStub();
        var shell = new MainHost.ShellStub();
        IEnumerable<FieldEntry> fields;
        if (split)
        {
            var vm = new SplitOperationViewModel(db.Repo, state, dialog, shell, ids[0], byCount: true);
            Assert.True(vm.Load());
            fields = vm.Fields;
        }
        else
        {
            var vm = new MergeOperationViewModel(db.Repo, state, dialog, shell, ids, mix: false);
            Assert.True(vm.Load());
            fields = vm.OperationFields;
        }
        const string format = "dd-MM-yyyy HH:mm";
        var registration = fields.Single(f => f.Name == "Момент регистрации").DateValue!.Value;
        var field = fields.Single(f => f.Name == "Момент операции");
        var future = registration.AddMinutes(1).ToString(format, CultureInfo.CurrentCulture);
        field.Value = future;
        Assert.Equal(future, field.Value);
        Assert.Empty(dialog.Messages);

        field.DateValue = registration.AddDays(1);
        Assert.Equal(registration.AddDays(1).Date.ToString(format, CultureInfo.CurrentCulture), field.Value);
        Assert.Single(dialog.Messages);

        var past = registration.AddHours(-1).ToString(format, CultureInfo.CurrentCulture);
        field.Value = past;
        Assert.Equal(past, field.Value);
        Assert.False(field.Invalid);
        field.Value = "11-"; // Незавершённый ввод не открывает сообщение.
        Assert.Single(dialog.Messages);
        field.Value = registration.AddDays(1).ToString(format, CultureInfo.CurrentCulture);
        Assert.Equal(registration.AddDays(1).ToString(format, CultureInfo.CurrentCulture), field.Value);
        Assert.Single(dialog.Messages); // После корректной даты — снова первая ошибка.
    }
}
