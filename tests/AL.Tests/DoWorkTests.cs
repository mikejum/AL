using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 182 (задание пользователя, 08.10.2026, этап 3; Труд – 10.10.2026): «Выполнить работу» – одним блоком (действие 21): Труд
/// предметам плюсом (пользовательское «Изменить»), орудиям – та же величина минусом (служебное), строки «Амортизации», резервирование
/// незарезервированной вещи (только при включённом резервировании), выплаты работникам – каждая отдельной передачей.
/// «Один ко многим» либо «много к одному», «много ко многим» – отказ.
/// </summary>
[Collection("Настройки программы")]
public sealed class DoWorkTests : IDisposable
{
    private readonly TestBase _db = new();

    public DoWorkTests() => _db.Repo.EnsureSelfSubjectObject();

    public void Dispose() => _db.Dispose();

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private static readonly DateTime M = new(2026, 1, 1, 10, 0, 0);

    private OleDbConnection Open()
    {
        var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        return conn;
    }

    private void Add(string name, int? qty, decimal? sum = null)
    {
        var id = Convert.ToInt32(_db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name }));
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(id, M, qty, null, sum) }, NoValues, NoValues);
    }

    private IReadOnlyList<MergeObjectInfo> Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name).ToList();

    private MergeObjectInfo One(string name) => Live(name).Single();

    private ExchangeSideInput Side(DateTime at) => new(at, at, null, NoValues, NoValues, NoValues);

    /// <summary>Число пар воздействия «орудие → предмет» (14.10.2026 – из «Операций»).</summary>
    private int LogRows() => _db.Repo.GetLaborPairs().Count;

    private int BlockAction()
    {
        using var conn = Open();
        using var cmd = new OleDbCommand("SELECT TOP 1 [Действие] FROM [Операционные блоки] ORDER BY [ID] DESC", conn);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    [Fact]
    public void а_Объект_субъект_на_два_предмета()
    {
        Add("Стул", 1);
        Add("Стол", 1);
        var at = M.AddHours(1);
        _db.Repo.PerformWork(new WorkDoneInput(_db.Me, new[] { new WorkToolInput(One("Я сам").Id, 6d) },
                new[] { One("Стул").Id, One("Стол").Id }, Array.Empty<WorkPayment>(), Side(at), at),
            new[] { 3d, 3d });

        Assert.Equal(3d, One("Стул").WorkTime);
        Assert.Equal(3d, One("Стол").WorkTime);
        Assert.Equal(-6d, One("Я сам").WorkTime);
        Assert.Equal(2, LogRows());
        Assert.Equal(AccessReferenceRepository.DoWorkAction, BlockAction());
    }

    [Fact]
    public void б_Много_орудий_на_один_предмет()
    {
        Add("Молоток", 1);
        Add("Стул", 1);
        var at = M.AddHours(1);
        using var _ = TestBase.Reserve(false);
        _db.Repo.PerformWork(new WorkDoneInput(_db.Me,
                new[] { new WorkToolInput(One("Молоток").Id, 2d), new WorkToolInput(One("Я сам").Id, 3d) },
                new[] { One("Стул").Id }, Array.Empty<WorkPayment>(), Side(at), at),
            new[] { 5d });

        Assert.Equal(5d, One("Стул").WorkTime);
        Assert.Equal(-2d, One("Молоток").WorkTime);
        Assert.Equal(-3d, One("Я сам").WorkTime);
        Assert.False(One("Молоток").Reserved);
    }

    [Fact]
    public void в_Много_ко_многим_разрешено()
    {
        Add("Молоток", 1);
        Add("Стул", 1);
        Add("Стол", 1);
        var at = M.AddHours(1);
        // Решение пользователя, 10.10.2026: прежде – отказ. Работа 5 ч поровну по названиям: орудиям по 2,5, предметам по 2,5.
        _db.Repo.PerformWork(new WorkDoneInput(_db.Me,
                new[] { new WorkToolInput(One("Молоток").Id, 2.5d), new WorkToolInput(One("Я сам").Id, 2.5d) },
                new[] { One("Стул").Id, One("Стол").Id }, Array.Empty<WorkPayment>(), Side(at), at),
            new[] { 2.5d, 2.5d });
        Assert.Equal(2.5d, One("Стул").WorkTime);
        Assert.Equal(2.5d, One("Стол").WorkTime);
        Assert.Equal(-2.5d, One("Молоток").WorkTime);
        Assert.Equal(-2.5d, One("Я сам").WorkTime);
        Assert.Equal(4, LogRows());   // орудие × предмет
    }

    [Fact]
    public void г_Незарезервированное_орудие_резервируется_в_блоке()
    {
        Add("Станок", 1);
        Add("Деталь", 1);
        var at = M.AddHours(1);
        using var _ = TestBase.Reserve(true);
        _db.Repo.PerformWork(new WorkDoneInput(_db.Me,
                new[] { new WorkToolInput(One("Станок").Id, 4d, ReserveUntil: new DateTime(2030, 1, 1)) },
                new[] { One("Деталь").Id }, Array.Empty<WorkPayment>(), Side(at), at),
            new[] { 4d });

        var tool = Live("Станок").Single(i => !i.Planned);
        Assert.True(tool.Reserved);
        Assert.Equal(-4d, tool.WorkTime);
        Assert.Contains(Live("Станок"), i => i.Planned && i.Amounts.AnyNegative && i.CounterpartyId == 0);
        Assert.Equal(4d, One("Деталь").WorkTime);
    }

    private sealed class Dialog : AL.Services.IDialogService
    {
        public List<string> Messages { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);
        public bool Confirm(string message, string title = "Подтверждение") { Messages.Add(message); return true; }
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : AL.Services.IShellHost
    {
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) => true;
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    /// <summary>е) Окно выполнения: разметка открывается, Рв одного орудия делится по названиям, запись – как в базе.</summary>
    [Fact]
    public void е_Окно_выполнения_доли_и_запись()
    {
        Window();   // общей цены Рв больше нет (10.10.2026) – окну она не нужна
    }

    private void Window()
    {
        Add("Стул", 1);
        Add("Стол", 1);
        var self = One("Я сам");
        var tools = new[] { new AL.ViewModels.WorkTool(self.Id, "Я сам", true, null, null, null, false) };
        var targets = new[] { One("Стул").Id, One("Стол").Id };

        UiThread.Run(() =>
        {
            var dialog = new Dialog();
            var vm = new AL.ViewModels.DoWorkOperationViewModel(_db.Repo, dialog, new Shell(), _db.Me, tools, targets,
                Array.Empty<AL.ViewModels.WorkPaymentDraft>());
            Assert.True(vm.Load());
            var view = new AL.Views.DoWorkOperationView { DataContext = vm };
            var window = new System.Windows.Window { Content = view, Width = 1100, Height = 800, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                vm.LabourField.Value = "8";   // работа – одним числом (10.10.2026)
                Assert.Equal(new[] { 4d, 4d }, vm.TargetShares());
                // «Было/Станет» – орудия, затем предметы (16.10.2026); у орудия Ов += 8, у стула Пв += 4.
                Assert.Equal(3, vm.BeforeRows.Count);
                Assert.Equal(3, vm.WorkAfterRows.Count);
                Assert.Equal("8", vm.WorkAfterRows[0].SpentField.Value);
                Assert.Equal("4", vm.WorkAfterRows[1].ConsumedField.Value);
                Assert.Equal(string.Empty, vm.BeforeRows[1].ConsumedField.Value);   // ноль – пусто

                Assert.True(vm.TryCommit(), string.Join("\n", dialog.Messages));
            }
            finally
            {
                window.Close();
            }
        });

        Assert.Equal(4d, One("Стул").WorkTime);
        Assert.Equal(-8d, One("Я сам").WorkTime);
    }

    [Fact]
    public void д_Выплата_работнику_отдельной_передачей()
    {
        var worker = _db.AddSubject("Иван", SubjectSide.WorkerTab);
        _db.Repo.EnsureSubjectObject(worker, M);
        var rub = Convert.ToInt32(_db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Рубль" }));
        _db.Repo.SetObjectCurrency("Рубль", AL.Services.UserSettings.Current.MainCurrency);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(rub, M, null, null, 1000m) }, NoValues, NoValues);
        Add("Стул", 1);

        var at = M.AddHours(1);
        _db.Repo.PerformWork(new WorkDoneInput(_db.Me, new[] { new WorkToolInput(One("Иван").Id, 3d) },
                new[] { One("Стул").Id }, new[] { new WorkPayment(worker, One("Рубль").Id, 300m) }, Side(at), at),
            new[] { 3d });

        Assert.Equal(700m, One("Рубль").Amounts.Sum);
        Assert.Equal(-3d, One("Иван").WorkTime);
        Assert.Equal(3d, One("Стул").WorkTime);
    }
}
