using System.Data;
using System.Windows;
using System.Windows.Controls;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class OperationFieldRefreshTests
{
    [Fact]
    public void Комментарий_возвращается_в_ранее_открытое_окно_операций() => UiThread.Run(() =>
    {
        using var db = new TestBase(); using var host = new MainHost(db);
        MainHost.SeedObject(db);
        db.Repo.SetFieldHidden("Поля операции", "Комментарий", true);
        var vm = new CurrentOperationsViewModel(db.Repo, new MainHost.StateStub { CurrentSubjectId = db.Me }, host.Dialog, host.Shell);
        var view = new CurrentOperationsView { DataContext = vm };
        var window = WindowFor(view);
        try
        {
            window.Show(); UiThread.DoEvents();
            foreach (var hidden in new[] { true, false, true, false })
            {
                view.OnHidden();
                db.Repo.SetFieldHidden("Поля операции", "Комментарий", hidden);
                view.OnShownAgain(); vm.IsFormMode = false; UiThread.DoEvents();
                var grid = (DataGrid)view.FindName("Grid");
                Assert.NotEmpty(grid.Items.Cast<object>());
                Assert.Equal(!hidden, grid.Columns.Any(c => Equals(c.Header, Lang.T("Комментарий")) && c.Visibility == Visibility.Visible));
                vm.IsFormMode = true; UiThread.DoEvents();
                Assert.Equal(!hidden, vm.CurrentFields.Any(f => f.Name == "Комментарий"));
            }
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ссылка_объекта_показывает_субъекта_на_обеих_сторонах_операции(bool correct) => UiThread.Run(() =>
    {
        using var db = new TestBase(); using var host = new MainHost(db);
        const string link = "Ответственный";
        db.Repo.AddLinkColumn(SubjectLink.ObjectsTable, link);
        var first = db.AddSubject("Иванов"); var second = db.AddSubject("Петров");
        var reference = db.Repo.InsertReturningId(SubjectLink.ObjectsTable, new Dictionary<string, object?> { ["Название"] = "Стол" });
        var moment = DateTime.Today.AddHours(1);
        db.Repo.StageObjectLink("Стол", link, first);
        db.Repo.AddObjectsWithMerge(db.Me, null, moment, new[] { new ObjectAddData(reference, moment, 2, null, null) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
        var state = new MainHost.StateStub { CurrentSubjectId = db.Me };
        var modify = new ModifyOperationViewModel(db.Repo, state, host.Dialog, host.Shell, db.LiveObjectIds());
        Assert.True(modify.Load());
        Assert.Equal("Иванов", modify.BeforeRows[0].CatalogProps.Single(f => f.Name == link).Value);
        Assert.Equal("Иванов", modify.AfterRows[0].CatalogProps.Single(f => f.Name == link).Value);
        modify.AfterRows[0].CatalogProps.Single(f => f.Name == link).Value = "Петров";
        var marker = db.Repo.LastBlockId();
        Assert.True(modify.TryCommit(), string.Join(" | ", host.Dialog.Messages));
        var operation = db.Repo.MainOperationAfter(marker)!.Value;
        if (!correct)
        {
            var fix = new FixOperationsViewModel(db.Repo, state, host.Dialog, host.Shell);
            fix.Load();
            fix.SelectedRow = fix.View!.Cast<DataRowView>().Single(r => Convert.ToInt32(r["ID"]) == operation);
            var opened = false;
            host.Shell.Answer = content =>
            {
                var editor = Assert.IsType<ModifyOperationViewModel>(content);
                Assert.Equal("Иванов", editor.BeforeRows[0].CatalogProps.Single(f => f.Name == link).Value);
                Assert.Equal("Петров", editor.AfterRows[0].CatalogProps.Single(f => f.Name == link).Value);
                opened = true;
                return false;
            };
            Assert.False(fix.RunAction()); Assert.True(opened);
            host.Shell.Answer = null;
        }
        OperationBreakdownViewModel breakdown;
        if (correct)
        {
            var editor = new CorrectOperationViewModel(db.Repo, state, host.Dialog, host.Shell, operation);
            Assert.True(editor.Load()); breakdown = editor.Breakdown!;
        }
        else
        {
            var detail = new CorrectionDetailViewModel(db.Repo, state, host.Dialog, host.Shell, operation);
            Assert.True(detail.Load()); breakdown = detail.Breakdown!;
        }
        foreach (var (side, expected) in new[] { (breakdown.Expense, "Иванов"), (breakdown.Income, "Петров") })
        {
            var objects = side.Objects;
            objects.Load();
            var row = Assert.Single(objects.View!.Cast<DataRowView>());
            Assert.Equal(expected, row[link]);
            objects.SelectedRow = row; objects.IsFormMode = true;
            var view = new CurrentObjectsView { DataContext = objects };
            var window = WindowFor(view);
            try
            {
                window.Show(); UiThread.DoEvents();
                Assert.Equal(expected, objects.CurrentFields.Single(f => f.Name == link).Value);
                objects.IsFormMode = false; UiThread.DoEvents();
                var grid = (DataGrid)view.FindName("Grid");
                var column = grid.Columns.Single(c => Equals(c.Header, Lang.Field(link)));
                grid.ScrollIntoView(row, column); grid.UpdateLayout(); UiThread.DoEvents();
                Assert.Equal(expected, Assert.IsType<TextBlock>(column.GetCellContent(row)).Text);
            }
            finally { window.Close(); }
        }
    });

    private static Window WindowFor(UserControl view) => new() { Content = view, Width = 1200, Height = 800,
        Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
}
