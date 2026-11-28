using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;

namespace AL.Views;

/// <summary>Текстовый режим стандартного редактора операций, с запертыми объектами.</summary>
public partial class CorrectOperationView : UserControl
{
    public CorrectOperationView()
    {
        InitializeComponent();
        DataContextChanged += OnModelChanged;
    }

    private void OnModelChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not CorrectOperationViewModel vm || vm.Breakdown is null)
        {
            Content = null;
            return;
        }

        TabbedAddPanel? panel = null;
        panel = new TabbedAddPanel(vm.Shell, vm.Dialog, vm.HeaderText,
            new List<ObjectTab>(), () => new List<FieldEntry>(), string.Empty, vm.EditorFields,
            (_, _) =>
            {
                var saved = vm.TryCommit();
                if (!saved) panel!.ShowExtraFields();
                return saved;
            }, okText: "Исправить", allowRecordAddRemove: false, helpTopic: "Исправить",
            readOnlyObjects: vm.Breakdown, extraFields: vm.CorrectionFields);
        panel.ShowRestoreButton = true;
        Content = panel;
    }
}
