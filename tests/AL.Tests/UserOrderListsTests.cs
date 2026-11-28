using System.IO;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 457 (в ветке – 451; решения пользователя, 23.10.2026): а) первые окна «Остатков и оборотов» («Отчёты пользователя») и «Форм» – порядок
/// пользователя по образцу «4. Трассировка»: столбец «№», «Выше»/«Ниже», перетаскивание (брошенный встаёт на место цели), пересохранение
/// на месте; б) высота строк – как в первом окне «Трассировки»; в) ярлыки мест хранения – снова «+» в конце полосы, пункта «Добавить» в
/// правом меню ярлыка нет.
/// </summary>
[Collection("Настройки программы")]
public sealed class UserOrderListsTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly List<SavedReport> _wasReports = UserSettings.Current.SavedReports.ToList();
    private readonly List<SavedForm>? _wasForms = UserSettings.Current.SavedForms?.ToList();
    private readonly List<SavedTraceReport>? _wasTrace = UserSettings.Current.SavedTraceReports?.ToList();

    public void Dispose()
    {
        UserSettings.Current.SavedReports.Clear();
        UserSettings.Current.SavedReports.AddRange(_wasReports);
        UserSettings.Current.SavedForms = _wasForms ?? new List<SavedForm>();
        UserSettings.Current.SavedTraceReports = _wasTrace ?? new List<SavedTraceReport>();
        FormStore.Reload();
        TraceReportStore.Reload();
        _db.Dispose();
    }

    [Fact]
    public void а_Отчёты_пользователя_порядок_номер_перетаскивание()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var saved = host.Main.Reports.SavedReports;
            UserSettings.Current.SavedReports.Clear();
            UserSettings.Current.SavedReports.AddRange(new[]
            {
                new SavedReport { Name = "В" }, new SavedReport { Name = "А" }, new SavedReport { Name = "Б" },
            });

            string Order() => string.Join(",", saved.Reports.Select(r => r.Number + "." + r.Name));
            saved.Reload();
            Assert.Equal("1.В,2.А,3.Б", Order());   // не по названию

            saved.Selected = saved.Reports.Single(r => r.Name == "А");
            saved.MoveUpCommand.Execute(null);
            Assert.Equal("1.А,2.В,3.Б", Order());
            Assert.Equal("А", saved.Selected?.Name);
            saved.MoveUpCommand.Execute(null);   // выше некуда
            Assert.Equal("1.А,2.В,3.Б", Order());

            saved.MoveOnto(saved.Reports.Single(r => r.Name == "А"), saved.Reports.Single(r => r.Name == "Б"));   // вниз – за целью
            Assert.Equal("1.В,2.Б,3.А", Order());
            saved.MoveOnto(saved.Reports.Single(r => r.Name == "А"), saved.Reports.Single(r => r.Name == "В"));   // вверх – перед ней
            Assert.Equal("1.А,2.В,3.Б", Order());

            // Пересохранение – на месте (как в «Трассировке»).
            UserOrder.Replace(UserSettings.Current.SavedReports, new SavedReport { Name = "В" }, r => r.Name == "В");
            saved.Reload();
            Assert.Equal("1.А,2.В,3.Б", Order());

            // Отбор поиском номера не меняет.
            saved.SearchText = "Б";
            Assert.Equal("3.Б", Order());
            saved.SearchText = string.Empty;

            // ТЕСТ 458 (в ветке – 452; решение пользователя, 23.10.2026): выпадающий список названий настройки и список значка «Показать отчёт» «Форм» –
            // тем же порядком пользователя (прежде по алфавиту); у «Форм» – и раздел «Трассировки».
            var setup = host.Main.Reports.Setup;
            setup.Page = 1;
            setup.Page = 2;   // вход на страницу иерархии перечитывает список названий
            Assert.Equal(new[] { "А", "В", "Б" }, setup.SavedReportNames.ToArray());

            UserSettings.Current.SavedTraceReports = new List<SavedTraceReport> { new() { Name = "Я" }, new() { Name = "Ю" } };
            var editor = new FormEditorViewModel(new MainHost.DialogStub(), new MainHost.ShellStub(), new SavedForm { Name = "Ф" });
            Assert.Equal(new[] { "А", "В", "Б" }, editor.SavedReports.Select(r => r.Name).ToArray());
            Assert.Equal(new[] { "Я", "Ю" }, editor.SavedTraceReports.Select(r => r.Name).ToArray());
        });

        Assert.Contains("UserOrder.Replace(list, report",
            File.ReadAllText(SourcePath("src", "AL", "ViewModels", "BalanceReportSetupViewModel.cs")));
    }

    [Fact]
    public void б_Формы_порядок_номер_перетаскивание()
    {
        UserSettings.Current.SavedForms = new List<SavedForm>();
        FormStore.Reload();
        foreach (var name in new[] { "В", "А", "Б" })
        {
            FormStore.Save(new SavedForm { Name = name });
        }

        UiThread.Run(() =>
        {
            var list = new FormsViewModel(new MainHost.DialogStub(), new MainHost.ShellStub());
            string Order() => string.Join(",", list.Forms.Select(f => f.Number + "." + f.Name));
            list.Reload();
            Assert.Equal("1.В,2.А,3.Б", Order());

            list.Selected = list.Forms.Single(f => f.Name == "Б");
            list.MoveUpCommand.Execute(null);
            Assert.Equal("1.В,2.Б,3.А", Order());
            Assert.Equal("Б", list.Selected?.Name);

            list.MoveOnto(list.Forms.Single(f => f.Name == "В"), list.Forms.Single(f => f.Name == "А"));
            Assert.Equal("1.Б,2.А,3.В", Order());

            FormStore.Save(new SavedForm { Name = "А" });   // пересохранение – на месте
            list.Reload();
            Assert.Equal("1.Б,2.А,3.В", Order());
        });
    }

    [Fact]
    public void в_Высота_строк_как_в_Трассировке()
    {
        MainHost.SeedObject(_db);
        using var host = new MainHost(_db);
        UserSettings.Current.SavedReports.Clear();
        UserSettings.Current.SavedReports.Add(new SavedReport { Name = "Отчёт" });
        UserSettings.Current.SavedForms = new List<SavedForm> { new() { Name = "Форма" } };
        UserSettings.Current.SavedTraceReports = new List<SavedTraceReport> { new() { Name = "Трасса" } };
        FormStore.Reload();
        TraceReportStore.Reload();

        UiThread.Run(() =>
        {
            double RowHeight(System.Windows.Controls.UserControl view)
            {
                var win = new System.Windows.Window
                {
                    Width = 900, Height = 600, Left = -3000, Top = 0, ShowInTaskbar = false,
                    WindowStyle = System.Windows.WindowStyle.None, Content = view,
                };
                win.Show();
                try
                {
                    for (var i = 0; i < 4; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                    var grid = (System.Windows.Controls.DataGrid)view.FindName("Grid");
                    var row = (System.Windows.Controls.DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(0);
                    return row.ActualHeight;
                }
                finally
                {
                    win.Close();
                }
            }

            var trace = RowHeight(new AL.Views.TraceReportsView
            {
                DataContext = new TraceReportsViewModel(_db.Repo, new MainHost.StateStub(), new MainHost.DialogStub(), new MainHost.ShellStub()),
            });
            var reports = RowHeight(new AL.Views.SavedReportsView { DataContext = host.Main.Reports.SavedReports });
            var forms = RowHeight(new AL.Views.FormsView { DataContext = new FormsViewModel(new MainHost.DialogStub(), new MainHost.ShellStub()) });
            Assert.True(trace > 20, $"Трассировка: {trace}");
            Assert.Equal(trace, reports, 1);
            Assert.Equal(trace, forms, 1);
        });
    }

    [Fact]
    public void г_Ярлыки_мест_плюс_без_пункта_Добавить()
    {
        var xaml = File.ReadAllText(SourcePath("src", "AL", "Views", "CurrentObjectsView.xaml"));
        Assert.Contains("MouseLeftButtonDown=\"OnPlaceTabPlus\"", xaml);
        Assert.DoesNotContain("OnPlaceTabAdd", xaml);
    }

    private static string SourcePath(params string[] parts)
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src")))
        {
            dir = Path.GetDirectoryName(dir);
        }

        return Path.Combine(new[] { dir! }.Concat(parts).ToArray());
    }
}
