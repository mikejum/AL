using System.Reflection;
using System.Text.Json;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class ReportSubjectLinkFilterTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    [InlineData(true)]
    public void Сс_сохраняется_восстанавливается_и_сбрасывается(bool? value) => UiThread.Run(() =>
    {
        using var db = new TestBase();
        var state = new MainHost.StateStub { CurrentSubjectId = db.Me };
        var setup = new BalanceReportSetupViewModel(db.Repo, state, new MainHost.DialogStub(), new MainHost.ShellStub());
        setup.FilterSubjectLink = value;
        var build = typeof(BalanceReportSetupViewModel).GetMethod("BuildReport", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var report = (SavedReport)build.Invoke(setup, new object[] { "Отбор по связи" })!;
        var restored = JsonSerializer.Deserialize<SavedReport>(JsonSerializer.Serialize(report))!;
        var other = new BalanceReportSetupViewModel(db.Repo, state, new MainHost.DialogStub(), new MainHost.ShellStub());
        other.LoadFrom(restored);
        Assert.Equal(value, other.FilterSubjectLink);
        other.ResetObjectFiltersCommand.Execute(null);
        Assert.Null(other.FilterSubjectLink);
        Assert.Null(JsonSerializer.Deserialize<SavedReport>("{}")!.FilterSubjectLink);
    });
}
