using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 164 (решения пользователя, 06.10.2026): «ФТ» ↔ «ЕДИНИЦА ИЗМЕРЕНИЯ» – общий механизм окон действий в новом интерфейсе
/// величин («Добавить», «Изменить» – «Станет», ручное выбытие, получение по названиям):
/// а) без выбора и у нового названия – «???»; единица ставит «Фт», «Фт» – единицу (название, иначе текущая); «?» ↔ «???»;
///    выбранный у нового названия «Фт» единиц других форматов не притушивает; известное название – его «Фт» и единица;
/// б) запись с «???» – окно «Единицы измерения»; единица не выбрана («Назад») – запись не делается (выбрана – идёт дальше, 15.10.2026).
/// </summary>
[Collection("Настройки программы")]
public sealed class FormatUnitLinkTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly bool _mode = UserSettings.Current.NumberUnitMode;
    private readonly bool _force = UserSettings.Current.ForceCostCalculation;
    private readonly string _main = UserSettings.Current.MainCurrency;

    public FormatUnitLinkTests()
    {
        UserSettings.Current.NumberUnitMode = true;      // только в памяти
        UserSettings.Current.ForceCostCalculation = false;
        UserSettings.Current.MainCurrency = "Рубли";
        var units = _db.Repo.GetMeasureUnits();
        var refId = _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Песок" });
        var t = DateTime.Now.AddMinutes(-10);
        t = t.AddTicks(-(t.Ticks % TimeSpan.TicksPerMinute));
        _db.Repo.AddObjectsWithMerge(_db.Me, null, t,
            new[] { new ObjectAddData(refId, t, null, null, null, Values: Amounts.Single(Measures.Mass, 2000m)) },
            Array.Empty<PhaseValueData>(), Array.Empty<PhaseValueData>());
        _db.Repo.SetNameUnit("Песок", units.Single(u => u.Measure == Measures.Mass && u.Name == "тонна").Id);
        UnitShow.Init(_db.Repo);
    }

    public void Dispose()
    {
        UserSettings.Current.NumberUnitMode = _mode;
        UserSettings.Current.ForceCostCalculation = _force;
        UserSettings.Current.MainCurrency = _main;
        _db.Dispose();
    }

    private static FieldEntry F(IEnumerable<FieldEntry> fields, string name) => fields.First(f => f.Name == name);

    private static void Pick(FieldEntry unit, string path) => unit.SelectedUnit = unit.UnitItems!.Single(i => i.Path == path);

    private static int Format(IEnumerable<FieldEntry> fields) => Convert.ToInt32(F(fields, ObjectTraits.Format).IconValue);

    /// <summary>Общая проверка связи на наборе полей записи (поля «Фт» и «Единица измерения» в одном списке).</summary>
    private static void CheckLink(IEnumerable<FieldEntry> fields, FieldEntry nameField)
    {
        var unit = F(fields, "Единица измерения");
        Assert.True(unit.SelectedUnit!.IsNewUnit);                       // без выбора – «???»
        Assert.Equal(ObjectTraits.Unknown, Format(fields));

        Pick(unit, "Масса / грамм");                                      // единица → «Фт»
        Assert.Equal(Measures.Mass.Format, Format(fields));

        F(fields, ObjectTraits.Format).IconValue = Measures.Qty.Format;   // «Фт» → единица (текущая)
        Assert.Equal("Количество / штуки", unit.SelectedUnit!.Path);
        Assert.Contains(unit.UnitItems!, i => i.Path == "Масса / тонна" && i.IsSelectable); // не притушено

        Pick(unit, "Масса / тонна");                                      // другой формат – «Фт» за ним
        Assert.Equal(Measures.Mass.Format, Format(fields));

        F(fields, ObjectTraits.Format).IconValue = ObjectTraits.Unknown;  // «?» → «???»
        Assert.True(unit.SelectedUnit!.IsNewUnit);

        F(fields, ObjectTraits.Format).IconValue = ObjectTraits.AbstractFormat;
        Assert.Equal(Measures.Qty, unit.SelectedUnit!.Measure);
        Assert.All(unit.UnitItems!.Where(i => !i.IsNewUnit && !i.IsSeparator),
            i => Assert.Equal(i.Measure == Measures.Qty, i.IsAvailable));

        // Перечитывание списка и обычные правила доступности не снимают ограничение абстрактного формата.
        if (unit.RebuildUnitItems is { } rebuild)
        {
            unit.UnitItems = rebuild();
            Assert.All(unit.UnitItems.Where(i => !i.IsNewUnit && !i.IsSeparator && i.Measure != Measures.Qty),
                i => Assert.False(i.IsAvailable));
        }

        F(fields, ObjectTraits.Format).IconValue = Measures.Qty.Format;
        Assert.Contains(unit.UnitItems!, i => i.Measure == Measures.Mass && i.IsSelectable);
        Assert.All(unit.UnitItems!.Where(i => i.IsHeader && !i.IsSeparator && i.Measure == Measures.Mass),
            i => Assert.True(i.IsAvailable));
        F(fields, ObjectTraits.Structure).IconValue = 2;
        F(fields, ObjectTraits.Format).IconValue = Measures.Sum.Format;
        Assert.Equal(1, Convert.ToInt32(F(fields, ObjectTraits.Structure).IconValue));
        Assert.Equal(1, Convert.ToInt32(F(fields, ObjectTraits.Matter).IconValue));
        Assert.True(F(fields, ObjectTraits.Structure).IsReadOnly);
        Assert.True(F(fields, ObjectTraits.Matter).IsReadOnly);

        F(fields, ObjectTraits.Format).IconValue = Measures.Qty.Format;
        Assert.False(F(fields, ObjectTraits.Structure).IsReadOnly);
        Assert.False(F(fields, ObjectTraits.Matter).IsReadOnly);
        F(fields, ObjectTraits.Format).IconValue = ObjectTraits.Unknown;

        nameField.Value = "Песок";                                        // известное – его «Фт» и единица
        Assert.Equal(Measures.Mass.Format, Format(fields));
        Assert.Equal("Масса / тонна", unit.SelectedUnit!.Path);
        Assert.True(F(fields, ObjectTraits.Format).IsReadOnly);

        nameField.Value = "Щебень";                                       // новое – снова «???»
        Assert.Equal(ObjectTraits.Unknown, Format(fields));
        Assert.True(unit.SelectedUnit!.IsNewUnit);
    }

    [Fact]
    public void а_Добавить() => UiThread.Run(RunДобавить);

    private void RunДобавить()
    {
        var dialog = new MainHost.DialogStub();
        var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, dialog, shell: null!);
        catalog.Load();
        var shell = new MainHost.ShellStub();
        var w = new AddOperationViewModel(catalog, _db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog, shell)
        {
            UnitInput = true
        };
        var fields = w.BuildOperationFieldsFor(null);
        var name = F(fields, "Название");

        // Окно «Добавить» следит за названием само (ApplyNumericTypeForExisting) – как окно при правке названия.
        name.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.Value))
            {
                w.ApplyNumericTypeForExisting(fields, name.Value);
            }
        };
        CheckLink(fields, name);

        // Запись с «???» – окно единиц, записи нет.
        F(fields, "Число").Value = "5";
        // «???» – сперва обводка вокруг единицы, окна нет; со второй попытки – окно единиц (решение пользователя, 27.10.2026).
        Assert.False(w.CommitObjects(new List<(IReadOnlyList<FieldEntry>, System.Data.DataRowView?)> { (fields, null) },
            w.BuildOperationLevelFields()));
        Assert.Equal(0, shell.Shown);
        Assert.False(w.CommitObjects(new List<(IReadOnlyList<FieldEntry>, System.Data.DataRowView?)> { (fields, null) },
            w.BuildOperationLevelFields()));
        Assert.Equal(1, shell.Shown);
        Assert.Null(_db.Repo.FindId("Справочник объектов", "Название", "Щебень"));
    }

    [Fact]
    public void а_Ручное_выбытие() => UiThread.Run(RunРучное_выбытие);

    private void RunРучное_выбытие()
    {
        var dialog = new MainHost.DialogStub();
        var shell = new MainHost.ShellStub();
        var dep = new ManualDepartureViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog, shell);
        CheckLink(dep.ShownObjectFields, F(dep.ShownObjectFields, "Название"));

        F(dep.ShownObjectFields, "Число").Value = "5";
        // «???» – сперва обводка вокруг единицы, окна нет; со второй попытки – окно единиц (решение пользователя, 27.10.2026).
        Assert.False(dep.TryCommit());
        Assert.Equal(0, shell.Shown);
        Assert.False(dep.TryCommit());
        Assert.Equal(1, shell.Shown);
    }

    [Fact]
    public void а_Получение_по_названиям() => UiThread.Run(RunПолучение_по_названиям);

    private void RunПолучение_по_названиям()
    {
        var dialog = new MainHost.DialogStub();
        var shell = new MainHost.ShellStub();
        var peter = _db.AddSubject("Пётр");
        var w = new ManualExchangeViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog, shell,
            peter, "Пётр", oneWay: true, receive: true);
        CheckLink(w.ShownGiveFields, F(w.ShownGiveFields, "Название"));

        F(w.ShownGiveFields, "Число").Value = "5";
        // «???» – сперва обводка вокруг единицы, окна нет; со второй попытки – окно единиц (решение пользователя, 27.10.2026).
        Assert.False(w.TryCommit());
        Assert.Equal(0, shell.Shown);
        Assert.False(w.TryCommit());
        Assert.Equal(1, shell.Shown);
    }

    [Fact]
    public void а_Изменить_Станет() => UiThread.Run(RunИзменить_Станет);

    private void RunИзменить_Станет()
    {
        var dialog = new MainHost.DialogStub();
        var shell = new MainHost.ShellStub();
        var sand = _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Single(i => i.Name.Trim() == "Песок").Id;
        var modify = new ModifyOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, dialog, shell,
            new[] { sand });
        Assert.True(modify.Load(), string.Join(" | ", dialog.Messages));
        var after = modify.AfterRows.Single();
        var unit = after.UnitField!;
        var format = after.Traits!.Format;

        // Исходный – известное название: его «Фт» и единица, «Фт» заперт.
        Assert.Equal("Масса / тонна", unit.SelectedUnit!.Path);
        Assert.True(format.IsReadOnly);

        // Переименование сохраняет единицу; формат нового названия открыт для явной смены.
        after.NameField.Value = "Щебень";
        Assert.Equal("Масса / тонна", unit.SelectedUnit!.Path);
        Assert.Equal(Measures.Mass.Format, Convert.ToInt32(format.IconValue));
        Assert.False(format.IsReadOnly);
        Pick(unit, "Масса / килограмм");
        Assert.Equal(Measures.Mass.Format, Convert.ToInt32(format.IconValue));
        Assert.Contains(unit.UnitItems!, i => i.Path == "Количество / штуки" && i.IsSelectable);
        format.IconValue = Measures.Qty.Format;
        Assert.Equal("Количество / штуки", unit.SelectedUnit!.Path);
        format.IconValue = ObjectTraits.Unknown;
        Assert.True(unit.SelectedUnit!.IsNewUnit);

        // Запись с «???» – окно единиц, записи нет.
        var shownBefore = shell.Shown;
        // «???» – сперва обводка вокруг единицы, окна нет; со второй попытки – окно единиц (решение пользователя, 27.10.2026).
        Assert.False(modify.TryCommit());
        Assert.Equal(shownBefore, shell.Shown);
        Assert.False(modify.TryCommit());
        Assert.Equal(shownBefore + 1, shell.Shown);
        Assert.Null(_db.Repo.FindId("Справочник объектов", "Название", "Щебень"));
    }

    /// <summary>
    /// г) ПЕРЕДАВАЕМЫЙ ПО НАЗВАНИЮ – СО ЗНАЧКАМИ «Фт», «Сч», «Вщ» в общем порядке (просьба пользователя, 06.10.2026): по эталону
    /// названия, только показ; «???» и связи с единицей нет – единица известного названия.
    /// </summary>
    [Fact]
    public void г_Передать_по_названиям_значки() => UiThread.Run(() =>
    {
        var w = new ManualExchangeViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, new MainHost.DialogStub(),
            new MainHost.ShellStub(), _db.AddSubject("Пётр"), "Пётр", oneWay: true);
        var fields = w.ShownGiveFields;
        Assert.Equal(new[] { ObjectTraits.Format, ObjectTraits.Structure, ObjectTraits.Matter }, fields.Take(3).Select(f => f.Name));
        Assert.All(fields.Take(3), f => Assert.True(f.IsReadOnly));
        F(fields, "Название").Value = "Песок";
        Assert.Equal(Measures.Mass.Format, Format(fields));
        Assert.Equal("Масса / тонна", F(fields, "Единица измерения").SelectedUnit!.Path);
        Assert.DoesNotContain(F(fields, "Единица измерения").UnitItems!, i => i.IsNewUnit);
    });

    /// <summary>
    /// в) ОТКРЫТЫЙ СПИСОК ЕДИНИЦ И СЛОВАРЬ «ФТ» – В ЗЕЛЁНОЙ РАМКЕ вместе с прочими правимыми полями (просьба пользователя, 06.10.2026); запертый –
    /// без рамки; имя поля в форме – без рамки.
    /// </summary>
    [Fact]
    public void в_Единица_в_рамке() => UiThread.Run(() =>
    {
        var number = new FieldEntry { Name = "Число", IsNumeric = true };
        var unit = new FieldEntry
        {
            Name = "Единица измерения", IconKind = UnitPicker.Kind,
            UnitItems = UnitPicker.Build(Measures.All, _db.Repo.GetMeasureUnits(), "Рубли", withNew: true)
        };
        var locked = new FieldEntry
        {
            Name = "Ед.", IconKind = UnitPicker.Kind, IsReadOnly = true,
            UnitItems = UnitPicker.Build(Measures.All, _db.Repo.GetMeasureUnits(), "Рубли")
        };
        var grid = new System.Windows.Controls.DataGrid { AutoGenerateColumns = false, CanUserAddRows = false };
        grid.Columns.Add(new System.Windows.Controls.DataGridTextColumn
        {
            Header = "Поле", Binding = new System.Windows.Data.Binding(nameof(FieldEntry.Name)), IsReadOnly = true
        });
        grid.Columns.Add(new System.Windows.Controls.DataGridTextColumn
        {
            Header = "Значение", Binding = new System.Windows.Data.Binding(nameof(FieldEntry.Value))
        });
        var traits = new ObjectTraitFields();
        var lockedTraits = new ObjectTraitFields();
        lockedTraits.SetEtalon(new ObjectTraitValues(Measures.Mass.Format, 1, 1));
        grid.ItemsSource = new[] { number, unit, locked, traits.Format, lockedTraits.Format };
        AL.Views.EditFlow.SetEnabled(grid, true);
        var window = new System.Windows.Window { Content = grid, Width = 600, Height = 300, ShowActivated = false,
            WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
        window.Show();
        try
        {
            UiThread.DoEvents();
            System.Windows.Thickness Border(object item, int column)
                => ((System.Windows.Controls.DataGridCell)grid.Columns[column].GetCellContent(item)!.Parent).BorderThickness;
            static bool Framed(System.Windows.Thickness t) => t.Left + t.Top + t.Right + t.Bottom > 0;

            Assert.True(Framed(Border(number, 1)));
            Assert.True(Framed(Border(unit, 1)));
            Assert.False(Framed(Border(locked, 1)));
            Assert.False(Framed(Border(unit, 0)));
            Assert.True(Framed(Border(traits.Format, 1)));         // открытый словарь «Фт» – в рамке
            Assert.False(Framed(Border(lockedTraits.Format, 1)));  // запертый – без
        }
        finally
        {
            window.Close();
        }
    });
}
