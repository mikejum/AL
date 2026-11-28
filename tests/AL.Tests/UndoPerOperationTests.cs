using AL.Data;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ОТМЕНА — ПО ОПЕРАЦИИ НА КАЖДУЮ ОПЕРАЦИЮ БЛОКА (ошибка, найденная пользователем 14.09.2026).
/// «Добавить», за которым последовало авто-соединение, отменялось верно, но записывалось одной
/// операцией отмены на весь блок: в её «Было»/«Стало» попадали объекты всех операций сразу —
/// отменённый и тот, с которым он авто-соединился. Отмена обязана записываться (и потому
/// показываться) последовательными операциями в обратном порядке: а) отмена авто-соединения,
/// б) отмена добавления. Пользовательская — только последняя (отмена самой операции пользователя).
/// </summary>
public sealed partial class UndoPerOperationTests : IDisposable
{
    private readonly TestBase _db;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public UndoPerOperationTests() => _db = new TestBase();

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private OleDbConnection Open()
    {
        var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        return conn;
    }

    private List<int> Ints(string sql, params object[] args)
    {
        using var conn = Open();
        using var cmd = new OleDbCommand(sql, conn);
        foreach (var a in args)
        {
            cmd.Parameters.AddWithValue("?", a);
        }

        using var r = cmd.ExecuteReader();
        var list = new List<int>();
        while (r.Read())
        {
            list.Add(r[0] is DBNull ? 0 : Convert.ToInt32(r[0]));
        }

        return list;
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    /// <summary>Добавить объект; вернуть блок операции и живой объект этого названия после неё.</summary>
    private (int Block, int Live) Add(string name, int qty)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
        var block = Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single();
        var live = _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)
                   ?? throw new InvalidOperationException($"объекта «{name}» нет");
        return (block, live);
    }

    private int UserOperationOf(int block)
        => Ints("SELECT TOP 1 [ID] FROM [Операции] WHERE [Блок] = ? AND [Создание] = 0 ORDER BY [ID]", block).Single();

    /// <summary>Объекты фазы операции: Расход = true — «Было», false — «Стало».</summary>
    private List<int> Phase(int op, bool expense)
        => Ints("SELECT g.[Объект] FROM [Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID] " +
                "WHERE f.[Операция] = ? AND f.[Расход] = ? ORDER BY g.[Объект]", op, expense);

    private int Creation(int op) => Ints("SELECT IIF([Создание] IS NULL, 0, [Создание]) FROM [Операции] WHERE [ID] = ?", op).Single();

    [Fact]
    public void Сбой_замены_передачи_сохраняет_операцию_и_исходящее_извещение()
    {
        var party = _db.AddSubject("Контрагент", SubjectSide.OtherTab);
        var (_, source) = Add("Гайка", 4);
        var time = Moment();
        var side = new ExchangeSideInput(time, time, null, NoValues, NoValues, NoValues);
        var empty = Array.Empty<MergePartInput>();
        var original = _db.Repo.ExchangeObjects(_db.Me, party, new[] { new MergePartInput(source, true, null, null, null) },
            empty, side, side, operationNumber: 11);
        var block = Ints("SELECT [Блок] FROM [Операции] WHERE [ID] = ?", original).Single();
        var id = _db.Repo.SaveDealDocument(new AL.Services.Exchange.DealDocument
        {
            Sender = "Я сам", Receiver = "Контрагент", Created = time, Moment = time, Block = block,
            Items = new() { new() { Name = "Гайка", Quantity = 4 } }
        }, received: false, block);
        var notice = _db.Repo.GetDealDocument(id);

        Assert.ThrowsAny<Exception>(() => _db.Repo.ExchangeObjects(_db.Me, party,
            new[] { new MergePartInput(int.MaxValue, true, null, null, null) }, empty, side, side,
            operationNumber: 11, replacesOperationId: original));

        Assert.DoesNotContain(block, _db.Repo.GetUndoneOperationBlocks());
        Assert.Equal(block, Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single());
        Assert.Equal(notice, _db.Repo.FindDealByBlock(block));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void Исправление_последней_актуализации(int kind, bool changeDate)
    {
        var negative = kind == 1;
        var reg = Moment();
        var term = reg.AddDays(1);
        var reference = CatalogRef("Гайка");
        if (kind == 2)
        {
            var party = _db.AddSubject("Поставщик", SubjectSide.OtherTab);
            var side = new ExchangeSideInput(reg, AL.Services.AppClock.Now.Date.AddDays(1), "Ожидание", NoValues, NoValues, NoValues);
            _db.Repo.ReceiveObjects(_db.Me, party, new[] { new PlannedExchangeItem("Гайка", Measures.Qty.Code, 4) }, side);
        }
        else
        {
            _db.Repo.AddObjectsWithMerge(_db.Me, null, reg,
                new[] { new ObjectAddData(reference, negative ? reg : term, 4, null, null) }, NoValues, NoValues);
        }

        var plan = _db.LiveObjectIds().Single();
        var time = negative ? reg.AddMinutes(3) : term.AddDays(1);
        if (negative)
        {
            _db.Repo.ConsumeObjects(_db.Me, new[] { MergePartInput.Of(plan, false, Amounts.Single(Measures.Qty, 3)) },
                reg.AddMinutes(1), term, null, NoValues, NoValues);
            var negativePlan = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(o => o.Planned).Id;
            _db.Repo.ActualizeNegativePlan(negativePlan, out _, 2, time, "Актуализация", NoValues, NoValues);
        }
        else
        {
            _db.Repo.ActualizeObjectsEdited(new[] { new MergePartInput(plan, true, null, null, null) },
                time, time, "Актуализация", NoValues, NoValues, _db.Me);
        }
        var block = Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single();
        var operation = UserOperationOf(block);

        UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var fix = new AL.ViewModels.FixOperationsViewModel(_db.Repo, state, host.Dialog, host.Shell);
            fix.FocusBlock(block);
            host.Shell.Answer = content =>
            {
                var fields = negative
                    ? Assert.IsType<AL.ViewModels.ActualizeDeleteViewModel>(content).Fields.AsEnumerable()
                    : Assert.IsType<AL.ViewModels.ActualizeOperationViewModel>(content).Sides[1].BottomFields;
                fields.Single(f => f.Name == "Комментарий").Value = "Исправленная актуализация";
                if (changeDate)
                    fields.Single(f => f.Name == "Момент операции").Value = time.AddMinutes(1).ToString("dd-MM-yyyy HH:mm");
                return negative ? ((AL.ViewModels.ActualizeDeleteViewModel)content).TryCommit()
                    : ((AL.ViewModels.ActualizeOperationViewModel)content).TryCommit();
            };
            Assert.True(fix.RunAction(), string.Join(" | ", host.Dialog.Messages));
        });

        Assert.Equal(changeDate, _db.Repo.GetUndoneOperationBlocks().Contains(block));
        if (!changeDate)
            Assert.Equal("Исправленная актуализация", _db.Repo.GetOperationCorrection(operation).Comment);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Исправление_удаления_планового_расхода(bool changeAmount)
    {
        var date = AL.Services.AppClock.Now.Date.AddDays(10);
        var source = Add("Медь", 4).Live;
        _db.Repo.DeleteObjectParts(new[] { MergePartInput.Of(source, true, Amounts.Empty) },
            Moment(), date, null, NoValues, NoValues);
        var plan = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(o => o.Planned).Id;
        _db.Repo.CancelNegativePlan(plan, 2m, "Удаление");
        var block = Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single();
        var original = UserOperationOf(block);
        UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var fix = new AL.ViewModels.FixOperationsViewModel(_db.Repo, state, host.Dialog, host.Shell);
            fix.FocusBlock(block);
            host.Shell.Answer = content =>
            {
                var editor = Assert.IsType<AL.ViewModels.DeleteOperationViewModel>(content);
                var row = Assert.Single(editor.BeforeRows);
                Assert.Equal(2m, row.CancelMagnitude);
                editor.Fields.Single(f => f.Name == "Комментарий").Value = "Исправленное удаление";
                if (changeAmount)
                    row.FieldOf(Measures.Qty).Value = "-1";
                return editor.TryCommit();
            };
            Assert.True(fix.RunAction(), string.Join(" | ", host.Dialog.Messages));
        });
        Assert.Equal(changeAmount, _db.Repo.GetUndoneOperationBlocks().Contains(block));
        if (!changeAmount)
            Assert.Equal("Исправленное удаление", _db.Repo.GetOperationCorrection(original).Comment);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Исправление_изменения_планового_расхода(bool changeDate)
    {
        var date = AL.Services.AppClock.Now.Date.AddDays(10);
        var source = Add("Медь", 4).Live;
        _db.Repo.ConsumeObjects(_db.Me, new[] { MergePartInput.Of(source, false, Amounts.Single(Measures.Qty, 3)) },
            Moment(), date, null, NoValues, NoValues);
        var plan = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(o => o.Planned).Id;
        _db.Repo.ModifyNegativePlan(plan, "Медь", date.AddDays(1), "Изменение");
        var block = Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single();
        var original = UserOperationOf(block);
        UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var fix = new AL.ViewModels.FixOperationsViewModel(_db.Repo, state, host.Dialog, host.Shell);
            fix.FocusBlock(block);
            host.Shell.Answer = content =>
            {
                var editor = Assert.IsType<AL.ViewModels.ModifyOperationViewModel>(content);
                editor.Fields.Single(f => f.Name == "Комментарий").Value = "Исправленный расход";
                if (changeDate)
                    editor.Fields.Single(f => f.Name == "Момент операции").Value = date.AddDays(2).ToString("dd-MM-yyyy HH:mm");
                return editor.TryCommit();
            };
            Assert.True(fix.RunAction(), string.Join(" | ", host.Dialog.Messages));
        });
        Assert.Equal(changeDate, _db.Repo.GetUndoneOperationBlocks().Contains(block));
        if (!changeDate)
            Assert.Equal("Исправленный расход", _db.Repo.GetOperationCorrection(original).Comment);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void Исправление_последней_выплаты_зарплаты(bool multiple, bool planned, bool changeDate)
    {
        var worker = _db.AddSubject("Работник", SubjectSide.WorkerTab);
        _db.Repo.EnsureSubjectObject(worker, Moment());
        var rub = CatalogRef("Рубль");
        _db.Repo.SetObjectCurrency("Рубль", AL.Services.UserSettings.Current.MainCurrency);
        var added = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, added, new[] { new ObjectAddData(rub, added, null, null, 1000m) },
            NoValues, NoValues);
        var money = _db.Repo.FindCurrentObjectByCatalog(_db.Me, rub, allowNegative: false)!.Value;
        var parts = new List<MergePartInput> { MergePartInput.Of(money, false, Amounts.Of(null, null, 300m)) };
        if (multiple)
        {
            var usd = CatalogRef("Доллар");
            _db.Repo.SetObjectCurrency("Доллар", "USD");
            _db.Repo.AddObjectsWithMerge(_db.Me, null, added, new[] { new ObjectAddData(usd, added, null, null, 100m) },
                NoValues, NoValues);
            var otherMoney = _db.Repo.FindCurrentObjectByCatalog(_db.Me, usd, allowNegative: false)!.Value;
            parts.Add(MergePartInput.Of(otherMoney, false, Amounts.Of(null, null, 25m)));
        }

        var reg = Moment();
        var time = planned ? AL.Services.AppClock.Now.Date.AddDays(7) : reg;
        _db.Repo.PaySalary(_db.Me, worker, parts, reg, time, "Выплата", NoValues, NoValues);
        var block = Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single();
        var operation = UserOperationOf(block);
        var payments = _db.Repo.GetTemplateSample(operation)!.Operations;
        UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var fix = new AL.ViewModels.FixOperationsViewModel(_db.Repo, state, host.Dialog, host.Shell);
            fix.FocusBlock(block);
            host.Shell.Answer = content =>
            {
                var editor = Assert.IsType<AL.ViewModels.SalaryOperationViewModel>(content);
                Assert.Equal(parts.Count, editor.BeforeRows.Count);
                editor.Fields.Single(f => f.Name == "Комментарий").Value = "Исправленная выплата";
                if (changeDate)
                    editor.Fields.Single(f => f.Name == "Момент операции").Value =
                        time.AddMinutes(1).ToString("dd-MM-yyyy HH:mm");
                return editor.TryCommit();
            };
            Assert.True(fix.RunAction(), string.Join(" | ", host.Dialog.Messages));
        });

        Assert.Equal(changeDate, _db.Repo.GetUndoneOperationBlocks().Contains(block));
        var live = _db.Repo.GetObjectsInfo(_db.LiveObjectIds());
        Assert.Equal(planned ? 1000m : 700m, live.Where(i => i.Name == "Рубль" && i.SubjectId == _db.Me && !i.Planned)
            .Sum(i => i.Amounts.Sum));
        if (!changeDate)
            Assert.All(payments, p => Assert.Equal("Исправленная выплата", _db.Repo.GetOperationCorrection(p.Id).Comment));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    public void Исправление_последнего_одалживания(bool byName, bool plannedTransfer, bool changeDate)
    {
        var party = _db.AddSubject("Контрагент", SubjectSide.OtherTab);
        var source = byName ? 0 : Add("Гайка", 4).Live;
        var time = Moment();
        var due = AL.Services.AppClock.Now.Date.AddDays(10);
        var give = new ExchangeSideInput(time, byName || plannedTransfer ? due.AddDays(-2) : time,
            "Передача", NoValues, NoValues, NoValues);
        var returned = give with { OperationTime = due, Comment = "Возврат" };
        var items = new[] { new PlannedExchangeItem("Гайка", Measures.Qty.Code, 4m) };
        if (byName)
            _db.Repo.LendObjectsByNames(_db.Me, party, items, give, items, returned);
        else
            _db.Repo.LendObjects(_db.Me, party, new[] { new MergePartInput(source, true, null, null, null) },
                items, give, returned, transferPlanned: plannedTransfer);

        var block = Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single();
        var returnId = Ints("SELECT [ID] FROM [Операции] WHERE [Блок] = ? AND [Номер операции] = 11 AND [Создание] = 1", block).Single();
        UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var fix = new AL.ViewModels.FixOperationsViewModel(_db.Repo, state, host.Dialog, host.Shell);
            fix.FocusBlock(block);
            bool Commit(IEnumerable<AL.ViewModels.FieldEntry> fields, Func<bool> save)
            {
                var values = fields.ToList();
                values.Single(f => f.Name == "Комментарий").Value = "Исправленный возврат";
                if (changeDate)
                    values.Single(f => f.Name == "Момент операции").Value = due.AddDays(1).ToString("dd-MM-yyyy HH:mm");
                return save();
            }

            host.Shell.Answer = content => byName
                ? Commit(Assert.IsType<AL.ViewModels.ManualExchangeViewModel>(content).ReceiveOpFields,
                    ((AL.ViewModels.ManualExchangeViewModel)content).TryCommit)
                : Commit(Assert.IsType<AL.ViewModels.LendOperationViewModel>(content).CounterpartyFields,
                    ((AL.ViewModels.LendOperationViewModel)content).TryCommit);
            Assert.True(fix.RunAction(), string.Join(" | ", host.Dialog.Messages));
        });

        Assert.Equal(changeDate, _db.Repo.GetUndoneOperationBlocks().Contains(block));
        if (!changeDate)
            Assert.Equal("Исправленный возврат", _db.Repo.GetOperationCorrection(returnId).Comment);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Исправление_плановой_операции_с_выбранным_объектом(bool transfer, bool changeDate)
    {
        var source = Add("Медь", 4).Live;
        var date = AL.Services.AppClock.Now.Date.AddDays(7);
        var reg = Moment();
        var parts = new[] { MergePartInput.Of(source, false, Amounts.Single(Measures.Qty, 2)) };
        if (transfer)
        {
            var party = _db.AddSubject("Контрагент", SubjectSide.OtherTab);
            var side = new ExchangeSideInput(reg, date, "План", NoValues, NoValues, NoValues);
            _db.Repo.ExchangePlanned(_db.Me, party, parts, Array.Empty<MergePartInput>(), side, side, 11);
        }
        else
        {
            _db.Repo.DeleteObjectParts(parts, reg, date, "План", NoValues, NoValues);
        }

        var block = Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single();
        var original = UserOperationOf(block);
        UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var fix = new AL.ViewModels.FixOperationsViewModel(_db.Repo, state, host.Dialog, host.Shell);
            fix.FocusBlock(block);
            bool Commit(IEnumerable<AL.ViewModels.FieldEntry> fields, IEnumerable<AL.ViewModels.MergePartRowViewModel> rows, Func<bool> save)
            {
                var row = Assert.Single(rows);
                Assert.Equal(source, row.ObjectId);
                Assert.Equal(2m, row.Taken.Value(Measures.Qty));
                Assert.Equal(transfer ? "2" : "-2", row.QtyField.Value);
                Assert.Null(row.ValidateCurrent());
                fields.Single(f => f.Name == "Комментарий").Value = "Исправленный план";
                if (changeDate)
                    fields.Single(f => f.Name == "Момент операции").Value = date.AddDays(1).ToString("dd-MM-yyyy HH:mm");
                return save();
            }

            host.Shell.Answer = content => transfer
                ? Commit(Assert.IsType<AL.ViewModels.ExchangeOperationViewModel>(content).Fields,
                    ((AL.ViewModels.ExchangeOperationViewModel)content).BeforeRows,
                    ((AL.ViewModels.ExchangeOperationViewModel)content).TryCommit)
                : Commit(Assert.IsType<AL.ViewModels.DeleteOperationViewModel>(content).Fields,
                    ((AL.ViewModels.DeleteOperationViewModel)content).BeforeRows,
                    ((AL.ViewModels.DeleteOperationViewModel)content).TryCommit);
            Assert.True(fix.RunAction(), string.Join(" | ", host.Dialog.Messages));
        });
        Assert.Equal(changeDate, _db.Repo.GetUndoneOperationBlocks().Contains(block));
        if (!changeDate)
            Assert.Equal("Исправленный план", _db.Repo.GetOperationCorrection(original).Comment);
        var live = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.SubjectId == _db.Me && i.Name == "Медь").ToArray();
        Assert.Equal(4, live.Where(i => !i.Planned).Sum(i => i.Amounts.Qty));
        var plan = Assert.Single(live, i => i.Planned);
        Assert.Equal(-2, plan.Amounts.Qty);
        Assert.Equal(changeDate ? date.AddDays(1) : date, plan.ArrivalDate);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Исправление_плановой_сделки_по_названиям(bool exchange, bool changeDate)
    {
        var party = _db.AddSubject("Контрагент", SubjectSide.OtherTab);
        var date = AL.Services.AppClock.Now.Date.AddDays(10);
        var give = new ExchangeSideInput(Moment(), date, "Передача", NoValues, NoValues, NoValues);
        var take = give with { OperationTime = date.AddDays(1), Comment = "Получение" };
        var given = new[] { new PlannedExchangeItem("Медь", Measures.Qty.Code, 4m) };
        var received = exchange ? new[] { new PlannedExchangeItem("Олово", Measures.Qty.Code, 2m) }
            : Array.Empty<PlannedExchangeItem>();
        _db.Repo.ExchangePlannedByNames(_db.Me, party, given, received, give, take, exchange ? 12 : 11);
        var block = Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single();
        var original = UserOperationOf(block);
        UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var fix = new AL.ViewModels.FixOperationsViewModel(_db.Repo, state, host.Dialog, host.Shell);
            fix.FocusBlock(block);
            host.Shell.Answer = content =>
            {
                var editor = Assert.IsType<AL.ViewModels.ManualExchangeViewModel>(content);
                editor.GiveOpFields.Single(f => f.Name == "Комментарий").Value = "Исправленная передача";
                if (changeDate)
                {
                    var fields = exchange ? editor.ReceiveOpFields : editor.GiveOpFields;
                    fields.Single(f => f.Name == "Момент операции").Value = date.AddDays(3).ToString("dd-MM-yyyy HH:mm");
                }

                return editor.TryCommit();
            };
            Assert.True(fix.RunAction(), string.Join(" | ", host.Dialog.Messages));
        });
        Assert.Equal(changeDate, _db.Repo.GetUndoneOperationBlocks().Contains(block));
        if (!changeDate)
            Assert.Equal("Исправленная передача", _db.Repo.GetOperationCorrection(original).Comment);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void Исправление_работы_сохраняет_выплату_и_резерв(bool planned, bool payOnly, bool changeDate)
    {
        using var reserve = TestBase.Reserve(true);
        var worker = _db.AddSubject("Работник", SubjectSide.WorkerTab);
        _db.Repo.EnsureSubjectObject(worker, Moment());
        var workerObject = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name == "Работник").Id;
        var machine = Add("Станок", 1).Live;
        var target = Add("Деталь", 1).Live;
        var rub = CatalogRef("Рубль");
        _db.Repo.SetObjectCurrency("Рубль", AL.Services.UserSettings.Current.MainCurrency);
        var add = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, add, new[] { new ObjectAddData(rub, add, null, null, 1000m) },
            NoValues, NoValues);
        var money = _db.Repo.FindCurrentObjectByCatalog(_db.Me, rub, allowNegative: false)!.Value;
        var reg = Moment();
        var time = planned ? AL.Services.AppClock.Now.Date.AddDays(7) : reg;
        var until = AL.Services.AppClock.Now.Date.AddDays(30);
        var side = new ExchangeSideInput(reg, time, "Исходная работа", NoValues, NoValues, NoValues);
        var hours = payOnly ? 0d : 2d;
        _db.Repo.PerformWork(new WorkDoneInput(_db.Me,
            new[] { new WorkToolInput(machine, hours, until), new WorkToolInput(workerObject, hours) },
            new[] { target }, new[] { new WorkPayment(worker, money, 300m) }, side, reg), new[] { hours * 2 });
        var block = Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single();
        var act = Ints("SELECT [ID] FROM [Операции] WHERE [Блок] = ? AND [Номер операции] = ? AND [Создание] = 0",
            block, payOnly ? 11 : 34).Single();

        UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var fix = new AL.ViewModels.FixOperationsViewModel(_db.Repo, state, host.Dialog, host.Shell);
            fix.FocusBlock(block);
            host.Shell.Answer = content =>
            {
                var editor = Assert.IsType<AL.ViewModels.DoWorkOperationViewModel>(content);
                editor.Fields.Single(f => f.Name == "Комментарий").Value = "Исправленная работа";
                if (changeDate)
                    editor.Fields.Single(f => f.Name == "Момент операции").Value =
                        time.AddMinutes(1).ToString("dd-MM-yyyy HH:mm");
                return editor.TryCommit();
            };
            Assert.True(fix.RunAction(), string.Join(" | ", host.Dialog.Messages));
        });

        Assert.Equal(changeDate, _db.Repo.GetUndoneOperationBlocks().Contains(block));
        var live = _db.Repo.GetObjectsInfo(_db.LiveObjectIds());
        Assert.Equal(planned ? 1000m : 700m, live.Where(i => i.Name == "Рубль" && i.SubjectId == _db.Me && !i.Planned)
            .Sum(i => i.Amounts.Sum));
        Assert.Contains(live, i => i.Name == "Станок" && i.Amounts.AnyNegative && i.ArrivalDate == until);
        if (!changeDate)
            Assert.Equal("Исправленная работа", _db.Repo.GetOperationCorrection(act).Comment);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    public void Исправление_последнего_обмена_или_заёма(bool borrow, bool changeDate, bool outgoingNotice)
    {
        var party = _db.AddSubject("Контрагент", SubjectSide.OtherTab);
        var source = borrow ? 0 : Add("Медь", 4).Live;
        var time = Moment();
        var give = new ExchangeSideInput(time, time, "Передача", NoValues, NoValues, NoValues);
        var receive = give with { Comment = "Получение" };
        var items = new[] { new PlannedExchangeItem("Олово", Measures.Qty.Code, 2m) };
        var expectedDate = borrow ? AL.Services.AppClock.Now.Date.AddDays(10) : time;
        if (borrow)
        {
            _db.Repo.BorrowObjects(_db.Me, party, items, receive, items, give with { OperationTime = expectedDate });
        }
        else
        {
            _db.Repo.ExchangeWithoutSync(_db.Me, party, new[] { new MergePartInput(source, true, null, null, null) },
                give, items, receive);
        }

        var block = Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single();
        var original = UserOperationOf(block);
        int? noticeId = outgoingNotice ? _db.Repo.SaveDealDocument(new AL.Services.Exchange.DealDocument
        {
            Sender = "Я сам", Receiver = "Контрагент", Created = time, Moment = time, Block = block,
            Items = new() { new() { Name = "Медь", Quantity = 4 } }
        }, received: false, block) : null;
        var notice = noticeId is int id ? _db.Repo.GetDealDocument(id) : null;
        UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me, SyncWithCounterparties = outgoingNotice };
            var fix = new AL.ViewModels.FixOperationsViewModel(_db.Repo, state, host.Dialog, host.Shell);
            fix.FocusBlock(block);
            host.Shell.Answer = content =>
            {
                if (!borrow && content is AL.ViewModels.ExchangeOperationViewModel outgoing)
                {
                    outgoing.Fields.Single(f => f.Name == "Комментарий").Value = "Исправленная передача";
                    return outgoing.TryCommit();
                }

                var editor = Assert.IsType<AL.ViewModels.ManualExchangeViewModel>(content);
                var fields = borrow ? editor.ReceiveOpFields : editor.GiveOpFields;
                fields.Single(f => f.Name == "Комментарий").Value = "Исправленная вторая сторона";
                if (changeDate)
                {
                    fields.Single(f => f.Name == "Момент операции").Value =
                        expectedDate.AddMinutes(1).ToString("dd-MM-yyyy HH:mm");
                }

                return editor.TryCommit();
            };
            Assert.True(fix.RunAction(), string.Join(" | ", host.Dialog.Messages));
        });

        Assert.Equal(changeDate, _db.Repo.GetUndoneOperationBlocks().Contains(block));
        var latest = Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single();
        Assert.Equal(changeDate ? (borrow ? OperationAction.Borrow : 12) : 16,
            Ints("SELECT [Действие] FROM [Операционные блоки] WHERE [ID] = ?", latest).Single());
        if (notice is not null)
        {
            Assert.Equal(notice, _db.Repo.FindDealByBlock(block));
            Assert.Equal(notice, _db.Repo.FindDealByBlock(changeDate ? latest : block));
            Assert.Single(_db.Repo.GetDealDocuments());
        }
        if (!changeDate)
        {
            var originalSides = _db.Repo.GetTemplateSample(original,
                includeServiceOperation: borrow ? AL.Services.OperationVerbs.Transfer : null)!.Operations;
            Assert.Equal("Исправленная вторая сторона", _db.Repo.GetOperationCorrection(originalSides[1].Id).Comment);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Исправление_последнего_получения(bool changeDate, bool withDocument)
    {
        var time = Moment();
        var sender = _db.AddSubject("Контрагент", SubjectSide.OtherTab);
        var side = new ExchangeSideInput(time, time, "Получение", NoValues, NoValues, NoValues);
        var operation = _db.Repo.ReceiveObjects(_db.Me, sender,
            new[] { new PlannedExchangeItem("Гайка", Measures.Qty.Code, 4m) }, side);
        var block = Ints("SELECT [Блок] FROM [Операции] WHERE [ID] = ?", operation).Single();
        var original = Assert.Single(Phase(operation, false));
        int? documentId = withDocument ? _db.Repo.SaveDealDocument(new AL.Services.Exchange.DealDocument
        {
            Number = 123, Sender = "Контрагент", Receiver = "Я сам", Created = time, Moment = time,
            Items = new() { new() { Name = "Гайка", Quantity = 4 } }
        }, received: true, block) : null;

        UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me, SyncWithCounterparties = withDocument };
            var fix = new AL.ViewModels.FixOperationsViewModel(_db.Repo, state, host.Dialog, host.Shell);
            fix.FocusBlock(block);
            host.Shell.Answer = content =>
            {
                var editor = Assert.IsType<AL.ViewModels.ManualExchangeViewModel>(content);
                editor.GiveOpFields.Single(f => f.Name == "Комментарий").Value = "Исправленный комментарий";
                if (changeDate)
                    editor.GiveOpFields.Single(f => f.Name == "Момент операции").Value =
                        time.AddMinutes(1).ToString("dd-MM-yyyy HH:mm");
                return editor.TryCommit();
            };
            Assert.True(fix.RunAction(), string.Join(" | ", host.Dialog.Messages));
        });

        Assert.Equal(changeDate, _db.Repo.GetUndoneOperationBlocks().Contains(block));
        Assert.Equal(!changeDate, _db.LiveObjectIds().Contains(original));
        if (changeDate)
        {
            var replacement = UserOperationOf(Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single());
            Assert.Equal(time.AddMinutes(1), _db.Repo.GetOperationMoments(replacement).Moment);
        }
        else
        {
            Assert.Equal("Исправленный комментарий", _db.Repo.GetOperationCorrection(operation).Comment);
        }

        if (documentId is int id)
        {
            var document = _db.Repo.GetDealDocument(id)!;
            Assert.Equal(changeDate ? Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single() : block, document.Block);
            Assert.Equal(123, document.SenderNumber);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Исправление_последней_передачи_или_работы(bool work, bool changeDate)
    {
        var (_, source) = Add(work ? "Орудие" : "Гайка", 6);
        var target = work ? Add("Предмет", 1).Live : 0;
        var recipient = work ? 0 : _db.AddSubject("Контрагент", SubjectSide.OtherTab);
        var time = Moment();
        var side = new ExchangeSideInput(time, time, "Исходный комментарий", NoValues, NoValues, NoValues);
        if (work)
        {
            _db.Repo.PerformWork(new WorkDoneInput(_db.Me, new[] { new WorkToolInput(source, 3d) },
                new[] { target }, Array.Empty<WorkPayment>(), side, time), new[] { 3d });
        }
        else
        {
            _db.Repo.ExchangeObjects(_db.Me, recipient, new[] { new MergePartInput(source, true, null, null, null) },
                Array.Empty<MergePartInput>(), side, side, operationNumber: 11);
        }

        var block = Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single();
        var operation = UserOperationOf(block);
        UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var fix = new AL.ViewModels.FixOperationsViewModel(_db.Repo, state, host.Dialog, host.Shell);
            fix.FocusBlock(block);
            bool Commit(IEnumerable<AL.ViewModels.FieldEntry> fields, Func<bool> save)
            {
                var values = fields.ToList();
                values.Single(f => f.Name == "Комментарий").Value = "Исправленный комментарий";
                if (changeDate)
                    values.Single(f => f.Name == "Момент операции").Value = time.AddMinutes(1).ToString("dd-MM-yyyy HH:mm");
                return save();
            }

            host.Shell.Answer = content => (work, content) switch
            {
                (true, AL.ViewModels.DoWorkOperationViewModel editor) => Commit(editor.Fields, editor.TryCommit),
                (false, AL.ViewModels.ExchangeOperationViewModel editor) => Commit(editor.Fields, editor.TryCommit),
                _ => throw new InvalidOperationException($"Открыто окно {content.GetType().Name}")
            };
            Assert.True(fix.RunAction(), string.Join(" | ", host.Dialog.Messages));
        });

        Assert.Equal(changeDate, _db.Repo.GetUndoneOperationBlocks().Contains(block));
        if (changeDate)
        {
            var replacement = UserOperationOf(Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single());
            Assert.Equal(time.AddMinutes(1), _db.Repo.GetOperationMoments(replacement).Moment);
        }
        else
        {
            Assert.Equal("Исправленный комментарий", _db.Repo.GetOperationCorrection(operation).Comment);
        }
    }

    [Theory]
    [InlineData(5, false)]
    [InlineData(5, true)]
    [InlineData(7, false)]
    [InlineData(7, true)]
    [InlineData(8, false)]
    [InlineData(8, true)]
    public void Исправление_последней_операции_над_составом(int action, bool changeDate)
    {
        var firstRef = CatalogRef("Медь");
        var secondRef = CatalogRef("Олово");
        var start = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, start, new[]
        {
            new ObjectAddData(firstRef, start, action == 8 ? 0 : 1, 3, null),
            new ObjectAddData(secondRef, start, action == 8 ? 0 : 1, 1, null)
        }, NoValues, NoValues);
        var join = Moment();
        _db.Repo.MergeObjectParts(_db.LiveObjectIds().Select(id => new MergePartInput(id, true, null, null, null)).ToArray(),
            join, join, "Заготовка", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: action == 8, newQty: action == 8 ? null : 1, newMass: 4);
        var source = _db.LiveObjectIds().Single();
        var time = Moment();
        switch (action)
        {
            case 5:
                var tree = _db.Repo.GetComposition(source, 0, false)!;
                var index = tree.Children.ToList().FindIndex(child => child.Name == "Олово");
                Assert.True(index >= 0);
                _db.Repo.DisassembleObject(source, new[] { new DisassemblePartInput(new[] { index }, "Извлечённое олово", 0m) },
                    "Остов", 0m, time, time, null, NoValues, NoValues, NoValues);
                break;
            case 7:
                _db.Repo.RemeltObject(source, "Лом", null, time, time, null, NoValues, NoValues, NoValues, resultMass: 4);
                break;
            case 8:
                _db.Repo.DecomposeObject(source, new[]
                {
                    new DecomposePartInput(firstRef, "Медь", 3, null, true),
                    new DecomposePartInput(secondRef, "Олово", 1, null, false)
                }, new MergePartInput(source, true, null, null, null), null, time, time, null, NoValues, NoValues, NoValues);
                break;
        }

        var block = Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single();
        var operation = UserOperationOf(block);
        UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var fix = new AL.ViewModels.FixOperationsViewModel(_db.Repo, state, host.Dialog, host.Shell);
            fix.FocusBlock(block);
            bool Commit(IEnumerable<AL.ViewModels.FieldEntry> fields, Func<bool> save)
            {
                var values = fields.ToList();
                values.Single(f => f.Name == "Комментарий").Value = "Исправленный комментарий";
                if (changeDate)
                    values.Single(f => f.Name == "Момент операции").Value = time.AddMinutes(1).ToString("dd-MM-yyyy HH:mm");
                return save();
            }

            host.Shell.Answer = content => (action, content) switch
            {
                (5, AL.ViewModels.DisassembleOperationViewModel editor) => Commit(editor.Fields, editor.TryCommit),
                (7, AL.ViewModels.RemeltOperationViewModel editor) => Commit(editor.Fields, editor.TryCommit),
                (8, AL.ViewModels.DecomposeOperationViewModel editor) => Commit(editor.Fields, editor.TryCommit),
                _ => throw new InvalidOperationException($"Открыто окно {content.GetType().Name}")
            };

            Assert.True(fix.RunAction(), string.Join(" | ", host.Dialog.Messages));
        });

        Assert.Equal(changeDate, _db.Repo.GetUndoneOperationBlocks().Contains(block));
        if (changeDate)
        {
            var replacement = UserOperationOf(Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single());
            Assert.Equal(time.AddMinutes(1), _db.Repo.GetOperationMoments(replacement).Moment);
        }
        else
        {
            Assert.Equal("Исправленный комментарий", _db.Repo.GetOperationCorrection(operation).Comment);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Исправление_последней_сборки_или_сплавления(bool mix, bool changeDate)
    {
        var time = Moment();
        int Material(string name, int count)
        {
            var reference = CatalogRef(name);
            _db.Repo.AddObjectsWithMerge(_db.Me, null, time,
                new[] { new ObjectAddData(reference, time, mix ? 0 : count, mix ? count : null, null) },
                NoValues, NoValues);
            return _db.Repo.FindCurrentObjectByCatalog(_db.Me, reference, allowNegative: false)!.Value;
        }

        var first = Material("Медь", 4);
        var second = Material("Олово", 2);
        var parts = new[] { new MergePartInput(first, true, null, null, null), new MergePartInput(second, true, null, null, null) };
        var moment = Moment().AddMinutes(2);
        var block = _db.Repo.MergeObjectParts(parts, moment, moment, "Результат", new Dictionary<string, object?>(),
            null, NoValues, NoValues, NoValues, mix: mix, newQty: mix ? null : 1, newMass: mix ? 6 : null);
        var operation = UserOperationOf(block);

        UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var fix = new AL.ViewModels.FixOperationsViewModel(_db.Repo, state, host.Dialog, host.Shell);
            fix.FocusBlock(block);
            host.Shell.Answer = content =>
            {
                var editor = Assert.IsType<AL.ViewModels.MergeOperationViewModel>(content);
                Assert.Equal(2, editor.BeforeRows.Count);
                Assert.Equal("Результат", editor.Fields.Single(f => f.Name == AL.ViewModels.MergeOperationViewModel.FName).Value);
                editor.OperationFields.Single(f => f.Name == "Комментарий").Value = "Исправленный комментарий";
                if (changeDate)
                {
                    editor.OperationFields.Single(f => f.Name == "Момент операции").Value =
                        moment.AddMinutes(1).ToString("dd-MM-yyyy HH:mm");
                }

                return editor.TryCommit();
            };

            Assert.True(fix.RunAction(), string.Join(" | ", host.Dialog.Messages));
        });

        Assert.Equal(changeDate, _db.Repo.GetUndoneOperationBlocks().Contains(block));
        if (changeDate)
        {
            var replacement = UserOperationOf(Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single());
            Assert.Equal(moment.AddMinutes(1), _db.Repo.GetOperationMoments(replacement).Moment);
        }
        else
        {
            Assert.Equal("Исправленный комментарий", _db.Repo.GetOperationCorrection(operation).Comment);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Исправление_последнего_разрезания_или_деления(bool byCount, bool changeDate)
    {
        var start = Moment();
        var name = "Заготовка";
        var reference = CatalogRef(name);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, start,
            new[] { new ObjectAddData(reference, start, byCount ? 5 : 0, byCount ? null : 10, null) },
            NoValues, NoValues);
        var source = _db.Repo.FindCurrentObjectByCatalog(_db.Me, reference, allowNegative: false)!.Value;
        var parts = byCount
            ? new[] { new SplitPartInput("Деталь", 2, null, null), new SplitPartInput(name, 3, null, null) }
            : new[] { new SplitPartInput("Деталь", 0, 4, null), new SplitPartInput(name, 0, 6, null) };
        var moment = Moment().AddMinutes(2);
        _db.Repo.SplitObjectElementary(source, parts, moment, moment, null, NoValues, NoValues, NoValues, byCount: byCount);
        var block = Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single();
        var operation = UserOperationOf(block);

        UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var fix = new AL.ViewModels.FixOperationsViewModel(_db.Repo, state, host.Dialog, host.Shell);
            fix.FocusBlock(block);
            host.Shell.Answer = content =>
            {
                var editor = Assert.IsType<AL.ViewModels.SplitOperationViewModel>(content);
                Assert.Equal(2, editor.Parts.Count);
                var detail = Assert.Single(editor.Parts.Where(p => p.NameField.Value == "Деталь"));
                Assert.Equal(byCount ? "2" : "4", detail.FieldOf(byCount ? Measures.Qty : Measures.Mass).Value);
                editor.Fields.Single(f => f.Name == "Комментарий").Value = "Исправленный комментарий";
                if (changeDate)
                {
                    editor.Fields.Single(f => f.Name == "Момент операции").Value =
                        moment.AddMinutes(1).ToString("dd-MM-yyyy HH:mm");
                }

                return editor.TryCommit();
            };

            Assert.True(fix.RunAction(), string.Join(" | ", host.Dialog.Messages));
        });

        Assert.Equal(changeDate, _db.Repo.GetUndoneOperationBlocks().Contains(block));
        if (changeDate)
        {
            var replacement = UserOperationOf(Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single());
            Assert.Equal(moment.AddMinutes(1), _db.Repo.GetOperationMoments(replacement).Moment);
        }
        else
        {
            Assert.Equal("Исправленный комментарий", _db.Repo.GetOperationCorrection(operation).Comment);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Исправление_последнего_изменения_или_перемещения(bool move, bool changeDate)
    {
        var (_, source) = Add("Гайка", 4);
        var moment = Moment().AddMinutes(2);
        var input = new[] { new ModifyObjectInput(source, move ? 4 : 6, null, null, "Гайка") };
        if (move)
        {
            _db.Repo.AddStoragePlace("Склад", null);
        }

        var block = move
            ? _db.Repo.MoveObjects(input, "Склад", moment, moment, null, NoValues, NoValues, NoValues)
            : _db.Repo.ModifyObjects(input, moment, moment, null, NoValues, NoValues, NoValues);
        var operation = UserOperationOf(block);
        var expectedMoment = changeDate ? moment.AddMinutes(1) : moment;

        UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var fix = new AL.ViewModels.FixOperationsViewModel(_db.Repo, state, host.Dialog, host.Shell);
            fix.FocusBlock(block);
            host.Shell.Answer = content =>
            {
                var editor = Assert.IsType<AL.ViewModels.ModifyOperationViewModel>(content);
                Assert.Single(editor.BeforeRows);
                Assert.Equal(move ? "4" : "6", Assert.Single(editor.AfterRows).QtyField.Value);
                editor.Fields.Single(f => f.Name == "Комментарий").Value = "Исправленный комментарий";
                if (changeDate)
                {
                    editor.Fields.Single(f => f.Name == "Момент операции").Value =
                        expectedMoment.ToString("dd-MM-yyyy HH:mm");
                }

                return editor.TryCommit();
            };

            Assert.True(fix.RunAction(), string.Join(" | ", host.Dialog.Messages));
        });

        Assert.Equal(changeDate, _db.Repo.GetUndoneOperationBlocks().Contains(block));
        if (changeDate)
        {
            var replacement = UserOperationOf(Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single());
            Assert.Equal(expectedMoment, _db.Repo.GetOperationMoments(replacement).Moment);
        }
        else
        {
            Assert.Equal("Исправленный комментарий", _db.Repo.GetOperationCorrection(operation).Comment);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Исправление_планового_выбытия_по_названию(bool changeDate)
    {
        var date = AL.Services.AppClock.Now.Date.AddDays(5);
        _db.Repo.RegisterPlannedDeparture(_db.Me, "Гайка", Measures.Qty.Code, 4, date, "План");
        var block = Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single();
        var operation = UserOperationOf(block);
        var original = Assert.Single(Phase(operation, expense: false));

        UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var fix = new AL.ViewModels.FixOperationsViewModel(_db.Repo, state, host.Dialog, host.Shell);
            fix.FocusBlock(block);
            host.Shell.Answer = content =>
            {
                var editor = Assert.IsType<AL.ViewModels.ManualDepartureViewModel>(content);
                editor.Fields.Single(f => f.Name == "Комментарий").Value = "Исправленный план";
                var moment = editor.Fields.Single(f => f.Name == "Момент операции");
                Assert.Equal(date, moment.DateValue);
                if (changeDate)
                {
                    moment.Value = date.AddDays(1).ToString("dd-MM-yyyy HH:mm");
                }

                return editor.TryCommit();
            };

            Assert.True(fix.RunAction(), string.Join(" | ", host.Dialog.Messages));
        });

        Assert.Equal(changeDate, _db.Repo.GetUndoneOperationBlocks().Contains(block));
        Assert.Equal(!changeDate, _db.LiveObjectIds().Contains(original));
        var latest = Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single();
        if (changeDate)
        {
            var replacement = UserOperationOf(latest);
            Assert.Equal(date.AddDays(1), _db.Repo.GetOperationMoments(replacement).Moment);
        }
        else
        {
            Assert.Equal("Исправленный план", _db.Repo.GetOperationCorrection(operation).Comment);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Исправление_последнего_выбытия_выбирает_способ_записи(bool consume, bool changeAmount)
    {
        var (_, original) = Add("Гайка", 10);
        var initialTime = Moment();
        var parts = new[] { MergePartInput.Of(original, false, Amounts.Of(4, null, null)) };
        var operation = consume
            ? _db.Repo.ConsumeObjects(_db.Me, parts, initialTime, initialTime, null, NoValues, NoValues)
            : _db.Repo.DeleteObjectParts(parts, initialTime, initialTime, null, NoValues, NoValues);
        var block = Ints("SELECT [Блок] FROM [Операции] WHERE [ID] = ?", operation).Single();

        UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var fix = new AL.ViewModels.FixOperationsViewModel(_db.Repo, state, host.Dialog, host.Shell);
            fix.FocusBlock(block);
            host.Shell.Answer = content =>
            {
                var editor = Assert.IsAssignableFrom<AL.ViewModels.DeleteOperationViewModel>(content);
                Assert.Equal(consume, editor is AL.ViewModels.ConsumeOperationViewModel);
                var row = Assert.Single(editor.BeforeRows);
                Assert.Equal(4, row.Taken.Qty);
                editor.Fields.Single(f => f.Name == "Комментарий").Value = "Исправленный комментарий";
                if (changeAmount)
                {
                    row.FieldOf(Measures.Qty).Value = "6";
                }

                return editor.TryCommit();
            };

            Assert.True(fix.RunAction(), string.Join(" | ", host.Dialog.Messages));
        });

        Assert.Equal(changeAmount, _db.Repo.GetUndoneOperationBlocks().Contains(block));
        var live = _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("Гайка"), allowNegative: true);
        Assert.NotNull(live);
        Assert.Equal(changeAmount ? 4 : 6, Ints("SELECT [Количество] FROM [Объекты] WHERE [ID] = ?", live.Value).Single());
        if (!changeAmount)
        {
            Assert.Equal("Исправленный комментарий", _db.Repo.GetOperationCorrection(operation).Comment);
        }
    }

    [Fact]
    public void Замена_последнего_добавления_сохраняет_отмену_и_новую_операцию_вместе()
    {
        var (block, original) = Add("Гайка", 4);
        var operation = UserOperationOf(block);
        Assert.True(_db.Repo.IsLatestAddition(operation));
        var moment = Moment();

        Assert.ThrowsAny<Exception>(() => _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(new NewCatalogRef(0), moment, 9, null, null) },
            NoValues, NoValues, replacesOperationId: operation));

        Assert.DoesNotContain(block, _db.Repo.GetUndoneOperationBlocks());
        Assert.Contains(original, _db.LiveObjectIds());
        Assert.True(_db.Repo.IsLatestAddition(operation));

        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef("Гайка"), moment, 9, null, null) },
            NoValues, NoValues, replacesOperationId: operation);

        Assert.Contains(block, _db.Repo.GetUndoneOperationBlocks());
        Assert.DoesNotContain(original, _db.LiveObjectIds());
        var replacement = _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("Гайка"), allowNegative: true);
        Assert.NotNull(replacement);
        Assert.Equal(9, Ints("SELECT [Количество] FROM [Объекты] WHERE [ID] = ?", replacement.Value).Single());
        Assert.Equal(new[] { 1 }, Ints("SELECT [Действие] FROM [Операционные блоки] WHERE [ID] > ? ORDER BY [ID]", block));
        var replacementBlock = Ints("SELECT [ID] FROM [Операционные блоки] WHERE [ID] > ?", block).Single();
        Assert.Equal(new[] { 17, 1 }, Ints("SELECT [Номер операции] FROM [Операции] WHERE [Блок] = ? ORDER BY [ID]", replacementBlock));
        Assert.Equal(replacementBlock, Ints("SELECT [Блок отмены] FROM [Операционные блоки] WHERE [ID] = ?", block).Single());
        var replacementOperation = UserOperationOf(replacementBlock);
        Assert.True(_db.Repo.IsLatestAddition(replacementOperation));
        Assert.Empty(_db.Repo.GetTemplateSample(replacementOperation)!.Sources);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, Moment(),
            new[] { new ObjectAddData(CatalogRef("Гайка"), moment, 12, null, null) },
            NoValues, NoValues, replacesOperationId: replacementOperation);
        var final = _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("Гайка"), allowNegative: true);
        Assert.NotNull(final);
        Assert.Equal(12, Ints("SELECT [Количество] FROM [Объекты] WHERE [ID] = ?", final.Value).Single());
        Assert.DoesNotContain(original, _db.LiveObjectIds());

    }

    [Fact]
    public void Отмена_добавления_с_авто_соединением_пишется_двумя_операциями()
    {
        var (_, earlier) = Add("Болт", 3);            // прежний объект
        var (block, merged) = Add("Болт", 2);          // добавленный + авто-соединение в новую кучу
        var added = Phase(UserOperationOf(block), expense: false).Single();
        Assert.NotEqual(earlier, merged);

        var undoOp = _db.Repo.UndoOperation(UserOperationOf(block), null, NoValues, Moment());

        var undoBlock = Ints("SELECT [Блок] FROM [Операции] WHERE [ID] = ?", undoOp).Single();
        var undoOps = Ints("SELECT [ID] FROM [Операции] WHERE [Блок] = ? AND [Номер операции] = 17 ORDER BY [ID]", undoBlock);
        Assert.Equal(2, undoOps.Count);

        // а) отмена авто-соединения — служебная: Было — куча, Стало — добавленный и прежний.
        Assert.Equal(1, Creation(undoOps[0]));
        Assert.Equal(new[] { merged }, Phase(undoOps[0], expense: true));
        Assert.Equal(new[] { earlier, added }.OrderBy(x => x), Phase(undoOps[0], expense: false));

        // б) отмена добавления — пользовательская, её и возвращает запись: Было — добавленный, Стало — пусто.
        Assert.Equal(undoOp, undoOps[1]);
        Assert.Equal(0, Creation(undoOps[1]));
        Assert.Equal(new[] { added }, Phase(undoOps[1], expense: true));
        Assert.Empty(Phase(undoOps[1], expense: false));

        // Состояние — как прежде: жив только прежний объект.
        var live = _db.LiveObjectIds();
        Assert.Contains(earlier, live);
        Assert.DoesNotContain(added, live);
        Assert.DoesNotContain(merged, live);
    }

    [Fact]
    public void Отмена_простого_добавления_пишется_одной_операцией()
    {
        var (block, added) = Add("Гайка", 4);

        var undoOp = _db.Repo.UndoOperation(UserOperationOf(block), null, NoValues, Moment());

        var undoBlock = Ints("SELECT [Блок] FROM [Операции] WHERE [ID] = ?", undoOp).Single();
        var undoOps = Ints("SELECT [ID] FROM [Операции] WHERE [Блок] = ? AND [Номер операции] = 17", undoBlock);
        Assert.Equal(new[] { undoOp }, undoOps);
        Assert.Equal(new[] { added }, Phase(undoOp, expense: true));
        Assert.DoesNotContain(added, _db.LiveObjectIds());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Отменённый_блок_нельзя_отменить_или_исправить_снова(bool legacy)
    {
        var (block, _) = Add("Гайка", 4);
        var operation = UserOperationOf(block);
        _db.Repo.UndoOperation(operation, null, NoValues, Moment());

        if (legacy)
        {
            using var conn = Open();
            using var cmd = new OleDbCommand(
                "UPDATE [Операционные блоки] SET [Блок отмены] = NULL WHERE [ID] = ?", conn);
            cmd.Parameters.AddWithValue("?", block);
            cmd.ExecuteNonQuery();
        }

        Assert.Contains(block, _db.Repo.GetUndoneOperationBlocks());
        Assert.False(_db.Repo.CanUndoOperation(operation, out var reason));
        Assert.Equal("Операция уже отменена.", reason);
        Assert.False(_db.Repo.CanCascadeUndo(operation, out _, out _));
        Assert.Contains(reason!, Record.Exception(() =>
            _db.Repo.UndoOperation(operation, null, NoValues, Moment()))?.Message);
        Assert.Contains(reason!, Record.Exception(() =>
            _db.Repo.CorrectOperation(operation, "Исправление", NoValues,
                Array.Empty<PhaseCorrection>(), null, NoValues))?.Message);
    }

    /// <summary>
    /// ТЕСТ 298 (вопрос пользователя, 15.10.2026: «стоит ли авто-соединение после «Отменить операцию»?»): да – восстановленный отменой объект
    /// соединяется с одноимённым наличным тем же правилом, что при добавлении (шаг «авто-соединение» UndoOperation, служебная операция 20
    /// в блоке отмены). «Болт» 5 удалили, добавили «Болт» 3, удаление отменили – одна куча «Болт» 8.
    /// </summary>
    [Fact]
    public void Тест298_после_отмены_восстановленный_соединяется_с_тёзкой()
    {
        var (_, first) = Add("Болт", 5);
        var moment = Moment();
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(first, true, null, null, null) }, moment, moment, null, NoValues, NoValues);
        var deleteBlock = Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single();
        Add("Болт", 3);

        _db.Repo.UndoOperation(UserOperationOf(deleteBlock), null, NoValues, Moment());
        var undoBlock = Ints("SELECT MAX([ID]) FROM [Операционные блоки]").Single();

        var live = Ints("SELECT [ID] FROM [Объекты] WHERE [Субъект] = ? AND [Объект] = ? AND [Дата выбытия] IS NULL", _db.Me, CatalogRef("Болт"));
        var heap = Assert.Single(live);                                                    // одна куча, а не две
        Assert.Equal(8, Ints("SELECT [Количество] FROM [Объекты] WHERE [ID] = ?", heap).Single());
        Assert.Single(Ints("SELECT [ID] FROM [Операции] WHERE [Блок] = ? AND [Номер операции] = 20", undoBlock));
    }
}
