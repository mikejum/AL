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
    [NotifyPropertyChangedFor(nameof(DisplayedOverlayContent))]
    [NotifyPropertyChangedFor(nameof(IsModalPresentationReady))]
    private object? _overlayContent;

    public bool IsModalActive => DisplayedOverlayContent is not null;

    private readonly System.Collections.Generic.List<PresentationScope> _presentations = new();
    private PresentationScope? HeldPresentation => _presentations.LastOrDefault(p => p.Held is not null && ReferenceEquals(p.Parent, _frame));
    public object? DisplayedOverlayContent => HeldPresentation?.Held ?? OverlayContent;
    public bool IsModalPresentationReady => HeldPresentation is null;

    internal bool RetainsPresentation(object content) => _presentations.Any(p => p.Contents.Contains(content));

    public IDisposable RetainModalPresentation()
    {
        var scope = new PresentationScope(this, _frame);
        _presentations.Add(scope);
        return scope;
    }

    private sealed class PresentationScope(ShellHost owner, DispatcherFrame? parent) : IDisposable
    {
        public DispatcherFrame? Parent { get; } = parent;
        public object? Held { get; set; }
        public HashSet<object> Contents { get; } = new(ReferenceEqualityComparer.Instance);

        public void Dispose()
        {
            if (!owner._presentations.Remove(this)) return;
            owner.NotifyPresentation();
        }
    }

    private void NotifyPresentation()
    {
        OnPropertyChanged(nameof(DisplayedOverlayContent));
        OnPropertyChanged(nameof(IsModalActive));
        OnPropertyChanged(nameof(IsModalPresentationReady));
    }

    /// <summary>Блокировать ли меню (см. <see cref="IShellHost.IsMenuBlocked"/>).</summary>
    [ObservableProperty]
    private bool _isMenuBlocked;

    private DispatcherFrame? _frame;
    private bool? _result;

    /// <summary>Идёт закрытие всей стопки окон: каждый уровень, развернувшись, закрывает следующий.</summary>
    private bool _closingAll;

    /// <summary>Счётчик показов окон (см. IShellHost.ModalGeneration).</summary>
    public int ModalGeneration { get; private set; }

    /// <summary>Открытые встроенные окна снизу вверх (см. IShellHost.Overlays).</summary>
    private readonly System.Collections.Generic.List<object> _overlays = new();

    public System.Collections.Generic.IReadOnlyList<object> Overlays => _overlays.ToArray();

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

        // Отложенный вопрос действия (резерв) – перед первым окном операции, то есть после всех проверок (20.10.2026).
        if (!OperationGate.PassBefore(content))
        {
            return false;
        }

        // Повтор шаблона (22.10.2026): окно выполнения заполняется образцом перед показом.
        AL.ViewModels.TemplateReplay.PassBefore(content);

        var prevContent = OverlayContent;
        var prevFrame = _frame;
        var prevBlocked = IsMenuBlocked;

        foreach (var scope in _presentations.Where(p => ReferenceEquals(p.Parent, prevFrame)))
        {
            scope.Held = null;
            scope.Contents.Add(content);
        }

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

        // Быстрый повторный щелчок не должен пройти в кнопку появившегося окна (например,
        // в «ОК» сообщения после выполнения операции). События мыши маршрутизируются через
        // главное окно, где UiBusy отсечёт щелчок по времени его фактического ввода.
        UiBusy.ArmRecentClickGuard();

        _overlays.Add(content);
        OverlayContent = content;
        NotifyPresentation();
        Shown?.Invoke(content);
        DebugLog.Write($"окно ОТКРЫТО: {content?.GetType().Name} (меню {(blocksMenu ? "блокировано" : "свободно")})");
        if (content is not MessagePanel)
        {
            AL.Data.DbCounter.ReportWhenIdle($"окно ОТКРЫТО: {content?.GetType().Name}");
        }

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
        // И НАД ЛЮБЫМ ОКНОМ, ОТКРЫТЫМ ИЗНУТРИ BUSY-ОБЛАСТИ (ошибка пользователя, 06.10.2026): «???» в «Добавить»
        // открывает окно единиц изнутри записи, и всё время выбора валюты мышь крутила кружок ожидания. Окно, как и
        // сообщение, ждёт пользователя.
        using IDisposable? busyPause = content is MessagePanel || UiBusy.IsBusy ? UiBusy.Suspend() : null;

        // Сообщение поверх неблокирующего экрана всё равно блокирует меню.
        IsMenuBlocked = blocksMenu || prevBlocked;

        var frame = new DispatcherFrame();
        _frame = frame;

        // Вложенный цикл сообщений: код ждёт закрытия окна, интерфейс отзывчив.
        Dispatcher.PushFrame(frame);

        var result = _result;
        _result = prevResult;
        DebugLog.Write($"окно ЗАКРЫТО: {content?.GetType().Name}, ответ {result?.ToString() ?? "–"}");
        if (content is not MessagePanel)
        {
            AL.Data.DbCounter.ReportWhenIdle($"окно ЗАКРЫТО: {content?.GetType().Name}");
        }

        // Восстанавливаем то, что было под текущим окном (в т.ч. при вложенности).
        _frame = prevFrame;
        _overlays.Remove(content!);
        if (!_closingAll && content is not MessagePanel
            && _presentations.LastOrDefault(p => ReferenceEquals(p.Parent, prevFrame)) is { } presentation)
        {
            presentation.Held = content;
        }
        OverlayContent = prevContent;
        NotifyPresentation();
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
