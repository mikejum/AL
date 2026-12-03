using System.Data.OleDb;
using AL.Data;
using AL.Services;
using AL.Services.Exchange;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 507 (задание пользователя, 27.10.2026): «Добавить» новой кнопки «1. Объекты» – всё поступление объекта в Систему.
/// а) «Субъект:» доступно при «Добавить»; не выбран – окно добавления (образцы – названия, без чисел);
/// б) выбран «чужой» – окно получения с кнопкой-списком: «Получить» пишет приход;
/// в) «Взять в долг» – пункт снят (решение пользователя, 28.10.2026; тест 515): то же – через «Обменять»;
/// г) «Обменять» – следом выбор отдаваемого и окно обмена, обмен одной транзакцией;
/// д) «Орудие:» – «Работа выполнена» записывается воздействием выбранного орудия (акт 34), а не текущего субъекта.
/// </summary>
[Collection("Настройки программы")]
public sealed class AddReceiveFlowTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly Dictionary<string, int> _choices = new(UserSettings.Current.ViewModeByReport);

    public AddReceiveFlowTests()
    {
        UserSettings.Current.ViewModeByReport.Remove("Execution.TransferChoice");
        UserSettings.Current.ViewModeByReport.Remove("Execution.ReceiveChoice");
    }

    [Theory]
    [InlineData(GiveKind.Transfer)]
    [InlineData(GiveKind.Exchange)]
    public void Отправить_выбранные_объекты_помнит_выбор(GiveKind remembered)
        => UiThread.Run(() =>
        {
            Add("Доска", 3);
            var other = _db.AddSubject("Пётр");
            UserSettings.Current.SetViewMode("Execution.TransferChoice", (int)remembered);
            using var host = new MainHost(_db);
            var chooser = Chooser(host);
            var list = (CurrentObjectsViewModel)chooser.Entries[0].Target;
            list.Load();
            var rows = list.View!.Cast<System.Data.DataRowView>().Where(r => (string)r["Название"] == "Доска").ToList();
            var shown = 0;
            host.Shell.Answer = content =>
            {
                var give = Assert.IsType<ExchangeOperationViewModel>(content);
                Assert.Equal(shown++ == 0 ? remembered : GiveKind.Exchange, give.GiveSwitch!.Chosen);
                give.ChooseGive(GiveKind.Exchange);
                return false;
            };
            var flow = new GiveFlow(chooser, _db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, host.Dialog, host.Shell);
            Assert.False(flow.Run(other, "Пётр", rows));
            Assert.False(flow.Run(other, "Пётр", rows));
            Assert.Equal(2, shown);
            Assert.Equal(3, One("Доска").Amounts.Qty);
        });

    [Theory]
    [InlineData(SubjectSide.OwnTab)]
    [InlineData(SubjectSide.WorkerTab)]
    public void Память_обмена_не_заменяет_потребление(int group)
        => UiThread.Run(() =>
        {
            Add("Хлеб", 3);
            _db.Repo.SetNameArticle(Ref("Хлеб"), ObjectArticle.ConsumptionSubjects);
            var other = _db.AddSubject("Получатель", group);
            UserSettings.Current.SetViewMode("Execution.TransferChoice", (int)GiveKind.Exchange);
            using var host = new MainHost(_db);
            var chooser = Chooser(host);
            var list = (CurrentObjectsViewModel)chooser.Entries[0].Target;
            list.Load();
            var rows = list.View!.Cast<System.Data.DataRowView>().Where(r => (string)r["Название"] == "Хлеб").ToList();
            host.Shell.Answer = content =>
            {
                Assert.Equal(GiveKind.Consume, Assert.IsType<ConsumeOperationViewModel>(content).GiveSwitch!.Chosen);
                return false;
            };
            Assert.False(new GiveFlow(chooser, _db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                host.Dialog, host.Shell).Run(other, "Получатель", rows));
            Assert.Single(host.Shell.Contents);
        });

    [Fact]
    public void Выбор_получения_и_передачи_независим()
        => UiThread.Run(() =>
        {
            var other = _db.AddSubject("Пётр");
            ManualExchangeViewModel Create(bool receive) => new(_db.Repo,
                new MainHost.StateStub { CurrentSubjectId = _db.Me },
                new MainHost.DialogStub(), new MainHost.ShellStub(), other, "Пётр",
                oneWay: !receive, receive: receive)
                { ReceiveMenu = receive, TransferMenu = !receive };
            UserSettings.Current.SetViewMode("Execution.ReceiveChoice", (int)ReceiveNext.Exchange);
            UserSettings.Current.SetViewMode("Execution.TransferChoice", (int)GiveKind.Transfer);
            Assert.Equal(ReceiveNext.Exchange, Create(true).Next);
            Assert.Equal(ReceiveNext.Receive, Create(false).Next);
            Create(true).Next = ReceiveNext.Receive;
            Create(false).Next = ReceiveNext.Exchange;
            Assert.Equal(ReceiveNext.Receive, Create(true).Next);
            Assert.Equal(ReceiveNext.Exchange, Create(false).Next);
        });

    [Fact]
    public void Добавить_с_отправителем_помнит_выбор_получения()
        => UiThread.Run(() =>
        {
            _db.AddSubject("Пётр");
            UserSettings.Current.SetViewMode("Execution.ReceiveChoice", (int)ReceiveNext.Exchange);
            UserSettings.Current.SetViewMode("Execution.TransferChoice", (int)GiveKind.Transfer);
            using var host = new MainHost(_db);
            var engine = host.Main.FindPage<AddObjectsViewModel>()!.Engine;
            host.Shell.Answer = content =>
            {
                var panel = Assert.IsType<TabbedAddPanel>(content);
                var operation = ((System.Windows.Controls.DataGrid)panel.FindName("OpGrid")).Items.Cast<FieldEntry>();
                var sender = Assert.Single(operation, f => f.Name == "Отправитель");
                sender.Value = "Пётр";
                Assert.Equal(GiveKind.Exchange, panel.GiveSwitch!.Chosen);
                Assert.Equal("Обменять", ((System.Windows.Controls.Button)panel.FindName("OkButton")).Content);
                panel.ChooseGive(GiveKind.Transfer);
                Assert.Equal((int)ReceiveNext.Receive, UserSettings.Current.GetViewMode("Execution.ReceiveChoice", -1));
                panel.ChooseGive(GiveKind.Exchange);
                sender.Value = CharacteristicKey.EmptyToken;
                Assert.Equal("Добавить", ((System.Windows.Controls.Button)panel.FindName("OkButton")).Content);
                Assert.Equal((int)ReceiveNext.Exchange, UserSettings.Current.GetViewMode("Execution.ReceiveChoice", -1));
                sender.Value = "Пётр";
                Assert.Equal(GiveKind.Exchange, panel.GiveSwitch!.Chosen);
                Assert.Equal((int)GiveKind.Transfer, UserSettings.Current.GetViewMode("Execution.TransferChoice", -1));
                return false;
            };
            Assert.False(engine.OpenAddPanel(Array.Empty<string>()));
        });

    [Theory]
    [InlineData(0)] // обмен сразу
    [InlineData(1)] // назад из выбора отдаваемого, затем обмен
    [InlineData(2)] // назад, затем обычное получение
    [InlineData(3)] // назад, затем отмена получения
    public void Извещение_обмен_возврат_и_отмена(int scenario)
        => UiThread.Run(() =>
        {
            Add("Доска", 3);
            _db.AddSubject("Пётр");
            var archiveId = _db.Repo.SaveDealDocument(new DealDocument
            {
                Number = 1, Created = M, Sender = "Пётр", Receiver = "Я сам",
                Items = new() { new DealItem { Name = "Гвоздь", Quantity = 7 } }
            }, received: true);
            var marker = _db.Repo.NewestBlockId() ?? 0;
            UserSettings.Current.SetViewMode("Execution.ReceiveChoice", (int)ReceiveNext.Exchange);
            using var host = new MainHost(_db);
            ManualExchangeViewModel? first = null;
            var visits = 0;
            var picks = 0;
            host.Shell.Answer = content =>
            {
                switch (content)
                {
                    case ManualExchangeViewModel receive:
                        visits++;
                        Assert.True(receive.FromNotice);
                        Assert.True(receive.ShowsReceiveMenu);
                        Assert.Equal(new[] { ReceiveNext.Receive, ReceiveNext.Exchange }, receive.ActionChoices.Select(c => c.Kind));
                        if (first is null) first = receive;
                        else Assert.Same(first, receive);
                        Assert.Equal("Гвоздь", receive.GiveFields.Single(f => f.Name == "Название").Value);
                        if (visits > 1 && scenario == 3) return false;
                        if (visits > 1 && scenario == 2) receive.Next = ReceiveNext.Receive;
                        return receive.TryCommit();
                    case ExchangeGivePickViewModel pick:
                        if (++picks == 1 && scenario != 0) return false;
                        pick.Load();
                        return pick.RunSelectionAction(new[] { pick.View!.Cast<System.Data.DataRowView>().Single(r => (string)r["Название"] == "Доска") });
                    case ExchangeOperationViewModel give:
                        Assert.Single(give.BeforeRows).FieldOf(Measures.Qty).Value = "1";
                        return give.TryCommit();
                    default:
                        throw new InvalidOperationException(content.GetType().Name);
                }
            };
            Assert.Equal(scenario != 3, DealFlow.Receive(_db.Repo,
                new MainHost.StateStub { CurrentSubjectId = _db.Me }, host.Dialog, host.Shell,
                _db.Repo.GetDealDocument(archiveId)!));
            Assert.Equal(scenario == 0 ? 1 : 2, visits);
            var record = _db.Repo.GetDealDocument(archiveId)!;
            if (scenario == 3)
            {
                Assert.False(record.Block is > 0);
                Assert.Equal(marker, _db.Repo.NewestBlockId());
                Assert.Null(_db.Repo.FindId("Справочник объектов", "Название", "Гвоздь"));
            }
            else
            {
                Assert.Equal(_db.Repo.NewestBlockId(), record.Block);
                Assert.Equal(7, One("Гвоздь").Amounts.Qty);
                var blocks = _db.Repo.Query("SELECT [Действие] FROM [Операционные блоки] WHERE [ID] > ?", new object?[] { marker });
                Assert.Equal(scenario == 2 ? OperationAction.Receive : 12, Convert.ToInt32(Assert.Single(blocks.Rows.Cast<System.Data.DataRow>())[0]));
                Assert.False(DealFlow.Receive(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, host.Dialog, host.Shell, record));
            }
            Assert.Equal(scenario is 0 or 1 ? 2 : 3, One("Доска").Amounts.Qty);
        });
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Последний_выбор_кнопки_восстанавливается(bool receive)
        => UiThread.Run(() =>
        {
            var other = _db.AddSubject("Пётр");
            ManualExchangeViewModel Create() => new(_db.Repo,
                new MainHost.StateStub { CurrentSubjectId = _db.Me },
                new MainHost.DialogStub(), new MainHost.ShellStub(), other, "Пётр",
                oneWay: !receive, receive: receive)
                { ReceiveMenu = receive, TransferMenu = !receive };
            var vm = Create();
            vm.Next = ReceiveNext.Receive;
            vm.Next = ReceiveNext.Exchange;
            Assert.Equal(ReceiveNext.Exchange, Create().Next);
            vm.Next = ReceiveNext.Receive;
            Assert.Equal(ReceiveNext.Receive, Create().Next);
        });
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private static readonly DateTime M = new(2026, 1, 1, 10, 0, 0);

    public void Dispose()
    {
        UserSettings.Current.ViewModeByReport = _choices;
        UserSettings.Current.Save();
        LabourTool.ObjectId = null;
        _db.Dispose();
    }

    private static ObjectChooserViewModel Chooser(MainHost host) => (ObjectChooserViewModel)((OperationsViewModel)host.Main.Nodes[0]).Objects;

    private int Ref(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } f
            ? Convert.ToInt32(f)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private void Add(string name, int qty, double? work = null)
        => _db.Repo.AddObjectsWithMerge(_db.Me, null, M,
            new[] { new ObjectAddData(Ref(name), M, qty, null, null, WorkTime: work) }, NoValues, NoValues);

    private MergeObjectInfo One(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == name);

    private (double Consumed, double Spent) L(string name)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand($"SELECT {Labor.ColumnsSql()} FROM [Объекты] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = One(name).Id;
        using var r = cmd.ExecuteReader();
        Assert.True(r.Read());
        double Get(int i) => r.IsDBNull(i) ? 0d : Math.Round(Convert.ToDouble(r.GetValue(i)), 4);
        return (Get(1), Get(2));
    }

    /// <summary>Подписи и поле «Субъект:» в состоянии «Добавить»; субъект – прямо в поле (как выбор окна субъекта).</summary>
    private static ObjectMenuViewModel ChooseAdd(ObjectChooserViewModel chooser)
    {
        var menu = chooser.ObjectMenu!;
        Assert.True(menu.Select(menu.EntryFor(ObjectMenuKind.Add)));
        Assert.True(chooser.SubjectEnabled);
        return menu;
    }

    private static void SetSubject(ObjectChooserViewModel chooser, int id, string name)
        => typeof(ActionHostViewModel).GetMethod("SetHostSubject",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(chooser, new object[] { id, name });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Переключение_обмена_в_ручном_окне_сохраняет_введённое(bool receive)
        => UiThread.Run(() =>
        {
            var other = _db.AddSubject("Пётр");
            var vm = new ManualExchangeViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                new MainHost.DialogStub(), new MainHost.ShellStub(), other, "Пётр", oneWay: !receive, receive: receive)
                { ReceiveMenu = receive, TransferMenu = !receive };
            var name = vm.GiveFields.Single(f => f.Name == "Название");
            name.Value = "Карандаш";
            var quantity = vm.GiveFields.Single(f => f.Name == "Количество");
            quantity.Value = "7";
            var comment = vm.GiveOpFields.Single(f => f.Name == "Комментарий");
            comment.Value = "Введённый комментарий";
            vm.Labour.Field.Value = "3";
            vm.Next = ReceiveNext.Exchange;
            vm.Next = ReceiveNext.Receive;
            Assert.Equal("Карандаш", name.Value);
            Assert.Equal("7", quantity.Value);
            Assert.Equal("Введённый комментарий", comment.Value);
            Assert.Equal("3", vm.Labour.Field.Value);
            Assert.Contains(name, vm.GiveFields);
            Assert.Contains(comment, vm.GiveOpFields);
        });

    [Fact]
    public void Пустой_контрагент_переключает_Получить_на_Добавить_в_том_же_окне()
        => UiThread.Run(() =>
        {
            var other = _db.AddSubject("Пётр");
            var dialog = new MainHost.DialogStub();
            var vm = new ManualExchangeViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                dialog, new MainHost.ShellStub(), other, "Пётр", receive: true, allowCounterpartyChange: true)
                { ReceiveMenu = true };
            var name = Assert.Single(vm.GiveFields, field => field.Name == "Название");
            name.Value = "Линейка";
            if (vm.GiveFields.FirstOrDefault(field => field.IsUnitPicker) is { } unit)
            {
                unit.SelectedUnit = unit.UnitItems!.First(choice => choice.Unit?.Name == "штуки");
                Assert.Single(vm.GiveFields, field => field.IsUnitNumber).Value = "2";
            }
            else
            {
                Assert.Single(vm.GiveFields, field => field.Name == "Количество").Value = "2";
            }

            var party = Assert.Single(vm.GiveOpFields, field => field.Name == "Отправитель");
            party.Value = CharacteristicKey.EmptyToken;
            Assert.Empty(vm.ShownGiveFields.Single(f => f.Name == "Контрагент").Value);
            Assert.Equal("2. Добавить объекты", vm.HeaderText);
            Assert.Equal("Добавить", vm.CommitText);
            Assert.False(vm.ShowsReceiveMenu);
            party.Value = "Пётр";
            Assert.Equal("Получить", vm.CommitText);
            Assert.True(vm.ShowsReceiveMenu);
            Assert.Equal("Линейка", name.Value);

            party.Value = CharacteristicKey.EmptyToken;
            Assert.True(vm.TryCommit(), string.Join(" | ", dialog.Messages));
            var added = One("Линейка");
            Assert.Equal(2, added.Amounts.Qty);
            Assert.Equal(0, added.CounterpartyId);
            var action = _db.Repo.Query(
                "SELECT TOP 1 [Действие] FROM [Операционные блоки] ORDER BY [ID] DESC", Array.Empty<object?>());
            Assert.Equal(1, Convert.ToInt32(action.Rows[0][0]));
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Контрагент_есть_у_источников_и_результата_соединения(bool mix)
        => UiThread.Run(() =>
    {
        Add("Первый источник", 2);
        Add("Второй источник", 3);
        var vm = new MergeOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub(), new[] { One("Первый источник").Id, One("Второй источник").Id }, mix);
        Assert.True(vm.Load());
        Assert.All(vm.BeforeRows, row => Assert.True(Assert.Single(row.FormFields.Where(f => f.Name == "Контрагент")).IsReadOnly));
        Assert.True(Assert.Single(vm.Fields.Where(f => f.Name == "Контрагент")).IsReadOnly);
    });

    [Fact]
    public void Отправитель_в_Добавить_переключает_окно_на_Получить()
        => UiThread.Run(() =>
    {
        using var host = new MainHost(_db);
        var engine = host.Main.FindPage<AddObjectsViewModel>()!.Engine;
        var other = _db.AddSubject("Пётр");
        host.Shell.Answer = content =>
        {
            var panel = Assert.IsType<TabbedAddPanel>(content);
            var fields = ((System.Windows.Controls.DataGrid)panel.FindName("RecordGrid")).Items.Cast<FieldEntry>().ToList();
            var operation = ((System.Windows.Controls.DataGrid)panel.FindName("OpGrid")).Items.Cast<FieldEntry>().ToList();
            var button = (System.Windows.Controls.Button)panel.FindName("OkButton");
            var counterparty = Assert.Single(fields, f => f.Name == "Контрагент");
            Assert.True(counterparty.IsReadOnly);
            Assert.Null(counterparty.Suggestions);
            var party = Assert.Single(operation, f => f.Name == "Отправитель");
            Assert.False(party.IsReadOnly);
            Assert.Equal(CharacteristicKey.EmptyToken, party.Suggestions![0]);
            Assert.Empty(party.Value);
            var name = Assert.Single(fields, f => f.Name == engine.RequiredField);
            name.Value = "Новая линейка";
            var number = Assert.Single(fields, field => field.IsUnitNumber || field.Name == "Количество" && !field.IsReadOnly);
            if (fields.FirstOrDefault(field => field.IsUnitPicker) is { } unit)
            {
                unit.SelectedUnit = unit.UnitItems!.First(choice => choice.Unit?.Name == "штуки");
            }
            number.Value = "2";

            party.Value = "Пётр";
            Assert.Equal("Получить", button.Content);
            var header = (System.Windows.Controls.TextBlock)panel.FindName("HeaderText");
            panel.ChooseGive(GiveKind.Exchange);
            Assert.Equal("Обменять", button.Content);
            Assert.Equal("2. Получить (в рамках обмена) от контрагента «Пётр»", header.Text);
            panel.ChooseGive(GiveKind.Transfer);
            Assert.Equal("2. Получить от контрагента «Пётр»", header.Text);
            Assert.Empty(counterparty.Value);
            var date = operation.Single(f => f.Name == AddOperationViewModel.FTimeOp);
            var originalDate = date.Value;
            date.Value = AL.Services.AppClock.Now.AddDays(2).ToString("dd-MM-yyyy HH:mm");
            Assert.Equal("Пётр", counterparty.Value);
            party.Value = CharacteristicKey.EmptyToken;
            Assert.Empty(counterparty.Value);
            Assert.Empty(party.Value);
            Assert.Equal("Добавить", button.Content);
            Assert.Equal("Новая линейка", name.Value);
            Assert.Equal("2", number.Value);
            party.Value = "Пётр";
            Assert.Equal("Пётр", counterparty.Value);
            date.Value = originalDate;
            Assert.Empty(counterparty.Value);
            return engine.CommitObjects(new[] { ((IReadOnlyList<FieldEntry>)fields, (System.Data.DataRowView?)null) }, operation);
        };
        Assert.True(engine.OpenAddPanel(Array.Empty<string>()), string.Join(" | ", host.Dialog.Messages));
        var action = _db.Repo.Query(
            "SELECT TOP 1 [Действие] FROM [Операционные блоки] ORDER BY [ID] DESC", Array.Empty<object?>());
        Assert.Equal(OperationAction.Receive, Convert.ToInt32(action.Rows[0][0]));
        var sender = _db.Repo.Query(
            "SELECT v.[Значение] FROM [Значения фазы] AS v INNER JOIN [Поля фазы] AS f ON v.[Поле] = f.[ID] WHERE f.[Название поля] = ?",
            new object?[] { DealParty.Senders });
        Assert.Equal(other, Convert.ToInt32(Assert.Single(sender.Rows.Cast<System.Data.DataRow>())[0]));
        Assert.Equal(2, One("Новая линейка").Amounts.Qty);
    });

    [Fact]
    public void а_Без_субъекта_окно_добавления()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = Chooser(host);
            host.Main.Navigate(chooser);
            var menu = ChooseAdd(chooser);
            Assert.Same(chooser.Entries[0], chooser.ActiveEntry);   // образцы – из «Текущих объектов»
            Assert.Equal(0, chooser.HostSubjectId);

            var shown = host.Shell.Shown;
            menu.Run(null, Array.Empty<System.Data.DataRowView>(), blank: true);
            Assert.True(host.Shell.Shown > shown);
            Assert.DoesNotContain(host.Shell.Contents, c => c is ManualExchangeViewModel);
        });
    }

    [Fact]
    public void б_в_г_С_субъектом_получить_взять_в_долг_обменять()
    {
        MainHost.SeedObject(_db);
        var other = _db.AddSubject("Пётр");
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var chooser = Chooser(host);
            host.Main.Navigate(chooser);
            var menu = ChooseAdd(chooser);
            SetSubject(chooser, other, "Пётр");
            Assert.Equal(other, chooser.HostSubjectId);

            // б) «Получить»: окно получения с кнопкой-списком, образец – название без чисел.
            var receives = new List<ManualExchangeViewModel>();
            host.Shell.Answer = content =>
            {
                if (content is not ManualExchangeViewModel m)
                {
                    return false;
                }

                Assert.Empty(receives);
                receives.Add(m);
                Assert.True(m.ReceiveMenu);
                m.Next = ReceiveNext.Receive;
                var counterparty = Assert.Single(m.ShownGiveFields.Where(f => f.Name == "Контрагент"));
                Assert.Empty(counterparty.Value);
                Assert.True(counterparty.IsReadOnly);
                Assert.Null(counterparty.Suggestions);
                var party = Assert.Single(m.GiveOpFields.Where(f => f.Name == "Отправитель"));
                Assert.Equal("Пётр", party.Value);
                Assert.False(party.IsReadOnly);
                Assert.Equal(CharacteristicKey.EmptyToken, party.Suggestions![0]);
                Assert.Equal("Образец", m.GiveFields.First(f => f.Name == "Название").Value);
                Assert.True(string.IsNullOrEmpty(m.GiveFields.First(f => f.Name == "Количество").Value));
                m.GiveFields.First(f => f.Name == "Количество").Value = "2";
                return m.TryCommit();
            };
            var before = _db.LiveObjectIds().Count;
            var rows = Sample(host);
            Assert.True(menu.Run(chooser.Active as CurrentObjectsViewModel, rows, blank: false), string.Join(" | ", host.Dialog.Messages) + " rows=" + rows.Count + " recv=" + receives.Count);
            Assert.Equal("Получить", receives.Single().CommitText);
            Assert.Equal(3, One("Образец").Amounts.Qty);   // 1 был + 2 получено (авто-соединение)

            // 28.10.2026: пункта «Взять в долг» в кнопке-списке нет (решение пользователя; тест 515) – ветка в коде осталась.
            Assert.DoesNotContain(ManualExchangeViewModel.NextChoices, c => c.Kind == ReceiveNext.Borrow);
            // г) «Обменять»: получение собрано, выбор отдаваемого («Образец»), окно обмена – обмен записан.
            var picked = false;
            var exchangeEntries = 0;
            host.Shell.Answer = content =>
            {
                switch (content)
                {
                    case ManualExchangeViewModel m:
                        Assert.Equal(1, ++exchangeEntries); // Не зацикливаться при неожиданном возврате к получению.
                        m.GiveFields.First(f => f.Name == "Название").Value = "Гвоздь";
                        m.GiveFields.First(f => f.Name == "Количество").Value = "10";
                        m.Next = ReceiveNext.Exchange;
                        return m.TryCommit();
                    case ExchangeGivePickViewModel p:
                        picked = true;
                        p.Load();
                        var row = p.View!.Cast<System.Data.DataRowView>()
                            .First(r => r.Row.ItemArray.Any(v => v?.ToString()?.Trim() == "Образец"));
                        return p.RunSelectionAction(new[] { row });
                    case ExchangeOperationViewModel e:
                        Assert.Equal("Выполнить", e.CommitText);
                        // Ошибка записи должна завершать тест, а не бесконечно возвращать его к выбору.
                        Assert.True(e.TryCommit(), string.Join(" | ", host.Dialog.Messages));
                        return true;
                    default:
                        return false;
                }
            };
            Assert.True(menu.Run(null, Array.Empty<System.Data.DataRowView>(), blank: true), string.Join(" | ", host.Dialog.Messages));
            Assert.True(picked);
            var live = _db.Repo.GetObjectsInfo(_db.LiveObjectIds());
            Assert.Contains(live, i => i.Name.Trim() == "Гвоздь" && i.Amounts.Qty == 10);
            Assert.DoesNotContain(live, i => i.Name.Trim() == "Образец");
        });
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void Обмен_начисляет_работу_на_объекты_каждой_стороны(bool receiveFirst, bool back)
    {
        var wasShown = AL.Services.UserSettings.Current.ShowWorkTime;
        AL.Services.UserSettings.Current.ShowWorkTime = false;
        try
        {
            _db.Repo.EnsureSelfSubjectObject();
            Add("Доска", 3);
            var other = _db.AddSubject("Пётр");
            using var host = new MainHost(_db);
            UiThread.Run(() =>
            {
                var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
                var chooser = Chooser(host);
                var transfer = chooser.ExecutionActions.OfType<TransferObjectsViewModel>().Single();
                transfer.AdoptSubject(other, "Пётр");
                transfer.Load();
                var given = transfer.View!.Cast<System.Data.DataRowView>().Single(r => (string)r["Название"] == "Доска");
                var marker = _db.Repo.LastBlockId();
                var stages = new List<string>();
                ManualExchangeViewModel? savedReceive = null;
                ExchangeOperationViewModel? savedGive = null;
                ExchangeGivePickViewModel? savedPick = null;
                var backedThird = false;
                var backedFourth = false;
                host.Shell.Answer = content =>
                {
                    switch (content)
                    {
                        case ManualExchangeViewModel receive:
                            if (back && !receiveFirst && !backedThird) { backedThird = true; return false; }
                            if (savedReceive is not null)
                            {
                                Assert.Same(savedReceive, receive);
                                Assert.Equal("5", receive.Labour.Field.Value);
                            }
                            else stages.Add("получение");
                            savedReceive = receive;
                            AL.Services.UserSettings.Current.ShowWorkTime = true;
                            receive.RefreshWorkTime();
                            Assert.Contains(receive.Labour.Field, receive.FirstOpFields);
                            TemplateReplay.SetHours(receive.Labour.Field, 5d);
                            receive.GiveFields.First(f => f.Name == "Название").Value = "Гвоздь";
                            receive.GiveFields.First(f => f.Name == "Количество").Value = "10";
                            if (receiveFirst) receive.Next = ReceiveNext.Exchange;
                            return receive.TryCommit();
                        case ExchangeGivePickViewModel pick:
                            if (back && !backedThird) { backedThird = true; return false; }
                            if (savedPick is not null) Assert.Same(savedPick, pick);
                            savedPick = pick;
                            return pick.RunSelectionAction(new[] { given });
                        case ExchangeOperationViewModel give:
                            if (savedGive is not null)
                            {
                                Assert.Same(savedGive, give);
                                Assert.Equal("2", give.Labour.Field.Value);
                            }
                            else stages.Add("передача");
                            savedGive = give;
                            AL.Services.UserSettings.Current.ShowWorkTime = true;
                            give.RefreshWorkTime();
                            Assert.Contains(give.Labour.Field, give.FirstFields);
                            TemplateReplay.SetHours(give.Labour.Field, 2d);
                            if (back && receiveFirst && !backedFourth) { backedFourth = true; return false; }
                            Assert.Single(give.BeforeRows).FieldOf(Measures.Qty).Value = "1";
                            return give.TryCommit();
                        default:
                            return false;
                    }
                };

                var committed = receiveFirst
                    ? new ReceiveFlow(_db.Repo, state, host.Dialog, host.Shell).Run(other, "Пётр", Array.Empty<string>())
                    : new GiveFlow(chooser, _db.Repo, state, host.Dialog, host.Shell).Run(other, "Пётр", new[] { given });
                Assert.True(committed, string.Join(" | ", host.Dialog.Messages));
                Assert.Equal(receiveFirst ? new[] { "получение", "передача" } : new[] { "передача", "получение" }, stages);

                var sample = _db.Repo.GetTemplateSample(_db.Repo.MainOperationAfter(marker)!.Value)!;
                var transferred = Assert.Single(sample.Main.Expense);
                Assert.Equal("Доска", transferred.Name);
                Assert.Equal(2d, transferred.Labor.Consumed, 4);
                Assert.Equal(2d, sample.GivenLabourHours, 4);
                Assert.Equal(7d, sample.LabourHours, 4);
                Assert.Equal(2, One("Доска").Amounts.Qty);
                Assert.Equal(0d, One("Доска").Labor.Consumed, 4);
                // Труд переданной части переносится на полученное обычным правилом обмена.
                Assert.Equal(7d, One("Гвоздь").Labor.Consumed, 4);
            });
        }
        finally
        {
            AL.Services.UserSettings.Current.ShowWorkTime = wasShown;
        }
    }

    private static IReadOnlyList<System.Data.DataRowView> Sample(MainHost host)
    {
        var list = (CurrentObjectsViewModel)Chooser(host).Active;
        list.Load();
        return list.View!.Cast<System.Data.DataRowView>()
            .Where(r => r.Row.ItemArray.Any(v => v?.ToString()?.Trim() == "Образец")).ToList();
    }

    [Fact]
    public void д_Работа_выполнена_воздействие_выбранного_орудия()
    {
        _db.Repo.EnsureSelfSubjectObject();
        Add("Пила", 1);
        LabourTool.ObjectId = One("Пила").Id;

        Add("Доска", 2, work: 5d);
        Assert.Equal((5d, 0d), L("Доска"));
        Assert.Equal((0d, 5d), L("Пила"));        // орудие – пила: Ов += 5
        Assert.Equal((0d, 0d), L("Я сам"));      // текущий субъект не воздействовал

        // Без выбора – прежнее правило: орудие – текущий субъект.
        LabourTool.ObjectId = null;
        Add("Брус", 1, work: 2d);
        Assert.Equal((0d, 2d), L("Я сам"));
    }

    [Theory]
    [InlineData("3")]
    [InlineData("")]
    public void Добавление_новой_валюты_с_ценой_в_режиме_число_единица(string price)
        => UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            _db.Repo.AddMeasureUnit(Measures.Sum, "Новая валюта", "Новая валюта", 1d);
            var engine = host.Main.FindPage<AddObjectsViewModel>()!.Engine;
            engine.UnitInput = true;
            engine.Table.Load();
            MoneyObjectNotice.Init(_db.Repo, host.Dialog, host.Shell, engine.Table);
            var operation = engine.BuildOperationLevelFields();
            var fields = engine.BuildOperationFieldsFor(null);
            fields.Single(f => f.Name == "Название").Value = "Новые деньги";
            var unit = fields.Single(f => f.Name == "Единица измерения");
            unit.SelectedUnit = unit.UnitItems!.First(c => c.IsSelectable && c.Currency == "Новая валюта");
            Assert.DoesNotContain(fields, f => f.Name == "Валюта");
            Assert.Equal("Новая валюта", unit.SelectedUnit!.Currency);
            fields.Single(f => f.Name == "Число").Value = "10";
            fields.Single(f => f.Name == "Курс").Value = price;
            Assert.Equal(fields.IndexOf(unit) + 1, fields.FindIndex(f => f.Name == "Курс"));
            Assert.True(engine.CommitObjects(new[] { ((IReadOnlyList<FieldEntry>)fields, (System.Data.DataRowView?)null) }, operation),
                string.Join(" | ", host.Dialog.Messages));
            Assert.Equal("Новая валюта", _db.Repo.CurrencyOfObjectName("Новые деньги"));
            Assert.Equal(price.Length == 0 ? (decimal?)null : 3m, _db.Repo.GetCatalogPrices()["Новые деньги"]);
            Assert.Equal(10m, One("Новые деньги").Amounts.Sum);
            var shown = host.Shell.Shown;
            Assert.False(MoneyObjectNotice.Check());
            Assert.Equal(shown, host.Shell.Shown);
        });

    [Fact]
    public void Цена_меняет_подпись_на_курс_и_обратно()
        => UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var engine = host.Main.FindPage<AddObjectsViewModel>()!.Engine;
            engine.UnitInput = true;
            engine.Table.Load();
            var fields = engine.BuildOperationFieldsFor(null);
            var price = fields.Single(f => f.Name == "Цена");
            price.Value = "12";
            var unit = fields.Single(f => f.Name == "Единица измерения");
            var grid = new System.Windows.Controls.DataGrid();
            AL.Views.FieldTable.SetFields(grid, fields);
            var column = grid.Columns[fields.IndexOf(price)];
            unit.SelectedUnit = unit.UnitItems!.First(c => c.IsSelectable && c.Measure.IsMoney && !c.IsNewUnit);
            Assert.Equal("Курс", price.Name);
            Assert.Equal(AL.Services.Lang.Field("Курс"), column.Header);
            Assert.Equal("1", price.Value);
            Assert.True(price.IsReadOnly);
            unit.SelectedUnit = unit.UnitItems!.First(c => c.IsSelectable && c.Measure == Measures.Qty && !c.IsNewUnit);
            Assert.Equal("Цена", price.Name);
            Assert.Equal(AL.Services.Lang.Field("Цена"), column.Header);
            Assert.Empty(price.Value);
            Assert.False(price.IsReadOnly);
            var otherFields = engine.BuildOperationFieldsFor(null);
            AL.Views.FieldTable.SetFields(grid, otherFields);
            var otherUnit = otherFields.Single(f => f.Name == "Единица измерения");
            otherUnit.SelectedUnit = otherUnit.UnitItems!.First(c => c.IsSelectable && c.Measure.IsMoney && !c.IsNewUnit);
            Assert.Equal(AL.Services.Lang.Field("Курс"), column.Header);
            Assert.Equal("Цена", price.Name);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Смена_названия_денежного_объекта_меняет_подпись_цены(bool receiving)
        => UiThread.Run(() =>
        {
            Add("Товар", 1);
            var cash = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?>
                { ["Название"] = "Кошелёк", ["Валюта"] = "Рубли", ["Цена"] = 1m });
            _db.Repo.AddObjectsWithMerge(_db.Me, null, M,
                new[] { new ObjectAddData(cash, M, 0, null, 100m) }, NoValues, NoValues);
            using var host = new MainHost(_db);
            var engine = host.Main.FindPage<AddObjectsViewModel>()!.Engine;
            engine.UnitInput = false;
            engine.Table.Load();
            var other = _db.AddSubject("Пётр");
            IReadOnlyList<FieldEntry> fields = receiving
                ? new ManualExchangeViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                    host.Dialog, host.Shell, other, "Пётр", receive: true).GiveFields
                : engine.BuildOperationFieldsFor(null);
            var price = fields.Single(f => f.Name == "Цена");
            var name = fields.Single(f => f.Name == "Название");
            name.Value = "Кошелёк";
            if (!receiving) engine.ApplyNumericTypeForExisting(fields, name.Value);
            Assert.Equal("Курс", price.Name);
            name.Value = "Товар";
            if (!receiving) engine.ApplyNumericTypeForExisting(fields, name.Value);
            Assert.Equal("Цена", price.Name);
        });

    [Fact]
    public void Обмен_после_получения_предлагает_оплату_и_сохраняет_правку()
        => UiThread.Run(() =>
        {
            var settings = AL.Services.UserSettings.Current;
            var currency = settings.MainCurrency;
            var force = settings.ForceCostCalculation;
            try
            {
                settings.MainCurrency = "Рубли";
                settings.ForceCostCalculation = false;
                var cash = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?>
                { ["Название"] = "Кошелёк", ["Валюта"] = "Рубли", ["Цена"] = 1m });
                _db.Repo.AddObjectsWithMerge(_db.Me, null, M,
                    new[] { new ObjectAddData(cash, M, 0, null, 1000m) }, NoValues, NoValues);
                var other = _db.AddSubject("Пётр");
                using var host = new MainHost(_db);
                var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
                var transfer = Chooser(host).ExecutionActions.OfType<TransferObjectsViewModel>().Single();
                transfer.AdoptSubject(other, "Пётр");
                transfer.Load();
                var selected = transfer.View!.Cast<System.Data.DataRowView>().Single(r => (string)r["Название"] == "Кошелёк");
                var suggested = false;
                host.Shell.Answer = content =>
                {
                    switch (content)
                    {
                        case ManualExchangeViewModel receive:
                            receive.GiveFields.Single(f => f.Name == "Название").Value = "Товар";
                            receive.GiveFields.Single(f => f.Name == "Количество").Value = "2";
                            receive.GiveFields.Single(f => f.Name == "Цена").Value = "25";
                            receive.Next = ReceiveNext.Exchange;
                            return receive.TryCommit();
                        case ExchangeGivePickViewModel pick:
                            return pick.RunSelectionAction(new[] { selected });
                        case ExchangeOperationViewModel exchange:
                            var money = Assert.Single(exchange.BeforeRows);
                            Assert.Equal(50m, money.Taken.Sum);
                            suggested = true;
                            money.SumField.Value = "40";
                            return exchange.TryCommit();
                        default: return false;
                    }
                };
                Assert.True(new ReceiveFlow(_db.Repo, state, host.Dialog, host.Shell)
                    .Run(other, "Пётр", Array.Empty<string>()), string.Join(" | ", host.Dialog.Messages));
                Assert.True(suggested);
                Assert.Equal(960m, One("Кошелёк").Amounts.Sum);
                Assert.Equal(25m, _db.Repo.GetCatalogPrices()["Товар"]);
            }
            finally { settings.MainCurrency = currency; settings.ForceCostCalculation = force; }
        });

    [Theory]
    [InlineData("25.1234", "50.25")]
    [InlineData("25.1224", "50.24")]
    [InlineData("25", "50.00")]
    public void Обмен_после_получения_предлагает_денежную_сумму_с_двумя_знаками(string price, string expected)
        => UiThread.Run(() =>
        {
            var settings = AL.Services.UserSettings.Current;
            var currency = settings.MainCurrency;
            var force = settings.ForceCostCalculation;
            try
            {
                settings.MainCurrency = "Рубли";
                settings.ForceCostCalculation = false;
                var cash = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?>
                { ["Название"] = "Кошелёк", ["Валюта"] = "Рубли", ["Цена"] = 1m });
                _db.Repo.AddObjectsWithMerge(_db.Me, null, M,
                    new[] { new ObjectAddData(cash, M, 0, null, 1000m) }, NoValues, NoValues);
                var other = _db.AddSubject("Пётр");
                using var host = new MainHost(_db);
                var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
                var transfer = Chooser(host).ExecutionActions.OfType<TransferObjectsViewModel>().Single();
                transfer.AdoptSubject(other, "Пётр");
                transfer.Load();
                var selected = transfer.View!.Cast<System.Data.DataRowView>().Single(r => (string)r["Название"] == "Кошелёк");
                var suggested = false;
                host.Shell.Answer = content =>
                {
                    switch (content)
                    {
                        case ManualExchangeViewModel receive:
                            receive.GiveFields.Single(f => f.Name == "Название").Value = "Товар";
                            receive.GiveFields.Single(f => f.Name == "Количество").Value = "2";
                            receive.GiveFields.Single(f => f.Name == "Цена").Value = decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture).ToString(System.Globalization.CultureInfo.CurrentCulture);
                            receive.Next = ReceiveNext.Exchange;
                            return receive.TryCommit();
                        case ExchangeGivePickViewModel pick:
                            return pick.RunSelectionAction(new[] { selected });
                        case ExchangeOperationViewModel exchange:
                            var money = Assert.Single(exchange.BeforeRows);
                            Assert.Equal(expected.Replace(".", System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator), money.SumField.Value);
                            suggested = true;
                            return exchange.TryCommit();
                        default: return false;
                    }
                };
                Assert.True(new ReceiveFlow(_db.Repo, state, host.Dialog, host.Shell)
                    .Run(other, "Пётр", Array.Empty<string>()), string.Join(" | ", host.Dialog.Messages));
                Assert.True(suggested);
                Assert.Equal(1000m - decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), One("Кошелёк").Amounts.Sum);
                Assert.Equal(decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture), _db.Repo.GetCatalogPrices()["Товар"]);
            }
            finally { settings.MainCurrency = currency; settings.ForceCostCalculation = force; }
        });

    [Fact]
    public void Получение_проверяет_цену_в_форме_и_подставляет_последнюю()
        => UiThread.Run(() =>
        {
            var force = AL.Services.UserSettings.Current.ForceCostCalculation;
            try
            {
                AL.Services.UserSettings.Current.ForceCostCalculation = true;
                var other = _db.AddSubject("Пётр");
                var dialog = new MainHost.DialogStub();
                var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
                var vm = new ManualExchangeViewModel(_db.Repo, state, dialog, new MainHost.ShellStub(), other, "Пётр", receive: true);
                vm.Labour.Field.Value = "0";
                vm.GiveFields.Single(f => f.Name == "Название").Value = "Товар";
                vm.GiveFields.Single(f => f.Name == "Количество").Value = "2";
                Assert.False(vm.TryCommit());
                Assert.True(vm.GiveFields.Single(f => f.Name == "Цена").Invalid);
                Assert.Null(_db.Repo.FindId("Справочник объектов", "Название", "Товар"));
                vm.GiveFields.Single(f => f.Name == "Цена").Value = "25";
                Assert.True(vm.TryCommit(), string.Join(" | ", dialog.Messages));
                Assert.Equal(25m, _db.Repo.GetCatalogPrices()["Товар"]);
                var next = new ManualExchangeViewModel(_db.Repo, state, dialog, new MainHost.ShellStub(), other, "Пётр", receive: true);
                next.GiveFields.Single(f => f.Name == "Название").Value = "Товар";
                Assert.Equal("25", next.GiveFields.Single(f => f.Name == "Цена").Value);
                var transfer = new ManualExchangeViewModel(_db.Repo, state, dialog, new MainHost.ShellStub(), other, "Пётр", oneWay: true);
                Assert.DoesNotContain(transfer.GiveFields, f => f.Name is "Цена" or "Валюта");
                var borrow = new ManualExchangeViewModel(_db.Repo, state, dialog, new MainHost.ShellStub(), other, "Пётр", borrow: true);
                Assert.DoesNotContain(borrow.GiveFields, f => f.Name is "Цена" or "Валюта");
            }
            finally { AL.Services.UserSettings.Current.ForceCostCalculation = force; }
        });

    [Fact]
    public void Орудие_в_окне_добавления_действует_только_на_эту_запись()
        => UiThread.Run(() =>
        {
            Add("Пила", 1);
            Add("Рубанок", 1);
            using var host = new MainHost(_db);
            var chooser = Chooser(host);
            chooser.SetTool(One("Пила").Id, "Пила");
            var engine = host.Main.FindPage<AddObjectsViewModel>()!.Engine;
            engine.Table.Load();
            var show = AL.Services.UserSettings.Current.ShowWorkTime;
            AL.Services.UserSettings.Current.ShowWorkTime = true;
            try
            {
                var operation = engine.BuildOperationLevelFields();
                var fields = engine.BuildOperationFieldsFor(null);
                fields.Single(f => f.Name == engine.RequiredField).Value = "Доска";
                fields.Single(f => f.Name == Measures.Qty.Field).Value = "1";
                Assert.Equal("Пила", engine.Labour.Field.LabourToolName);
                engine.Labour.SetTool(One("Рубанок").Id, "Рубанок");
                engine.Labour.Field.Value = "5";
                Assert.True(engine.CommitObjects(new[] { ((IReadOnlyList<FieldEntry>)fields, (System.Data.DataRowView?)null) }, operation),
                    string.Join(" | ", host.Dialog.Messages));
                Assert.Equal((0d, 5d), L("Рубанок"));
                Assert.Equal((0d, 0d), L("Пила"));
                Assert.Equal("Пила", chooser.ToolName);
                Assert.Equal(One("Пила").Id, LabourTool.ObjectId);
            }
            finally
            {
                AL.Services.UserSettings.Current.ShowWorkTime = show;
            }
        });
}
