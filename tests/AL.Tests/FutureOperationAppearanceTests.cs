using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class FutureOperationAppearanceTests
{
    [Fact]
    public void Детализация_подсвечивает_будущий_момент_и_обновляется_при_листании()
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            var registration = new DateTime(2026, 1, 1, 10, 0, 0);
            var ids = new List<int>();
            foreach (var planned in new[] { false, true })
            {
                var reference = db.Repo.InsertReturningId("Справочник объектов",
                    new Dictionary<string, object?> { ["Название"] = planned ? "Плановый" : "Текущий" });
                db.Repo.AddObjectsWithMerge(db.Me, null, registration,
                    new[] { new AL.Data.ObjectAddData(reference, planned ? registration.AddDays(1) : registration, 1, null, null) },
                    Array.Empty<AL.Data.PhaseValueData>(), Array.Empty<AL.Data.PhaseValueData>());
                var objectId = db.Repo.GetObjectsInfo(db.LiveObjectIds()).Single(o => o.Name == (planned ? "Плановый" : "Текущий")).Id;
                ids.Add(db.Repo.FindCreatingOperationOf(objectId)!.Value);
            }
            var vm = new OperationBreakdownViewModel(db.Repo, new MainHost.StateStub { CurrentSubjectId = db.Me },
                new MainHost.DialogStub(), new MainHost.ShellStub(), ids[0], siblings: ids) { ShowOperationLevel = true };
            vm.Load();
            var view = new OperationBreakdownView { DataContext = vm };
            var window = new Window { Content = view, Width = 1100, Height = 800,
                ShowActivated = false, ShowInTaskbar = false, Left = -10000 };
            window.Show();
            try
            {
                Check(false);
                vm.NextOperationCommand.Execute(null);
                Check(true);
                vm.PrevOperationCommand.Execute(null);
                Check(false);
            }
            finally { window.Close(); }

            void Check(bool future)
            {
                UiThread.DoEvents();
                var grid = (DataGrid)view.FindName("OperationGrid");
                var item = vm.OperationView!.Cast<System.Data.DataRowView>().Single(r => (string)r["Поле"] == "Момент операции");
                grid.SelectedItem = item;
                grid.ScrollIntoView(item);
                UiThread.DoEvents();
                var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(item);
                var yellow = Color.FromRgb(255, 248, 214);
                Assert.Equal(future, (row.Background as SolidColorBrush)?.Color == yellow);
                if (future)
                    Assert.All(UiThread.Find<DataGridCell>(row), cell =>
                        Assert.Equal(yellow, Assert.IsType<SolidColorBrush>(cell.Background).Color));
            }
        });

    [Theory]
    [InlineData("delete")]
    [InlineData("consume")]
    [InlineData("manual")]
    [InlineData("modify")]
    [InlineData("add")]
    [InlineData("forbidden")]
    public void Будущая_дата_сохраняет_подписи_и_подсвечивает_строку_при_открытии(string kind)
        => UiThread.Run(() =>
        {
            using var db = new TestBase();
            MainHost.SeedObject(db);
            if (kind == "forbidden")
            {
                var reference = db.Repo.InsertReturningId("Справочник объектов",
                    new Dictionary<string, object?> { ["Название"] = "Второй образец" });
                var now = DateTime.Now.AddMinutes(-5);
                var moment = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0);
                db.Repo.AddObjectsWithMerge(db.Me, null, moment,
                    new[] { new AL.Data.ObjectAddData(reference, moment, 1, null, null) },
                    Array.Empty<AL.Data.PhaseValueData>(), Array.Empty<AL.Data.PhaseValueData>());
            }
            var state = new MainHost.StateStub { CurrentSubjectId = db.Me };
            var dialog = new MainHost.DialogStub();
            var shell = new MainHost.ShellStub();
            var ids = db.LiveObjectIds();
            var delete = kind is "delete" or "consume" ? kind == "consume"
                ? new ConsumeOperationViewModel(db.Repo, state, dialog, shell, ids, db.Me, "Я сам")
                : new DeleteOperationViewModel(db.Repo, state, dialog, shell, ids) : null;
            var manual = kind == "manual" ? new ManualDepartureViewModel(db.Repo, state, dialog, shell) : null;
            var modify = kind == "modify" ? new ModifyOperationViewModel(db.Repo, state, dialog, shell, ids) : null;
            if (delete is not null) Assert.True(delete.Load());
            if (modify is not null) Assert.True(modify.Load());
            var merge = kind == "forbidden" ? new MergeOperationViewModel(db.Repo, state, dialog, shell, ids, mix: false) : null;
            if (merge is not null) Assert.True(merge.Load());
            var add = kind == "add" ? new AddOperationViewModel(
                new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(db.DbOptions), db.Repo, dialog, shell),
                db.Repo, state, dialog, shell) : null;
            IEnumerable<FieldEntry> fieldSource = delete is not null ? delete.Fields
                : modify is not null ? modify.Fields : manual is not null ? manual.Fields
                : merge is not null ? merge.OperationFields : add!.BuildOperationLevelFields();
            var fields = fieldSource.ToList();
            var addFields = new List<FieldEntry> { new() { Name = "Название", Value = "Новый объект" } };
            var panel = add is null ? null : new TabbedAddPanel(shell, dialog, "2. Добавить объекты",
                new List<ObjectTab> { new(addFields, null, "Запись № 1") }, () => addFields, "Название",
                fields, (_, _) => true);
            string Header() => delete?.ShownHeaderText ?? modify?.HeaderText ?? manual?.HeaderText
                ?? merge?.HeaderText ?? ((TextBlock)panel!.FindName("HeaderText")).Text;
            string Button() => delete?.ShownOkText ?? modify?.CommitText ?? manual?.CommitText
                ?? merge?.CommitText ?? ((Button)panel!.FindName("OkButton")).Content.ToString()!;
            var header = Header();
            var button = Button();
            var registration = fields.Single(f => f.Name == "Момент регистрации");
            var operation = fields.Single(f => f.Name == "Момент операции");
            var present = registration.DateValue!.Value;
            operation.Value = present.AddDays(1).ToString(DeleteOperationViewModel.DateFormat);
            Assert.Equal(header, Header());
            Assert.Equal(button, Button());

            // Открываем окно с уже установленной датой, затем возвращаемся в текущее время.
            var grid = new DataGrid { ItemsSource = fields, AutoGenerateColumns = false };
            grid.Columns.Add(new DataGridTextColumn { Binding = new System.Windows.Data.Binding("Name") });
            EditFlow.SetAutoFocus(grid, false);
            EditFlow.SetEnabled(grid, true);
            var window = new Window { Content = (object?)panel ?? grid, Width = 650, Height = 700,
                ShowActivated = false, ShowInTaskbar = false, Left = -10000 };
            window.Show();
            try
            {
                UiThread.DoEvents();
                if (panel is not null)
                    grid = UiThread.Find<DataGrid>(panel).Single(g => g.Items.Contains(operation));
                var row = Assert.IsType<DataGridRow>(grid.ItemContainerGenerator.ContainerFromItem(operation));
                if (merge is null)
                    Assert.Equal(Color.FromRgb(255, 248, 214), Assert.IsType<SolidColorBrush>(row.Background).Color);
                else
                {
                    Assert.NotEqual(Color.FromRgb(255, 248, 214), (row.Background as SolidColorBrush)?.Color);
                    Assert.True(operation.Invalid); // Запрещённая дата идёт по прежнему пути красного мигания.
                }
                operation.Value = present.ToString(DeleteOperationViewModel.DateFormat);
                UiThread.DoEvents();
                Assert.NotEqual(Color.FromRgb(255, 248, 214), (row.Background as SolidColorBrush)?.Color);
                operation.Value = present.AddDays(1).ToString(DeleteOperationViewModel.DateFormat);
                registration.Value = operation.Value;
                UiThread.DoEvents();
                Assert.NotEqual(Color.FromRgb(255, 248, 214), (row.Background as SolidColorBrush)?.Color);
                Assert.Equal(header, Header());
                Assert.Equal(button, Button());
            }
            finally { window.Close(); }
        });
}
