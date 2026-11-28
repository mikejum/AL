using System.Globalization;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 255 (решения пользователя, 14.10.2026): «Остатки и обороты», вкладка «Отношения»:
/// а), б) с 19.10.2026 – тест 373 (партнёры по трудовой связи; прежде – сам объект воздействия, в оборотах только Ов/Пв);
/// в) ссылочное поле «Свойств объектов» («Хозяин**») – словарь «Свободно»/«Связано» в дереве;
/// г) «Статья баланса» по Пв и Ов: работавший орудием (Ов > 0) – «Орудия труда», получивший Пв после поступления – «Предметы
///    труда», Пв лишь при поступлении («Работа выполнена» в «Добавить») – «Запасы».
/// </summary>
[Collection("Настройки программы")]
public sealed class LaborRelationsTests : IDisposable
{
    private readonly TestBase _db = new();
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private static readonly DateTime M = new(2026, 1, 1, 10, 0, 0);

    public LaborRelationsTests() => _db.Repo.EnsureSelfSubjectObject();

    public void Dispose() => _db.Dispose();

    private int Ref(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } f
            ? Convert.ToInt32(f)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private MergeObjectInfo One(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == name);

    private static decimal Number(IReadOnlyDictionary<string, string> cells, string key)
    {
        Assert.True(cells.TryGetValue(key, out var text), key + " нет; ячейки: " + string.Join("; ", cells.Select(kv => kv.Key + "=" + kv.Value)));
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0m;
        }

        Assert.True(decimal.TryParse(text.Replace(" ", string.Empty).Replace(" ", string.Empty), NumberStyles.Number, CultureInfo.CurrentCulture, out var v),
            key + "=" + text + "; ячейки: " + string.Join("; ", cells.Select(kv => kv.Key + "=" + kv.Value)));
        return v;
    }

    /// <summary>«Стул» – «Выполнить работу»: «Я сам» 4 ч, работник «Иван» 2 ч, вещь «Молоток» 1 ч; «Табурет» добавлен с «Работой выполнена» 3 ч.</summary>
    private void Work()
    {
        var worker = _db.AddSubject("Иван", SubjectSide.WorkerTab);
        _db.Repo.EnsureSubjectObject(worker, M);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref("Стул"), M, 1, null, null) }, NoValues, NoValues);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref("Молоток"), M, 1, null, null) }, NoValues, NoValues);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, M,
            new[] { new ObjectAddData(Ref("Табурет"), M, 1, null, null, WorkTime: 3d) }, NoValues, NoValues);
        var at = AppClock.Now.AddMinutes(-1);
        _db.Repo.PerformWork(new WorkDoneInput(_db.Me,
                new[] { new WorkToolInput(One("Я сам").Id, 4d), new WorkToolInput(One("Иван").Id, 2d), new WorkToolInput(One("Молоток").Id, 1d) },
                new[] { One("Стул").Id }, Array.Empty<WorkPayment>(), new ExchangeSideInput(at, at, null, NoValues, NoValues, NoValues), at),
            new[] { 7d });
    }

    private BalanceReportViewModel Report(CharacteristicKey level)
        => new(_db.Repo, new MainHost.ShellStub(), new MainHost.DialogStub(),
            new BalanceReportParams(new List<int>(), M.AddDays(-1), AppClock.Now.AddDays(1),
                UseQty: true, UseMass: false, UseSum: false,
                UseOpening: true, UseTurnover: true, UseClosing: true,
                TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                new List<CharacteristicKey> { level },
                FilterPlanned: CurrentObjectsViewModel.PlannedActual,
                UseConsumed: true, UseSpent: true));

    /// <summary>
    /// ТЕСТ 373 (решения пользователя, 19.10.2026; прежде – сам объект воздействия, в оборотах только Ов/Пв): «Орудия (труд)» и «Предметы (труд)» –
    /// ПАРТНЁР ПО ТРУДОВОЙ СВЯЗИ у версии, созданной актом «Начислить труд»: у предмета «Орудие» – орудия акта, у орудия «Предмет» – его
    /// предметы; вторая ветвь пуста, без связи – обе. Партнёров несколько – по строке на каждого, числа повторяются. Обычное свойство:
    /// остатки и прочие измерители считаются (крестиков нет).
    /// </summary>
    [Fact]
    public void а_Орудия_партнёры_предмета()
    {
        Work();
        var report = Report(new CharacteristicKey(CharacteristicKey.ToolCategory, "Название"));
        decimal Close(string label) => Number(report.Rows.Single(r => r.Label.Trim() == label).Cells, "close_qty");

        Assert.Equal(2m, Close("Я сам"));      // Стул («Выполнить работу») и Табурет («Работа выполнена» при «Добавить»)
        Assert.Equal(1m, Close("Иван"));       // Стул
        Assert.Equal(1m, Close("Молоток"));    // Стул – вещь-орудие
        Assert.DoesNotContain(report.Rows, r => r.Label.Trim() is "Стул" or "Табурет");   // предметы орудием не бывают
        Assert.NotEqual("×", report.Rows.Single(r => r.Label.Trim() == "Я сам").Cells["close_qty"]);

        // Строки данных: у Стула три орудия – три строки, у орудий («Я сам») ветвь «Орудие» пуста.
        var tool = new CharacteristicKey(CharacteristicKey.ToolCategory, "Название");
        var data = _db.Repo.GetBalanceData(new[] { _db.Me }, AppClock.Now.AddDays(1), new[] { new CharacteristicKey("Объект", "Название"), tool },
            planned: null);
        string[] ToolsOf(string name) => data.Rows.Cast<System.Data.DataRow>()
            .Where(r => r["Название"]?.ToString()?.Trim() == name && r["__departure"] is DBNull && r["__kind"] is 0)
            .Select(r => r[CharacteristicKey.ColumnKey(tool.Category, tool.Name)]?.ToString() ?? string.Empty).OrderBy(v => v).ToArray();
        Assert.Equal(new[] { "Иван", "Молоток", "Я сам" }, ToolsOf("Стул"));
        Assert.Equal(new[] { "Я сам" }, ToolsOf("Табурет"));
        Assert.Equal(new[] { string.Empty }, ToolsOf("Молоток"));
        Assert.Equal(new[] { string.Empty }, ToolsOf("Я сам"));
    }

    [Fact]
    public void б_Предметы_партнёры_орудия()
    {
        Work();
        var report = Report(new CharacteristicKey(CharacteristicKey.TargetCategory, "Название"));
        var chair = report.Rows.Single(r => r.Label.Trim() == "Стул").Cells;
        Assert.Equal(3m, Number(chair, "close_qty"));   // орудия Стула: Я сам, Иван, Молоток
        Assert.NotEqual("×", chair["close_spent"]);
        Assert.NotEqual("×", chair["turn_consumed"]);
        Assert.DoesNotContain(report.Rows, r => r.Label.Trim() is "Я сам" or "Иван" or "Молоток");   // орудия предметом не бывают

        // Путь «Трассировки» со склеенными значениями – по пути на значение.
        var paths = TraceReportBuilder.ExpandPath(new[] { "Стул", CharacteristicKey.JoinValues(new[] { "Я сам", "Иван" }) }).ToList();
        Assert.Equal(new[] { "Стул|Я сам", "Стул|Иван" }, paths.Select(p => string.Join("|", p)).ToArray());
        Assert.Single(TraceReportBuilder.ExpandPath(new[] { "Стул", string.Empty }));
    }

    /// <summary>
    /// ТЕСТ 355 (решения пользователя, 18.10.2026; прежде тест 260 – «Предметы без ветвей»): «Орудия (труд)» и «Предметы (труд)» – ветви «Свои»,
    /// «Работники», «Вещи»; в словаре корня – названия ветвей, в словаре ветви – её имена. Критерий по группе («Орудие = Работники») отбирает
    /// всех её субъектов (вещи), в «Остатках и оборотах» и «Трассировке» (AL.Data.GroupFilter). Так же – «Имя» субъектов и корни «Отношений».
    /// </summary>
    [Fact]
    public void Тест355_Орудия_Предметы_ветви_групп_словарь_корня_названия_ветвей()
    {
        Work();
        UiThread.Run(() =>
        {
            var balance = new BalanceReportSetupViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, new MainHost.DialogStub(),
                new MainHost.ShellStub());
            balance.Page = 2;
            var trace = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), 0, string.Empty);
            trace.LoadTrees();
            foreach (var combined in new[]
                     {
                         balance.ShownTrees.Single(t => t.Header == "Отношения").Combined!,
                         trace.LeftTabs.OfType<ReportTreeTab>().Single(t => t.Header == "Отношения").Combined!,
                     })
            {
                foreach (var caption in new[] { "Орудия (труд)", "Предметы (труд)" })
                {
                    var root = Assert.Single(combined.TreeRoots).Children.Single(c => c.NavCaption == caption);
                    Assert.Equal("Название", root.Name);
                    // ТЕСТ 388 (решения пользователя, 19.10.2026): только ветвь «Типаж» (допустимые группы раздела), ветвей групп нет; в словаре
                    // корня – имена.
                    Assert.Equal(new[] { "Типаж" }, root.Children.Select(c => c.Name).ToArray());
                    combined.Select(root);
                    Assert.Equal(AL.Data.CharacteristicKey.EmptyToken, combined.Active.NodeValues.First());
                    Assert.Contains("Иван", combined.Active.NodeValues);
                    Assert.Contains("Молоток", combined.Active.NodeValues);
                    if (combined.Active.WithSelectedObject)
                    {
                        Assert.Contains(CharacteristicKey.CurrentSubjectToken, combined.Active.NodeValues);
                        Assert.Contains(CharacteristicKey.SelectedObjectToken, combined.Active.NodeValues);
                    }
                    Assert.DoesNotContain("Работники", combined.Active.NodeValues);
                    combined.Select(root.Children[0]);
                    Assert.Equal(new[] { AL.Data.CharacteristicKey.EmptyToken, "Свои", "Работники", "Вещи" }, combined.Active.NodeValues.ToArray());
                }

                // Корень «Отправителей» – «[Пусто]», «[Текущий субъект]» и имена; «Типаж» – Свои, Чужие, Работники (тест 388).
                var senders = combined.TreeRoots[0].Children.Single(c => c.NavCaption == "Отправители (приход)");
                combined.Select(senders);
                Assert.Equal(new[] { AL.Data.CharacteristicKey.EmptyToken, AL.Data.CharacteristicKey.CurrentSubjectToken }, combined.Active.NodeValues.Take(2).ToArray());
                Assert.Contains("Иван", combined.Active.NodeValues);
                Assert.DoesNotContain("Чужие", combined.Active.NodeValues);
                Assert.Equal("Типаж", senders.Children[0].Name);
                Assert.DoesNotContain(senders.Children, c => c.Name is "Свои" or "Чужие" or "Работники");   // ветвей групп в отчёте нет
                combined.Select(senders.Children[0]);
                Assert.Equal(new[] { AL.Data.CharacteristicKey.EmptyToken, "Свои", "Чужие", "Работники" }, combined.Active.NodeValues.ToArray());
                var consumers = combined.TreeRoots[0].Children.Single(c => c.NavCaption == "Потребители (расход)");
                combined.Select(consumers.Children.Single(c => c.Name == "Типаж"));
                Assert.Equal(new[] { AL.Data.CharacteristicKey.EmptyToken, "Свои", "Работники" }, combined.Active.NodeValues.ToArray());   // чужие не потребляют


                // ТЕСТ 384 (решение пользователя, 19.10.2026): «[пусто]» (поле не заполнено) – первым в словаре КАЖДОГО корня «Отношений».
                // «Операции (расход)» (тест 492, 26.10.2026) – не субъект: корень – ветви операции, без словаря.
                foreach (var relation in combined.TreeRoots[0].Children.Where(c => c.NavCaption != "Операции (расход)"))
                {
                    combined.Select(relation);
                    Assert.Equal(AL.Data.CharacteristicKey.EmptyToken, combined.Active.NodeValues.FirstOrDefault());
                }
            }
        });

        // Тест 388: «Свойства» отчёта – «Типаж» и под «Объекты → Контрагенты», и под «Субъекты → Имя».
        UiThread.Run(() =>
        {
            var balance = new BalanceReportSetupViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, new MainHost.DialogStub(),
                new MainHost.ShellStub());
            balance.Page = 2;
            var props = balance.ShownTrees.Single(t => t.Header == "Свойства").Combined!;
            props.Load();
            static IEnumerable<ObjectHistoryNode> All(IEnumerable<ObjectHistoryNode> nodes) => nodes.SelectMany(n => new[] { n }.Concat(All(n.Children)));
            var counterparties = All(props.TreeRoots).First(n => n.NavCaption == "Контрагенты");
            Assert.Equal("Типаж", counterparties.Children[0].Name);
            props.Select(counterparties.Children[0]);
            Assert.Equal(new[] { CharacteristicKey.EmptyToken, "Чужие", "Работники" }, props.Active.NodeValues.ToArray());   // свой контрагентом не бывает
            var subjects = All(props.TreeRoots).First(n => n.NavCaption == "Субъекты");
            var name = subjects.Children.First(n => n.Name == "Имя");
            Assert.Equal("Типаж", name.Children[0].Name);
        });

        // Отчёт: критерий по группе – её субъекты (вещи).

        string[] Rows(string group) => Report(new CharacteristicKey(CharacteristicKey.ToolCategory, "Название", new[] { group }))
            .Rows.Select(r => r.Label.Trim()).Where(l => l is "Я сам" or "Иван" or "Молоток").OrderBy(l => l).ToArray();
        Assert.Equal(new[] { "Иван" }, Rows("Работники"));
        Assert.Equal(new[] { "Молоток" }, Rows("Вещи"));
        Assert.Equal(new[] { "Я сам" }, Rows("Свои"));
        // Тест 388: уровень «Орудия: Типаж» – обороты по группам орудий.
        var kinds = Report(new CharacteristicKey(CharacteristicKey.ToolCategory, AL.Data.SubjectSide.KindTitle)).Rows.Select(r => r.Label.Trim()).ToList();
        Assert.Contains("Свои", kinds);
        Assert.Contains("Работники", kinds);
        Assert.Contains("Вещи", kinds);
        Assert.DoesNotContain("Иван", kinds);

        // Тест 384: «Орудие = [пусто]» – движения без орудия; строк орудий нет.
        var empty = Report(new CharacteristicKey(CharacteristicKey.ToolCategory, "Название", new[] { CharacteristicKey.EmptyToken }));
        Assert.DoesNotContain(empty.Rows, r => r.Label.Trim() is "Я сам" or "Иван" or "Молоток");
        Assert.True(Number(empty.Rows.Last().Cells, "close_qty") > 0m);
        Assert.Contains("Иван", AL.Data.GroupFilter.Expand(_db.Repo, CharacteristicKey.SenderCategory, "Имя", new[] { "Работники" })!);
        Assert.Equal(new[] { "Иван" }, AL.Data.GroupFilter.Expand(_db.Repo, CharacteristicKey.SenderCategory, "Имя", new[] { "Иван" })!.ToArray());
    }

    [Fact]
    public void в_Ссылочное_поле_словарь_Свободно_Связано()
    {
        _db.Repo.AddLinkColumn("Справочник объектов", "Хозяин");
        UiThread.Run(() =>
        {
            var vm = new ReferenceNavViewModel(_db.Repo, new MainHost.DialogStub(), new MainHost.ShellStub(),
                "Справочник объектов", "Справочник объектов", () => null!)
            {
                OpensAsPage = true
            };
            vm.Load();
            var node = Flatten(vm.Roots[0]).First(n => n.Name == "Хозяин");
            vm.Selected = node;
            Assert.Equal(new[] { "Свободно", "Связано" }, vm.NodeValues.ToArray());
            Assert.False(vm.CanEditSynonyms);
        });
    }

    [Fact]
    public void г_Статья_баланса_по_Пв_и_Ов()
    {
        Work();
        var usage = new CharacteristicKey("Объект", ObjectUsage.Field);
        var byName = new CharacteristicKey("Объект", "Название");
        var data = _db.Repo.GetBalanceData(new[] { _db.Me }, AppClock.Now.AddDays(1), new[] { byName, usage }, planned: null);
        string UsageOf(string name) => data.Rows.Cast<System.Data.DataRow>()
            .Where(r => r["Название"]?.ToString()?.Trim() == name && r["__departure"] is DBNull && r["__kind"] is 0)
            .Select(r => r[ObjectUsage.Field]?.ToString()).Distinct().Single()!;

        Assert.Equal(ObjectUsage.Tools, UsageOf("Молоток"));          // Ов > 0
        Assert.Equal(ObjectUsage.LabourSubjects, UsageOf("Стул"));    // Пв после поступления
        Assert.Equal(ObjectUsage.Stocks, UsageOf("Табурет"));          // Пв лишь при поступлении
    }

    private static IEnumerable<ObjectHistoryNode> Flatten(ObjectHistoryNode root)
        => new[] { root }.Concat(root.Children.SelectMany(Flatten));

    /// <summary>
    /// ТЕСТ 431 (ошибка пользователя, 21.10.2026): «ТРАССИРОВКА», «ДЕТАЛИЗАЦИЯ» ПРИ ОДНОВРЕМЕННОМ ВОЗДЕЙСТВИИ – строка на каждое значение поля, а не
    /// «Викентьев, Григорьев» одной строкой: у Стула три орудия. Строка отчёта, уже отделённая по орудию, – только своё орудие.
    /// </summary>
    [Fact]
    public void Тест431_Детализация_строка_на_каждого_партнёра()
    {
        Work();
        var chair = One("Стул").Id;
        UiThread.Run(() =>
        {
            List<string> Detail(TraceField level, string row)
            {
                var shell = new MainHost.ShellStub();
                var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, chair, "Стул");
                vm.HideZeros = vm.HideEmptyBranches = false;
                vm.UseQuantity = true;
                vm.Levels.Add(level);
                vm.DetailFields.Add(new TraceField("Название", false) { Section = "Орудия (труд)" });
                vm.ShowCommand.Execute(null);
                vm.ResultSelected = vm.ResultView!.Cast<System.Data.DataRowView>().First(r => r[0]?.ToString()?.Trim() == row);
                vm.ShowDetailCommand.Execute(null);
                var detail = Assert.IsType<TraceDetailViewModel>(shell.Contents.Last());
                return detail.Rows.Cast<System.Data.DataRowView>().Select(r => r["Название"]?.ToString() ?? string.Empty)
                    .Where(v => v.Length > 0).OrderBy(v => v).ToList();   // без строки «Итого» (тест 435, 22.10.2026)
            }

            // Уровень – сам предмет: по строке на каждое орудие.
            Assert.Equal(new[] { "Иван", "Молоток", "Я сам" }, Detail(new TraceField("Название", false) { Section = "Объекты" }, "Стул"));
            // Уровень – орудие: строка «Иван» – только Иван.
            Assert.Equal(new[] { "Иван" }, Detail(new TraceField("Название", false) { Section = "Орудия (труд)" }, "Иван"));
        });
    }
}
