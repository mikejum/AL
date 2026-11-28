using System.Data;
using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// ЧИСЛОВЫЕ ПОЛЯ «СВОЙСТВ» (решения пользователя, 05.10.2026; см. <see cref="NumericField"/>):
/// столбец DOUBLE в таблице допсправочника. Признак – сам тип столбца, реестра нет.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>Тип столбца OLE DB «двойная точность» (adDouble).</summary>
    private const int AdDouble = 5;

    /// <inheritdoc />
    public void AddNumericColumn(string table, string column)
    {
        if (!NumericField.CanLiveIn(table))
        {
            throw new InvalidOperationException(
                "Числовое поле заводится только в зависимой ветви (в таблице допсправочника).");
        }

        ExecuteDdl($"ALTER TABLE {Q(table)} ADD COLUMN {Q(column)} {NumericField.DdlType}");
    }

    /// <inheritdoc />
    public IReadOnlySet<string> GetNumericColumnNames(string table)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!NumericField.CanLiveIn(table))
        {
            return set;
        }

        try
        {
            using var conn = OpenConnection();
            var schema = conn.GetOleDbSchemaTable(OleDbSchemaGuid.Columns, new object?[] { null, null, table, null });
            if (schema is null)
            {
                return set;
            }

            foreach (DataRow row in schema.Rows)
            {
                if (row["COLUMN_NAME"]?.ToString() is { Length: > 0 } name
                    && row["DATA_TYPE"] is not (null or DBNull) && Convert.ToInt32(row["DATA_TYPE"]) == AdDouble)
                {
                    set.Add(name);
                }
            }
        }
        catch
        {
            // таблицы нет – числовых полей нет
        }

        return set;
    }

    /// <inheritdoc />
    public IReadOnlyList<CharacteristicKey> GetObjectNumericFields()
    {
        var list = new List<CharacteristicKey>();
        List<ExtraReference> links;
        try
        {
            links = GetExtraReferences().ToList();
        }
        catch
        {
            return list;
        }

        foreach (var link in links)
        {
            // ТОЛЬКО ПОЛЯ ОБЪЕКТОВ (решение пользователя, 05.10.2026): допсправочники, чья цепочка
            // начинается у «Справочника объектов». Числовые поля субъектов, фаз, операций не предлагаются.
            if (PathOf(link, links, 0) is not { } path || !path.StartsWith("Объект: ", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var column in GetNumericColumnNames(link.TableName))
            {
                if (string.Equals(column, "ID", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(column, link.Field, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                list.Add(new CharacteristicKey(path, column));
            }
        }

        return list
            .OrderBy(k => k.Category, StringComparer.CurrentCulture)
            .ThenBy(k => k.Name, StringComparer.CurrentCulture)
            .ToList();
    }

    /// <summary>
    /// Путь допсправочника для отчёта: «Объект: Название», вложенного – «Объект: Сорт: Регион» (как
    /// в настройке отчёта, BalanceReportSetupViewModel.PathOf). null – цепочка зациклена.
    /// </summary>
    private static string? PathOf(ExtraReference link, List<ExtraReference> all, int depth)
    {
        if (depth > 10)
        {
            return null;
        }

        var owner = all.FirstOrDefault(
            r => string.Equals(r.TableName, link.OwnerTable, StringComparison.OrdinalIgnoreCase));
        if (owner is not null)
        {
            return PathOf(owner, all, depth + 1) is { } head ? $"{head}: {link.Field}" : null;
        }

        var root = link.OwnerTable switch
        {
            "Справочник субъектов" => "Субъект",
            "Справочник объектов" => "Объект",
            "Поля фазы" => "Фаза",
            "Поля операции" => "Операция",
            _ => link.OwnerTable
        };

        return $"{root}: {link.Field}";
    }
}
