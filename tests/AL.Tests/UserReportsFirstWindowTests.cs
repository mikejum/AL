using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 230 (решения пользователя, 12.10.2026): «Отчёты пользователя» – первое окно «Остатков и оборотов». Пункт меню
/// «3. Остатки и обороты» открывает список отчётов; «Настроить» при выделенном отчёте ведёт во второе окно, в поле «Сохранить
/// отчёт как пользовательский» – этот отчёт, и правка настроек его не стирает; Ctrl+«Настроить» – без привязки; «Добавить» –
/// сперва название, затем настройка; «Назад» с первой страницы настройки – в список. Окна перенумерованы (1–4), пункты меню –
/// «1. Объекты», «2. Операции», «3. Остатки и обороты», «4. Документы».
/// </summary>
[Collection("Настройки программы")]
public sealed class UserReportsFirstWindowTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly System.Collections.Generic.List<SavedReport> _wasReports = UserSettings.Current.SavedReports.ToList();

    public void Dispose()
    {
        UserSettings.Current.SavedReports.Clear();
        UserSettings.Current.SavedReports.AddRange(_wasReports);
        _db.Dispose();
    }

    [Fact]
    public void а_Первое_окно_Настроить_Ctrl_Добавить_Назад()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        // Здесь проверяется возврат и привязка, а неполный отчёт сохранять нельзя.
        // На новый вопрос при выходе отвечаем «Нет»; сохранение проверяет ReportSetupDiscardTests.
        host.Dialog.Answer = false;
        UiThread.Run(() =>
        {
            var main = host.Main;
            var ops = (OperationsViewModel)main.Nodes[0];
            var saved = main.Reports.SavedReports;
            var setup = main.Reports.Setup;

            // Меню: «Отчётов пользователя» пунктом нет, «3. Остатки и обороты» – их список.
            Assert.Equal(new[] { "1. Объекты", "2. Операции", "3. Извещения" },
                ops.Children.Select(c => c.MenuTitle));
            Assert.Same(saved, host.Main.Reports.Children[0]);   // «II. Отчёты → 1. Остатки и обороты» (28.10.2026)
            Assert.Same(saved, setup.MenuOwner);
            Assert.Equal("1. Отчёты пользователя: Остатки и обороты", saved.HeaderText);   // 13.10.2026 – вид отчётов в заголовке

            // Отчёт пользователя.
            UserSettings.Current.SavedReports.RemoveAll(r => r.Name == "Склад");
            UserSettings.Current.SavedReports.Add(new SavedReport { Name = "Склад", UseQuantity = true, UseMass = false });
            main.Navigate(saved);
            saved.Reload();
            saved.Selected = saved.Reports.First(r => r.Name == "Склад");
            Assert.Same(saved, main.SelectedContent);

            // «Настроить» при выделенном отчёте – второе окно, привязано к отчёту; подсвечен «3. Остатки и обороты».
            saved.Configure(unbound: false);
            Assert.Same(setup, main.SelectedContent);
            Assert.True(saved.IsSelected);
            Assert.False(setup.IsSelected);
            Assert.True(setup.IsPage1);
            Assert.Equal("2. Общие параметры отчета (Склад)", setup.HeaderText);
            Assert.True(setup.BoundToReport);
            Assert.Equal("Склад", setup.ReportName);

            // Правка настроек название не стирает.
            setup.UseMass = !setup.UseMass;
            Assert.Equal("Склад", setup.ReportName);
            setup.Page = 2;   // (кнопка «Дальше» проверяет параметры – здесь они не о том)
            Assert.StartsWith("3. Настроить отчетную иерархию", setup.HeaderText);

            // «Назад» со второй страницы – первая, с первой – список.
            setup.BackCommand.Execute(null);
            Assert.True(setup.IsPage1);
            setup.BackCommand.Execute(null);
            Assert.Same(saved, main.SelectedContent);
            Assert.Equal("Сохранить изменения?", Assert.Single(host.Dialog.Questions));

            // Ctrl+«Настроить» – без привязки: поле пусто, правка его не трогает (сохраняют в общем порядке).
            saved.Configure(unbound: true);
            Assert.Same(setup, main.SelectedContent);
            Assert.False(setup.BoundToReport);
            Assert.Equal(string.Empty, setup.ReportName);

            // Без привязки прежнее правило: набранное название стирает правка настроек.
            setup.ReportName = "Временный";
            setup.UseMass = !setup.UseMass;
            Assert.Equal(string.Empty, setup.ReportName);

            // «Добавить»: название проверяется (пустое и повтор – отказ), годное – во второе окно с этим названием.
            main.Navigate(saved);
            Assert.Null(saved.CheckNewName("  "));
            Assert.Null(saved.CheckNewName("склад"));
            var name = saved.CheckNewName("новый   отчёт");
            Assert.Equal("Новый отчёт", name);
            setup.UseMass = false;
            saved.StartNew(name!);
            var added = Assert.Single(UserSettings.Current.SavedReports, r => r.Name == name);
            Assert.Contains(added, saved.Reports);
            Assert.True(added.UseMass);
            Assert.Same(setup, main.SelectedContent);
            Assert.True(setup.BoundToReport);
            Assert.Equal("Новый отчёт", setup.ReportName);
            setup.UseMass = !setup.UseMass;
            Assert.Equal("Новый отчёт", setup.ReportName);

            // Щелчок по пункту меню из настройки возвращает в список (правило окна MainWindow), здесь – прямой переход.
            main.Navigate(saved);
            Assert.Same(saved, main.SelectedContent);

            var source = Assert.Single(saved.Reports, r => r.Name == "Склад");
            saved.StartCopy(source, "Копия склада");
            var copy = Assert.Single(UserSettings.Current.SavedReports, r => r.Name == "Копия склада");
            Assert.Contains(copy, saved.Reports);
            Assert.False(copy.UseMass);
            Assert.Equal(copy.Name, setup.ReportName);
            main.Navigate(saved);

            host.Dialog.Answer = false;
            saved.DeleteCommand.Execute(copy);
            Assert.Equal("Удалить отчёт «Копия склада»?", host.Dialog.Questions.Last());
            Assert.Contains(copy, saved.Reports);
            host.Dialog.Answer = true;
            saved.DeleteCommand.Execute(copy);
            Assert.DoesNotContain(copy, UserSettings.Current.SavedReports);
        });
    }

    /// <summary>«Назад» видна во втором окне (первая страница настройки) – прежде только в третьем (12.10.2026).</summary>
    [Fact]
    public void в_Назад_во_втором_окне()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var setup = host.Main.Reports.Setup;
            setup.Page = 1;
            var view = new AL.Views.BalanceReportSetupView { DataContext = setup };
            var win = new System.Windows.Window
            {
                Width = 1400, Height = 900, Left = -3000, Top = 0, ShowInTaskbar = false,
                WindowStyle = System.Windows.WindowStyle.None, Content = view
            };
            win.Show();
            try
            {
                for (var i = 0; i < 6; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                var back = (System.Windows.Controls.Button)view.FindName("BackButton");
                Assert.True(back.IsVisible, "второе окно: «Назад» не видна");
                setup.Page = 2;
                for (var i = 0; i < 3; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                Assert.True(back.IsVisible, "третье окно: «Назад» не видна");
            }
            finally
            {
                win.Close();
            }
        });
    }

    /// <summary>Поиск в «Отчётах пользователя» (12.10.2026): по части названия, без учёта регистра; поле – стиля SearchBox (Ctrl+F).</summary>
    [Fact]
    public void г_Поиск_в_отчётах_пользователя()
    {
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var saved = host.Main.Reports.SavedReports;
            UserSettings.Current.SavedReports.RemoveAll(r => r.Name is "Склад" or "Касса" or "Склад сырья");
            UserSettings.Current.SavedReports.AddRange(new[]
            {
                new SavedReport { Name = "Склад" }, new SavedReport { Name = "Касса" }, new SavedReport { Name = "Склад сырья" },
            });

            saved.Reload();
            saved.Selected = saved.Reports.First(r => r.Name == "Склад");   // выделяет пользователь (12.10.2026: сам список не выделяет)
            saved.SearchText = "склад";
            Assert.Equal(new[] { "Склад", "Склад сырья" }, saved.Reports.Select(r => r.Name).Where(n => n is "Склад" or "Касса" or "Склад сырья"));
            Assert.True(saved.HasSearchText);
            Assert.Equal("Склад", saved.Selected?.Name);

            saved.ClearSearchCommand.Execute(null);
            Assert.Contains(saved.Reports, r => r.Name == "Касса");

            var view = new AL.Views.SavedReportsView { DataContext = saved };
            var win = new System.Windows.Window
            {
                Width = 900, Height = 600, Left = -3000, Top = 0, ShowInTaskbar = false,
                WindowStyle = System.Windows.WindowStyle.None, Content = view
            };
            win.Show();
            try
            {
                for (var i = 0; i < 4; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                var box = (System.Windows.Controls.TextBox)view.FindName("SearchBox");
                Assert.True(box.IsVisible);
                Assert.Same(System.Windows.Application.Current.FindResource("SearchBox"), box.Style);
                box.Text = "касс";
                Assert.Equal("Касса", Assert.Single(saved.Reports).Name);
            }
            finally
            {
                saved.SearchText = string.Empty;
                win.Close();
            }
        });
    }

    [Fact]
    public void б_Номера_окон_отчёта()
    {
        // Четвёртое окно – сам отчёт; номера окон в заголовках и в переводе.
        Assert.Contains("\"4. Остатки и обороты ({0})\"",
            System.IO.File.ReadAllText(SourcePath("src", "AL", "ViewModels", "BalanceReportViewModel.cs")));
        Assert.Equal("1. User reports: Balances and turnover", LangEnText("1. Отчёты пользователя: Остатки и обороты"));
        Assert.Equal("1. User reports: Tracing", LangEnText("1. Отчёты пользователя: Трассировка"));
        Assert.Equal("2. General report parameters ({0})", LangEnText("2. Общие параметры отчета ({0})"));
        Assert.Equal("3. Set up the report hierarchy ({0})", LangEnText("3. Настроить отчетную иерархию ({0})"));
        Assert.Equal("4. Balances and turnover ({0})", LangEnText("4. Остатки и обороты ({0})"));
    }

    private static string LangEnText(string ru)
        => LangEn.Map.TryGetValue(ru, out var en) ? en : string.Empty;

    private static string SourcePath(params string[] parts)
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !System.IO.Directory.Exists(System.IO.Path.Combine(dir, "src")))
        {
            dir = System.IO.Path.GetDirectoryName(dir);
        }

        return System.IO.Path.Combine(new[] { dir! }.Concat(parts).ToArray());
    }
}
