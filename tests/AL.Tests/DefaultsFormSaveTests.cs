using System.Windows;
using System.Windows.Controls;
using AL.Services;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

[Collection("Настройки программы")]
public sealed class DefaultsFormSaveTests : IDisposable
{
    private readonly TestBase _db = new();
    public void Dispose() => _db.Dispose();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Сохранить_доступно_при_наборе_в_форме_без_выхода_из_ячейки(bool service)
        => UiThread.Run(() =>
        {
            var vm = new DefaultsViewModel(_db.Repo, new MainHost.DialogStub());
            Assert.True(vm.Load());
            vm.IsFormMode = true;
            vm.ActiveTab = service ? 1 : 0;
            var row = (service ? vm.ServiceRows : vm.UserRows).First(r => !r.IsLabour);
            vm.Current = row;
            var saved = UserSettings.HasDefault(row.Key) ? UserSettings.GetDefault(row.Key) : null;
            var view = new DefaultsView { DataContext = vm };
            var window = new Window { Content = view, Width = 1200, Height = 700,
                Left = -20000, Top = -20000, ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.Manual };
            window.Show();
            UiThread.DoEvents();
            try
            {
                var save = UiThread.Find<Button>(view).Single(b => ReferenceEquals(b.Command, vm.SaveCommand));
                Assert.False(save.IsEnabled);
                var grid = UiThread.Find<DataGrid>(view).Single(g => g.IsVisible && g.Items.Contains(row.ValueField));
                var column = grid.Columns.Last();
                grid.ScrollIntoView(row.ValueField, column);
                grid.CurrentCell = new DataGridCellInfo(row.ValueField, column);
                grid.Focus();
                Assert.True(grid.BeginEdit());
                grid.UpdateLayout();
                var content = column.GetCellContent(row.ValueField);
                var editor = UiThread.Find<TextBox>(content).Single();
                editor.Focus();
                editor.Text = "Новое умолчание";
                UiThread.DoEvents();

                Assert.True(editor.IsKeyboardFocusWithin);
                Assert.True(vm.HasChanges);
                Assert.True(save.IsEnabled);
                Assert.Equal("Новое умолчание", row.Value);
                Assert.True(((DataGridCell)content.Parent).IsEditing);
                save.Command!.Execute(null);
                Assert.Equal("Новое умолчание", UserSettings.GetDefault(row.Key));
                Assert.False(vm.HasChanges);
                Assert.False(save.IsEnabled);
            }
            finally
            {
                window.Close();
                if (saved is null) UserSettings.ClearDefault(row.Key);
                else UserSettings.SetDefault(row.Key, saved);
            }
        });
}
