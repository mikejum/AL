using AL.Data;
using AL.Services;
using AL.Views;

namespace AL.ViewModels;

/// <summary>
/// ЦЕНА НОВОГО НАЗВАНИЯ (решения пользователя, 01.10.2026). При включённом «Принудительном расчёте
/// себестоимости» после любого действия, заведшего в «Свойствах объектов» новое название, Система
/// предлагает указать ему цену – если цену не записала сама (сборка без цены у части и т. п.).
/// Денежные названия не спрашиваются: их цена – курс («Валюта»).
///
/// УСТРОЕНО КАК MoneyObjectNotice: проверка зовётся там же – после записи «Добавить» и после всякого
/// действия из первого окна (CurrentObjectsViewModel.RefreshAfterOperation), – и опирается на базу, а не
/// на операцию: новые – названия с ключом больше рубежа (снят при запуске и сдвигается каждой
/// проверкой), у которых уже есть объекты. Рубеж сдвигается и при выключенном флажке: названия,
/// заведённые до его включения, «новыми» потом не считаются.
///
/// ОКНО – одно на все новые названия: по записи на название, поле «Цена» (в основной валюте). Можно
/// вписать не все; «Назад» – ничего не записывать: действие уже записано, отказ его не отменяет. Цена
/// пишется в справочник и в «Архив цен» моментом первого появления названия (у плановой операции –
/// моментом регистрации), чтобы её видели и исторические отчёты.
/// </summary>
public static class NewNamePriceNotice
{
    public const string NameField = "Название";
    public const string PriceField = "Цена";

    private static IReferenceRepository? _repo;
    private static IDialogService? _dialog;
    private static IShellHost? _shell;

    /// <summary>Рубеж: наибольший ключ «Свойств объектов» на последней проверке (−1 – не снят).</summary>
    private static int _baseline = -1;

    public static void Init(IReferenceRepository repo, IDialogService dialog, IShellHost shell)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
        _baseline = repo.MaxCatalogId();
    }

    /// <summary>Проверить после действия. true – цена записана (списку стоит перечитаться).</summary>
    public static bool Check()
    {
        if (_repo is not { } repo || _dialog is not { } dialog || _shell is not { } shell)
        {
            return false;
        }

        try
        {
            var max = repo.MaxCatalogId();
            if (_baseline < 0)
            {
                _baseline = max;   // рубеж при запуске не снялся – снимаем сейчас, прежнее не новость
                return false;
            }

            if (max <= _baseline)
            {
                return false;
            }

            // Рубеж сдвигается и при снятом флажке; названия без цены читаются только при нём (07.10.2026: прежде –
            // всегда, и результат отбрасывался).
            if (!UserSettings.Current.ForceCostCalculation)
            {
                _baseline = max;
                return false;
            }

            var fresh = repo.UnpricedNamesAfter(_baseline);
            _baseline = max;
            if (fresh.Count == 0)
            {
                return false;
            }

            return AskPrices(repo, dialog, shell, fresh);
        }
        catch (Exception ex)
        {
            // Напоминание необязательное: только что записанное действие оно ронять не должно.
            DebugLog.Write($"NewNamePriceNotice: проверка не удалась — {ex.Message}");
            return false;
        }
    }

    /// <summary>Поля записи окна: название (заперто) и цена.</summary>
    public static List<FieldEntry> Fields(string name) => new()
    {
        new FieldEntry { Name = NameField, Value = name, IsReadOnly = true },
        new FieldEntry { Name = PriceField, Value = string.Empty }
    };

    /// <summary>
    /// ЗАГОЛОВОК ОКНА ЦЕНЫ – ОДИН (решение пользователя, 21.10.2026; прежде с пояснением в скобках по составу названий): пояснения – в
    /// строке состояния под таблицей (<see cref="StatusFor"/>).
    /// </summary>
    public const string Title = "Укажите цену в основной валюте";

    /// <summary>Пояснения строки состояния окна цены (текст пользователя, 21.10.2026).</summary>
    public const string MoneyNote = "* – для денег указывается также валюта";

    /// <summary>
    /// Пояснение о валюте; выделяется, если среди новых названий есть деньги.
    /// </summary>
    public static IReadOnlyList<(string Text, bool Flash)> StatusFor(bool anyMoney)
        => new[] { (MoneyNote, anyMoney) };

    private static bool AskPrices(IReferenceRepository repo, IDialogService dialog, IShellHost shell,
        IReadOnlyList<UnpricedName> names)
    {
        var records = names.Select((n, i) => new ObjectTab(Fields(n.Name), null, Lang.F("Запись № {0}", i + 1))).ToList();
        var written = false;
        var panel = new TabbedAddPanel(shell, dialog, Title, records,
            () => Fields(string.Empty), NameField, operationFields: null,
            commit: (data, _) =>
            {
                var saved = Save(repo, dialog, names, data.Select(d => d.Fields).ToList());
                written = saved > 0;
                return saved >= 0;
            },
            okText: "Сохранить", hideTabs: true, allowRecordAddRemove: false, helpTopic: "Параметры системы",
            // ВИД ПО ЧИСЛУ НАЗВАНИЙ (решение пользователя, 02.10.2026): одно – форма, несколько – таблица.
            tableView: records.Count > 1);
        shell.ShowModal(panel);
        return written;
    }

    /// <summary>
    /// ЗАПИСАТЬ ВПИСАННЫЕ ЦЕНЫ: записи окна идут по порядку названий. Сперва проверяются все, потом
    /// пишутся – ошибка в третьей записи не оставит записанными первые две. Пусто – цены не будет.
    /// Возвращает число записанных цен; −1 – ошибка (сообщение показано, курсор на поле).
    /// </summary>
    public static int Save(IReferenceRepository repo, IDialogService dialog, IReadOnlyList<UnpricedName> names,
        IReadOnlyList<IReadOnlyList<FieldEntry>> records)
    {
        var prices = new List<(UnpricedName Name, decimal Price)>();
        for (var i = 0; i < records.Count && i < names.Count; i++)
        {
            var field = records[i].First(f => f.Name == PriceField);
            var text = (field.Value ?? string.Empty).Trim();
            if (text.Length == 0)
            {
                continue;
            }

            if (PriceRule.Validate(PriceCatalog.Price, text) is { } err)
            {
                field.Invalid = true;
                OperationInputFeedback.Fail(dialog, err, field);
                return -1;
            }

            if (PriceRule.ToDecimal(PriceRule.ToValue(text)) is not decimal price || price < 0m)
            {
                field.Invalid = true;
                OperationInputFeedback.Fail(dialog, "Цена не может быть отрицательной.", field);
                return -1;
            }

            field.Invalid = false;
            OperationInputFeedback.ClearWarning(field);
            prices.Add((names[i], price));
        }

        foreach (var (n, price) in prices)
        {
            repo.SetNamePrice(n.CatalogId, price, n.Moment);
        }

        return prices.Count;
    }

    // ==================== Обязательная цена в транзакции действия (решение пользователя, 09.10.2026) ====================

    public const string CurrencyField = PriceCatalog.Currency;

    /// <summary>Сообщение после «Назад» в окне цены (текст пользователя, 09.10.2026).</summary>
    public const string DeclinedMessage =
        "При принудительном расчете трудовой стоимости (Параметры системы) вы должны ввести все необходимые данные.";

    /// <summary>
    /// ОБРАБОТЧИК РЕПОЗИТОРИЯ (IReferenceRepository.PriceRequestHandler): при «Принудительном расчёте трудовой стоимости» действие,
    /// заведшее новые названия без цены (денежные – без валюты), перед фиксацией спрашивает их здесь. Окно одно на все
    /// названия; базу не трогает (транзакция действия открыта). «Назад» – null: действие не записывается.
    /// </summary>
    public static IReadOnlyList<PriceAnswer>? Request(PriceRequest request)
    {
        if (_dialog is not { } dialog || _shell is not { } shell || request.Names.Count == 0)
        {
            return null;
        }

        var records = request.Names
            .Select((n, i) => new ObjectTab(RequestFields(n, request.Currencies, request.MainCurrencyUnits), null, Lang.F("Запись № {0}", i + 1)))
            .ToList();
        IReadOnlyList<PriceAnswer>? answers = null;
        var panel = new TabbedAddPanel(shell, dialog,
            Title, records,
            () => RequestFields(request.Names[0], request.Currencies, request.MainCurrencyUnits), NameField, operationFields: null,
            commit: (data, _) =>
            {
                answers = ReadAnswers(dialog, request, data.Select(d => d.Fields).ToList());
                return answers is not null;
            },
            okText: "Сохранить", hideTabs: true, allowRecordAddRemove: false, helpTopic: "Параметры системы",
            tableView: records.Count > 1);
        panel.SetStatus(StatusFor(request.Names.Any(n => n.IsMoney)));
        if (shell.ShowModal(panel) != true || answers is null)
        {
            // «НАЗАД» – ВОЗВРАТ В ЗАПОЛНЕННОЕ ОКНО ОПЕРАЦИИ (решение пользователя, 09.10.2026): действие не записано (откат), а
            // сообщение окна операции об отказе не показывается (MissingPriceException.Declined).
            dialog.ShowMessage(DeclinedMessage);
            return null;
        }

        if (answers.Any(a => a.Currency is not null))
        {
            MoneyObjectNotice.CurrencyWritten();   // набор валютных названий у экранов устарел
        }

        return answers;
    }

    /// <summary>Поля запроса цены и валюты нового названия.</summary>
    public static List<FieldEntry> RequestFields(MissingPrice name, IReadOnlyList<string> currencies,
        IReadOnlyList<MeasureUnit>? units = null) => new()
    {
        new FieldEntry { Name = NameField, Value = name.Name, IsReadOnly = true },
        name.NeedsCurrency
            ? new FieldEntry { Name = CurrencyField, Value = string.Empty, Suggestions = currencies }
            : new FieldEntry { Name = CurrencyField, Value = name.IsMoney ? name.Currency ?? string.Empty : FactorRule.Cross, IsReadOnly = true },
        PriceEntry(units, name.IsMoney && !name.NeedsCurrency
            && string.Equals(name.Currency, UserSettings.Current.MainCurrency, StringComparison.CurrentCultureIgnoreCase))
    };

    /// <summary>
    /// ПОЛЕ «ЦЕНА» СО СПИСКОМ ЕДИНИЦ ОСНОВНОЙ ВАЛЮТЫ (решение пользователя, 15.10.2026): цена вписывается в выбранной единице (рубли,
    /// копейки…), в базу идёт в основной валюте (см. ReadAnswers). Список – тот же механизм, что единицы времени у «Работы выполнена».
    /// </summary>
    private static FieldEntry PriceEntry(IReadOnlyList<MeasureUnit>? units, bool mainCurrencyMoney = false)
    {
        var field = new FieldEntry { Name = PriceField, Value = mainCurrencyMoney ? "1.00" : string.Empty };
        if (units is { Count: > 0 })
        {
            field.TimeUnits = units;
            field.TimeUnit = units.FirstOrDefault(u => u.IsBase) ?? units[0];
        }

        return field;
    }

    /// <summary>
    /// РАЗОБРАТЬ И ПРОВЕРИТЬ ЗАПИСИ ОКНА: валюта – из списка; цена – у неденежного всегда, у денежного – при неосновной валюте.
    /// Ошибка – сообщение, поле помечено, null (окно остаётся открытым).
    /// </summary>
    public static IReadOnlyList<PriceAnswer>? ReadAnswers(IDialogService dialog, PriceRequest request,
        IReadOnlyList<IReadOnlyList<FieldEntry>> records)
    {
        var answers = new List<PriceAnswer>();
        for (var i = 0; i < records.Count && i < request.Names.Count; i++)
        {
            var name = request.Names[i];
            var fields = records[i];
            string? currency = name.Currency;
            if (name.NeedsCurrency)
            {
                var field = fields.First(f => f.Name == CurrencyField);
                var text = TextNorm.Normalize(field.Value ?? string.Empty);
                currency = request.Currencies.FirstOrDefault(c => string.Equals(c, text, StringComparison.CurrentCultureIgnoreCase));
                if (currency is null)
                {
                    field.Invalid = true;
                    dialog.ShowMessage(text.Length == 0
                        ? $"Укажите валюту объекта «{name.Name}»."
                        : $"Валюты «{text}» нет. Новую валюту заводят в «Единицах измерения» (ярлык «Номинал»).");
                    return null;
                }
            }

            var priceNeeded = !name.IsMoney
                              || !string.Equals(currency, request.MainCurrency, StringComparison.CurrentCultureIgnoreCase);
            var priceField = fields.First(f => f.Name == PriceField);
            var priceText = (priceField.Value ?? string.Empty).Trim();
            decimal? price = null;
            if (priceText.Length > 0 || priceNeeded)
            {
                if (priceText.Length == 0)
                {
                    priceField.Invalid = true;
                    dialog.ShowMessage(name.IsMoney
                        ? $"Укажите цену (курс) валюты объекта «{name.Name}» в основной валюте."
                        : $"Укажите цену объекта «{name.Name}» в основной валюте.");
                    return null;
                }

                if (PriceRule.Validate(PriceCatalog.Price, priceText) is { } err)
                {
                    priceField.Invalid = true;
                    OperationInputFeedback.Fail(dialog, err, priceField);
                    return null;
                }

                if (PriceRule.ToDecimal(PriceRule.ToValue(priceText)) is not decimal p || p < 0m)
                {
                    priceField.Invalid = true;
                    OperationInputFeedback.Fail(dialog, "Цена не может быть отрицательной.", priceField);
                    return null;
                }

                // Вписано в выбранной единице валюты – в базу в основной (15.10.2026).
                if (priceField.TimeUnit is { Ratio: var ratio } && ratio != 1d)
                {
                    p = Math.Round(p * (decimal)ratio, 4);
                }

                price = priceNeeded ? p : null;
            }

            priceField.Invalid = false;
            OperationInputFeedback.ClearWarning(priceField);
            answers.Add(new PriceAnswer(name.CatalogId, name.NeedsCurrency ? currency : null, price));
        }

        return answers;
    }
}
