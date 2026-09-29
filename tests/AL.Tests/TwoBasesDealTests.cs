using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.Services.Exchange;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// СКВОЗНОЙ ТЕСТ НА ДВУХ БАЗАХ (просьба пользователя, 17.09.2026): сделка с «чужим»
/// контрагентом идёт так, как её проходит человек, — через окна и через файл документа.
///
/// Иван (первая база) добавляет доски окном «Добавить», предлагает Петру (вторая база) передать
/// две штуки – окном ввода по названиям в режиме предложения. Документ ложится файлом в папку
/// исходящих; Пётр принимает файл, находит документ в «18. Одобрить/Отклонить» (прежде «19.
/// Принять решение») и одобряет его – одобрение передачи и есть исполнение своей половины. Ответ
/// «Одобрено» уходит файлом обратно, Иван его принимает, и его половина записывается.
///
/// Что проверяется в конце: у Ивана осталась одна доска, у Петра появились две, «Поставщики
/// объекта» у Петра называют Ивана, а документы обеих баз закрыты.
///
/// ТЕМ ЖЕ ПУТЁМ – ОБМЕН И ОДАЛЖИВАНИЕ (просьба пользователя, 19.09.2026):
/// • обмен: Иван предлагает две доски за пять гвоздей Петра; Пётр одобряет (у обмена одобрение
///   ещё не исполнение), Иван по «Одобрено» исполняет свою половину и шлёт «Выполнено», Пётр по
///   нему исполняет свою;
/// • одалживание: Иван предлагает одолжить Петру две доски со сроком возврата; одобрение Петра –
///   исполнение его половины (доски и обязанность вернуть), Иван по «Одобрено» записывает свою
///   (передачу и ожидаемый возврат).
/// </summary>
[Collection("Настройки программы")]
public sealed class TwoBasesDealTests : IDisposable
{
    private const string Ivan = "Иван";
    private const string Petr = "Пётр";
    private const string Board = "Доска";

    private readonly TestBase _a = new();
    private readonly TestBase _b = new();
    private readonly ITestOutputHelper _out;
    private readonly Dialog _dialog = new();
    private readonly Shell _shell = new();
    private readonly DateTime _t0 = new(2026, 2, 2, 10, 0, 0);
    private int _step;

    public TwoBasesDealTests(ITestOutputHelper output)
    {
        _out = output;
        AppClock.UseSystemTime = true;

        // ПАПКИ КОРРЕСПОНДЕНЦИИ – ВРЕМЕННЫЕ: рабочие папки пользователя тест не трогает.
        _savedOutgoing = UserSettings.Current.OutgoingFolder;
        _savedIncoming = UserSettings.Current.IncomingFolder;
        _mail = Path.Combine(Path.GetTempPath(), "AL-тест-почта-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_mail, "Исходящие"));
        Directory.CreateDirectory(Path.Combine(_mail, "Входящие"));
        UserSettings.Current.OutgoingFolder = Path.Combine(_mail, "Исходящие");
        UserSettings.Current.IncomingFolder = Path.Combine(_mail, "Входящие");

        // Первая база – Ивана, вторая – Петра; каждый знает другого «чужим» контрагентом.
        _a.Repo.UpdateRow("Справочник субъектов", _a.Me, new Dictionary<string, object?> { ["Имя"] = Ivan });
        _b.Repo.UpdateRow("Справочник субъектов", _b.Me, new Dictionary<string, object?> { ["Имя"] = Petr });
        PetrInA = _a.AddSubject(Petr);
        IvanInB = _b.AddSubject(Ivan);
    }

    private readonly string _mail;
    private readonly string _savedOutgoing;
    private readonly string _savedIncoming;

    public void Dispose()
    {
        UserSettings.Current.OutgoingFolder = _savedOutgoing;
        UserSettings.Current.IncomingFolder = _savedIncoming;
        try { Directory.Delete(_mail, recursive: true); } catch { /* временная папка */ }
        _a.Dispose();
        _b.Dispose();
    }

    private int PetrInA { get; }

    private int IvanInB { get; }

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add("ОШИБКА: " + message);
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
        public State(int me, string name)
        {
            CurrentSubjectId = me;
            CurrentSubjectName = name;
        }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public string CurrentSubjectName { get; set; }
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

    private static FieldEntry Named(IEnumerable<FieldEntry> fields, string name)
        => fields.First(f => f.Name == name);

    /// <summary>Живые объекты названия у хозяина базы.</summary>
    private static IReadOnlyList<MergeObjectInfo> Live(TestBase db, string name)
    {
        var ids = db.LiveObjectIds();
        return ids.Count == 0
            ? Array.Empty<MergeObjectInfo>()
            : db.Repo.GetObjectsInfo(ids).Where(i => i.Name.Trim() == name).ToList();
    }

    private void Dump(string what)
    {
        _out.WriteLine(what);
        foreach (var m in _dialog.Messages)
        {
            _out.WriteLine("  окно: " + m.Replace("\n", " "));
        }

        _dialog.Messages.Clear();
        foreach (var (db, who) in new[] { (_a, Ivan), (_b, Petr) })
        {
            foreach (var i in Live(db, Board))
            {
                _out.WriteLine($"  {who}: {i.Name} К={i.Quantity} план={i.Planned} контрагент={i.CounterpartyId}");
            }
        }
    }

    /// <summary>«Добавить» в базе Ивана – окном операции, как его проходит пользователь.</summary>
    private void AddBoards(int qty) => Add(_a, Ivan, Board, qty);

    /// <summary>«Добавить» в базе хозяина – окном операции.</summary>
    private void Add(TestBase db, string owner, string name, int qty)
    {
        var catalog = new ObjectsRefViewModel(
            Microsoft.Extensions.Options.Options.Create(db.DbOptions), db.Repo, _dialog, shell: null!);
        catalog.Load();
        var add = new AddOperationViewModel(catalog, db.Repo, new State(db.Me, owner), _dialog, _shell);
        var level = add.BuildOperationLevelFields();
        var tab = add.BuildOperationFieldsFor(null);
        Named(tab, "Название").Value = name;
        Named(tab, "Количество").Value = qty.ToString();
        Assert.True(add.CommitObjects(new[] { ((IReadOnlyList<FieldEntry>)tab, (System.Data.DataRowView?)null) }, level),
            string.Join(" | ", _dialog.Messages));
    }

    private const string Nail = "Гвоздь";

    /// <summary>Фактический остаток названия у хозяина базы (0 – нет).</summary>
    private static int Fact(TestBase db, string name)
        => Live(db, name).Where(i => !i.Planned).Sum(i => i.Quantity ?? 0);

    /// <summary>Плановые объекты названия: (количество со знаком, контрагент).</summary>
    private static IReadOnlyList<(int Qty, int Counterparty)> Planned(TestBase db, string name)
        => Live(db, name).Where(i => i.Planned).Select(i => (i.Quantity ?? 0, i.CounterpartyId)).ToList();

    /// <summary>Документ, ждущий решения хозяина базы, – в «18. Одобрить/Отклонить».</summary>
    private DealListViewModel Pending(TestBase db, string owner)
    {
        var list = new DealListViewModel(db.Repo, new State(db.Me, owner), _dialog, _shell, archive: false);
        list.Reload();
        list.Selected = list.Rows.Single();
        Assert.True(list.CanReview, $"документ не ждёт решения: {owner}");
        return list;
    }

    /// <summary>Сделка доведена до конца: в обеих базах нет ждущих, рассматриваемых и неисполненных.</summary>
    private void AssertDealsClosed()
    {
        foreach (var (db, who) in new[] { (_a, Ivan), (_b, Petr) })
        {
            foreach (var d in db.Repo.GetDealDocuments())
            {
                _out.WriteLine($"  {who}: {d.Kind} № {d.Number} – {d.Status}");
                Assert.DoesNotContain(d.Status, new[] { DealStatus.Waiting, DealStatus.Pending, DealStatus.Failed });
            }
        }
    }

    private void Show(string what, params string[] names)
    {
        _out.WriteLine(what);
        foreach (var m in _dialog.Messages)
        {
            _out.WriteLine("  окно: " + m.Replace("\n", " "));
        }

        _dialog.Messages.Clear();
        foreach (var (db, who) in new[] { (_a, Ivan), (_b, Petr) })
        {
            foreach (var i in names.SelectMany(n => Live(db, n)))
            {
                _out.WriteLine($"  {who}: {i.Name} К={i.Quantity} план={i.Planned} контрагент={i.CounterpartyId}");
            }
        }
    }

    // ================= обмен с синхронизацией =================

    [Fact]
    public void Обмен_на_двух_базах_предложение_одобрение_выполнено() => UiThread.Run(СценарийОбмена);

    private void СценарийОбмена()
    {
        // ---- 1. у Ивана три доски, у Петра десять гвоздей ----
        Add(_a, Ivan, Board, 3);
        Add(_b, Petr, Nail, 10);

        // ---- 2. Иван предлагает две доски за пять гвоздей ----
        var offer = new ManualExchangeViewModel(_a.Repo, new State(_a.Me, Ivan), _dialog, _shell,
            PetrInA, Petr, offer: true);
        Named(offer.GiveFields, "Название").Value = Board;
        Named(offer.GiveFields, "Количество").Value = "2";
        Named(offer.ReceiveFields, "Название").Value = Nail;
        Named(offer.ReceiveFields, "Количество").Value = "5";
        var at = Moment().ToString("dd-MM-yyyy HH:mm");
        Named(offer.GiveOpFields, ManualExchangeViewModel.FOpTime).Value = at;
        Named(offer.ReceiveOpFields, ManualExchangeViewModel.FOpTime).Value = at;
        Assert.True(offer.TryCommit(), string.Join(" | ", _dialog.Messages));
        Show("после предложения обмена:", Board, Nail);
        Assert.Equal((3, 0, 0, 10), (Fact(_a, Board), Fact(_a, Nail), Fact(_b, Board), Fact(_b, Nail)));

        // ---- 3. Пётр принимает и одобряет: у обмена одобрение ещё не исполнение ----
        Assert.True(DealFlow.Load(_b.Repo, new State(_b.Me, Petr), _dialog, NewestLetter(Petr)),
            string.Join(" | ", _dialog.Messages));
        var petrList = Pending(_b, Petr);
        var approve = new ManualExchangeViewModel(_b.Repo, new State(_b.Me, Petr), _dialog, _shell,
            IvanInB, Ivan, review: petrList.Selected!.Record, reviewDoc: petrList.Selected!.Document!);
        Assert.True(approve.TryCommit(), string.Join(" | ", _dialog.Messages));
        Show("после одобрения Петром:", Board, Nail);
        Assert.Equal((3, 0, 0, 10), (Fact(_a, Board), Fact(_a, Nail), Fact(_b, Board), Fact(_b, Nail)));

        // ---- 4. Иван принимает «Одобрено» и исполняет свою половину – «Выполнено» ----
        Assert.True(DealFlow.Load(_a.Repo, new State(_a.Me, Ivan), _dialog, NewestLetter(Ivan)),
            string.Join(" | ", _dialog.Messages));
        var ivanList = Pending(_a, Ivan);
        var done = new ManualExchangeViewModel(_a.Repo, new State(_a.Me, Ivan), _dialog, _shell,
            PetrInA, Petr, review: ivanList.Selected!.Record, reviewDoc: ivanList.Selected!.Document!);
        Assert.True(done.TryCommit(), string.Join(" | ", _dialog.Messages));
        Show("после исполнения Иваном:", Board, Nail);
        Assert.Equal((1, 5), (Fact(_a, Board), Fact(_a, Nail)));

        // ---- 5. Пётр принимает «Выполнено» – его половина ----
        Assert.True(DealFlow.Load(_b.Repo, new State(_b.Me, Petr), _dialog, NewestLetter(Petr)),
            string.Join(" | ", _dialog.Messages));
        Show("после приёма «Выполнено» Петром:", Board, Nail);

        // ---- что должно получиться: доски и гвозди поменялись, плановых нет, темы закрыты ----
        Assert.Equal((1, 5, 2, 5), (Fact(_a, Board), Fact(_a, Nail), Fact(_b, Board), Fact(_b, Nail)));
        Assert.Empty(Planned(_a, Board).Concat(Planned(_a, Nail)).Concat(Planned(_b, Board)).Concat(Planned(_b, Nail)));
        Assert.Equal(new[] { Ivan }, _b.Repo.GetObjectSuppliers(Live(_b, Board).Single(i => !i.Planned).Id)
            .Suppliers.Select(s => s.Name).ToArray());
        Assert.Equal(new[] { Petr }, _a.Repo.GetObjectSuppliers(Live(_a, Nail).Single(i => !i.Planned).Id)
            .Suppliers.Select(s => s.Name).ToArray());
        AssertDealsClosed();
    }

    // ================= одалживание с синхронизацией =================

    [Fact]
    public void Одалживание_на_двух_базах_предложение_одобрение() => UiThread.Run(СценарийОдалживания);

    private void СценарийОдалживания()
    {
        // ---- 1. у Ивана три доски ----
        Add(_a, Ivan, Board, 3);

        // ---- 2. Иван предлагает одолжить Петру две доски: отдаёт сейчас, вернут через месяц ----
        var due = AppClock.Now.AddMonths(1);
        due = new DateTime(due.Year, due.Month, due.Day, 12, 0, 0);
        var offer = new ManualExchangeViewModel(_a.Repo, new State(_a.Me, Ivan), _dialog, _shell,
            PetrInA, Petr, offer: true, lend: true);
        Named(offer.GiveFields, "Название").Value = Board;
        Named(offer.GiveFields, "Количество").Value = "2";
        Named(offer.GiveOpFields, ManualExchangeViewModel.FOpTime).Value = Moment().ToString("dd-MM-yyyy HH:mm");
        Named(offer.ReceiveOpFields, ManualExchangeViewModel.FOpTime).Value = due.ToString("dd-MM-yyyy HH:mm");
        Assert.True(offer.TryCommit(), string.Join(" | ", _dialog.Messages));
        Show("после предложения одолжить:", Board);
        Assert.Equal((3, 0), (Fact(_a, Board), Fact(_b, Board)));

        // ---- 3. Пётр принимает и одобряет: одобрение одалживания – уже исполнение его половины ----
        Assert.True(DealFlow.Load(_b.Repo, new State(_b.Me, Petr), _dialog, NewestLetter(Petr)),
            string.Join(" | ", _dialog.Messages));
        var petrList = Pending(_b, Petr);
        var approve = new ManualExchangeViewModel(_b.Repo, new State(_b.Me, Petr), _dialog, _shell,
            IvanInB, Ivan, review: petrList.Selected!.Record, reviewDoc: petrList.Selected!.Document!);
        Assert.True(approve.TryCommit(), string.Join(" | ", _dialog.Messages));
        Show("после одобрения Петром:", Board);

        // ---- 4. Иван принимает «Одобрено» – его половина ----
        Assert.True(DealFlow.Load(_a.Repo, new State(_a.Me, Ivan), _dialog, NewestLetter(Ivan)),
            string.Join(" | ", _dialog.Messages));
        Show("после приёма «Одобрено» Иваном:", Board);

        // ---- что должно получиться ----
        // а) доски у Петра, у Ивана одна;
        Assert.Equal((1, 2), (Fact(_a, Board), Fact(_b, Board)));

        // б) у Ивана – ожидаемый возврат двух досок от Петра (плановый плюс), у Петра – обязанность
        //    вернуть их Ивану (плановый минус);
        Assert.Equal(new[] { (2, PetrInA) }, Planned(_a, Board));
        Assert.Equal(new[] { (-2, IvanInB) }, Planned(_b, Board));

        // в) темы закрыты.
        AssertDealsClosed();
    }

    /// <summary>Самый свежий документ в папке исходящих для этого адресата.</summary>
    private static string NewestLetter(string receiver)
    {
        var folder = DownloadFolder.OutgoingFor(receiver);
        var file = new DirectoryInfo(folder).GetFiles("*.alx")
            .OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
        Assert.True(file is not null, $"в папке исходящих «{folder}» нет документа для {receiver}");
        return file!.FullName;
    }

    [Fact]
    public void Сделка_на_двух_базах_предложение_одобрение_исполнение() => UiThread.Run(Сценарий);

    private void Сценарий()
    {
        // ---- 1. Иван добавляет три доски ----
        AddBoards(3);
        Assert.Equal(3, Live(_a, Board).Single().Quantity);
        Dump("после «Добавить» у Ивана:");

        // ---- 2. Иван предлагает Петру передать две ----
        var offer = new ManualExchangeViewModel(_a.Repo, new State(_a.Me, Ivan), _dialog, _shell,
            PetrInA, Petr, oneWay: true, offer: true);
        Named(offer.GiveFields, "Название").Value = Board;
        Named(offer.GiveFields, "Количество").Value = "2";
        Named(offer.GiveOpFields, ManualExchangeViewModel.FOpTime).Value = Moment().ToString("dd-MM-yyyy HH:mm");
        Assert.True(offer.TryCommit(), string.Join(" | ", _dialog.Messages));
        var letter = NewestLetter(Petr);
        Dump($"после предложения (файл {Path.GetFileName(letter)}):");

        // Пока это только предложение: у Ивана по-прежнему три доски, у Петра – ничего.
        Assert.Equal(3, Live(_a, Board).Single().Quantity);
        Assert.Empty(Live(_b, Board));

        // ---- 3. Пётр принимает файл ----
        Assert.True(DealFlow.Load(_b.Repo, new State(_b.Me, Petr), _dialog, letter),
            string.Join(" | ", _dialog.Messages));
        Dump("после приёма файла Петром:");

        // ---- 4. Пётр находит документ в «Принять решение» и одобряет ----
        var list = new DealListViewModel(_b.Repo, new State(_b.Me, Petr), _dialog, _shell, archive: false);
        list.Reload();
        list.Selected = list.Rows.Single();
        Assert.True(list.CanReview, "документ не ждёт решения Петра");

        var review = new ManualExchangeViewModel(_b.Repo, new State(_b.Me, Petr), _dialog, _shell,
            IvanInB, Ivan, review: list.Selected!.Record, reviewDoc: list.Selected!.Document!);
        Assert.True(review.TryCommit(), string.Join(" | ", _dialog.Messages));
        var reply = NewestLetter(Ivan);
        Dump($"после одобрения Петром (ответ {Path.GetFileName(reply)}):");

        // Одобрение передачи – уже исполнение своей половины: у Петра две доски.
        Assert.Equal(2, Live(_b, Board).Single(i => !i.Planned).Quantity);

        // ---- 5. Иван принимает ответ – его половина записывается ----
        Assert.True(DealFlow.Load(_a.Repo, new State(_a.Me, Ivan), _dialog, reply),
            string.Join(" | ", _dialog.Messages));
        Dump("после приёма ответа Иваном:");

        // ---- что должно получиться ----
        // а) у Ивана осталась одна доска, у Петра – две;
        Assert.Equal(1, Live(_a, Board).Single(i => !i.Planned).Quantity);
        Assert.Equal(2, Live(_b, Board).Single(i => !i.Planned).Quantity);

        // б) «Поставщики объекта» у Петра называют Ивана;
        var boardOfPetr = Live(_b, Board).Single(i => !i.Planned).Id;
        var suppliers = _b.Repo.GetObjectSuppliers(boardOfPetr);
        Assert.Equal(new[] { Ivan }, suppliers.Suppliers.Select(s => s.Name).ToArray());

        // в) сделка доведена до конца: ни одного документа, ждущего ответа или решения,
        // и ни одного неисполненного.
        foreach (var (db, who) in new[] { (_a, Ivan), (_b, Petr) })
        {
            foreach (var d in db.Repo.GetDealDocuments())
            {
                _out.WriteLine($"  {who}: {d.Kind} № {d.Number} – {d.Status}");
                Assert.DoesNotContain(d.Status, new[] { DealStatus.Waiting, DealStatus.Pending, DealStatus.Failed });
            }
        }
    }
}
