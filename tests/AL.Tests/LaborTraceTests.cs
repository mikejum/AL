using AL.Data;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// «ТРАССИРОВКА» ПО СВЯЗЯМ «ОРУДИЕ – ПРЕДМЕТ» (решения пользователя, 16–17.10.2026; «Модель AL», Ф18.10). Иван 4 ч делал пилу; пила 10 ч
/// работала над доской; из доски и гвоздя собран стол; Пётр 2 ч доделывал стол. С 17.10.2026 часы не пересчитываются: у узла – записанные Пв
/// и Ов и прирост в операции, создавшей узел; правило – у узла (четыре способа), условия забора и останова – раздельно (тесты 330–334;
/// прежние 322, 324, 325, 328 – о пересчёте часов и правилах по статьям – сняты). С 18.10.2026 (решение пользователя) – вектор связи отдельно
/// от хронологии: «Орудие – предмет» – от орудия к его предметам, «Предмет – орудие» – от предмета к его орудиям; материальные связи – только
/// с переносом Ов или Пв, в итоге – значение самого узла, начиная с корня (вторые решения того же дня).
/// </summary>
[Collection("Настройки программы")]
public sealed class LaborTraceTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private static readonly DateTime M = new(2026, 1, 1, 10, 0, 0);

    public LaborTraceTests(ITestOutputHelper output)
    {
        _out = output;
        _db.Repo.EnsureSelfSubjectObject();
    }

    public void Dispose() => _db.Dispose();

    private int Ref(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } f
            ? Convert.ToInt32(f)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private MergeObjectInfo Fact(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == name && !i.Planned);

    private void Add(string name)
        => _db.Repo.AddObjectsWithMerge(_db.Me, null, M, new[] { new ObjectAddData(Ref(name), M, 1, null, null) }, NoValues, NoValues);

    private void Work(string tool, string target, double hours, int minute)
    {
        var at = M.AddMinutes(minute);
        _db.Repo.PerformWork(new WorkDoneInput(_db.Me, new[] { new WorkToolInput(Fact(tool).Id, hours) }, new[] { Fact(target).Id },
            Array.Empty<WorkPayment>(), new ExchangeSideInput(at, at, null, NoValues, NoValues, NoValues), at), new[] { hours });
    }

    private void Seed()
    {
        foreach (var w in new[] { "Иван", "Пётр" })
        {
            _db.Repo.EnsureSubjectObject(_db.AddSubject(w, SubjectSide.WorkerTab), M);
        }

        Add("Пила");
        Add("Доска");
        Add("Гвоздь");
        Work("Иван", "Пила", 4d, 10);
        Work("Пила", "Доска", 10d, 20);
        var t = M.AddMinutes(30);
        _db.Repo.MergeObjectParts(
            new[] { new MergePartInput(Fact("Доска").Id, WholeObject: true, null, null, null),
                    new MergePartInput(Fact("Гвоздь").Id, WholeObject: true, null, null, null) },
            t, t, "Стол", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues, mix: false, newSum: null, newQty: 1, newMass: null);
        Work("Пётр", "Стол", 2d, 40);
        Assert.Equal(12d, Fact("Стол").Labor.Consumed, 4);
    }

    /// <summary>
    /// Обход по трудовым связям (18.10.2026): <paramref name="toTools"/> – «Предмет – орудие», иначе «Орудие – предмет»; направление – хронология.
    /// Корень – «Пройти», «Останавливать обход после забора данных» – как задано.
    /// </summary>
    private TraceResult Run(string root, bool toTools, bool upward = false, IReadOnlyList<AL.Data.TraceCondition>? take = null,
        bool stopAfterTake = true, int? rootId = null, IReadOnlyList<AL.Data.TraceCondition>? stop = null)
        => _db.Repo.Trace(new TraceRequest(rootId ?? Fact(root).Id, false, new Dictionary<TraceRuleKey, TraceWay>(), 50,
            take ?? Array.Empty<AL.Data.TraceCondition>(), true, true, true, Upward: upward, Labor: true,
            StopConditions: stop ?? Array.Empty<AL.Data.TraceCondition>(), RootWay: TraceWay.Node, CurrentSubjectId: _db.Me,
            StopAfterTake: stopAfterTake, LaborToTools: toTools));

    private static List<string> Names(TraceResult r)
        => r.Finds.Where(f => f.IsFind).Select(f => f.Name.Trim()).Distinct().OrderBy(n => n).ToList();

    private static Labor GainOf(TraceResult r, string name)
        => Labor.Sum(r.Finds.Where(f => f.IsFind && f.Name.Trim() == name).Select(f => f.LaborGain));

    /// <summary>Условие «Название = значение» (с «не» – «≠»).</summary>
    private static AL.Data.TraceCondition NameIs(string value, bool not = false)
        => new("Название", new[] { value }, new CharacteristicKey("Объект", "Название")) { Negated = not };

    [Theory]
    [InlineData("Стол", true, CharacteristicKey.TargetCategory, "Пётр")]
    [InlineData("Пила", false, CharacteristicKey.ToolCategory, "Доска")]
    public void Выбранный_объект_в_трудовом_отношении_сравнивается_с_участником_акта(
        string root, bool toTools, string category, string expected)
    {
        Seed();
        var condition = new AL.Data.TraceCondition("Название", new[] { CharacteristicKey.SelectedObjectToken },
            new CharacteristicKey(category, "Название"));
        var result = Run(root, toTools, take: new[] { condition }, stopAfterTake: false);
        Assert.Contains(expected, Names(result));
        Assert.DoesNotContain(root, Names(result));
    }

    private int IdOf(string name, bool first)
        => Convert.ToInt32(_db.Repo.Query($"SELECT {(first ? "MIN" : "MAX")}(o.[ID]) FROM [Объекты] AS o INNER JOIN [Справочник объектов] AS c "
            + $"ON o.[Объект] = c.[ID] WHERE c.[Название] = '{name}'", Array.Empty<object?>()).Rows[0][0]);

    private void Dump(string title, TraceResult r)
    {
        _out.WriteLine(title);
        foreach (var f in r.Finds.Where(f => f.IsFind))
        {
            _out.WriteLine($"  {f.Name.Trim()}: прирост Пв {f.LaborGain.Consumed} Ов {f.LaborGain.Spent}  {f.Path}");
        }
    }

    /// <summary>
    /// ТЕСТ 336 (решения пользователя, 18.10.2026, вторые; прежде – «вещественно только версии самого объекта, в итоге только концы связи»):
    /// значение берётся у САМОГО узла, начиная с корня; материальные связи – только с переносом Ов или Пв. «Предмет – орудие» вниз от стола без
    /// останова после забора – стол, его орудие Пётр, доска (её труд перешёл в стол сборкой), орудие доски пила, орудие пилы Иван; гвоздя нет –
    /// труда в нём не было, связь без переноса не обходится. С остановом после забора – только корень.
    /// </summary>
    [Fact]
    public void а_Тест336_значение_узла_и_связи_с_переносом()
    {
        Seed();
        var all = Run("Стол", toTools: true, stopAfterTake: false);
        Dump("336", all);
        Assert.Equal(new[] { "Доска", "Иван", "Пётр", "Пила", "Стол" }, Names(all));
        Assert.Equal(2d, GainOf(all, "Пётр").Spent, 4);
        Assert.DoesNotContain(all.Finds, f => f.NotFound is not null);
        Assert.Equal(new[] { "Стол" }, Names(Run("Стол", toTools: true)));
    }

    /// <summary>
    /// ТЕСТ 337 (решения пользователя, 18.10.2026, вторые): вектор отдельно от хронологии. «Орудие – предмет» вниз от пилы – пила и её предмет доска
    /// (Иван – орудие пилы, по вектору к нему не идём); вверх (в будущее) от доски – соединённые: доска вошла в стол (сборка переносит её Пв); по
    /// стрелкам с 25.10.2026 – тоже (переход по Пв предмета, прежде по Ов – останов), Пётр – орудие стола, против вектора к нему не идём.
    /// Условия забора фильтруют («Название = Гвоздь» – ничего).
    /// </summary>
    [Fact]
    public void б_Тест337_вектор_и_соединённые()
    {
        Seed();
        var saw = Run("Пила", toTools: false, stopAfterTake: false);
        Dump("337", saw);
        Assert.Equal(new[] { "Доска", "Пила" }, Names(saw));
        Assert.Equal(10d, GainOf(saw, "Доска").Consumed, 4);
        Assert.Empty(Names(Run("Пила", toTools: false, take: new[] { NameIs("Гвоздь") })));
        // Вверх от доски: материальная связь – по Пв предмета при любом векторе (25.10.2026; прежде по стрелкам – по Ов, у доски его нет –
        // останов); доска вошла в стол (сборка переносит её Пв), над столом работал Пётр – против стрелок к нему идём.
        var board = IdOf("Доска", first: false);
        Assert.Equal(new[] { "Доска", "Стол" }, Names(Run("Доска", toTools: false, upward: true, stopAfterTake: false, rootId: board)));
        Assert.Equal(new[] { "Доска", "Пётр", "Стол" }, Names(Run("Доска", toTools: true, upward: true, stopAfterTake: false, rootId: board)));
    }

    /// <summary>
    /// ТЕСТ 338 (решения пользователя, 18.10.2026): текущий субъект. «Я сам» поработал над столом: от «Я сам» («Орудие – предмет», без останова после
    /// забора) – он сам, стол и (с 25.10.2026 переход по Пв предмета) прежние версии стола и доска – в них доли «Я сам» нет; Пётр – орудие стола,
    /// по вектору к нему не идём. От стола («Предмет – орудие») «Я сам» –
    /// в итоге (останова «текущий субъект» в трудовых связях с 25.10.2026 нет – конец только на выбранном объекте; здесь дальше нечего искать:
    /// Пв у «Я сам» нет). Значение – у каждой версии стола своё.
    /// </summary>
    [Fact]
    public void в_Тест338_текущий_субъект()
    {
        Seed();
        Work("Я сам", "Стол", 1d, 50);
        var me = Run("Я сам", toTools: false, stopAfterTake: false);
        Dump("338", me);
        Assert.Equal(new[] { "Доска", "Стол", "Я сам" }, Names(me));
        // Доля «Я сам»: в столе – его 1 ч, в доске – ничего (она старше его работы).
        Assert.Equal(1d, me.Finds.Where(f => f.IsFind && f.Name.Trim() == "Стол").Max(f => f.SpentShown(false) ?? 0d), 4);
        Assert.All(me.Finds.Where(f => f.IsFind && f.Name.Trim() == "Доска"), f => Assert.Equal(0d, f.SpentShown(false) ?? 0d, 4));
        Assert.Contains("Я сам", Names(Run("Стол", toTools: true, stopAfterTake: false)));
    }

    /// <summary>
    /// ТЕСТ 339 (решения пользователя, 18.10.2026): направление – хронология. От первой версии пилы вниз (в прошлое) – только она сама; вверх (в будущее), против
    /// стрелок («Предмет – орудие») – она и её орудие Иван (у пилы ещё нет труда: материальной связи с переносом от неё нет, есть только трудовая).
    /// </summary>
    [Fact]
    public void г_Тест339_вверх_в_будущее()
    {
        _db.Repo.EnsureSubjectObject(_db.AddSubject("Иван", SubjectSide.WorkerTab), M);
        Add("Пила");
        Add("Доска");
        var saw = Fact("Пила").Id;
        Work("Иван", "Пила", 4d, 10);
        Work("Пила", "Доска", 10d, 20);

        Assert.Equal(new[] { "Пила" }, Names(Run("Пила", toTools: false, rootId: saw, stopAfterTake: false)));
        Assert.Equal(new[] { "Иван", "Пила" }, Names(Run("Пила", toTools: true, upward: true, rootId: saw, stopAfterTake: false)));
    }

    /// <summary>
    /// ТЕСТ 369 (ошибка пользователя, 18.10.2026: «вверх-вниз – хронология, орудие – предмет – вектор трудовых усилий»): обратное трудовое ребро –
    /// не «цикл» (строки «[Определить невозможно]» нет); составной объект без истории частей в трудовых связях невозможным не считается.
    /// </summary>
    [Fact]
    public void и_Тест369_без_ложных_невозможно()
    {
        Seed();
        Work("Я сам", "Стол", 1d, 50);
        foreach (var r in new[] { Run("Стол", toTools: true, stopAfterTake: false), Run("Я сам", toTools: false, stopAfterTake: false) })
        {
            Assert.DoesNotContain(r.Finds, f => f.NotFound is not null);
        }
    }

    /// <summary>
    /// ТЕСТ 377 (решения пользователя, 18.10.2026): «[Выбранный объект]» – первым в словаре «Названия» объектов дерева «Трассировки» (в «Остатках и
    /// оборотах» его нет); в условиях – ТОЛЬКО КОРЕНЬ, больше ничего (прежние версии и партнёры – обычные узлы). Вверх от первой версии Ивана
    /// «Орудие – предмет»: без условий – только корень (останов после забора); «≠» – корень пропущен, взят его предмет пила; «=» – только корень;
    /// в условиях останова – остановка на корне. Вниз от стола «≠» – прежняя версия стола и его орудие Пётр, сам корень – нет.
    /// </summary>
    [Fact]
    public void ж_Тест377_Выбранный_объект()
    {
        Seed();
        var token = AL.Data.CharacteristicKey.SelectedObjectToken;
        var ivan = IdOf("Иван", first: true);
        Assert.Equal(new[] { "Иван" }, Names(Run("Иван", toTools: false, upward: true, rootId: ivan)));
        Assert.Equal(new[] { "Пила" }, Names(Run("Иван", toTools: false, upward: true, rootId: ivan, take: new[] { NameIs(token, not: true) })));
        var only = Run("Иван", toTools: false, upward: true, rootId: ivan, stopAfterTake: false, take: new[] { NameIs(token) });
        Assert.Equal(new[] { ivan }, only.Finds.Where(f => f.IsFind).Select(f => f.ObjectId).ToArray());
        Assert.Equal(new[] { "Иван" }, Names(Run("Иван", toTools: false, upward: true, rootId: ivan, stopAfterTake: false, stop: new[] { NameIs(token) })));
        var table = Fact("Стол").Id;
        var others = Run("Стол", toTools: true, take: new[] { NameIs(token, not: true) });
        Assert.Equal(new[] { "Пётр", "Стол" }, Names(others));
        Assert.DoesNotContain(others.Finds, f => f.IsFind && f.ObjectId == table);
        var root = Run("Стол", toTools: true, stopAfterTake: false, take: new[] { NameIs(token) });
        Assert.Equal(new[] { table }, root.Finds.Where(f => f.IsFind).Select(f => f.ObjectId).ToArray());

        UiThread.Run(() =>
        {
            var trace = new AL.ViewModels.TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(),
                0, string.Empty);
            trace.LoadTrees();
            var props = trace.LeftTabs.OfType<AL.ViewModels.ReportTreeTab>().Single(t => t.Header == "Свойства").Combined!;
            var objects = Assert.Single(props.TreeRoots).Children.Single(c => c.NavCaption == "Объекты");
            props.Select(objects.Name == "Название" ? objects : objects.Children.Single(c => c.Name == "Название"));
            Assert.Equal(token, props.Active.NodeValues.First());

            var balance = new AL.ViewModels.BalanceReportSetupViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                new MainHost.DialogStub(), new MainHost.ShellStub());
            balance.Page = 2;
            var bprops = balance.ShownTrees.Single(t => t.Header == "Свойства").Combined!;
            var bobjects = Assert.Single(bprops.TreeRoots).Children.Single(c => c.NavCaption == "Объекты");
            bprops.Select(bobjects.Name == "Название" ? bobjects : bobjects.Children.Single(c => c.Name == "Название"));
            Assert.DoesNotContain(token, bprops.Active.NodeValues);
        });
    }

    /// <summary>
    /// ТЕСТ 340 (решения пользователя, 17.10.2026): таблица правил – строка «Корень» первой, концы ветви вниз притушены при обходе вверх и
    /// наоборот, «Корень» = «Забрать данные и остановиться» притушает остальные; связи «Орудие – предмет» – операции «Забрать данные и
    /// пройти», Ов и Пв – «Прирост в операции»; построитель берёт прирост.
    /// </summary>
    [Fact]
    public void з_Тест340_таблица_правил_и_прирост()
    {
        Seed();
        UiThread.Run(() =>
        {
            var vm = new AL.ViewModels.TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(),
                new MainHost.ShellStub(), 0, string.Empty);
            Assert.True(vm.Rules[0].IsRoot);
            var added = vm.Rules.Single(r => r.Operation == "Добавить");
            var deleted = vm.Rules.Single(r => r.Operation == "Удалить");
            Assert.False(added.Editable);   // одно значение в списке – строка притушена (17.10.2026)
            Assert.False(deleted.Editable);
            vm.DirectionUp = true;
            Assert.False(added.Editable);
            Assert.False(deleted.Editable);
            vm.DirectionDown = true;
            vm.Rules[0].Choice = AL.ViewModels.TraceOpRule.Stop;
            Assert.All(vm.Rules.Skip(1), r => Assert.False(r.Editable));
            vm.Rules[0].Choice = AL.ViewModels.TraceOpRule.Pass;
            Assert.Equal(new[] { AL.ViewModels.TraceOpRule.Stop }, added.Choices);
            Assert.Equal(2, vm.Rules.Single(r => r.Operation == "Собрать").Choices.Count);

            vm.TrackedLabor = true;
            Assert.All(vm.Rules.Where(r => r.IsOperation), r => Assert.Equal(AL.ViewModels.TraceOpRule.Pass, r.Choice));
            Assert.Equal(1, vm.SpentMode);
            Assert.Equal(1, vm.ConsumedMode);
            vm.TrackedToTools = true;
            Assert.Equal(2, vm.Tracked);
            Assert.Equal(1, vm.SpentMode);
            vm.TrackedSubstance = true;
            Assert.Equal(0, vm.SpentMode);
        });

        var row = new AL.ViewModels.TraceRowInput("Труд", new Dictionary<TraceRuleKey, TraceWay>(), Array.Empty<AL.Data.TraceCondition>(),
            Array.Empty<(string, string)>(), Labor: true, StopConditions: Array.Empty<AL.Data.TraceCondition>());
        // «Предмет 🡨 Орудие» – единственный измеритель Пв (26.10.2026): часы орудия Петра – в нём.
        var columns = new AL.ViewModels.TraceColumns(Array.Empty<Measure>(), false, false, false, Consumed: true, ConsumedGain: true);
        var items = AL.ViewModels.TraceReportBuilder.Build(_db.Repo, new[] { Fact("Стол").Id }, false, 50, true, true, new[] { row }, columns,
            null, labor: true, laborToTools: true);
        var spent = items.GroupBy(i => i.Node!.Name.Trim()).ToDictionary(g => g.Key, g => g.Sum(i => i.Values[AL.ViewModels.TraceColumns.ConsumedColumn] ?? 0m));
        Assert.Equal(2m, Math.Round(spent["Пётр"], 4));
        Assert.True(spent.ContainsKey("Иван"));   // без останова – и орудие пилы, ставшей частью стола (18.10.2026, вторые)
    }

    /// <summary>
    /// ТЕСТ 380 (замечания пользователя, 19.10.2026): а) «Сеть» – «Число» и «Ед.» только при выбранных измерителях, Ов и Пв узлов
    /// заполнены; б) «Детализация» – столбец «№» (операция-создатель), навигация, «Таблица/Форма»; в) числа – с разделителем тысяч.
    /// </summary>
    [Fact]
    public void к_Тест380_сеть_и_детализация()
    {
        Seed();
        Assert.Equal(3_000_000m.ToString("N0", System.Globalization.CultureInfo.CurrentCulture),
            AL.ViewModels.TraceSetupViewModel.Text(3_000_000m, Measures.Qty.Short));
        Assert.Equal(1500m.ToString("N2", System.Globalization.CultureInfo.CurrentCulture),
            AL.ViewModels.TraceSetupViewModel.Text(1500m, Measures.Sum.Short));
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var name = new AL.ViewModels.TraceField("Название", false) { Section = "Объекты" };
            var vm = new AL.ViewModels.TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell,
                Fact("Стол").Id, "Стол");
            vm.TrackedToTools = true;
            vm.StopAfterTake = false;
            vm.ShowTotal = false;   // проверка навигации «Детализации» – без строки «Итого» (с 22.10.2026 она есть и там)
            vm.UseQuantity = vm.UseMass = vm.UseSum = vm.UseVolume = vm.UseLength = vm.UseArea = false;
            vm.UseSpent = true;
            vm.UseConsumed = true;
            vm.SpentMode = 0;
            vm.ConsumedMode = 0;
            vm.Levels.Add(name);
            vm.DetailFields.Add(new AL.ViewModels.TraceField("Название", false) { Section = "Объекты" });   // без полей «Детализация» притушена (19.10.2026)
            vm.ShowCommand.Execute(null);

            vm.ResultMode = 3;
            var net = Assert.IsType<AL.ViewModels.TraceHistoryViewModel>(shell.Contents.Last());
            Assert.False(net.ShowNumber);
            var nodes = net.ActiveSide.NetRows;
            foreach (var n in nodes)
            {
                _out.WriteLine($"380 сеть: {n.Name?.Trim()} Ов={n.Spent} Пв={n.Consumed}");
            }

            // «Предмет 🡨 Орудие» – единственный измеритель Пв (решение пользователя, 26.10.2026): у стола – его Пв, у орудия Петра – его
            // часы в акте (сторона орудия); столбца Ов нет.
            Assert.Contains(nodes, n => n.Name?.Trim() == "Пётр" && n.Consumed is > 0d);
            Assert.Contains(nodes, n => n.Name?.Trim() == "Стол" && n.Consumed is > 0d);
            Assert.DoesNotContain(nodes, n => n.Spent is not null);
            shell.CloseModal(true);

            // «Детализация» – по Петру (версия акта 34).
            vm.ResultSelected = vm.ResultView!.Cast<System.Data.DataRowView>().First(r => r[0].ToString()!.Trim() == "Пётр");
            vm.ShowDetailCommand.Execute(null);
            var detail = Assert.IsType<AL.ViewModels.TraceDetailViewModel>(shell.Contents.Last());
            Assert.True(detail.Rows.Table!.Columns.Contains(AL.ViewModels.TraceSetupViewModel.DetailOperationColumn));
            Assert.Contains(detail.Rows.Cast<System.Data.DataRowView>(), r => r[AL.ViewModels.TraceSetupViewModel.DetailOperationColumn] is 34);
            Assert.True(detail.HasSelected);
            Assert.Equal($"1 / {detail.Rows.Count}", detail.PositionText);
            detail.MoveLastCommand.Execute(null);
            Assert.Equal($"{detail.Rows.Count} / {detail.Rows.Count}", detail.PositionText);
            detail.ViewMode = 1;
            Assert.True(detail.IsFormMode);
            Assert.Contains(detail.FormRows, f => f.Name == "Название" && f.Value == "Пётр");   // «Объект» – служебный, поле «Детализации» (19.10.2026)
            Assert.Contains(detail.FormRows, f => f.Name == "Фт" && f.IconKind == "ObjectType");   // значковые поля – значками
            // Разметка окна поднимается (ресурсы формы, значков, навигации).
            var window = new System.Windows.Window { Content = new AL.Views.TraceDetailView { DataContext = detail }, Width = 1200, Height = 700,
                ShowActivated = false, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -3000, Top = -3000 };
            window.Show();
            try
            {
                for (var i = 0; i < 3; i++) { UiThread.DoEvents(); window.UpdateLayout(); }
                detail.ViewMode = 0;
                for (var i = 0; i < 3; i++) { UiThread.DoEvents(); window.UpdateLayout(); }
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>ТЕСТ 323 (продолжение): у не «Я сам» ярлык «Работники» в «Свойствах субъектов» притушен и открытым не остаётся.</summary>
    [Fact]
    public void д_Тест323_ярлык_Работники_только_у_Я_сам()
        => UiThread.Run(() =>
        {
            var other = _db.AddSubject("Анна", own: true);
            var wasTab = AL.Services.UserSettings.Current.SubjectsTab;
            AL.Services.UserSettings.Current.SubjectsTab = SubjectSide.WorkerTab;
            var options = Microsoft.Extensions.Options.Options.Create(_db.DbOptions);
            var mine = new AL.ViewModels.SubjectsViewModel(options, _db.Repo, new MainHost.DialogStub(), new MainHost.StateStub { CurrentSubjectId = _db.Me },
                new MainHost.ShellStub());
            Assert.True(mine.SideTab3Enabled);
            Assert.Equal(SubjectSide.WorkerTab, mine.SelectedSideTab);

            var theirs = new AL.ViewModels.SubjectsViewModel(options, _db.Repo, new MainHost.DialogStub(), new MainHost.StateStub { CurrentSubjectId = other },
                new MainHost.ShellStub());
            Assert.False(theirs.SideTab3Enabled);
            Assert.Equal(SubjectSide.OwnTab, theirs.SelectedSideTab);
            AL.Services.UserSettings.Current.SubjectsTab = wasTab;
        });


    /// <summary>Возврат через собственный труд не должен менять приросты прежних потреблений на обычной цепочке версий.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Собственная_работа_не_обрывает_предыдущие_потребления(int ownMeals)
    {
        var ivan = _db.AddSubject("Иван", SubjectSide.WorkerTab);
        _db.Repo.EnsureSubjectObject(ivan, M);
        _db.Repo.EnsureSubjectObject(_db.AddSubject("Пётр", SubjectSide.WorkerTab), M);
        Add("Хлеб");
        Work("Пётр", "Хлеб", 5d, 10);
        void Consume(string name, int minute)
        {
            var at = M.AddMinutes(minute);
            _db.Repo.ConsumeObjects(ivan, new[] { new MergePartInput(Fact(name).Id, true, null, null, null) },
                at, at, null, NoValues, NoValues);
        }
        Consume("Хлеб", 20);
        var meals = new List<(int Id, double Hours)> { (Fact("Иван").Id, 5d) };
        for (var i = 0; i < ownMeals; i++)
        {
            var food = $"Яблоко {i}";
            Add(food);
            Work("Иван", food, 3d, 30 + i * 20);
            Consume(food, 40 + i * 20);
            meals.Add((Fact("Иван").Id, 3d));
        }

        var result = RunShares(Fact("Иван").Id, toTools: true);
        Assert.Empty(result.Messages);
        foreach (var meal in meals)
        {
            var node = Assert.Single(result.Finds, n => n.ObjectId == meal.Id && !n.OtherSide);
            Assert.Equal(meal.Hours, node.ConsumedShown(true)!.Value, 4);
        }
        Assert.Equal(5d + ownMeals * 3d, result.Finds
            .Where(n => !n.OtherSide && meals.Any(m => m.Id == n.ObjectId))
            .Sum(n => n.ConsumedShown(true)!.Value), 4);
    }

    /// <summary>Обход по трудовым связям «Брать долю…» (доля выбранного объекта в труде узлов) либо «Брать целиком».</summary>
    private TraceResult RunShares(int rootId, bool toTools, bool shares = true, bool upward = false, bool all = false)
        => _db.Repo.Trace(new TraceRequest(rootId, false, new Dictionary<TraceRuleKey, TraceWay>(), 50,
            Array.Empty<AL.Data.TraceCondition>(), shares, true, true, Upward: upward, Labor: true,
            StopConditions: Array.Empty<AL.Data.TraceCondition>(), RootWay: TraceWay.Node, CurrentSubjectId: _db.Me, LaborToTools: toTools,
            AllDirections: all));

    /// <summary>Наибольшее по версиям объекта (по названию) Пв либо Ов, показанное узлом.</summary>
    private static Dictionary<string, double> ByName(TraceResult r, bool spent)
        => r.Finds.Where(f => f.IsFind).GroupBy(f => f.Name.Trim())
            .ToDictionary(g => g.Key, g => g.Max(f => (spent ? f.SpentShown(false) : f.ConsumedShown(false)) ?? double.NaN));

    /// <summary>
    /// ТЕСТ 471 (решения пользователя, 25.10.2026): Ов орудия и Пв предмета – две стороны одного труда. При трудовых связях и «Брать долю…» Ов и
    /// Пв узла – часть, пришедшая от выбранного объекта (раскладка f = H / Пв, снятая 17.10.2026, – долей узла; отдельного измерителя нет):
    /// а) «Предмет ⭠ Орудие» от стола (Пв 12): стол – Пв 12, Пётр – Ов 2, доска – Пв 10, пила – Ов 10 (вещь-орудие умножает вложенный в неё
    ///    труд: её Пв 4, работы 10), Иван, сделавший пилу, – Ов 10;
    /// б) «Орудие ⭢ Предмет» от пилы – её Ов 10, доска – Пв 10; от Ивана – Ов 4, пила – Пв 4;
    /// в) «Брать целиком» – собственные Ов и Пв узла, доли нет.
    /// </summary>
    [Fact]
    public void е_Тест471_доля_выбранного_объекта()
    {
        Seed();
        var table = RunShares(Fact("Стол").Id, toTools: true);
        var pv = ByName(table, spent: false);   // «Предмет 🡨 Орудие» – один измеритель, столбец Пв (26.10.2026)
        _out.WriteLine(string.Join("; ", pv.Select(kv => $"{kv.Key} Пв={kv.Value}")));
        Assert.Equal(12d, pv["Стол"], 4);
        Assert.Equal(2d, pv["Пётр"], 4);
        Assert.Equal(10d, pv["Доска"], 4);
        Assert.Equal(10d, pv["Пила"], 4);
        Assert.Equal(10d, pv["Иван"], 4);

        var saw = RunShares(Fact("Пила").Id, toTools: false);
        Assert.Equal(10d, ByName(saw, spent: true)["Пила"], 4);
        Assert.Equal(10d, ByName(saw, spent: true)["Доска"], 4);   // «Орудие 🡪 Предмет» – столбец Ов
        var ivan = RunShares(Fact("Иван").Id, toTools: false);
        Assert.Equal(4d, ByName(ivan, spent: true)["Иван"], 4);
        Assert.Equal(4d, ByName(ivan, spent: true)["Пила"], 4);

        // «Брать целиком» – доли выбранного объекта нет, Ов и Пв узла собственные.
        var whole = RunShares(Fact("Стол").Id, toTools: true, shares: false);
        Assert.All(whole.Finds, f => Assert.Null(f.RootLabor));
        Assert.Equal(12d, ByName(whole, spent: false)["Стол"], 4);
    }

    /// <summary>
    /// ТЕСТ 471 (продолжение): «Орудие ⭢ Предмет» – переход по материальным связям по Пв (прежде по Ов – обход стоял на предмете). От Ивана в
    /// будущее: пила (Пв 4 от Ивана) работала над доской – доска несёт Пв 10 его доли (вещь-орудие умножает вложенный труд); доска вошла в стол –
    /// и стол несёт эти 10 ч. Пётр, доделывавший стол, – орудие, против вектора к нему не идём.
    /// </summary>
    [Fact]
    public void ж_Тест471_по_Пв_через_материальные_связи()
    {
        Seed();
        var r = RunShares(IdOf("Иван", first: true), toTools: false, upward: true, all: true);
        foreach (var f in r.Finds.Where(f => f.IsFind))
        {
            _out.WriteLine($"{f.ObjectId} {f.Name.Trim()} Пв={f.ConsumedShown(false)} Ов={f.SpentShown(false)} {f.Path}");
        }

        var pv = ByName(r, spent: true);   // «Орудие 🡪 Предмет» – столбец Ов (26.10.2026)
        Assert.Equal(4d, pv["Пила"], 4);
        Assert.Equal(10d, pv["Доска"], 4);
        Assert.Equal(10d, pv["Стол"], 4);
        Assert.DoesNotContain(r.Finds, f => f.IsFind && f.Name.Trim() == "Пётр");
    }

    /// <summary>ТЕСТ 471 (продолжение): конец – только на выбранном объекте. Иван 3 ч делал хлеб и съел его; против стрелок обход доходит до хлеба
    /// и возвращается к Ивану, работавшему над хлебом, – узлом без продолжения (решение пользователя, 25.10.2026; прежде возврат пропускался):
    /// у текущего Ивана Пв 3, у его версии, работавшей над хлебом, – Ов 3 (часы Пв Ивана, пришедшие от его же работы).</summary>
    [Fact]
    public void з_Тест471_конец_только_на_выбранном_объекте()
    {
        var ivan = _db.AddSubject("Иван", SubjectSide.WorkerTab);
        _db.Repo.EnsureSubjectObject(ivan, M);
        Add("Хлеб");
        Work("Иван", "Хлеб", 3d, 10);
        var at = M.AddMinutes(20);
        _db.Repo.ConsumeObjects(ivan, new[] { new MergePartInput(Fact("Хлеб").Id, true, null, null, null) }, at, at, null, NoValues, NoValues);
        var me = Fact("Иван");
        Assert.Equal(3d, me.Labor.Consumed, 4);

        var r = RunShares(me.Id, toTools: true);
        var finds = r.Finds.Where(f => f.IsFind).ToList();
        Assert.Equal(3d, finds.Single(f => f.ObjectId == me.Id).ConsumedShown(false)!.Value, 4);
        var back = Assert.Single(finds, f => f.Name.Trim() == "Иван" && f.ObjectId != me.Id);
        Assert.Equal(3d, back.ConsumedShown(false)!.Value, 4);   // «Предмет 🡨 Орудие» – столбец Пв (26.10.2026)
        Assert.Empty(back.Children);   // возврат – конец ветви
        Assert.Equal(3d, ByName(r, spent: false)["Хлеб"], 4);
    }

    /// <summary>
    /// ТЕСТ 472 (вопрос пользователя, 25.10.2026): «сколько часов работника съедено». Сидоров 4 ч и Семенов 6 ч работали над помидором (его Пв
    /// 10, доля Сидорова 0,4); помидор 2 ч работал орудием над X; «Я сам» съел помидор, затем X. От Сидорова в будущее «Орудие ⭢ Предмет»,
    /// «Брать долю…», «Отслеживать по всем направлениям до выбранного объекта» (без неё у нынешней версии Сидорова будущего нет):
    /// а) строки – потреблённые объекты (Потребители: Имя ≠ [пусто]), Ов1: помидор 4, X 0,8 – всего 4,8 (Пв помидора на его Ов не уменьшается);
    /// б) строки – потребитель (Статья баланса = Потребители), Ов2: потребление передаёт Тр = Пв – Ов, от помидора 8 × 0,4 = 3,2, от X 0,8 –
    ///    всего 4,0 (столько Сидоров и вложил).
    /// </summary>
    [Fact]
    public void к_Тест472_часы_работника_в_потреблённом()
    {
        SeedEaten();
        CheckEaten(take => EatenReport(IdOf("Сидоров", first: true), upward: true, take), "вверх");
    }

    /// <summary>
    /// ТЕСТ 473 (решения пользователя, 25.10.2026): тот же итог – от ТЕКУЩЕГО Сидорова вниз (в прошлое) «по всем направлениям»: обход
    /// опускается к его работе над помидором, по новой ветке поднимается к потреблению и обрывается на ДАТЕ-ВРЕМЕНИ ПАНЕЛИ «1. Объекты».
    /// Панель на 10:35 – помидоры ещё не съедены, отчёт пуст; панель на текущем моменте – итог тот же, что от выбывшей версии вверх: 4,8 и 4,0.
    /// </summary>
    [Fact]
    public void л_Тест473_текущий_вниз_как_выбывший_вверх()
    {
        // Потребитель – свой субъект, заведённый тем же утром.
        var petrov = _db.AddSubject("Петров", SubjectSide.OwnTab);
        _db.Repo.EnsureSubjectObject(petrov, M);
        SeedEaten(petrov);
        var early = EatenReport(Fact("Сидоров").Id, upward: false, ConsumedTake(), M.AddMinutes(35));
        Assert.DoesNotContain(early.Finds, f => f.IsFind);

        CheckEaten(take => EatenReport(Fact("Сидоров").Id, upward: false, take), "вниз", "Петров");
    }

    /// <summary>
    /// ТЕСТ 474 (вопрос пользователя, 25.10.2026): граница обхода вниз – дата-время панели, а не последняя операция объекта. X съеден
    /// в 11:10, после последней операции Сидорова (11:00): от выбывшей версии вверх взяты оба потребления (4,8 и 4,0); от текущей вниз
    /// при панели на 11:05 – только помидор (4 и 3,2), при панели на текущем моменте – оба, как вверх.
    /// </summary>
    [Fact]
    public void м_Тест474_граница_вниз_дата_панели()
    {
        var petrov = _db.AddSubject("Петров", SubjectSide.OwnTab);
        _db.Repo.EnsureSubjectObject(petrov, M);
        SeedEaten(petrov, eatX: false);
        Add("Стул");
        Work("Сидоров", "Стул", 1d, 60);
        Eat("X", 70, petrov);

        CheckEaten(take => EatenReport(IdOf("Сидоров", first: true), upward: true, take), "вверх", "Петров");

        var panel = M.AddMinutes(65);
        var down = EatenReport(Fact("Сидоров").Id, upward: false, ConsumedTake(), panel).Finds.Where(f => f.IsFind).ToList();
        Assert.Equal(new[] { "Помидор" }, down.Select(f => f.Name.Trim()).Distinct());
        Assert.Equal(4d, down.Sum(f => f.SpentShown(false) ?? 0d), 4);
        var eaters = EatenReport(Fact("Сидоров").Id, upward: false, new AL.Data.TraceCondition(ObjectUsage.Field, new[] { ObjectUsage.Consumers },
            new CharacteristicKey("Объект", ObjectUsage.Field)), panel).Finds.Where(f => f.IsFind).ToList();
        Assert.Equal(3.2d, eaters.Sum(f => f.SpentShown(true) ?? 0d), 4);

        CheckEaten(take => EatenReport(Fact("Сидоров").Id, upward: false, take), "вниз, панель – сейчас", "Петров");
    }

    /// <summary>
    /// ТЕСТ 475 (решение пользователя, 25.10.2026): работник сам съел помидор и X, над которыми работал. Возврат к выбранному объекту иным
    /// путём – его версия узлом без продолжения, с часами, вернувшимися к нему (Пв · u); каждая версия – раз. Без «Останавливать обход после
    /// забора данных» (иначе обход останавливается на самом выбранном): вверх от выбывшего и вниз от текущего – его версии 3,2 и 0,8, всего
    /// 4,0, без двойного счёта; потреблённые предметы – прежние 4,8.
    /// </summary>
    [Fact]
    public void н_Тест475_сам_съел_то_над_чем_работал()
    {
        SeedEaten(eaterName: "Сидоров");
        var people = new AL.Data.TraceCondition(ObjectUsage.Field, new[] { ObjectUsage.Consumers, ObjectUsage.Workers },
            new CharacteristicKey("Объект", ObjectUsage.Field));
        foreach (var (root, up, tag) in new[] { (IdOf("Сидоров", first: true), true, "вверх"), (Fact("Сидоров").Id, false, "вниз") })
        {
            var a = EatenReport(root, up, ConsumedTake()).Finds.Where(f => f.IsFind).ToList();
            Assert.Equal(4.8d, a.Sum(f => f.SpentShown(false) ?? 0d), 4);

            var b = EatenReport(root, up, new[] { people }, null, stopAfterTake: false).Finds.Where(f => f.IsFind).ToList();
            foreach (var f in b)
            {
                _out.WriteLine($"{tag} б: {f.ObjectId} {f.Name.Trim()} Ов2={f.SpentShown(true)} {f.Path}");
            }

            Assert.All(b, f => Assert.Equal("Сидоров", f.Name.Trim()));
            Assert.Equal(b.Count, b.Select(f => f.ObjectId).Distinct().Count());
            Assert.Equal(4d, b.Sum(f => f.SpentShown(true) ?? 0d), 4);
        }
    }

    private int SubjectOf(string name) => Convert.ToInt32(_db.Repo.FindId("Справочник субъектов", "Имя", name));

    private void Eat(string name, int minute, int? consumer)
    {
        var at = M.AddMinutes(minute);
        _db.Repo.ConsumeObjects(consumer ?? _db.Me, new[] { new MergePartInput(Fact(name).Id, true, null, null, null) }, at, at, null, NoValues, NoValues);
    }

    /// <summary>Сидоров 4 ч и Семенов 6 ч работали над помидором, помидор 2 ч – орудием над X, «Я сам» съел помидор, затем X.</summary>
    private void SeedEaten(int? consumer = null, bool eatX = true, string? eaterName = null)
    {
        foreach (var w in new[] { "Сидоров", "Семенов" })
        {
            _db.Repo.EnsureSubjectObject(_db.AddSubject(w, SubjectSide.WorkerTab), M);
        }

        consumer ??= eaterName is null ? null : SubjectOf(eaterName);

        Add("Помидор");
        Add("X");
        Work("Сидоров", "Помидор", 4d, 10);
        Work("Семенов", "Помидор", 6d, 20);
        Work("Помидор", "X", 2d, 30);
        Eat("Помидор", 40, consumer);
        if (eatX)
        {
            Eat("X", 50, consumer);
        }
    }

    /// <summary>Обход «Орудие ⭢ Предмет», «Брать долю…», «по всем направлениям до выбранного объекта», останов после забора.</summary>
    private TraceResult EatenReport(int rootId, bool upward, AL.Data.TraceCondition take, DateTime? moment = null)
        => EatenReport(rootId, upward, new[] { take }, moment);

    private TraceResult EatenReport(int rootId, bool upward, AL.Data.TraceCondition take, AL.Data.TraceCondition and)
        => EatenReport(rootId, upward, new[] { take, and }, null);

    private TraceResult EatenReport(int rootId, bool upward, IReadOnlyList<AL.Data.TraceCondition> take, DateTime? moment, bool stopAfterTake = true)
        => _db.Repo.Trace(new TraceRequest(rootId, false, new Dictionary<TraceRuleKey, TraceWay>(), 50,
            take.ToList(), true, true, true, Upward: upward, Labor: true,
            StopConditions: Array.Empty<AL.Data.TraceCondition>(), RootWay: TraceWay.Node, CurrentSubjectId: _db.Me,
            StopAfterTake: stopAfterTake, LaborToTools: false, AllDirections: true, Moment: moment));

    private static AL.Data.TraceCondition ConsumedTake()
        => new("Имя", new[] { CharacteristicKey.EmptyToken }, new CharacteristicKey(CharacteristicKey.ConsumerCategory, "Имя")) { Negated = true };

    /// <summary>а) по потреблённым объектам (Ов1 – с 26.10.2026 единственный измеритель «Орудие 🡪 Предмет»): помидор 4, X 0,8 – 4,8; б) по потребителю (Ов2): 3,2 и 0,8 – 4,0.</summary>
    private void CheckEaten(Func<AL.Data.TraceCondition, TraceResult> report, string tag, string consumer = "Я сам")
    {
        var a = report(ConsumedTake()).Finds.Where(f => f.IsFind).ToList();
        foreach (var f in a)
        {
            _out.WriteLine($"{tag} а: {f.ObjectId} {f.Name.Trim()} Ов1={f.SpentShown(false)} Ов2={f.SpentShown(true)} {f.Path}");
        }

        Assert.Equal(4d, a.Where(f => f.Name.Trim() == "Помидор").Sum(f => f.SpentShown(false) ?? 0d), 4);
        Assert.Equal(0.8d, a.Where(f => f.Name.Trim() == "X").Sum(f => f.SpentShown(false) ?? 0d), 4);
        Assert.Equal(4.8d, a.Sum(f => f.SpentShown(false) ?? 0d), 4);

        var b = report(new AL.Data.TraceCondition(ObjectUsage.Field, new[] { ObjectUsage.Consumers },
            new CharacteristicKey("Объект", ObjectUsage.Field))).Finds.Where(f => f.IsFind).ToList();
        foreach (var f in b)
        {
            _out.WriteLine($"{tag} б: {f.ObjectId} {f.Name.Trim()} Ов1={f.SpentShown(false)} Ов2={f.SpentShown(true)} {f.Path}");
        }

        Assert.All(b, f => Assert.Equal(consumer, f.Name.Trim()));
        Assert.Equal(new[] { 0.8d, 3.2d }, b.Select(f => Math.Round(f.SpentShown(true) ?? 0d, 4)).OrderBy(v => v));
        Assert.Equal(4d, b.Sum(f => f.SpentShown(true) ?? 0d), 4);
    }

    /// <summary>
    /// ТЕСТ 482 (решение пользователя, 25.10.2026): при трудовых связях и «Брать долю» К, М, Н, О, Д, П, «Стоимость» и пользовательские
    /// измерители притушены и в итог не идут (галочки сохраняются); «Брать целиком» и связи «Расход ⭢ Приход» – доступны.
    /// </summary>
    [Fact]
    public void о_Тест482_вещественные_измерители_при_трудовых_связях()
    {
        Seed();
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var vm = new AL.ViewModels.TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, Fact("Стол").Id, "Стол");
            vm.StopAfterTake = false;
            vm.HideZeros = false;
            vm.UseQuantity = vm.UseMass = vm.UseCost = true;
            vm.Levels.Add(new AL.ViewModels.TraceField("Название", false) { Section = "Объекты" });
            Assert.True(vm.MaterialMeasuresEnabled);   // «Расход ⭢ Приход»

            vm.TrackedToTools = true;
            Assert.True(vm.UseConsumed);   // выбор связи ставит галочку на её измерителе (26.10.2026)
            Assert.False(vm.MaterialMeasuresEnabled);
            vm.ShowCommand.Execute(null);
            var columns = vm.ResultView!.Table!.Columns.Cast<System.Data.DataColumn>().Select(c => c.ColumnName).ToList();
            Assert.DoesNotContain("К", columns);
            Assert.DoesNotContain("М", columns);
            Assert.DoesNotContain(AL.ViewModels.TraceColumns.SumColumn, columns);
            Assert.Contains(AL.ViewModels.TraceColumns.ConsumedColumn, columns);   // «Предмет 🡨 Орудие» – единственный измеритель Пв
            Assert.False(vm.UseQuantity || vm.UseCost);   // с притушенных галочки сняты (26.10.2026; тест 485)

            vm.CountWhole = true;
            Assert.False(vm.MaterialMeasuresEnabled);   // с 26.10.2026 – при любом «Методе подсчета»
            vm.TrackedSubstance = true;
            Assert.True(vm.MaterialMeasuresEnabled);
            vm.UseQuantity = true;
            vm.ShowCommand.Execute(null);
            Assert.Contains("К", vm.ResultView!.Table!.Columns.Cast<System.Data.DataColumn>().Select(c => c.ColumnName));
        });
    }

    /// <summary>
    /// ТЕСТ 484 (решение пользователя, 26.10.2026): при трудовых связях измеритель ОДИН – часы акта, Ов у орудия и Пв у предмета. «Орудие 🡪 Предмет» –
    /// столбец Ов: у Ивана (выбранного) – его работа, у пилы, доски, стола (за трудовой связью, другая сторона акта) – часы Ивана в них: 4, 10, 10.
    /// «Предмет 🡨 Орудие» – столбец Пв: у стола и доски (вещественно) – их Пв 12 и 10, у орудий Петра, пилы, Ивана – часы, отнесённые к ним: 2, 10, 10.
    /// </summary>
    [Fact]
    public void п_Тест484_один_измеритель_трудовой_связи()
    {
        Seed();
        var forward = RunShares(IdOf("Иван", first: true), toTools: false, upward: true, all: true);
        var ov = ByName(forward, spent: true);
        _out.WriteLine("Орудие 🡪 Предмет, Ов: " + string.Join("; ", ov.Select(kv => $"{kv.Key}={kv.Value}")));
        Assert.Equal(4d, ov["Пила"], 4);
        Assert.Equal(10d, ov["Доска"], 4);
        Assert.Equal(10d, ov["Стол"], 4);
        Assert.All(forward.Finds.Where(f => f.IsFind && f.Name.Trim() != "Иван"), f => Assert.True(f.OtherSide));

        var back = RunShares(Fact("Стол").Id, toTools: true);
        var pv = ByName(back, spent: false);
        _out.WriteLine("Предмет 🡨 Орудие, Пв: " + string.Join("; ", pv.Select(kv => $"{kv.Key}={kv.Value}")));
        Assert.Equal(12d, pv["Стол"], 4);
        Assert.Equal(10d, pv["Доска"], 4);
        Assert.Equal(2d, pv["Пётр"], 4);
        Assert.Equal(10d, pv["Пила"], 4);
        Assert.Equal(10d, pv["Иван"], 4);
        Assert.All(back.Finds.Where(f => f.IsFind && f.Name.Trim() is "Стол" or "Доска"), f => Assert.False(f.OtherSide));
    }

    /// <summary>
    /// ТЕСТ 485 (решения пользователя, 26.10.2026): на притушенных пунктах галочки снимаются – выбор трудовой связи снимает их с вещественных
    /// измерителей, «Стоимости», пользовательских, второго накопителя и «Тр»; переход на вещественную связь снимает их с Ов и Пв. Сохранённый
    /// прежде отчёт с трудовой связью и лишними галочками читается без них.
    /// </summary>
    [Fact]
    public void р_Тест485_галочки_притушенных_снимаются()
        => UiThread.Run(() =>
        {
            var vm = new AL.ViewModels.TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), 0, string.Empty);
            vm.UseQuantity = vm.UseMass = vm.UseSum = vm.UseCost = vm.UseLabor = vm.UseSpent = vm.UseConsumed = true;
            (bool K, bool M, bool N, bool Cost, bool Tr, bool Ov, bool Pv) Checks()
                => (vm.UseQuantity, vm.UseMass, vm.UseSum, vm.UseCost, vm.UseLabor, vm.UseSpent, vm.UseConsumed);

            vm.TrackedLabor = true;
            Assert.Equal((false, false, false, false, false, true, false), Checks());
            vm.TrackedToTools = true;
            Assert.Equal((false, false, false, false, false, false, true), Checks());
            vm.TrackedSubstance = true;
            Assert.Equal((false, false, false, false, false, false, false), Checks());

            // Прежний отчёт: «Орудие 🡪 Предмет» и галочки на К и Пв – читается только с Ов.
            var saved = vm.BuildSaved("Прежний 485");
            saved.Tracked = 1;
            saved.UseQuantity = saved.UseConsumed = true;
            saved.UseSpent = false;
            var loaded = new AL.ViewModels.TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(),
                0, string.Empty, saved);
            Assert.Equal((false, false, false, false, false, true, false),
                (loaded.UseQuantity, loaded.UseMass, loaded.UseSum, loaded.UseCost, loaded.UseLabor, loaded.UseSpent, loaded.UseConsumed));

            // Вещественный отчёт с Ов читается как есть.
            var substance = vm.BuildSaved("Вещество 485");
            substance.UseSpent = true;
            var plain = new AL.ViewModels.TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(),
                0, string.Empty, substance);
            Assert.True(plain.UseSpent);
        });

    /// <summary>ТЕСТ 471 (окно): поля «Часы выбранного объекта» нет – доля в столбцах Ов и Пв итога.</summary>
    [Fact]
    public void и_Тест471_окно()
    {
        Seed();
        UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var vm = new AL.ViewModels.TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, Fact("Стол").Id, "Стол");
            vm.TrackedToTools = true;
            vm.StopAfterTake = false;
            vm.UseQuantity = vm.UseMass = vm.UseSum = vm.UseVolume = vm.UseLength = vm.UseArea = false;
            vm.UseConsumed = true;   // «Предмет 🡨 Орудие» – единственный измеритель Пв (26.10.2026)
            vm.ConsumedMode = 0;
            vm.Levels.Add(new AL.ViewModels.TraceField("Название", false) { Section = "Объекты" });
            vm.ShowCommand.Execute(null);
            var row = vm.ResultView!.Cast<System.Data.DataRowView>().First(r => r[0].ToString()!.Trim() == "Пётр");
            Assert.Equal(AL.ViewModels.TraceSetupViewModel.Text(2m, AL.ViewModels.TraceColumns.ConsumedColumn),
                row[AL.ViewModels.TraceColumns.ConsumedColumn]?.ToString());
        });
    }
}
