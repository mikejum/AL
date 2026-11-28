using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 295 (ошибка пользователя, 15.10.2026): «Разложить» сплав штучных веществ – в «Станет» «Число» было пустым, «Ед.» – «штуки»:
/// вещество извлекается в измерителе ИСХОДНОГО (у сплава – масса), а список единиц подключался по собственному формату названия
/// («Кабачок» штучный). Масса в строке была – поэтому запись проходила. Теперь «Ед.» – единицы измерителя исходного, «Число» – его величина.
/// То же у объёмного, протяжённого и плоского сплава (вопрос пользователя, 15.10.2026): измеритель исходного – любой сохраняющий.
/// </summary>
public sealed class DecomposeUnitsTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly bool _unitModeBefore = UserSettings.Current.NumberUnitMode;
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();
    private static readonly DateTime T0 = new(2025, 3, 1, 10, 0, 0);

    public void Dispose()
    {
        UserSettings.Current.NumberUnitMode = _unitModeBefore;
        _db.Dispose();
    }

    private int Ref(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private int Id(string name)
        => _db.Repo.GetObjectsInfo(_db.LiveObjectIds()).Where(i => i.Name.Trim() == name).Max(i => i.Id);

    /// <summary>Вещество: штучное (1 шт. и величина в измерителе сплава) либо простое в этом измерителе (весовое и т. п.).</summary>
    private int Add(string name, Measure measure, decimal value, int minute, bool piece)
    {
        var m = T0.AddMinutes(minute);
        var amounts = piece ? Amounts.Single(Measures.Qty, 1m).With(measure, value) : Amounts.Single(measure, value);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, m,
            new[] { new ObjectAddData(Ref(name), m, null, null, null, Values: amounts) }, NoValues, NoValues);
        return Id(name);
    }

    [Theory]
    [InlineData("Масса", true)]
    [InlineData("Масса", false)]   // пример пользователя: два простых весовых
    [InlineData("Объём", true)]
    [InlineData("Длина", true)]
    [InlineData("Площадь", true)]
    public void Тест295_вещества_сплава_в_единицах_исходного(string field, bool piece)
        => UiThread.Run(() =>
        {
            var measure = Measures.All.Single(x => x.Field == field);
            var kabachok = Add("Кабачок", measure, 2m, 1, piece);
            var morkov = Add("Морковь", measure, 1m, 2, piece);
            var m = T0.AddMinutes(3);
            _db.Repo.MergeObjectParts(new[] { kabachok, morkov }.Select(i => new MergePartInput(i, true, null, null, null)).ToList(),
                m, m, "Смесь", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
                mix: true, newValues: Amounts.Single(measure, 3m));
            var alloy = Id("Смесь");

            UserSettings.Current.NumberUnitMode = true;   // новый интерфейс величин (у пользователя – всегда)
            UnitShow.Init(_db.Repo);
            var input = _db.Repo.GetMaterialComposition(alloy).Parts.Select(p => new DecomposePartInput(
                p.ObjectRef, p.Name, p.Mass, null, Chosen: true, Quantity: p.Quantity, SourceId: p.SourceId)).ToList();
            var vm = new DecomposeOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                new MainHost.DialogStub(), new MainHost.ShellStub(), alloy, input);
            vm.Load();

            foreach (var name in new[] { "Кабачок", "Морковь" })
            {
                var row = vm.Parts.Single(r => r.Name.Trim() == name);
                Assert.NotNull(row.UnitField);
                Assert.Equal(measure, row.UnitField!.SelectedUnit!.Measure);                      // прежде – «штуки»
                if (measure == Measures.Mass)
                {
                    Assert.False(string.IsNullOrWhiteSpace(row.UnitNumberField!.Value), name);   // прежде – пусто
                }

                // «Число» – то же поле. ЗАПЕРТО, ЕСЛИ ВЕЛИЧИНА ИЗВЕСТНА ПО СОСТАВУ, ПРАВИТСЯ, ЕСЛИ ПУСТО (решение пользователя, 15.10.2026):
                // у массы сплав раскладывается на те же вещества в той же массе; у О, Д, П состав долей обычно не знает (правило 26.09.2026).
                Assert.Equal(row.FieldOf(measure).Value, row.UnitNumberField!.Value);
                Assert.Equal(measure == Measures.Mass, row.UnitNumberField.IsReadOnly);
                Assert.Equal(row.UnitNumberField.Value.Length > 0, row.UnitNumberField.IsReadOnly);
                if (measure != Measures.Mass)
                {
                    row.UnitNumberField.Value = "0,5";
                    Assert.Equal("0,5", row.FieldOf(measure).Value);
                }
            }

            // ОКНО, ОБА РЕЖИМА «СТАНЕТ» (режим окно помнит – проверяются оба): «Число» открывается на правку, только если оно пусто – у О, Д, П;
            // у массы заперто (в таблице столбец был объявлен IsReadOnly целиком – теперь запирает ячейку поле).
            var view = new AL.Views.DecomposeOperationView { DataContext = vm };
            var win = new System.Windows.Window { Content = view, Width = 1400, Height = 900, ShowInTaskbar = false, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -3000, Top = -3000 };
            var formBefore = vm.PartsIsFormMode;
            win.Show();
            try
            {
                vm.ActiveTab = 1;   // «Станет» (окно открывается на «Было», если там есть что править)
                var item = vm.Parts.Single(r => r.Name.Trim() == "Кабачок");

                bool Edits(System.Windows.Controls.DataGrid grid, object row, System.Windows.Controls.DataGridColumn column)
                {
                    for (var i = 0; i < 4; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                    Assert.True(grid.IsVisible);
                    grid.CurrentCell = new System.Windows.Controls.DataGridCellInfo(row, column);
                    grid.ScrollIntoView(row, column);
                    UiThread.DoEvents();
                    var ok = grid.BeginEdit();
                    grid.CancelEdit();
                    return ok;
                }

                // Таблица.
                vm.PartsIsFormMode = false;
                var table = (System.Windows.Controls.DataGrid)view.FindName("PartsGrid");
                var number = table.Columns.Single(c => c.Header?.ToString() == Lang.T("Число"));
                Assert.Equal(System.Windows.Visibility.Visible, number.Visibility);
                Assert.False(number.IsReadOnly);
                Assert.Equal(measure != Measures.Mass, Edits(table, item, number));

                // Форма: строка «Число» выбранной части.
                vm.PartsIsFormMode = true;
                vm.PartCurrent = item;
                var form = (System.Windows.Controls.DataGrid)view.FindName("PartsFormGrid");
                var entry = item.FormFields.Single(e => ReferenceEquals(e, item.UnitNumberField));
                Assert.Equal(measure != Measures.Mass, Edits(form, entry, form.Columns[1]));
            }
            finally
            {
                vm.PartsIsFormMode = formBefore;
                win.Close();
            }
        });

    /// <summary>Сплав двух простых весовых (Кабачок 2, Морковь 1) и окно «Разложить» по нему; chosen – выбранные вещества.</summary>
    private DecomposeOperationViewModel Window(params string[] chosen)
    {
        var kabachok = Add("Кабачок", Measures.Mass, 2m, 1, piece: false);
        var morkov = Add("Морковь", Measures.Mass, 1m, 2, piece: false);
        var m = T0.AddMinutes(3);
        _db.Repo.MergeObjectParts(new[] { kabachok, morkov }.Select(i => new MergePartInput(i, true, null, null, null)).ToList(),
            m, m, "Смесь", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
            mix: true, newValues: Amounts.Single(Measures.Mass, 3m));
        var alloy = Id("Смесь");
        UserSettings.Current.NumberUnitMode = true;
        UnitShow.Init(_db.Repo);
        var input = _db.Repo.GetMaterialComposition(alloy).Parts.Select(p => new DecomposePartInput(
            p.ObjectRef, p.Name, p.Mass, null, Chosen: chosen.Contains(p.Name.Trim()), Quantity: p.Quantity, SourceId: p.SourceId)).ToList();
        var vm = new DecomposeOperationViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
            new MainHost.DialogStub(), new MainHost.ShellStub(), alloy, input);
        vm.Load();
        return vm;
    }

    private static (string Name, string Number, bool Locked) State(SplitPartRowViewModel row)
        => (row.NameField.Value.Trim(), row.UnitNumberField!.Value, row.UnitNumberField.IsReadOnly);

    /// <summary>
    /// ТЕСТ 296 (решения пользователя, 15.10.2026): правила «Разложить» для выходов (остаток и выбранные вещества): а) под прежним
    /// названием – тот же объект, величина известна по составу, «Число» заперто (и у остатка: прежде запиралось только выбранное –
    /// остаток «Кабачок» правился); б) переименованы – сохраняется их общая величина: правятся все, кроме последнего, оно – остаток суммы;
    /// переименован один – заперт.
    /// </summary>
    [Fact]
    public void Тест296_правила_а_б()
        => UiThread.Run(() =>
        {
            // Пример пользователя: выбран «Морковь», остаток – «Кабачок» (единственное невыбранное вещество под своим названием).
            var vm = Window("Морковь");
            Assert.Equal(new[] { ("Кабачок", "2", true), ("Морковь", "1", true) }, vm.Parts.Select(State).ToArray());

            // Переименован один – величина та же, заперто.
            vm.Parts[1].NameField.Value = "Морковь тёртая";
            Assert.Equal(("Морковь тёртая", "1", true), State(vm.Parts[1]));
            Assert.Equal(("Кабачок", "2", true), State(vm.Parts[0]));

            // Переименованы оба – сумма 3 сохраняется: первое правится, последнее – остаток суммы.
            vm.Parts[0].NameField.Value = "Кабачок тёртый";
            Assert.False(vm.Parts[0].UnitNumberField!.IsReadOnly);
            Assert.True(vm.Parts[1].UnitNumberField!.IsReadOnly);
            vm.Parts[0].UnitNumberField!.Value = "2,5";
            Assert.Equal(("Морковь тёртая", "0,5", true), State(vm.Parts[1]));

            // Прежнее название вернули – снова величина по составу, заперто.
            vm.Parts[0].NameField.Value = "Кабачок";
            Assert.Equal(("Кабачок", "2", true), State(vm.Parts[0]));
            Assert.Equal(("Морковь тёртая", "1", true), State(vm.Parts[1]));
        });

    /// <summary>
    /// ТЕСТ 301 (замечание пользователя, 15.10.2026): «Разложить», второе окно (выбор веществ) – ширины нижней таблицы следуют за верхней,
    /// как в прочих окнах выбора (CurrentObjectsView.SyncChosenWidths); у нижней ширину мышью не меняют.
    /// </summary>
    [Fact]
    public void Тест301_ширины_нижней_таблицы_следуют_за_верхней()
        => UiThread.Run(() =>
        {
            var kabachok = Add("Кабачок", Measures.Mass, 2m, 1, piece: false);
            var morkov = Add("Морковь", Measures.Mass, 1m, 2, piece: false);
            var m = T0.AddMinutes(3);
            _db.Repo.MergeObjectParts(new[] { kabachok, morkov }.Select(i => new MergePartInput(i, true, null, null, null)).ToList(),
                m, m, "Смесь", new Dictionary<string, object?>(), null, NoValues, NoValues, NoValues,
                mix: true, newValues: Amounts.Single(Measures.Mass, 3m));
            var select = new DecomposeSelectViewModel(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me },
                new MainHost.DialogStub(), new MainHost.ShellStub(), Id("Смесь"), "Смесь");
            Assert.True(select.Load());
            var view = new AL.Views.DecomposeSelectView { DataContext = select };
            var win = new System.Windows.Window { Content = view, Width = 1400, Height = 900, ShowInTaskbar = false, ShowActivated = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual, Left = -3000, Top = -3000 };
            win.Show();
            try
            {
                for (var i = 0; i < 6; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                var upper = (System.Windows.Controls.DataGrid)view.FindName("PartsGrid");
                var lower = (System.Windows.Controls.DataGrid)view.FindName("ChosenGrid");
                Assert.False(lower.CanUserResizeColumns);
                var column = upper.Columns.First(c => c.Visibility == System.Windows.Visibility.Visible && c.Header?.ToString() == AL.Services.Lang.T("Вещество"));
                column.Width = new System.Windows.Controls.DataGridLength(column.ActualWidth + 77);
                for (var i = 0; i < 4; i++) { UiThread.DoEvents(); win.UpdateLayout(); }
                var index = upper.Columns.IndexOf(column);
                Assert.Equal(column.ActualWidth, lower.Columns[index].ActualWidth, 1);
            }
            finally
            {
                win.Close();
            }
        });
}
