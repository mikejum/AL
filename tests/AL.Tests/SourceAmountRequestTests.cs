using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 246 – ВОПРОС МАССЫ ИСХОДНЫХ ПРИ ОПЕРАЦИИ (решения пользователя, 12.10.2026). «Сплавить» медь 2 кг с оловом и свинцом
/// (штуки) в бронзу 4,5 кг:
/// (13.10.2026: коэффициенты с количеством – у пар. 22.10.2026: пары – только у одноимённых исходных, поэтому олово и свинец заменены
/// объёмными маслом и скипидаром с коэффициентами «М↔О» названий.)
/// а) у олова и свинца коэффициентов нет – окно спрашивает массу взятого у каждого (сумма – 2,5 кг); из ответа – «К↔М»
///    олова и свинца, доли плавки в отчётах – 1;
/// б) «Назад» в вопросе – ничего не записано;
/// в) у олова коэффициент есть, у свинца нет – свинцу вычисляется без вопроса: (4,5 − 2 − 1,5) ÷ 4 = 0,25;
/// г) итог не больше известного – отказ;
/// д) снята «Высчитывать коэффициенты автоматически» – не спрашивается, коэффициенты не пишутся;
/// е) проверка ответов: сумма не та – сообщение, ответа нет.
/// </summary>
[Collection("Настройки программы")]
public sealed class SourceAmountRequestTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly MeasuresShown _shown = new();
    private readonly bool _autoFactors = UserSettings.Current.AutoFactors;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public SourceAmountRequestTests()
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

    // 22.10.2026: пары – только у одноимённых исходных, поэтому вопрос проверяется на объёмных маслах и коэффициентах «М↔О» названий
    // (прежде – олово и свинец штуками, пары «Олово → Бронза»).
    private double? Factor(string name) => _db.Repo.FactorsOfName(name)?[Factors.MassVolume];

    private void TinPair() => Assert.True(_db.Repo.SetNameFactor("Масло", Factors.MassVolume, 0.5d));

    private bool Exists(string name)
        => _db.Repo.Query(
               "SELECT o.[ID] FROM [Объекты] AS o INNER JOIN [Справочник объектов] AS so ON o.[Объект] = so.[ID] WHERE so.[Название] = ?",
               new object?[] { name }).Rows.Count > 0;

    private (MergeOperationViewModel W, MainHost.DialogStub Dialog) Melt(string result, Action? before = null)
    {
        var ids = new[] { Add("Медь", Measures.Mass, 2m), Add("Масло", Measures.Volume, 3m), Add("Скипидар", Measures.Volume, 4m) };
        before?.Invoke();
        var dialog = new MainHost.DialogStub();
        var w = new MergeOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog,
            new MainHost.ShellStub(), ids, mix: true) { UnitInput = true };
        Assert.True(w.Load(), string.Join(" | ", dialog.Messages));
        w.Fields.Single(f => f.Name == MergeOperationViewModel.FName).Value = "Бронза";
        var unit = w.Fields.Single(f => f.Name == MergeOperationViewModel.FUnit);
        unit.SelectedUnit = unit.UnitItems!.Single(c => c.Path == "Масса / килограмм");
        w.Fields.Single(f => f.Name == MergeOperationViewModel.FNumber).Value = result;
        return (w, dialog);
    }

    [Fact]
    public void а_Несколько_названий_без_коэффициента_масса_спрашивается()
    {
        var (w, dialog) = Melt("4,5");
        IReadOnlyList<SourceAmountItem>? asked = null;
        double required = 0;
        w.AskSourceAmounts = (items, m, r) =>
        {
            asked = items;
            required = r;
            Assert.Equal(Measures.Mass, m);
            return new[] { 1.5d, 1d };
        };

        Assert.True(w.TryCommit(), string.Join(" | ", dialog.Messages));
        Assert.Equal(new[] { "Масло", "Скипидар" }, asked!.Select(i => i.Name));
        Assert.Equal(new[] { 3d, 4d }, asked!.Select(i => i.Taken));
        Assert.Equal(2.5d, required, 6);
        Assert.Equal(0.5d, Factor("Масло")!.Value, 6);
        Assert.Equal(0.25d, Factor("Скипидар")!.Value, 6);

        var bronze = _db.Repo.FindCurrentObjectByCatalog(_db.Me, CatalogRef("Бронза"), allowNegative: true)!.Value;
        Assert.All(_db.Repo.GetObjectLinks(bronze).Links, l => Assert.Equal(1d, l.Weight!.Value, 6));
    }

    [Fact]
    public void б_Назад_ничего_не_записано()
    {
        var (w, _) = Melt("4,5");
        w.AskSourceAmounts = (_, _, _) => null;
        Assert.False(w.TryCommit());
        Assert.False(Exists("Бронза"));
        Assert.Null(Factor("Масло"));
    }

    [Fact]
    public void в_Одно_название_без_коэффициента_вычисляется_без_вопроса()
    {
        var (w, dialog) = Melt("4,5", TinPair);
        w.AskSourceAmounts = (_, _, _) => throw new InvalidOperationException("вопроса быть не должно");

        Assert.True(w.TryCommit(), string.Join(" | ", dialog.Messages));
        Assert.Empty(dialog.Questions);
        Assert.Equal(0.25d, Factor("Скипидар")!.Value, 6);
        Assert.Equal(0.5d, Factor("Масло")!.Value, 6);
    }

    [Fact]
    public void г_Итог_не_больше_известного_отказ()
    {
        var (w, dialog) = Melt("3,5", TinPair);
        Assert.False(w.TryCommit());
        Assert.False(w.TryCommit());
        Assert.Contains("Недостаток итоговой величины. Увеличьте ее.", dialog.Messages);
        Assert.False(Exists("Бронза"));
    }

    [Fact]
    public void д_Галочка_снята_не_спрашивается()
    {
        UserSettings.Current.AutoFactors = false;
        var (w, dialog) = Melt("4,5");
        w.AskSourceAmounts = (_, _, _) => throw new InvalidOperationException("вопроса быть не должно");
        Assert.True(w.TryCommit(), string.Join(" | ", dialog.Messages));
        Assert.Null(Factor("Масло"));
        Assert.Null(Factor("Скипидар"));
    }

    [Fact]
    public void ж_Последнее_значение_подставляется_само()
    {
        var items = new[]
        {
            new SourceAmountItem("Олово", Measures.Qty, 3d), new SourceAmountItem("Свинец", Measures.Qty, 4d),
            new SourceAmountItem("Цинк", Measures.Qty, 2d),
        };
        var fields = items.Select(it => SourceAmountRequest.Fields(it, Measures.Mass).Single(f => f.Name == Measures.Mass.Field))
            .ToList();
        SourceAmountRequest.Link(fields, 3d);

        fields[0].Value = "1,5";
        Assert.Equal(string.Empty, fields[2].Value);   // свободных два – не подставляем
        fields[1].Value = "1";
        Assert.Equal("0,5", fields[2].Value);           // свободно одно – остаток
        fields[1].Value = "0,8";
        Assert.Equal("0,7", fields[2].Value);           // правка – пересчёт
        fields[1].Value = string.Empty;                  // стёрли – свободных снова два
        Assert.Equal(string.Empty, fields[2].Value);
        fields[2].Value = "1";                           // вписали третье – подставляется второе
        Assert.Equal("0,5", fields[1].Value);
    }

    [Fact]
    public void е_Проверка_ответов()
    {
        var dialog = new MainHost.DialogStub();
        var items = new[] { new SourceAmountItem("Олово", Measures.Qty, 3d), new SourceAmountItem("Свинец", Measures.Qty, 4d) };
        List<FieldEntry> Record(SourceAmountItem it, string value)
        {
            var f = SourceAmountRequest.Fields(it, Measures.Mass);
            f.Single(x => x.Name == Measures.Mass.Field).Value = value;
            return f;
        }

        var wrong = new[] { Record(items[0], "1,5"), Record(items[1], "0,5") };
        Assert.Null(SourceAmountRequest.Read(dialog, wrong, Measures.Mass, 2.5d));
        Assert.Empty(dialog.Messages);
        Assert.Null(SourceAmountRequest.Read(dialog, wrong, Measures.Mass, 2.5d));
        Assert.Equal("Недостаток итоговой величины. Увеличьте ее.", Assert.Single(dialog.Messages));
        Assert.Null(SourceAmountRequest.Read(dialog, new[] { Record(items[0], "1,5"), Record(items[1], "x") }, Measures.Mass, 2.5d));
        Assert.Equal(new[] { 1.5d, 1d },
            SourceAmountRequest.Read(dialog, new[] { Record(items[0], "1,5"), Record(items[1], "1") }, Measures.Mass, 2.5d));
    }
}
