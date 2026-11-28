using AL.Data;
using AL.Services;
using Xunit;

namespace AL.Tests;

public sealed partial class TemplateReplayTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Подбор_учитывает_наличие_резерва(bool reserved)
    {
        var old = UserSettings.Current.ReserveEnabled;
        UserSettings.Current.ReserveEnabled = true;
        try
        {
            var id = Add("Кирпич", 10, 20);
            _db.Repo.DeleteObjectParts(new[] { new MergePartInput(id, false, 5, null, null) },
                Moment(15), DateTime.Now.AddDays(2), null, NoValues, NoValues);
            var held = Live("Кирпич").Single(i => !i.Planned && i.Reserved);
            var free = Live("Кирпич").Single(i => !i.Planned && !i.Reserved);
            Template("Свободный", () => _db.Repo.DeleteObjectParts(
                new[] { new MergePartInput(reserved ? held.Id : free.Id, false, 1, null, null) },
                Moment(3), Moment(3), null, NoValues, NoValues));
            var sample = _db.Repo.GetTemplateSample(_db.Repo.FindTemplate("Свободный")!.OperationId)!;
            Assert.Equal(reserved, Assert.Single(sample.Sources).Origin.Reserved);
            var chosen = Assert.Single(_db.Repo.FindTemplateSources(sample)!.Pairs).ObjectId;
            Assert.Equal(reserved, _db.Repo.GetObjectsInfo(new[] { chosen })[0].Reserved);

        }
        finally { UserSettings.Current.ReserveEnabled = old; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Подбор_учитывает_все_поля_связи_и_субъекта(bool linked)
    {
        _db.Repo.AddLinkColumn("Справочник объектов", "Хозяин");
        _db.Repo.AddLinkColumn("Справочник объектов", "Опекун");
        var person = _db.AddSubject("Иван");
        var other = _db.AddSubject("Пётр");
        var first = Add("Гвоздь", 5, 20);
        _db.Repo.InsertReturningId(SubjectLink.Table, new Dictionary<string, object?>
        {
            [SubjectLink.Property] = SubjectLink.RootKey("Хозяин"),
            [SubjectLink.Object] = first, [SubjectLink.Subject] = person
        });
        var free = Add("Гвоздь", 5, 15);
        Template("Удаление", () => _db.Repo.DeleteObjectParts(
            new[] { new MergePartInput(linked ? first : free, false, 1, null, null) },
            Moment(3), Moment(3), null, NoValues, NoValues));
        var sample = _db.Repo.GetTemplateSample(_db.Repo.FindTemplate("Удаление")!.OperationId)!;
        var match = _db.Repo.FindTemplateSources(sample)!;
        var chosen = Assert.Single(match.Pairs).ObjectId;
        var links = _db.Repo.GetSubjectLinks(new[] { chosen });
        Assert.Equal(linked, links.ContainsKey(chosen));
        if (linked) Assert.Equal(person, links[chosen]["Хозяин"]);
        // Другой субъект или другое поле не заменяют исходную связь.
        if (linked)
        {
            _db.Repo.InsertReturningId(SubjectLink.Table, new Dictionary<string, object?>
            {
                [SubjectLink.Property] = SubjectLink.RootKey("Опекун"),
                [SubjectLink.Object] = free, [SubjectLink.Subject] = other
            });
            Assert.Equal(chosen, Assert.Single(_db.Repo.FindTemplateSources(sample)!.Pairs).ObjectId);
        }
    }
}
