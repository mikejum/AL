using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AL.Services;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// Значок помощи — один элемент на все окна приложения. Вставляется одной строкой рядом
/// с заголовком окна, прижатым вправо:
///
/// <code>&lt;views:HelpButton Grid.Row="0" Topic="Разрезать" /&gt;</code>
///
/// У каждого окна своя страница помощи — свойство <see cref="Topic"/>. Вид значка —
/// свойство <see cref="Variant"/> (1…5), чтобы можно было выбрать оформление, не правя
/// окна. Справка показывается окном нашего дизайна (<see cref="MessagePanel"/>), а не
/// системным окном Windows.
/// </summary>
public partial class HelpButton : UserControl
{
    public HelpButton()
    {
        InitializeComponent();
    }

    /// <summary>Страница помощи этого окна. Пусто — общая страница.</summary>
    public static readonly DependencyProperty TopicProperty =
        DependencyProperty.Register(nameof(Topic), typeof(string), typeof(HelpButton),
            new PropertyMetadata(string.Empty, OnVisualChanged));

    public string Topic
    {
        get => (string)GetValue(TopicProperty);
        set => SetValue(TopicProperty, value);
    }

    /// <summary>
    /// Вид значка. По умолчанию 3 — жёлтый круг с тёмным «?»: одинаково хорошо виден
    /// и на светлом фоне, и на тёмном. Прочие оставлены на случай, если понадобится
    /// другое оформление: 1 — сплошной синий круг, 2 — контурный с синим ободком,
    /// 4 — зелёный круг, 5 — синий скруглённый квадрат.
    /// </summary>
    public static readonly DependencyProperty VariantProperty =
        DependencyProperty.Register(nameof(Variant), typeof(int), typeof(HelpButton),
            new PropertyMetadata(3, OnVisualChanged));

    public int Variant
    {
        get => (int)GetValue(VariantProperty);
        set => SetValue(VariantProperty, value);
    }

    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is HelpButton b)
        {
            b.BuildIcon();
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => BuildIcon();

    /// <summary>Собрать рисунок значка по выбранному варианту.</summary>
    private void BuildIcon()
    {
        if (IconHost is null)
        {
            return;
        }

        IconHost.Children.Clear();
        IconButton.ToolTip = string.IsNullOrWhiteSpace(Topic)
            ? Lang.T("Помощь")
            : Lang.F("Помощь: {0}", Topic);

        Brush fill;
        Brush stroke = Brushes.Transparent;
        Brush text;
        var thickness = 0d;
        var rounded = false;

        switch (Variant)
        {
            case 1:
                fill = new SolidColorBrush(Color.FromRgb(0x1F, 0x6F, 0xEB));
                text = Brushes.White;
                break;
            case 2:
                fill = Brushes.White;
                stroke = new SolidColorBrush(Color.FromRgb(0x1F, 0x6F, 0xEB));
                text = stroke;
                thickness = 2;
                break;
            case 4:
                fill = new SolidColorBrush(Color.FromRgb(0x3F, 0xB9, 0x50));
                text = Brushes.White;
                break;
            case 5:
                fill = new SolidColorBrush(Color.FromRgb(0x1F, 0x6F, 0xEB));
                text = Brushes.White;
                rounded = true;
                break;
            default: // 3 — принятый вид: бледно-жёлтый, не оранжевый
                fill = new SolidColorBrush(Color.FromRgb(0xFF, 0xEB, 0x9E));
                text = new SolidColorBrush(Color.FromRgb(0x24, 0x29, 0x33));
                break;
        }

        if (rounded)
        {
            IconHost.Children.Add(new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(6),
                Background = fill, BorderBrush = stroke,
                BorderThickness = new Thickness(thickness)
            });
        }
        else
        {
            IconHost.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 22, Height = 22, Fill = fill,
                Stroke = stroke, StrokeThickness = thickness
            });
        }

        IconHost.Children.Add(new TextBlock
        {
            Text = "?",
            Foreground = text,
            FontWeight = FontWeights.Bold,
            FontSize = 15,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });
    }

    private void OnClick(object sender, RoutedEventArgs e) => OpenHelp();

    public void OpenHelp()
    {
        var shell = FindShell();
        if (shell is null)
        {
            return;
        }

        // Тема окна («?») разрешается в главу Помощи (с картой синонимов). Есть глава —
        // показываем окно помощи нашего дизайна (текст + ссылки + Назад/Закрыть); нет —
        // прежняя заглушка.
        var article = HelpCatalog.Find(Topic);
        if (article is not null)
        {
            shell.ShowModal(new HelpView { DataContext = new HelpViewModel(shell, article) });
            return;
        }

        var page = string.IsNullOrWhiteSpace(Topic) ? "общая" : Topic;
        shell.ShowModal(new MessagePanel(shell, MessageKind.Info,
            $"Помощь: {page}",
            $"Страница помощи «{page}» ещё не написана."));
    }

    /// <summary>
    /// Хост встроенных окон. Значок создаётся разметкой, поэтому зависимости через
    /// конструктор ему не передать — берём хост у модели главного окна.
    /// </summary>
    private static IShellHost? FindShell()
        => (Application.Current?.MainWindow?.DataContext as MainViewModel)?.Shell;
}
