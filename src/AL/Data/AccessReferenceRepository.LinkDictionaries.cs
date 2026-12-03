using System.Data;

namespace AL.Data;

public sealed partial class AccessReferenceRepository
{
    public IReadOnlyList<string> GetLinkSubjectNames(string table, string field, bool? phaseSide = null)
    {
        if (!GetLinkColumnNames(table).Contains(field)) return Array.Empty<string>();
        IEnumerable<string> names;
        if (table is "Поля операции" or "Поля фазы")
        {
            var values = table == "Поля операции" ? "Значения операции" : "Значения фазы";
            var side = table == "Поля фазы" && phaseSide is bool expense ? $" AND [Расходы] = {(expense ? "True" : "False")}" : "";
            var rows = Query($"SELECT [Значение] FROM {Q(values)} WHERE [Поле] IN (SELECT [ID] FROM {Q(table)} WHERE [Название поля] = ?{side})", new object[] { field });
            names = rows.Rows.Cast<DataRow>().Select(r => r[0]?.ToString() ?? "");
        }
        else
        {
            var rows = table == SubjectLink.ObjectsTable
                ? Query($"SELECT {Q(SubjectLink.Subject)} FROM {Q(SubjectLink.Table)} WHERE {Q(SubjectLink.Property)} = ?", new object[] { SubjectLink.RootKey(field) })
                : Query($"SELECT {Q(field)} FROM {Q(table)}", Array.Empty<object>());
            var subjects = GetSubjectNameMap();
            names = rows.Rows.Cast<DataRow>().Select(r => r[0] is DBNull ? "" : subjects.GetValueOrDefault(Convert.ToInt32(r[0]), ""));
        }
        return names.Where(n => n.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
