using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// «ИЗМЕНИТЬ»: СЛУЖЕБНЫЕ ПОЛЯ НОВОГО НАЗВАНИЯ (решение пользователя, 14.09.2026).
/// • У нового (несуществующего) названия Сч и Вщ по умолчанию — со вкладки «Было».
/// • «Не известен» у Сч/Вщ — значение исходного объекта: структура сама не понижается.
/// • Сч/Вщ исправлены с повышением (элементарный → составной, простой → сложный) — вопрос
///   «Вы усложнили структуру объекта, не подтвердив ее операциями (строки: [...]). Делать это без
///   особой необходимости не рекомендуется. Продолжить?»; «Да» — операция выполняется, «Нет» —
///   возврат в окно. Понижение «Изменить» по-прежнему запрещено (решение от 11.09.2026).
/// </summary>
[Collection("Настройки программы")]
public sealed class ModifyStructureWarningTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    /// <summary>
    /// «ПРИНУДИТЕЛЬНЫЙ РАСЧЁТ ТРУДОВОЙ СТОИМОСТИ» – СНЯТ на время теста, прежнее значение возвращается: тесты берут копию
    /// настоящего settings.json, и при включённой галочке (умолчание с 01.10.2026) запись требовала «Работа выполнена»
    /// (07.10.2026). Тест, на итог которого влияет параметр, задаёт его сам.
    /// </summary>
    private readonly bool _wasForceCost = UserSettings.Current.ForceCostCalculation;

    public ModifyStructureWarningTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
        UserSettings.Current.ForceCostCalculation = false;
    }

    public void Dispose()
    {
        UserSettings.Current.ForceCostCalculation = _wasForceCost;
        _db.Dispose();
    }

    private DateTime Moment() => _t0.AddMinutes(++_step);

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    // ---------------- заглушки окружения окна ----------------

    private sealed class Dialog : IDialogService
    {
        public bool Answer { get; set; } = true;
        public List<string> Messages { get; } = new();
        public List<string> Questions { get; } = new();
        public void ShowMessage(string message, string title = "AL") => Messages.Add(message);
        public void ShowError(string message, string title = "Ошибка") => Messages.Add(message);

        public bool Confirm(string message, string title = "Подтверждение")
        {
            Questions.Add(message);
            return Answer;
        }

        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) => true;
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    private sealed class State : IAppState
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public string CurrentSubjectName { get; set; } = "Я сам";
        public int? CurrentSubjectId { get; set; }
        public int? LastCounterpartyId { get; set; }
        public string LastCounterpartyName { get; set; } = string.Empty;
        public bool IncludeFutureInReports { get; set; }
        public bool ShowServiceRecords { get; set; }
        public bool AutoPrice { get; set; }
        public bool SyncWithCounterparties { get; set; }
        public bool AutoLoadMail { get; set; }
        public string WriteOffMethod { get; set; } = "ФИФО";
        public bool CompositionForSingleUnit { get; set; }
        public bool CreatePacketFields { get; set; }
        public bool RenameConflictingObjects { get; set; }
        public bool ShowWorkTime { get; set; }
        public int TreeDepth { get; set; } = 10;
        public bool UseSystemTime { get; set; } = true;
        public bool UseCustomTime { get; set; }
        public DateTime CustomNow { get; set; }
        public string CustomNowText { get; set; } = string.Empty;
    }

    private readonly Dialog _dialog = new();

    // ---------------- данные ----------------

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int? Find(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? _db.Repo.FindCurrentObjectByCatalog(_db.Me, Convert.ToInt32(id), allowNegative: true)
            : null;

    private int Obj(string name) => Find(name) ?? throw new InvalidOperationException($"объекта «{name}» нет среди текущих");

    private int Add(string name, int qty)
    {
        var moment = Moment();
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
        return Obj(name);
    }

    /// <summary>Составной (и сложный) «Набор» из двух элементарных объектов.</summary>
    private int Kit()
    {
        Add("Объект 1", 1);
        Add("Объект 2", 1);
        var moment = Moment();
        _db.Repo.MergeObjectParts(
            new[] { new MergePartInput(Obj("Объект 1"), true, null, null, null), new MergePartInput(Obj("Объект 2"), true, null, null, null) },
            moment, moment, "Набор", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: false, newSum: null, newQty: 1, newMass: null);
        return Obj("Набор");
    }

    private ModifyOperationViewModel Open(params int[] ids)
    {
        var w = new ModifyOperationViewModel(_db.Repo, new State { CurrentSubjectId = _db.Me }, _dialog, new Shell(), ids);
        Assert.True(w.Load());
        return w;
    }

    private bool Commit(ModifyOperationViewModel w)
    {
        var ok = w.TryCommit();
        _dialog.Messages.ForEach(m => _out.WriteLine("сообщение: " + m));
        _dialog.Questions.ForEach(q => _out.WriteLine("вопрос: " + q));
        return ok;
    }

    private static int Code(FieldEntry f) => Convert.ToInt32(f.IconValue);

    private static string Complicated(string rows)
        => $"Вы усложнили структуру объекта, не подтвердив ее операциями (строки: {rows}). "
           + "Делать это без особой необходимости не рекомендуется. Продолжить?";

    private IEnumerable<string> StructureQuestions => _dialog.Questions.Where(q => q.Contains("структуру"));

    // ---------------- умолчание и «не известен» ----------------

    [Theory]
    [InlineData(false)]   // элементарный простой «Болт»
    [InlineData(true)]    // составной сложный «Набор»
    public void Новое_название_Сч_и_Вщ_по_умолчанию_из_Было(bool composite)
    {
        var id = composite ? Kit() : Add("Болт", 5);
        var w = Open(id);
        var after = w.AfterRows[0];
        after.NameField.Value = "Совсем новое название";

        var expected = composite ? 2 : 1;
        Assert.Equal(expected, Code(after.Traits!.Structure));
        Assert.Equal(expected, Code(after.Traits.Matter));
    }

    [Fact]
    public void Составной_и_Сложный_не_редактируются()
    {
        var w = Open(Kit());
        var after = w.AfterRows[0];
        after.NameField.Value = "Набор переименованный";

        Assert.True(after.Traits!.Structure.IsReadOnly);
        Assert.True(after.Traits.Matter.IsReadOnly);

        Assert.True(Commit(w));
        Assert.Empty(StructureQuestions);
        var info = _db.Repo.GetObjectsInfo(new[] { Obj("Набор переименованный") })[0];
        Assert.True(info.Composite);
        Assert.True(info.Complex);
    }

    [Fact]
    public void Элементарный_и_простой_редактируются()
    {
        var w = Open(Add("Болт", 5));
        var after = w.AfterRows[0];
        after.NameField.Value = "Болт новый";

        Assert.False(after.Traits!.Structure.IsReadOnly);
        Assert.False(after.Traits.Matter.IsReadOnly);
    }

    [Fact]
    public void Не_известен_у_Сч_и_Вщ_берётся_из_Было()
    {
        var w = Open(Add("Болт", 5));
        var after = w.AfterRows[0];
        after.NameField.Value = "Болт новый";
        after.Traits!.Structure.IconValue = ObjectTraits.Unknown;
        after.Traits.Matter.IconValue = ObjectTraits.Unknown;

        Assert.True(Commit(w));
        Assert.Empty(StructureQuestions);
        var info = _db.Repo.GetObjectsInfo(new[] { Obj("Болт новый") })[0];
        Assert.False(info.Composite);
        Assert.False(info.Complex);
    }

    [Fact]
    public void Без_исправления_служебных_полей_вопроса_нет()
    {
        var w = Open(Add("Болт", 5));
        w.AfterRows[0].NameField.Value = "Болт новый";

        Assert.True(Commit(w));
        Assert.Empty(StructureQuestions);
        var info = _db.Repo.GetObjectsInfo(new[] { Obj("Болт новый") })[0];
        Assert.False(info.Composite);
        Assert.False(info.Complex);
    }

    // ---------------- усложнение ----------------

    [Theory]
    [InlineData(true)]    // элементарный → составной (Вщ становится сложным сам)
    [InlineData(false)]   // только простой → сложный
    public void Усложнение_Нет_возвращает_в_окно(bool structure)
    {
        var bolt = Add("Болт", 5);
        var w = Open(bolt);
        var after = w.AfterRows[0];
        after.NameField.Value = "Болт сборный";
        (structure ? after.Traits!.Structure : after.Traits!.Matter).IconValue = 2;

        _dialog.Answer = false;
        Assert.False(Commit(w));

        Assert.Equal(Complicated("1"), Assert.Single(StructureQuestions));
        Assert.Equal(bolt, Obj("Болт"));
        Assert.Null(Find("Болт сборный"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Усложнение_Да_выполняет_операцию(bool structure)
    {
        var w = Open(Add("Болт", 5));
        var after = w.AfterRows[0];
        after.NameField.Value = "Болт сборный";
        (structure ? after.Traits!.Structure : after.Traits!.Matter).IconValue = 2;

        Assert.True(Commit(w));

        Assert.Equal(Complicated("1"), Assert.Single(StructureQuestions));
        var info = _db.Repo.GetObjectsInfo(new[] { Obj("Болт сборный") })[0];
        Assert.Equal(structure, info.Composite);
        Assert.True(info.Complex);
    }

    [Fact]
    public void Строки_перечисляются_номерами_записей()
    {
        var w = Open(Add("Болт", 5), Add("Гайка", 7), Add("Шайба", 9));
        w.AfterRows[0].NameField.Value = "Болт сложный";
        w.AfterRows[1].NameField.Value = "Гайка новая";
        w.AfterRows[2].NameField.Value = "Шайба сборная";
        w.AfterRows[0].Traits!.Matter.IconValue = 2;
        w.AfterRows[2].Traits!.Structure.IconValue = 2;

        Assert.True(Commit(w));
        Assert.Equal(Complicated("1, 3"), Assert.Single(StructureQuestions));
    }
}
