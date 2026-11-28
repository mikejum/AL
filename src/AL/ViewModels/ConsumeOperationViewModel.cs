using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «17. Потребить», ВТОРОЕ ОКНО (решения пользователя, 05.10.2026): окно «Удалить» без будущего момента.
/// «Было» – выбранные фактические объекты, от каждого можно взять часть (то же изъятие, что у «Удалить»); «Станет» –
/// пусто: потреблённое выбывает. Внизу – свойства операции и расходной фазы с умолчаниями «Потребить» (ключ 33).
/// Разметка – общая с «Удалить» (DeleteOperationView), тема Помощи – своя.
/// </summary>
public sealed class ConsumeOperationViewModel : DeleteOperationViewModel
{
    private readonly IReferenceRepository _repo;
    private int _consumerId;
    private string _consumerName;

    public ConsumeOperationViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, IReadOnlyList<int> sourceIds, int consumerId, string consumerName)
        : base(repo, appState, dialog, shell, sourceIds)
    {
        _repo = repo;
        _consumerId = consumerId;
        _consumerName = consumerName ?? string.Empty;
    }

    public override bool Load()
    {
        if (!base.Load()) return false;
        var party = new FieldEntry { Name = "Потребитель", Value = _consumerName,
            IsCounterpartyChoice = true,
            Suggestions = ObjectCounterpartyField.Suggestions(_repo), FieldGroup = "phaseExpense" };
        party.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(FieldEntry.Value)) return;
            _consumerName = ObjectCounterpartyField.ReadName(party.Value);
            OnPropertyChanged(nameof(HeaderText));
        };
        var workIndex = Fields.IndexOf(Labour.Field);
        Fields.Insert(workIndex < 0 ? Fields.Count : workIndex, party);
        return true;
    }

    public override string HelpTopic => "Потребить";

    /// <summary>Название действия; потребитель показан отдельным полем.</summary>
    public override string HeaderText
        => "2. " + Lang.T(BeforeRows.Count == 1 ? "Потребить объект" : "Потребить объекты");

    public override string OkText => "Потребить";

    protected override int DefaultsKey => Consumption.DefaultsKey;

    // ПЛАНОВОЕ ПОТРЕБЛЕНИЕ РАЗРЕШЕНО (решение пользователя, 05.10.2026): будущим моментом – как у «Удалить»,
    // отрицательный плановый объект, потребитель записан в операции.
    protected override bool AllowsPlannedMoment => true;

    protected override string FutureMomentRefusal
        => "Потребить можно только текущим моментом: момент операции не может быть позже момента регистрации.";

    protected override string PartVerb => "потребить";

    protected override string WriteErrorText => "Не удалось потребить объекты.";

    protected override void Write(IReadOnlyList<MergePartInput> parts, DateTime regDate, DateTime opTime, string? comment,
        IReadOnlyList<PhaseValueData> expensePhaseValues, IReadOnlyList<PhaseValueData> operationValues, double addedWork)
    {
        var party = _repo.FindId("Справочник субъектов", "Имя", _consumerName);
        if (party is null or DBNull || _repo.GetSubjectGroup(Convert.ToInt32(party)) == SubjectSide.OtherTab)
            throw new InvalidOperationException(ConsumeObjectsViewModel.OwnOrWorkerOnly);
        _consumerId = Convert.ToInt32(party);
        _repo.ConsumeObjects(_consumerId, parts, regDate, opTime, comment, expensePhaseValues, operationValues, addedWork,
            CorrectionOperationId, CorrectionInitiator);
    }
}
