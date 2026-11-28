using System.Data;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace AL.Data;

/// <summary>
/// СЧЁТЧИК ОБРАЩЕНИЙ К БАЗЕ (решение пользователя, 07.10.2026): сколько соединений открыто и сколько времени они
/// заняли – для замера, какие окна и действия обращаются к базе чаще нужного. Пул выключен, и каждое соединение –
/// настоящее открытие файла (≈ 6–8 мс сверх запроса), так что число соединений и есть главная мера.
/// Отчёт пишется в журнал (AL.log) по отметкам – переход по меню, появление и закрытие встроенного окна: строка
/// «БД» сообщает, сколько набежало С ПРОШЛОЙ СТРОКИ «БД» до того, как интерфейс успокоился (ApplicationIdle). Так в
/// цифру отметки «окно ОТКРЫТО» попадает и чтение данных конструктором окна, а в «окно ЗАКРЫТО» – запись действия и
/// перечитывание списков. Без приложения (тесты) отчёта нет, только счёт.
/// «В базе» – сумма времени жизни соединений (вложенные соединения считаются оба).
/// </summary>
public static class DbCounter
{
    private static long _opened;
    private static long _openTicks;
    private static long _liveTicks;

    private static long _reportedOpened;
    private static long _reportedOpenTicks;
    private static long _reportedLiveTicks;
    private static string? _pending;

    /// <summary>Соединений за сеанс.</summary>
    public static long Opened => Interlocked.Read(ref _opened);

    [ThreadStatic] private static long _openedOnThread;

    /// <summary>Соединений, открытых этим потоком (для проверок: тесты идут параллельно).</summary>
    public static long OpenedOnThisThread => _openedOnThread;

    // ==================== Что идёт в базе сейчас (для сторожа зависаний, 09.10.2026) ====================

    private static volatile string? _busySql;
    private static long _busySince;
    private static int _busyThread;

    /// <summary>Начало обращения к базе (запрос или открытие соединения): что и с какого мгновения, каким потоком.</summary>
    internal static void Begin(string what)
    {
        Interlocked.Exchange(ref _busySince, Stopwatch.GetTimestamp());
        _busyThread = Environment.CurrentManagedThreadId;
        _busySql = what;
    }

    /// <summary>Обращение закончилось.</summary>
    internal static void End() => _busySql = null;

    /// <summary>Идущее сейчас обращение к базе (null – ничего): текст, сколько длится (мс), поток.</summary>
    public static (string What, double Ms, int Thread)? Busy()
        => _busySql is { } sql ? (sql, Ms(Stopwatch.GetTimestamp() - Interlocked.Read(ref _busySince)), _busyThread) : null;

    /// <summary>Учесть открытое соединение: время открытия и (по закрытию) время его жизни.</summary>
    internal static void Count(System.Data.OleDb.OleDbConnection conn, long openTicks)
    {
        Interlocked.Increment(ref _opened);
        _openedOnThread++;
        Interlocked.Add(ref _openTicks, openTicks);

        var since = Stopwatch.GetTimestamp();
        conn.StateChange += (_, e) =>
        {
            if (e.CurrentState == ConnectionState.Closed && e.OriginalState != ConnectionState.Closed)
            {
                Interlocked.Add(ref _liveTicks, Stopwatch.GetTimestamp() - since);
            }
        };
    }

    private static long _queries;
    private static long _queryTicks;
    private static long _reportedQueries;
    private static long _reportedQueryTicks;

    [ThreadStatic] private static long _queriesOnThread;

    /// <summary>Запросов за сеанс.</summary>
    public static long Queries => Interlocked.Read(ref _queries);

    /// <summary>Запросов, выполненных этим потоком (для проверок и замеров).</summary>
    public static long QueriesOnThisThread => _queriesOnThread;

    /// <summary>
    /// Наблюдатель запросов (замеры в тестах): текст запроса и его время в мс. В программе не задан.
    /// </summary>
    public static Action<string, double>? QueryObserver { get; set; }

    /// <summary>Учесть выполненный запрос (см. CountedCommand).</summary>
    internal static void CountQuery(string sql, long ticks)
    {
        Interlocked.Increment(ref _queries);
        _queriesOnThread++;
        Interlocked.Add(ref _queryTicks, ticks);
        QueryObserver?.Invoke(sql, Ms(ticks));
    }

    /// <summary>
    /// Отметка: когда интерфейс успокоится, записать в журнал набежавшее с прошлого отчёта под этой подписью. Новая
    /// отметка до того – прежняя пишется сразу, с тем, что успело набежать.
    /// </summary>
    public static void ReportWhenIdle(string label)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            return;
        }

        if (_pending is not null)
        {
            Flush();
        }

        _pending = label;
        dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            if (ReferenceEquals(_pending, label))
            {
                Flush();
            }
        }));
    }

    /// <summary>
    /// Начало записи действия (07.10.2026): набежавшее за ввод в окне – строкой «ввод», дальше считается «запись» (до
    /// простоя либо до следующей отметки – закрытия окна; его строка – закрытие и перечитывание списков).
    /// </summary>
    public static void WriteStarts(string window)
    {
        if (Application.Current?.Dispatcher is null)
        {
            return;
        }

        if (_pending is not null)
        {
            Flush();
        }

        _pending = "ввод: " + window;
        Flush();
        ReportWhenIdle("запись: " + window);
    }

    private static void Flush()
    {
        var label = _pending;
        _pending = null;

        var opened = Opened;
        var openTicks = Interlocked.Read(ref _openTicks);
        var liveTicks = Interlocked.Read(ref _liveTicks);
        var queries = Queries;
        var queryTicks = Interlocked.Read(ref _queryTicks);
        var q = queries - _reportedQueries;
        var queryMs = Ms(queryTicks - _reportedQueryTicks);
        _reportedQueries = queries;
        _reportedQueryTicks = queryTicks;
        var n = opened - _reportedOpened;
        var openMs = Ms(openTicks - _reportedOpenTicks);
        var liveMs = Ms(liveTicks - _reportedLiveTicks);
        _reportedOpened = opened;
        _reportedOpenTicks = openTicks;
        _reportedLiveTicks = liveTicks;

        if ((n == 0 && q == 0) || label is null)
        {
            return;
        }

        AL.Services.DebugLog.Write(
            $"БД [{label}]: соединений {n}, открытие {openMs:0} мс, запросов {q} ({queryMs:0} мс), в базе {liveMs:0} мс "
            + $"(за сеанс: соединений {opened}, запросов {queries})");
    }

    /// <summary>Время жизни соединений за сеанс, мс (замер переходов – NavTiming).</summary>
    public static double LiveMs => Ms(Interlocked.Read(ref _liveTicks));

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
}
