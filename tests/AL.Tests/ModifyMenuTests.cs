using AL.Data;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 510 (задание пользователя, 27.10.2026): «Изменить» новой кнопки «1. Объекты» – одно окно на «Изменить», «Переместить», «Расплавить»,
/// «Актуализировать», «Выполнить работу». а) факт с планом и плановые по нескольку – отказ; б) один фактический составной – «Сч» открыт,
/// «Элементарный» – «Расплавить» (заголовок, новое название), «Вщ» заперт; в) один плановый, момент не позже текущего – «Актуализировать»;
/// г) ничего не изменено, вписана работа – один акт «Начислить труд».
/// </summary>
[Collection("Настройки программы")]
public sealed class ModifyMenuTests : IDisposable
{
    private readonly TestBase _db = new();
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public ModifyMenuTests() => _db.Repo.EnsureSelfSubjectObject();

    public void Dispose() => _db.Dispose();

    private static ObjectChooserViewModel Chooser(MainHost host) => (ObjectChooserViewModel)((OperationsViewModel)host.Main.Nodes[0]).Objects;

    private static DateTime Minute(DateTime d) => new(d.Year, d.Month, d.Day, d.Hour, d.Minute, 0);

    private void Add(string name, int? qty, double? mass, DateTime? when = null)
    {
        var reg = Minute(DateTime.Now.AddMinutes(-10));
        var reference = _db.Repo.FindId("Справочник объектов", "Название", name) is { } found and not DBNull
            ? Convert.ToInt32(found)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, reg, new[] { new ObjectAddData(reference, when ?? reg, qty, mass, null) },
            NoValues, NoValues);
    }

    private static IReadOnlyList<System.Data.DataRowView> Rows(MainHost host, string listText, params string[] names)
    {
        var chooser = Chooser(host);
        var list = (CurrentObjectsViewModel)chooser.Active!;
        list.Activate();
        if (listText == "Все объекты") list.ShowAllObjects();
        else
        {
            list.FilterPresence = CurrentObjectsViewModel.PresenceCurrent;
            list.FilterPlanned = CurrentObjectsViewModel.PlannedActual;
            list.Load();
        }
        return list.View!.Cast<System.Data.DataRowView>()
            .Where(r => names.Contains(r["Название"]?.ToString()?.Trim())).ToList();
    }

    private IReadOnlyList<MergeObjectInfo> Live() => _db.Repo.GetObjectsInfo(_db.LiveObjectIds());

    [Fact]
    public void Изменить_расплавить_актуализировать_выполнить_работу()
    {
        Add("Стол", 1, null);
        Add("Стул", 1, null);
        Add("Брус", null, 3d);
        Add("Брус", null, 2d);   // соединится с первым
        Add("Доска", 1, null, Minute(DateTime.Now.AddDays(5)));   // плановый
        Add("Гвоздь", 10, null, Minute(DateTime.Now.AddDays(6)));   // плановый
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = Chooser(host);
            host.Main.Navigate(chooser);
            var menu = chooser.ObjectMenu!;

            // Составной «Гарнитур» – «Соединить».
            Assert.True(menu.Select(menu.Entries.First(e => e.Kind == ObjectMenuKind.Join)));
            host.Shell.Answer = c =>
            {
                var w = (MergeOperationViewModel)c;
                w.Fields.First(f => f.Name == "Название").Value = "Гарнитур";
                return w.TryCommit();
            };
            Assert.True(menu.Run(null, Rows(host, "Текущие объекты", "Стол", "Стул"), blank: false));

            Assert.True(menu.Select(menu.Entries.First(e => e.Kind == ObjectMenuKind.Modify)));

            // а) факт с планом, два плановых – отказ.
            var all = Rows(host, "Все объекты", "Брус", "Доска", "Гвоздь");
            Assert.False(menu.Run(null, all.Where(r => r["Название"].ToString()!.Trim() is "Брус" or "Доска").ToList(), blank: false));
            Assert.Contains(ObjectMenuViewModel.ModifyMixedMessage, host.Dialog.Messages);
            Assert.False(menu.Run(null, all.Where(r => r["Название"].ToString()!.Trim() is "Доска" or "Гвоздь").ToList(), blank: false));
            Assert.Contains(ObjectMenuViewModel.ModifyPlannedOneMessage, host.Dialog.Messages);

            // б) «Расплавить»: «Сч» открыт, «Вщ» заперт; «Элементарный» – заголовок и новое название.
            host.Shell.Answer = c =>
            {
                var w = (ModifyOperationViewModel)c;
                Assert.True(w.Unified);
                var traits = w.AfterRows[0].Traits!;
                Assert.False(traits.Structure.IsReadOnly);
                Assert.True(traits.Matter.IsReadOnly);
                Assert.False(w.IsMelt);
                traits.Structure.IconValue = 1;
                Assert.True(w.IsMelt);
                Assert.Equal("2. Расплавить объект", w.HeaderText);
                Assert.Equal("Гарнитур расплавленный", w.AfterRows[0].NameField.Value);
                return w.TryCommit();
            };
            Assert.True(menu.Run(null, Rows(host, "Текущие объекты", "Гарнитур"), blank: false),
                string.Join(" | ", host.Dialog.Messages));
            var melted = Assert.Single(Live(), i => i.Name.Trim() == "Гарнитур расплавленный");
            Assert.False(melted.Composite);
            Assert.DoesNotContain(Live(), i => i.Name.Trim() == "Гарнитур");

            // в) плановый, момент «сейчас» – «Актуализировать».
            host.Shell.Answer = c =>
            {
                var w = (ModifyOperationViewModel)c;
                Assert.NotEqual("2. Актуализировать объект", w.HeaderText);   // момент по умолчанию – срок (будущий)
                w.Fields.First(f => f.Name == ModifyOperationViewModel.FOpTime).Value =
                    Minute(DateTime.Now).ToString(ModifyOperationViewModel.DateFormat);
                Assert.True(w.IsActualize);
                Assert.Equal("2. Актуализировать объекты", w.HeaderText);
                return w.TryCommit();
            };
            Assert.True(menu.Run(null, Rows(host, "Все объекты", "Доска"), blank: false), string.Join(" | ", host.Dialog.Messages));
            var board = Assert.Single(Live(), i => i.Name.Trim() == "Доска");
            Assert.False(board.Planned);

            // г) ничего не изменено, вписана работа – «Выполнить работу»: Пв бруса, Ов «Я сам».
            host.Shell.Answer = c =>
            {
                var w = (ModifyOperationViewModel)c;
                w.Labour.Field.Value = "3";
                return w.TryCommit();
            };
            Assert.True(menu.Run(null, Rows(host, "Текущие объекты", "Брус"), blank: false), string.Join(" | ", host.Dialog.Messages));
            var beam = Assert.Single(Live(), i => i.Name.Trim() == "Брус");
            Assert.Equal(3d, beam.Labor.Consumed, 4);
            Assert.Equal(3d, Assert.Single(Live(), i => i.Name.Trim() == "Я сам").Labor.Spent, 4);
        });
    }
}
