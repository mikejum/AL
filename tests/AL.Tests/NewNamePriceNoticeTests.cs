using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ЦЕНА НОВОГО НАЗВАНИЯ ПРИ «ПРИНУДИТЕЛЬНОМ РАСЧЁТЕ ТРУДОВОЙ СТОИМОСТИ» (тест 110, решения пользователя,
/// 01.10.2026). После действия, заведшего новое название без цены, открывается окно «Укажите цену в
/// основной валюте»; денежные названия, названия без объектов и названия с ценой не спрашиваются; цена
/// пишется в справочник и в «Архив цен» моментом появления; при выключенном флажке – ничего, и
/// заведённые тогда названия позже не спрашиваются.
/// </summary>
[Collection("Настройки программы")]
public sealed class NewNamePriceNoticeTests : IDisposable
{
    private readonly TestBase _db;
    private readonly bool _wasForce = UserSettings.Current.ForceCostCalculation;
    private readonly DateTime _t0 = new(2025, 3, 1, 10, 0, 0);
    private int _step;

    public NewNamePriceNoticeTests()
    {
        _db = new TestBase();
        AppClock.UseSystemTime = true;
    }

    public void Dispose()
    {
        UserSettings.Current.ForceCostCalculation = _wasForce;
        _db.Dispose();
    }

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public int Shown { get; private set; }
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) { Shown++; return false; }
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private DateTime Add(string name, int? qty = null, decimal? sum = null)
    {
        var moment = _t0.AddMinutes(++_step);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, sum) }, NoValues, NoValues);
        return moment;
    }

    [Fact]
    public void Окно_цены_только_для_новых_названий_без_цены()
    {
        var dialog = new Dialog();
        var shell = new Shell();
        UiThread.Run(() =>
        {
            NewNamePriceNotice.Init(_db.Repo, dialog, shell);
            var baseline = _db.Repo.MaxCatalogId();

            // Флажок снят – окна нет, и название потом «новым» не считается.
            UserSettings.Current.ForceCostCalculation = false;
            Add("Табурет", qty: 1);
            Assert.False(NewNamePriceNotice.Check());
            Assert.Equal(0, shell.Shown);

            UserSettings.Current.ForceCostCalculation = true;
            Assert.False(NewNamePriceNotice.Check());
            Assert.Equal(0, shell.Shown);

            // Новые: «Стол» (без цены), «Налик» (деньги), «Шкаф» (без объектов), «Стул» (с ценой).
            var before = _db.Repo.MaxCatalogId();
            var tableMoment = Add("Стол", qty: 2);
            Add("Налик", sum: 1000m);
            CatalogRef("Шкаф");
            Add("Стул", qty: 1);
            _db.Repo.SetNamePrice(CatalogRef("Стул"), 700m, _t0);

            var unpriced = _db.Repo.UnpricedNamesAfter(before);
            Assert.Equal(new[] { "Стол" }, unpriced.Select(u => u.Name));
            Assert.Equal(tableMoment, unpriced[0].Moment);

            // Проверка после действия – окно открыто (один раз на все названия).
            NewNamePriceNotice.Check();
            Assert.Equal(1, shell.Shown);

            // Запись из окна: цена в справочнике и в архиве на момент появления названия.
            var fields = NewNamePriceNotice.Fields("Стол");
            fields.Single(f => f.Name == NewNamePriceNotice.PriceField).Value = "1500";
            Assert.Equal(1, NewNamePriceNotice.Save(_db.Repo, dialog, unpriced, new[] { (IReadOnlyList<FieldEntry>)fields }));
            Assert.Empty(_db.Repo.UnpricedNamesAfter(before));
            var archived = _db.Repo.Query(
                "SELECT [Цена], [Зарегистрировано] FROM [Архив цен] WHERE [Название] = 'Стол'", Array.Empty<object?>()).Rows;
            Assert.Equal(1, archived.Count);
            Assert.Equal(1500m, Convert.ToDecimal(archived[0][0]));
            Assert.Equal(tableMoment, Convert.ToDateTime(archived[0][1]));

            // Ошибочная цена – отказ, ничего не записано.
            fields.Single(f => f.Name == NewNamePriceNotice.PriceField).Value = "абв";
            Assert.Equal(-1, NewNamePriceNotice.Save(_db.Repo, dialog, unpriced, new[] { (IReadOnlyList<FieldEntry>)fields }));

            // Повторная проверка – рубеж сдвинут, окна больше нет.
            NewNamePriceNotice.Check();
            Assert.Equal(1, shell.Shown);
            Assert.True(baseline <= before);
        });
    }
}
