using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using AL.Services;

namespace AL.Views;

/// <summary>Вид встроенной карточки сообщения.</summary>
public enum MessageKind
{
    /// <summary>Информация: одна кнопка «ОК».</summary>
    Info,

    /// <summary>Ошибка: одна кнопка «ОК».</summary>
    Error,

    /// <summary>Подтверждение: кнопки «Да» / «Нет».</summary>
    Confirm,

    /// <summary>Ввод строки: поле ввода + «ОК» / «Назад» (прежде «Отмена», решение пользователя, 19.09.2026).</summary>
    Prompt
}

/// <summary>
/// Встроенная карточка сообщения (по центру правого окна). Заменяет системные
/// MessageBox: единый стиль, закрывается через <see cref="IShellHost"/>.
/// </summary>
public partial class MessagePanel : UserControl
{
    private readonly IShellHost _host;
    private readonly MessageKind _kind;

    public MessagePanel(IShellHost host, MessageKind kind, string title, string message, string initial = "")
    {
        InitializeComponent();
        _host = host;
        _kind = kind;

        // Справочная надпись вверху всегда «Сообщение системы»; параметр title
        // сохранён для совместимости интерфейса диалогов, но не показывается.
        _ = title;
        MessageText.Text = message;

        switch (kind)
        {
            case MessageKind.Confirm:
                YesButton.Visibility = Visibility.Visible;
                NoButton.Visibility = Visibility.Visible;
                break;

            case MessageKind.Prompt:
                InputBox.Text = initial;
                InputBox.Visibility = Visibility.Visible;
                OkButton.Visibility = Visibility.Visible;
                CancelButton.Visibility = Visibility.Visible;
                break;

            default: // Info / Error
                // По просьбе (на пробу): в сообщениях системы кнопка «ОК» → «Понятно» (прежде «Я понял», замена – решение пользователя, 21.09.2026).
                // Для ввода (Prompt) остаётся «ОК». Легко откатить — вернуть текст «ОК».
                OkButton.Content = Lang.T("Понятно");
                OkButton.Visibility = Visibility.Visible;
                break;
        }
    }

    /// <summary>Введённое значение (для режима ввода).</summary>
    public string Value => InputBox.Text;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Dispatcher.BeginInvoke(new System.Action(() =>
        {
            if (_kind == MessageKind.Prompt)
            {
                InputBox.Focus();
                InputBox.SelectAll();
            }
            else
            {
                Focus();
            }
        }), DispatcherPriority.Background);
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                // Enter = «ОК» / «Да» (в режиме ввода — с подтверждением значения).
                e.Handled = true;
                _host.CloseModal(true);
                break;

            case Key.Escape:
                e.Handled = true;
                // Для информации/ошибки Esc равнозначен «ОК».
                _host.CloseModal(_kind is MessageKind.Info or MessageKind.Error);
                break;
        }
    }

    private void OnOk(object sender, RoutedEventArgs e) => _host.CloseModal(true);

    private void OnCancel(object sender, RoutedEventArgs e) => _host.CloseModal(false);

    private void OnYes(object sender, RoutedEventArgs e) => _host.CloseModal(true);

    private void OnNo(object sender, RoutedEventArgs e) => _host.CloseModal(false);
}
