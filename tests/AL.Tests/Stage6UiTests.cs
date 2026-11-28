using System.ComponentModel;
using System.IO;
using AL.Data;
using AL.Services;
using AL.Services.Exchange;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 125 (этап 6 «новых измерителей», 02.10.2026) – остатки интерфейса и документов:
/// а) «Выплатить зарплату» и «Начислить амортизацию»: строки окна показывают объём объекта, столбец
///    «О» виден (Shown.Volume), разметка окна строится;
/// б) доля амортизации внутри названия – по измерителю объекта среди всех шести (прежде у объёма
///    вес был нулём, и доли выходили поровну);
/// в) документ сделки более новой версии не принимается – с понятным сообщением;
/// г) объект объёма, брошенный на «Добавить», переносит объём в поле «Объём»;
/// д) «Разложить»: остаток-сплав при штучных веществах обязан превышать величину оставшихся веществ
///    в измерителе исходного – у объёма тоже, сообщение с родом слова; у массы – прежний текст;
/// е) денежный объект – по всем измерителям: объём с номиналом деньгами не считается.
/// </summary>
[Collection("Настройки программы")]
public sealed class Stage6UiTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly MeasuresShown _hidden = new(show: false);
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public Stage6UiTests()
    {
        AppClock.UseSystemTime = true;
    }

    public void Dispose()
    {
        _hidden.Dispose();
        _db.Dispose();
    }

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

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

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, Measure measure, decimal value)
    {
        var moment = _t0.AddMinutes(++_step);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, null, null, null, 0d, Values: Amounts.Single(measure, value)) },
            NoValues, NoValues);
        var dt = _db.Repo.Query(
            "SELECT TOP 1 o.[ID] FROM [Объекты] AS o INNER JOIN [Справочник объектов] AS so ON o.[Объект] = so.[ID] " +
            "WHERE so.[Название] = ? AND o.[Дата выбытия] IS NULL ORDER BY o.[ID] DESC", new object?[] { name });
        return Convert.ToInt32(dt.Rows[0][0]);
    }

    [Fact]
    public void а_Выполнить_работу_показывает_объём()
    {
        // С 10.10.2026 окон «Выплатить зарплату» и «Начислить амортизацию» нет – проверяется окно «Выполнить работу».
        _db.Repo.EnsureSelfSubjectObject();
        var fuel = Add("Бензин Т125", Measures.Volume, 5);
        var self = Convert.ToInt32(_db.Repo.Query(
            "SELECT TOP 1 o.[ID] FROM [Объекты] AS o INNER JOIN [Справочник объектов] AS so ON o.[Объект] = so.[ID] " +
            "WHERE so.[Название] = ? AND o.[Дата выбытия] IS NULL", new object?[] { "Я сам" }).Rows[0][0]);
        var dialog = new Dialog();

        UiThread.Run(() =>
        {
            var vm = new DoWorkOperationViewModel(_db.Repo, dialog, new Shell(), _db.Me,
                new[] { new WorkTool(self, "Я сам", true, null, null, null, false) }, new[] { fuel },
                Array.Empty<WorkPaymentDraft>());
            Assert.True(vm.Load(), string.Join(" | ", dialog.Messages));
            Assert.True(vm.Shown.Volume);
            Assert.False(vm.Shown.Length);
            var row = vm.WorkAfterRows.Single(r => r.NameField.Value == "Бензин Т125");
            Assert.Equal("5", row.VolumeField.Value);
            Assert.Equal(string.Empty, row.QtyField.Value);
            Assert.Contains(row.VolumeField, row.FormFields);
            Assert.DoesNotContain(row.LengthField, row.FormFields);

            var view = new AL.Views.DoWorkOperationView { DataContext = vm };
            var window = new System.Windows.Window { Content = view, Width = 1100, Height = 700, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                vm.ActiveTab = 1;
                UiThread.DoEvents();
                var grids = UiThread.Find<System.Windows.Controls.DataGrid>(view).ToList();
                var volumeColumn = grids.SelectMany(g => g.Columns)
                    .First(c => Equals(c.Header?.ToString(), Lang.T("О")));
                Assert.Equal(System.Windows.Visibility.Visible, volumeColumn.Visibility);
                var lengthColumn = grids.SelectMany(g => g.Columns)
                    .First(c => Equals(c.Header?.ToString(), Lang.T("Д")));
                Assert.Equal(System.Windows.Visibility.Collapsed, lengthColumn.Visibility);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void б_Доля_амортизации_по_объёму()
    {
        Assert.Equal(3d, AmortizationRules.MeasureOf(Amounts.Single(Measures.Volume, 3m)));
        Assert.Equal(2d, AmortizationRules.MeasureOf(Amounts.Single(Measures.Area, 2m)));
        Assert.Equal(4d, AmortizationRules.MeasureOf(Amounts.Single(Measures.Qty, 4m)));

        var shares = AmortizationRules.Distribute(4d, new[]
        {
            ("Бензин", AmortizationRules.MeasureOf(Amounts.Single(Measures.Volume, 1m))),
            ("Бензин", AmortizationRules.MeasureOf(Amounts.Single(Measures.Volume, 3m))),
        });
        Assert.Equal(new[] { 1d, 3d }, shares);
    }

    [Fact]
    public void в_Документ_новой_версии_не_принимается()
    {
        var doc = new DealDocument { Version = DealFormat.Version + 1, Number = 1, Sender = "Иванов", Receiver = "Я сам" };
        var text = DealFormat.ToText(doc);
        var expected = $"Документ записан более новой версией программы (формат {DealFormat.Version + 1}) – обновите программу.";

        Assert.Null(DealFormat.Parse(text, out var error));
        Assert.Equal(expected, error);

        // Своя версия читается.
        var own = DealFormat.ToText(new DealDocument { Number = 2, Sender = "Иванов", Receiver = "Я сам" });
        Assert.NotNull(DealFormat.Parse(own, out var none));
        Assert.Null(none);

        // Приём из файла – сообщение о версии, а не «испорчен».
        var path = Path.Combine(Path.GetTempPath(), $"AL-T125-{Guid.NewGuid():N}{DealFormat.Extension}");
        File.WriteAllText(path, text);
        try
        {
            var dialog = new Dialog();
            Assert.False(DealFlow.Load(_db.Repo, new State { CurrentSubjectId = _db.Me }, dialog, path));
            Assert.Contains(dialog.Messages, m => m.StartsWith(expected, StringComparison.Ordinal));
            Assert.True(File.Exists(path));   // отвергнутый файл не удаляется
        }
        finally
        {
            File.Delete(path);
        }

        // Перевод сообщения есть.
        Assert.True(LangEn.Map.ContainsKey("Документ записан более новой версией программы (формат {0}) – обновите программу."));
        Assert.Equal("kg", LangEn.Map["кг"]);
    }

    [Fact]
    public void д_Остаток_разложения_при_штучных_веществах_в_объёме()
    {
        var rest = new[]
        {
            new DecomposePartInput(1, "Вода", null, null, false, Values: Amounts.Single(Measures.Volume, 2m)),
            new DecomposePartInput(2, "Камень", null, null, false, Quantity: 1),
        };

        Assert.Equal(
            "Недостаток итоговой величины. Увеличьте ее.",
            DecomposeOperationViewModel.RestFloorError(Measures.Volume, 2d, rest, 1d));
        Assert.Null(DecomposeOperationViewModel.RestFloorError(Measures.Volume, 3d, rest, 1d));

        var restArea = new[]
        {
            new DecomposePartInput(1, "Ткань", null, null, false, Values: Amounts.Single(Measures.Area, 4m)),
            new DecomposePartInput(2, "Пуговица", null, null, false, Quantity: 3),
        };
        Assert.Equal(
            "Недостаток итоговой величины. Увеличьте ее.",
            DecomposeOperationViewModel.RestFloorError(Measures.Area, 2d, restArea, 0.5d));

        // Без штучных – правило не действует.
        Assert.Null(DecomposeOperationViewModel.RestFloorError(Measures.Volume, 1d, rest.Take(1).ToList(), 1d));

        // У массы – прежний текст.
        var restMass = new[]
        {
            new DecomposePartInput(1, "Олово", 1.5d, null, false),
            new DecomposePartInput(2, "Болт", null, null, false, Quantity: 2),
        };
        Assert.Equal(
            "Недостаток итоговой величины. Увеличьте ее.",
            DecomposeOperationViewModel.RestFloorError(Measures.Mass, 1.5d, restMass, 1d));
    }

    [Fact]
    public void е_Денежный_объект_по_всем_измерителям()
    {
        Assert.True(ObjectNumericRule.IsMoneyAmounts(Amounts.Single(Measures.Sum, 100m)));
        Assert.True(ObjectNumericRule.IsMoneyAmounts(Amounts.Single(Measures.Sum, -100m)));
        Assert.False(ObjectNumericRule.IsMoneyAmounts(Amounts.Single(Measures.Sum, 100m).With(Measures.Volume, 1m)));
        Assert.False(ObjectNumericRule.IsMoneyAmounts(Amounts.Single(Measures.Length, 1m)));
    }
}
