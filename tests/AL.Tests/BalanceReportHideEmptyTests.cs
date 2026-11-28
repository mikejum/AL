using System.Data.OleDb;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// «НЕ ПОКАЗЫВАТЬ СТРОКИ С ПУСТЫМ ЗНАЧЕНИЕМ НИ В ОДНОМ ТЕКСТОВОМ СТОЛБЦЕ» (тест 112, решение пользователя,
/// 01.10.2026; прежде – «хотя бы в одном»). Строка прячется, только если пуста целиком: у склейки – во
/// всех полях, а ниже по иерархии тоже одни н/з. Строка н/з, под которой есть значения, остаётся.
/// </summary>
public sealed class BalanceReportHideEmptyTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;

    public BalanceReportHideEmptyTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private sealed class Dialog : IDialogService
    {
        public void ShowMessage(string message, string title = "AL") { }
        public void ShowError(string message, string title = "Ошибка") { }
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

    private void Run(string sql, params object?[] args)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand(sql, conn);
        foreach (var a in args)
        {
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = a ?? DBNull.Value;
        }

        cmd.ExecuteNonQuery();
    }

    private void Add(string name, string? sort, string? color)
    {
        var id = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        Run("UPDATE [Справочник объектов] SET [Сорт] = ?, [Цвет] = ? WHERE [Название] = ?", sort, color, name);
        var moment = new DateTime(2025, 3, 1, 10, 0, 0);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment, new[] { new ObjectAddData(id, moment, 1, null, null) },
            NoValues, NoValues);
    }

    private List<string> Labels(IReadOnlyList<CharacteristicKey> levels, bool hideEmpty, bool hideBranches = false)
    {
        var report = new BalanceReportViewModel(_db.Repo, new Shell(), new Dialog(),
            new BalanceReportParams(new List<int>(), new DateTime(2025, 1, 1), new DateTime(2025, 12, 31),
                UseQty: true, UseMass: false, UseSum: false,
                UseOpening: false, UseTurnover: false, UseClosing: true,
                TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                levels, HideEmpty: hideEmpty, HideZeroRows: true, FilterPlanned: CurrentObjectsViewModel.PlannedActual, TreeAllExpanded: true,
                HideEmptyBranches: hideBranches));
        var labels = report.Rows.Select(r => r.Label.Trim()).ToList();
        _out.WriteLine((hideBranches ? "без пустых ветвей: " : hideEmpty ? "скрыть: " : "все: ") + string.Join(" | ", labels));
        return labels;
    }

    [Fact]
    public void Прячется_только_целиком_пустое()
    {
        Run("ALTER TABLE [Справочник объектов] ADD COLUMN [Сорт] TEXT(255)");
        Run("ALTER TABLE [Справочник объектов] ADD COLUMN [Цвет] TEXT(255)");
        Add("Груша", null, null);          // пусто всё
        Add("Яблоко", null, "Красный");    // сорт пуст, цвет есть
        Add("Слива", "Венгерка", null);    // сорт есть, цвет пуст

        var sort = new CharacteristicKey("Объект", "Сорт");
        var color = new CharacteristicKey("Объект", "Цвет");

        // Сорт → Цвет. «(н/з)» сорта остаётся (под ним «Красный»), пустые цвета-листья прячутся.
        var all = Labels(new[] { sort, color }, hideEmpty: false);
        var shown = Labels(new[] { sort, color }, hideEmpty: true);
        Assert.Equal(5, all.Count);
        Assert.Equal(3, shown.Count);
        Assert.Contains("Красный", shown);
        Assert.Contains("Венгерка", shown);
        Assert.Single(shown, l => l.Contains("[Пусто]"));   // сам «(н/з)» сорта – у него есть «Красный»

        // Склейка «Название | Цвет»: строка не пуста, пока есть название – прячется ничего.
        var glued = new CharacteristicKey("Объект", "Название") { Attached = new[] { color } };
        Assert.Equal(3, Labels(new[] { glued }, hideEmpty: true).Count);
    }

    /// <summary>
    /// ТЕСТ 359 (решение пользователя, 18.10.2026): «[пусто]» в допкритерии уровня – объекты с незаполненным полем; вместе с
    /// значением – и они, и объекты с этим значением.
    /// </summary>
    [Fact]
    public void Тест359_пусто_в_допкритерии()
        => UiThread.Run(() =>
        {
            Run("ALTER TABLE [Справочник объектов] ADD COLUMN [Сорт] TEXT(255)");
            Run("ALTER TABLE [Справочник объектов] ADD COLUMN [Цвет] TEXT(255)");
            Add("Груша", null, null);
            Add("Слива", "Венгерка", null);
            Add("Вишня", "Шпанка", null);

            var name = new CharacteristicKey("Объект", "Название");
            var empty = Labels(new[] { new CharacteristicKey("Объект", "Сорт", new[] { CharacteristicKey.EmptyToken }), name }, hideEmpty: false);
            Assert.Contains("Груша", empty);
            Assert.DoesNotContain("Слива", empty);
            Assert.DoesNotContain("Вишня", empty);

            var both = Labels(new[] { new CharacteristicKey("Объект", "Сорт", new[] { CharacteristicKey.EmptyToken, "Венгерка" }), name }, hideEmpty: false);
            Assert.Contains("Груша", both);
            Assert.Contains("Слива", both);
            Assert.DoesNotContain("Вишня", both);
        });

    /// <summary>
    /// ТЕСТ 235 (решение пользователя, 12.10.2026): «Не показывать ветви с пустым значением» – ветвь «(н/з)» на любом уровне
    /// прячется ВМЕСТЕ СО ВСЕМ, ЧТО НИЖЕ (в отличие от галочки выше, которая оставляет н/з с заполненными значениями под ним);
    /// склейка пуста, только когда пусты все её поля.
    /// </summary>
    [Fact]
    public void Тест235_ветвь_н_з_прячется_со_всем_что_ниже()
    {
        Run("ALTER TABLE [Справочник объектов] ADD COLUMN [Сорт] TEXT(255)");
        Run("ALTER TABLE [Справочник объектов] ADD COLUMN [Цвет] TEXT(255)");
        Add("Груша", null, null);          // пусто всё
        Add("Яблоко", null, "Красный");    // сорт пуст, цвет есть
        Add("Слива", "Венгерка", null);    // сорт есть, цвет пуст
        Add("Вишня", "Шпанка", "Бордовый");

        var sort = new CharacteristicKey("Объект", "Сорт");
        var color = new CharacteristicKey("Объект", "Цвет");

        // Сорт → Цвет: «(н/з)» сорта уходит вместе с «Красным» под ним; у «Венгерки» уходит её пустой цвет.
        var shown = Labels(new[] { sort, color }, hideEmpty: false, hideBranches: true);
        Assert.Equal(new[] { "Венгерка", "Шпанка", "Бордовый" }, shown);
        Assert.DoesNotContain(shown, l => l.Contains("[Пусто]"));
        Assert.DoesNotContain("Красный", shown);

        // Сорт → Название: под «Венгеркой» – «Слива», ветвь «(н/з)» с грушей и яблоком – прочь.
        var byName = new CharacteristicKey("Объект", "Название");
        Assert.Equal(new[] { "Венгерка", "Слива", "Шпанка", "Вишня" },
            Labels(new[] { sort, byName }, hideEmpty: false, hideBranches: true));

        // Склейка «Сорт | Цвет»: пуста только «Груша» (оба поля); «Яблоко» с цветом и «Слива» с сортом остаются.
        var glued = new CharacteristicKey("Объект", "Сорт") { Attached = new[] { color } };
        Assert.Equal(3, Labels(new[] { glued }, hideEmpty: false, hideBranches: true).Count);
        Assert.Equal(4, Labels(new[] { glued }, hideEmpty: false).Count);
    }

    /// <summary>
    /// ТЕСТ 235 «б» (вопрос пользователя, 12.10.2026): галочка запоминается в отчёте пользователя – записывается в сохранённый
    /// отчёт, переживает файл (JSON) и ставится обратно при загрузке; без ключа (прежние отчёты) – снята.
    /// </summary>
    [Fact]
    public void Тест235_б_галочка_запоминается_в_отчёте_пользователя() => UiThread.Run(() =>
    {
        var setup = new BalanceReportSetupViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub());
        setup.HideEmptyBranches = true;
        var build = typeof(BalanceReportSetupViewModel).GetMethod("BuildReport",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var saved = (SavedReport)build.Invoke(setup, new object[] { "Проба" })!;
        Assert.True(saved.HideEmptyBranches);

        var json = System.Text.Json.JsonSerializer.Serialize(saved);
        var back = System.Text.Json.JsonSerializer.Deserialize<SavedReport>(json)!;
        Assert.True(back.HideEmptyBranches);

        var other = new BalanceReportSetupViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub());
        other.HideEmptyBranches = false;
        other.LoadFrom(back);
        Assert.True(other.HideEmptyBranches);

        // Отчёт без ключа – галочка стоит: по умолчанию да (решение пользователя, 21.10.2026).
        var legacy = System.Text.Json.JsonSerializer.Deserialize<SavedReport>(json.Replace("\"HideEmptyBranches\":true,", string.Empty))!;
        Assert.True(legacy.HideEmptyBranches);
    });
}
