namespace AL.Views;

/// <summary>
/// ОКНО ПОКАЗАНО СНОВА (PageCache, 09.10.2026): окно, остающееся на экране спрятанным (NavItemViewModel.StaysAttached), при
/// возврате Loaded не получает – вместо него PageCache зовёт этот метод у элементов окна, которым при появлении есть что
/// сделать (поставить фокус и т. п.).
/// </summary>
public interface IPageShownAgain
{
    void OnShownAgain();
}

/// <summary>
/// ОКНО СПРЯТАНО (PageCache, 09.10.2026): пара к <see cref="IPageShownAgain"/> – у окна, остающегося на экране, при уходе Unloaded
/// не приходит; PageCache зовёт этот метод (отписки, «возврат – как новое окно»).
/// </summary>
public interface IPageHidden
{
    void OnHidden();
}
