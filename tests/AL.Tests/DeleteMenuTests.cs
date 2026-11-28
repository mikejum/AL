using AL.Data;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 511: «Отправить» новой кнопки «1. Объекты». Субъекта нет – «Удалить»; работник и деньги –
/// «Обменять», «Передать» (по умолчанию, запись зарплатой); работник, не деньги – «Передать» по умолчанию; «чужой» –
/// «Обменять» по умолчанию; «свой» – «Потребить» (предметы потребления) либо «Передать». Окно передачи – кнопка-список: «Обменять» и
/// «Дать в долг» собирают отдаваемое, следом – окно полученного либо срока возврата (один ярлык);
/// «Потребить» – отдельное окно, переход между окнами – выбором в списке.
/// </summary>
[Collection("Настройки программы")]
public sealed class DeleteMenuTests : IDisposable
{
    private readonly TestBase _db = new();
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public void Dispose() => _db.Dispose();

    private static ObjectChooserViewModel Chooser(MainHost host) => (ObjectChooserViewModel)((OperationsViewModel)host.Main.Nodes[0]).Objects;

    private void Add(string name, int? qty, double? mass, decimal? sum = null)
    {
        var m = DateTime.Now.AddMinutes(-10);
        m = new DateTime(m.Year, m.Month, m.Day, m.Hour, m.Minute, 0);
        var reference = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(reference, m, qty, mass, sum) }, NoValues, NoValues);
    }

    private static IReadOnlyList<System.Data.DataRowView> Rows(MainHost host, params string[] names)
    {
        var list = (CurrentObjectsViewModel)Chooser(host).Entries[0].Target;
        list.Load();
        return list.View!.Cast<System.Data.DataRowView>()
            .Where(r => names.Contains(r["Название"]?.ToString()?.Trim())).ToList();
    }

    private static void SetSubject(ObjectChooserViewModel chooser, int id, string name)
        => typeof(ActionHostViewModel).GetMethod("SetHostSubject",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(chooser, new object[] { id, name });

    private IReadOnlyList<MergeObjectInfo> Live() => _db.Repo.GetObjectsInfo(_db.LiveObjectIds());

    [Fact]
    public void Отправить_без_получателя_объясняет_запрет_совместного_выбора_факта_и_плана()
        => UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var chooser = Chooser(host);
            host.Main.Navigate(chooser);
            Assert.Equal(0, chooser.HostSubjectId);
            using var table = new System.Data.DataTable();
            table.Columns.Add("Плановый", typeof(bool));
            table.Rows.Add(false);
            table.Rows.Add(true);
            var rows = table.DefaultView.Cast<System.Data.DataRowView>().ToList();
            var delete = chooser.ExecutionActions.OfType<DeleteObjectsViewModel>().Single();
            Assert.All(rows, row => Assert.True(delete.AcceptsRow(row)));
            Assert.False(delete.AcceptsRowSet(rows));
            Assert.False(chooser.ObjectMenu!.Run(null, rows, blank: false,
                entry: chooser.ObjectMenu.EntryFor(ObjectMenuKind.Delete)));
            Assert.Equal("Фактические и плановые объекты совместно в действиях не участвуют",
                Assert.Single(host.Dialog.Messages));
            Assert.Empty(host.Shell.Contents);
        });

    [Theory]
    [InlineData(SubjectSide.OwnTab)]
    [InlineData(SubjectSide.WorkerTab)]
    public void Получатель_после_сброса_на_нулевой_объект_задаёт_действия_и_потребление(int group)
    {
        Add("Хлеб", 3, null);
        var recipient = _db.AddSubject("Получатель", group);
        _db.AddSubject("Чужой");
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = Chooser(host);
            host.Main.Navigate(chooser);
            var shown = 0;
            host.Shell.Answer = content =>
            {
                shown++;
                var editor = Assert.IsType<DeleteOperationViewModel>(content);
                var field = editor.Fields.Single(f => f.Name == "Получатель");
                Assert.False(editor.HasGiveSwitch);
                field.Value = "Получатель";
                Assert.Equal(group == SubjectSide.OwnTab
                    ? new[] { GiveKind.Transfer, GiveKind.Consume }
                    : new[] { GiveKind.Transfer, GiveKind.Exchange, GiveKind.Consume }, editor.GiveSwitch!.Choices);
                editor.ChooseGive(GiveKind.Consume);
                Assert.Equal("Потребить", editor.ShownOkText);
                Assert.Null(editor.GiveSwitch.SwitchTo);
                field.Value = "Чужой";
                Assert.Equal(new[] { GiveKind.Transfer, GiveKind.Exchange }, editor.GiveSwitch!.Choices);
                Assert.Equal(GiveKind.Transfer, editor.GiveSwitch.Chosen);
                editor.ChooseGive(GiveKind.Exchange);
                Assert.Equal("Обменять", editor.ShownOkText);
                Assert.Equal("2. Передать (в рамках обмена)", editor.ShownHeaderText);
                editor.ChooseGive(GiveKind.Transfer);
                Assert.Equal("2. Передать", editor.ShownHeaderText);
                field.Value = "";
                Assert.False(editor.HasGiveSwitch);
                field.Value = "Получатель";
                editor.ChooseGive(GiveKind.Consume);
                Assert.True(editor.TryCommit(), string.Join(" | ", host.Dialog.Messages));
                return true;
            };
            Assert.True(chooser.ObjectMenu!.Run(null, Rows(host, "Хлеб"), blank: false,
                entry: chooser.ObjectMenu.EntryFor(ObjectMenuKind.Delete)));
            Assert.Equal(1, shown);
            Assert.Empty(Live());
            var operation = _db.Repo.Query("SELECT [ID], [Номер операции] FROM [Операции] WHERE [Блок] = ?",
                new object?[] { _db.Repo.LastBlockId() }).Rows.Cast<System.Data.DataRow>().Single();
            Assert.Equal(Consumption.Operation, Convert.ToInt32(operation[1]));
            var consumer = _db.Repo.Query(
                "SELECT v.[Значение] FROM [Значения фазы] AS v INNER JOIN [Фаза] AS f ON v.[Фаза] = f.[ID] "
                + "WHERE f.[Операция] = ? AND f.[Расход] = True AND v.[Поле] = ?",
                new object?[] { operation[0], _db.Repo.GetConsumerFieldId() });
            Assert.Equal(recipient.ToString(), Assert.Single(consumer.Rows.Cast<System.Data.DataRow>())[0].ToString());
        });
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Черновик_сохраняется_между_передачей_и_потреблением(bool commit, bool future)
    {
        Add("Хлеб", 500, null);
        var worker = _db.AddSubject("Иван", SubjectSide.WorkerTab);
        var operationField = _db.Repo.InsertReturningId("Поля операции", new Dictionary<string, object?> { ["Название поля"] = "Метка операции" });
        var phaseField = _db.Repo.InsertReturningId("Поля фазы", new Dictionary<string, object?> { ["Название поля"] = "Метка фазы", ["Расходы"] = true });
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = Chooser(host);
            host.Main.Navigate(chooser);
            var flow = new GiveFlow(chooser, _db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, host.Dialog, host.Shell);
            var rows = Rows(host, "Хлеб");
            var moment = (future ? DateTime.Now.AddDays(1) : DateTime.Now.AddMinutes(-1)).ToString(DeleteOperationViewModel.DateFormat);
            ExchangeOperationViewModel? transfer = null;
            var step = 0;
            host.Shell.Answer = content =>
            {
                var fields = content is DeleteOperationViewModel d ? d.Fields : ((ExchangeOperationViewModel)content).Fields;
                var before = content is DeleteOperationViewModel d2 ? d2.BeforeRows : ((ExchangeOperationViewModel)content).BeforeRows;
                var labour = content is DeleteOperationViewModel d3 ? d3.Labour : ((ExchangeOperationViewModel)content).Labour;
                var comment = fields.Single(f => f.Name == "Комментарий");
                var op = fields.Single(f => f.SourceFieldId == operationField && f.FieldGroup == "operation");
                var phase = fields.Single(f => f.SourceFieldId == phaseField && f.FieldGroup == "phaseExpense");
                if (step > 0)
                {
                    Assert.Equal(step <= 1 ? 125 : 150, Assert.Single(before).TakenQty);
                    Assert.Equal(step <= 1 ? "Введено" : "", comment.Value);
                    Assert.Equal("Своя операция", op.Value);
                    Assert.Equal("Своя фаза", phase.Value);
                    Assert.Equal("2", labour.Field.Value);
                    Assert.Equal(moment, fields.Single(f => f.Name == "Момент операции").Value);
                }
                switch (step++)
                {
                    case 0:
                        transfer = Assert.IsType<ExchangeOperationViewModel>(content);
                        before[0].QtyField.Value = "125";
                        comment.Value = "Введено";
                        op.Value = "Своя операция";
                        phase.Value = "Своя фаза";
                        labour.Field.Value = "2";
                        fields.Single(f => f.Name == "Момент операции").Value = moment;
                        transfer.ChooseGive(GiveKind.Exchange);
                        Assert.Equal("Введено", comment.Value);
                        transfer.ChooseGive(GiveKind.Consume);
                        return false;
                    case 1:
                        var consume = Assert.IsType<ConsumeOperationViewModel>(content);
                        before[0].QtyField.Value = future ? "-150" : "150";
                        comment.Value = ""; // очищенное значение тоже является правкой
                        consume.ChooseGive(GiveKind.Transfer);
                        return false;
                    case 2:
                        Assert.Same(transfer, content);
                        return commit && transfer!.TryCommit();
                    default: throw new InvalidOperationException("Повторный переход после завершения цепочки.");
                }
            };
            Assert.Equal(commit, flow.Run(worker, "Иван", rows));
            Assert.Equal(3, step);
            Assert.Equal(commit ? 350 : 500, Live().Single(i => i.Name == "Хлеб" && i.SubjectId == _db.Me).Amounts.Qty);
            if (!commit)
            {
                host.Shell.Answer = content =>
                {
                    var reopened = Assert.IsType<ExchangeOperationViewModel>(content);
                    Assert.NotSame(transfer, reopened);
                    Assert.Equal(500, Assert.Single(reopened.BeforeRows).TakenQty);
                    Assert.NotEqual("Своя операция", reopened.Fields.Single(f => f.SourceFieldId == operationField && f.FieldGroup == "operation").Value);
                    return false;
                };
                Assert.False(flow.Run(worker, "Иван", rows));
            }
        });
    }

    [Fact]
    public void Удалить_по_субъекту_и_объектам()
    {
        Add("Хлеб", 3, null);
        Add("Пила", 1, null);
        Add("Гвоздь", 10, null);
        Add("Доска", 4, null);
        Add("Рубли", null, null, 500m);
        _db.Repo.SetNameArticle(Convert.ToInt32(_db.Repo.FindId("Справочник объектов", "Название", "Хлеб")), ObjectArticle.ConsumptionSubjects);
        var son = _db.AddSubject("Сын", own: true);
        var peter = _db.AddSubject("Пётр");
        var ivan = _db.AddSubject("Иван", SubjectSide.WorkerTab);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = Chooser(host);
            host.Main.Navigate(chooser);
            var menu = chooser.ObjectMenu!;
            Assert.True(menu.Select(menu.EntryFor(ObjectMenuKind.Delete)));
            Assert.True(chooser.SubjectEnabled);   // поле «Субъект:» доступно
            var flow = new GiveFlow(chooser, _db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, host.Dialog, host.Shell);

            // Пункты и умолчания.
            Assert.Equal(("Consume,Transfer", GiveKind.Consume), Unpack(flow.ChoicesFor(son, Rows(host, "Хлеб"))));
            Assert.Equal(GiveKind.Transfer, flow.ChoicesFor(son, Rows(host, "Хлеб", "Пила")).Default);   // смешанный – «Передать»
            Assert.Equal(("Exchange,Transfer", GiveKind.Transfer),
                Unpack(flow.ChoicesFor(ivan, Rows(host, "Рубли"))));
            Assert.Equal(("Exchange,Transfer,Consume", GiveKind.Transfer),
                Unpack(flow.ChoicesFor(ivan, Rows(host, "Пила"))));
            Assert.Equal(("Exchange,Transfer,Consume", GiveKind.Consume),
                Unpack(flow.ChoicesFor(ivan, Rows(host, "Хлеб"))));
            Assert.Equal(("Exchange,Transfer", GiveKind.Exchange),
                Unpack(flow.ChoicesFor(peter, Rows(host, "Пила"))));

            // Субъекта нет – окно «Удалить».
            var shown = new List<object>();
            host.Shell.Answer = c => { shown.Add(c); return false; };
            menu.Run(null, Rows(host, "Гвоздь"), blank: false);
            Assert.IsType<DeleteOperationViewModel>(Assert.Single(shown));

            // «Чужой»: окно передачи на «Обменять», следом окно полученного – обмен записан.
            SetSubject(chooser, peter, "Пётр");
            host.Shell.Answer = c =>
            {
                switch (c)
                {
                    case LendOperationViewModel:
                        return false;
                    case ExchangeOperationViewModel give:
                        // Выбор обмена явный: умолчание теперь помнит предыдущую передачу.
                        give.ChooseGive(GiveKind.Exchange);
                        Assert.Equal("Обменять", give.CommitText);
                        return give.TryCommit();
                    case ManualExchangeViewModel m:
                        Assert.Equal("Выполнить", m.CommitText);
                        m.GiveFields.First(f => f.Name == "Название").Value = "Молоток";
                        m.GiveFields.First(f => f.Name == "Количество").Value = "1";
                        return m.TryCommit();
                    default:
                        return false;
                }
            };
            Assert.True(menu.Run(null, Rows(host, "Гвоздь"), blank: false), string.Join(" | ", host.Dialog.Messages));
            Assert.Contains(Live(), i => i.Name.Trim() == "Молоток");
            Assert.DoesNotContain(Live(), i => i.Name.Trim() == "Гвоздь");

            // «Дать в долг»: окно передачи собирает, окно долга – один ярлык, срок возврата.
            host.Shell.Answer = c =>
            {
                switch (c)
                {
                    case LendOperationViewModel lend:
                        Assert.Equal("Выполнить", lend.CommitText);
                        Assert.False(lend.ShowTakeTab);
                        Assert.Same(lend.CounterpartyFields, lend.FirstFields);
                        lend.CounterpartyFields.First(f => f.Name == ExchangeOperationViewModel.FOpTime).Value =
                            DateTime.Now.AddDays(10).ToString(ExchangeOperationViewModel.DateFormat);
                        return lend.TryCommit();
                    case ExchangeOperationViewModel give:
                        give.ChooseGive(GiveKind.Lend);
                        Assert.Equal("Дать в долг", give.CommitText);
                        return give.TryCommit();
                    default:
                        return false;
                }
            };
            Assert.True(menu.Run(null, Rows(host, "Доска"), blank: false), string.Join(" | ", host.Dialog.Messages));
            Assert.DoesNotContain(Live(), i => i.Name.Trim() == "Доска" && !i.Planned && i.Amounts.Qty > 0);

            // Работник и деньги: обычное окно передачи, действие блока — зарплата.
            SetSubject(chooser, ivan, "Иван");
            shown.Clear();
            host.Shell.Answer = c =>
            {
                shown.Add(c);
                var give = Assert.IsType<ExchangeOperationViewModel>(c);
                give.ChooseGive(GiveKind.Transfer);
                Assert.Equal("Передать", give.CommitText);
                Assert.DoesNotContain(GiveKind.Salary, give.GiveSwitch!.Choices);
                return give.TryCommit();
            };
            Assert.True(menu.Run(null, Rows(host, "Рубли"), blank: false), string.Join(" | ", host.Dialog.Messages));
            Assert.IsType<ExchangeOperationViewModel>(Assert.Single(shown));
            Assert.Equal(OperationAction.PaySalary, Convert.ToInt32(_db.Repo.Query(
                "SELECT TOP 1 [Действие] FROM [Операционные блоки] ORDER BY [ID] DESC", Array.Empty<object?>()).Rows[0][0]));
            Assert.DoesNotContain(Live(), i => i.Name.Trim() == "Рубли");
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ctrl_Отправить_игнорирует_выбранный_объект(bool withSubject)
    {
        Add("Пила", 1, null);
        var recipient = withSubject ? _db.AddSubject("Получатель", own: true) : 0;
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = Chooser(host);
            host.Main.Navigate(chooser);
            var menu = chooser.ObjectMenu!;
            menu.Select(menu.EntryFor(ObjectMenuKind.Delete));
            if (withSubject) SetSubject(chooser, recipient, "Получатель");
            var shown = new List<object>();
            host.Shell.Answer = content => { shown.Add(content); return false; };
            Assert.False(menu.Run(null, Rows(host, "Пила"), blank: true));
            var window = Assert.Single(shown);
            IEnumerable<FieldEntry> fields = withSubject
                ? Assert.IsType<ManualExchangeViewModel>(window).GiveFields
                : Assert.IsType<ManualDepartureViewModel>(window).ObjectFields;
            Assert.True(string.IsNullOrEmpty(fields.First(f => f.Name == "Название").Value));
        });
    }

    [Fact]
    public void Имя_нового_шаблона_сохраняется_при_смене_действия()
    {
        Add("Пила", 1, null);
        var recipient = _db.AddSubject("Получатель", own: true);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = Chooser(host);
            host.Main.Navigate(chooser);
            var menu = chooser.ObjectMenu!;
            menu.Select(menu.EntryFor(ObjectMenuKind.Delete));
            SetSubject(chooser, recipient, "Получатель");
            TemplateSaving.Init(_db.Repo, host.Dialog);
            var step = 0;
            host.Shell.Answer = model =>
            {
                System.Windows.Controls.UserControl view = model is ExchangeOperationViewModel
                    ? new AL.Views.ExchangeOperationView() : new AL.Views.DeleteOperationView();
                view.DataContext = model;
                var window = new System.Windows.Window { Content = view, Width = 1100, Height = 800,
                    ShowActivated = false, Left = -10000, Top = -10000,
                    WindowStartupLocation = System.Windows.WindowStartupLocation.Manual };
                window.Show();
                try
                {
                    UiThread.DoEvents();
                    var box = Assert.Single(UiThread.Find<AL.Views.TemplateSaveBox>(view));
                    step++;
                    if (step == 1)
                    {
                        box.TemplateName = "Новый шаблон";
                        Assert.IsType<ExchangeOperationViewModel>(model).ChooseGive(GiveKind.Consume);
                        return false;
                    }
                    if (step == 2)
                    {
                        Assert.Equal("Новый шаблон", box.TemplateName);
                        box.TemplateName = "Изменённый шаблон";
                        Assert.IsType<ConsumeOperationViewModel>(model).ChooseGive(GiveKind.Transfer);
                        return false;
                    }
                    Assert.Equal(3, step);
                    Assert.Equal("Изменённый шаблон", box.TemplateName);
                    var saved = TemplateSaving.Begin(box.TemplateName);
                    Assert.True(Assert.IsType<ExchangeOperationViewModel>(model).TryCommit());
                    saved.Complete();
                    return true;
                }
                finally { window.Close(); }
            };
            Assert.True(menu.Run(null, Rows(host, "Пила"), blank: false));
            Assert.NotNull(_db.Repo.FindTemplate("Изменённый шаблон"));
            Assert.Null(_db.Repo.FindTemplate("Новый шаблон"));
            using (TemplateSaving.RetainDraft())
            {
                var box = new AL.Views.TemplateSaveBox();
                var nextWindow = new System.Windows.Window { Content = box, ShowActivated = false,
                    Left = -10000, Top = -10000, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual };
                nextWindow.Show();
                try { UiThread.DoEvents(); Assert.Empty(box.TemplateName); }
                finally { nextWindow.Close(); }
            }
        });
    }

    [Fact]
    public void Назад_после_смены_Передать_на_Потребить_не_открывает_передачу_повторно()
    {
        Add("Пила", 1, null);
        var recipient = _db.AddSubject("Получатель", own: true);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = Chooser(host);
            host.Main.Navigate(chooser);
            var menu = chooser.ObjectMenu!;
            menu.Select(menu.EntryFor(ObjectMenuKind.Delete));
            SetSubject(chooser, recipient, "Получатель");
            var shown = new List<object>();
            host.Shell.Answer = content =>
            {
                shown.Add(content);
                if (content is ExchangeOperationViewModel give && shown.Count == 1)
                    give.ChooseGive(GiveKind.Consume);
                return false;
            };
            Assert.False(menu.Run(null, Rows(host, "Пила"), blank: false));
            Assert.Collection(shown,
                content => Assert.IsType<ExchangeOperationViewModel>(content),
                content => Assert.IsType<ConsumeOperationViewModel>(content));
        });
    }

    [Fact]
    public void Передача_самому_себе_оставляет_окно_потребления_и_введённые_значения()
    {
        Add("Хлеб", 3, null);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = Chooser(host);
            SetSubject(chooser, _db.Me, "Я сам");
            var menu = chooser.ObjectMenu!;
            menu.SelectShortcutNumber(5);
            var closed = host.Shell.Closed;
            host.Shell.Answer = content =>
            {
                var consume = Assert.IsType<ConsumeOperationViewModel>(content);
                var before = consume.BeforeRows.ToArray();
                consume.ChooseGive(GiveKind.Transfer);
                Assert.Equal(GiveKind.Consume, consume.GiveSwitch!.Chosen);
                Assert.Null(consume.GiveSwitch.SwitchTo);
                Assert.Equal(closed, host.Shell.Closed);
                Assert.Equal(before, consume.BeforeRows.ToArray());
                Assert.Contains("Нельзя передать объект самому себе.", host.Dialog.Messages);
                return false;
            };
            Assert.False(menu.Run(null, Rows(host, "Хлеб"), blank: false));
            Assert.False(menu.SubjectRejected);
            Assert.Single(host.Shell.Contents);
        });
    }

    private static (string, GiveKind) Unpack((IReadOnlyList<GiveKind> Choices, GiveKind Default) x) => (string.Join(",", x.Choices), x.Default);
}
