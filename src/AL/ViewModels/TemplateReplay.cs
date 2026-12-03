using System.Globalization;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>Окно выполнения операции, которое умеет принять образец шаблона (заполнить себя по нему).</summary>
public interface ITemplateTarget
{
    void ApplyTemplate(TemplateMatch match);

    /// <summary>Окно с ярлыками «Было»/«Станет» – открыть на «Станет» (решение пользователя, 23.10.2026). Прочим – ничего.</summary>
    void OpenOnAfterTab()
    {
    }
}

/// <summary>
/// ПОВТОР ШАБЛОНА (решения пользователя, 22.10.2026). «Повторить» читает образец (<see cref="TemplateSample"/>), подбирает исходные
/// (<see cref="IReferenceRepository.FindTemplateSources"/>) – не нашлись, сообщение <see cref="MissingSources"/>; иначе запускает действие
/// образца по найденным объектам ПРЕЖНИМ путём первого окна (те же проверки и вопрос о резерве), а окна выполнения перед показом
/// заполняют себя образцом (<see cref="ITemplateTarget"/>, перехват в ShellHost.ShowModal) – все окна действия: у «Обменять» с чужим их
/// два (отдаваемое и полученное). Операции без исходных (получение, ввод по названиям) – тем же путём без выбора: окно ввода по
/// названиям берёт названия и числа образца (<see cref="TakeSamples"/>). Пользователь может поправить и выполнить операцию.
/// </summary>
public static class TemplateReplay
{
    /// <summary>Текст пользователя.</summary>
    public const string MissingSources = "Отсутствуют необходимые исходные объекты.";

    public const string NotRepeatable = "Повтор операции «{0}» не предусмотрен.";

    public const string NotYet = "Повтор операции «{0}» пока не сделан: он появится на следующем этапе.";

    [ThreadStatic] private static TemplateMatch? _pending;
    [ThreadStatic] private static HashSet<object>? _applied;

    /// <summary>Повтор идёт: окна действия заполняются образцом.</summary>
    public static TemplateMatch? Pending => _pending;

    /// <summary>Перед показом окна (ShellHost.ShowModal): окно выполнения, умеющее принять образец, заполняется им (каждое – раз).</summary>
    public static void PassBefore(object content)
    {
        if (_pending is { } match && content is ITemplateTarget target && (_applied ??= new()).Add(content))
        {
            target.ApplyTemplate(match);
            target.OpenOnAfterTab();
        }
    }

    /// <summary>
    /// ОБРАЗЦЫ ДЛЯ ОКНА ВВОДА ПО НАЗВАНИЯМ (идёт повтор, окно открыто без образцов): получаемое – полученное образца, иначе – отдаваемое
    /// названиями (плановые отрицательные). Не повтор – null.
    /// </summary>
    public static IReadOnlyList<ManualExchangeViewModel.Sample>? TakeSamples(bool receive)
    {
        if (_pending is not { } match)
        {
            return null;
        }

        var items = receive ? match.Sample.Received : match.Sample.GivenByName;
        return items.Count == 0 ? null : items.Select(o => ManualExchangeViewModel.Sample.Of(o.Name, o.Amounts.Abs())).ToList();
    }

    /// <summary>«Разобрать»: изъятые образцом объекты (воссозданы из части – есть её название).</summary>
    public static IReadOnlyList<TemplateSampleObject> Extracted(TemplateSample sample)
        => sample.Main.Income.Where(o => o.InheritedName is not null).ToList();

    internal static bool CanExtract(ObjectHistoryItem node, TemplateSampleObject part)
        => string.Equals(node.Name.Trim(), part.InheritedName?.Trim(), StringComparison.CurrentCultureIgnoreCase)
            && (part.Amounts.Qty is not > 0 || node.Amounts.Value(Measures.Qty) >= part.Amounts.Qty.Value);

    /// <summary>Повторить шаблон. true – операция записана.</summary>
    public static bool Run(OperationTemplate template, IReferenceRepository repo, IDialogService dialog, IEnumerable<NavItemViewModel> actions)
    {
        using var templateDraft = TemplateSaving.RetainDraft();
        return RunCore(template, repo, dialog, actions);
    }

    private static bool RunCore(OperationTemplate template, IReferenceRepository repo, IDialogService dialog, IEnumerable<NavItemViewModel> actions)
    {
        TemplateSample? sample;
        try
        {
            sample = repo.GetTemplateSample(template.OperationId);
        }
        catch (Exception ex)
        {
            DebugLog.Write($"шаблон «{template.Name}»: образец не прочитан – {ex.Message}");
            sample = null;
        }

        if (sample is null)
        {
            dialog.ShowMessage(Lang.T("Операция шаблона не найдена."));
            return false;
        }

        var name = OperationAction.NameOf(sample.Action);
        var type = ActionWindow(sample.Action);
        if (type is null)
        {
            dialog.ShowMessage(Lang.F(sample.Action is 10 or 16 or 17 ? NotRepeatable : NotYet, name));
            return false;
        }

        var list = actions.ToList();
        if (sample.Action == 1)
        {
            return list.OfType<AddObjectsViewModel>().FirstOrDefault() is { } add && add.Engine.OpenFromTemplate(sample);
        }

        var vm = list.OfType<CurrentObjectsViewModel>().FirstOrDefault(a => a.GetType() == type);
        if (vm is null)
        {
            dialog.ShowMessage(Lang.F(NotYet, name));
            return false;
        }

        TemplateMatch? match;
        try
        {
            match = sample.Sources.Count > 0
                ? repo.FindTemplateSources(sample)
                : new TemplateMatch(sample, Array.Empty<(TemplateSource, int)>());
        }
        catch (Exception ex)
        {
            DebugLog.Write($"шаблон «{template.Name}»: подбор не удался – {ex.Message}");
            match = null;
        }

        if (match is null)
        {
            dialog.ShowMessage(Lang.T(MissingSources));
            return false;
        }

        // Субъект действия – как в образце: потребитель; контрагент сделки (получатель либо отправитель).
        if (vm is ConsumeObjectsViewModel consume)
        {
            if (!consume.SetConsumer(sample.Main.Consumer))
            {
                dialog.ShowMessage(Lang.T("Потребитель шаблона не найден."));
                return false;
            }
        }
        else if (vm is ExchangeObjectsViewModel exchange)
        {
            var party = sample.Operations.Select(o => o.Receiver).Concat(sample.Operations.Select(o => o.Sender)).FirstOrDefault(s => s > 0);
            if (party <= 0 || repo.GetSubjectById(party) is not { } subject)
            {
                dialog.ShowMessage(Lang.T("Контрагент шаблона не найден."));
                return false;
            }

            exchange.AdoptSubject(subject.Id, subject.Name);
        }

        // «Выполнить работу»: первое окно – орудия (деньги и предметы – в своих окнах выбора).
        var ids = sample.Action == AccessReferenceRepository.DoWorkAction
            ? DoWorkTemplate.Ids(match, DoWorkTemplate.IsTool).ToList()
            : match.Pairs.Select(p => p.ObjectId).ToList();
        var rows = new List<System.Data.DataRowView>();
        if (ids.Count > 0)
        {
            var table = vm.ProbeTable(ids);
            var found = table?.DefaultView.Cast<System.Data.DataRowView>().ToList();
            if (found is null || found.Count != ids.Count)
            {
                dialog.ShowMessage(Lang.T(MissingSources));
                return false;
            }

            // Порядок – образца: окна заводят строки по порядку выбора.
            rows = ids.Select(id => found.First(r => Convert.ToInt32(r["ID"]) == id)).ToList();
        }

        _pending = match;
        _applied = new HashSet<object>();
        vm.HoldLoad = true;
        try
        {
            // «Получить» и «Взять в долг» – вторые кнопки окон «Передать» и «Дать в долг», без образцов в выборе.
            if (sample.Action is OperationAction.Receive or OperationAction.Borrow)
            {
                return vm.RunSecondSelectionAction(rows, blank: true);
            }

            if (vm is ExchangeObjectsViewModel give && sample.Action is 11 or Consumption.Action)
                return give.RunTemplateGive(list, rows, sample.Action == Consumption.Action ? GiveKind.Consume : GiveKind.Transfer);

            return (rows.Count == 0 || !vm.RejectNegativeSelection(rows)) && vm.RunSelectionActionAsked(rows);
        }
        finally
        {
            _pending = null;
            _applied = null;
            vm.HoldLoad = false;
        }
    }

    /// <summary>Первое окно действия по коду блока (null – повтор не предусмотрен или ещё не сделан).</summary>
    private static Type? ActionWindow(int action) => action switch
    {
        1 => typeof(AddObjectsViewModel),
        2 => typeof(MergeObjectsViewModel),
        3 => typeof(SplitObjectsViewModel),
        4 => typeof(DivideObjectsViewModel),
        5 => typeof(DisassembleObjectsViewModel),
        6 or 7 => typeof(MixObjectsViewModel),
        8 => typeof(DecomposeObjectsViewModel),
        9 => typeof(ModifyObjectsViewModel),
        11 or OperationAction.Receive => typeof(TransferObjectsViewModel),
        12 => typeof(ExchangeObjectsViewModel),
        13 or OperationAction.Borrow => typeof(LendObjectsViewModel),
        14 => typeof(DeleteObjectsViewModel),
        Consumption.Action => typeof(ConsumeObjectsViewModel),
        OperationAction.PaySalary => typeof(SalaryObjectsViewModel),
        ObjectStorage.MoveAction => typeof(MoveObjectsViewModel),
        AccessReferenceRepository.DoWorkAction => typeof(WorkToolsViewModel),
        _ => null,
    };

    // ==================== ЗАПОЛНЕНИЕ ОКНА ====================

    /// <summary>
    /// ВЗЯТОЕ В СТРОКУ «БЫЛО»: собственный измеритель первым (его правка ведёт остальные в доле), затем прочие правимые – точными
    /// числами образца. Запертые поля (целое, составной) следуют сами.
    /// </summary>
    public static void SetTaken(MergePartRowViewModel row, Amounts taken)
    {
        var own = row.ObjectMeasure;
        foreach (var m in Measures.All.OrderBy(m => m == own ? 0 : 1))
        {
            if (taken[m] is not { } value)
            {
                continue;
            }

            var field = row.FieldOf(m);
            // Плановое выбытие фактического объекта тоже показывается минусом.
            var text = MergePartRowViewModel.Format(m, row.ShowNegativeSign || row.Orig.AnyNegative ? -Math.Abs(value) : Math.Abs(value));
            if (field.IsReadOnly || string.Equals(field.Value?.Trim(), text, StringComparison.Ordinal))
            {
                continue;
            }

            field.Value = text;
        }
    }

    /// <summary>
    /// СТРОКА «СТАНЕТ» ПО ИТОГУ ОБРАЗЦА: название (если правится), величины – правимые поля, собственный измеритель итога первым;
    /// место хранения – строкой свойств (<paramref name="place"/>: показ, null – не трогать).
    /// </summary>
    public static void FillAfter(SplitPartRowViewModel row, TemplateSampleObject result, Func<string, bool> isPlaceField, string? place)
    {
        if (!row.NameField.IsReadOnly && !string.Equals(row.NameField.Value?.Trim(), result.Name.Trim(), StringComparison.CurrentCulture))
        {
            row.NameField.Value = result.Name;
        }

        var own = result.Amounts.FirstNonZero();

        // Новый интерфейс величин: итог другого формата – сперва единица его измерителя (окно переводит строку в этот формат).
        if (own is not null && row.UnitField?.UnitItems is { } items && row.UnitMeasure != own
            && UnitPicker.Default(items, own, null, (UserSettings.Current.MainCurrency ?? string.Empty).Trim()) is { Measure: var um } choice
            && um == own)
        {
            row.UnitField.SelectedUnit = choice;
        }

        foreach (var m in Measures.All.OrderBy(m => m == own ? 0 : 1))
        {
            var field = row.FieldOf(m);
            if (field.IsReadOnly)
            {
                continue;
            }

            var text = result.Amounts[m] is { } v && v != 0m ? MergePartRowViewModel.Format(m, v) : string.Empty;
            if (!string.Equals(field.Value?.Trim(), text, StringComparison.Ordinal))
            {
                field.Value = text;
            }
        }

        if (place is not null && row.CatalogProps.FirstOrDefault(f => isPlaceField(f.Name)) is { IsReadOnly: false, IsHidden: false } placeField)
        {
            placeField.Value = place;
        }
    }

    /// <summary>
    /// СВОЙСТВА ОПЕРАЦИИ И ФАЗ, КОММЕНТАРИЙ, МОМЕНТ, «РАБОТА ВЫПОЛНЕНА» – по образцу. Момент: будущим моментом – тот же срок относительно
    /// регистрации, иначе умолчание окна.
    /// </summary>
    public static void FillProperties(IEnumerable<FieldEntry> fields, TemplateSample sample, TemplateSampleOperation op,
        LabourField? labour, string opTimeName = "Момент операции", string dateFormat = "dd-MM-yyyy HH:mm",
        bool copyComment = true)
    {
        foreach (var f in fields)
        {
            if (f.SourceFieldId is int id)
            {
                var map = f.FieldGroup switch
                {
                    "operation" => op.OperationValues,
                    // Новое окно обмена может показывать фазу, которой в одностороннем шаблоне не было.
                    // Её умолчания сохраняем; пустые свойства существующей фазы берём из шаблона как прежде.
                    "phaseExpense" when sample.Action != OperationAction.Receive
                        || op.Expense.Count > 0 || op.ExpenseValues.Count > 0 => op.ExpenseValues,
                    "phaseIncome" when sample.Action != OperationVerbs.Transfer
                        || op.Income.Count > 0 || op.IncomeValues.Count > 0 => op.IncomeValues,
                    _ => null,
                };
                if (map is not null && !f.IsReadOnly)
                {
                    f.Value = map.TryGetValue(id, out var v) ? v : string.Empty;
                }

                continue;
            }

            if (string.Equals(f.Name, "Комментарий", StringComparison.OrdinalIgnoreCase) && !f.IsReadOnly)
            {
                // У добавленной стороны обмена нет комментария в одностороннем шаблоне.
                if (copyComment && !f.IsHidden) f.Value = op.Comment ?? string.Empty;
            }
            else if (string.Equals(f.Name, opTimeName, StringComparison.OrdinalIgnoreCase) && op.FutureOffset is { } offset)
            {
                f.Value = (AppClock.Now + offset).ToString(dateFormat, CultureInfo.CurrentCulture);
            }
        }

        if (labour is not null && sample.LabourHours > 0)
        {
            SetHours(labour.Field, sample.LabourHours);
        }
    }

    /// <summary>Момент операции – текущий плюс срок образца.</summary>
    public static void SetMoment(IEnumerable<FieldEntry> fields, TimeSpan offset, string opTimeName, string dateFormat)
    {
        if (fields.FirstOrDefault(f => string.Equals(f.Name, opTimeName, StringComparison.OrdinalIgnoreCase)) is { IsReadOnly: false } f)
        {
            f.Value = (AppClock.Now + offset).ToString(dateFormat, CultureInfo.CurrentCulture);
        }
    }

    /// <summary>Часы – в поле с единицами времени: в основной единице (час), если она есть.</summary>
    public static void SetHours(FieldEntry field, double hours)
    {
        if (field.IsHidden) return;
        if (field.TimeUnits?.FirstOrDefault(u => u.Ratio == 1d) is { } baseUnit)
        {
            field.TimeUnit = baseUnit;
        }

        var ratio = field.TimeUnit?.Ratio ?? 1d;
        field.Value = WorkTimeRule.EditText(ratio == 1d ? hours : hours / ratio);
    }
}
