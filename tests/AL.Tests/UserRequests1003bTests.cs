using System.Windows;
using System.Windows.Controls;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 139 (пожелания пользователя, 03.10.2026):
/// а) «Ctrl+» слева от «Выбрать для добавления» и «Выбрать для удаления» (в прочих окнах – нет);
/// б) отбор «Пл»: «Не обязательство» → «Кроме обязательств» (отбор прежний);
/// в) поле «Отмена» (с 14.10.2026 – в «Операциях», вместе с полями воздействия) – старой базе заводится при открытии, импорт без него
///    принимается (отмена помечает строки – AmortizationLogTests, DoneWorkTests);
/// г) «Выполненная работа», выбор изготовителя: текущий субъект в списке есть.
/// </summary>
[Collection("Настройки программы")]
public sealed class UserRequests1003bTests : IDisposable
{
    private readonly TestBase _db = new();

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
        public object? Shown { get; private set; }
        public bool? ShowModal(object content, bool blocksMenu = true) { Shown = content; return false; }
        public void CloseModal(bool? result) { }
        public void CloseAllModals() { }
    }

    private MainHost.StateStub State() => new() { CurrentSubjectId = _db.Me };

    private static bool CtrlHintShown(DependencyObject root)
        => UiThread.Find<TextBlock>(root).Any(t => t.Text == "Ctrl+" && t.IsVisible);

    [Fact]
    public void а_Ctrl_слева_от_кнопок_Добавить_и_Удалить()
        => UiThread.Run(() =>
        {
            foreach (var (vm, expected) in new (CurrentObjectsViewModel, bool)[]
                     {
                         // «Добавить (Пл.+)» – действие окна «1. Выбрать объект» (09.10.2026; прежде своё окно «Выбрать шаблон»).
                         (new AddObjectsViewModel(new AddOperationViewModel(
                             new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, new Dialog(), shell: null!),
                             _db.Repo, State(), new Dialog(), new Shell()), _db.Repo, State(), new Dialog(), new Shell()), true),
                         (new DeleteObjectsViewModel(_db.Repo, State(), new Dialog(), new Shell()), true),
                         // Сделки – и у второй кнопки («Получить», «Взять в долг») Ctrl открывает пустое окно (08.10.2026).
                         (new TransferObjectsViewModel(_db.Repo, State(), new Dialog(), new Shell()), true),
                         (new ExchangeObjectsViewModel(_db.Repo, State(), new Dialog(), new Shell()), true),
                         (new LendObjectsViewModel(_db.Repo, State(), new Dialog(), new Shell()), true),
                         (new ConsumeObjectsViewModel(_db.Repo, State(), new Dialog(), new Shell()), false),
                         (new MergeObjectsViewModel(_db.Repo, State(), new Dialog(), new Shell()), false)
                     })
            {
                vm.Activate();
                var view = new CurrentObjectsView { DataContext = vm };
                var window = new Window { Content = view, Width = 1200, Height = 800, ShowActivated = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
                window.Show();
                UiThread.DoEvents();
                try
                {
                    Assert.Equal(expected, CtrlHintShown(view));
                }
                finally
                {
                    window.Close();
                }
            }
        });

    [Fact]
    public void б_Отбор_Пл_кроме_обязательств()
    {
        var vm = new CurrentObjectsViewModel(_db.Repo, State(), new Dialog(), new Shell());
        var item = vm.PlannedChoices.Single(c => c.Value == CurrentObjectsViewModel.PlannedNotObligation);
        Assert.Equal("Пл. необязательство", item.Text);
        Assert.DoesNotContain(vm.PlannedChoices, c => c.Text == "Не обязательство");
    }
}
