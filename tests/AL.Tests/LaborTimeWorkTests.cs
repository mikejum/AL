using System.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 219 (решения пользователя, 10.10.2026; «Трудовое время», этап 4 – «Выполнить работу»):
/// а) работа – одним числом: окно делит его между орудиями поровну по названиям (люди и вещи равны), предмет получает всё;
/// б) предметом может быть положительное обязательство – окно выбора его показывает, запись прибавляет ему Труд;
/// в) и отрицательное обязательство (Труд пропадёт при актуализации, но относить не запрещено).
/// </summary>
[Collection("Настройки программы")]
public sealed class LaborTimeWorkTests : IDisposable
{
    private readonly TestBase _db = new();
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private static readonly DateTime M = new(2026, 1, 1, 10, 0, 0);

    public LaborTimeWorkTests() => _db.Repo.EnsureSelfSubjectObject();

    public void Dispose() => _db.Dispose();

    private int Ref(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } f
            ? Convert.ToInt32(f)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private IReadOnlyList<MergeObjectInfo> Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name).ToList();

    private MergeObjectInfo One(string name) => Live(name).Single();

    private void Add(string name, int qty)
        => _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref(name), M, qty, null, null) }, NoValues, NoValues);

    private static ExchangeSideInput Side(DateTime at) => new(at, at, null, NoValues, NoValues, NoValues);

    [Fact]
    public void а_Одно_число_поровну_между_орудиями()
    {
        var worker = _db.AddSubject("Иван", SubjectSide.WorkerTab);
        _db.Repo.EnsureSubjectObject(worker, M);
        Add("Стул", 1);
        var tools = new[]
        {
            new WorkTool(One("Я сам").Id, "Я сам", true, null, null, null, false),
            new WorkTool(One("Иван").Id, "Иван", true, worker, "Иван", null, false)
        };

        var vm = new DoWorkOperationViewModel(_db.Repo, new MainHost.DialogStub(), new MainHost.ShellStub(), _db.Me, tools,
            new[] { One("Стул").Id }, Array.Empty<WorkPaymentDraft>());
        Assert.True(vm.Load());
        Assert.True(vm.LabourField.Highlight);   // правится одна строка «Работа выполнена»
        Assert.All(vm.BeforeRows, r => Assert.True(r.WorkField.IsReadOnly));

        vm.LabourField.Value = "8";
        Assert.Equal(new[] { 4d, 4d }, vm.ToolShares());
        Assert.Equal(new[] { 8d }, vm.TargetShares());
        Assert.True(vm.TryCommit());

        Assert.Equal(8d, One("Стул").WorkTime);
        Assert.Equal(-4d, One("Я сам").WorkTime);
        Assert.Equal(-4d, One("Иван").WorkTime);
    }

    [Fact]
    public void б_в_Предметом_бывают_обязательства()
    {
        _db.Repo.SetObjectCurrency("Рубль", UserSettings.Current.MainCurrency);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref("Рубль"), M, null, null, 100m) }, NoValues, NoValues);
        Ref("Помидоры");
        var petr = _db.AddSubject("Пётр");
        var reg = M.AddHours(1);
        using (TestBase.Reserve(false))
        {
            // Помидоры придут через 10 дней (+ обязательство), деньги отдадим через 3 (− обязательство).
            _db.Repo.ExchangeWithoutSync(_db.Me, petr,
                new[] { new MergePartInput(One("Рубль").Id, false, null, null, 40m) },
                new ExchangeSideInput(reg, reg.AddDays(3), null, NoValues, NoValues, NoValues),
                new[] { new PlannedExchangeItem("Помидоры", 1, 3m) },
                new ExchangeSideInput(reg, reg.AddDays(10), null, NoValues, NoValues, NoValues));
        }

        var plus = One("Помидоры");
        var minus = Live("Рубль").Single(i => i.Planned);
        Assert.True(plus.Obligation);
        Assert.True(minus.Obligation && minus.Amounts.AnyNegative);

        var picker = new WorkTargetsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, new MainHost.DialogStub(),
            new MainHost.ShellStub(), _db.Me, new[] { new WorkTool(One("Я сам").Id, "Я сам", true, null, null, null, false) },
            Array.Empty<WorkPaymentDraft>());
        picker.Activate();
        var ids = picker.View!.Cast<DataRowView>().Select(r => Convert.ToInt32(r["ID"])).ToList();
        Assert.Contains(plus.Id, ids);
        Assert.Contains(minus.Id, ids);

        var at = M.AddHours(2);
        _db.Repo.PerformWork(new WorkDoneInput(_db.Me, new[] { new WorkToolInput(One("Я сам").Id, 4d) },
            new[] { plus.Id, minus.Id }, Array.Empty<WorkPayment>(), Side(at), at), new[] { 2d, 2d });

        Assert.Equal(2d, One("Помидоры").WorkTime);
        Assert.Equal(2d, Live("Рубль").Single(i => i.Planned).WorkTime);
        Assert.Equal(-4d, One("Я сам").WorkTime);
    }

    /// <summary>
    /// ТЕСТ 416 (решение пользователя, 21.10.2026): после действия курсор – на объекте действия либо его преемнике. После «Выполнить
    /// работу» у орудия новая версия – курсор на ней, а не на предмете; объект, ушедший другому субъекту, преемника не имеет.
    /// </summary>
    [Fact]
    public void Тест416_после_действия_курсор_на_преемнике()
    {
        Add("Пила", 1);
        Add("Стул", 1);
        var saw = One("Пила").Id;
        var chair = One("Стул").Id;
        var at = M.AddHours(1);
        _db.Repo.PerformWork(new WorkDoneInput(_db.Me, new[] { new WorkToolInput(saw, 3d) }, new[] { chair },
            Array.Empty<WorkPayment>(), Side(at), at), new[] { 3d });

        var newSaw = One("Пила").Id;
        Assert.NotEqual(saw, newSaw);
        Assert.Equal(newSaw, _db.Repo.FindLiveSuccessor(saw));
        Assert.Equal(One("Стул").Id, _db.Repo.FindLiveSuccessor(chair));
        Assert.Equal(newSaw, _db.Repo.FindLiveSuccessor(newSaw));

        var list = new CurrentObjectsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, new MainHost.DialogStub(),
            new MainHost.ShellStub());
        list.Activate();
        list.FocusSuccessorOf(saw);
        Assert.Equal(newSaw, Convert.ToInt32(list.SelectedRow!["ID"]));

        // Без смаргивания (21.10.2026): просьба – до перечитывания, строку выделяет само перечитывание.
        list.SelectedRow = list.View![list.View.Count - 1];
        Assert.Same(list, list.PrepareSuccessorFocus(saw));
        list.Load();
        Assert.Equal(newSaw, Convert.ToInt32(list.SelectedRow!["ID"]));

        var other = _db.AddSubject("Пётр");
        var stool = One("Стул").Id;
        _db.Repo.ExchangeObjects(_db.Me, other, new[] { new MergePartInput(stool, true, null, null, null) }, Array.Empty<MergePartInput>(),
            Side(M.AddHours(2)), Side(M.AddHours(2)), OperationVerbs.Transfer);
        Assert.Null(_db.Repo.FindLiveSuccessor(stool));
    }

    /// <summary>
    /// ТЕСТ 363 (решение пользователя, 18.10.2026): в «Было» и «Станет» орудия и предметы подсвечены разными бледными цветами
    /// (DoWorkOperationView.ToolBrush / TargetBrush; роль строки – DoWorkOperationViewModel.IsToolRow).
    /// </summary>
    [Fact]
    public void Тест363_орудия_и_предметы_разными_цветами()
    {
        Add("Стул", 1);
        Add("Табурет", 1);
        var tools = new[] { new WorkTool(One("Я сам").Id, "Я сам", true, null, null, null, false) };
        var vm = new DoWorkOperationViewModel(_db.Repo, new MainHost.DialogStub(), new MainHost.ShellStub(), _db.Me, tools,
            new[] { One("Стул").Id, One("Табурет").Id }, Array.Empty<WorkPaymentDraft>());
        Assert.True(vm.Load());
        Assert.Equal(new bool?[] { true, false, false }, vm.BeforeRows.Select(vm.IsToolRow).ToArray());
        Assert.Equal(new bool?[] { true, false, false }, vm.WorkAfterRows.Select(vm.IsToolRow).ToArray());
        Assert.Null(vm.IsToolRow(new object()));

        UiThread.Run(() =>
        {
            vm.Browse.IsFormMode = false;
            var view = new AL.Views.DoWorkOperationView { DataContext = vm };
            var window = new System.Windows.Window { Content = view, Width = 1200, Height = 700, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var grid = (System.Windows.Controls.DataGrid)view.FindName("BeforeGrid");
                var rows = UiThread.Find<System.Windows.Controls.DataGridRow>(grid).OrderBy(r => r.GetIndex()).ToList();
                Assert.Equal(3, rows.Count);
                Assert.Same(AL.Views.DoWorkOperationView.ToolBrush, rows[0].Background);
                Assert.Same(AL.Views.DoWorkOperationView.TargetBrush, rows[1].Background);
                Assert.Same(AL.Views.DoWorkOperationView.TargetBrush, rows[2].Background);
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>
    /// ТЕСТ 372 (решение пользователя, 19.10.2026): при открытии окна выполнения «Работа выполнена» мигает зелёным, курсор в ней – просьба
    /// FieldFocus.RequestWithFlash о поле окна, ДО показа окна (её исполняет главное окно, когда окно построится).
    /// </summary>
    [Fact]
    public void Тест372_Работа_выполнена_мигает_при_открытии()
    {
        Add("Стул", 1);
        var tools = new[] { new WorkTool(One("Я сам").Id, "Я сам", true, null, null, null, false) };
        var shell = new MainHost.ShellStub();
        var pick = new WorkTargetsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, new MainHost.DialogStub(), shell,
            _db.Me, tools, Array.Empty<WorkPaymentDraft>());
        pick.Load();
        var row = pick.View!.Cast<DataRowView>().Single(r => r["Название"]?.ToString()?.Trim() == "Стул");

        var requests = new List<(FieldFocus.Target Target, int ShownBefore)>();
        void OnRequested(FieldFocus.Target t) => requests.Add((t, shell.Shown));
        FieldFocus.Requested += OnRequested;
        try
        {
            pick.RunSelectionAction(new[] { row });
        }
        finally
        {
            FieldFocus.Requested -= OnRequested;
            FieldFocus.Done();
        }

        var editor = Assert.IsType<DoWorkOperationViewModel>(shell.Contents.Last());
        var (target, shownBefore) = Assert.Single(requests);
        Assert.Same(editor.LabourField, target.Field);
        Assert.True(target.Flash);
        Assert.Equal(shell.Shown - 1, shownBefore);   // просьба – до показа окна
    }
}
