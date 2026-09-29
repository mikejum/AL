namespace AL.ViewModels;

/// <summary>Подпункт раздела «Операции» (лист дерева меню).</summary>
public sealed class OperationItemViewModel : NavItemViewModel
{
    private readonly string _title;

    public OperationItemViewModel(string title) => _title = title;

    public override string Title => _title;
}
