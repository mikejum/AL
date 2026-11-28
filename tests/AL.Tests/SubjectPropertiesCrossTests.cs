using System.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 197 (в ветке – 192; решение пользователя, 09.10.2026): у объекта-субъекта пользовательских свойств объекта нет – на их месте крестик
/// «×», как невозможные значения в отчётах: в «Свойствах объектов» (форма и окно записи – заперто, запись крестика не пишет),
/// в списках объектов и в строках свойств окон действий. У прочих объектов – их значения.
/// </summary>
[Collection("Настройки программы")]
public sealed class SubjectPropertiesCrossTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    private sealed class Dialog : IDialogService
    {
        public void ShowMessage(string message, string title = "AL") { }
        public void ShowError(string message, string title = "Ошибка") { }
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private void Seed()
    {
        _db.Repo.AddTextColumn(new ReferenceTableOptions { TableName = "Справочник объектов", IdColumn = "ID", UniqueColumn = "Название" }, "Сорт");
        _db.Repo.EnsureSelfSubjectObject();
        var n = DateTime.Now.AddMinutes(-5);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, n.Second);
        var reference = _db.Repo.InsertReturningId("Справочник объектов",
            new Dictionary<string, object?> { ["Название"] = "Яблоко", ["Сорт"] = "Антоновка" });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(reference, m, 3, null, null) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
        AbstractNames.Init(_db.Repo);
    }

    private static DataRowView Row(System.Collections.IEnumerable view, string name)
        => view.Cast<DataRowView>().Single(r => r["Название"]?.ToString()?.Trim() == name);

    [Fact]
    public void а_Свойства_объектов()
    {
        Seed();
        UiThread.Run(() =>
        {
            var vm = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, new Dialog(), shell: null!);
            vm.Load();
            var self = Row(vm.View!, "Я сам");
            var apple = Row(vm.View!, "Яблоко");

            Assert.True(ObjectsRefViewModel.UserPropertyImpossible(self.Row, "Сорт"));
            Assert.False(ObjectsRefViewModel.UserPropertyImpossible(apple.Row, "Сорт"));
            Assert.False(ObjectsRefViewModel.UserPropertyImpossible(self.Row, "Название"));

            // Окно записи: крестик, заперто; у яблока – значение.
            var selfField = vm.BuildFields(self).Single(f => f.Name == "Сорт");
            Assert.Equal(FactorRule.Cross, selfField.Value);
            Assert.True(selfField.IsReadOnly);
            Assert.Equal("Антоновка", vm.BuildFields(apple).Single(f => f.Name == "Сорт").Value);

            // Форма: то же.
            vm.SelectedRow = self;
            Assert.Equal(FactorRule.Cross, vm.CurrentFields.Single(f => f.Name == "Сорт").Value);

            // Ячейка таблицы.
            var converter = new AL.Views.SubjectPropertyCellConverter();
            Assert.Equal(FactorRule.Cross, converter.Convert(new object[] { DBNull.Value, Measures.SubjectCode }, typeof(string), null, null!));
            Assert.Equal("Антоновка", converter.Convert(new object[] { "Антоновка", Measures.Qty.Code }, typeof(string), null, null!));
        });
    }

    [Fact]
    public void б_Списки_объектов_и_окна_действий()
    {
        Seed();
        var vm = new CurrentObjectsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, new Dialog(), new MainHost.ShellStub());
        vm.Activate();
        Assert.Equal(FactorRule.Cross, Row(vm.View!, "Я сам")["Сорт"]);
        Assert.Equal("Антоновка", Row(vm.View!, "Яблоко")["Сорт"]);

        // Строки свойств окон действий («Было/Станет»).
        var catalog = new ObjectCatalogFields(_db.Repo, new Dialog());
        Assert.Equal(FactorRule.Cross, catalog.BuildReadOnlyFields("Я сам").Single(f => f.Name == "Сорт").Value);
        Assert.Equal("Антоновка", catalog.BuildReadOnlyFields("Яблоко").Single(f => f.Name == "Сорт").Value);
        Assert.Null(catalog.CollectValues(catalog.BuildReadOnlyFields("Я сам"))["Сорт"]);   // крестик – не значение
    }
}
