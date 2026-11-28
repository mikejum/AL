using System.Data;
using System.Data.OleDb;
using System.Diagnostics;
using Real = System.Data.OleDb.OleDbCommand;

namespace AL.Data;

/// <summary>
/// СЧЁТ ЗАПРОСОВ (решение пользователя, 07.10.2026): команда репозитория – тонкая обёртка над настоящей
/// <see cref="Real"/>. Имя то же нарочно: внутри пространства имён <c>AL.Data</c> оно находится раньше
/// <c>System.Data.OleDb</c>, и сотни мест <c>new OleDbCommand(…)</c> считаются без единой правки. Выполнение
/// (ExecuteNonQuery/Scalar/Reader) учитывает <see cref="DbCounter"/>: число запросов и их время (у чтения – до
/// получения читателя, без перебора строк). Где нужна настоящая команда (адаптер и т. п.) – неявное приведение.
/// </summary>
public sealed class OleDbCommand : IDisposable
{
    private readonly Real _command;

    // Без явной транзакции – окружающая, если она задана для этого соединения (AmbientTransaction, 12.10.2026).
    public OleDbCommand(string sql, OleDbConnection connection)
        => _command = new Real(sql, connection, AmbientTransaction.For(connection));

    // Явный null – тоже «без транзакции»: помощники вида …Tx(conn, null, …) внутри окружающей транзакции идут ею.
    public OleDbCommand(string sql, OleDbConnection connection, OleDbTransaction? transaction)
        => _command = new Real(sql, connection, transaction ?? AmbientTransaction.For(connection));

    public OleDbParameterCollection Parameters => _command.Parameters;

    public string CommandText
    {
        get => _command.CommandText;
        set => _command.CommandText = value;
    }

    public int ExecuteNonQuery()
    {
        DbCounter.Begin(_command.CommandText);   // сторож зависаний видит идущий запрос (09.10.2026)
        var started = Stopwatch.GetTimestamp();
        try
        {
            return _command.ExecuteNonQuery();
        }
        finally
        {
            DbCounter.End();
            DbCounter.CountQuery(_command.CommandText, Stopwatch.GetTimestamp() - started);
        }
    }

    public object? ExecuteScalar()
    {
        DbCounter.Begin(_command.CommandText);   // сторож зависаний видит идущий запрос (09.10.2026)
        var started = Stopwatch.GetTimestamp();
        try
        {
            return _command.ExecuteScalar();
        }
        finally
        {
            DbCounter.End();
            DbCounter.CountQuery(_command.CommandText, Stopwatch.GetTimestamp() - started);
        }
    }

    public OleDbDataReader ExecuteReader() => ExecuteReader(CommandBehavior.Default);

    public OleDbDataReader ExecuteReader(CommandBehavior behavior)
    {
        DbCounter.Begin(_command.CommandText);   // сторож зависаний видит идущий запрос (09.10.2026)
        var started = Stopwatch.GetTimestamp();
        try
        {
            return _command.ExecuteReader(behavior);
        }
        finally
        {
            DbCounter.End();
            DbCounter.CountQuery(_command.CommandText, Stopwatch.GetTimestamp() - started);
        }
    }

    public void Dispose() => _command.Dispose();

    public static implicit operator Real(OleDbCommand command) => command._command;
}
