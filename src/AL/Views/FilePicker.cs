using System.Windows;
using Microsoft.Win32;
using AL.Services;

namespace AL.Views;

/// <summary>Показ стандартного диалога выбора файла из окна AL.</summary>
public static class FilePicker
{
    public static bool? Show(CommonDialog dialog, FrameworkElement source)
    {
        using var idleCursor = UiBusy.Suspend();
        var owner = Window.GetWindow(source) ?? Application.Current?.MainWindow;
        if (owner is null) return dialog.ShowDialog();

        // Активная копия программы может быть другой. Диалог принадлежит именно
        // окну с нажатой кнопкой, а не случайному активному HWND.
        owner.Activate();
        return dialog.ShowDialog(owner);
    }
}
