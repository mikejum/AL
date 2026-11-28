using System.Data;
using System.Globalization;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 152 – «17. ПОТРЕБИТЬ» (решения пользователя, 05.10.2026): фактические объекты выбывают, потреблённые своим
/// субъектом или работником; запись – как «Удалить» текущим моментом, действие блока 20, операция 33 (номер 22 занят
/// показом «Получить», см. Consumption), потребитель – в служебном поле расходной фазы «Потребители».
/// а) целиком: объект выбыл, операция 33, блок 20, потребитель в поле «Потребители» (поле скрыто из окон операций);
/// б) часть кучи: остаток жив и с партиями, «Отменить операцию» возвращает кучу целиком;
/// в) отказы: плановый объект, «чужой» потребитель, субъектный объект – ничего не записано;
/// г) субъект, который потреблял, удалить нельзя (CountReferences &gt; 0);
/// д) первое окно: без потребителя – просьба выбрать; «чужой» не ставится; отрицательный, субъектный и плановый
///    объекты не принимаются; с потребителем и объектом – открывается второе окно;
/// е) второе окно: заголовок, кнопка, тема Помощи, умолчание «[Потребили]»; будущий момент – «Создать»; запись;
/// ж) плановое потребление (решение пользователя, 05.10.2026): отрицательный плановый операцией 33, потребитель в её
///    фазе; актуализация переносит потребителя в фазу расхода.
/// </summary>
[Collection("Настройки программы")]
public sealed class ConsumeTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public ConsumeTests()
    {
        _db = new TestBase();
        AppClock.UseSystemTime = true;
    }

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private void Add(string name, int qty, bool planned = false)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), planned ? moment.AddDays(10) : moment, qty, null, null) },
            NoValues, NoValues);
    }

    private int Obj(string name, int? subject = null)
        => _db.Repo.FindCurrentObjectByCatalog(subject ?? _db.Me, CatalogRef(name), allowNegative: true)
           ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    private IReadOnlyList<MergeObjectInfo> Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name == name).ToList();

    private int Scalar(string sql, params object?[] args)
        => Convert.ToInt32(_db.Repo.Query(sql, args).Rows[0][0]);

    private int Blocks() => Scalar("SELECT COUNT(*) FROM [Операционные блоки]");

    private int Consume(int consumer, MergePartInput part, DateTime? opTime = null)
    {
        var m = Moment();
        return _db.Repo.ConsumeObjects(consumer, new[] { part }, m, opTime ?? m, null, NoValues, NoValues);
    }

    private static MergePartInput Whole(int id) => MergePartInput.Of(id, true, Amounts.Empty);

    private static MergePartInput Part(int id, int qty)
        => MergePartInput.Of(id, false, Amounts.Empty.With(Measures.Qty, qty));

    private static void Refused(Action act, string fragment)
    {
        var e = Assert.ThrowsAny<Exception>(act);
        Assert.Contains(fragment, e.Message);
    }

    /// <summary>Ключ потребителя в поле «Потребители» расходной фазы операции.</summary>
    private string? ConsumerOf(int opId)
    {
        var field = _db.Repo.GetConsumerFieldId();
        Assert.True(field > 0, "поля «Потребители» нет");
        var t = _db.Repo.Query(
            "SELECT v.[Значение] FROM [Значения фазы] AS v INNER JOIN [Фаза] AS f ON v.[Фаза] = f.[ID] "
            + "WHERE f.[Операция] = ? AND f.[Расход] = True AND v.[Поле] = ?", new object?[] { opId, field });
        return t.Rows.Count == 0 ? null : t.Rows[0][0]?.ToString();
    }

    // ---------------- а ----------------

    [Fact]
    public void а_Потребить_целиком_операция_33_действие_20_потребитель_в_фазе()
    {
        var worker = _db.AddSubject("Иван Т152", SubjectSide.WorkerTab);
        Add("Яблоко", 1);
        var id = Obj("Яблоко");

        var opId = Consume(worker, Whole(id));

        Assert.Empty(Live("Яблоко"));
        var row = _db.Repo.Query(
            "SELECT o.[Номер операции], b.[Действие], o.[Плановая] FROM [Операции] AS o "
            + "INNER JOIN [Операционные блоки] AS b ON o.[Блок] = b.[ID] WHERE o.[ID] = ?", new object?[] { opId }).Rows[0];
        Assert.Equal(Consumption.Operation, Convert.ToInt32(row[0]));
        Assert.Equal(33, Consumption.Operation);
        Assert.Equal(Consumption.Action, Convert.ToInt32(row[1]));
        Assert.Equal(20, Consumption.Action);
        Assert.False(Convert.ToBoolean(row[2]));
        Assert.Equal("Потребить", OperationAction.NameOf(Consumption.Action));
        Assert.Equal("Потребить", OperationVerbs.Full(Consumption.Operation));

        Assert.Equal(worker.ToString(CultureInfo.InvariantCulture), ConsumerOf(opId));
        var detail = new CorrectionDetailViewModel(_db.Repo,
            new MainHost.StateStub { CurrentSubjectId = _db.Me, CurrentSubjectName = "Я сам" },
            new MainHost.DialogStub(), new MainHost.ShellStub(), opId);
        Assert.True(detail.Load());
        var consumer = Assert.Single(detail.Breakdown!.OperationView!.Cast<DataRowView>(), r => r["Поле"]?.ToString() == "Потребитель");
        Assert.Equal("Иван Т152", consumer["Значение"]);
        Assert.DoesNotContain("Иван Т152", detail.HeaderText);

        // Поле служебное: в окнах операций его нет, в справочнике фаз (includeHidden) – есть.
        Assert.DoesNotContain(_db.Repo.GetPhaseFields(isExpense: true), f => f.Name == DealParty.Consumers);
        Assert.Contains(_db.Repo.GetPhaseFields(isExpense: true, includeHidden: true), f => f.Name == DealParty.Consumers);
        Assert.True(DealParty.IsParty(DealParty.Consumers));

        // Потреблённый объект – в расходной фазе операции 33.
        Assert.Equal(1, Scalar(
            "SELECT COUNT(*) FROM [Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID] "
            + "WHERE f.[Операция] = ? AND f.[Расход] = True AND g.[Объект] = ?", opId, id));
    }

    // ---------------- б ----------------

    [Fact]
    public void б_Часть_кучи_остаток_с_партиями_отмена_возвращает()
    {
        Add("Хлеб", 3);
        Add("Хлеб", 2);   // авто-соединение – куча 5 с партиями
        var pile = Live("Хлеб").Single();
        Assert.Equal(5, pile.Amounts.Qty);

        var opId = Consume(_db.Me, Part(pile.Id, 2));

        var rest = Live("Хлеб").Single();
        Assert.Equal(3, rest.Amounts.Qty);
        Assert.NotEqual(pile.Id, rest.Id);
        Assert.True(Scalar($"SELECT COUNT(*) FROM [{Lots.Table}] WHERE [{Lots.Owner}] = ?", rest.Id) > 0,
            "у остатка нет партий");
        Assert.Equal(_db.Me.ToString(CultureInfo.InvariantCulture), ConsumerOf(opId));

        // Больше, чем есть, – отказ (будущего момента у «Потребить» нет).
        var blocks = Blocks();
        Refused(() => Consume(_db.Me, Part(rest.Id, 7)), "Нельзя потребить больше, чем имеется.");
        Assert.Equal(blocks, Blocks());

        _db.Repo.UndoOperation(opId, null, NoValues);
        var back = Live("Хлеб");
        Assert.Single(back);
        Assert.Equal(5, back[0].Amounts.Qty);
    }

    // ---------------- в ----------------

    [Fact]
    public void в_Отказы_будущий_момент_плановый_чужой_субъектный()
    {
        Add("Сыр", 2);
        var cheese = Obj("Сыр");
        var blocks = Blocks();

        // «Чужой» потребитель.
        var guest = _db.AddSubject("Гость Т152", SubjectSide.OtherTab);
        Refused(() => Consume(guest, Whole(cheese)), "свой субъект или работник");
        Refused(() => Consume(0, Whole(cheese)), "Выберите потребителя");

        // Плановый объект.
        Add("Молоко", 1, planned: true);
        Refused(() => Consume(_db.Me, Whole(Obj("Молоко"))), "только фактические");

        // Субъектный объект (люди) не потребляется.
        var petr = _db.AddSubject("Пётр Т152", SubjectSide.OwnTab);
        _db.Repo.EnsureSubjectObject(petr, Moment());
        var blocksBefore = Blocks();
        Refused(() => Consume(_db.Me, Whole(Obj("Пётр Т152", petr))), "не может участвовать");
        Assert.Equal(blocksBefore, Blocks());
        Assert.Single(Live("Пётр Т152"));

        Assert.Equal(2, Live("Сыр").Single().Amounts.Qty);
        Assert.True(Blocks() >= blocks);
    }

    // ---------------- ж ----------------

    [Fact]
    public void ж_Плановое_потребление_и_актуализация()
    {
        Add("Кефир", 3);
        var kefir = Obj("Кефир");
        var worker = _db.AddSubject("Сидоров Т152", SubjectSide.WorkerTab);
        var reg = AppClock.Now.AddTicks(-(AppClock.Now.Ticks % TimeSpan.TicksPerMinute)).AddMinutes(-5);
        var opId = _db.Repo.ConsumeObjects(worker, new[] { Part(kefir, 2) }, reg, reg.AddDays(3), null, NoValues, NoValues);

        // Факт не тронут, появился отрицательный плановый (необязательство) – операцией 33, потребитель в её фазе.
        Assert.Equal(3, Live("Кефир").Where(i => !i.Planned).Sum(i => i.Amounts.Qty ?? 0));   // резерв может разделить факт
        var negative = Live("Кефир").Single(i => i.Planned);
        Assert.Equal(-2, negative.Amounts.Qty);
        Assert.Equal(Consumption.Operation, Scalar("SELECT [Номер операции] FROM [Операции] WHERE [ID] = ?", opId));
        var field = _db.Repo.GetConsumerFieldId();
        Assert.Equal(worker.ToString(CultureInfo.InvariantCulture), _db.Repo.Query(
            "SELECT v.[Значение] FROM [Значения фазы] AS v INNER JOIN [Фаза] AS f ON v.[Фаза] = f.[ID] WHERE f.[Операция] = ? AND v.[Поле] = ?",
            new object?[] { opId, field }).Rows[0][0]?.ToString());

        // Актуализация: потребитель – в фазе расхода исполнения.
        Assert.False(_db.Repo.ActualizeNegativePlan(negative.Id, out _, operationTime: AppClock.Now));   // false – остатка плана нет
        var actualOp = Scalar("SELECT MAX([ID]) FROM [Операции] WHERE [Номер операции] = 10");
        Assert.Equal(worker.ToString(CultureInfo.InvariantCulture), ConsumerOf(actualOp));
        Assert.Equal(1, Live("Кефир").Where(i => !i.Planned).Sum(i => i.Amounts.Qty ?? 0));
        Assert.DoesNotContain(Live("Кефир"), i => i.Planned);
    }

    // ---------------- г ----------------

    [Fact]
    public void г_Потреблявшего_субъекта_удалить_нельзя()
    {
        var worker = _db.AddSubject("Сидоров Т152", SubjectSide.WorkerTab);
        var table = _db.DbOptions.Tables["Subjects"];
        Assert.Equal(0, _db.Repo.CountReferences(table, worker));

        Add("Чай", 4);
        Consume(worker, Part(Obj("Чай"), 1));

        Assert.True(_db.Repo.CountReferences(table, worker) > 0, "потребитель считается неиспользуемым");
    }

    // ---------------- д ----------------

    private static DataRowView Row(int id, string name, int type, double qty)
    {
        var t = new DataTable();
        t.Columns.Add("ID", typeof(int));
        t.Columns.Add("Название", typeof(string));
        t.Columns.Add("ТипОбъекта", typeof(int));
        t.Columns.Add("Количество", typeof(double));
        t.Rows.Add(id, name, type, qty);
        return t.DefaultView[0];
    }

    [Fact]
    public void д_Первое_окно_потребитель_и_отбор_объектов()
    {
        Add("Печенье", 3);
        var id = Obj("Печенье");
        var worker = _db.AddSubject("Работник Т152", SubjectSide.WorkerTab);
        var guest = _db.AddSubject("Чужой Т152", SubjectSide.OtherTab);

        UiThread.Run(() =>
        {
            var dialog = new MainHost.DialogStub();
            var shell = new MainHost.ShellStub();
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var vm = new ConsumeObjectsViewModel(_db.Repo, state, dialog, shell);

            Assert.Equal("16. Потребить", vm.MenuTitle);   // с 08.10.2026 – после «15. Выполнить работу»
            Assert.Equal("Потребитель:", vm.CounterpartyLabel);
            Assert.Equal(CurrentObjectsViewModel.PlannedActual, vm.LockedPlannedKind);
            Assert.False(CurrentObjectsViewModel.PlannedChoiceAccepts(vm.LockedPlannedKind, planned: true, obligation: false));
            Assert.NotNull(HelpCatalog.Find(vm.HelpTopic));

            var good = Row(id, "Печенье", 0, 3);

            // Без потребителя – просьба выбрать, второе окно не открывается.
            Assert.False(vm.RunSelectionAction(new[] { good }));
            Assert.Contains(ConsumeObjectsViewModel.ChooseConsumer, dialog.Messages);
            Assert.Equal(0, shell.Shown);

            // «Чужой» потребителем не ставится, работник – ставится.
            Assert.False(vm.SetConsumer(guest));
            Assert.True(vm.SetConsumer(worker));
            Assert.Equal(worker, vm.ConsumerId);

            // Отрицательный и субъектный объекты не принимаются.
            Assert.True(vm.RejectNegativeSelection(new[] { Row(id, "Печенье", 0, -2) }));
            Assert.False(vm.AcceptsRow(Row(id, "Печенье", 0, -2)));
            dialog.Messages.Clear();
            Assert.True(vm.RejectNegativeSelection(new[] { Row(id, "Пётр", Measures.SubjectCode, 1) }));
            Assert.Contains(dialog.Messages, msg => msg.Contains("не может участвовать"));
            Assert.False(vm.RejectNegativeSelection(new[] { good }));

            // С потребителем и объектом – второе окно.
            Assert.False(vm.RunSelectionAction(new[] { good }));   // заглушка оболочки отвечает отказом
            Assert.Equal(1, shell.Shown);

            // ПОТРЕБИТЕЛЯ ПО УМОЛЧАНИЮ НЕТ (решение пользователя, 22.10.2026; с 07.10.2026 им был текущий субъект); выбранный – остаётся.
            var fresh = new ConsumeObjectsViewModel(_db.Repo, state, dialog, shell);
            fresh.Activate();
            Assert.Equal(0, fresh.ConsumerId);
            Assert.True(fresh.FlashesMissingSubject);
            Assert.True(fresh.SetConsumer(worker));
            fresh.Activate();
            Assert.Equal(worker, fresh.ConsumerId);
        });
    }

    // ---------------- е ----------------

    [Fact]
    public void е_Второе_окно_умолчания_будущий_момент_и_запись()
    {
        Add("Сок", 2);
        var id = Obj("Сок");
        var worker = _db.AddSubject("Петров Т152", SubjectSide.WorkerTab);

        UiThread.Run(() =>
        {
            var dialog = new MainHost.DialogStub();
            var shell = new MainHost.ShellStub();
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var vm = new ConsumeOperationViewModel(_db.Repo, state, dialog, shell, new[] { id }, worker, "Петров Т152");
            Assert.True(vm.Load());

            Assert.Equal("Потребить", vm.OkText);
            Assert.Equal("Потребить", vm.HelpTopic);
            Assert.Contains("Потребить объект", vm.HeaderText);
            Assert.DoesNotContain("Петров Т152", vm.HeaderText);
            Assert.NotNull(HelpCatalog.Find(vm.HelpTopic));
            var comment = vm.Fields.Single(f => f.Name == DeleteOperationViewModel.FComment);
            Assert.Equal("[Потребили]", comment.Value);
            Assert.DoesNotContain(vm.Fields, f => f.Name.Contains(DealParty.Consumers));

            // Будущий момент – плановое потребление (решение пользователя, 05.10.2026): «Создать» отрицательный плановый.
            var op = vm.Fields.Single(f => f.Name == DeleteOperationViewModel.FOpTime);
            var was = op.Value;
            op.Value = AppClock.Now.AddDays(2).ToString(DeleteOperationViewModel.DateFormat, CultureInfo.CurrentCulture);
            Assert.Equal("Потребить", vm.OkText);
            Assert.Equal("2. Потребить объект", vm.HeaderText);

            op.Value = was;
            Assert.Equal("Потребить", vm.OkText);
            Assert.True(vm.TryCommit(), string.Join(" | ", dialog.Messages));
        });

        Assert.Empty(Live("Сок"));
        var opId = Scalar("SELECT MAX([ID]) FROM [Операции] WHERE [Номер операции] = ?", Consumption.Operation);
        Assert.Equal(worker.ToString(CultureInfo.InvariantCulture), ConsumerOf(opId));
        Assert.Equal("[Потребили]", _db.Repo.Query("SELECT [Комментарий] FROM [Операции] WHERE [ID] = ?",
            new object?[] { opId }).Rows[0][0]?.ToString());
    }

    /// <summary>
    /// ТЕСТ 299 (решение пользователя, 15.10.2026): «Потребить» – если среди выбранных есть орудие (вещь под необязательством либо с Ов &gt; 0),
    /// вопрос «Потребляется только пища…»: потребитель – другой свой или работник – с советом «используйте действие Передать», сам
    /// текущий субъект – без него. «Нет» – второе окно не открывается; пища без вопроса.
    /// </summary>
    [Fact]
    public void Тест299_орудие_вопрос_о_пище()
    {
        Add("Хлеб", 1);
        Add("Молоток", 1);
        var bread = Obj("Хлеб");
        var hammer = Obj("Молоток");
        using (var conn = new System.Data.OleDb.OleDbConnection(_db.ConnectionString))   // поработал орудием
        {
            conn.Open();
            new System.Data.OleDb.OleDbCommand($"UPDATE [Справочник объектов] SET [{ObjectArticle.Column}] = {ObjectArticle.Tools} WHERE [Название] = 'Молоток'", conn).ExecuteNonQuery();   // статья – у названия (17.10.2026)
        }
        var worker = _db.AddSubject("Работник Т299", SubjectSide.WorkerTab);

        UiThread.Run(() =>
        {
            var dialog = new MainHost.DialogStub { Answer = false };
            var shell = new MainHost.ShellStub();
            var vm = new ConsumeObjectsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog, shell);
            Assert.True(vm.SetConsumer(worker));

            vm.RunSelectionAction(new[] { Row(bread, "Хлеб", 0, 1) });
            Assert.Empty(dialog.Questions);                                     // пища – без вопроса
            Assert.Equal(1, shell.Shown);

            Assert.False(vm.RunSelectionAction(new[] { Row(hammer, "Молоток", 0, 1) }));
            Assert.Equal(ConsumeObjectsViewModel.FoodQuestion, Assert.Single(dialog.Questions));
            Assert.Equal(1, shell.Shown);                                      // «Нет» – второго окна нет

            Assert.True(vm.SetConsumer(_db.Me));
            dialog.Questions.Clear();
            Assert.False(vm.RunSelectionAction(new[] { Row(hammer, "Молоток", 0, 1) }));
            Assert.Equal(ConsumeObjectsViewModel.FoodQuestionSelf, Assert.Single(dialog.Questions));

            dialog.Answer = true;                                               // «Да» – дальше, во второе окно
            vm.RunSelectionAction(new[] { Row(hammer, "Молоток", 0, 1) });
            Assert.Equal(2, shell.Shown);
        });
    }
}
