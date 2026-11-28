using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «Операции → Разделить» (4). ПОКА полностью повторяет родительский «Разрезать» (3):
/// тот же выбор объекта и то же окно операции. Отличия («чем Разделить не Разрезать»)
/// будут заданы позже — тогда здесь появятся переопределения. Сейчас меняется только
/// подпись пункта меню и заголовок экрана.
/// </summary>
public sealed class DivideObjectsViewModel : SplitObjectsViewModel
{
    /// <summary>Абстрактный делится по количеству, как штучный (решение пользователя, 04.10.2026).</summary>
    protected override bool AllowsAbstract => true;

    public DivideObjectsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell)
        : base(repo, appState, dialog, shell)
    {
    }

    public override string Title => "4. Разделить";

    public override string MenuTitle => "3. Разделить по количеству";

    public override string MergeActionText => "Выбрать для разделения";

    public override string MergeActionTooltip => "Разделить выбранный объект на части по количеству";

    /// <summary>«Разделить» берёт объекты в количестве больше одного (делится количество).</summary>
    protected override string? LockedQuantity => ">1";

    protected override bool QuantityAllowed(int quantity) => quantity > 1;

    protected override string QuantityRejectMessage =>
        "«Разделить» делит объект в количестве больше одного (по количеству). " +
        "Для количества 1 используйте «Разрезать».";

    // «Разделить» — деление ПО КОЛИЧЕСТВУ; к деньгам неприменимо. Денежные объекты делит
    // «Разрезать» (там делится номинал). Здесь их запрещаем: нет в списке, перетаскивание
    // блокируется, а при попытке — понятное сообщение.
    protected override bool AllowsMoney => false;

    protected override string MoneyRejectMessage =>
        "денежный объект нельзя разделить по количеству. Используйте «Разрезать» (делится номинал).";

    /// <summary>Окно операции открывается в режиме деления по количеству.</summary>
    protected override bool DivideByCount => true;
}
