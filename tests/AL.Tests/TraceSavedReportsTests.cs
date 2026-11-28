using System.Data;
using System.Text.Json;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 249 – СОХРАНЁННЫЕ ОТЧЁТЫ «ТРАССИРОВКИ» (решение пользователя, 13.10.2026). Пункт меню «4. Трассировка» (под «Остатками и
/// оборотами») – отчёты пользователя без «Показать»; настройка без объекта лишь сохраняет; сохранённый отчёт – в кнопке-списке
/// «1. Объекты», где строится по объекту сразу.
/// а) настройка без объекта: «Дальше» на второй странице не строит (кнопки нет), отчёт сохраняется;
/// б) сохранённое читается назад без потерь (все строки, правила, условия, уровни, данные, вывод);
/// в) запуск по объекту – сразу итог (третья страница), «Назад» закрывает окно;
/// г) список пункта меню – копия «Отчётов пользователя» без «Показать»: заголовок «1. Отчёты пользователя: Трассировка», поиск, «Настроить»
///    (Ctrl – без привязки), «Добавить» (название, затем настройка), переименование (выбранный в кнопке следует за именем), удаление;
/// д) меню: «3. Остатки и обороты», «4. Трассировка», «6. Извещения» (с отчётами пользователя в первом окне «3. Остатков и оборотов»).
/// </summary>
[Collection("Настройки программы")]
public sealed class TraceSavedReportsTests : IDisposable
{
    private readonly TestBase _db = new();
    private static readonly DateTime T0 = new(2026, 5, 1, 10, 0, 0);
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public TraceSavedReportsTests()
    {
        AppClock.UseSystemTime = false;
        AppClock.Custom = T0.AddDays(10);
        UserSettings.Current.SavedTraceReports.Clear();
        UserSettings.Current.ChosenTraceReport = null;
        TraceReportStore.Reload();
    }

    public void Dispose()
    {
        UserSettings.Current.SavedTraceReports.Clear();
        UserSettings.Current.ChosenTraceReport = null;
        TraceReportStore.Reload();
        AppClock.UseSystemTime = true;
        _db.Dispose();
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name && !i.Planned).Max(i => i.Id);

    private int Seed()
    {
        var aa = _db.AddSubject("АА");
        var t1 = T0.AddHours(1);
        _db.Repo.ReceiveObjects(_db.Me, aa, new[] { new PlannedExchangeItem("Доска", 0, 2m) },
            new ExchangeSideInput(t1, t1, null, NoValues, NoValues, NoValues));
        _db.Repo.AddObjectsWithMerge(_db.Me, null, t1,
            new[] { new ObjectAddData(CatalogRef("Гвоздь"), t1, 10, null, null) }, NoValues, NoValues);
        var t2 = T0.AddHours(2);
        _db.Repo.MergeObjectParts(
            new[] { new MergePartInput(Live("Доска"), WholeObject: true, null, null, null),
                    new MergePartInput(Live("Гвоздь"), WholeObject: true, null, null, null) },
            t2, t2, "Стол", new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: false, newSum: null, newQty: 1, newMass: null);
        return Live("Стол");
    }

    private static string Json(SavedTraceReport r) => JsonSerializer.Serialize(r);

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void Настройки_времени_сохраняются_при_повторном_открытии(int tracked)
    {
        UiThread.Run(() =>
        {
            var setup = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), 0, string.Empty);
            setup.Tracked = tracked;
            setup.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
            setup.UseConsumed = setup.UseSpent = true;
            setup.ConsumedMode = setup.SpentMode = 1;
            setup.NextCommand.Execute(null);
            setup.ReportName = "Время";
            setup.SaveReportCommand.Execute(null);

            var saved = Assert.Single(TraceReportStore.Reports);
            Assert.True(saved.UseConsumed);
            Assert.True(saved.UseSpent);
            var persisted = JsonSerializer.Deserialize<SavedTraceReport>(Json(saved))!;
            var reopened = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), 0, string.Empty, persisted);
            Assert.True(reopened.UseConsumed);
            Assert.True(reopened.UseSpent);
            Assert.Equal(1, reopened.ConsumedMode);
            Assert.Equal(1, reopened.SpentMode);

            reopened.Tracked = 1;
            reopened.LoadFrom(persisted);
            Assert.True(reopened.UseConsumed);
            Assert.True(reopened.UseSpent);
        });
    }

    private static List<string> Rows(DataView? view)
        => view is null ? new List<string>() : view.Cast<DataRowView>().Select(r => $"{r[0]}|{r["К"]}").ToList();

    /// <summary>
    /// ТЕСТ 343 (решения пользователя, 17.10.2026): «Сеть» – кнопкой (переключатель снят тем же днём): отчёт открывается таблицей, кнопка
    /// открывает сеть поверх; условие перетаскивается из «Условий забора данных» в «Дополнительные условия останова» копией.
    /// </summary>
    /// <summary>
    /// ТЕСТ 383 (ошибка пользователя, 19.10.2026): «Отчетная иерархия» – добавить второй уровень и передвинуть «▲»: после Move WPF давал
    /// переставленной строке номер 999, ступень уезжала вправо (пустая выделенная строка, горизонтальная прокрутка). Номера строк – 0, 1.
    /// </summary>
    [Fact]
    public void Тест383_ступени_иерархии_после_перестановки()
    {
        UiThread.Run(() =>
        {
            var setup = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), 0, string.Empty);
            setup.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
            setup.Levels.Add(new TraceField("Имя", false) { Section = "Субъекты" });
            var list = new System.Windows.Controls.ListBox { AlternationCount = 1000, ItemsSource = setup.Levels, Width = 300, Height = 200 };
            var window = new System.Windows.Window { Content = list, Width = 400, Height = 300, ShowInTaskbar = false, WindowStyle = System.Windows.WindowStyle.None };
            window.Show();
            try
            {
                UiThread.DoEvents();
                setup.SelectedLevel = setup.Levels[1];
                setup.LevelUpCommand.Execute(null);
                UiThread.DoEvents();
                Assert.Equal("Имя", setup.Levels[0].Name);
                Assert.Same(setup.Levels[0], setup.SelectedLevel);
                for (var i = 0; i < setup.Levels.Count; i++)
                {
                    var row = (System.Windows.DependencyObject)list.ItemContainerGenerator.ContainerFromItem(setup.Levels[i]);
                    Assert.Equal(i, System.Windows.Controls.ItemsControl.GetAlternationIndex(row));
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Тест343_кнопка_сети_условие_копируется()
    {
        var table = Seed();
        UiThread.Run(() =>
        {
            var setup = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), 0, string.Empty);
            setup.ApplySample("Составные части");
            var take = Assert.Single(setup.Conditions);
            var stops = setup.StopConditions.Count;
            setup.CopyCondition(take, toStop: true);
            Assert.Equal(stops + 1, setup.StopConditions.Count);
            Assert.Equal(take.Field.Name, setup.StopConditions.Last().Field.Name);
            Assert.Single(setup.Conditions);   // исходное остаётся
            setup.DetailFields.Add(new TraceField("Название", false) { Section = "Объекты" });   // без полей «Детализация» притушена (19.10.2026)
            setup.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });   // иерархия обязательна (19.10.2026)
            setup.ReportName = "Режим";
            setup.SaveReportCommand.Execute(null);

            var shell = new MainHost.ShellStub();
            var run = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, table, "Стол", TraceReportStore.Find("Режим"));
            run.RunSaved();
            Assert.Same(run, Assert.Single(shell.Contents));   // по умолчанию – таблица
            Assert.Contains("3", run.ResultModes);
            run.ResultMode = 3;
            Assert.IsType<TraceHistoryViewModel>(shell.Contents.Last());
            UiThread.DoEvents();
            Assert.Equal(0, run.ResultMode);   // после «Сети» переключатель – на прежнем режиме
            // ТЕСТ 385: в «Сети» – тот же переключатель вместо «Назад»; «Форма» закрывает сеть, итог – формой.
            var net = (TraceHistoryViewModel)shell.Contents.Last();
            Assert.Equal(run.ResultModes, net.ResultModes);
            Assert.Equal(3, net.ResultMode);
            net.ResultMode = 1;
            Assert.True(run.IsFormMode);
            run.ResultMode = 0;

            // ТЕСТ 382 (ошибки пользователя, 19.10.2026): «Сеть» – в переключателе режима, к «Таблице» и «Форме»; «Детализация» меню не
            // блокирует – иначе переход по меню («Посмотреть операцию», цену, валюту) не закрывал её, и она оставалась поверх.
            Assert.Equal("0,1,3", run.ResultModes);
            run.ResultSelected = run.ResultView![0];
            run.ShowDetailCommand.Execute(null);
            var detail = Assert.IsType<TraceDetailViewModel>(shell.Contents.Last());
            Assert.DoesNotContain(detail, shell.MenuBlocking);
        });
    }

    [Fact]
    public void Сохранить_прочитать_построить()
    {
        var table = Seed();
        UiThread.Run(() =>
        {
            // а) настройка без объекта.
            var shell = new MainHost.ShellStub();
            var setup = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, 0, string.Empty);
            Assert.False(setup.HasRoot);
            Assert.Equal("2. Трассировка (без имени)", setup.HeaderText);
            Assert.True(setup.ShareBySource);   // умолчания нового отчёта – «Доля» и «одна штука» (решение пользователя, 14.10.2026)
            Assert.True(setup.HeapUnit);
            setup.ApplySample("Составные части");
            setup.CountShare = true;   // один «Метод подсчета» (25.10.2026): образец ставит «долю» и «кучу целиком» порознь
            setup.Levels.Add(new TraceField("Имя", false) { Section = "Субъекты" });
            setup.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
            setup.NextCommand.Execute(null);
            Assert.False(setup.ShowsBuildButton);
            setup.ReportName = "  состав  стола ";
            setup.SaveReportCommand.Execute(null);
            var saved = Assert.Single(TraceReportStore.Reports);
            Assert.Equal("Состав стола", saved.Name);
            Assert.Equal("3. Трассировка (Состав стола)", setup.HeaderText);   // окна правил нет (18.10.2026)

            // б) прочитанное назад – то же самое (образец «Себестоимость» снят 14.10.2026).
            var again = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, 0, string.Empty, saved);
            Assert.Equal(Json(saved), Json(again.BuildSaved(saved.Name)));

            // в) запуск по объекту – сразу итог.
            var runShell = new MainHost.ShellStub();
            var run = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), runShell, table, "Стол", saved);
            run.RunSaved();
            Assert.Same(run, Assert.Single(runShell.Contents));
            Assert.Equal(TraceSetupViewModel.ResultPage, run.Page);
            Assert.Equal("2. Состав стола: Стол", run.HeaderText);
            run.AllExpanded = false;   // итог открыт раскрытым (21.10.2026) – здесь проверяется верхний уровень
            Assert.Equal(new[] { "Я сам|12", "Итого|12" }, Rows(run.ResultView));
            run.BackCommand.Execute(null);
            Assert.Equal(TraceSetupViewModel.ResultPage, run.Page);   // «Назад» закрывает окно, а не листает настройку

            // г) список пункта меню: переименование и удаление.
            var list = new TraceReportsViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell);
            list.Reload();
            Assert.Equal("1. Отчёты пользователя: Трассировка", list.HeaderText);
            Assert.Null(list.Selected);   // список сам ничего не выделяет, как «Отчёты пользователя»
            list.SearchText = "сто";
            Assert.Same(saved, Assert.Single(list.Reports));
            list.SearchText = "нет такого";
            Assert.Empty(list.Reports);
            list.ClearSearchCommand.Execute(null);
            list.Selected = saved;
            UserSettings.Current.ChosenTraceReport = saved.Name;
            Assert.True(list.ApplyRename(saved, "Стол по владельцам"));
            Assert.Equal("Стол по владельцам", UserSettings.Current.ChosenTraceReport);
            Assert.False(list.ApplyRename(saved, " "));
            list.Configure(unbound: false);
            var opened = Assert.IsType<TraceSetupViewModel>(shell.Contents.Last());
            Assert.Equal("Стол по владельцам", opened.ReportName);
            list.Configure(unbound: true);   // Ctrl – без привязки
            Assert.Equal(string.Empty, Assert.IsType<TraceSetupViewModel>(shell.Contents.Last()).ReportName);
            Assert.Null(list.CheckNewName("стол по владельцам"));   // название занято
            Assert.Equal("Новый", list.CheckNewName(" новый "));
            list.StartNew("Новый");
            Assert.Equal("Новый", Assert.IsType<TraceSetupViewModel>(shell.Contents.Last()).ReportName);
            Assert.NotNull(TraceReportStore.Find("Новый"));   // «Добавить» – отчёт сразу в списке, с настройками по умолчанию
            Assert.Equal("Новый", list.Selected?.Name);
            list.DeleteCommand.Execute(list.Selected);
            list.DeleteCommand.Execute(saved);
            Assert.Empty(TraceReportStore.Reports);
            Assert.Null(list.Selected);
            Assert.Null(UserSettings.Current.ChosenTraceReport);
        });
    }

    /// <summary>е) Кнопка-список «1. Объекты» в настоящем окне следует за списком: «Добавить» в «4. Трассировка» – отчёт в кнопке сразу.</summary>
    [Fact]
    public void е_Кнопка_следует_за_списком()
        => UiThread.Run(() =>
        {
            var button = new AL.Views.TraceReportButton();
            var window = new System.Windows.Window { Content = button, Width = 400, Height = 200, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -2000, Top = -2000 };
            window.Show();
            try
            {
                UiThread.DoEvents();
                Assert.False(button.MainEnabled);
                var list = new TraceReportsViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub());
                list.Reload();
                list.StartNew("Склад по годам");
                UiThread.DoEvents();
                Assert.True(button.MainEnabled);
                Assert.Equal("Склад по годам", button.MainText);
                list.Selected = list.Reports.Single();
                Assert.True(list.ApplyRename(list.Selected, "Склад"));
                Assert.Equal("Склад", button.MainText);
                list.DeleteCommand.Execute(list.Selected);
                Assert.False(button.MainEnabled);
            }
            finally
            {
                window.Close();
            }
        });

    /// <summary>
    /// ТЕСТ 259 – «СКРЫТЬ/ПОКАЗАТЬ ОТЧЁТ» (решение пользователя, 14.10.2026): скрытый отчёт остаётся в «4. Трассировка», но в кнопке-списке
    /// «1. Объекты» отсутствует (и выбранным не бывает); пересохранение из настройки скрытость не снимает; «Показать» возвращает.
    /// </summary>
    [Fact]
    public void Тест259_Скрыть_показать_отчёт()
        => UiThread.Run(() =>
        {
            var button = new AL.Views.TraceReportButton();
            var window = new System.Windows.Window { Content = button, Width = 400, Height = 200, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -2000, Top = -2000 };
            window.Show();
            try
            {
                var list = new TraceReportsViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub());
                list.Reload();
                list.StartNew("Альфа");
                list.StartNew("Бета");
                UiThread.DoEvents();
                Assert.Equal("Альфа", button.MainText);

                list.Selected = list.Reports.Single(r => r.Name == "Альфа");
                list.ToggleHiddenCommand.Execute(null);
                UiThread.DoEvents();
                Assert.True(list.Reports.Single(r => r.Name == "Альфа").Hidden);
                Assert.Equal(2, list.Reports.Count);   // в «4. Трассировка» скрытый остаётся
                Assert.Equal("Бета", button.MainText);
                var menu = button.OpenList();
                Assert.Equal(new[] { "2. Бета" }, menu.Items.OfType<System.Windows.Controls.MenuItem>().Select(i => i.Header.ToString()));
                menu.IsOpen = false;

                // Пересохранение из настройки скрытость не снимает.
                var setup = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), 0,
                    string.Empty, TraceReportStore.Find("Альфа"));
                Assert.True(setup.BuildSaved("Альфа").Hidden);

                // Последний показанный скрыт – кнопка притушена; «Показать» возвращает.
                list.Selected = list.Reports.Single(r => r.Name == "Бета");
                list.ToggleHiddenCommand.Execute(null);
                UiThread.DoEvents();
                Assert.False(button.MainEnabled);
                list.Selected = list.Reports.Single(r => r.Name == "Альфа");
                list.ToggleHiddenCommand.Execute(null);
                UiThread.DoEvents();
                Assert.False(list.Reports.Single(r => r.Name == "Альфа").Hidden);
                Assert.Equal("Альфа", button.MainText);
            }
            finally
            {
                window.Close();
            }
        });

    /// <summary>
    /// ж) ВКЛАДКИ «ПУТЬ» НЕТ (решение пользователя, 14.10.2026; прежде – свои свойства обхода «Начало ветви», «Источник» с ветвями,
    /// «Тип связи»): ярлыки – «Свойства», «Отношения», «Коэффициенты», «Служебные».
    /// </summary>
    [Fact]
    public void ж_Вкладки_Путь_нет()
        => UiThread.Run(() =>
        {
            var setup = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), 0, string.Empty);
            Assert.DoesNotContain(setup.LeftTabs.OfType<ReportTreeTab>(), t => t.Header == "Путь");
            Assert.Equal("Служебные", setup.LeftTabs.OfType<ReportTreeTab>().Last().Header);
        });

    /// <summary>
    /// к) Окно 2 – «Данные» (13.10.2026): ярлыки «Числовые измерители» (К…Н, у К, М, О, Д, П – единицы) и «Нечисловые параметры»; далее
    /// свойства (3), «Обход»/«Вывод» (4). Окно строится без ошибок разметки; единицы сохраняются с отчётом.
    /// </summary>
    [Fact]
    public void к_Окно_Данные()
        => UiThread.Run(() =>
        {
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), 0, string.Empty);
            var view = new AL.Views.TraceSetupView { DataContext = vm };
            var window = new System.Windows.Window { Content = view, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -3000, Top = -3000 };
            window.Show();
            try
            {
                UiThread.DoEvents();
                Assert.True(vm.IsPage0);
                Assert.Equal("2. Трассировка (без имени)", vm.HeaderText);
                var tabs = FindAll<System.Windows.Controls.TabItem>(view)
                    .Select(t => (t.Header as System.Windows.Controls.TextBlock)?.Text).ToList();
                Assert.Contains("Числовые измерители", tabs);
                Assert.Contains("Нечисловые параметры", tabs);
                Assert.DoesNotContain("Данные", tabs);
                // Скрытых настроек нет (решение пользователя, 14.10.2026): прежде жившие только в образцах – на экране; пользовательские измерители – списком полей.
                var checks = FindAll<System.Windows.Controls.ContentControl>(view).Select(c => c.Content as string).ToList();
                // Ов и Пв – как в «Остатках и оборотах», «Труд» – «Трудовой результат (Пв–Ов), время»; журнала «Амортизация» нет (14.10.2026).
                Assert.Contains("Отработанное время (Ов)", checks);
                Assert.Contains("Потребленное время (Пв)", checks);
                Assert.Contains("Трудовой результат (Тр = Пв – Ов), время", checks);
                Assert.DoesNotContain(checks, c => c?.Contains("Амортизац") == true);
                Assert.DoesNotContain(FindAll<System.Windows.Controls.TextBlock>(view), t => t.Text == "Числовые поля");
                // Окна 2 и 5 (решения пользователя, 14.10.2026): подписи разделов «Нечисловых параметров», «Список» и «Сеть (графы)» вместо
                // трёх видов, без «Ветвей, где ничего не найдено» и без «Собираем».
                var texts = FindAll<System.Windows.Controls.TextBlock>(view).Select(x => x.Text).ToList();
                // Один «Метод подсчета» вместо двух разделов (решение пользователя, 25.10.2026; тест 481).
                Assert.Contains("Метод подсчета", texts);
                Assert.DoesNotContain("Весовые и др. нештучные объекты", texts);
                Assert.DoesNotContain("Ветви, где ничего не найдено", texts);
                Assert.DoesNotContain("Собираем", texts);
                Assert.Contains("Брать долю, приходящуюся на текущий объект", checks);
                // «Вид» снят (17.10.2026): таблица и сеть – переключателем режима итога.
                Assert.DoesNotContain("Сеть (графы)", checks);
                Assert.DoesNotContain("Вид", texts);
                Assert.False(vm.NotFoundShow);
                // Окно 3 (17.10.2026): первая строка – «Корень», затем концы ветви вниз и операции.
                Assert.Equal("Корень", vm.Rules.First().Operation);
                Assert.Contains(vm.Rules, r => r.Operation == "Собрать");
                Assert.NotEmpty(vm.MassUnit.Items);
                Assert.NotEmpty(vm.SpentUnit.Items);
                Assert.NotEmpty(vm.ConsumedUnit.Items);
                // Тест 335 (решения пользователя, 17.10.2026; в ветке – 329): «Отслеживать связи» и «Направление обхода» – радиокнопками; при связях
                // «Орудие – предмет» и «Брать долю» вещественные измерители притушены (25.10.2026; прежде, с 17.10.2026, – нет); рамки Ов и Пв сняты 25.10.2026.
                var radios = FindAll<System.Windows.Controls.RadioButton>(view).Select(r => r.Content as string).ToList();
                Assert.Contains("Орудие 🡪 Предмет (труд)", radios);
                Assert.Contains("Вверх (в будущее)", radios);
                Assert.Contains(FindAll<System.Windows.Controls.TextBlock>(view), t => t.Text == "Отслеживать связи:");
                System.Windows.Controls.CheckBox Box(string text)
                    => FindAll<System.Windows.Controls.CheckBox>(view).First(c => c.Content as string == text);
                Assert.True(Box("Масса (М)").IsEnabled);
                vm.TrackedLabor = true;
                UiThread.DoEvents();
                Assert.Equal(1, vm.Tracked);
                // С 26.10.2026 (тест 482): трудовые связи – вещественные измерители притушены при любом «Методе подсчета».
                Assert.False(Box("Масса (М)").IsEnabled);
                vm.CountWhole = true;
                UiThread.DoEvents();
                Assert.False(Box("Масса (М)").IsEnabled);
                vm.CountShare = true;
                UiThread.DoEvents();
                // Зелёная рамка снята; «Орудие 🡪 Предмет» – единственный измеритель Ов (решения пользователя, 25–26.10.2026; тест 483).
                Assert.DoesNotContain(FindAll<System.Windows.Controls.Border>(view), b => b.BorderBrush is System.Windows.Media.SolidColorBrush g
                    && g.Color == (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#2ECC40"));
                Assert.Contains("Прирост в операции (Ов2)", FindAll<System.Windows.Controls.RadioButton>(view).Select(r => r.Content as string));
                Assert.True(Box("Отработанное время (Ов)").IsEnabled);
                Assert.False(Box("Потребленное время (Пв)").IsEnabled);
                // Трудовые связи – все операции «Пройти»; возврат к «Приход – расход» – значения по умолчанию (17.10.2026).
                Assert.All(vm.Rules.Where(r => r.IsOperation), r => Assert.Equal(TraceOpRule.Pass, r.Choice));
                vm.TrackedSubstance = true;
                Assert.All(vm.Rules.Where(r => r.IsOperation), r => Assert.Equal(r.DefaultChoice, r.Choice));
                // ОКНА ПРАВИЛ НЕТ (решение пользователя, 18.10.2026): все операции «Пройти», окно «Что ищем» – третье и последнее.
                Assert.DoesNotContain(vm.Rules, r => r.IsOperation && r.Choice == TraceOpRule.Stop);
                vm.NextCommand.Execute(null);
                Assert.Equal("3. Трассировка (без имени)", vm.HeaderText);
                Assert.True(vm.IsFindPage);
                Assert.False(vm.ShowsNextButton);
                vm.NextCommand.Execute(null);
                Assert.True(vm.IsFindPage);
                UiThread.DoEvents();
                var allTabs = FindAll<System.Windows.Controls.TabItem>(view)
                    .Select(t => (t.Header as System.Windows.Controls.TextBlock)?.Text).ToList();
                Assert.DoesNotContain("Обход", allTabs);
                Assert.DoesNotContain("Вывод", allTabs);
                // Окно 3 (18.10.2026; прежде окно 4): «Условия забора данных» первым, под ним «Условия останова» (прежде «Дополнительные…», первым).
                var captions = FindAll<System.Windows.Controls.TextBlock>(view).Select(x => x.Text).ToList();
                Assert.True(captions.IndexOf("Условия забора данных") is var ti && ti >= 0 && ti < captions.IndexOf("Условия останова"));
                Assert.DoesNotContain("Дополнительные условия останова", captions);
                Assert.DoesNotContain("Условия, прекращающие поиск", captions);
                // Тест 342 (решение пользователя, 17.10.2026): кнопки между панелями – один общий набор, куда добавлять – текущее подокно.
                var buttons = FindAll<System.Windows.Controls.Button>(view).ToList();
                Assert.Single(buttons, b => b.Command == vm.PaneAddCommand);
                Assert.DoesNotContain(buttons, b => b.Command == vm.AddLevelCommand || b.Command == vm.AddConditionCommand);
                Assert.True(vm.IsPaneTake && vm.PaneHasOr && !vm.PaneHasOrder);
                vm.ActivePane = 2;
                Assert.True(vm.PaneHasOrder && !vm.PaneHasOr);
                vm.ActivePane = 1;

                vm.MassUnit.Selected = vm.MassUnit.Items.Last();
                var saved = vm.BuildSaved("x");
                var again = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), 0,
                    string.Empty, saved);
                Assert.Equal(vm.MassUnit.Selected!.Unit.Id, again.MassUnit.Selected!.Unit.Id);
            }
            finally
            {
                window.Close();
            }
        });

    private static IEnumerable<T> FindAll<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
    {
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>())
        {
            if (child is T t)
            {
                yield return t;
            }

            foreach (var d in FindAll<T>(child))
            {
                yield return d;
            }
        }
    }

    /// <summary>
    /// л) «Стоимость» – характеристики «Остатков и оборотов» (13.10.2026): «Пила» 1 шт. по 1000 (01.01.2025), зарезервирована будущим
    /// «Удалить» до 01.01.2026; на 02.07.2025: современная стоимость 1000, остаточная – за минусом износа, по эталону «Евро» (100) – 10.
    /// </summary>
    [Fact]
    public void л_Стоимость_остаточная_и_эталон()
    {
        using var reserve = TestBase.ReserveOn();
        var jan = new DateTime(2025, 1, 1);
        var due = new DateTime(2026, 1, 1);
        var at = new DateTime(2025, 7, 2, 12, 0, 0);
        AppClock.Custom = jan.AddDays(1);   // «Удалить» до 01.01.2026 – будущим моментом
        _db.Repo.SetNamePrice(CatalogRef("Пила"), 1000m, jan);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, jan, new[] { new ObjectAddData(CatalogRef("Пила"), jan, 1, null, null) }, NoValues, NoValues);
        _db.Repo.DeleteObjectParts(new[] { new MergePartInput(Live("Пила"), true, null, null, null) }, jan.AddDays(1), due, null,
            NoValues, NoValues);
        var saw = Live("Пила");
        CatalogRef("Евро");
        _db.Repo.SetObjectCurrency("Евро", "Евро");
        _db.Repo.SetNamePrice(CatalogRef("Евро"), 100m, jan);
        AppClock.Custom = at;

        UiThread.Run(() =>
        {
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), saw, "Пила")
            {
                UseQuantity = false, UseMass = false, UseCost = true, CostNow = true,
            };
            vm.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
            // Находка – сам корень (зарезервированная версия; версия до резервирования износа не несёт – как в «Остатках и оборотах»).
            vm.Conditions.Add(new AL.ViewModels.TraceCondition(new TraceField("Название", false) { Section = "Объекты" }, new[] { "Пила" }));
            // С 17.10.2026 условия забора не останавливают – останов на корне условием останова (окна правил нет, 18.10.2026).
            vm.StopConditions.Add(new AL.ViewModels.TraceCondition(new TraceField("Название", false) { Section = "Объекты" }, new[] { "Пила" }));
            string Sum()
            {
                vm.ShowCommand.Execute(null);
                var s = vm.ResultView!.Cast<DataRowView>().First(r => (string)r[0] == "Пила")["Сумма"].ToString();
                vm.BackCommand.Execute(null);
                return s ?? string.Empty;
            }

            Assert.StartsWith("1", Sum().Replace(" ", string.Empty).Replace("00a0", string.Empty));
            vm.UseCostWear = true;
            var wear = (at - jan).TotalSeconds / (due - jan).TotalSeconds;
            var residual = Math.Round(1000m * (1m - (decimal)wear), 2, MidpointRounding.AwayFromZero);
            Assert.Equal(residual, decimal.Parse(Sum().Replace(" ", string.Empty).Replace("00a0", string.Empty), System.Globalization.CultureInfo.CurrentCulture));
            vm.UseCostWear = false;
            vm.ReportStandard = "Евро";
            Assert.Equal(10m, decimal.Parse(Sum(), System.Globalization.CultureInfo.CurrentCulture));

            var again = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), 0,
                string.Empty, vm.BuildSaved("x"));
            Assert.Equal("Евро", again.ReportStandard);
        });
    }

    /// <summary>
    /// м) Условия «и» – «или» (13.10.2026): группы – «или», внутри группы – «и». «Название = Доска» и «Название = Гвоздь» одной группой – ни
    /// одной находки; разными группами – обе. Связка «и» – у не первого условия группы; группы подряд с 0; сохраняются.
    /// </summary>
    [Fact]
    public void м_Условия_и_или()
    {
        var table = Seed();
        UiThread.Run(() =>
        {
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), table, "Стол");
            vm.ApplySample("Составные части");
            vm.Conditions.Clear();
            vm.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
            AL.ViewModels.TraceCondition Name(string value, int group)
                => new(new TraceField("Название", false) { Section = "Объекты" }, new[] { value }) { Group = group };
            List<string> Found()
            {
                vm.ShowCommand.Execute(null);
                var rows = (vm.ResultView?.Cast<DataRowView>() ?? Enumerable.Empty<DataRowView>()).Select(r => r[0].ToString()!).Where(n => n != "Итого").ToList();
                vm.BackCommand.Execute(null);
                return rows;
            }

            vm.Conditions.Add(Name("Доска", 0));
            vm.Conditions.Add(Name("Гвоздь", 0));
            Assert.Equal(new[] { "", "и" }, vm.Conditions.Select(c => c.Connector));
            Assert.DoesNotContain("Доска", Found());
            Assert.DoesNotContain("Гвоздь", Found());

            vm.Conditions.Clear();
            vm.Conditions.Add(Name("Доска", 5));
            vm.Conditions.Add(Name("Гвоздь", 9));
            Assert.Equal(new[] { 0, 1 }, vm.Conditions.Select(c => c.Group));
            Assert.Equal(new[] { "", "" }, vm.Conditions.Select(c => c.Connector));
            var found = Found();
            Assert.Contains("Доска", found);
            Assert.Contains("Гвоздь", found);
            Assert.Equal(2, vm.ConditionsView.Groups!.Count);

            var again = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub(), 0,
                string.Empty, vm.BuildSaved("x"));
            Assert.Equal(new[] { 0, 1 }, again.Conditions.Select(c => c.Group));
        });
    }

    [Fact]
    public void Пункт_меню_под_Остатками_и_оборотами()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var ops = (OperationsViewModel)host.Main.Nodes[0];
            Assert.Equal(new[] { "1. Объекты", "2. Операции", "3. Извещения" },
                ops.Children.Select(c => c.MenuTitle));
            Assert.Same(host.Main.Reports.TraceReports, host.Main.Reports.Children[1]);   // «II. Отчёты → 2. Трассировка» (28.10.2026)
        });
    }
    /// <summary>
    /// м) Ов, Пв и «Трудовой результат» у находок (решение пользователя, 14.10.2026; как в «Остатках и оборотах»): накопители объекта в
    /// доле узла, у каждого своя единица времени (делитель); столбцы – сразу после «Суммы».
    /// </summary>
    [Fact]
    public void м_Ов_Пв_Труд_у_находок()
    {
        var t = T0.AddHours(1);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, t,
            new[] { new ObjectAddData(CatalogRef("Доска"), t, 2, null, null) }, NoValues, NoValues);
        var board = Live("Доска");
        using (var conn = new System.Data.OleDb.OleDbConnection(_db.ConnectionString))
        {
            conn.Open();
            using var cmd = new System.Data.OleDb.OleDbCommand(
                $"UPDATE [Объекты] SET [{Labor.ConsumedColumn}] = 6, [{Labor.SpentColumn}] = 2, [{WorkTimeRule.Column}] = 4 WHERE [ID] = {board}", conn);
            cmd.ExecuteNonQuery();
        }

        var ways = TraceOperations.ByKind(Enum.GetValues<LinkKind>().ToDictionary(k => k, _ => TraceWay.Node));
        var rows = new List<TraceRowInput>
        {
            new("Добавлено", ways, new[] { new AL.Data.TraceCondition("Начало ветви", new[] { "Добавлен" }) }, new[] { ("Источник", "Источник") }),
        };
        var columns = new TraceColumns(Array.Empty<Measure>(), Cost: false, Labor: true, CostNow: false,
            Spent: true, Consumed: true, SpentRatio: 1m, ConsumedRatio: 2m);
        Assert.Equal(new[] { "Ов", "Пв", "Труд" }, columns.Captions);

        var item = TraceReportBuilder.Build(_db.Repo, board, false, 50, true, true, rows, columns, UserSettings.Current.MainCurrency).Single();
        Assert.Equal(2m, item.Values[TraceColumns.SpentColumn]);
        Assert.Equal(3m, item.Values[TraceColumns.ConsumedColumn]);   // 6 часов в единице по 2 часа
        Assert.Equal(4m, item.Values[TraceColumns.LaborColumn]);
    }

    /// <summary>
    /// ТЕСТ 290 (решение пользователя, 15.10.2026): «Удалить из списка» – все выделенные отчёты; несколько – с вопросом «Вы действительно
    /// хотите удалить выбранные отчеты?»; один – с названием отчёта. «Нет» сохраняет выделенные отчёты.
    /// </summary>
    [Fact]
    public void Тест290_множественное_удаление_с_вопросом()
        => UiThread.Run(() =>
        {
            foreach (var name in new[] { "А", "Б", "В" })
            {
                TraceReportStore.Save(new SavedTraceReport { Name = name });
            }

            var dialog = new MainHost.DialogStub { Answer = false };
            var list = new TraceReportsViewModel(_db.Repo, new MainHost.StateStub(), dialog, new MainHost.ShellStub());
            list.Reload();
            list.SelectedReports = list.Reports.Where(r => r.Name is "А" or "Б").ToList();
            list.DeleteCommand.Execute(null);
            Assert.Equal(TraceReportsViewModel.DeleteManyQuestion, Assert.Single(dialog.Questions));
            Assert.Equal(3, TraceReportStore.Reports.Count(r => r.Name is "А" or "Б" or "В"));

            dialog.Answer = true;
            list.DeleteCommand.Execute(null);
            Assert.Equal(new[] { "В" }, TraceReportStore.Reports.Where(r => r.Name is "А" or "Б" or "В").Select(r => r.Name));

            list.SelectedReports = list.Reports.Where(r => r.Name == "В").ToList();
            dialog.Answer = false;
            list.DeleteCommand.Execute(null);
            Assert.Equal("Удалить отчёт «В»?", dialog.Questions.Last());
            Assert.Contains(TraceReportStore.Reports, r => r.Name == "В");
            dialog.Answer = true;
            list.DeleteCommand.Execute(null);
            Assert.DoesNotContain(TraceReportStore.Reports, r => r.Name == "В");
        });

    /// <summary>
    /// ТЕСТ 315 (решения пользователя, 16.10.2026; прежде – тест 312: три отчёта «Трассировки» переживали очистку, остальные удалялись):
    /// что удаляет «Очистить базу» – по галочкам «Параметров системы» (по умолчанию сняты – ничего); особых отчётов нет, переименование –
    /// без вопроса.
    /// </summary>
    [Fact]
    public void Тест315_отчёты_и_формы_при_очистке_по_галочкам()
        => UiThread.Run(() =>
        {
            var s = AL.Services.UserSettings.Current;
            var was = (s.ClearDeletesBalanceReports, s.ClearDeletesTraceReports, s.ClearDeletesForms);
            try
            {
                Assert.False(new AL.Services.UserSettings().ClearDeletesBalanceReports);   // умолчания – нет
                Assert.False(new AL.Services.UserSettings().ClearDeletesTraceReports);
                Assert.False(new AL.Services.UserSettings().ClearDeletesForms);

                var dialog = new MainHost.DialogStub();
                var list = new TraceReportsViewModel(_db.Repo, new MainHost.StateStub(), dialog, new MainHost.ShellStub());
                list.Reload();
                foreach (var name in new[] { "Составные части", "Мой отчёт" })
                {
                    list.StartNew(name);
                }

                s.SavedReports.Add(new AL.Services.SavedReport { Name = "Остатки Т315" });
                AL.Services.FormStore.Save(new AL.Services.SavedForm { Name = "Форма Т315" });

                // Галочки сняты – очистка отчёты и формы не трогает.
                (s.ClearDeletesBalanceReports, s.ClearDeletesTraceReports, s.ClearDeletesForms) = (false, false, false);
                SystemParametersViewModel.ForgetUserReportsOnClear();
                Assert.Contains(s.SavedReports, r => r.Name == "Остатки Т315");
                Assert.Contains(TraceReportStore.Reports, r => r.Name == "Мой отчёт");
                Assert.NotNull(AL.Services.FormStore.Find("Форма Т315"));

                // «Составные части» переименовываются без вопроса.
                var questions = dialog.Questions.Count;
                Assert.True(list.ApplyRename(TraceReportStore.Find("Составные части")!, "Состав"));
                Assert.Equal(questions, dialog.Questions.Count);

                // Галочки поставлены – удаляется всё, и прежние «особые» отчёты.
                (s.ClearDeletesBalanceReports, s.ClearDeletesTraceReports, s.ClearDeletesForms) = (true, true, true);
                SystemParametersViewModel.ForgetUserReportsOnClear();
                Assert.Empty(s.SavedReports);
                Assert.Empty(TraceReportStore.Reports);
                Assert.Null(AL.Services.FormStore.Find("Форма Т315"));
            }
            finally
            {
                (s.ClearDeletesBalanceReports, s.ClearDeletesTraceReports, s.ClearDeletesForms) = was;
            }
        });

    /// <summary>
    /// ТЕСТ 344 (решение пользователя, 17.10.2026): галочка «Удалять картинки для иконок при очистке базы» (по умолчанию – нет):
    /// снята – картинки папки pics очистку переживают, поставлена – удаляются (папка остаётся).
    /// </summary>
    [Fact]
    public void Тест344_картинки_иконок_при_очистке_по_галочке()
        => UiThread.Run(() =>
        {
            var s = UserSettings.Current;
            var was = (s.ClearDeletesBalanceReports, s.ClearDeletesTraceReports, s.ClearDeletesForms, s.ClearDeletesPictures);
            try
            {
                Assert.False(new UserSettings().ClearDeletesPictures);   // умолчание – нет

                ObjectPictures.Init(_db.Repo.ResolvedDbPath);
                var image = System.Windows.Media.Imaging.BitmapSource.Create(
                    2, 2, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, new byte[16], 8);
                ObjectPictures.Save("Стол Т344", image);
                Assert.True(ObjectPictures.Exists("Стол Т344"));

                (s.ClearDeletesBalanceReports, s.ClearDeletesTraceReports, s.ClearDeletesForms, s.ClearDeletesPictures)
                    = (false, false, false, false);
                SystemParametersViewModel.ForgetUserReportsOnClear();
                Assert.True(ObjectPictures.Exists("Стол Т344"));

                var version = ObjectPictures.Version;
                s.ClearDeletesPictures = true;
                SystemParametersViewModel.ForgetUserReportsOnClear();
                Assert.False(System.IO.File.Exists(ObjectPictures.PathOf("Стол Т344")));   // файл удалён (похожую – «Стол письменный» – Exists подобрал бы, 24.10.2026)
                Assert.True(System.IO.Directory.Exists(ObjectPictures.Folder));
                Assert.True(ObjectPictures.Version > version);   // окна перечитают иконки
            }
            finally
            {
                (s.ClearDeletesBalanceReports, s.ClearDeletesTraceReports, s.ClearDeletesForms, s.ClearDeletesPictures) = was;
            }
        });

    /// <summary>
    /// ТЕСТ 467 (решение пользователя, 23.10.2026): картинки иконок готовой версии (DefaultPictures) – при первом запуске копируются в
    /// pics один раз; «Очистить базу» возвращает недостающие (и после удаления всех картинок галочкой); своя картинка пользователя с
    /// тем же названием не заменяется. Набор – release\pictures проекта (рядом с программой его нет).
    /// </summary>
    [Fact]
    public void Тест467_картинки_по_умолчанию_восстанавливаются_очисткой()
        => UiThread.Run(() =>
        {
            var s = UserSettings.Current;
            var was = (s.ClearDeletesBalanceReports, s.ClearDeletesTraceReports, s.ClearDeletesForms, s.ClearDeletesPictures, s.DefaultPicturesInstalled);
            try
            {
                var source = DefaultPictures.FindFolder();
                Assert.NotNull(source);
                var count = System.IO.Directory.GetFiles(source!, "*.png").Length;
                Assert.True(count > 500, $"картинок {count}");
                Assert.True(System.IO.File.Exists(System.IO.Path.Combine(source!, "Яблоко.png")));

                ObjectPictures.Init(_db.Repo.ResolvedDbPath);
                ObjectPictures.DeleteAll();

                // Старая отметка в настройках не мешает установке в папку, где остались только валюты.
                ObjectPictures.AdoptCurrency("Рубли", "Рубли");
                Assert.True(ObjectPictures.Exists("Рубли"));
                s.DefaultPicturesInstalled = true;
                DefaultPictures.InstallOnce();
                Assert.True(s.DefaultPicturesInstalled);
                // Все картинки по умолчанию на месте (лишними бывают лишь копии похожих – их подбирает отрисовка иконок, 24.10.2026).
                Assert.Empty(System.IO.Directory.GetFiles(source!, "*.png").Select(System.IO.Path.GetFileName).Except(System.IO.Directory.GetFiles(ObjectPictures.Folder, "*.png").Select(System.IO.Path.GetFileName)));
                Assert.True(ObjectPictures.Delete("Яблоко"));
                DefaultPictures.InstallOnce();
                Assert.False(ObjectPictures.Exists("Яблоко"));

                // Своя картинка «Груша» – пользователя; очистка без удаления картинок возвращает «Яблоко», «Грушу» не трогает.
                var own = System.Windows.Media.Imaging.BitmapSource.Create(
                    2, 2, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, new byte[16], 8);
                ObjectPictures.Save("Груша", own);
                var ownBytes = System.IO.File.ReadAllBytes(ObjectPictures.PathOf("Груша"));
                (s.ClearDeletesBalanceReports, s.ClearDeletesTraceReports, s.ClearDeletesForms, s.ClearDeletesPictures)
                    = (false, false, false, false);
                SystemParametersViewModel.ForgetUserReportsOnClear();
                Assert.True(ObjectPictures.Exists("Яблоко"));
                Assert.Equal(ownBytes, System.IO.File.ReadAllBytes(ObjectPictures.PathOf("Груша")));

                // Очистка с удалением картинок – остаются ровно картинки по умолчанию.
                s.ClearDeletesPictures = true;
                SystemParametersViewModel.ForgetUserReportsOnClear();
                // Все картинки по умолчанию на месте (лишними бывают лишь копии похожих – их подбирает отрисовка иконок, 24.10.2026).
                Assert.Empty(System.IO.Directory.GetFiles(source!, "*.png").Select(System.IO.Path.GetFileName).Except(System.IO.Directory.GetFiles(ObjectPictures.Folder, "*.png").Select(System.IO.Path.GetFileName)));
                Assert.NotEqual(ownBytes, System.IO.File.ReadAllBytes(ObjectPictures.PathOf("Груша")));
            }
            finally
            {
                (s.ClearDeletesBalanceReports, s.ClearDeletesTraceReports, s.ClearDeletesForms, s.ClearDeletesPictures, s.DefaultPicturesInstalled) = was;
            }
        });

    /// <summary>
    /// ТЕСТ 316 (решения пользователя, 16.10.2026): отчёты готовой версии – файл рядом с программой (DefaultReports): при запуске каждый
    /// отчёт из файла заводится один раз; удалённый пользователем больше не появляется; свой отчёт с тем же названием не
    /// перезаписывается; испорченный файл – ничего.
    /// </summary>
    [Fact]
    public void Тест316_отчёты_готовой_версии_заводятся_один_раз()
    {
        var s = UserSettings.Current;
        var wasOffered = s.DefaultReportsOffered.ToList();
        var wasReports = s.SavedTraceReports.ToList();
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"AL-default-reports-{Guid.NewGuid():N}.json");
        try
        {
            s.DefaultReportsOffered.Clear();
            s.SavedTraceReports.Clear();
            s.SavedTraceReports.Add(new SavedTraceReport { Name = "История", HeapMode = 0 });   // свой отчёт пользователя
            var file = new DefaultReportsFile
            {
                TraceReports =
                {
                    new SavedTraceReport { Name = "Составные части" },
                    new SavedTraceReport { Name = "Вещественный состав" },
                    new SavedTraceReport { Name = "История", HeapMode = 1 }
                }
            };
            System.IO.File.WriteAllText(path, JsonSerializer.Serialize(file));

            Assert.Equal(2, DefaultReports.Apply(path));
            Assert.Equal(3, s.SavedTraceReports.Count);
            Assert.Equal(0, s.SavedTraceReports.Single(r => r.Name == "История").HeapMode);   // свой не перезаписан

            Assert.Equal(0, DefaultReports.Apply(path));                                       // второй запуск – ничего
            s.SavedTraceReports.RemoveAll(r => r.Name == "Составные части");                   // пользователь удалил
            Assert.Equal(0, DefaultReports.Apply(path));
            Assert.DoesNotContain(s.SavedTraceReports, r => r.Name == "Составные части");      // не вернулся

            System.IO.File.WriteAllText(path, "{ испорчен");
            Assert.Equal(0, DefaultReports.Apply(path));
            Assert.Equal(0, DefaultReports.Apply(path + ".нет"));                              // файла нет
        }
        finally
        {
            s.DefaultReportsOffered = wasOffered;
            s.SavedTraceReports = wasReports;
            TraceReportStore.Reload();
            System.IO.File.Delete(path);
        }
    }

    /// <summary>
    /// ТЕСТ 421 (решение пользователя, 21.10.2026): «Восстановить отчеты по умолчанию» («Параметры системы», «Прочее») – отчёты файла
    /// заводятся заново в исходном виде: изменённый заменяется (ключ прежний – на него ссылаются «Формы»), удалённый возвращается;
    /// прочие отчёты пользователя не меняются; файла нет – −1.
    /// </summary>
    [Fact]
    public void Тест421_восстановить_отчёты_по_умолчанию()
    {
        var s = UserSettings.Current;
        var wasOffered = s.DefaultReportsOffered.ToList();
        var wasReports = s.SavedTraceReports.ToList();
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"AL-default-reports-{Guid.NewGuid():N}.json");
        try
        {
            s.DefaultReportsOffered.Clear();
            s.SavedTraceReports.Clear();
            s.SavedTraceReports.Add(new SavedTraceReport { Name = "История", HeapMode = 0, Hidden = true, Id = "ключ-истории" });
            s.SavedTraceReports.Add(new SavedTraceReport { Name = "Мой отчёт", HeapMode = 0 });
            var file = new DefaultReportsFile
            {
                TraceReports = { new SavedTraceReport { Name = "Составные части" }, new SavedTraceReport { Name = "История", HeapMode = 1 } }
            };
            System.IO.File.WriteAllText(path, JsonSerializer.Serialize(file));

            Assert.Equal(2, DefaultReports.Restore(path));
            Assert.Equal(3, s.SavedTraceReports.Count);
            var history = s.SavedTraceReports.Single(r => r.Name == "История");
            Assert.Equal(1, history.HeapMode);                  // исходный вид
            Assert.False(history.Hidden);
            Assert.Equal("ключ-истории", history.Id);           // ссылки «Форм» живы
            Assert.Equal(0, s.SavedTraceReports.Single(r => r.Name == "Мой отчёт").HeapMode);   // прочие не тронуты
            Assert.Contains(TraceReportStore.Loaded(), r => r.Name == "Составные части");

            s.SavedTraceReports.RemoveAll(r => r.Name == "Составные части");
            Assert.Equal(2, DefaultReports.Restore(path));
            Assert.Contains(s.SavedTraceReports, r => r.Name == "Составные части");      // удалённый вернулся
            Assert.Equal(0, DefaultReports.Apply(path));                                  // при запуске повторно не заводится

            Assert.Equal(-1, DefaultReports.Restore(path + ".нет"));
            Assert.Equal(-1, DefaultReports.Restore(null));
        }
        finally
        {
            s.DefaultReportsOffered = wasOffered;
            s.SavedTraceReports = wasReports;
            TraceReportStore.Reload();
            System.IO.File.Delete(path);
        }
    }

    /// <summary>
    /// ТЕСТ 317 (16.10.2026): файл отчётов готовой версии release\default-reports.json читается программой, названия не пусты и не
    /// повторяются – страж для его обновлений (сценарий сборки проверяет только раздел TraceReports).
    /// </summary>
    [Fact]
    public void Тест317_файл_отчётов_готовой_версии_читается()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !System.IO.File.Exists(System.IO.Path.Combine(dir, "release", "default-reports.json")))
        {
            dir = System.IO.Path.GetDirectoryName(dir);
        }

        Assert.NotNull(dir);
        var file = JsonSerializer.Deserialize<DefaultReportsFile>(
            System.IO.File.ReadAllText(System.IO.Path.Combine(dir!, "release", "default-reports.json")));
        Assert.NotNull(file);
        var names = file!.TraceReports.Select(r => r.Name?.Trim() ?? string.Empty).ToList();
        Assert.All(names, n => Assert.NotEmpty(n));
        Assert.Equal(names.Count, names.Distinct(StringComparer.CurrentCultureIgnoreCase).Count());

        // 27.10.2026: и отчёты «Остатков и оборотов»; входящие составных – в файле; ключей единиц базы нет (в пустой базе они чужие).
        var balance = file.BalanceReports.Select(r => r.Name?.Trim() ?? string.Empty).ToList();
        Assert.NotEmpty(balance);
        Assert.All(balance, n => Assert.NotEmpty(n));
        Assert.Equal(balance.Count, balance.Distinct(StringComparer.CurrentCultureIgnoreCase).Count());
        Assert.All(file.TraceReports.Where(r => r.Composite).SelectMany(r => r.Parts),
            p => Assert.Contains(p.Report, names, StringComparer.CurrentCultureIgnoreCase));
        Assert.All(file.TraceReports, r => Assert.Null(r.UnitIds));
        Assert.All(file.BalanceReports, r => Assert.Null(r.UnitIds));
    }

    /// <summary>
    /// ТЕСТ 502 (решения пользователя, 27.10.2026): а) отчёты «Остатков и оборотов» – тоже в отчётах по умолчанию: заводятся один раз,
    /// восстанавливаются кнопкой (ключ заменённого прежний), свой не перезаписывается при запуске; б) «Очистить базу» очищает журнал
    /// изменений базы (Ctrl+Alt+F).
    /// </summary>
    [Fact]
    public void Тест502_отчёты_Остатков_и_оборотов_по_умолчанию()
    {
        var s = UserSettings.Current;
        var wasOffered = s.DefaultReportsOffered.ToList();
        var wasBalance = s.SavedReports.ToList();
        var wasTrace = s.SavedTraceReports.ToList();
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"AL-default-reports-{Guid.NewGuid():N}.json");
        try
        {
            s.DefaultReportsOffered.Clear();
            s.SavedReports.Clear();
            s.SavedReports.Add(new SavedReport { Name = "Текущие остатки", UseMass = false, Id = "ключ-остатков" });   // свой
            var file = new DefaultReportsFile
            {
                BalanceReports = { new SavedReport { Name = "Текущие остатки", UseMass = true }, new SavedReport { Name = "Обороты" } },
                TraceReports = { new SavedTraceReport { Name = "История" } },
            };
            System.IO.File.WriteAllText(path, JsonSerializer.Serialize(file));

            Assert.Equal(1 + (s.SavedTraceReports.Any(r => r.Name == "История") ? 0 : 1), DefaultReports.Apply(path));
            Assert.Contains(s.SavedReports, r => r.Name == "Обороты");
            Assert.False(s.SavedReports.Single(r => r.Name == "Текущие остатки").UseMass);   // свой не перезаписан
            Assert.Contains("balance:Обороты", s.DefaultReportsOffered);

            s.SavedReports.RemoveAll(r => r.Name == "Обороты");
            Assert.Equal(0, DefaultReports.Apply(path));                                        // удалённый не вернулся
            Assert.DoesNotContain(s.SavedReports, r => r.Name == "Обороты");

            Assert.Equal(3, DefaultReports.Restore(path));
            var rest = s.SavedReports.Single(r => r.Name == "Текущие остатки");
            Assert.True(rest.UseMass);                                                          // исходный вид
            Assert.Equal("ключ-остатков", rest.Id);                                             // ссылки «Форм» живы
            Assert.Contains(s.SavedReports, r => r.Name == "Обороты");                          // удалённый вернулся
        }
        finally
        {
            s.DefaultReportsOffered = wasOffered;
            s.SavedReports = wasBalance;
            s.SavedTraceReports = wasTrace;
            TraceReportStore.Reload();
            System.IO.File.Delete(path);
        }
    }

    [Fact]
    public void Тест502_очистка_базы_очищает_журнал()
    {
        var path = _db.Repo.ResolvedDbPath;
        // Прошлый сеанс «не закрылся»: при открытии – запись в журнал.
        DbGuard.CheckAtStartup(_db.Repo);
        DbGuard.CheckAtStartup(_db.Repo);
        Assert.NotEmpty(DbGuard.Journal(path));

        DbGuard.ClearJournal(path);
        Assert.Empty(DbGuard.Journal(path));
        DbGuard.Close();
        Assert.False(DbGuard.CheckAtStartup(_db.Repo));   // наблюдение продолжается: изменений нет
        Assert.Empty(DbGuard.Journal(path));
        DbGuard.Close();

        // Сама кнопка зовёт очистку журнала.
        var source = System.IO.File.ReadAllText(System.IO.Path.Combine(SourceRoot(), "src", "AL", "ViewModels", "SystemParametersViewModel.cs"));
        Assert.Contains("DbGuard.ClearJournal(_repo.ResolvedDbPath)", source);
    }

    private static string SourceRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !System.IO.File.Exists(System.IO.Path.Combine(dir, "release", "default-reports.json")))
        {
            dir = System.IO.Path.GetDirectoryName(dir);
        }

        return dir!;
    }

    /// <summary>
    /// ТЕСТ 366 (ошибка пользователя, 18.10.2026): в настройке отчёта убрали уровень отчётной иерархии, сохранили, вернулись в список и снова
    /// «Настроить» – уровень был на месте: список держал прежний экземпляр отчёта (сохранение заменяет его новым). То же – «Удалить»,
    /// «Скрыть/показать», переименование.
    /// </summary>
    [Fact]
    public void Тест366_повторная_настройка_после_сохранения()
        => UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var name = new TraceField("Название", false) { Section = "Объекты" };
            var first = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, 0, string.Empty);
            first.Levels.Add(name);
            Assert.True(TraceReportStore.Save(first.BuildSaved("Уровни")));

            var list = new TraceReportsViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell);
            list.Reload();
            list.Selected = list.Reports.Single(r => r.Name == "Уровни");
            list.Configure(unbound: false);
            var setup = Assert.IsType<TraceSetupViewModel>(shell.Contents.Last());
            Assert.Single(setup.Levels);
            setup.Levels.Clear();   // иерархия обязательна (19.10.2026) – уровень заменяется другим
            setup.Levels.Add(new TraceField("Фт", false) { Section = "Служебные" });
            setup.SaveReportCommand.Execute(null);

            list.Configure(unbound: false);   // список не перечитывался – выделен прежний экземпляр
            Assert.Equal("Фт", Assert.Single(Assert.IsType<TraceSetupViewModel>(shell.Contents.Last()).Levels).Name);

            list.ToggleHiddenCommand.Execute(null);
            Assert.True(TraceReportStore.Find("Уровни")!.Hidden);
            list.DeleteCommand.Execute(null);
            Assert.Null(TraceReportStore.Find("Уровни"));
        });

    /// <summary>
    /// ТЕСТ 480 (ошибка пользователя, 25.10.2026): переименован входящий отчёт – составной показывал прежнее название: показатель по
    /// умолчанию (название отчёта) оставался прежним. Теперь он переименовывается вместе с отчётом; заданный пользователем – не трогается.
    /// </summary>
    [Fact]
    public void Тест480_переименование_входящего_меняет_показатель_по_умолчанию()
        => UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var name = new TraceField("Название", false) { Section = "Объекты" };
            foreach (var report in new[] { "Зависимый А", "Зависимый Б" })
            {
                var setup = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, 0, string.Empty);
                setup.Levels.Add(name);
                Assert.True(TraceReportStore.Save(setup.BuildSaved(report)));
            }

            var composite = new TraceCompositeViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, null,
                new[] { TraceReportStore.Find("Зависимый А")!, TraceReportStore.Find("Зависимый Б")! });
            composite.Rows[1].Indicator = "Свой показатель";
            composite.ReportName = "Составной 480";
            composite.SaveReportCommand.Execute(null);

            var list = new TraceReportsViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell);
            list.Reload();
            Assert.True(list.ApplyRename(list.Reports.Single(r => r.Name == "Зависимый А"), "Зависимый А2"));
            Assert.True(list.ApplyRename(list.Reports.Single(r => r.Name == "Зависимый Б"), "Зависимый Б2"));
            Assert.Equal(new[] { "Зависимый А2|Зависимый А2", "Зависимый Б2|Свой показатель" },
                TraceReportStore.Find("Составной 480")!.Parts.Select(p => p.Report + "|" + p.Indicator));
        });

    /// <summary>
    /// ТЕСТ 481 (решение пользователя, 25.10.2026): «МЕТОД ПОДСЧЕТА» – один переключатель вместо «Весовые и др. нештучные объекты» и
    /// «Множественные штучные объекты»: «Брать целиком» – узел и куча целиком, «Брать долю…» – доля узла и одна штука кучи. Прежний
    /// отчёт с разными значениями читается по доле узла.
    /// </summary>
    [Fact]
    public void Тест481_метод_подсчета_один_переключатель()
        => UiThread.Run(() =>
        {
            var shell = new MainHost.ShellStub();
            var setup = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, 0, string.Empty);
            Assert.True(setup.CountShare);   // умолчание – доля и одна штука
            Assert.Equal((0, 1), (setup.ShareMode, setup.HeapMode));

            setup.CountWhole = true;
            Assert.False(setup.CountShare);
            Assert.Equal((1, 0), (setup.ShareMode, setup.HeapMode));
            setup.CountShare = true;
            Assert.Equal((0, 1), (setup.ShareMode, setup.HeapMode));

            var xaml = System.IO.File.ReadAllText(System.IO.Path.Combine(Src(), "Views", "TraceSetupView.xaml"));
            Assert.Contains("Метод подсчета", xaml);
            Assert.DoesNotContain("Множественные штучные объекты", xaml);
            Assert.DoesNotContain("Весовые и др. нештучные объекты", xaml);

            // Прежний отчёт: доля узла, но куча целиком – читается одним методом (по доле).
            var old = setup.BuildSaved("Прежний 481");
            old.ShareMode = 0;
            old.HeapMode = 0;
            var loaded = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, 0, string.Empty, old);
            Assert.True(loaded.CountShare);
            Assert.Equal(1, loaded.HeapMode);
        });

    private static string Src()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !System.IO.File.Exists(System.IO.Path.Combine(dir, "src", "AL", "AL.csproj")))
        {
            dir = System.IO.Path.GetDirectoryName(dir);
        }

        Assert.NotNull(dir);
        return System.IO.Path.Combine(dir!, "src", "AL");
    }
}
