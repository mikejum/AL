using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using AL.Data;
using AL.Services;

namespace AL.Views;

/// <summary>
/// ОКНО «ВОЙТИ В СИСТЕМУ» (решения пользователя, 24.10.2026). Открывается при запуске поверх главного окна, меню заблокировано, пока
/// оператор не вошёл. Логин – список зарегистрированных с вводом нового: набран новый – заголовок «Зарегистрироваться и войти», и
/// «Войти» регистрирует его с вписанным паролем. «Покинуть Систему» – закрыть программу. База та же самая: регистрация лишь связывает записи
/// с оператором (<see cref="Operators"/>).
/// </summary>
public partial class LoginPanel : UserControl
{
    public const string LoginTitle = "Войти в Систему";
    public const string RegisterTitle = "Зарегистрироваться и войти в Систему";
    public const string LoginField = "Логин";
    public const string PasswordField = "Пароль";
    public const string WrongPassword = "Неверный пароль.";
    public const string EmptyLogin = "Укажите логин.";
    public const string RegisterQuestion = "Зарегистрировать нового оператора?";

    private readonly IReferenceRepository _repo;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    private readonly IReadOnlyList<string> _logins;

    /// <summary>Строка формы: имя поля, редактор, рамка «редактируемо» (общий контур двух ячеек).</summary>
    public sealed record Row(string Name, FrameworkElement Editor, Thickness Frame);

    public ComboBox LoginBox { get; }
    public PasswordBox PasswordBox { get; }

    /// <summary>Вошедший оператор (null – вход не состоялся).</summary>
    public OperatorInfo? Result { get; private set; }

    public LoginPanel(IReferenceRepository repo, IDialogService dialog, IShellHost shell)
    {
        InitializeComponent();
        _repo = repo;
        _dialog = dialog;
        _shell = shell;

        try
        {
            _logins = repo.GetOperatorLogins();
        }
        catch (Exception ex)
        {
            DebugLog.Write($"вход: операторы не прочитаны – {ex.Message}");
            _logins = Array.Empty<string>();
        }

        LoginBox = new ComboBox
        {
            IsEditable = true, IsTextSearchEnabled = true, StaysOpenOnEdit = true,
            ItemsSource = _logins, BorderThickness = new Thickness(0), Padding = new Thickness(4, 0, 4, 0),
            VerticalContentAlignment = VerticalAlignment.Center, MinHeight = 28,
        };
        // Заголовок – по каждой смене текста списка (набор и выбор): свойство Text самого списка, а не его внутреннего поля – того
        // до показа окна ещё нет.
        System.ComponentModel.DependencyPropertyDescriptor.FromProperty(ComboBox.TextProperty, typeof(ComboBox))
            .AddValueChanged(LoginBox, (_, _) => UpdateTitle());
        PasswordBox = new PasswordBox
        {
            BorderThickness = new Thickness(0), Padding = new Thickness(6, 0, 6, 0),
            VerticalContentAlignment = VerticalAlignment.Center, MinHeight = 28, PasswordChar = '●',
        };

        // КЛАВИШИ – САМИ: поля стоят в ячейках таблицы, а таблица забирает Enter и Tab себе (переход по строкам). Enter и Tab в
        // логине – к паролю; Enter в пароле – «Войти»; Tab в пароле – к кнопке, Shift+Tab – обратно.
        LoginBox.PreviewKeyDown += (_, e) =>
        {
            if ((e.Key == Key.Enter && !LoginBox.IsDropDownOpen) || (e.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None))
            {
                e.Handled = true;
                PasswordBox.Focus();
            }
            else if (e.Key == Key.Tab)
            {
                e.Handled = true;
                ExitButton.Focus();
            }
        };
        PasswordBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                TryEnter();
            }
            else if (e.Key == Key.Tab)
            {
                e.Handled = true;
                if (Keyboard.Modifiers == ModifierKeys.Shift)
                {
                    LoginBox.Focus();
                }
                else
                {
                    OkButton.Focus();
                }
            }
        };

        // СТРЕЛКИ ВВЕРХ-ВНИЗ – ПО СТРОКАМ ФОРМЫ (замечание пользователя, 24.10.2026): логин ↔ пароль, из пароля вниз – к «Войти». В
        // логине стрелка вниз не листает список (раскрытый – листает; раскрыть – Alt+↓ или F4).
        // ⚠️ НА САМОМ ОКНЕ, А НЕ НА СПИСКЕ: стрелку вниз список перехватывает своим обработчиком класса (листает пункты) раньше
        // обработчиков, подписанных на него; до окна туннель доходит раньше.
        PreviewKeyDown += (_, e) =>
        {
            UIElement? from = LoginBox.IsKeyboardFocusWithin ? LoginBox
                : PasswordBox.IsKeyboardFocused ? PasswordBox
                : OkButton.IsKeyboardFocused ? OkButton
                : ExitButton.IsKeyboardFocused ? ExitButton
                : null;
            if (from is not null && Keyboard.Modifiers == ModifierKeys.None && !LoginBox.IsDropDownOpen
                && ArrowTarget(from, e.Key) is { } target)
            {
                e.Handled = true;
                target.Focus();
            }
        };

        FormGrid.ItemsSource = new[]
        {
            new Row(LoginField, LoginBox, new Thickness(1, 1, 1, 0)),
            new Row(PasswordField, PasswordBox, new Thickness(1, 0, 1, 1)),
        };

        // Первым предлагается логин последнего входа; оператор один – он.
        var last = UserSettings.Current.LastOperatorLogin;
        LoginBox.Text = _logins.FirstOrDefault(l => string.Equals(l, last, StringComparison.CurrentCultureIgnoreCase))
                        ?? (_logins.Count == 1 ? _logins[0] : string.Empty);
        UpdateTitle();

        Loaded += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (LoginBox.Text.Length > 0)
            {
                PasswordBox.Focus();
            }
            else
            {
                LoginBox.Focus();
            }
        }), DispatcherPriority.Input);
    }

    /// <summary>Куда ведёт стрелка вверх или вниз из элемента окна (null – никуда).</summary>
    public UIElement? ArrowTarget(object from, Key key) => (from, key) switch
    {
        (ComboBox, Key.Down) => PasswordBox,
        (System.Windows.Controls.PasswordBox, Key.Up) => LoginBox,
        (System.Windows.Controls.PasswordBox, Key.Down) => OkButton,
        (Button, Key.Up) => PasswordBox,
        _ => null,
    };

    /// <summary>Логин новый (непустой и не зарегистрирован).</summary>
    public bool IsNewLogin
    {
        get
        {
            var text = (LoginBox.Text ?? string.Empty).Trim();
            return text.Length > 0 && !_logins.Any(l => string.Equals(l, text, StringComparison.CurrentCultureIgnoreCase));
        }
    }

    /// <summary>Заголовок окна (для проверок).</summary>
    public string Title => HeaderText.Text;

    /// <summary>Надпись кнопки выхода (для проверок).</summary>
    public string ExitButtonText => ExitButton.Content?.ToString() ?? string.Empty;

    private void UpdateTitle() => HeaderText.Text = Lang.T(IsNewLogin ? RegisterTitle : LoginTitle);

    /// <summary>Нажатие «Войти»: вход либо регистрация и вход. true – вошли (окно закрыто).</summary>
    public bool TryEnter()
    {
        var login = (LoginBox.Text ?? string.Empty).Trim();
        if (login.Length == 0)
        {
            Operators.LogFailedLogin(login, "логин не указан");
            _dialog.ShowMessage(EmptyLogin);
            Dispatcher.BeginInvoke(new Action(() => LoginBox.Focus()), DispatcherPriority.Input);
            return false;
        }

        // НОВЫЙ ЛОГИН – С ВОПРОСОМ (решение пользователя, 24.10.2026): «Нет» – ничего не записывается, курсор в логине (опечатка).
        var registering = IsNewLogin;
        if (registering && !_dialog.Confirm(RegisterQuestion))
        {
            Operators.LogFailedLogin(login, "регистрация отменена");
            Dispatcher.BeginInvoke(new Action(() => LoginBox.Focus()), DispatcherPriority.Input);
            return false;
        }

        OperatorInfo? op;
        try
        {
            op = registering
                ? _repo.RegisterOperator(login, PasswordBox.Password)
                : _repo.CheckOperator(login, PasswordBox.Password);
        }
        catch (Exception)
        {
            var reason = registering ? "не удалось зарегистрировать оператора" : "ошибка при проверке учётных данных";
            Operators.LogFailedLogin(login, reason);
            _dialog.ShowMessage(registering ? "Не удалось зарегистрировать оператора." : "Не удалось проверить учётные данные.");
            return false;
        }

        if (op is null)
        {
            _dialog.ShowMessage(WrongPassword);
            Dispatcher.BeginInvoke(new Action(() =>
            {
                PasswordBox.Focus();
                PasswordBox.SelectAll();
            }), DispatcherPriority.Input);
            return false;
        }

        Result = op;
        Operators.CurrentId = op.Id;
        Operators.CurrentLogin = op.Login;
        UserSettings.Current.LastOperatorLogin = op.Login;
        UserSettings.Current.Save();
        DebugLog.Write($"вход: оператор «{op.Login}»");
        _shell.CloseModal(true);
        return true;
    }

    private void OnOk(object sender, RoutedEventArgs e) => TryEnter();

    /// <summary>«Покинуть Систему» – закрыть программу (войти не захотели).</summary>
    private void OnExit(object sender, RoutedEventArgs e) => _shell.CloseModal(false);
}
