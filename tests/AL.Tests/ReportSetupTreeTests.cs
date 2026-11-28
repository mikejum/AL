using System.Windows;
using System.Windows.Controls;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 168 (замечания пользователя, 07.10.2026), «Остатки и обороты», второе окно:
/// а) вкладка «Служебные», «Рз» – в словаре есть «Зарезервировано» (любым основанием), как в отборе «Рз»;
/// б) «Словарь» запоминает ширину: доли дерева и словаря – в настройках, общие для всех вкладок.
/// </summary>
[Collection("Настройки программы")]
public sealed class ReportSetupTreeTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void а_Рз_в_словаре_Служебных_есть_Зарезервировано()
        => UiThread.Run(() =>
        {
            var setup = new BalanceReportSetupViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                new MainHost.DialogStub(), new MainHost.ShellStub());
            setup.Page = 2;
            var traits = setup.Trees.Single(t => t.Header == "Служебные");
            traits.Nav.Selected = traits.Nav.Roots.Single().Children.Single(c => c.Name == ObjectReserve.ShortName);
            Assert.Equal(ObjectReserve.Values.ToList(), traits.Nav.NodeValues.ToList());
            Assert.Equal(ObjectReserve.HeldWord, traits.Nav.NodeValues.Last());
        });

    [Fact]
    public void б_Ширина_словаря_запоминается()
    {
        var s = UserSettings.Current;
        var was = (s.GetColumnWidth(ReportTreeView.WidthsKey, "tree"), s.GetColumnWidth(ReportTreeView.WidthsKey, "dictionary"));
        try
        {
            s.SetColumnWidth(ReportTreeView.WidthsKey, "tree", 300);
            s.SetColumnWidth(ReportTreeView.WidthsKey, "dictionary", 450);
            UiThread.Run(() =>
            {
                var view = new ReportTreeView();
                var host = new Window { Content = view, Width = 800, Height = 400, ShowActivated = false, WindowStyle = WindowStyle.None };
                host.Show();
                UiThread.DoEvents();
                var tree = (ColumnDefinition)view.FindName("TreeCol");
                var dictionary = (ColumnDefinition)view.FindName("DictionaryCol");
                Assert.Equal(new GridLength(300, GridUnitType.Star), tree.Width);
                Assert.Equal(new GridLength(450, GridUnitType.Star), dictionary.Width);
                host.Close();
            });
        }
        finally
        {
            s.SetColumnWidth(ReportTreeView.WidthsKey, "tree", was.Item1 ?? 0);
            s.SetColumnWidth(ReportTreeView.WidthsKey, "dictionary", was.Item2 ?? 0);
        }
    }

    /// <summary>
    /// в) И В «НАСТРОЙКЕ» (решение пользователя, 07.10.2026): дерево справочников – доли дерева, словаря и синонимов запоминаются;
    ///    у справочника без синонимов («Свойства субъектов») – свой набор, а столбец синонимов там скрыт и после чужих долей.
    /// </summary>
    [Fact]
    public void в_Ширины_дерева_справочников_в_Настройке()
    {
        var s = UserSettings.Current;
        var key = ReferenceNavView.PanelWidthsKey;
        var noSyn = key + ": без синонимов";
        var was = new[] { (key, "tree"), (key, "dictionary"), (key, "synonyms"), (noSyn, "tree"), (noSyn, "dictionary") }
            .Select(k => (k.Item1, k.Item2, s.GetColumnWidth(k.Item1, k.Item2))).ToList();
        try
        {
            s.SetColumnWidth(key, "tree", 500);
            s.SetColumnWidth(key, "dictionary", 200);
            s.SetColumnWidth(key, "synonyms", 100);
            s.SetColumnWidth(noSyn, "tree", 400);
            s.SetColumnWidth(noSyn, "dictionary", 300);
            using var host = new MainHost(_db);
            UiThread.Run(() =>
            {
                var settings = host.Services.GetService(typeof(SettingsViewModel)) as SettingsViewModel;
                var view = new ReferenceNavView { DataContext = settings!.ObjectsNav };
                var window = new Window { Content = view, Width = 1100, Height = 600, ShowActivated = false, WindowStyle = WindowStyle.None };
                window.Show();
                UiThread.DoEvents();
                ColumnDefinition Col(string name) => (ColumnDefinition)view.FindName(name);
                Assert.Equal(new GridLength(500, GridUnitType.Star), Col("TreeCol").Width);
                Assert.Equal(new GridLength(200, GridUnitType.Star), Col("DictionaryCol").Width);
                Assert.Equal(new GridLength(100, GridUnitType.Star), Col("SynonymsCol").Width);

                // То же представление со «Свойствами субъектов»: свой набор, синонимы скрыты.
                view.DataContext = settings.SubjectsNav;
                UiThread.DoEvents();
                Assert.Equal(new GridLength(400, GridUnitType.Star), Col("TreeCol").Width);
                Assert.Equal(new GridLength(300, GridUnitType.Star), Col("DictionaryCol").Width);
                Assert.Equal(0, Col("SynonymsCol").ActualWidth);
                window.Close();
            });
        }
        finally
        {
            foreach (var (k, c, v) in was)
            {
                s.SetColumnWidth(k, c, v ?? 0);
            }
        }
    }
}
