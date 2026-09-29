using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using AL.ViewModels;

namespace AL.Views;

/// <summary>Окно индивидуальных настроек контрагента (см. <see cref="SubjectSettingsViewModel"/>).</summary>
public partial class SubjectSettingsView : UserControl
{
    public SubjectSettingsView() => InitializeComponent();

    private SubjectSettingsViewModel? Vm => DataContext as SubjectSettingsViewModel;

    private void OnCancel(object sender, RoutedEventArgs e) => Vm?.Shell.CloseModal(false);

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm)
        {
            return;
        }

        if (vm.TryCommit())
        {
            vm.Shell.CloseModal(true);
            return;
        }

        FocusBox(vm.InvalidField);
    }

    /// <summary>
    /// КУРСОР НА НЕЛАДНЫЙ ПУТЬ — после сообщения (общее правило «ошибка → курсор на значение»).
    /// Поля здесь — обычные поля ввода, а не таблица, и общий FieldFocus их не находит: поле
    /// ищем по привязке к свойству модели и выделяем путь целиком, чтобы набрать поверх.
    /// Отложенно: пока окно с сообщением открыто, фокус ставить бесполезно — при его закрытии
    /// фокус вернулся бы на кнопку.
    /// </summary>
    private void FocusBox(string? property)
    {
        if (property is null)
        {
            return;
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            var box = TextBoxes(this).FirstOrDefault(b =>
                BindingOperations.GetBinding(b, TextBox.TextProperty)?.Path.Path == property);
            if (box is null)
            {
                return;
            }

            box.Focus();
            box.SelectAll();
        }), DispatcherPriority.Background);
    }

    private static IEnumerable<TextBox> TextBoxes(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBox box)
            {
                yield return box;
            }

            foreach (var inner in TextBoxes(child))
            {
                yield return inner;
            }
        }
    }

    private void OnPickIncoming(object sender, RoutedEventArgs e) => Pick(incoming: true);

    private void OnPickOutgoing(object sender, RoutedEventArgs e) => Pick(incoming: false);

    /// <summary>
    /// Выбор папки — тем же окном, что и в «Корреспонденции»: правило одно, и выглядеть оно
    /// должно одинаково.
    /// </summary>
    private void Pick(bool incoming)
    {
        if (Vm is not { } vm)
        {
            return;
        }

        var current = incoming ? vm.Incoming : vm.Outgoing;
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = incoming ? "Входящая корреспонденция" : "Исходящая корреспонденция",
            Multiselect = false,
            InitialDirectory = string.IsNullOrWhiteSpace(current) ? string.Empty : current
        };

        if (dlg.ShowDialog() != true)
        {
            return;
        }

        if (incoming)
        {
            vm.Incoming = dlg.FolderName;
        }
        else
        {
            vm.Outgoing = dlg.FolderName;
        }
    }
}
