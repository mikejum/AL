using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>Поле контрагента в окнах выполнения.</summary>
internal static class ObjectCounterpartyField
{
    public static IReadOnlyList<string> Suggestions(IReferenceRepository repo)
        => repo.GetDistinctColumnValues("Справочник субъектов", "Имя")
            .Prepend(CharacteristicKey.EmptyToken).ToList();

    public static string ReadName(string value)
    {
        var name = value?.Trim() ?? string.Empty;
        return name == CharacteristicKey.EmptyToken ? string.Empty : name;
    }

    public static void UpdateReceiptDefaults(IEnumerable<FieldEntry> fields, bool receiving)
    {
        var receiveAction = OperationVerbs.Mirror(OperationVerbs.Transfer);
        foreach (var field in fields)
        {
            var comment = field.Name == AddOperationViewModel.OpComment;
            if (!comment && field.SourceFieldId is null)
                continue;

            var name = field.FieldGroup == "phaseIncome" && field.Name.EndsWith(PhaseFieldRule.IncomeSuffix, StringComparison.Ordinal)
                ? field.Name[..^PhaseFieldRule.IncomeSuffix.Length] : field.Name;
            if (field.Value == OperationDefaults.For(receiving ? 1 : receiveAction, name))
                field.Value = OperationDefaults.For(receiving ? receiveAction : 1, name);
        }
    }

    public static FieldEntry Read(IReferenceRepository repo, int objectId)
    {
        var id = repo.GetObjectsInfo(new[] { objectId }).FirstOrDefault()?.CounterpartyId ?? 0;
        return new FieldEntry
        {
            Name = "Контрагент", IsReadOnly = true, IsObjectLevel = true,
            Value = id == 0 ? string.Empty : repo.GetSubjectById(id)?.Name ?? string.Empty
        };
    }
}
