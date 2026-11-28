using System.Data;
using System.Data.OleDb;
using Real = System.Data.OleDb.OleDbConnection;

namespace AL.Data;

/// <summary>
/// СОЕДИНЕНИЕ РЕПОЗИТОРИЯ (ускорение, 10.10.2026) – тонкая обёртка над настоящим <see cref="Real"/>. Имя то же нарочно, как у
/// <see cref="OleDbCommand"/>: внутри пространства имён <c>AL.Data</c> оно находится раньше <c>System.Data.OleDb</c>, и 215 мест
/// <c>using var conn = OpenConnection()</c> работают без правки. Пул выключен (см. ConnectionString), и каждое открытие – файл
/// заново, 4–7 мс; окно действия при открытии делало их 13–38. ВНУТРИ ОБЛАСТИ ЧТЕНИЯ (ReadMemo) OpenConnection отдаёт одно
/// общее соединение области – «одолженное»: его Close/Dispose ничего не закрывают, закрывает область.
/// Транзакция на общем соединении не начинается: одолженная обёртка перед BeginTransaction пересаживается на своё, свежее
/// соединение (запись внутри области запрещена правилом, но страховка не помешает), – чтения прочих в той же области не
/// оказываются внутри чужой транзакции. Где нужно настоящее соединение (адаптер и т. п.) – неявное приведение.
/// </summary>
public sealed class OleDbConnection : IDisposable
{
    private Real _real;
    private TransactionInsertCommands? _insertCommands;

    internal OleDbCommand GetInsertCommand(OleDbTransaction transaction, string table,
        (string col, OleDbType type, object? val)[] fields)
    {
        if (_insertCommands is null || !ReferenceEquals(_insertCommands.Transaction, transaction))
        {
            ClearInsertCommands();
            _insertCommands = new TransactionInsertCommands(transaction);
        }

        return _insertCommands.Get(this, table, fields);
    }

    internal void ClearInsertCommands()
    {
        var commands = _insertCommands;
        _insertCommands = null;
        commands?.Dispose();
    }

    /// <summary>Открыть своё соединение взамен одолженного (null – соединение своё).</summary>
    private Func<Real>? _ownOnTransaction;

    public OleDbConnection(string connectionString) => _real = new Real(connectionString);

    /// <summary>Своё, уже открытое соединение.</summary>
    internal OleDbConnection(Real opened) => _real = opened;

    /// <summary>Одолженное общее соединение области чтения.</summary>
    internal OleDbConnection(Real shared, Func<Real> openOwn)
    {
        _real = shared;
        _ownOnTransaction = openOwn;
    }

    /// <summary>Одолжено ли соединение у области чтения.</summary>
    internal bool IsBorrowed => _ownOnTransaction is not null;

    public ConnectionState State => _real.State;

    public string ConnectionString => _real.ConnectionString;

    public void Open()
    {
        if (!IsBorrowed || _real.State != ConnectionState.Open)
        {
            _real.Open();
        }
    }

    public void Close()
    {
        ClearInsertCommands();
        if (!IsBorrowed)
        {
            _real.Close();
        }
    }

    public void Dispose()
    {
        ClearInsertCommands();
        if (!IsBorrowed)
        {
            _real.Dispose();
        }
    }

    public OleDbTransaction BeginTransaction()
    {
        LeaveShared();
        ClearInsertCommands();
        return _real.BeginTransaction();
    }

    public OleDbTransaction BeginTransaction(IsolationLevel isolationLevel)
    {
        LeaveShared();
        ClearInsertCommands();
        return _real.BeginTransaction(isolationLevel);
    }

    private void LeaveShared()
    {
        if (_ownOnTransaction is { } open)
        {
            _real = open();
            _ownOnTransaction = null;
        }
    }

    public DataTable? GetOleDbSchemaTable(Guid schema, object?[]? restrictions) => _real.GetOleDbSchemaTable(schema, restrictions);

    public DataTable GetSchema(string collectionName) => _real.GetSchema(collectionName);

    public DataTable GetSchema(string collectionName, string?[] restrictionValues) => _real.GetSchema(collectionName, restrictionValues);

    public event StateChangeEventHandler? StateChange
    {
        add => _real.StateChange += value;
        remove => _real.StateChange -= value;
    }

    public static void ReleaseObjectPool() => Real.ReleaseObjectPool();

    public static implicit operator Real(OleDbConnection connection) => connection._real;
}
