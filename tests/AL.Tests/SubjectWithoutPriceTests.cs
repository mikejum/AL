using AL.Data;
using AL.Services;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class SubjectWithoutPriceTests
{
    [Theory]
    [InlineData(SubjectSide.OwnTab)]
    [InlineData(SubjectSide.WorkerTab)]
    public void Добавление_субъекта_не_запрашивает_цену(int group)
    {
        using var db = new TestBase();
        var forced = UserSettings.Current.ForceCostCalculation;
        try
        {
            UserSettings.Current.ForceCostCalculation = true;
            var requests = 0;
            db.Repo.PriceRequestHandler = _ => { requests++; return null; };
            db.Repo.EnsureSelfSubjectObject();
            var baseline = db.Repo.MaxCatalogId();

            var table = db.DbOptions.Tables["Subjects"];
            var data = db.Repo.Load(table);
            var row = data.NewRow();
            row["Имя"] = "Новый субъект";
            row[SubjectSide.Column] = group;
            data.Rows.Add(row);
            db.Repo.SaveSubjectsWithObjects(table, data, AppClock.Now);

            var subject = db.AddSubject("Второй субъект", group);
            Assert.True(db.Repo.EnsureSubjectObject(subject, AppClock.Now));
            db.AddSubject("Субъект при запуске", group);
            db.Repo.EnsureSelfSubjectObject();

            Assert.Equal(0, requests);
            Assert.NotNull(db.Repo.FindId(SubjectSide.Table, "Имя", "Новый субъект"));
            var objects = db.Repo.GetObjectsInfo(db.LiveObjectIds());
            foreach (var name in new[] { "Новый субъект", "Второй субъект", "Субъект при запуске" })
                Assert.Contains(objects, o => o.Name.Trim() == name);
            Assert.Empty(db.Repo.UnpricedNamesAfter(baseline));
        }
        finally
        {
            UserSettings.Current.ForceCostCalculation = forced;
            db.Repo.PriceRequestHandler = null;
        }
    }
}
