using System.IO;
using AL.Data;
using AL.Services;
using AL.Services.Exchange;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 233 (задание пользователя, 12.10.2026). ИЗВЕЩЕНИЯ НА ДВУХ БАЗАХ: при обмене извещениями с «чужими» фактическая
/// отдача выписывает извещение (накладную) в папку исходящих; получатель принимает файл и по желанию оформляет по нему
/// получение окном «Получить». Подтверждений нет. Прежний документооборот сделок (предложение, одобрение, «Выполнено»)
/// снят. «е» – извещение от незаведённого «чужого» и извещение не нашему субъекту (вопрос пользователя, 12.10.2026).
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

    /// <summary>Окно «Получить» по извещению – проходит, как нажал бы «Получить» человек.</summary>
    private sealed class CommitShell : IShellHost
    {
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true)
        {
            if (content is not ManualExchangeViewModel m)
                throw new InvalidOperationException("Ожидалось окно получения.");
            m.Next = ReceiveNext.Receive;
            return m.TryCommit();
        }
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    private string Messages => string.Join(" | ", _dialog.Messages);

    private static int LettersTo(string receiver)
    {
        var folder = DownloadFolder.OutgoingFor(receiver);
        return Directory.Exists(folder) ? Directory.GetFiles(folder, "*" + DealFormat.Extension).Length : 0;
    }

    /// <summary>«Передать» по названиям текущим моментом – окном, как человек.</summary>
    private void Transfer(int qty)
    {
        var w = new ManualExchangeViewModel(_a.Repo, new State(_a.Me, Ivan), _dialog, _shell, PetrInA, Petr, oneWay: true);
        Named(w.GiveFields, "Название").Value = Board;
        Named(w.GiveFields, "Количество").Value = qty.ToString();
        Named(w.GiveOpFields, ManualExchangeViewModel.FOpTime).Value = Moment().ToString(ManualExchangeViewModel.DateFormat);
        Assert.True(w.TryCommit(), Messages);
    }

    private string WriteLetter(string text)
    {
        var path = Path.Combine(_mail, "Входящие", Guid.NewGuid().ToString("N") + DealFormat.Extension);
        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>Обмен извещениями включён на время действия.</summary>
    private static void WithNotices(bool on, Action action)
    {
        var sync0 = UserSettings.Current.SyncWithCounterparties;
        UserSettings.Current.SyncWithCounterparties = on;
        try
        {
            action();
        }
        finally
        {
            UserSettings.Current.SyncWithCounterparties = sync0;
        }
    }

    // ================= а) передача: извещение, приём, оформление получения =================

    [Fact]
    public void Тест233_а_Передача_извещение_и_получение_по_нему() => UiThread.Run(() => WithNotices(true, () =>
    {
        // ---- 1. Иван передаёт Петру две доски из трёх; извещение – по блоку передачи ----
        AddBoards(3);
        Transfer(2);
        var block = _a.Repo.NewestBlockId()!.Value;
        var paths = DealFlow.SendForBlock(_a.Repo, _dialog, block);
        Assert.Single(paths);
        Assert.Equal(1, Fact(_a, Board));

        // Повторно по тому же блоку не выписывается.
        Assert.Empty(DealFlow.SendForBlock(_a.Repo, _dialog, block));

        // ---- 2. Извещение – минимум: без темы, вида, действия, статуса; с блоком и объектами ----
        var text = File.ReadAllText(paths[0]);
        _out.WriteLine(text);
        Assert.Contains("\"формат\": \"AL-извещение\"", text);
        Assert.Contains($"\"блок\": {block}", text);
        foreach (var gone in new[] { "\"тема\"", "\"документ\"", "\"действие\"", "\"ответНа\"", "\"предлагаю\"", "\"хочуВзамен\"", "\"предложил\"" })
        {
            Assert.DoesNotContain(gone, text);
        }

        var notice = DealFormat.Parse(text)!;
        Assert.Contains($"Извещение № {notice.Number} записано в папку исходящих: {Path.GetDirectoryName(paths[0])}. Передайте файл контрагенту.", _dialog.Messages);
        Assert.DoesNotContain(_dialog.Messages, message => message.Contains(Path.GetFileName(paths[0])));
        Assert.Equal(Ivan, notice.Sender);
        Assert.Equal(Petr, notice.Receiver);
        Assert.Equal(2, notice.Items.Single().Quantity);
        var ours = _a.Repo.GetDealDocuments().Single();
        Assert.False(ours.Received);
        Assert.Equal(block, ours.Block);
        Assert.Equal(ours.Id, _a.Repo.FindDealByBlock(block)!.Id);   // «Посмотреть извещение» по блоку

        // ---- 3. Пётр принимает файл: извещение – в «Извещениях», учёт не тронут ----
        Assert.True(DealFlow.Load(_b.Repo, new State(_b.Me, Petr), _dialog, paths[0]), Messages);
        Assert.False(File.Exists(paths[0]));
        Assert.Equal(0, Fact(_b, Board));
        var list = new DealListViewModel(_b.Repo, new State(_b.Me, Petr), _dialog, _shell, archive: false);
        list.Reload();
        list.Selected = list.Rows.Single();
        Assert.True(list.CanReceive);

        // ---- 4. Оформить получение – окно «Получить» с объектами извещения ----
        Assert.True(DealFlow.Receive(_b.Repo, new State(_b.Me, Petr), _dialog, new CommitShell(), list.Selected!.Record), Messages);
        Assert.Equal(2, Fact(_b, Board));

        // Извещение привязано к блоку получения и ушло из списка; повторно не оформляется.
        var theirs = _b.Repo.GetDealDocuments().Single();
        Assert.True(theirs.Received);
        Assert.Equal(_b.Repo.NewestBlockId(), theirs.Block);
        list.Reload();
        Assert.Empty(list.Rows);
        Assert.False(DealFlow.Receive(_b.Repo, new State(_b.Me, Petr), _dialog, new CommitShell(), theirs));
        Assert.Equal(2, Fact(_b, Board));

        // Повторный приём того же извещения – отказ.
        Assert.False(DealFlow.Load(_b.Repo, new State(_b.Me, Petr), _dialog, WriteLetter(DealFormat.ToText(notice))));
    }));

    // ================= б) без обмена извещениями – извещений нет =================

    [Fact]
    public void Тест233_б_Без_обмена_извещениями_извещения_нет() => UiThread.Run(() => WithNotices(false, () =>
    {
        AddBoards(3);
        Transfer(1);
        Assert.Empty(DealFlow.SendForBlock(_a.Repo, _dialog, _a.Repo.NewestBlockId()!.Value));
        Assert.Equal(0, LettersTo(Petr));
        Assert.Empty(_a.Repo.GetDealDocuments());
    }));

    // ================= в) обмен: в извещении только отданное =================

    [Fact]
    public void Тест233_в_Обмен_извещение_об_отданном() => UiThread.Run(() => WithNotices(true, () =>
    {
        AddBoards(3);
        var w = new ManualExchangeViewModel(_a.Repo, new State(_a.Me, Ivan), _dialog, _shell, PetrInA, Petr);
        Named(w.GiveFields, "Название").Value = Board;
        Named(w.GiveFields, "Количество").Value = "2";
        Named(w.ReceiveFields, "Название").Value = Nail;
        Named(w.ReceiveFields, "Количество").Value = "5";
        var at = Moment().ToString(ManualExchangeViewModel.DateFormat);
        Named(w.GiveOpFields, ManualExchangeViewModel.FOpTime).Value = at;
        Named(w.ReceiveOpFields, ManualExchangeViewModel.FOpTime).Value = at;
        Assert.True(w.TryCommit(), Messages);
        Assert.Equal((1, 5), (Fact(_a, Board), Fact(_a, Nail)));

        var paths = DealFlow.SendForBlock(_a.Repo, _dialog, _a.Repo.NewestBlockId()!.Value);
        var notice = DealFormat.Parse(File.ReadAllText(paths.Single()))!;
        Assert.Equal(new[] { Board }, notice.Items.Select(i => i.Name).ToArray());
    }));

    // ================= г) после всякого действия: SendNew по новым блокам =================

    [Fact]
    public void Тест233_г_После_действия_извещение_выписывается_само() => UiThread.Run(() => WithNotices(true, () =>
    {
        AddBoards(3);
        DealFlow.Init(_a.Repo, _dialog);
        Transfer(1);
        DealFlow.SendNew();
        Assert.Equal(1, LettersTo(Petr));
        DealFlow.SendNew();
        Assert.Equal(1, LettersTo(Petr));
    }));

    // ================= д) документ прежнего документооборота не принимается =================

    [Fact]
    public void Тест233_д_Документ_сделки_прежнего_вида_не_принимается()
    {
        const string old = """
            { "формат": "AL-документ", "версия": 3, "номер": 7, "документ": "Предложено", "действие": "Передача",
              "отправитель": "Иван", "получатель": "Пётр", "предлагаю": { "объекты": [] }, "хочуВзамен": { "объекты": [] } }
            """;
        Assert.Null(DealFormat.Parse(old));
        Assert.False(DealFlow.Load(_b.Repo, new State(_b.Me, Petr), _dialog, WriteLetter(old)));
        Assert.Empty(_b.Repo.GetDealDocuments());
    }

    // ================= е) извещение от незаведённого «чужого» и не нам (вопрос пользователя, 12.10.2026) =================

    [Fact]
    public void Тест233_е_Извещение_от_незаведённого_отправителя_ждёт_его_заведения() => UiThread.Run(СценарийНезаведённого);

    /// <summary>Приём ставит курсор ожидания – окно, значит, поток STA (UiThread).</summary>
    private void СценарийНезаведённого()
    {
        DealDocument Notice(int number, string sender, string receiver)
        {
            var doc = new DealDocument
            {
                Number = number, Created = new DateTime(2026, 10, 12, 18, 0, 0), Sender = sender, Receiver = receiver,
                Moment = new DateTime(2026, 10, 12, 17, 55, 0)
            };
            var item = new DealItem { Name = Board };
            item.SetAmount(Measures.Qty, 2m);
            doc.Items.Add(item);
            return doc;
        }

        // ---- 1. Отправителя «Козлов» у Петра нет: отказ с объяснением, файл остаётся, архив пуст ----
        var path = WriteLetter(DealFormat.ToText(Notice(1, "Козлов", Petr)));
        _dialog.Messages.Clear();
        Assert.False(DealFlow.Load(_b.Repo, new State(_b.Me, Petr), _dialog, path));
        Assert.Contains(_dialog.Messages, m => m.Contains("Отправитель «Козлов» в «Свойствах субъектов» не найден"));
        Assert.True(File.Exists(path));
        Assert.Empty(_b.Repo.GetDealDocuments());

        // Автоприём (тихий) – то же: сообщение об отказе показывается и при нём, файл ждёт.
        _dialog.Messages.Clear();
        Assert.False(DealFlow.Load(_b.Repo, new State(_b.Me, Petr), _dialog, path, quiet: true));
        Assert.Contains(_dialog.Messages, m => m.Contains("Козлов"));
        Assert.True(File.Exists(path));

        // ---- 2. Козлова завели «чужим» – тот же файл принимается, ложится в архив и удаляется ----
        _b.AddSubject("Козлов");
        Assert.True(DealFlow.Load(_b.Repo, new State(_b.Me, Petr), _dialog, path), Messages);
        Assert.False(File.Exists(path));
        var record = _b.Repo.GetDealDocuments().Single();
        Assert.True(record.Received);
        Assert.Equal("Козлов", record.Sender);
        Assert.Null(record.Block);

        // ---- 3. Извещение не нашему субъекту: отказ «предназначено для пользователя», файл остаётся ----
        var alien = WriteLetter(DealFormat.ToText(Notice(2, "Козлов", "Сидоров")));
        _dialog.Messages.Clear();
        Assert.False(DealFlow.Load(_b.Repo, new State(_b.Me, Petr), _dialog, alien));
        Assert.Contains(_dialog.Messages, m => m.Contains("предназначено для пользователя «Сидоров»"));
        Assert.True(File.Exists(alien));
        Assert.Single(_b.Repo.GetDealDocuments());
    }
}
