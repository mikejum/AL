using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class PropertyExecutionRulesTests
{
    private static IEnumerable<ObjectHistoryNode> Flatten(ObjectHistoryNode n)
        => new[] { n }.Concat(n.Children.SelectMany(Flatten));

    [Fact]
    public void Создание_ссылок_субъектов_недоступно_но_механизм_сохранён()
        => UiThread.Run(() =>
        {
            using var db = new TestBase(); using var host = new MainHost(db);
            var nav = new ReferenceNavViewModel(db.Repo, host.Dialog, host.Shell, "Субъекты", SubjectSide.Table, () => null!);
            nav.Load();
            var view = new ReferenceNavView { DataContext = nav };
            var window = new Window { Content = view, Width = 1000, Height = 700, Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
            ContextMenu? menu = null;
            try
            {
                window.Show(); UiThread.DoEvents();
                ((Button)view.FindName("AddHereButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                UiThread.DoEvents();
                menu = PresentationSource.CurrentSources.OfType<PresentationSource>()
                    .Where(s => s.RootVisual is not null).SelectMany(s => UiThread.Find<ContextMenu>(s.RootVisual))
                    .Single(m => m.IsOpen && m.Items.OfType<MenuItem>().Any(i => Equals(i.Header, Lang.T(ReferenceNavView.LinkFieldItem))));
                var linkItem = menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, Lang.T(ReferenceNavView.LinkFieldItem)));
                Assert.True(linkItem.IsVisible); Assert.False(linkItem.IsEnabled);
            }
            finally { if (menu is not null) menu.IsOpen = false; window.Close(); }
            foreach (var node in nav.Roots.SelectMany(Flatten).ToArray())
            {
                nav.Selected = node;
                Assert.False(nav.CanAddLinkBranch);
                nav.AddLinkBranchCommand.Execute(null);
                Assert.False(nav.HasPendingChanges);
            }
            Assert.True(db.Repo.CanHaveLinkColumn(SubjectSide.Table));
            db.Repo.AddLinkColumn(SubjectSide.Table, "Куратор");
            nav.Load();
            Assert.True(nav.Roots.SelectMany(Flatten).Single(n => n.Name == "Куратор").NavLink);
            foreach (var table in new[] { SubjectLink.ObjectsTable, "Поля фазы", "Поля операции" })
            {
                var other = new ReferenceNavViewModel(db.Repo, host.Dialog, host.Shell, table, table, () => null!);
                other.Load(); other.Selected = other.Roots[0];
                Assert.True(other.CanAddLinkBranch);
            }
        });

    [Theory]
    [InlineData("command")]
    [InlineData("enter")]
    [InlineData("doubleClick")]
    public void Цена_под_названием_заперта_переходит_к_коэффициентам_и_помнит_видимость(string gesture)
        => UiThread.Run(() =>
        {
            using var db = new TestBase(); using var host = new MainHost(db);
            var force = UserSettings.Current.ForceCostCalculation;
            UserSettings.Current.ForceCostCalculation = false;
            try
            {
                var settings = (SettingsViewModel)host.Main.Nodes[2];
                var nav = settings.ObjectsNav;
                nav.Load();
                var name = nav.Roots.SelectMany(Flatten).Single(n => n.Name == "Название");
                var price = Assert.Single(name.Children, n => n.Name == PriceCatalog.Price);
                Assert.Equal("Цены и коэффициенты", price.NavCaption);
                nav.Selected = price;
                Assert.True(nav.CanNavigateSelected); Assert.True(nav.CanHideSelectedField);
                Assert.False(nav.CanRenameSelectedField); Assert.False(nav.CanDeleteSelectedField);
                Assert.False(nav.CanAddBranch); Assert.False(nav.CanMoveUp); Assert.False(nav.CanMoveDown);
                Assert.Empty(nav.NodeValues);
                nav.HideFieldCommand.Execute(null);
                nav.Load();
                Assert.True(nav.Roots.SelectMany(Flatten).Single(n => n.Name == PriceCatalog.Price).NavHidden);
                Assert.True(db.Repo.IsFieldHidden(PriceCatalog.OwnerTable, PriceCatalog.Price));
                nav.Selected = nav.Roots.SelectMany(Flatten).Single(n => n.Name == PriceCatalog.Price);
                if (gesture == "command") nav.OpenCommand.Execute(null);
                else
                {
                    var view = new ReferenceNavView { DataContext = nav };
                    var window = new Window { Content = view, Width = 1000, Height = 700, Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
                    try
                    {
                        window.Show(); UiThread.DoEvents();
                        nav.Selected = nav.Roots.SelectMany(Flatten).Single(n => n.Name == PriceCatalog.Price);
                        if (gesture == "enter")
                            view.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(view)!, 0, Key.Enter)
                                { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                        else
                            typeof(ReferenceNavView).GetMethod("OnNodeDoubleClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                                .Invoke(view, new object[] { view, new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) });
                    }
                    finally { window.Close(); }
                }
                Assert.Same(settings.PriceObjects, host.Main.SelectedContent);
                nav.HideFieldCommand.Execute(null);
                Assert.False(db.Repo.IsFieldHidden(PriceCatalog.OwnerTable, PriceCatalog.Price));

                // В отчётах цена остаётся на прежнем уровне; под названием её не добавляем.
                var report = new ReferenceNavViewModel(db.Repo, host.Dialog, host.Shell, "Объекты", PriceCatalog.OwnerTable, () => null!) { ForReport = true };
                report.Load();
                Assert.Contains(report.Roots[0].Children, n => n.Name == PriceCatalog.Price);
                Assert.DoesNotContain(report.Roots.SelectMany(Flatten).Single(n => n.Name == "Название").Children, n => n.Name == PriceCatalog.Price);
                Assert.Empty(host.Dialog.Messages);
            }
            finally { UserSettings.Current.ForceCostCalculation = force; }
        });

    [Fact]
    public void Принудительный_расчёт_показывает_цену_и_запрещает_скрывать()
        => UiThread.Run(() =>
        {
            using var db = new TestBase(); using var host = new MainHost(db);
            var force = UserSettings.Current.ForceCostCalculation;
            UserSettings.Current.ForceCostCalculation = false;
            try
            {
                db.Repo.SetFieldHidden(PriceCatalog.OwnerTable, PriceCatalog.Price, true);
                db.Repo.SetFieldHidden("Поля операции", LabourField.FieldName, true);
                var state = new AppState();
                _ = new SystemParametersViewModel(state, db.Repo, host.Dialog);
                state.ForceCostCalculation = true;
                Assert.False(db.Repo.IsFieldHidden(PriceCatalog.OwnerTable, PriceCatalog.Price));
                Assert.False(db.Repo.IsFieldHidden("Поля операции", LabourField.FieldName));
                var nav = new ReferenceNavViewModel(db.Repo, host.Dialog, host.Shell, "Объекты", PriceCatalog.OwnerTable, () => null!) { ObjectScope = ObjectFieldsScope.Regular };
                nav.Load(); nav.Selected = nav.Roots.SelectMany(Flatten).Single(n => n.Name == PriceCatalog.Price);
                Assert.False(nav.Selected.NavHidden); Assert.False(nav.CanHideSelectedField);
                nav.HideFieldCommand.Execute(null);
                Assert.False(db.Repo.IsFieldHidden(PriceCatalog.OwnerTable, PriceCatalog.Price));
                state.ForceCostCalculation = false;
                nav.Load(); nav.Selected = nav.Roots.SelectMany(Flatten).Single(n => n.Name == PriceCatalog.Price);
                Assert.True(nav.CanHideSelectedField); Assert.False(nav.Selected.NavHidden);
            }
            finally { UserSettings.Current.ForceCostCalculation = force; }
        });

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Видимость_цены_соблюдается_в_обоих_режимах_добавления(bool table, bool force)
        => UiThread.Run(() =>
        {
            using var db = new TestBase(); using var host = new MainHost(db);
            var previous = UserSettings.Current.ForceCostCalculation;
            UserSettings.Current.ForceCostCalculation = false;
            try
            {
                db.Repo.SetFieldHidden(PriceCatalog.OwnerTable, PriceCatalog.Price, true);
                UserSettings.Current.ForceCostCalculation = force;
                var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(db.DbOptions), db.Repo, host.Dialog, host.Shell);
                catalog.Load();
                var vm = new AddOperationViewModel(catalog, db.Repo, new MainHost.StateStub { CurrentSubjectId = db.Me }, host.Dialog, host.Shell) { UnitInput = true };
                var fields = vm.BuildOperationFieldsFor(null);
                var price = fields.Single(f => f.Name == PriceCatalog.Price);
                Assert.Equal(!force, price.IsHidden);
                var panel = new TabbedAddPanel(host.Shell, host.Dialog, "Добавить",
                    new() { new(fields, null, "Объект", isAdd: true) }, () => new(), "Название", null, (_, _) => true, tableView: table);
                var window = new Window { Content = panel, Width = 1400, Height = 900, Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
                try
                {
                    window.Show(); UiThread.DoEvents();
                    var grid = (DataGrid)panel.FindName(table ? "RecordTable" : "RecordGrid");
                    if (table)
                        Assert.Equal(force ? Visibility.Visible : Visibility.Collapsed, grid.Columns[fields.IndexOf(price)].Visibility);
                    else
                    {
                        grid.ScrollIntoView(price); grid.UpdateLayout(); UiThread.DoEvents();
                        Assert.Equal(force ? Visibility.Visible : Visibility.Collapsed,
                            ((DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(price)).Visibility);
                    }
                }
                finally { window.Close(); }
                if (force)
                {
                    db.Repo.SetFieldHidden(PriceCatalog.OwnerTable, PriceCatalog.Price, true);
                    Assert.False(db.Repo.IsFieldHidden(PriceCatalog.OwnerTable, PriceCatalog.Price));
                }
            }
            finally { UserSettings.Current.ForceCostCalculation = previous; }
        });

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Звёздочки_в_форме_и_таблице_не_меняют_имена_полей(bool table, bool force)
        => UiThread.Run(() =>
        {
            var previous = UserSettings.Current.ForceCostCalculation;
            UserSettings.Current.ForceCostCalculation = force;
            var names = new[] { "Название", "Число", "Единица измерения", "Момент операции", "Цена", "Работа выполнена", "Комментарий" };
            var fields = names.Select(n => new FieldEntry { Name = n, Value = "1" }).ToList();
            var view = new TabbedAddPanel(new MainHost.ShellStub(), new MainHost.DialogStub(), "Добавить",
                new() { new(fields, null, "Объект", isAdd: true) }, () => new(), "Название", null, (_, _) => true, tableView: table);
            var window = new Window { Content = view, Width = 1600, Height = 900, Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
            try
            {
                window.Show(); UiThread.DoEvents();
                var grid = (DataGrid)view.FindName(table ? "RecordTable" : "RecordGrid");
                Assert.True(grid.IsVisible);
                foreach (var field in fields)
                {
                    var column = table ? grid.Columns[fields.IndexOf(field)] : grid.Columns[0];
                    grid.ScrollIntoView(table ? grid.Items[0] : field, column);
                    grid.UpdateLayout(); UiThread.DoEvents();
                    var caption = Lang.Field(field.Name == "Единица измерения" ? "Ед. измерения" : field.Name);
                    var expected = caption + (names.Take(force ? 6 : 4).Contains(field.Name) ? " *" : "");
                    var texts = table
                        ? UiThread.Find<DataGridColumnHeader>(grid).Where(h => h.Column == column).SelectMany(h => UiThread.Find<TextBlock>(h))
                        : UiThread.Find<TextBlock>((DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(field));
                    Assert.Contains(expected, texts.Select(t => t.Text));
                    if (table) Assert.Equal(caption, column.Header);
                }
                Assert.Equal(names, fields.Select(f => f.Name));
                Assert.False(ExecutionRequiredFields.GetEnabled(new OperationBreakdownView()));
                Assert.False(ExecutionRequiredFields.GetEnabled(new CurrentObjectsView()));
            }
            finally { window.Close(); UserSettings.Current.ForceCostCalculation = previous; }
        });
}
