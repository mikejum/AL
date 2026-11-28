using System.IO;
using AL.Data;
using AL.Services;
using AL.Services.Exchange;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 117 (этап 3 «новых измерителей», 27.09.2026). СДЕЛКИ И ДОКУМЕНТЫ С ОБЪЁМОМ, ДЛИНОЙ, ПЛОЩАДЬЮ.
/// а) передать ЧАСТЬ объёмного объекта чужому без синхронизации окном «Передать»: часть уходит в
///    фазу расхода с объёмом, «Получатели» расхода – контрагент, остаток – в объёме;
/// б) плановый обмен по названиям в ДЛИНЕ (окно ввода по названиям, свой контрагент): плановые
///    объекты с длиной и знаком у обеих сторон, названия в эталоне протяжённые;
/// в) извещение на ДВУХ базах с объёмным объектом через файл .alx (с 12.10.2026; прежде – документ сделки): извещение
///    несёт «объём», у получателя по нему – объёмный объект (и эталон объёмный), у отправителя – остаток;
/// г) документ прежнего документооборота не читается; извещение несёт только поле своего измерителя;
/// д) правила приёма: объёмное присланное при нашем весовом эталоне – отказ с объяснением (перевод
///    коэффициентом – этап 4), а при «принимать под другим названием» – «Название 2» объёмный.
/// </summary>
[Collection("Настройки программы")]
public sealed class MeasuresDealTests : IDisposable
{
    private const string Ivan = "Иван";
    private const string Petr = "Пётр";
    private const string Concrete = "Бетон";

    private readonly MeasuresShown _shown = new();   // О, Д, П – показ включён (этап 5)
    private readonly TestBase _a = new();
    private readonly TestBase _b = new();
    private readonly ITestOutputHelper _out;
    private readonly Dialog _dialog = new();
    private readonly Shell _shell = new();
    private readonly DateTime _t0 = new(2026, 3, 3, 10, 0, 0);
    private int _step;

    private readonly string _mail;
    private readonly string _savedOutgoing;
    private readonly string _savedIncoming;

    public MeasuresDealTests(ITestOutputHelper output)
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

        _a.Repo.UpdateRow("Справочник субъектов", _a.Me, new Dictionary<string, object?> { ["Имя"] = Ivan });
        _b.Repo.UpdateRow("Справочник субъектов", _b.Me, new Dictionary<string, object?> { ["Имя"] = Petr });
        PetrInA = _a.AddSubject(Petr);
        IvanInB = _b.AddSubject(Ivan);
    }

    public void Dispose()
    {
        _shown.Dispose();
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

    private string Messages => string.Join(" | ", _dialog.Messages);

    private static int CatalogRef(TestBase db, string name)
        => db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });

    /// <summary>Добавить объект с одной величиной в измерителе – прямо репозиторием.</summary>
    private int Add(TestBase db, int subject, string name, Measure measure, decimal value)
    {
        var moment = Moment();
        db.Repo.AddObjectsWithMerge(subject, null, moment,
            new[] { new ObjectAddData(CatalogRef(db, name), moment, null, null, null, Values: Amounts.Single(measure, value)) },
            NoValues, NoValues);
        return db.Repo.FindCurrentObjectsByName(subject, name).Single();
    }

    /// <summary>Живые объекты названия (все субъекты, плановые тоже).</summary>
    private static IReadOnlyList<MergeObjectInfo> Live(TestBase db, string name)
    {
        var ids = db.LiveObjectIds();
        return ids.Count == 0
            ? Array.Empty<MergeObjectInfo>()
            : db.Repo.GetObjectsInfo(ids).Where(i => i.Name.Trim() == name).ToList();
    }

    private static OleDbConnection Open(TestBase db)
    {
        var conn = new OleDbConnection(db.ConnectionString);
        conn.Open();
        return conn;
    }

    /// <summary>Все строки «Объектов» этого названия – и выбывшие: (ключ, величины, выбыл ли).</summary>
    private static List<(int Id, Amounts Amounts, bool Departed)> AllRows(TestBase db, string name)
    {
        var rows = new List<(int, Amounts, bool)>();
        using var conn = Open(db);
        using var cmd = new OleDbCommand(
            $"SELECT o.[ID], {Measures.ColumnsSql("o")}, o.[Дата выбытия] FROM [Объекты] AS o " +
            "INNER JOIN [Справочник объектов] AS c ON o.[Объект] = c.[ID] WHERE c.[Название] = ? ORDER BY o.[ID]", conn);
        cmd.Parameters.AddWithValue("?", name);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            rows.Add((Convert.ToInt32(r[0]), Amounts.Read(r), r["Дата выбытия"] is not DBNull));
        }

        return rows;
    }

    /// <summary>Строка «объект в фазе»: операция, её номер, плановость, расход ли фаза.</summary>
    private sealed record PhaseRow(int Op, int Num, bool Planned, int Phase, bool Expense, int Obj);

    private static List<PhaseRow> PhasesOfBlock(TestBase db, int block)
    {
        var rows = new List<PhaseRow>();
        using var conn = Open(db);
        using var cmd = new OleDbCommand(
            "SELECT o.[ID], o.[Номер операции], o.[Плановая], f.[ID], f.[Расход], g.[Объект] " +
            "FROM ([Операции] o INNER JOIN [Фаза] f ON f.[Операция] = o.[ID]) " +
            "INNER JOIN [Группы] g ON g.[Фаза] = f.[ID] WHERE o.[Блок] = ?", conn);
        cmd.Parameters.AddWithValue("?", block);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            rows.Add(new PhaseRow(Convert.ToInt32(r[0]), Convert.ToInt32(r[1]),
                r[2] is not DBNull && Convert.ToBoolean(r[2]), Convert.ToInt32(r[3]),
                r[4] is not DBNull && Convert.ToBoolean(r[4]), Convert.ToInt32(r[5])));
        }

        return rows;
    }

    /// <summary>Сторона сделки в фазе («Получатели» у расхода): ключ субъекта.</summary>
    private static int? PartyOf(TestBase db, int phase, bool expense)
    {
        using var conn = Open(db);
        using var cmd = new OleDbCommand(
            "SELECT v.[Значение] FROM [Значения фазы] v INNER JOIN [Поля фазы] p ON v.[Поле] = p.[ID] " +
            "WHERE v.[Фаза] = ? AND p.[Название поля] = ?", conn);
        cmd.Parameters.AddWithValue("?", phase);
        cmd.Parameters.AddWithValue("?", DealParty.Name(expense));
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? null : int.TryParse(v.ToString(), out var id) ? id : null;
    }

    private static int LastBlock(TestBase db)
    {
        using var conn = Open(db);
        using var cmd = new OleDbCommand("SELECT MAX([ID]) FROM [Операционные блоки]", conn);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    // ================= а) передать часть объёмного объекта чужому =================

    [Fact]
    public void а_Передать_часть_объёмного_объекта_чужому_без_синхронизации()
    {
        var concrete = Add(_a, _a.Me, Concrete, Measures.Volume, 10m);
        Assert.Equal(10m, _a.Repo.GetObjectsInfo(new[] { concrete })[0].Amounts[Measures.Volume]);

        var w = new ExchangeOperationViewModel(_a.Repo, _dialog, _shell, _a.Me, Ivan,
            PetrInA, Petr, new[] { concrete }, Array.Empty<int>(), operationNumber: 11);
        Assert.True(w.Load(), Messages);

        // У объёмного объекта правится ровно объём: прочие показатели заперты (их у объекта нет).
        var row = w.BeforeRows.Single();
        Assert.Same(Measures.Volume, row.ObjectMeasure);
        Assert.False(row.VolumeField.IsReadOnly);
        Assert.All(Measures.All.Where(m => m != Measures.Volume), m => Assert.True(row.FieldOf(m).IsReadOnly));

        row.VolumeField.Value = "4";
        Assert.False(row.IsWhole);
        Assert.Equal(4m, row.Taken[Measures.Volume]);
        Assert.True(w.TryCommit(), Messages);

        // Изъятие части: исходные 10 выбыли, вместо них остаток 6 (живой) и часть 4 (ушла контрагенту).
        var rows = AllRows(_a, Concrete);
        Assert.Equal(3, rows.Count);
        Assert.True(rows.Single(r => r.Id == concrete).Departed);
        var kept = rows.Single(r => !r.Departed);
        var gone = rows.Single(r => r.Departed && r.Id != concrete);
        Assert.Equal(6m, kept.Amounts[Measures.Volume]);
        Assert.Equal(4m, gone.Amounts[Measures.Volume]);
        Assert.Null(kept.Amounts[Measures.Qty]);          // количество у объёмного не пишется
        Assert.Null(gone.Amounts[Measures.Qty]);

        // Часть стоит в ФАЗЕ РАСХОДА фактической передачи, «Получатели» расхода – контрагент.
        var phases = PhasesOfBlock(_a, LastBlock(_a));
        var give = phases.Where(p => p.Obj == gone.Id && p.Num == 11).ToList();   // в блоке есть и служебное изъятие части (её приход)
        Assert.NotEmpty(give);
        Assert.All(give, p => Assert.True(p.Expense));
        Assert.All(give, p => Assert.False(p.Planned));
        Assert.Equal(PetrInA, PartyOf(_a, give[0].Phase, expense: true));
    }

    // ================= б) плановый обмен по названиям в длине =================

    [Fact]
    public void б_Плановый_обмен_по_названиям_в_длине()
    {
        // С ЧУЖИМ без синхронизации: обмен со своим запрещён (решение пользователя, 12.10.2026) – пишется только наша половина.
        var w = new ManualExchangeViewModel(_a.Repo, new State(_a.Me, Ivan), _dialog, _shell, PetrInA, Petr);

        // Числовых полей – шесть, в порядке перечня.
        Assert.Equal(Measures.All.Select(m => m.Field),
            w.GiveFields.Where(f => Measures.ByShortOrField(f.Name) is not null).Select(f => f.Name));

        Named(w.GiveFields, "Название").Value = "Кабель";
        Named(w.GiveFields, "Длина").Value = "12,5";
        Named(w.ReceiveFields, "Название").Value = "Труба";
        Named(w.ReceiveFields, "Длина").Value = "3";
        var due = AppClock.Now.AddDays(10);
        due = new DateTime(due.Year, due.Month, due.Day, 12, 0, 0);
        Named(w.GiveOpFields, ManualExchangeViewModel.FOpTime).Value = due.ToString(ManualExchangeViewModel.DateFormat);
        Named(w.ReceiveOpFields, ManualExchangeViewModel.FOpTime).Value = due.ToString(ManualExchangeViewModel.DateFormat);
        Assert.True(w.TryCommit(), Messages);

        // Плановые объекты – наша половина пар: −12,5 кабеля и +3 трубы, всё – в длине.
        var cable = Live(_a, "Кабель");
        var pipe = Live(_a, "Труба");
        Assert.Single(cable);
        Assert.Single(pipe);
        Assert.All(cable.Concat(pipe), i => Assert.True(i.Planned));
        Assert.Equal(-12.5m, cable.Single(i => i.SubjectId == _a.Me).Amounts[Measures.Length]);
        Assert.Equal(3m, pipe.Single(i => i.SubjectId == _a.Me).Amounts[Measures.Length]);
        Assert.All(cable.Concat(pipe), i => Assert.Null(i.Amounts[Measures.Qty]));
        Assert.All(cable.Concat(pipe), i => Assert.Equal(due, i.ArrivalDate));

        // Эталон названий – протяжённый.
        Assert.Equal(Measures.Length.Format, _a.Repo.GetObjectTraitsByName("Кабель")?.Format);
        Assert.Equal(Measures.Length.Format, _a.Repo.GetObjectTraitsByName("Труба")?.Format);

        // Известное протяжённое название запирает прочие числа в новой строке.
        w.AddRecordCommand.Execute(null);
        Named(w.GiveFields, "Название").Value = "Кабель";
        Assert.False(Named(w.GiveFields, "Длина").IsReadOnly);
        Assert.True(Named(w.GiveFields, "Масса").IsReadOnly);
        Assert.True(Named(w.GiveFields, "Объём").IsReadOnly);
    }

    // ================= в) сквозная сделка на двух базах с объёмом =================

    [Fact]
    public void в_Извещение_на_двух_базах_с_объёмным_объектом() => UiThread.Run(СценарийОбъёма);

    /// <summary>Окно «Получить» по извещению проходит, как нажал бы «Получить» человек.</summary>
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

    private void СценарийОбъёма()
    {
        var sync0 = UserSettings.Current.SyncWithCounterparties;
        UserSettings.Current.SyncWithCounterparties = true;
        try
        {
            // ---- 1. У Ивана 10 бетона в объёме ----
            Add(_a, _a.Me, Concrete, Measures.Volume, 10m);
            Assert.Equal(Measures.Volume.Format, _a.Repo.GetObjectTraitsByName(Concrete)?.Format);

            // ---- 2. Иван передаёт Петру 4 (по названию, текущим моментом); извещение – по блоку ----
            var give = new ManualExchangeViewModel(_a.Repo, new State(_a.Me, Ivan), _dialog, _shell, PetrInA, Petr, oneWay: true);
            Named(give.GiveFields, "Название").Value = Concrete;
            Assert.False(Named(give.GiveFields, "Объём").IsReadOnly);   // эталон объёмный – открыт объём
            Assert.True(Named(give.GiveFields, "Масса").IsReadOnly);
            Named(give.GiveFields, "Объём").Value = "4";
            Named(give.GiveOpFields, ManualExchangeViewModel.FOpTime).Value = Moment().ToString(ManualExchangeViewModel.DateFormat);
            Assert.True(give.TryCommit(), Messages);
            Assert.Equal(6m, Live(_a, Concrete).Single().Amounts[Measures.Volume]);
            var letter = DealFlow.SendForBlock(_a.Repo, _dialog, _a.Repo.NewestBlockId()!.Value).Single();
            var text = File.ReadAllText(letter);
            _out.WriteLine(text);

            // Извещение несёт «объём»; прежних полей у объекта нет.
            Assert.Contains("\"объём\": 4", text);
            Assert.DoesNotContain("\"масса\"", text);
            Assert.DoesNotContain("\"количество\"", text);
            var sent = DealFormat.Parse(text)!;
            Assert.Equal(DealFormat.Version, sent.Version);
            Assert.Equal(4m, sent.Items.Single().Amounts[Measures.Volume]);
            Assert.Equal($"{Concrete} 4 О", DealListViewModel.ItemsText(sent).Split(" – ")[0]);

            // ---- 3. Пётр принимает файл и оформляет получение ----
            Assert.True(DealFlow.Load(_b.Repo, new State(_b.Me, Petr), _dialog, letter), Messages);
            var record = _b.Repo.GetDealDocuments().Single();
            Assert.True(DealFlow.Receive(_b.Repo, new State(_b.Me, Petr), _dialog, new CommitShell(), record), Messages);

            var petrs = Live(_b, Concrete).Single(i => !i.Planned);
            Assert.Equal(4m, petrs.Amounts[Measures.Volume]);
            Assert.Null(petrs.Amounts[Measures.Qty]);
            Assert.Equal(Measures.Volume.Format, _b.Repo.GetObjectTraitsByName(Concrete)?.Format);
        }
        finally
        {
            UserSettings.Current.SyncWithCounterparties = sync0;
        }
    }

    // ================= г) документ прежнего вида не принимается; извещение несёт поле своего измерителя =================

    [Fact]
    public void г_Документ_прежнего_вида_не_читается_извещение_с_одним_полем()
    {
        const string old = """
            {
              "формат": "AL-документ",
              "версия": 1,
              "номер": 7,
              "создан": "2026-09-01T10:00:00",
              "отправитель": "Иван",
              "получатель": "Пётр",
              "предлагаю": { "момент": "2026-09-02T10:00:00", "объекты": [
                { "название": "Доска", "количество": 2, "составной": false, "сложный": false, "свойства": [] } ] }
            }
            """;
        Assert.Null(DealFormat.Parse(old));

        // Новое извещение: у объекта только поле своего измерителя; читается обратно.
        var fresh = new DealDocument { Sender = Ivan, Receiver = Petr };
        var item = new DealItem { Name = "Плитка" };
        item.SetAmount(Measures.Area, 2.25m);
        fresh.Items.Add(item);
        var text = DealFormat.ToText(fresh);
        Assert.Contains("\"площадь\": 2.25", text);
        Assert.DoesNotContain("\"количество\"", text);
        Assert.DoesNotContain("\"объём\"", text);
        Assert.Contains($"\"версия\": {DealFormat.Version}", text);
        var back = DealFlow.ToItem(DealFormat.Parse(text)!.Items.Single());
        Assert.Equal((Measures.Area.Code, 2.25m), (back.TypeField, back.Magnitude));
    }
    // ================= д) правила приёма с новым измерителем =================

    [Fact]
    public void д_Объёмное_присланное_при_нашем_весовом_эталоне()
    {
        // У нас «Бетон» весовой.
        Add(_a, _a.Me, Concrete, Measures.Mass, 100m);
        Assert.Equal(Measures.Mass.Format, _a.Repo.GetObjectTraitsByName(Concrete)?.Format);

        var item = new DealItem { Name = Concrete, Structure = 1, Matter = 1 };
        item.SetAmount(Measures.Volume, 4m);

        // «Наши свойства» (этап 4): объём переводится в массу коэффициентом «М↔О» нашего названия;
        // коэффициента нет – отказ с объяснением и его названием.
        var ex = Assert.Throws<InvalidOperationException>(() =>
            IncomingRules.Apply(_a.Repo, new[] { item }, rename: false, createFields: false));
        Assert.Contains("объёмный", ex.Message);
        Assert.Contains("весовой", ex.Message);
        Assert.Contains("М↔О", ex.Message);

        // С коэффициентом (у весового «М↔О» – объём единицы массы): масса = 4 ÷ 0,5 = 8.
        Assert.True(_a.Repo.SetNameFactor(Concrete, Factors.MassVolume, 0.5d));
        var converted = IncomingRules.Apply(_a.Repo, new[] { item }, rename: false, createFields: false).Single();
        Assert.Equal((Concrete, Measures.Mass.Code, 8m), (converted.Name, converted.TypeField, converted.Magnitude));
        Assert.Equal(Measures.Mass.Format, converted.Traits.Format);

        // «Под другим названием»: «Бетон 2», объёмный, величина прежняя.
        var accepted = IncomingRules.Apply(_a.Repo, new[] { item }, rename: true, createFields: false).Single();
        Assert.Equal($"{Concrete} 2", accepted.Name);
        Assert.Equal((Measures.Volume.Code, 4m), (accepted.TypeField, accepted.Magnitude));
        Assert.Equal(Measures.Volume.Format, accepted.Traits.Format);
    }
}
