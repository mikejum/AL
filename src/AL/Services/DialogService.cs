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

    public DialogService(IShellHost host) => _host = host;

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
        DebugLog.Write($"сообщение [{title}]: {message}");
        _host.ShowModal(new MessagePanel(_host, MessageKind.Info, Lang.T(title), Lang.T(message)));
    }

    public void ShowError(string message, string title = "Ошибка")
    {
        DebugLog.Write($"ОШИБКА [{title}]: {message}");
        _host.ShowModal(new MessagePanel(_host, MessageKind.Error, Lang.T(title), Lang.T(message)));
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
}
