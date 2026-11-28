using System.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 201 (ошибка и решения пользователя, 09.10.2026): «Я сам» брался образцом «Взять в долг». Системно:
/// а) в списке каждого действия «2. Выбрать объект» объект-человек и абстрактный видны тогда и только тогда, когда действие их
///    принимает (отбор «Фт» окна выводится из правил действия – <see cref="Measures.ExceptCode"/>);
/// б) образцы второй кнопки («Получить», «Взять в долг») – не люди;
/// в) кнопка окна выбора по выделенному: строки, которых действие не примет, её притушивают.
/// </summary>
[Collection("Настройки программы")]
public sealed class SubjectActionsAvailabilityTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;

    public SubjectActionsAvailabilityTests(ITestOutputHelper output)
    {
        _out = output;
        AppClock.UseSystemTime = true;   // объекты заводятся настоящим «сейчас»; своё время Системы в копии настроек сбило бы отборы
        _db.Repo.EnsureSelfSubjectObject();
        Add("Лицензия", 2, new ObjectTraitValues(ObjectTraits.AbstractFormat, 0, 0));
        Add("Стол", 2, default);
        AbstractNames.Init(_db.Repo);
    }

    public void Dispose() => _db.Dispose();

    private void Add(string name, int qty, ObjectTraitValues traits)
    {
        var n = DateTime.Now.AddMinutes(-5);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, 0);
        var reference = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(reference, m, qty, null, null, Traits: traits) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
    }

    private static List<string> Names(CurrentObjectsViewModel vm)
    {
        vm.Activate();
        return vm.View?.Cast<DataRowView>().Select(r => r["Название"]?.ToString()?.Trim() ?? string.Empty).ToList()
               ?? new List<string>();
    }

    [Fact]
    public void а_Список_действия_показывает_только_то_что_оно_принимает()
    {
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var ops = (OperationsViewModel)host.Main.Nodes[0];
            var actions = ops.Objects.ExecutionActions.Concat(ops.OperationsHost.Actions).OfType<CurrentObjectsViewModel>().ToList();
            var bad = new List<string>();
            foreach (var vm in actions.Where(a => a.GetType() != typeof(CurrentObjectsViewModel)))
            {
                var names = Names(vm);
                foreach (var who in new[] { "Я сам", "Лицензия" })
                {
                    var shown = names.Contains(who);
                    var accepted = vm.AcceptsObjectName(who);
                    _out.WriteLine($"{vm.Title}: «{who}» в списке {shown}, принимается {accepted}");
                    // Принимаемое может не попасть в список по иным отборам (плановые, составные…), непринимаемого быть не должно.
                    if (shown && !accepted)
                    {
                        if (vm.Host is ObjectChooserViewModel)
                        {
                            var row = vm.View!.Cast<DataRowView>().Single(r => r["Название"].ToString()!.Trim() == who);
                            Assert.False(vm.AcceptsButtonRows(new[] { row }, second: false), vm.Title);
                        }
                        else bad.Add($"{vm.Title}: «{who}»");
                    }
                }
            }

            Assert.True(bad.Count == 0, "в списке, но не принимается: " + string.Join("; ", bad));
        });
    }

    [Fact]
    public void б_Образец_второй_кнопки_не_человек()
    {
        using var host = new MainHost(_db);
        var peter = _db.AddSubject("Пётр", SubjectSide.OtherTab);
        UiThread.Run(() =>
        {
            var ops = (OperationsViewModel)host.Main.Nodes[0];
            var actions = ops.Objects.ExecutionActions.Concat(ops.OperationsHost.Actions).OfType<CurrentObjectsViewModel>().ToList();
            var all = actions.First(a => a is ModifyObjectsViewModel);   // «Изменить» принимает людей – образец из его списка
            Names(all);
            var me = all.View!.Cast<DataRowView>().First(r => r["Название"].ToString()!.Trim() == "Я сам");

            foreach (var vm in actions.OfType<ExchangeObjectsViewModel>().Where(v => v is LendObjectsViewModel or TransferObjectsViewModel))
            {
                vm.AdoptSubject(peter, "Пётр");
                host.Dialog.Messages.Clear();
                Assert.False(vm.RunSecondSelectionAction(new[] { me }, blank: false));
                _out.WriteLine(string.Join(" | ", host.Dialog.Messages));
                Assert.Contains(host.Dialog.Messages, m => m.Contains("«Я сам»"));
                Assert.False(vm.AcceptsButtonRows(new[] { me }, second: true));
            }
        });
    }

    [Fact]
    public void в_Кнопка_по_выделенному()
    {
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var ops = (OperationsViewModel)host.Main.Nodes[0];
            var actions = ops.Objects.ExecutionActions.Concat(ops.OperationsHost.Actions).OfType<CurrentObjectsViewModel>().ToList();
            var modify = actions.First(a => a is ModifyObjectsViewModel);
            Names(modify);
            var rows = modify.View!.Cast<DataRowView>().ToList();
            var me = rows.First(r => r["Название"].ToString()!.Trim() == "Я сам");
            var lic = rows.First(r => r["Название"].ToString()!.Trim() == "Лицензия");
            var table = rows.First(r => r["Название"].ToString()!.Trim() == "Стол");

            Assert.True(modify.AcceptsButtonRows(new[] { me }, second: false));          // «Изменить» – и людей
            var merge = actions.First(a => a is MergeObjectsViewModel);
            Assert.False(merge.AcceptsButtonRows(new[] { lic }, second: false));          // «Собрать» – не абстрактный
            Assert.True(merge.AcceptsButtonRows(new[] { table }, second: false));
            var transfer = actions.First(a => a is TransferObjectsViewModel);
            Assert.False(transfer.AcceptsButtonRows(new[] { me }, second: false));        // «Передать» – не человека
            Assert.True(transfer.AcceptsButtonRows(Array.Empty<DataRowView>(), second: false));

            // НИЧЕГО НЕ ВЫДЕЛЕНО (решение пользователя, 10.10.2026; тест 209): кнопка притушена, кроме действий с ручным вводом.
            var none = Array.Empty<DataRowView>();
            Assert.True(transfer.AcceptsButtonRows(none, second: true));                   // «Получить» – по названиям
            Assert.False(merge.AcceptsButtonRows(none, second: false));
            Assert.False(modify.AcceptsButtonRows(none, second: false));
            Assert.False(actions.First(a => a is ConsumeObjectsViewModel).AcceptsButtonRows(none, second: false));
            Assert.True(actions.First(a => a is AddObjectsViewModel).AcceptsButtonRows(none, second: false));
            Assert.True(actions.First(a => a is DeleteObjectsViewModel).AcceptsButtonRows(none, second: false));
        });
    }
    private static List<NavItemViewModel> MenuOf(MainViewModel main, IReadOnlyList<DataRowView> rows)
        => ((System.Collections.IEnumerable)typeof(AL.Views.MainWindow)
                .GetMethod("DropTargetsOf", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(null, new object[] { main, new System.Windows.DataObject("AL.ChosenRows", rows.ToList()) })!)
            .Cast<ValueTuple<NavItemViewModel, NavItemViewModel>>()
            .Select(t => t.Item2)
            .ToList();

    [Fact]
    public void г_Множественное_выделение_у_действий_одного_объекта()
    {
        Add("Шкаф", 1, default);   // «Разрезать» берёт количество 0…1
        Add("Тумба", 1, default);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var actions = ((OperationsViewModel)host.Main.Nodes[0]).AllActions.OfType<CurrentObjectsViewModel>().ToList();
            var split = actions.First(a => a.GetType() == typeof(SplitObjectsViewModel));   // «Разрезать» – один объект
            Assert.True(split.MultiSelect);   // в окне выбора – как у всех
            Assert.Equal(1, split.ChosenLimit);

            var modify = actions.First(a => a is ModifyObjectsViewModel);
            Names(modify);
            var rows = modify.View!.Cast<DataRowView>().Where(r => r["Название"].ToString()!.Trim() is "Тумба" or "Шкаф").ToList();
            Assert.Equal(2, rows.Count);
            var one = new[] { rows[0] };

            Assert.True(split.AcceptsButtonRows(one, second: false));
            Assert.False(split.AcceptsButtonRows(rows, second: false));   // два – кнопка притушена
            Assert.True(actions.First(a => a is MergeObjectsViewModel).AcceptsButtonRows(rows, second: false));

            // Правое меню: при двух выделенных действий одного объекта нет, при одном – есть.
            var menuOne = MenuOf(host.Main, one);
            var menuTwo = MenuOf(host.Main, rows);
            Assert.Contains(split, menuOne);
            Assert.DoesNotContain(split, menuTwo);
            Assert.Contains(actions.First(a => a is MergeObjectsViewModel), menuTwo);
        });
    }
}
