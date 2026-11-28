namespace AL.Services;

/// <summary>Системное сообщение — один абзац, включая пояснения и текст вложенных ошибок.</summary>
public static class SystemMessageText
{
    private static readonly char[] ParagraphBreaks = { '\r', '\n', '\u0085', '\u2028', '\u2029' };

    public static string SingleParagraph(string text)
        => string.Join(" ", text.Split(ParagraphBreaks, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}
