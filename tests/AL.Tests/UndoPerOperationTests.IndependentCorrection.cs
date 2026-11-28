using AL.Data;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

public sealed partial class UndoPerOperationTests
{
    private void CorrectText(int operation, string comment)
    {
        var data = _db.Repo.GetOperationCorrection(operation);
        _db.Repo.CorrectOperation(operation, comment,
            data.OperationValues.Select(v => new PhaseValueData(v.Key, v.Value)).ToArray(),
            data.Phases.Select(p => new PhaseCorrection(p.PhaseId,
                p.Values.Select(v => new PhaseValueData(v.Key, v.Value)).ToArray())).ToArray(),
            null, NoValues, initiatorSubjectId: _db.Me);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Независимое_добавление_исправляется_после_других_блоков_и_текста(bool correctOwnText)
    {
        var (block, original) = Add("Гайка", 4);
        var operation = UserOperationOf(block);
        var (otherBlock, other) = Add("Шайба", 7);
        CorrectText(correctOwnText ? operation : UserOperationOf(otherBlock), "Уточнённый комментарий");

        Assert.Equal(1, _db.Repo.GetLatestOperationAction(operation));
        _db.Repo.AddObjectsWithMerge(_db.Me, null, Moment(),
            new[] { new ObjectAddData(CatalogRef("Гайка"), Moment(), 9, null, null) },
            NoValues, NoValues, replacesOperationId: operation);

        Assert.Contains(block, _db.Repo.GetUndoneOperationBlocks());
        Assert.DoesNotContain(otherBlock, _db.Repo.GetUndoneOperationBlocks());
        Assert.Contains(other, _db.LiveObjectIds());
        Assert.DoesNotContain(original, _db.LiveObjectIds());
        var replacement = _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("Гайка"), allowNegative: true)!.Value;
        Assert.Equal(9, Ints("SELECT [Количество] FROM [Объекты] WHERE [ID] = ?", replacement).Single());
        Assert.Equal(7, Ints("SELECT [Количество] FROM [Объекты] WHERE [ID] = ?", other).Single());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Независимое_изменение_открывает_числовой_редактор_после_текстового_исправления(bool correctOwnText)
    {
        var (_, source) = Add("Гайка", 4);
        var moment = Moment();
        var block = _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(source, 6, null, null, "Гайка") },
            moment, moment, null, NoValues, NoValues, NoValues);
        var operation = UserOperationOf(block);
        var (otherBlock, other) = Add("Шайба", 7);
        CorrectText(correctOwnText ? operation : UserOperationOf(otherBlock), "Уточнённый комментарий");

        UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var fix = new FixOperationsViewModel(_db.Repo,
                new MainHost.StateStub { CurrentSubjectId = _db.Me }, host.Dialog, host.Shell);
            fix.FocusBlock(block);
            host.Shell.Answer = content =>
            {
                var editor = Assert.IsType<ModifyOperationViewModel>(content);
                Assert.Equal("6", Assert.Single(editor.AfterRows).QtyField.Value);
                if (correctOwnText)
                    Assert.Equal("Уточнённый комментарий", editor.Fields.Single(f => f.Name == "Комментарий").Value);
                Assert.Single(editor.AfterRows).QtyField.Value = "8";
                return editor.TryCommit();
            };
            Assert.True(fix.RunAction(), string.Join(" | ", host.Dialog.Messages));
        });

        Assert.Contains(block, _db.Repo.GetUndoneOperationBlocks());
        Assert.DoesNotContain(otherBlock, _db.Repo.GetUndoneOperationBlocks());
        Assert.Contains(other, _db.LiveObjectIds());
        var replacement = _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("Гайка"), allowNegative: true)!.Value;
        Assert.Equal(8, Ints("SELECT [Количество] FROM [Объекты] WHERE [ID] = ?", replacement).Single());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Взаимодействие_объектов_запрещает_замену_включая_проверку_при_записи(bool autoMerge)
    {
        var (block, source) = Add("Гайка", 4);
        var operation = UserOperationOf(block);
        Assert.Equal(1, _db.Repo.GetLatestOperationAction(operation)); // редактор мог уже открыться
        if (autoMerge)
            Add("Гайка", 3);
        else
        {
            var moment = Moment();
            _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(source, 6, null, null, "Гайка") },
                moment, moment, null, NoValues, NoValues, NoValues);
        }
        var before = _db.LiveObjectIds().OrderBy(id => id).ToArray();
        var lastBlock = Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single();
        Assert.Null(_db.Repo.GetLatestOperationAction(operation));

        Assert.ThrowsAny<Exception>(() => _db.Repo.AddObjectsWithMerge(_db.Me, null, Moment(),
            new[] { new ObjectAddData(CatalogRef("Гайка"), Moment(), 9, null, null) },
            NoValues, NoValues, replacesOperationId: operation));

        Assert.DoesNotContain(block, _db.Repo.GetUndoneOperationBlocks());
        Assert.Equal(before, _db.LiveObjectIds().OrderBy(id => id).ToArray());
        Assert.Equal(lastBlock, Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single());
        UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var fix = new FixOperationsViewModel(_db.Repo,
                new MainHost.StateStub { CurrentSubjectId = _db.Me }, host.Dialog, host.Shell);
            fix.FocusBlock(block);
            host.Shell.Answer = content => { Assert.IsType<CorrectOperationViewModel>(content); return false; };
            Assert.False(fix.RunAction());
        });
    }

    [Fact]
    public void Независимое_добавление_с_авто_соединением_исправляется_целиком()
    {
        Add("Гайка", 4);
        var (block, _) = Add("Гайка", 3); // служебное соединение внутри исправляемого блока допустимо
        var operation = UserOperationOf(block);
        var (otherBlock, other) = Add("Шайба", 7);
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef("Гайка"), moment, 9, null, null) },
            NoValues, NoValues, replacesOperationId: operation);
        Assert.Contains(block, _db.Repo.GetUndoneOperationBlocks());
        Assert.DoesNotContain(otherBlock, _db.Repo.GetUndoneOperationBlocks());
        Assert.Contains(other, _db.LiveObjectIds());
        var replacement = _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("Гайка"), allowNegative: true)!.Value;
        Assert.Equal(13, Ints("SELECT [Количество] FROM [Объекты] WHERE [ID] = ?", replacement).Single());
    }

    [Fact]
    public void Отменённое_последующее_взаимодействие_не_блокирует_исправление()
    {
        var (block, source) = Add("Гайка", 4);
        var moment = Moment();
        var next = _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(source, 4, null, null, "Гайка") },
            moment, moment, null, NoValues, NoValues, NoValues);
        Assert.Null(_db.Repo.GetLatestOperationAction(UserOperationOf(block)));
        _db.Repo.UndoOperation(UserOperationOf(next), null, NoValues, Moment());
        var later = Add("Шайба", 7);
        Assert.Equal(1, _db.Repo.GetLatestOperationAction(UserOperationOf(block)));
        moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef("Гайка"), moment, 9, null, null) },
            NoValues, NoValues, replacesOperationId: UserOperationOf(block));
        Assert.Contains(block, _db.Repo.GetUndoneOperationBlocks());
        Assert.Contains(later.Live, _db.LiveObjectIds());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Образец_текстовой_копии_сохраняет_движение_момент_и_действующие_свойства(bool phase)
    {
        var field = phase
            ? _db.Repo.InsertReturningId("Поля фазы", new Dictionary<string, object?>
                { ["Расходы"] = false, ["Название поля"] = "Упаковка", ["Порядок"] = 100 })
            : _db.Repo.InsertReturningId("Поля операции", new Dictionary<string, object?>
                { ["Название поля"] = "Упаковка", ["Порядок"] = 100 });
        var (block, source) = Add("Гайка", 4);
        var operation = UserOperationOf(block);
        var originalMoment = _db.Repo.GetOperationMoments(operation);
        var data = _db.Repo.GetOperationCorrection(operation);
        var values = new[] { new PhaseValueData(field, "Коробка") };
        _db.Repo.CorrectOperation(operation, "Уточнено", phase ? NoValues : values,
            data.Phases.Select(p => new PhaseCorrection(p.PhaseId, phase ? values : NoValues)).ToArray(),
            null, NoValues, initiatorSubjectId: _db.Me);
        CorrectText(operation, "Повторно уточнено");
        var current = Ints("SELECT TOP 1 [ID] FROM [Операции] WHERE [Блок] = ? ORDER BY [ID] DESC", block).Single();

        var sample = _db.Repo.GetTemplateSample(current)!;
        var main = Assert.Single(sample.Operations);
        Assert.Equal(operation, main.Id);
        Assert.Equal("Повторно уточнено", main.Comment);
        Assert.Equal(source, Assert.Single(main.Income).Id);
        Assert.Equal("Коробка", (phase ? main.IncomeValues : main.OperationValues)[field]);
        Assert.Equal(originalMoment, _db.Repo.GetOperationMoments(current));
        Assert.Equal(1, _db.Repo.GetLatestOperationAction(current));
    }
}
