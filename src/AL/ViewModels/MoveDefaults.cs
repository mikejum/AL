using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// УМОЛЧАНИЯ «ПЕРЕМЕСТИТЬ» (ключ 35, 11.10.2026) для перемещения без окна (перетаскивание на ярлык места): комментарий и свойства
/// фаз и операции – так же, как окно действия подставило бы их в поля.
/// </summary>
public static class MoveDefaults
{
    public static (string? Comment, IReadOnlyList<PhaseValueData> Expense, IReadOnlyList<PhaseValueData> Income,
        IReadOnlyList<PhaseValueData> Operation) Values(IReferenceRepository repo)
    {
        const int key = ObjectStorage.DefaultsKey;
        var comment = OperationDefaults.ForComment(key);

        static IReadOnlyList<PhaseValueData> Of(IEnumerable<PhaseFieldInfo> fields)
            => fields.Select(f => new PhaseValueData(f.Id, OperationDefaults.For(key, f.Name)))
                .Where(v => !string.IsNullOrWhiteSpace(v.Value))
                .ToList();

        return (string.IsNullOrWhiteSpace(comment) ? null : comment,
            Of(repo.GetPhaseFields(isExpense: true)),
            Of(repo.GetPhaseFields(isExpense: false)),
            Of(repo.GetOperationFields()));
    }
}
