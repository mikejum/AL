using System.Data;
using System.Windows;
using AL.Data;
using AL.ViewModels;
using AL.Views;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 178 (решение пользователя, 08.10.2026): правое меню объекта (и перетаскивание) отслеживает свойства объекта – если
/// объект не виден в окне действия (не проходит его фильтрацию), соответствующего пункта в меню нет. Прежде меню сверяло
/// признаки строки по памяти и знало не все отборы окна (например, «Фт» у «Выплатить зарплату» – только деньги): пункт был,
/// а окно объект отвергало уже при выборе.
/// </summary>
[Collection("Настройки программы")]
public sealed class MenuFollowsFilterTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;

    public MenuFollowsFilterTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
    }

    public void Dispose() => _db.Dispose();

    /// <summary>Формат переноса строк списка (ChosenTableController.DragFormat – класс внутренний).</summary>
    private const string RowsFormat = "AL.ChosenRows";

    private void Add(string name, DateTime registered, DateTime moment, int? qty, double? mass, decimal? sum)
    {
        var reference = _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, registered, new[] { new ObjectAddData(reference, moment, qty, mass, sum) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
    }

    private static List<(NavItemViewModel Section, NavItemViewModel Item)> Targets(MainViewModel main, IDataObject data)
        => ((System.Collections.IEnumerable)typeof(MainWindow)
                .GetMethod("DropTargetsOf", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(null, new object[] { main, data })!)
            .Cast<ValueTuple<NavItemViewModel, NavItemViewModel>>()
            .Select(t => (t.Item1, t.Item2))
            .ToList();

    [Fact]
    public void Пункт_меню_только_где_объект_виден_в_окне()
    {
        var n = DateTime.Now.AddMinutes(-30);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, 0);
        Add("Болт", m, m, 5, null, null);              // штучный, куча
        Add("Гвоздь", m, m, 1, null, null);            // одна штука
        Add("Песок", m, m, null, 10d, null);           // весовой
        Add("Рубли", m, m, null, null, 100m);          // денежный
        _db.Repo.SetObjectCurrency("Рубли", AL.Services.UserSettings.Current.MainCurrency);
        Add("Шкаф", m, m.AddDays(10), 1, null, null);  // плановый (срок через 10 дней)

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var all = ObjectListTestFactory.All(main.Reports.Objects);
            all.Activate();
            var rows = all.View!.ToTable().DefaultView.Cast<DataRowView>().ToList();   // копия: у «Все объекты» с 09.10.2026 общая таблица окна выбора, и Activate прочих окон её перезаполняет

            var targets = main.Nodes.SelectMany(s => s.Children)
                .SelectMany(c => c is ActionHostViewModel h ? h.Actions : new[] { c })
                .OfType<CurrentObjectsViewModel>()
                .Where(v => v.AcceptsDrop)
                .ToList();

            var failures = new List<string>();
            foreach (var row in rows)
            {
                var name = row["Название"]?.ToString()?.Trim();
                var id = Convert.ToInt32(row["ID"]);
                var menu = Targets(main, new DataObject(RowsFormat, new List<DataRowView> { row }))
                    .Select(t => t.Item).ToList();
                foreach (var vm in targets)
                {
                    vm.Activate();
                    var visible = vm.View?.Cast<DataRowView>().Any(r => Convert.ToInt32(r["ID"]) == id) == true;
                    var inMenu = menu.Contains(vm);
                    _out.WriteLine($"{name} → {vm.Title}: виден {visible}, в меню {inMenu}");

                    // Смотровые окна принимают и то, чего на «сейчас» нет (выбывшее, плановое со сроком позже), – им это и
                    // нужно; прочие окна – только видимое.
                    if (inMenu && !visible)
                    {
                        failures.Add($"«{name}» в меню «{vm.Title}», а в его окне не виден");
                    }
                }
            }

            Assert.True(failures.Count == 0, string.Join("\n", failures));

            // Новая кнопка группирует операции по типу; прежний отдельный пункт «Разделить» больше не предлагается.
            string Menu(string objectName) => string.Join(" | ", Targets(main, new DataObject(RowsFormat,
                    new List<DataRowView> { rows.First(r => r["Название"]?.ToString()?.Trim() == objectName) }))
                .Select(t => t.Item.Title));
            Assert.DoesNotContain("Разделить", Menu("Рубли"));
            Assert.DoesNotContain("Разделить", Menu("Гвоздь"));
            Assert.DoesNotContain("Разделить", Menu("Болт"));
        });
    }
    /// <summary>
    /// ТЕСТ 460 (решение пользователя, 23.10.2026): пункты правого меню собираются ОДНОЙ ОБЛАСТЬЮ ЧТЕНИЯ – пробы всех действий идут
    /// одним соединением (прежде 48 соединений, ~480 мс на копии). Набор пунктов тот же, что у проб каждого окна порознь.
    /// </summary>
    [Fact]
    public void Тест460_меню_одним_соединением()
    {
        var n = DateTime.Now.AddMinutes(-30);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, 0);
        Add("Болт", m, m, 5, null, null);
        Add("Песок", m, m, null, 10d, null);

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var all = ObjectListTestFactory.All(main.Reports.Objects);
            all.Activate();
            var row = all.View!.ToTable().DefaultView.Cast<DataRowView>().First(r => r["Название"]?.ToString()?.Trim() == "Болт");
            var data = new DataObject(RowsFormat, new List<DataRowView> { row });

            var opened = AL.Data.DbCounter.Opened;
            var menu = Targets(main, data).Select(t => t.Item.Title).ToList();
            var connections = AL.Data.DbCounter.Opened - opened;
            _out.WriteLine($"пунктов {menu.Count}, соединений {connections}");

            Assert.Contains("Собрать в целое", string.Join(" | ", menu));
            Assert.True(connections <= 1, $"меню открыло {connections} соединений");
        });
    }
}
