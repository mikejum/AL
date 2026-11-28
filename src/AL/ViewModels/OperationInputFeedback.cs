using AL.Services;
using System.Runtime.CompilerServices;

namespace AL.ViewModels;

/// <summary>Единая проверка ввода: один раз мигнуть, затем сообщение и одно мигание. Без отката.</summary>
internal sealed class OperationInputFeedback
{
    public const string Negative = "Число должно быть отрицательным.";
    public const string Positive = AL.Data.NumericField.PositiveMessage;
    public const string ExceedsOriginal = AL.Data.NumericField.ExceedsOriginalMessage;
    private static readonly string[] PlainMessages =
    {
        Negative, Positive, ExceedsOriginal,
        AL.Data.NumericField.InvalidFormatMessage, AL.Data.NumericField.GreaterThanZeroMessage,
        AL.Data.NumericField.NotZeroMessage, AL.Data.NumericField.IntegerMessage,
        AL.Data.NumericField.PositiveIntegerMessage, AL.Data.NumericField.AvailableIntegerMessage,
        AL.Data.NumericField.MinimumQuantityMessage, AL.Data.NumericField.EqualOriginalMessage,
        AL.Data.NumericField.NonNegativeMessage, AL.Data.NumericField.EmptyMessage,
        AL.Data.NumericField.TwoDecimalsMessage, AL.Data.NumericField.FourDecimalsMessage,
        AL.Data.NumericField.RoundingMessage, AL.Data.NumericField.InsufficientResultMessage,
        "Цена не может быть отрицательной."
    };
    private sealed class Warning { public bool Shown; public bool Reporting; }
    private static readonly ConditionalWeakTable<FieldEntry, Warning> Warnings = new();
    private readonly HashSet<FieldEntry> _pending = new();
    private readonly Dictionary<FieldEntry, (string Value, string Message)> _invalid = new();
    public bool Pending => _pending.Count > 0;
    public bool IsInvalid(FieldEntry field)
        => _invalid.TryGetValue(field, out var error) && error.Value == field.Value;
    public void Begin(FieldEntry field, string message)
    {
        _pending.Add(field);
        _invalid[field] = (field.Value, message);
        field.Invalid = true;
    }

    public void RejectLater(IDialogService dialog, FieldEntry field, string message)
    {
        Begin(field, message);
        void Report()
        {
            if (!_pending.Remove(field) || !IsInvalid(field)) return;
            Fail(dialog, _invalid[field].Message, field);
        }
        if (System.Windows.Application.Current is { } app)
            app.Dispatcher.BeginInvoke(new Action(Report), System.Windows.Threading.DispatcherPriority.Background);
        else Report();
    }

    public void Reset(FieldEntry field)
    {
        ClearWarning(field);
        _pending.Remove(field);
        _invalid.Remove(field);
        field.Invalid = false;
    }
    public static void ClearWarning(FieldEntry field) => Warnings.Remove(FieldFocus.VisibleField(field));
    // Фиксация нескольких ячеек закончена; дальнейшие попытки проверяют сохранённые ошибки.
    public void CompletePending() => _pending.Clear();

    // Ошибочное число остаётся в поле, поэтому и повторное выполнение обязано его отклонить.
    public bool CanCommit(IDialogService dialog)
    {
        if (Pending) return false;
        foreach (var pair in _invalid.ToArray())
            if (pair.Key.Value != pair.Value.Value) _invalid.Remove(pair.Key);
        if (_invalid.Count == 0) return true;
        var first = _invalid.First();
        Show(dialog, first.Key, first.Value.Message);
        return false;
    }

    public void Show(IDialogService dialog, FieldEntry field, string message)
    {
        _pending.Remove(field);
        Fail(dialog, message, field);
    }

    public static bool Fail(IDialogService dialog, string message, FieldEntry? field)
    {
        // Порядок уже выбран здесь: старый фильтр DialogService не должен гасить вторую попытку ещё раз.
        FieldErrorGate.Disarm();
        message = message.Replace(" Значение возвращено к прежнему.", "");
        message = PlainMessages.FirstOrDefault(m => message.EndsWith(m, StringComparison.Ordinal)) ?? message;
        if (field is null) { dialog.ShowMessage(message); return false; }
        field.Invalid = true;
        field = FieldFocus.VisibleField(field);
        var warning = Warnings.GetValue(field, _ => new Warning());
        if (warning.Reporting) return false;
        warning.Reporting = true;
        try
        {
            if (warning.Shown) dialog.ShowMessage(message);
            warning.Shown = true;
            FieldFocus.RequestWithFlash(field, error: true);
        }
        finally { warning.Reporting = false; }
        return false;
    }
}
