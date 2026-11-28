using System.Data.OleDb;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 161 (решение пользователя, 06.10.2026; с 10.10.2026 общей цены Рв нет – «а» о цене часа работника, «б» и «в» сняты):
/// СМЕНА ОСНОВНОЙ ВАЛЮТЫ ПЕРЕСЧИТЫВАЕТ И ЦЕНУ Рв ПОЛЬЗОВАТЕЛЯ – тем же курсом,
/// что цены «Свойств объектов» и «Архива цен»: рубли → евро при цене «Евро» 100 руб. – цена Рв 500 руб. становится 5.
/// Слишком крупный курс (цена Рв обратилась бы в ноль) или курса нет – вопрос «Изменить основную валюту?» (решение
/// пользователя, 06.10.2026; прежде – запрет): «Нет» – ничего не меняется, «Да» – валюта меняется без пересчёта. Суммы «Выполненной работы» и
/// «Амортизации» – тем же курсом в транзакции цен («Рв» не трогается).
/// </summary>
[Collection("Настройки программы")]
public sealed class MainCurrencyRescaleTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly string _mainCurrency = UserSettings.Current.MainCurrency;

    public MainCurrencyRescaleTests()
    {
        UserSettings.Current.MainCurrency = "Рубли";
    }

    public void Dispose()
    {
        UserSettings.Current.MainCurrency = _mainCurrency;
        _db.Dispose();
    }

    private void SetPrice(string name, decimal price)
    {
        _db.Repo.SetObjectCurrency(name, "Евро");
        using (var conn = new OleDbConnection(_db.ConnectionString))
        {
            conn.Open();
            using var cmd = new OleDbCommand(
                $"UPDATE [{PriceCatalog.OwnerTable}] SET [{PriceCatalog.Price}] = ? WHERE [Название] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.Currency).Value = price;
            cmd.Parameters.Add("?", OleDbType.VarWChar).Value = name;
            cmd.ExecuteNonQuery();
        }

        _db.Repo.ArchivePrice(name, price, FactorValues.Empty, new DateTime(2026, 1, 1));
    }

    private SystemParametersViewModel Vm(out MainHost.DialogStub dialog)
    {
        dialog = new MainHost.DialogStub();
        return new SystemParametersViewModel(new MainHost.StateStub { CurrentSubjectId = _db.Me }, _db.Repo, dialog);
    }

    /// <summary>
    /// д) ПЕРЕИМЕНОВАНИЕ ВАЛЮТЫ ПЕРЕИМЕНОВЫВАЕТ ЕЁ ЕДИНИЦЫ (решение пользователя, 06.10.2026): «Рубли» → «Российские рубли» –
    /// ярлык с «копейками» переходит к новому названию, основная единица – «Российские рубли», единица названия та же;
    /// сирота новой валюты от прежних правок удаляется.
    /// </summary>
    [Fact]
    public void д_Переименование_валюты_переименовывает_единицы()
    {
        SetPrice("Евро", 100m); // цены есть – смена на неизвестную валюту идёт переименованием
        _db.Repo.AddCurrencyToDictionary("Рубли");
        _db.Repo.SetObjectCurrency("Наличные", "Рубли");
        var units = _db.Repo.GetMeasureUnits();
        var kopeck = units.Single(u => u.Measure.IsMoney && u.Currency == "Рубли" && u.Name == "копейки");
        var rubBase = units.Single(u => u.Measure.IsMoney && u.Currency == "Рубли" && u.IsBase);
        _db.Repo.SetNameUnit("Наличные", kopeck.Id);
        var orphan = _db.Repo.AddMeasureUnit(Measures.Sum, "Российские рубли", "сирота", 0.5);

        Vm(out var dialog).MainCurrency = "Российские рубли";

        Assert.Equal("Российские рубли", UserSettings.Current.MainCurrency);
        var money = _db.Repo.GetMeasureUnits().Where(u => u.Measure.IsMoney).ToList();
        Assert.DoesNotContain(money, u => u.Currency == "Рубли");
        Assert.DoesNotContain(money, u => u.Id == orphan);
        var renamed = money.Where(u => u.Currency == "Российские рубли").ToList();
        Assert.Equal(2, renamed.Count);
        Assert.Equal("Российские рубли", renamed.Single(u => u.Id == rubBase.Id).Name);
        Assert.Contains(renamed, u => u.Id == kopeck.Id);
        Assert.Equal(kopeck.Id, _db.Repo.GetNameUnits()["Наличные"]);
        Assert.Equal(1, dialog.Confirms);
    }

    /// <summary>
    /// е) Курс неизвестен (у денежного объекта новой валюты нет цены): вопрос «Изменить основную валюту?» с Да/Нет вместо
    /// сообщения с одной кнопкой (решение пользователя, 06.10.2026).
    /// </summary>
    [Fact]
    public void е_Курс_неизвестен_вопрос()
    {
        SetPrice("Евро", 100m);
        _db.Repo.AddCurrencyToDictionary("Доллары");

        var vm = Vm(out var dialog);
        dialog.Answer = false;
        vm.MainCurrency = "Доллары";
        Assert.Equal("Рубли", UserSettings.Current.MainCurrency);
        Assert.Contains(dialog.Questions, m => m.Contains("неизвестен") && m.EndsWith("Изменить основную валюту?"));
        Assert.Empty(dialog.Messages);

        dialog.Answer = true;
        vm.MainCurrency = "Доллары";
        Assert.Equal("Доллары", UserSettings.Current.MainCurrency);
        Assert.Equal(100m, _db.Repo.GetCatalogPrices()["Евро"]);
    }
}
