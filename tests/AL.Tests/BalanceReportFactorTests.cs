using System.Data.OleDb;
using System.Globalization;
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
///
/// 13.10.2026: коэффициенты с количеством – у пар, отчёт количество не переводит (решение пользователя).
/// Тесты 3, 4 (штучный) теперь проверяют, что масса штучного не появляется и при паре «К↔М»; тесты 5, 6
/// (весовой) проверяют прежнее правило «прежний/новый коэффициент» на коэффициенте названия «М↔О»
/// (объём весового), а количество весового не переводится.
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
    private void TwoFactors(int objectId, string name, double old, double @new)
    {
        // Коэффициент названия «М↔О» (с 13.10.2026 «К↔М» у названия нет – он у пары).
        Assert.True(_db.Repo.SetObjectFactor(objectId, Factors.MassVolume, @new));   // справочник + строка «сейчас»
        ClearArchive(name);                                              // ровно две строки, как в задаче
        _db.Repo.ArchivePrice(name, null, FactorValues.Empty.With(Factors.MassVolume, old), OldMoment);
        _db.Repo.ArchivePrice(name, null, FactorValues.Empty.With(Factors.MassVolume, @new), NewMoment);
    }

    private void ClearArchive(string name)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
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
                    UseFactors: true, FactorAtPeriodEnd: !modern, FilterPlanned: null, UseVolume: true));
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
            UseVolume = true,
            UseClosing = true,
            UseFactors = true,
            FactorAtPeriodEnd = !modern,
            FilterPlanned = null,
            SubjectAuto = false,
            Hierarchy = new List<SavedChar> { new() { Category = "Объект", Name = "Название" } }
        };

        // Сохранённый отчёт использует свои настройки, даже если прежние общие противоположны.
        var (useFactors, atEnd) = (UserSettings.Current.UseFactors, UserSettings.Current.FactorAtPeriodEnd);
        UserSettings.Current.UseFactors = false;
        UserSettings.Current.FactorAtPeriodEnd = modern;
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
        var (qty, mass, _) = ClosingAll(report, name);
        return (qty, mass);
    }

    /// <summary>Остаток количества, массы и объёма в строке названия; пустая ячейка (и «0») — null.</summary>
    private (double? Qty, double? Mass, double? Volume) ClosingAll(BalanceReportViewModel report, string name)
    {
        var row = report.Rows.FirstOrDefault(r => r.Label == name);
        Assert.True(row is not null, $"в отчёте нет строки «{name}»");

        double? Cell(string key)
        {
            var text = row!.Cells.TryGetValue(key, out var v) ? v.Trim() : string.Empty;
            _out.WriteLine($"{name}: {key} = «{text}»");
            return text.Length == 0 || text == "×" || text == "?"
                ? null
                : double.Parse(text.Replace(" ", string.Empty).Replace(" ", string.Empty),
                    CultureInfo.CurrentCulture);
        }

        static double? NonZero(double? v) => v is 0d ? null : v;
        return (NonZero(Cell("close_qty")), NonZero(Cell("close_mass")), NonZero(Cell("close_vol")));
    }

    /// <summary>Пометить название деньгами: «Валюта» справочника объектов.</summary>
    private void MarkMoney(string name, string currency)
    {
        CatalogRef(name);

        // «Валюта» – столбец самого справочника объектов (решение пользователя, 05.10.2026).
        _db.Repo.SetObjectCurrency(name, currency);
    }

    // ================= Тесты 3, 4: штучный – масса не переводится =================

    /// <summary>
    /// 13.10.2026: коэффициенты с количеством – у пар, отчёт количество не переводит. Прежде масса болтов
    /// бралась по «К↔М» названия (7 × 0,45 либо 7 × 0,35); теперь у названия «К↔М» нет, а пара «Болт → Лом»
    /// – не свойство болта: массы в отчёте нет ни при современных, ни при исторических коэффициентах.
    /// </summary>
    [Theory]
    [InlineData(Path.Настройка)]
    [InlineData(Path.Сохранённый)]
    public void Тест3_Штучный_современные_да_масса_не_переводится(Path path)
    {
        Add("Болт", qty: 7);
        Add("Лом", mass: 1d);
        Assert.Null(_db.Repo.SavePairFactor(null, Factors.QtyMass, "Болт", "Лом", 0.45d));

        var (qty, mass) = Closing(Report(path, modern: true), "Болт");

        Assert.Equal(7d, qty);
        Assert.Null(mass);
    }

    [Theory]
    [InlineData(Path.Настройка)]
    [InlineData(Path.Сохранённый)]
    public void Тест4_Штучный_современные_нет_масса_не_переводится(Path path)
    {
        Add("Болт", qty: 7);
        Add("Лом", mass: 1d);
        Assert.Null(_db.Repo.SavePairFactor(null, Factors.QtyMass, "Болт", "Лом", 0.35d));

        var (qty, mass) = Closing(Report(path, modern: false), "Болт");

        Assert.Equal(7d, qty);
        Assert.Null(mass);
    }

    // ================= Тесты 5, 6: весовой, «М↔О» (объём на единицу массы) =================

    [Theory]
    [InlineData(Path.Настройка)]
    [InlineData(Path.Сохранённый)]
    public void Тест5_Весовой_современные_да_новый_МО(Path path)
    {
        var sand = Add("Песок", mass: 12.5d);
        TwoFactors(sand, "Песок", old: 2d, @new: 3.2d);

        var (qty, mass, volume) = ClosingAll(Report(path, modern: true), "Песок");

        Assert.Equal(12.5d, mass);
        Assert.NotNull(volume);
        Assert.Equal(40d, volume!.Value, 4);    // 12,5 × 3,2
        Assert.Null(qty);                       // количество весового не переводится (13.10.2026)
    }

    [Theory]
    [InlineData(Path.Настройка)]
    [InlineData(Path.Сохранённый)]
    public void Тест6_Весовой_современные_нет_прежний_МО(Path path)
    {
        var sand = Add("Песок", mass: 12.5d);
        TwoFactors(sand, "Песок", old: 2d, @new: 3.2d);

        var (qty, mass, volume) = ClosingAll(Report(path, modern: false), "Песок");

        Assert.Equal(12.5d, mass);
        Assert.NotNull(volume);
        Assert.Equal(25d, volume!.Value, 4);    // 12,5 × 2
        Assert.Null(qty);
    }

    [Fact]
    public void Трассировка_коэффициенты_на_момент_узла_и_текущий_с_сохранением_записанных_величин()
    {
        var catalog = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Коэффициенты трассировки" });
        Assert.True(_db.Repo.SetNameFactor("Коэффициенты трассировки", Factors.MassVolume, 3.2d));
        ClearArchive("Коэффициенты трассировки");
        _db.Repo.ArchivePrice("Коэффициенты трассировки", null, FactorValues.Empty.With(Factors.MassVolume, 2d), OldMoment);
        _db.Repo.ArchivePrice("Коэффициенты трассировки", null, FactorValues.Empty.With(Factors.MassVolume, 3.2d), NewMoment);
        var values = Amounts.Single(Measures.Mass, 10m);
        var result = _db.Repo.AmountsAtMoments(new (int, Amounts?, DateTime)[]
        {
            (catalog, values, PeriodEnd),
            (catalog, values, AppClock.Now),
            (catalog, values.With(Measures.Volume, 42m), AppClock.Now),
            (catalog, null, AppClock.Now),
            (catalog, Amounts.Single(Measures.Sum, 100m), AppClock.Now)
        });
        Assert.Equal(20m, result[0]!.Value[Measures.Volume]);
        Assert.Equal(32m, result[1]!.Value[Measures.Volume]);
        Assert.Equal(10m, result[1]!.Value[Measures.Mass]);
        Assert.Equal(42m, result[2]!.Value[Measures.Volume]);
        Assert.Null(result[3]);
        Assert.Null(result[4]!.Value[Measures.Mass]);
    }

    /// <summary>
    /// ТЕСТ 276: ИСТОРИЧЕСКОГО КОЭФФИЦИЕНТА НЕТ – ЕГО НЕТ (решение пользователя, 15.10.2026; 01.10–15.10.2026 брался самый ранний):
    /// оба коэффициента записаны позже конца периода – переводить нечем, объём пуст.
    /// 13.10.2026: на коэффициенте названия «М↔О» (у названия «К↔М» больше нет).
    /// </summary>
    [Fact]
    public void Исторического_коэффициента_нет_переводить_нечем()
    {
        var sand = Add("Песок", mass: 7d);
        Assert.True(_db.Repo.SetObjectFactor(sand, Factors.MassVolume, 0.45d));
        ClearArchive("Песок");
        _db.Repo.ArchivePrice("Песок", null, FactorValues.Empty.With(Factors.MassVolume, 0.35d), NewMoment);
        _db.Repo.ArchivePrice("Песок", null, FactorValues.Empty.With(Factors.MassVolume, 0.45d), NewMoment.AddMonths(1));

        var (_, mass, volume) = ClosingAll(Report(Path.Настройка, modern: false), "Песок");

        Assert.Equal(7d, mass);
        Assert.Null(volume);   // на конец периода коэффициента ещё не было
    }

    // ================= Показ коэффициента: два знака =================

    /// <summary>
    /// КОЭФФИЦИЕНТ В ОТЧЁТЕ — ДВА ЗНАКА, округлённо (решение пользователя, 13.09.2026): и
    /// приклеенным столбцом «Название | М↔О», и самостоятельным уровнем. В базе — как было.
    /// 13.10.2026: на «М↔О» – «К↔М» у названия больше нет.
    /// </summary>
    [Fact]
    public void Коэффициент_на_экране_с_двумя_знаками_в_базе_как_есть()
    {
        const double tail = 0.6499999999999999;   // так выходит вычисленный коэффициент
        var sand = Add("Песок", mass: 2d);
        Assert.True(_db.Repo.SetObjectFactor(sand, Factors.MassVolume, tail));

        // ОЖИДАЕМОЕ — ОТ ЗНАЧЕНИЯ В БАЗЕ (просьба пользователя): округление этого значения до
        // двух знаков, а не заранее вписанное число.
        var stored = _db.Repo.FactorsOfObject(sand)!.Value[Factors.MassVolume]!.Value;
        var shown = Math.Round(stored, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.CurrentCulture);

        BalanceReportViewModel Build(CharacteristicKey level) => new(_db.Repo, _shell, _dialog,
            new BalanceReportParams(new List<int>(), null, AppClock.Now,
                UseQty: true, UseMass: true, UseSum: false,
                UseOpening: false, UseTurnover: false, UseClosing: true,
                TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                new[] { level },
                UseFactors: true, FactorAtPeriodEnd: false, FilterPlanned: null, UseVolume: true));

        // Приклеенным столбцом, как на экране пользователя.
        var attached = Build(ByName with
        {
            Attached = new[] { new CharacteristicKey("Объект", "М↔О"), new CharacteristicKey("Объект", "М↔Д") }
        });
        var row = attached.Rows.Single(r => r.Label == "Песок");
        _out.WriteLine(string.Join("; ", row.Cells.Select(c => $"{c.Key}={c.Value}")));
        Assert.Equal(shown, row.Cells["att0_0"]);

        // Самостоятельным уровнем — подпись строки.
        var level = Build(new CharacteristicKey("Объект", "М↔О"));
        Assert.Contains(level.Rows, r => r.Label == shown);

        // В базе значение прежнее, и объём считается по нему (с точностью хранения).
        Assert.Equal(tail, stored);
        Assert.Equal(2 * stored, ClosingAll(attached, "Песок").Volume!.Value, 4);
    }

    // ================= Автоцена покупки не стирает коэффициент =================

    /// <summary>
    /// Покупка за деньги пишет цену в «Архив цен». Строка архива хранит цену и все коэффициенты
    /// названия, а отчёт берёт последнюю строку целиком — и строка автоцены без коэффициентов
    /// прежде стирала их: после покупки болтов их масса в отчёте пропадала. 13.10.2026: на весовом
    /// с «М↔О» (коэффициенты с количеством – у пар, отчёт количество не переводит).
    /// </summary>
    [Fact]
    public void Покупка_с_автоценой_не_стирает_коэффициент()
    {
        var wasAuto = UserSettings.Current.AutoPrice;
        UserSettings.Current.AutoPrice = true;
        try
        {
            var sand = Add("Песок", mass: 7d);
            TwoFactors(sand, "Песок", old: 2d, @new: 3.2d);

            MarkMoney("Рубль", "RUB");
            var rubles = Add("Рубль", sum: 100m);
            var seller = _db.AddSubject("Пётр");

            // Покупка ПОСЛЕ нового коэффициента: 5 кг песка за 100 рублей (цена 20).
            var reg = NewMoment.AddDays(1);
            _db.Repo.ExchangeWithoutSync(_db.Me, seller,
                new[] { new MergePartInput(rubles, true, null, null, null) },
                new ExchangeSideInput(reg, reg, null, NoValues, NoValues, NoValues),
                new[] { new PlannedExchangeItem("Песок", Measures.Mass.Code, 5) },
                new ExchangeSideInput(reg, reg, null, NoValues, NoValues, NoValues),
                mainCurrency: "RUB");

            var (_, mass, volume) = ClosingAll(new BalanceReportViewModel(_db.Repo, _shell, _dialog,
                new BalanceReportParams(new List<int>(), null, AppClock.Now,
                    UseQty: true, UseMass: true, UseSum: false,
                    UseOpening: false, UseTurnover: false, UseClosing: true,
                    TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                    new[] { ByName },
                    UseFactors: true, FactorAtPeriodEnd: false, FilterPlanned: null, UseVolume: true)), "Песок");

            Assert.Equal(12d, mass);
            Assert.NotNull(volume);
            Assert.Equal(38.4d, volume!.Value, 4);  // 12 × 3,2
        }
        finally
        {
            UserSettings.Current.AutoPrice = wasAuto;
        }
    }
}
