using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 226. «МЕСТО ХРАНЕНИЯ» (задание пользователя, 11.10.2026; см. ObjectStorage): поле объекта, наследование общим шагом
/// фиксации транзакции, авто-соединение только в одном месте, «Переместить» (действие 22, операция «Изменить»), переименование
/// поля и основного ярлыка, очистка базы.
/// </summary>
[Collection("Настройки программы")]
public sealed class StorageTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public StorageTests() => _db = new TestBase();

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private void Add(string name, int qty, string? place = null)
    {
        var moment = Moment();
        _db.Repo.StageDefaultPlace(place);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null, 0d) }, NoValues, NoValues);
    }

    /// <summary>Живые объекты названия: (ключ, количество, место).</summary>
    private List<(int Id, int Qty, string Place)> Live(string name)
    {
        var ids = _db.LiveObjectIds();
        var info = _db.Repo.GetObjectsInfo(ids).Where(i => i.Name == name).ToList();
        var places = _db.Repo.GetObjectPlaces(info.Select(i => i.Id).ToList());
        return info.Select(i => (i.Id, i.Quantity ?? 0, places[i.Id])).OrderBy(x => x.Id).ToList();
    }

    private int BlockAction(int objectId)
    {
        var t = _db.Repo.Query(
            "SELECT b.[Действие] FROM ((([Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) "
            + "INNER JOIN [Операции] AS o ON f.[Операция] = o.[ID]) INNER JOIN [Операционные блоки] AS b ON o.[Блок] = b.[ID]) "
            + "WHERE g.[Объект] = ? AND f.[Расход] = False", new object?[] { objectId });
        return Convert.ToInt32(t.Rows[0][0]);
    }

    [Fact]
    public void а_Поле_в_эталоне_и_имя_по_умолчанию()
    {
        Assert.Equal(ObjectStorage.DefaultColumn, _db.Repo.StorageColumn);
        Assert.Equal(ObjectStorage.DefaultMainTab, _db.Repo.MainStorageName);
        Assert.Contains(ObjectStorage.DefaultColumn, _db.Repo.GetColumnNames("Объекты"));
    }

    [Fact]
    public void б_Добавить_кладёт_на_ярлык_и_соединяет_только_в_одном_месте()
    {
        Add("Гвоздь", 3, "Склад");
        Add("Гвоздь", 2);            // основное место – отдельная куча
        Add("Гвоздь", 4, "Склад");   // соединяется со складской

        var live = Live("Гвоздь");
        Assert.Equal(2, live.Count);
        Assert.Contains(live, x => x.Place == "Склад" && x.Qty == 7);
        Assert.Contains(live, x => x.Place == string.Empty && x.Qty == 2);
        Assert.Equal(new[] { "Склад" }, _db.Repo.GetStoragePlaces());
    }

    [Fact]
    public void в_Переместить_целиком_и_соединение_с_тёзкой_нового_места()
    {
        Add("Гвоздь", 3, "Склад");
        Add("Гвоздь", 2);
        var main = Live("Гвоздь").Single(x => x.Place == string.Empty).Id;

        var m = Moment();
        _db.Repo.MoveWholeObjects(new[] { main }, "Склад", m, null, NoValues, NoValues, NoValues);

        var live = Live("Гвоздь");
        var one = Assert.Single(live);
        Assert.Equal(("Склад", 5), (one.Place, one.Qty));

        // Блок перемещения – действие 22; итог авто-соединения в том же блоке.
        Assert.Equal(ObjectStorage.MoveAction, BlockAction(one.Id));
    }

    [Fact]
    public void г_Переместить_часть_остаток_остаётся_на_месте()
    {
        Add("Гвоздь", 5, "Склад");
        var src = Live("Гвоздь").Single().Id;

        var m = Moment();
        _db.Repo.MoveObjects(
            new[] { new ModifyObjectInput(src, 2, null, null, Name: "Гвоздь", WholeObject: false, TakenQty: 2) },
            "Гараж", m, m, null, NoValues, NoValues, NoValues);

        var live = Live("Гвоздь");
        Assert.Contains(live, x => x.Place == "Склад" && x.Qty == 3);
        Assert.Contains(live, x => x.Place == "Гараж" && x.Qty == 2);
    }

    [Fact]
    public void д_Изменить_наследует_место()
    {
        Add("Гвоздь", 5, "Склад");
        var src = Live("Гвоздь").Single().Id;
        var m = Moment();
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(src, 5, null, null, Name: "Шуруп") }, m, m, null, NoValues, NoValues, NoValues);

        Assert.Equal("Склад", Live("Шуруп").Single().Place);
    }

    [Fact]
    public void е_Перемещение_на_основной_ярлык_по_имени_очищает_поле()
    {
        Add("Гвоздь", 5, "Склад");
        var src = Live("Гвоздь").Single().Id;
        _db.Repo.MoveWholeObjects(new[] { src }, ObjectStorage.DefaultMainTab, Moment(), null, NoValues, NoValues, NoValues);

        Assert.Equal(string.Empty, Live("Гвоздь").Single().Place);
    }

    private static List<string> Names(AL.ViewModels.CurrentObjectsViewModel vm)
        => vm.View!.Cast<System.Data.DataRowView>().Select(r => r["Название"]?.ToString()?.Trim() ?? string.Empty).OrderBy(s => s).ToList();

    /// <summary>Объект с моментом «полчаса назад» (окна выбора смотрят на «сейчас»).</summary>
    private void AddNow(string name, int qty, string? place)
    {
        var n = DateTime.Now.AddMinutes(-30 + _step++);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, 0);
        _db.Repo.StageDefaultPlace(place);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(CatalogRef(name), m, qty, null, null, 0d) }, NoValues, NoValues);
        _db.Repo.StageDefaultPlace(null);
    }

    [Fact]
    public void з_Ярлыки_окна_выбора_и_перетаскивание_на_ярлык()
    {
        AddNow("Стол", 1, null);
        AddNow("Шкаф", 1, "Склад");
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var ops = (AL.ViewModels.OperationsViewModel)main.Nodes[0];
            var chooser = (AL.ViewModels.ObjectChooserViewModel)ops.Objects;
            main.Navigate(chooser.Entries[0].Target);
            Assert.True(chooser.SelectNumber(1));
            var current = Assert.IsAssignableFrom<AL.ViewModels.CurrentObjectsViewModel>(main.SelectedContent);
            current.Activate();

            Assert.True(current.ShowsPlaceTabs);
            Assert.Equal(new[] { "Основное", "Склад" }, chooser.PlaceTabs.Select(t => t.Caption));
            Assert.True(chooser.PlaceTabs[0].IsSelected);
            Assert.Equal(new[] { "Стол" }, Names(current));

            chooser.SelectedPlace = "Склад";
            Assert.Equal(new[] { "Шкаф" }, Names(current));
            Assert.Equal("Склад", _db.Repo.CurrentPlace);   // «Добавить» с этого ярлыка положит сюда

            // Перетаскивание «Шкафа» на основной ярлык – «Переместить» без окна.
            var shelf = Live("Шкаф").Single().Id;
            current.MoveToPlace(new[] { shelf }, string.Empty);
            Assert.Empty(Names(current));
            Assert.Equal(string.Empty, Live("Шкаф").Single().Place);
            Assert.Equal(ObjectStorage.MoveAction, BlockAction(Live("Шкаф").Single().Id));

            chooser.SelectedPlace = string.Empty;
            Assert.Equal(new[] { "Стол", "Шкаф" }, Names(current));
        });
    }

    [Fact]
    public void и_Окно_Переместить_часть_место_и_работа()
    {
        Add("Гвоздь", 5, "Склад");
        var src = Live("Гвоздь").Single().Id;
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            // По образцу «Изменить» (решение пользователя, 11.10.2026): место – в «Станет», внизу – даты и свойства.
            var editor = new AL.ViewModels.ModifyOperationViewModel(_db.Repo, host.Services.GetService(typeof(AL.Services.IAppState)) as AL.Services.IAppState
                    ?? throw new InvalidOperationException(), host.Dialog, host.Shell, new[] { src }, move: true);
            Assert.True(editor.Load());
            Assert.Equal("Переместить", editor.CommitText);
            var after = editor.AfterRows.Single();
            var place = after.CatalogProps.First();
            Assert.Equal(ObjectStorage.DefaultColumn, place.Name);
            Assert.Equal("Склад", place.Value);   // место исходного
            Assert.False(place.IsReadOnly);
            Assert.True(after.NameField.IsReadOnly);
            Assert.True(after.FieldOf(Measures.ByCode(0)).IsReadOnly);
            Assert.DoesNotContain(editor.Fields, f => f.Name == ObjectStorage.DefaultColumn);
            Assert.Contains(editor.Fields, f => f.Name == AL.ViewModels.LabourField.FieldName);

            // То же место – отказ.
            Assert.False(editor.TryCommit());

            place.Value = "Гараж";
            editor.BeforeRows.Single().FieldOf(Measures.ByCode(0)).Value = "2";
            Assert.Equal("2", after.FieldOf(Measures.ByCode(0)).Value);   // «Станет» следует за «Было»
            Assert.True(after.FieldOf(Measures.ByCode(0)).IsReadOnly);
            editor.Labour.Field.Value = "1,5";
            Assert.True(editor.TryCommit(), string.Join(" | ", host.Dialog.Messages));
        });

        var live = Live("Гвоздь");
        Assert.Contains(live, x => x.Place == "Склад" && x.Qty == 3);
        var moved = Assert.Single(live, x => x.Place == "Гараж");
        Assert.Equal(2, moved.Qty);
        Assert.Equal(ObjectStorage.MoveAction, BlockAction(moved.Id));
        Assert.Contains("Гараж", _db.Repo.GetStoragePlaces());
    }

    [Fact]
    public void к_Строка_места_в_Станет_и_её_нет_у_Изменить()
    {
        Add("Гвоздь", 5, "Склад");
        var withPlace = new AL.ViewModels.ObjectCatalogFields(_db.Repo, new MainHost.DialogStub());
        var without = new AL.ViewModels.ObjectCatalogFields(_db.Repo, new MainHost.DialogStub(), withPlace: false);

        _db.Repo.StageDefaultPlace("Склад");
        var fields = withPlace.BuildFields("Новая вещь");
        Assert.Equal(ObjectStorage.DefaultColumn, fields[0].Name);
        Assert.Equal("Склад", fields[0].Value);
        Assert.Contains("Основное", fields[0].Suggestions!);
        Assert.DoesNotContain(without.BuildFields("Новая вещь"), f => f.Name == ObjectStorage.DefaultColumn);

        // «Было» – место исходного объекта (просмотр).
        var before = withPlace.BuildReadOnlyFields("Гвоздь", Live("Гвоздь").Single().Id);
        Assert.Equal("Склад", before[0].Value);

        // Выбор «Станет» откладывается по названию и пишется действием.
        fields[0].Value = "Гараж";
        withPlace.EnsureRecord("Новая вещь", fields);
        var m = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(CatalogRef("Новая вещь"), m, 1, null, null, 0d) },
            NoValues, NoValues);
        _db.Repo.StageDefaultPlace(null);
        Assert.Equal("Гараж", Live("Новая вещь").Single().Place);
    }

    /// <summary>Пункт «и» задания: при перемещении резерв и связи сохраняются, о переносе связи не спрашивают.</summary>
    [Fact]
    public void л_Перемещение_сохраняет_резерв_и_связь()
    {
        using var _ = TestBase.ReserveOn();
        var questions = 0;
        _db.Repo.SubjectLinkQuestion = _ => { questions++; return true; };
        _db.Repo.AddLinkColumn("Справочник объектов", "Хозяин");
        var owner = _db.AddSubject("Пётр", own: true);

        _db.Repo.StageObjectLink("Кирпич", "Хозяин", owner);
        Add("Кирпич", 10, "Склад");
        var brick = Live("Кирпич").Single().Id;

        // Будущее «Удалить» резервирует вещь (резервирование включено) – вместо неё такая же со ссылкой.
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(brick, true, null, null, null) }, Moment(), _t0.AddDays(30),
            null, NoValues, NoValues);
        var reserved = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name == "Кирпич" && !i.Planned);
        Assert.True(reserved.Reserved);

        _db.Repo.MoveWholeObjects(new[] { reserved.Id }, "Гараж", Moment(), null, NoValues, NoValues, NoValues);

        var moved = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name == "Кирпич" && !i.Planned);
        var ground = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name == "Кирпич" && i.Planned);
        Assert.NotEqual(reserved.Id, moved.Id);
        Assert.Equal(ground.Id, moved.ReserveKey);
        Assert.Equal(moved.Id, ground.ReserveKey);
        Assert.Equal("Гараж", _db.Repo.GetObjectPlaces(new[] { moved.Id })[moved.Id]);
        Assert.Equal(owner, _db.Repo.GetSubjectLinks(new[] { moved.Id })[moved.Id]["Хозяин"]);
        Assert.Equal(0, questions);
    }

    /// <summary>Остатки по уровню «Место хранения» отчёта «Остатки и обороты».</summary>
    private Dictionary<string, string> ClosingQtyBy(CharacteristicKey level)
    {
        var result = new Dictionary<string, string>();
        UiThread.Run(() =>
        {
            var report = new AL.ViewModels.BalanceReportViewModel(_db.Repo, new MainHost.ShellStub(), new MainHost.DialogStub(),
                new AL.ViewModels.BalanceReportParams(new List<int>(), null, _t0.AddDays(1),
                    UseQty: true, UseMass: false, UseSum: false,
                    UseOpening: false, UseTurnover: false, UseClosing: true,
                    TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                    new[] { level }, FilterPlanned: AL.ViewModels.CurrentObjectsViewModel.PlannedActual));
            foreach (var r in report.Rows)
            {
                result[r.Label.Trim()] = r.Cells.TryGetValue("close_qty", out var v) ? v.Trim() : string.Empty;
            }
        });
        return result;
    }

    [Fact]
    public void м_Отчёт_по_месту_и_зависимой_ветви()
    {
        Add("Гвоздь", 3, "Склад");
        Add("Гвоздь", 2);
        Add("Шуруп", 4, "Гараж");

        var rows = ClosingQtyBy(new CharacteristicKey("Объект", ObjectStorage.DefaultColumn));
        Assert.Equal("3", rows["Склад"]);
        Assert.Equal("4", rows["Гараж"]);
        Assert.Equal("2", rows[ObjectStorage.DefaultMainTab]);

        // Зависимая ветвь: «Место хранения» → «Город».
        var link = _db.Repo.CreateExtraReference(ObjectStorage.Table, ObjectStorage.DefaultColumn);
        _db.Repo.AddTextColumn(new ReferenceTableOptions { TableName = link.TableName, IdColumn = "ID", UniqueColumn = "Город" }, "Город");
        _db.Repo.InsertReturningId(link.TableName, new Dictionary<string, object?> { [ObjectStorage.DefaultColumn] = "Склад", ["Город"] = "Тверь" });
        _db.Repo.InsertReturningId(link.TableName, new Dictionary<string, object?> { [ObjectStorage.DefaultColumn] = "Гараж", ["Город"] = "Тверь" });

        var byCity = ClosingQtyBy(new CharacteristicKey("Объект: " + ObjectStorage.DefaultColumn, "Город"));
        Assert.Equal("7", byCity["Тверь"]);
    }

    /// <summary>
    /// Умолчание места «Станет» – место исходных, если оно у всех одно (решение пользователя, 11.10.2026); правка пользователя не
    /// перебивается; строка – поле объекта (IsObjectLevel), панель «Добавить» её по названию не стирает.
    /// </summary>
    [Fact]
    public void н_Умолчание_места_по_исходным()
    {
        Add("Гвоздь", 5, "Склад");
        Add("Шуруп", 5, "Гараж");
        _db.Repo.StageDefaultPlace(null);   // открыт «Основное»
        var catalog = new AL.ViewModels.ObjectCatalogFields(_db.Repo, new MainHost.DialogStub());
        var fields = catalog.BuildFields("Изделие");
        Assert.Equal("Основное", fields[0].Value);
        Assert.True(fields[0].IsObjectLevel);

        catalog.BuildReadOnlyFields("Гвоздь", Live("Гвоздь").Single().Id);
        Assert.Equal("Склад", fields[0].Value);   // один исходный – его место

        catalog.BuildReadOnlyFields("Шуруп", Live("Шуруп").Single().Id);
        Assert.Equal("Основное", fields[0].Value);   // разные места – открытый ярлык

        var touched = new AL.ViewModels.ObjectCatalogFields(_db.Repo, new MainHost.DialogStub());
        var own = touched.BuildFields("Изделие");
        own[0].Value = "Чердак";
        touched.UseSourcePlaces(new[] { Live("Гвоздь").Single().Id });
        Assert.Equal("Чердак", own[0].Value);
    }

    /// <summary>Словарь ветки «Место хранения» – «Основное» первым, служебным значением (в базе – пусто), затем места базы.</summary>
    [Fact]
    public void о_Словарь_места_с_основным()
    {
        Add("Гвоздь", 5, "Склад");
        Add("Шуруп", 1);
        List<string> values = new();
        List<string> topLevel = new();
        UiThread.Run(() =>
        {
            var vm = new AL.ViewModels.ReferenceNavViewModel(_db.Repo, new MainHost.DialogStub(), new MainHost.ShellStub(),
                "Справочник объектов", "Справочник объектов", () => null!) { OpensAsPage = true };
            vm.Load();
            topLevel = vm.Roots[0].Children.Select(c => c.Name).ToList();
            var storage = vm.Roots[0].Children.Single(c => c.Name == ObjectStorage.DefaultColumn);
            Assert.Equal("Место", storage.NavCaption);
            vm.Selected = storage;
            values = vm.NodeValues.ToList();
        });

        Assert.Equal(new[] { "Название", ObjectStorage.DefaultColumn }, topLevel.Take(2));
        Assert.Equal(new[] { "Основное", "Склад" }, values);
    }

    /// <summary>Правое меню ярлыка «Изменить»: переименование места – у объектов и в словаре; основное – только имя ярлыка.</summary>
    [Fact]
    public void п_Переименование_места_с_ярлыка()
    {
        Add("Гвоздь", 5, "Склад");
        Add("Шуруп", 1, "Гараж");
        _db.Repo.AddFieldDictionaryValue(ObjectStorage.DefaultColumn, "Склад");

        _db.Repo.RenameStoragePlace("Склад", "Кладовая");
        Assert.Equal("Кладовая", Live("Гвоздь").Single().Place);
        Assert.Equal(new[] { "Гараж", "Кладовая" }, _db.Repo.GetStoragePlaces());
        Assert.DoesNotContain("Склад", _db.Repo.GetFieldDictionaryValues(ObjectStorage.DefaultColumn));

        Assert.Throws<InvalidOperationException>(() => _db.Repo.RenameStoragePlace("Кладовая", "Гараж"));
        Assert.Throws<InvalidOperationException>(() => _db.Repo.RenameStoragePlace("Кладовая", "Основное"));

        _db.Repo.RenameStoragePlace(string.Empty, "Дом");
        Assert.Equal("Дом", _db.Repo.MainStorageName);
    }

    [Fact]
    public void ж_Переименование_поля_и_основного_ярлыка_очистка_возвращает_умолчания()
    {
        Add("Гвоздь", 5, "Склад");
        _db.Repo.RenameColumn(new ReferenceTableOptions { TableName = "Объекты", IdColumn = "ID", UniqueColumn = ObjectStorage.DefaultColumn },
            ObjectStorage.DefaultColumn, "Склад хранения");
        _db.Repo.RenameMainStorage("Дом");

        Assert.Equal("Склад хранения", _db.Repo.StorageColumn);
        Assert.Equal("Дом", _db.Repo.MainStorageName);
        Assert.Equal("Склад", Live("Гвоздь").Single().Place);

        // Новое действие пишет в переименованный столбец.
        Add("Гвоздь", 1, "Склад");
        Assert.Equal(6, Live("Гвоздь").Single().Qty);

        Assert.Throws<InvalidOperationException>(() => _db.Repo.RenameMainStorage("Склад"));

        _db.Repo.ClearAllData();
        Assert.Equal(ObjectStorage.DefaultColumn, _db.Repo.StorageColumn);
        Assert.Equal(ObjectStorage.DefaultMainTab, _db.Repo.MainStorageName);
    }

    /// <summary>
    /// ТЕСТ 271 (в ветке – 266; ошибка пользователя, 15.10.2026; «1. Объекты», крупные иконки): объект, перетащенный на ярлык другого места, на том
    /// ярлыке – ЖИВОЙ (не притушен, «Дата выбытия» пуста, ключ – живой объект) и перемещается дальше («Один из объектов выбыл…» не было
    /// бы). Проверяется в «Текущих» и во «Всех объектах».
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void Тест271_перемещённый_на_ярлык_живой(int listNumber)
    {
        AddNow("Шкаф", 1, null);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var ops = (AL.ViewModels.OperationsViewModel)main.Nodes[0];
            var chooser = (AL.ViewModels.ObjectChooserViewModel)ops.Objects;
            main.Navigate(chooser.Entries[0].Target);
            Assert.True(chooser.SelectNumber(listNumber));
            var current = Assert.IsAssignableFrom<AL.ViewModels.CurrentObjectsViewModel>(main.SelectedContent);
            current.Activate();
            current.IconSize = 0;   // крупные иконки – вид окна не влияет на данные, но как у пользователя
            AL.Services.AppClock.UseSystemTime = false;
            var clock = DateTime.Now;
            AL.Services.AppClock.Custom = clock;

            void Step(string target)
            {
                // Окно открыто раньше, чем сделано перемещение (момент отбора окна – прежний «сейчас»), как у пользователя.
                clock = clock.AddMinutes(5);
                AL.Services.AppClock.Custom = clock;
                var row = current.View!.Cast<System.Data.DataRowView>().Single(r => r["Название"]?.ToString()?.Trim() == "Шкаф"
                                                                                     && r["Дата выбытия"] is not DateTime);
                current.MoveToPlace(new[] { Convert.ToInt32(row["ID"]) }, target);
                chooser.SelectedPlace = target;
                var shown = current.View!.Cast<System.Data.DataRowView>().Where(r => r["Название"]?.ToString()?.Trim() == "Шкаф").ToList();
                var live = Live("Шкаф").Single();
                Assert.Equal(target, live.Place);
                var liveRow = Assert.Single(shown, r => Convert.ToInt32(r["ID"]) == live.Id);
                Assert.False(liveRow["Дата выбытия"] is DateTime, "живой объект показан выбывшим");
                Assert.DoesNotContain(shown, r => r["Дата выбытия"] is DateTime);   // выбывший прежний – не на ярлыке нового места
            }

            Step("Склад");
            Step("Гараж");
        });
    }
}
