using System.Data;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// ВЫБОР ОРУДИЯ для поля «Орудие:» «1. Объекты» (задание пользователя, 27.10.2026): стандартное окно выбора одного объекта, отборы
/// навязаны – фактические, без отрицательных, кроме денежных и абстрактных (вещи и люди). «Выбрать» (двойной щелчок, Enter) – объект
/// становится орудием, «Назад» – поле прежнее.
/// </summary>
public sealed class ToolPickViewModel : CurrentObjectsViewModel
{
    private readonly IShellHost _shell;

    public ToolPickViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog, IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
        _shell = shell;
    }

    public override string Title => "Выбрать орудие";

    public override string HeaderText => "Выбрать орудие";

    public override string HelpTopic => "Окно выбора в Действиях";

    protected override bool AllowsMoney => false;

    protected override bool AllowsAbstract => false;

    protected override bool AllowsSubjective => true;

    protected override int? LockedPlanned => PlannedActual;

    protected override string? LockedQuantity => ">=0";

    protected override bool RememberFilter => false;

    protected override bool SkipReserveWarning => true;

    public override bool PickSingle => true;

    public override string MergeActionText => "Выбрать";

    public override string MergeActionTooltip => "Сделать объект орудием";

    public override bool ShowCounterpartyBar => false;

    public override bool ShowEmbeddedHeader => true;

    public override bool ShowBackButton => true;

    public override bool IconsAboveButtons => true;

    internal static bool IsMoney(Amounts amounts)
        => amounts.Sum.GetValueOrDefault() != 0
           && Measures.All.Where(m => !m.IsMoney).All(m => amounts[m].GetValueOrDefault() == 0);

    public override void GoBack() => _shell.CloseModal(false);

    /// <summary>Выбранный объект (после «Выбрать»).</summary>
    public int? ChosenId { get; private set; }

    public string ChosenName { get; private set; } = string.Empty;

    public override bool RunSelectionAction(IReadOnlyList<DataRowView> rows)
    {
        var ids = ExchangeObjectsViewModel.CollectIds(rows);
        if (ids.Count == 0)
        {
            Dialog.ShowMessage("Выберите объект.");
            return false;
        }

        if (ids.Count > 1)
        {
            Dialog.ShowMessage("Выберите один объект.");
            return false;
        }

        ChosenId = ids[0];
        ChosenName = Repo.GetObjectsInfo(ids).FirstOrDefault()?.Name ?? string.Empty;
        _shell.CloseModal(true);
        return true;
    }
}
