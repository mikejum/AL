using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 244 – ИТОГ ПО КОЭФФИЦИЕНТАМ ПЕРЕВОДА (решения пользователя, 12.10.2026). Исходный без измерителя итога, но с
/// коэффициентом, даёт величину по коэффициенту; окно предлагает её. Поправил пользователь итог:
///   • без измерителя одно название, «Высчитывать коэффициенты автоматически» включено, операция фактическая – вопрос
///     «коэффициент будет переписан – продолжить?» («Нет» – ничего не записано, «Да» – коэффициент переписан);
///   • названий два и больше, галочка снята либо операция плановая – переписать нельзя: «Число» нередактируемое, в нём
///     предложенное; база ту же величину проверяет сама.
/// Коэффициента нет – как прежде: новый коэффициент пишется без вопроса.
/// (13.10.2026: коэффициенты с количеством – у пар «исходное → итог»: «К↔М» болта, самореза – пары с итогом. 22.10.2026: пары – только у
/// одноимённых исходных, поэтому сплав меди с маслом и скипидаром – на коэффициентах «М↔О» названий.)
/// </summary>
[Collection("Настройки программы")]
public sealed class FactorProposalTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly MeasuresShown _shown = new();
    private readonly bool _autoFactors = UserSettings.Current.AutoFactors;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public FactorProposalTests()
    {
        UserSettings.Current.AutoFactors = true;
    }

    public void Dispose()
    {
        UserSettings.Current.AutoFactors = _autoFactors;
        _shown.Dispose();
        _db.Dispose();
    }

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, Measure measure, decimal value)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, null, null, null, Values: Amounts.Single(measure, value)) },
            NoValues, NoValues);
        return _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef(name), allowNegative: true)!.Value;
    }

    /// <summary>
    /// Пара «исходное → итог» К↔М (13.10.2026: коэффициенты с количеством – у пар; прежде – «К↔М» названия исходного).
    /// Итог заводится в справочнике заранее (формат не известен – подходит любой вид пары).
    /// </summary>
    private void Pair(string source, string result, double value)
    {
        CatalogRef(result);
        Assert.Null(_db.Repo.SavePairFactor(null, Factors.QtyMass, source, result, value));
    }

    /// <summary>«М↔О» названия «Масло» (22.10.2026: пары – только у одноимённых исходных, поэтому механизм проверяется на коэффициенте названия).</summary>
    private double TinFactor() => _db.Repo.FactorsOfName("Масло")!.Value[Factors.MassVolume]!.Value;

    private bool Exists(string name)
        => _db.Repo.Query(
               "SELECT o.[ID] FROM [Объекты] AS o INNER JOIN [Справочник объектов] AS so ON o.[Объект] = so.[ID] WHERE so.[Название] = ?",
               new object?[] { name }).Rows.Count > 0;

    private (MergeOperationViewModel W, FieldEntry Number) OpenMelt(MainHost.DialogStub dialog, params int[] ids)
    {
        var w = new MergeOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog,
            new MainHost.ShellStub(), ids, mix: true) { UnitInput = true };
        Assert.True(w.Load(), string.Join(" | ", dialog.Messages));
        w.Fields.Single(f => f.Name == MergeOperationViewModel.FName).Value = "Бронза";
        var unit = w.Fields.Single(f => f.Name == MergeOperationViewModel.FUnit);
        unit.SelectedUnit = unit.UnitItems!.Single(c => c.Path == "Масса / килограмм");
        return (w, w.Fields.Single(f => f.Name == MergeOperationViewModel.FNumber));
    }

    [Fact]
    public void а_Предложено_по_коэффициенту_правка_переписывает_коэффициент_по_вопросу()
    {
        var copper = Add("Медь", Measures.Mass, 2m);
        var tin = Add("Масло", Measures.Volume, 3m);
        Assert.True(_db.Repo.SetNameFactor("Масло", Factors.MassVolume, 0.5d));

        var dialog = new MainHost.DialogStub { Answer = false };
        var (w, number) = OpenMelt(dialog, copper, tin);
        Assert.Equal("3,5", number.Value);
        Assert.False(number.IsReadOnly);

        // Итог как предложено – вопроса нет (и коэффициент не меняется) – проверяется в «в»; здесь – правка.
        number.Value = "3,4";
        Assert.False(w.TryCommit());
        var question = Assert.Single(dialog.Questions);
        Assert.Contains("Масло", question);
        Assert.Contains("будет переписан", question);
        Assert.Contains("0,5", question);
        Assert.Contains("0,4667", question);
        Assert.False(Exists("Бронза"));
        Assert.Equal(0.5d, TinFactor(), 6);

        dialog.Answer = true;
        Assert.True(w.TryCommit(), string.Join(" | ", dialog.Messages));
        Assert.True(Exists("Бронза"));
        Assert.Equal(1.4d / 3d, TinFactor(), 4);
    }

    [Fact]
    public void б_Два_названия_без_измерителя_число_нередактируемое_и_база_проверяет()
    {
        var copper = Add("Медь", Measures.Mass, 2m);
        var tin = Add("Масло", Measures.Volume, 3m);
        var lead = Add("Скипидар", Measures.Volume, 4m);
        Assert.True(_db.Repo.SetNameFactor("Масло", Factors.MassVolume, 0.5d));
        Assert.True(_db.Repo.SetNameFactor("Скипидар", Factors.MassVolume, 0.25d));

        var dialog = new MainHost.DialogStub();
        var (w, number) = OpenMelt(dialog, copper, tin, lead);
        Assert.Equal("4,5", number.Value);
        Assert.True(number.IsReadOnly);
        Assert.False(string.IsNullOrEmpty(number.LockTip));
        Assert.True(w.TryCommit(), string.Join(" | ", dialog.Messages));
        Assert.Empty(dialog.Questions);

        // База: другой итог – отказ (коэффициенты названий от итога не зависят).
        var copper2 = Add("Медь", Measures.Mass, 2m);
        var tin2 = Add("Масло", Measures.Volume, 3m);
        var lead2 = Add("Скипидар", Measures.Volume, 4m);
        var m = Moment();
        var ex = Assert.ThrowsAny<Exception>(() => _db.Repo.MergeObjectParts(
            new[] { copper2, tin2, lead2 }.Select(i => new MergePartInput(i, true, null, null, null)).ToList(),
            m, m, "Бронза 2", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: true, newSum: null, newQty: null, newMass: 4.2d));
        Assert.Contains("коэффициент", ex.Message);
    }

    [Fact]
    public void в_Галочка_снята_число_нередактируемое()
    {
        UserSettings.Current.AutoFactors = false;
        var copper = Add("Медь", Measures.Mass, 2m);
        var tin = Add("Масло", Measures.Volume, 3m);
        Assert.True(_db.Repo.SetNameFactor("Масло", Factors.MassVolume, 0.5d));

        var dialog = new MainHost.DialogStub();
        var (w, number) = OpenMelt(dialog, copper, tin);
        Assert.Equal("3,5", number.Value);
        Assert.True(number.IsReadOnly);
        Assert.True(w.TryCommit(), string.Join(" | ", dialog.Messages));
        Assert.Empty(dialog.Questions);
        Assert.Equal(0.5d, TinFactor(), 6);
    }

    [Fact]
    public void г_Коэффициента_нет_новый_пишется_без_вопроса()
    {
        var copper = Add("Медь", Measures.Mass, 2m);
        var tin = Add("Масло", Measures.Volume, 3m);

        var dialog = new MainHost.DialogStub();
        var (w, number) = OpenMelt(dialog, copper, tin);
        Assert.False(number.IsReadOnly);
        number.Value = "3,2";
        Assert.True(w.TryCommit(), string.Join(" | ", dialog.Messages));
        Assert.Empty(dialog.Questions);
        Assert.Equal(0.4d, TinFactor(), 4);
    }

    private double BoltFactor() => _db.Repo.PairFactor("Болт", "Болты весовые", Factors.QtyMass)!.Value;

    /// <summary>«Изменить» в новом интерфейсе: «Станет» – новое название и единица «килограмм».</summary>
    private (ModifyOperationViewModel W, SplitPartRowViewModel After) OpenModifyToMass(MainHost.DialogStub dialog, int id)
    {
        UnitShow.Init(_db.Repo);
        var w = new ModifyOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog,
            new MainHost.ShellStub(), new[] { id });
        Assert.True(w.Load(), string.Join(" | ", dialog.Messages));
        var after = w.AfterRows.Single();
        after.NameField.Value = "Болты весовые";
        after.UnitField!.SelectedUnit = after.UnitField.UnitItems!.Single(c => c.Path == "Масса / килограмм");
        return (w, after);
    }

    [Fact]
    public void ж_Изменить_формат_предложено_по_коэффициенту_правка_по_вопросу()
    {
        var mode = UserSettings.Current.NumberUnitMode;
        UserSettings.Current.NumberUnitMode = true;
        try
        {
            var bolts = Add("Болт", Measures.Qty, 5m);
            Pair("Болт", "Болты весовые", 0.4d);

            var dialog = new MainHost.DialogStub { Answer = false };
            var (w, after) = OpenModifyToMass(dialog, bolts);
            Assert.Equal("2", after.UnitNumberField!.Value);

            after.UnitNumberField.Value = "2,5";
            Assert.False(w.TryCommit());
            var question = Assert.Single(dialog.Questions);
            Assert.Contains("Болт", question);
            Assert.Contains("будет переписан", question);
            Assert.Equal(0.4d, BoltFactor(), 6);

            dialog.Answer = true;
            Assert.True(w.TryCommit(), string.Join(" | ", dialog.Messages));
            Assert.Equal(0.5d, BoltFactor(), 6);
        }
        finally
        {
            UserSettings.Current.NumberUnitMode = mode;
        }
    }

    [Fact]
    public void з_Изменить_формат_галочка_снята_отказ_окна_и_базы()
    {
        var mode = UserSettings.Current.NumberUnitMode;
        UserSettings.Current.NumberUnitMode = true;
        UserSettings.Current.AutoFactors = false;
        try
        {
            var bolts = Add("Болт", Measures.Qty, 5m);
            Pair("Болт", "Болты весовые", 0.4d);

            var dialog = new MainHost.DialogStub();
            var (w, after) = OpenModifyToMass(dialog, bolts);
            after.UnitNumberField!.Value = "2,5";
            Assert.False(w.TryCommit());
            Assert.Empty(dialog.Questions);
            Assert.Empty(dialog.Messages);
            Assert.False(w.TryCommit());
            Assert.Contains(dialog.Messages, m => m.Contains("по коэффициенту перевода"));

            Pair("Болт", "Болты весовые 2", 0.4d);
            var m = Moment();
            var ex = Assert.ThrowsAny<Exception>(() => _db.Repo.ModifyObjects(
                new[] { new ModifyObjectInput(bolts, null, 2.5d, null, Name: "Болты весовые 2") },
                m, m, null, NoValues, NoValues, NoValues));
            Assert.Contains("коэффициент", ex.Message);
            Assert.Equal(0.4d, BoltFactor(), 6);
        }
        finally
        {
            UserSettings.Current.NumberUnitMode = mode;
        }
    }

    private double ScrewFactor() => _db.Repo.PairFactor("Саморез", "Саморез расплавленный", Factors.QtyMass)!.Value;

    [Fact]
    public void д_Сплавить_единицы_предложено_по_коэффициенту_правка_по_вопросу()
    {
        var screws = Add("Саморез", Measures.Qty, 4m);
        Pair("Саморез", "Саморезы плавленые", 0.01d);   // коэффициент – только при пользовательском названии итога (22.10.2026)

        var dialog = new MainHost.DialogStub { Answer = false };
        var w = new RemeltOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog,
            new MainHost.ShellStub(), screws, meltUnits: true);
        Assert.True(w.Load(), string.Join(" | ", dialog.Messages));
        w.AfterRows[0].NameField.Value = "Саморезы плавленые";
        var mass = w.AfterRows[0].MassField;
        Assert.Equal(0.04m, decimal.Parse(mass.Value!.Replace(" ", string.Empty), System.Globalization.CultureInfo.GetCultureInfo("ru-RU")));

        mass.Value = "0,05";
        Assert.False(w.TryCommit());
        var question = Assert.Single(dialog.Questions);
        Assert.Contains("Саморез", question);
        Assert.Contains("будет переписан", question);
        Assert.Equal(0.01d, _db.Repo.PairFactor("Саморез", "Саморезы плавленые", Factors.QtyMass)!.Value, 6);

        dialog.Answer = true;
        Assert.True(w.TryCommit(), string.Join(" | ", dialog.Messages));
        Assert.Equal(0.0125d, _db.Repo.PairFactor("Саморез", "Саморезы плавленые", Factors.QtyMass)!.Value, 6);
    }

    [Fact]
    public void е_Сплавить_единицы_галочка_снята_отказ_окна_и_базы()
    {
        UserSettings.Current.AutoFactors = false;
        var screws = Add("Саморез", Measures.Qty, 4m);
        Pair("Саморез", "Саморез расплавленный", 0.01d);

        var dialog = new MainHost.DialogStub();
        var w = new RemeltOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog,
            new MainHost.ShellStub(), screws, meltUnits: true);
        Assert.True(w.Load(), string.Join(" | ", dialog.Messages));
        w.AfterRows[0].MassField.Value = "0,05";
        Assert.False(w.TryCommit());
        Assert.Empty(dialog.Questions);
        Assert.Empty(dialog.Messages);
        Assert.False(w.TryCommit());
        Assert.Contains(dialog.Messages, m => m.Contains("по коэффициенту перевода"));

        Pair("Саморез", "Саморезы расплавленные", 0.01d);
        var m = Moment();
        var ex = Assert.ThrowsAny<Exception>(() => _db.Repo.MeltUnits(screws, "Саморезы расплавленные", null, m, m, null,
            NoValues, NoValues, NoValues, null, 0d, 0.05d, null));
        Assert.Contains("коэффициент", ex.Message);
        Assert.Equal(0.01d, ScrewFactor(), 6);
    }
}
