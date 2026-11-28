using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using AL.ViewModels;

namespace AL.Views;

/// <summary>Окно помощи: текст главы, ссылки «См. также», кнопки «Назад»/«Закрыть».
/// При переходе на другую главу прокрутка возвращается в начало.</summary>
public partial class HelpView : UserControl
{
    public HelpView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;

        // СМЕНА ЯЗЫКА — ПЕРЕЧИТАТЬ ГЛАВУ. Текст помощи не привязка, а готовый список абзацев,
        // взятый из каталога один раз. СНАЧАЛА ОТПИСКА: Loaded приходит и после возврата окна
        // на экран, а Unloaded между ними может и не быть.
        Loaded += (_, _) =>
        {
            AL.Services.Lang.Changed -= OnLanguageChanged;
            AL.Services.Lang.Changed += OnLanguageChanged;
        };

        Unloaded += (_, _) => AL.Services.Lang.Changed -= OnLanguageChanged;
    }

    private void OnLanguageChanged() => _vm?.RefreshLanguage();

    private HelpViewModel? _vm;

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
        }

        _vm = DataContext as HelpViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Сменилась глава (переход по ссылке или «Назад») — читаем с начала.
        if (e.PropertyName is nameof(HelpViewModel.Current) or nameof(HelpSearchViewModel.SearchText))
        {
            Scroller.ScrollToTop();
        }
    }
}
