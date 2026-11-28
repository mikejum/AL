using System.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 250 (решение пользователя, 13.10.2026): ОБЪЕКТ-СУБЪЕКТ ПЕРЕМЕЩАЕТСЯ.
/// а) база: «Переместить» (действие 22) переносит человека в другое место хранения – он один, К = 1, прочее прежнее; абстрактный
///    по-прежнему не перемещается;
/// б) окно «Переместить» показывает и принимает человека (отбор «Фт» – «Кроме абстрактных»).
/// </summary>
[Collection("Настройки программы")]
public sealed class SubjectMoveTests : IDisposable
{
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private readonly TestBase _db = new();

    public SubjectMoveTests()
    {
        AppClock.UseSystemTime = true;
        _db.Repo.EnsureSelfSubjectObject();
        var n = DateTime.Now.AddMinutes(-5);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, 0);
        var reference = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Лицензия" });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m,
            new[] { new ObjectAddData(reference, m, 1, null, null, Traits: new ObjectTraitValues(ObjectTraits.AbstractFormat, 0, 0)) },
            NoValues, NoValues);
        AbstractNames.Init(_db.Repo);
    }

    public void Dispose() => _db.Dispose();

    private MergeObjectInfo Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == name);

    [Fact]
    public void Изменить_закрывает_Сч_у_субъектного_объекта_и_оставляет_момент_доступным()
        => UiThread.Run(() =>
        {
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var dialog = new MainHost.DialogStub();
            var shell = new MainHost.ShellStub();
            var subject = new ModifyOperationViewModel(_db.Repo, state, dialog, shell, new[] { Live("Я сам").Id }) { Unified = true };
            Assert.True(subject.Load(), string.Join(" | ", dialog.Messages));
            Assert.True(Assert.Single(subject.AfterRows).Traits!.Structure.IsReadOnly);
            Assert.False(Assert.Single(subject.Fields, f => f.Name == ModifyOperationViewModel.FOpTime).IsReadOnly);
        });

    [Fact]
    public void а_База_перемещает_человека_но_не_абстрактный()
    {
        var self = Live("Я сам");
        _db.Repo.MoveWholeObjects(new[] { self.Id }, "Кухня", DateTime.Now, null, NoValues, NoValues, NoValues);

        var moved = Live("Я сам");
        Assert.NotEqual(self.Id, moved.Id);
        Assert.Equal(1, moved.Amounts.Qty);
        Assert.Equal("Кухня", _db.Repo.GetObjectPlaces(new[] { moved.Id })[moved.Id]);

        var licence = Live("Лицензия");
        Assert.ThrowsAny<Exception>(() =>
            _db.Repo.MoveWholeObjects(new[] { licence.Id }, "Кухня", DateTime.Now, null, NoValues, NoValues, NoValues));
        Assert.Equal(licence.Id, Live("Лицензия").Id);
    }

    /// <summary>
    /// ТЕСТ 379 (ошибка пользователя, 19.10.2026: «Я сам» размножился): «Я сам» переместил себя с «Работой выполнена» 1 ч – объект-субъект и
    /// орудие, и предмет акта «Начислить труд»; прежде он входил в акт дважды и выходил двумя объектами. Теперь – один, Ов и Пв по 1 ч.
    /// </summary>
    [Fact]
    public void в_Тест379_Я_сам_перемещает_себя_с_работой()
    {
        var self = Live("Я сам");
        var m = DateTime.Now.AddMinutes(-1);
        _db.Repo.MoveObjects(new[] { new ModifyObjectInput(self.Id, 1, null, null, Name: "Я сам", WholeObject: true) },
            "Дача", m, m, null, NoValues, NoValues, NoValues, addedWork: 1d);

        var moved = Live("Я сам");   // Single – без двойников
        Assert.Equal(1d, moved.Labor.Spent, 4);
        Assert.Equal(1d, moved.Labor.Consumed, 4);
        Assert.Equal("Дача", _db.Repo.GetObjectPlaces(new[] { moved.Id })[moved.Id]);
    }

    [Fact]
    public void б_Окно_Переместить_принимает_человека()
    {
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var move = ((OperationsViewModel)host.Main.Nodes[0]).Objects.ExecutionActions.OfType<MoveObjectsViewModel>().Single();
            move.Activate();
            var names = move.View!.Cast<DataRowView>().Select(r => r["Название"]?.ToString()?.Trim()).ToList();
            Assert.Contains("Я сам", names);
            Assert.DoesNotContain("Лицензия", names);
            Assert.True(move.AcceptsObjectName("Я сам"));
            Assert.False(move.AcceptsObjectName("Лицензия"));
        });
    }
}
