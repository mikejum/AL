using System.Windows.Controls;
using AL.Data;
using AL.Services;
using AL.Views;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 160 (задание пользователя, 04.10.2026): «Единицы измерения» – таблица и окно из «Свойств объектов».
/// а) единицы по умолчанию: все измерители перечня (новый – основная по своему имени), основная (соотношение 1) – по умолчанию; у рублей – копейки;
/// б) запрет единиц, которые база не сохранит (точность измерителя: К – целое ≥ 1, Н – 0,01, прочие – 0,0001);
/// в) добавить, изменить, удалить; основную не удалить, её соотношение – 1; повтор названия – отказ;
/// г) новая валюта получает свою основную единицу (название – сама валюта);
/// д) «Очистить базу» единицы не удаляет;
/// ж) «Добавить», режим «Число + Ед.»: два поля; з) номинал – валюта и единица; и) таблица ввода – число и список;
/// к) все форматы в «Фт» и списке; л) валюта нового названия – сама; м) «???» – окно единиц, новая валюта;
/// н) единица названия запоминается и предлагается; о) «Текущие объекты» – в единице названия, с переводами;
/// п) режим «Добавить» – по галочке на момент открытия; р) «Число + Ед.» во всех списках объектов, ширина «Ед.»;
/// с) пункт меню «6. Единицы измерения», просмотрщики – число и единица; т) «Собрать»/«Сплавить» – число и единица;
/// у) итог «Собрать»/«Сплавить» равен сумме взятого (иное – отказ) – по каждому измерителю, кроме количества;
/// ф) «Разрезать/Разделить» – число и единица в «Было» и «Станет», сопутствующие – по числу;
/// е) окно: шесть ярлыков, у «Массы» четыре единицы, основная первой; у «Номинала» – ярлык валюты.
/// </summary>
[Collection("Настройки программы")]
public sealed class MeasureUnitsTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;
    private readonly string _mainCurrency;

    public MeasureUnitsTests(ITestOutputHelper output)
    {
        _out = output;
        _mainCurrency = UserSettings.Current.MainCurrency;
        UserSettings.Current.MainCurrency = "Рубли";
    }

    public void Dispose()
    {
        UserSettings.Current.MainCurrency = _mainCurrency;
        _db.Dispose();
    }

    [Fact]
    public void а_Единицы_по_умолчанию()
    {
        var units = _db.Repo.GetMeasureUnits();
        foreach (var u in units)
        {
            _out.WriteLine($"{u.Measure.Field} {u.Currency}: {u.Name} = {u.Ratio}{(u.IsBase ? " (основная)" : "")}");
        }

        void Has(Measure m, string name, double ratio, bool isBase = false, string currency = "")
        {
            var u = units.Single(x => x.Measure == m && x.Currency == currency && x.Name == name);
            Assert.Equal(ratio, u.Ratio, 10);
            Assert.Equal(isBase, u.IsBase);
        }

        Has(Measures.Qty, "штуки", 1, true);
        Has(Measures.Mass, "килограмм", 1, true);
        Has(Measures.Mass, "тонна", 1000);
        Has(Measures.Mass, "центнер", 100);
        Has(Measures.Mass, "грамм", 0.001);
        Has(Measures.Sum, "Рубли", 1, true, "Рубли");
        Has(Measures.Sum, "копейки", 0.01, false, "Рубли");
        Has(Measures.Volume, "литр", 1, true);
        Has(Measures.Volume, "куб. метр", 1000);
        Has(Measures.Volume, "миллилитр", 0.001);
        Has(Measures.Length, "метр", 1, true);
        Has(Measures.Length, "сантиметр", 0.01);
        Has(Measures.Length, "километр", 1000);
        Has(Measures.Area, "кв. метр", 1, true);
        Has(Measures.Area, "кв. сантиметр", 0.0001);
        Has(Measures.Area, "гектар", 10000);

        // Повторное чтение не заводит единицы второй раз.
        Assert.Equal(units.Count, _db.Repo.GetMeasureUnits().Count);
    }

    [Fact]
    public void б_Единицу_которую_база_не_сохранит_не_принимаем()
    {
        Assert.Null(MeasureUnits.RatioError(Measures.Mass, 0.0001, "килограмм"));
        Assert.Null(MeasureUnits.RatioError(Measures.Mass, 0.0015, "килограмм"));
        Assert.NotNull(MeasureUnits.RatioError(Measures.Mass, 0.000001, "килограмм")); // миллиграмм
        Assert.NotNull(MeasureUnits.RatioError(Measures.Mass, 0.00015, "килограмм"));
        Assert.Null(MeasureUnits.RatioError(Measures.Qty, 12, "штуки"));
        Assert.NotNull(MeasureUnits.RatioError(Measures.Qty, 0.5, "штуки"));
        Assert.NotNull(MeasureUnits.RatioError(Measures.Qty, 1.5, "штуки"));
        Assert.Null(MeasureUnits.RatioError(Measures.Sum, 0.01, "Рубли"));
        Assert.NotNull(MeasureUnits.RatioError(Measures.Sum, 0.005, "Рубли"));
        Assert.NotNull(MeasureUnits.RatioError(Measures.Length, 0, "метр"));
        Assert.NotNull(MeasureUnits.RatioError(Measures.Length, -1, "метр"));
        Assert.NotNull(MeasureUnits.RatioError(Measures.Length, 1e13, "метр"));

        Assert.True(MeasureUnits.TryParseRatio("0.001", out var a) && Math.Abs(a - 0.001) < 1e-12);
        Assert.True(MeasureUnits.TryParseRatio("10 000", out var b) && b == 10000);
        Assert.Throws<InvalidOperationException>(() => _db.Repo.AddMeasureUnit(Measures.Mass, "", "миллиграмм", 0.000001));
    }

    [Fact]
    public void в_Добавить_изменить_удалить()
    {
        _db.Repo.GetMeasureUnits();
        var dozen = _db.Repo.AddMeasureUnit(Measures.Qty, "", "дюжина", 12);
        Assert.Throws<InvalidOperationException>(() => _db.Repo.AddMeasureUnit(Measures.Qty, "", "Дюжина", 12));

        _db.Repo.UpdateMeasureUnit(dozen, "дюжины", 12);
        Assert.Contains(_db.Repo.GetMeasureUnits(), u => u.Id == dozen && u.Name == "дюжины");

        // Основная: соотношение остаётся 1, удалить нельзя.
        var kg = _db.Repo.GetMeasureUnits().Single(u => u.Measure == Measures.Mass && u.IsBase);
        _db.Repo.UpdateMeasureUnit(kg.Id, "кг", 5);
        kg = _db.Repo.GetMeasureUnits().Single(u => u.Id == kg.Id);
        Assert.Equal("кг", kg.Name);
        Assert.Equal(1d, kg.Ratio);
        Assert.Throws<InvalidOperationException>(() => _db.Repo.DeleteMeasureUnit(kg.Id));

        // Удаление дополнительной единицы не меняет основную.
        var ton = _db.Repo.GetMeasureUnits().Single(u => u.Measure == Measures.Mass && u.Name == "тонна");
        var mass = _db.Repo.GetMeasureUnits().Where(u => u.Measure == Measures.Mass).ToList();
        Assert.Equal(kg.Id, mass.Single(u => u.IsBase).Id);
        Assert.True(_db.Repo.GetMeasureUnits().Single(u => u.Measure == Measures.Length && u.IsBase).IsBase);

        _db.Repo.DeleteMeasureUnit(ton.Id);
        mass = _db.Repo.GetMeasureUnits().Where(u => u.Measure == Measures.Mass).ToList();
        Assert.DoesNotContain(mass, u => u.Id == ton.Id);
        Assert.Equal(kg.Id, mass.Single(u => u.IsBase).Id);
    }

    [Fact]
    public void г_Новая_валюта_получает_основную_единицу()
    {
        UserSettings.Current.MainCurrency = "Доллары";
        var money = _db.Repo.GetMeasureUnits().Where(u => u.Measure.IsMoney).ToList();
        var dollars = money.Where(u => u.Currency == "Доллары").ToList();
        Assert.Single(dollars);
        Assert.True(dollars[0].IsBase && dollars[0].Name == "Доллары");

        // Основная единица валюты называется по валюте – название не меняется.
        _db.Repo.UpdateMeasureUnit(dollars[0].Id, "баксы", 1);
        Assert.Equal("Доллары", _db.Repo.GetMeasureUnits().Single(u => u.Id == dollars[0].Id).Name);

        var cent = _db.Repo.AddMeasureUnit(Measures.Sum, "Доллары", "центы", 0.01);
        Assert.Contains(_db.Repo.GetMeasureUnits(), u => u.Id == cent && u.Currency == "Доллары");
    }

    [Fact]
    // С 11.10.2026 очистка удаляет и единицы (решение пользователя; прежде «настройка, а не данные») – тест 221 «а».
    public void д_Очистка_базы_удаляет_единицы()
    {
        _db.Repo.GetMeasureUnits();
        var dozen = _db.Repo.AddMeasureUnit(Measures.Qty, "", "дюжина", 12);
        _db.Repo.ClearAllData();
        Assert.DoesNotContain(_db.Repo.GetMeasureUnits(), u => u.Id == dozen || u.Name == "дюжина");
    }

    [Fact]
    public void е_Окно_ярлыки_и_таблица()
        => UiThread.Run(() =>
        {
            var panel = new MeasureUnitsPanel(_db.Repo, new MainHost.ShellStub(), new MainHost.DialogStub());
            var window = new System.Windows.Window { Content = panel, Width = 900, Height = 700, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            try
            {
                UiThread.DoEvents();
                var tabs = (TabControl)panel.FindName("MeasureTabs");
                var grid = (DataGrid)panel.FindName("UnitsGrid");
                var currencies = (TabControl)panel.FindName("CurrencyTabs");
                Assert.Equal(Measures.WithTime.Count, tabs.Items.Count);   // и «Время» (09.10.2026)

                tabs.SelectedIndex = 1; // Масса
                UiThread.DoEvents();
                var rows = grid.Items.OfType<MeasureUnitsPanel.UnitRow>().ToList();
                _out.WriteLine("Масса: " + string.Join(", ", rows.Select(r => $"{r.Name} {r.RatioText}")));
                Assert.Equal(4, rows.Count);
                Assert.True(rows[0].IsBase);
                Assert.Equal("килограмм", rows[0].Name);
                Assert.Equal(System.Windows.Visibility.Collapsed, currencies.Visibility);
                Assert.Equal(3, grid.Columns.Count);
                Assert.Equal("Фт", grid.Columns[0].Header);
                Assert.All(rows, r => Assert.Equal(Measures.Mass.Code, r.ObjectType));

                tabs.SelectedIndex = 2; // Номинал
                UiThread.DoEvents();
                Assert.Equal(System.Windows.Visibility.Visible, currencies.Visibility);
                Assert.Contains(currencies.Items.OfType<TabItem>(), t => (string)t.Header == "рубли");
                // Ярлык основной валюты – свой шаблон заголовка (малиновым; прежде – зелёная обводка), прочие – без.
                Assert.All(currencies.Items.OfType<TabItem>(), t => Assert.Equal((string)t.Header == "рубли", t.HeaderTemplate is not null));
                rows = grid.Items.OfType<MeasureUnitsPanel.UnitRow>().ToList();
                Assert.Equal(new[] { "рубли", "копейки" }, rows.Select(r => r.Name));

                // Дизайн: ярлыки валют – ВНИЗУ под таблицей, как ярлыки мест хранения (решение пользователя, 11.10.2026; прежде – слева,
                // вертикально); значения – строчными; значок удаления у основной единицы притушен.
                Assert.Equal(1, Grid.GetRow(currencies));
                Assert.Equal(0, Grid.GetRow(grid));
                var delete = (Button)panel.FindName("DeleteButton");
                grid.SelectedItem = rows.Single(r => r.IsBase);
                UiThread.DoEvents();
                Assert.False(delete.IsEnabled);
                grid.SelectedItem = rows.Single(r => !r.IsBase);
                UiThread.DoEvents();
                Assert.True(delete.IsEnabled);
                // Значки правки – над ярлыками измерителей, общие (решение пользователя, 06.10.2026).
                Assert.True(Grid.GetRow((System.Windows.FrameworkElement)delete.Parent) < Grid.GetRow(tabs));

                Assert.Null(panel.FindName("MakeCurrentButton"));
            }
            finally
            {
                window.Close();
            }
        });
    /// <summary>
    /// ж) «Добавить», режим «Число + Ед.» (решение пользователя, 05.10.2026): два поля – «Число» и «Единица измерения»
    /// (иерархический список формат / единица, подписи строчными, по умолчанию – основная); в базу – основная величина
    /// (2,5 т → 2500 кг, 500 г → 0,5 кг, 3 дюжины → 36 шт.); у известного названия единицы чужих форматов притушены;
    /// величина, которую база не сохранит, – отказ с курсором на «Числе»; перетащенный объект – основная единица.
    /// </summary>
    [Fact]
    public void ж_Добавить_число_и_единица()
    {
        var force = UserSettings.Current.ForceCostCalculation;
        UserSettings.Current.ForceCostCalculation = false;
        try
        {
            var units = _db.Repo.GetMeasureUnits();
            _db.Repo.AddMeasureUnit(Measures.Qty, "", "дюжина", 12);
            var w = Window(out var dialog);

            var sand = w.BuildOperationFieldsFor(null);
            var unit = F(sand, "Единица измерения");
            Assert.True(unit.IsUnitPicker);
            Assert.Null(sand.FirstOrDefault(f => f.Name == "Масса"));
            var items = unit.UnitItems!;
            _out.WriteLine(string.Join(" | ", items.Select(i => new string(' ', i.Level * 2) + i.Text + (i.IsSelectable ? "" : " (нельзя)"))));
            Assert.Contains(items, i => i.IsHeader && i.Text == "Масса");
            Assert.Contains(items, i => i.Path == "Номинал / рубли / копейки");
            // Без выбора и у нового названия – «???» (решение пользователя, 06.10.2026; прежде – текущая единица первого формата).
            Assert.True(unit.SelectedUnit!.IsNewUnit);
            F(sand, "Название").Value = "Песок";
            Pick(unit, "Масса / тонна");
            F(sand, "Число").Value = "2,5";

            var flour = w.BuildOperationFieldsFor(null);
            F(flour, "Название").Value = "Мука";
            Pick(F(flour, "Единица измерения"), "Масса / грамм");
            F(flour, "Число").Value = "500";

            var eggs = w.BuildOperationFieldsFor(null);
            F(eggs, "Название").Value = "Яйца";
            Pick(F(eggs, "Единица измерения"), "Количество / дюжина");
            F(eggs, "Число").Value = "3";

            Assert.True(w.CommitObjects(Tabs(sand, flour, eggs), w.BuildOperationLevelFields()), string.Join(" | ", dialog.Messages));
            Assert.Equal(2500d, Convert.ToDouble(Obj("Песок")["Масса"]));
            Assert.Equal(0.5d, Convert.ToDouble(Obj("Мука")["Масса"]), 6);
            Assert.Equal(36, Convert.ToInt32(Obj("Яйца")["Количество"]));

            // Известное название: доступен только его формат, сохраняется единица названия (тонна).
            var more = w.BuildOperationFieldsFor(null);
            F(more, "Название").Value = "Песок";
            var opened = w.ApplyNumericTypeForExisting(more, "Песок");
            var moreUnit = F(more, "Единица измерения");
            Assert.Same(F(more, "Число"), opened);
            Assert.Equal("Масса / тонна", moreUnit.SelectedUnit!.Path);
            Assert.All(moreUnit.UnitItems!.Where(i => !i.IsHeader && !i.IsNewUnit), i => Assert.Equal(i.Measure == Measures.Mass, i.IsAvailable));
            Assert.True(moreUnit.UnitItems![0].IsSelectable); // «???» доступен всегда
            Assert.False(moreUnit.UnitItems!.Single(i => i.IsHeader && i.Text == "Количество").IsAvailable);

            // Мельче точности хранения – отказ, «Число» помечено.
            var dust = w.BuildOperationFieldsFor(null);
            F(dust, "Название").Value = "Пыль";
            Pick(F(dust, "Единица измерения"), "Масса / тонна");
            F(dust, "Число").Value = "0,00000005"; // 0,00005 кг
            dialog.Messages.Clear();
            var countBefore = _db.LiveObjectIds().Count;
            Assert.False(w.CommitObjects(Tabs(dust), w.BuildOperationLevelFields()));
            Assert.Empty(dialog.Messages); // первая ошибка — мигание без сообщения (19.11.2026)
            Assert.True(F(dust, "Число").Invalid);
            Assert.Equal("0,00000005", F(dust, "Число").Value);
            Assert.Equal(countBefore, _db.LiveObjectIds().Count);

            Assert.False(w.CommitObjects(Tabs(dust), w.BuildOperationLevelFields()));
            _out.WriteLine(string.Join(" | ", dialog.Messages));
            Assert.Equal(NumericField.RoundingMessage, Assert.Single(dialog.Messages));
            Assert.True(F(dust, "Число").Invalid);
            Assert.Equal("0,00000005", F(dust, "Число").Value);
            Assert.Equal(countBefore, _db.LiveObjectIds().Count);

            F(dust, "Число").Value = "0,000001"; // 0,001 кг — сохраняется без округления
            Assert.True(w.CommitObjects(Tabs(dust), w.BuildOperationLevelFields()), string.Join(" | ", dialog.Messages));
            Assert.Equal(0.001d, Convert.ToDouble(Obj("Пыль")["Масса"]), 6);

        }
        finally
        {
            UserSettings.Current.ForceCostCalculation = force;
        }
    }

    /// <summary>
    /// з) Номинал: валюты – подуровнем (основная первой); валюта названия не известна – доступны все, известна – только
    /// её единицы. Новое название, 150 копеек → 1,50.
    /// </summary>
    [Fact]
    public void з_Номинал_валюта_и_единица()
    {
        var force = UserSettings.Current.ForceCostCalculation;
        UserSettings.Current.ForceCostCalculation = false;
        try
        {
            _db.Repo.GetMeasureUnits();
            _db.Repo.AddMeasureUnit(Measures.Sum, "Доллары", "доллары", 1);
            var w = Window(out var dialog);

            var coins = w.BuildOperationFieldsFor(null);
            var unit = F(coins, "Единица измерения");
            var money = unit.UnitItems!.Where(i => i.Measure.IsMoney && !i.IsSeparator).Select(i => i.Path).ToList();
            _out.WriteLine(string.Join(" | ", money));
            Assert.Equal("Номинал", money[0]);
            Assert.Equal("Номинал / рубли", money[1]); // основная валюта – первой
            Assert.Contains("Номинал / доллары / доллары", money);

            // Валюта названия известна – чужие валюты притушены.
            AL.ViewModels.UnitPicker.Restrict(unit.UnitItems!, Measures.Sum, "Рубли");
            Assert.False(unit.UnitItems!.Single(i => i.Path == "Номинал / доллары / доллары").IsSelectable);
            Assert.True(unit.UnitItems!.Single(i => i.Path == "Номинал / рубли / копейки").IsSelectable);
            AL.ViewModels.UnitPicker.Restrict(unit.UnitItems!, null, null);

            F(coins, "Название").Value = "Монеты";
            w.ApplyNumericTypeForExisting(coins, "Монеты");
            Pick(unit, "Номинал / рубли / копейки");
            F(coins, "Число").Value = "150";
            Assert.True(w.CommitObjects(Tabs(coins), w.BuildOperationLevelFields()), string.Join(" | ", dialog.Messages));
            Assert.Equal(1.5m, Convert.ToDecimal(Obj("Монеты")["Сумма"]));
        }
        finally
        {
            UserSettings.Current.ForceCostCalculation = force;
        }
    }

    /// <summary>
    /// и) Таблица ввода: «Число» – обычная ячейка ввода, «Единица измерения» – список в своей ячейке; подсказка с
    /// выбранной единицей – у ячейки; над прочими ячейками подсказка ярлыка («Переключение ярлыков») не всплывает.
    /// </summary>
    [Fact]
    public void и_Таблица_ввода_число_и_единица()
        => UiThread.Run(() =>
        {
            var units = _db.Repo.GetMeasureUnits();
            System.Collections.Generic.List<AL.ViewModels.FieldEntry> Fields()
            {
                var picker = new AL.ViewModels.FieldEntry
                {
                    Name = "Единица измерения", IconKind = AL.ViewModels.UnitPicker.Kind,
                    UnitItems = AL.ViewModels.UnitPicker.Build(Measures.All, units, "Рубли")
                };
                picker.SelectedUnit = picker.UnitItems!.Single(i => i.Path == "Масса / тонна");
                return new()
                {
                    new AL.ViewModels.FieldEntry { Name = "Название", Value = "Песок", IsRequired = true },
                    new AL.ViewModels.FieldEntry { Name = "Число", Value = "2,5", IsNumeric = true },
                    picker
                };
            }

            var panel = new TabbedAddPanel(new MainHost.ShellStub(), new MainHost.DialogStub(), "Проба",
                new System.Collections.Generic.List<ObjectTab> { new(Fields(), null, "Запись № 1"), new(Fields(), null, "Запись № 2") },
                Fields, "Название", null, (_, _) => true, tableView: true);
            var window = new System.Windows.Window { Content = panel, Width = 900, Height = 500, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            try
            {
                UiThread.DoEvents();
                UiThread.DoEvents();
                var grid = All<DataGrid>(panel).First(g => g.IsVisible && g.Columns.Any(c => c.Header as string == "Число"));
                DataGridCell CellOf(string header, int row)
                    => (DataGridCell)grid.Columns.First(c => c.Header as string == header).GetCellContent(grid.Items[row])!.Parent;

                var unitCell = CellOf("Ед. измерения", 0);
                var combo = All<ComboBox>(unitCell).Single();
                Assert.Equal("Масса / тонна", combo.SelectedItem?.ToString());
                Assert.Equal("Единица измерения: Масса / тонна", unitCell.ToolTip);
                Assert.Empty(All<ComboBox>(CellOf("Число", 0)));

                // Ячейка без своей подсказки: первой находится невидимая подсказка таблицы, не ярлыка.
                object? first = null;
                for (System.Windows.DependencyObject? d = CellOf("Название", 1); d is not null && first is null;
                     d = System.Windows.Media.VisualTreeHelper.GetParent(d))
                {
                    first = (d as System.Windows.FrameworkElement)?.ToolTip;
                }

                Assert.True(first is ToolTip { Visibility: System.Windows.Visibility.Collapsed });
            }
            finally
            {
                window.Close();
            }
        });

    /// <summary>
    /// к) Режим двух полей: в словаре «Фт» нового названия и в списке единиц – все форматы, и при выключенном показе
    /// объёма, длины и площади (замечание пользователя, 05.10.2026: в «Фт» не было плоского, протяжённого, объёмного).
    /// </summary>
    [Fact]
    public void к_Все_форматы_в_Фт_и_в_списке()
    {
        var shown = (UserSettings.Current.ShowVolume, UserSettings.Current.ShowLength, UserSettings.Current.ShowArea);
        UserSettings.Current.ShowVolume = UserSettings.Current.ShowLength = UserSettings.Current.ShowArea = false;
        try
        {
            var w = Window(out _);
            var fields = w.BuildOperationFieldsFor(null);
            var format = fields.First(f => f.IconKind == AL.ViewModels.ObjectTraitFields.KindFormat);
            var codes = format.TraitChoices!.Select(c => c.Value).ToList();
            _out.WriteLine("Фт: " + string.Join(", ", format.TraitChoices!.Select(c => c.Text)));
            foreach (var m in new[] { Measures.Volume, Measures.Length, Measures.Area })
            {
                Assert.Contains(m.Format, codes);
                Assert.Contains(F(fields, "Единица измерения").UnitItems!, i => i.IsHeader && i.Measure == m);
            }
        }
        finally
        {
            (UserSettings.Current.ShowVolume, UserSettings.Current.ShowLength, UserSettings.Current.ShowArea) = shown;
        }
    }

    /// <summary>
    /// л) Валюта нового денежного названия – из выбранной единицы, в столбец «Валюта» «Свойств объектов» сама (с вливания master, прежде – допсправочник) (решение пользователя,
    /// 05.10.2026): окну «Валюта» после добавления спрашивать нечего.
    /// </summary>
    [Fact]
    public void л_Валюта_нового_названия_записывается_сама()
    {
        var force = UserSettings.Current.ForceCostCalculation;
        UserSettings.Current.ForceCostCalculation = false;
        try
        {
            _db.Repo.GetMeasureUnits();
            _db.Repo.AddFieldDictionaryValue("Валюта", "Евро");
            var w = Window(out var dialog);
            var wallet = w.BuildOperationFieldsFor(null);
            F(wallet, "Название").Value = "Кошелёк";
            w.ApplyNumericTypeForExisting(wallet, "Кошелёк");
            Pick(F(wallet, "Единица измерения"), "Номинал / евро / евро");
            F(wallet, "Число").Value = "100";
            Assert.True(w.CommitObjects(Tabs(wallet), w.BuildOperationLevelFields()), string.Join(" | ", dialog.Messages));
            Assert.Equal("Евро", _db.Repo.CurrencyOfObjectName("Кошелёк"));
            Assert.DoesNotContain("Кошелёк", _db.Repo.MoneyNamesWithoutCurrency());
        }
        finally
        {
            UserSettings.Current.ForceCostCalculation = force;
        }
    }

    /// <summary>
    /// м) «???» – новая единица (решение пользователя, 05.10.2026): первый пункт списка; выбран при записи – запись не
    /// делается, открывается окно «Единицы измерения» в режиме выбора (на формате названия), выбранная там единица
    /// встаёт в запись. В окне у номинала поле «Валюта»: новая валюта заводится в словаре валют.
    /// </summary>
    [Fact]
    public void м_Новая_единица_через_окно_единиц()
        => UiThread.Run(() =>
        {
            var force = UserSettings.Current.ForceCostCalculation;
            UserSettings.Current.ForceCostCalculation = false;
            try
            {
                var dialog = new MainHost.DialogStub();
                var shell = new PickingShell(_db.Repo);
                var catalog = new AL.ViewModels.ObjectsRefViewModel(
                    Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, dialog, shell: null!);
                catalog.Load();
                var w = new AL.ViewModels.AddOperationViewModel(catalog, _db.Repo,
                    new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog, shell) { UnitInput = true };

                var rec = w.BuildOperationFieldsFor(null);
                var unit = F(rec, "Единица измерения");
                Assert.True(unit.UnitItems![0].IsNewUnit);
                Assert.Equal("???", unit.UnitItems[0].Text);
                F(rec, "Название").Value = "Верёвка";
                F(rec, "Число").Value = "3";
                unit.SelectedUnit = unit.UnitItems[0];

                // Окно единиц: заводим «моток» = 25 м и выбираем его – и запись идёт дальше, без возврата в окно добавления
                // (решение пользователя, 15.10.2026; прежде – второе нажатие).
                // Сперва – обводка вокруг «???», окна нет (решение пользователя, 27.10.2026); со второй попытки – окно единиц.
                Assert.False(w.CommitObjects(Tabs(rec), w.BuildOperationLevelFields()));
                Assert.Equal(0, shell.Shown);
                Assert.True(w.CommitObjects(Tabs(rec), w.BuildOperationLevelFields()), string.Join(" | ", dialog.Messages));
                Assert.Equal(1, shell.Shown);
                Assert.Equal("Длина / моток", unit.SelectedUnit!.Path);
                Assert.Equal(75d, Convert.ToDouble(_db.Repo.Query(
                    "SELECT o.[Длина] FROM [Объекты] AS o INNER JOIN [Справочник объектов] AS so ON o.[Объект] = so.[ID] WHERE so.[Название] = ?",
                    new object?[] { "Верёвка" }).Rows[0][0]));

                // Новая валюта из окна единиц: валюта – в словаре, её основная единица – сама она, плюс новая единица.
                var panel = new MeasureUnitsPanel(_db.Repo, shell, dialog, pick: true, startMeasure: Measures.Sum);
                var money = new System.Collections.Generic.List<AL.ViewModels.FieldEntry>
                {
                    new() { Name = "Валюта", Value = "юани" },
                    new() { Name = "Единица измерения", Value = "фэни" },
                    new() { Name = "Соотношение", Value = "0,01" },
                };
                Assert.True(panel.AddMoneyUnit(money, out var added, out var addedCurrency), string.Join(" | ", dialog.Messages));
                Assert.Equal("Юани", addedCurrency);
                Assert.Contains("Юани", _db.Repo.GetCurrencyDictionary());
                var units = _db.Repo.GetMeasureUnits().Where(u => u.Currency == "Юани").ToList();
                Assert.Contains(units, u => u.IsBase && u.Name == "Юани");
                Assert.Contains(units, u => u.Id == added && u.Name == "фэни" && Math.Abs(u.Ratio - 0.01) < 1e-9);
            }
            finally
            {
                UserSettings.Current.ForceCostCalculation = force;
            }
        });

    /// <summary>Оболочка теста: окно «Единицы измерения» – завести «моток» (25 м) и выбрать его.</summary>
    private sealed class PickingShell : IShellHost
    {
        private readonly IReferenceRepository _repo;

        public PickingShell(IReferenceRepository repo) => _repo = repo;

        public int Shown { get; private set; }
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;

        public bool? ShowModal(object content, bool blocksMenu = true)
        {
            Shown++;
            if (content is MeasureUnitsPanel panel)
            {
                var id = _repo.AddMeasureUnit(Measures.Length, "", "моток", 25);
                typeof(MeasureUnitsPanel).GetProperty(nameof(MeasureUnitsPanel.Chosen))!
                    .SetValue(panel, _repo.GetMeasureUnits().Single(u => u.Id == id));
            }

            return true;
        }

        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    /// <summary>
    /// н) Единица названия (решение пользователя, 05.10.2026): после «Добавить» название помнит единицу, которой его
    /// добавили, и при вводе этого названия она – по умолчанию (а не основная единица формата); добавили другой – она
    /// перезаписывает прежнюю.
    /// </summary>
    [Fact]
    public void н_Единица_названия_запоминается()
    {
        var force = UserSettings.Current.ForceCostCalculation;
        UserSettings.Current.ForceCostCalculation = false;
        try
        {
            _db.Repo.GetMeasureUnits();
            var w = Window(out var dialog);

            var first = w.BuildOperationFieldsFor(null);
            F(first, "Название").Value = "Песок";
            Pick(F(first, "Единица измерения"), "Масса / тонна");
            F(first, "Число").Value = "2";
            Assert.True(w.CommitObjects(Tabs(first), w.BuildOperationLevelFields()), string.Join(" | ", dialog.Messages));
            var ton = _db.Repo.GetMeasureUnits().Single(u => u.Name == "тонна");
            Assert.Equal(ton.Id, _db.Repo.GetNameUnits()["Песок"]);

            // Текущая единица массы – килограмм, но «Песок» предлагается в тоннах.
            var again = w.BuildOperationFieldsFor(null);
            F(again, "Название").Value = "Песок";
            w.ApplyNumericTypeForExisting(again, "Песок");
            Assert.Equal("Масса / тонна", F(again, "Единица измерения").SelectedUnit!.Path);

            // Добавили центнерами – единица названия теперь центнер.
            Pick(F(again, "Единица измерения"), "Масса / центнер");
            F(again, "Число").Value = "5";
            Assert.True(w.CommitObjects(Tabs(again), w.BuildOperationLevelFields()), string.Join(" | ", dialog.Messages));
            Assert.Equal(_db.Repo.GetMeasureUnits().Single(u => u.Name == "центнер").Id, _db.Repo.GetNameUnits()["Песок"]);

            // Удалили единицу – название к ней больше не привязано.
            _db.Repo.DeleteMeasureUnit(_db.Repo.GetNameUnits()["Песок"]);
            Assert.False(_db.Repo.GetNameUnits().ContainsKey("Песок"));
        }
        finally
        {
            UserSettings.Current.ForceCostCalculation = force;
        }
    }

    /// <summary>
    /// о) «Текущие объекты», «Число + Ед.» (решение пользователя, 05.10.2026): объект – в единице названия (иначе в
    /// основной единице формата); в списке «Ед.» – единицы своего формата и форматов, куда величину можно перевести
    /// (коэффициент названия, цена – в единицах основной валюты). 13.10.2026: коэффициенты с количеством – у пар, перевода
    /// с количеством нет: штуки стола переводятся только ценой, коэффициент названия проверяется на песке («М↔О»).
    /// </summary>
    [Fact]
    public void о_Текущие_объекты_в_единицах()
    {
        var force = UserSettings.Current.ForceCostCalculation;
        UserSettings.Current.ForceCostCalculation = false;
        try
        {
            _db.Repo.GetMeasureUnits();
            var w = Window(out var dialog);
            var sand = w.BuildOperationFieldsFor(null);
            F(sand, "Название").Value = "Песок";
            Pick(F(sand, "Единица измерения"), "Масса / тонна");
            F(sand, "Число").Value = "2,5";
            var table = w.BuildOperationFieldsFor(null);
            F(table, "Название").Value = "Стол";
            Pick(F(table, "Единица измерения"), "Количество / штуки"); // у нового названия по умолчанию «???» (06.10.2026)
            F(table, "Число").Value = "2";
            Assert.True(w.CommitObjects(Tabs(sand, table), w.BuildOperationLevelFields()), string.Join(" | ", dialog.Messages));
            Assert.True(_db.Repo.SetNameFactor("Песок", Factors.MassVolume, 0.5d));
            _db.Repo.Query("UPDATE [Справочник объектов] SET [Цена] = 1000 WHERE [Название] = 'Стол'", Array.Empty<object?>());

            UserSettings.Current.NumberUnitMode = true;
            var vm = new AL.ViewModels.CurrentObjectsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                new MainHost.DialogStub());
            vm.Load();
            System.Data.DataRow Row(string name)
                => vm.View!.Table!.Rows.Cast<System.Data.DataRow>().Single(r => (string)r["Название"] == name);
            AL.ViewModels.NumberUnitPreview.UnitChoices Choices(System.Data.DataRow r)
                => (AL.ViewModels.NumberUnitPreview.UnitChoices)r[AL.ViewModels.NumberUnitPreview.ChoicesColumn];

            var sandRow = Row("Песок");
            _out.WriteLine("Песок: " + string.Join(", ", Choices(sandRow).Labels.Select(l => $"{l}={Choices(sandRow).Values[l]}")));
            Assert.Equal("тонна", sandRow[AL.ViewModels.NumberUnitPreview.UnitColumn]);
            Assert.Equal(2.5m, (decimal)sandRow[AL.ViewModels.NumberUnitPreview.NumberColumn]);
            Assert.Equal(2500m, Choices(sandRow).Values["килограмм"]);
            Assert.Equal(25m, Choices(sandRow).Values["центнер"]);
            Assert.Equal(1250m, Choices(sandRow).Values["литр"]);       // коэффициент названия М↔О

            var tableRow = Row("Стол");
            _out.WriteLine("Стол: " + string.Join(", ", Choices(tableRow).Labels.Select(l => $"{l}={Choices(tableRow).Values[l]}")));
            Assert.Equal("штуки", tableRow[AL.ViewModels.NumberUnitPreview.UnitColumn]);
            Assert.DoesNotContain("килограмм", Choices(tableRow).Labels);   // количество не переводится (13.10.2026)
            Assert.Equal(2000m, Choices(tableRow).Values["рубли"]);     // цена
            Assert.Equal(200000m, Choices(tableRow).Values["копейки"]);
            Assert.DoesNotContain("литр", Choices(tableRow).Labels);  // перевода в объём нет

            AL.ViewModels.NumberUnitPreview.Select(tableRow, "копейки");
            Assert.Equal(200000m, (decimal)tableRow[AL.ViewModels.NumberUnitPreview.NumberColumn]);

            // Разделитель между форматами: штуки | ─── | килограмм …
            var items = Choices(tableRow).Items;
            Assert.Equal(AL.ViewModels.NumberUnitPreview.SeparatorItem, items[items.IndexOf("штуки") + 1]);

            // Форма: «Ед.» – список; выбор пересчитывает «Число» (и строку таблицы).
            vm.SelectedRow = vm.View!.Cast<System.Data.DataRowView>().Single(v => ReferenceEquals(v.Row, tableRow));
            var formUnit = vm.CurrentFields.Single(f => f.Name == "Ед.");
            var formNumber = vm.CurrentFields.Single(f => f.Name == "Число");
            Assert.Equal("UnitView", formUnit.IconKind);
            Assert.DoesNotContain(vm.CurrentFields, f => f.Name is "Количество" or "Масса");
            formUnit.ViewChosen!("рубли");
            Assert.Equal("2000", formNumber.Value.Replace(" ", string.Empty).Replace("\u00A0", string.Empty).Replace("\u202F", string.Empty));   // показ – с разделителем тысяч
            Assert.Equal("рубли", tableRow[AL.ViewModels.NumberUnitPreview.UnitColumn]);
        }
        finally
        {
            UserSettings.Current.ForceCostCalculation = force;
            UserSettings.Current.NumberUnitMode = false;
        }
    }

    /// <summary>
    /// п) Режим «Добавить» – по галочке «Число + Ед.» в момент построения полей, а не создания окна (замечание
    /// пользователя, 05.10.2026: окно создаётся с меню при запуске, и галочка, поставленная позже, не действовала).
    /// </summary>
    [Fact]
    public void п_Режим_Добавить_по_галочке_на_момент_открытия()
    {
        try
        {
            var dialog = new MainHost.DialogStub();
            var catalog = new AL.ViewModels.ObjectsRefViewModel(
                Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, dialog, shell: null!);
            catalog.Load();
            UserSettings.Current.NumberUnitMode = false;
            var w = new AL.ViewModels.AddOperationViewModel(catalog, _db.Repo,
                new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog, new MainHost.ShellStub());
            Assert.DoesNotContain(w.BuildOperationFieldsFor(null), f => f.IsUnitPicker);

            UserSettings.Current.NumberUnitMode = true; // галочку поставили после создания окна
            Assert.Contains(w.BuildOperationFieldsFor(null), f => f.IsUnitPicker);
        }
        finally
        {
            UserSettings.Current.NumberUnitMode = false;
        }
    }

    /// <summary>
    /// р) «Число + Ед.» – во всех списках объектов (решение пользователя, 05.10.2026; галочка одна – в «Текущих объектах»):
    /// «Все объекты» при галочке – «Число» и «Ед.» вместо столбцов измерителей; ширина «Ед.» переживает закрытие окна
    /// (замечание пользователя: «Ед.» ширину не сохранял – общее правило считало его значковым столбцом).
    /// </summary>
    [Fact]
    public void р_Все_списки_объектов_и_ширина_Ед()
        => UiThread.Run(() =>
        {
            var force = UserSettings.Current.ForceCostCalculation;
            UserSettings.Current.ForceCostCalculation = false;
            var settings = UserSettings.Current;
            var vmTitle = ObjectListTestFactory.All(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                new MainHost.DialogStub()).Title;
            settings.ColumnWidthsByReport.TryGetValue(vmTitle, out var had);
            var saved = had is null ? null : new System.Collections.Generic.Dictionary<string, double>(had);
            try
            {
                var w = Window(out var dialog);
                var sand = w.BuildOperationFieldsFor(null);
                F(sand, "Название").Value = "Песок";
                Pick(F(sand, "Единица измерения"), "Масса / тонна");
                F(sand, "Число").Value = "2";
                Assert.True(w.CommitObjects(Tabs(sand), w.BuildOperationLevelFields()), string.Join(" | ", dialog.Messages));
                UserSettings.Current.NumberUnitMode = true;

                double Show(double? set)
                {
                    var vm = ObjectListTestFactory.All(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                        new MainHost.DialogStub());
                    var view = new CurrentObjectsView { DataContext = vm };
                    var window = new System.Windows.Window { Content = view, Width = 1200, Height = 700, ShowActivated = false,
                        WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
                    window.Show();
                    try
                    {
                        vm.Load();
                        UiThread.DoEvents();
                        UiThread.DoEvents();
                        var grid = (DataGrid)view.FindName("Grid");
                        var headers = grid.Columns.Select(c => c.Header?.ToString()).ToList();
                        _out.WriteLine(string.Join(" | ", headers));
                        Assert.Contains("Число", headers);
                        Assert.Contains("Ед.", headers);
                        Assert.DoesNotContain("М", headers);
                        var unit = grid.Columns.Single(c => c.Header?.ToString() == "Ед.");
                        if (set is { } width)
                        {
                            unit.Width = new DataGridLength(width);
                            UiThread.DoEvents();
                        }

                        return unit.ActualWidth > 0 ? unit.Width.Value : unit.Width.Value;
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                Show(211);
                var again = Show(null);
                _out.WriteLine($"ширина «Ед.» после закрытия окна: {again}");
                Assert.Equal(211, again, 0);
            }
            finally
            {
                UserSettings.Current.ForceCostCalculation = force;
                UserSettings.Current.NumberUnitMode = false;
                if (saved is null) settings.ColumnWidthsByReport.Remove(vmTitle);
                else settings.ColumnWidthsByReport[vmTitle] = saved;
            }
        });

    /// <summary>
    /// с) Решения пользователя 05.10.2026: «Единицы измерения» – пункт меню «Настройка → 6. Единицы измерения» (перед ним –
    /// «5. Цены и коэффициенты», 06.10.2026; последний – «8. Параметры системы»); просмотрщики при новом интерфейсе – «Число» и «Ед.» (в единице названия) вместо столбцов
    /// измерителей.
    /// </summary>
    [Fact]
    public void с_Пункт_меню_и_просмотрщики()
        => UiThread.Run(() =>
        {
            var force = UserSettings.Current.ForceCostCalculation;
            UserSettings.Current.ForceCostCalculation = false;
            try
            {
                MainHost.SeedObject(_db);
                using (var host = new MainHost(_db))
                {
                    var settings = host.Main.Nodes.OfType<AL.ViewModels.SettingsViewModel>().Single();
                    var menu = settings.Children.Select(c => c.MenuTitle).ToList();
                    _out.WriteLine(string.Join(" | ", menu));
                    // «1. Свойства» – одно дерево вместо четырёх пунктов (07.10.2026), далее «Цены и коэффициенты», «Единицы измерения»,
                    // «Умолчания», «Параметры системы».
                    // 28.10.2026: «Коэффициенты» и «Умолчания» – окна под «Свойствами», не пункты.
                    Assert.Equal("2. Единицы измерения", menu[1]);
                    Assert.Equal("3. Параметры системы", menu[2]);
                    Assert.IsType<MeasureUnitsPanel>(((AL.ViewModels.MeasureUnitsViewModel)settings.Children[1]).Panel);
                }

                var w = Window(out var dialog);
                var sand = w.BuildOperationFieldsFor(null);
                F(sand, "Название").Value = "Песок";
                Pick(F(sand, "Единица измерения"), "Масса / тонна");
                F(sand, "Число").Value = "2,5";
                Assert.True(w.CommitObjects(Tabs(sand), w.BuildOperationLevelFields()), string.Join(" | ", dialog.Messages));

                UnitShow.Init(_db.Repo);
                Assert.Equal("2,5", UnitShow.Number("Песок", Amounts.Single(Measures.Mass, 2500m)));
                Assert.Equal("тонна", UnitShow.Unit("Песок", Amounts.Single(Measures.Mass, 2500m)));
                Assert.Equal("?", UnitShow.Number("Песок", Amounts.Empty, unknown: true));

                UserSettings.Current.NumberUnitMode = true;
                var grid = new DataGrid { AutoGenerateColumns = false };
                foreach (var h in new[] { "Объект", "К", "М", "Число", "Ед." })
                {
                    grid.Columns.Add(new DataGridTextColumn
                    {
                        Header = h,
                        Visibility = h is "Число" or "Ед." ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible
                    });
                }

                UnitColumns.SetEnabled(grid, true);
                var window = new System.Windows.Window { Content = grid, Width = 600, Height = 300, ShowActivated = false,
                    WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
                window.Show();
                UiThread.DoEvents();
                var shown = grid.Columns.Where(c => c.Visibility == System.Windows.Visibility.Visible).Select(c => (string)c.Header).ToList();
                window.Close();
                Assert.Equal(new[] { "Объект", "Число", "Ед." }, shown);
            }
            finally
            {
                UserSettings.Current.ForceCostCalculation = force;
                UserSettings.Current.NumberUnitMode = false;
            }
        });

    /// <summary>
    /// т) «Собрать»/«Сплавить» в новом интерфейсе (образец окон действий, решение пользователя, 05.10.2026): «Станет» – «Число»
    /// и «Единица измерения» вместо полей измерителей; предложение – в основной единице предложенного измерителя, смена
    /// единицы пересчитывает его; «Было» – «Число» в единице названия и «Ед.», правка числа – изъятие части; запись – в
    /// основных единицах.
    /// </summary>
    [Fact]
    public void т_Собрать_и_сплавить_число_и_единица()
    {
        var force = UserSettings.Current.ForceCostCalculation;
        UserSettings.Current.ForceCostCalculation = false;
        try
        {
            var add = Window(out var dialog);
            var sand = add.BuildOperationFieldsFor(null);
            F(sand, "Название").Value = "Песок";
            Pick(F(sand, "Единица измерения"), "Масса / тонна");
            F(sand, "Число").Value = "2";
            var cement = add.BuildOperationFieldsFor(null);
            F(cement, "Название").Value = "Цемент";
            Pick(F(cement, "Единица измерения"), "Масса / килограмм");
            F(cement, "Число").Value = "500";
            Assert.True(add.CommitObjects(Tabs(sand, cement), add.BuildOperationLevelFields()), string.Join(" | ", dialog.Messages));
            int IdOf(string name) => Convert.ToInt32(_db.Repo.Query(
                "SELECT o.[ID] FROM [Объекты] AS o INNER JOIN [Справочник объектов] AS so ON o.[Объект] = so.[ID] WHERE so.[Название] = ? AND o.[Дата выбытия] IS NULL",
                new object?[] { name }).Rows[0][0]);

            // «Сплавить»: общий измеритель – масса; предложено 2500 кг.
            var w = new AL.ViewModels.MergeOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                dialog, new MainHost.ShellStub(), new[] { IdOf("Песок"), IdOf("Цемент") }, mix: true) { UnitInput = true };
            Assert.True(w.Load(), string.Join(" | ", dialog.Messages));
            var number = w.Fields.Single(f => f.Name == "Число");
            var unit = w.Fields.Single(f => f.Name == "Единица измерения");
            Assert.DoesNotContain(w.Fields, f => f.Name is "Масса" or "Количество");
            Assert.Equal("Масса / килограмм", unit.SelectedUnit!.Path);
            Assert.Equal("2500", number.Value);

            // Смена единицы до правки числа – предложение в ней.
            Pick(unit, "Масса / тонна");
            Assert.Equal("2,5", number.Value);

            // «Было»: «Песок» – в тоннах (единица названия), «Цемент» – в килограммах.
            var sandRow = w.BeforeRows.Single(r => r.Name == "Песок");
            Assert.Equal("тонна", sandRow.UnitLabel);
            Assert.Equal("2", sandRow.UnitNumberField!.Value);
            Assert.Equal("килограмм", w.BeforeRows.Single(r => r.Name == "Цемент").UnitLabel);
            Assert.Contains(sandRow.FormFields, f => f.Name == "Число");
            Assert.DoesNotContain(sandRow.FormFields, f => f.Name == "Масса");

            // Берём 1 т песка – предложение итога 1,5 т.
            sandRow.UnitNumberField.Value = "1";
            Assert.Equal("1000", sandRow.MassField.Value);
            Assert.Equal("1,5", number.Value);

            // «Ед.» в «Было» разблокировано (05.10.2026): список – единицы своего формата; выбор пересчитывает «Число»,
            // взятая величина прежняя.
            var rowUnit = sandRow.UnitField!;
            Assert.False(rowUnit.IsReadOnly);
            Assert.Contains(sandRow.FormFields, f => ReferenceEquals(f, rowUnit));
            Assert.All(rowUnit.UnitItems!, c => Assert.Equal(Measures.Mass, c.Measure));
            rowUnit.SelectedUnit = rowUnit.UnitItems!.Single(c => c.Path == "килограмм");
            Assert.Equal("1000", sandRow.UnitNumberField.Value);
            Assert.Equal("килограмм", sandRow.UnitLabel);
            Assert.Equal("1000", sandRow.MassField.Value);
            sandRow.UnitNumberField.Value = "500";
            Assert.Equal("500", sandRow.MassField.Value);
            rowUnit.SelectedUnit = rowUnit.UnitItems!.Single(c => c.Path == "тонна");
            Assert.Equal("0,5", sandRow.UnitNumberField.Value);
            sandRow.UnitNumberField.Value = "1";
            Assert.Equal("1000", sandRow.MassField.Value);

            w.Fields.Single(f => f.Name == AL.ViewModels.MergeOperationViewModel.FName).Value = "Смесь";
            Assert.True(w.TryCommit(), string.Join(" | ", dialog.Messages));
            Assert.Equal(1500d, Convert.ToDouble(Obj("Смесь")["Масса"]));
            Assert.Equal(1000d, Convert.ToDouble(_db.Repo.Query(
                "SELECT o.[Масса] FROM [Объекты] AS o INNER JOIN [Справочник объектов] AS so ON o.[Объект] = so.[ID] WHERE so.[Название] = 'Песок' AND o.[Дата выбытия] IS NULL",
                Array.Empty<object?>()).Rows[0][0]));

            // «Собрать»: предложено 1 штука.
            var assemble = new AL.ViewModels.MergeOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                dialog, new MainHost.ShellStub(), new[] { IdOf("Песок"), IdOf("Смесь") }, mix: false) { UnitInput = true };
            Assert.True(assemble.Load(), string.Join(" | ", dialog.Messages));
            Assert.Equal("Количество / штуки", assemble.Fields.Single(f => f.Name == "Единица измерения").SelectedUnit!.Path);
            Assert.Equal("1", assemble.Fields.Single(f => f.Name == "Число").Value);
        }
        finally
        {
            UserSettings.Current.ForceCostCalculation = force;
        }
    }

    /// <summary>
    /// у) ИТОГ = СУММА ВЗЯТОГО (замечание пользователя, 05.10.2026: «взял 1 кг помидоров, 1 кг кабачков – получил 3 кг»): по
    /// каждому измерителю, кроме количества, – из двух объектов (2 и 30) берётся по 1; «Сплавить» предлагает и пишет 2,
    /// «Собрать» с итогом 2 в этом измерителе пишет 2; остатки – 1 и 29. Оба режима (прежние поля и «Число» + «Единица»).
    /// </summary>
    [Theory]
    [InlineData(1, false, false)] [InlineData(1, false, true)] [InlineData(1, true, false)] [InlineData(1, true, true)]
    [InlineData(3, false, false)] [InlineData(3, false, true)] [InlineData(3, true, false)] [InlineData(3, true, true)]
    [InlineData(4, false, false)] [InlineData(4, false, true)] [InlineData(4, true, false)] [InlineData(4, true, true)]
    [InlineData(5, false, false)] [InlineData(5, false, true)] [InlineData(5, true, false)] [InlineData(5, true, true)]
    public void у_Итог_равен_сумме_взятого(int measureCode, bool unitMode, bool mix)
    {
        var force = UserSettings.Current.ForceCostCalculation;
        UserSettings.Current.ForceCostCalculation = false;
        try
        {
            var m = Measures.ByCode(measureCode);
            _db.Repo.GetMeasureUnits();
            int Add(string name, decimal value)
            {
                var refId = _db.Repo.InsertReturningId("Справочник объектов", new System.Collections.Generic.Dictionary<string, object?> { ["Название"] = name });
                var t = DateTime.Now.AddMinutes(-10);
                t = t.AddTicks(-(t.Ticks % TimeSpan.TicksPerMinute));
                _db.Repo.AddObjectsWithMerge(_db.Me, null, t, new[] { new ObjectAddData(refId, t, null, null, null, Values: Amounts.Single(m, value)) },
                    Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
                return _db.LiveObjectIds().Max();
            }

            var a = Add("Помидоры", 2);
            var b = Add("Кабачок", 30);
            var dialog = new MainHost.DialogStub();
            var w = new AL.ViewModels.MergeOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                dialog, new MainHost.ShellStub(), new[] { a, b }, mix) { UnitInput = unitMode };
            Assert.True(w.Load(), string.Join(" | ", dialog.Messages));
            foreach (var row in w.BeforeRows)
            {
                if (unitMode) row.UnitNumberField!.Value = "1";
                else row.FieldOf(m).Value = "1";
            }

            AL.ViewModels.FieldEntry Field(string name) => w.Fields.Concat(w.OperationFields).First(f => f.Name == name);
            var basePath = $"{Lang.T(m.Field)} / {_db.Repo.GetMeasureUnits().Single(u => u.Measure == m && u.IsBase).Name.ToLower(System.Globalization.CultureInfo.CurrentCulture)}";
            if (unitMode)
            {
                Pick(Field("Единица измерения"), basePath);
                if (mix)
                {
                    Assert.Equal("2", Field("Число").Value); // предложение – сумма взятого
                }

                Field("Число").Value = "2";
            }
            else
            {
                if (mix)
                {
                    Assert.Equal("2", Field(m.Field).Value);
                }

                foreach (var other in Measures.All.Where(x => !x.IsMoney && x != m))
                {
                    if (w.Fields.Any(f => f.Name == other.Field)) Field(other.Field).Value = string.Empty;
                }

                Field(m.Field).Value = "2";
            }

            // Вписано больше суммы взятого – отказ (замечание пользователя: «1 кг + 1 кг, вписал 3 – должна была запретить»).
            void SetResult(string value)
            {
                if (unitMode)
                {
                    Field("Число").Value = value;
                    return;
                }

                foreach (var other in Measures.All.Where(x => !x.IsMoney && x != m))
                {
                    if (w.Fields.Any(f => f.Name == other.Field)) Field(other.Field).Value = string.Empty;
                }

                Field(m.Field).Value = value;
            }

            SetResult("3");
            dialog.Messages.Clear();
            Assert.False(w.TryCommit());
            Assert.Empty(dialog.Messages); // первая ошибка — мигание без сообщения (19.11.2026)
            var resultField = Field(unitMode ? "Число" : m.Field);
            Assert.True(resultField.Invalid);
            Assert.Equal("3", resultField.Value);
            Assert.Equal(2, _db.LiveObjectIds().Count);

            Assert.False(w.TryCommit());
            _out.WriteLine(string.Join(" | ", dialog.Messages));
            Assert.Contains("равняться", Assert.Single(dialog.Messages), StringComparison.Ordinal);
            Assert.Equal("3", resultField.Value);
            Assert.Equal(2, _db.LiveObjectIds().Count); // ничего не записано
            SetResult("2");

            Assert.True(w.TryCommit(), string.Join(" | ", dialog.Messages));
            var live = _db.Repo.Query(
                $"SELECT so.[Название], o.[{m.Column}] FROM [Объекты] AS o INNER JOIN [Справочник объектов] AS so ON o.[Объект] = so.[ID] WHERE o.[Дата выбытия] IS NULL",
                Array.Empty<object?>()).Rows.Cast<System.Data.DataRow>()
                .ToDictionary(r => (string)r[0], r => Convert.ToDecimal(r[1]));
            _out.WriteLine(string.Join(" | ", live.Select(kv => $"{kv.Key}={kv.Value}")));
            Assert.Equal(1m, live["Помидоры"]);
            Assert.Equal(29m, live["Кабачок"]);
            Assert.Equal(2m, live.Single(kv => kv.Key.StartsWith("Помидоры-Кабачок", StringComparison.Ordinal)).Value);
        }
        finally
        {
            UserSettings.Current.ForceCostCalculation = force;
        }
    }

    /// <summary>
    /// ф) «РАЗРЕЗАТЬ/РАЗДЕЛИТЬ» В НОВОМ ИНТЕРФЕЙСЕ (решения пользователя, 05.10.2026): «Было» – «Число» в единице названия и «Ед.»
    /// (выбор пересчитывает число); «Станет» – у частей «Число» и «Единица измерения», правка числа делит величину по-прежнему;
    /// сопутствующая масса штучного делится пропорционально количеству части; единица другого формата делает весовую часть штучной.
    /// </summary>
    [Fact]
    public void ф_Разрезать_число_и_единица()
    {
        var force = UserSettings.Current.ForceCostCalculation;
        UserSettings.Current.ForceCostCalculation = false;
        try
        {
            var units = _db.Repo.GetMeasureUnits();
            int UnitId(Measure m, string name) => units.Single(u => u.Measure == m
                && string.Equals(u.Name, name, StringComparison.CurrentCultureIgnoreCase)).Id;
            int Add(string name, Amounts values)
            {
                var refId = _db.Repo.InsertReturningId("Справочник объектов", new System.Collections.Generic.Dictionary<string, object?> { ["Название"] = name });
                var t = DateTime.Now.AddMinutes(-10);
                t = t.AddTicks(-(t.Ticks % TimeSpan.TicksPerMinute));
                _db.Repo.AddObjectsWithMerge(_db.Me, null, t, new[] { new ObjectAddData(refId, t, null, null, null, Values: values) },
                    Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
                return _db.LiveObjectIds().Max();
            }

            static double N(string? s) => string.IsNullOrWhiteSpace(s) ? 0d : double.Parse(s);

            double MassOf(string name) => Convert.ToDouble(_db.Repo.Query(
                "SELECT o.[Масса] FROM [Объекты] AS o INNER JOIN [Справочник объектов] AS so ON o.[Объект] = so.[ID] WHERE so.[Название] = ? AND o.[Дата выбытия] IS NULL",
                new object?[] { name }).Rows[0][0]);

            AL.ViewModels.SplitOperationViewModel Open(int id, out MainHost.DialogStub dialog)
            {
                dialog = new MainHost.DialogStub();
                var w = new AL.ViewModels.SplitOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                    dialog, new MainHost.ShellStub(), id) { UnitInput = true };
                Assert.True(w.Load(), string.Join(" | ", dialog.Messages));
                return w;
            }

            // Весовой «Песок» 2000 кг, единица названия – тонна.
            var sand = Add("Песок", Amounts.Single(Measures.Mass, 2000m));
            _db.Repo.SetNameUnit("Песок", UnitId(Measures.Mass, "тонна"));
            var w = Open(sand, out var dialog);

            // «Было»: 2 т; в килограммах – 2000. Полей измерителей нет.
            var beforeNumber = w.BeforeFields.Single(f => f.Name == "Число");
            var beforeUnit = w.BeforeFields.Single(f => f.Name == "Ед.");
            Assert.DoesNotContain(w.BeforeFields, f => f.Name == "Масса");
            Assert.Equal("2", beforeNumber.Value);
            beforeUnit.SelectedUnit = beforeUnit.UnitItems!.Single(c => c.Path == "килограмм");
            Assert.Equal("2000", beforeNumber.Value);

            // «Станет»: части по 1 т; единицы – масса и штуки.
            var p0 = w.Parts[0];
            var p1 = w.Parts[1];
            Assert.Equal("Масса / тонна", p0.UnitField!.SelectedUnit!.Path);
            Assert.Contains(p0.UnitField.UnitItems!, c => c.Path == "Количество / штуки");
            Assert.Equal("1", p0.UnitNumberField!.Value);
            Assert.DoesNotContain(p0.FormFields, f => f.Name == "Масса");
            Assert.Contains(p0.FormFields, f => f.Name == "Число");

            // Правка числа делит массу: 0,5 т и 1,5 т.
            p0.UnitNumberField.Value = "0,5";
            Assert.Equal(500d, N(p0.MassField.Value));
            Assert.Equal("1,5", p1.UnitNumberField!.Value);

            // В килограммах у части – то же самое.
            p1.UnitField!.SelectedUnit = p1.UnitField.UnitItems!.Single(c => c.Path == "Масса / килограмм");
            Assert.Equal("1500", p1.UnitNumberField.Value);

            Assert.True(w.TryCommit(), string.Join(" | ", dialog.Messages));
            Assert.Equal(500d, MassOf("Песок, часть 1"));
            Assert.Equal(1500d, MassOf("Песок, часть 2"));

            // Весовая часть → штучная: единица «штуки», число 4 – часть в штуках, её масса ноль, у второй – прежняя.
            var clay = Add("Глина", Amounts.Single(Measures.Mass, 30m));
            w = Open(clay, out dialog);
            p0 = w.Parts[0];
            p1 = w.Parts[1];
            Assert.Equal("15", p1.UnitNumberField!.Value);
            p0.UnitField!.SelectedUnit = p0.UnitField.UnitItems!.Single(c => c.Path == "Количество / штуки");
            p0.UnitNumberField!.Value = "4";
            Assert.Equal("4", p0.QtyField.Value);
            Assert.Equal(0d, N(p0.MassField.Value));
            Assert.Equal(15d, N(p1.MassField.Value));
            Assert.True(w.TryCommit(), string.Join(" | ", dialog.Messages));
            Assert.Equal(4, Convert.ToInt32(Obj("Глина, часть 1")["Количество"]));
            Assert.Equal(15d, MassOf("Глина, часть 2"));

            // Штучный «Стол» 1 шт. массой 40 кг: части по 1 шт.; количество 3 у первой – масса 30 и 10 (по количеству).
            var table = Add("Стол", Amounts.Of(1, 40d, 0m));
            w = Open(table, out dialog);
            p0 = w.Parts[0];
            p1 = w.Parts[1];
            Assert.Equal("штуки", p0.UnitField!.SelectedUnit!.Path);
            Assert.Equal("1", p0.UnitNumberField!.Value);
            Assert.Equal(20d, N(p0.MassField.Value));
            p0.UnitNumberField.Value = "3";
            Assert.Equal(30d, N(p0.MassField.Value));
            Assert.Equal(10d, N(p1.MassField.Value));
            Assert.True(w.TryCommit(), string.Join(" | ", dialog.Messages));
            Assert.Equal(30d, MassOf("Стол, часть 1"));
            Assert.Equal(10d, MassOf("Стол, часть 2"));
        }
        finally
        {
            UserSettings.Current.ForceCostCalculation = force;
        }
    }

    /// <summary>
    /// х) ОСТАЛЬНЫЕ ОКНА ДЕЙСТВИЙ (решение пользователя, 05.10.2026): строки, подключаемые через ShownMeasures, при галочке нового
    /// интерфейса получают «Число» (в единице названия) и «Ед.» вместо полей измерителей; правка числа – правка величины.
    /// </summary>
    [Fact]
    public void х_Окна_действий_число_и_единица()
    {
        var force = UserSettings.Current.ForceCostCalculation;
        var mode = UserSettings.Current.NumberUnitMode;
        UserSettings.Current.ForceCostCalculation = false;
        UserSettings.Current.NumberUnitMode = true; // только в памяти: settings.json пользователя не трогаем
        try
        {
            var sack = _db.Repo.AddMeasureUnit(Measures.Mass, "", "мешок", 7);
            var units = _db.Repo.GetMeasureUnits();
            int Add(string name, Amounts values)
            {
                var refId = _db.Repo.InsertReturningId("Справочник объектов", new System.Collections.Generic.Dictionary<string, object?> { ["Название"] = name });
                var t = DateTime.Now.AddMinutes(-10);
                t = t.AddTicks(-(t.Ticks % TimeSpan.TicksPerMinute));
                _db.Repo.AddObjectsWithMerge(_db.Me, null, t, new[] { new ObjectAddData(refId, t, null, null, null, Values: values) },
                    Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
                return _db.LiveObjectIds().Max();
            }

            double MassOf(string name) => Convert.ToDouble(_db.Repo.Query(
                "SELECT Sum(o.[Масса]) FROM [Объекты] AS o INNER JOIN [Справочник объектов] AS so ON o.[Объект] = so.[ID] WHERE so.[Название] = ? AND o.[Дата выбытия] IS NULL",
                new object?[] { name }).Rows[0][0]);

            var sand = Add("Песок", Amounts.Single(Measures.Mass, 2000m));
            _db.Repo.SetNameUnit("Песок", units.Single(u => u.Measure == Measures.Mass
                && string.Equals(u.Name, "тонна", StringComparison.CurrentCultureIgnoreCase)).Id);
            UnitShow.Init(_db.Repo);
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };

            // «Удалить»: «Было» – 2 т; 0,5 т – удаляется 500 кг.
            var dialog = new MainHost.DialogStub();
            var del = new AL.ViewModels.DeleteOperationViewModel(_db.Repo, state, dialog, new MainHost.ShellStub(), new[] { sand });
            Assert.True(del.Load(), string.Join(" | ", dialog.Messages));
            var row = del.BeforeRows.Single();
            Assert.Equal("2", row.UnitNumberField!.Value);
            Assert.Equal("тонна", row.UnitField!.SelectedUnit!.Path);
            Assert.Contains(row.FormFields, f => f.Name == "Число");
            Assert.DoesNotContain(row.FormFields, f => f.Name == "Масса");
            row.UnitNumberField.Value = "0,5";
            Assert.Equal(500d, double.Parse(row.MassField.Value));
            Assert.True(del.TryCommit(), string.Join(" | ", dialog.Messages));
            Assert.Equal(1500d, MassOf("Песок"));

            // «Изменить»: «Было» и «Станет» – в тоннах.
            sand = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Песок").Id;
            dialog = new MainHost.DialogStub();
            var modify = new AL.ViewModels.ModifyOperationViewModel(_db.Repo, state, dialog, new MainHost.ShellStub(), new[] { sand });
            Assert.True(modify.Load(), string.Join(" | ", dialog.Messages));
            Assert.Equal("1,5", modify.BeforeRows.Single().UnitNumberField!.Value);
            Assert.Equal("1,5", modify.AfterRows.Single().UnitNumberField!.Value);
            Assert.DoesNotContain(modify.AfterRows.Single().FormFields, f => f.Name == "Масса");

            // «Изменить», «Станет»: список – все неденежные форматы, чужой формат при известном названии притушен.
            var afterUnit = modify.AfterRows.Single().UnitField!;
            Assert.Contains(afterUnit.UnitItems!, c => c.Path == "Количество / штуки" && !c.IsAvailable);
            Assert.Contains(afterUnit.UnitItems!, c => c.Path == "Масса / килограмм" && c.IsAvailable);
            var after = modify.AfterRows.Single();
            var number = after.UnitNumberField!;
            var massBeforeUnitChange = after.MassField.Value;
            afterUnit.SelectedUnit = afterUnit.UnitItems!.Single(c => c.Unit?.Id == sack);
            Assert.Equal("214,2857", number.DisplayValue);
            number.DisplayValue = "214,2857"; // редактор закрылся без изменения видимого текста
            Assert.Equal(massBeforeUnitChange, after.MassField.Value);
            afterUnit.SelectedUnit = afterUnit.UnitItems!.Single(c => c.Unit?.Name == "килограмм");
            Assert.Equal("1500", number.DisplayValue);

            // Передача своему субъекту: 0,5 т из 1,5 т.
            dialog = new MainHost.DialogStub();
            var give = new AL.ViewModels.ExchangeOperationViewModel(_db.Repo, dialog, new MainHost.ShellStub(), _db.Me, "Я сам",
                _db.AddSubject("Павел", own: true), "Павел", new[] { sand }, Array.Empty<int>(), operationNumber: 11);
            Assert.True(give.Load(), string.Join(" | ", dialog.Messages));
            var given = give.BeforeRows.Single();
            Assert.Equal("1,5", given.UnitNumberField!.Value);
            given.UnitNumberField.Value = "0,5";
            Assert.Equal(500d, double.Parse(given.MassField.Value));
            Assert.True(give.TryCommit(), string.Join(" | ", dialog.Messages));
            Assert.Equal(1000d, _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Песок" && i.SubjectId == _db.Me).Mass);
            Assert.Equal(1500d, MassOf("Песок")); // 500 кг – у Павла
        }
        finally
        {
            UserSettings.Current.ForceCostCalculation = force;
            UserSettings.Current.NumberUnitMode = mode;
        }
    }

    /// <summary>
    /// ц) РАЗМЕТКИ ОКОН ДЕЙСТВИЙ В НОВОМ ИНТЕРФЕЙСЕ: таблицы «Было»/«Станет» показывают «Число» и «Ед.» (в ячейке – список
    /// единиц), столбцы измерителей скрыты; окна открываются без падений (ресурсы шаблона находятся).
    /// </summary>
    [Fact]
    public void ц_Разметки_окон_действий()
        => UiThread.Run(() =>
        {
            var force = UserSettings.Current.ForceCostCalculation;
            var mode = UserSettings.Current.NumberUnitMode;
            UserSettings.Current.ForceCostCalculation = false;
            UserSettings.Current.NumberUnitMode = true; // только в памяти
            try
            {
                var refId = _db.Repo.InsertReturningId("Справочник объектов", new System.Collections.Generic.Dictionary<string, object?> { ["Название"] = "Песок" });
                var t = DateTime.Now.AddMinutes(-10);
                t = t.AddTicks(-(t.Ticks % TimeSpan.TicksPerMinute));
                _db.Repo.AddObjectsWithMerge(_db.Me, null, t,
                    new[] { new ObjectAddData(refId, t, null, null, null, Values: Amounts.Single(Measures.Mass, 2000m)) },
                    Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
                var sand = _db.LiveObjectIds().Max();
                UnitShow.Init(_db.Repo);
                var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };

                void Check(string title, object vm, System.Windows.FrameworkElement view)
                {
                    view.DataContext = vm;
                    var window = new System.Windows.Window { Content = view, Width = 1200, Height = 700, ShowActivated = false,
                        WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
                    window.Show();
                    try
                    {
                        UiThread.DoEvents();
                        UiThread.DoEvents();
                        var grids = All<DataGrid>(window)
                            .Where(g => g.Columns.Any(c => c.Header?.ToString() == "Число")).ToList();
                        Assert.True(grids.Count > 0, title + ": нет таблицы с «Числом»");
                        var shown = grids.Where(g => g.IsVisible).ToList();
                        // Показана форма (один объект) – в её строках «Число» и «Ед.», полей измерителей нет.
                        var forms = All<DataGrid>(window).Where(g => g.IsVisible)
                            .Select(g => g.Items.OfType<AL.ViewModels.FieldEntry>().Select(f => f.Name).ToList())
                            .Where(names => names.Contains("Число")).ToList();
                        foreach (var names in forms)
                        {
                            _out.WriteLine($"{title} (форма): {string.Join(" | ", names)}");
                            Assert.DoesNotContain("Масса", names);
                        }

                        Assert.True(shown.Count + forms.Count > 0, title + ": «Число» не видно ни в таблице, ни в форме");
                        foreach (var g in shown)
                        {
                            var headers = g.Columns.Where(c => c.Visibility == System.Windows.Visibility.Visible)
                                .Select(c => c.Header?.ToString()).ToList();
                            _out.WriteLine($"{title}: {string.Join(" | ", headers)}");
                            Assert.Contains("Число", headers);
                            Assert.Contains("Ед.", headers);
                            Assert.DoesNotContain("М", headers);
                            if (g.Items.Count > 0)
                            {
                                Assert.True(All<ComboBox>(g).Any(), title + ": в «Ед.» нет списка");
                            }
                        }
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                var dialog = new MainHost.DialogStub();
                var del = new AL.ViewModels.DeleteOperationViewModel(_db.Repo, state, dialog, new MainHost.ShellStub(), new[] { sand });
                Assert.True(del.Load(), string.Join(" | ", dialog.Messages));
                Check("Удалить", del, new DeleteOperationView());

                var modify = new AL.ViewModels.ModifyOperationViewModel(_db.Repo, state, dialog, new MainHost.ShellStub(), new[] { sand });
                Assert.True(modify.Load(), string.Join(" | ", dialog.Messages));
                Check("Изменить", modify, new ModifyOperationView());

                var give = new AL.ViewModels.ExchangeOperationViewModel(_db.Repo, dialog, new MainHost.ShellStub(), _db.Me, "Я сам",
                    _db.AddSubject("Павел", own: true), "Павел", new[] { sand }, Array.Empty<int>(), operationNumber: 11);
                Assert.True(give.Load(), string.Join(" | ", dialog.Messages));
                Check("Передать", give, new ExchangeOperationView());
            }
            finally
            {
                UserSettings.Current.ForceCostCalculation = force;
                UserSettings.Current.NumberUnitMode = mode;
            }
        });

    /// <summary>
    /// ш) ОКНА С ВВОДОМ ПО НАЗВАНИЮ И «АКТУАЛИЗИРОВАТЬ» (решение пользователя, 05.10.2026): показ – «Число» и «Единица измерения»
    /// (поля измерителей – данные окна); известное название запирает чужие форматы – выбор переходит на его формат и единицу.
    /// </summary>
    [Fact]
    public void ш_Ввод_по_названию_и_актуализация()
    {
        var force = UserSettings.Current.ForceCostCalculation;
        var mode = UserSettings.Current.NumberUnitMode;
        UserSettings.Current.ForceCostCalculation = false;
        UserSettings.Current.NumberUnitMode = true; // только в памяти
        try
        {
            var units = _db.Repo.GetMeasureUnits();
            var refId = _db.Repo.InsertReturningId("Справочник объектов", new System.Collections.Generic.Dictionary<string, object?> { ["Название"] = "Песок" });
            var t = DateTime.Now.AddMinutes(-10);
            t = t.AddTicks(-(t.Ticks % TimeSpan.TicksPerMinute));
            _db.Repo.AddObjectsWithMerge(_db.Me, null, t,
                new[] { new ObjectAddData(refId, t, null, null, null, Values: Amounts.Single(Measures.Mass, 2000m)) },
                Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
            _db.Repo.SetNameUnit("Песок", units.Single(u => u.Measure == Measures.Mass
                && string.Equals(u.Name, "тонна", StringComparison.CurrentCultureIgnoreCase)).Id);
            UnitShow.Init(_db.Repo);
            var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
            double MassOfMe() => _db.Repo.GetObjectsInfo(_db.LiveObjectIds())
                .Where(i => i.Name.Trim() == "Песок" && i.SubjectId == _db.Me && !i.Planned).Sum(i => i.Mass ?? 0d);

            // Ручное выбытие: «Песок» – формат и единица названия; 0,5 т.
            var dialog = new MainHost.DialogStub();
            var dep = new AL.ViewModels.ManualDepartureViewModel(_db.Repo, state, dialog, new MainHost.ShellStub());
            var shown = dep.ShownObjectFields;
            Assert.DoesNotContain(shown, f => f.Name == "Масса");
            F(shown, "Название").Value = "Песок";
            Assert.Equal("Масса / тонна", F(shown, "Единица измерения").SelectedUnit!.Path);
            Assert.Contains(F(shown, "Единица измерения").UnitItems!, c => c.Path == "Количество / штуки" && !c.IsAvailable);
            F(shown, "Число").Value = "0,5";
            Assert.Equal(500d, double.Parse(F(dep.ObjectFields, "Масса").Value));
            Assert.True(dep.TryCommit(), string.Join(" | ", dialog.Messages));
            Assert.Equal(1500d, MassOfMe());

            // Ввод по названиям (сделка): то же правило.
            dialog = new MainHost.DialogStub();
            var deal = new AL.ViewModels.ManualExchangeViewModel(_db.Repo, state, dialog, new MainHost.ShellStub(),
                _db.AddSubject("Павел", own: true), "Павел");
            var give = deal.ShownGiveFields;
            Assert.DoesNotContain(give, f => f.Name == "Масса");
            F(give, "Название").Value = "Песок";
            Assert.Equal("Масса / тонна", F(give, "Единица измерения").SelectedUnit!.Path);
            F(give, "Число").Value = "0,25";
            Assert.Equal(250d, double.Parse(F(deal.GiveFields, "Масса").Value));

            // «Актуализировать»: плановый «Гравий» 3000 кг – «Было» и «Станет» числом и единицей; 1 т – часть.
            var gravelRef = _db.Repo.InsertReturningId("Справочник объектов", new System.Collections.Generic.Dictionary<string, object?> { ["Название"] = "Гравий" });
            _db.Repo.SetNameUnit("Гравий", units.Single(u => u.Measure == Measures.Mass
                && string.Equals(u.Name, "тонна", StringComparison.CurrentCultureIgnoreCase)).Id);
            var future = DateTime.Today.AddDays(9).AddHours(12);
            _db.Repo.AddObjectsWithMerge(_db.Me, null, t,
                new[] { new ObjectAddData(gravelRef, future, null, null, null, Values: Amounts.Single(Measures.Mass, 3000m)) },
                Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
            UnitShow.Refresh();
            var gravel = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Гравий").Id;
            dialog = new MainHost.DialogStub();
            var act = new AL.ViewModels.ActualizeOperationViewModel(_db.Repo, state, dialog, new MainHost.ShellStub(), new[] { gravel });
            Assert.True(act.Load(), string.Join(" | ", dialog.Messages));
            var plan = act.Sides[0].ObjectFields;
            var fact = act.Sides[1].ObjectFields;
            Assert.DoesNotContain(plan, f => f.Name == "Масса");
            Assert.Equal("3", F(plan, "Число").Value);
            Assert.Equal("3", F(fact, "Число").Value);
            F(plan, "Число").Value = "1";
            Assert.Equal("1", F(fact, "Число").Value);
        }
        finally
        {
            UserSettings.Current.ForceCostCalculation = force;
            UserSettings.Current.NumberUnitMode = mode;
        }
    }

    /// <summary>
    /// щ) СПИСОК ЕДИНИЦ НА СЕРОМ ВЫДЕЛЕНИИ – ЧЁРНЫЙ ТЕКСТ (замечание пользователя, 05.10.2026: список раскрыли и убрали, строка
    /// выделена серым, а текст белый – не виден). Белый – только на синем (активном) выделении, как у прочих ячеек.
    /// </summary>
    [Fact]
    public void щ_Список_единиц_на_сером_выделении_чёрный()
        => UiThread.Run(() =>
        {
            var field = new AL.ViewModels.FieldEntry
            {
                Name = "Ед.", IconKind = "UnitView", Value = "килограмм",
                ViewItems = new[] { "килограмм", "тонна" }
            };
            var grid = new DataGrid { AutoGenerateColumns = false, ItemsSource = new[] { field } };
            grid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "Значение",
                CellTemplate = (System.Windows.DataTemplate)System.Windows.Application.Current.FindResource("FormIcon_UnitView")
            });
            var other = new System.Windows.Controls.TextBox();
            var panel = new StackPanel();
            panel.Children.Add(other);
            panel.Children.Add(grid);
            var window = new System.Windows.Window { Content = panel, Width = 600, Height = 300, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            try
            {
                UiThread.DoEvents();
                grid.SelectedItem = field;
                other.Focus(); // фокус вне таблицы – выделение серое
                UiThread.DoEvents();
                var combo = All<ComboBox>(grid).Single();
                Assert.False(System.Windows.Controls.Primitives.Selector.GetIsSelectionActive(
                    (System.Windows.DependencyObject)grid.ItemContainerGenerator.ContainerFromItem(field)), "выделение должно быть неактивным");
                var white = combo.Foreground is System.Windows.Media.SolidColorBrush b && b.Color == System.Windows.Media.Colors.White;
                Assert.False(white, "на сером выделении текст списка белый – его не видно");
            }
            finally
            {
                window.Close();
            }
        });

    /// <summary>
    /// ъ) ПОЧЕМУ НЕЛЬЗЯ ВЗЯТЬ ЧАСТЬ – ПОДСКАЗКА (просьба пользователя, 05.10.2026: «из „Помидоры-Кабачок“ при удалении нельзя изъять
    /// часть – странная ошибка»): собранный (составной, 1 шт.) берётся только целиком – на запертом «Числе» подсказка с причиной,
    /// и в модели, и на ячейке окна; одна штука элементарного – своя подсказка; у весового часть берётся – подсказки нет.
    /// </summary>
    [Fact]
    public void ъ_Подсказка_почему_нельзя_взять_часть()
        => UiThread.Run(() =>
        {
            var force = UserSettings.Current.ForceCostCalculation;
            var mode = UserSettings.Current.NumberUnitMode;
            UserSettings.Current.ForceCostCalculation = false;
            UserSettings.Current.NumberUnitMode = true; // только в памяти
            try
            {
                int Add(string name, Amounts values)
                {
                    var refId = _db.Repo.InsertReturningId("Справочник объектов", new System.Collections.Generic.Dictionary<string, object?> { ["Название"] = name });
                    var t = DateTime.Now.AddMinutes(-30);
                    t = t.AddTicks(-(t.Ticks % TimeSpan.TicksPerMinute));
                    _db.Repo.AddObjectsWithMerge(_db.Me, null, t, new[] { new ObjectAddData(refId, t, null, null, null, Values: values) },
                        Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
                    return _db.LiveObjectIds().Max();
                }

                UnitShow.Init(_db.Repo);
                var state = new MainHost.StateStub { CurrentSubjectId = _db.Me };
                var a = Add("Помидоры", Amounts.Single(Measures.Mass, 2m));
                var b = Add("Кабачок", Amounts.Single(Measures.Mass, 3m));
                var dialog = new MainHost.DialogStub();
                var merge = new AL.ViewModels.MergeOperationViewModel(_db.Repo, state, dialog, new MainHost.ShellStub(), new[] { a, b }, mix: false) { UnitInput = true };
                Assert.True(merge.Load(), string.Join(" | ", dialog.Messages));
                Assert.True(merge.TryCommit(), string.Join(" | ", dialog.Messages));
                var bolt = Add("Болт", Amounts.Single(Measures.Qty, 1m));
                var sand = Add("Песок", Amounts.Single(Measures.Mass, 10m));
                var infos = _db.Repo.GetObjectsInfo(_db.LiveObjectIds());
                var assembled = infos.Single(i => i.Composite).Id;

                AL.ViewModels.MergePartRowViewModel Row(int id, out AL.ViewModels.DeleteOperationViewModel del)
                {
                    var d = new MainHost.DialogStub();
                    del = new AL.ViewModels.DeleteOperationViewModel(_db.Repo, state, d, new MainHost.ShellStub(), new[] { id });
                    Assert.True(del.Load(), string.Join(" | ", d.Messages));
                    return del.BeforeRows.Single();
                }

                var composite = Row(assembled, out var delComposite);
                Assert.True(composite.UnitNumberField!.IsReadOnly);
                Assert.Equal(AL.ViewModels.MergePartRowViewModel.CompositeSingleTip, composite.UnitNumberField.LockTip);
                Assert.Equal(AL.ViewModels.MergePartRowViewModel.SingleTip, Row(bolt, out _).UnitNumberField!.LockTip);
                var weight = Row(sand, out _);
                Assert.False(weight.UnitNumberField!.IsReadOnly);
                Assert.Null(weight.UnitNumberField.LockTip);

                // Окно: ячейка «Числа» (форма – один объект) показывает причину подсказкой.
                var view = new DeleteOperationView { DataContext = delComposite };
                var window = new System.Windows.Window { Content = view, Width = 1200, Height = 700, ShowActivated = false,
                    WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
                window.Show();
                try
                {
                    UiThread.DoEvents();
                    UiThread.DoEvents();
                    var tips = All<DataGridCell>(window)
                        .Where(c => c.IsVisible && (ReferenceEquals(c.DataContext, composite.UnitNumberField) || ReferenceEquals(c.DataContext, composite)))
                        .Select(c => c.ToolTip as string).ToList();
                    Assert.Contains(AL.ViewModels.MergePartRowViewModel.CompositeSingleTip, tips);
                }
                finally
                {
                    window.Close();
                }
            }
            finally
            {
                UserSettings.Current.ForceCostCalculation = force;
                UserSettings.Current.NumberUnitMode = mode;
            }
        });

    /// <summary>
    /// ы) НОВАЯ ВАЛЮТА – ЕДИНИЦА ЭТО САМА ВАЛЮТА (решение пользователя, 06.10.2026: «доллар» при валюте «доллары» заводил вторую
    /// единицу с соотношением 1): набрали новую валюту – «Единица измерения» = валюта, «Соотношение» = 1, оба поля заперты, запись
    /// даёт одну основную единицу; вернули известную валюту – поля открыты и пусты.
    /// </summary>
    [Fact]
    public void ы_Новая_валюта_единица_это_сама_валюта()
        => UiThread.Run(() =>
        {
            var dialog = new MainHost.DialogStub();
            var panel = new MeasureUnitsPanel(_db.Repo, new MainHost.ShellStub(), dialog, startMeasure: Measures.Sum);
            var fields = panel.NewUnitFields(Measures.Sum, "Рубли");
            AL.ViewModels.FieldEntry Fld(string name) => fields.Single(f => f.Name == name);
            Assert.False(Fld("Единица измерения").IsReadOnly);
            Assert.False(Fld("Соотношение").IsReadOnly);

            Fld("Валюта").Value = "доллары";
            Assert.Equal("доллары", Fld("Единица измерения").Value);
            Assert.Equal("1", Fld("Соотношение").Value);
            Assert.True(Fld("Единица измерения").IsReadOnly);
            Assert.True(Fld("Соотношение").IsReadOnly);

            Fld("Валюта").Value = "Евро";
            Fld("Валюта").Value = "Рубли";
            Assert.False(Fld("Единица измерения").IsReadOnly);
            Assert.Equal(string.Empty, Fld("Единица измерения").Value);
            Assert.Equal(string.Empty, Fld("Соотношение").Value);

            Fld("Валюта").Value = "доллары";
            Assert.True(panel.AddMoneyUnit(fields, out _, out _), string.Join(" | ", dialog.Messages));
            var dollars = _db.Repo.GetMeasureUnits().Where(u => u.Measure.IsMoney
                && string.Equals(u.Currency, "доллары", StringComparison.CurrentCultureIgnoreCase)).ToList();
            Assert.Single(dollars);
            Assert.True(dollars[0].IsBase);
        });

    /// <summary>
    /// ю) ДЕНЬГИ НЕОСНОВНОЙ ВАЛЮТЫ С ЦЕНОЙ – В «ЕД.» И ЕДИНИЦЫ ОСНОВНОЙ ВАЛЮТЫ (ошибка пользователя, 06.10.2026): у денег
    /// собственный измеритель – номинал, и рубли – тот же номинал, поэтому перебор «других форматов» до перевода по цене не
    /// доходил: у «евро» в списке была одна единица. 300 евро по цене 100 – 30 000 рублей, 3 000 000 копеек.
    /// </summary>
    [Fact]
    public void ю_Деньги_неосновной_валюты_переводятся_по_цене()
    {
        _db.Repo.GetMeasureUnits();
        var euro = _db.Repo.InsertReturningId("Справочник объектов",
            new System.Collections.Generic.Dictionary<string, object?> { ["Название"] = "Налик валютный" });
        _db.Repo.SetObjectCurrency("Налик валютный", "Евро");
        _db.Repo.SetNamePrice(euro, 100m, new DateTime(2026, 1, 1));
        var rub = _db.Repo.InsertReturningId("Справочник объектов",
            new System.Collections.Generic.Dictionary<string, object?> { ["Название"] = "Налик" });
        _db.Repo.SetObjectCurrency("Налик", "Рубли");
        var moment = new DateTime(2026, 2, 1, 10, 0, 0);
        var none = Array.Empty<PhaseValueData>();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(euro, moment, null, null, 300m), new ObjectAddData(rub, moment, null, null, 2000m) },
            none, none);

        var mode = UserSettings.Current.NumberUnitMode;
        UserSettings.Current.NumberUnitMode = true;
        try
        {
            var vm = new AL.ViewModels.CurrentObjectsViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                new MainHost.DialogStub());
            vm.Load();
            AL.ViewModels.NumberUnitPreview.UnitChoices Choices(string name)
                => (AL.ViewModels.NumberUnitPreview.UnitChoices)vm.View!.Table!.Rows.Cast<System.Data.DataRow>()
                    .Single(r => (string)r["Название"] == name)[AL.ViewModels.NumberUnitPreview.ChoicesColumn];

            var e = Choices("Налик валютный");
            _out.WriteLine("Евро: " + string.Join(", ", e.Labels.Select(l => $"{l}={e.Values[l]}")));
            Assert.Equal(300m, e.Values["евро"]);
            Assert.Equal(30000m, e.Values["рубли"]);
            Assert.Equal(3000000m, e.Values["копейки"]);
            Assert.Equal(AL.ViewModels.NumberUnitPreview.SeparatorItem, e.Items[e.Items.IndexOf("евро") + 1]);

            // Основная валюта – только свои единицы, повторов нет.
            var r = Choices("Налик");
            Assert.Equal(new[] { "рубли", "копейки" }, r.Labels);
        }
        finally
        {
            UserSettings.Current.NumberUnitMode = mode;
        }
    }

    /// <summary>
    /// я) ОКНО, ОТКРЫТОЕ ИЗНУТРИ ЗАПИСИ, – БЕЗ КУРСОРА ОЖИДАНИЯ (ошибка пользователя, 06.10.2026): «???» в «Добавить»
    /// открывает окно единиц изнутри записи (busy-область), и всё время выбора валюты мышь крутила кружок. Окно ждёт
    /// пользователя – часы сняты на время показа и возвращаются после, пока запись не кончилась.
    /// </summary>
    [Fact]
    public void я_Окно_изнутри_записи_без_часов()
        => UiThread.Run(() =>
        {
            var shell = new ShellHost();
            System.Windows.Input.Cursor? inside = System.Windows.Input.Cursors.Arrow;
            System.Windows.Input.Cursor? after;
            using (UiBusy.Scope())
            {
                System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() =>
                {
                    inside = System.Windows.Input.Mouse.OverrideCursor;
                    shell.CloseModal(true);
                }), System.Windows.Threading.DispatcherPriority.Background);
                shell.ShowModal(new object(), blocksMenu: false);
                after = System.Windows.Input.Mouse.OverrideCursor;
            }

            Assert.Null(inside);
            Assert.Equal(System.Windows.Input.Cursors.Wait, after);
            Assert.Null(System.Windows.Input.Mouse.OverrideCursor);
        });

    /// <summary>
    /// ТЕСТ 415 (просьба пользователя, 21.10.2026): закрытый список «Единица измерения» пролистывается (стрелки, колёсико) только по
    /// допустимым единицам – заголовок формата («Количество», «Масса») и недоступное пропускаются в сторону листания; дальше
    /// допустимых нет – остаётся прежний пункт.
    /// </summary>
    [Fact]
    public void Тест415_заголовки_формата_не_пролистываются()
        => UiThread.Run(() =>
        {
            var w = Window(out _);
            var unit = F(w.BuildOperationFieldsFor(null), "Единица измерения");
            var items = unit.UnitItems!;
            var host = new System.Windows.Controls.ContentControl
            {
                Content = unit,
                ContentTemplate = (System.Windows.DataTemplate)System.Windows.Application.Current.FindResource("FormIcon_UnitPicker")
            };
            var window = new System.Windows.Window { Content = host, Width = 400, Height = 200, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            try
            {
                UiThread.DoEvents();
                var box = UiThread.Find<System.Windows.Controls.ComboBox>(host).Single();

                // Вниз – на заголовок «Количество»: встаёт первая единица количества.
                var header = items.First(i => i.IsHeader && i.Text == "Количество");
                box.SelectedItem = header;
                var chosen = (AL.ViewModels.UnitChoice)box.SelectedItem;
                Assert.True(chosen.IsSelectable, $"встал «{chosen.Text}»");
                Assert.True(items.ToList().IndexOf(chosen) > items.ToList().IndexOf(header));
                Assert.Same(chosen, unit.SelectedUnit);

                // Вверх – на заголовок «Масса» снизу: встаёт ближайшая единица выше.
                var massHeader = items.First(i => i.IsHeader && i.Text == "Масса");
                var firstMass = items[items.ToList().IndexOf(massHeader) + 1];
                box.SelectedItem = firstMass;
                box.SelectedItem = massHeader;
                var up = (AL.ViewModels.UnitChoice)box.SelectedItem;
                Assert.True(up.IsSelectable && items.ToList().IndexOf(up) < items.ToList().IndexOf(massHeader), $"встал «{up.Text}»");
                Assert.All(items.Where(i => !i.IsSelectable), i => Assert.NotSame(i, unit.SelectedUnit));
            }
            finally
            {
                window.Close();
            }
        });

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Добавить_Единицы_всех_объектов_при_переходе_в_таблицу(int fromRow)
        => UiThread.Run(() =>
        {
            var names = new[] { "Песок", "Гравий", "Глина" };
            var availableUnits = _db.Repo.GetMeasureUnits();
            var units = new[] { "килограмм", "грамм", "тонна" }
                .Select(name => availableUnits.Single(unit => unit.Measure == Measures.Mass
                    && string.Equals(unit.Name, name, StringComparison.OrdinalIgnoreCase)).Id).ToArray();
            var time = DateTime.Today.AddDays(-1);
            var objects = names.Select(name => new ObjectAddData(
                _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name }),
                time, null, null, null, Values: Amounts.Single(Measures.Mass, 1m))).ToArray();
            _db.Repo.AddObjectsWithMerge(_db.Me, null, time, objects,
                Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
            for (var i = 0; i < names.Length; i++)
                _db.Repo.SetNameUnit(names[i], units[i]);

            var dialog = new MainHost.DialogStub();
            var shell = new MainHost.ShellStub();
            var catalog = new AL.ViewModels.ObjectsRefViewModel(
                Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, dialog, shell);
            var add = new AL.ViewModels.AddOperationViewModel(catalog, _db.Repo,
                new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog, shell) { UnitInput = true };
            const string modeKey = "op:add";
            var modes = UserSettings.Current.FormModeByReport;
            var hadMode = modes.Remove(modeKey, out var originalMode);
            try
            {
                var panel = Open();
                var mode = (ViewModeBox)panel.FindName("ModeToggle");
                Assert.True(mode.IsForm);
                if (fromRow == 1)
                    ((Button)panel.FindName("NextBtn")).RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
                mode.IsForm = false;

                var grid = (DataGrid)panel.FindName("RecordTable");
                Assert.Equal(fromRow, grid.SelectedIndex);
                var rows = grid.Items.Cast<AL.ViewModels.FieldTableRow>().ToArray();
                Assert.Equal(names, rows.Select(row => F(row.Fields, "Название").Value));
                Assert.Equal(units.Select(id => (int?)id),
                    rows.Select(row => F(row.Fields, "Единица измерения").SelectedUnit?.Unit?.Id));

                var reopened = (ViewModeBox)Open().FindName("ModeToggle");
                Assert.False(reopened.IsForm);
                reopened.IsForm = true;
                Assert.True(((ViewModeBox)Open().FindName("ModeToggle")).IsForm);
            }
            finally
            {
                if (hadMode)
                    modes[modeKey] = originalMode;
                else
                    modes.Remove(modeKey);
            }

            TabbedAddPanel Open()
            {
                add.OpenAddPanel(names);
                return Assert.IsType<TabbedAddPanel>(shell.Contents.Last());
            }
        });

    private AL.ViewModels.AddOperationViewModel Window(out MainHost.DialogStub dialog)
    {
        dialog = new MainHost.DialogStub();
        var catalog = new AL.ViewModels.ObjectsRefViewModel(
            Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, dialog, shell: null!);
        catalog.Load();
        return new AL.ViewModels.AddOperationViewModel(catalog, _db.Repo,
            new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog, new MainHost.ShellStub()) { UnitInput = true };
    }

    private static AL.ViewModels.FieldEntry F(System.Collections.Generic.IEnumerable<AL.ViewModels.FieldEntry> fields, string name)
        => fields.First(f => f.Name == name);

    private static void Pick(AL.ViewModels.FieldEntry unit, string path)
        => unit.SelectedUnit = unit.UnitItems!.Single(i => i.Path == path);

    private static System.Collections.Generic.List<(System.Collections.Generic.IReadOnlyList<AL.ViewModels.FieldEntry>, System.Data.DataRowView?)> Tabs(
        params System.Collections.Generic.IReadOnlyList<AL.ViewModels.FieldEntry>[] records)
        => records.Select(r => (r, (System.Data.DataRowView?)null)).ToList();

    private System.Data.DataRow Obj(string name) => _db.Repo.Query(
        "SELECT o.[Количество], o.[Масса], o.[Сумма] FROM [Объекты] AS o INNER JOIN [Справочник объектов] AS so ON o.[Объект] = so.[ID] WHERE so.[Название] = ?",
        new object?[] { name }).Rows[0];

    private static System.Collections.Generic.IEnumerable<T> All<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
    {
        var queue = new System.Collections.Generic.Queue<System.Windows.DependencyObject>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            var d = queue.Dequeue();
            if (d is T t) yield return t;
            for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
                queue.Enqueue(System.Windows.Media.VisualTreeHelper.GetChild(d, i));
        }
    }
    /// <summary>
    /// УДАЛЕНИЕ ВАЛЮТЫ С ЯРЛЫКА «НОМИНАЛА» (решение пользователя, 07.10.2026): только неосновную и только если с ней не
    /// записано ни одного объекта; у названий без объектов валюта снимается, единицы и значение словаря уходят.
    /// </summary>
    [Fact]
    public void Удаление_валюты_с_ярлыка()
        => UiThread.Run(() =>
        {
            _db.Repo.AddCurrencyToDictionary("Доллары");
            _db.Repo.AddCurrencyToDictionary("Евро");
            Name("Доллары в кошельке", "Доллары");
            var euroRef = Name("Евро в сейфе", "Евро");
            var moment = new System.DateTime(2026, 1, 1, 10, 0, 0);
            _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
                new[] { new ObjectAddData(euroRef, moment, null, null, null, Values: Amounts.Single(Measures.Sum, 100m)) },
                System.Array.Empty<PhaseValueData>(), System.Array.Empty<PhaseValueData>());

            var dialog = new MainHost.DialogStub();
            var panel = new MeasureUnitsPanel(_db.Repo, new MainHost.ShellStub(), dialog);
            var window = new System.Windows.Window { Content = panel, Width = 900, Height = 700, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            try
            {
                UiThread.DoEvents();
                ((TabControl)panel.FindName("MeasureTabs")).SelectedIndex = 2; // Номинал
                UiThread.DoEvents();
                var currencies = (TabControl)panel.FindName("CurrencyTabs");
                void Pick(string header)
                {
                    currencies.SelectedItem = currencies.Items.OfType<TabItem>().Single(t => (string)t.Header == header);
                    UiThread.DoEvents();
                }

                // Основная – нельзя.
                Pick("рубли");
                panel.DeleteCurrency();
                Assert.Contains(dialog.Messages, m => m.Contains("Основную валюту удалить нельзя"));

                // С объектом – нельзя, ничего не меняется.
                Pick("евро");
                panel.DeleteCurrency();
                Assert.Contains(dialog.Messages, m => m.Contains("«евро» удалить нельзя") && m.Contains("«Евро в сейфе»"));
                Assert.Contains(_db.Repo.GetMeasureUnits(), u => u.Currency == "Евро");

                // Без объектов – вопрос, затем удаляются единицы, значение словаря, валюта у названия.
                Pick("доллары");
                Assert.Equal((0, 1), (_db.Repo.GetCurrencyNames("Доллары").WithObjects.Count,
                    _db.Repo.GetCurrencyNames("Доллары").WithoutObjects.Count));
                panel.DeleteCurrency();
                Assert.Contains(dialog.Questions, q => q.Contains("«Доллары в кошельке»") && q.EndsWith("единицами измерения?"));
                Assert.DoesNotContain(_db.Repo.GetMeasureUnits(), u => u.Currency == "Доллары");
                Assert.DoesNotContain("Доллары", _db.Repo.GetCurrencyDictionary());
                Assert.DoesNotContain("Доллары в кошельке", _db.Repo.GetCurrencyObjectNames());
                Assert.DoesNotContain(currencies.Items.OfType<TabItem>(), t => (string)t.Header == "доллары");
            }
            finally
            {
                window.Close();
            }
        });

    private int Name(string name, string currency)
    {
        var id = _db.Repo.InsertReturningId("Справочник объектов",
            new System.Collections.Generic.Dictionary<string, object?> { ["Название"] = name });
        _db.Repo.SetObjectCurrency(name, currency);
        return id;
    }
}
