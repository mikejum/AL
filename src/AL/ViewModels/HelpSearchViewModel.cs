using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>Поиск по абзацам и ссылкам только показанной главы Помощи.</summary>
public abstract partial class HelpSearchViewModel : ObservableObject
{
    protected abstract IReadOnlyList<string> SourceBody { get; }
    protected abstract IReadOnlyList<HelpLink> SourceLinks { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchText), nameof(Body), nameof(Links), nameof(HasLinks), nameof(NothingFound))]
    private string _searchText = string.Empty;

    public bool HasSearchText => !string.IsNullOrEmpty(SearchText);
    public IReadOnlyList<string> Body => string.IsNullOrWhiteSpace(SearchText)
        ? SourceBody : SourceBody.Where(Matches).ToList();
    public IReadOnlyList<HelpLink> Links => string.IsNullOrWhiteSpace(SearchText)
        ? SourceLinks : SourceLinks.Where(link => Matches(link.Text)).ToList();
    public bool HasLinks => Links.Count > 0;
    public bool NothingFound => HasSearchText && Body.Count == 0 && Links.Count == 0;

    private bool Matches(string text)
        => text.Replace("\u0001", string.Empty).Replace("\u0002", string.Empty)
            .Contains(SearchText.Trim(), StringComparison.CurrentCultureIgnoreCase);

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    protected void RefreshContent()
    {
        SearchText = string.Empty;
        OnPropertyChanged(nameof(Body));
        OnPropertyChanged(nameof(Links));
        OnPropertyChanged(nameof(HasLinks));
        OnPropertyChanged(nameof(NothingFound));
    }
}
