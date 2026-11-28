using System.Diagnostics;
using System.Reflection;
using System.Windows.Threading;

namespace AL.Services;

/// <summary>
/// СТОРОЖ ЗАВИСАНИЙ ОКНА (просьба пользователя, 09.10.2026: «иногда замирает примерно на минуту, словно заблокировано»).
/// Фоновый поток каждые полсекунды «стучится» в поток окна (операция диспетчера приоритета Input). Не ответил дольше
/// <see cref="Threshold"/> – в AL.log строка «ЗАВИСАНИЕ», дальше каждые <see cref="Repeat"/> – «всё ещё», ожил – «ОЖИЛО через …».
/// В каждой строке – что выполняет поток окна (операция диспетчера и с какого мгновения), что идёт в базе (запрос или
/// открытие соединения, сколько длится, каким потоком – <see cref="AL.Data.DbCounter.Busy"/>), память и сборки мусора.
/// Что было до зависания, видно по предыдущим строкам журнала (переходы, «БД …», «время …»).
/// </summary>
public static class UiFreezeWatch
{
    /// <summary>Сколько окно может молчать, прежде чем это зависание.</summary>
    public static readonly TimeSpan Threshold = TimeSpan.FromSeconds(2);

    /// <summary>Как часто повторять запись, пока окно стоит.</summary>
    public static readonly TimeSpan Repeat = TimeSpan.FromSeconds(10);

    private static Dispatcher? _dispatcher;
    private static Thread? _thread;

    // Текущая операция диспетчера – ставит поток окна (крючки диспетчера), читает сторож.
    private static volatile DispatcherOperation? _current;
    private static long _currentSince;

    private static long _lastPong;
    private static int _pingPending;

    private static readonly FieldInfo? MethodField =
        typeof(DispatcherOperation).GetField("_method", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>Запустить (раз за сеанс, из потока окна).</summary>
    public static void Start(Dispatcher dispatcher)
    {
        if (_thread is not null)
        {
            return;
        }

        _dispatcher = dispatcher;
        Interlocked.Exchange(ref _lastPong, Stopwatch.GetTimestamp());
        dispatcher.Hooks.OperationStarted += (_, e) =>
        {
            Interlocked.Exchange(ref _currentSince, Stopwatch.GetTimestamp());
            _current = e.Operation;
        };
        dispatcher.Hooks.OperationCompleted += (_, e) =>
        {
            if (ReferenceEquals(_current, e.Operation))
            {
                _current = null;
            }
        };
        dispatcher.Hooks.OperationAborted += (_, e) =>
        {
            if (ReferenceEquals(_current, e.Operation))
            {
                _current = null;
            }
        };

        _thread = new Thread(Loop) { IsBackground = true, Name = "AL: сторож зависаний", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    private static void Loop()
    {
        var reported = false;
        var lastReport = 0L;
        while (_dispatcher is { HasShutdownStarted: false } dispatcher)
        {
            Thread.Sleep(500);
            try
            {
                if (Interlocked.CompareExchange(ref _pingPending, 1, 0) == 0)
                {
                    dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(Pong));
                }

                var now = Stopwatch.GetTimestamp();
                var silent = Seconds(now - Interlocked.Read(ref _lastPong));
                if (silent >= Threshold.TotalSeconds)
                {
                    if (!reported)
                    {
                        reported = true;
                        lastReport = now;
                        DebugLog.Write($"!!! ЗАВИСАНИЕ: окно не отвечает {silent:0.0} с. {State()}");
                    }
                    else if (Seconds(now - lastReport) >= Repeat.TotalSeconds)
                    {
                        lastReport = now;
                        DebugLog.Write($"!!! ЗАВИСАНИЕ: всё ещё, {silent:0} с. {State()}");
                    }
                }
                else if (reported)
                {
                    reported = false;   // «ОЖИЛО …» с длительностью пишет сам ответ окна (Pong)
                }
            }
            catch
            {
                // Сторож не должен мешать работе.
            }
        }
    }

    private static void Pong()
    {
        var now = Stopwatch.GetTimestamp();
        var silent = Seconds(now - Interlocked.Read(ref _lastPong));
        Interlocked.Exchange(ref _lastPong, now);
        Interlocked.Exchange(ref _pingPending, 0);

        // Ожило после зависания – общая длительность (сторож пишет «кончилось» тактом позже, здесь – точное время).
        if (silent >= Threshold.TotalSeconds + 0.5)
        {
            DebugLog.Write($"!!! ОЖИЛО: окно молчало {silent:0.0} с.");
        }
    }

    /// <summary>Что делается сейчас: поток окна, база, память.</summary>
    private static string State()
    {
        var parts = new System.Collections.Generic.List<string>();
        if (_current is { } op)
        {
            var since = Seconds(Stopwatch.GetTimestamp() - Interlocked.Read(ref _currentSince));
            parts.Add($"поток окна: {Describe(op)} ({op.Priority}), {since:0.0} с");
        }
        else
        {
            parts.Add("поток окна: вне операции диспетчера (системное окно, вложенный цикл или вызов ОС)");
        }

        parts.Add(AL.Data.DbCounter.Busy() is { } db
            ? $"база: {Short(db.What)} – {db.Ms / 1000:0.0} с, поток {db.Thread}{(db.Thread == ThreadOf(_dispatcher) ? " (окна)" : string.Empty)}"
            : "база: обращений нет");

        var proc = Process.GetCurrentProcess();
        parts.Add($"память {GC.GetTotalMemory(false) / 1048576} МБ (процесс {proc.WorkingSet64 / 1048576} МБ), "
                  + $"сборки 0/1/2: {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}, потоков {proc.Threads.Count}");
        return string.Join("; ", parts);
    }

    private static int ThreadOf(Dispatcher? d) => d?.Thread.ManagedThreadId ?? -1;

    private static string Describe(DispatcherOperation op)
    {
        try
        {
            if (MethodField?.GetValue(op) is Delegate m)
            {
                var target = m.Target?.GetType().FullName ?? m.Method.DeclaringType?.FullName ?? "?";
                return $"{target}.{m.Method.Name}";
            }
        }
        catch
        {
            // поле не прочиталось – хватит и типа
        }

        return op.GetType().Name;
    }

    private static string Short(string text)
    {
        var s = text.Replace("\r", " ").Replace("\n", " ").Trim();
        return s.Length > 300 ? s[..300] + "…" : s;
    }

    private static double Seconds(long ticks) => ticks / (double)Stopwatch.Frequency;
}
