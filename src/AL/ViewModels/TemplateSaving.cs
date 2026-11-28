using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// «СОХРАНИТЬ КАК ШАБЛОН» (решения пользователя, 22.10.2026): название, вписанное в окне выполнения операции, после УСПЕШНОЙ записи
/// уходит в таблицу «Шаблоны» со ссылкой на основную операцию записанного блока (первую пользовательскую). Название занято –
/// предупреждение и вопрос о перезаписи ДО записи операции: «Нет» – операция записывается без сохранения шаблона.
/// Поле – <see cref="AL.Views.TemplateSaveBox"/>; окна зовут <see cref="Begin"/> перед записью и <see cref="Pending.Complete"/> после неё.
/// </summary>
public static class TemplateSaving
{
    private static IReferenceRepository? _repo;
    private static IDialogService? _dialog;

    [ThreadStatic] private static Draft? _draft;

    /// <summary>Имя сохраняется между окнами одного действия, но не переходит в следующее действие.</summary>
    public static IDisposable RetainDraft() => new DraftScope();

    internal static string? DraftName
    {
        get => _draft?.Name;
        set { if (_draft is { } draft) draft.Name = value ?? string.Empty; }
    }

    private sealed class Draft
    {
        public string Name { get; set; } = string.Empty;
    }

    private sealed class DraftScope : IDisposable
    {
        private readonly Draft? _previous = _draft;
        public DraftScope() => _draft ??= new Draft();
        public void Dispose() => _draft = _previous;
    }

    public static void Init(IReferenceRepository repo, IDialogService dialog)
    {
        _repo = repo;
        _dialog = dialog;
    }

    /// <summary>Вопрос, если название шаблона занято.</summary>
    public const string ExistsQuestion = "Перезаписать шаблон?";

    internal static IReadOnlyList<string> Names()
    {
        try
        {
            return _repo?.GetTemplates().Where(template => !template.Composite).Select(template => template.Name).ToList() ?? new List<string>();
        }
        catch (Exception ex)
        {
            DebugLog.Write($"шаблон: список названий не прочитан – {ex.Message}");
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// Подготовить сохранение шаблона. При пустом названии или отказе от перезаписи вернуть <see cref="Pending.None"/>.
    /// </summary>
    public static Pending Begin(string? name)
    {
        if (TextLengthRule.Error("Название шаблона", name) is { } error)
        {
            _dialog?.ShowMessage(error);
            return Pending.Invalid;
        }
        var clean = TextNorm.Normalize(name ?? string.Empty);
        if (clean.Length == 0 || _repo is not { } repo)
        {
            return Pending.None;
        }

        try
        {
            var existing = repo.FindTemplate(clean);
            if (existing?.Composite == true)
            {
                _dialog?.ShowMessage(Lang.F("Шаблон «{0}» уже существует. Выберите другое название.", clean));
                return Pending.Invalid;
            }

            if (existing is not null
                && _dialog is { } dialog && !dialog.Confirm(Lang.T(ExistsQuestion)))
            {
                return Pending.None;
            }

            return new Pending(clean, repo.LastBlockId());
        }
        catch (Exception ex)
        {
            DebugLog.Write($"шаблон: не прочитаны шаблоны – {ex.Message}");
            _dialog?.ShowMessage(Lang.F("Шаблон «{0}» не будет сохранён: {1}", clean, ex.Message));
        }

        return Pending.None;
    }

    /// <summary>Отложенная запись шаблона: после успешной записи операции.</summary>
    public sealed class Pending
    {
        public static readonly Pending None = new(null, 0);
        public static readonly Pending Invalid = new(null, 0) { CanProceed = false };
        public bool CanProceed { get; private init; } = true;

        private readonly string? _name;
        private readonly int _blockMarker;

        internal Pending(string? name, int blockMarker)
        {
            _name = name;
            _blockMarker = blockMarker;
        }

        /// <summary>Операция записана: шаблон – на её основную операцию. Сбой – сообщение, операция остаётся записанной.</summary>
        public void Complete(bool exchangeReceiptFirst = false)
        {
            if (_name is null || _repo is not { } repo)
            {
                return;
            }

            try
            {
                if (repo.MainOperationAfter(_blockMarker) is { } operationId)
                {
                    if (exchangeReceiptFirst && repo.GetTemplateSample(operationId) is { Action: 12 } sample
                        && sample.Operations.FirstOrDefault(o => o.Expense.Count == 0
                            && o.Income.Any(x => !x.Amounts.AnyNegative)) is { } receipt)
                    {
                        operationId = receipt.Id;
                    }

                    repo.SaveTemplate(_name, operationId);
                }
                else
                {
                    DebugLog.Write($"шаблон «{_name}»: основная операция записи не найдена");
                }
            }
            catch (Exception ex)
            {
                DebugLog.Write($"шаблон «{_name}» не сохранён: {ex.Message}");
                _dialog?.ShowMessage(Lang.F("Шаблон «{0}» не сохранён: {1}", _name, ex.Message));
            }
        }
    }
}
