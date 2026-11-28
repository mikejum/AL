using System.ComponentModel;
using System.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 88 (решение пользователя, 24.09.2026). «6. РАСПЛАВИТЬ/СМЕШАТЬ» – ОДИН ПУНКТ ВМЕСТО
/// «6. Сплавить/Смешать» и «7. Расплавить»; номера операций прежние. Первое окно отбирает как
/// «Сплавить» (составность не навязана); при переходе во второе окно один объект расплавляется
/// (операция 7) либо сплавляется по штукам (операция 6), несколько – сплавляются (операция 6),
/// а один элементарный в количестве 1 отвергается с подсказкой. Пункты «Действий» после шестого
/// перенумерованы, «Поставщики объекта» стоят перед «Историей объекта» (9 и 10).
/// </summary>
public sealed class MeltMenuMergeTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;

    public MeltMenuMergeTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public int Confirms { get; private set; }
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);
        public bool Confirm(string message, string title = "Подтверждение") { Confirms++; return true; }
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    /// <summary>Второе окно «открывается» и сразу закрывается отказом; что показано – запоминается.</summary>
    private sealed class Shell : IShellHost
    {
        public List<object> Shown { get; } = new();
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) { Shown.Add(content); return false; }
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

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private static DateTime Now() { var n = DateTime.Now; return new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, n.Second); }

    private int Add(string name, int qty, double? mass = null)
    {
        var m = Now().AddMinutes(-3);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m,
            new[] { new ObjectAddData(CatalogRef(name), m, qty, mass, (decimal?)null) }, NoValues, NoValues);
        return _db.LiveObjectIds().Max();
    }

    private int Merge(string name, params int[] ids)
    {
        CatalogRef(name);
        var m = Now().AddMinutes(-2);
        _db.Repo.MergeObjectParts(ids.Select(i => new MergePartInput(i, true, null, null, null)).ToList(),
            m, m, name, new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 1, newMass: null);
        return _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)!.Value;
    }

    /// <summary>Строки окна «6. Расплавить/Смешать» по названиям – то, что пользователь кладёт в выбор.</summary>
    private static List<DataRowView> Rows(MixObjectsViewModel vm, params string[] names)
    {
        vm.Activate();
        Assert.NotNull(vm.View);
        var all = vm.View!.Cast<DataRowView>().ToList();
        return names.Select(n => all.First(r => (r["Название"]?.ToString() ?? string.Empty).Trim() == n)).ToList();
    }

    [Fact]
    public void Один_составной_объект_расплавляется_а_несколько_сплавляются()
    {
        Merge("Узел", Add("Болт", 1), Add("Гайка", 1));
        Add("Песок", 0, 10d);
        Add("Глина", 0, 5d);
        Add("Винт", 4);
        Add("Шайба", 1);

        var vm = new MixObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
        Assert.Equal("5. Расплавить/Смешать", vm.MenuTitle);   // с 07.10.2026 – номер в списке «2. Выбрать объект»
        Assert.Equal(1, vm.MinChosen);

        // Составной объект в первом окне ЕСТЬ: отбор – прежний отбор «Сплавить», составность не навязана.
        var node = Rows(vm, "Узел");
        _shell.Shown.Clear();
        vm.RunSelectionAction(node);
        var remelt = Assert.IsType<RemeltOperationViewModel>(Assert.Single(_shell.Shown));
        Assert.Equal("Расплавить", remelt.CommitText);
        Assert.Equal(1, _dialog.Confirms); // вопрос о потере структуры – как у прежнего «Расплавить»

        // Один объект количеством больше 1 – сплавляется по штукам (то же окно в режиме единиц).
        _shell.Shown.Clear();
        vm.RunSelectionAction(Rows(vm, "Винт"));
        var units = Assert.IsType<RemeltOperationViewModel>(Assert.Single(_shell.Shown));
        Assert.Equal("Сплавить", units.CommitText);

        // Несколько объектов – обычное смешивание.
        _shell.Shown.Clear();
        vm.RunSelectionAction(Rows(vm, "Песок", "Глина"));
        Assert.IsType<MergeOperationViewModel>(Assert.Single(_shell.Shown));

        // Один элементарный в количестве 1 – отказ с подсказкой, окно не открывается.
        _shell.Shown.Clear();
        _dialog.Messages.Clear();
        Assert.False(vm.RunSelectionAction(Rows(vm, "Шайба")));
        Assert.Empty(_shell.Shown);
        var msg = Assert.Single(_dialog.Messages);
        _out.WriteLine(msg);
        Assert.Contains("не составной", msg);
        Assert.Contains("«Изменить»", msg);

        // Ни одного объекта – своё сообщение (минимум – один объект, а не два).
        _dialog.Messages.Clear();
        Assert.False(vm.RunSelectionAction(new List<DataRowView>()));
        Assert.Contains("хотя бы один объект", Assert.Single(_dialog.Messages));
    }

    [Fact]
    public void Пункты_меню_перенумерованы_а_Поставщики_перед_Историей()
    {
        // С 28.10.2026 отчёты находятся в отдельном разделе, а кнопка «Объекты» предлагает пять сгруппированных действий.
        var reports = new ReportsViewModel(_db.Repo, NewState(), _dialog, _shell);
        var ops = new OperationsViewModel(
            new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, _dialog, _shell),
            _db.Repo, NewState(), _dialog, _shell, reports);
        Assert.Equal(new[] { "1. Принять", "2. Соединить", "3. Разделить", "4. Изменить", "5. Отправить" },
            ops.Objects.Entries.Select(e => e.ListText));
        var menu = ops.Objects.Entries.Select(e => e.ListText).ToList();
        _out.WriteLine(string.Join(" | ", menu));
        Assert.Same(reports.SavedReports, reports.Children[0]);
        Assert.Equal(3, reports.Children.Count);
        Assert.Equal(new[] { "1. Объекты", "2. Операции", "3. Извещения" },
                // (12.10.2026: «Отчёты пользователя» – первое окно «Остатков и оборотов», пунктом их нет; 13.10.2026: «4. Трассировка»)
            ops.Children.Select(c => c.MenuTitle).ToArray());

        // Номера действий в компактном списке – подряд.
        for (var i = 0; i < menu.Count; i++)
        {
            Assert.StartsWith($"{i + 1}. ", menu[i]);
        }
    }

    [Fact]
    public void Подсказки_к_сокращениям_полей()
    {
        // С этапа 4 «новых измерителей» – один «К↔М» и пары с объёмом, длиной, площадью.
        Assert.Equal("Количество ↔ Масса", AL.Views.TraitTooltipConverter.FullNameOf("К↔М"));
        Assert.Equal("Масса ↔ Объём", AL.Views.TraitTooltipConverter.FullNameOf("М↔О"));
        Assert.Null(AL.Views.TraitTooltipConverter.FullNameOf("М→К"));
        Assert.Equal("Формат", AL.Views.TraitTooltipConverter.FullNameOf("Фт"));
        Assert.Equal("Составные части", AL.Views.TraitTooltipConverter.FullNameOf("Сч"));
        Assert.Equal("Вещественный состав", AL.Views.TraitTooltipConverter.FullNameOf("Вщ"));
        Assert.Equal("Планирование", AL.Views.TraitTooltipConverter.FullNameOf("Пл"));
        Assert.Equal("Резервирование", AL.Views.TraitTooltipConverter.FullNameOf("Рз"));
        Assert.Null(AL.Views.TraitTooltipConverter.FullNameOf("Название"));
        Assert.Null(AL.Views.TraitTooltipConverter.FullNameOf(null));
    }
}
