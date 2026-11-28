using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 200 (ошибка пользователя, 09.10.2026), часть «в»: свой и работник, заведённые до объектов-субъектов, получают объект
/// при запуске (EnsureSelfSubjectObject); чужой объектом не бывает. Части «а», «б» проверяли отчёт «Себестоимость» и сняты
/// вместе с ним (20.10.2026).
/// </summary>
[Collection("Настройки программы")]
public sealed class SubjectObjectsStartupTests : IDisposable
{
    private readonly TestBase _db = new();

    public SubjectObjectsStartupTests() => _db.Repo.EnsureSelfSubjectObject();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void Создание_субъекта_нельзя_отменить_до_открытия_окна()
    {
        var self = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).First();
        var operation = _db.Repo.FindCreatingOperationOf(self.Id);
        Assert.NotNull(operation);
        Assert.False(_db.Repo.CanUndoOperation(operation.Value, out var reason));
        Assert.Contains("не отменяется", reason);
        Assert.False(_db.Repo.CanCascadeUndo(operation.Value, out _, out _));
    }

    [Fact]
    public void в_Субъект_заведённый_до_объектов_субъектов_получает_объект_при_запуске()
    {
        // Свой и работник – прямо в справочник, без объектов-субъектов (так были заведены до 05.10.2026).
        _db.AddSubject("Денис", SubjectSide.OwnTab);
        _db.AddSubject("Игров", SubjectSide.WorkerTab);
        _db.AddSubject("Семён", SubjectSide.OtherTab);

        _db.Repo.EnsureSelfSubjectObject();   // то, что делает запуск программы

        var names = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Select(i => i.Name.Trim()).ToList();
        Assert.Contains("Денис", names);
        Assert.Contains("Игров", names);
        Assert.DoesNotContain("Семён", names);   // чужой объектом не бывает
    }
}
