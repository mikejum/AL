
namespace AL.Data;

/// <summary>
/// ПАМЯТЬ СХЕМЫ (ускорение, 07.10.2026): состав таблиц и столбцы таблиц читаются из базы раз и помнятся до первого
/// изменения схемы. Прежде каждый вызов GetColumnNames открывал своё соединение и читал схему (≈ 9 мс), а GetTableNames
/// звали на каждое обращение к словарям полей, к субъекту по ключу и т. п.
/// СБРОС – ПРИ ВСЯКОМ DDL: ExecuteDdl (через него идёт почти всё), переименование столбца (ADOX), добавление и
/// удаление столбца справочника, переименование столбца блока при запуске, заведение «Архива цен». Новое место,
/// меняющее схему мимо ExecuteDdl, обязано звать <see cref="SchemaChanged"/>.
/// Память – у экземпляра репозитория (в программе он один): тесты меняют схему своим соединением и берут новый экземпляр.
/// Неудачное чтение (таблицы нет) не запоминается.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    private readonly object SchemaLock = new();
    private readonly Dictionary<string, string[]> ColumnMemory = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string[]> TableMemory = new(StringComparer.OrdinalIgnoreCase);
    private int _schemaVersion;

    /// <summary>Схема базы изменилась – забыть запомненные таблицы и столбцы.</summary>
    private void SchemaChanged()
    {
        lock (SchemaLock)
        {
            _schemaVersion++;
            ColumnMemory.Clear();
            TableMemory.Clear();
        }

        StopScopeConnection();
    }

    private string SchemaKey(string table) => ResolvedDbPath + "|" + table;

    /// <summary>Взять из памяти либо прочитать и запомнить (если схема за время чтения не менялась).</summary>
    private string[] Remembered(Dictionary<string, string[]> memory, string key, Func<string[]> read)
    {
        int version;
        lock (SchemaLock)
        {
            if (memory.TryGetValue(key, out var known))
            {
                return known;
            }

            version = _schemaVersion;
        }

        var fresh = read();
        lock (SchemaLock)
        {
            if (version == _schemaVersion)
            {
                memory[key] = fresh;
            }
        }

        return fresh;
    }
}
