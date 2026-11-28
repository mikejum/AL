
namespace AL.Data;

/// <summary>
/// ОРУДИЕ И ПРЕДМЕТ ТРУДОВОГО ВОЗДЕЙСТВИЯ В ОТЧЁТЕ (решения пользователя, 14.10.2026; разделы «Орудия (Ов)», «Предметы (Пв)»
/// вкладки «Отношения», категории CharacteristicKey.ToolCategory/TargetCategory): акты операции «Начислить труд» (34; с 15.10.2026,
/// прежде – операции на каждый объект с «Временем рабочим»). Орудие – у объекта выросло Ов, предмет – Пв; начисленное – разница
/// «Стало» и «Было». Отменённое воздействие не читается (объекты сняты «Отменить»), как и в GetLaborPairs.
/// </summary>
public sealed partial class AccessReferenceRepository
{

    /// <inheritdoc />
    public IReadOnlyList<string> GetThingNames()
    {
        var result = new List<string>();
        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"SELECT [Название] FROM [Справочник объектов] WHERE [{ObjectTraits.SubjectLink}] IS NULL", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var name = r[0]?.ToString()?.Trim() ?? string.Empty;
                if (name.Length > 0)
                {
                    result.Add(name);
                }
            }
        }
        catch (Exception ex)
        {
            AL.Services.DebugLog.Write("названия вещей не прочитаны: " + ex.Message);
        }

        return result.Distinct(StringComparer.CurrentCulture).OrderBy(n => n, StringComparer.CurrentCulture).ToList();
    }
}
