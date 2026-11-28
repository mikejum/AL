using System.Data;
using AL.Data;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class ShortObjectMenuValidationTests
{
    [Theory]
    [InlineData(ObjectMenuKind.Join, true, true, "отрицательного")]
    [InlineData(ObjectMenuKind.Join, false, true, "не может участвовать")]
    [InlineData(ObjectMenuKind.Divide, false, false, "не может участвовать")]
    public void Запрещённый_выбор_объясняется_сообщением(ObjectMenuKind kind, bool negative, bool pair, string reason)
    {
        using var db = new TestBase();
        MainHost.SeedObject(db);
        using var host = new MainHost(db);
        UiThread.Run(() =>
        {
            var chooser = (ObjectChooserViewModel)((OperationsViewModel)host.Main.Nodes[0]).Objects;
            var menu = chooser.ObjectMenu!;
            var table = new DataTable();
            table.Columns.Add("ID", typeof(int));
            table.Columns.Add("Название", typeof(string));
            table.Columns.Add("ТипОбъекта", typeof(int));
            table.Columns.Add("Количество", typeof(double));
            table.Columns.Add("Плановый", typeof(bool));
            table.Rows.Add(1, "Субъект", Measures.SubjectCode, 1d, false);
            if (pair)
                table.Rows.Add(2, "Объект", Measures.Mass.Code, negative ? -1d : 1d, negative);
            var rows = table.DefaultView.Cast<DataRowView>().ToList();
            host.Dialog.Messages.Clear();
            var entry = menu.Entries.Single(e => e.Kind == kind);
            Assert.False(menu.Run(null, rows, blank: false, entry: entry));
            Assert.Contains(host.Dialog.Messages, m => m.Contains(reason));
        });
    }


    [Fact]
    public void Плановый_меняет_момент_и_подсветку_а_прочие_значения_сохраняют_его()
    {
        using var db = new TestBase();
        using var host = new MainHost(db);
        UiThread.Run(() =>
        {
            var vm = ((OperationsViewModel)host.Main.Nodes[0]).Add;
            vm.Activate();
            vm.FilterPlanned = CurrentObjectsViewModel.PlannedAny;
            Assert.Equal(AL.Services.AppClock.FarFuture.Date, vm.FilterDate?.Date);
            Assert.Equal("00:00", vm.FilterTime);
            Assert.True(vm.DateFilterChanged);
            vm.Activate(); // Повторная активация после возврата в «Объекты».
            Assert.Equal(CurrentObjectsViewModel.PlannedAny, vm.FilterPlanned);
            Assert.Equal(AL.Services.AppClock.FarFuture.Date, vm.FilterDate?.Date);
            Assert.Equal("00:00", vm.FilterTime);
            Assert.True(vm.DateFilterChanged);
            for (var value = 2; value <= 7; value++)
            {
                vm.FilterPlanned = value;
                Assert.Equal(AL.Services.AppClock.FarFuture.Date, vm.FilterDate?.Date);
                Assert.Equal("00:00", vm.FilterTime);
            }
            vm.FilterPlanned = CurrentObjectsViewModel.PlannedActual;
            Assert.Equal(AL.Services.AppClock.Now.Date, vm.FilterDate?.Date);
            Assert.False(vm.DateFilterChanged);
            vm.FilterPlanned = CurrentObjectsViewModel.PlannedAny;
            vm.FilterPlanned = null;
            Assert.Equal(AL.Services.AppClock.Now.Date, vm.FilterDate?.Date);
            Assert.False(vm.DateFilterChanged);
            vm.FilterPlanned = CurrentObjectsViewModel.PlannedAny;
            vm.ResetDateToDefaultCommand.Execute(null);
            Assert.False(vm.DateFilterChanged);
            vm.Activate();
            Assert.Equal(AL.Services.AppClock.Now.Date, vm.FilterDate?.Date);

            vm.FilterPlanned = null;
            vm.FilterPlanned = CurrentObjectsViewModel.PlannedAny;
            vm.FilterTime = "01:23";
            vm.Activate();
            Assert.Equal(CurrentObjectsViewModel.PlannedAny, vm.FilterPlanned);
            Assert.Equal(AL.Services.AppClock.Now.Date, vm.FilterDate?.Date);
            Assert.False(vm.DateFilterChanged);
        });
    }
    [Fact]
    public void Повторные_круги_по_меню_не_навязывают_формат_окну_добавления()
    {
        using var db = new TestBase();
        MainHost.SeedObject(db);
        using var host = new MainHost(db);
        UiThread.Run(() =>
        {
            var chooser = (ObjectChooserViewModel)((OperationsViewModel)host.Main.Nodes[0]).Objects;
            var menu = chooser.ObjectMenu!;
            Assert.True(menu.Select(menu.EntryFor(ObjectMenuKind.Add)));
            var add = chooser.ExecutionActions.OfType<AddObjectsViewModel>().Single();
            for (var i = 0; i < menu.Entries.Count * 3; i++)
            {
                Assert.True(menu.SelectStep(1));
                Assert.True(add.ObjectTypeFilterEnabled);
                Assert.Null(add.FilterObjectType);
            }
        });
    }


    [Fact]
    public void Сокращение_меню_не_удаляет_исполнителей()
    {
        using var db = new TestBase();
        using var host = new MainHost(db);
        UiThread.Run(() =>
        {
            var chooser = (ObjectChooserViewModel)((OperationsViewModel)host.Main.Nodes[0]).Objects;
            Assert.Single(chooser.ExecutionActions.OfType<MixObjectsViewModel>());
            Assert.Single(chooser.ExecutionActions.OfType<DivideObjectsViewModel>());
            Assert.Single(chooser.ExecutionActions.OfType<DisassembleObjectsViewModel>());
            Assert.Single(chooser.ExecutionActions.OfType<DecomposeObjectsViewModel>());
            Assert.Single(chooser.ExecutionActions.OfType<DeleteObjectsViewModel>());
            Assert.Single(chooser.ExecutionActions.OfType<SalaryObjectsViewModel>());
            Assert.Single(chooser.ExecutionActions.OfType<ConsumeObjectsViewModel>());
        });
    }
}
