using AL.Data;
using System.Windows;

namespace AL.Services;

/// <summary>Область построения отчёта: ожидание и запоминаемая отмена по Esc без обработки очереди UI.</summary>
public static class ReportBuild
{
    [ThreadStatic] private static Context? _current;
    public static bool IsActive => _current is not null;

    public static IDisposable Scope(Func<bool>? cancelled = null)
    {
        var previous = _current;
        var busy = Application.Current?.Dispatcher.CheckAccess() == true ? UiBusy.Scope() : null;
        if (_current is null)
        {
            if (cancelled is null) EscapeKey.DiscardPreviousPress();
            _current = new Context(cancelled ?? EscapeKey.WasPressed);
        }
        return new Token(previous, busy);
    }

    public static bool IsCancellationRequested()
        => _current?.Poll() ?? EscapeKey.IsDown();

    public static void Check()
    {
        if (_current?.Poll() == true)
        {
            throw new OperationCanceledException(EscapeCancel.Reason);
        }
    }

    private sealed class Context(Func<bool> cancelled)
    {
        private bool _cancelled;
        private long _nextPoll;

        public bool Poll()
        {
            // Не обращаться к Windows на каждой ячейке большого отчёта.
            var now = Environment.TickCount64;
            if (!_cancelled && now >= _nextPoll)
            {
                _cancelled = cancelled();
                _nextPoll = now + 10;
            }
            return _cancelled;
        }
    }

    private sealed class Token(Context? previous, IDisposable? busy) : IDisposable
    {
        private bool _done;
        public void Dispose()
        {
            if (_done) return;
            _done = true;
            _current = previous;
            busy?.Dispose();
        }
    }
}
