using AL.Services;

namespace AL.ViewModels;

/// <summary>Общее ограничение текстового ввода; комментарии хранятся как длинный текст.</summary>
public static class TextLengthRule
{
    public const int Limit = 255;
    public const string Message = "Текст не может превышать 255 символов.";

    public static string? Error(string name, string? value)
        => !string.Equals(name, "Комментарий", StringComparison.OrdinalIgnoreCase)
           && value is { Length: > Limit } ? Message : null;

    public static bool Validate(IDialogService dialog, params IEnumerable<FieldEntry>[] sets)
    {
        var field = sets.SelectMany(fields => fields).FirstOrDefault(field =>
            !field.IsReadOnly && !field.IsNumeric && !field.IsDate && !field.IsUnitNumber
            && !field.HasTimeUnits && Error(field.Name, field.Value) is not null);
        if (field is null) return true;
        field.Invalid = true;
        return FieldFocus.Fail(dialog, Message, field);
    }
}
