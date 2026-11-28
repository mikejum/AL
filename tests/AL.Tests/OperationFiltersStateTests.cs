using System.Data;
using AL.Data;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 231 (решения пользователя, 12.10.2026):
/// а) отборы «Операций»: «Дейст.» – действия нынешнего меню, «Передать»/«Получить» и «Дать в долг»/«Взять в долг» порознь, без
///    прежних «Рабочее время», «Выплатить зарплату», «Начислить амортизацию»; «№» – глаголами («Сплавить», «Расплавить» …);
/// б) получение и взятие в долг пишут свои действия блока (23, 24), а не 11 и 13;
/// в) отчётная иерархия: под «Операциями» – «№» (словарь отбора «№»); значение у передачи – по стороне движения;
/// г) «Изменить» – строка «Место хранения» в «Станет», смена одного места – изменение;
/// д) примечание под деревом «Свойств» – тёмным текстом (на светлом фоне светлый текст темы был не виден).
/// </summary>
[Collection("Настройки программы")]
public sealed class OperationFiltersStateTests : IDisposable
{
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private readonly TestBase _db = new();

    [Fact]
    public void Действия_фильтруются_по_блоку_включая_неизвестные()
    {
        var blocks = new Dictionary<int, int?>();
        foreach (var action in new int?[] { 6, 7, 13, 24, null, 99 })
        {
            Add("Объект " + (action?.ToString() ?? "пусто"), 1);
            var block = Convert.ToInt32(_db.Repo.Query("SELECT MAX([ID]) FROM [Операционные блоки]", Array.Empty<object?>()).Rows[0][0]);
            using var conn = new System.Data.OleDb.OleDbConnection(_db.ConnectionString);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"UPDATE [Операционные блоки] SET [Действие] = {action?.ToString() ?? "NULL"} WHERE [ID] = {block}";
            cmd.ExecuteNonQuery();
            blocks[block] = action;
        }
        var vm = new CurrentOperationsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub());
        Assert.Equal("6. Сплавить/Смешать", vm.ActionNumbers.Single(c => c.Number == 6).Caption);
        Assert.Equal("7. Расплавить", vm.ActionNumbers.Single(c => c.Number == 7).Caption);
        Assert.Equal("— Не определено", vm.ActionNumbers.Single(c => c.Number == 0).Caption);
        foreach (var action in new[] { 6, 7, 13, 24, 0 })
        {
            vm.FilterAction = action;
            var shown = vm.View!.Cast<DataRowView>().Select(r => Convert.ToInt32(r["Блок"])).ToHashSet();
            foreach (var (block, code) in blocks)
                Assert.Equal(action == 0 ? code is null or 99 : code == action, shown.Contains(block));
        }
        vm.ResetFiltersCommand.Execute(null);
        Assert.Null(vm.FilterAction);
        Assert.All(blocks.Keys, block => Assert.Contains(vm.View!.Cast<DataRowView>(), r => Convert.ToInt32(r["Блок"]) == block));
        Assert.Equal(new[] { 6 }, OperationAction.CodesOf(6));
        Assert.Equal(new[] { 7 }, OperationAction.CodesOf(7));
    }


    [Fact]
    public void Большой_журнал_сохраняет_порядок_и_свойства_операций()
    {
        const string fieldName = "Проверка журнала";
        const int count = 8192;
        var fieldId = _db.Repo.InsertReturningId("Поля операции",
            new Dictionary<string, object?> { ["Название поля"] = fieldName, ["Порядок"] = 100 });
        MainHost.SeedObject(_db);
        using (var conn = new System.Data.OleDb.OleDbConnection(_db.ConnectionString))
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO [Операции] ([Блок], [Номер операции], [Создание], [Инициатор]) " +
                $"SELECT [Блок], [Номер операции], [Создание], {_db.Me} FROM [Операции]";
            for (var size = 1; size < count; size *= 2)
            {
                cmd.ExecuteNonQuery();
            }

            cmd.CommandText = "INSERT INTO [Значения операции] ([Операция], [Поле], [Значение]) " +
                $"SELECT [ID], {fieldId}, 'Свойство' FROM [Операции]";
            cmd.ExecuteNonQuery();
        }

        var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
        var vm = new CurrentOperationsViewModel(_db.Repo, state, new MainHost.DialogStub(), new MainHost.ShellStub());
        vm.DemandLoad();
        vm.Load();
        var view = Assert.IsType<DataView>(vm.View);
        Assert.Equal(count, view.Count);
        var previousId = int.MaxValue;
        foreach (DataRowView row in view)
        {
            var id = Convert.ToInt32(row["ID"]);
            Assert.True(id < previousId);
            Assert.Equal("Свойство", row[fieldName]);
            Assert.Equal(false, row[CurrentOperationsViewModel.UndoStatusColumn]);
            previousId = id;
        }
    }
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public void Dispose() => _db.Dispose();

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, int qty, string? place = null)
    {
        var moment = Moment();
        _db.Repo.StageDefaultPlace(place);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null, 0d) }, NoValues, NoValues);
        _db.Repo.StageDefaultPlace(null);
        return _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name).Max(i => i.Id);
    }

    private int BlockActionOfObject(int objectId)
    {
        var t = _db.Repo.Query(
            "SELECT b.[Действие] FROM ((([Группы] AS g INNER JOIN [Фаза] AS f ON g.[Фаза] = f.[ID]) "
            + "INNER JOIN [Операции] AS o ON f.[Операция] = o.[ID]) INNER JOIN [Операционные блоки] AS b ON o.[Блок] = b.[ID]) "
            + "WHERE g.[Объект] = ? AND f.[Расход] = False", new object?[] { objectId });
        return Convert.ToInt32(t.Rows[0][0]);
    }

    [Fact]
    public void Детализация_передачи_указывает_исполнителя_без_имени_контрагента()
    {
        var item = Add("Доска", 3);
        // Обе стороны ведут учёт в этой базе: у внешнего получателя приходной фазы здесь нет.
        var recipient = _db.AddSubject("Пётр", own: true);
        var moment = Moment();
        _db.Repo.ExchangeObjects(_db.Me, recipient, new[] { new MergePartInput(item, true, null, null, null) },
            Array.Empty<MergePartInput>(), moment, moment, null, NoValues, NoValues, NoValues);
        var transfer = _db.Repo.Query("SELECT [ID] FROM [Операции] WHERE [Номер операции] = 11", Array.Empty<object?>());
        var id = Convert.ToInt32(Assert.Single(transfer.Rows.Cast<DataRow>())[0]);

        string Title(int subject, string name)
        {
            var state = new MainHost.StateStub { CurrentSubjectId = subject, CurrentSubjectName = name };
            var detail = new CorrectionDetailViewModel(_db.Repo, state, new MainHost.DialogStub(), new MainHost.ShellStub(), id);
            Assert.True(detail.Load());
            var partyCaption = subject == _db.Me ? "Получатель" : "Отправитель";
            var partyName = _db.Repo.GetSubjectById(subject == _db.Me ? recipient : _db.Me)!.Value.Name;
            var party = Assert.Single(detail.Breakdown!.OperationView!.Cast<DataRowView>(), row => row["Поле"]?.ToString() == partyCaption);
            Assert.Equal(partyName, party["Значение"]);
            Assert.DoesNotContain("«", detail.HeaderText);
            return detail.HeaderText;
        }

        Assert.Contains("Передать, исполнитель Субъект", Title(_db.Me, "Я сам"));
        var received = Title(recipient, "Пётр");
        Assert.StartsWith("2. Детализация: Получить,", received);
        Assert.EndsWith(", исполнитель Контрагент", received);

        using (var connection = new System.Data.OleDb.OleDbConnection(_db.ConnectionString))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = $"UPDATE [Операции] SET [Создание] = 1 WHERE [ID] = {id}";
            Assert.Equal(1, command.ExecuteNonQuery());
        }
        Assert.Equal(1, _db.Repo.GetOperationKind(id)?.Creation);
        Assert.Contains("Передать, исполнитель Система", Title(_db.Me, "Я сам"));
        Assert.EndsWith(", исполнитель Система", Title(recipient, "Пётр"));
    }

    /// <summary>
    /// ТЕСТ 420: все операции видны по умолчанию; служебные отбираются фильтром «Тип» (28.11.2026).
    /// </summary>
    [Fact]
    public void Тест420_все_операции_и_фильтр_типа()
    {
        var reference = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Образец" });
        for (var i = 0; i < 2; i++)   // второе – авто-соединение (служебная операция)
        {
            var n = DateTime.Now.AddMinutes(-5 + i);
            var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, n.Second);
            _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(reference, m, 1, null, null) },
                Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
        }

        var state = new MainHost.StateStub { CurrentSubjectId = _db.Me, ShowServiceRecords = false };
        var vm = new CurrentOperationsViewModel(_db.Repo, state, new MainHost.DialogStub(), new MainHost.ShellStub());
        vm.Load();
        var all = vm.View!.Count;
        vm.FilterKind = 0;
        var manual = vm.View!.Count;
        Assert.True(all > manual);
        vm.FilterKind = 1;
        Assert.Equal(all - manual, vm.View!.Count);
        vm.FilterKind = null;
        Assert.Equal(all, vm.View!.Count);

        var dir = AppContext.BaseDirectory;
        while (dir is not null && !System.IO.File.Exists(System.IO.Path.Combine(dir, "src", "AL", "AL.csproj")))
        {
            dir = System.IO.Path.GetDirectoryName(dir);
        }

        var views = System.IO.Path.Combine(dir!, "src", "AL", "Views");
        Assert.DoesNotContain("ShowServiceRecords", System.IO.File.ReadAllText(System.IO.Path.Combine(views, "SystemParametersView.xaml")));
        Assert.DoesNotContain("ShowServiceOperations", System.IO.File.ReadAllText(System.IO.Path.Combine(views, "CurrentOperationsView.xaml")));
    }

    [Fact]
    public void а_Отборы_операций_по_текущему_состоянию()
    {
        var vm = new CurrentOperationsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub());

        Assert.Null(vm.FilterUndo);
        Assert.Equal(new bool?[] { null, false, true }, vm.UndoChoices.Select(c => c.Value));

        var numbers = vm.OperationNumbers.Skip(1).ToDictionary(c => c.Number!.Value, c => c.Name);
        Assert.Equal("Сплавить", numbers[6]);
        Assert.Equal("Расплавить", numbers[7]);
        Assert.Equal("Передать", numbers[11]);
        Assert.Equal("Получить", numbers[22]);
        Assert.Equal("Отработать", numbers[15]);
        Assert.Equal("Потребить", numbers[33]);
        Assert.DoesNotContain(vm.OperationNumbers, c => c.Name is "Плавка" or "Расплавка" or "Добавление" or "Передача");
        Assert.DoesNotContain(12, numbers.Keys);   // всякая сделка – операция 11
    }

    [Fact]
    public void б_Получить_и_Взять_в_долг_пишут_свои_действия()
    {
        var petr = _db.AddSubject("Пётр");
        var m = Moment();
        _db.Repo.ReceiveObjects(_db.Me, petr, new[] { new PlannedExchangeItem("Доска", 0, 3m) },
            new ExchangeSideInput(m, m, null, NoValues, NoValues, NoValues));
        var board = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Доска").Id;
        Assert.Equal(OperationAction.Receive, BlockActionOfObject(board));
        Assert.Equal("Получить", OperationAction.NameOf(OperationAction.Receive));

        var b = Moment();
        _db.Repo.BorrowObjects(_db.Me, petr, new[] { new PlannedExchangeItem("Брус", 0, 2m) },
            new ExchangeSideInput(b, b, null, NoValues, NoValues, NoValues),
            new[] { new PlannedExchangeItem("Брус", 0, 2m) },
            new ExchangeSideInput(b, b.AddDays(10), null, NoValues, NoValues, NoValues));
        var beam = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Брус" && !i.Planned).Id;
        Assert.Equal(OperationAction.Borrow, BlockActionOfObject(beam));
        Assert.Equal("Взять в долг", OperationAction.NameOf(OperationAction.Borrow));
        Assert.Equal("Передать", OperationAction.NameOf(11));
        Assert.Equal("Дать в долг", OperationAction.NameOf(13));
    }

    [Fact]
    public void в_Номер_операции_в_отчётной_иерархии()
    {
        // Словарь – тот же, что у отбора «№».
        Assert.Equal(OperationNumber.Values, _db.Repo.GetCharacteristicValues("Операция", OperationNumber.Field));

        var petr = _db.AddSubject("Пётр");
        Add("Гвоздь", 5);
        var m = Moment();
        _db.Repo.ReceiveObjects(_db.Me, petr, new[] { new PlannedExchangeItem("Доска", 0, 3m) },
            new ExchangeSideInput(m, m, null, NoValues, NoValues, NoValues));

        var byName = new CharacteristicKey("Объект", "Название");
        var number = new CharacteristicKey("Операция", OperationNumber.Field);
        var action = new CharacteristicKey("Операция", OperationAction.Field);
        var data = _db.Repo.GetBalanceData(new[] { _db.Me }, _t0.AddDays(1), new[] { byName, number, action }, planned: null);
        var rows = data.Rows.Cast<DataRow>()
            .Select(r => (Name: r[CharacteristicKey.ColumnKey("Объект", "Название")]?.ToString()?.Trim(),
                No: r[OperationNumber.Field]?.ToString(), Act: r[OperationAction.Field]?.ToString()))
            .Distinct().ToList();
        // ТЕСТ 371 (решение пользователя, 19.10.2026): «№» – собственный номер операции в Системе и название.
        Assert.Contains(("Гвоздь", "1. Добавить", "Добавить"), rows);
        Assert.Contains(("Доска", "22. Получить", "Получить"), rows);   // приход по передаче 11 – «22. Получить»
        Assert.Equal("11. Передать", OperationNumber.NameOf(11, expense: true));
        Assert.Contains("33. Потребить", OperationNumber.Values);
        Assert.Contains("34. Начислить труд", OperationNumber.Values);
    }

    /// <summary>
    /// ТЕСТ 371 (замечание пользователя, 19.10.2026): служебные комментарии, писавшиеся мимо «Умолчаний» («Субъектный объект», резервирование),
    /// – случаи «Умолчаний» с заводскими текстами; объект-человек заводится с текстом случая.
    /// </summary>
    [Fact]
    public void д_Служебные_случаи_вне_Умолчаний()
    {
        foreach (var (number, kase) in new[] { (1, AccessReferenceRepository.SubjectObjectCase), (9, "Резервирование"), (9, "Снятие резерва"),
                     (3, "Разделение при резервировании"), (4, "Разделение при резервировании"),
                     (3, "Разделение основания при резервировании"), (4, "Разделение основания при резервировании") })
        {
            Assert.StartsWith("[Авто.", AL.Services.OperationDefaults.ServiceFallback(number, kase));
        }

        var key = AL.Services.OperationDefaults.ServiceKey(1, AccessReferenceRepository.SubjectObjectCase);
        var had = AL.Services.UserSettings.HasDefault(key);
        var was = had ? AL.Services.UserSettings.GetDefault(key) : null;
        AL.Services.UserSettings.SetDefault(key, "[Свой текст Т371]");
        try
        {
            var worker = _db.AddSubject("Иван Т371", SubjectSide.WorkerTab);
            _db.Repo.EnsureSubjectObject(worker, _t0);
            using var conn = new System.Data.OleDb.OleDbConnection(_db.ConnectionString);
            conn.Open();
            using var cmd = new System.Data.OleDb.OleDbCommand("SELECT COUNT(*) FROM [Операции] WHERE [Комментарий] = ?", conn);
            cmd.Parameters.AddWithValue("?", "[Свой текст Т371]");
            Assert.Equal(1, Convert.ToInt32(cmd.ExecuteScalar()));
        }
        finally
        {
            if (had)
            {
                AL.Services.UserSettings.SetDefault(key, was!);
            }
            else
            {
                AL.Services.UserSettings.ClearDefault(key);
            }
        }
    }

    [Fact]
    public void г_Изменить_место_хранения()
    {
        Add("Шуруп", 1, "Склад");
        var src = Add("Гвоздь", 5);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var state = host.Services.GetService(typeof(AL.Services.IAppState)) as AL.Services.IAppState
                        ?? throw new InvalidOperationException();
            var editor = new ModifyOperationViewModel(_db.Repo, state, host.Dialog, host.Shell, new[] { src });
            Assert.True(editor.Load(), string.Join(" | ", host.Dialog.Messages));
            var place = editor.AfterRows.Single().CatalogProps.FirstOrDefault(f => f.Name == ObjectStorage.DefaultColumn);
            Assert.NotNull(place);
            Assert.False(place!.IsReadOnly);
            Assert.Equal(_db.Repo.MainStorageName, place.Value);   // место исходного

            // Сменили одно место – изменение состоялось.
            place.Value = "Склад";
            Assert.True(editor.TryCommit(), string.Join(" | ", host.Dialog.Messages));
        });

        var live = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Гвоздь");
        Assert.Equal("Склад", _db.Repo.GetObjectPlaces(new[] { live.Id })[live.Id]);
    }

    [Fact]
    public void д_Примечание_под_деревом_Свойств_видно()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var settings = (SettingsViewModel)host.Main.Nodes[2];
            host.Main.Navigate(settings.Properties);
            var cc = new System.Windows.Controls.ContentControl { Content = settings.Properties };
            var win = new System.Windows.Window
            {
                Width = 1400, Height = 900, Left = -3000, Top = 0, ShowInTaskbar = false,
                WindowStyle = System.Windows.WindowStyle.None, Content = cc
            };
            win.Show();
            try
            {
                for (var i = 0; i < 8; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                var legend = UiThread.Find<System.Windows.Controls.TextBlock>(cc).Single(t => t.Name == "TreeLegend");
                Assert.True(legend.IsVisible);
                var c = ((System.Windows.Media.SolidColorBrush)legend.Foreground).Color;
                Assert.True(c.R + c.G + c.B < 3 * 128, $"текст примечания светлый ({c}) – на светлом фоне не виден");
            }
            finally
            {
                win.Close();
            }
        });
    }

    /// <summary>В раскрытом списке «Отмена» показаны подписи состояний.</summary>
    [Fact]
    public void е_Тест341_пункты_отборов_строкой()
    {
        var vm = new CurrentOperationsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub());
        Assert.Equal("Все", vm.UndoChoices[0].Text);
        Assert.Equal("Без отмены", vm.UndoChoices[1].Text);
        Assert.Equal("Отмена или исправление", vm.UndoChoices[^1].Text);
        Assert.Equal("Все", vm.OperationNumbers[0].Caption);
        Assert.Equal("11. Передать", vm.OperationNumbers.Single(c => c.Number == 11).Caption);

        UiThread.Run(() =>
        {
            var view = new AL.Views.CurrentOperationsView { DataContext = vm };
            var win = new System.Windows.Window
            {
                Width = 1400, Height = 900, Left = -3000, Top = 0, ShowInTaskbar = false,
                WindowStyle = System.Windows.WindowStyle.None, Content = view
            };
            win.Show();
            try
            {
                for (var i = 0; i < 6; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                var box = UiThread.Find<System.Windows.Controls.ComboBox>(view).First(b => ReferenceEquals(b.ItemsSource, vm.UndoChoices));
                box.IsDropDownOpen = true;
                for (var i = 0; i < 6; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                var item = (System.Windows.Controls.ComboBoxItem)box.ItemContainerGenerator.ContainerFromIndex(1);
                var shown = UiThread.Find<System.Windows.Controls.TextBlock>(item).Where(t => t.IsVisible).Select(t => t.Text).ToList();
                Assert.Equal(new[] { vm.UndoChoices[1].Text }, shown);
                box.IsDropDownOpen = false;
            }
            finally
            {
                win.Close();
            }
        });
    }
}
