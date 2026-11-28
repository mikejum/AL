using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТЫ ПОЛЬЗОВАТЕЛЯ № 57–60 (17.09.2026). Справочники: зависимые ветки трёх уровней.
/// В дереве справочника создать свойство верхнего уровня, у него — зависимую ветку второго уровня,
/// в её таблицу — ещё одно поле; у ветки второго уровня — зависимую ветку третьего уровня, в её
/// таблицу — ещё одно поле. Ветки и таблицы создаются и сохраняются.
/// № 57 — «Справочник субъектов», № 58 — «Справочник объектов», № 59 — «Справочник фаз» (приход),
/// № 60 — «Справочник операций».
///
/// ОШИБКА, КОТОРУЮ ЛОВЯТ ТЕСТЫ: одно и то же дерево бывает показано дважды — страницей меню и окном
/// поверх таблицы справочника. Поле ввода новой ветки открывалось и тут же захлопывалось: оба
/// представления ставили курсор каждое в своё поле, и поле, лишившееся курсора, подтверждало пустое
/// имя — ветка пропадала. Поэтому дерево здесь показано так же дважды, а ветки заводятся кнопкой «+»
/// в верхнем представлении, вводом имени и Enter, как это делает пользователь.
///
/// «Поле в таблицу ветки» — ещё одна ветка того же родителя: ветка второго уровня — столбец таблицы
/// свойства верхнего уровня, поле рядом с ней — второй столбец той же таблицы.
/// </summary>
[Collection("Настройки программы")]
public sealed class ReferenceBranchLevelsTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;

    public ReferenceBranchLevelsTests(ITestOutputHelper output)
    {
        _db = new TestBase();
        _out = output;
    }

    public void Dispose() => _db.Dispose();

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

    private static void Pump(int times = 10)
    {
        for (var i = 0; i < times; i++)
        {
            UiThread.DoEvents();
        }
    }

    private ReferenceNavViewModel NewTree(Dialog dialog, string ownerTable, bool? phaseSide)
    {
        var vm = new ReferenceNavViewModel(_db.Repo, dialog, new Shell(), ownerTable, ownerTable, () => null!)
        {
            OpensAsPage = true,
            PhaseSide = phaseSide
        };
        return vm;
    }

    [Theory]
    [InlineData("Тест57", "Справочник субъектов", null)]
    [InlineData("Тест58", "Справочник объектов", null)]
    [InlineData("Тест59", "Поля фазы", false)]
    [InlineData("Тест60", "Поля операции", null)]
    public void Зависимые_ветки_трёх_уровней(string test, string ownerTable, bool? phaseSide)
    {
        _out.WriteLine($"{test}: {ownerTable}");
        var dialog = new Dialog();

        // Имена уникальны во всех справочниках — у каждого теста свои.
        var top = $"Страна{test[^2..]}";
        var second = $"Город{test[^2..]}";
        var secondField = $"Индекс{test[^2..]}";
        var third = $"Улица{test[^2..]}";
        var thirdField = $"Дом{test[^2..]}";

        UiThread.Run(() =>
        {
            var vm = NewTree(dialog, ownerTable, phaseSide);

            // Страница меню и окно поверх таблицы — одно дерево в двух представлениях.
            var page = new AL.Views.ReferenceNavView { DataContext = vm };
            var over = new AL.Views.ReferenceNavView { DataContext = vm };
            var grid = new Grid();
            grid.Children.Add(page);
            grid.Children.Add(over);
            var window = new Window { Content = grid, Width = 1200, Height = 800 };
            window.Show();
            window.Activate();
            vm.Load();
            Pump();

            try
            {
                // «+» у дерева с 10.10.2026 – кнопка со списком видов поля (решение пользователя): нажатие открывает список, пункт
                // «Текстовое поле» – AddBranchCommand.
                var plus = UiThread.Find<Button>(over).First(b => b.Name == "AddHereButton");

                void Select(string name)
                {
                    var item = UiThread.Find<TreeViewItem>(over)
                        .First(t => t.DataContext is ObjectHistoryNode n && n.Name == name);
                    item.Focus();
                    item.IsSelected = true;
                    Pump();
                }

                // «+» на выбранной ветви, имя — в поле ввода, Enter, «Сохранить».
                void AddBranch(string parent, string name)
                {
                    Select(parent);
                    plus.Focus();
                    Assert.True(plus.IsEnabled, $"«{parent}»: «+» притушен");
                    vm.AddBranchCommand.Execute(null);   // «+» → «Текстовое поле»
                    Pump(30);

                    var box = UiThread.Find<TextBox>(over)
                        .FirstOrDefault(t => t.IsVisible && t.DataContext is ObjectHistoryNode { IsEditing: true });
                    Assert.True(box is not null && vm.IsEditingName,
                        $"«{parent}»: поле ввода новой ветки захлопнулось. {string.Join(" | ", dialog.Messages)}");
                    Assert.True(box!.IsKeyboardFocused, $"«{parent}»: курсор не в поле ввода новой ветки");

                    box.Text = name;
                    box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box)!, 0, Key.Enter)
                    {
                        RoutedEvent = Keyboard.KeyDownEvent
                    });
                    Pump();

                    vm.SaveCommand.Execute(null);
                    Pump();
                    Assert.Empty(dialog.Messages);
                    _out.WriteLine($"  «{parent}» → «{name}»: сохранено");
                }

                AddBranch(vm.Roots[0].Name, top);        // свойство верхнего уровня
                AddBranch(top, second);                  // зависимая ветка второго уровня
                AddBranch(top, secondField);             // поле в её таблицу
                AddBranch(second, third);                // зависимая ветка третьего уровня
                AddBranch(second, thirdField);           // поле в её таблицу
            }
            finally
            {
                window.Close();
            }
        });

        // а) ветки сохранились: новое дерево, прочитанное из базы, их показывает.
        UiThread.Run(() =>
        {
            var reread = NewTree(dialog, ownerTable, phaseSide);
            reread.Load();
            var topNode = reread.Roots[0].Children.Single(c => c.Name == top);
            Assert.Equal(new[] { second, secondField }, topNode.Children.Select(c => c.Name).ToArray());
            var secondNode = topNode.Children.Single(c => c.Name == second);
            Assert.Equal(new[] { third, thirdField }, secondNode.Children.Select(c => c.Name).ToArray());
        });

        // а) таблицы созданы: у свойства верхнего уровня — таблица с полями второго уровня, у ветки
        // второго уровня — таблица с полями третьего.
        var topTable = _db.Repo.FindExtraReference(ownerTable, top);
        Assert.NotNull(topTable);
        var topColumns = _db.Repo.GetColumnNames(topTable!.TableName);
        _out.WriteLine($"  таблица «{top}» ({topTable.TableName}): {string.Join(", ", topColumns)}");
        Assert.Contains(second, topColumns);
        Assert.Contains(secondField, topColumns);

        var secondTable = _db.Repo.FindExtraReference(topTable.TableName, second);
        Assert.NotNull(secondTable);
        var secondColumns = _db.Repo.GetColumnNames(secondTable!.TableName);
        _out.WriteLine($"  таблица «{second}» ({secondTable.TableName}): {string.Join(", ", secondColumns)}");
        Assert.Contains(third, secondColumns);
        Assert.Contains(thirdField, secondColumns);
    }
}
