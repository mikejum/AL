using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 87 (найдено пользователем, 24.09.2026). ВЫБЫВШИЙ ОБЪЕКТ ИЗ «ВСЕ ОБЪЕКТЫ» ПРИНИМАЮТ И
/// ОТКРЫВАЮТ СМОТРОВЫЕ ОКНА («Составные части», «Вещественный состав», «Поставщики объекта»,
/// «История объекта»): состав, вещественность, поставщики и история у выбывшего объекта
/// определяются ничуть не хуже, чем у текущего. Приём – по <c>AcceptsRow</c> (зелёный ободок
/// при перетаскивании, правое меню строки), открытие – по копии строки, как её снимает главное
/// окно перед переходом (DetachObjectRow: «ID» и «Название»).
/// </summary>
public sealed class DepartedObjectDropTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;

    public DepartedObjectDropTests(ITestOutputHelper output)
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
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public int Shown { get; private set; }
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) { Shown++; return false; }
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

    private static DateTime Now() { var n = DateTime.Now; return new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, n.Second); }

    private int Add(string name, int qty, double? mass = null)
    {
        var m = Now().AddMinutes(-3);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m,
            new[] { new ObjectAddData(CatalogRef(name), m, qty, mass, (decimal?)null) }, NoValues, NoValues);
        return _db.LiveObjectIds().Max();
    }

    private int Merge(string name, bool mix, params int[] ids)
    {
        CatalogRef(name);
        var m = Now().AddMinutes(-2);
        _db.Repo.MergeObjectParts(ids.Select(i => new MergePartInput(i, true, null, null, null)).ToList(),
            m, m, name, new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: mix, newSum: null, newQty: mix ? 0 : 1, newMass: mix ? 15d : null);
        return _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)!.Value;
    }

    /// <summary>«Получить» объект от контрагента – у такого объекта есть поставщик.</summary>
    private int Receive(string name, int qty, int counterparty)
    {
        var m = Now().AddMinutes(-3);
        _db.Repo.ReceiveObjects(_db.Me, counterparty,
            new[] { new PlannedExchangeItem(name, 0, qty) },
            new ExchangeSideInput(m, m, null, NoValues, NoValues, NoValues));
        return _db.LiveObjectIds().Max();
    }

    private void Delete(int id)
        => _db.Repo.DeleteObjectParts(new[] { new MergePartInput(id, true, null, null, null) },
            Now().AddMinutes(-1), Now().AddMinutes(-1), null, NoValues, NoValues);

    private DataRowView RowOf(string name)
    {
        var all = new AllObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
        all.Activate();
        Assert.NotNull(all.View);
        return all.View!.Cast<DataRowView>()
            .First(r => (r["Название"]?.ToString() ?? string.Empty).Trim() == name);
    }

    /// <summary>Копия строки, как её снимает главное окно перед переходом: «ID» и «Название».</summary>
    private static DataRowView Detached(DataRowView row)
    {
        var copy = new DataTable("Объекты");
        copy.Columns.Add("ID", typeof(int));
        copy.Columns.Add("Название", typeof(string));
        copy.Rows.Add(Convert.ToInt32(row["ID"]), row["Название"]?.ToString() ?? string.Empty);
        return copy.DefaultView[0];
    }

    [Fact]
    public void Выбывший_объект_принимают_и_открывают_смотровые_окна()
    {
        var node = Merge("Узел", false, Add("Болт", 1), Add("Гайка", 1));
        var alloy = Merge("Смесь", true, Add("Песок", 0, 10d), Add("Глина", 0, 5d));
        var screw = Add("Винт", 3);
        var bought = Receive("Крепёж", 2, _db.AddSubject("Магазин"));
        Delete(node);
        Delete(alloy);
        Delete(screw);
        Delete(bought);

        var cases = new (CurrentObjectsViewModel Vm, string Name)[]
        {
            (new ComplectObjectsViewModel(_db.Repo, NewState(), _dialog, _shell), "Узел"),
            (new MaterialObjectsViewModel(_db.Repo, NewState(), _dialog, _shell), "Смесь"),
            // У добавленного и собранного своими руками поставщиков нет («Поставщики у объекта
            // отсутствуют») – берём полученный от контрагента.
            (new SupplierObjectsViewModel(_db.Repo, NewState(), _dialog, _shell), "Крепёж"),
            (new ObjectHistoryViewModel(_db.Repo, NewState(), _dialog, _shell), "Винт"),
        };

        var failures = new List<string>();
        foreach (var (vm, name) in cases)
        {
            var row = RowOf(name);
            Assert.True(row["Дата выбытия"] is DateTime, $"«{name}» в «Все объекты» не помечен выбывшим");

            var accepts = vm.AcceptsDrop && vm.AcceptsRow(row);
            var shownBefore = _shell.Shown;
            _dialog.Messages.Clear();
            vm.RunSelectionAction(new[] { Detached(row) });
            var opened = _shell.Shown == shownBefore + 1;
            _out.WriteLine($"«{vm.Title}» ← «{name}»: принимает={accepts}, открыло окно={opened}; {string.Join(" | ", _dialog.Messages)}");
            if (!accepts)
            {
                failures.Add($"«{vm.Title}» не принимает выбывший «{name}»");
            }

            if (!opened)
            {
                failures.Add($"«{vm.Title}» не открыло окно по выбывшему «{name}»: {string.Join(" | ", _dialog.Messages)}");
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }
}
