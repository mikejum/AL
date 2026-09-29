using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// ЗНАЧОК «НАЗАД» — возврат в предыдущее окно. Ставится рядом со значком помощи (левее его) и
/// сам ничего не решает: всю работу делает оболочка (<see cref="MainViewModel.GoBack"/>), потому
/// что «предыдущее» у окна и у страницы разное — окно закрывается, страница берётся из истории.
///
/// Модель оболочки берётся тем же путём, что у значка помощи: через главное окно. Свои модели у
/// окон разные, а этот значок один на всех, и передавать ему что-то в разметке незачем.
/// </summary>
public partial class BackButton : UserControl
{
    public BackButton()
    {
        InitializeComponent();
    }

    private void OnClick(object sender, RoutedEventArgs e)
        => (Application.Current?.MainWindow?.DataContext as MainViewModel)?.GoBack();
}
