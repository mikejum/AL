using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Threading;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТЫ 407–408 (замечание пользователя, 20.10.2026: «кнопка возврата в предыдущее окно не работает в Трассировке»): значок
/// «Вернуться в предыдущее окно» в шапке окон «Трассировки» нажимается как мышью (автоматизация) – окно настройки за окном, с итога
/// настройки – на последнее окно настройки, с итога из «1. Объекты» – закрыть. Окна – как в главном окне: настоящий ShellHost и стопка.
/// </summary>
[Collection("Настройки программы")]
public sealed class TraceBackIconTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly Dictionary<string, int> _modes = new(UserSettings.Current.ViewModeByReport);
    private static readonly IReadOnlyList<PhaseValueData> No = Array.Empty<PhaseValueData>();

    public void Dispose()
    {
        UserSettings.Current.ViewModeByReport.Clear();
        foreach (var pair in _modes) UserSettings.Current.ViewModeByReport.Add(pair.Key, pair.Value);
        _db.Dispose();
    }

    private int Seed()
    {
        var m = DateTime.Now.AddMinutes(-5);
        m = new DateTime(m.Year, m.Month, m.Day, m.Hour, m.Minute, 0);
        var reference = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Доска" });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(reference, m, 1, null, null) }, No, No);
        return _db.LiveObjectIds().Single();
    }

    [Fact]
    public void Назад_из_сети_готового_отчета_возвращает_объекты_до_следующей_отрисовки()
    {
        var board = Seed();
        UiThread.Run(() =>
        {
            const string modeKey = "Трассировка: режим итога";
            var modes = UserSettings.Current.ViewModeByReport;
            var hadMode = modes.TryGetValue(modeKey, out var previousMode);
            modes[modeKey] = 3;
            modes[ReportViewMemory.Key(modeKey, "Возврат из сети")] = 3;
            var shell = new ShellHost();
            var objects = new object(); // экран «Объекты», который должен остаться под отчётом
            var setup = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, board, "Доска");
            setup.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
            var run = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, board, "Доска",
                setup.BuildSaved("Возврат из сети"));
            var openedNetwork = false;
            var checkedRender = false;
            var objectsAtRender = false;
            var watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            watchdog.Tick += (_, _) => { watchdog.Stop(); shell.CloseAllModals(); };
            void OnShown(object? content)
            {
                if (content is not TraceHistoryViewModel net || !ReferenceEquals(shell.OverlayContent, content)) return;
                openedNetwork = true;
                Application.Current.Dispatcher.BeginInvoke(new Action(() =>
                {
                    // В прежнем коде Render проходил раньше отложенного Background-возврата и видел итог отчёта.
                    Application.Current.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        checkedRender = true;
                        objectsAtRender = ReferenceEquals(shell.OverlayContent, objects);
                        shell.CloseAllModals(); // завершить только тестовый модальный цикл
                    }), DispatcherPriority.Render);
                    net.BackToPreviousCommand.Execute(null);
                }), DispatcherPriority.Background);
            }

            ShellHost.Shown += OnShown;
            try
            {
                watchdog.Start();
                Application.Current.Dispatcher.BeginInvoke(new Action(() => run.RunSaved()), DispatcherPriority.Normal);
                shell.ShowModal(objects, blocksMenu: false);
                Assert.True(openedNetwork, "не открылся сохранённый режим «Сеть»");
                Assert.True(checkedRender, "не выполнена проверка следующего такта отрисовки");
                Assert.True(objectsAtRender, "перед возвратом в «Объекты» показывается другой режим отчёта");
            }
            finally
            {
                watchdog.Stop();
                ShellHost.Shown -= OnShown;
                if (hadMode) modes[modeKey] = previousMode;
                else modes.Remove(modeKey);
            }
        });
    }

    private static Window Host(ShellHost shell)
    {
        var stack = new OverlayStack();
        stack.SetBinding(OverlayStack.TopProperty, new System.Windows.Data.Binding(nameof(ShellHost.OverlayContent)) { Source = shell });
        var window = new Window { Content = new Grid { Children = { stack } }, Width = 1400, Height = 850, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -3000, Top = -3000 };
        window.Show();
        UiThread.DoEvents();
        return window;
    }

    /// <summary>Нажать значок «Вернуться в предыдущее окно» показанного окна – как мышью.</summary>
    private static bool ClickBackIcon(Window window)
    {
        var icon = UiThread.Find<Button>(window).FirstOrDefault(b => b.IsVisible && b.ToolTip is string tip && tip.Contains("Вернуться в предыдущее окно")
                                                                     || b.IsVisible && b.ToolTip is string t2 && t2 == Lang.T("Вернуться в предыдущее окно"));
        if (icon is null || !icon.IsEnabled)
        {
            return false;
        }

        ((IInvokeProvider)new ButtonAutomationPeer(icon).GetPattern(PatternInterface.Invoke)!).Invoke();
        UiThread.DoEvents();
        return true;
    }

    [Fact]
    public void Тест409_значок_в_Сети_и_Детализации()
    {
        var board = Seed();
        UiThread.Run(() =>
        {
            var shell = new ShellHost();
            UserSettings.Current.ViewModeByReport[ReportViewMemory.Key(ReportViewMemory.TraceMode, null)] = 0;
            var window = Host(shell);
            try
            {
                var setup = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, board, "Доска");
                setup.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
                setup.DetailFields.Add(new TraceField("Название", false) { Section = "Объекты" });
                string net = "", detail = "";
                bool netClick = false, detailClick = false;
                Later(() =>
                {
                    setup.Page = TraceSetupViewModel.FindPage;
                    setup.ShowCommand.Execute(null);
                    UiThread.DoEvents();

                    // «Сеть»: значок – обратно в итог.
                    Later(() =>
                    {
                        net = shell.OverlayContent?.GetType().Name ?? "";
                        netClick = ClickBackIcon(window);
                    });
                    setup.ResultMode = 3;
                    UiThread.DoEvents();
                    var afterNet = shell.OverlayContent;

                    // «Детализация»: значок – обратно в итог.
                    setup.ResultSelected = setup.ResultView!.Cast<System.Data.DataRowView>().First(r => !(r.Row.Table.Columns.Contains("__total") && r["__total"] is true));
                    Later(() =>
                    {
                        detail = shell.OverlayContent?.GetType().Name ?? "";
                        detailClick = ClickBackIcon(window);
                    });
                    setup.ShowDetailCommand.Execute(null);
                    UiThread.DoEvents();
                    Assert.Same(setup, afterNet);
                    Assert.Same(setup, shell.OverlayContent);
                    shell.CloseModal(false);
                });
                shell.ShowModal(setup, blocksMenu: false);
                UiThread.DoEvents();

                Assert.Equal(nameof(TraceHistoryViewModel), net);
                Assert.True(netClick, "значок «Сети» не найден или недоступен");
                Assert.Equal(nameof(TraceDetailViewModel), detail);
                Assert.True(detailClick, "значок «Детализации» не найден или недоступен");
                Assert.Null(shell.OverlayContent);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static void Later(Action step) => Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, step);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Тест407_значок_в_настройке_окно_за_окном(bool savedReport)
    {
        Seed();
        UiThread.Run(() =>
        {
            var shell = new ShellHost();
            var window = Host(shell);
            var watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            var timedOut = false;
            watchdog.Tick += (_, _) => { timedOut = true; watchdog.Stop(); shell.CloseAllModals(); };
            try
            {
                var dialog = new MainHost.DialogStub { Answer = false };
                var setup = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), dialog, shell, 0, string.Empty);
                if (savedReport)
                {
                    var saved = setup.BuildSaved("Сохранённый отчёт без единиц Ов и Пв");
                    saved.UnitIds.Remove(BalanceReportSetupViewModel.SpentUnitKey);
                    saved.UnitIds.Remove(BalanceReportSetupViewModel.ConsumedUnitKey);
                    setup = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), dialog, shell, 0, string.Empty, saved);
                }
                var before = System.Text.Json.JsonSerializer.Serialize(setup.BuildSaved(string.Empty));
                string? after = null;
                var pages = new List<int>();
                var clicks = new List<bool>();
                Later(() =>
                {
                    setup.Page = TraceSetupViewModel.FindPage;
                    UiThread.DoEvents();
                    after = System.Text.Json.JsonSerializer.Serialize(setup.BuildSaved(string.Empty));
                    clicks.Add(ClickBackIcon(window));
                    pages.Add(setup.Page);
                    clicks.Add(ClickBackIcon(window));   // с первого окна – закрыть
                });
                watchdog.Start();
                shell.ShowModal(setup, blocksMenu: false);
                UiThread.DoEvents();

                Assert.False(timedOut, "возврат не закрыл окно настройки за 15 секунд");
                Assert.Equal(before, after);
                Assert.Empty(dialog.Questions);
                Assert.All(clicks, c => Assert.True(c, "значок не найден или недоступен"));
                Assert.Equal(new[] { TraceSetupViewModel.DataPage }, pages);
                Assert.Null(shell.OverlayContent);
            }
            finally
            {
                watchdog.Stop();
                shell.CloseAllModals();
                window.Close();
            }
        });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Тест408_значок_на_итоге(int mode)
    {
        var board = Seed();
        UiThread.Run(() =>
        {
            var shell = new ShellHost();
            // Чужая память «Сети» не должна менять сценарий проверки таблицы/формы.
            var modes = UserSettings.Current.ViewModeByReport;
            modes[ReportViewMemory.TraceMode] = 3;
            modes[ReportViewMemory.Key(ReportViewMemory.TraceMode, null)] = mode;
            modes[ReportViewMemory.Key(ReportViewMemory.TraceMode, "Значок")] = mode;
            var window = Host(shell);
            var watchdog = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            var timedOut = false;
            watchdog.Tick += (_, _) => { timedOut = true; watchdog.Stop(); shell.CloseAllModals(); };
            try
            {
                // Итог настройки: значок – на последнее окно настройки.
                var setup = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, board, "Доска");
                setup.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
                var pageAfter = -1;
                var clicked = false;
                Later(() =>
                {
                    setup.Page = TraceSetupViewModel.FindPage;
                    setup.ShowCommand.Execute(null);
                    UiThread.DoEvents();
                    Assert.Equal(TraceSetupViewModel.ResultPage, setup.Page);
                    Assert.Equal(mode, setup.ResultMode);
                    clicked = ClickBackIcon(window);
                    pageAfter = setup.Page;
                    shell.CloseModal(false);
                });
                watchdog.Start();
                shell.ShowModal(setup, blocksMenu: false);
                UiThread.DoEvents();
                Assert.False(timedOut, "возврат из итога настройки не завершился за 15 секунд");
                Assert.True(clicked, "значок на итоге не найден или недоступен");
                Assert.Equal(TraceSetupViewModel.FindPage, pageAfter);

                // Итог из «1. Объекты» (RunSaved): значок закрывает окно.
                TraceReportStore.Save(setup.BuildSaved("Значок"));
                var run = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), shell, board, "Доска",
                    TraceReportStore.Find("Значок"));
                var closed = false;
                Later(() =>
                {
                    clicked = ClickBackIcon(window);
                    // Окно закрывается по выходе из обработчика – проверяем следующим тактом; не закрылось – закрываем сами.
                    Later(() =>
                    {
                        if (ReferenceEquals(shell.OverlayContent, run))
                        {
                            closed = false;
                            shell.CloseModal(false);
                        }
                    });
                    closed = true;
                });
                run.RunSaved();
                UiThread.DoEvents();
                Assert.False(timedOut, "возврат из готового отчёта не завершился за 15 секунд");
                Assert.Equal(mode, run.ResultMode);
                Assert.True(clicked, "значок на итоге из «1. Объекты» не найден или недоступен");
                Assert.True(closed, "значок не закрыл итог из «1. Объекты»");
            }
            finally
            {
                watchdog.Stop();
                shell.CloseAllModals();
                window.Close();
            }
        });
    }
}
