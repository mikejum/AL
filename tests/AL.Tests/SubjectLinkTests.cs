using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 216 (в ветке choose – 214; решения пользователя, 10.10.2026): ССЫЛОЧНОЕ ПОЛЕ «СВОЙСТВ» – СВЯЗЬ С СУБЪЕКТОМ (см. AL.Data.SubjectLink).
/// а) дерево: «+» у дерева – текстовое, числовое, ссылка; ссылка – только в разделе «Объекты», в корне и в зависимой ветви;
///    столбец LONG, подпись с двумя звёздочками; под ссылкой ветви нет;
/// б) зависимая ветвь: в записи – ключ субъекта, в таблице и форме – его имя, список выбора – субъекты, чужое имя – отказ;
/// в) верхний уровень: связь у объекта (таблица «Связи с субъектами»); выбор окна пишется без вопроса; служебное продолжение
///    (остаток после изъятия части, авто-соединение) переносит связь молча; пользовательское действие с одноимённым итогом –
///    вопрос «Объект связан с субъектом «…». Перенести связь на одноименный объект?»: «Да» – перенести, «Нет» – нет;
///    одноимённого итога нет – вопроса нет; «Отменить» возвращает прежнюю связь; связанного субъекта удалить нельзя;
/// г) окно «Изменить»: «Станет» показывает связь исходного; другой субъект – записывается без вопроса; неизвестное имя – отказ;
/// д) списки объектов – столбец ссылки с именем субъекта у каждого объекта.
/// е) отчёт «Остатки и обороты»: раздел «Связанные» вкладки «Отношения» – поля субъекта, связанного с объектом (категория «Связанный»).
/// </summary>
[Collection("Настройки программы")]
public sealed class SubjectLinkTests : IDisposable
{
    private const string Objects = "Справочник объектов";
    private const string Owner = "Хозяин";

    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;
    private readonly List<string> _questions = new();
    private bool _answer = true;
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private readonly DateTime _t0 = DateTime.Today.AddDays(-2).AddHours(9);
    private int _step;

    public SubjectLinkTests(ITestOutputHelper output)
    {
        _out = output;
        AppClock.UseSystemTime = true;
        _db.Repo.SubjectLinkQuestion = q =>
        {
            _questions.Add(q);
            return _answer;
        };
    }

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) => true;
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    private sealed class State : IAppState
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public string CurrentSubjectName { get; set; } = "Я сам";
        public int? CurrentSubjectId { get; set; }
        public int? LastCounterpartyId { get; set; }
        public string LastCounterpartyName { get; set; } = string.Empty;
        public bool IncludeFutureInReports { get; set; }
        public bool ShowServiceRecords { get; set; }
        public bool AutoPrice { get; set; }
        public bool SyncWithCounterparties { get; set; }
        public bool AutoLoadMail { get; set; }
        public string WriteOffMethod { get; set; } = "ФИФО";
        public bool CompositionForSingleUnit { get; set; }
        public bool CreatePacketFields { get; set; }
        public bool RenameConflictingObjects { get; set; }
        public bool ShowWorkTime { get; set; }
        public int TreeDepth { get; set; } = 10;
        public bool UseSystemTime { get; set; } = true;
        public bool UseCustomTime { get; set; }
        public DateTime CustomNow { get; set; }
        public string CustomNowText { get; set; } = string.Empty;
    }

    private static ObjectHistoryNode? Find(IEnumerable<ObjectHistoryNode> nodes, string name)
    {
        foreach (var n in nodes)
        {
            if (n.Name == name)
            {
                return n;
            }

            if (Find(n.Children, name) is { } hit)
            {
                return hit;
            }
        }

        return null;
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId(Objects, "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId(Objects, new Dictionary<string, object?> { ["Название"] = name });

    /// <summary>Добавить объект; <paramref name="owner"/> – выбор окна (null – не выбирать).</summary>
    private int Add(string name, int qty, int? owner = null)
    {
        var m = Moment();
        var reference = CatalogRef(name);
        if (owner is int s)
        {
            _db.Repo.StageObjectLink(name, Owner, s);
        }

        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(reference, m, qty, null, null) }, NoValues, NoValues);
        return Live(name).Single();
    }

    private List<int> Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name).Select(i => i.Id).ToList();

    private int? LinkOf(int objectId)
        => _db.Repo.GetSubjectLinks(new[] { objectId }).TryGetValue(objectId, out var map) && map.TryGetValue(Owner, out var s)
            ? s
            : null;

    private int LastUserOperation()
        => Convert.ToInt32(_db.Repo.Query("SELECT TOP 1 [ID] FROM [Операции] WHERE [Создание] = 0 ORDER BY [ID] DESC",
            Array.Empty<object?>()).Rows[0][0]);

    private string ExpectedQuestion(string subject) => SubjectLink.TransferQuestion(subject, null);

    // ================= а) дерево =================

    [Fact]
    public void а_Ссылка_в_дереве_объектов_и_субъектов()
        => UiThread.Run(() =>
        {
            var dialog = new Dialog();
            var vm = new ReferenceNavViewModel(_db.Repo, dialog, new Shell(), Objects, Objects, () => null!) { OpensAsPage = true };
            vm.Load();
            Assert.True(vm.IsObjectsSection);

            // Корень – можно: столбец справочника объектов, связь у объекта.
            vm.Selected = vm.Roots[0];
            // Список «+»: в корне текстовое и ссылка доступны, числовое – притушено (10.10.2026).
            Assert.True(vm.CanAddBranch);
            Assert.True(vm.CanAddLinkBranch);
            Assert.False(vm.CanAddNumericBranch);
            vm.AddLinkBranchCommand.Execute(null);
            Assert.True(vm.IsEditingName, "ввод имени ссылки в корне не открылся");
            vm.Selected!.EditingName = Owner;
            vm.CommitEditByKeyboard();
            vm.SaveCommand.Execute(null);
            Assert.Contains(Owner, _db.Repo.GetObjectLinkFields());
            vm.Load();
            Assert.Equal(Owner + SubjectLink.Mark, Find(vm.Roots, Owner)!.NavCaption);

            // Под ссылкой ветви нет.
            vm.Selected = Find(vm.Roots, Owner);
            Assert.False(vm.CanAddBranch);
            Assert.False(vm.CanAddNumericBranch);
            Assert.False(vm.CanAddLinkBranch);

            // Под «Названием» – все три.
            vm.Selected = Find(vm.Roots, "Название");
            Assert.True(vm.CanAddBranch && vm.CanAddNumericBranch && vm.CanAddLinkBranch);

            // Зависимая ветвь «Названия» – можно: ключ субъекта в записи допсправочника.
            vm.Selected = Find(vm.Roots, "Название");
            vm.AddLinkBranchCommand.Execute(null);
            vm.Selected!.EditingName = "Поставщик";
            vm.CommitEditByKeyboard();
            vm.SaveCommand.Execute(null);
            var sub = _db.Repo.FindExtraReference(Objects, "Название")!.TableName;
            Assert.Contains("Поставщик", _db.Repo.GetLinkColumnNames(sub));
            Assert.DoesNotContain("Поставщик", _db.Repo.GetObjectLinkFields());   // в действиях – только верхний уровень

            // С 02.12.2026 создание ссылки запрещено; механизм чтения прежних ссылок сохранён.
            var subjects = new ReferenceNavViewModel(_db.Repo, dialog, new Shell(), "Справочник субъектов", "Справочник субъектов", () => null!)
            {
                OpensAsPage = true
            };
            subjects.Load();
            subjects.Selected = subjects.Roots[0];
            Assert.False(subjects.CanAddLinkBranch);
            subjects.AddLinkBranchCommand.Execute(null);
            Assert.False(subjects.IsEditingName);
            Assert.False(subjects.HasPendingChanges);
            Assert.DoesNotContain("Связь", _db.Repo.GetLinkColumnNames("Справочник субъектов"));
            _db.Repo.AddLinkColumn("Справочник субъектов", "Связь");
            subjects.Load();
            Assert.True(Find(subjects.Roots, "Связь")!.NavLink);
            subjects.Selected = Find(subjects.Roots, "Имя");
            Assert.False(subjects.CanAddNumericBranch);
        });

    // ================= б) зависимая ветвь – ключ в записи, имя на экране =================

    [Fact]
    public void б_Зависимая_ветвь_хранит_ключ_показывает_имя()
        => UiThread.Run(() =>
        {
            CatalogRef("Сахар");
            var petrov = _db.AddSubject("Петров", 1);
            var link = _db.Repo.CreateExtraReference(Objects, "Название");
            _db.Repo.AddLinkColumn(link.TableName, "Поставщик");

            var dialog = new Dialog();
            var vm = ReferenceTableViewModel.ForExtra("Допсправочник: Название",
                new ReferenceTableOptions { TableName = link.TableName, IdColumn = "ID", UniqueColumn = "Название" },
                _db.Repo, dialog, new Shell(), 2);
            vm.Load();
            Assert.True(vm.IsLinkField("Поставщик"));
            Assert.True(vm.HasLinkFields);

            var fields = vm.BuildFields(null);
            fields.First(f => f.Name == "Название").Value = "Сахар";
            var supplier = fields.First(f => f.Name == "Поставщик");
            Assert.Contains("Петров", supplier.Suggestions!);

            supplier.Value = "Никто такой";
            Assert.False(vm.SaveRecord(null, fields));
            Assert.Contains(SubjectLink.UnknownSubject("Никто такой"), dialog.Messages);

            supplier.Value = "петров";   // регистр не важен
            Assert.True(vm.SaveRecord(null, fields), string.Join(" | ", dialog.Messages));
            var stored = _db.Repo.Query($"SELECT [Поставщик] FROM [{link.TableName}]", Array.Empty<object?>()).Rows[0][0];
            Assert.Equal(petrov, Convert.ToInt32(stored));

            vm.Load();
            var row = vm.View!.Cast<System.Data.DataRowView>().Single();
            Assert.Equal("Петров", vm.LinkText(row["Поставщик"]));
            Assert.Equal("Петров", vm.BuildFields(row).First(f => f.Name == "Поставщик").Value);

            // Связанного так субъекта удалить нельзя.
            Assert.True(_db.Repo.CountReferences(new ReferenceTableOptions
            {
                TableName = "Справочник субъектов", IdColumn = "ID", UniqueColumn = "Имя",
                ReferencedByTable = "Объекты", ReferencedByColumn = "Субъект"
            }, petrov) > 0);
        });

    // ================= в) верхний уровень: запись и перенос =================

    [Fact]
    public void в_Связь_у_объекта_переносится_по_правилам()
    {
        _db.Repo.AddLinkColumn(Objects, Owner);
        var ivanov = _db.AddSubject("Иванов", 0);

        // Выбор окна – без вопроса.
        var table = Add("Стол", 5, ivanov);
        Assert.Equal(ivanov, LinkOf(table));
        Assert.Empty(_questions);

        // Изъятие части – служебное продолжение: остаток несёт связь молча; удалённой части итога нет – вопроса нет.
        var m = Moment();
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(table, false, 2, null, null) }, m, m, null, NoValues, NoValues);
        var rest = Live("Стол").Single();
        Assert.NotEqual(table, rest);
        Assert.Equal(ivanov, LinkOf(rest));
        Assert.Empty(_questions);

        // Одинаковые связи соединяются без вопроса.
        Add("Стол", 1, ivanov);
        var merged = Live("Стол").Single();
        Assert.Equal(ivanov, LinkOf(merged));
        Assert.Empty(_questions);

        // Пользовательское «Изменить» с одноимённым итогом – вопрос; «Нет» – связь не переносится.
        _answer = false;
        m = Moment();
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(merged, 4, null, null, WorkTime: 1) }, m, m, null, NoValues, NoValues, NoValues);
        Assert.Equal(new[] { ExpectedQuestion("Иванов") }, _questions);
        var modified = Live("Стол").Single();
        Assert.Null(LinkOf(modified));

        // «Отменить» – прежний объект возвращается со своей связью.
        _db.Repo.UndoOperation(LastUserOperation(), null, NoValues);
        var back = Live("Стол").Single();
        Assert.Equal(merged, back);
        Assert.Equal(ivanov, LinkOf(back));

        // «Да» – переносится.
        _answer = true;
        _questions.Clear();
        m = Moment();
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(back, 4, null, null, WorkTime: 1) }, m, m, null, NoValues, NoValues, NoValues);
        Assert.Single(_questions);
        Assert.Equal(ivanov, LinkOf(Live("Стол").Single()));

        // Новое название – одноимённого итога нет: вопроса нет, связи нет.
        _questions.Clear();
        m = Moment();
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(Live("Стол").Single(), 4, null, null, "Стол дубовый") },
            m, m, null, NoValues, NoValues, NoValues);
        Assert.Empty(_questions);
        Assert.Null(LinkOf(Live("Стол дубовый").Single()));

        // Связанного субъекта удалить нельзя.
        Assert.True(_db.Repo.CountReferences(new ReferenceTableOptions
        {
            TableName = "Справочник субъектов", IdColumn = "ID", UniqueColumn = "Имя",
            ReferencedByTable = "Объекты", ReferencedByColumn = "Субъект"
        }, ivanov) > 0);
    }

    // ================= г) окно «Изменить» =================

    [Fact]
    public void г_Изменить_показывает_и_меняет_связь()
    {
        _db.Repo.AddLinkColumn(Objects, Owner);
        var ivanov = _db.AddSubject("Иванов", 0);
        var petrov = _db.AddSubject("Петров", 1);
        var lamp = Add("Лампа", 2, ivanov);

        var dialog = new Dialog();
        var w = new ModifyOperationViewModel(_db.Repo, new State { CurrentSubjectId = _db.Me }, dialog, new Shell(), new[] { lamp });
        Assert.True(w.Load(), string.Join(" | ", dialog.Messages));
        var before = w.BeforeRows[0].CatalogProps.First(f => f.Name == Owner);
        Assert.Equal("Иванов", before.Value);
        Assert.True(before.IsReadOnly);
        var after = w.AfterRows[0].CatalogProps.First(f => f.Name == Owner);
        Assert.Equal("Иванов", after.Value);
        Assert.False(after.IsReadOnly);
        Assert.Contains("Петров", after.Suggestions!);
        // Только выбор из списка (вписать нового нельзя): вид поля «LinkChoice», первый пункт – «(без связи)».
        Assert.True(after.IsLinkChoice);
        Assert.True(after.IsChooser);
        Assert.Equal(SubjectLink.NoLink, after.Suggestions![0]);

        // Неизвестное имя – отказ, объект на месте.
        after.Value = "Сидоров";
        Assert.False(w.TryCommit());
        Assert.Contains(dialog.Messages, msg => msg.Contains(SubjectLink.UnknownSubject("Сидоров"), StringComparison.Ordinal));
        Assert.Contains(lamp, _db.LiveObjectIds());

        // Другой субъект – записывается без вопроса.
        after.Value = "Петров";
        w.AfterRows[0].NameField.Value = "Лампа";
        Assert.True(w.TryCommit(), string.Join(" | ", dialog.Messages));
        Assert.Empty(_questions);
        Assert.Equal(petrov, LinkOf(Live("Лампа").Single()));
    }

    // ================= е) отчёт: раздел «Связанные» =================

    [Fact]
    public void Таблица_изменения_позволяет_выбрать_субъекта_и_сохранить_связь()
        => UiThread.Run(() =>
        {
            _db.Repo.AddLinkColumn(Objects, Owner);
            var ivanov = _db.AddSubject("Иванов", 0);
            var petrov = _db.AddSubject("Петров", 1);
            var lamp = Add("Лампа", 2, ivanov);
            var dialog = new Dialog();
            var vm = new ModifyOperationViewModel(_db.Repo, new State { CurrentSubjectId = _db.Me }, dialog, new Shell(), new[] { lamp });
            Assert.True(vm.Load());
            vm.RowsIsFormMode = false;
            vm.ActiveTab = 1;
            var view = new AL.Views.ModifyOperationView { DataContext = vm };
            var window = new System.Windows.Window { Content = view, Width = 1400, Height = 800,
                ShowActivated = false, ShowInTaskbar = false, Left = -10000, Top = -10000 };
            var previous = SubjectSelection.Show;
            try
            {
                window.Show(); UiThread.DoEvents();
                var grid = (System.Windows.Controls.DataGrid)view.FindName("AfterGrid");
                var column = grid.Columns.Single(c => Equals(c.Header, Lang.Field(Owner)));
                grid.ScrollIntoView(grid.Items[0], column); UiThread.DoEvents();
                var cell = column.GetCellContent(grid.Items[0]);
                var combo = Assert.Single(UiThread.Find<System.Windows.Controls.ComboBox>(cell!));
                Assert.Contains("Петров", combo.Items.Cast<string>());
                combo.SelectedItem = "Петров"; UiThread.DoEvents();
                var field = vm.AfterRows[0].CatalogProps.Single(f => f.Name == Owner);
                Assert.Equal("Петров", field.Value);
                SubjectSelection.Show = f => { Assert.Same(field, f); f.Value = "Иванов"; };
                UiThread.Find<System.Windows.Controls.Button>(cell!).Single(b => b.Name == "BrowseSubjects")
                    .RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Assert.Equal("Иванов", field.Value);
                SubjectSelection.Show = f => f.Value = "Петров";
                UiThread.Find<System.Windows.Controls.Button>(cell!).Single(b => b.Name == "BrowseSubjects")
                    .RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Assert.True(vm.TryCommit(), string.Join(" | ", dialog.Messages));
                Assert.Equal(petrov, LinkOf(Live("Лампа").Single()));
            }
            finally { SubjectSelection.Show = previous; window.Close(); }
        });

    [Fact]
    public void Таблица_объектов_не_показывает_служебный_признак_связи()
        => UiThread.Run(() =>
        {
            Add("Стул", 1);
            using var host = new MainHost(_db);
            var chooser = ((OperationsViewModel)host.Main.Nodes[0]).Objects;
            var list = (CurrentObjectsViewModel)chooser.Entries.First(e => e.Number == 1).Target!;
            list.Activate(); list.Load();
            var view = new AL.Views.CurrentObjectsView { DataContext = list };
            var grid = (System.Windows.Controls.DataGrid)view.FindName("Grid");
            // Настоящий обработчик генерации столбцов, без изменения рабочего профиля.
            var table = list.View!.Table!;
            var args = new System.Windows.Controls.DataGridAutoGeneratingColumnEventArgs(
                CurrentObjectsViewModel.LinkedStatusColumn, typeof(bool),
                new System.Windows.Controls.DataGridCheckBoxColumn());
            grid.ItemsSource = list.View;
            typeof(AL.Views.CurrentObjectsView).GetMethod("OnAutoGeneratingColumn",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(view, new object[] { grid, args });
            Assert.True(ServiceColumn.Is(table.Columns[CurrentObjectsViewModel.LinkedStatusColumn]));
            Assert.True(args.Cancel);
        });

    [Fact]
    public void е_Отчёт_по_связанному_субъекту()
    {
        _db.Repo.AddLinkColumn(Objects, Owner);
        var ivanov = _db.AddSubject("Иванов", 0);
        var petrov = _db.AddSubject("Петров", 1);
        Add("Стол", 2, ivanov);
        Add("Стул", 3, petrov);
        Add("Табурет", 1);

        var byName = new CharacteristicKey("Объект", "Название");
        var linked = new CharacteristicKey(CharacteristicKey.LinkedCategoryOf(Owner), "Имя");
        var data = _db.Repo.GetBalanceData(new[] { _db.Me }, DateTime.Now.AddDays(1), new[] { byName, linked }, planned: null);
        var key = CharacteristicKey.ColumnKey(linked.Category, linked.Name);
        Assert.Equal("Связанный (Хозяин): Имя", key);
        var map = data.Rows.Cast<System.Data.DataRow>()
            .GroupBy(r => r[CharacteristicKey.ColumnKey("Объект", "Название")]?.ToString()?.Trim())
            .ToDictionary(g => g.Key!, g => g.Select(r => r[key]?.ToString()).Distinct().Single());
        Assert.Equal("Иванов", map["Стол"]);
        Assert.Equal("Петров", map["Стул"]);
        Assert.Equal(string.Empty, map["Табурет"]);
    }

    /// <summary>
    /// ТЕСТ 234 (решение пользователя, 12.10.2026): ссылка в «Свойства → Объекты» – связанный ОБЪЕКТ (сам объект, у которого
    /// есть связь: «Кабачок»), в «Отношениях» – связанный субъект («Жена»). Прежде уровень «Объект: Хозяин» читал пустой столбец
    /// справочника (связь корня лежит в «Связях с субъектами»), и все строки уходили в «(н/з)». Без связи – пусто.
    /// </summary>
    [Fact]
    public void е3_Тест234_ссылка_в_Объектах_даёт_связанный_объект()
    {
        _db.Repo.AddLinkColumn(Objects, Owner);
        var wife = _db.AddSubject("Жена", 0);
        var petrov = _db.AddSubject("Петров", 1);
        Add("Кабачок", 2, wife);
        Add("Стул", 3, petrov);
        Add("Табурет", 1);

        var byName = new CharacteristicKey("Объект", "Название");
        var asObject = new CharacteristicKey("Объект", Owner);
        var asSubject = new CharacteristicKey(CharacteristicKey.LinkedCategoryOf(Owner), "Имя");
        var data = _db.Repo.GetBalanceData(new[] { _db.Me }, DateTime.Now.AddDays(1), new[] { byName, asObject, asSubject }, planned: null);
        var objectKey = CharacteristicKey.ColumnKey(asObject.Category, asObject.Name);
        var subjectKey = CharacteristicKey.ColumnKey(asSubject.Category, asSubject.Name);
        var map = data.Rows.Cast<System.Data.DataRow>()
            .GroupBy(r => r[CharacteristicKey.ColumnKey("Объект", "Название")]?.ToString()?.Trim())
            .ToDictionary(g => g.Key!, g => g.Select(r => (r[objectKey]?.ToString(), r[subjectKey]?.ToString())).Distinct().Single());

        // С 02.12.2026 ссылочные поля отчёта содержат имена субъектов; без связи — пустое значение.
        Assert.Equal(("Жена", "Жена"), map["Кабачок"]);
        Assert.Equal(("Петров", "Петров"), map["Стул"]);
        Assert.Equal((string.Empty, string.Empty), map["Табурет"]);
        _db.AddSubject("Не использован", 1);
        Assert.Equal(new[] { "Жена", "Петров" }, _db.Repo.GetLinkSubjectNames(Objects, Owner));
        UiThread.Run(() =>
        {
            var tree = new ReferenceNavViewModel(_db.Repo, new Dialog(), new Shell(), Objects, Objects, () => null!) { ForReport = true };
            tree.Load(); tree.Selected = Find(tree.Roots, Owner);
            Assert.Equal(new[] { "Жена", "Петров" }, tree.NodeValues);
        });
        foreach (var linkedOnly in new[] { false, true })
        {
            var filtered = _db.Repo.GetBalanceData(new[] { _db.Me }, DateTime.Now.AddDays(1), new[] { byName }, planned: null, subjectLink: linkedOnly);
            var names = filtered.Rows.Cast<System.Data.DataRow>().Select(r => r[CharacteristicKey.ColumnKey("Объект", "Название")]?.ToString()).Distinct().OrderBy(n => n).ToArray();
            Assert.Equal(linkedOnly ? new[] { "Кабачок", "Стул" } : new[] { "Табурет" }, names);
        }
    }

    [Fact]
    public void е2_Отношения_Связанные_Орудия_Предметы()
        => UiThread.Run(() =>
        {
            // «Связанные» – по разделу на ссылку (10.10.2026), за ними «Орудия (труд)» и «Предметы (труд)» (решения пользователя, 14.10.2026).
            _db.Repo.AddLinkColumn(Objects, Owner);
            _db.Repo.AddLinkColumn(Objects, "Опекун");
            var dialog = new Dialog();
            var setup = new BalanceReportSetupViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog,
                new MainHost.ShellStub());
            setup.Page = 2;
            var relations = setup.ShownTrees.Single(t => t.Header == "Отношения");
            var top = Assert.Single(relations.Combined!.TreeRoots);
            Assert.Equal(new[]
                {
                    "Отправители (приход)", "Получатели (расход)", "Потребители (расход)",
                    "Связанные (Хозяин**)", "Связанные (Опекун**)", "Орудия (труд)", "Предметы (труд)"
                },
                top.Children.Select(c => c.NavCaption).ToArray());

            // «Орудия» и «Предметы» – объект, «Название»; с 18.10.2026 ветви «Свои», «Работники», «Вещи» (тест 355).

            Assert.Equal(new[] { "Типаж" }, top.Children[5].Children.Select(c => c.Name).ToArray());   // только «Типаж», ветвей групп нет (19.10.2026)

            Assert.Equal(new[] { "Типаж" }, top.Children[6].Children.Select(c => c.Name).ToArray());   // только «Типаж», ветвей групп нет (19.10.2026)

            // Поле «Имя» из раздела «Связанные (Опекун**)» – своей категорией.
            setup.Chosen.Clear();
            setup.ShownTree = relations;
            relations.Combined!.Select(top.Children[4]);
            setup.AddCharacteristicCommand.Execute(null);
            Assert.True(setup.Chosen.Any(c => c.Category == "Связанный (Опекун)" && c.Name == "Имя"),
                string.Join(" | ", dialog.Messages) + " ‖ выбрано: " + string.Join(", ", setup.Chosen.Select(c => c.Category + ":" + c.Name)));

            // Ветвь раздела «Орудия (труд)» – своей категорией «Орудие».
            setup.Chosen.Clear();
            setup.ShownTree = relations;
            relations.Combined!.Select(top.Children[5]);
            setup.AddCharacteristicCommand.Execute(null);
            Assert.True(setup.Chosen.Any(c => c.Category == "Орудие" && c.Name == "Название"),
                string.Join(" | ", dialog.Messages) + " ‖ выбрано: " + string.Join(", ", setup.Chosen.Select(c => c.Category + ":" + c.Name)));

            // Ветвь раздела «Предметы (труд)» – «Название» категорией «Предмет».
            relations.Combined!.Select(top.Children[6]);
            setup.AddCharacteristicCommand.Execute(null);
            Assert.True(setup.Chosen.Any(c => c.Category == "Предмет" && c.Name == "Название"),
                string.Join(" | ", dialog.Messages) + " ‖ выбрано: " + string.Join(", ", setup.Chosen.Select(c => c.Category + ":" + c.Name)));
            Assert.Empty(dialog.Messages);
        });

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Разные_ссылки_при_добавлении_и_получении_остаются_раздельно(bool receive, bool noLink)
    {
        _db.Repo.AddLinkColumn(Objects, Owner);
        var ivanov = _db.AddSubject("Иванов", 0);
        var petrov = _db.AddSubject("Петров", 1);
        Add("Яблоко", 2, ivanov);
        var m = Moment();
        _db.Repo.StageObjectLink("Яблоко", Owner, noLink ? null : petrov);
        if (receive)
            _db.Repo.ReceiveObjects(_db.Me, petrov,
                new[] { new PlannedExchangeItem("Яблоко", Measures.Qty.Code, 1m) },
                new ExchangeSideInput(m, m, null, NoValues, NoValues, NoValues));
        else
            _db.Repo.AddObjectsWithMerge(_db.Me, null, m,
                new[] { new ObjectAddData(CatalogRef("Яблоко"), m, 1, null, null) }, NoValues, NoValues);
        var objects = Live("Яблоко");
        Assert.Equal(2, objects.Count);
        Assert.Contains(objects, id => LinkOf(id) == ivanov);
        Assert.Contains(objects, id => LinkOf(id) == (noLink ? null : petrov));
        Assert.Empty(_questions);
    }

    [Fact]
    public void Добавить_по_образцу_с_другой_ссылкой_не_спрашивает_и_не_соединяет()
        => UiThread.Run(() =>
        {
            _db.Repo.AddLinkColumn(Objects, Owner);
            var first = _db.AddSubject("Первый", 0);
            var second = _db.AddSubject("Второй", 1);
            Add("Малина", 2, first);
            var dialog = new Dialog();
            var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, dialog, new Shell());
            catalog.Load();
            var sample = catalog.View!.Cast<System.Data.DataRowView>().Single(r => r["Название"].ToString() == "Малина");
            var add = new AddOperationViewModel(catalog, _db.Repo, new State { CurrentSubjectId = _db.Me }, dialog, new Shell());
            var fields = add.BuildOperationFieldsFor(sample);
            fields.Single(f => f.Name == "Количество").Value = "3";
            fields.Single(f => f.Name == Owner).Value = "Второй";
            Assert.True(add.CommitObjects(new[] { ((IReadOnlyList<FieldEntry>)fields, (System.Data.DataRowView?)sample) }, add.BuildOperationLevelFields()),
                string.Join(" | ", dialog.Messages));
            Assert.Empty(dialog.Messages);
            var objects = Live("Малина");
            Assert.Equal(2, objects.Count);
            Assert.Contains(objects, id => LinkOf(id) == first && _db.Repo.GetObjectsInfo(new[] { id }).Single().Quantity == 2);
            Assert.Contains(objects, id => LinkOf(id) == second && _db.Repo.GetObjectsInfo(new[] { id }).Single().Quantity == 3);
        });

    [Fact]
    public void Фильтр_Сс_обновляется_после_изменения_полей_и_отбирает_связанные_объекты()
        => UiThread.Run(() =>
        {
            var linked = Add("Стул", 2);
            var free = Add("Табурет", 1);
            using var host = new MainHost(_db);
            var chooser = ((OperationsViewModel)host.Main.Nodes[0]).Objects;
            var list = (CurrentObjectsViewModel)chooser.Entries.First(e => e.Number == 1).Target!;
            host.Main.Navigate(list);
            list.Activate();
            Assert.False(list.ShowsSubjectLinkFilter);
            _db.Repo.AddLinkColumn(Objects, Owner);
            var person = _db.AddSubject("Иванов", 0);
            _db.Repo.InsertReturningId(SubjectLink.Table, new Dictionary<string, object?>
                { [SubjectLink.Property] = SubjectLink.RootKey(Owner), [SubjectLink.Object] = linked, [SubjectLink.Subject] = person });
            list.Load();
            Assert.True(list.ShowsSubjectLinkFilter);
            Assert.Null(list.FilterSubjectLink);
            Assert.Equal(2, list.View!.Count);
            Assert.True((bool)list.View.Cast<System.Data.DataRowView>().Single(r => Convert.ToInt32(r["ID"]) == linked)[CurrentObjectsViewModel.LinkedStatusColumn]);
            Assert.True(ServiceColumn.Is(list.View.Table!.Columns[CurrentObjectsViewModel.LinkedStatusColumn]));
            var row = list.View.Cast<System.Data.DataRowView>().Single(r => Convert.ToInt32(r["ID"]) == linked);
            var view = new AL.Views.CurrentObjectsView();
            var badge = new System.Windows.Controls.ContentControl { Content = row,
                ContentTemplate = (System.Windows.DataTemplate)view.Resources["ObjectIconBadges"] };
            var window = new System.Windows.Window { Content = badge, Width = 100, Height = 100, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            try
            {
                window.Show(); UiThread.DoEvents();
                var mark = Assert.Single(UiThread.Find<System.Windows.Controls.Border>(badge), b => b.IsVisible
                    && b.HorizontalAlignment == System.Windows.HorizontalAlignment.Left && b.VerticalAlignment == System.Windows.VerticalAlignment.Top);
                Assert.Contains(UiThread.Find<System.Windows.Controls.ContentPresenter>(mark), p =>
                    ReferenceEquals(p.ContentTemplate, System.Windows.Application.Current.FindResource("SubjectLinkIcon.True")));
            }
            finally { window.Close(); }
            list.FilterSubjectLink = true;
            Assert.Equal(linked, Convert.ToInt32(Assert.Single(list.View.Cast<System.Data.DataRowView>())["ID"]));
            list.FilterSubjectLink = false;
            Assert.Equal(free, Convert.ToInt32(Assert.Single(list.View.Cast<System.Data.DataRowView>())["ID"]));
            _db.Repo.DropColumn(new ReferenceTableOptions { TableName = Objects, IdColumn = "ID", UniqueColumn = "Название" }, Owner);
            list.Load();
            Assert.False(list.ShowsSubjectLinkFilter);
            Assert.Null(list.FilterSubjectLink);
            Assert.Equal(2, list.View.Count);
        });

    // ================= з) «Добавить»: список субъектов не пуст, выбор записывается =================

    [Fact]
    public void з_Добавить_выбор_субъекта_из_списка()
    {
        _db.Repo.AddLinkColumn(Objects, Owner);
        var ivanov = _db.AddSubject("Иванов", 0);
        _db.AddSubject("Петров", 1);
        var dialog = new Dialog();
        var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, dialog, shell: null!);
        catalog.Load();
        var w = new AddOperationViewModel(catalog, _db.Repo, new State { CurrentSubjectId = _db.Me }, dialog, new Shell());
        var level = w.BuildOperationLevelFields();
        var tab = w.BuildOperationFieldsFor(null);
        var link = tab.Single(f => f.Name == Owner);
        Assert.True(link.IsLinkChoice);
        // Замечание пользователя (10.10.2026): «в списке никого нет» – «Добавить» заменял список значениями столбца справочника.
        Assert.Equal(new[] { SubjectLink.NoLink, "Иванов", "Петров" }, link.Suggestions!.Where(s => s is "Иванов" or "Петров" || s == SubjectLink.NoLink));

        tab.Single(f => f.Name == "Название").Value = "Кресло";
        tab.Single(f => f.Name == "Количество").Value = "2";
        link.Value = "Иванов";
        Assert.True(w.CommitObjects(new[] { ((IReadOnlyList<FieldEntry>)tab, (System.Data.DataRowView?)null) }, level),
            string.Join(" | ", dialog.Messages));
        Assert.Equal(ivanov, LinkOf(Live("Кресло").Single()));
        Assert.Empty(_questions);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Добавить_обновляет_ссылки_после_изменения_дерева(bool existingName)
        => UiThread.Run(() =>
        {
            CatalogRef("Кресло");
            _db.AddSubject("Иванов", 0);
            var dialog = new Dialog();
            var shell = new MainHost.ShellStub();
            var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, dialog, shell);
            var add = new AddOperationViewModel(catalog, _db.Repo, new State { CurrentSubjectId = _db.Me }, dialog, shell);
            List<FieldEntry> Open()
            {
                List<FieldEntry>? fields = null;
                shell.Answer = content =>
                {
                    var panel = Assert.IsType<AL.Views.TabbedAddPanel>(content);
                    fields = ((System.Windows.Controls.DataGrid)panel.FindName("RecordGrid")).Items.Cast<FieldEntry>().ToList();
                    return false;
                };
                Assert.False(add.OpenAddPanel(existingName ? new[] { "Кресло" } : Array.Empty<string>()));
                return Assert.IsType<List<FieldEntry>>(fields);
            }

            Assert.DoesNotContain(Open(), f => f.Name == Owner);
            var tree = new ReferenceNavViewModel(_db.Repo, dialog, shell, Objects, Objects, () => catalog) { OpensAsPage = true };
            tree.Load();
            tree.Selected = tree.Roots[0];
            tree.AddLinkBranchCommand.Execute(null);
            tree.Selected!.EditingName = Owner;
            tree.CommitEditByKeyboard();
            tree.SaveCommand.Execute(null);

            var link = Assert.Single(Open(), f => f.Name == Owner);
            Assert.True(link.IsLinkChoice);
            Assert.False(link.IsReadOnly); // связь принадлежит объекту, в том числе с существующим названием
            Assert.Contains("Иванов", link.Suggestions!);
            _db.AddSubject("Петров", 1);
            Assert.Contains("Петров", Assert.Single(Open(), f => f.Name == Owner).Suggestions!);

            var options = new ReferenceTableOptions { TableName = Objects, IdColumn = "ID", UniqueColumn = "Название" };
            _db.Repo.RenameColumn(options, Owner, "Владелец");
            var renamed = Open();
            Assert.DoesNotContain(renamed, f => f.Name == Owner);
            Assert.True(Assert.Single(renamed, f => f.Name == "Владелец").IsLinkChoice);
            _db.Repo.DropColumn(options, "Владелец");
            Assert.DoesNotContain(Open(), f => f.Name is "Владелец" or Owner);
        });

    // ================= д) списки объектов =================

    [Fact]
    public void д_Списки_показывают_имя_связанного_субъекта()
    {
        _db.Repo.AddLinkColumn(Objects, Owner);
        var ivanov = _db.AddSubject("Иванов", 0);
        var chair = Add("Стул", 3, ivanov);
        Add("Табурет", 1);

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = ((OperationsViewModel)host.Main.Nodes[0]).Objects;
            var list = (CurrentObjectsViewModel)chooser.Entries.First(e => e.Number == 1).Target!;
            host.Main.Navigate(list);
            list.Activate();
            var rows = list.View!.Cast<System.Data.DataRowView>().ToList();
            Assert.True(rows[0].Row.Table.Columns.Contains(Owner), "в списке нет столбца ссылки");
            Assert.Equal("Иванов", rows.Single(r => Convert.ToInt32(r["ID"]) == chair)[Owner]);
            Assert.True(rows.Single(r => Convert.ToInt32(r["ID"]) != chair)[Owner] is DBNull);
        });
    }
}
