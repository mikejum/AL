using System.Globalization;
using AL.Data;
using AL.Services;
using AL.Views;

namespace AL.ViewModels;

/// <summary>Название исходного без измерителя итога и без коэффициента: сколько его взято (в собственном измерителе).</summary>
public sealed record SourceAmountItem(string Name, Measure Own, double Taken);

/// <summary>
/// ВОПРОС МАССЫ ИСХОДНЫХ ПРИ ОПЕРАЦИИ (решения пользователя, 12.10.2026; тест 246). «Собрать»/«Сплавить» с итогом в сохраняющем
/// измерителе X: среди исходных без X несколько названий без коэффициента в X – по одному итогу их не разделить. Окно
/// спрашивает величину X взятого у каждого такого названия (основная единица); сумма обязана равняться «итог − сумма
/// исходных с X − сумма по известным коэффициентам». Из ответа – коэффициенты названий (величина ÷ взятое). «Назад» – null.
/// </summary>
public static class SourceAmountRequest
{
    public const string NameField = "Название";
    public const string TakenField = "Взято";

    /// <summary>Окно вопроса; null – «Назад».</summary>
    public static IReadOnlyList<double>? Ask(IShellHost shell, IDialogService dialog, IReadOnlyList<SourceAmountItem> items,
        Measure measure, double required)
    {
        var fields = items.Select(it => Fields(it, measure)).ToList();
        Link(fields.Select(f => f.First(x => x.Name == measure.Field)).ToList(), required);
        var records = fields
            .Select((f, i) => new ObjectTab(f, null, Lang.F("Запись № {0}", i + 1)))
            .ToList();
        IReadOnlyList<double>? answers = null;
        var panel = new TabbedAddPanel(shell, dialog, Header(measure, required), records,
            () => Fields(items[0], measure), NameField, operationFields: null,
            commit: (data, _) =>
            {
                answers = Read(dialog, data.Select(d => d.Fields).ToList(), measure, required);
                return answers is not null;
            },
            okText: "Сохранить", hideTabs: true, allowRecordAddRemove: false, helpTopic: "Собрать в целое",
            tableView: records.Count > 1);
        return shell.ShowModal(panel) == true ? answers : null;
    }

    /// <summary>Заголовок окна: что и сколько всего.</summary>
    public static string Header(Measure measure, double required)
        => $"Укажите величину «{measure.Field}» взятого у объектов без коэффициента перевода (всего – "
           + required.ToString("0.####", CultureInfo.CurrentCulture) + "; последнее значение подставится само)";

    /// <summary>
    /// ПОСЛЕДНЕЕ НЕ ВПИСАННОЕ ЗНАЧЕНИЕ – САМО (решение пользователя, 12.10.2026): поле, которое пользователь не правил, и оно
    /// одно такое, получает остаток – required минус вписанное в прочие; правка прочих пересчитывает его. Не правленых больше
    /// одного – подставленное снимается. Остаток не больше нуля – поле пустое (запись сообщит).
    /// </summary>
    public static void Link(IReadOnlyList<FieldEntry> fields, double required)
    {
        var edited = new HashSet<FieldEntry>();
        var updating = false;

        void Recalc()
        {
            var free = fields.Where(f => !edited.Contains(f)).ToList();
            updating = true;
            try
            {
                if (free.Count == 1)
                {
                    var rest = required - fields.Where(edited.Contains).Sum(f => Parse(f.Value) ?? 0d);
                    free[0].Value = rest > 1e-9 ? Math.Round(rest, 4, MidpointRounding.AwayFromZero).ToString("0.####", CultureInfo.CurrentCulture) : string.Empty;
                }
                else
                {
                    foreach (var f in free)
                    {
                        f.Value = string.Empty;
                    }
                }
            }
            finally
            {
                updating = false;
            }
        }

        foreach (var field in fields)
        {
            var f = field;
            f.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(FieldEntry.Value) || updating)
                {
                    return;
                }

                // Стёртое пользователем – снова свободно.
                if (string.IsNullOrWhiteSpace(f.Value))
                {
                    edited.Remove(f);
                }
                else
                {
                    edited.Add(f);
                }

                Recalc();
            };
        }
    }

    private static double? Parse(string? text)
        => double.TryParse((text ?? string.Empty).Replace(" ", string.Empty).Replace(" ", string.Empty).Replace('.', ','),
            NumberStyles.Number, CultureInfo.GetCultureInfo("ru-RU"), out var v) ? v : null;

    /// <summary>Поля записи: название и взятое (заперты), величина в измерителе итога.</summary>
    public static List<FieldEntry> Fields(SourceAmountItem item, Measure measure) => new()
    {
        new FieldEntry { Name = NameField, Value = item.Name, IsReadOnly = true },
        new FieldEntry
        {
            Name = TakenField, IsReadOnly = true,
            Value = item.Taken.ToString("0.####", CultureInfo.CurrentCulture) + " " + Short(item.Own)
        },
        new FieldEntry { Name = measure.Field, Value = string.Empty, IsNumeric = true }
    };

    private static string Short(Measure m) => m.IsPiece ? "шт." : m.Short;

    /// <summary>
    /// Разобрать ответы: каждое – положительное число, сумма – required (с точностью измерителя). Ошибка – сообщение, поле
    /// помечено, null (окно остаётся открытым).
    /// </summary>
    public static IReadOnlyList<double>? Read(IDialogService dialog, IReadOnlyList<IReadOnlyList<FieldEntry>> records,
        Measure measure, double required)
    {
        var values = new List<double>();
        foreach (var fields in records)
        {
            var field = fields.First(f => f.Name == measure.Field);
            var text = (field.Value ?? string.Empty).Replace(" ", string.Empty).Replace(" ", string.Empty).Replace('.', ',');
            var parsed = double.TryParse(text, NumberStyles.Number, CultureInfo.GetCultureInfo("ru-RU"), out var v);
            if (!parsed || v <= 0d)
            {
                field.Invalid = true;
                OperationInputFeedback.Fail(dialog, parsed ? NumericField.PositiveMessage : NumericField.InvalidFormatMessage, field);
                return null;
            }

            values.Add(v);
        }

        var sum = values.Sum();
        if (measure.Units((decimal)Math.Round(sum, 4, MidpointRounding.AwayFromZero))
            != measure.Units((decimal)Math.Round(required, 4, MidpointRounding.AwayFromZero)))
        {
            records[^1].First(f => f.Name == measure.Field).Invalid = true;
            OperationInputFeedback.Fail(dialog, NumericField.InsufficientResultMessage,
                records[^1].First(f => f.Name == measure.Field));
            return null;
        }

        foreach (var fields in records)
        {
            var field = fields.First(f => f.Name == measure.Field);
            field.Invalid = false;
            OperationInputFeedback.ClearWarning(field);
        }
        return values;
    }
}
