using System.IO;
using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;
using AL.Views;
using Microsoft.Extensions.Options;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ПОЖЕЛАНИЯ ПОЛЬЗОВАТЕЛЯ 15.10.2026.
/// Тест 273: окно Ctrl+Delete (ручное выбытие) – значок «Вернуться в предыдущее окно», левее помощи.
/// Тест 274: «Коэффициенты» и «Архив цен» – строка поиска растянута влево до значков правки; прочие справочники – прежние 228.
/// </summary>
[Collection("Настройки программы")]
public sealed class UserRequests1015Tests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void Тест273_окно_CtrlDelete_со_значком_возврата()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "src", "AL", "Views", "ManualDepartureView.xaml")))
        {
            dir = Path.GetDirectoryName(dir);
        }

        Assert.NotNull(dir);
        var xaml = File.ReadAllText(Path.Combine(dir!, "src", "AL", "Views", "ManualDepartureView.xaml"));
        Assert.Contains("<views:BackButton", xaml);
    }

    [Fact]
    public void Тест274_строка_поиска_до_значков()
        => UiThread.Run(() =>
        {
            var dialog = new MainHost.DialogStub();
            var shell = new MainHost.ShellStub();
            var catalog = new ObjectsRefViewModel(Options.Create(_db.DbOptions), _db.Repo, dialog, shell);
            catalog.Load();
            var price = catalog.CreatePriceView();
            price.Load();
            var archive = PriceArchiveViewModel.Create(_db.Repo, dialog, shell, 1);
            archive.Load();

            Assert.False(catalog.StretchSearch);
            Assert.True(price.StretchSearch);
            Assert.True(archive.StretchSearch);
            var fixedWidth = SearchWidths(catalog);
            Assert.Equal(228d, fixedWidth.Before, 0);
            Assert.Equal(228d, fixedWidth.After, 0);
            foreach (var vm in new ReferenceTableViewModel[] { price, archive })
            {
                // После добавления отборов поиск занимает оставшееся место, а не фиксированные 500 пикселей.
                var width = SearchWidths(vm);
                Assert.True(width.Before > 0);
                Assert.InRange(width.After - width.Before, 199d, 201d);
            }
        });

    private static (double Before, double After) SearchWidths(ReferenceTableViewModel vm)
    {
        var view = new ReferenceTableView { DataContext = vm };
        var window = new Window { Content = view, Width = 1200, Height = 700, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
        window.Show();
        UiThread.DoEvents();
        try
        {
            var search = UiThread.Find<TextBox>(view).First(t => t.Style == (Style)view.FindResource("SearchBox") && t.IsVisible);
            var field = (FrameworkElement)search.Parent;
            var before = field.ActualWidth;
            window.Width += 200;
            UiThread.DoEvents();
            return (before, field.ActualWidth);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// ТЕСТ 275: заголовок первого окна «Добавить» – «1. Выбрать объекты: Добавить (Пл.+)» (прежде точка в «Пл.» считалась точкой
    /// после номера, и выходило «…: +)»).
    /// </summary>
    [Fact]
    public void Тест275_заголовок_Добавить()
        => UiThread.Run(() =>
        {
            var dialog = new MainHost.DialogStub();
            var shell = new MainHost.ShellStub();
            var catalog = new ObjectsRefViewModel(Options.Create(_db.DbOptions), _db.Repo, dialog, shell);
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var engine = new AddOperationViewModel(catalog, _db.Repo, state, dialog, shell);
            var add = new AddObjectsViewModel(engine, _db.Repo, state, dialog, shell);
            Assert.Equal("1. Объекты", add.HeaderText);
        });

    /// <summary>
    /// ТЕСТ 277: первое окно «Выполнить работу» – вопрос «орудия ли это» не задаётся, если каждый выбранный объект – субъект, вещь под
    /// необязательством или вещь с Ов &gt; 0; иначе задаётся.
    /// </summary>
    [Fact]
    public void Тест277_вопрос_первого_окна_Выполнить_работу()
    {
        var at = new DateTime(2026, 1, 1, 10, 0, 0);
        _db.Repo.EnsureSelfSubjectObject();
        int Add(string name)
        {
            var id = _db.Repo.FindId("Справочник объектов", "Название", name) is { } f
                ? Convert.ToInt32(f)
                : _db.Repo.InsertReturningId("Справочник объектов", new System.Collections.Generic.Dictionary<string, object?> { ["Название"] = name });
            _db.Repo.AddObjectsWithMerge(_db.Me, null, at, new[] { new AL.Data.ObjectAddData(id, at, 1, null, null) },
                Array.Empty<AL.Data.PhaseValueData>(), Array.Empty<AL.Data.PhaseValueData>());
            return _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name).Max(i => i.Id);
        }

        int Live(string name) => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name && !i.Planned).Max(i => i.Id);
        int NameRef(string name) => Convert.ToInt32(_db.Repo.FindId("Справочник объектов", "Название", name));

        var saw = Add("Пила");
        var board = Add("Доска");
        var hammer = Add("Молоток");
        var me = Live("Я сам");
        using (TestBase.Reserve(true))
        {
            _db.Repo.DeleteObjectParts(new[] { new AL.Data.MergePartInput(hammer, true, null, null, null) },
                at.AddHours(1), at.AddYears(1), null, Array.Empty<AL.Data.PhaseValueData>(), Array.Empty<AL.Data.PhaseValueData>());
        }

        hammer = Live("Молоток");
        UiThread.Run(() =>
        {
            var vm = new WorkToolsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, new MainHost.DialogStub(),
                new MainHost.ShellStub());
            Assert.True(vm.LookLikeTools(new[] { me }));                   // а) субъект
            Assert.True(vm.LookLikeTools(new[] { hammer }));               // б) под необязательством
            Assert.False(vm.LookLikeTools(new[] { saw }));                 // вещь без резерва и Ов = 0 – вопрос
            Assert.False(vm.LookLikeTools(new[] { me, board }));           // хотя бы один не похож – вопрос
        });

        // в) пила поработала орудием – Ов > 0.
        _db.Repo.PerformWork(new AL.Data.WorkDoneInput(_db.Me, new[] { new AL.Data.WorkToolInput(saw, 2d) }, new[] { board },
                Array.Empty<AL.Data.WorkPayment>(), new AL.Data.ExchangeSideInput(at.AddHours(2), at.AddHours(2), null,
                    Array.Empty<AL.Data.PhaseValueData>(), Array.Empty<AL.Data.PhaseValueData>(), Array.Empty<AL.Data.PhaseValueData>()),
                at.AddHours(2)),
            new[] { 2d });
        var sawNow = Live("Пила");
        UiThread.Run(() =>
        {
            var vm = new WorkToolsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, new MainHost.DialogStub(),
                new MainHost.ShellStub());
            Assert.True(vm.LookLikeTools(new[] { sawNow }));
        });

        // ТЕСТ 307 (решение пользователя, 16.10.2026): признак орудия – поле «Статья». Доске статью «Орудия труда» выбрали (с 17.10.2026 – в «Свойствах объектов») –
        // орудие и для «Выполнить работу», и для вопроса о пище «Потребить» (прежний признак – резерв либо Ов – её не узнавал).
        var boardNow = Live("Доска");
        Assert.Empty(WorkToolsViewModel.ToolLikeIds(_db.Repo, _db.Repo.GetObjectsInfo(new[] { boardNow })));
        _db.Repo.SetNameArticle(NameRef("Доска"), AL.Data.ObjectArticle.Tools);   // статья – в «Свойствах объектов» (17.10.2026)
        boardNow = Live("Доска");
        Assert.Equal(new[] { boardNow }, WorkToolsViewModel.ToolLikeIds(_db.Repo, _db.Repo.GetObjectsInfo(new[] { boardNow })));
        UiThread.Run(() =>
        {
            var vm = new WorkToolsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, new MainHost.DialogStub(),
                new MainHost.ShellStub());
            Assert.True(vm.LookLikeTools(new[] { boardNow }));
        });

        // И наоборот (замечание пользователя): пилу-орудие перевели в «Запасы» – орудием больше не считается.
        var sawTool = Live("Пила");
        Assert.Equal(new[] { sawTool }, WorkToolsViewModel.ToolLikeIds(_db.Repo, _db.Repo.GetObjectsInfo(new[] { sawTool })));
        _db.Repo.SetNameArticle(NameRef("Пила"), AL.Data.ObjectArticle.Stocks);
        sawTool = Live("Пила");
        Assert.Empty(WorkToolsViewModel.ToolLikeIds(_db.Repo, _db.Repo.GetObjectsInfo(new[] { sawTool })));
    }

    /// <summary>
    /// ТЕСТ 291 (ошибка пользователя, 15.10.2026): окно выбора «Собрать» открыто раньше сборки (момент отбора – прежний «сейчас»);
    /// после сборки список перечитывается простым чтением (путь переноса на пункт меню) – израсходованные сборкой объекты не
    /// показываются выбывшими (притушенными), итог сборки в списке есть. Момент по умолчанию догоняет «сейчас» при всяком чтении;
    /// заданный пользователем – нет.
    /// </summary>
    [Fact]
    public void Тест291_после_сборки_выбывших_нет()
    {
        var t0 = DateTime.Now.AddMinutes(-30);
        t0 = new DateTime(t0.Year, t0.Month, t0.Day, t0.Hour, t0.Minute, 0);
        int Add(string name)
        {
            var id = _db.Repo.InsertReturningId("Справочник объектов", new System.Collections.Generic.Dictionary<string, object?> { ["Название"] = name });
            _db.Repo.AddObjectsWithMerge(_db.Me, null, t0, new[] { new AL.Data.ObjectAddData(id, t0, 1, null, null, 0d) },
                Array.Empty<AL.Data.PhaseValueData>(), Array.Empty<AL.Data.PhaseValueData>());
            return _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == name).Id;
        }

        var nails = Add("Гвозди");
        var boards = Add("Доски");
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var collect = main.FindPage<MergeObjectsViewModel>()!;
            main.Navigate(collect);
            collect.Activate();
            AL.Services.AppClock.UseSystemTime = false;
            var clock = DateTime.Now;
            AL.Services.AppClock.Custom = clock;
            try
            {
                collect.Load();
                Assert.Equal(2, collect.View!.Count);

                // Сборка – позже открытия окна.
                clock = clock.AddMinutes(5);
                AL.Services.AppClock.Custom = clock;
                _db.Repo.MergeObjectParts(
                    new[] { new AL.Data.MergePartInput(nails, WholeObject: true, null, null, null),
                            new AL.Data.MergePartInput(boards, WholeObject: true, null, null, null) },
                    clock, clock, "Гвозди-Доски", new System.Collections.Generic.Dictionary<string, object?>(), null,
                    Array.Empty<AL.Data.PhaseValueData>(), Array.Empty<AL.Data.PhaseValueData>(), Array.Empty<AL.Data.PhaseValueData>(),
                    mix: false, newSum: null, newQty: 1, newMass: null);

                collect.Load();   // как путь переноса на пункт меню прежде
                var rows = collect.View!.Cast<System.Data.DataRowView>().ToList();
                var names = rows.Select(r => r["Название"]?.ToString()?.Trim()).ToList();
                Assert.DoesNotContain(rows, r => r.Row.Table.Columns.Contains("Дата выбытия") && r["Дата выбытия"] is DateTime);
                Assert.DoesNotContain("Гвозди", names);
                Assert.DoesNotContain("Доски", names);
                Assert.Contains("Гвозди-Доски", names);
                Assert.False(collect.DateFilterChanged);   // поле показывает новый «сейчас», рамки нет
            }
            finally
            {
                AL.Services.AppClock.UseSystemTime = true;
            }
        });
    }

    /// <summary>
    /// ТЕСТ 292 (ошибка, найденная сверкой отчётов «Трассировки» пользователя с рабочей базой, 15.10.2026): «Брать одну штуку» кучи – и
    /// объект, и доля штуки. Куча 10 огурцов, один удалён – остаток 9 (служебное разделение): «одна штука» – 1 огурец, а не 10 (прежде доля
    /// штуки отбрасывалась, и показывалась вся исходная куча); «куча целиком» – 9.
    /// </summary>
    [Fact]
    public void Тест292_одна_штука_кучи_с_долей()
    {
        var at = new DateTime(2026, 1, 1, 10, 0, 0);
        var catalog = _db.Repo.InsertReturningId("Справочник объектов", new System.Collections.Generic.Dictionary<string, object?> { ["Название"] = "Огурец" });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, at, new[] { new AL.Data.ObjectAddData(catalog, at, 10, null, null, 0d) },
            Array.Empty<AL.Data.PhaseValueData>(), Array.Empty<AL.Data.PhaseValueData>());
        int Live() => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Огурец").Id;
        _db.Repo.DeleteObjectParts(new[] { new AL.Data.MergePartInput(Live(), false, 1, null, null) }, at.AddHours(1), at.AddHours(1), null,
            Array.Empty<AL.Data.PhaseValueData>(), Array.Empty<AL.Data.PhaseValueData>());
        var heap = Live();
        Assert.Equal(9, _db.Repo.GetObjectsInfo(new[] { heap })[0].Quantity);

        var rules = AL.Data.TraceOperations.ByKind(Enum.GetValues<AL.Data.LinkKind>().ToDictionary(k => k, _ => AL.Data.TraceWay.Node));
        double Count(bool unit) => _db.Repo.Trace(new AL.Data.TraceRequest(heap, unit, rules, 50,
                new[] { new AL.Data.TraceCondition("Сч", new[] { "Элементарный" }) }, true, true, false))
            .Finds.Where(f => f.IsFind).Sum(f => (f.Share ?? double.NaN) * (double)(f.Own.Qty ?? 0));

        Assert.Equal(1d, Count(unit: true), 4);
        Assert.Equal(9d, Count(unit: false), 4);
    }

    /// <summary>
    /// ТЕСТ 293 (решение пользователя, 15.10.2026): параметр «Вычислять (в операциях) Вещественный состав и Составные части для множественных
    /// объектов» удалён 02.11.2026. Куча из двух столов (у каждого 4 ножки): и отчётный, и операционный путь
    /// показывают 8 ножек, даже если в старых настройках оставлено «одна штука».
    /// </summary>
    [Fact]
    public void Тест293_состав_выбранного_объекта_не_зависит_от_старого_параметра()
    {
        var was = AL.Services.UserSettings.Current.CompositionForSingleUnit;
        try
        {
            var at = new DateTime(2026, 1, 1, 10, 0, 0);
            var leg = _db.Repo.InsertReturningId("Справочник объектов", new System.Collections.Generic.Dictionary<string, object?> { ["Название"] = "Ножка" });
            var top = _db.Repo.InsertReturningId("Справочник объектов", new System.Collections.Generic.Dictionary<string, object?> { ["Название"] = "Столешница" });
            int Live(string name) => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name).Max(i => i.Id);
            for (var i = 0; i < 2; i++)
            {
                var t = at.AddHours(i * 2);
                _db.Repo.AddObjectsWithMerge(_db.Me, null, t, new[] { new AL.Data.ObjectAddData(leg, t, 4, null, null, 0d), new AL.Data.ObjectAddData(top, t, 1, null, null, 0d) },
                    Array.Empty<AL.Data.PhaseValueData>(), Array.Empty<AL.Data.PhaseValueData>());
                _db.Repo.MergeObjectParts(new[] { new AL.Data.MergePartInput(Live("Ножка"), WholeObject: true, null, null, null),
                        new AL.Data.MergePartInput(Live("Столешница"), WholeObject: true, null, null, null) },
                    t.AddHours(1), t.AddHours(1), "Стол", new System.Collections.Generic.Dictionary<string, object?>(), null,
                    Array.Empty<AL.Data.PhaseValueData>(), Array.Empty<AL.Data.PhaseValueData>(), Array.Empty<AL.Data.PhaseValueData>(),
                    mix: false, newSum: null, newQty: 1, newMass: null);
            }

            var table = Live("Стол");
            Assert.Equal(2, _db.Repo.GetObjectsInfo(new[] { table })[0].Quantity);
            AL.Services.UserSettings.Current.CompositionForSingleUnit = true;

            static System.Collections.Generic.IEnumerable<AL.Data.ObjectHistoryItem> Walk(AL.Data.ObjectHistoryItem n) => new[] { n }.Concat(n.Children.SelectMany(Walk));
            int Legs(bool? single) => Walk(_db.Repo.GetComposition(table, 50, single)!)
                .Where(n => n.Name.Trim() == "Ножка").Sum(n => n.Quantity ?? 0);
            Assert.Equal(8, Legs(false));   // отчёт «Составные части»
            Assert.Equal(8, Legs(null));    // окно частей «Разобрать» – выбранный объект целиком
            Assert.Equal(8, _db.Repo.GetMaterialComposition(table, singleUnit: false).Parts.Where(p => p.Name.Trim() == "Ножка").Sum(p => p.Quantity));
            Assert.Equal(8, _db.Repo.GetMaterialComposition(table).Parts.Where(p => p.Name.Trim() == "Ножка").Sum(p => p.Quantity));
        }
        finally
        {
            AL.Services.UserSettings.Current.CompositionForSingleUnit = was;
        }
    }

    /// <summary>
    /// ТЕСТ 465 (ошибка пользователя, 23.10.2026: «Предмет: какие орудия на него воздействовали» с «одной штукой» не видел Сервант,
    /// Табуретку, Стул). Куча 3 серванта, на неё начислен труд («Работа выполнена» – акт «Начислить труд»), один удалён – остаток 2: все
    /// партии ведут к исходной куче (до акта труда). «Одна штука» прежде переходила к ней и теряла акт; теперь штука – доля самой кучи.
    /// </summary>
    [Fact]
    public void Тест465_одна_штука_кучи_одного_истока_проходит_поздние_события()
    {
        _db.Repo.EnsureSelfSubjectObject();
        var at = new DateTime(2026, 1, 1, 10, 0, 0);
        var catalog = _db.Repo.InsertReturningId("Справочник объектов", new System.Collections.Generic.Dictionary<string, object?> { ["Название"] = "Сервант" });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, at, new[] { new AL.Data.ObjectAddData(catalog, at, 3, null, null, 0.25d) },
            Array.Empty<AL.Data.PhaseValueData>(), Array.Empty<AL.Data.PhaseValueData>());
        int Live() => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Сервант").Id;
        var afterLabor = Live();
        Assert.Equal(34, _db.Repo.GetObjectLinks(afterLabor).OperationNumber);      // версия, созданная актом «Начислить труд»
        _db.Repo.DeleteObjectParts(new[] { new AL.Data.MergePartInput(Live(), false, 1, null, null) }, at.AddHours(1), at.AddHours(1), null,
            Array.Empty<AL.Data.PhaseValueData>(), Array.Empty<AL.Data.PhaseValueData>());
        var heap = Live();
        Assert.Equal(2, _db.Repo.GetObjectsInfo(new[] { heap })[0].Quantity);

        var rules = AL.Data.TraceOperations.ByKind(Enum.GetValues<AL.Data.LinkKind>().ToDictionary(k => k, _ => AL.Data.TraceWay.Node));
        var result = _db.Repo.Trace(new AL.Data.TraceRequest(heap, true, rules, 50,
            new[] { new AL.Data.TraceCondition("Сч", new[] { "Составной" }) }, true, true, false));
        var visited = result.Visited.ToDictionary(v => v.ObjectId, v => v.Share);
        Assert.True(visited.ContainsKey(heap));                                      // обход начинается с самой кучи
        Assert.Equal(0.5d, visited[heap]!.Value, 4);                                 // одна штука из двух
        Assert.True(visited.ContainsKey(afterLabor));                                // и проходит акт труда
    }
}
