using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// Отчёт «Будущие объекты»: как «Текущие объекты», но показываются исключительно
/// будущие объекты (Плановый = True). Не зависит от галочки «считать будущие
/// объекты» в параметрах системы.
/// </summary>
public sealed class FutureObjectsViewModel : CurrentObjectsViewModel
{
    public FutureObjectsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost? shell = null)
        : base(repo, appState, dialog, shell)
    {
    }

    public override string Title => "Плановые объекты";

    /// <summary>Это отчёт (не окно выбора), поэтому — своя глава помощи.</summary>
    public override string HelpTopic => "Плановые объекты (отчет)";

    /// <summary>Всегда только плановые объекты — отбор показан и заблокирован на панели.</summary>
    protected override int? LockedPlanned => PlannedAny;

    /// <summary>Плановые объекты Передачи/Обмена — показываем крайний правый столбец «Контрагент».</summary>
    protected override bool ShowCounterparty => true;

    /// <summary>
    /// По умолчанию фильтр не по текущему времени, а на 3000 год — чтобы показать
    /// все будущие объекты (их время операции всегда позже «сейчас»).
    /// </summary>
    protected override System.DateTime DefaultFilterMoment => AL.Services.AppClock.FarFuture;

    // Кнопка «Актуализировать» в отчёте убрана: актуализация выполняется в
    // «Операции → Актуализировать» (IsActualizable наследуется = false).
}
