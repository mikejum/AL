using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 488. «21. ВЫПЛАТИТЬ ЗАРПЛАТУ» (решение пользователя, 26.10.2026): выделено из «Выполнить работу», «Потребить» – 22-е. Номера
/// операций прежние (передача 11, акт «Начислить труд» 34 – Труд выплаченных денег работнику), действие блока новое – 25; значение
/// «Выплатить зарплату» – в словаре «Операции: Действие». Работник – только из «Работников».
/// </summary>
[Collection("Настройки программы")]
public sealed class PaySalaryTests : IDisposable
{
    private readonly TestBase _db = new();
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private static readonly DateTime M = new(2026, 1, 1, 10, 0, 0);

    public PaySalaryTests() => _db.Repo.EnsureSelfSubjectObject();

    public void Dispose() => _db.Dispose();

    private int Ref(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } f
            ? Convert.ToInt32(f)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private MergeObjectInfo Fact(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == name && !i.Planned);

    private (List<string> Ops, int Action) LastBlock()
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        var ops = new List<string>();
        using (var cmd = new OleDbCommand(
                   "SELECT [Номер операции], [Создание] FROM [Операции] WHERE [Блок] = (SELECT MAX([ID]) FROM [Операционные блоки]) ORDER BY [ID]", conn))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                ops.Add(r[0] + (r[1] is not DBNull && Convert.ToInt32(r[1]) == 1 ? "*" : string.Empty));
            }
        }

        using var act = new OleDbCommand("SELECT [Действие] FROM [Операционные блоки] WHERE [ID] = (SELECT MAX([ID]) FROM [Операционные блоки])", conn);
        return (ops, Convert.ToInt32(act.ExecuteScalar()));
    }

    private int Worker()
    {
        var worker = _db.AddSubject("Иван", SubjectSide.WorkerTab);
        _db.Repo.EnsureSubjectObject(worker, M);
        _db.Repo.SetObjectCurrency("Рубль", UserSettings.Current.MainCurrency);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref("Рубль"), M, null, null, 1000m, WorkTime: 50d) },
            NoValues, NoValues);
        return worker;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Передача_денег_работнику_это_зарплата_смешанная_передача_разделяется(bool planned)
    {
        var worker = Worker();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M,
            new[] { new ObjectAddData(Ref("Хлеб"), M, 2, null, null, WorkTime: 4d) }, NoValues, NoValues);
        var baseline = Convert.ToInt32(_db.Repo.Query("SELECT MAX([ID]) FROM [Операционные блоки]", Array.Empty<object?>()).Rows[0][0]);
        var side = new ExchangeSideInput(M.AddHours(1), planned ? M.AddDays(1) : M.AddHours(1), null,
            NoValues, NoValues, NoValues);
        var parts = new[]
        {
            MergePartInput.Of(Fact("Рубль").Id, false, Amounts.Empty.With(Measures.Sum, 100m)),
            new MergePartInput(Fact("Хлеб").Id, true, null, null, null),
        };
        using (TestBase.Reserve(false))
        {
            if (planned) _db.Repo.ExchangePlanned(_db.Me, worker, parts, Array.Empty<MergePartInput>(), side, side, 11);
            else _db.Repo.ExchangeObjects(_db.Me, worker, parts, Array.Empty<MergePartInput>(), side, side, 11);
        }

        var blocks = _db.Repo.Query("SELECT [Действие] FROM [Операционные блоки] WHERE [ID] > ? ORDER BY [ID]",
            new object?[] { baseline }).Rows.Cast<System.Data.DataRow>().Select(r => Convert.ToInt32(r[0])).ToArray();
        Assert.Equal(new[] { OperationAction.PaySalary, 11 }, blocks);
        if (planned)
        {
            Assert.Equal(1000m, Fact("Рубль").Amounts.Sum);
            Assert.Equal(0d, Fact("Иван").WorkTime ?? 0d);
            var plans = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Planned).ToArray();
            Assert.Equal(2, plans.Length);
            foreach (var plan in plans)
                Assert.False(_db.Repo.ActualizeNegativePlan(plan.Id, out _, operationTime: AppClock.Now)); // без остатка плана
        }

        Assert.Equal(900m, Fact("Рубль").Amounts.Sum);
        Assert.Equal(9d, Fact("Иван").WorkTime ?? 0d, 4);
    }

    [Fact]
    public void Плановая_передача_по_названиям_разделяет_зарплату_и_вещи()
    {
        var worker = Worker();
        var baseline = Convert.ToInt32(_db.Repo.Query("SELECT MAX([ID]) FROM [Операционные блоки]", Array.Empty<object?>()).Rows[0][0]);
        var side = new ExchangeSideInput(M.AddHours(1), M.AddDays(1), null, NoValues, NoValues, NoValues);
        using (TestBase.Reserve(false))
            _db.Repo.ExchangePlannedByNames(_db.Me, worker,
                new[] { new PlannedExchangeItem("Рубль", Measures.Sum.Code, 100m), new PlannedExchangeItem("Хлеб", Measures.Qty.Code, 2m) },
                Array.Empty<PlannedExchangeItem>(), side, side, 11);
        var blocks = _db.Repo.Query("SELECT [Действие] FROM [Операционные блоки] WHERE [ID] > ? ORDER BY [ID]",
            new object?[] { baseline }).Rows.Cast<System.Data.DataRow>().Select(r => Convert.ToInt32(r[0])).ToArray();
        Assert.Equal(new[] { OperationAction.PaySalary, 11 }, blocks);
        Assert.Equal(1000m, Fact("Рубль").Amounts.Sum);
    }

    [Theory]
    [InlineData(SubjectSide.WorkerTab, 12)]
    [InlineData(SubjectSide.OtherTab, 11)]
    public void Обмен_и_передача_не_работнику_не_становятся_зарплатой(int group, int action)
    {
        Worker();
        var recipient = _db.AddSubject("Пётр", group);
        var side = new ExchangeSideInput(M.AddHours(1), M.AddHours(1), null, NoValues, NoValues, NoValues);
        _db.Repo.ExchangeObjects(_db.Me, recipient,
            new[] { MergePartInput.Of(Fact("Рубль").Id, false, Amounts.Empty.With(Measures.Sum, 100m)) },
            Array.Empty<MergePartInput>(), side, side, action);
        Assert.Equal(action, LastBlock().Action);
    }

    [Fact]
    public void Ошибка_передачи_вещей_откатывает_также_зарплату()
    {
        var worker = Worker();
        var other = _db.AddSubject("Пётр");
        _db.Repo.AddObjectsWithMerge(other, null, M,
            new[] { new ObjectAddData(Ref("Хлеб"), M, 1, null, null) }, NoValues, NoValues);
        var before = LastBlock();
        var side = new ExchangeSideInput(M.AddHours(1), M.AddHours(1), null, NoValues, NoValues, NoValues);
        Assert.ThrowsAny<Exception>(() => _db.Repo.ExchangeObjects(_db.Me, worker,
            new[] { new MergePartInput(Fact("Рубль").Id, true, null, null, null), new MergePartInput(Fact("Хлеб").Id, true, null, null, null) },
            Array.Empty<MergePartInput>(), side, side, 11));
        Assert.Equal(1000m, Fact("Рубль").Amounts.Sum);
        Assert.Equal(0d, Fact("Иван").WorkTime ?? 0d);
        Assert.Equal(before.Action, LastBlock().Action);
        Assert.Equal(before.Ops, LastBlock().Ops);
    }

    [Fact]
    public void Зарплата_через_передачу_учитывает_работу_и_исправляется()
    {
        var worker = Worker();
        var side = new ExchangeSideInput(M.AddHours(1), M.AddHours(1), null, NoValues, NoValues, NoValues);
        var operation = _db.Repo.ExchangeObjects(_db.Me, worker,
            new[] { MergePartInput.Of(Fact("Рубль").Id, false, Amounts.Empty.With(Measures.Sum, 100m)) },
            Array.Empty<MergePartInput>(), side, side, 11, givenWork: 2d);
        Assert.Equal(OperationAction.PaySalary, LastBlock().Action);
        Assert.Equal(7d, Fact("Иван").WorkTime ?? 0d, 4);
        Assert.Equal(100m, Assert.Single(_db.Repo.GetTemplateSample(operation)!.Sources).Taken.Sum);
        var block = Convert.ToInt32(_db.Repo.Query("SELECT MAX([ID]) FROM [Операционные блоки]", Array.Empty<object?>()).Rows[0][0]);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            foreach (var hour in new[] { 2, 3 })
            {
                var fix = new FixOperationsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, host.Dialog, host.Shell);
                fix.FocusBlock(Convert.ToInt32(_db.Repo.Query("SELECT MAX([ID]) FROM [Операционные блоки]", Array.Empty<object?>()).Rows[0][0]));
                host.Shell.Answer = content =>
                {
                    var editor = Assert.IsType<SalaryOperationViewModel>(content);
                    Assert.Equal(100m, Assert.Single(editor.BeforeRows).TakenSum);
                    Assert.Equal("2", editor.Labour.Field.Value);
                    editor.Fields.Single(f => f.Name == "Момент операции").Value = M.AddHours(hour).ToString(DeleteOperationViewModel.DateFormat);
                    return editor.TryCommit();
                };
                Assert.True(fix.RunAction(), string.Join(" | ", host.Dialog.Messages));
            }
        });
        var live = _db.Repo.GetObjectsInfo(_db.LiveObjectIds());
        Assert.Equal(900m, live.Where(i => i.Name.Trim() == "Рубль" && !i.Planned && i.SubjectId == _db.Me).Sum(i => i.Amounts.Sum));
        Assert.Equal(7d, Fact("Иван").WorkTime ?? 0d, 4);
        Assert.Contains(block, _db.Repo.GetUndoneOperationBlocks());
    }

    [Fact]
    public void Получатель_зарплаты_редактируется_и_показан_в_детализации()
    {
        var worker = Worker();
        var other = _db.AddSubject("Павел", SubjectSide.WorkerTab);
        _db.Repo.EnsureSubjectObject(other, M);
        UiThread.Run(() =>
        {
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var dialog = new MainHost.DialogStub();
            var editor = new SalaryOperationViewModel(_db.Repo, state, dialog, new MainHost.ShellStub(),
                new[] { Fact("Рубль").Id }, _db.Me, worker, "Иван");
            Assert.True(editor.Load());
            Assert.Equal("Выплатить зарплату", editor.HeaderText);
            var recipient = Assert.Single(editor.Fields.Where(f => f.Name == "Получатель"));
            Assert.Equal("Иван", recipient.Value);
            recipient.Value = "Павел";
            editor.BeforeRows[0].SumField.Value = "100";
            Assert.True(editor.TryCommit());
            using var conn = new OleDbConnection(_db.ConnectionString);
            conn.Open();
            using var cmd = new OleDbCommand("SELECT MAX([ID]) FROM [Операции] WHERE [Номер операции] = 11", conn);
            var operation = Convert.ToInt32(cmd.ExecuteScalar());
            var side = new BreakdownSideViewModel(_db.Repo, state, dialog, operation, true, "Расход");
            side.Load();
            Assert.Contains(side.PhasesView!.Cast<System.Data.DataRowView>(), r =>
                r["Поле"].ToString() == "Получатель" && r["Значение"].ToString() == "Павел");
        });
    }

    [Fact]
    public void Первое_переключение_зарплаты_на_передачу_сохраняет_таблицы_формы()
    {
        var worker = Worker();
        UiThread.Run(() =>
        {
            var shell = new ShellHost();
            var stack = new AL.Views.OverlayStack { Host = shell };
            stack.SetBinding(AL.Views.OverlayStack.TopProperty,
                new System.Windows.Data.Binding(nameof(ShellHost.DisplayedOverlayContent)) { Source = shell });
            var window = new System.Windows.Window { Content = stack, Width = 1100, Height = 800,
                ShowActivated = false, Left = -10000, Top = -10000, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual };
            window.Show();
            try
            {
                using var presentation = shell.RetainModalPresentation();
                var draftType = typeof(GiveSwitch).Assembly.GetType("AL.ViewModels.GiveDraft")!;
                var draft = Activator.CreateInstance(draftType)!;
                void Prepare(object model) => draftType.GetMethod("Prepare")!.Invoke(draft, new[] { model });
                void Capture(object model) => draftType.GetMethod("Capture")!.Invoke(draft, new[] { model });
                var kinds = new[] { GiveKind.Salary, GiveKind.Transfer, GiveKind.Consume };
                GiveSwitch Switch(GiveKind kind)
                {
                    var result = new GiveSwitch(kind, kinds);
                    typeof(GiveSwitch).GetProperty("Draft", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(result, draft);
                    return result;
                }
                var salary = new SalaryOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                    new MainHost.DialogStub(), shell, new[] { Fact("Рубль").Id }, _db.Me, worker, "Иван")
                    { GiveSwitch = Switch(GiveKind.Salary) };
                Assert.True(salary.Load());
                AL.Views.DeleteOperationView? form = null;
                System.Windows.Controls.DataGrid? grid = null;
                var unloaded = 0;
                void Later(Action action) => System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(action,
                    System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                Prepare(salary);
                Later(() =>
                {
                    form = Assert.Single(UiThread.Find<AL.Views.DeleteOperationView>(window));
                    grid = (System.Windows.Controls.DataGrid)form.FindName("BeforeFormGrid");
                    form.Unloaded += (_, _) => unloaded++;
                    salary.BeforeRows[0].SumField.Value = "100";
                    salary.BeforeIsFormMode = false;
                    shell.CloseModal(false);
                });
                shell.ShowModal(salary);
                Capture(salary);
                // Модель передачи создаётся только теперь: проверяется именно первый переход.
                var transfer = new ExchangeOperationViewModel(_db.Repo, new MainHost.DialogStub(), shell, _db.Me, "Я сам",
                    worker, "Иван", new[] { Fact("Рубль").Id }, Array.Empty<int>(), 11)
                    { GiveSwitch = Switch(GiveKind.Transfer) };
                Assert.True(transfer.Load());
                Prepare(transfer);
                Later(() =>
                {
                    Assert.Same(form, Assert.Single(UiThread.Find<AL.Views.DeleteOperationView>(window)));
                    Assert.Same(grid, form!.FindName("BeforeFormGrid"));
                    Assert.Same(transfer, form.DataContext);
                    Assert.Equal(0, unloaded);
                    Assert.Equal(100m, transfer.BeforeRows[0].TakenSum);
                    Assert.False(transfer.BeforeIsFormMode);
                    var button = (System.Windows.Controls.Button)form.FindName("OkButton");
                    Assert.Equal("Передать", button.Content);
                    transfer.ChooseGive(GiveKind.Exchange);
                    UiThread.DoEvents();
                    Assert.Equal("Обменять", button.Content);
                    ((AL.Views.TemplateSaveBox)form.FindName("TemplateBox")).TemplateName = "Общая форма";
                    button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    shell.CloseModal(transfer.CollectedGiven is not null);
                });
                Assert.True(shell.ShowModal(transfer));
                Assert.Equal("Общая форма", transfer.GiveSwitch!.TemplateName);
                Capture(transfer);
                salary.GiveSwitch = Switch(GiveKind.Salary);
                Prepare(salary);
                Later(() =>
                {
                    Assert.Same(form, Assert.Single(UiThread.Find<AL.Views.DeleteOperationView>(window)));
                    Assert.Equal(0, unloaded);
                    salary.BeforeRows[0].SumField.Value = "200";
                    UiThread.DoEvents();
                    var restore = Assert.Single(UiThread.Find<AL.Views.RestoreOperationButton>(form!));
                    restore.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    Assert.Equal(1000m, salary.BeforeRows[0].TakenSum);
                    Assert.Equal(100m, transfer.BeforeRows[0].TakenSum);
                    shell.CloseModal(false);
                });
                shell.ShowModal(salary);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void а_Тест488_выплата_передачей_и_актом_труда_в_блоке_25()
    {
        var worker = Worker();
        var at = M.AddHours(1);
        _db.Repo.PaySalary(_db.Me, worker, new[] { MergePartInput.Of(Fact("Рубль").Id, false, Amounts.Empty.With(Measures.Sum, 100m)) },
            at, at, null, NoValues, NoValues);

        var (ops, action) = LastBlock();
        Assert.Equal(OperationAction.PaySalary, action);
        Assert.Contains("11", ops.Concat(ops.Select(o => o.TrimEnd('*'))));
        Assert.Contains("34*", ops);
        Assert.Equal(900m, Fact("Рубль").Amounts.Value(Measures.Sum));
        Assert.Equal(45d, Fact("Рубль").WorkTime ?? 0d, 4);   // остаток денег – свой Труд в доле
        Assert.Equal(5d, Fact("Иван").WorkTime ?? 0d, 4);     // Труд выплаченного – работнику
    }

    [Fact]
    public void б_Тест488_не_работнику_нельзя()
    {
        Worker();
        var own = _db.AddSubject("Пётр");
        var part = new[] { MergePartInput.Of(Fact("Рубль").Id, false, Amounts.Empty.With(Measures.Sum, 100m)) };
        Assert.ThrowsAny<Exception>(() => _db.Repo.PaySalary(_db.Me, own, part, M.AddHours(1), M.AddHours(1), null, NoValues, NoValues));

        Assert.Equal(1000m, Fact("Рубль").Amounts.Value(Measures.Sum));
    }

    /// <summary>
    /// ТЕСТ 489. ПЛАНОВАЯ ВЫПЛАТА (решение пользователя, 26.10.2026: «как было в «Выполнить работу»»): будущим моментом – обязательство перед
    /// работником (деньги на месте), Труд денег переходит к работнику при актуализации – частями, в доле исполненного.
    /// </summary>
    [Fact]
    public void е_Тест489_плановая_выплата_Труд_при_актуализации()
    {
        var worker = Worker();
        var at = M.AddHours(1);
        using (TestBase.Reserve(false))
        {
            _db.Repo.PaySalary(_db.Me, worker, new[] { MergePartInput.Of(Fact("Рубль").Id, false, Amounts.Empty.With(Measures.Sum, 100m)) },
                at, at.AddDays(3), null, NoValues, NoValues);
        }

        Assert.Equal(OperationAction.PaySalary, LastBlock().Action);
        Assert.Equal(1000m, Fact("Рубль").Amounts.Value(Measures.Sum));   // деньги ещё у нас
        Assert.Equal(0d, Fact("Иван").WorkTime ?? 0d, 4);
        var live = _db.Repo.GetObjectsInfo(_db.LiveObjectIds());
        var obligation = live.Single(i => i.Name.Trim() == "Рубль" && i.Planned);
        Assert.Equal(-100m, obligation.Amounts.Value(Measures.Sum));

        // 40 руб. (Труд 2), затем остаток 60 (Труд 3).
        Assert.True(_db.Repo.ActualizeNegativePlan(obligation.Id, out _, requestedAmount: 40m, operationTime: AppClock.Now));
        Assert.Equal(2d, Fact("Иван").WorkTime ?? 0d, 4);
        var rest = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Рубль" && i.Planned);
        _db.Repo.ActualizeNegativePlan(rest.Id, out _, operationTime: AppClock.Now);
        Assert.Equal(5d, Fact("Иван").WorkTime ?? 0d, 4);
        Assert.Equal(900m, Fact("Рубль").Amounts.Value(Measures.Sum));
    }

    /// <summary>ТЕСТ 489 (окно): будущий момент принимается без режима «Создать отрицательный плановый объект» – запись плановой выплаты.</summary>
    [Fact]
    public void ж_Тест489_окно_будущим_моментом()
    {
        var worker = Worker();
        var money = Fact("Рубль").Id;
        using (TestBase.Reserve(false))
        {
            UiThread.Run(() =>
            {
                var dialog = new MainHost.DialogStub();
                var vm = new SalaryOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog,
                    new MainHost.ShellStub(), new[] { money }, _db.Me, worker, "Иван");
                Assert.True(vm.Load());
                Assert.NotNull(HelpCatalog.Find(vm.HelpTopic));
                Assert.Contains(vm.Fields, f => f.Name == "Работа выполнена");   // 26.10.2026: строка есть (тест 490)
                var op = vm.Fields.Single(f => f.Name == DeleteOperationViewModel.FOpTime);
                op.Value = AppClock.Now.AddDays(2).ToString(DeleteOperationViewModel.DateFormat, System.Globalization.CultureInfo.CurrentCulture);
                Assert.Equal("Выплатить", vm.OkText);   // не «Создать»: режима отрицательного планового нет
                Assert.True(vm.TryCommit(), string.Join(" | ", dialog.Messages));
            });
        }

        Assert.Equal(OperationAction.PaySalary, LastBlock().Action);
        Assert.Equal(1000m, Fact("Рубль").Amounts.Value(Measures.Sum));
        Assert.Contains(_db.Repo.GetObjectsInfo(_db.LiveObjectIds()), i => i.Name.Trim() == "Рубль" && i.Planned && i.Amounts.AnyNegative);
    }

    /// <summary>
    /// ТЕСТ 490. «РАБОТА ВЫПОЛНЕНА» В «ВЫПЛАТИТЬ ЗАРПЛАТУ» (замечание пользователя, 26.10.2026): труд вписывается на выплачиваемые деньги до
    /// выбытия (как у «Передать») и вместе с их Трудом уходит работнику.
    /// </summary>
    [Fact]
    public void и_Тест490_Работа_выполнена_на_выплачиваемые_деньги()
    {
        var worker = Worker();
        var at = M.AddHours(1);
        _db.Repo.PaySalary(_db.Me, worker, new[] { MergePartInput.Of(Fact("Рубль").Id, false, Amounts.Empty.With(Measures.Sum, 100m)) },
            at, at, null, NoValues, NoValues, addedWork: 2d);

        Assert.Equal(7d, Fact("Иван").WorkTime ?? 0d, 4);     // 5 – Труд выплаченного, 2 – работа на выплату
        Assert.Equal(45d, Fact("Рубль").WorkTime ?? 0d, 4);   // остаток денег не тронут
    }

    /// <summary>
    /// ТЕСТ 491. СУБЪЕКТ НЕ ВЫБРАН – ОТКАЗ УКАЗЫВАЕТ НА ПОЛЕ «СУБЪЕКТ:» (решение пользователя, 26.10.2026): «Передать», «Получить»,
    /// «Обменять», «Дать/Взять в долг», «Выплатить зарплату», «Потребить» – модель помечает отказ (`SubjectMissingMessage`)
    /// и просит подсветить поле (`FlashesMissingSubject`). Сам слой UiFlash проверяют оконные тесты.
    /// </summary>
    [Fact]
    public void к_Тест491_без_субъекта_мигает_поле()
    {
        Worker();
        var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
        var rows = new MainHost.ShellStub();
        UiThread.Run(() =>
        {
            var windows = new CurrentObjectsViewModel[]
            {
                new SalaryObjectsViewModel(_db.Repo, state, new MainHost.DialogStub(), rows),
                new ConsumeObjectsViewModel(_db.Repo, state, new MainHost.DialogStub(), rows),
                new TransferObjectsViewModel(_db.Repo, state, new MainHost.DialogStub(), rows),
                new ExchangeObjectsViewModel(_db.Repo, state, new MainHost.DialogStub(), rows),
                new LendObjectsViewModel(_db.Repo, state, new MainHost.DialogStub(), rows),
            };
            foreach (var vm in windows)
            {
                ((ExchangeObjectsViewModel)vm).AdoptSubject(0, string.Empty);
                vm.SubjectMissingMessage = false;
                Assert.False(vm.RunSelectionAction(Array.Empty<System.Data.DataRowView>()));
                Assert.True(vm.SubjectMissingMessage, vm.GetType().Name);
                Assert.True(vm.FlashesMissingSubject, vm.GetType().Name);
            }

            foreach (var vm in windows.OfType<ExchangeObjectsViewModel>().Where(v => v.ShowSecondAction))
            {
                vm.SubjectMissingMessage = false;
                Assert.False(vm.RunSecondSelectionAction(Array.Empty<System.Data.DataRowView>(), true));
                Assert.True(vm.SubjectMissingMessage, vm.GetType().Name + " (вторая кнопка)");
            }
        });

        // Реальное мигание поля проверяют DoWorkMenuDropTests и HostSubjectErrorTests;
        // проверка конкретного текста обработчика не отражает поведение окна.
    }

    [Fact]
    public void в_Тест488_действие_в_словаре_и_в_списке_кнопки()
    {
        Assert.Equal("Выплатить зарплату", OperationAction.NameOf(OperationAction.PaySalary));
        var values = OperationAction.Values.ToList();
        Assert.True(values.IndexOf("Выполнить работу") < values.IndexOf("Выплатить зарплату")
                    && values.IndexOf("Выплатить зарплату") < values.IndexOf("Потребить"));

        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = ((OperationsViewModel)host.Main.Nodes[0]).Objects;
            Assert.DoesNotContain(chooser.Entries, e => e.Target is SalaryObjectsViewModel);
            Assert.Single(chooser.ExecutionActions.OfType<SalaryObjectsViewModel>());
            Assert.Single(chooser.ExecutionActions.OfType<ConsumeObjectsViewModel>());
            Assert.Equal("Выплатить зарплату", GiveSwitch.TextOf(GiveKind.Salary));
        });
    }

    [Fact]
    public void г_Тест488_работник_только_из_работников()
    {
        var worker = Worker();
        var own = _db.AddSubject("Пётр");
        var dialog = new MainHost.DialogStub();
        var vm = new SalaryObjectsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog, new MainHost.ShellStub());
        Assert.Equal("Работник:", vm.CounterpartyLabel);
        Assert.False(vm.SetWorker(own));
        Assert.False(vm.SetWorker(_db.Me));
        Assert.True(vm.SetWorker(worker));
        Assert.Equal(worker, vm.WorkerId);
    }

    [Fact]
    public void д_Тест488_в_Выполнить_работу_выплат_больше_нет()
    {
        var root = AppContext.BaseDirectory;
        while (!System.IO.File.Exists(System.IO.Path.Combine(root, "AL.sln")))
        {
            root = System.IO.Path.GetDirectoryName(root)!;
        }

        var doWork = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "src", "AL", "ViewModels", "DoWorkViewModels.cs"));
        Assert.DoesNotContain("WorkMoneyPickViewModel", doWork);
        Assert.DoesNotContain("AskPayments", doWork);
    }
}
