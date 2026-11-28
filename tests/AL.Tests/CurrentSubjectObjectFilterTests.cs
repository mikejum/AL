using System.Reflection;
using AL.Data;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class CurrentSubjectObjectFilterTests : IDisposable
{
    private readonly TestBase _db = new();
    public void Dispose() => _db.Dispose();

    [Fact]
    public void Название_объекта_содержит_подстановку_в_обоих_отчётах()
        => UiThread.Run(() =>
        {
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            var balance = new BalanceReportSetupViewModel(_db.Repo, state, new MainHost.DialogStub(), new MainHost.ShellStub()) { Page = 2 };
            var trace = new TraceSetupViewModel(_db.Repo, state, new MainHost.DialogStub(), new MainHost.ShellStub(), 0, string.Empty);
            trace.LoadTrees();
            var balanceTree = balance.ShownTrees.Single(tab => tab.Header == "Свойства").Combined!;
            var traceTree = trace.LeftTabs.OfType<ReportTreeTab>().Single(tab => tab.Header == "Свойства").Combined!;
            foreach (var properties in new[] { balanceTree, traceTree })
            {
                var objects = Assert.Single(properties.TreeRoots).Children.Single(node => node.NavCaption == "Объекты");
                properties.Select(objects.Name == "Название" ? objects : objects.Children.Single(node => node.Name == "Название"));
                var tree = properties.Active;
                Assert.Single(tree.NodeValues, value => value == CharacteristicKey.CurrentSubjectToken);
                tree.SetSelectedValues(new[] { CharacteristicKey.CurrentSubjectToken });
                tree.ActivePanel = ReferenceNavViewModel.NavPanel.Dictionary;
                Assert.False(tree.CanEditHere);
                Assert.False(tree.CanDeleteHere);
                Assert.False(tree.CanEditSynonyms);
            }
        });

    [Fact]
    public void Подстановка_берёт_имя_текущего_субъекта_при_каждом_построении_и_не_переписывает_критерий()
    {
        var peter = _db.AddSubject("Петр", own: true);
        var anna = _db.AddSubject("Анна", own: true);
        UiThread.Run(() =>
        {
            // ID — источник истины; подпись состояния может быть устаревшей.
            var state = new MainHost.StateStub { CurrentSubjectId = peter, CurrentSubjectName = "Прежнее имя" };
            var balance = new BalanceReportSetupViewModel(_db.Repo, state, new MainHost.DialogStub(), new MainHost.ShellStub());
            var trace = new TraceSetupViewModel(_db.Repo, state, new MainHost.DialogStub(), new MainHost.ShellStub(), 0, string.Empty);
            var values = new[] { CharacteristicKey.CurrentSubjectToken, "Другое название" };
            IReadOnlyList<string> Resolve(object model, string method)
                => (IReadOnlyList<string>)model.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!
                    .Invoke(model, new object[] { values })!;
            foreach (var (id, name) in new[] { (peter, "Петр"), (anna, "Анна") })
            {
                state.CurrentSubjectId = id;
                Assert.Equal(new[] { name, "Другое название" }, Resolve(balance, "ResolveFilter"));
                Assert.Equal(new[] { name, "Другое название" }, Resolve(trace, "WithCurrentSubject"));
                Assert.Equal(CharacteristicKey.CurrentSubjectToken, values[0]);
            }
        });
    }
}
