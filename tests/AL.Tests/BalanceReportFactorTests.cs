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
/// «ОСТАТКИ И ОБОРОТЫ» С КОЭФФИЦИЕНТАМИ ПЕРЕВОДА (тесты пользователя № 3–6, 13.09.2026).
/// У названия в «Архиве цен» два коэффициента — прежний и новый. Отчёт: поля «Остатки»,
/// «Считать коэффициенты перевода» — да; «Современные» — да (берётся новый) либо нет (берётся
/// прежний, действовавший на конец периода). Объект обязан стоять в отчёте и количеством, и
/// массой, а число — сходиться с арифметикой.
///
/// Каждый случай проверяется двумя путями, которыми пользователь открывает отчёт: из настройки
/// («Показать») и двойным щелчком по сохранённому отчёту.
/// </summary>
// Меняет параметры системы (AutoPrice) — не параллельно с другими такими классами.
[Collection("Настройки программы")]
public sealed class BalanceReportFactorTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    /// <summary>Момент прежнего коэффициента — раньше конца периода.</summary>
    private static readonly DateTime OldMoment = new(2026, 2, 1, 12, 0, 0);

    /// <summary>Конец периода отчёта: прежний коэффициент уже действует, новый — ещё нет.</summary>
    private static readonly DateTime PeriodEnd = new(2026, 3, 1, 0, 0, 0);

    /// <summary>Момент нового коэффициента — после конца периода, но не позже «сейчас».</summary>
    private static readonly DateTime NewMoment = new(2026, 4, 1, 12, 0, 0);

    public BalanceReportFactorTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;

        // «Современные» — это «сейчас» Системы: тест не должен зависеть от переведённых часов.
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    // ---------------- заглушки окружения ----------------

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
        public bool AutoPrice { get; set; } = true;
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

    private readonly Dialog _dialog = new();
    private readonly Shell _shell = new();

    // ---------------- данные ----------------

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, int? qty = null, double? mass = null, decimal? sum = null)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, mass, sum) }, NoValues, NoValues);
        return _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
               ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");
    }

    /// <summary>
    /// Два коэффициента в архиве: прежний на <see cref="OldMoment"/>, новый на
    /// <see cref="NewMoment"/>; в справочнике действует новый.
    /// </summary>
    private void TwoFactors(int objectId, string name, bool toMass, double old, double @new)
    {
        Assert.True(_db.Repo.SetObjectFactor(objectId, toMass, @new));   // справочник + строка «сейчас»
        ClearArchive(name);                                              // ровно две строки, как в задаче
        _db.Repo.ArchivePrice(name, null, toMass ? old : null, toMass ? null : old, OldMoment);
        _db.Repo.ArchivePrice(name, null, toMass ? @new : null, toMass ? null : @new, NewMoment);
    }

    private void ClearArchive(string name)
    {
        using var conn = new OleDbConnection($"Provider={_db.DbOptions.Provider};Data Source={_db.DbOptions.Path}");
        conn.Open();
        using var cmd = new OleDbCommand("DELETE FROM [Архив цен] WHERE [Название] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = name;
        cmd.ExecuteNonQuery();
    }

    // ---------------- отчёт ----------------

    /// <summary>Путь, которым открыт отчёт.</summary>
    public enum Path
    {
        Настройка,
        Сохранённый
    }

    private static readonly CharacteristicKey ByName = new("Объект", "Название");

    /// <summary>Остатки по названиям на конец периода: количество и масса, коэффициенты — да.</summary>
    private BalanceReportViewModel Report(Path path, bool modern)
    {
        if (path == Path.Настройка)
        {
            // То же, что собирает «Показать» настройки (BalanceReportSetupViewModel.Show).
            return new BalanceReportViewModel(_db.Repo, _shell, _dialog,
                new BalanceReportParams(new List<int>(), null, PeriodEnd,
                    UseQty: true, UseMass: true, UseSum: false,
                    UseOpening: false, UseTurnover: false, UseClosing: true,
                    TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                    new[] { ByName },
                    UseFactors: true, FactorAtPeriodEnd: !modern, FilterPlanned: null));
        }

        // Показ сохранённого отчёта ставит песочные часы (UiBusy) — это требует потока разметки.
        BalanceReportViewModel? shown = null;
        Exception? failure = null;
        var sta = new System.Threading.Thread(() =>
        {
            try
            {
                shown = ShowSaved(modern);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        sta.SetApartmentState(System.Threading.ApartmentState.STA);
        sta.Start();
        sta.Join();

        if (failure is not null)
        {
            throw new InvalidOperationException("показ сохранённого отчёта упал", failure);
        }

        return shown!;
    }

    /// <summary>Двойной щелчок по сохранённому отчёту («Отчёты пользователя»).</summary>
    private BalanceReportViewModel ShowSaved(bool modern)
    {
        var state = new State { CurrentSubjectId = _db.Me };
        var setup = new BalanceReportSetupViewModel(_db.Repo, state, _dialog, _shell);
        var saved = new SavedReportsViewModel(_db.Repo, _shell, _dialog, state, setup);
        var report = new SavedReport
        {
            Name = "Тест коэффициентов",
            PeriodPreset = BalanceReportSetupViewModel.Custom,
            DateTo = PeriodEnd.ToString(CultureInfo.CurrentCulture),
            UseQuantity = true,
            UseMass = true,
            UseClosing = true,
            FilterPlanned = null,
            SubjectAuto = false,
            Hierarchy = new List<SavedChar> { new() { Category = "Объект", Name = "Название" } }
        };

        // Коэффициенты – параметр системы (перенесены из настройки отчёта, 19.09.2026).
        var (useFactors, atEnd) = (UserSettings.Current.UseFactors, UserSettings.Current.FactorAtPeriodEnd);
        UserSettings.Current.UseFactors = true;
        UserSettings.Current.FactorAtPeriodEnd = !modern;
        try
        {
            saved.ShowCommand.Execute(report);
        }
        finally
        {
            (UserSettings.Current.UseFactors, UserSettings.Current.FactorAtPeriodEnd) = (useFactors, atEnd);
        }

        foreach (var m in _dialog.Messages) _out.WriteLine("сообщение: " + m);
        return Assert.IsType<BalanceReportViewModel>(_shell.Shown);
    }

    /// <summary>Остаток количества и массы в строке названия; пустая ячейка — null.</summary>
    private (double? Qty, double? Mass) Closing(BalanceReportViewModel report, string name)
    {
        var row = report.Rows.FirstOrDefault(r => r.Label == name);
        Assert.True(row is not null, $"в отчёте нет строки «{name}»");

        double? Cell(string key)
        {
            var text = row!.Cells.TryGetValue(key, out var v) ? v.Trim() : string.Empty;
            _out.WriteLine($"{name}: {key} = «{text}»");
            return text.Length == 0
                ? null
                : double.Parse(text.Replace(" ", string.Empty).Replace(" ", string.Empty),
                    CultureInfo.CurrentCulture);
        }

        return (Cell("close_qty"), Cell("close_mass"));
    }

    /// <summary>Пометить название деньгами: «Валюта» во втором уровне справочника объектов.</summary>
    private void MarkMoney(string name, string currency)
    {
        CatalogRef(name);

        // Второй уровень «Названия» с «Валютой» заводит очистка базы, но молча: под нагрузкой
        // параллельных тестов провайдер ей иногда отказывал. Заводим ещё раз (вызов безопасен
        // многократно) и берём имя таблицы из реестра допсправочников.
        var table = string.Empty;
        for (var attempt = 0; attempt < 3 && table.Length == 0; attempt++)
        {
            _db.Repo.EnsureObjectCurrencyField();
            using var probe = new OleDbConnection($"Provider={_db.DbOptions.Provider};Data Source={_db.DbOptions.Path}");
            probe.Open();
            using var find = new OleDbCommand(
                "SELECT [Таблица] FROM [Доп справочники] WHERE [Владелец] = ? AND [Поле] = ?", probe);
            find.Parameters.Add("?", OleDbType.VarWChar).Value = "Справочник объектов";
            find.Parameters.Add("?", OleDbType.VarWChar).Value = "Название";
            table = find.ExecuteScalar() is string t ? t : string.Empty;
        }

        Assert.False(table.Length == 0, "не удалось завести второй уровень «Названия» с «Валютой»");
        using var conn = new OleDbConnection($"Provider={_db.DbOptions.Provider};Data Source={_db.DbOptions.Path}");
        conn.Open();
        using var cmd = new OleDbCommand($"INSERT INTO [{table}] ([Название], [Валюта]) VALUES (?, ?)", conn);
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = name;
        cmd.Parameters.Add("?", OleDbType.VarWChar).Value = currency;
        cmd.ExecuteNonQuery();
    }

    // ================= Тесты 3, 4: штучный, «К→М» =================

    [Theory]
    [InlineData(Path.Настройка)]
    [InlineData(Path.Сохранённый)]
    public void Тест3_Штучный_современные_да_новый_КМ(Path path)
    {
        var bolts = Add("Болт", qty: 7);
        TwoFactors(bolts, "Болт", toMass: true, old: 0.35d, @new: 0.45d);

        var (qty, mass) = Closing(Report(path, modern: true), "Болт");

        Assert.Equal(7d, qty);
        Assert.NotNull(mass);
        Assert.Equal(3.15d, mass!.Value, 4);    // 7 × 0,45
    }

    [Theory]
    [InlineData(Path.Настройка)]
    [InlineData(Path.Сохранённый)]
    public void Тест4_Штучный_современные_нет_прежний_КМ(Path path)
    {
        var bolts = Add("Болт", qty: 7);
        TwoFactors(bolts, "Болт", toMass: true, old: 0.35d, @new: 0.45d);

        var (qty, mass) = Closing(Report(path, modern: false), "Болт");

        Assert.Equal(7d, qty);
        Assert.NotNull(mass);
        Assert.Equal(2.45d, mass!.Value, 4);    // 7 × 0,35
    }

    // ================= Тесты 5, 6: весовой, «М→К» =================

    [Theory]
    [InlineData(Path.Настройка)]
    [InlineData(Path.Сохранённый)]
    public void Тест5_Весовой_современные_да_новый_МК(Path path)
    {
        var sand = Add("Песок", mass: 12.5d);
        TwoFactors(sand, "Песок", toMass: false, old: 2d, @new: 3.2d);

        var (qty, mass) = Closing(Report(path, modern: true), "Песок");

        Assert.Equal(12.5d, mass);
        Assert.Equal(40d, qty);                 // 12,5 × 3,2
    }

    [Theory]
    [InlineData(Path.Настройка)]
    [InlineData(Path.Сохранённый)]
    public void Тест6_Весовой_современные_нет_прежний_МК(Path path)
    {
        var sand = Add("Песок", mass: 12.5d);
        TwoFactors(sand, "Песок", toMass: false, old: 2d, @new: 3.2d);

        var (qty, mass) = Closing(Report(path, modern: false), "Песок");

        Assert.Equal(12.5d, mass);
        Assert.Equal(25d, qty);                 // 12,5 × 2
    }

    // ================= Показ коэффициента: два знака =================

    /// <summary>
    /// КОЭФФИЦИЕНТ В ОТЧЁТЕ — ДВА ЗНАКА, округлённо (решение пользователя, 13.09.2026): и
    /// приклеенным столбцом «Название | К→М», и самостоятельным уровнем. В базе — как было.
    /// </summary>
    [Fact]
    public void Коэффициент_на_экране_с_двумя_знаками_в_базе_как_есть()
    {
        const double tail = 0.6499999999999999;   // так выходит вычисленный вес штуки
        var bolts = Add("Болт", qty: 2);
        Assert.True(_db.Repo.SetObjectFactor(bolts, toMass: true, tail));

        // ОЖИДАЕМОЕ — ОТ ЗНАЧЕНИЯ В БАЗЕ (просьба пользователя): округление этого значения до
        // двух знаков, а не заранее вписанное число.
        var stored = _db.Repo.FactorsOfObject(bolts)!.Value.ToMass!.Value;
        var shown = Math.Round(stored, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.CurrentCulture);

        BalanceReportViewModel Build(CharacteristicKey level) => new(_db.Repo, _shell, _dialog,
            new BalanceReportParams(new List<int>(), null, AppClock.Now,
                UseQty: true, UseMass: true, UseSum: false,
                UseOpening: false, UseTurnover: false, UseClosing: true,
                TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                new[] { level },
                UseFactors: true, FactorAtPeriodEnd: false, FilterPlanned: null));

        // Приклеенным столбцом, как на экране пользователя.
        var attached = Build(ByName with
        {
            Attached = new[] { new CharacteristicKey("Объект", "К→М"), new CharacteristicKey("Объект", "М→К") }
        });
        var row = attached.Rows.Single(r => r.Label == "Болт");
        _out.WriteLine(string.Join("; ", row.Cells.Select(c => $"{c.Key}={c.Value}")));
        Assert.Equal(shown, row.Cells["att0_0"]);

        // Самостоятельным уровнем — подпись строки.
        var level = Build(new CharacteristicKey("Объект", "К→М"));
        Assert.Contains(level.Rows, r => r.Label == shown);

        // В базе значение прежнее, и масса считается по нему (с точностью хранения массы).
        Assert.Equal(tail, stored);
        Assert.Equal(2 * stored, Closing(attached, "Болт").Mass!.Value, 4);
    }

    // ================= Автоцена покупки не стирает коэффициент =================

    /// <summary>
    /// Покупка за деньги пишет цену в «Архив цен». Строка архива хранит ВСЕ ТРИ значения (цену и
    /// оба коэффициента), а отчёт берёт последнюю строку целиком — и строка автоцены без
    /// коэффициентов прежде стирала их: после покупки болтов их масса в отчёте пропадала.
    /// </summary>
    [Fact]
    public void Покупка_с_автоценой_не_стирает_коэффициент()
    {
        var wasAuto = UserSettings.Current.AutoPrice;
        UserSettings.Current.AutoPrice = true;
        try
        {
            var bolts = Add("Болт", qty: 7);
            TwoFactors(bolts, "Болт", toMass: true, old: 0.35d, @new: 0.45d);

            MarkMoney("Рубль", "RUB");
            var rubles = Add("Рубль", sum: 100m);
            var seller = _db.AddSubject("Пётр");

            // Покупка ПОСЛЕ нового коэффициента: 5 болтов за 100 рублей (цена 20).
            var reg = NewMoment.AddDays(1);
            _db.Repo.ExchangeWithoutSync(_db.Me, seller,
                new[] { new MergePartInput(rubles, true, null, null, null) },
                new ExchangeSideInput(reg, reg, null, NoValues, NoValues, NoValues),
                new[] { new PlannedExchangeItem("Болт", 0, 5) },
                new ExchangeSideInput(reg, reg, null, NoValues, NoValues, NoValues),
                mainCurrency: "RUB");

            var (qty, mass) = Closing(new BalanceReportViewModel(_db.Repo, _shell, _dialog,
                new BalanceReportParams(new List<int>(), null, AppClock.Now,
                    UseQty: true, UseMass: true, UseSum: false,
                    UseOpening: false, UseTurnover: false, UseClosing: true,
                    TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                    new[] { ByName },
                    UseFactors: true, FactorAtPeriodEnd: false, FilterPlanned: null)), "Болт");

            Assert.Equal(12d, qty);
            Assert.NotNull(mass);
            Assert.Equal(5.4d, mass!.Value, 4);  // 12 × 0,45
        }
        finally
        {
            UserSettings.Current.AutoPrice = wasAuto;
        }
    }
}
