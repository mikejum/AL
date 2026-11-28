using AL.Data;
using AL.Services;
using AL.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AL.Tests;

/// <summary>
/// НОВЫЙ ДЕНЕЖНЫЙ ОБЪЕКТ — ОКНО ВАЛЮТЫ СРАЗУ, БЕЗ ВОПРОСА (тест 83, решение пользователя,
/// 23.09.2026). Прежде напоминание <see cref="MoneyObjectNotice"/> спрашивало «Перейти в
/// допсправочник Валюта?» и лишь по «Да» открывало окно записи допсправочника. Теперь окно
/// открывается сразу: отказ — это «Назад» в самом окне. Второй объект того же названия
/// (и любой объект за тот же сеанс под названием, о котором уже напоминали) окна не открывает.
/// </summary>
[Collection("Настройки программы")]
public sealed class MoneyNoticeNoQuestionTests : IDisposable
{
    private readonly TestBase _db;
    private readonly MainHost _host;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public MoneyNoticeNoQuestionTests()
    {
        _db = new TestBase();
        AppClock.UseSystemTime = true;
        _host = new MainHost(_db);
    }

    public void Dispose()
    {
        _host.Dispose();
        _db.Dispose();
    }

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов",
                new Dictionary<string, object?> { ["Название"] = name });

    private void AddMoney(string name, decimal sum)
    {
        var moment = _t0.AddMinutes(++_step);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, null, null, sum) }, NoValues, NoValues);
    }

    [Fact]
    public void Окно_валюты_открывается_сразу_без_вопроса()
        => UiThread.Run(Scenario);

    private void Scenario()
    {
        // «Валюта» – столбец самого справочника объектов (05.10.2026): напоминанию есть куда вести.

        MoneyObjectNotice.Init(_db.Repo, _host.Dialog, _host.Shell,
            _host.Services.GetRequiredService<SettingsViewModel>().PriceObjects); // валюта – в «Цене и коэффициентах» (06.10.2026)

        // Новый денежный объект: окно записи валюты показано, вопроса не было.
        AddMoney("Налик", 1000m);
        var written = MoneyObjectNotice.Check();
        Assert.Equal(0, _host.Dialog.Confirms);
        Assert.Equal(1, _host.Shell.Shown);
        Assert.False(written);   // окно закрыто отказом – валюта не записана

        // Тот же объект ещё раз – о названии уже напоминали, окна нет.
        AddMoney("Налик", 500m);
        MoneyObjectNotice.Check();
        Assert.Equal(0, _host.Dialog.Confirms);
        Assert.Equal(1, _host.Shell.Shown);
    }

    /// <summary>
    /// ЦЕНА НЕОСНОВНОЙ ВАЛЮТЫ СПРАШИВАЕТСЯ И ТОГДА, КОГДА ВАЛЮТА УЖЕ ЗАПИСАНА (ошибка пользователя, 06.10.2026): в новом
    /// интерфейсе «Добавить» записывает валюту названия сам (выбрана вместе с единицей), и напоминание, знавшее только
    /// названия без валюты, молчало – окно цены (курса) не открывалось. Основная валюта и название с ценой – без окна.
    /// </summary>
    [Fact]
    public void Цена_неосновной_валюты_спрашивается_и_при_записанной_валюте()
        => UiThread.Run(() =>
        {
            var main = UserSettings.Current.MainCurrency;
            UserSettings.Current.MainCurrency = "Рубли";
            try
            {
                MoneyObjectNotice.Init(_db.Repo, _host.Dialog, _host.Shell,
                    _host.Services.GetRequiredService<SettingsViewModel>().PriceObjects);

                // Как «Добавить» в новом интерфейсе: объект, затем валюта названия.
                AddMoney("Доллары наличные", 100m);
                _db.Repo.SetObjectCurrency("Доллары наличные", "Доллары");
                AddMoney("Рубли наличные", 100m);
                _db.Repo.SetObjectCurrency("Рубли наличные", "Рубли");
                AddMoney("Евро наличные", 100m);
                _db.Repo.SetObjectCurrency("Евро наличные", "Евро");
                _db.Repo.SetNamePrice(CatalogRef("Евро наличные"), 100m, _t0);

                MoneyObjectNotice.Check();
                var panel = Assert.Single(_host.Shell.Contents);
                Assert.Contains("Доллары наличные", ((System.Windows.Controls.TextBlock)((AL.Views.TabbedAddPanel)panel).FindName("HeaderText")).Text);
                Assert.Contains("Цена", ((System.Windows.Controls.TextBlock)((AL.Views.TabbedAddPanel)panel).FindName("HeaderText")).Text);

                // Второй раз о том же названии не спрашиваем.
                AddMoney("Доллары наличные", 50m);
                MoneyObjectNotice.Check();
                Assert.Single(_host.Shell.Contents);
            }
            finally
            {
                UserSettings.Current.MainCurrency = main;
            }
        });
}
