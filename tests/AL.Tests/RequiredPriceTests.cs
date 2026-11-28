using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 198 (в ветке – 193; решение пользователя, 09.10.2026): при «Принудительном расчёте трудовой стоимости» цена нового названия (у нового
/// денежного – и валюта) обязательна и пишется ТОЙ ЖЕ ТРАНЗАКЦИЕЙ, что действие; не указана – действие не записано.
/// а) цена – в справочнике и «Архиве цен», объекты записаны; б) отказ – ни названия, ни объектов; в) денежный – валюта, у
/// неосновной – цена, у основной – без цены; г) флажок снят – не спрашивается; д) окно проверяет ввод.
/// </summary>
[Collection("Настройки программы")]
public sealed class RequiredPriceTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly bool _forceWas = UserSettings.Current.ForceCostCalculation;
    private readonly string _mainWas = UserSettings.Current.MainCurrency;
    private readonly List<PriceRequest> _requests = new();
    private Func<PriceRequest, IReadOnlyList<PriceAnswer>?> _answer = _ => null;

    public RequiredPriceTests()
    {
        UserSettings.Current.ForceCostCalculation = true;
        UserSettings.Current.MainCurrency = "Рубли";
        _db.Repo.PriceRequestHandler = r => { _requests.Add(r); return _answer(r); };
    }

    public void Dispose()
    {
        _db.Repo.PriceRequestHandler = null;
        UserSettings.Current.ForceCostCalculation = _forceWas;
        UserSettings.Current.MainCurrency = _mainWas;
        _db.Dispose();
    }

    private sealed class Dialog : IDialogService
    {
        public List<string> Messages { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private void AddNew(string name, int? qty, decimal? sum)
    {
        var n = DateTime.Now.AddMinutes(-5);
        var m = new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, n.Second);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m,
            new[] { new ObjectAddData(new NewCatalogRef(0), m, qty, null, sum) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>(),
            new CatalogNames(new IReadOnlyDictionary<string, object?>[] { new Dictionary<string, object?> { ["Название"] = name } },
                Array.Empty<(object, IReadOnlyDictionary<string, object?>)>()));
    }

    private object? Scalar(string sql, params object[] args)
    {
        using var conn = new OleDbConnection(_db.ConnectionString);
        conn.Open();
        using var cmd = new OleDbCommand(sql, conn);
        foreach (var a in args)
        {
            cmd.Parameters.AddWithValue("?", a);
        }

        var v = cmd.ExecuteScalar();
        return v is DBNull ? null : v;
    }

    private int Objects(string name) => Convert.ToInt32(Scalar(
        "SELECT COUNT(*) FROM [Объекты] AS o INNER JOIN [Справочник объектов] AS s ON o.[Объект] = s.[ID] WHERE s.[Название] = ?", name));

    [Fact]
    public void Inline_price_is_written_without_another_dialog_and_unchanged_price_is_not_duplicated()
    {
        var moment = DateTime.Now.AddMinutes(-5);
        moment = moment.AddTicks(-(moment.Ticks % TimeSpan.TicksPerSecond));
        _db.Repo.StageActionPrice("Груша", 12m, null, moment);
        AddNew("Груша", 3, null);
        _db.Repo.DiscardStaged();
        Assert.Empty(_requests);
        Assert.Equal(12m, _db.Repo.GetCatalogPrices()["Груша"]);
        var id = _db.Repo.FindId("Справочник объектов", "Название", "Груша")!;
        void AddAtPrice(decimal price)
        {
            _db.Repo.StageActionPrice("Груша", price, null, moment.AddMinutes(1));
            _db.Repo.AddObjectsWithMerge(_db.Me, null, moment.AddMinutes(1),
                new[] { new ObjectAddData(id, moment.AddMinutes(1), 1, null, null) },
                Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
            _db.Repo.DiscardStaged();
        }
        AddAtPrice(12m);
        Assert.Equal(1, Convert.ToInt32(Scalar("SELECT COUNT(*) FROM [Архив цен] WHERE [Название] = 'Груша'")));
        AddAtPrice(18m);
        Assert.Equal(18m, _db.Repo.GetCatalogPrices()["Груша"]);
        Assert.Equal(2, Convert.ToInt32(Scalar("SELECT COUNT(*) FROM [Архив цен] WHERE [Название] = 'Груша'")));
    }

    [Fact]
    public void Inline_currency_and_price_are_rolled_back_with_the_action()
    {
        _db.Repo.StageActionPrice("Евро", 90m, "EUR", DateTime.Now);
        // Второе название без цены заставляет откатить всю операцию.
        _db.Repo.StageActionPrice("Отсутствующее название", 1m, null, DateTime.Now);
        Assert.ThrowsAny<Exception>(() => AddNew("Евро", 0, 10m));
        _db.Repo.DiscardStaged();
        Assert.Null(_db.Repo.FindId("Справочник объектов", "Название", "Евро"));
        Assert.Equal(0, Convert.ToInt32(Scalar("SELECT COUNT(*) FROM [Архив цен] WHERE [Название] = 'Евро'")));
    }

    [Fact]
    public void а_Цена_в_той_же_транзакции()
    {
        _answer = r => r.Names.Select(n => new PriceAnswer(n.CatalogId, null, 15m)).ToList();
        AddNew("Груша", 3, null);

        var request = Assert.Single(_requests);
        var name = Assert.Single(request.Names);
        Assert.Equal(("Груша", false, true, false), (name.Name, name.IsMoney, name.NeedsPrice, name.NeedsCurrency));
        Assert.Equal(15m, Convert.ToDecimal(Scalar("SELECT [Цена] FROM [Справочник объектов] WHERE [Название] = ?", "Груша")));
        Assert.Equal(1, Convert.ToInt32(Scalar("SELECT COUNT(*) FROM [Архив цен] WHERE [Название] = ?", "Груша")));
        Assert.Equal(1, Objects("Груша"));

        // Второе добавление того же названия – цена есть, не спрашивается.
        _requests.Clear();
        var reference = Convert.ToInt32(_db.Repo.FindId("Справочник объектов", "Название", "Груша"));
        var m = DateTime.Now.AddMinutes(-4);
        m = new DateTime(m.Year, m.Month, m.Day, m.Hour, m.Minute, m.Second);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(reference, m, 1, null, null) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
        Assert.Empty(_requests);

        // Название, заведённое раньше без объектов («Свойства объектов»), – первые объекты появились сейчас: спрашивается.
        var early = Convert.ToInt32(_db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Айва" }));
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m, new[] { new ObjectAddData(early, m, 1, null, null) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
        Assert.Equal("Айва", Assert.Single(Assert.Single(_requests).Names).Name);
        Assert.Equal(15m, Convert.ToDecimal(Scalar("SELECT [Цена] FROM [Справочник объектов] WHERE [Название] = ?", "Айва")));
    }

    [Fact]
    public void б_Отказ_откатывает_действие()
    {
        _answer = _ => null;
        Assert.Throws<MissingPriceException>(() => AddNew("Слива", 2, null));
        Assert.Single(_requests);
        Assert.Null(Scalar("SELECT [ID] FROM [Справочник объектов] WHERE [Название] = ?", "Слива"));
        Assert.Equal(0, Objects("Слива"));
    }

    [Fact]
    public void в_Денежный_валюта_и_курс()
    {
        // Неосновная валюта – цена (курс) обязательна.
        _answer = r => r.Names.Select(n => new PriceAnswer(n.CatalogId, "Евро", 100m)).ToList();
        AddNew("Евро наличные", null, 50m);
        var name = Assert.Single(Assert.Single(_requests).Names);
        Assert.Equal((true, true, false), (name.IsMoney, name.NeedsCurrency, name.NeedsPrice));
        Assert.Equal("Евро", Scalar("SELECT [Валюта] FROM [Справочник объектов] WHERE [Название] = ?", "Евро наличные"));
        Assert.Equal(100m, Convert.ToDecimal(Scalar("SELECT [Цена] FROM [Справочник объектов] WHERE [Название] = ?", "Евро наличные")));

        // Неосновная без цены – отказ, действие не записано.
        _answer = r => r.Names.Select(n => new PriceAnswer(n.CatalogId, "Доллары", null)).ToList();
        Assert.Throws<MissingPriceException>(() => AddNew("Доллары наличные", null, 10m));
        Assert.Equal(0, Objects("Доллары наличные"));

        // Основная валюта – цены не нужно.
        _answer = r => r.Names.Select(n => new PriceAnswer(n.CatalogId, "Рубли", null)).ToList();
        AddNew("Рубли наличные", null, 500m);
        Assert.Equal("Рубли", Scalar("SELECT [Валюта] FROM [Справочник объектов] WHERE [Название] = ?", "Рубли наличные"));
        Assert.Null(Scalar("SELECT [Цена] FROM [Справочник объектов] WHERE [Название] = ?", "Рубли наличные"));
        Assert.Equal(1, Objects("Рубли наличные"));
    }

    [Fact]
    public void г_Без_флажка_не_спрашивается()
    {
        UserSettings.Current.ForceCostCalculation = false;
        AddNew("Вишня", 1, null);
        Assert.Empty(_requests);
        Assert.Equal(1, Objects("Вишня"));
    }

    /// <summary>
    /// «Назад» в окне цены (решение пользователя, 09.10.2026): сообщение «…вы должны ввести все необходимые данные.», действие не
    /// записано, а сообщение окна операции об отказе не показывается – пользователь в заполненном окне операции.
    /// </summary>
    [Fact]
    public void е_Назад_в_окне_цены_возвращает_в_окно_операции()
    {
        UiThread.Run(() =>
        {
            var dialog = new Dialog();
            var shell = new MainHost.ShellStub();   // окно закрыто «Назад»
            NewNamePriceNotice.Init(_db.Repo, dialog, shell);
            var request = new PriceRequest(new[] { new MissingPrice(1, "Груша", false, false, true, null, DateTime.Now) },
                new[] { "Рубли" }, "Рубли");
            Assert.Null(NewNamePriceNotice.Request(request));
            Assert.Equal(NewNamePriceNotice.DeclinedMessage, Assert.Single(dialog.Messages));

            // Отказ репозитория – с текстом, который окно операции не показывает.
            _answer = _ => null;
            var ex = Assert.Throws<MissingPriceException>(() => AddNew("Слива", 2, null));
            Assert.True(MissingPriceException.IsDeclined("Не удалось добавить объекты.\n" + ex.Message));
            var host = new CountingShell();
            var real = new DialogService(host);
            real.ShowError("Не удалось добавить объекты.\n" + ex.Message);
            real.ShowMessage(ex.Message);
            Assert.Equal(0, host.Shown);
        });
    }

    private sealed class CountingShell : IShellHost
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

    [Fact]
    public void д_Окно_проверяет_ввод()
    {
        var dialog = new Dialog();
        var names = new[]
        {
            new MissingPrice(1, "Груша", false, false, true, null, DateTime.Now),
            new MissingPrice(2, "Евро наличные", true, true, false, null, DateTime.Now),
        };
        var request = new PriceRequest(names, new[] { "Рубли", "Евро" }, "Рубли");
        List<FieldEntry>[] Records(string price1, string currency2, string price2)
        {
            var a = NewNamePriceNotice.RequestFields(names[0], request.Currencies);
            a.Single(f => f.Name == "Цена").Value = price1;
            var b = NewNamePriceNotice.RequestFields(names[1], request.Currencies);
            b.Single(f => f.Name == "Валюта").Value = currency2;
            b.Single(f => f.Name == "Цена").Value = price2;
            return new[] { a, b };
        }

        Assert.Equal("×", NewNamePriceNotice.RequestFields(names[0], request.Currencies).Single(f => f.Name == "Валюта").Value);
        Assert.Null(NewNamePriceNotice.ReadAnswers(dialog, request, Records("", "Евро", "90")));       // нет цены у груши
        Assert.Null(NewNamePriceNotice.ReadAnswers(dialog, request, Records("15", "Юани", "90")));     // валюты нет в списке
        Assert.Null(NewNamePriceNotice.ReadAnswers(dialog, request, Records("15", "Евро", "")));       // курс неосновной
        var ok = NewNamePriceNotice.ReadAnswers(dialog, request, Records("15", "Рубли", ""))!;         // основная – без цены
        Assert.Equal(new PriceAnswer(1, null, 15m), ok[0]);
        Assert.Equal(new PriceAnswer(2, "Рубли", null), ok[1]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Цена_в_валюте_пересчитывается_либо_возвращает_ошибку(bool knownRate)
        => UiThread.Run(() =>
        {
            var euro = _db.Repo.InsertReturningId(PriceCatalog.OwnerTable,
                new Dictionary<string, object?> { ["Название"] = "Евро" });
            if (knownRate) _db.Repo.SetNamePrice(euro, 90m, DateTime.Now.AddDays(-1));
            var dialog = new Dialog();
            var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, dialog, shell: null!);
            catalog.Load();
            var vm = new AddOperationViewModel(catalog, _db.Repo,
                new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog, new MainHost.ShellStub()) { UnitInput = true };
            var fields = vm.BuildOperationFieldsFor(null);
            fields.Single(f => f.Name == "Название").Value = "Товар с валютной ценой";
            var unit = fields.Single(f => f.Name == AddOperationViewModel.FUnit);
            unit.SelectedUnit = unit.UnitItems!.First(u => u.Unit is { IsBase: true } && u.Measure == Measures.Qty);
            fields.Single(f => f.Name == "Число").Value = "2";
            var price = fields.Single(f => f.Name == "Цена");
            price.Value = "500";
            price.TimeUnit = new MeasureUnit(-1, Measures.Sum, "Евро", "цент", 0.01, false);
            var operationFields = vm.BuildOperationLevelFields();
            vm.Labour.Field.Value = "0";
            var saved = vm.CommitObjects(new List<(IReadOnlyList<FieldEntry>, System.Data.DataRowView?)> { (fields, null) }, operationFields);
            Assert.Equal(knownRate, saved);
            if (knownRate)
                Assert.Equal(450m, _db.Repo.GetCatalogPrices()["Товар с валютной ценой"]);
            else
            {
                Assert.Empty(dialog.Messages);
                Assert.True(price.Invalid);
                Assert.Equal("500", price.Value);
                Assert.DoesNotContain("Товар с валютной ценой", _db.Repo.GetCatalogPrices().Keys);
                Assert.False(vm.CommitObjects(new List<(IReadOnlyList<FieldEntry>, System.Data.DataRowView?)> { (fields, null) }, operationFields));
                Assert.Contains("Курс «Евро» не известен. Укажите цену в основной валюте", dialog.Messages);
                Assert.DoesNotContain("Товар с валютной ценой", _db.Repo.GetCatalogPrices().Keys);
            }
        });

    [Fact]
    public void Основная_валюта_фиксирует_цену_и_единицу()
        => UiThread.Run(() =>
        {
            var dialog = new Dialog();
            var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, dialog, shell: null!);
            catalog.Load();
            var vm = new AddOperationViewModel(catalog, _db.Repo,
                new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog, new MainHost.ShellStub()) { UnitInput = true };
            var fields = vm.BuildOperationFieldsFor(null);
            var unit = fields.Single(f => f.Name == AddOperationViewModel.FUnit);
            unit.SelectedUnit = unit.UnitItems!.First(u => u.Unit is not null && u.Currency == "Рубли");
            var price = fields.Single(f => f.Name == "Курс");
            Assert.True(price.IsReadOnly);
            Assert.Equal("1", price.Value);
            Assert.Equal(unit.SelectedUnit.Unit, price.TimeUnit);
            unit.SelectedUnit = new UnitChoice(2, "евро", Measures.Sum, "Евро",
                new MeasureUnit(-1, Measures.Sum, "Евро", "евро", 1, true), "Евро");
            Assert.False(price.IsReadOnly);
            Assert.All(price.TimeUnits!, u => Assert.Equal("Рубли", u.Currency));
        });
}
