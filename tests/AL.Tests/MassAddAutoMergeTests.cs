using System.ComponentModel;
using System.Data;
using System.Globalization;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ ПОЛЬЗОВАТЕЛЯ № 71 по его нумерации (25.09.2026; в проекте № 71 уже занят – здесь № 91).
/// Тема: «Добавить», авто-соединение. Сто объектов добавляются одним действием, затем ещё сто
/// одноимённых – тоже одним. После второго добавления: Система не падает, каждый объект
/// авто-соединяется со своим тёзкой; в «Операциях» у второго добавления – одна пользовательская
/// операция и сто служебных (авто-соединение, 20). Добавление – через окно «Добавить» (сто вкладок),
/// как его проходит пользователь.
/// </summary>
public sealed class MassAddAutoMergeTests : IDisposable
{
    private const int Count = 100;

    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;

    public MassAddAutoMergeTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

    // ---------------- заглушки окружения окна ----------------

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
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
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

    private readonly Dialog _dialog = new();
    private readonly Shell _shell = new();

    // ---------------- данные ----------------

    private static string NameOf(int i) => $"Объект {i:000}";

    private List<int> Ints(string sql, params object[] args)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand(sql, conn);
        foreach (var a in args)
        {
            cmd.Parameters.AddWithValue("?", a);
        }

        using var r = cmd.ExecuteReader();
        var list = new List<int>();
        while (r.Read())
        {
            list.Add(r[0] is DBNull ? 0 : Convert.ToInt32(r[0]));
        }

        return list;
    }

    private int LastBlock() => Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single();

    private static FieldEntry Named(IEnumerable<FieldEntry> fields, string name) => fields.First(f => f.Name == name);

    /// <summary>
    /// «Добавить» через окно одним действием: сто вкладок, у i-й – «Объект i» в количестве i.
    /// Известное название берёт вкладку по строке справочника, новое – пустую вкладку.
    /// </summary>
    private void AddAllViaWindow()
    {
        var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, _dialog, shell: null!);
        catalog.Load();
        var w = new AddOperationViewModel(catalog, _db.Repo, new State { CurrentSubjectId = _db.Me }, _dialog, _shell);
        var level = w.BuildOperationLevelFields();

        var rows = catalog.View?.Cast<DataRowView>().ToList() ?? new List<DataRowView>();
        var tabs = new List<(IReadOnlyList<FieldEntry>, DataRowView?)>();
        for (var i = 1; i <= Count; i++)
        {
            var name = NameOf(i);
            var row = rows.FirstOrDefault(r =>
                string.Equals(r[catalog.UniqueColumn]?.ToString()?.Trim(), name, StringComparison.OrdinalIgnoreCase));
            var tab = w.BuildOperationFieldsFor(row);
            Named(tab, "Название").Value = name;
            Named(tab, "Количество").Value = i.ToString(CultureInfo.CurrentCulture);
            tabs.Add((tab, row));
        }

        var ok = w.CommitObjects(tabs, level);
        Assert.True(ok, $"«Добавить» ста объектов не записалось: {string.Join(" | ", _dialog.Messages)}");
    }

    /// <summary>Текущие объекты субъекта: название → (число объектов, количество).</summary>
    private Dictionary<string, (int Objects, int Qty)> Live()
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds())
            .GroupBy(i => i.Name.Trim())
            .ToDictionary(g => g.Key, g => (g.Count(), g.Sum(i => i.Quantity ?? 0)));

    [Fact]
    public void Тест71_сто_объектов_дважды_одним_действием_авто_соединяются_каждый_со_своим()
    {
        // Первое добавление: сто новых объектов, тёзок нет – одна операция, соединений нет.
        AddAllViaWindow();
        var first = LastBlock();
        Assert.Equal(1, Ints("SELECT COUNT(*) FROM [Операции] WHERE [Блок] = ?", first).Single());

        var live = Live();
        Assert.Equal(Count, live.Count);
        for (var i = 1; i <= Count; i++)
        {
            Assert.Equal((1, i), live[NameOf(i)]);
        }

        // Второе добавление: те же сто названий.
        AddAllViaWindow();
        var second = LastBlock();
        Assert.NotEqual(first, second);

        // а) каждый соединился со своим: по одному объекту на название, количество удвоено.
        live = Live();
        _out.WriteLine($"после второго добавления: {live.Count} названий, объектов {live.Values.Sum(v => v.Objects)}");
        Assert.Equal(Count, live.Count);
        for (var i = 1; i <= Count; i++)
        {
            Assert.Equal((1, 2 * i), live[NameOf(i)]);
        }

        // В «Операциях»: одна пользовательская («Добавить») и сто служебных авто-соединений.
        var user = Ints("SELECT [Номер операции] FROM [Операции] WHERE [Блок] = ? AND IIF([Создание] IS NULL, 0, [Создание]) = 0", second);
        var service = Ints("SELECT [Номер операции] FROM [Операции] WHERE [Блок] = ? AND IIF([Создание] IS NULL, 0, [Создание]) <> 0", second);
        _out.WriteLine($"операции блока: пользовательских {user.Count}, служебных {service.Count}");
        Assert.Single(user);
        Assert.Equal(Count, service.Count);
        Assert.All(service, n => Assert.Equal(20, n));

        // Каждое авто-соединение соединяет ровно два объекта одного названия в один.
        var merges = Ints("SELECT [ID] FROM [Операции] WHERE [Блок] = ? AND [Номер операции] = 20", second);
        var mergedNames = new HashSet<string>();
        foreach (var op in merges)
        {
            var before = Ints("SELECT g.[Объект] FROM [Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID] " +
                              "WHERE f.[Операция] = ? AND f.[Расход] = ?", op, true);
            var after = Ints("SELECT g.[Объект] FROM [Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID] " +
                             "WHERE f.[Операция] = ? AND f.[Расход] = ?", op, false);
            Assert.Equal(2, before.Count);
            var result = Assert.Single(after);
            var names = _db.Repo.GetObjectsInfo(before.Append(result).ToList()).Select(i => i.Name.Trim()).Distinct().ToList();
            var name = Assert.Single(names);
            Assert.True(mergedNames.Add(name), $"«{name}» соединялся дважды");
        }

        Assert.Equal(Count, mergedNames.Count);
        Assert.Empty(_dialog.Messages);
    }
    // ---------------- ТЕСТ 167: пакетная запись «Добавить» (ускорение, 07.10.2026) ----------------

    /// <summary>Записать вкладки окном (название и количество); возвращает, записалось ли.</summary>
    private bool AddViaWindow(params (string Name, string Qty)[] items)
    {
        var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, _dialog, shell: null!);
        catalog.Load();
        var w = new AddOperationViewModel(catalog, _db.Repo, new State { CurrentSubjectId = _db.Me }, _dialog, _shell);
        var level = w.BuildOperationLevelFields();
        var tabs = new List<(IReadOnlyList<FieldEntry>, DataRowView?)>();
        foreach (var (name, qty) in items)
        {
            var tab = w.BuildOperationFieldsFor(null);
            Named(tab, "Название").Value = name;
            Named(tab, "Количество").Value = qty;
            tabs.Add((tab, null));
        }

        // «Принудительный расчёт трудовой стоимости» снимает TestBase (07.10.2026).
        return w.CommitObjects(tabs, level);
    }

    private int CatalogCount(string name)
        => Ints("SELECT COUNT(*) FROM [Справочник объектов] WHERE [Название] = ?", name).Single();

    /// <summary>
    /// а) Одно новое название на двух вкладках: в «Свойствах объектов» заводится ОДИН раз (пакетное заведение названий),
    /// объекты соединяются в одну кучу, её партии – оба поступления.
    /// </summary>
    [Fact]
    public void Тест167_а_одно_новое_название_на_двух_вкладках()
    {
        Assert.True(AddViaWindow(("Гвоздь", "3"), ("Гвоздь", "4")), string.Join(" | ", _dialog.Messages));
        Assert.Equal(1, CatalogCount("Гвоздь"));
        Assert.Equal((1, 7), Live()["Гвоздь"]);

        var heap = _db.LiveObjectIds().Single();
        var lots = Ints("SELECT [Количество] FROM [Фифо] WHERE [Объект] = ? AND [Выбыл] IS NULL ORDER BY [ID]", heap);
        Assert.Equal(new[] { 3, 4 }, lots);
    }

    /// <summary>
    /// б) Отказ на последней вкладке: названия первых в справочнике НЕ остаются (их заводят после проверки всех вкладок).
    /// </summary>
    [Fact]
    public void Тест167_б_отказ_на_последней_вкладке_не_заводит_названий()
    {
        Assert.False(AddViaWindow(("Шуруп", "5"), ("Дюбель", "-1")));
        Assert.Equal(0, CatalogCount("Шуруп"));
        Assert.Empty(_db.LiveObjectIds());
    }
}
