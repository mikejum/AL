using System.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 102 (решение пользователя, 30.09.2026). «Свойства объектов», корневая таблица:
/// а) отборы по Фт, Сч, Вщ – по свойствам названия;
/// б) ПЕРЕОЦЕНКА: вопрос «Переоценить выделенные объекты?»; «Да» – цена выделенных × (1 + процент/100),
///    новая цена – в «Архив цен»; названия без цены пропускаются; «Нет» – ничего не меняется;
///    негодный процент (пусто, ноль, −100 и ниже) – отказ до вопроса.
/// </summary>
[Collection("Настройки программы")]
public sealed class RevalueCatalogTests : IDisposable
{
    private readonly TestBase _db = new();

    public void Dispose() => _db.Dispose();

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public List<string> Questions { get; } = new();
        public bool Answer { get; set; } = true;
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);
        public bool Confirm(string message, string title = "Подтверждение") { Questions.Add(message); return Answer; }
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private int Add(string name, int? qty = null, double? mass = null, decimal? sum = null)
    {
        var reference = _db.Repo.InsertReturningId("Справочник объектов",
            new Dictionary<string, object?> { ["Название"] = name });
        var moment = DateTime.Now.AddHours(-1);
        moment = new DateTime(moment.Year, moment.Month, moment.Day, moment.Hour, moment.Minute, 0);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(reference, moment, qty, mass, sum) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
        return reference;
    }

    private void SetPrice(int reference, decimal price)
        => _db.Repo.UpdateRow("Справочник объектов", reference, new Dictionary<string, object?> { ["Цена"] = price });

    private decimal? PriceOf(int reference)
        => _db.Repo.Query("SELECT [Цена] FROM [Справочник объектов] WHERE [ID] = ?", new object?[] { reference })
            .Rows[0][0] is decimal d ? d : null;

    private int ArchiveRows(string name)
        => Convert.ToInt32(_db.Repo.Query("SELECT COUNT(*) FROM [Архив цен] WHERE [Название] = ?", new object?[] { name })
            .Rows[0][0]);

    private (ObjectsRefViewModel Vm, Dialog Dialog) Open()
    {
        var dialog = new Dialog();
        var vm = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, dialog, null!);
        vm.Load();
        return (vm, dialog);
    }

    private static List<string> Names(ObjectsRefViewModel vm)
        => vm.View!.Cast<DataRowView>().Select(r => r["Название"]?.ToString() ?? string.Empty).OrderBy(n => n).ToList();

    [Fact]
    public void Отборы_по_свойствам_названия()
    {
        Add("Болт", qty: 5);
        Add("Песок", mass: 10d);
        Add("Рубли", sum: 100m);

        var (vm, _) = Open();
        vm.FilterObjectType = 0;
        Assert.Equal(new[] { "Болт" }, Names(vm));
        vm.FilterObjectType = 1;
        Assert.Equal(new[] { "Песок" }, Names(vm));
        vm.FilterObjectType = CurrentObjectsViewModel.ObjectTypeExceptMoney;
        Assert.Equal(new[] { "Болт", "Песок" }, Names(vm));
        vm.FilterObjectType = null;

        vm.FilterComposite = false;
        Assert.Contains("Болт", Names(vm));
        vm.FilterComposite = true;
        Assert.Empty(Names(vm));
        vm.FilterComposite = null;

        vm.FilterComplex = true;
        Assert.Empty(Names(vm));
        vm.FilterComplex = null;
        Assert.Equal(3, Names(vm).Count);

        // Сброс всех фильтров – и отборы, и строка поиска.
        vm.FilterObjectType = 1;
        vm.FilterComposite = false;
        vm.SearchText = "Пес";
        Assert.Equal(new[] { "Песок" }, Names(vm));
        vm.ResetFiltersCommand.Execute(null);
        Assert.Null(vm.FilterObjectType);
        Assert.Null(vm.FilterComposite);
        Assert.Equal(string.Empty, vm.SearchText);
        Assert.Equal(3, Names(vm).Count);
    }

    [Fact]
    public void Переоценка_выделенных()
    {
        var bolt = Add("Болт", qty: 5);
        var sand = Add("Песок", mass: 10d);
        var free = Add("Гайка", qty: 1);   // без цены
        SetPrice(bolt, 100m);
        SetPrice(sand, 50m);

        var (vm, dialog) = Open();
        DataRowView Row(string name) => vm.View!.Cast<DataRowView>().Single(r => (string)r["Название"] == name);

        // Негодный процент – отказ до вопроса.
        foreach (var bad in new[] { "", "abc", "0", "-100", "-150" })
        {
            vm.RevaluePercent = bad;
            Assert.Equal(ObjectsRefViewModel.RevalueOutcome.BadPercent, vm.Revalue(new[] { Row("Болт") }));
        }

        Assert.Empty(dialog.Questions);

        // «Нет» – цены прежние.
        vm.RevaluePercent = "10";
        dialog.Answer = false;
        Assert.Equal(ObjectsRefViewModel.RevalueOutcome.Cancelled, vm.Revalue(new[] { Row("Болт") }));
        Assert.Equal("Переоценить выделенные объекты?", dialog.Questions.Single());
        Assert.Equal(100m, PriceOf(bolt));

        // «Да» – +10 % выделенным, «Гайка» без цены пропущена, «Песок» не выделен.
        dialog.Answer = true;
        var archiveBefore = ArchiveRows("Болт");
        Assert.Equal(ObjectsRefViewModel.RevalueOutcome.Done, vm.Revalue(new[] { Row("Болт"), Row("Гайка") }));
        Assert.Equal(110m, PriceOf(bolt));
        Assert.Null(PriceOf(free));
        Assert.Equal(50m, PriceOf(sand));
        Assert.Equal(archiveBefore + 1, ArchiveRows("Болт"));
        Assert.Equal(0, ArchiveRows("Гайка"));

        // Минус – дешевле, запятая как разделитель.
        vm.RevaluePercent = "-2,5";
        Assert.Equal(ObjectsRefViewModel.RevalueOutcome.Done, vm.Revalue(new[] { Row("Болт"), Row("Песок") }));
        Assert.Equal(107.25m, PriceOf(bolt));
        Assert.Equal(48.75m, PriceOf(sand));
    }
}
