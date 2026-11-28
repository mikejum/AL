using System.Data;
using AL.Data;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 177 (решения пользователя, 07.10.2026; с 09.10.2026 «Действия» и «Отчёты» – один раздел «I. Действия»): отчёты – в окнах
/// выбора действий. «2. Выбрать объект»: «1. Текущие объекты», «2. Плановые объекты», «3. Все объекты» (кнопка притушена), черта,
/// действия 4–19, черта, отчёты по объекту 20–23 («Составные части», «Вещественный состав», «Себестоимость», «История объекта»); у
/// пунктов-отчётов нет нижней таблицы выбора и поля «Субъект:». «3. Выбрать операцию» – и «Детализация» (список операций);
/// «5. Остатки и обороты», «6. Отчёты пользователя».
/// </summary>
[Collection("Настройки программы")]
public sealed class ReportChooserTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;

    public ReportChooserTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
    }

    /// <summary>Выбранный отчёт помнится в настройках (общих для прогона) – тест возвращает «1. Текущие объекты».</summary>
    public void Dispose()
    {
        AL.Services.UserSettings.Current.SetViewMode("Выбрать объект: номер", 1);
        _db.Dispose();
    }

    /// <summary>Регистрация – <paramref name="registered"/>, момент (у планового – срок) – <paramref name="moment"/>.</summary>
    private void Add(string name, DateTime registered, DateTime moment)
    {
        var reference = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, registered, new[] { new ObjectAddData(reference, moment, 1, null, null) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
    }

    /// <summary>Фактический «Стол», плановый «Шкаф» (срок через десять дней), выбывший «Стул».</summary>
    private void Seed()
    {
        var n = DateTime.Now.AddMinutes(-30);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, 0);
        Add("Стол", m, m);
        Add("Шкаф", m, m.AddDays(10));
        Add("Стул", m, m);
        var chairObject = _db.LiveObjectIds().Single(id => _db.Repo.GetObjectsInfo(new[] { id }).Single().Name.Trim() == "Стул");
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(chairObject, true, null, null, null) },
            m.AddMinutes(5), m.AddMinutes(5), null, Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
    }

    private static List<string> Names(CurrentObjectsViewModel vm)
        => vm.View!.Cast<DataRowView>().Select(r => r["Название"]?.ToString()?.Trim() ?? string.Empty).OrderBy(s => s).ToList();

    [Fact]
    public void а_Отчёты_в_разделе_Действия()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var ops = (OperationsViewModel)main.Nodes[0];
            // С 28.10.2026 «II. Отчёты» – свой раздел: 1. Остатки и обороты, 2. Трассировка, 3. Формы.
            Assert.Equal(3, main.Nodes.Count);
            Assert.Equal("I. Действия", ops.MenuTitle);
            Assert.Same(main.Reports, main.Nodes[1]);
            Assert.Equal("III. Настройка", main.Nodes[2].MenuTitle);
            Assert.Equal(new[] { "1. Остатки и обороты", "2. Трассировка", "3. Формы" }, main.Reports.Children.Select(c => c.MenuTitle).ToArray());
            Assert.Same(main.Reports.Children[0], main.Reports.SavedReports);
            Assert.Same(main.Reports.SavedReports, main.Reports.Setup.MenuOwner);
            Assert.Same(main.Reports.Children[1], main.Reports.TraceReports);
            var chooser = ops.Objects;
            Assert.Same(chooser, main.Reports.Objects);
            Assert.Equal(new[] { "Принять", "Соединить", "Разделить", "Изменить", "Отправить" },
                chooser.Entries.Select(e => e.Text));
            Assert.All(chooser.Actions, a => Assert.Same(chooser, a.Host));
            Assert.True(chooser.ShowsSubjectFor(chooser.Entries[0].Target));   // разметка одна у всех пунктов (09.10.2026)
            Assert.True(chooser.ShowsSubjectFor(chooser.Entries[3].Target));
            // Ключи настроек (Title) прежние, подпись правого меню – с номером в списке кнопки.
            Assert.Same(ops.Add, chooser.Entries[0].Target);
            // «3. Выбрать операцию» – и «Детализация».
            Assert.Equal(new[] { "Исправить", "Отменить", "Детализация" }, ops.OperationsHost.Entries.Select(e => e.Text));
            Assert.Same(main.Reports.Operations, ops.OperationsHost.Entries[2].Target);
            Assert.True(ops.OperationsHost.Entries[1].SeparatorAfter);
        });
    }

    /// <summary>Отборы «Текущие», «Плановые», «Все» работают в общем окне, без отдельных отчётов-списков.</summary>
    [Fact]
    public void б_Текущие_плановые_все_через_фильтры_Объектов()
    {
        Seed();
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = host.Main.Reports.Objects;
            var objects = ObjectListTestFactory.All(chooser);
            objects.FilterPresence = CurrentObjectsViewModel.PresenceCurrent;
            Assert.Equal(new[] { "Стол" }, Names(objects));
            objects.FilterPlanned = CurrentObjectsViewModel.PlannedAny;
            Assert.Equal(new[] { "Шкаф" }, Names(objects));
            objects.ShowAllObjects();
            Assert.Equal(new[] { "Стол", "Стул", "Шкаф" }, Names(objects));
            Assert.Equal(3, ((ObjectChooserViewModel)chooser).ObjectMenu!.Entries.Count);
        });
    }

    private static List<T> FindAll<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
    {
        var found = new List<T>();
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t)
            {
                found.Add(t);
            }

            found.AddRange(FindAll<T>(child));
        }

        return found;
    }
}
