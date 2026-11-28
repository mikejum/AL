using System.ComponentModel;
using System.Data.OleDb;
using System.Globalization;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 116 (этап 3 «новых измерителей», 27.09.2026). Окна «Изменить», «Удалить», «Актуализировать»,
/// «Рабочее время» и ручное выбытие принимают объём, длину и площадь наравне с массой:
/// а) «Изменить» объёмному объекту объём вверх (авто-добавление недостающего, служебные 1 и 20
///    в блоке) и вниз (авто-удаление излишка, служебное 14);
/// б) смена формата на объёмный — только вместе с новым названием;
/// в) «Удалить» часть по объёму — остаток в столбце «Объём»;
/// г) «Удалить» будущим моментом — отрицательный плановый по длине (из окна по объекту — целиком,
///    из ручного ввода — вписанной величиной), его актуализация, в том числе частичная;
/// д) частичная актуализация планового прихода по объёму;
/// е) «Рабочее время» у объёмного — объём показан и не тронут.
/// После каждой операции строки «Объекты» проверяются по столбцам «Объём»/«Длина».
/// </summary>
[Collection("Настройки программы")]
public sealed class MeasuresModifyTests : IDisposable
{
    private const string DateFormat = "dd-MM-yyyy HH:mm";

    private readonly TestBase _db;
    private readonly MeasuresShown _shown = new();   // О, Д, П – показ включён (этап 5)
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private readonly DateTime _term = DateTime.Today.AddDays(10).AddHours(12);
    private int _step;

    /// <summary>
    /// «ПРИНУДИТЕЛЬНЫЙ РАСЧЁТ ТРУДОВОЙ СТОИМОСТИ» – СНЯТ на время теста, прежнее значение возвращается: тесты берут копию
    /// настоящего settings.json, и при включённой галочке (умолчание с 01.10.2026) запись требовала «Работа выполнена»
    /// (07.10.2026). Тест, на итог которого влияет параметр, задаёт его сам.
    /// </summary>
    private readonly bool _wasForceCost = UserSettings.Current.ForceCostCalculation;

    public MeasuresModifyTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        AppClock.UseSystemTime = true;
        UserSettings.Current.ForceCostCalculation = false;
    }

    public void Dispose()
    {
        UserSettings.Current.ForceCostCalculation = _wasForceCost;
        _shown.Dispose();
        _db.Dispose();
    }

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    // ---------------- заглушки окружения окна ----------------

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public List<string> Questions { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);

        public bool Confirm(string message, string title = "Подтверждение")
        {
            Questions.Add(message);
            return true;
        }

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

    private State NewState() => new() { CurrentSubjectId = _db.Me };

    // ---------------- данные ----------------

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    /// <summary>Добавить объект величиной в одном измерителе (плановый — при сроке в будущем).</summary>
    private int Add(string name, Measure measure, decimal value, DateTime? term = null, double work = 0d)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[]
            {
                new ObjectAddData(CatalogRef(name), term ?? moment, null, null, null, work,
                    Values: Amounts.Single(measure, value))
            },
            NoValues, NoValues);
        return Obj(name);
    }

    private int? Find(string name)
        => _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true);

    private int Obj(string name) => Find(name) ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    private List<MergeObjectInfo> LiveOf(string name)
    {
        var ids = _db.LiveObjectIds();
        return ids.Count == 0
            ? new List<MergeObjectInfo>()
            : _db.Repo.GetObjectsInfo(ids).Where(i => i.Name.Trim() == name).ToList();
    }

    private string ConnectionString => _db.ConnectionString;

    /// <summary>Столбец строки «Объекты» (null — пусто).</summary>
    private decimal? Column(int id, string column)
    {
        using var conn = new OleDbConnection(ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand($"SELECT [{column}] FROM [Объекты] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? null : Convert.ToDecimal(v);
    }

    private List<int> Ints(string sql, params object[] args)
    {
        using var conn = new OleDbConnection(ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand(sql, conn);
        foreach (var a in args)
        {
            cmd.Parameters.AddWithValue("?", a);
        }

        var list = new List<int>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(Convert.ToInt32(r[0]));
        }

        return list;
    }

    private int LastBlock() => Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single();

    /// <summary>Номера служебных операций последнего блока (Создание ≠ 0).</summary>
    private List<int> ServiceOps(int block)
        => Ints("SELECT [Номер операции] FROM [Операции] WHERE [Блок] = ? AND IIF([Создание] IS NULL, 0, [Создание]) <> 0", block);

    private static string Num(decimal v) => v.ToString(CultureInfo.CurrentCulture);

    private static decimal Parse(string? s)
        => decimal.Parse((s ?? string.Empty).Trim().Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture);

    private static FieldEntry Named(IEnumerable<FieldEntry> fields, string name) => fields.First(f => f.Name == name);

    private string TermText => _term.ToString(DateFormat, CultureInfo.CurrentCulture);

    private void DumpMessages()
    {
        foreach (var m in _dialog.Messages) _out.WriteLine("сообщение: " + m);
        foreach (var q in _dialog.Questions) _out.WriteLine("вопрос: " + q);
    }

    private ModifyOperationViewModel OpenModify(params int[] ids)
    {
        var w = new ModifyOperationViewModel(_db.Repo, NewState(), _dialog, _shell, ids);
        Assert.True(w.Load(), string.Join(" | ", _dialog.Messages));
        return w;
    }

    private DeleteOperationViewModel OpenDelete(params int[] ids)
    {
        var w = new DeleteOperationViewModel(_db.Repo, NewState(), _dialog, _shell, ids);
        Assert.True(w.Load(), string.Join(" | ", _dialog.Messages));
        return w;
    }

    // ================= а) «Изменить»: объём вверх и вниз =================

    [Fact]
    public void Изменить_объём_вверх_добавляет_недостающее_и_вниз_удаляет_излишек()
    {
        var id = Add("Вода", Measures.Volume, 5m);
        Assert.Equal(5m, Column(id, "Объём"));
        Assert.Equal(0m, Column(id, "Количество") ?? 0m);

        // Вверх: 5 → 8.
        var w = OpenModify(id);
        var after = w.AfterRows[0];
        Assert.Equal("5", after.VolumeField.Value);
        Assert.False(after.VolumeField.IsReadOnly);  // формат «объёмный» известен эталону — своё поле открыто
        Assert.True(after.MassField.IsReadOnly);
        after.VolumeField.Value = "8";
        Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));
        DumpMessages();

        var up = Assert.Single(LiveOf("Вода"));
        Assert.Equal(8m, Column(up.Id, "Объём"));
        Assert.Equal(8m, up.Amounts[Measures.Volume]);
        var upOps = ServiceOps(LastBlock());
        _out.WriteLine("служебные операции (вверх): " + string.Join(", ", upOps));
        Assert.Contains(1, upOps);    // авто-добавление недостающего
        Assert.Contains(20, upOps);   // соединение с изменённым

        // Вниз: 8 → 3.
        w = OpenModify(up.Id);
        w.AfterRows[0].VolumeField.Value = "3";
        Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));
        DumpMessages();

        var down = Assert.Single(LiveOf("Вода"));
        Assert.Equal(3m, Column(down.Id, "Объём"));
        Assert.Equal(0m, Column(down.Id, "Масса") ?? 0m);
        var downOps = ServiceOps(LastBlock());
        _out.WriteLine("служебные операции (вниз): " + string.Join(", ", downOps));
        Assert.Contains(14, downOps);  // излишек удалён служебным «Удалить»
    }

    [Fact]
    public void Изменить_текст_в_объёме_отвергается()
    {
        UiThread.Run(() =>
        {
        var w = OpenModify(Add("Вода", Measures.Volume, 5m));
        w.AfterRows[0].VolumeField.Value = "пять";

        Assert.False(w.TryCommit());
        UiThread.DoEvents();
        Assert.Empty(_dialog.Messages);
        Assert.Equal("пять", w.AfterRows[0].VolumeField.Value);
        Assert.False(w.TryCommit());
        DumpMessages();
        Assert.Contains("Недопустимый формат для числового поля.", _dialog.Messages);
        Assert.Equal("пять", w.AfterRows[0].VolumeField.Value);
        });
    }

    // ================= б) смена формата на объёмный =================

    [Fact]
    public void Смена_формата_на_объёмный_только_с_новым_названием()
    {
        var id = Add("Брус", Measures.Qty, 2m);

        // Без переименования — отказ.
        var w = OpenModify(id);
        var after = w.AfterRows[0];
        after.QtyField.Value = string.Empty;
        after.VolumeField.Value = "0.5";
        Assert.False(w.TryCommit());
        DumpMessages();
        Assert.Contains(_dialog.Messages, m => m.Contains("должно быть изменено и название", StringComparison.Ordinal));
        Assert.Equal(2m, Column(id, "Количество"));
        _dialog.Messages.Clear();

        // С новым названием — объект объёмный.
        w = OpenModify(id);
        after = w.AfterRows[0];
        after.NameField.Value = "Брус объёмный";
        Assert.False(after.VolumeField.IsReadOnly);   // у нового названия открыты все натуральные поля
        after.QtyField.Value = string.Empty;
        after.VolumeField.Value = "0.5";
        Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));
        DumpMessages();

        Assert.Null(Find("Брус"));
        var made = Assert.Single(LiveOf("Брус объёмный"));
        Assert.Equal(0.5m, Column(made.Id, "Объём"));
        Assert.Equal(0m, Column(made.Id, "Количество") ?? 0m);
        Assert.Equal(Measures.Volume.Format, _db.Repo.GetObjectTraitsByName("Брус объёмный")?.Format);
    }

    // ================= в) «Удалить» часть по объёму =================

    [Fact]
    public void Удалить_часть_по_объёму()
    {
        var id = Add("Вода", Measures.Volume, 10m);
        var w = OpenDelete(id);
        var row = w.BeforeRows[0];
        Assert.Equal("10", row.VolumeField.Value);
        Assert.False(row.VolumeField.IsReadOnly);
        Assert.True(row.MassField.IsReadOnly);

        row.VolumeField.Value = "4";
        Assert.False(row.IsWhole);
        Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));
        DumpMessages();

        var rest = Assert.Single(LiveOf("Вода"));
        Assert.NotEqual(id, rest.Id);
        Assert.Equal(6m, Column(rest.Id, "Объём"));
    }

    // ================= г) отрицательный плановый по длине и его актуализация =================

    [Fact]
    public void Удалить_будущим_моментом_даёт_отрицательный_плановый_по_длине()
    {
        var id = Add("Кабель", Measures.Length, 20m);
        var w = OpenDelete(id);
        var row = w.BeforeRows[0];

        Named(w.Fields, "Момент операции").Value = TermText;
        Assert.Equal("2. Удалить объекты", w.HeaderText);
        Assert.Equal("-20", row.LengthField.Value);
        Assert.False(row.LengthField.IsReadOnly);
        Assert.True(row.MassField.IsReadOnly);

        Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));
        DumpMessages();

        var live = LiveOf("Кабель");
        var plan = Assert.Single(live, i => i.Planned);
        Assert.Equal(-20m, Column(plan.Id, "Длина"));
        Assert.Equal(0m, Column(plan.Id, "Масса") ?? 0m);
        Assert.Equal(_term, plan.ArrivalDate);
        Assert.Equal(20m, Column(Assert.Single(live, i => !i.Planned).Id, "Длина"));
    }

    /// <summary>
    /// Вписанная величина (−5 из 20): плановый объект – на вписанное, а не на весь источник. При
    /// выключенном резервировании вещь не трогается, необязательство свободно; при включённом
    /// резервируются равные величины: вещь делится на 5 (под необязательством) и свободные 15
    /// (решение пользователя, 03.10.2026).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Удалить_будущим_моментом_вписанной_величиной_по_длине(bool reserve)
    {
        using var reserveMode = TestBase.Reserve(reserve);
        var id = Add("Кабель", Measures.Length, 20m);
        var w = OpenDelete(id);
        var row = w.BeforeRows[0];

        Named(w.Fields, "Момент операции").Value = TermText;
        row.LengthField.Value = "-5";

        Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));
        DumpMessages();

        var live = LiveOf("Кабель");
        var plan = Assert.Single(live, i => i.Planned);
        Assert.Equal(-5m, Column(plan.Id, "Длина"));
        if (!reserve)
        {
            var kept = Assert.Single(live, i => !i.Planned);
            Assert.Equal(id, kept.Id);
            Assert.Equal(20m, Column(kept.Id, "Длина"));
            Assert.False(kept.Reserved);
            Assert.False(plan.Reserved);
        }
        else
        {
            var facts = live.Where(i => !i.Planned).ToList();
            Assert.Equal(2, facts.Count);
            Assert.Equal(20m, facts.Sum(f => Column(f.Id, "Длина") ?? 0m));
            var held = Assert.Single(facts, f => f.Reserved);
            Assert.Equal(5m, Column(held.Id, "Длина"));
            Assert.Equal(plan.Id, held.ReserveKey);
            Assert.Equal(held.Id, plan.ReserveKey);
            Assert.Equal(15m, Column(Assert.Single(facts, f => !f.Reserved).Id, "Длина"));
        }
    }

    [Fact]
    public void Ручной_ввод_будущим_моментом_создаёт_плановое_выбытие_по_длине()
    {
        var w = new ManualDepartureViewModel(_db.Repo, NewState(), _dialog, _shell);
        Assert.Contains(w.ObjectFields, f => f.Name == "Длина");
        Assert.Contains(w.ObjectFields, f => f.Name == "Площадь");

        Named(w.ObjectFields, "Название").Value = "Кабель";
        Named(w.ObjectFields, "Длина").Value = "5";
        Named(w.Fields, "Момент операции").Value = TermText;
        Assert.Equal("-5", Named(w.ObjectFields, "Длина").Value);

        Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));
        DumpMessages();

        var plan = Assert.Single(LiveOf("Кабель"));
        Assert.True(plan.Planned);
        Assert.Equal(-5m, Column(plan.Id, "Длина"));
        Assert.Equal(Measures.Length.Format, _db.Repo.GetObjectTraitsByName("Кабель")?.Format);
    }

    [Theory]
    [InlineData(false)]   // целиком: факт 20 → 15, план исчез
    [InlineData(true)]    // частично (−3): факт 20 → 17, остаток плана −2
    public void Актуализация_планового_выбытия_по_длине(bool partial)
    {
        var fact = Add("Кабель", Measures.Length, 20m);
        _db.Repo.RegisterPlannedDeparture(_db.Me, "Кабель", Measures.Length.Code, 5m, _term, null);
        var minus = Assert.Single(LiveOf("Кабель"), i => i.Planned);
        Assert.Equal(-5m, Column(minus.Id, "Длина"));

        var w = ActualizeDeleteViewModel.TryCreate(_db.Repo, _dialog, _shell, minus.Id);
        Assert.NotNull(w);
        Assert.Equal("Длина", w!.EditableHeader);
        Assert.Equal("-5", w.PlanRow.LengthField.Value);
        Assert.False(w.PlanRow.LengthField.IsReadOnly);
        Assert.True(w.PlanRow.MassField.IsReadOnly);
        Assert.True(w.HasFactual);
        Assert.Equal("5", w.BeforeRows[1].LengthField.Value);

        if (partial)
        {
            w.PlanRow.LengthField.Value = "-3";
            Assert.Equal("3", w.BeforeRows[1].LengthField.Value);   // фактическая строка зеркалит списываемое
        }

        Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));
        DumpMessages();

        var live = LiveOf("Кабель");
        var rest = Assert.Single(live, i => !i.Planned);
        Assert.NotEqual(fact, rest.Id);
        Assert.Equal(partial ? 17m : 15m, Column(rest.Id, "Длина"));
        if (partial)
        {
            Assert.Equal(-2m, Column(Assert.Single(live, i => i.Planned).Id, "Длина"));
        }
        else
        {
            Assert.DoesNotContain(live, i => i.Planned);
        }
    }

    // ================= д) частичная актуализация планового прихода по объёму =================

    [Fact]
    public void Частичная_актуализация_планового_прихода_по_объёму()
    {
        var planned = Add("Бетон", Measures.Volume, 5m, term: _term);
        Assert.True(_db.Repo.GetObjectsInfo(new[] { planned })[0].Planned);

        var w = new ActualizeOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { planned });
        Assert.True(w.Load(), string.Join(" | ", _dialog.Messages));

        var planSide = w.Sides[0];
        var volume = Named(planSide.ObjectFields, "Объём");
        Assert.Equal("5", volume.Value);
        Assert.False(volume.IsReadOnly);
        Assert.True(Named(planSide.ObjectFields, "Масса").IsReadOnly);

        volume.Value = "2";
        Assert.Equal("2", Named(w.Sides[1].ObjectFields, "Объём").Value);   // «Станет» повторяет взятое

        Assert.True(w.TryCommit(), string.Join(" | ", _dialog.Messages));
        DumpMessages();

        var live = LiveOf("Бетон");
        Assert.Equal(2m, Column(Assert.Single(live, i => !i.Planned).Id, "Объём"));
        Assert.Equal(3m, Column(Assert.Single(live, i => i.Planned).Id, "Объём"));
    }
}
