using AL.Views;

namespace AL.Services;

/// <summary>
/// Диалоги показываются как встроенные карточки в правом окне (единый стиль),
/// через <see cref="IShellHost"/>. Интерфейс остаётся синхронным: вызов ждёт,
/// пока пользователь не нажмёт кнопку.
/// </summary>
public sealed class DialogService : IDialogService
{
    private readonly IShellHost _host;

    public DialogService(IShellHost host)
    {
        _host = host;

        // Придержанное сообщение, на поле которого окно указать не смогло, – показываем обычным путём.
        AL.ViewModels.FieldErrorGate.ShowHeld = m => Show(m, "AL");
    }

    // ВСЁ, ЧТО СКАЗАНО ПОЛЬЗОВАТЕЛЮ, ПОПАДАЕТ В ЖУРНАЛ. В сообщениях и вопросах видны отказы
    // Системы — по ним в разборе сбоя понятно, до чего дело дошло и на чём остановилось.
    // ЖУРНАЛ ВЕДЁТСЯ ПО-РУССКИ ВСЕГДА: он для разбора, а не для чтения пользователем, и
    // сообщение об ошибке, присланное из английского сеанса, должно искаться по коду.
    //
    // ПЕРЕВОД — ЗДЕСЬ, ОДНИМ МЕСТОМ. Сообщений в программе многие сотни, и оборачивать
    // каждое обращение было бы и долго, и ненадёжно: забытое обращение осталось бы русским
    // молча. Переводится и заголовок карточки («Ошибка», «Подтверждение»), и сам текст;
    // не нашлось перевода — показывается русское (см. Lang.T).

    public void ShowMessage(string message, string title = "AL")
    {
        if (Declined(message))
        {
            return;
        }

        // ОШИБКА ПОЛЯ В ОКНЕ ДЕЙСТВИЯ – СНАЧАЛА БЕЗ СООБЩЕНИЯ (решение пользователя, 07.10.2026): первая попытка – поле мигает
        // и получает курсор, сообщение – со второй (см. FieldErrorGate).
        var fieldAttempt = AL.ViewModels.FieldErrorGate.IsArmed;
        if (AL.ViewModels.FieldErrorGate.Hold(message, _host.OverlayContent))
        {
            DebugLog.Write($"сообщение придержано (первая попытка) [{title}]: {message}");
            return;
        }

        Show(message, title);
        if (fieldAttempt) AL.ViewModels.FieldErrorGate.AfterMessage();
    }

    public void ShowDocumentText(string text, string title = "AL")
    {
        DebugLog.Write($"просмотр текста [{title}]: {text}");
        _host.ShowModal(new MessagePanel(_host, MessageKind.Info, Lang.T(title), text, preserveLineBreaks: true));
    }

    /// <summary>
    /// ОТКАЗ В ОКНЕ ЦЕНЫ НОВЫХ ОБЪЕКТОВ – БЕЗ СООБЩЕНИЯ ОКНА ОПЕРАЦИИ (решение пользователя, 09.10.2026): что ввести, пользователю
    /// уже сказано, и он остаётся в заполненном окне операции. Окна операций ловят отказ общим «Не удалось…» – гасим здесь,
    /// одним местом, по тексту отказа.
    /// </summary>
    private static bool Declined(string message)
    {
        if (!AL.Data.MissingPriceException.IsDeclined(message))
        {
            return false;
        }

        DebugLog.Write($"сообщение не показано (отказ в окне цены): {message}");
        return true;
    }

    private void Show(string message, string title)
    {
        DebugLog.Write($"сообщение [{title}]: {message}");
        _host.ShowModal(new MessagePanel(_host, MessageKind.Info, Lang.T(title), Lang.T(message)));
    }

    public void ShowError(string message, string title = "Ошибка")
    {
        if (Declined(message))
        {
            return;
        }

        DebugLog.Write($"ОШИБКА [{title}]: {message}");
        _host.ShowModal(new MessagePanel(_host, MessageKind.Error, Lang.T(title), Lang.T(message)));
        UiFlash.Error();
    }

    public bool Confirm(string message, string title = "Подтверждение")
    {
        DebugLog.Write($"вопрос [{title}]: {message}");
        var answer = _host.ShowModal(
            new MessagePanel(_host, MessageKind.Confirm, Lang.T(title), Lang.T(message))) == true;
        DebugLog.Write($"ответ: {(answer ? "да" : "нет")}");
        return answer;
    }

    public string? Prompt(string message, string title = "AL", string initial = "")
    {
        DebugLog.Write($"ввод [{title}]: {message}");
        var panel = new MessagePanel(_host, MessageKind.Prompt, Lang.T(title), Lang.T(message), initial);
        var answer = _host.ShowModal(panel) == true ? panel.Value : null;

        // Записываем и ОТКАЗ (null), и введённое: по нему в разборе видно, с каким
        // значением Система пошла дальше.
        DebugLog.Write($"введено: {answer ?? "(отказ)"}");
        return answer;
    }

    public int? Choose(string message, System.Collections.Generic.IReadOnlyList<string> choices, string title = "AL")
    {
        DebugLog.Write($"выбор [{title}]: {message}");
        var panel = new MessagePanel(_host, MessageKind.Choose, Lang.T(title), Lang.T(message), string.Empty, choices);
        int? answer = _host.ShowModal(panel) == true && panel.ChosenIndex >= 0 ? panel.ChosenIndex : null;
        DebugLog.Write($"выбрано: {(answer is int i ? choices[i] : "(отказ)")}");
        return answer;
    }
}
