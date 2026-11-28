using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// ОБОЛОЧКА ОКНА, ВСТРОЕННОГО В ПОЛОВИНУ ДРУГОГО (форма – отчёт «Остатков и оборотов», 14.10.2026): окна, которые оно открывает само
/// («Детализация» и прочие), показываются обычной оболочкой; его же «Назад» (закрытие без открытых им окон) лишь убирает половину –
/// <see cref="Closed"/>, – а не окно формы под ним.
/// </summary>
public sealed class PaneShell : IShellHost
{
    private readonly IShellHost _shell;
    private int _depth;

    public PaneShell(IShellHost shell) => _shell = shell;

    /// <summary>Встроенное окно закрыто своим «Назад».</summary>
    public event Action? Closed;

    public object? OverlayContent => _shell.OverlayContent;

    public bool IsModalActive => _shell.IsModalActive;

    public int ModalGeneration => _shell.ModalGeneration;

    public bool IsMenuBlocked => _shell.IsMenuBlocked;

    public bool? ShowModal(object content, bool blocksMenu = true)
    {
        _depth++;
        try
        {
            return _shell.ShowModal(content, blocksMenu);
        }
        finally
        {
            _depth--;
        }
    }

    public void CloseModal(bool? result)
    {
        if (_depth > 0)
        {
            _shell.CloseModal(result);
            return;
        }

        Closed?.Invoke();
    }

    public void CloseAllModals() => _shell.CloseAllModals();

    public IDisposable? RetainModalPresentation() => _shell.RetainModalPresentation();
}
