using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;
using AL.Views;
using Xunit;

namespace AL.Tests;

public sealed class RestoreOperationTests
{
    [Fact]
    public void RestoreReturnsOpeningFieldsAndRowsAfterReload()
    {
        UiThread.Run(() =>
        {
            var model = new EditorData();
            model.Labour.SetTool(11, "Молоток");
            var openingRow = new FieldTableRow(new[] { new FieldEntry { Value = "Первое значение" } });
            model.Rows.Add(openingRow);
            var restore = new RestoreOperationButton();
            var panel = new StackPanel();
            panel.Children.Add(restore);
            var editor = new UserControl { DataContext = model, Content = panel };
            var window = new Window { Content = editor, Width = 400, Height = 200 };
            window.Show();

            try
            {
                UiThread.DoEvents();
                Assert.False(restore.IsEnabled);

                model.Labour.SetTool(12, "Молоток");
                UiThread.DoEvents();
                Assert.True(restore.IsEnabled);
                restore.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                UiThread.DoEvents();
                model.Labour.SetTool(11, "Молоток");
                UiThread.DoEvents();
                Assert.False(restore.IsEnabled);

                model.Labour.SetTool(13, "Рубанок");
                UiThread.DoEvents();
                Assert.True(restore.IsEnabled);
                restore.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                UiThread.DoEvents();
                Assert.Equal("Молоток", model.LabourField.LabourToolName);
                Assert.False(restore.IsEnabled);

                model.Clock.Value = "10:01";
                UiThread.DoEvents();
                Assert.False(restore.IsEnabled);

                openingRow.Fields[0].Value = "Правка";
                UiThread.DoEvents();
                Assert.True(restore.IsEnabled);

                model.Rows.Remove(openingRow);
                model.Rows.Add(new FieldTableRow(Array.Empty<FieldEntry>()));
                window.Content = null;
                UiThread.DoEvents();
                window.Content = editor;
                UiThread.DoEvents();
                Assert.True(restore.IsEnabled);

                restore.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                UiThread.DoEvents();
                Assert.Same(openingRow, Assert.Single(model.Rows));
                Assert.Equal("Первое значение", openingRow.Fields[0].Value);
                Assert.Equal("10:01", model.Clock.Value);
                Assert.False(restore.IsEnabled);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private sealed class EditorData
    {
        public LabourField Labour { get; } = new();
        public FieldEntry LabourField => Labour.Field;
        public ObservableCollection<FieldTableRow> Rows { get; } = new();
        public FieldEntry Clock { get; } = new() { Value = "10:00", IsReadOnly = true };
    }
}
