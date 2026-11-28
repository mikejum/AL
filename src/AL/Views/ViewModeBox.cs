using System.Windows;
using System.Windows.Controls;

namespace AL.Views;

/// <summary>Пункт выбора режима просмотра: код (0 – таблица, 1 – форма, 2 – дерево, 3 – сеть, 4 – иконки) и подпись.</summary>
public sealed record ViewModeChoice(int Code, string Text)
{
    public bool IsTable => Code == 0;
    public bool IsForm => Code == 1;
    public bool IsTree => Code == 2;
    public bool IsNetwork => Code == 3;
    public bool IsIcons => Code == 4;
}

/// <summary>
/// ПЕРЕКЛЮЧАТЕЛЬ РЕЖИМА ПРОСМОТРА – ПО ОБРАЗЦУ ФИЛЬТРОВ (решение пользователя, 02.10.2026): выпадающий
/// список со значками; в закрытом виде – значок текущего режима, в раскрытом – значки с подписями
/// (шаблон <c>ViewModeIcon</c> в Styles.xaml). Прежде – кнопка-переключатель (таблица ↔ форма) и
/// кнопка-цикл режимов в смотровых окнах.
///
/// Два способа привязки: <see cref="IsForm"/> (таблица/форма – прежнее <c>IsChecked</c> кнопки) и
/// <see cref="Mode"/> (код режима – прежний цикл <c>ViewMode</c>); набор режимов – <see cref="Modes"/>.
/// </summary>
public class ViewModeBox : ComboBox
{
    private static readonly Dictionary<int, string> Names = new()
    {
        [0] = "Таблица",
        [1] = "Форма",
        [2] = "Дерево",
        [3] = "Сеть",
        [4] = "Иконки"
    };

    private bool _syncing;

    /// <summary>
    /// ГОРЯЧИЕ КЛАВИШИ РЕЖИМА (решение пользователя, 18.10.2026): Ctrl+P – таблица, Ctrl+O – форма, Ctrl+I – иконки (сперва просил
    /// Shift, затем предпочёл Ctrl: Shift+буква в поле ввода – заглавная буква; в Windows и в программе эти Ctrl свободны). Переключается
    /// первый видимый переключатель показанного окна (<paramref name="root"/> – встроенное окно либо страница), где режим есть;
    /// тем же путём, что выбор в списке. false – переключателя с таким режимом нет.
    /// </summary>
    public static bool SwitchIn(DependencyObject root, int code)
    {
        if (Find(root, code) is not { } box)
        {
            return false;
        }

        if (box.Mode != code)
        {
            box.SelectedValue = code;
        }

        return true;
    }

    /// <summary>Режим по клавише: P – таблица, O – форма, I – иконки, U – сеть; иначе null.</summary>
    public static int? CodeOfKey(System.Windows.Input.Key key) => key switch
    {
        System.Windows.Input.Key.P => 0,
        System.Windows.Input.Key.O => 1,
        System.Windows.Input.Key.I => 4,
        System.Windows.Input.Key.U => 3,   // Ctrl+U – «Сеть» итога «Трассировки» (решение пользователя, 19.10.2026)
        _ => null
    };

    private static ViewModeBox? Find(DependencyObject parent, int code)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is UIElement { IsVisible: false })
            {
                continue;
            }

            if (child is ViewModeBox { IsEnabled: true } box
                && box.ItemsSource is IEnumerable<ViewModeChoice> choices && choices.Any(c => c.Code == code))
            {
                return box;
            }

            if (Find(child, code) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    public ViewModeBox()
    {
        Width = 54;
        Height = 30;
        VerticalAlignment = VerticalAlignment.Center;
        VerticalContentAlignment = VerticalAlignment.Center;
        SelectedValuePath = nameof(ViewModeChoice.Code);
        SetResourceReference(ItemTemplateProperty, "ViewModeIcon");
        // ОФОРМЛЕНИЕ – КАК У ПРЕЖНЕЙ КНОПКИ-ПЕРЕКЛЮЧАТЕЛЯ: тёмная плашка, светлый значок, тёмный список
        // (решение пользователя, 02.10.2026: стандартный светлый список в тёмной полосе не подходит).
        SetResourceReference(StyleProperty, "ViewModeBoxStyle");
        Rebuild();
    }

    /// <summary>Режимы через запятую: «0,1» (по умолчанию – таблица и форма), «0,1,2» – и дерево.</summary>
    public string Modes
    {
        get => (string)GetValue(ModesProperty);
        set => SetValue(ModesProperty, value);
    }

    public static readonly DependencyProperty ModesProperty = DependencyProperty.Register(
        nameof(Modes), typeof(string), typeof(ViewModeBox),
        new PropertyMetadata("0,1", (d, _) => ((ViewModeBox)d).Rebuild()));

    /// <summary>Код выбранного режима.</summary>
    public int Mode
    {
        get => (int)GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    public static readonly DependencyProperty ModeProperty = DependencyProperty.Register(
        nameof(Mode), typeof(int), typeof(ViewModeBox),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, e) => ((ViewModeBox)d).OnModeChanged((int)e.NewValue)));

    /// <summary>Выбрана ли форма (для окон «таблица/форма»).</summary>
    public bool IsForm
    {
        get => (bool)GetValue(IsFormProperty);
        set => SetValue(IsFormProperty, value);
    }

    public static readonly DependencyProperty IsFormProperty = DependencyProperty.Register(
        nameof(IsForm), typeof(bool), typeof(ViewModeBox),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, e) => ((ViewModeBox)d).OnIsFormChanged((bool)e.NewValue)));

    /// <summary>Режим сменился (выбором в списке либо привязкой).</summary>
    public event RoutedEventHandler? ModeChanged;

    private void Rebuild()
    {
        var codes = (Modes ?? "0,1").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => int.TryParse(s, out var c) ? c : -1).Where(Names.ContainsKey).ToList();
        _syncing = true;
        try
        {
            ItemsSource = codes.Select(c => new ViewModeChoice(c, Names[c])).ToList();
            SelectedValue = Mode;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnModeChanged(int mode)
    {
        if (_syncing)
        {
            return;
        }

        _syncing = true;
        try
        {
            SelectedValue = mode;
            IsForm = mode == 1;
        }
        finally
        {
            _syncing = false;
        }

        ModeChanged?.Invoke(this, new RoutedEventArgs());
    }

    private void OnIsFormChanged(bool isForm)
    {
        if (!_syncing)
        {
            Mode = isForm ? 1 : 0;
        }
    }

    protected override void OnSelectionChanged(SelectionChangedEventArgs e)
    {
        base.OnSelectionChanged(e);

        // ⚠️ ВЫБОР В СПИСКЕ НЕ ВСПЛЫВАЕТ К РОДИТЕЛЯМ (ошибка пользователя, 02.10.2026): прежняя кнопка
        // такого события не давала, а обработчики выбора таблиц окна принимали его за своё – WPF падал
        // на «SelectedItems … только в режимах множественного выделения». Смена режима – ПОСЛЕ выбора:
        // окно перестраивается (таблица ↔ форма) уже не посреди обработки события списка.
        e.Handled = true;
        if (!_syncing && SelectedValue is int code && code != Mode)
        {
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() =>
            {
                if (SelectedValue is int now && now != Mode)
                {
                    Mode = now;
                }

                // МОДЕЛЬ НЕ ПРИНЯЛА ВЫБОР (ошибка пользователя, 22.10.2026): «Сеть» «Трассировки» – окно поверх итога, режим остаётся прежним.
                // Привязка возвращает режим, но выбранный пункт списка оставался «Сетью» – повторный выбор её не замечался.
                if (SelectedValue is int shown && shown != Mode)
                {
                    _syncing = true;
                    try
                    {
                        SelectedValue = Mode;
                    }
                    finally
                    {
                        _syncing = false;
                    }
                }
            }));
        }
    }
}
