using System.Windows.Threading;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТЫ 411–412 (замечание пользователя, 20.10.2026): из третьего окна «Трассировки» перешли по меню на «1. Объекты» – «Вернуться в
/// предыдущее окно» вело в первое окно «Трассировки»; в «Остатках и оборотах» из окна иерархии – в окно общих параметров. Теперь возврат –
/// на то окно и ту страницу, откуда ушли.
/// </summary>
[Collection("Настройки программы")]
public sealed class HistoryWindowsTests : IDisposable
{
    private readonly TestBase _db = new();

    public HistoryWindowsTests() => MainHost.SeedObject(_db);

    public void Dispose() => _db.Dispose();

    /// <summary>Оболочка программы с настоящим ShellHost (стопка окон, их перечень), как в App.ConfigureServices.</summary>
    private ServiceProvider Services(ShellHost shell)
    {
        var services = new ServiceCollection();
        services.AddSingleton(Options.Create(_db.DbOptions));
        services.AddSingleton<IReferenceRepository>(_db.Repo);
        services.AddSingleton<IAppState, MainHost.StateStub>();
        services.AddSingleton<IShellHost>(shell);
        services.AddSingleton<IDialogService>(new MainHost.DialogStub());
        services.AddSingleton<SubjectsViewModel>();
        services.AddSingleton<ObjectsRefViewModel>();
        services.AddSingleton<SystemParametersViewModel>();
        services.AddSingleton<PhaseFieldsViewModel>();
        services.AddSingleton<OperationFieldsViewModel>();
        services.AddSingleton<DefaultsViewModel>();
        services.AddSingleton<ReferenceNavFactory>();
        services.AddSingleton<OperationsViewModel>();
        services.AddSingleton<ReportsViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<MainViewModel>();
        return services.BuildServiceProvider();
    }

    private static void Later(Action step) => Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, step);

    private sealed class NetworkWindow : IReturnableWindow { }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Цены_обе_кнопки_возвращают_в_окно_открытия(bool fromCatalog, bool headerBack)
        => UiThread.Run(() =>
        {
            var shell = new ShellHost();
            using var sp = Services(shell);
            var main = sp.GetRequiredService<MainViewModel>();
            var settings = sp.GetRequiredService<SettingsViewModel>();
            main.Navigate(settings.Properties);

            void Back()
            {
                if (headerBack) main.GoBack();
                else settings.PriceObjects.BackCommand.Execute(null);
            }

            if (fromCatalog)
            {
                Later(() =>
                {
                    try
                    {
                        Assert.Same(settings.Objects, shell.OverlayContent);
                        var catalog = settings.Objects;
                        catalog.SearchText = "Образец";
                        var selected = Assert.Single(catalog.View!.Cast<System.Data.DataRowView>());
                        catalog.SelectedRow = selected;
                        Later(() =>
                        {
                            try
                            {
                                Assert.Same(settings.PriceObjects, shell.OverlayContent);
                                Assert.Equal(2, shell.Overlays.Count);
                                Assert.True(settings.PriceObjects.ShowsEmbeddedHeader);
                            }
                            finally { Back(); }
                        });
                        catalog.OpenFactors!.Invoke();
                        Assert.Same(catalog, shell.OverlayContent);
                        Assert.Equal("Образец", catalog.SearchText);
                        Assert.Same(selected, catalog.SelectedRow);
                    }
                    finally { shell.CloseAllModals(); }
                });
                settings.ObjectsNav.Selected = settings.ObjectsNav.Roots.Single();
                settings.ObjectsNav.OpenCommand.Execute(null);
                Assert.Same(settings.Properties, main.SelectedContent);
                Assert.False(shell.IsModalActive);
            }

            // В том числе после входа через справочник прямой путь из дерева
            // должен сохранить обычную историю страницы и обе кнопки возврата.
            var name = settings.ObjectsNav.Roots.Single().Children.Single(n => n.Name == "Название");
            var price = name.Children.Single(n => n.Name == PriceCatalog.Price);
            Assert.Equal("Цены и коэффициенты", price.NavCaption);
            settings.ObjectsNav.Selected = price;
            settings.ObjectsNav.OpenCommand.Execute(null);
            Assert.Same(settings.PriceObjects, main.SelectedContent);
            Assert.False(shell.IsModalActive);
            Assert.NotNull(settings.PriceObjects.PageBack);
            Back();
            Assert.Same(settings.Properties, main.SelectedContent);
        });

    [Fact]
    public void Возврат_восстанавливает_Сеть_до_первой_отрисовки_таблицы()
        => UiThread.Run(() =>
        {
            var shell = new ShellHost();
            using var sp = Services(shell);
            var main = sp.GetRequiredService<MainViewModel>();
            var ops = (OperationsViewModel)main.Nodes[0];
            var traces = main.Reports.TraceReports;
            main.Navigate(traces);
            var table = new NetworkWindow();
            var network = new NetworkWindow();
            Later(() =>
            {
                Later(() => main.Navigate(ops.Objects));
                shell.ShowModal(network, blocksMenu: false);
            });
            shell.ShowModal(table, blocksMenu: false);
            UiThread.DoEvents();

            object? firstFrame = null;
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
            {
                firstFrame = shell.OverlayContent;
                shell.CloseAllModals();
            }));
            main.GoBack();
            UiThread.DoEvents();
            Assert.Same(network, firstFrame);
        });

    [Fact]
    public void Тест411_Трассировка_возврат_в_то_же_окно()
        => UiThread.Run(() =>
        {
            var shell = new ShellHost();
            using var sp = Services(shell);
            var main = sp.GetRequiredService<MainViewModel>();
            var ops = (OperationsViewModel)main.Nodes[0];
            var traces = main.Reports.TraceReports;
            main.Navigate(traces);
            UiThread.DoEvents();

            var setup = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub { Answer = false }, shell, 0, string.Empty,
                new SavedTraceReport { Name = "Сохранённый", UseMass = false });
            Later(() =>
            {
                setup.UseMass = true;
                setup.ReportName = "Черновик";
                setup.Page = TraceSetupViewModel.FindPage;   // третье окно
                main.Navigate(ops.Objects);                  // уход по меню – окна закрываются
            });
            shell.ShowModal(setup, blocksMenu: false);
            UiThread.DoEvents();
            Assert.Null(shell.OverlayContent);
            Assert.NotSame(traces, main.SelectedContent);

            object? reopened = null;
            var page = -1;
            bool? massAtReopen = null;
            string? nameAtReopen = null;
            Later(() =>
            {
                reopened = shell.OverlayContent;
                page = setup.Page;
                massAtReopen = setup.UseMass;
                nameAtReopen = setup.ReportName;
                shell.CloseModal(false);
            });
            main.GoBack();
            UiThread.DoEvents();

            Assert.Same(traces, main.SelectedContent);
            Assert.Same(setup, reopened);                      // то же окно настройки
            Assert.Equal(TraceSetupViewModel.FindPage, page);  // на той же странице
            Assert.False(massAtReopen);
            Assert.Equal("Сохранённый", nameAtReopen);
        });

    [Fact]
    public void Тест412_Остатки_и_обороты_возврат_на_ту_же_страницу()
        => UiThread.Run(() =>
        {
            var shell = new ShellHost();
            using var sp = Services(shell);
            var main = sp.GetRequiredService<MainViewModel>();
            var ops = (OperationsViewModel)main.Nodes[0];
            var setup = main.Reports.Setup;
            main.Navigate(setup);
            setup.Page = 2;                 // третье окно – отчётная иерархия
            main.Navigate(ops.Objects);
            main.GoBack();

            Assert.Same(setup, main.SelectedContent);
            Assert.Equal(2, setup.Page);
            setup.OnOpened();               // окно на экране (Loaded) – страница прежняя
            Assert.Equal(2, setup.Page);

            // Обычный вход по меню – как прежде, с первой страницы настройки.
            main.Navigate(ops.Objects);
            main.Navigate(setup);
            setup.OnOpened();
            Assert.Equal(1, setup.Page);
        });
}
