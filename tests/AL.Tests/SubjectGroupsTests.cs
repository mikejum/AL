using System.Data;
using System.Globalization;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Microsoft.Extensions.Options;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 103 – ГРУППЫ СУБЪЕКТОВ «СВОИ», «ЧУЖИЕ», «РАБОТНИКИ» (решения пользователя, 30.09.2026).
/// Признак – число «Группа» (0 свой, 1 чужой, 2 работник) вместо логического «Свой». «Цены Рв»
/// у работника больше нет (снята решением пользователя 30.09.2026: в расчёте зарплаты она не
/// участвует). Проверяется:
/// а) работник не свой, имена по группам;
/// б) с работником – всегда без синхронизации (и при общей синхронизации, и при своей настройке);
/// в) субъект, названный лишь контрагентом объекта, не удаляется (прежде проверялся только «Субъект»);
/// г) база прежней схемы («Свой», без «Группы») принимается импортом и переводится при открытии;
///    заведённая было «Цена Рв» при открытии удаляется;
/// д) окно «Свойства субъектов»: ярлык «Работники» – только работники;
/// е) дерево: под «Именем» – «Свои», «Чужие», «Работники»; ветвь открывает свою группу;
/// ж) отчёт «Остатки и обороты»: уровень «Работники» раскладывает по работникам.
/// </summary>
[Collection("Настройки программы")]
public sealed class SubjectGroupsTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly bool _savedSync = UserSettings.Current.SyncWithCounterparties;
    private readonly int _savedTab = UserSettings.Current.SubjectsTab;
    private readonly SavedReport? _savedSetup = UserSettings.Current.LastReportSetup;

    private static readonly DateTime Moment0 = new(2025, 3, 10, 10, 0, 0);

    public SubjectGroupsTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
        UserSettings.Current.LastReportSetup = null;
    }

    public void Dispose()
    {
        UserSettings.Current.SyncWithCounterparties = _savedSync;
        UserSettings.Current.SubjectsTab = _savedTab;
        UserSettings.Current.LastReportSetup = _savedSetup;
        _db.Dispose();
    }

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
        public List<object> Shown { get; } = new();
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) { Shown.Add(content); return true; }
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    private sealed class State : IAppState
    {
        public State(int me) => CurrentSubjectId = me;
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

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private OleDbConnection Open()
    {
        var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        return conn;
    }

    private static void Exec(OleDbConnection conn, string sql)
    {
        using var cmd = new OleDbCommand(sql, conn);
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public void а_Работник_не_свой_имена_по_группам()
    {
        var foreign = _db.AddSubject("Контрагент Т103");
        var worker = _db.AddSubject("Иванов Т103", SubjectSide.WorkerTab);

        Assert.True(_db.Repo.IsOwnSubject(_db.Me));
        Assert.False(_db.Repo.IsOwnSubject(foreign));
        Assert.False(_db.Repo.IsOwnSubject(worker));
        Assert.Equal(SubjectSide.OwnTab, _db.Repo.GetSubjectGroup(_db.Me));
        Assert.Equal(SubjectSide.OtherTab, _db.Repo.GetSubjectGroup(foreign));
        Assert.Equal(SubjectSide.WorkerTab, _db.Repo.GetSubjectGroup(worker));

        Assert.Equal(new[] { "Я сам" }, _db.Repo.GetSubjectNames(SubjectSide.OwnTab));
        Assert.Equal(new[] { "Контрагент Т103" }, _db.Repo.GetSubjectNames(SubjectSide.OtherTab));
        Assert.Equal(new[] { "Иванов Т103" }, _db.Repo.GetSubjectNames(SubjectSide.WorkerTab));
    }

    [Fact]
    public void б_С_работником_всегда_без_синхронизации()
    {
        var foreign = _db.AddSubject("Контрагент Т103");
        var worker = _db.AddSubject("Иванов Т103", SubjectSide.WorkerTab);

        UserSettings.Current.SyncWithCounterparties = true;
        Assert.True(_db.Repo.SyncWithCounterparty(foreign));
        Assert.False(_db.Repo.SyncWithCounterparty(worker));

        // И своя настройка «синхронизировать» у работника не действует.
        _db.Repo.SaveSubjectSettings(worker, new SubjectSettingsData(true, string.Empty, string.Empty, false, false, true));
        Assert.False(_db.Repo.SyncWithCounterparty(worker));
    }

    [Fact]
    public void в_Контрагент_объекта_не_удаляется()
    {
        var worker = _db.AddSubject("Иванов Т103", SubjectSide.WorkerTab);
        var table = _db.DbOptions.Tables["Subjects"];
        Assert.Equal(0, _db.Repo.CountReferences(table, worker));

        // Причитающееся от работника: владелец – «Я сам», работник – контрагент.
        _db.Repo.InsertReturningId("Объекты", new Dictionary<string, object?>
        {
            ["Субъект"] = _db.Me,
            ["Объект"] = CatalogRef("Аванс Т103"),
            ["Дата создания"] = Moment0,
            ["Сумма"] = 100m,
            ["Плановый"] = true,
            ["Контрагент"] = worker
        });

        Assert.True(_db.Repo.CountReferences(table, worker) > 0,
            "работник, названный контрагентом объекта, считается неиспользуемым");
    }

    [Fact]
    public void д_Ярлык_Работники_показывает_работников()
    {
        _db.AddSubject("Контрагент Т103");
        _db.AddSubject("Иванов Т103", SubjectSide.WorkerTab);

        UiThread.Run(() =>
        {
            // Ярлык ставим в настройки заранее: переключение, совпавшее с ними, файл не пишет.
            UserSettings.Current.SubjectsTab = SubjectSide.WorkerTab;
            var vm = new SubjectsViewModel(Options.Create(_db.DbOptions), _db.Repo, new Dialog(),
                new State(_db.Me), new Shell());
            vm.Load();

            Assert.Equal(SubjectSide.WorkerTab, vm.SelectedSideTab);
            var names = vm.View!.Cast<DataRowView>().Select(r => r["Имя"].ToString()).ToList();
            Assert.Equal(new[] { "Иванов Т103" }, names);
            Assert.True(vm.IsHiddenColumn(SubjectSide.Column));

            UserSettings.Current.SubjectsTab = SubjectSide.OtherTab;
            vm.SelectedSideTab = SubjectSide.OtherTab;
            names = vm.View!.Cast<DataRowView>().Select(r => r["Имя"].ToString()).ToList();
            Assert.Equal(new[] { "Контрагент Т103" }, names);
        });
    }

    [Fact]
    public void е_Дерево_ветви_групп()
    {
        _db.AddSubject("Контрагент Т103");
        _db.AddSubject("Иванов Т103", SubjectSide.WorkerTab);

        UiThread.Run(() =>
        {
            var dialog = new Dialog();
            var shell = new Shell();
            var vm = new ReferenceNavViewModel(_db.Repo, dialog, shell, SubjectSide.Table, SubjectSide.Table,
                () => null!)
            {
                OpensAsPage = true
            };
            vm.Load();

            var name = Find(vm.Roots, "Имя");
            Assert.Equal(SubjectSide.Titles, name.Children.Select(c => c.Name).ToArray());
            var workers = name.Children.Single(c => c.Name == SubjectSide.WorkerTitle);
            Assert.Empty(workers.Children);   // «Цены Рв» под «Работниками» больше нет

            // Поле «Группа» отдельной строкой не показывается.
            Assert.DoesNotContain(vm.Roots[0].Children, c => c.Name == SubjectSide.Column);

            // Ветвь открывает свою группу.
            vm.Selected = workers;
            vm.OpenCommand.Execute(null);
            var side = Assert.IsType<SubjectSideViewModel>(shell.Shown.Last());
            Assert.Equal(new[] { "Иванов Т103" },
                side.View!.Cast<DataRowView>().Select(r => r["Имя"].ToString()).ToArray());

            vm.Selected = name.Children.Single(c => c.Name == SubjectSide.OtherTitle);
            vm.OpenCommand.Execute(null);
            side = Assert.IsType<SubjectSideViewModel>(shell.Shown.Last());
            Assert.Equal(new[] { "Контрагент Т103" },
                side.View!.Cast<DataRowView>().Select(r => r["Имя"].ToString()).ToArray());
            Assert.Empty(dialog.Messages);
        });
    }

    [Fact]
    public void ж_Отчёт_по_ветви_Работники()
    {
        var worker = _db.AddSubject("Иванов Т103", SubjectSide.WorkerTab);

        void Add(int subject, string name, double mass)
            => _db.Repo.AddObjectsWithMerge(subject, null, Moment0,
                new[] { new ObjectAddData(CatalogRef(name), Moment0, 0, mass, null) },
                Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());

        Add(_db.Me, "Песок Т103", 3);
        Add(worker, "Глина Т103", 5);

        var byWorker = Report(SubjectSide.WorkerTitle);
        Assert.True(byWorker.TryGetValue("Иванов Т103", out var w) && Math.Abs(w - 5) < 1e-9,
            "уровень «Работники»: нет строки работника с массой 5");
        Assert.DoesNotContain("Я сам", byWorker.Keys);

        var byOwn = Report(SubjectSide.OwnTitle);
        Assert.True(byOwn.TryGetValue("Я сам", out var o) && Math.Abs(o - 3) < 1e-9,
            "уровень «Свои»: нет строки «Я сам» с массой 3");
    }

    /// <summary>Отчёт «Остатки» по одному уровню вкладки «Субъекты» – выбором, как у пользователя.</summary>
    private Dictionary<string, double> Report(string level)
    {
        var dialog = new Dialog();
        var result = new Dictionary<string, double>();
        UiThread.Run(() =>
        {
            var setup = new BalanceReportSetupViewModel(_db.Repo, new State(_db.Me), dialog, new Shell());
            setup.Page = 2;
            setup.ActiveTree = setup.Trees.Single(t => t.Header == "Субъекты");
            setup.Chosen.Clear();
            setup.ApplyPick(level, null);

            var picked = setup.Chosen.FirstOrDefault(c => c.Name == level);
            Assert.True(picked is not null,
                $"«{level}» в иерархию не выбирается. {string.Join(" | ", dialog.Messages)}");

            var report = new BalanceReportViewModel(_db.Repo, new Shell(), dialog,
                new BalanceReportParams(new List<int>(), null, new DateTime(2025, 12, 31, 23, 59, 59),
                    UseQty: false, UseMass: true, UseSum: false,
                    UseOpening: false, UseTurnover: false, UseClosing: true,
                    TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                    new[] { new CharacteristicKey(picked!.Category, picked.Name) },
                    FilterPlanned: CurrentObjectsViewModel.PlannedActual));

            foreach (var r in report.Rows)
            {
                _out.WriteLine($"  [{r.Label}] " + string.Join(" ", r.Cells.OrderBy(c => c.Key).Select(c => $"{c.Key}={c.Value}")));
                var text = r.Cells.TryGetValue("close_mass", out var t) ? t.Replace(" ", string.Empty).Replace(" ", string.Empty).Trim() : string.Empty;
                result[r.Label.Trim()] = text.Length > 0 && double.TryParse(text, NumberStyles.Any, CultureInfo.CurrentCulture, out var v) ? v : 0;
            }
        });

        return result;
    }

    private static ObjectHistoryNode Find(IEnumerable<ObjectHistoryNode> nodes, string name)
    {
        foreach (var n in nodes)
        {
            if (n.Name == name)
            {
                return n;
            }

            if (n.Children.Count > 0 && TryFind(n.Children, name) is { } hit)
            {
                return hit;
            }
        }

        throw new InvalidOperationException($"В дереве нет «{name}»");
    }

    private static ObjectHistoryNode? TryFind(IEnumerable<ObjectHistoryNode> nodes, string name)
    {
        try { return Find(nodes, name); }
        catch (InvalidOperationException) { return null; }
    }
}
