using System.ComponentModel;
using System.Data;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 121 (этап 5 «новых измерителей», решения пользователя 02.10.2026). Показ полей «Объём»,
/// «Длина», «Площадь» – флажки «Параметров системы» (К, М, Н видны всегда):
/// а) в программе все три показаны всегда (галочки сняты 20.10.2026), прочее – переключателем тестов;
/// б) список объектов: скрытый столбец без величин в списке не выводится (служебный), с величиной
///    хоть у одного объекта – выводится; форма записи – так же; включённый показ – всегда;
/// в) окно операции («Изменить»): поле видно, если у участника есть величина, иначе скрыто – и
///    столбец (ShownMeasures), и строки формы «Было»/«Станет»; словарь «Фт» нового названия –
///    без скрытых форматов, кроме формата участника;
/// г) «Добавить»: скрытого поля нет, пока в «Свойствах объектов» нет названий его формата;
///    словарь «Фт» – без скрытых форматов; включённый показ возвращает всё.
/// д) отбор «Фт» в «Свойствах объектов» – все форматы перечня (прежде был зашит на три; замечено
///    пользователем, 02.10.2026) и от флажков показа не зависит.
/// </summary>
[Collection("Настройки программы")]
public sealed class MeasureDisplayTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly MeasuresShown _hidden = new(show: false);
    private readonly DateTime _t0 = new(2026, 1, 1, 10, 0, 0);
    private int _step;

    public MeasureDisplayTests() => AppClock.UseSystemTime = true;

    public void Dispose()
    {
        _hidden.Dispose();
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
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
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
    private readonly Shell _shell = new();

    private State NewState() => new() { CurrentSubjectId = _db.Me };

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Add(string name, Measure measure, decimal value)
    {
        var moment = _t0.AddMinutes(++_step);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, null, null, null, 0d, Values: Amounts.Single(measure, value)) },
            NoValues, NoValues);
        var dt = _db.Repo.Query(
            "SELECT TOP 1 o.[ID] FROM [Объекты] AS o INNER JOIN [Справочник объектов] AS so ON o.[Объект] = so.[ID] " +
            "WHERE so.[Название] = ? AND o.[Дата выбытия] IS NULL ORDER BY o.[ID] DESC", new object?[] { name });
        return Convert.ToInt32(dt.Rows[0][0]);
    }

    /// <summary>Скрыт ли столбец измерителя в данных списка «Изменить» (первое окно).</summary>
    private bool ListHides(Measure m)
    {
        var vm = new ModifyObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
        vm.Load();
        var table = vm.View!.Table!;
        Assert.True(table.Columns.Contains(m.Column), $"в данных списка нет столбца «{m.Column}»");
        return ServiceColumn.Is(table.Columns[m.Column]);
    }

    private static IReadOnlyList<int> FormatChoices(IEnumerable<FieldEntry> fields)
        => fields.First(f => f.Name == ObjectTraits.Format).TraitChoices!.Select(c => c.Value).ToList();

    [Fact]
    public void а_Объём_длина_площадь_показаны_всегда()
    {
        var d = new UserSettings();
        Assert.True(d.ShowVolume);
        Assert.True(d.ShowLength);
        Assert.True(d.ShowArea);
        Assert.True(d.NumberUnitMode);
        Assert.Equal(new[] { Measures.Volume, Measures.Length, Measures.Area }, MeasureDisplay.Hideable);
        Assert.True(MeasureDisplay.IsOn(Measures.Qty) && MeasureDisplay.IsOn(Measures.Mass) && MeasureDisplay.IsOn(Measures.Sum));
    }

    [Fact]
    public void б_Список_показывает_скрытое_поле_только_при_величине()
    {
        Add("Стол", Measures.Qty, 2);
        Assert.True(ListHides(Measures.Volume));
        Assert.True(ListHides(Measures.Length));
        Assert.False(ListHides(Measures.Qty));

        // Форма записи списка – тоже без скрытого поля.
        var vm = new ModifyObjectsViewModel(_db.Repo, NewState(), _dialog, _shell);
        vm.Load();
        vm.SelectedRow = vm.View!.Cast<DataRowView>().First();
        Assert.DoesNotContain(vm.CurrentFields, f => f.Name == Measures.Volume.Column);

        Add("Бензин", Measures.Volume, 5);
        Assert.False(ListHides(Measures.Volume));   // у одного объекта списка объём есть
        Assert.True(ListHides(Measures.Length));

        using (new MeasuresShown())
        {
            Assert.False(ListHides(Measures.Length));
        }
    }

    [Fact]
    public void в_Окно_операции_показывает_измерители_участников()
    {
        var table = Add("Стол", Measures.Qty, 1);
        var w = new ModifyOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { table });
        Assert.True(w.Load(), string.Join(" | ", _dialog.Messages));
        Assert.False(w.Shown.Volume);
        Assert.DoesNotContain(w.BeforeRows[0].FieldOf(Measures.Volume), w.BeforeRows[0].FormFields);
        Assert.DoesNotContain(w.AfterRows[0].FieldOf(Measures.Volume), w.AfterRows[0].FormFields);
        Assert.Contains(w.AfterRows[0].FieldOf(Measures.Mass), w.AfterRows[0].FormFields);

        var fuel = Add("Бензин", Measures.Volume, 5);
        w = new ModifyOperationViewModel(_db.Repo, NewState(), _dialog, _shell, new[] { fuel });
        Assert.True(w.Load(), string.Join(" | ", _dialog.Messages));
        Assert.True(w.Shown.Volume);
        Assert.False(w.Shown.Length);
        Assert.Contains(w.BeforeRows[0].FieldOf(Measures.Volume), w.BeforeRows[0].FormFields);
        Assert.Contains(w.AfterRows[0].FieldOf(Measures.Volume), w.AfterRows[0].FormFields);
        Assert.DoesNotContain(w.AfterRows[0].FieldOf(Measures.Length), w.AfterRows[0].FormFields);
        // Объём – сразу за номиналом, как в перечне.
        var form = w.AfterRows[0].FormFields;
        Assert.Equal(form.IndexOf(w.AfterRows[0].FieldOf(Measures.Sum)) + 1, form.IndexOf(w.AfterRows[0].FieldOf(Measures.Volume)));

        // Словарь «Фт» нового названия: формат участника (объёмный) есть, скрытых прочих нет.
        w.AfterRows[0].NameField.Value = "Бензин новый";
        var choices = FormatChoices(form);
        Assert.Contains(Measures.Volume.Format, choices);
        Assert.DoesNotContain(Measures.Length.Format, choices);
        Assert.DoesNotContain(Measures.Area.Format, choices);
    }

    [Fact]
    public void г_Добавить_без_скрытых_полей_и_форматов()
    {
        var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, _dialog, shell: null!);
        catalog.Load();
        var w = new AddOperationViewModel(catalog, _db.Repo, NewState(), _dialog, _shell);

        var tab = w.BuildOperationFieldsFor(null);
        Assert.Contains(tab, f => f.Name == Measures.Mass.Field);
        Assert.DoesNotContain(tab, f => f.Name == Measures.Volume.Field);
        Assert.DoesNotContain(tab, f => f.Name == Measures.Area.Field);
        var choices = FormatChoices(tab);
        Assert.Contains(Measures.Sum.Format, choices);
        Assert.DoesNotContain(Measures.Volume.Format, choices);

        // Название объёмного формата в «Свойствах объектов» есть – поле нужно для его ввода.
        Add("Бензин", Measures.Volume, 5);
        tab = w.BuildOperationFieldsFor(null);
        Assert.Contains(tab, f => f.Name == Measures.Volume.Field);
        Assert.DoesNotContain(tab, f => f.Name == Measures.Length.Field);
        Assert.DoesNotContain(Measures.Volume.Format, FormatChoices(tab));   // новое название – нет

        using (new MeasuresShown())
        {
            tab = w.BuildOperationFieldsFor(null);
            Assert.Contains(tab, f => f.Name == Measures.Area.Field);
            Assert.Contains(Measures.Area.Format, FormatChoices(tab));
        }
    }

    [Fact]
    public void д_Отбор_Фт_в_Свойствах_объектов_знает_все_форматы()
    {
        Add("Стол", Measures.Qty, 1);
        Add("Бензин", Measures.Volume, 5);
        Add("Провод", Measures.Length, 10);
        Add("Рубли", Measures.Sum, 100);

        var vm = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, _dialog, null!);
        vm.Load();
        var codes = vm.ObjectTypeChoices.Select(c => c.Value).ToList();
        Assert.Equal(new int?[] { null }.Concat(Measures.All.Select(m => (int?)m.Code))
            .Append(Measures.AbstractCode).Append(Measures.SubjectCode).Concat(CurrentObjectsViewModel.ExceptChoices().Select(c => c.Value)), codes);   // абстрактный – 04.10.2026, субъектный и «кроме субъектных» – 05.10.2026, «кроме субъектных и денежных» – 09.10.2026; порядок «Кроме …» – 11.10.2026

        List<string> Names() => vm.View!.Cast<DataRowView>()
            .Select(r => r["Название"]?.ToString() ?? string.Empty).OrderBy(n => n).ToList();

        vm.FilterObjectType = Measures.Volume.Code;
        Assert.Equal(new[] { "Бензин" }, Names());
        vm.FilterObjectType = Measures.Length.Code;
        Assert.Equal(new[] { "Провод" }, Names());
        vm.FilterObjectType = CurrentObjectsViewModel.ObjectTypeExceptMoney;
        Assert.DoesNotContain("Рубли", Names());
        Assert.Contains("Бензин", Names());
    }
}
