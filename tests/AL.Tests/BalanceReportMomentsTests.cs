using System.Globalization;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// «ОСТАТКИ И ОБОРОТЫ» — ТЕСТЫ ПОЛЬЗОВАТЕЛЯ № 45–50 (16.09.2026).
/// № 45: факт зарегистрирован 30-го, операция 5-го; остатки на 15-е — без учёта момента регистрации
///       объект есть, с учётом — нет.
/// № 46: положительный плановый, регистрация 10-го, операция 25-го; остатки на 15-е — по моменту
///       регистрации объект есть, по моменту операции — нет.
/// № 47: отрицательный плановый (выбытие), регистрация 10-го, операция 25-го; остатки на 15-е — по
///       моменту регистрации выбытие есть, по моменту операции — нет.
/// № 48: стоимость штучного и весового объекта — измеритель × цена; с учётом труда — плюс рабочее
///       время × цена рабочего времени.
/// № 49: рабочее время — в натуральном измерителе само время, в стоимостном — время × цену.
/// № 50: коэффициенты перевода, вписанные 10-го и 20-го; остатки на 15-е — современные берут
///       20-е, исторические — 10-е.
/// № 51: эталон отчёта — денежный объект неосновной валюты, цена ему вписана 1-го и 20-го;
///       стоимостные остатки на 15-е в валюте эталона — современные цены берут 20-е, исторические — 1-е.
///
/// Месяц — прошлый август (сейчас сентябрь 2026-го): «30 числа построить отчёт» в тестах значит
/// «после всех записей». Отчёт открывается так же, как его собирает «Показать» настройки.
/// Цена рабочего времени — общая настройка программы; тест возвращает прежнее значение.
/// </summary>
[Collection("Настройки программы")]
public sealed class BalanceReportMomentsTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly string? _savedMainCurrency = UserSettings.Current.MainCurrency;

    private static DateTime Day(int day, int hour = 12) => new(2026, 8, day, hour, 0, 0);

    public BalanceReportMomentsTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
    }

    public void Dispose()
    {
        UserSettings.Current.MainCurrency = _savedMainCurrency;
        UserSettings.Current.Save();
        _db.Dispose();
    }

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    // ---------------- заглушки окружения ----------------

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);
        public List<string> Questions { get; } = new();
        public bool Answer { get; set; } = true;
        public bool Confirm(string message, string title = "Подтверждение") { Questions.Add(message); return Answer; }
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

    private readonly Dialog _dialog = new();
    private readonly Shell _shell = new();

    // ---------------- данные ----------------

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    /// <summary>«Добавить»: момент регистрации и момент операции задаются порознь.</summary>
    private int Add(string name, DateTime registration, DateTime operation,
        int? qty = null, double? mass = null, double work = 0d)
    {
        _db.Repo.AddObjectsWithMerge(_db.Me, null, registration,
            new[] { new ObjectAddData(CatalogRef(name), operation, qty ?? 0, mass, null, work) }, NoValues, NoValues);
        return _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name).Max(i => i.Id);
    }

    private void Run(string sql, params object[] args)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand(sql, conn);
        foreach (var a in args)
        {
            cmd.Parameters.AddWithValue("?", a);
        }

        cmd.ExecuteNonQuery();
    }

    /// <summary>Цена, вписанная в «Справочнике объектов»: сам справочник и строка архива цен.</summary>
    private void Price(string name, decimal price, DateTime moment)
    {
        Run($"UPDATE [{PriceCatalog.OwnerTable}] SET [{PriceCatalog.Price}] = ? WHERE [ID] = ?", price, CatalogRef(name));
        _db.Repo.ArchivePrice(name, price, FactorValues.Empty, moment);
    }

    // ---------------- отчёт ----------------

    private static readonly CharacteristicKey ByName = new("Объект", "Название");

    private BalanceReportViewModel Report(DateTime to, int? planned,
        bool useRegistrationMoment = false, bool plannedByArrival = false,
        bool useCost = false, bool useWorkCost = false,
        bool useWorkTime = false, bool workInMoney = false,
        bool useFactors = false, bool factorAtPeriodEnd = false,
        bool useVolume = false)
        => new(_db.Repo, _shell, _dialog,
            new BalanceReportParams(new List<int>(), null, to,
                UseQty: true, UseMass: true, UseSum: false,
                UseOpening: false, UseTurnover: false, UseClosing: true,
                TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                new[] { ByName },
                UseCost: useCost, UseWorkTime: useWorkTime, WorkInMoney: workInMoney, UseWorkCost: useWorkCost,
                UseFactors: useFactors, FactorAtPeriodEnd: factorAtPeriodEnd,
                FilterPlanned: planned,
                PlannedByArrival: plannedByArrival,
                UseRegistrationMoment: useRegistrationMoment,
                UseVolume: useVolume));

    /// <summary>Остаток в строке названия по ключу поля («qty», «mass», «cost», «work»); строки нет или ячейка пуста — null.</summary>
    private double? Closing(BalanceReportViewModel report, string name, string field, string what)
    {
        var row = report.Rows.FirstOrDefault(r => r.Label == name);
        var text = row is not null && row.Cells.TryGetValue($"close_{field}", out var v) ? v.Trim() : string.Empty;
        _out.WriteLine($"{what}: «{name}» {field} = «{text}»{(row is null ? " (строки нет)" : string.Empty)}");
        return text.Length == 0 || text == "×"
            ? null
            : double.Parse(text.Replace(" ", string.Empty).Replace(" ", string.Empty), CultureInfo.CurrentCulture);
    }

    /// <summary>Объект «есть» в остатке: число есть и оно не ноль.</summary>
    private static bool Present(double? value) => value is { } v && Math.Abs(v) > 1e-9;

    // ================= Тест 45: момент регистрации =================

    [Fact]
    public void Тест45_факт_зарегистрирован_позже_операции()
    {
        Add("Болт", registration: Day(30), operation: Day(5), qty: 5);

        // а) без учёта момента регистрации — поступил 5-го, на 15-е он есть.
        var plain = Closing(Report(Day(15), planned: CurrentObjectsViewModel.PlannedActual), "Болт", "qty", "а) без регистрации");
        Assert.Equal(5d, plain);

        // б) с учётом — 15-го о поступлении ещё не знали.
        var withReg = Closing(Report(Day(15), planned: CurrentObjectsViewModel.PlannedActual, useRegistrationMoment: true),
            "Болт", "qty", "б) с регистрацией");
        Assert.False(Present(withReg), $"с учётом момента регистрации объект на 15-е есть: {withReg}");
    }

    // ================= Тест 46: положительный плановый =================

    [Fact]
    public void Тест46_положительный_плановый_по_регистрации_и_по_операции()
    {
        Add("Шайба", registration: Day(10), operation: Day(25), qty: 3);
        Assert.True(_db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Шайба").Planned);

        // а) по моменту регистрации — записан 10-го, на 15-е он есть.
        var byReg = Closing(Report(Day(15), planned: CurrentObjectsViewModel.PlannedAny), "Шайба", "qty", "а) по регистрации");
        Assert.Equal(3d, byReg);

        // б) по моменту операции — поступление ожидается лишь 25-го.
        var byOp = Closing(Report(Day(15), planned: CurrentObjectsViewModel.PlannedAny, plannedByArrival: true),
            "Шайба", "qty", "б) по операции");
        Assert.False(Present(byOp), $"по моменту операции объект на 15-е есть: {byOp}");
    }

    // ================= Тест 47: отрицательный плановый =================

    [Fact]
    public void Тест47_отрицательный_плановый_по_регистрации_и_по_операции()
    {
        // Вещь есть с 1-го; 10-го записано её выбытие 25-го — отрицательный плановый объект.
        var nut = Add("Гайка", registration: Day(1), operation: Day(1), qty: 4);
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(nut, true, null, null, null) },
            Day(10), Day(25), null, NoValues, NoValues);
        var minus = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Гайка" && i.Planned);
        Assert.Equal(-4, minus.Quantity);

        // а) по моменту регистрации — выбытие записано 10-го, на 15-е оно есть.
        var byReg = Closing(Report(Day(15), planned: CurrentObjectsViewModel.PlannedAny), "Гайка", "qty", "а) по регистрации");
        Assert.Equal(-4d, byReg);

        // б) по моменту операции — выбытие ожидается лишь 25-го.
        var byOp = Closing(Report(Day(15), planned: CurrentObjectsViewModel.PlannedAny, plannedByArrival: true),
            "Гайка", "qty", "б) по операции");
        Assert.False(Present(byOp), $"по моменту операции выбытие на 15-е есть: {byOp}");
    }

    // ================= Тест 48: стоимость с учётом труда =================

    [Fact]
    public void Тест48_стоимость_с_учётом_рабочего_времени()
    {
        Add("Болт", Day(5), Day(5), qty: 4, work: 3d);
        Add("Песок", Day(5), Day(5), mass: 2.5d, work: 2d);
        Price("Болт", 10m, Day(6));
        Price("Песок", 8m, Day(6));

        // а) без учёта труда — измеритель × цена.
        var plain = Report(Day(30), planned: CurrentObjectsViewModel.PlannedActual, useCost: true);
        Assert.Equal(40d, Closing(plain, "Болт", "cost", "а) без труда"));      // 4 × 10
        Assert.Equal(20d, Closing(plain, "Песок", "cost", "а) без труда"));     // 2,5 × 8

        // б) «С УЧЁТОМ ТРУДА» СНЯТО (решение пользователя, 10.10.2026: средняя цена часа – профанация): прежний флажок
        // сохранённого отчёта стоимость не меняет.
        var withWork = Report(Day(30), planned: CurrentObjectsViewModel.PlannedActual, useCost: true, useWorkCost: true);
        Assert.Equal(40d, Closing(withWork, "Болт", "cost", "б) флажок не действует"));
        Assert.Equal(20d, Closing(withWork, "Песок", "cost", "б) флажок не действует"));
    }

    // ================= Тест 49: рабочее время в натуральном и стоимостном измерителе =================

    [Fact]
    public void Тест49_рабочее_время_в_натуральном_и_стоимостном()
    {
        Add("Болт", Day(5), Day(5), qty: 4, work: 3d);
        Add("Песок", Day(5), Day(5), mass: 2.5d, work: 2d);

        // а) в натуральном — только отнесённое время.
        var natural = Report(Day(30), planned: CurrentObjectsViewModel.PlannedActual, useWorkTime: true);
        Assert.Equal(3d, Closing(natural, "Болт", "work", "а) время"));
        Assert.Equal(2d, Closing(natural, "Песок", "work", "а) время"));

        // б) СТОИМОСТНОГО ИЗМЕРИТЕЛЯ НЕТ (10.10.2026): прежний флажок – всё равно время.
        var money = Report(Day(30), planned: CurrentObjectsViewModel.PlannedActual, useWorkTime: true, workInMoney: true);
        Assert.Equal(3d, Closing(money, "Болт", "work", "б) время"));
        Assert.Equal(2d, Closing(money, "Песок", "work", "б) время"));
    }

    // ================= Тест 184: трудовое время со знаком =================

    /// <summary>
    /// ТЕСТ 184 (задание пользователя, 08.10.2026, этап 4; переписан 10.10.2026): прежние поля «Рв» и «Ов» отчёта – одно
    /// «Трудовое время (Труд)», со знаком: у орудия (правка в минус) остаток отрицательный; измеритель – только время.
    /// </summary>
    [Fact]
    public void Тест184_трудовое_время_со_знаком()
    {
        Add("Болт", Day(5), Day(5), qty: 4, work: 3d);
        Add("Песок", Day(5), Day(5), mass: 2.5d, work: 2d);
        foreach (var (name, work) in new[] { ("Болт", -7d), ("Песок", 1.5d) })
        {
            var info = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == name);
            _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(info.Id, info.Amounts.Qty, info.Amounts.Mass, null, Name: name, WorkTime: work) },
                Day(6), Day(6), null, NoValues, NoValues, NoValues);
        }

        // а) остатки – со знаком.
        var report = Report(Day(30), planned: CurrentObjectsViewModel.PlannedActual, useWorkTime: true);
        Assert.Equal(-7d, Closing(report, "Болт", "work", "а) Труд"));
        Assert.Equal(1.5d, Closing(report, "Песок", "work", "а) Труд"));

        // б) стоимостного измерителя нет (10.10.2026): прежний флажок – всё равно время.
        var money = Report(Day(30), planned: CurrentObjectsViewModel.PlannedActual, useWorkTime: true, workInMoney: true);
        Assert.Equal(-7d, Closing(money, "Болт", "work", "б) Труд"));

        // в) без галочки столбца нет.
        var off = Report(Day(30), planned: CurrentObjectsViewModel.PlannedActual);
        Assert.Null(Closing(off, "Болт", "work", "в) нет поля"));
    }

    // ================= Тест 50: коэффициенты перевода, современные и исторические =================

    private void ClearFactorArchive(string name)
        => Run($"DELETE FROM [{PriceCatalog.Archive}] WHERE [Название] = ?", name);

    /// <summary>
    /// 13.10.2026: коэффициенты с количеством – у пар, отчёт количество не переводит (решение пользователя). Масса болтов и
    /// количество песка больше не выводятся; правило «современные – 20-го, исторические – 10-го» проверяется на коэффициенте
    /// названия «М↔О» (объём песка).
    /// </summary>
    [Fact]
    public void Тест50_коэффициенты_современные_и_исторические()
    {
        Add("Болт", Day(5), Day(5), qty: 7);
        var sand = Add("Песок", Day(5), Day(5), mass: 12.5d);

        // Коэффициенты вписаны дважды: 10-го и 20-го. В справочнике действует последний.
        Assert.True(_db.Repo.SetObjectFactor(sand, Factors.MassVolume, 3.2d));
        ClearFactorArchive("Песок");
        _db.Repo.ArchivePrice("Песок", null, FactorValues.Empty.With(Factors.MassVolume, 2d), Day(10));
        _db.Repo.ArchivePrice("Песок", null, FactorValues.Empty.With(Factors.MassVolume, 3.2d), Day(20));

        // а) современные — вписанные 20-го.
        var modern = Report(Day(15), planned: CurrentObjectsViewModel.PlannedActual, useFactors: true, factorAtPeriodEnd: false,
            useVolume: true);
        Assert.Equal(7d, Closing(modern, "Болт", "qty", "а) современные"));
        Assert.False(Present(Closing(modern, "Болт", "mass", "а) современные")), "масса штучного переводится");
        Assert.Equal(12.5d, Closing(modern, "Песок", "mass", "а) современные"));
        Assert.Equal(40d, Closing(modern, "Песок", "vol", "а) современные")!.Value, 4);     // 12,5 × 3,2
        Assert.False(Present(Closing(modern, "Песок", "qty", "а) современные")), "количество весового переводится");

        // б) исторические — вписанные 10-го (действовали на 15-е).
        var history = Report(Day(15), planned: CurrentObjectsViewModel.PlannedActual, useFactors: true, factorAtPeriodEnd: true,
            useVolume: true);
        Assert.Equal(25d, Closing(history, "Песок", "vol", "б) исторические")!.Value, 4);   // 12,5 × 2
        Assert.False(Present(Closing(history, "Болт", "mass", "б) исторические")), "масса штучного переводится");
    }
    // ================= Тест 51: эталон — цены современные и исторические =================

    /// <summary>Пометить название деньгами: «Валюта» справочника объектов.</summary>
    private void MarkMoney(string name, string currency)
    {
        CatalogRef(name);

        // «Валюта» – столбец самого справочника объектов (решение пользователя, 05.10.2026).
        _db.Repo.SetObjectCurrency(name, currency);
    }

    [Fact]
    public void Тест51_эталон_цены_современные_и_исторические()
    {
        UserSettings.Current.MainCurrency = "RUB";

        // 1-го: денежный объект неосновной валюты — он же эталон; цена 90.
        MarkMoney("Доллар", "USD");
        _db.Repo.AddObjectsWithMerge(_db.Me, null, Day(1),
            new[] { new ObjectAddData(CatalogRef("Доллар"), Day(1), 0, null, 100m) }, NoValues, NoValues);
        Price("Доллар", 90m, Day(1));

        // 5-го: штучный и весовой объекты со своими ценами (в основной валюте).
        Add("Болт", Day(5), Day(5), qty: 4);
        Add("Песок", Day(5), Day(5), mass: 2.5d);
        Price("Болт", 900m, Day(5));
        Price("Песок", 180m, Day(5));

        // 20-го: новая цена эталона — 100.
        Price("Доллар", 100m, Day(20));

        foreach (var (atPeriodEnd, what) in new[] { (false, "а) современные"), (true, "б) исторические") })
        {
            BalanceReportViewModel? report = null;
            UiThread.Run(() =>
            {
                // Цена эталона — тем же путём, каким её читает «Показать» настройки отчёта.
                var setup = new BalanceReportSetupViewModel(_db.Repo, new NoState(_db.Me), _dialog, _shell);
                var currency = setup.CurrencyOfStandard("Доллар");
                Assert.Equal("USD", currency);
                var standardPrice = setup.StandardPriceFor("Доллар", atPeriodEnd ? Day(15) : null);
                _out.WriteLine($"{what}: цена эталона {standardPrice}");

                report = new BalanceReportViewModel(_db.Repo, _shell, _dialog,
                    new BalanceReportParams(new List<int>(), null, Day(15),
                        // Стоимостные остатки в неосновной валюте (уточнение пользователя): только «Стоимость».
                        UseQty: false, UseMass: false, UseSum: false,
                        UseOpening: false, UseTurnover: false, UseClosing: true,
                        TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                        new[] { ByName },
                        UseCost: true, PriceAtPeriodEnd: atPeriodEnd,
                        FilterPlanned: CurrentObjectsViewModel.PlannedActual,
                        ReportCurrency: currency, ReportCurrencyPrice: standardPrice, ReportStandard: "Доллар"));
            });

            if (!atPeriodEnd)
            {
                // а) современные — цена эталона 20-го: 100.
                Assert.Equal(36d, Closing(report!, "Болт", "cost", what));     // 4 × 900 ÷ 100
                Assert.Equal(4.5d, Closing(report!, "Песок", "cost", what));   // 2,5 × 180 ÷ 100
            }
            else
            {
                // б) исторические — цена эталона 1-го: 90.
                Assert.Equal(40d, Closing(report!, "Болт", "cost", what));     // 4 × 900 ÷ 90
                Assert.Equal(5d, Closing(report!, "Песок", "cost", what));     // 2,5 × 180 ÷ 90
            }

            // Сам эталон — по номиналу, в любом случае.
            Assert.Equal(100d, Closing(report!, "Доллар", "cost", what));
        }
    }

    /// <summary>Состояние программы для настройки отчёта: текущий субъект и больше ничего.</summary>
    private sealed class NoState : IAppState
    {
        public NoState(int me) => CurrentSubjectId = me;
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
}
