using System;
using System.Collections.Generic;
using System.Linq;
using AL.Data;
using AL.Services;
using AL.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 98 (ошибка, найденная пользователем 29.09.2026). «Справочник фаз»: у свойства «Доходы 2»
/// заведена зависимая ветка с запретным для Access знаком в имени. Прежде имя принималось, падала
/// лишь запись структуры — и ветку нельзя было ни исправить, ни удалить («сначала сохраните»), а
/// значок «дерево» из окна таблицы показывал дерево стороны отдельно, без единой кнопки правки.
/// Проверяется:
/// а) имя с . ! ` [ ] не принимается ПРИ ВВОДЕ: сообщение, ввод открыт, набранное исправляется
///    и записывается;
/// б) несохранённая ветка удаляется без записи структуры;
/// в) значок «дерево» у дерева стороны фаз не показывает его окном, а закрывает стопку окон
///    (страница фаз с кнопками под ней).
/// Проверка — во всех четырёх справочниках (субъектов, объектов, фаз, операций; просьба
/// пользователя), включая переименование записанного поля.
/// </summary>
[Collection("Настройки программы")]
public sealed class BranchBadNameTests : IDisposable
{
    private readonly TestBase _db;
    private readonly ITestOutputHelper _out;

    public BranchBadNameTests(ITestOutputHelper output)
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
        public bool Confirm(string message, string title = "Подтверждение") => false;
        public string? Prompt(string message, string title = "AL", string initial = "") => null;
    }

    private sealed class Shell : IShellHost
    {
        public int Shown { get; private set; }
        public int ClosedAll { get; private set; }
        public object? OverlayContent => null;
        public bool IsModalActive => false;
        public int ModalGeneration => 0;
        public bool IsMenuBlocked => false;
        public bool? ShowModal(object content, bool blocksMenu = true) { Shown++; return true; }
        public void CloseModal(bool? result) { }
        public void CloseAllModals() => ClosedAll++;
    }

    private static ObjectHistoryNode Find(ReferenceNavViewModel vm, string name)
    {
        ObjectHistoryNode? Walk(IEnumerable<ObjectHistoryNode> nodes)
        {
            foreach (var n in nodes)
            {
                if (n.Name == name)
                {
                    return n;
                }

                if (Walk(n.Children) is { } hit)
                {
                    return hit;
                }
            }

            return null;
        }

        return Walk(vm.Roots) ?? throw new InvalidOperationException($"В дереве нет «{name}»");
    }

    /// <summary>Завести ветку под <paramref name="parent"/> и вписать имя, как Enter в строке.</summary>
    private static void AddBranch(ReferenceNavViewModel vm, string parent, string name)
    {
        vm.Selected = Find(vm, parent);
        vm.AddBranchCommand.Execute(null);
        Assert.True(vm.IsEditingName, $"«{parent}»: ввод имени новой ветки не открылся");
        vm.Selected!.EditingName = name;
        vm.CommitEditByKeyboard();
    }

    [Theory]
    [InlineData("С", "Справочник субъектов", null)]
    [InlineData("О", "Справочник объектов", null)]
    [InlineData("Ф", "Поля фазы", false)]
    [InlineData("П", "Поля операции", null)]
    public void Запретный_знак_в_имени_ветки(string tag, string ownerTable, bool? phaseSide)
    {
        _out.WriteLine(ownerTable);
        var top = $"Доходы Т98{tag}";
        var extra = $"Лишняя Т98{tag}";
        var good = $"Цена опт{tag}";
        UiThread.Run(() =>
        {
            var dialog = new Dialog();
            var shell = new Shell();
            var vm = new ReferenceNavViewModel(_db.Repo, dialog, shell, ownerTable, ownerTable,
                () => null!)
            {
                OpensAsPage = true,
                PhaseSide = phaseSide,
                IsEmbedded = phaseSide is not null // дерево стороны фаз живёт во вкладке страницы
            };
            vm.Load();

            // Свойство фазы с зависимой таблицей — как «Доходы 2» у пользователя.
            AddBranch(vm, vm.Roots[0].Name, top);
            AddBranch(vm, top, $"Статья Т98{tag}");
            vm.SaveCommand.Execute(null);
            Assert.Empty(dialog.Messages);

            // а) запретный знак — отказ при вводе, ввод открыт, набранное не потеряно.
            AddBranch(vm, top, $"Цена.опт{tag}");
            _out.WriteLine(string.Join(" | ", dialog.Messages));
            Assert.Single(dialog.Messages);
            Assert.Contains("не может содержать", dialog.Messages[0]);
            Assert.True(vm.IsEditingName, "после отказа ввод имени закрылся");
            Assert.Equal($"Цена.опт{tag}", vm.Selected!.EditingName);

            // Исправили — принято и записано.
            vm.Selected.EditingName = good;
            vm.CommitEditByKeyboard();
            Assert.False(vm.IsEditingName);
            vm.SaveCommand.Execute(null);
            Assert.Single(dialog.Messages);
            var link = _db.Repo.FindExtraReference(ownerTable, top);
            Assert.NotNull(link);
            Assert.Contains(good, _db.Repo.GetColumnNames(link!.TableName));

            // б) несохранённая ветка удаляется без записи структуры.
            AddBranch(vm, top, extra);
            Assert.True(vm.Dirty);
            vm.Selected = Find(vm, extra);
            vm.DeleteFieldCommand.Execute(null);
            Assert.Single(dialog.Messages);
            Assert.False(vm.Dirty);
            Assert.DoesNotContain(Find(vm, top).Children, c => c.Name == extra);

            // а') переименование записанного поля — та же проверка.
            vm.Selected = Find(vm, good);
            vm.EditFieldCommand.Execute(null);
            Assert.True(vm.IsEditingName, "ввод имени при правке не открылся");
            vm.Selected!.EditingName = $"Цена [опт]{tag}";
            vm.CommitEditByKeyboard();
            Assert.Equal(2, dialog.Messages.Count);
            Assert.Contains("не может содержать", dialog.Messages[1]);
            Assert.True(vm.IsEditingName, "после отказа ввод имени закрылся");
            vm.CancelEdit(vm.Selected);
            Assert.False(vm.Dirty);

            // в) значок «дерево» из таблицы: дерево стороны фаз окном не показывается (страница
            // фаз с кнопками — под стопкой окон), прочие деревья — встроенным окном, как прежде.
            vm.ShowFromTable();
            Assert.Equal(phaseSide is null ? 1 : 0, shell.Shown);
            Assert.Equal(phaseSide is null ? 0 : 1, shell.ClosedAll);
        });
    }
}
