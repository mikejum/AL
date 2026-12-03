using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 162 (решения пользователя, 06.10.2026): «ЦЕНА И КОЭФФИЦИЕНТЫ» – служебные поля, связанные с измерителями, отдельным
/// деревом (кнопка «Дерево» в «Единицах измерения»).
/// а) «Свойства объектов»: валюта и коэффициенты не показаны; с 02.12.2026 цена — служебная ветвь под названием;
///    в таблице нет «Валюты», «Цены», коэффициентов;
/// б), ж), з) – проверки дерева «Цен и коэффициентов» – удалены вместе с деревом (решение пользователя, 07.10.2026);
/// в) таблица «Цены и коэффициенты»: ни добавить, ни удалить; «Название» заперто; столбцы – название и служебные поля;
/// г) отчёт: вкладки «Цены и коэффициенты» и «Служебные» (с 07.10.2026 вместо «Служебного»), без «Названия»; из «Объектов» служебные ушли;
/// д) валюта переименована или удалена в словаре – её единицы следуют за ней;
/// е) «Цены и коэффициенты» – свой пункт «Настройки» (5-й; решение пользователя, 06.10.2026): кнопки «Дерево» в «Единицах
/// измерения» больше нет, «Посмотреть цену» ведёт на этот пункт; с 07.10.2026 пункт – сама таблица, без дерева;
/// и) в таблице, форме и окне записи «Цен и коэффициентов» – значки «Фт», «Сч», «Вщ» (для вида, заперты).
/// </summary>
[Collection("Настройки программы")]
public sealed class PriceFactorsTreeTests : IDisposable
{
    private const string Objects = "Справочник объектов";
    private const string UserField = "Сорт";

    private readonly TestBase _db = new();
    private readonly MainHost.DialogStub _dialog = new();
    private readonly string _mainCurrency = UserSettings.Current.MainCurrency;

    public PriceFactorsTreeTests()
    {
        UserSettings.Current.MainCurrency = "Рубли";
        _db.Repo.EnsureFactorColumns();
        _db.Repo.AddTextColumn(new ReferenceTableOptions { TableName = Objects, IdColumn = "ID", UniqueColumn = UserField }, UserField);
        _db.Repo.InsertReturningId(Objects, new Dictionary<string, object?> { ["Название"] = "Доллар" });
        _db.Repo.SetObjectCurrency("Доллар", "Доллары");
    }

    public void Dispose()
    {
        UserSettings.Current.MainCurrency = _mainCurrency;
        _db.Dispose();
    }

    private ReferenceNavViewModel Tree(ObjectFieldsScope scope)
    {
        var tree = new ReferenceNavViewModel(_db.Repo, _dialog, new MainHost.ShellStub(), Objects, Objects, () => null!)
        {
            ObjectScope = scope
        };
        tree.Load();
        return tree;
    }

    private static List<string> RootNames(ReferenceNavViewModel tree)
        => tree.Roots.Single().Children.Select(c => c.Name).ToList();

    private static readonly string[] Traits =
        { ObjectTraits.Format, ObjectTraits.Structure, ObjectTraits.Matter, ObjectPlanned.ShortName, ObjectReserve.ShortName };

    private static IEnumerable<string> ServiceColumns()
        => new[] { PriceCatalog.Currency, PriceCatalog.Price }.Concat(Factors.All.Select(f => f.Column));

    private ObjectsRefViewModel Catalog(bool price)
    {
        var vm = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, _dialog,
            new MainHost.ShellStub());
        if (price)
        {
            vm = vm.CreatePriceView();
        }

        vm.Load();
        return vm;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Панель_справочника_показывает_доступные_фильтры_без_перекрытия(bool price)
        => UiThread.Run(() =>
        {
            var vm = Catalog(price);
            var view = new AL.Views.ReferenceTableView { DataContext = vm };
            var window = new System.Windows.Window { Content = view, Width = 1200, Height = 700,
                Left = -20000, Top = -20000, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual,
                ShowInTaskbar = false };
            window.Show();
            try
            {
                foreach (var width in new[] { 1000d, 1400d })
                {
                    window.Width = width;
                    window.UpdateLayout();
                    UiThread.DoEvents();
                    var search = UiThread.Find<System.Windows.Controls.TextBox>(view).Single(b =>
                        System.Windows.Data.BindingOperations.GetBinding(b, System.Windows.Controls.TextBox.TextProperty)?.Path?.Path == "SearchText");
                    var filter = UiThread.Find<System.Windows.Controls.ComboBox>(view).Single(b =>
                        ReferenceEquals(b.ItemsSource, vm.ObjectTypeChoices));
                    Assert.True(filter.IsEnabled);
                    filter.SelectedValue = Measures.SubjectCode;
                    Assert.Equal(Measures.SubjectCode, vm.FilterObjectType);
                    filter.SelectedValue = null;
                    Assert.Null(vm.FilterObjectType);
                    var article = UiThread.Find<System.Windows.Controls.ComboBox>(view).Single(b =>
                        ReferenceEquals(b.ItemsSource, vm.ArticleChoices));
                    Assert.Equal(!price, article.IsVisible);
                    var articleLabel = UiThread.Find<System.Windows.Controls.TextBlock>(view).Single(b => b.Text == "Сб:");
                    Assert.Equal(!price, articleLabel.IsVisible);
                    Assert.True(search.ActualWidth > 100);
                    Assert.True(filter.TranslatePoint(new System.Windows.Point(filter.ActualWidth, 0), view).X
                        <= search.TranslatePoint(new System.Windows.Point(0, 0), view).X);
                }
            }
            finally { window.Close(); }
        });

    [Fact]
    public void Цены_позволяют_менять_Фт_и_возвращают_начальный_фильтр_при_сбросе()
        => UiThread.Run(() =>
        {
            var vm = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions),
                _db.Repo, _dialog, new MainHost.ShellStub()).CreatePriceView();
            var subject = Convert.ToInt32(_db.Repo.InsertReturningId(Objects,
                new Dictionary<string, object?> { ["Название"] = "Субъект для фильтра цен" }));
            _db.Repo.SetObjectTraitsIfUnknown(subject, new ObjectTraitValues(ObjectTraits.SubjectFormat, 1, 1));
            vm.Load();
            bool HasSubject() => vm.View!.Cast<System.Data.DataRowView>().Any(r => Convert.ToInt32(r["ID"]) == subject);
            Assert.True(vm.ShowTraitTools);
            Assert.True(vm.ObjectTypeFilterEnabled);
            Assert.Equal(Measures.ExceptSubjectCode, vm.FilterObjectType);
            Assert.False(HasSubject());
            vm.FilterObjectType = Measures.SubjectCode;
            Assert.Equal(Measures.SubjectCode, vm.FilterObjectType);
            Assert.True(HasSubject());
            Assert.All(vm.View!.Cast<System.Data.DataRowView>(), r => Assert.Equal(Measures.SubjectCode, Convert.ToInt32(r[ObjectsRefViewModel.TraitType])));
            vm.FilterObjectType = null;
            Assert.Null(vm.FilterObjectType);
            Assert.True(HasSubject());
            vm.ResetFiltersCommand.Execute(null);
            Assert.Equal(Measures.ExceptSubjectCode, vm.FilterObjectType);
            Assert.False(HasSubject());
        });

    [Fact]
    public void а_Свойства_объектов_без_служебных_полей()
    {
        var tree = Tree(ObjectFieldsScope.Regular);
        var names = RootNames(tree);
        // «Статья баланса» (ObjectUsage) – служебная ветвь сразу под «Разделом баланса» (решение пользователя, 10.10.2026).
        // «Место хранения» – ветка сразу под «Названием» (решение пользователя, 11.10.2026). Ветви «Контрагент» нет (19.10.2026): вместо неё в общем дереве – раздел «Контрагенты» под «Статьёй баланса».
        Assert.Equal(new[] { "Название", ObjectStorage.DefaultColumn, ObjectKind.Field, ObjectUsage.Field,
            Labor.SpentShort, Labor.ConsumedShort, UserField }, names);
        Assert.Contains(tree.Roots.Single().Children.Single(n => n.Name == "Название").Children,
            n => n.Name == PriceCatalog.Price);

        var table = Catalog(price: false);
        var columns = table.ValueColumns();
        Assert.Contains(UserField, columns);
        Assert.All(ServiceColumns(), c => Assert.DoesNotContain(c, columns));
        Assert.True(table.CanAddRecords);
        Assert.True(table.CanDeleteRecords);
        Assert.False(table.ShowRevalue);
        Assert.False(table.ShowPriceArchiveButton);
    }

    [Fact]
    public void в_Таблица_только_правится_Название_заперто()
    {
        var table = Catalog(price: true);
        Assert.False(table.CanAddRecords);
        Assert.False(table.CanDeleteRecords);
        Assert.True(table.CanEditRecords);
        Assert.True(table.ShowRevalue);
        Assert.True(table.ShowPriceArchiveButton);
        Assert.True(table.ShowTraitTools);

        var columns = table.ValueColumns();
        Assert.DoesNotContain(UserField, columns);
        Assert.All(ServiceColumns(), c => Assert.Contains(c, columns));

        var row = table.View!.Cast<System.Data.DataRowView>().Single(r => (string)r["Название"] == "Доллар");
        var fields = table.BuildFields(row);
        Assert.True(fields.Single(f => f.Name == "Название").IsReadOnly);
        Assert.False(fields.Single(f => f.Name == PriceCatalog.Price).IsReadOnly);
        Assert.All(ObjectTraitFields.Of(fields)!.All, f => Assert.True(f.IsReadOnly)); // значки – для вида (07.10.2026)

        // Правка цены записывается, как прежде в «Свойствах объектов».
        fields.Single(f => f.Name == PriceCatalog.Price).Value = "90";
        Assert.True(table.SaveRecord(row, fields), string.Join(" | ", _dialog.Messages));
        Assert.Equal(90m, _db.Repo.GetCatalogPrices()["Доллар"]);
    }

    /// <summary>
    /// г) ОТЧЁТ – ДВЕ ВКЛАДКИ ВМЕСТО «СЛУЖЕБНОГО» (решение пользователя, 07.10.2026): «Цены и коэффициенты» – «Валюта», «Цена»,
    /// коэффициенты; «Служебные» – «Фт…Рз»; «Названия» на обеих нет (таблицы здесь нет). Категория выбранного – прежняя («Объект»).
    /// </summary>
    [Fact]
    public void г_Отчёт_вкладки_Цены_и_Служебные()
        => UiThread.Run(() =>
        {
            var setup = new BalanceReportSetupViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, _dialog,
                new MainHost.ShellStub());
            setup.Page = 2;
            Assert.DoesNotContain(setup.Trees, t => t.Header == "Служебное");
            var objects = setup.Trees.Single(t => t.Header == "Объекты");
            var prices = setup.Trees.Single(t => t.Header == "Коэффициенты");
            var traits = setup.Trees.Single(t => t.Header == "Служебные");
            Assert.Equal(setup.Trees.IndexOf(objects) + 1, setup.Trees.IndexOf(prices));
            Assert.Equal(setup.Trees.IndexOf(prices) + 1, setup.Trees.IndexOf(traits));

            var objectNames = RootNames(objects.Nav);
            Assert.Contains("Название", objectNames);
            Assert.Contains(ObjectKind.Field, objectNames);
            Assert.All(ServiceColumns().Concat(Traits), c => Assert.DoesNotContain(c, objectNames));

            Assert.Equal(ServiceColumns().ToList(), RootNames(prices.Nav));
            Assert.Equal(Traits.ToList(), RootNames(traits.Nav));

            // «Цена» и признак – выбираются, категория прежняя («Объект»): сохранённые отчёты не меняются.
            setup.Chosen.Clear();
            setup.ActiveTree = prices;
            prices.Nav.Selected = prices.Nav.Roots.Single().Children.First(c => c.Name == PriceCatalog.Price);
            setup.AddCharacteristicCommand.Execute(null);
            setup.ActiveTree = traits;
            traits.Nav.Selected = traits.Nav.Roots.Single().Children.First(c => c.Name == Traits.First());
            setup.AddCharacteristicCommand.Execute(null);
            Assert.Equal(new[] { PriceCatalog.Price, Traits.First() }, setup.Chosen.Select(c => c.Name).ToArray());
            Assert.All(setup.Chosen, c => Assert.StartsWith("Объект", c.Category));
        });

    [Fact]
    public void д_Словарь_валют_ведёт_за_собой_единицы()
    {
        _db.Repo.AddCurrencyToDictionary("Рубли");
        var dollars = _db.Repo.GetMeasureUnits().Single(u => u.Measure.IsMoney && u.Currency == "Доллары" && u.IsBase);
        var cent = _db.Repo.AddMeasureUnit(Measures.Sum, "Доллары", "центы", 0.01);

        _db.Repo.RenameCurrency("Доллары", "Доллары США");
        var money = _db.Repo.GetMeasureUnits().Where(u => u.Measure.IsMoney).ToList();
        Assert.DoesNotContain(money, u => u.Currency == "Доллары");
        Assert.Equal("Доллары США", money.Single(u => u.Id == dollars.Id).Name);
        Assert.Equal("Доллары США", money.Single(u => u.Id == cent).Currency);
        Assert.Contains("Доллары США", _db.Repo.GetCurrencyDictionary());

        _db.Repo.DeleteCurrencyUnits("Доллары США");
        Assert.DoesNotContain(_db.Repo.GetMeasureUnits(), u => u.Id == dollars.Id || u.Id == cent);
    }

    [Fact]
    public void е_Пункт_меню_Цены_и_коэффициенты()
        => UiThread.Run(() =>
        {
            using var host = new MainHost(_db);
            var main = host.Main;
            var settings = main.Nodes.OfType<SettingsViewModel>().Single();
            // С 07.10.2026 – сама таблица, дерева нет (решение пользователя). Тест 512 (28.10.2026): «Коэффициенты» и «Умолчания» –
            // не пункты меню: кнопки справа внизу таблицы «Свойства объектов» и дерева «Свойства», в меню подсвечен «1. Свойства».
            Assert.DoesNotContain(settings.PriceObjects, settings.Children);
            Assert.DoesNotContain(settings.Defaults, settings.Children);
            Assert.Same(settings.Properties, settings.PriceObjects.MenuOwner);
            Assert.Same(settings.Properties, settings.Defaults.MenuOwner);
            Assert.Equal("2. Единицы измерения", settings.Children[1].MenuTitle);
            Assert.True(settings.Objects.ShowFactorsButton);
            Assert.False(settings.PriceObjects.ShowFactorsButton);
            Assert.True(settings.Properties.Sections[0].ShowDefaultsButton);
            settings.Objects.OpenFactors!();
            Assert.Same(settings.PriceObjects, main.SelectedContent);
            Assert.True(settings.Properties.IsSelected);
            settings.Properties.Sections[0].OpenDefaults();
            Assert.Same(settings.Defaults, main.SelectedContent);
            Assert.True(settings.Properties.IsSelected);
            // «Назад» обоих окон – в предыдущее окно (28.10.2026).
            Assert.True(settings.PriceObjects.ShowBackButton);
            settings.Defaults.BackCommand.Execute(null);
            Assert.Same(settings.PriceObjects, main.SelectedContent);
            main.Navigate(settings.Properties);
            settings.Objects.OpenFactors!();
            settings.PriceObjects.BackCommand.Execute(null);
            Assert.Same(settings.Properties, main.SelectedContent);
            Assert.False(settings.PriceObjects.HasTree);
            Assert.False(settings.PriceObjects.ShowTreeButton);
            Assert.False(settings.PriceObjects.ShowFieldsButton);

            var units = new MeasureUnitsPanel(_db.Repo, new MainHost.ShellStub(), _dialog, page: true);
            Assert.Null(units.FindName("TreeButton"));

            main.OpenObjectPrice("Доллар");
            Assert.Same(settings.PriceObjects, main.SelectedContent);
            Assert.Equal("Доллар", settings.PriceObjects.SelectedRow?["Название"]);
            Assert.True(settings.PriceObjects.FocusSelectedOnShow);

            main.OpenObjectCurrency("Доллар", edit: true);
            Assert.Same(settings.PriceObjects, main.SelectedContent);
            Assert.True(settings.PriceObjects.EditSelectedOnShow);
            Assert.Equal(PriceCatalog.Currency, settings.PriceObjects.EditFieldOnShow);
        });

    /// <summary>
    /// и) ТАБЛИЦА «ЦЕНЫ И КОЭФФИЦИЕНТЫ» – ЗНАЧКИ «Фт», «Сч», «Вщ» для вида (решение пользователя, 07.10.2026), как в «Свойствах
    /// объектов»; в форме записи их нет – правятся они там.
    /// </summary>
    [Fact]
    public void и_Таблица_со_значками_Фт_Сч_Вщ()
        => UiThread.Run(() =>
        {
            var vm = Catalog(price: true);
            vm.IsFormMode = false;
            var view = new ReferenceTableView { DataContext = vm };
            var window = new System.Windows.Window { Content = view, Width = 1400, Height = 800, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var grid = (System.Windows.Controls.DataGrid)view.FindName("Grid");
                var headers = grid.Columns.Select(c => Lang.Ru(c.Header as string)).ToList();
                Assert.Equal(new[] { "Фт", "Сч", "Вщ" }, headers.Take(3).ToList());
                Assert.Contains(PriceCatalog.Price, headers);

                // Форма – те же значки, только для вида (решение пользователя, 07.10.2026); и окно записи – тоже, запертые.
                vm.IsFormMode = true;
                vm.SelectedRow = vm.View!.Cast<System.Data.DataRowView>().Single(r => (string)r["Название"] == "Доллар");
                UiThread.DoEvents();
                var traits = ObjectTraitFields.Of(vm.CurrentFields);
                Assert.NotNull(traits);
                Assert.All(traits!.All, f => Assert.True(f.IsReadOnly));
                Assert.Equal(new[] { "Фт", "Сч", "Вщ" }, vm.CurrentFields.Take(3).Select(f => Lang.Ru(f.Name)).ToList());
                Assert.All(ObjectTraitFields.Of(vm.BuildFields(vm.SelectedRow))!.All, f => Assert.True(f.IsReadOnly));
            }
            finally
            {
                window.Close();
            }
        });

    /// <summary>
    /// к) «ВАЛЮТА» – ТОЛЬКО У ДЕНЕЖНЫХ (решение пользователя, 07.10.2026): у денежного названия поле открыто, у прочих
    /// (и у названия без объектов – формат не определён) – заперто: и в окне записи, и в форме.
    /// </summary>
    [Fact]
    public void к_Валюта_только_у_денежных()
    {
        _db.Repo.InsertReturningId(Objects, new Dictionary<string, object?> { ["Название"] = "Гвоздь" });
        _db.Repo.InsertReturningId(Objects, new Dictionary<string, object?> { ["Название"] = "Мешок" });
        var nail = Convert.ToInt32(_db.Repo.FindId(Objects, "Название", "Гвоздь"));
        _db.Repo.SetObjectTraitsIfUnknown(nail, new ObjectTraitValues(1, 1, 1));   // штучный

        var table = Catalog(price: true);
        System.Data.DataRowView RowOf(string name) => table.View!.Cast<System.Data.DataRowView>().Single(r => (string)r["Название"] == name);
        bool CurrencyReadOnly(string name) => table.BuildFields(RowOf(name)).Single(f => f.Name == PriceCatalog.Currency).IsReadOnly;

        Assert.False(CurrencyReadOnly("Доллар"));   // денежный
        Assert.True(CurrencyReadOnly("Гвоздь"));    // штучный
        Assert.True(CurrencyReadOnly("Мешок"));     // формат не определён

        // Форма – то же правило.
        table.IsFormMode = true;
        table.SelectedRow = RowOf("Гвоздь");
        Assert.True(table.CurrentFields.Single(f => f.Name == PriceCatalog.Currency).IsReadOnly);
        table.SelectedRow = RowOf("Доллар");
        Assert.False(table.CurrentFields.Single(f => f.Name == PriceCatalog.Currency).IsReadOnly);
        table.IsFormMode = false;
    }
}
