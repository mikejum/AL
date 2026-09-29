using System.Collections.Generic;
using System.Collections.ObjectModel;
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
public sealed class HelpLanding
{
    public HelpLanding(string? topic)
    {
        var article = HelpCatalog.Find(topic);
        Body = article?.Body ?? System.Array.Empty<string>();
        var links = new List<HelpLink>();
        if (article is not null)
        {
            foreach (var sa in article.SeeAlso)
            {
                links.Add(new HelpLink(sa.TrimEnd('.', ' ').Trim(), HelpCatalog.Find(sa)));
            }
        }

        Links = links;
    }

    public IReadOnlyList<string> Body { get; }

    public IReadOnlyList<HelpLink> Links { get; }

    public bool HasLinks => Links.Count > 0;
}

/// <summary>
/// Окно помощи нашего дизайна: заголовок главы, её текст и ссылки «См. также». Открывается
/// поверх окна, из которого вызвана; «Закрыть» возвращает туда, «Назад» — на предыдущую
/// просмотренную главу (история переходов по ссылкам).
/// </summary>
public sealed partial class HelpViewModel : ObservableObject
{
    private readonly IShellHost _shell;
    private readonly Stack<HelpArticle> _history = new();

    public HelpViewModel(IShellHost shell, HelpArticle article)
    {
        _shell = shell;
        _current = article;
        RebuildLinks();
    }

    [ObservableProperty]
    private HelpArticle _current;

    public string Title => Current.Title;

    public IReadOnlyList<string> Body => Current.Body;

    /// <summary>Ссылки «См. также» текущей главы (несуществующие цели — как обычный текст).</summary>
    public ObservableCollection<HelpLink> Links { get; } = new();

    public bool HasLinks => Links.Count > 0;

    public bool CanGoBack => _history.Count > 0;

    partial void OnCurrentChanged(HelpArticle value)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Body));
        RebuildLinks();
        OnPropertyChanged(nameof(HasLinks));
        OnPropertyChanged(nameof(CanGoBack));
    }

    private void RebuildLinks()
    {
        Links.Clear();
        foreach (var sa in Current.SeeAlso)
        {
            var text = sa.TrimEnd('.', ' ').Trim();
            Links.Add(new HelpLink(text, HelpCatalog.Find(sa)));
        }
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
        if (link?.Target is null)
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
