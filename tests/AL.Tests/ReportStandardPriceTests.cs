using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.Globalization;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ ПОЛЬЗОВАТЕЛЯ № 69 (19.09.2026). Стоимостной отчёт ПО ЭТАЛОНУ неосновной валюты,
/// современные и исторические цены.
///
/// Задача: 1-го основная валюта – рубли, неосновная – евро (эталон «Б»); 2-го добавлен денежный
/// объект «А» на 1000 рублей, 5-го денежный «Б» на 15 евро, 10-го «В» 1 штука (цена 500 руб.) и
/// «Г» 1 кг (цена 300 руб.); 16-го цена эталона меняется. Отчёт строится 20-го ПО СОСТОЯНИЮ НА
/// 15-е (дополнение пользователя), остатки, стоимость по эталону «Б».
///
/// ЦЕНА ЭТАЛОНА – СКОЛЬКО ОСНОВНОЙ ВАЛЮТЫ ЗА ЕДИНИЦУ ЕГО ВАЛЮТЫ (см. GetStandardPrice): у евро
/// это 100 руб., с 16-го – 200 руб. (уточнено с пользователем, 19.09.2026: курс «0,01 → 0,005» в
/// задаче записан обратным, евро за рубль). Стоимость прочих объектов на неё делится.
///
/// Что должно получиться:
/// а) по ИСТОРИЧЕСКИМ ценам (на конец периода, 15-е – до изменения курса): А – 10, В – 5, Г – 3,
///    Б – 15 (объект самой валюты эталона идёт по номиналу);
/// б) по СОВРЕМЕННЫМ (на текущий момент, курс уже 200): А – 5, В – 2,5, Г – 1,5, Б – 15.
/// </summary>
[Collection("Настройки программы")]
public sealed class ReportStandardPriceTests : IDisposable
{
    private const string Main = "Рубль";
    private const string Euro = "Евро";

    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;
    private readonly Dialog _dialog = new();
    private readonly Shell _shell = new();
    private readonly string _wasCurrency;
    private readonly bool _wasAutoPrice;

    public ReportStandardPriceTests(ITestOutputHelper output)
    {
        _out = output;
        AppClock.UseSystemTime = true;
        _wasCurrency = UserSettings.Current.MainCurrency;
        _wasAutoPrice = UserSettings.Current.AutoPrice;

        // 1-е число: основная валюта – рубли.
        UserSettings.Current.MainCurrency = Main;
        UserSettings.Current.AutoPrice = false;   // цены в этом тесте задаёт только он сам
    }

    public void Dispose()
    {
        UserSettings.Current.MainCurrency = _wasCurrency;
        UserSettings.Current.AutoPrice = _wasAutoPrice;
        _db.Dispose();
    }

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add("ОШИБКА: " + message);
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public object? Shown { get; private set; }
        public object? OverlayContent => Shown;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;

        public bool? ShowModal(object content, bool blocksMenu = true)
        {
            Shown = content;
            return true;
        }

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
        public bool ShowElementaryIcon { get; set; }
        public bool ShowSimpleIcon { get; set; }
        public bool ShowNonPlannedIcon { get; set; }
        public bool ShowUserTypeIcon { get; set; }
        public int TreeDepth { get; set; } = 10;
        public bool UseSystemTime { get; set; } = true;
        public bool UseCustomTime { get; set; }
        public DateTime CustomNow { get; set; }
        public string CustomNowText { get; set; } = string.Empty;
    }

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    /// <summary>Число месяца задачи (месяц прошлый: «сейчас» отчёта – позже всех записей).</summary>
    private static DateTime Day(int day, int hour = 10) => new(2026, 8, day, hour, 0, 0);

    private OleDbConnection Open()
    {
        var conn = new OleDbConnection($"Provider={_db.DbOptions.Provider};Data Source={_db.DbOptions.Path}");
        conn.Open();
        return conn;
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    /// <summary>Пометить название деньгами: «Валюта» во втором уровне справочника объектов.</summary>
    private void MarkMoney(string name, string currency)
    {
        CatalogRef(name);
        var table = string.Empty;
        for (var attempt = 0; attempt < 3 && table.Length == 0; attempt++)
        {
            _db.Repo.EnsureObjectCurrencyField();
            using var probe = Open();
            using var find = new OleDbCommand(
                "SELECT [Таблица] FROM [Доп справочники] WHERE [Владелец] = ? AND [Поле] = ?", probe);
            find.Parameters.Add("?", OleDbType.VarWChar).Value = "Справочник объектов";
            find.Parameters.Add("?", OleDbType.VarWChar).Value = "Название";
            table = find.ExecuteScalar() is string t ? t : string.Empty;
        }

        Assert.False(table.Length == 0, "не удалось завести второй уровень «Названия» с «Валютой»");
        using var conn = Open();
        using var cmd = new OleDbCommand($"INSERT INTO [{table}] ([Название], [Валюта]) VALUES (?, ?)", conn);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = name;
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = currency;
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Цена названия НА МОМЕНТ: строка «Архива цен» (по ней считается исторический отчёт) и сама
    /// запись справочника (по ней – современный). Так её и записывает программа.
    /// </summary>
    private void SetPrice(string name, decimal price, DateTime moment)
    {
        using (var conn = Open())
        using (var cmd = new OleDbCommand(
                   $"UPDATE [{PriceCatalog.OwnerTable}] SET [{PriceCatalog.Price}] = ? WHERE [ID] = ?", conn))
        {
            cmd.Parameters.Add("?", OleDbType.Currency).Value = price;
            cmd.Parameters.Add("?", OleDbType.Integer).Value = CatalogRef(name);
            cmd.ExecuteNonQuery();
        }

        _db.Repo.ArchivePrice(name, price, null, null, moment);
    }

    /// <summary>«Добавить» объект своим числом в назначенный день.</summary>
    private void Add(string name, DateTime moment, int? qty = null, double? mass = null, decimal? sum = null)
        => _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, mass, sum) }, NoValues, NoValues);

    /// <summary>Обстановка задачи: валюты, курс эталона, объекты и их цены.</summary>
    private void Сценарий()
    {
        // 1-е: рубли – основная (см. конструктор), евро – неосновная, эталон «Б» по 100 руб.
        MarkMoney("А", Main);
        MarkMoney("Б", Euro);
        SetPrice("Б", 100m, Day(1));

        // 2-е и 5-е: деньги.
        Add("А", Day(2), sum: 1000m);
        Add("Б", Day(5), sum: 15m);

        // 10-е: вещи и их цены в основной валюте.
        Add("В", Day(10), qty: 1);
        Add("Г", Day(10), mass: 1d);
        SetPrice("В", 500m, Day(10));
        SetPrice("Г", 300m, Day(10));

        // 16-е: курс евро изменился – эталон стоит 200 руб.
        SetPrice("Б", 200m, Day(16));
    }

    // ---------------- отчёт ----------------

    /// <summary>
    /// Отчёт по состоянию на 15-е: остатки, стоимость по эталону «Б», иерархия – «Объект:
    /// Название». Открывается как сохранённый (тем же путём цена эталона читается заново).
    /// </summary>
    private BalanceReportViewModel Report(bool historical)
    {
        BalanceReportViewModel? shown = null;
        UiThread.Run(() =>
        {
            var state = new State { CurrentSubjectId = _db.Me };
            var setup = new BalanceReportSetupViewModel(_db.Repo, state, _dialog, _shell);
            var saved = new SavedReportsViewModel(_db.Repo, _shell, _dialog, state, setup);
            var report = new SavedReport
            {
                Name = "Тест 69",
                PeriodPreset = BalanceReportSetupViewModel.Custom,
                DateTo = Day(15, 23).ToString(CultureInfo.CurrentCulture),
                UseSum = true,
                UseCost = true,
                UseClosing = true,
                ReportStandard = "Б",
                PriceAtPeriodEnd = historical,
                FilterPlanned = null,
                SubjectAuto = false,
                Hierarchy = new List<SavedChar> { new() { Category = "Объект", Name = "Название" } }
            };

            saved.ShowCommand.Execute(report);
            shown = _shell.Shown as BalanceReportViewModel;
        });

        foreach (var m in _dialog.Messages)
        {
            _out.WriteLine("сообщение: " + m);
        }

        Assert.True(shown is not null, "отчёт не открылся");
        return shown!;
    }

    /// <summary>Стоимость в строке названия (пусто – null).</summary>
    private double? Cost(BalanceReportViewModel report, string name)
    {
        var row = report.Rows.FirstOrDefault(r => r.Label == name);
        Assert.True(row is not null, $"в отчёте нет строки «{name}»");
        var text = row!.Cells.TryGetValue("close_cost", out var v) ? v.Trim() : string.Empty;
        _out.WriteLine($"{name}: стоимость «{text}»");
        return text.Length == 0
            ? null
            : double.Parse(text.Replace(" ", string.Empty).Replace(" ", string.Empty), CultureInfo.CurrentCulture);
    }

    private void AssertCosts(BalanceReportViewModel report, double a, double b, double v, double g)
    {
        Assert.Equal(a, Cost(report, "А")!.Value, 4);
        Assert.Equal(b, Cost(report, "Б")!.Value, 4);
        Assert.Equal(v, Cost(report, "В")!.Value, 4);
        Assert.Equal(g, Cost(report, "Г")!.Value, 4);
    }

    [Fact]
    public void а_Исторические_цены_курс_на_конец_периода()
    {
        Сценарий();

        // На 15-е эталон стоил 100 руб.: 1000 ÷ 100, 500 ÷ 100, 300 ÷ 100; «Б» – по номиналу.
        AssertCosts(Report(historical: true), a: 10d, b: 15d, v: 5d, g: 3d);
    }

    [Fact]
    public void б_Современные_цены_курс_на_текущий_момент()
    {
        Сценарий();

        // Сегодня эталон стоит 200 руб. – стоимость вдвое меньше; «Б» по-прежнему по номиналу.
        AssertCosts(Report(historical: false), a: 5d, b: 15d, v: 2.5d, g: 1.5d);
    }
}
