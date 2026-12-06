using System.IO;
using System.Text.Json;
using AL.Services;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class DefaultFormsTests : IDisposable
{
    private readonly List<SavedReport> _balance = UserSettings.Current.SavedReports;
    private readonly List<SavedTraceReport> _trace = UserSettings.Current.SavedTraceReports;
    private readonly List<SavedForm> _forms = UserSettings.Current.SavedForms;
    private readonly List<string> _offered = UserSettings.Current.DefaultReportsOffered;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "AL-default-forms-" + Guid.NewGuid().ToString("N"));

    public DefaultFormsTests()
    {
        Directory.CreateDirectory(_folder);
        UserSettings.Current.SavedReports = new();
        UserSettings.Current.SavedTraceReports = new();
        UserSettings.Current.SavedForms = new();
        UserSettings.Current.DefaultReportsOffered = new();
    }

    public void Dispose()
    {
        UiThread.Run(() =>
        {
            var s = UserSettings.Current;
            s.SavedReports = _balance;
            s.SavedTraceReports = _trace;
            s.SavedForms = _forms;
            s.DefaultReportsOffered = _offered;
            s.Save();
            FormStore.Reload();
            TraceReportStore.Reload();
        });
        Directory.Delete(_folder, true);
    }

    private string Bundle()
    {
        var file = new DefaultReportsFile {
            BalanceReports = new() { new() { Name = "Баланс", Id = "bundle-balance" } },
            TraceReports = new() { new() { Name = "История", Id = "bundle-trace" } },
            Forms = new() { new() { Name = "Форма", Elements = new() {
                new() { Kind = FormElement.CellKind, ReportId = "bundle-balance", ReportName = "Баланс" },
                new() { Kind = FormElement.CellKind, ReportId = "bundle-trace", ReportName = "История", ReportType = FormElement.TraceReport }
            } } }
        };
        var path = Path.Combine(_folder, "default-reports.json");
        File.WriteAllText(path, JsonSerializer.Serialize(file));
        return path;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Форма_получает_ключи_существующих_отчётов_при_установке_и_восстановлении(bool restore)
        => UiThread.Run(() =>
        {
            var s = UserSettings.Current;
            var balance = new SavedReport { Name = "Баланс", Id = "local-balance" };
            var trace = new SavedTraceReport { Name = "История", Id = "local-trace" };
            s.SavedReports.Add(balance);
            s.SavedTraceReports.Add(trace);
            var path = Bundle();
            Assert.Equal(restore ? 3 : 1, restore ? DefaultReports.Restore(path) : DefaultReports.Apply(path));
            if (!restore) { Assert.Same(balance, s.SavedReports[0]); Assert.Same(trace, s.SavedTraceReports[0]); }
            var form = Assert.Single(s.SavedForms);
            Assert.Equal("local-balance", form.Elements[0].ReportId);
            Assert.Equal("local-trace", form.Elements[1].ReportId);
            Assert.Contains("form:Форма", s.DefaultReportsOffered);
            Assert.Same(form, Assert.Single(FormStore.Forms));
            s.SavedForms.Clear();
            Assert.Equal(0, DefaultReports.Apply(path));
            Assert.Empty(s.SavedForms);
            Assert.Equal(3, DefaultReports.Restore(path));
            Assert.Single(s.SavedForms);
        });

    [Fact]
    public void Своя_форма_не_заменяется_при_запуске_но_восстанавливается_по_команде()
        => UiThread.Run(() =>
        {
            var own = new SavedForm { Name = "Форма" };
            UserSettings.Current.SavedForms.Add(own);
            var path = Bundle();
            Assert.Equal(2, DefaultReports.Apply(path));
            Assert.Same(own, Assert.Single(UserSettings.Current.SavedForms));
            Assert.Equal(3, DefaultReports.Restore(path));
            Assert.NotSame(own, Assert.Single(UserSettings.Current.SavedForms));
            Assert.Equal(2, UserSettings.Current.SavedForms[0].Elements.Count);
        });

    [Fact]
    public void Комплект_без_форм_сохраняет_пользовательскую_форму()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "release", "default-reports.json"))) root = root.Parent;
        Assert.NotNull(root);
        var file = JsonSerializer.Deserialize<DefaultReportsFile>(File.ReadAllText(Path.Combine(root!.FullName, "release", "default-reports.json")))!;
        Assert.Empty(file.Forms);
        // 28.11.2026: сохранённый профиль запущенной Debug-копии с собственной base.accdb.
        Assert.Equal(12, file.BalanceReports.Count);
        Assert.Equal(11, file.TraceReports.Count);
        foreach (var name in new[] { "Текущие остатки", "Обороты за текущий месяц", "Отчет по денежным средствам",
            "Зачислено денег в текущем месяце", "Перечислено денег в текущем месяце", "Передано товаров в текущем месяце",
            "Получено товаров в текущем месяце", "Обязательства", "Зарплата работникам за текущий год",
            "Потребление в текущем месяце", "Бухгалтерский (естественный) баланс", "Трудовой результат за месяц" })
            Assert.Contains(file.BalanceReports, report => report.Name == name);
        Assert.Contains(file.TraceReports, report => report.Name == "История");
        Assert.All(file.BalanceReports, r => Assert.Null(r.UnitIds));
        Assert.All(file.TraceReports, r => Assert.Null(r.UnitIds));
        UiThread.Run(() =>
        {
            var path = Path.Combine(root.FullName, "release", "default-reports.json");
            var own = new SavedForm { Name = "Своя форма" };
            UserSettings.Current.SavedForms.Add(own);
            Assert.Equal(file.BalanceReports.Count + file.TraceReports.Count, DefaultReports.Apply(path));
            // Галочки показателей переносятся в комплект независимо от локальных ID единиц.
            var composition = Assert.Single(UserSettings.Current.SavedTraceReports,
                r => r.Name == "Вещественный состав");
            Assert.True(composition.UseQuantity);
            Assert.True(composition.UseMass);
            Assert.True(composition.UseVolume);
            Assert.True(composition.UseLength);
            Assert.True(composition.UseArea);
            Assert.Null(composition.UnitIds);
            Assert.Same(own, Assert.Single(FormStore.Forms));
            Assert.Equal(0, DefaultReports.Apply(path));
            Assert.Same(own, Assert.Single(UserSettings.Current.SavedForms));
        });
    }
}
