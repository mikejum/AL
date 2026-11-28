using AL.Data;

namespace AL.Services;

public static class SubjectChoiceRules
{
    public const string SelfOnlyConsumption = "Нельзя получить объект от самого себя.";

    public static bool IsCurrent(int subjectId, IReferenceRepository repo, IAppState state)
    {
        if (subjectId <= 0) return false;
        var current = state.CurrentSubjectId
            ?? (repo.FindId("Справочник субъектов", "Имя", state.CurrentSubjectName) is { } id and not DBNull
                ? Convert.ToInt32(id) : 0);
        return subjectId > 0 && subjectId == current;
    }
}
