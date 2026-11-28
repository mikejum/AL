using System.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 129 (решения пользователя, 02.10.2026):
/// а) «Остатки и обороты», первое окно: у пунктов отборов «Фт», «Сч», «Вщ», «Рз» есть подписи (в раскрытом
///    списке), как у «Пл» и у списков объектов; прежде – только значки;
/// б) числа для просмотра – с разделителем тысяч, как в отчётах: форма списка объектов, «Составные части»,
///    «История объекта»; поле ввода не трогается;
/// в) «Посмотреть валюту» из «Всех объектов» и «Назад» – возврат во «Все объекты», а не в дерево
///    «Свойств объектов»;
/// </summary>
[Collection("Настройки программы")]
public sealed class FiltersFormatsJumpsTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly bool _wasReserve = UserSettings.Current.ReserveEnabled;

    public FiltersFormatsJumpsTests() => AppClock.UseSystemTime = true;

    public void Dispose()
    {
        UserSettings.Current.ReserveEnabled = _wasReserve;
        _db.Dispose();
    }

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, int? qty = null, double? mass = null)
    {
        var moment = DateTime.Now.AddMinutes(-10);
        moment = new DateTime(moment.Year, moment.Month, moment.Day, moment.Hour, moment.Minute, 0);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, mass, null) }, NoValues, NoValues);
        return _db.Repo.FindCurrentObjectsByName(_db.Me, name).Max();
    }

    [Fact]
    public void а_Отборы_первого_окна_отчёта_с_подписями()
    {
        var host = new MainHost(_db);
        var setup = new BalanceReportSetupViewModel(_db.Repo, new MainHost.StateStub(), host.Dialog, host.Shell);
        Assert.All(setup.ObjectTypeChoices, c => Assert.False(string.IsNullOrEmpty(c.Text)));
        Assert.All(setup.CompositeChoices, c => Assert.False(string.IsNullOrEmpty(c.Text)));
        Assert.All(setup.ComplexChoices, c => Assert.False(string.IsNullOrEmpty(c.Text)));
        Assert.All(setup.ReserveChoices, c => Assert.False(string.IsNullOrEmpty(c.Text)));
        host.Dispose();
    }

    [Fact]
    public void б_Числа_для_просмотра_с_разделителем_тысяч()
    {
        Add("Болт", qty: 2000);
        Add("Песок", mass: 12345.5);

        var vm = new ModifyObjectsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub());
        vm.Load();
        var group = System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberGroupSeparator;

        string Field(string name, string field)
        {
            vm.SelectedRow = vm.View!.Cast<DataRowView>().First(r => r["Название"]?.ToString() == name);
            return vm.CurrentFields.First(f => f.Name == field).Value;
        }

        Assert.Equal("2" + group + "000", Field("Болт", "Количество"));
        Assert.Equal("12" + group + "345,5".Replace(",", System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator),
            Field("Песок", "Масса"));

        var dec = System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
        Assert.Equal("12" + group + "345" + dec + "5", ObjectHistoryNode.FormatMeasure(12345.5m));
    }

    [Fact]
    public void в_Посмотреть_валюту_и_Назад_возвращает_в_Все_объекты()
        => UiThread.Run(() =>
        {
            MainHost.SeedObject(_db);
            using var host = new MainHost(_db);
            var main = host.Main;
            // «Все объекты» с 08.10.2026 – отчёт «3. Все объекты» в «Отчёты → 1. Выбрать объект».
            var chooser = main.Reports.Objects;
            main.Navigate(chooser);
            var all = ObjectListTestFactory.All(chooser);
            main.Navigate(all);
            Assert.Same(chooser, all!.Host);

            // С 07.10.2026 «Посмотреть валюту» – переход на страницу «Цены и коэффициенты» (дерева и окна поверх нет); назад – «Назад».
            main.OpenObjectCurrency("Образец");
            Assert.IsType<ObjectsRefViewModel>(main.SelectedContent);
            Assert.True(main.CanGoBack);
            main.GoBack();
            Assert.Same(all, main.SelectedContent);
        });
}
