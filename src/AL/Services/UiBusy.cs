using System;
using System.Windows.Input;

namespace AL.Services;

/// <summary>
/// Стандартный «курсор задумчивости» (песочные часы) на время длительной операции: пока идёт
/// работа, пользователю видно, что система думает, а не зависла. Использование:
/// <c>using (UiBusy.Scope()) { …долгая операция… }</c>.
///
/// Курсор ставится ГЛОБАЛЬНО (<see cref="Mouse.OverrideCursor"/>) и снимается при выходе из
/// using. Вложенные области поддержаны: курсор снимется только при выходе из самой внешней.
/// </summary>
public static class UiBusy
{
    private static int _depth;

    public static IDisposable Scope()
    {
        if (_depth++ == 0)
        {
            SetWait();
        }

        return new Token();
    }

    /// <summary>
    /// Поставить песочные часы НЕМЕДЛЕННО. Одной установки <see cref="Mouse.OverrideCursor"/>
    /// мало: Windows меняет вид курсора по событию мыши, и если указатель стоит на месте (а
    /// поток занят длинной работой), часы появились бы только после первого движения — то
    /// есть уже под конец работы. <see cref="Mouse.UpdateCursor"/> применяет курсор сразу.
    /// </summary>
    private static void SetWait()
    {
        Mouse.OverrideCursor = Cursors.Wait;
        Mouse.UpdateCursor();
    }

    /// <summary>
    /// Курсор занятости на ВРЕМЯ ПОЯВЛЕНИЯ окна: поставить сейчас и снять, как только интерфейс
    /// отрисовал новое окно и очередь диспетчера опустела (в т. ч. внутри вложенного цикла показа
    /// окна). В отличие от <see cref="Scope"/>, часы держатся только на «перескок» к новому окну,
    /// а не всё время его показа. Если уже активна busy-область (Scope) — ничего не делаем:
    /// курсором распоряжается она.
    /// </summary>
    public static void UntilRendered()
    {
        if (_depth > 0)
        {
            return;
        }

        SetWait();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
            new Action(() =>
            {
                if (_depth <= 0)
                {
                    Mouse.OverrideCursor = null;
                }
            }),
            System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private static void Release()
    {
        if (--_depth <= 0)
        {
            _depth = 0;
            Mouse.OverrideCursor = null;
        }
    }

    /// <summary>
    /// Временно СНЯТЬ курсор ожидания на время пользовательского диалога (вопрос «Сохранить
    /// дерево?» и т. п.). Под песочными часами задавать вопрос нельзя — это выглядит так, будто
    /// система занята и не ждёт ответа. По выходу из <c>using</c> курсор ожидания
    /// восстанавливается, если busy-область ещё активна:
    /// <c>using (UiBusy.Suspend()) { …показать диалог… }</c>.
    /// </summary>
    public static IDisposable Suspend()
    {
        var wasBusy = _depth > 0;

        // СНЯТИЯ ТОЖЕ ВКЛАДЫВАЮТСЯ. Диалог может открыться поверх диалога (вопрос изнутри
        // сообщения — обычное дело: правка ячейки, отложенная до закрытия сообщения, сама
        // спрашивает). Считая только внешнее снятие, мы вернули бы часы по закрытии
        // ВНУТРЕННЕГО окна — и оставшийся на экране вопрос читался бы под песочными часами,
        // то есть ровно в том виде, ради ухода от которого всё это и заведено.
        if (_suspend++ == 0 && wasBusy)
        {
            Mouse.OverrideCursor = null;
        }

        return new SuspendToken(wasBusy);
    }

    /// <summary>Глубина вложенности снятий (см. <see cref="Suspend"/>).</summary>
    private static int _suspend;

    private sealed class Token : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            if (!_done)
            {
                _done = true;
                Release();
            }
        }
    }

    private sealed class SuspendToken : IDisposable
    {
        private readonly bool _restore;
        private bool _done;

        public SuspendToken(bool restore) => _restore = restore;

        public void Dispose()
        {
            if (_done)
            {
                return;
            }

            _done = true;

            // Возврат — только с САМОГО ВНЕШНЕГО снятия и только если busy-область ещё жива.
            if (--_suspend > 0)
            {
                return;
            }

            _suspend = 0;
            if (_restore && _depth > 0)
            {
                SetWait();
            }
        }
    }
}
