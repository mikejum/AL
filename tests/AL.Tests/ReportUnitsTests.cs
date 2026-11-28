using System.Globalization;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 165 (решение пользователя, 06.10.2026): «ОСТАТКИ И ОБОРОТЫ» В ВЫБРАННЫХ ЕДИНИЦАХ – рядом с галочками числовых
/// полей списки единиц; по умолчанию – основная единица «Единиц измерения»; отчёт делит величину на соотношение, в подписи
/// поля – единица (не основная); сохранённый отчёт помнит единицы.
/// </summary>
[Collection("Настройки программы")]
public sealed class ReportUnitsTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);

    public void Dispose() => _db.Dispose();

    private void Add(string name, Measure measure, decimal value)
    {
        var refId = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, _t0,
            new[] { new ObjectAddData(refId, _t0, null, null, null, Values: Amounts.Single(measure, value)) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
    }

    private BalanceReportViewModel Report(IReadOnlyDictionary<int, MeasureUnit>? units)
        => new(_db.Repo, new MainHost.ShellStub(), new MainHost.DialogStub(),
            new BalanceReportParams(new List<int>(), new DateTime(2026, 1, 1), new DateTime(2026, 3, 1),
                UseQty: true, UseMass: true, UseSum: false,
                UseOpening: false, UseTurnover: false, UseClosing: true,
                TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                new[] { new CharacteristicKey("Объект", "Название") },
                UseCost: false, PriceAtPeriodEnd: false, UseFactors: false, FactorAtPeriodEnd: false, FilterPlanned: null,
                Units: units));

    private static double Cell(BalanceReportViewModel report, string name, string key)
        => double.Parse(report.Rows.First(r => r.Label == name).Cells[key].Replace(" ", string.Empty).Replace(" ", string.Empty),
            CultureInfo.CurrentCulture);

    [Fact]
    public void а_Отчёт_в_выбранной_единице()
    {
        Add("Песок", Measures.Mass, 2500m);
        Add("Стулья", Measures.Qty, 24m);
        var units = _db.Repo.GetMeasureUnits();
        var ton = units.Single(u => u.Measure == Measures.Mass && u.Name == "тонна");
        var dozen = _db.Repo.AddMeasureUnit(Measures.Qty, "", "дюжина", 12);
        var dozenUnit = _db.Repo.GetMeasureUnits().Single(u => u.Id == dozen);

        var basic = Report(null);
        Assert.Equal(2500d, Cell(basic, "Песок", "close_mass"));
        Assert.Equal(24d, Cell(basic, "Стулья", "close_qty"));

        var report = Report(new Dictionary<int, MeasureUnit> { [Measures.Mass.Code] = ton, [Measures.Qty.Code] = dozenUnit });
        Assert.Equal(2.5d, Cell(report, "Песок", "close_mass"));
        Assert.Equal(2d, Cell(report, "Стулья", "close_qty"));
        // Единица – строкой ниже имени поля (решение пользователя, 06.10.2026).
        // 08.10.2026: своей строкой шапки и ВСЕГДА, основная тоже (решение пользователя).
        Assert.Contains(report.Columns, c => c.FieldCaption == "Масса" && c.UnitLine == "тонна");
        Assert.Contains(report.Columns, c => c.FieldCaption == "Количество" && c.UnitLine == "дюжина");
        Assert.Contains(basic.Columns, c => c.FieldCaption == "Количество" && c.UnitLine == "штуки");
        Assert.Contains(basic.Columns, c => c.FieldCaption == "Масса" && c.UnitLine == "килограмм");
    }

    [Fact]
    public void б_Первое_окно_умолчание_основная_и_сохранённый_отчёт()
        => UiThread.Run(() =>
        {
            var units = _db.Repo.GetMeasureUnits();
            var ton = units.Single(u => u.Measure == Measures.Mass && u.Name == "тонна");
            // Имитируем прежний выбор в существующей базе: новый код должен его игнорировать.
            using (var conn = new System.Data.OleDb.OleDbConnection(_db.ConnectionString))
            {
                conn.Open();
                using var cmd = new System.Data.OleDb.OleDbCommand($"UPDATE [Единицы измерения] SET [Текущая] = ([ID] = {ton.Id}) WHERE [Измеритель] = {Measures.Mass.Code}", conn);
                cmd.ExecuteNonQuery();
            }

            var setup = new BalanceReportSetupViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                new MainHost.DialogStub(), new MainHost.ShellStub());
            setup.LoadFrom(new SavedReport { UseMass = true, UseQuantity = true }); // окно помнит прошлые настройки – начинаем с чистых
            Assert.Equal("килограмм", setup.MassUnit.Selected!.Text);          // основная, даже при прежней текущей «тонна»
            Assert.Equal("штуки", setup.QtyUnit.Selected!.Text);
            Assert.Equal(units.Single(u => u.Measure == Measures.Mass && u.IsBase).Id, setup.ChosenUnits()[Measures.Mass.Code].Id);

            var gram = units.Single(u => u.Measure == Measures.Mass && u.Name == "грамм");
            setup.LoadFrom(new SavedReport { UseMass = true, UnitIds = new Dictionary<string, int> { ["mass"] = gram.Id } });
            Assert.Equal("грамм", setup.MassUnit.Selected!.Text);
            setup.LoadFrom(new SavedReport { UseMass = true });                  // прежний отчёт – основная
            Assert.Equal("килограмм", setup.MassUnit.Selected!.Text);

            var json = System.Text.Json.JsonSerializer.Serialize(new SavedReport { UnitIds = new Dictionary<string, int> { ["mass"] = 7 } });
            Assert.Equal(7, System.Text.Json.JsonSerializer.Deserialize<SavedReport>(json)!.UnitIds!["mass"]);
        });

    /// <summary>
    /// в) ВИД ВКЛАДКИ (решения пользователя, 06.10.2026): списки единиц – ровным столбцом; «Номинал» – последним, над «Стоимостью».
    /// </summary>
    [Fact]
    public void в_Списки_ровно_и_Номинал_над_Стоимостью()
        => UiThread.Run(() =>
        {
            var setup = new BalanceReportSetupViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                new MainHost.DialogStub(), new MainHost.ShellStub());
            var view = new AL.Views.BalanceReportSetupView { DataContext = setup };
            var window = new System.Windows.Window { Content = view, Width = 1400, Height = 900, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            try
            {
                UiThread.DoEvents();
                var boxes = UiThread.Find<System.Windows.Controls.ComboBox>(view)
                    .Where(b => b.IsVisible && b.ItemsSource is IReadOnlyList<ReportUnitItem>).ToList();
                // 11.10.2026: и «Трудовое время» (единица времени), «Прибыль/Убыток»; 14.10.2026: и Ов, Пв; список эталона – тем же столбцом.
                Assert.Equal(9, boxes.Count);
                boxes.AddRange(UiThread.Find<System.Windows.Controls.ComboBox>(view).Where(b => b.IsVisible && b.ItemsSource is IReadOnlyList<StandardChoice>));
                Assert.Equal(10, boxes.Count);
                var xs = boxes.Select(b => Math.Round(b.TranslatePoint(new System.Windows.Point(), view).X)).Distinct().ToList();
                Assert.Single(xs);

                double Y(string caption) => UiThread.Find<System.Windows.Controls.CheckBox>(view)
                    .First(c => c.IsVisible && c.Content as string == caption).TranslatePoint(new System.Windows.Point(), view).Y;
                Assert.True(Y("Площадь (П)") < Y("Номинал (Н)"));
                Assert.True(Y("Номинал (Н)") < Y("Стоимость, валюта (Ст)"));
                Assert.True(Y("Стоимость, валюта (Ст)") < Y("Отработанное время (Ов)"));   // Ов и Пв – после «Стоимости» (14.10.2026)
                Assert.True(Y("Отработанное время (Ов)") < Y("Потребленное время (Пв)"));
                Assert.True(Y("Потребленное время (Пв)") < Y("Трудовой результат (Тр = Пв – Ов), время"));
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public void г_Стоимость_в_деньгах_отчёта()
    {
        Add("Песок", Measures.Mass, 10m);
        var report = new BalanceReportViewModel(_db.Repo, new MainHost.ShellStub(), new MainHost.DialogStub(),
            new BalanceReportParams(new List<int>(), new DateTime(2026, 1, 1), new DateTime(2026, 3, 1),
                UseQty: false, UseMass: true, UseSum: false,
                UseOpening: false, UseTurnover: false, UseClosing: true,
                TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                new[] { new CharacteristicKey("Объект", "Название") },
                UseCost: true, PriceAtPeriodEnd: false, UseFactors: false, FactorAtPeriodEnd: false, FilterPlanned: null));
        // Стоимость – в деньгах отчёта: эталона нет – основная валюта (решение пользователя, 08.10.2026).
        var main = AL.Services.UserSettings.Current.MainCurrency.ToLower(CultureInfo.CurrentCulture);
        Assert.Contains(report.Columns, c => c.FieldCaption == "Стоимость" && c.UnitLine == main);
    }

    /// <summary>
    /// д) ТЕСТ 223 (решение пользователя, 11.10.2026): «Трудовое время» – в выбранной единице времени, единица – нижней строкой шапки
    /// (основная – «час»).
    /// </summary>
    [Fact]
    public void д_Труд_в_единице_времени()
    {
        var refId = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Стол" });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, _t0, new[] { new ObjectAddData(refId, _t0, 1, null, null, WorkTime: 2d) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
        var minute = _db.Repo.GetMeasureUnits().Single(u => u.Measure == Measures.Time && u.Name == "минута");

        BalanceReportViewModel Work(IReadOnlyDictionary<int, MeasureUnit>? units) => new(_db.Repo, new MainHost.ShellStub(), new MainHost.DialogStub(),
            new BalanceReportParams(new List<int>(), new DateTime(2026, 1, 1), new DateTime(2026, 3, 1),
                UseQty: false, UseMass: false, UseSum: false,
                UseOpening: false, UseTurnover: false, UseClosing: true,
                TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                new[] { new CharacteristicKey("Объект", "Название") },
                UseCost: false, PriceAtPeriodEnd: false, UseFactors: false, FactorAtPeriodEnd: false, FilterPlanned: null,
                UseWorkTime: true, Units: units));

        var basic = Work(null);
        Assert.Contains(basic.Columns, c => c.FieldCaption == WorkTimeRule.Column && c.UnitLine == "час");
        Assert.Equal(2d, Cell(basic, "Стол", "close_work"));

        var minutes = Work(new Dictionary<int, MeasureUnit> { [Measures.Time.Code] = minute });
        Assert.Contains(minutes.Columns, c => c.FieldCaption == WorkTimeRule.Column && c.UnitLine == "минута");
        Assert.Equal(120d, Cell(minutes, "Стол", "close_work"));
    }

    /// <summary>
    /// е) Ов и Пв – свои списки единиц времени, по образцу «Прибыли/Убытка» (решение пользователя, 14.10.2026): Пв «Стола» в минутах,
    /// Ов – в основной (час); единица – нижней строкой шапки.
    /// </summary>
    [Fact]
    public void е_Ов_и_Пв_в_своих_единицах()
    {
        var refId = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Стол" });
        _db.Repo.AddObjectsWithMerge(_db.Me, null, _t0, new[] { new ObjectAddData(refId, _t0, 1, null, null, WorkTime: 2d) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
        var minute = _db.Repo.GetMeasureUnits().Single(u => u.Measure == Measures.Time && u.Name == "минута");

        var report = new BalanceReportViewModel(_db.Repo, new MainHost.ShellStub(), new MainHost.DialogStub(),
            new BalanceReportParams(new List<int>(), new DateTime(2026, 1, 1), new DateTime(2026, 3, 1),
                UseQty: false, UseMass: false, UseSum: false,
                UseOpening: false, UseTurnover: false, UseClosing: true,
                TurnoverNet: true, ShowIncome: true, ShowExpense: true,
                new[] { new CharacteristicKey("Объект", "Название") },
                UseCost: false, PriceAtPeriodEnd: false, UseFactors: false, FactorAtPeriodEnd: false, FilterPlanned: null,
                UseConsumed: true, UseSpent: true, ConsumedUnit: minute));

        Assert.Contains(report.Columns, c => c.FieldCaption == Labor.ConsumedColumn && c.UnitLine == "минута");
        Assert.Contains(report.Columns, c => c.FieldCaption == Labor.SpentColumn && c.UnitLine == "час");
        Assert.Equal(120d, Cell(report, "Стол", "close_" + BalanceReportViewModel.ConsumedKey));
    }
}
