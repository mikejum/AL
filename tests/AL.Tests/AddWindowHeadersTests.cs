using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

/// <summary>
/// ТЕСТ 96 (решения пользователя, 25.09.2026), второе окно «Добавить»:
/// а) таблица «Станет» – заголовки МАЛИНОВЫЕ, как в таблицах «Станет» прочих действий (прежде
///    чёрные, от шапки формы);
/// б) «Фт», «Сч», «Вщ» – с подсказкой и в заголовке таблицы, и в названии поля формы;
/// в) «Было» при «Добавить» всегда пусто – на этом ярлыке кнопки записей и навигация спрятаны.
/// г) первое окно «Добавить», форма: имена полей (левый столбец) МАЛИНОВЫЕ, как в формах списков
///    объектов (26.09.2026); шапка формы – чёрная.
/// </summary>
public sealed class AddWindowHeadersTests : IDisposable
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
        public bool ShowElementaryIcon { get; set; }
        public bool ShowSimpleIcon { get; set; }
        public bool ShowNonPlannedIcon { get; set; }
        public bool ShowUserTypeIcon { get; set; }
        public int TreeDepth { get; set; } = 10;
        public bool UseSystemTime { get; set; } = true;
        public bool UseCustomTime { get; set; }
        public DateTime CustomNow { get; set; }
        public string CustomNowText { get; set; } = string.Empty;
    }

    [Fact]
    public void Добавить_первое_окно_форма_имена_полей_малиновые()
        => UiThread.Run(() =>
        {
            _db.Repo.InsertReturningId("Справочник объектов", new Dictionary<string, object?> { ["Название"] = "Болт" });
            var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, new Dialog(), shell: null!);
            catalog.Load();
            catalog.IsFormMode = true;
            catalog.SelectedRow = catalog.View![0];
            var view = new ReferenceTableView { DataContext = catalog, IsPickerMode = true };
            var window = new Window { Content = view, Width = 1100, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var form = (DataGrid)view.FindName("FormGrid");
                // Имена полей – в первом столбце; на выделенной строке они белые, прочие – малиновые.
                var names = UiThread.Find<DataGridCell>(form)
                    .Where(c => c.Column.DisplayIndex == 0 && !c.IsSelected)
                    .SelectMany(c => UiThread.Find<TextBlock>(c))
                    .Where(t => !string.IsNullOrEmpty(t.Text))
                    .ToList();
                Assert.NotEmpty(names);
                Assert.All(names, t => Assert.Equal(Color.FromRgb(0xC7, 0x15, 0x85), ((SolidColorBrush)t.Foreground).Color));
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public void Добавить_второе_окно()
        => UiThread.Run(() =>
        {
            var dialog = new Dialog();
            var shell = new Shell();
            var catalog = new ObjectsRefViewModel(Microsoft.Extensions.Options.Options.Create(_db.DbOptions), _db.Repo, dialog, shell: null!);
            catalog.Load();
            var vm = new AddOperationViewModel(catalog, _db.Repo, new State { CurrentSubjectId = _db.Me }, dialog, shell);
            var tabs = new List<ObjectTab> { new(vm.BuildOperationFieldsFor(null), null, "Объект 1", isAdd: true) };
            var panel = new TabbedAddPanel(shell, dialog, "2. Добавить новые объекты в базу", tabs,
                () => vm.BuildOperationFieldsFor(null), vm.RequiredField, vm.BuildOperationLevelFields(),
                (_, _) => true);

            var window = new Window { Content = panel, Width = 1100, Height = 800, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000 };
            window.Show();
            UiThread.DoEvents();
            try
            {
                // б) форма (по умолчанию): название поля «Фт» – с подсказкой.
                var fieldName = UiThread.Find<TextBlock>(panel).First(t => t.Text == "Фт" && t.IsVisible);
                Assert.Equal("Формат: штучный, весовой, денежный", fieldName.ToolTip as string);

                // а) таблица «Станет»: заголовки малиновые, у «Фт» – подсказка.
                UiThread.Find<ToggleButton>(panel).First(b => b.Name == "ModeToggle").IsChecked = false;
                UiThread.DoEvents();
                var table = (DataGrid)panel.FindName("RecordTable");
                var headers = UiThread.Find<DataGridColumnHeader>(table).Where(h => h.Column is not null).ToList();
                Assert.NotEmpty(headers);
                Assert.All(headers, h => Assert.Equal(Color.FromRgb(0xC7, 0x15, 0x85), ((SolidColorBrush)h.Foreground).Color));
                var format = headers.First(h => h.Content as string == "Фт");
                Assert.Equal("Формат: штучный, весовой, денежный", format.ToolTip as string);
                Assert.Equal("Составные части: элементарный, составной",
                    headers.First(h => h.Content as string == "Сч").ToolTip as string);

                // в) «Было» – пусто, полоса записей спрятана; «Станет» – снова на месте.
                var bar = (FrameworkElement)panel.FindName("RecordBar");
                var tabControl = (TabControl)panel.FindName("Tabs");
                Assert.Equal(Visibility.Visible, bar.Visibility);
                tabControl.SelectedIndex = 0;
                UiThread.DoEvents();
                Assert.Equal(Visibility.Collapsed, bar.Visibility);
                tabControl.SelectedIndex = 1;
                UiThread.DoEvents();
                Assert.Equal(Visibility.Visible, bar.Visibility);
            }
            finally
            {
                window.Close();
            }
        });
}
