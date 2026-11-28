using System.Windows;
using System.Windows.Controls;
using AL.Services;
using AL.ViewModels;

namespace AL.Views;

public sealed class LabourToolPickerButton : Button
{
    protected override void OnClick()
    {
        base.OnClick();
        if (DataContext is FieldEntry { SelectLabourTool: { } select }
            && Window.GetWindow(this)?.DataContext is MainViewModel main
            && main.FindPage<OperationsViewModel>()?.Objects is ObjectChooserViewModel host
            && host.ChooseTool() is { } tool)
        {
            select(tool.Id, tool.Name);
        }
    }
}

public sealed class LabourToolSplitter : GridSplitter
{
    private const string WidthKey = "Работа выполнена: ширина орудия";

    public LabourToolSplitter()
    {
        Loaded += (_, _) =>
        {
            if (Parent is Grid grid)
                grid.ColumnDefinitions[0].Width = new GridLength(UserSettings.Current.GetViewMode(WidthKey, 180));
        };
        DragCompleted += (_, e) =>
        {
            if (!e.Canceled && Parent is Grid grid)
            {
                UserSettings.Current.SetViewMode(WidthKey, (int)Math.Round(grid.ColumnDefinitions[0].Width.Value));
                UserSettings.Current.Save();
            }
        };
    }
}
