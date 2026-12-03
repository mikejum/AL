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
public sealed class PropertyVisibilityAndLinksTests
{
    private static readonly PhaseValueData[] Empty = Array.Empty<PhaseValueData>();
    private static ObjectHistoryNode Find(IEnumerable<ObjectHistoryNode> nodes, string name)
        => nodes.SelectMany(Flatten).First(n => n.Name == name);
    private static IEnumerable<ObjectHistoryNode> Flatten(ObjectHistoryNode n)
        => new[] { n }.Concat(n.Children.SelectMany(Flatten));

    [Theory]
    [InlineData("Поля операции", false)]
    [InlineData("Поля фазы", false)]
    [InlineData("Поля фазы", true)]
    public void Ссылка_создаётся_деревом_и_повторно_читается(string table, bool expense)
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            using var host = new MainHost(db);
            var nav = new ReferenceNavViewModel(db.Repo, host.Dialog, host.Shell, table, table, () => null!)
                { PhaseSide = table == "Поля фазы" ? expense : null };
            nav.Load(); nav.Selected = nav.Roots[0];
            Assert.True(nav.CanAddLinkBranch);
            nav.AddLinkBranchCommand.Execute(null);
            nav.Selected!.EditingName = "Ответственный";
            nav.CommitEditByKeyboard(); nav.SaveCommand.Execute(null); nav.Load();
            Assert.Contains("Ответственный", db.Repo.GetLinkColumnNames(table));
            Assert.True(Find(nav.Roots, "Ответственный").NavLink);
            nav.Selected = Find(nav.Roots, "Ответственный");
            Assert.False(nav.CanAddBranch);
            nav.HideFieldCommand.Execute(null);
            Assert.True(db.Repo.IsFieldHidden(table, "Ответственный"));
            Assert.Empty(host.Dialog.Messages);
        });

    [Fact]
    public void Служебные_ветви_можно_только_скрывать_и_показывать()
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            using var host = new MainHost(db);
            foreach (var table in new[] { SubjectLink.ObjectsTable, "Поля операции" })
            {
                var nav = new ReferenceNavViewModel(db.Repo, host.Dialog, host.Shell, table, table, () => null!);
                nav.Load();
                foreach (var name in table == "Поля операции" ? new[] { "Комментарий" } : new[] { "Ов", "Пв" })
                {
                    nav.Selected = Find(nav.Roots, name);
                    Assert.True(nav.CanHideSelectedField);
                    Assert.False(nav.CanRenameSelectedField);
                    Assert.False(nav.CanDeleteSelectedField);
                    Assert.False(nav.CanAddBranch);
                    Assert.False(nav.CanMoveUp); Assert.False(nav.CanMoveDown);
                    if (name is "Ов" or "Пв") Assert.Empty(nav.NodeValues);
                    nav.HideFieldCommand.Execute(null); nav.Load();
                    nav.Selected = Find(nav.Roots, name);
                    Assert.True(nav.Selected.NavHidden);
                    nav.HideFieldCommand.Execute(null); nav.Load();
                    Assert.False(Find(nav.Roots, name).NavHidden);
                }
            }
            var report = new ReferenceNavViewModel(db.Repo, host.Dialog, host.Shell, SubjectLink.ObjectsTable, "Объекты", () => null!) { ForReport = true };
            report.Load();
            Assert.DoesNotContain(report.Roots.SelectMany(Flatten), n => n.Name is "Ов" or "Пв");
        });

    [Fact]
    public void Скрытие_не_теряет_комментарий_и_труд_при_записи()
        => UiThread.Run(() =>
        {
            using var db = new TestBase(); using var host = new MainHost(db);
            var wasShowWork = UserSettings.Current.ShowWorkTime;
            UserSettings.Current.ShowWorkTime = true;
            try
            {
                MainHost.SeedObject(db);
                db.Repo.UpdateRow("Объекты", db.LiveObjectIds().Single(), new Dictionary<string, object?>
                    { [Labor.ConsumedColumn] = 7d, [Labor.SpentColumn] = 2d, [WorkTimeRule.Column] = 5d });
                db.Repo.SetFieldHidden("Поля операции", "Комментарий", true);
                db.Repo.SetFieldHidden(SubjectLink.ObjectsTable, "Ов", true);
                db.Repo.SetFieldHidden(SubjectLink.ObjectsTable, "Пв", true);
                var state = new MainHost.StateStub { CurrentSubjectId = db.Me, ShowWorkTime = true };
                var vm = new ModifyOperationViewModel(db.Repo, state, host.Dialog, host.Shell, db.LiveObjectIds());
                Assert.True(vm.Load());
                var comment = vm.Fields.Single(f => f.Name == "Комментарий");
                Assert.True(comment.IsHidden);
                Assert.Equal(OperationDefaults.For(9, "Комментарий"), comment.Value);
                var sampleId = Convert.ToInt32(db.Repo.Query("SELECT TOP 1 [ID] FROM [Операции] WHERE [Создание]=0 ORDER BY [ID] DESC", Array.Empty<object?>()).Rows[0][0]);
                var sample = db.Repo.GetTemplateSample(sampleId)!;
                TemplateReplay.FillProperties(new[] { comment }, sample, sample.Main, null);
                Assert.Equal(OperationDefaults.For(9, "Комментарий"), comment.Value);
                Assert.True(vm.BeforeRows[0].ConsumedField.IsHidden);
                Assert.True(vm.AfterRows[0].SpentField.IsHidden);
                var view = new ModifyOperationView { DataContext = vm };
                vm.RowsIsFormMode = false; vm.ActiveTab = 1;
                var window = new Window { Content = view, Width = 1200, Height = 800, Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
                try
                {
                    window.Show(); UiThread.DoEvents();
                    var afterGrid = (DataGrid)view.FindName("AfterGrid");
                    foreach (var name in new[] { "Ов", "Пв" })
                        Assert.Equal(Visibility.Collapsed, afterGrid.Columns.Single(c => Equals(c.Header, Lang.T(name))).Visibility);
                    var grid = (DataGrid)view.FindName("FieldsGrid");
                    grid.ScrollIntoView(comment); grid.UpdateLayout(); UiThread.DoEvents();
                    Assert.Equal(Visibility.Collapsed, ((DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(comment)).Visibility);
                }
                finally { window.Close(); }
                vm.AfterRows[0].QtyField.Value = "2";
                Assert.True(vm.TryCommit(), string.Join(" | ", host.Dialog.Messages));
                var result = Assert.Single(db.Repo.GetObjectsInfo(db.LiveObjectIds()));
                Assert.Equal(7d, result.Labor.Consumed); Assert.Equal(2d, result.Labor.Spent);
                Assert.Equal(comment.Value, db.Repo.Query("SELECT TOP 1 [Комментарий] FROM [Операции] WHERE [Создание]=0 ORDER BY [ID] DESC", Array.Empty<object?>()).Rows[0][0]);
                var list = new CurrentObjectsViewModel(db.Repo, state, host.Dialog);
                var operationId = Convert.ToInt32(db.Repo.Query("SELECT TOP 1 [ID] FROM [Операции] WHERE [Создание]=0 ORDER BY [ID] DESC", Array.Empty<object?>()).Rows[0][0]);
                var detail = new BreakdownObjectsViewModel(db.Repo, state, host.Dialog, operationId, false);
                Assert.True(list.IsLaborFieldHidden(Labor.ConsumedColumn));
                Assert.True(detail.IsLaborFieldHidden(Labor.SpentColumn));
                foreach (var model in new CurrentObjectsViewModel[] { list, detail })
                {
                    using var mode = new TestViewMode(model.SettingsKey, 0);
                    model.ViewModeCode = 0;
                    model.Load();
                    Assert.NotEmpty(model.View!.Cast<DataRowView>());
                    var objectsView = new CurrentObjectsView { DataContext = model };
                    var objectsWindow = new Window { Content = objectsView, Width = 1200, Height = 800,
                        Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
                    try
                    {
                        objectsWindow.Show(); UiThread.DoEvents();
                        var objectsGrid = (DataGrid)objectsView.FindName("Grid");
                        foreach (var name in new[] { "Ов", "Пв" })
                            Assert.DoesNotContain(objectsGrid.Columns, c => Equals(c.Header, Lang.T(name)) && c.Visibility == Visibility.Visible);
                    }
                    finally { objectsWindow.Close(); }
                    model.ViewModeCode = 4;
                    Assert.DoesNotContain(model.IconStatus, item => item.Text is { } text
                        && (text.StartsWith(Lang.T("Ов") + "=") || text.StartsWith(Lang.T("Пв") + "=")));
                }
                db.Repo.SetFieldHidden(SubjectLink.ObjectsTable, "Ов", false);
                db.Repo.SetFieldHidden(SubjectLink.ObjectsTable, "Пв", false);
                list.Load();
                Assert.Contains(list.IconStatus, item => item.Text == Lang.T(Labor.ConsumedShort) + "=7");
                Assert.Contains(list.IconStatus, item => item.Text == Lang.T(Labor.SpentShort) + "=2");
            }
            finally { UserSettings.Current.ShowWorkTime = wasShowWork; }
        });

    [Fact]
    public void Ссылки_операции_и_фазы_записываются_переименовываются_и_работают_в_отчёте()
        => UiThread.Run(() =>
        {
            using var db = new TestBase(); using var host = new MainHost(db);
            var person = db.AddSubject("Петров");
            db.Repo.AddLinkColumn("Поля операции", "Проверил");
            db.Repo.AddLinkColumn("Поля фазы", "Принял", false);
            var op = db.Repo.GetOperationFields().Single(f => f.Name == "Проверил");
            var phase = db.Repo.GetPhaseFields(false).Single(f => f.Name == "Принял");
            var choices = db.Repo.GetFieldSuggestions(op.Name, null);
            var field = new FieldEntry { Value = "[Добавили]", Suggestions = choices };
            Assert.True(field.IsLinkChoice); Assert.Equal("", field.Value); Assert.Contains("Петров", choices);
            var item = db.Repo.InsertReturningId(SubjectLink.ObjectsTable, new Dictionary<string, object?> { ["Название"] = "Товар" });
            var moment = DateTime.Today.AddHours(1);
            db.Repo.AddObjectsWithMerge(db.Me, null, moment, new[] { new ObjectAddData(item, moment, 2, null, null) },
                new[] { new PhaseValueData(phase.Id, "Петров") }, new[] { new PhaseValueData(op.Id, "Петров") });
            db.Repo.UpdateRow(SubjectSide.Table, person, new Dictionary<string, object?> { ["Имя"] = "Иванов" });
            db.AddSubject("Не использован");
            Assert.Equal(new[] { "Иванов" }, db.Repo.GetLinkSubjectNames("Поля операции", op.Name));
            Assert.Equal(new[] { "Иванов" }, db.Repo.GetLinkSubjectNames("Поля фазы", phase.Name, false));
            foreach (var (owner, name) in new[] { ("Поля операции", op.Name), ("Поля фазы", phase.Name) })
            {
                var tree = new ReferenceNavViewModel(db.Repo, host.Dialog, host.Shell, owner, owner, () => null!)
                    { ForReport = true, PhaseSide = owner == "Поля фазы" ? false : null };
                tree.Load(); tree.Selected = Find(tree.Roots, name);
                Assert.Equal(new[] { "Иванов" }, tree.NodeValues);
            }
            foreach (var table in new[] { "Значения фазы", "Значения операции" })
                Assert.Contains(db.Repo.Query($"SELECT [Значение] FROM [{table}]", Array.Empty<object?>()).Rows.Cast<DataRow>(), r => Equals(r[0], "Иванов"));
            Assert.True(db.Repo.CountReferences(new ReferenceTableOptions { TableName = SubjectSide.Table, IdColumn = "ID", UniqueColumn = "Имя", ReferencedByTable = "Объекты", ReferencedByColumn = "Субъект" }, person) > 0);
            var chars = new[] { new CharacteristicKey("Операция", op.Name), new CharacteristicKey(CharacteristicKey.PhaseIncomeCategory, phase.Name) };
            var data = db.Repo.GetBalanceData(new[] { db.Me }, DateTime.Now.AddDays(1), chars, planned: null);
            Assert.NotEmpty(data.Rows.Cast<DataRow>());
            foreach (var c in chars)
                Assert.Contains(data.Rows.Cast<DataRow>(), r => Equals(r[CharacteristicKey.ColumnKey(c.Category, c.Name)], "Иванов"));
            Assert.Throws<InvalidOperationException>(() => db.Repo.AddObjectsWithMerge(db.Me, null, moment.AddMinutes(1), new[] { new ObjectAddData(item, moment, 1, null, null) }, Empty,
                new[] { new PhaseValueData(op.Id, "Несуществующий") }));
        });

    [Fact]
    public void Ссылка_субъекта_показывает_имя_в_справочнике_и_связь_в_отчёте()
        => UiThread.Run(() =>
        {
            using var db = new TestBase(); using var host = new MainHost(db);
            MainHost.SeedObject(db);
            var other = db.AddSubject("Ответственный");
            db.Repo.AddLinkColumn(SubjectSide.Table, "Куратор");
            db.Repo.UpdateRow(SubjectSide.Table, db.Me, new Dictionary<string, object?> { ["Куратор"] = other });
            Assert.Equal(new[] { "Ответственный" }, db.Repo.GetLinkSubjectNames(SubjectSide.Table, "Куратор"));
            var options = new ReferenceTableOptions { TableName = SubjectSide.Table, IdColumn = "ID", UniqueColumn = "Имя" };
            var table = ReferenceTableViewModel.ForExtra("Субъекты", options, db.Repo, host.Dialog, host.Shell, 2);
            table.Load();
            Assert.True(table.IsLinkField("Куратор"));
            Assert.Equal("Ответственный", table.LinkText(other));
            var chars = new[] { new CharacteristicKey("Субъект", "Куратор") };
            var data = db.Repo.GetBalanceData(new[] { db.Me }, DateTime.Now.AddDays(1), chars, planned: null);
            Assert.Contains(data.Rows.Cast<DataRow>(), r => Equals(r[CharacteristicKey.ColumnKey("Субъект", "Куратор")], "Ответственный"));
        });

    [Fact]
    public void Одноимённые_поля_операции_и_фазы_сохраняют_свой_тип()
        => UiThread.Run(() =>
        {
            using var db = new TestBase(); using var host = new MainHost(db);
            db.Repo.AddLinkColumn("Поля фазы", "Ответственный", false);
            db.Repo.InsertReturningId("Поля операции", new Dictionary<string, object?> { ["Название поля"] = "Ответственный", ["Порядок"] = 0 });
            var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(db.DbOptions), db.Repo, host.Dialog, host.Shell);
            var vm = new AddOperationViewModel(catalog, db.Repo, new MainHost.StateStub { CurrentSubjectId = db.Me }, host.Dialog, host.Shell);
            var fields = vm.BuildOperationLevelFields();
            Assert.False(fields.Single(f => f.Name == "Ответственный").IsLinkChoice);
            Assert.True(fields.Single(f => f.Name == PhaseFieldRule.Named("Ответственный", false)).IsLinkChoice);
        });

    [Fact]
    public void Старая_база_получает_признак_типа_при_добавлении_ссылки()
    {
        using var db = new TestBase();
        using (var conn = new System.Data.OleDb.OleDbConnection(db.ConnectionString))
        {
            conn.Open();
            using var cmd = new System.Data.OleDb.OleDbCommand("ALTER TABLE [Поля операции] DROP COLUMN [Ссылка на субъекта]", conn);
            cmd.ExecuteNonQuery();
            Assert.Empty(DatabaseSchema.Missing(conn));
        }
        using var repo = new AccessReferenceRepository(Microsoft.Extensions.Options.Options.Create(db.DbOptions));
        repo.AddLinkColumn("Поля операции", "Контролёр");
        Assert.Contains("Контролёр", repo.GetLinkColumnNames("Поля операции"));
        Assert.Contains(repo.GetOperationFields(), f => f.Name == "Контролёр");
    }
}
