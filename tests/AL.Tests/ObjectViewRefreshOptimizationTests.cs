using System.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class ObjectViewRefreshOptimizationTests
{
    [Fact]
    public void Смена_действия_без_изменения_фильтров_не_читает_список()
    {
        using var db = new TestBase();
        using var services = new MainHost(db);
        UiThread.Run(() =>
        {
            var state = (IAppState)services.Services.GetService(typeof(IAppState))!;
            var vm = new Probe(db.Repo, state, services.Dialog, services.Shell);
            var host = new ObjectChooserViewModel(new[] { new ActionEntry(1, "Принять", vm) });
            host.Configure(db.Repo, state, services.Dialog, services.Shell);
            vm.Seed();
            for (var pass = 0; pass < 3; pass++)
                foreach (var entry in host.ObjectMenu!.Entries)
                    Assert.True(host.ObjectMenu.Select(entry));
            Assert.Equal(0, vm.Reads);
            Assert.Equal(2, vm.View!.Count);
        });
    }

    [Fact]
    public void Скрытая_форма_не_обновляется_а_иконки_и_показ_формы_получают_свежие_значения()
    {
        using var db = new TestBase();
        using var services = new MainHost(db);
        UiThread.Run(() =>
        {
            var state = (IAppState)services.Services.GetService(typeof(IAppState))!;
            var vm = new Probe(db.Repo, state, services.Dialog, services.Shell);
            vm.ViewModeCode = 0;
            vm.Seed();
            var fields = vm.CurrentFields; // привязка скрытой формы уже существует
            var builds = vm.FieldsBuilt;
            var changes = 0;
            fields.CollectionChanged += (_, _) => changes++;
            vm.SelectedRow = vm.View![1];
            Assert.Equal(builds, vm.FieldsBuilt);
            Assert.Equal(0, changes);
            vm.ViewModeCode = 4;
            Assert.True(vm.FieldsBuilt > builds);
            Assert.Equal(0, changes);
            Assert.Contains(vm.IconStatus, item => item.Text?.Contains("Вторая") == true);
            vm.SelectedRow = vm.View[0];
            Assert.Equal(0, changes);
            Assert.Contains(vm.IconStatus, item => item.Text?.Contains("Первая") == true);
            vm.ViewModeCode = 1;
            Assert.Same(fields, vm.CurrentFields);
            Assert.Contains(fields, field => field.Value == "Первая");
            vm.ChangeFirstDescription("Обновлена");
            vm.Load();
            Assert.Contains(vm.CurrentFields, field => field.Value == "Обновлена");
        });
    }

    private sealed class Probe : CurrentObjectsViewModel
    {
        private readonly DataTable _source = new();
        public int Reads { get; private set; }
        public int FieldsBuilt { get; private set; }
        public override string Title => "Проверка обновления объектов";
        public Probe(IReferenceRepository repo, IAppState state, IDialogService dialog, IShellHost shell)
            : base(repo, state, dialog, shell) { }
        public void Seed()
        {
            _source.Columns.Add("ID", typeof(int));
            _source.Columns.Add("Название", typeof(string));
            _source.Columns.Add("Описание", typeof(string));
            _source.Rows.Add(1, "Объект А", "Первая");
            _source.Rows.Add(2, "Объект Б", "Вторая");
            Data = _source.Copy();
            View = Data.DefaultView;
            SelectedRow = View[0];
        }
        public void ChangeFirstDescription(string value) => _source.Rows[0]["Описание"] = value;
        protected override DataTable? BuildData() { Reads++; return _source.Copy(); }
        protected override void AfterCurrentFieldsBuilt() { FieldsBuilt++; base.AfterCurrentFieldsBuilt(); }
    }
}