using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// «ПОСМОТРЕТЬ ДОКУМЕНТ» В ПЕРВЫХ ОКНАХ (замечено пользователем 18.09.2026 на отчётах 7–10: при
/// нажатии ничего не происходило). Окна выбора не передавали списку объектов свою оболочку, и
/// кнопка молча выходила. Объект без документа обязан получить ответ «Документ отсутствует.».
/// </summary>
public sealed class DocumentButtonTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private readonly DateTime _term = DateTime.Today.AddDays(10).AddHours(12);
    private int _step;

    public DocumentButtonTests()
    {
        _db = new TestBase();
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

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
    private IAppState NewState() => new State { CurrentSubjectId = _db.Me };

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, int? qty = null, double? mass = null, DateTime? operation = null)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), operation ?? moment, qty, mass, null) }, NoValues, NoValues);
        return _db.Repo.GetObjectsInfo(_db.LiveObjectIds())
            .Where(i => i.Name.Trim() == name && i.SubjectId == _db.Me)
            .Max(i => i.Id);
    }

    private void Merge(string name, bool mix, params int[] ids)
    {
        var m = Moment();
        _db.Repo.MergeObjectParts(ids.Select(i => new MergePartInput(i, true, null, null, null)).ToList(),
            m, m, name, new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: mix, newSum: null, newQty: mix ? 0 : 1, newMass: mix ? 15d : null);
    }

    /// <summary>Объекты на все отборы окон: штучный, составной, сложный, плановый.</summary>
    private void Probes()
    {
        Add("Болт", qty: 5);
        Merge("Узел", false, Add("Винт", qty: 1), Add("Шайба", qty: 1));
        Merge("Смесь", true, Add("Песок", mass: 10d), Add("Глина", mass: 5d));
        Add("Гвоздь", qty: 4, operation: _term);
    }

    private CurrentObjectsViewModel Window(string name) => name switch
    {
        "2. Собрать" => new MergeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "3. Разрезать" => new SplitObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "4. Разделить" => new DivideObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "5. Разобрать" => new DisassembleObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "6. Сплавить" => new MixObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "8. Разложить" => new DecomposeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "9. Изменить" => new ModifyObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "10. Актуализировать" => new ActualizeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "11. Передать" => new TransferObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "12. Обменять" => new ExchangeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "13. Одолжить" => new LendObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "14. Удалить" => new DeleteObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "15. Рабочее время" => new WorkTimeObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "Составные части" => new ComplectObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "Вещественный состав" => new MaterialObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        "История объекта" => new ObjectHistoryViewModel(_db.Repo, NewState(), _dialog, _shell),
        "Поставщики объекта" => new SupplierObjectsViewModel(_db.Repo, NewState(), _dialog, _shell),
        _ => throw new ArgumentOutOfRangeException(nameof(name))
    };

    public static IEnumerable<object[]> Windows => new[]
    {
        "2. Собрать", "3. Разрезать", "4. Разделить", "5. Разобрать", "6. Сплавить",
        "8. Разложить", "9. Изменить", "10. Актуализировать", "11. Передать", "12. Обменять",
        "13. Одолжить", "14. Удалить", "15. Рабочее время",
        "Составные части", "Вещественный состав", "История объекта", "Поставщики объекта"
    }.Select(w => new object[] { w });

    [Theory]
    [MemberData(nameof(Windows))]
    public void Кнопка_документа_отвечает(string window)
    {
        Probes();
        var vm = Window(window);
        vm.Activate();

        var row = vm.View?.Cast<DataRowView>()
            .FirstOrDefault(r => r.Row.Table.Columns.Contains("ID") && r["ID"] is not (null or DBNull));
        Assert.NotNull(row);
        vm.SelectedRow = row;

        _dialog.Messages.Clear();
        vm.OpenDocument();

        Assert.Contains("Документ отсутствует.", _dialog.Messages);
    }
}
