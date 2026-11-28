using System.ComponentModel;
using System.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// НОВЫЕ ЗНАЧЕНИЯ ОТБОРОВ (решение пользователя, 16.09.2026, по итогам теста № 40).
/// «Пл»: «Просроченное» — только просроченные плановые; «Не просроченное» — ВСЁ, кроме них.
/// «К»: «≥ 0» (не отрицательное, весовые и денежные остаются), «> 0» (настоящие штуки) и
/// «0 ≤ К ≤ 1» (прежнее «≤ 1», но без минусов).
/// Навязанные отборы окон: «Собрать», «Сплавить», «Разложить» — «≥ 0»;
/// «Разрезать», «Разобрать» — «0 ≤ К ≤ 1»; «Разделить» — «> 1», как и было.
/// </summary>
public sealed class FilterValuesTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    /// <summary>Срок планового объекта, который ещё не подошёл.</summary>
    private readonly DateTime _term = DateTime.Today.AddDays(10).AddHours(12);

    public FilterValuesTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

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
    private IAppState NewState() => new State { CurrentSubjectId = _db.Me };

    // ---------------- данные ----------------

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private void Add(string name, int? qty = null, double? mass = null, DateTime? operation = null)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), operation ?? moment, qty, mass, null) }, NoValues, NoValues);
    }

    /// <summary>Названия строк, показанных окном (с отбором, который на нём стои́т).</summary>
    private List<string> Names(CurrentObjectsViewModel vm)
    {
        var names = new List<string>();
        if (vm.View is null)
        {
            return names;
        }

        foreach (DataRowView r in vm.View)
        {
            names.Add(r["Название"]?.ToString()?.Trim() ?? string.Empty);
        }

        names.Sort(StringComparer.Ordinal);
        return names;
    }

    /// <summary>«Все объекты» — свободны все отборы, видно и плановое, и отрицательное.</summary>
    private CurrentObjectsViewModel AllObjects()
    {
        var vm = ObjectListTestFactory.All(_db.Repo, NewState(), _dialog, _shell);
        vm.Activate();
        return vm;
    }

    // ================= «Пл»: просроченное и не просроченное =================

    [Fact]
    public void Отбор_Пл_просроченное_и_не_просроченное()
    {
        // Фактический объект; плановый в срок; плановый ПРОСРОЧЕННЫЙ (срок в январе, а сейчас позже).
        Add("Болт", qty: 5);
        Add("Гвоздь", qty: 4, operation: _term);
        Add("Скоба", qty: 3, operation: _t0.AddDays(1));

        var vm = AllObjects();
        _out.WriteLine("всё: " + string.Join(", ", Names(vm)));
        Assert.Equal(new[] { "Болт", "Гвоздь", "Скоба" }, Names(vm));

        vm.FilterPlanned = CurrentObjectsViewModel.PlannedOverdue;
        _out.WriteLine("просроченное: " + string.Join(", ", Names(vm)));
        Assert.Equal(new[] { "Скоба" }, Names(vm));

        // «Не просроченное» — всё, кроме просроченных: и фактические, и плановые в срок.
        vm.FilterPlanned = CurrentObjectsViewModel.PlannedNotOverdue;
        _out.WriteLine("не просроченное: " + string.Join(", ", Names(vm)));
        Assert.Equal(new[] { "Болт", "Гвоздь" }, Names(vm));

        // Прежние значения отбора не изменились.
        vm.FilterPlanned = CurrentObjectsViewModel.PlannedActual;
        Assert.Equal(new[] { "Болт" }, Names(vm));
        vm.FilterPlanned = CurrentObjectsViewModel.PlannedAny;
        Assert.Equal(new[] { "Гвоздь", "Скоба" }, Names(vm));
        vm.FilterPlanned = null;
        // Снятие отбора Пл возвращает момент отбора к текущему; будущий срок снова за его пределами.
        Assert.Equal(new[] { "Болт", "Скоба" }, Names(vm));
    }

    // ================= «К»: > 0, ≥ 0, 0 ≤ К ≤ 1 =================

    [Theory]
    [InlineData(">0", "Болт,Гайка")]
    [InlineData(">=0", "Болт,Гайка,Песок")]
    [InlineData("0..1", "Гайка,Песок")]
    [InlineData("<0", "Скоба")]
    [InlineData("<=1", "Гайка,Песок,Скоба")]
    [InlineData("=1", "Гайка")]
    [InlineData(">1", "Болт")]
    public void Отбор_К_по_количеству(string filter, string expected)
    {
        Add("Болт", qty: 5);
        Add("Гайка", qty: 1);
        Add("Песок", mass: 2.5);                                   // весовой: количество 0
        _db.Repo.RegisterPlannedDeparture(_db.Me, "Скоба", 0, 3m, _term, null);   // отрицательный

        var vm = AllObjects();
        vm.FilterQuantity = filter;
        var names = Names(vm);
        _out.WriteLine($"«{filter}»: {string.Join(", ", names)}");
        Assert.Equal(expected.Split(','), names);
    }

    /// <summary>
    /// «К» – ТОЛЬКО КОЛИЧЕСТВО (решение пользователя, 03.10.2026): у весовых, объёмных, протяжённых, плоских объектов
    /// его нет – для отбора это 0, и знак их других величин отбор не смотрит (отрицательный нештучный объект
    /// отлавливается при переходе в следующее окно – см. тест ниже). Поэтому они в «≥ 0», «0…1», «≤ 1» и ни в
    /// «&lt; 0», ни в «&gt; 0», «= 1», «&gt; 1».
    /// </summary>
    [Theory]
    [InlineData(">0", "")]
    [InlineData(">=0", "Гравий,Кабель,Краска,Плита,Плёнка")]
    [InlineData("0..1", "Гравий,Кабель,Краска,Плита,Плёнка")]
    [InlineData("<0", "")]
    [InlineData("<=1", "Гравий,Кабель,Краска,Плита,Плёнка")]
    [InlineData("=1", "")]
    [InlineData(">1", "")]
    public void Отбор_К_только_количество(string filter, string expected)
    {
        using var shown = new MeasuresShown();
        foreach (var (name, measure, value) in new[]
                 {
                     ("Краска", Measures.Volume, 3m), ("Кабель", Measures.Length, 20m), ("Плита", Measures.Area, 2m)
                 })
        {
            var moment = Moment();
            _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
                new[] { new ObjectAddData(CatalogRef(name), moment, null, null, null, Values: Amounts.Single(measure, value)) },
                NoValues, NoValues);
        }

        _db.Repo.RegisterPlannedDeparture(_db.Me, "Плёнка", Measures.Area.Code, 4m, _term, null);    // П −4
        _db.Repo.RegisterPlannedDeparture(_db.Me, "Гравий", Measures.Mass.Code, 2m, _term, null);    // М −2

        var vm = AllObjects();
        vm.FilterQuantity = filter;
        var names = Names(vm);
        _out.WriteLine($"«{filter}»: {string.Join(", ", names)}");
        Assert.Equal(expected.Length == 0 ? Array.Empty<string>() : expected.Split(','), names);
    }

    /// <summary>
    /// ОКНА, ГДЕ ТРУДЯТСЯ НАД ОБЪЕКТОМ (ошибка пользователя, 03.10.2026: в «Выплатить зарплату» не было плоских «Листов»):
    /// вторые окна зарплаты и амортизации и «Отработать» навязывают «К ≥ 0» – нештучные объекты видны; отрицательный
    /// нештучный (плановое выбытие) тоже виден, но при переходе в следующее окно отклоняется.
    /// </summary>
    [Fact]
    public void Окна_труда_видят_нештучные_а_отрицательные_отклоняют()
    {
        using var shown = new MeasuresShown();
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef("Лист 1"), moment, null, null, null, Values: Amounts.Single(Measures.Area, 2m)) },
            NoValues, NoValues);
        Add("Болт", qty: 5);
        _db.Repo.RegisterPlannedDeparture(_db.Me, "Плёнка", Measures.Area.Code, 4m, _term, null);   // П −4

        // «Выполнить работу», предметы: отбора «К» нет, отрицательные принимаются (решение пользователя, 10.10.2026).
        var targets = new WorkTargetsViewModel(_db.Repo, NewState(), _dialog, _shell, _db.Me, Array.Empty<WorkTool>(),
            Array.Empty<WorkPaymentDraft>());
        targets.Activate();
        Assert.NotEqual(">=0", targets.FilterQuantity);
        var film = AllObjects().View!.Cast<DataRowView>().Where(r => r["Название"]?.ToString()?.Trim() == "Плёнка").ToList();
        Assert.False(targets.RejectNegativeSelection(film));
    }

    // ================= навязанные отборы окон =================

    public static IEnumerable<object[]> LockedQuantities => new[]
    {
        new object[] { "Собрать", ">=0" },
        new object[] { "Сплавить", ">=0" },
        new object[] { "Разложить", ">=0" },
        new object[] { "Разрезать", "0..1" },
        new object[] { "Разобрать", "0..1" },
        new object[] { "Разделить", ">1" }
    };

    [Theory]
    [MemberData(nameof(LockedQuantities))]
    public void Навязанный_отбор_количества_окна(string window, string expected)
    {
        CurrentObjectsViewModel vm = window switch
        {
            "Собрать" => new MergeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
            "Сплавить" => new MixObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
            "Разложить" => new DecomposeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
            "Разрезать" => new SplitObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
            "Разобрать" => new DisassembleObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
            "Разделить" => new DivideObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
            _ => throw new ArgumentOutOfRangeException(nameof(window))
        };

        vm.Activate();
        _out.WriteLine($"«{window}»: К = {vm.FilterQuantity}, плашка заперта = {!vm.QuantityFilterEnabled}");

        // Отбор выставлен и заперт: пользователь видит, по какому признаку отобран список.
        Assert.Equal(expected, vm.FilterQuantity);
        Assert.False(vm.QuantityFilterEnabled);
    }

    /// <summary>
    /// ОТРИЦАТЕЛЬНЫЙ ПЛАНОВЫЙ ОБЪЕКТ БОЛЬШЕ НЕ ПОКАЗЫВАЕТСЯ В ЭТИХ ОКНАХ (тест № 40): прежде
    /// «Собрать», «Разрезать», «Сплавить» его показывали, хотя операция его
    /// не принимает. Весовой объект (количество 0) при этом остаётся на месте.
    /// </summary>
    [Theory]
    [InlineData("Собрать")]
    [InlineData("Сплавить")]
    [InlineData("Разрезать")]
    public void Отрицательный_не_показывается_а_весовой_остаётся(string window)
    {
        Add("Песок", mass: 2.5);
        _db.Repo.RegisterPlannedDeparture(_db.Me, "Скоба", 0, 3m, _term, null);

        CurrentObjectsViewModel vm = window switch
        {
            "Собрать" => new MergeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
            "Сплавить" => new MixObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
            "Разрезать" => new SplitObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
            _ => throw new ArgumentOutOfRangeException(nameof(window))
        };

        vm.Activate();
        var names = Names(vm);
        _out.WriteLine($"«{window}»: {string.Join(", ", names)}");

        Assert.DoesNotContain("Скоба", names);
        Assert.Contains("Песок", names);
    }
}
