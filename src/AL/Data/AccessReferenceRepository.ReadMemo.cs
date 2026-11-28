using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// ОБЛАСТЬ ЧТЕНИЯ (ускорение, 07.10.2026): окно, собирающее показ из многих частей (детализация операции – по стороне на
/// приход и расход, у каждой свои объекты и свойства), спрашивает одни и те же справочные данные по нескольку раз – поля
/// фаз и операции, скрытые поля, денежные названия; каждый вызов – своё соединение. Внутри
/// <c>using (repo.ReadMemo()) { … }</c> такие чтения выполняются раз, дальше – из памяти области.
/// ⚠️ ОБЛАСТЬ – ТОЛЬКО ДЛЯ ЧТЕНИЯ: запись внутри неё не сбрасывает память (поля, изменённые в области, читались бы
/// прежними). Действует только в потоке, открывшем её; вложенные области – одна общая память.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    private Dictionary<string, object>? _readMemo;
    private int _readMemoDepth;
    private int _readMemoThread;

    /// <inheritdoc />
    public IDisposable ReadMemo(ReadMemoStore? store = null)
    {
        if (_readMemoDepth == 0)
        {
            // Память окна (store) переживает область: следующая сборка того же окна берёт уже прочитанное.
            _readMemo = store?.Items ?? new Dictionary<string, object>();
            _readMemoThread = Environment.CurrentManagedThreadId;
            // Строки обходов и свойства названий – в памяти окна, только если окно её так завело (KeepRows: «Трассировка» – итог и «Сеть»
            // одним набором, 21.10.2026); иначе – на одну область, как прежде.
            if (store is { KeepRows: true } kept)
            {
                if (kept.TraitsVersion != ObjectTraits.Version)
                {
                    kept.Traits.Clear();
                    kept.TraitsVersion = ObjectTraits.Version;
                }

                _scopeTraits = kept.Traits;
                _scopeRows = kept.Rows;
            }
            else
            {
                _scopeTraits = new Dictionary<int, ObjectTraitValues>();
                _scopeRows = new Dictionary<string, object?>();
            }

            _scopeTraitsVersion = ObjectTraits.Version;
        }

        _readMemoDepth++;
        return new ReadMemoScope(this);
    }

    private sealed class ReadMemoScope : IDisposable
    {
        private AccessReferenceRepository? _owner;

        public ReadMemoScope(AccessReferenceRepository owner) => _owner = owner;

        public void Dispose()
        {
            if (_owner is not { } owner)
            {
                return;
            }

            _owner = null;
            if (--owner._readMemoDepth == 0)
            {
                owner._readMemo = null;
                _scopeTraits = null;
                _scopeRows = null;
                owner.ReleaseScopeConnection();
            }
        }
    }

    /// <summary>
    /// ОБЩЕЕ СОЕДИНЕНИЕ ОБЛАСТИ (ускорение открытия окон, 10.10.2026; см. ScopedConnection): открывается первым чтением области,
    /// закрывается с её концом. Пул выключен ради схемы (кэш схемы между соединениями), поэтому после изменения схемы внутри
    /// области (<see cref="SchemaChanged"/>) общее соединение больше не одалживается – следующие чтения открывают свои.
    /// </summary>
    private System.Data.OleDb.OleDbConnection? _scopeConnection;

    private bool _scopeConnectionStopped;

    private bool ScopeConnectionAllowed()
        => _readMemoDepth > 0 && !_scopeConnectionStopped && _readMemoThread == Environment.CurrentManagedThreadId;

    /// <summary>Схема изменилась: общее соединение области больше не одалживать.</summary>
    private void StopScopeConnection()
    {
        if (_readMemoDepth > 0)
        {
            _scopeConnectionStopped = true;
        }
    }

    private void ReleaseScopeConnection()
    {
        _scopeConnection?.Dispose();
        _scopeConnection = null;
        _scopeConnectionStopped = false;
    }

    /// <summary>
    /// СВОЙСТВА НАЗВАНИЙ ВНЕ ТРАНЗАКЦИИ – тоже в области чтения (07.10.2026): обходы смотровых окон читали эталон у каждого
    /// узла. Сменилась версия эталона (<see cref="ObjectTraits.Version"/>) – память забывается.
    /// </summary>
    [ThreadStatic] private static Dictionary<int, ObjectTraitValues>? _scopeTraits;
    [ThreadStatic] private static int _scopeTraitsVersion;

    private static bool TryScopeTraits(int objRef, out ObjectTraitValues values)
    {
        values = default;
        if (_scopeTraits is not { } m)
        {
            return false;
        }

        if (_scopeTraitsVersion != ObjectTraits.Version)
        {
            m.Clear();
            _scopeTraitsVersion = ObjectTraits.Version;
            return false;
        }

        return m.TryGetValue(objRef, out values);
    }

    private static void RememberScopeTraits(int objRef, ObjectTraitValues values)
    {
        if (_scopeTraits is { } m && _scopeTraitsVersion == ObjectTraits.Version)
        {
            m[objRef] = values;
        }
    }

    /// <summary>
    /// СТРОКИ ОБЪЕКТОВ В ОБХОДАХ – тоже в области чтения (07.10.2026): обходы смотровых окон читали одну и ту же строку по
    /// нескольку раз («Поставщики» – 57 чтений на 25 узлов). Только чтение вне транзакции; ключ – вид чтения и ID.
    /// </summary>
    [ThreadStatic] private static Dictionary<string, object?>? _scopeRows;

    private static T ScopeRow<T>(string kind, int id, Func<T> read) => ScopeRow(kind, id.ToString(), read);

    /// <summary>
    /// ПОВТОРНЫЕ ЧТЕНИЯ ОБХОДОВ – В ПАМЯТИ ОБЛАСТИ (ускорение «Трассировки», решение пользователя, 19.10.2026): замер на копии рабочей
    /// базы – до 900 запросов на прогон при 142 объектах; объекты фазы операции, Пв/Ов объекта, операция-создатель, «Наследует», связи
    /// узла читались по многу раз. Только вне транзакции – и явной (<paramref name="tx"/>), и окружающей: в записи данные меняются.
    /// </summary>
    private static T ScopeRead<T>(string kind, string key, OleDbTransaction? tx, Func<T> read)
    {
        AL.Services.ReportBuild.Check();
        return tx is null && !AmbientTransaction.IsActive ? ScopeRow(kind, key, read) : read();
    }

    /// <summary>Память области чтения действует (и окружающей транзакции нет) – пачечному чтению есть куда класть.</summary>
    private static bool ScopeReady => _scopeRows is not null && !AmbientTransaction.IsActive;

    /// <summary>Значение уже в памяти области.</summary>
    private static bool ScopeHas(string kind, string key) => _scopeRows is { } m && m.ContainsKey(kind + ":" + key);

    /// <summary>Положить прочитанное пачкой (прочитанное поштучно не перезаписывается).</summary>
    private static void ScopePut(string kind, string key, object? value) => _scopeRows?.TryAdd(kind + ":" + key, value);

    private static T ScopeRow<T>(string kind, string id, Func<T> read)
    {
        if (_scopeRows is not { } m)
        {
            return read();
        }

        var key = kind + ":" + id;
        if (m.TryGetValue(key, out var known))
        {
            return (T)known!;
        }

        var fresh = read();
        m[key] = fresh;
        return fresh;
    }

    /// <summary>Внутри области чтения – из её памяти, иначе прочитать как обычно.</summary>
    private T Memo<T>(string key, Func<T> read) where T : class
    {
        if (_readMemo is not { } memo || _readMemoThread != Environment.CurrentManagedThreadId)
        {
            return read();
        }

        if (memo.TryGetValue(key, out var known) && known is T value)
        {
            return value;
        }

        var fresh = read();
        memo[key] = fresh;
        return fresh;
    }
}

/// <summary>
/// ПАМЯТЬ ОБЛАСТИ ЧТЕНИЯ, КОТОРУЮ ХРАНИТ ОКНО (07.10.2026): окно, собирающее показ много раз подряд (детализация при листании
/// ◄ ►), отдаёт её каждой своей области – справочные данные читаются раз на всё окно. Окно обязано только читать.
/// </summary>
public sealed class ReadMemoStore
{
    internal Dictionary<string, object> Items { get; } = new();

    /// <summary>
    /// ХРАНИТЬ И СТРОКИ ОБХОДОВ (ускорение «Сети» «Трассировки», 21.10.2026): итог и открытая из него «Сеть» обходят те же узлы – второй обход
    /// берёт прочитанное первым. Окно заводит новую память на каждое построение (данные могли измениться).
    /// </summary>
    public ReadMemoStore(bool keepRows = false) => KeepRows = keepRows;

    internal bool KeepRows { get; }

    internal Dictionary<string, object?> Rows { get; } = new();

    internal Dictionary<int, ObjectTraitValues> Traits { get; } = new();

    internal int TraitsVersion { get; set; } = -1;
}
