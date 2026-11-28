using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>Одна строка «См. также»: текст и глава-цель (null — просто текст, не ссылка).</summary>
public sealed record HelpLink(string Text, HelpArticle? Target)
{
    public bool IsLink => Target is not null;
}

/// <summary>Содержимое главы для показа в правой панели раздела меню (текст + ссылки, без кнопок).</summary>
public sealed class HelpLanding : HelpSearchViewModel
{
    public HelpLanding(string? topic)
    {
        var article = HelpCatalog.Find(topic);
        _body = article?.Body ?? System.Array.Empty<string>();
        _links = article is null ? Array.Empty<HelpLink>() : LinksFor(article).ToList();
        LinksHeading = HeadingFor(article);
    }

    private readonly IReadOnlyList<string> _body;
    private readonly IReadOnlyList<HelpLink> _links;
    protected override IReadOnlyList<string> SourceBody => _body;
    protected override IReadOnlyList<HelpLink> SourceLinks => _links;

    public string LinksHeading { get; }

    internal static string HeadingFor(HelpArticle? article) =>
        Lang.T(ReferenceEquals(article, HelpCatalog.Articles[0]) ? "Оглавление" : "См. также:");

    internal static IEnumerable<HelpLink> LinksFor(HelpArticle article) =>
        ReferenceEquals(article, HelpCatalog.Articles[0])
            ? HelpCatalog.Articles.Select(chapter =>
                new HelpLink(chapter.Title, chapter))
            : article.SeeAlso.Select(link => new HelpLink(link.TrimEnd('.', ' ').Trim(), HelpCatalog.Find(link)));
}

/// <summary>
/// Окно помощи нашего дизайна: заголовок главы, её текст и ссылки «См. также». Открывается
/// поверх окна, из которого вызвана; «Закрыть» возвращает туда, «Назад» — на предыдущую
/// просмотренную главу (история переходов по ссылкам).
/// </summary>
public sealed partial class HelpViewModel : HelpSearchViewModel
{
    private readonly IShellHost _shell;
    private readonly Stack<HelpArticle> _history = new();

    public HelpViewModel(IShellHost shell, HelpArticle article)
    {
        _shell = shell;
        _current = article;
    }

    [ObservableProperty]
    private HelpArticle _current;

    public string Title => Current.Title;

    protected override IReadOnlyList<string> SourceBody => Current.Body;
    protected override IReadOnlyList<HelpLink> SourceLinks => HelpLanding.LinksFor(Current).ToList();

    public string LinksHeading => HelpLanding.HeadingFor(Current);

    public bool CanGoBack => _history.Count > 0;

    partial void OnCurrentChanged(HelpArticle value)
    {
        OnPropertyChanged(nameof(Title));
        RefreshContent();
        OnPropertyChanged(nameof(LinksHeading));
        OnPropertyChanged(nameof(CanGoBack));
    }

    /// <summary>
    /// СМЕНА ЯЗЫКА ПРИ ОТКРЫТОМ ОКНЕ. Показанная глава и вся история переходов — записи
    /// каталога, взятые однажды; переводим их на текущий язык по номеру главы (списки идут
    /// глава в главу). Иначе окно осталось бы на прежнем языке до закрытия, а «Назад»
    /// возвращало бы к главам на другом языке.
    /// </summary>
    public void RefreshLanguage()
    {
        // Стопку разбираем и складываем заново: Stack не правится по месту, а порядок
        // («последняя просмотренная — сверху») терять нельзя.
        var back = _history.ToArray();      // сверху вниз
        _history.Clear();
        for (var i = back.Length - 1; i >= 0; i--)
        {
            _history.Push(HelpCatalog.Same(back[i]) ?? back[i]);
        }

        if (HelpCatalog.Same(Current) is { } same && !ReferenceEquals(same, Current))
        {
            Current = same;
        }
    }

    /// <summary>Перейти по ссылке «См. также» (текущая глава кладётся в историю).</summary>
    [RelayCommand]
    private void Open(HelpLink? link)
    {
        if (link?.Target is null || ReferenceEquals(link.Target, Current))
        {
            return;
        }

        _history.Push(Current);
        Current = link.Target;
    }

    /// <summary>Назад — на предыдущую просмотренную главу; если истории нет, работает как «Закрыть».</summary>
    [RelayCommand]
    private void Back()
    {
        if (_history.Count == 0)
        {
            Close();
            return;
        }

        Current = _history.Pop();
    }

    /// <summary>Закрыть помощь — вернуться в окно, откуда её вызвали.</summary>
    [RelayCommand]
    private void Close() => _shell.CloseModal(false);
}
