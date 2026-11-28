using System.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 399 (решение пользователя, 20.10.2026): вопрос о зарезервированном объекте – ПОСЛЕ проверок операции, перед её окном
/// (<see cref="OperationGate"/>). Невозможная операция – только сообщение об отказе, без вопроса; возможная – вопрос, «Нет» – окно
/// операции не открывается.
/// </summary>
[Collection("Настройки программы")]
public sealed class ReserveQuestionOrderTests : IDisposable
{
    private readonly TestBase _db = new();
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private readonly IDisposable _reserve = TestBase.Reserve(true);

    public void Dispose()
    {
        _reserve.Dispose();
        _db.Dispose();
    }

    private int Ref(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } f
            ? Convert.ToInt32(f)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, int qty)
    {
        var m = Sec(DateTime.Now.AddMinutes(-5));
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(Ref(name), m, qty, null, null) }, NoValues, NoValues);
        return _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == name && !i.Planned).Id;
    }

    private static DateTime Sec(DateTime v) => v.AddTicks(-(v.Ticks % TimeSpan.TicksPerSecond));

    private static List<DataRowView> Rows(params int[] ids)
    {
        var t = new DataTable();
        t.Columns.Add("ID", typeof(int));
        foreach (var id in ids)
        {
            t.Rows.Add(id);
        }

        return t.DefaultView.Cast<DataRowView>().ToList();
    }

    [Fact]
    public void Тест399_вопрос_о_резерве_после_проверок()
    {
        // Болт зарезервирован необязательством: будущее «Удалить» самого объекта.
        var bolt = Add("Болт", 5);
        var now = Sec(DateTime.Now);
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(bolt, true, null, null, null) }, now, now.AddDays(7), null, NoValues, NoValues);
        var reserved = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Болт" && !i.Planned);
        Assert.True(reserved.Reserved);
        var nut = Add("Гайка", 3);

        // а) Невозможная операция («Собрать» из одного объекта) – отказ без вопроса о резерве.
        var dialog = new MainHost.DialogStub { Answer = false };
        var shell = new MainHost.ShellStub();
        var merge = new MergeObjectsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog, shell);
        Assert.False(merge.RunSelectionActionAsked(Rows(reserved.Id)));
        Assert.Empty(dialog.Questions);
        Assert.NotEmpty(dialog.Messages);

        // б) Возможная – вопрос перед окном операции; «Нет» – окно не открылось.
        Assert.False(merge.RunSelectionActionAsked(Rows(reserved.Id, nut)));
        Assert.Single(dialog.Questions);
        Assert.DoesNotContain(shell.Contents, c => c is MergeOperationViewModel);

        // в) «Да» – окно операции открылось.
        dialog.Answer = true;
        merge.RunSelectionActionAsked(Rows(reserved.Id, nut));
        Assert.Equal(2, dialog.Questions.Count);
        Assert.Contains(shell.Contents, c => c is MergeOperationViewModel);
    }
    [Fact]
    public void Отключённое_резервирование_не_скрывает_предупреждение()
    {
        var bolt = Add("Болт", 5);
        var now = Sec(DateTime.Now);
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(bolt, true, null, null, null) }, now, now.AddDays(7), null, NoValues, NoValues);
        var reserved = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Болт" && !i.Planned);
        Assert.True(reserved.Reserved);
        var nut = Add("Гайка", 3);
        using var disabled = TestBase.Reserve(false);
        Assert.False(UserSettings.Current.ReserveEnabled);
        var dialog = new MainHost.DialogStub { Answer = false };
        var shell = new MainHost.ShellStub();
        var merge = new MergeObjectsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog, shell);
        Assert.False(merge.RunSelectionActionAsked(Rows(reserved.Id, nut)));
        Assert.Single(dialog.Questions);
        Assert.DoesNotContain(shell.Contents, c => c is MergeOperationViewModel);
        dialog.Answer = true;
        merge.RunSelectionActionAsked(Rows(reserved.Id, nut));
        Assert.Equal(2, dialog.Questions.Count);
        Assert.Contains(shell.Contents, c => c is MergeOperationViewModel);
    }}
