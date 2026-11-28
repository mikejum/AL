using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace AL.ViewModels;

/// <summary>Общее отображение соотношения дат в таблицах свойств операций.</summary>
internal static class OperationMomentHighlight
{
    private static readonly ConditionalWeakTable<FieldEntry, Pair> Pairs = new();

    public static void Attach(IEnumerable<FieldEntry> fields)
    {
        var dates = fields.Where(f => f.SourceFieldId is null).ToList();
        var registration = dates.FirstOrDefault(f => f.Name == "Момент регистрации");
        var operation = dates.FirstOrDefault(f => f.Name == "Момент операции" && f.IsDate);
        if (registration is null || operation is null) return;
        if (!Pairs.TryGetValue(operation, out var pair))
        {
            pair = new Pair(registration, operation);
            Pairs.Add(operation, pair);
        }
        pair.Update();
    }

    private sealed class Pair
    {
        private readonly FieldEntry _registration;
        private readonly FieldEntry _operation;

        public Pair(FieldEntry registration, FieldEntry operation)
        {
            _registration = registration;
            _operation = operation;
            registration.PropertyChanged += Changed;
            operation.PropertyChanged += Changed;
        }

        private void Changed(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(FieldEntry.Value) or nameof(FieldEntry.IsReadOnly)) Update();
        }

        public void Update()
            => _operation.IsFutureMoment = !_operation.IsReadOnly
                && (_operation.AllowsFutureMoment?.Invoke() ?? true)
                && DateTime.TryParseExact(_registration.Value.Trim(), "dd-MM-yyyy HH:mm",
                    CultureInfo.CurrentCulture, DateTimeStyles.None, out var registration)
                && DateTime.TryParseExact(_operation.Value.Trim(), "dd-MM-yyyy HH:mm",
                    CultureInfo.CurrentCulture, DateTimeStyles.None, out var operation)
                && operation > registration;
    }
}
