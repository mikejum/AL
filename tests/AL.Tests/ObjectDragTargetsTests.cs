using System.Data;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using AL.Views;
using Xunit;

namespace AL.Tests;

public sealed class ObjectDragTargetsTests
{
    private static DragEventArgs Drag(DependencyObject target, RoutedEvent routedEvent)
    {
        var table = new DataTable();
        table.Columns.Add("ID", typeof(int));
        table.Rows.Add(1);
        var data = new DataObject("AL.ChosenRows", new List<DataRowView> { table.DefaultView[0] });
        var ctor = typeof(DragEventArgs).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance)
            .Single(c => c.GetParameters().Length == 5);
        var e = (DragEventArgs)ctor.Invoke(new object[] { data, DragDropKeyStates.None, DragDropEffects.Copy, target, new Point() });
        e.RoutedEvent = routedEvent;
        return e;
    }

    [Fact]
    public void Фон_фильтров_запрещает_перенос_а_кнопка_выполнения_принимает_его()
        => UiThread.Run(() =>
        {
            var view = new CurrentObjectsView();
            var blocked = Drag(view, DragDrop.DragOverEvent);
            view.RaiseEvent(blocked);
            Assert.Equal(DragDropEffects.None, blocked.Effects);
            Assert.True(blocked.Handled);

            var action = new ObjectMenuButton();
            var button = (Button)action.Children[0];
            button.IsEnabled = true;
            var allowed = Drag(button, DragDrop.DragOverEvent);
            button.RaiseEvent(allowed);
            Assert.Equal(DragDropEffects.Copy, allowed.Effects);
            var runs = 0;
            action.Run += (_, _) => runs++;
            button.RaiseEvent(Drag(button, DragDrop.DropEvent));
            UiThread.DoEvents();
            Assert.Equal(1, runs);
        });
}
