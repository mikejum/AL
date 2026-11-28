using System.Windows.Controls;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 128 (решения пользователя, 02.10.2026):
/// а) переключатель режима просмотра – выпадающий список со значками по образцу фильтров
///    (ViewModeBox): «таблица/форма» привязывается к IsForm, смотровые окна – к коду режима (Mode),
///    выбор в списке и привязка согласованы; подпись видна только в раскрытом списке;
/// б) окно цены новых названий открывается формой при одном названии и таблицей при нескольких;
/// </summary>
[Collection("Настройки программы")]
public sealed class ViewModeBoxTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly bool _wasForce = UserSettings.Current.ForceCostCalculation;
    private readonly DateTime _t0 = new(2025, 3, 1, 10, 0, 0);
    private int _step;

    public void Dispose()
    {
        UserSettings.Current.ForceCostCalculation = _wasForce;
        _db.Dispose();
    }

    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    private sealed class Dialog : IDialogService
    {
        public void ShowMessage(string message, string title = "AL") { }
        public void ShowError(string message, string title = "Ошибка") { }
        public bool Confirm(string message, string title = "Подтверждение") => true;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public List<object> Shown { get; } = new();
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) { Shown.Add(content); return false; }
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private void Add(string name, int qty)
    {
        var moment = _t0.AddMinutes(++_step);
        _db.Repo.AddObjectsWithMerge(_db.Me, null, moment,
            new[] { new ObjectAddData(CatalogRef(name), moment, qty, null, null) }, NoValues, NoValues);
    }

    [Fact]
    public void а_Переключатель_режима_согласован_с_привязкой_и_выбором()
    {
        UiThread.Run(() =>
        {
            var box = new ViewModeBox();
            Assert.Equal(new[] { 0, 1 }, box.Items.Cast<ViewModeChoice>().Select(c => c.Code));
            Assert.NotNull(box.ItemTemplate);   // шаблон значков найден в ресурсах

            box.IsForm = true;
            Assert.Equal(1, box.Mode);
            Assert.Equal(1, box.SelectedValue);

            var changed = 0;
            box.ModeChanged += (_, _) => changed++;
            box.SelectedIndex = 0;
            UiThread.DoEvents();   // режим применяется после обработки выбора
            Assert.False(box.IsForm);
            Assert.Equal(0, box.Mode);
            Assert.Equal(1, changed);

            var tri = new ViewModeBox { Modes = "0,1,2", Mode = 2 };
            Assert.Equal(3, tri.Items.Count);
            Assert.Equal(2, tri.SelectedValue);
            Assert.False(tri.IsForm);

            // Шаблон пункта разворачивается: значок и подпись.
            var content = ((System.Windows.DataTemplate)tri.ItemTemplate).LoadContent();
            Assert.IsType<StackPanel>(content);
        });
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void б_Окно_цены_форма_для_одного_таблица_для_нескольких(int count, bool form)
    {
        var shell = new Shell();
        UiThread.Run(() =>
        {
            NewNamePriceNotice.Init(_db.Repo, new Dialog(), shell);
            UserSettings.Current.ForceCostCalculation = true;
            Assert.False(NewNamePriceNotice.Check());   // рубеж – нынешние названия

            for (var i = 0; i < count; i++)
            {
                Add($"Стол {i + 1}", 1);
            }

            NewNamePriceNotice.Check();
            var panel = Assert.IsType<TabbedAddPanel>(shell.Shown.Single());
            var mode = (ViewModeBox)panel.FindName("ModeToggle");
            Assert.Equal(form, mode.IsForm);
        });
    }
}
