using System.Data;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

public sealed record FormPickObject(int Id, string Name);

/// <summary>Стандартный выбор объекта для отчёта в форме с обязательным отбором «Пл = Положительный».</summary>
public sealed class FormObjectPickViewModel : CurrentObjectsViewModel
{
    private readonly IShellHost _shell;
    private readonly string _reportName;

    public FormObjectPickViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog, IShellHost shell, string reportName)
        : base(repo, appState, dialog, shell)
    {
        _shell = shell;
        _reportName = reportName;
    }

    public override string Title => "Формы";

    public override string HeaderText => "3. " + Lang.T("Объекты для отчёта") + " (" + _reportName + ")";

    public override string HelpTopic => "Формы";

    protected override int? LockedPlanned => PlannedPositive;

    protected override bool AllowsAbstract => true;

    protected override bool AllowsSubjective => true;

    protected override int? LockedObjectType => null;

    protected override bool RememberFilter => false;

    protected override bool SkipReserveWarning => true;

    public override bool PickSingle => true;

    public override string MergeActionText => "Выбрать";

    public override string MergeActionTooltip => "Выбрать объект";

    public override bool ShowCounterpartyBar => false;

    public override bool ShowEmbeddedHeader => true;

    public override bool ShowBackButton => true;

    public override bool IconsAboveButtons => true;

    public override void GoBack() => _shell.CloseModal(false);

    /// <summary>Выбранный объект (после «Выбрать»).</summary>
    public IReadOnlyList<FormPickObject> Chosen { get; private set; } = Array.Empty<FormPickObject>();

    public override bool RunSelectionAction(IReadOnlyList<DataRowView> rows)
    {
        var ids = ExchangeObjectsViewModel.CollectIds(rows);
        if (ids.Count == 0)
        {
            Dialog.ShowMessage(Lang.T("Выберите объект."));
            return false;
        }

        if (ids.Count > 1)
        {
            Dialog.ShowMessage(Lang.T(SingleObjectMessage));
            return false;
        }

        var name = Repo.GetObjectsInfo(ids).FirstOrDefault()?.Name ?? string.Empty;
        Chosen = new[] { new FormPickObject(ids[0], name) };
        _shell.CloseModal(true);
        return true;
    }
    /// <summary>Подпись выбранных: «Стол» либо «Стол и ещё 2» (как у кнопки «Трассировки»).</summary>
    public static string NamesOf(IReadOnlyList<FormPickObject> chosen)
        => chosen.Count switch
        {
            0 => string.Empty,
            1 => chosen[0].Name,
            _ => chosen[0].Name + " " + Lang.F("и ещё {0}", chosen.Count - 1)
        };
}
