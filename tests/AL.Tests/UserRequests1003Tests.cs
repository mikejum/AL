using System.ComponentModel;
using System.Data;
using System.Windows;
using System.Windows.Controls;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 136 (решения пользователя, 03.10.2026):
/// а) подписи меню: «1. Добавить (Пл.+)», «8. Изменить (Пл.+)», «13. Удалить (Пл.–)»,
///    «14. Отработать самому» (Title – ключи настроек – прежние);
/// б) смена показа объёма, длины, площади – открытое окно действия перестраивает столбцы сразу (клавиши Ctrl+O/D/P сняты 06.10.2026);
/// в) при листании формы выделена та же строка-поле, а не первая;
/// г) «Рв» в окнах действий – с разделителем тысяч, и такой текст читается обратно;
/// д) отбор «Пл»: «Положительный» (ни одной отрицательной величины) и «Отрицательный» – в списках и в отчёте.
/// </summary>
[Collection("Настройки программы")]
public sealed class UserRequests1003Tests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private readonly DateTime _term = DateTime.Today.AddDays(10).AddHours(12);
    private int _step;

    public UserRequests1003Tests(ITestOutputHelper output)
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

    private void Add(string name, Amounts values)
    {
        var moment = _t0.AddMinutes(++_step);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, null, null, null, Values: values) }, NoValues, NoValues);
    }

    private static List<string> Names(CurrentObjectsViewModel vm)
    {
        var names = new List<string>();
        foreach (DataRowView r in vm.View!)
        {
            names.Add(r["Название"]?.ToString()?.Trim() ?? string.Empty);
        }

        names.Sort(StringComparer.Ordinal);
        return names;
    }

    // ================= а) подписи меню =================

    [Fact]
    public void а_Подписи_меню()
    {
        var ops = new OperationsViewModel(
            new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, _dialog, _shell),
            _db.Repo, NewState(), _dialog, _shell, new ReportsViewModel(_db.Repo, NewState(), _dialog, _shell));
        // Пять пунктов общего окна; прежние исполнители и ключи настроек доступны по типу.
        var actions = ops.AllActions.ToList();
        var menu = actions.Select(c => c.MenuTitle).ToList();
        _out.WriteLine(string.Join(" | ", menu));
        Assert.Equal(new[] { "Принять", "Соединить", "Разделить", "Изменить", "Отправить" },
            ops.Objects.Entries.Select(e => e.Text));
        var add = actions.OfType<AddObjectsViewModel>().Single();
        var modify = actions.OfType<ModifyObjectsViewModel>().Single();
        var delete = actions.OfType<DeleteObjectsViewModel>().Single();
        Assert.Equal("Добавить (Пл.+)", add.MenuTitle);
        Assert.Equal("1. Добавить (Пл.+)", add.DropMenuTitle);
        Assert.Equal("7. Изменить (Пл.+)", modify.MenuTitle);
        Assert.Equal("4. Изменить (Пл.+)", modify.DropMenuTitle);
        Assert.Equal("18. Переместить", actions.OfType<MoveObjectsViewModel>().Single().MenuTitle);
        Assert.Equal("14. Удалить (Пл.–)", delete.MenuTitle);
        Assert.Equal("15. Выполнить работу", actions.OfType<WorkToolsViewModel>().Single().MenuTitle);
        Assert.Equal("1. Добавить", add.Title);
        Assert.Equal("8. Изменить", modify.Title);
        Assert.Equal("13. Удалить", delete.Title);
    }

    // ================= б) показ О, Д, П – живой =================

    [Fact]
    public void б_Смена_показа_перестраивает_открытое_окно()
    {
        using var hidden = new MeasuresShown(show: false);
        var shown = new ShownMeasures();
        shown.Update(new[] { Amounts.Of(5, 0d, 0m) });
        Assert.False(shown.Volume);
        Assert.False(shown.Length);

        var changed = new List<string?>();
        shown.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        UserSettings.Current.ShowVolume = true;
        MeasureDisplay.NotifyChanged();
        Assert.True(shown.Volume);
        Assert.False(shown.Length);
        Assert.Contains(nameof(ShownMeasures.Volume), changed);

        UserSettings.Current.ShowVolume = false;
        MeasureDisplay.NotifyChanged();
        Assert.False(shown.Volume);
    }

    // ================= в) листание формы =================

    [Fact]
    public void в_Листание_формы_сохраняет_выделенную_строку()
        => UiThread.Run(() =>
        {
            FormRowMemory.Register();
            foreach (var name in new[] { "Болт", "Гайка", "Шайба" })
            {
                CatalogRef(name);
            }

            var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo,
                _dialog, shell: null!);
            catalog.Load();
            catalog.IsFormMode = true;
            catalog.SelectedRow = catalog.View![0];
            var view = new ReferenceTableView { DataContext = catalog, IsPickerMode = true };
            var window = new Window { Content = view, Width = 1100, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var form = (DataGrid)view.FindName("FormGrid");
                Assert.True(form.Items.Count >= 3, "в форме мало полей: " + form.Items.Count);
                var pick = form.Items.Count - 1;
                form.SelectedIndex = pick;
                UiThread.DoEvents();
                var name = ((FieldEntry)form.SelectedItem).Name;
                _out.WriteLine($"выделено поле «{name}» ({pick})");

                catalog.NextRecordCommand.Execute(null);
                UiThread.DoEvents();
                Assert.Equal(pick, form.SelectedIndex);
                Assert.Equal(name, ((FieldEntry)form.SelectedItem).Name);

                catalog.PrevRecordCommand.Execute(null);
                UiThread.DoEvents();
                Assert.Equal(name, ((FieldEntry)form.SelectedItem).Name);
            }
            finally
            {
                window.Close();
            }
        });

    // ================= г) «Рв» с разделителем тысяч =================

    [Theory]
    [InlineData(1234567.25)]
    [InlineData(1500d)]
    [InlineData(12.5)]
    public void г_Рв_с_разделителем_тысяч_и_читается_обратно(double work)
    {
        var text = WorkTimeRule.EditText(work);
        _out.WriteLine($"{work} → «{text}»");
        if (work >= 1000d)
        {
            Assert.Contains(text, c => char.IsWhiteSpace(c));
        }

        Assert.True(WorkTimeRule.TryParse(text, out var back));
        Assert.Equal(work, back);
        Assert.Null(WorkTimeRule.Validate(text));
        Assert.Equal(work, WorkTimeRule.Parse(text));
        Assert.True(WorkTimeRule.TryParse(WorkTimeRule.Text(work), out _));
    }

    // ================= д) «Пл»: положительные и отрицательные =================

    private void SeedSigns()
    {
        Add("Болт", Amounts.Of(5, 0d, 0m));                         // К +5
        Add("Краска", Amounts.Single(Measures.Volume, 3m));         // О +3 (прочие пусты)
        _db.Repo.RegisterPlannedDeparture(_db.Me, "Плёнка", Measures.Area.Code, 4m, _term, null);   // П −4
        _db.Repo.RegisterPlannedDeparture(_db.Me, "Гравий", Measures.Mass.Code, 2m, _term, null);   // М −2
    }

    [Fact]
    public void д_Отбор_Пл_положительные_и_отрицательные_в_списках()
    {
        using var shown = new MeasuresShown();
        SeedSigns();
        var vm = ObjectListTestFactory.All(_db.Repo, NewState(), _dialog, _shell);
        vm.Activate();
        Assert.Equal(new[] { "Болт", "Гравий", "Краска", "Плёнка" }, Names(vm));

        vm.FilterPlanned = CurrentObjectsViewModel.PlannedPositive;
        _out.WriteLine("положительные: " + string.Join(", ", Names(vm)));
        Assert.Equal(new[] { "Болт", "Краска" }, Names(vm));

        vm.FilterPlanned = CurrentObjectsViewModel.PlannedNegative;
        _out.WriteLine("отрицательные: " + string.Join(", ", Names(vm)));
        Assert.Equal(new[] { "Гравий", "Плёнка" }, Names(vm));

        Assert.Contains(vm.PlannedChoices, c => c.Value == CurrentObjectsViewModel.PlannedPositive);
        Assert.Contains(vm.PlannedChoices, c => c.Value == CurrentObjectsViewModel.PlannedNegative);
    }

    [Fact]
    public void д_Отбор_Пл_положительные_и_отрицательные_в_отчёте()
    {
        SeedSigns();

        // Приходные строки отчёта (по одной на объект) – со знаком их величин.
        List<bool> Incoming(int? planned)
        {
            var table = _db.Repo.GetBalanceData(new[] { _db.Me }, new DateTime(3000, 1, 1),
                Array.Empty<CharacteristicKey>(), planned: planned);
            return table.Rows.Cast<DataRow>()
                .Where(r => Convert.ToInt32(r["__kind"]) == 0)
                .Select(r => table.Columns.Cast<DataColumn>()
                    .Where(c => c.ColumnName is "__qty" or "__mass" or "__sum" or "__vol" or "__len" or "__area")
                    .Any(c => r[c] is not DBNull && Convert.ToDouble(r[c]) < 0))
                .ToList();
        }

        var all = Incoming(null);
        var positive = Incoming(CurrentObjectsViewModel.PlannedPositive);
        var negative = Incoming(CurrentObjectsViewModel.PlannedNegative);
        _out.WriteLine($"все: {all.Count}, положительные: {positive.Count}, отрицательные: {negative.Count}");

        Assert.Equal(4, all.Count);
        Assert.Equal(2, positive.Count);
        Assert.All(positive, neg => Assert.False(neg));
        Assert.Equal(2, negative.Count);
        Assert.All(negative, neg => Assert.True(neg));
    }
}
