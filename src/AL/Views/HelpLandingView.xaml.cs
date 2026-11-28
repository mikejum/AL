using System.Windows;
using System.Windows.Controls;
using AL.Services;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// Текст главы Помощи в правой панели раздела меню (Операции/Отчёты): абзацы и ссылки
/// «См. также». Без кнопок «Закрыть/Назад» — это страница раздела, а не окно помощи.
/// Клик по ссылке открывает окно помощи нашего дизайна поверх (там уже есть Назад/Закрыть).
/// </summary>
public partial class HelpLandingView : UserControl
{
    public HelpLandingView()
    {
        InitializeComponent();

        // СМЕНА ЯЗЫКА — ПЕРЕСОБРАТЬ ГЛАВУ. Текст помощи не привязка, а готовый список абзацев,
        // взятый из каталога один раз; каталог же отдаёт главы на языке пользователя. Без этой
        // подписки страница раздела («Операции», «Отчёты», «Настройка») и первый экран
        // программы оставались бы на прежнем языке до следующего захода.
        // СНАЧАЛА ОТПИСКА: Loaded приходит и после возврата страницы на экран.
        Loaded += (_, _) =>
        {
            Lang.Changed -= OnLanguageChanged;
            Lang.Changed += OnLanguageChanged;
        };

        Unloaded += (_, _) => Lang.Changed -= OnLanguageChanged;
    }

    private void OnLanguageChanged() => Rebuild();

    private void Rebuild()
    {
        if (Root.DataContext is HelpSearchViewModel previous) previous.PropertyChanged -= OnSearchChanged;
        var content = new HelpLanding(Topic);
        Root.DataContext = content;
        content.PropertyChanged += OnSearchChanged;
        Scroller.ScrollToTop();
    }

    private void OnSearchChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(HelpSearchViewModel.SearchText)) Scroller.ScrollToTop();
    }

    /// <summary>Тема (заголовок главы), текст которой показать. Разрешается через каталог.</summary>
    public static readonly DependencyProperty TopicProperty =
        DependencyProperty.Register(nameof(Topic), typeof(string), typeof(HelpLandingView),
            new PropertyMetadata(string.Empty, OnTopicChanged));

    public string Topic
    {
        get => (string)GetValue(TopicProperty);
        set => SetValue(TopicProperty, value);
    }

    private static void OnTopicChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is HelpLandingView v)
        {
            v.Rebuild();
        }
    }

    private void OnLinkClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not HelpLink { Target: { } target })
        {
            return;
        }

        var shell = (Application.Current?.MainWindow?.DataContext as MainViewModel)?.Shell;
        shell?.ShowModal(new HelpView { DataContext = new HelpViewModel(shell, target) });
    }
}
