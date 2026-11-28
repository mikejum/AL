using System.Data;
using AL.Data;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 191 (ошибка пользователя, 09.10.2026): правое меню строки окна «2. Выбрать объект» → «Собрать» падало с
/// RowNotInTableException. У окна выбора одна таблица на все действия (SharedData): бросок сперва переходил на «Собрать»
/// того же окна – таблица перезаполнялась, – а «ID» брошенных строк читал после перехода. Теперь ключи читаются до перехода.
/// </summary>
[Collection("Настройки программы")]
public sealed class SharedTableDropTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;

    public SharedTableDropTests(ITestOutputHelper output) => _out = output;

    public void Dispose() => _db.Dispose();

    private const string RowsFormat = "AL.ChosenRows";

    private void Add(string name, int qty)
    {
        var reference = _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        var n = DateTime.Now.AddMinutes(-30);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, 0);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(reference, m, qty, null, null) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
    }

    [Fact]
    public void Бросок_из_общей_таблицы_на_действие_того_же_окна()
    {
        Add("Болт", 5);
        Add("Гайка", 3);

        using var host = new MainHost(_db);
        UiThread.Run(() =>
        {
            var main = host.Main;
            var ops = main.Nodes.OfType<OperationsViewModel>().Single();
            var delete = ops.Objects.Actions.OfType<ModifyObjectsViewModel>().Single();
            // «Разрезать» (К 0…1) – в её списке брошенных строк (5 и 3 шт.) нет. С 09.10.2026 общая таблица перезаполняется
            // разницей (тест 210): строки, которые есть и в новом списке, остаются, – удаляются те, которых в нём нет.
            var merge = ops.Objects.ExecutionActions.OfType<SplitObjectsViewModel>().First(a => a.GetType() == typeof(SplitObjectsViewModel));

            // Пользователь стоит в «2. Выбрать объект» на «Удалить», строки – из общей таблицы окна.
            main.Navigate(delete);
            delete.Activate();
            var rows = delete.View!.Cast<DataRowView>().ToList();
            Assert.NotEmpty(rows);
            Assert.Same(ops.Objects.SharedData, rows[0].Row.Table);
            var ids = rows.Select(r => Convert.ToInt32(r["ID"])).ToList();

            // ПРИЧИНА: переход на другое действие того же окна перезаполняет общую таблицу – брошенные строки, которых нет в его списке, удалены.
            main.Navigate(merge);
            merge.FilterQuantity = "0..1"; // отборы общего окна теперь свободны, задаём его явно
            merge.Activate();
            UiThread.DoEvents();
            Assert.Same(merge, main.SelectedContent);
            Assert.All(rows, r => Assert.Throws<RowNotInTableException>(() => r["ID"]));
            _out.WriteLine($"строк брошено: {ids.Count}; после перехода все удалены из общей таблицы");
        });
    }

    /// <summary>
    /// ПОЧИНКА – КЛЮЧИ ДО ПЕРЕХОДА: в MainWindow.DropOnto «ID» строк читаются прежде main.Navigate(target) последней ветки
    /// (главное окно в тестах не строится – ресурс значка, – поэтому порядок проверяется по исходнику).
    /// </summary>
    [Fact]
    public void Ключи_брошенных_строк_читаются_до_перехода()
    {
        var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "AL.sln")))
        {
            dir = dir.Parent;
        }

        var text = System.IO.File.ReadAllText(System.IO.Path.Combine(dir!.FullName, "src", "AL", "Views", "MainWindow.xaml.cs"));
        var start = text.IndexOf("internal void DropOnto(", StringComparison.Ordinal);
        var end = text.IndexOf("target.RequestChosen(ids);", start, StringComparison.Ordinal);
        Assert.True(start > 0 && end > start);
        var body = text[start..end];
        var read = body.LastIndexOf("rows.ConvertAll(r => Convert.ToInt32(r[\"ID\"]))", StringComparison.Ordinal);
        var navigate = body.LastIndexOf("main.Navigate(target);", StringComparison.Ordinal);
        Assert.True(read > 0 && navigate > read, "ключи строк читаются после перехода");
    }
}
