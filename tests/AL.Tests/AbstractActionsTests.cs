using System.Data;
using System.IO;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 167 (ошибка пользователя, 07.10.2026): «при выполнении действий Система принимает абстрактные объекты за штучные».
/// Причины:
/// а) в восьми окнах переопределения формата стояли ВНУТРИ строки комментария (скрипт записал буквы «\n» вместо перевода
///    строки): «Собрать», «Расплавить/Смешать», «Разрезать», «Разобрать», «Разложить» принимали абстрактный, как штучный,
///    а окна Рв («Отработать самому», «Выплатить зарплату», «Начислить амортизацию») не пускали его вместе с прочими;
/// б) окна, принимающие отрицательные («Удалить», «Изменить», «Актуализировать»), выходили из сверки раньше, чем доходило
///    до абстрактного формата.
/// Правило абстрактного – перечнем разрешённых действий (база: AbstractAllowedActions).
/// </summary>
[Collection("Настройки программы")]
public sealed class AbstractActionsTests : IDisposable
{
    private readonly TestBase _db = new();

    public AbstractActionsTests() => AppClock.UseSystemTime = true;

    public void Dispose() => _db.Dispose();

    private void Add(string name, int qty, ObjectTraitValues traits)
    {
        var n = DateTime.Now.AddMinutes(-5);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, 0);
        var reference = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(reference, m, qty, null, null, Traits: traits) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
    }

    [Fact]
    public void а_Окна_действий_сверяют_абстрактный_формат()
    {
        Add("Лицензия", 2, new ObjectTraitValues(ObjectTraits.AbstractFormat, 0, 0));
        Add("Стол", 2, default);
        AbstractNames.Init(_db.Repo);
        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var actions = ((OperationsViewModel)host.Main.Nodes[0]).AllActions.OfType<CurrentObjectsViewModel>().ToList();
            (CurrentObjectsViewModel Vm, DataRowView Lic, DataRowView? Table) Open<T>() where T : CurrentObjectsViewModel
            {
                var vm = actions.Single(a => a.GetType() == typeof(T));
                vm.Activate();
                var rows = vm.View!.Cast<DataRowView>().ToList();
                return (vm, rows.Single(r => r["Название"].ToString()!.Trim() == "Лицензия"),
                    rows.FirstOrDefault(r => r["Название"].ToString()!.Trim() == "Стол"));
            }

            // Не вступает: ни перетаскиванием, ни кнопкой.
            // Окна открываются по одному, перед проверкой: в окне выбора таблица у действий общая (07.10.2026), и строки
            // прежде открытого окна перечитываются следующим.
            // С 09.10.2026 (решение пользователя) списков этих действий абстрактный не попадает вовсе (отбор «Фт» по правилам
            // действия) – строка берётся из «Изменить» (там видно всё) и копируется: общая таблица перезаполнится.
            DataRowView Detached(DataRowView row)
            {
                var copy = row.Row.Table.Clone();
                copy.ImportRow(row.Row);
                return copy.DefaultView[0];
            }

            var licFromModify = Detached(Open<ModifyObjectsViewModel>().Lic);
            foreach (var vm in new CurrentObjectsViewModel[] { actions.Single(a => a.GetType() == typeof(MergeObjectsViewModel)), actions.Single(a => a.GetType() == typeof(MixObjectsViewModel)) })
            {
                vm.Activate();
                // У общих «Объектов» отборы свободны; запрет проверяет действие при запуске.
                if (vm.Host is null)
                    Assert.DoesNotContain(vm.View!.Cast<DataRowView>(), r => r["Название"].ToString()!.Trim() == "Лицензия");
                var lic = licFromModify;
                Assert.False(vm.AcceptsRow(lic), vm.MenuTitle);
                host.Dialog.Messages.Clear();
                Assert.True(vm.RejectNegativeSelection(new[] { lic }), vm.MenuTitle);
                Assert.Contains("не участвует", host.Dialog.Messages.Single());
            }

            foreach (var vm in new CurrentObjectsViewModel[]
                     {
                         actions.OfType<SplitObjectsViewModel>().Single(a => a.GetType() == typeof(SplitObjectsViewModel)),
                         actions.Single(a => a.GetType() == typeof(DisassembleObjectsViewModel)),
                         actions.Single(a => a.GetType() == typeof(DecomposeObjectsViewModel)),
                     })
            {
                vm.Activate();
                if (vm.View!.Cast<DataRowView>().FirstOrDefault(r => r["Название"].ToString()!.Trim() == "Лицензия") is { } lic)
                {
                    Assert.False(vm.AcceptsRow(lic), vm.MenuTitle);
                }
            }

            // «Разделить» – можно, одному.
            var divide = Open<DivideObjectsViewModel>();
            Assert.True(divide.Vm.AcceptsRow(divide.Lic));
            Assert.False(divide.Vm.RejectNegativeSelection(new[] { divide.Lic }));

            // Окна Рв – вместе с прочими.
            var work = Open<WorkToolsViewModel>();   // «Выполнить работу» (08.10.2026)
            host.Dialog.Messages.Clear();
            Assert.False(work.Vm.RejectNegativeSelection(new[] { work.Lic, work.Table! }), string.Join(" | ", host.Dialog.Messages));

            // Окна, принимающие отрицательные, – только с одноимёнными.
            foreach (var open in new System.Func<(CurrentObjectsViewModel, DataRowView, DataRowView?)>[] { Open<ModifyObjectsViewModel>, Open<DeleteObjectsViewModel> })
            {
                var (vm, lic, table) = open();
                Assert.False(vm.RejectNegativeSelection(new[] { lic }), vm.MenuTitle);
                host.Dialog.Messages.Clear();
                Assert.True(vm.RejectNegativeSelection(new[] { lic, table! }), vm.MenuTitle);
                Assert.Contains("только с одноимёнными", host.Dialog.Messages.Single());
            }
        });
    }

    /// <summary>
    /// б) ЗАЩИТА ОТ ПОВТОРЕНИЯ: в исходниках нет строки кода, приклеенной к комментарию буквами «\n» – так 04.10.2026
    /// молча пропали десять переопределений.
    /// </summary>
    [Fact]
    public void б_В_исходниках_нет_кода_за_буквами_перевода_строки()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AL.sln")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var glued = Directory.EnumerateFiles(Path.Combine(dir!.FullName, "src", "AL"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
            .SelectMany(f => File.ReadLines(f).Select((line, i) => (f, i, line)))
            .Where(x => x.line.TrimStart().StartsWith("///", StringComparison.Ordinal)
                        && System.Text.RegularExpressions.Regex.IsMatch(x.line, @"\\n\s+(protected|public|private|internal)\s"))
            .Select(x => $"{Path.GetFileName(x.f)}:{x.i + 1}")
            .ToList();
        Assert.True(glued.Count == 0, "Код за «\\n» в комментарии: " + string.Join(", ", glued));
    }
}
