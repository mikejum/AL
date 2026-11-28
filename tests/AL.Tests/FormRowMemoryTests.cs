using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 138 (ошибка пользователя, 03.10.2026): при листании ФОРМЫ стрелками ←/→ (и кнопками) выделенной
/// остаётся та же строка-поле, а не первая. Прежний тест 136 проверял только справочник при программном
/// выделении; в списках объектов окно после листания само ставило курсор (и обходило механизм).
/// </summary>
[Collection("Настройки программы")]
public sealed class FormRowMemoryTests : IDisposable
{
    private readonly TestBase _db = new();
    private readonly ITestOutputHelper _out;
    private static readonly DateTime T0 = new(2026, 1, 1, 10, 0, 0);
    private static readonly IReadOnlyList<PhaseValueData> NoValues = Array.Empty<PhaseValueData>();

    public FormRowMemoryTests(ITestOutputHelper output) => _out = output;

    public void Dispose() => _db.Dispose();

    private sealed class Dialog : IDialogService
    {
        public void ShowMessage(string message, string title = "AL") { }
        public void ShowError(string message, string title = "Ошибка") { }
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

    private int CatalogRef(string name)
        => _db.Repo.FindId("Справочник объектов", "Название", name) is { } id
            ? Convert.ToInt32(id)
            : _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = name });

    private static void Key(DataGrid grid, Key key)
    {
        var source = PresentationSource.FromVisual(grid)!;
        var target = Keyboard.FocusedElement as UIElement ?? grid;
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = UIElement.PreviewKeyDownEvent });
    }

    [Fact]
    public void Список_объектов_листание_формы_стрелками_и_кнопками()
    {
        foreach (var (name, i) in new[] { "Болт", "Гайка", "Шайба" }.Select((n, i) => (n, i)))
        {
            _db.Repo.AddObjectsWithMerge(_db.Me, null, T0.AddMinutes(i),
                new[] { new ObjectAddData(CatalogRef(name), T0.AddMinutes(i), 5, null, null) }, NoValues, NoValues);
        }

        UiThread.Run(() =>
        {
            FormRowMemory.Register();
            var vm = ObjectListTestFactory.All(_db.Repo, new MainHost.StateStub { CurrentSubjectId = _db.Me }, new Dialog(), new Shell());
            vm.Activate();
            var view = new CurrentObjectsView { DataContext = vm };
            var window = new Window { Content = view, Width = 1200, Height = 800,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
            window.Show();
            window.Activate();
            UiThread.DoEvents();
            try
            {
                vm.IsFormMode = true;
                UiThread.DoEvents();
                var form = (DataGrid)view.FindName("FormGrid");
                Assert.True(form.IsVisible);
                Assert.True(form.Items.Count >= 4, "мало полей: " + form.Items.Count);

                // Пользователь встал на поле ниже первого (фокус в ячейке).
                var pick = 3;
                PickerNavigation.FocusCell(form, pick, 1);
                UiThread.DoEvents();
                var name = ((FieldEntry)form.SelectedItem).Name;
                _out.WriteLine($"выделено «{name}» ({pick}), фокус в таблице: {form.IsKeyboardFocusWithin}");

                Key(form, System.Windows.Input.Key.Right);
                UiThread.DoEvents();
                _out.WriteLine($"→: {form.SelectedIndex} «{(form.SelectedItem as FieldEntry)?.Name}»");
                Assert.Equal(pick, form.SelectedIndex);

                Key(form, System.Windows.Input.Key.Left);
                UiThread.DoEvents();
                _out.WriteLine($"←: {form.SelectedIndex}");
                Assert.Equal(pick, form.SelectedIndex);

                // Кнопки листания (фокус уходит из таблицы).
                vm.NextRecordCommand.Execute(null);
                UiThread.DoEvents();
                _out.WriteLine($"кнопка: {form.SelectedIndex}");
                Assert.Equal(pick, form.SelectedIndex);
                Assert.Equal(name, ((FieldEntry)form.SelectedItem).Name);
            }
            finally
            {
                window.Close();
            }
        });
    }
}
