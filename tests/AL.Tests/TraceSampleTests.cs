using System.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 237 (решения пользователя, 11.10.2026): «Трассировка» – образец универсального отчёта от начала до конца, на
/// настоящей базе: объект – из «1. Объекты» (временная кнопка «Трассировка»), итог – своя третья страница. Стол собран из двух досок, полученных от АА, и десяти гвоздей, добавленных самим.
///   а) «Составные части», вид «Список» (14.10.2026; «Дерево» снято) – находки «Доска» 2 и «Гвоздь» 10;
///   б) вывод уровнями (образец «Поставщики» снят с вкладкой «Путь», 14.10.2026); в) «Вещественный состав» – список «Гвоздь», «Доска»;
///   г) «История» – все узлы.
/// </summary>
[Collection("Настройки программы")]
public sealed class TraceSampleTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;
    private static readonly DateTime T0 = new(2026, 5, 1, 10, 0, 0);
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public TraceSampleTests(ITestOutputHelper output)
    {
        _out = output;
        AppClock.UseSystemTime = false;
        AppClock.Custom = T0.AddDays(10);
    }

    public void Dispose()
    {
        AppClock.UseSystemTime = true;
        _db.Dispose();
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Live(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name && !i.Planned).Max(i => i.Id);

    private int Seed()
    {
        var aa = _db.AddSubject("АА");
        CatalogRef("Доска");
        CatalogRef("Гвоздь");
        var t1 = T0.AddHours(1);
        _db.Repo.ReceiveObjects(_db.Me, aa, new[] { new PlannedExchangeItem("Доска", 0, 2m) },
            new ExchangeSideInput(t1, t1, null, NoValues, NoValues, NoValues));
        _db.Repo.AddObjectsWithMerge(_db.Me, null, t1,
            new[] { new ObjectAddData(CatalogRef("Гвоздь"), t1, 10, null, null) }, NoValues, NoValues);

        var t2 = T0.AddHours(2);
        _db.Repo.MergeObjectParts(
            new[] { new MergePartInput(Live("Доска"), WholeObject: true, null, null, null),
                    new MergePartInput(Live("Гвоздь"), WholeObject: true, null, null, null) },
            t2, t2, "Стол", new Dictionary<string, object?>(), null,
            NoValues, NoValues, NoValues, mix: false, newSum: null, newQty: 1, newMass: null);
        return Live("Стол");
    }

    private static string PathText(TraceSetupViewModel vm) => string.Join(" / ", vm.Path.Select(p => p.Label));

    private static List<string> Rows(DataView? view, string column)
        => view is null ? new List<string>() : view.Cast<DataRowView>().Select(r => $"{r[0]}|{r[column]}").ToList();

    [Fact]
    public void Образец_от_настроек_до_итога()
    {
        var table = Seed();
        UiThread.Run(() =>
        {
            var dialog = new MainHost.DialogStub();
            var shell = new MainHost.ShellStub();
            var vm = new TraceSetupViewModel(_db.Repo, new MainHost.StateStub(), dialog, shell, table, "Стол");
            vm.HideZeros = vm.HideEmptyBranches = false;   // проверка не о скрытии (умолчание «да» с 19.10.2026)

            // а) «Составные части», вид «Список» (14.10.2026; «Дерево» – копия «Составных частей» – снято): находки по названию.
            // С 19.10.2026 «Отчётная иерархия» обязательна – находки по названию уровнем «Название».
            vm.ApplySample("Составные части");
            vm.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
            vm.ShowCommand.Execute(null);
            Assert.True(vm.ShowsGroups);
            var listed = Rows(vm.ResultView, "К");
            _out.WriteLine("а) " + string.Join("; ", listed));
            Assert.Contains("Доска|2", listed);
            Assert.Contains("Гвоздь|10", listed);

            // б) Вывод уровнями «г» (как «Остатки и обороты»): «Составные части» + уровни «Владелец», «Название».
            //    Уровень 1 – «Я сам» 12 и ветвей без находки нет; провал – уровень 2: доска 2, гвоздь 10; вверх; развёрнутый вид.
            vm.BackCommand.Execute(null);
            vm.BackCommand.Execute(null);
            vm.ApplySample("Составные части");
            vm.Levels.Clear();
            vm.Levels.Add(new TraceField("Имя", false) { Section = "Субъекты" });
            vm.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });
            vm.ShowCommand.Execute(null);
            Assert.True(vm.ShowsGroups);
            vm.AllExpanded = false;   // итог открыт раскрытым (21.10.2026) – здесь проверяется верхний уровень
            var level1 = Rows(vm.ResultView, "К");
            _out.WriteLine("б1) " + PathText(vm) + ": " + string.Join("; ", level1));
            Assert.Equal(new[] { "Я сам|12", "Итого|12" }, level1);
            // ДЕРЕВО (решение пользователя, 15.10.2026): провала нет – двойной щелчок/Enter (Down) раскрывает ветвь; уровни – ступенями
            // по четыре пробела, итоги ветвей (как в «Остатках и оборотах»).
            vm.ResultSelected = vm.ResultView!.Cast<DataRowView>().First();
            vm.Down();
            var expanded = vm.ResultView!.Cast<DataRowView>().Select(r => $"{r[0]}|{r["К"]}").ToList();
            _out.WriteLine("б2) " + string.Join("; ", expanded));
            Assert.Equal(new[] { "Я сам|12", "    Доска|2", "    Гвоздь|10", "Итого|12" }, expanded);
            vm.ResultSelected = vm.ResultView!.Cast<DataRowView>().First(r => ((string)r[0]).Trim() == "Доска");
            Assert.Equal("Стол ← Доска", vm.DetailView!.Cast<DataRowView>().First()[TraceSetupViewModel.DetailPathColumn].ToString());
            vm.AllExpanded = false;                                     // «Свернуть все ветви» – выбранной становится «Я сам»
            Assert.Equal(level1, Rows(vm.ResultView, "К"));
            Assert.Equal("Я сам", vm.ResultSelected![0]);
            vm.AllExpanded = true;
            Assert.Equal(expanded, vm.ResultView!.Cast<DataRowView>().Select(r => $"{r[0]}|{r["К"]}").ToList());
            // Подсветка родства (13.10.2026): у «Доски» родитель «Я сам» (1); у «Я сам» прямые потомки – доска и гвоздь (2).
            int[] Relations() => vm.ResultView!.Cast<DataRowView>().Select(r => (int)r["__relation"]).ToArray();
            vm.ResultSelected = vm.ResultView!.Cast<DataRowView>().ElementAt(1);
            Assert.Equal(new[] { 1, 0, 0, 0 }, Relations());
            vm.ResultSelected = vm.ResultView!.Cast<DataRowView>().First();
            Assert.Equal(new[] { 0, 2, 2, 0 }, Relations());

            // в) «Вещественный состав» – уровень «Объекты: Название»: находки, сложенные по названию.
            vm.BackCommand.Execute(null);
            vm.ApplySample("Вещественный состав");
            vm.ShowCommand.Execute(null);
            Assert.True(vm.ShowsGroups);
            Assert.Equal(new[] { "Доска", "Гвоздь", "Итого" }, vm.ResultView!.Cast<DataRowView>().Select(r => (string)r[0]).ToArray());

            // г) «История», вид «Сеть» – окно-копия «Истории» (назад – обход «Трассировки»).
            vm.BackCommand.Execute(null);
            vm.ApplySample("История");
            vm.Levels.Add(new TraceField("Название", false) { Section = "Объекты" });   // иерархия обязательна (19.10.2026)
            vm.ShowCommand.Execute(null);
            Assert.True(vm.IsResultPage);   // итог – таблицей; «Сеть» – переключателем режима (17.10.2026)
            Assert.Contains("3", vm.ResultModes);
            vm.ResultMode = 3;
            Assert.IsType<TraceHistoryViewModel>(shell.Contents.Last());

        });
    }
}
