using System;
using System.Collections.Generic;

namespace AL.Services;

/// <summary>
/// СОБИРАТЕЛЬ СООБЩЕНИЙ НА ВРЕМЯ ПАЧКИ — чтобы одинаковое не показывалось много раз подряд.
///
/// Зачем: принимая несколько документов разом, Система на каждый отвечает своим окном. Когда
/// ответ у всех один и тот же («объект не найден»), человек жмёт «Понятно» столько раз, сколько
/// было файлов, и это сбивает с толку: кажется, будто ошибки разные (замечено пользователем).
///
/// Как устроено: на время пачки окна операций получают ЭТОТ разговорник вместо настоящего. Он
/// ничего не показывает, а копит; одинаковые тексты складываются в один со счётчиком. По
/// окончании пачки <see cref="Flush"/> показывает накопленное — по одному окну на РАЗНЫЙ текст.
///
/// ВОПРОСЫ НЕ КОПЯТСЯ: на них человек отвечает, и отложить ответ нельзя — они идут напрямую.
/// </summary>
public sealed class BatchDialog : IDialogService
{
    private readonly IDialogService _inner;

    /// <summary>Накопленное: текст → сколько раз он встретился. Порядок — как случилось.</summary>
    private readonly List<(string Text, string Title, bool IsError)> _order = new();
    private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);

    public BatchDialog(IDialogService inner) => _inner = inner;

    /// <summary>Было ли хоть одно сообщение (по нему судят, показывать ли итог).</summary>
    public bool HasMessages => _order.Count > 0;

    public void ShowMessage(string message, string title = "AL") => Add(message, title, isError: false);

    public void ShowError(string message, string title = "Ошибка") => Add(message, title, isError: true);

    /// <summary>Вопрос задаётся сразу: ответ нужен здесь и сейчас.</summary>
    public bool Confirm(string message, string title = "Подтверждение") => _inner.Confirm(message, title);

    /// <summary>Ввод строки — тоже напрямую.</summary>
    public string? Prompt(string message, string title = "AL", string initial = "")
        => _inner.Prompt(message, title, initial);

    private void Add(string message, string title, bool isError)
    {
        var key = (isError ? "!" : "?") + title + "" + message;
        if (_counts.TryGetValue(key, out var n))
        {
            _counts[key] = n + 1;
            return;
        }

        _counts[key] = 1;
        _order.Add((message, title, isError));
    }

    /// <summary>
    /// Показать накопленное и очиститься. Повторившийся текст показывается ОДИН раз, а сколько
    /// документов ответили так же — приписывается снизу.
    /// </summary>
    public void Flush()
    {
        var items = new List<(string Text, string Title, bool IsError)>(_order);
        var counts = new Dictionary<string, int>(_counts, StringComparer.Ordinal);
        _order.Clear();
        _counts.Clear();

        foreach (var (text, title, isError) in items)
        {
            var key = (isError ? "!" : "?") + title + "" + text;
            var n = counts.TryGetValue(key, out var c) ? c : 1;
            var shown = n > 1
                ? text + Environment.NewLine + Environment.NewLine
                       + Lang.F("Так ответили {0} документов.", n)
                : text;

            if (isError)
            {
                _inner.ShowError(shown, title);
            }
            else
            {
                _inner.ShowMessage(shown, title);
            }
        }
    }
}
