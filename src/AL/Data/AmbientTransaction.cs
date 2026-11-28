using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// ОКРУЖАЮЩАЯ ТРАНЗАКЦИЯ (12.10.2026): чтения, написанные без транзакции (классификатор связей и его помощники), внутри
/// записи действия выполняются её транзакцией. Access отклоняет команду без транзакции на соединении с открытой
/// транзакцией, а переписывать два десятка чтений под параметр tx – значит дублировать их. Действует ТОЛЬКО в блоке
/// <see cref="Use"/> и только для того же соединения; команда с явной транзакцией её не замечает.
/// </summary>
public static class AmbientTransaction
{
    [ThreadStatic]
    private static OleDbConnection? _connection;

    [ThreadStatic]
    private static OleDbTransaction? _transaction;

    /// <summary>Окружающая транзакция задана (память области чтения в ней не действует – см. ScopeRead).</summary>
    internal static bool IsActive => _transaction is not null;

    /// <summary>Транзакция для команды без явной: окружающая, если соединение то же; иначе null.</summary>
    internal static OleDbTransaction? For(OleDbConnection connection)
        => _transaction is not null && ReferenceEquals(_connection, connection) ? _transaction : null;

    /// <summary>Внутри блока команды без транзакции на <paramref name="connection"/> идут транзакцией <paramref name="transaction"/>.</summary>
    public static IDisposable Use(OleDbConnection connection, OleDbTransaction? transaction)
    {
        var (prevConnection, prevTransaction) = (_connection, _transaction);
        (_connection, _transaction) = (connection, transaction);
        return new Restore(() => (_connection, _transaction) = (prevConnection, prevTransaction));
    }

    private sealed class Restore : IDisposable
    {
        private Action? _undo;

        public Restore(Action undo) => _undo = undo;

        public void Dispose()
        {
            _undo?.Invoke();
            _undo = null;
        }
    }
}
