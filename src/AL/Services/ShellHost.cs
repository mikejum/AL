using System;
using System.Windows.Threading;
using AL.Views;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.Services;

/// <summary>
/// Реализация <see cref="IShellHost"/>. Показ встроенного окна выполняется
/// на UI-потоке; блокировка вызывающего кода — через вложенный
/// <see cref="DispatcherFrame"/> (тот же приём, что использует ShowDialog),
/// поэтому интерфейс остаётся синхронным, а окно при этом отзывчиво.
/// Поддерживается вложенность (например, сообщение поверх формы добавления):
/// предыдущее содержимое сохраняется и восстанавливается при закрытии верхнего.
/// </summary>
public sealed partial class ShellHost : ObservableObject, IShellHost
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsModalActive))]
    private object? _overlayContent;

    public bool IsModalActive => OverlayContent is not null;

    /// <summary>Блокировать ли меню (см. <see cref="IShellHost.IsMenuBlocked"/>).</summary>
    [ObservableProperty]
    private bool _isMenuBlocked;

    private DispatcherFrame? _frame;
    private bool? _result;

    /// <summary>Идёт закрытие всей стопки окон: каждый уровень, развернувшись, закрывает следующий.</summary>
    private bool _closingAll;

    /// <summary>Счётчик показов окон (см. IShellHost.ModalGeneration).</summary>
    public int ModalGeneration { get; private set; }

    /// <summary>
    /// Показано встроенное окно либо сообщение (<see cref="MessagePanel"/>). Слушает первое окно
    /// операции: отказ по составу выбора приходит сообщением ДО второго окна, и тогда окно
    /// мигает нижней таблицей выбора (см. CurrentObjectsView.RunWatched).
    /// </summary>
    public static event Action<object?>? Shown;

    public bool? ShowModal(object content, bool blocksMenu = true)
    {
        // ПРОГРАММА ЗАКРЫВАЕТСЯ — ОКОН БОЛЬШЕ НЕ ОТКРЫВАЕМ. Случай не надуманный: после
        // необработанного сбоя App закрывается сам (см. App.OnCrash), а прерванный код в
        // это время разворачивается через вложенные циклы и по дороге может попросить ещё
        // одно окно. Открыть его уже негде: PushFrame на закрывающемся диспетчере бросает
        // исключение — и вместо настоящей причины сбоя в журнал легла бы вот эта, вторая.
        // Отвечаем «отменено»: для вызывающего это то же, что отказ пользователя.
        if (System.Windows.Application.Current?.Dispatcher is { } d
            && (d.HasShutdownStarted || d.HasShutdownFinished))
        {
            return null;
        }

        var prevContent = OverlayContent;
        var prevFrame = _frame;
        var prevBlocked = IsMenuBlocked;

        // ОТВЕТ ОКНА ТОЖЕ ПРИНАДЛЕЖИТ СВОЕМУ УРОВНЮ. Поле одно на всю стопку, а CloseModal
        // только просит цикл завершиться: код успевает открыть поверх ещё одно окно (уход по
        // меню закрывает окно и тут же спрашивает «Сохранить дерево?»), и ответ на ВЕРХНЕЕ
        // окно доставался нижнему. «Нет» превращалось в «Да», и отменённая форма считалась
        // подтверждённой.
        var prevResult = _result;
        _result = null;

        ModalGeneration++;

        // «Закрыть всё» на время этого окна СНИМАЕМ, а по его закрытии возвращаем. Признак
        // относится к тому каскаду, что шёл до нас: пока показывается новое окно, закрывать
        // по цепочке нечего — иначе первый же диалог внутри него, закрывшись, утащил бы за
        // собой и его самого. Но и терять признак нельзя: каскад может быть не завершён
        // (переход по меню сначала просит «закрыть всё», а потом ещё спрашивает «Сохранить?»),
        // и после ответа закрытие обязано продолжиться.
        var prevClosingAll = _closingAll;
        _closingAll = false;

        OverlayContent = content;
        Shown?.Invoke(content);
        DebugLog.Write($"окно ОТКРЫТО: {content?.GetType().Name} (меню {(blocksMenu ? "блокировано" : "свободно")})");

        // Курсор занятости на время ПОЯВЛЕНИЯ окна (переход к следующему окну операции и т. п.):
        // ставим сейчас, снимаем, как только окно отрисовано. Диалоги-сообщения (MessagePanel)
        // исключаем — под часами задавать вопрос неуместно.
        if (content is not MessagePanel)
        {
            UiBusy.UntilRendered();
        }

        // ПЕСОЧНЫЕ ЧАСЫ НАД СООБЩЕНИЕМ СНИМАЕМ НА ВСЁ ВРЕМЯ ЕГО ПОКАЗА. Проверка выше только
        // не СТАВИТ часы под сообщение, но не снимает уже стоящие: запись операции идёт внутри
        // busy-области (см. UiBusy.Scope в окнах операций), а сообщение о непройденной проверке
        // всплывает изнутри неё же. Без этого пользователь читал бы вопрос под часами, а
        // «система думает» означало бы «система ждёт вашего ответа» — прямая ложь.
        // Область гасит курсор и возвращает его при выходе, если внешняя busy-область ещё жива.
        using IDisposable? busyPause = content is MessagePanel ? UiBusy.Suspend() : null;

        // Сообщение поверх неблокирующего экрана всё равно блокирует меню.
        IsMenuBlocked = blocksMenu || prevBlocked;

        var frame = new DispatcherFrame();
        _frame = frame;

        // Вложенный цикл сообщений: код ждёт закрытия окна, интерфейс отзывчив.
        Dispatcher.PushFrame(frame);

        var result = _result;
        _result = prevResult;
        DebugLog.Write($"окно ЗАКРЫТО: {content?.GetType().Name}, ответ {result?.ToString() ?? "–"}");

        // Восстанавливаем то, что было под текущим окном (в т.ч. при вложенности).
        _frame = prevFrame;
        OverlayContent = prevContent;
        IsMenuBlocked = prevBlocked;

        // Каскад, шедший до нас, продолжается: наше окно закрылось, признак возвращаем.
        _closingAll |= prevClosingAll;

        // «Закрыть всё»: развернувшись, немедленно закрываем и окно уровнем ниже. Когда
        // окон под нами больше нет — снимаем признак.
        if (_closingAll)
        {
            if (prevFrame is not null)
            {
                prevFrame.Continue = false;
            }
            else
            {
                _closingAll = false;
            }
        }

        return result;
    }

    public void CloseModal(bool? result)
    {
        _result = result;
        if (_frame is not null)
        {
            _frame.Continue = false;
        }
    }

    public void CloseAllModals()
    {
        _closingAll = true;
        CloseModal(false);
    }
}
