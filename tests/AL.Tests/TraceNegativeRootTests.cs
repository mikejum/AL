using System.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 253 – ОТРИЦАТЕЛЬНЫЙ ОБЪЕКТ НЕ ТРАССИРУЕТСЯ (решение пользователя, 14.10.2026: в иерархии – только поступление, выбытие не
/// отображается): кнопка «Трассировки» в «1. Объекты» по отрицательному объекту (любой величины – количество, площадь) выдаёт
/// сообщение, окна отчёта не открывает.
/// Только один объект (тест 410, решение пользователя, 20.10.2026; с 14.10.2026 было: несколько – общим итогом, Ctrl – все объекты окна); отмена по Escape.
/// </summary>
public sealed class TraceNegativeRootTests : IDisposable
{
    private readonly TestBase _db = new();

    public TraceNegativeRootTests() => AppClock.UseSystemTime = true;

    public void Dispose() => _db.Dispose();

    [Theory]
    [InlineData(0, "Скоба")]      // количество −3
    [InlineData(5, "Плёнка")]     // площадь −3 (код площади – Measures.Area.Code)
    public void Отрицательный_объект_не_трассируется(int measureCode, string name)
    {
        var code = measureCode == 5 ? Measures.Area.Code : measureCode;
        _db.Repo.RegisterPlannedDeparture(_db.Me, name, code, 3m, DateTime.Today.AddDays(10).AddHours(12), null);

        var dialog = new MainHost.DialogStub();
        var shell = new MainHost.ShellStub();
        var vm = ObjectListTestFactory.All(_db.Repo, new MainHost.StateStub(), dialog, shell);
        vm.Activate();
        var rows = vm.View!.Cast<DataRowView>().Where(r => r["Название"]?.ToString()?.Trim() == name).ToList();
        Assert.Single(rows);

        vm.RunTrace(rows, new SavedTraceReport { Name = "Проба" });

        Assert.Contains(dialog.Messages, m => m.Contains("Трассировка отрицательного объекта не выполняется"));
        Assert.Equal(0, shell.Shown);
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new System.Collections.Generic.Dictionary<string, object?> { ["Название"] = name });

    private void Add(string name, int qty)
    {
        var t = new DateTime(2026, 5, 1, 10, 0, 0);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, t, new[] { new ObjectAddData(CatalogRef(name), t, qty, null, null) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
    }

    /// <summary>
    /// Несколько объектов – отказ «Трассировка работает с одним объектом.» (тест 410, решение пользователя, 20.10.2026), и в «Формах»; прежде
    /// – общим итогом (14.10.2026).
    /// </summary>
    [Fact]
    public void Тест410_только_один_объект()
        => UiThread.Run(() =>
        {
            Add("Доска", 2);
            Add("Гвоздь", 10);
            _db.Repo.RegisterPlannedDeparture(_db.Me, "Скоба", 0, 3m, DateTime.Today.AddDays(10).AddHours(12), null);
            var dialog = new MainHost.DialogStub();
            var shell = new MainHost.ShellStub();
            var vm = ObjectListTestFactory.All(_db.Repo, new MainHost.StateStub(), dialog, shell);
            vm.Activate();
            var report = new SavedTraceReport { Name = "Проба", ViewMode = 3, StopAfterTake = false };   // «Сеть» – при нескольких всё равно таблица
            // «Отчётная иерархия» обязательна (19.10.2026).
            report.Rows.Add(new SavedTraceRow { Name = "Строка 1", Levels = { new SavedTraceField { Section = "Объекты", Field = "Название" } } });

            // ТЕСТ 410 – ОДИН ОБЪЕКТ (решение пользователя, 20.10.2026; прежде несколько – общим итогом, с Ctrl – все объекты окна).
            var two = vm.View!.Cast<DataRowView>().Where(r => r["Название"]?.ToString()?.Trim() is "Доска" or "Гвоздь").ToList();
            vm.RunTrace(two, report);
            Assert.Equal(0, shell.Shown);
            Assert.Contains(CurrentObjectsViewModel.SingleObjectMessage, dialog.Messages);

            vm.RunTrace(Array.Empty<DataRowView>(), report, all: true);   // прежний путь «все объекты окна» – тоже отказ
            Assert.Equal(0, shell.Shown);

            var one = two.Where(r => r["Название"]?.ToString()?.Trim() == "Доска").ToList();
            vm.RunTrace(one, report);
            var setup = Assert.IsType<TraceSetupViewModel>(shell.Contents.Last());
            Assert.Single(setup.RootIds);

            // «Формы», выбор объекта для «Трассировки» – тоже один.
            dialog.Messages.Clear();
            var picker = new FormObjectPickViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog, shell, "Проба");
            picker.Activate();
            picker.RunSelectionAction(picker.View!.Cast<DataRowView>().Where(r => r["Название"]?.ToString()?.Trim() is "Доска" or "Гвоздь").ToList());

            Assert.Empty(picker.Chosen);
            Assert.Contains(CurrentObjectsViewModel.SingleObjectMessage, dialog.Messages);
            picker.RunSelectionAction(picker.View!.Cast<DataRowView>().Where(r => r["Название"]?.ToString()?.Trim() == "Доска").ToList());

            Assert.Single(picker.Chosen);
        });

    /// <summary>Отмена по Escape (решение пользователя, 14.10.2026): обход спрашивает её на каждом узле.</summary>
    [Fact]
    public void Отмена_обхода()
    {
        Add("Доска", 2);
        var id = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Доска").Id;
        var ways = TraceOperations.ByKind(Enum.GetValues<LinkKind>().ToDictionary(k => k, _ => TraceWay.Node));
        var e = Assert.Throws<OperationCanceledException>(() => _db.Repo.Trace(new TraceRequest(id, false, ways, 50,
            Array.Empty<AL.Data.TraceCondition>(), true, true, true, null, () => true)));
        Assert.Equal(EscapeCancel.Reason, e.Message);
    }
}
