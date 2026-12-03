using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 451 – «6. ШАБЛОНЫ», ЭТАП 2: ПОВТОР ОПЕРАЦИЙ ПО ОБЪЕКТАМ (решения пользователя, 22.10.2026). «Повторить» подбирает исходные
/// (то же название и субъект, та же плановость, величины хватает; сперва то же место хранения, затем прочие по порядку ярлыков, в месте –
/// по методу выбытия) и открывает окно той же операции, заполненное образцом: взятое, названия и величины итогов, свойства, комментарий.
/// Не нашлось – «Отсутствуют необходимые исходные объекты.».
/// </summary>
[Collection("Настройки программы")]
public sealed partial class TemplateReplayTests : IDisposable
{
    private readonly TestBase _db = new();

    public TemplateReplayTests() => AppClock.UseSystemTime = true;

    public void Dispose() => _db.Dispose();

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private static DateTime Moment(int minutesAgo = 5)
    {
        var n = DateTime.Now.AddMinutes(-minutesAgo);
        return new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, 0);
    }

    private int Ref(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } found
            ? Convert.ToInt32(found)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, int qty, int minutesAgo = 10)
    {
        var m = Moment(minutesAgo);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(Ref(name), m, qty, null, null) }, NoValues, NoValues);
        return Live(name).OrderByDescending(i => i.Id).First().Id;
    }

    private List<MergeObjectInfo> Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name).ToList();

    private int Total(string name) => Live(name).Sum(i => i.Amounts.Qty ?? 0);

    /// <summary>Записать операцию и сохранить шаблон на её основную операцию (как поле «Сохранить как шаблон»).</summary>
    private void Template(string name, Action write)
    {
        var marker = _db.Repo.LastBlockId();
        write();
        _db.Repo.SaveTemplate(name, _db.Repo.MainOperationAfter(marker)!.Value);
    }

    /// <summary>Повторить шаблон через окно «Шаблоны»; окно выполнения – в <paramref name="window"/> (проверить и записать).</summary>
    private bool Repeat(MainHost host, string name, Func<object, bool?> window)
    {
        var ops = (OperationsViewModel)host.Main.Nodes[0];
        var page = ops.Templates;
        page.Reload();
        page.Selected = page.Rows.Single(r => r.Name == name);
        var firstWindow = true;
        host.Shell.Answer = content =>
        {
            if (firstWindow)
            {
                firstWindow = false;
                // Проверяется всеми сценариями повтора, в том числе обменом с двумя окнами.
                if (content is ExchangeOperationViewModel exchange) Assert.Empty(exchange.TemplateName);
                if (content is ManualExchangeViewModel manual) Assert.Empty(manual.TemplateName);
                if (content is DeleteOperationViewModel { GiveSwitch: { } give }) Assert.Empty(give.TemplateName);
            }
            return window(content);
        };
        var before = _db.Repo.LastBlockId();
        page.RepeatCommand.Execute(null);
        host.Shell.Answer = null;
        return _db.Repo.LastBlockId() > before;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Шаблон_получения_при_обмене_сохраняет_цены_всех_добавленных_объектов(bool unitInput)
        => UiThread.Run(() =>
        {
            var party = _db.AddSubject("Пётр");
            Add("Орех", 20);
            Ref("Груша");
            Template("Получение с ценами", () => _db.Repo.ReceiveObjects(_db.Me, party,
                new[] { new PlannedExchangeItem("Груша", Measures.Qty.Code, 1m) }, Side(Moment(3))));
            NumberUnitPreview.Enabled = unitInput;
            using var host = new MainHost(_db);
            var names = Enumerable.Range(0, 50).Select(i => i == 0 ? "Груша" : $"Новый предмет {i}").ToArray();
            Assert.True(Repeat(host, "Получение с ценами", content =>
            {
                switch (content)
                {
                    case ManualExchangeViewModel receive:
                    {
                        receive.IsFormMode = true;
                        var view = new AL.Views.ManualExchangeView { DataContext = receive };
                        var window = ReceiptWindow(view);
                        try
                        {
                            for (var i = 0; i < names.Length; i++)
                            {
                                if (i > 0)
                                {
                                    var previousPrice = receive.GiveFields.Single(f => f.FieldGroup == "actionPrice");
                                    InsertReceipt(view, window);
                                    Assert.Equal((99 + i).ToString(), previousPrice.Value);
                                }
                                receive.GiveFields.Single(f => f.Name == "Название").Value = names[i];
                                if (unitInput)
                                {
                                    var unit = receive.ShownGiveFields.Single(f => f.IsUnitPicker);
                                    unit.SelectedUnit = unit.UnitItems!.First(u => u.Unit?.Name == "штуки");
                                    receive.ShownGiveFields.Single(f => f.IsUnitNumber).Value = "1";
                                }
                                else receive.GiveFields.Single(f => f.Name == Measures.Qty.Field).Value = "1";
                                EditReceiptPrice(view, receive, (100 + i).ToString());
                            }
                            receive.Next = ReceiveNext.Exchange;
                            ((Button)view.FindName("OkButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            return receive.CollectedItems is not null;
                        }
                        finally { window.Close(); }
                    }
                    case ExchangeGivePickViewModel pick:
                        pick.Load();
                        return pick.RunSelectionAction(new[] { pick.View!.Cast<System.Data.DataRowView>()
                            .Single(r => r["Название"].ToString() == "Орех") });
                    case ExchangeOperationViewModel give:
                        return give.TryCommit();
                    default:
                        throw new InvalidOperationException(content.GetType().Name);
                }
            }), string.Join(" | ", host.Dialog.Messages));
            var prices = _db.Repo.GetCatalogPrices();
            for (var i = 0; i < names.Length; i++)
                Assert.True(prices.TryGetValue(names[i], out var price) && price == 100m + i,
                    $"{names[i]}: ожидалась цена {100 + i}, записана {price}");
        });

    private static Window ReceiptWindow(AL.Views.ManualExchangeView view)
    {
        var window = new Window { Content = view, Width = 1200, Height = 900, ShowInTaskbar = false,
            Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        UiThread.DoEvents();
        ((ManualExchangeViewModel)view.DataContext).OpenOnAfterTab();
        UiThread.DoEvents();
        return window;
    }

    private static void EditReceiptPrice(AL.Views.ManualExchangeView view, ManualExchangeViewModel vm, string value)
    {
        var price = vm.GiveFields.Single(f => f.FieldGroup == "actionPrice");
        var grid = (DataGrid)view.FindName("GiveGrid");
        grid.ScrollIntoView(price, grid.Columns[1]);
        grid.CurrentCell = new DataGridCellInfo(price, grid.Columns[1]);
        Assert.True(grid.BeginEdit());
        UiThread.DoEvents();
        var editor = UiThread.Find<TextBox>(grid).Single(t => ReferenceEquals(t.DataContext, price));
        editor.Focus();
        editor.Text = value;
    }

    private static void InsertReceipt(AL.Views.ManualExchangeView view, Window window)
    {
        var vm = Assert.IsType<ManualExchangeViewModel>(view.DataContext);
        var count = vm.RecordCount;
        Assert.True(view.TryAddRecord(Key.Insert, ModifierKeys.None));
        UiThread.DoEvents();
        Assert.Equal(count + 1, vm.RecordCount);
        Assert.Equal(count, vm.CurrentIndex);
    }

    [Theory]
    [InlineData("Ins", 3)]
    [InlineData("+", 3)]
    [InlineData("Первый", 0)]
    [InlineData("Предыдущий", 0)]
    [InlineData("Следующий", 2)]
    [InlineData("Последний", 2)]
    public void Форма_получения_сохраняет_введённую_цену_при_смене_объекта(string action, int expectedIndex)
        => UiThread.Run(() =>
        {
            var party = _db.AddSubject("Пётр");
            NumberUnitPreview.Enabled = true;
            var vm = new ManualExchangeViewModel(_db.Repo,
                new MainHost.StateStub { CurrentSubjectId = _db.Me }, new MainHost.DialogStub(),
                new MainHost.ShellStub(), party, "Пётр", receive: true) { ReceiveMenu = true };
            vm.IsFormMode = true;
            vm.AddRecordCommand.Execute(null);
            vm.AddRecordCommand.Execute(null);
            vm.CurrentIndex = 1;
            vm.GiveFields.Single(f => f.Name == "Название").Value = "Новый предмет";
            var view = new AL.Views.ManualExchangeView { DataContext = vm };
            var window = ReceiptWindow(view);
            try
            {
                var price = vm.GiveFields.Single(f => f.FieldGroup == "actionPrice");
                EditReceiptPrice(view, vm, "123");
                if (action == "Ins") InsertReceipt(view, window);
                else
                {
                    ICommand command = action switch
                    {
                        "+" => vm.AddRecordCommand,
                        "Первый" => vm.FirstRecordCommand,
                        "Предыдущий" => vm.PrevRecordCommand,
                        "Следующий" => vm.NextRecordCommand,
                        _ => vm.LastRecordCommand
                    };
                    var button = UiThread.Find<Button>(view).Single(b => ReferenceEquals(b.Command, command));
                    var peer = new System.Windows.Automation.Peers.ButtonAutomationPeer(button);
                    ((System.Windows.Automation.Provider.IInvokeProvider)peer.GetPattern(
                        System.Windows.Automation.Peers.PatternInterface.Invoke)).Invoke();
                    UiThread.DoEvents();
                }
                Assert.Equal(action is "Ins" or "+" ? 4 : 3, vm.RecordCount);
                Assert.Equal(expectedIndex, vm.CurrentIndex);
                Assert.Equal("123", price.Value);
            }
            finally { window.Close(); }
        });

    [Fact]
    public void а_Удалить_часть_повторяется_той_же_величиной()
    {
        var board = Add("Доска", 10);
        Template("Сжечь три доски", () => _db.Repo.DeleteObjectParts(new[] { new MergePartInput(board, false, 3, null, null) },
            Moment(3), Moment(3), "Сжёг", NoValues, NoValues));
        Assert.Equal(7, Total("Доска"));

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var written = Repeat(host, "Сжечь три доски", content =>
            {
                var vm = Assert.IsAssignableFrom<DeleteOperationViewModel>(content);
                var row = Assert.Single(vm.BeforeRows);
                Assert.Equal(3, row.TakenQty);
                Assert.Equal("Сжёг", vm.Fields.Single(f => f.Name == DeleteOperationViewModel.FComment).Value);
                // Тест 454: шаблона у «Удалить» будущим моментом нет (решение пользователя, 23.10.2026).
                Assert.True(vm.SavesTemplate);
                var op = vm.Fields.Single(f => f.Name == DeleteOperationViewModel.FOpTime);
                var was = op.Value;
                op.Value = AppClock.Now.AddDays(2).ToString(DeleteOperationViewModel.DateFormat);
                Assert.False(vm.SavesTemplate);
                op.Value = was;
                Assert.True(vm.SavesTemplate);
                return vm.TryCommit();
            });
            Assert.True(written);
        });

        Assert.Equal(4, Total("Доска"));
    }

    [Fact]
    public void Составной_повторяет_по_порядку_и_останавливается_при_отмене()
    {
        var board = Add("Доска", 20);
        Template("Три", () => _db.Repo.DeleteObjectParts(new[] { new MergePartInput(board, false, 3, null, null) },
            Moment(4), Moment(4), null, NoValues, NoValues));
        board = Live("Доска").Single().Id;
        Template("Две", () => _db.Repo.DeleteObjectParts(new[] { new MergePartInput(board, false, 2, null, null) },
            Moment(3), Moment(3), null, NoValues, NoValues));
        _db.Repo.SaveTemplate("Цепочка", 0, new[] { "Две", "Три", "Две" });

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var shown = new List<int?>();
            Assert.True(Repeat(host, "Цепочка", content =>
            {
                var vm = Assert.IsAssignableFrom<DeleteOperationViewModel>(content);
                shown.Add(Assert.Single(vm.BeforeRows).TakenQty);
                return shown.Count == 1 && vm.TryCommit();
            }));
            Assert.Equal(new int?[] { 2, 3 }, shown);

            shown.Clear();
            Assert.True(Repeat(host, "Цепочка", content =>
            {
                var vm = Assert.IsAssignableFrom<DeleteOperationViewModel>(content);
                shown.Add(Assert.Single(vm.BeforeRows).TakenQty);
                return vm.TryCommit();
            }));
            Assert.Equal(new int?[] { 2, 3, 2 }, shown);
        });

        Assert.Equal(6, Total("Доска"));
    }

    [Fact]
    public void Неизмененный_шаблон_добавления_сохраняет_прежний_образец()
    {
        Template("Мешки", () => Add("Мешок", 4));
        var original = _db.Repo.FindTemplate("Мешки")!;
        using var host = new MainHost(_db);
        TemplateSaving.Init(_db.Repo, host.Dialog);
        UiThread.Run(() =>
        {
            Assert.True(Repeat(host, "Мешки", content =>
            {
                var panel = Assert.IsType<AL.Views.TabbedAddPanel>(content);
                var window = new System.Windows.Window { Content = panel, Width = 1100, Height = 800,
                    Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
                try
                {
                    window.Show();
                    UiThread.DoEvents();
                    Assert.Empty(((AL.Views.TemplateSaveBox)panel.FindName("TemplateBox")).TemplateName);
                    var closed = host.Shell.Closed;
                    ((System.Windows.Controls.Button)panel.FindName("OkButton")).RaiseEvent(
                        new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    Assert.Empty(host.Dialog.Questions);
                    return host.Shell.Closed == closed + 1;
                }
                finally { window.Close(); }
            }));
        });
        Assert.Equal(original, _db.Repo.FindTemplate("Мешки"));
        Assert.Equal(8, Total("Мешок"));
        Assert.Empty(host.Dialog.Messages);
    }

    [Theory]
    [InlineData("без изменений", 0)]
    [InlineData("количество", 0)]
    [InlineData("комментарий", 0)]
    [InlineData("возврат значения", 0)]
    [InlineData("другое имя", 1)]
    public void Изменения_при_повторе_не_сохраняют_шаблон_без_явного_имени(string change, int questions)
    {
        var board = Add("Доска", 12);
        Template("Три доски", () => _db.Repo.DeleteObjectParts(new[] { new MergePartInput(board, false, 3, null, null) },
            Moment(3), Moment(3), null, NoValues, NoValues));
        var original = _db.Repo.FindTemplate("Три доски")!;
        _db.Repo.SaveTemplate("Другой", original.OperationId);
        using var host = new MainHost(_db);
        TemplateSaving.Init(_db.Repo, host.Dialog);
        host.Dialog.Answer = false;
        UiThread.Run(() =>
        {
            Assert.True(Repeat(host, "Три доски", content =>
            {
                var vm = Assert.IsAssignableFrom<DeleteOperationViewModel>(content);
                var view = new AL.Views.DeleteOperationView { DataContext = vm };
                var window = new System.Windows.Window { Content = view, Width = 1100, Height = 800,
                    ShowActivated = false, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual,
                    Left = -10000, Top = -10000 };
                try
                {
                    window.Show();
                    UiThread.DoEvents();
                    Assert.Empty(Assert.Single(UiThread.Find<AL.Views.TemplateSaveBox>(view)).TemplateName);
                    var row = Assert.Single(vm.BeforeRows);
                    if (change is "количество" or "возврат значения")
                        row.QtyField.Value = "4";
                    if (change == "возврат значения")
                        row.QtyField.Value = "3";
                    if (change == "комментарий")
                        vm.Fields.Single(f => f.Name == DeleteOperationViewModel.FComment).Value = "Другой комментарий";
                    if (change == "другое имя")
                        Assert.Single(UiThread.Find<AL.Views.TemplateSaveBox>(view)).TemplateName = "Другой";

                    var closed = host.Shell.Closed;
                    ((System.Windows.Controls.Button)view.FindName("OkButton")).RaiseEvent(
                        new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    return host.Shell.Closed == closed + 1;
                }
                finally
                {
                    window.Close();
                }
            }));
        });
        Assert.Equal(questions, host.Dialog.Questions.Count);
        Assert.Equal(original, _db.Repo.FindTemplate("Три доски"));
        Assert.Equal(change == "количество" ? 5 : 6, Total("Доска"));
    }

    [Fact]
    public void б_Собрать_итог_и_взятое_по_образцу()
    {
        var leg = Add("Ножка", 8);
        var top = Add("Столешница", 2);
        Ref("Стол");
        Template("Собрать стол", () => _db.Repo.MergeObjectParts(
            new[] { new MergePartInput(leg, false, 4, null, null), new MergePartInput(top, false, 1, null, null) },
            Moment(3), Moment(3), "Стол", new Dictionary<string, object?>(), "Собрал", NoValues, NoValues, NoValues, newQty: 1));
        Assert.Equal(4, Total("Ножка"));

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var written = Repeat(host, "Собрать стол", content =>
            {
                var vm = Assert.IsType<MergeOperationViewModel>(content);
                Assert.Equal(new[] { 4, 1 }, vm.BeforeRows.Select(r => r.TakenQty ?? 0).OrderByDescending(q => q));
                Assert.Equal("Стол", vm.Fields.Single(f => f.Name == MergeOperationViewModel.FName).Value);
                Assert.Equal(1, vm.ActiveTab);   // тест 454: по шаблону – на «Станет» (решение пользователя, 23.10.2026)
                return vm.TryCommit();
            });
            Assert.True(written);
        });

        Assert.Equal(0, Total("Ножка"));
        Assert.Equal(0, Total("Столешница"));
        Assert.Equal(2, Total("Стол"));
    }

    [Fact]
    public void в_Не_хватает_исходных_сообщение()
    {
        var paint = Add("Краска", 6);
        Template("Пять банок", () => _db.Repo.DeleteObjectParts(new[] { new MergePartInput(paint, false, 5, null, null) },
            Moment(3), Moment(3), null, NoValues, NoValues));

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var shown = 0;
            Assert.False(Repeat(host, "Пять банок", _ => { shown++; return false; }));
            Assert.Equal(0, shown);
            Assert.Contains(TemplateReplay.MissingSources, host.Dialog.Messages);
        });
    }

    [Fact]
    public void г_Сперва_то_же_место_затем_прочие()
    {
        var stockHeap = Add("Гвоздь", 5, minutesAgo: 20);
        _db.Repo.AddStoragePlace("Склад", null);
        _db.Repo.MoveWholeObjects(new[] { stockHeap }, "Склад", Moment(18), null, NoValues, NoValues, NoValues);
        stockHeap = Live("Гвоздь").Single().Id;   // перемещённый – новая версия

        // Куча в основном месте – с тёзкой на складе не соединяется (место – свойство).
        var mainHeap = Add("Гвоздь", 5, minutesAgo: 15);

        var heaps = Live("Гвоздь");
        Assert.Equal(2, heaps.Count);

        Template("Два гвоздя со склада", () => _db.Repo.DeleteObjectParts(new[] { new MergePartInput(stockHeap, false, 2, null, null) },
            Moment(3), Moment(3), null, NoValues, NoValues));
        var sample = _db.Repo.GetTemplateSample(_db.Repo.FindTemplate("Два гвоздя со склада")!.OperationId)!;
        var source = Assert.Single(sample.Sources);
        Assert.Equal("Склад", source.Origin.Place);
        Assert.Equal(2, source.Taken.Qty);

        // Остаток на складе (3) – в том же месте: он и выбран, хотя куча в основном месте старше.
        var match = _db.Repo.FindTemplateSources(sample)!;
        var chosen = Assert.Single(match.Pairs).ObjectId;
        Assert.Equal("Склад", _db.Repo.GetObjectPlaces(new[] { chosen })[chosen]);

        // На складе меньше, чем нужно, – из основного места.
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(chosen, false, 2, null, null) }, Moment(1), Moment(1), null, NoValues, NoValues);
        var other = Assert.Single(_db.Repo.FindTemplateSources(sample)!.Pairs).ObjectId;
        Assert.Equal(mainHeap, other);
    }

    [Fact]
    public void д_Изменить_название_и_величина_станет()
    {
        var beam = Add("Брус", 3);
        Ref("Скамья");
        Template("Брус в скамьи", () => _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(beam, 2, null, null, "Скамья") },
            Moment(3), Moment(3), null, NoValues, NoValues, NoValues));
        Add("Брус", 3, minutesAgo: 2);

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var written = Repeat(host, "Брус в скамьи", content =>
            {
                var vm = Assert.IsType<ModifyOperationViewModel>(content);
                Assert.Equal(3, Assert.Single(vm.BeforeRows).TakenQty);
                var after = Assert.Single(vm.AfterRows);
                Assert.Equal("Скамья", after.NameField.Value);
                Assert.Equal("2", after.FieldOf(Measures.Qty).Value);
                return vm.TryCommit();
            });
            Assert.True(written);
        });

        Assert.Equal(0, Total("Брус"));
        Assert.Equal(4, Total("Скамья"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void е_Добавить_окно_с_названиями_и_числами(bool tableMode)
    {
        UserSettings.Current.NumberUnitMode = true;
        Template("Мука", () =>
        {
            var m = Moment(3);
            _db.Repo.AddObjectsWithMerge(_db.Me, "Купил", m, new[] { new ObjectAddData(Ref("Мешок"), m, 4, null, null) }, NoValues, NoValues);
        });

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            AL.Views.TabbedAddPanel? panel = null;
            Repeat(host, "Мука", content =>
            {
                panel = content as AL.Views.TabbedAddPanel;
                Assert.NotNull(panel);
                ((AL.Views.ViewModeBox)panel.FindName("ModeToggle")).IsForm = !tableMode;
                var window = new System.Windows.Window { Content = panel, Width = 1000, Height = 700,
                    Left = -10000, Top = -10000, ShowInTaskbar = false };
                try
                {
                    window.Show(); UiThread.DoEvents();
                    var grid = (System.Windows.Controls.DataGrid)panel.FindName(tableMode ? "RecordTable" : "RecordGrid");
                    if (tableMode) Assert.Equal("Число", Lang.Ru(grid.CurrentCell.Column.Header as string));
                    else Assert.True(Assert.IsType<FieldEntry>(grid.CurrentCell.Item).IsUnitNumber);
                }
                finally { window.Close(); }
                return false;
            });

            Assert.NotNull(panel);
            var fields = Assert.Single(panel!.Records).Fields;
            Assert.Equal("Мешок", fields.Single(f => f.Name == "Название").Value);
            Assert.Equal("4", fields.Single(f => f.IsUnitNumber).Value);
        });
    }

    private int AddMass(string name, double mass, int minutesAgo = 10)
    {
        var m = Moment(minutesAgo);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(Ref(name), m, null, mass, null) }, NoValues, NoValues);
        return Live(name).OrderByDescending(i => i.Id).First().Id;
    }

    [Fact]
    public void з_Разделить_части_по_образцу()
    {
        var chair = Add("Стул", 5);
        Template("Отделить два стула", () => _db.Repo.SplitObjectElementary(chair,
            new[] { new SplitPartInput("Стул 2", 2, null, null), new SplitPartInput("Стул", 3, null, null) },
            Moment(3), Moment(3), null, NoValues, NoValues, NoValues, byCount: true));
        Assert.Equal(3, Total("Стул"));

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            Assert.True(Repeat(host, "Отделить два стула", content =>
            {
                var vm = Assert.IsType<SplitOperationViewModel>(content);
                Assert.Equal(new[] { "Стул 2", "Стул" }, vm.Parts.Select(p => p.NameField.Value));
                Assert.Equal("2", vm.Parts[0].FieldOf(Measures.Qty).Value);
                return vm.TryCommit();
            }));
        });

        Assert.Equal(4, Total("Стул 2"));
        Assert.Equal(1, Total("Стул"));
    }

    [Theory]
    [InlineData(1)] // масса
    [InlineData(2)] // номинал
    [InlineData(3)] // объём
    [InlineData(4)] // длина
    [InlineData(5)] // площадь
    public void Разрезание_повторяет_величину_части_на_меньшем_остатке(int measureCode)
    {
        var measure = Measures.ByCodeOrNull(measureCode)!;
        var name = measure.IsMoney ? "Евро" : "Материал";
        var partName = name + " отдельно";
        const string templateName = "Отделить часть";
        var at = Moment(10);
        var reference = Ref(name);
        Ref(partName);
        if (measure.IsMoney)
        {
            _db.Repo.SetObjectCurrency(name, "EUR");
            _db.Repo.SetObjectCurrency(partName, "EUR");
        }

        _db.Repo.AddObjectsWithMerge(_db.Me, null, at,
            new[] { new ObjectAddData(reference, at, null, null, null, Values: Amounts.Single(measure, 2900m)) },
            NoValues, NoValues);
        var original = Assert.Single(Live(name)).Id;
        Template(templateName, () => _db.Repo.SplitObjectElementary(original,
            new[] { SplitPartInput.Of(partName, Amounts.Single(measure, 1000m)),
                SplitPartInput.Of(name, Amounts.Single(measure, 1900m)) },
            Moment(3), Moment(3), null, NoValues, NoValues, NoValues));

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            Assert.True(Repeat(host, templateName, content =>
            {
                var vm = Assert.IsType<SplitOperationViewModel>(content);
                Assert.Equal(1000m, decimal.Parse(vm.Parts[0].FieldOf(measure).Value!));
                Assert.Equal(900m, decimal.Parse(vm.Parts[1].FieldOf(measure).Value!));
                return vm.TryCommit();
            }), string.Join(Environment.NewLine, host.Dialog.Messages));
        });

        Assert.Equal(900m, Assert.Single(Live(name)).Amounts.Value(measure));
        var saved = _db.Repo.FindTemplate(templateName)!;
        Assert.Null(_db.Repo.FindTemplateSources(_db.Repo.GetTemplateSample(saved.OperationId)!));
    }

    [Fact]
    public void и_Сплавить_название_и_масса_итога()
    {
        var copper = AddMass("Медь", 3);
        var tin = AddMass("Олово", 1);
        Ref("Бронза");
        Template("Бронза", () => _db.Repo.MergeObjectParts(
            new[] { new MergePartInput(copper, false, null, 1.5, null), new MergePartInput(tin, false, null, 0.5, null) },
            Moment(3), Moment(3), "Бронза", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: true, newMass: 2));

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            Assert.True(Repeat(host, "Бронза", content =>
            {
                var vm = Assert.IsType<MergeOperationViewModel>(content);
                Assert.Equal("Бронза", vm.Fields.Single(f => f.Name == MergeOperationViewModel.FName).Value);
                Assert.Equal("2", vm.Fields.Single(f => f.Name == Measures.Mass.Field).Value);
                return vm.TryCommit();
            }));
        });

        Assert.Equal(4d, Live("Бронза").Sum(i => i.Amounts.Mass ?? 0));
        Assert.Equal(0d, Live("Медь").Sum(i => i.Amounts.Mass ?? 0), 4);
        Assert.Equal(0d, Live("Олово").Sum(i => i.Amounts.Mass ?? 0), 4);
    }

    [Fact]
    public void к_Потребить_тем_же_потребителем()
    {
        var bread = Add("Хлеб", 4);
        Template("Съесть хлеб", () => _db.Repo.ConsumeObjects(_db.Me, new[] { new MergePartInput(bread, false, 1, null, null) },
            Moment(3), Moment(3), null, NoValues, NoValues));

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            Assert.True(Repeat(host, "Съесть хлеб", content =>
            {
                var vm = Assert.IsType<ConsumeOperationViewModel>(content);
                Assert.NotNull(vm.GiveSwitch);
                Assert.Contains(GiveKind.Transfer, vm.GiveSwitch.Choices);
                Assert.Equal(1, Assert.Single(vm.BeforeRows).TakenQty);
                return vm.TryCommit();
            }));
        });

        Assert.Equal(2, Total("Хлеб"));
    }

    [Fact]
    public void л_Передать_тому_же_контрагенту()
    {
        var petr = _db.AddSubject("Пётр");
        var nut = Add("Орех", 10);
        var side = new ExchangeSideInput(Moment(3), Moment(3), "Продал", NoValues, NoValues, NoValues);
        Template("Орехи Петру", () => _db.Repo.ExchangeObjects(_db.Me, petr, new[] { new MergePartInput(nut, false, 3, null, null) },
            Array.Empty<MergePartInput>(), side, side, 11));
        Assert.Equal(7, Total("Орех"));

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            Assert.True(Repeat(host, "Орехи Петру", content =>
            {
                var vm = Assert.IsType<ExchangeOperationViewModel>(content);
                Assert.NotNull(vm.GiveSwitch);
                Assert.Contains(GiveKind.Exchange, vm.GiveSwitch.Choices);
                Assert.Equal(3, Assert.Single(vm.BeforeRows).TakenQty);
                return vm.TryCommit();
            }));
        });

        Assert.Equal(4, Total("Орех"));
    }

    [Fact]
    public void м_Переместить_в_то_же_место()
    {
        _db.Repo.AddStoragePlace("Склад", null);
        var box = Add("Ящик", 4);
        Template("Ящики на склад", () => _db.Repo.MoveObjects(new[] { new ModifyObjectInput(box, 4, null, null) }, "Склад",
            Moment(3), Moment(3), null, NoValues, NoValues, NoValues));
        var moved = Live("Ящик").Single().Id;
        Assert.Equal("Склад", _db.Repo.GetObjectPlaces(new[] { moved })[moved]);
        Add("Ящик", 2, minutesAgo: 4);   // в основном месте – мало
        Add("Ящик", 4, minutesAgo: 2);   // соединяется с прежними двумя – 6, хватает

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            Assert.True(Repeat(host, "Ящики на склад", content =>
            {
                var vm = Assert.IsType<ModifyOperationViewModel>(content);
                Assert.Equal(4, Assert.Single(vm.BeforeRows).TakenQty);   // из основного места – там же, где у образца
                return vm.TryCommit();
            }));
        });

        // Взят из основного места (там же, где исходный образца), не со склада: на складе 8, в основном – 2.
        var places = _db.Repo.GetObjectPlaces(Live("Ящик").Select(i => i.Id).ToList());
        Assert.Equal(8, Live("Ящик").Where(i => places[i.Id] == "Склад").Sum(i => i.Amounts.Qty ?? 0));
        Assert.Equal(2, Live("Ящик").Where(i => places[i.Id] == string.Empty).Sum(i => i.Amounts.Qty ?? 0));
    }

    [Fact]
    public void н_Будущим_моментом_тот_же_срок_от_регистрации()
    {
        var oil = Add("Масло", 6);
        var reg = Moment(3);
        Template("Списать масло через два дня", () => _db.Repo.DeleteObjectParts(new[] { new MergePartInput(oil, false, 2, null, null) },
            reg, reg.AddDays(2), null, NoValues, NoValues));
        var sample = _db.Repo.GetTemplateSample(_db.Repo.FindTemplate("Списать масло через два дня")!.OperationId)!;
        Assert.NotNull(sample.FutureOffset);
        Assert.InRange(sample.FutureOffset!.Value.TotalHours, 47.9, 48.1);

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            Repeat(host, "Списать масло через два дня", content =>
            {
                // Будущее «Удалить» исходного не расходует (пишется отрицательный плановый) – повтор идёт плановым выбытием по названию.
                var vm = Assert.IsType<ManualDepartureViewModel>(content);
                Assert.Equal("Масло", vm.ObjectFields.Single(f => f.Name == "Название").Value);
                Assert.Equal("-2", vm.ObjectFields.Single(f => f.Name == Measures.Qty.Field).Value);   // плановое выбытие – минусом
                var text = vm.Fields.Single(f => f.Name == ManualDepartureViewModel.FOpTime).Value;
                var at = DateTime.ParseExact(text!, ManualDepartureViewModel.DateFormat, System.Globalization.CultureInfo.CurrentCulture);
                Assert.InRange((at - AppClock.Now).TotalHours, 47.5, 48.5);
                Assert.False(vm.SavesTemplate);   // тест 454: будущим моментом шаблона нет
                return false;
            });
        });
    }

    // ==================== ЭТАП 3 (тест 452) ====================

    private ExchangeSideInput Side(DateTime at, string? comment = null) => new(at, at, comment, NoValues, NoValues, NoValues);

    [Theory]
    [InlineData(ReceiveNext.Receive)]
    [InlineData(ReceiveNext.Exchange)]
    public void о_Тест452_Получить_по_названиям_от_того_же(ReceiveNext previousChoice)
    {
        using var choice = new TestViewMode("Execution.ReceiveChoice", (int)previousChoice);
        var petr = _db.AddSubject("Пётр");
        Ref("Яблоко");
        Template("Яблоки от Петра", () => _db.Repo.ReceiveObjects(_db.Me, petr,
            new[] { new PlannedExchangeItem("Яблоко", Measures.Qty.Code, 5m) }, Side(Moment(3), "Купил")));
        Assert.Equal(5, Total("Яблоко"));

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            Assert.True(Repeat(host, "Яблоки от Петра", content =>
            {
                var vm = Assert.IsType<ManualExchangeViewModel>(content);
                Assert.Equal("Яблоко", vm.GiveFields.Single(f => f.Name == "Название").Value);
                Assert.Equal("5", vm.GiveFields.Single(f => f.Name == Measures.Qty.Field).Value);
                Assert.Equal("Купил", vm.GiveOpFields.Single(f => f.Name == "Комментарий").Value);
                Assert.True(vm.ShowsReceiveMenu);
                Assert.Equal(ReceiveNext.Receive, vm.Next);
                return vm.TryCommit();
            }));
        });

        Assert.Equal(10, Total("Яблоко"));
    }

    [Fact]
    public void Плановый_шаблон_удаления_сохраняет_пустое_свойство_расхода()
        => UiThread.Run(() =>
        {
            var key = OperationDefaults.Key(14, "Расходы");
            var existed = UserSettings.Current.OperationDefaults.TryGetValue(key, out var previous);
            try
            {
                UserSettings.SetDefault(key, "Умолчание удаления");
                var oil = Add("Масло", 6);
                var at = Moment(3);
                Template("Плановое удаление", () => _db.Repo.DeleteObjectParts(
                    new[] { new MergePartInput(oil, false, 2, null, null) }, at, at.AddDays(2), null, NoValues, NoValues));
                using var host = new MainHost(_db);
                Assert.False(Repeat(host, "Плановое удаление", content =>
                {
                    var vm = Assert.IsType<ManualDepartureViewModel>(content);
                    Assert.Empty(vm.Fields.Single(f => f.Name == "Расходы").Value);
                    return false;
                }));
            }
            finally
            {
                if (existed) UserSettings.SetDefault(key, previous);
                else UserSettings.Current.OperationDefaults.Remove(key);
            }
        });

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Односторонний_шаблон_при_обмене_сохраняет_умолчания_новой_фазы(bool receiptFirst, bool emptyOriginal)
        => UiThread.Run(() =>
        {
            var expense = _db.Repo.GetPhaseFields(true).Single(f => f.Name == "Расходы");
            var income = _db.Repo.GetPhaseFields(false).Single(f => f.Name == "Доходы");
            var keys = new[] { OperationDefaults.Key(11, expense.Name), OperationDefaults.Key(12, expense.Name),
                OperationDefaults.Key(22, income.Name), OperationDefaults.Key(11, "Комментарий"),
                OperationDefaults.Key(22, "Комментарий") };
            var previous = keys.ToDictionary(k => k, k => UserSettings.Current.OperationDefaults.TryGetValue(k, out var v) ? v : null);
            try
            {
                foreach (var key in keys.Take(3))
                    UserSettings.SetDefault(key, key == keys[2] ? "Доходы по умолчанию" : "Расходы по умолчанию");
                UserSettings.SetDefault(keys[3], "[Передали]");
                UserSettings.SetDefault(keys[4], "[Получили]");
                var party = _db.AddSubject("Пётр");
                var nut = Add("Орех", 10);
                Ref("Груша");
                var original = emptyOriginal ? "" : "Значение из шаблона";
                var fieldId = receiptFirst ? income.Id : expense.Id;
                var values = new[] { new PhaseValueData(fieldId, original) };
                var at = Moment(3);
                var side = new ExchangeSideInput(at, at, "Шаблон", receiptFirst ? NoValues : values,
                    receiptFirst ? values : NoValues, NoValues);
                Template("Односторонний", () =>
                {
                    if (receiptFirst)
                        _db.Repo.ReceiveObjects(_db.Me, party,
                            new[] { new PlannedExchangeItem("Груша", Measures.Qty.Code, 1m) }, side);
                    else
                        _db.Repo.ExchangeObjects(_db.Me, party, new[] { new MergePartInput(nut, false, 1, null, null) },
                            Array.Empty<MergePartInput>(), side, side, 11);
                });
                using var host = new MainHost(_db);
                var shown = 0;
                var marker = _db.Repo.LastBlockId();
                Assert.True(Repeat(host, "Односторонний", content =>
                {
                    shown++;
                    switch (content)
                    {
                        case ExchangeGivePickViewModel pick:
                            pick.Load();
                            return pick.RunSelectionAction(new[] { pick.View!.Cast<System.Data.DataRowView>()
                                .Single(r => r["Название"].ToString() == "Орех") });
                        case ExchangeOperationViewModel give:
                            Assert.Equal(receiptFirst ? "[Передали]" : "Шаблон",
                                give.Fields.Single(f => f.Name == "Комментарий").Value);
                            Assert.Equal(receiptFirst ? "Расходы по умолчанию" : original,
                                give.Fields.Single(f => f.SourceFieldId == expense.Id && f.FieldGroup == "phaseExpense").Value);
                            if (!receiptFirst) give.ChooseGive(GiveKind.Exchange);
                            return give.TryCommit();
                        case ManualExchangeViewModel receive:
                            Assert.Equal(receiptFirst ? "Шаблон" : "[Получили]",
                                receive.GiveOpFields.Single(f => f.Name == "Комментарий").Value);
                            Assert.Equal(receiptFirst ? original : "Доходы по умолчанию",
                                receive.GiveOpFields.Single(f => f.SourceFieldId == income.Id && f.FieldGroup == "phaseIncome").Value);
                            if (receiptFirst)
                                receive.Next = ReceiveNext.Exchange;
                            else
                            {
                                receive.GiveFields.Single(f => f.Name == "Название").Value = "Груша";
                                receive.GiveFields.Single(f => f.Name == Measures.Qty.Field).Value = "1";
                            }
                            return receive.TryCommit();
                        default:
                            throw new InvalidOperationException(content.GetType().Name);
                    }
                }), string.Join(" | ", host.Dialog.Messages));
                Assert.Equal(receiptFirst ? 3 : 2, shown);
                var saved = _db.Repo.GetTemplateSample(_db.Repo.MainOperationAfter(marker)!.Value)!;
                Assert.Equal(12, saved.Action);
                Assert.Equal(receiptFirst ? "[Передали]" : "Шаблон",
                    saved.Operations.Single(o => o.Expense.Count > 0).Comment);
                Assert.Equal(receiptFirst ? "Шаблон" : "[Получили]",
                    saved.Operations.Single(o => o.Income.Count > 0).Comment);
                Assert.Equal(receiptFirst ? "Расходы по умолчанию" : original,
                    saved.Operations.Single(o => o.Expense.Count > 0).ExpenseValues.GetValueOrDefault(expense.Id, ""));
                Assert.Equal(receiptFirst ? original : "Доходы по умолчанию",
                    saved.Operations.Single(o => o.Income.Count > 0).IncomeValues.GetValueOrDefault(income.Id, ""));
            }
            finally
            {
                foreach (var (key, value) in previous)
                    if (value is null) UserSettings.Current.OperationDefaults.Remove(key);
                    else UserSettings.SetDefault(key, value);
            }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void п_Тест452_Обменять_с_чужим_обе_половины(bool receiptFirst)
    {
        var petr = _db.AddSubject("Пётр");
        var nut = Add("Орех", 10);
        Ref("Груша");
        using var host = new MainHost(_db);
        TemplateSaving.Init(_db.Repo, host.Dialog);
        var original = TemplateSaving.Begin("Орехи на груши");
        _db.Repo.ExchangeWithoutSync(_db.Me, petr,
            new[] { new MergePartInput(nut, false, 3, null, null) }, Side(Moment(3)),
            new[] { new PlannedExchangeItem("Груша", Measures.Qty.Code, 2m) }, Side(Moment(3)));
        original.Complete(exchangeReceiptFirst: receiptFirst);
        Assert.Equal(7, Total("Орех"));
        Assert.Equal(2, Total("Груша"));

        UiThread.Run(() =>
        {
            const string newTemplate = "Повтор обмена";

            bool Submit(System.Windows.Controls.UserControl view, object model, Action<System.Windows.Controls.TextBox> check, bool back = false)
            {
                view.DataContext = model;
                var window = new System.Windows.Window
                {
                    Content = view, Width = 1100, Height = 800, ShowActivated = false,
                    WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000
                };
                window.Show();
                try
                {
                    UiThread.DoEvents();
                    var objects = UiThread.Find<System.Windows.Controls.TabControl>(view).First();
                    Assert.Equal(model is ManualExchangeViewModel ? 1 : 0, objects.SelectedIndex);
                    var box = Assert.Single(UiThread.Find<AL.Views.TemplateSaveBox>(view));
                    var combo = Assert.IsType<System.Windows.Controls.ComboBox>(box.Children[1]);
                    Assert.Contains("Орехи на груши", combo.Items.Cast<string>());
                    check(Assert.IsType<System.Windows.Controls.TextBox>(combo.Template.FindName("PART_EditableTextBox", combo)));
                    var closed = host.Shell.Closed;
                    var button = back
                        ? UiThread.Find<System.Windows.Controls.Button>(view).Single(b => AL.Services.Lang.Ru(b.Content as string) == "Назад")
                        : (System.Windows.Controls.Button)view.FindName("OkButton");
                    button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    Assert.Equal(closed + 1, host.Shell.Closed);
                    return !back;
                }
                finally
                {
                    window.Close();
                }
            }

            var windows = new List<object>();
            Assert.True(Repeat(host, "Орехи на груши", content =>
            {
                windows.Add(content);
                var back = windows.Count == 1;
                Assert.Null(_db.Repo.FindTemplate(newTemplate));
                void Name(System.Windows.Controls.TextBox box)
                {
                    if (back)
                    {
                        Assert.Empty(box.Text);
                        box.Text = newTemplate;
                    }
                    else
                    {
                        Assert.Equal(newTemplate, box.Text);
                    }
                }

                switch (content)
                {
                    case ExchangeOperationViewModel give:
                        Assert.Equal(3, Assert.Single(give.BeforeRows).TakenQty);
                        return Submit(new AL.Views.ExchangeOperationView(), give, Name, back);
                    case ManualExchangeViewModel receive:
                        Assert.Equal("Груша", receive.GiveFields.Single(f => f.Name == "Название").Value);
                        Assert.Equal("2", receive.GiveFields.Single(f => f.Name == Measures.Qty.Field).Value);
                        return Submit(new AL.Views.ManualExchangeView(), receive, Name, back);
                    default:
                        return false;
                }
            }));
            Assert.Equal(3, windows.Count);
            Assert.Equal(receiptFirst, windows[1] is ManualExchangeViewModel);
            Assert.Same(windows[0], windows[2]);
            var saved = Assert.IsType<OperationTemplate>(_db.Repo.FindTemplate(newTemplate));
            var sample = _db.Repo.GetTemplateSample(saved.OperationId)!;
            Assert.Equal(12, sample.Action);
            Assert.Equal(receiptFirst, sample.ExchangeReceiptFirst);

            var shown = 0;
            Assert.False(Repeat(host, newTemplate, content =>
            {
                shown++;
                return content is ManualExchangeViewModel receive
                    ? Submit(new AL.Views.ManualExchangeView(), receive, _ => { }, back: true)
                    : Submit(new AL.Views.ExchangeOperationView(), content, _ => { }, back: true);
            }));
            Assert.Equal(2, shown);

            shown = 0;
            Assert.True(Repeat(host, newTemplate, content =>
            {
                shown++;
                return content is ManualExchangeViewModel receive
                    ? Submit(new AL.Views.ManualExchangeView(), receive, _ => { })
                    : Submit(new AL.Views.ExchangeOperationView(), content, _ => { });
            }));
            Assert.Equal(1, shown);
        });

        Assert.Equal(1, Total("Орех"));
        Assert.Equal(6, Total("Груша"));
    }

    [Fact]
    public void р_Тест452_Дать_в_долг_со_сроком_возврата()
    {
        var petr = _db.AddSubject("Пётр");
        var saw = Add("Пила", 2);
        var reg = Moment(3);
        Template("Пилу Петру", () => _db.Repo.LendObjects(_db.Me, petr, new[] { new MergePartInput(saw, false, 1, null, null) },
            new[] { new PlannedExchangeItem("Пила", Measures.Qty.Code, 1m) }, Side(reg), Side(reg.AddDays(3)), transferPlanned: false));
        Assert.Equal(1, Live("Пила").Where(i => !i.Planned).Sum(i => i.Amounts.Qty ?? 0));
        var sample = _db.Repo.GetTemplateSample(_db.Repo.FindTemplate("Пилу Петру")!.OperationId)!;
        Assert.Equal(13, sample.Action);
        Assert.InRange(sample.LatestOffset!.Value.TotalHours, 70, 74);   // возврат пишет служебная операция

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            Repeat(host, "Пилу Петру", content =>
            {
                var vm = Assert.IsType<LendOperationViewModel>(content);
                Assert.Equal(1, Assert.Single(vm.BeforeRows).TakenQty);
                var back = vm.CounterpartyFields.Single(f => f.Name == ExchangeOperationViewModel.FOpTime).Value;
                var at = DateTime.ParseExact(back!, ExchangeOperationViewModel.DateFormat, System.Globalization.CultureInfo.CurrentCulture);
                Assert.InRange((at - AppClock.Now).TotalHours, 70, 74);
                return false;
            });
        });
    }

    [Fact]
    public void с_Тест452_Взять_в_долг()
    {
        var petr = _db.AddSubject("Пётр");
        Ref("Лестница");
        var reg = Moment(3);
        Template("Лестницу у Петра", () => _db.Repo.BorrowObjects(_db.Me, petr,
            new[] { new PlannedExchangeItem("Лестница", Measures.Qty.Code, 1m) }, Side(reg),
            new[] { new PlannedExchangeItem("Лестница", Measures.Qty.Code, 1m) }, Side(reg.AddDays(2))));

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            Assert.True(Repeat(host, "Лестницу у Петра", content =>
            {
                var vm = Assert.IsType<ManualExchangeViewModel>(content);
                Assert.Equal("Лестница", vm.GiveFields.Single(f => f.Name == "Название").Value);
                return vm.TryCommit();
            }));
        });

        Assert.Equal(2, Live("Лестница").Where(i => !i.Planned).Sum(i => i.Amounts.Qty ?? 0));
    }

    [Fact]
    public void т_Тест452_Разобрать_та_же_часть()
    {
        Add("Ножка", 8);
        Add("Столешница", 2);
        Ref("Стол");
        var legs = Live("Ножка").Single().Id;
        var tops = Live("Столешница").Single().Id;
        _db.Repo.MergeObjectParts(new[] { new MergePartInput(legs, false, 4, null, null), new MergePartInput(tops, false, 1, null, null) },
            Moment(8), Moment(8), "Стол", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues, newQty: 1);
        _db.Repo.MergeObjectParts(new[] { new MergePartInput(Live("Ножка").Single().Id, true, null, null, null),
                new MergePartInput(Live("Столешница").Single().Id, true, null, null, null) },
            Moment(7), Moment(7), "Стол", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues, newQty: 1);
        // Два стола соединились бы в кучу; разобрать – один стол: отделяем второй.
        var heap = Live("Стол").Single().Id;
        Ref("Стол 2");
        _db.Repo.SplitObjectElementary(heap, new[] { new SplitPartInput("Стол 2", 1, null, null), new SplitPartInput("Стол", 1, null, null) },
            Moment(6), Moment(6), null, NoValues, NoValues, NoValues, byCount: true);

        var first = Live("Стол").Single().Id;
        var tree = _db.Repo.GetComposition(first, 12)!;
        var index = tree.Children.ToList().FindIndex(c => c.Name == "Столешница");
        Template("Снять столешницу", () => _db.Repo.DisassembleObject(first,
            new[] { new DisassemblePartInput(new[] { index }, "Столешница", 0m) }, "Остов", 0m, Moment(3), Moment(3), "Снял",
            NoValues, NoValues, NoValues));
        Assert.Equal(1, Total("Столешница"));

        // Второму столу возвращаем название «Стол» (шаблон ищет «Стол»).
        _db.Repo.ModifyObjects(new[] { new ModifyObjectInput(Live("Стол 2").Single().Id, 1, null, null, "Стол") },
            Moment(2), Moment(2), null, NoValues, NoValues, NoValues);

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var written = false;
            Repeat(host, "Снять столешницу", content =>
            {
                switch (content)
                {
                    case DisassemblePartsViewModel parts:
                        Assert.Equal("Столешница", Assert.Single(parts.Chosen).Name);
                        parts.PickCommand.Execute(null);
                        return written;
                    case DisassembleOperationViewModel op:
                        Assert.Contains(op.AfterRows, r => r.NameField.Value == "Столешница");
                        Assert.Equal("Снял", op.Fields.Single(f => f.Name == DisassembleOperationViewModel.FComment).Value);
                        written = op.TryCommit();
                        return written;
                    default:
                        return false;
                }
            });
            Assert.True(written, string.Join(" | ", host.Dialog.Messages));
        });

        Assert.Equal(2, Total("Столешница"));
    }

    [Fact]
    public void у_Тест452_Разложить_те_же_вещества()
    {
        AddMass("Медь", 3);
        AddMass("Олово", 1);
        Ref("Бронза");
        _db.Repo.MergeObjectParts(new[] { new MergePartInput(Live("Медь").Single().Id, true, null, null, null),
                new MergePartInput(Live("Олово").Single().Id, true, null, null, null) },
            Moment(8), Moment(8), "Бронза", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues, mix: true, newMass: 4);
        var bronze = Live("Бронза").Single().Id;
        Template("Медь из бронзы", () => _db.Repo.DecomposeObject(bronze,
            new[]
            {
                new DecomposePartInput(Ref("Медь"), "Медь", 3d, null, Chosen: true),
                new DecomposePartInput(Ref("Олово"), "Олово", 1d, null, Chosen: false)
            },
            new MergePartInput(bronze, WholeObject: true, null, null, null), null, Moment(3), Moment(3), null, NoValues, NoValues, NoValues));
        Assert.Equal(3d, Live("Медь").Sum(i => i.Amounts.Mass ?? 0), 3);

        // Вторая бронза – той же плавкой.
        _db.Repo.MergeObjectParts(new[] { new MergePartInput(Live("Медь").Single().Id, true, null, null, null),
                new MergePartInput(Live("Олово").Single().Id, true, null, null, null) },
            Moment(1), Moment(1), "Бронза", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues, mix: true, newMass: 4);

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var written = false;
            Repeat(host, "Медь из бронзы", content =>
            {
                switch (content)
                {
                    case DecomposeSelectViewModel select:
                        Assert.Contains(select.Chosen, p => p.Name.Trim() == "Медь");
                        select.PickCommand.Execute(null);
                        return written;
                    case DecomposeOperationViewModel op:
                        written = op.TryCommit();
                        return written;
                    default:
                        return false;
                }
            });
            Assert.True(written);
        });

        Assert.Equal(3d, Live("Медь").Sum(i => i.Amounts.Mass ?? 0), 3);
        Assert.Empty(Live("Бронза"));
    }

    [Fact]
    public void ф_Тест452_Выполнить_работу_орудие_предмет_часы()
    {
        using var reserve = TestBase.Reserve(false);
        var saw = Add("Ножовка", 1);
        var board = Add("Брусок", 3);
        var at = Moment(3);
        Template("Пилить", () => _db.Repo.PerformWork(new WorkDoneInput(_db.Me, new[] { new WorkToolInput(saw, 2d) }, new[] { board },
            Array.Empty<WorkPayment>(), Side(at, "Пилил"), at), new[] { 1d }));
        var sample = _db.Repo.GetTemplateSample(_db.Repo.FindTemplate("Пилить")!.OperationId)!;
        Assert.Equal(AccessReferenceRepository.DoWorkAction, sample.Action);
        Assert.Equal(2d, DoWorkTemplate.Hours(sample), 3);
        Assert.Single(sample.Sources, DoWorkTemplate.IsTool);
        Assert.Single(sample.Sources, DoWorkTemplate.IsTarget);

        var consumedBefore = _db.Repo.GetLabors(new[] { Live("Брусок").Single().Id }).Values.Single().Consumed;

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var written = false;
            Repeat(host, "Пилить", content =>
            {
                switch (content)
                {
                    case WorkTargetsViewModel targets:
                        var ids = Assert.IsAssignableFrom<IReadOnlyList<int>>(targets.PendingChosen);
                        Assert.Equal(new[] { Live("Брусок").Single().Id }, ids);
                        var rows = targets.ProbeTable(ids)!.DefaultView.Cast<System.Data.DataRowView>().ToList();
                        return targets.RunSelectionAction(rows) && written;
                    case DoWorkOperationViewModel op:
                        written = op.TryCommit();
                        return written;
                    default:
                        return false;
                }
            });
            Assert.True(written);
        });

        var consumedAfter = _db.Repo.GetLabors(new[] { Live("Брусок").Single().Id }).Values.Single().Consumed;
        Assert.Equal(2d, consumedAfter - consumedBefore, 3);
    }

    [Fact]
    public void ж_Образец_взятое_сквозь_служебное_изъятие()
    {
        var sugar = Add("Сахар", 10);
        Template("Две пачки", () => _db.Repo.DeleteObjectParts(new[] { new MergePartInput(sugar, false, 2, null, null) },
            Moment(3), Moment(3), "x", NoValues, NoValues));
        var sample = _db.Repo.GetTemplateSample(_db.Repo.FindTemplate("Две пачки")!.OperationId)!;
        Assert.Equal(14, sample.Action);
        var source = Assert.Single(sample.Sources);
        Assert.Equal(sugar, source.Origin.Id);
        Assert.Equal(10, source.Origin.Amounts.Qty);
        Assert.Equal(2, source.Taken.Qty);
        Assert.Equal("X", sample.Main.Comment);
        Assert.Null(sample.FutureOffset);
    }
}
