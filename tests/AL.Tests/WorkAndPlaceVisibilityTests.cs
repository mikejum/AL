using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using System.Data;
using System.Windows;
using System.Windows.Controls;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class WorkAndPlaceVisibilityTests
{
    private static IEnumerable<ObjectHistoryNode> Flatten(ObjectHistoryNode n)
        => new[] { n }.Concat(n.Children.SelectMany(Flatten));

    [Fact]
    public void Работа_под_комментарием_и_место_скрываются_без_изменения_отчётов()
        => UiThread.Run(() =>
        {
            using var db = new TestBase(); using var host = new MainHost(db);
            var force = UserSettings.Current.ForceCostCalculation;
            UserSettings.Current.ForceCostCalculation = false;
            try
            {
                foreach (var table in new[] { "Поля операции", SubjectLink.ObjectsTable })
                {
                    var nav = new ReferenceNavViewModel(db.Repo, host.Dialog, host.Shell, table, table, () => null!);
                    nav.Load();
                    var name = table == "Поля операции" ? LabourField.FieldName : db.Repo.StorageColumn;
                    nav.Selected = nav.Roots.SelectMany(Flatten).Single(n => n.Name == name);
                    Assert.True(nav.CanHideSelectedField);
                    if (table == "Поля операции")
                    {
                        var nodes = nav.Roots[0].Children.ToList();
                        Assert.Equal("Комментарий", nodes[nodes.IndexOf(nav.Selected) - 1].Name);
                        Assert.False(nav.CanRenameSelectedField); Assert.False(nav.CanDeleteSelectedField);
                        Assert.False(nav.CanAddBranch); Assert.False(nav.CanMoveUp); Assert.False(nav.CanMoveDown);
                        Assert.Empty(nav.NodeValues);
                    }
                    nav.HideFieldCommand.Execute(null);
                    Assert.True(db.Repo.IsFieldHidden(table == "Поля операции" ? table : ObjectStorage.Table, name));
                    nav.Load(); nav.Selected = nav.Roots.SelectMany(Flatten).Single(n => n.Name == name);
                    Assert.True(nav.Selected.NavHidden);
                    var report = new ReferenceNavViewModel(db.Repo, host.Dialog, host.Shell, table, table, () => null!) { ForReport = true };
                    report.Load();
                    if (table == "Поля операции") Assert.DoesNotContain(report.Roots.SelectMany(Flatten), n => n.Name == name);
                    else Assert.False(report.Roots.SelectMany(Flatten).Single(n => n.Name == name).NavHidden);
                    nav.HideFieldCommand.Execute(null);
                    Assert.False(db.Repo.IsFieldHidden(table == "Поля операции" ? table : ObjectStorage.Table, name));
                }
            }
            finally { UserSettings.Current.ForceCostCalculation = force; }
        });

    [Fact]
    public void Принудительный_расчёт_включает_и_запирает_видимость_работы()
        => UiThread.Run(() =>
        {
            using var db = new TestBase(); using var host = new MainHost(db);
            var force = UserSettings.Current.ForceCostCalculation;
            UserSettings.Current.ForceCostCalculation = false;
            try
            {
                db.Repo.SetFieldHidden("Поля операции", LabourField.FieldName, true);
                var state = new AppState();
                _ = new SystemParametersViewModel(state, db.Repo, host.Dialog);
                state.ForceCostCalculation = true;
                Assert.False(db.Repo.IsFieldHidden("Поля операции", LabourField.FieldName));
                var nav = new ReferenceNavViewModel(db.Repo, host.Dialog, host.Shell, "Операции", "Поля операции", () => null!);
                nav.Load(); nav.Selected = nav.Roots.SelectMany(Flatten).Single(n => n.Name == LabourField.FieldName);
                Assert.False(nav.CanHideSelectedField);
                nav.HideFieldCommand.Execute(null);
                Assert.False(db.Repo.IsFieldHidden("Поля операции", LabourField.FieldName));
                state.ForceCostCalculation = false;
                nav.Load(); nav.Selected = nav.Roots.SelectMany(Flatten).Single(n => n.Name == LabourField.FieldName);
                Assert.True(nav.CanHideSelectedField);
                Assert.False(nav.Selected.NavHidden);
            }
            finally { UserSettings.Current.ForceCostCalculation = force; }
        });

    [Fact]
    public void Скрытые_работа_и_место_записывают_умолчания()
        => UiThread.Run(() =>
        {
            using var db = new TestBase(); using var host = new MainHost(db);
            var settings = UserSettings.Current;
            var force = settings.ForceCostCalculation;
            var defaults = new Dictionary<string, string>(settings.OperationDefaults);
            settings.ForceCostCalculation = false;
            try
            {
                MainHost.SeedObject(db);
                var id = db.LiveObjectIds().Single();
                db.Repo.UpdateRow(ObjectStorage.Table, id, new Dictionary<string, object?> { [db.Repo.StorageColumn] = "Склад" });
                db.Repo.SetFieldHidden("Поля операции", LabourField.FieldName, true);
                db.Repo.SetFieldHidden(ObjectStorage.Table, db.Repo.StorageColumn, true);
                UserSettings.SetDefault(OperationDefaults.LabourKey(9), "2");
                var vm = new ModifyOperationViewModel(db.Repo, new MainHost.StateStub { CurrentSubjectId = db.Me }, host.Dialog, host.Shell, new[] { id });
                Assert.True(vm.Load());
                Assert.True(vm.Labour.Field.IsHidden);
                Assert.Equal(2d, vm.Labour.Current);
                var place = vm.AfterRows[0].CatalogProps.Single(f => f.Name == db.Repo.StorageColumn);
                Assert.True(place.IsHidden); Assert.Equal("Склад", place.Value);
                vm.RowsIsFormMode = false; vm.ActiveTab = 1;
                var view = new ModifyOperationView { DataContext = vm };
                var window = new Window { Content = view, Width = 1200, Height = 800,
                    Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
                try
                {
                    window.Show(); UiThread.DoEvents();
                    var grid = (DataGrid)view.FindName("AfterGrid");
                    Assert.Equal(Visibility.Collapsed, grid.Columns.Single(c => Equals(c.Header, Lang.T("Место"))).Visibility);
                    var form = new DataGrid { ItemsSource = new[] { place, vm.Labour.Field }, AutoGenerateColumns = false };
                    window.Content = form; UiThread.DoEvents();
                    foreach (var field in new[] { place, vm.Labour.Field })
                        Assert.Equal(Visibility.Collapsed, ((DataGridRow)form.ItemContainerGenerator.ContainerFromItem(field)).Visibility);
                }
                finally { window.Close(); }
                TemplateReplay.SetHours(vm.Labour.Field, 99d);
                Assert.Equal(2d, vm.Labour.Current);
                vm.AfterRows[0].QtyField.Value = "2";
                Assert.True(vm.TryCommit(), string.Join(" | ", host.Dialog.Messages));
                var resultId = db.LiveObjectIds().Single();
                Assert.Equal("Склад", db.Repo.GetObjectPlaces(new[] { resultId })[resultId]);
                Assert.Equal(2d, db.Repo.GetLabors(new[] { resultId })[resultId].Consumed);
                var key = new CharacteristicKey("Объект", db.Repo.StorageColumn);
                var report = db.Repo.GetBalanceData(new[] { db.Me }, DateTime.Now.AddDays(1), new[] { key }, planned: null);
                Assert.Contains(report.Rows.Cast<DataRow>(), r => Equals(r[CharacteristicKey.ColumnKey(key.Category, key.Name)], "Склад"));
            }
            finally { settings.ForceCostCalculation = force; settings.OperationDefaults = defaults; }
        });
}
