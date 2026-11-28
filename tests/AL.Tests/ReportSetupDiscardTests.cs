using AL.Services;
using AL.ViewModels;
using AL.Views;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class ReportSetupDiscardTests : IDisposable
{
    private readonly TestBase _db = new();
    public void Dispose() => _db.Dispose();

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void Да_сохраняет_настройки_и_переходит_в_указанное_место(int kind, bool help)
        => UiThread.Run(() =>
        {
            MainHost.SeedObject(_db);
            using var host = new MainHost(_db);
            var main = host.Main;
            var name = "Проверка перехода " + Guid.NewGuid().ToString("N");
            if (kind == 0)
            {
                var setup = main.Reports.Setup;
                setup.BindTo(new SavedReport { Name = name, UseQuantity = true, UseClosing = true,
                    Hierarchy = new() { new() { Category = "Объект", Name = "Название" } } });
                main.Navigate(setup);
                setup.UseMass = true;
            }
            else
            {
                main.Navigate(main.Reports.TraceReports);
                if (kind == 1)
                {
                    var setup = new TraceSetupViewModel(_db.Repo, main.AppState, host.Dialog, host.Shell, 0, string.Empty);
                    setup.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
                    setup.ReportName = name;
                    setup.UseMass = true;
                    host.Shell.Overlay = setup;
                }
                else
                {
                    var setup = new TraceCompositeViewModel(_db.Repo, main.AppState, host.Dialog, host.Shell, null);
                    setup.Rows.Add(new TraceCompositeRow("Исходный", "Число"));
                    setup.ReportName = name;
                    host.Shell.Overlay = setup;
                }
            }
            var target = help ? (NavItemViewModel)main.HelpHome : main.Reports.TraceReports;
            var closedAll = host.Shell.ClosedAll;
            if (help) main.ShowHelpHome();
            else main.Navigate(target);
            Assert.Same(target, main.SelectedContent);
            if (kind != 0) Assert.True(host.Shell.ClosedAll > closedAll);
            Assert.Equal("Сохранить изменения?", Assert.Single(host.Dialog.Questions));
            if (kind == 0) Assert.Contains(UserSettings.Current.SavedReports, r => r.Name == name && r.UseMass);
            else Assert.NotNull(TraceReportStore.Find(name));
            Assert.NotNull(UserSettings.DirectoryOverride);
            var path = System.IO.Path.Combine(UserSettings.DirectoryOverride!, "settings.json");
            using var json = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(path));
            var saved = json.RootElement.GetProperty(kind == 0 ? "SavedReports" : "SavedTraceReports")
                .EnumerateArray().Single(r => r.GetProperty("Name").GetString() == name);
            if (kind < 2) Assert.True(saved.GetProperty("UseMass").GetBoolean());
            else Assert.Single(saved.GetProperty("Parts").EnumerateArray());
            // Повторный уход после успешного сохранения не задаёт второй вопрос.
            main.Navigate(main.Reports.SavedReports);
            Assert.Single(host.Dialog.Questions);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ошибка_сохранения_не_меняет_страницу_и_выделение_меню(bool help)
        => UiThread.Run(() =>
        {
            MainHost.SeedObject(_db);
            using var host = new MainHost(_db);
            var setup = host.Main.Reports.Setup;
            host.Main.Navigate(setup);
            setup.ReportName = string.Empty;
            setup.UseMass = !setup.UseMass;
            if (help) host.Main.ShowHelpHome();
            else host.Main.Navigate(host.Main.Reports.TraceReports);
            Assert.Same(setup, host.Main.SelectedContent);
            Assert.True(setup.MenuOwner!.IsSelected);
            Assert.False(host.Main.Reports.TraceReports.IsSelected);
            Assert.Equal("Сохранить изменения?", Assert.Single(host.Dialog.Questions));
        });

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Назад_из_трассировки_спрашивает_сохранение(bool composite, bool save)
        => UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            host.Dialog.Answer = save;
            var name = "Проверка выхода " + Guid.NewGuid().ToString("N");
            if (composite)
            {
                var setup = new TraceCompositeViewModel(_db.Repo, host.Main.AppState, host.Dialog, host.Shell, null);
                setup.Rows.Add(new TraceCompositeRow("Исходный", "Число"));
                setup.ReportName = name;
                host.Shell.Overlay = setup;
            }
            else
            {
                var setup = new TraceSetupViewModel(_db.Repo, host.Main.AppState, host.Dialog, host.Shell, 0, string.Empty);
                setup.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
                setup.ReportName = name;
                setup.Page = 0;
                host.Shell.Overlay = setup;
            }
            host.Main.GoBack();
            Assert.Equal("Сохранить изменения?", Assert.Single(host.Dialog.Questions));
            Assert.Null(host.Shell.Overlay);
            Assert.Equal(save, TraceReportStore.Find(name) is not null);
        });

    [Fact]
    public void Новый_составной_отчёт_с_выбранными_частями_не_считается_сохранённым()
        => UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            host.Dialog.Answer = false;
            var setup = new TraceCompositeViewModel(_db.Repo, host.Main.AppState, host.Dialog, host.Shell, null,
                new[] { new SavedTraceReport { Name = "Исходный" } });
            Assert.True(setup.PromptSaveBeforeLeave());
            Assert.Equal("Сохранить изменения?", Assert.Single(host.Dialog.Questions));
        });

    [Fact]
    public void Сброс_неизменённой_настройки_остатков_не_обращается_к_базе()
        => UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var setup = host.Main.Reports.Setup;
            var opened = AL.Data.DbCounter.OpenedOnThisThread;
            var rebuilds = 0;
            setup.Chosen.CollectionChanged += (_, _) => rebuilds++;
            setup.ColumnChosen.CollectionChanged += (_, _) => rebuilds++;
            setup.DiscardUnsavedChanges();
            setup.DiscardUnsavedChanges();
            Assert.Equal(opened, AL.Data.DbCounter.OpenedOnThisThread);
            Assert.Equal(0, rebuilds);
        });

    [Fact]
    public void Без_правок_вопроса_нет_а_невалидные_правки_сохраняются_на_экране()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var setup = main.Reports.Setup;
            main.Navigate(setup);
            main.Navigate(main.Reports.TraceReports);
            Assert.Empty(host.Dialog.Questions);
            main.Navigate(setup);
            setup.ReportName = string.Empty;
            setup.UseMass = !setup.UseMass;
            main.Navigate(main.Reports.TraceReports);
            Assert.Same(setup, main.SelectedContent);
            Assert.Equal("Сохранить изменения?", Assert.Single(host.Dialog.Questions));
            Assert.Contains("Введите название отчёта.", host.Dialog.Messages);
        });
    }
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Уход_из_настройки_спрашивает_сохранить_изменения(bool trace, bool save)
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        host.Dialog.Answer = save;
        UiThread.Run(() =>
        {
            var main = host.Main;
            if (trace)
            {
                main.Navigate(main.Reports.TraceReports);
                var setup = new TraceSetupViewModel(_db.Repo, main.AppState, host.Dialog, host.Shell, 0, string.Empty);
                setup.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
                setup.ReportName = "Проверка сохранения трассировки";
                setup.UseMass = true;
                host.Shell.Overlay = setup;
                main.Navigate(main.Reports.SavedReports);
                Assert.Equal(save, TraceReportStore.Find("Проверка сохранения трассировки") is not null);
            }
            else
            {
                var setup = main.Reports.Setup;
                setup.BindTo(new SavedReport { Name = "Проверка сохранения остатков", UseQuantity = true,
                    UseClosing = true, Hierarchy = new() { new() { Category = "Объект", Name = "Название" } } });
                main.Navigate(setup);
                setup.UseMass = true;
                main.Navigate(main.Reports.TraceReports);
                Assert.Equal(save, UserSettings.Current.SavedReports.Any(r => r.Name == "Проверка сохранения остатков" && r.UseMass));
            }
            Assert.Equal("Сохранить изменения?", Assert.Single(host.Dialog.Questions));
        });
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Остатки_повторное_открытие_показывает_сохранённый_флажок_после_ухода_в_меню(bool otherMenu)
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        host.Dialog.Answer = false;
        UiThread.Run(() =>
        {
            var main = host.Main;
            var setup = main.Reports.Setup;
            var saved = main.Reports.SavedReports;
            var previous = UserSettings.Current.SavedReports.ToList();
            var report = new SavedReport
            {
                Name = "Проверка флажка", UseMass = false, UseQuantity = true, UseClosing = true,
                Hierarchy = new() { new() { Category = "Объект", Name = "Название" } }
            };
            var view = new BalanceReportSetupView { DataContext = setup };
            var holder = new ContentControl();
            var window = new Window
            {
                Content = holder, Width = 1400, Height = 900, Left = -10000,
                ShowInTaskbar = false, WindowStyle = WindowStyle.None
            };
            void Pump() { for (var i = 0; i < 3; i++) { UiThread.DoEvents(); window.UpdateLayout(); } }
            CheckBox MassBox() => UiThread.Find<CheckBox>(view).Single(c =>
                c.GetBindingExpression(ToggleButton.IsCheckedProperty)?.ParentBinding.Path.Path == nameof(setup.UseMass));
            try
            {
                UserSettings.Current.SavedReports.Add(report);
                main.Navigate(saved);
                saved.Reload();
                saved.Selected = saved.Reports.Single(r => r.Name == report.Name);
                saved.Configure(unbound: false);
                holder.Content = view;
                window.Show();
                Pump();
                Assert.False(MassBox().IsChecked);
                MassBox().IsChecked = true; // пользователь меняет именно флажок на экране
                Pump();
                Assert.True(setup.UseMass);
                main.Navigate(otherMenu ? main.Reports.TraceReports : saved);
                holder.Content = null;
                Pump(); // Unloaded сохраняет настройки: черновик уже должен быть сброшен
                Assert.False(report.UseMass);
                Assert.False(UserSettings.Current.LastReportSetup!.UseMass);
                main.Navigate(saved);
                saved.Reload();
                saved.Selected = saved.Reports.Single(r => r.Name == report.Name);
                saved.Configure(unbound: false);
                holder.Content = view;
                Pump();
                Assert.False(MassBox().IsChecked);
                Assert.Equal(report.Name, setup.ReportName);
                Assert.Empty(host.Dialog.Messages);
            }
            finally
            {
                window.Close();
                UserSettings.Current.SavedReports = previous;
            }
        });
    }

    [Fact]
    public void Сохранённая_правка_остаётся_после_выхода_из_настройки()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        host.Dialog.Answer = false;
        UiThread.Run(() =>
        {
            var main = host.Main;
            var setup = main.Reports.Setup;
            var reports = UserSettings.Current.SavedReports.ToList();
            try
            {
                setup.BindTo(new SavedReport
                {
                    Name = "Проверка сброса", UseQuantity = true, UseClosing = true,
                    Hierarchy = new() { new() { Category = "Объект", Name = "Название" } }
                });
                main.Navigate(setup);
                setup.UseMass = true;
                host.Dialog.Messages.Clear();
                setup.SaveReportCommand.Execute(null);
                Assert.Empty(host.Dialog.Messages);
                Assert.Contains(UserSettings.Current.SavedReports, r => r.Name == "Проверка сброса" && r.UseMass);
                setup.UseMass = false;
                setup.UseQuantity = false;
                main.Navigate(main.Reports.SavedReports);
                Assert.True(setup.UseMass);
                Assert.True(setup.UseQuantity);
                main.GoBack();
                Assert.Same(setup, main.SelectedContent);
                Assert.True(setup.UseMass);
                Assert.True(setup.UseQuantity);
            }
            finally
            {
                UserSettings.Current.SavedReports = reports;
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Трассировка_сбрасывает_правки_при_выходе_через_меню(bool sameMenu)
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        host.Dialog.Answer = false;
        UiThread.Run(() =>
        {
            var main = host.Main;
            main.Navigate(main.Reports.TraceReports);
            var setup = new TraceSetupViewModel(_db.Repo, main.AppState, host.Dialog, host.Shell,
                0, string.Empty, new SavedTraceReport { Name = "Проверка", UseQuantity = true, UseMass = false });
            host.Shell.Overlay = setup;
            setup.UseMass = true;
            setup.UseQuantity = false;
            setup.ReportName = "Несохранённое название";
            main.Navigate(sameMenu ? main.Reports.TraceReports : main.Reports.SavedReports);
            Assert.False(setup.UseMass);
            Assert.True(setup.UseQuantity);
            Assert.Equal("Проверка", setup.ReportName);
        });
    }

    [Fact]
    public void Трассировка_после_сохранения_сбрасывает_к_новой_версии()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        host.Dialog.Answer = false;
        UiThread.Run(() =>
        {
            var previous = UserSettings.Current.SavedTraceReports.ToList();
            try
            {
                var main = host.Main;
                main.Navigate(main.Reports.TraceReports);
                var setup = new TraceSetupViewModel(_db.Repo, main.AppState, host.Dialog, host.Shell, 0, string.Empty);
                setup.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
                setup.ReportName = "Сохранённая трассировка";
                setup.UseMass = true;
                setup.SaveReportCommand.Execute(null);
                Assert.Empty(host.Dialog.Messages);
                Assert.True(TraceReportStore.Find(setup.ReportName)!.UseMass);
                setup.UseMass = false;
                host.Shell.Overlay = setup;
                main.Navigate(main.Reports.SavedReports);
                Assert.True(setup.UseMass);
                Assert.Equal("Название", Assert.Single(setup.Levels).Name);
            }
            finally
            {
                UserSettings.Current.SavedTraceReports = previous;
                TraceReportStore.Reload();
            }
        });
    }

    [Fact]
    public void Составная_трассировка_сбрасывает_несохранённый_список()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        host.Dialog.Answer = false;
        UiThread.Run(() =>
        {
            var main = host.Main;
            main.Navigate(main.Reports.TraceReports);
            var setup = new TraceCompositeViewModel(_db.Repo, main.AppState, host.Dialog, host.Shell,
                new SavedTraceReport
                {
                    Name = "Составной", Composite = true,
                    Parts = new() { new() { Report = "Исходный", Indicator = "Количество" } }
                });
            host.Shell.Overlay = setup;
            setup.Rows.Clear();
            setup.ReportName = "Черновик";
            main.Navigate(main.Reports.SavedReports);
            Assert.Equal("Составной", setup.ReportName);
            Assert.Equal("Исходный", Assert.Single(setup.Rows).Report);
        });
    }
}
