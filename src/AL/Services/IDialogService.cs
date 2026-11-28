namespace AL.Services;

/// <summary>
/// Показ сообщений и подтверждений. Ввод значений здесь не запрашивается:
/// любое редактирование (записи, поля) выполняется во встроенных панелях
/// по образцу «Добавить поле операции», а не отдельным сообщением-вопросом.
/// Все системные сообщения и вопросы пишутся одним абзацем, без явных переводов строки.
/// </summary>
public interface IDialogService
{
    /// <summary>Показать информационное сообщение.</summary>
    void ShowMessage(string message, string title = "AL");

    /// <summary>Показать текст документа с сохранением переводов строк.</summary>
    void ShowDocumentText(string text, string title = "AL") => ShowMessage(text, title);

    /// <summary>Показать сообщение об ошибке.</summary>
    void ShowError(string message, string title = "Ошибка");

    /// <summary>Запрос подтверждения (Да/Нет). Возвращает true при «Да».</summary>
    bool Confirm(string message, string title = "Подтверждение");

    /// <summary>Запросить у пользователя строку текста. Возвращает введённое значение
    /// или null, если отменено.</summary>
    string? Prompt(string message, string title = "AL", string initial = "");

    /// <summary>
    /// Выбрать одно значение из списка (10.10.2026). Возвращает номер выбранного либо null («Назад» или ничего не выбрано). По
    /// умолчанию (заглушки) – null.
    /// </summary>
    int? Choose(string message, System.Collections.Generic.IReadOnlyList<string> choices, string title = "AL") => null;
}
