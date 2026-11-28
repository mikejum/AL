using AL.Data;
using AL.Services;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class PriceNoticeLayoutTests : IDisposable
{
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private static readonly DateTime M = new(2026, 1, 1, 10, 0, 0);
    private readonly TestBase _db = new();
    private readonly bool _wasForced = UserSettings.Current.ForceCostCalculation;

    public PriceNoticeLayoutTests() => _db.Repo.EnsureSelfSubjectObject();

    public void Dispose()
    {
        UserSettings.Current.ForceCostCalculation = _wasForced;
        _db.Repo.PriceRequestHandler = null;
        _db.Dispose();
    }

    private int Catalog(string name)
        => _db.Repo.FindId(PriceCatalog.OwnerTable, "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId(PriceCatalog.OwnerTable, new Dictionary<string, object?> { ["Название"] = name });

    private void Add(string name, int? qty, decimal? sum = null, double? work = null)
        => _db.Repo.AddObjectsWithMerge(_db.Me, null, M,
            new[] { new ObjectAddData(Catalog(name), M, qty, null, sum, WorkTime: work) }, NoValues, NoValues);

    [Fact]
    public void Цена_в_единице_основной_валюты()
    {
        var rub = new MeasureUnit(1, Measures.Sum, "Рубли", "рубли", 1d, true);
        var kop = new MeasureUnit(2, Measures.Sum, "Рубли", "копейки", 0.01d, false);
        var name = new MissingPrice(77, "Доска", false, false, true, null, M);
        var request = new PriceRequest(new[] { name }, new[] { "Рубли" }, "Рубли", new[] { rub, kop });
        var fields = AL.ViewModels.NewNamePriceNotice.RequestFields(name, request.Currencies, request.MainCurrencyUnits);
        var price = fields.Single(f => f.Name == AL.ViewModels.NewNamePriceNotice.PriceField);
        Assert.Equal(new[] { rub, kop }, price.TimeUnits);
        Assert.Equal(rub, price.TimeUnit);
        price.TimeUnit = kop; // явный выбор сохраняет перевод копеек в рубли
        price.Value = "45000";
        var answers = AL.ViewModels.NewNamePriceNotice.ReadAnswers(new MainHost.DialogStub(), request, new[] { fields });
        Assert.Equal(450m, Assert.Single(answers!).Price);
    }

    [Fact]
    public void Тест297_столбец_Цена_в_полтора_раза_шире()
        => UiThread.Run(() =>
        {
            var rub = new MeasureUnit(1, Measures.Sum, "Рубли", "рубли", 1d, true);
            var name = new MissingPrice(77, "Кабачок 2", false, false, true, null, M);
            var fields = AL.ViewModels.NewNamePriceNotice.RequestFields(name, new[] { "Рубли" }, new[] { rub });
            var grid = new System.Windows.Controls.DataGrid();
            AL.Views.FieldTable.SetFields(grid, fields);
            var price = grid.Columns.Single(c => c.Header?.ToString() == AL.Services.Lang.Field(AL.ViewModels.NewNamePriceNotice.PriceField));
            var currency = grid.Columns.Single(c => c.Header?.ToString() == AL.Services.Lang.Field(AL.ViewModels.NewNamePriceNotice.CurrencyField));
            Assert.Equal(currency.Width.Value * AL.Views.FieldTable.ComboWidthFactor, price.Width.Value, 3);

            var money = new MissingPrice(78, "Евро", true, true, true, null, M);
            var grid2 = new System.Windows.Controls.DataGrid();
            AL.Views.FieldTable.SetFields(grid2, AL.ViewModels.NewNamePriceNotice.RequestFields(money, new[] { "Рубли", "Евро" }, new[] { rub }));
            var currency2 = grid2.Columns.Single(c => c.Header?.ToString() == AL.Services.Lang.Field(AL.ViewModels.NewNamePriceNotice.CurrencyField));
            Assert.Equal(currency.Width.Value * AL.Views.FieldTable.ComboWidthFactor, currency2.Width.Value, 3);   // словарь – комбобокс
        });

    /// <summary>
    /// ТЕСТ 469 (решение пользователя, 24.10.2026: внизу окна пояснения незаметны): строка состояния окна цены – сразу под строками
    /// таблицы, и в «Форме», и в «Таблице»; не у нижнего края окна.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Тест469_пояснения_сразу_под_строками(bool table)
        => UiThread.Run(() =>
        {
            var fields = new List<AL.ViewModels.FieldEntry> { new() { Name = "Название", Value = "Доска", IsReadOnly = true }, new() { Name = "Цена" } };
            var panel = new AL.Views.TabbedAddPanel(new MainHost.ShellStub(), new MainHost.DialogStub(), AL.ViewModels.NewNamePriceNotice.Title,
                new List<AL.Views.ObjectTab> { new(fields, null, "Запись № 1") }, () => fields, "Название", operationFields: null,
                commit: (_, _) => true, hideTabs: true, allowRecordAddRemove: false, tableView: table);
            panel.SetStatus(AL.ViewModels.NewNamePriceNotice.StatusFor(anyMoney: true));
            var win = new System.Windows.Window { Content = panel, Width = 1200, Height = 800, ShowInTaskbar = false,
                WindowStyle = System.Windows.WindowStyle.None };
            win.Show();
            try
            {
                for (var i = 0; i < 6; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                var bar = (System.Windows.Controls.StackPanel)panel.FindName("StatusBar");
                var grid = (System.Windows.Controls.DataGrid)panel.FindName(table ? "RecordTable" : "RecordGrid");
                Assert.True(grid.IsVisible);
                Assert.True(bar.IsVisible);
                var gridBottom = grid.TranslatePoint(new System.Windows.Point(0, grid.ActualHeight), panel).Y;
                var barTop = bar.TranslatePoint(new System.Windows.Point(0, 0), panel).Y;
                Assert.InRange(barTop - gridBottom, 0, 12);                         // сразу под строками
                Assert.True(barTop < panel.ActualHeight / 2, $"надпись на {barTop} из {panel.ActualHeight}");
            }
            finally
            {
                win.Close();
            }
        });

    /// <summary>
    /// ТЕСТ 464 (проверка пользователя, 23.10.2026: нет ли той же ошибки у «* – для денег…»): новое денежное название в окне цены
    /// (транзакция действия) приходит денежным – первая надпись мигает, когда окно видно (общий механизм с тестом 463).
    /// </summary>
    [Fact]
    public void Тест464_деньги_в_окне_цены_первая_надпись()
    {
        UserSettings.Current.ForceCostCalculation = true;
        PriceRequest? seen = null;
        _db.Repo.PriceRequestHandler = request =>
        {
            seen = request;
            return request.Names.Select(n => new PriceAnswer(n.CatalogId, n.IsMoney ? "Доллары" : null, 90m)).ToList();
        };
        Add("Доллар", null, sum: 100m);
        var name = Assert.Single(seen!.Names);
        Assert.Equal(("Доллар", true), (name.Name, name.IsMoney));
        Assert.Equal(new[] { true }, AL.ViewModels.NewNamePriceNotice
            .StatusFor(seen.Names.Any(n => n.IsMoney)).Select(p => p.Flash).ToArray());

        UiThread.Run(() =>
        {
            var fields = new List<AL.ViewModels.FieldEntry> { new() { Name = "Название", Value = "Доллар", IsReadOnly = true }, new() { Name = "Цена" } };
            var panel = new AL.Views.TabbedAddPanel(new MainHost.ShellStub(), new MainHost.DialogStub(), AL.ViewModels.NewNamePriceNotice.Title,
                new List<AL.Views.ObjectTab> { new(fields, null, "Запись № 1") }, () => fields, "Название", operationFields: null,
                commit: (_, _) => true, hideTabs: true, allowRecordAddRemove: false);
            panel.SetStatus(AL.ViewModels.NewNamePriceNotice.StatusFor(anyMoney: true));
            var host = new System.Windows.Controls.Border { Child = panel, Visibility = System.Windows.Visibility.Collapsed };
            var win = new System.Windows.Window { Content = host, Width = 1200, Height = 700, ShowInTaskbar = false,
                WindowStyle = System.Windows.WindowStyle.None };
            win.Show();
            try
            {
                for (var i = 0; i < 5; i++) { UiThread.DoEvents(); }
                Assert.False(panel.StatusFlashed);
                host.Visibility = System.Windows.Visibility.Visible;
                var bar = (System.Windows.Controls.StackPanel)panel.FindName("StatusBar");
                var money = (System.Windows.Controls.Border)((System.Windows.Controls.Grid)bar.Children[0]).Children[0];
                var lit = 0d;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                while (watch.ElapsedMilliseconds < 900)
                {
                    UiThread.DoEvents();
                    lit = Math.Max(lit, money.Opacity);
                    System.Threading.Thread.Sleep(15);
                }

                Assert.True(panel.StatusFlashed);
                Assert.True(lit > 0.5);
            }
            finally
            {
                win.Close();
            }
        });
    }
}
