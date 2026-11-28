using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class ReportViewMemoryTests : IDisposable
{
    private readonly TestBase _db = new();
    public void Dispose() => _db.Dispose();

    [Fact]
    public void Режимы_двух_отчётов_независимы_и_переименование_сохраняет_выбор()
        => UiThread.Run(() =>
        {
            var before = new Dictionary<string, int>(UserSettings.Current.ViewModeByReport);
            try
            {
                UserSettings.Current.ViewModeByReport.Clear();
                MainHost.SeedObject(_db);
                BalanceReportViewModel Balance(string name, bool remember = true) => new(_db.Repo,
                    new MainHost.ShellStub(), new MainHost.DialogStub(),
                    new BalanceReportParams(new List<int>(), null, DateTime.Now,
                        true, false, false, false, false, true, true, true, true,
                        new[] { new CharacteristicKey("Объект", "Название") }), reportName: name, rememberView: remember);
                var first = Balance("Первый");
                first.IsFormMode = true;
                first.ChartShown = true;
                var second = Balance("Второй");
                Assert.False(second.IsFormMode);
                Assert.False(second.ChartShown);
                Assert.True(Balance("Первый").IsFormMode);
                Assert.False(Balance("Первый", remember: false).IsFormMode);
                ReportViewMemory.Rename("Первый", "Новое имя", ReportViewMemory.BalanceMode, ReportViewMemory.BalanceChart);
                Assert.True(Balance("Новое имя").IsFormMode);
                Assert.True(Balance("Новое имя").ChartShown);
                Assert.False(Balance("Второй").IsFormMode);

                var trace = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(),
                    new MainHost.DialogStub(), new MainHost.ShellStub(), 0, string.Empty) { ReportName = "Первый" };
                trace.ResultMode = 1;
                Assert.Equal(1, UserSettings.Current.GetViewMode(ReportViewMemory.Key(ReportViewMemory.TraceMode, "Первый"), 0));
                Assert.Equal(0, UserSettings.Current.GetViewMode(ReportViewMemory.Key(ReportViewMemory.TraceMode, "Второй"), 0));
            }
            finally
            {
                UserSettings.Current.ViewModeByReport = before;
                UserSettings.Current.Save();
            }
        });
}
