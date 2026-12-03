using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// Подпункт «Настройка → Параметры системы»: учитывать ли будущие объекты при
/// вычислении отчётов, а также временная кнопка сохранения базы «в эталон».
/// </summary>
public sealed partial class SystemParametersViewModel : NavItemViewModel
{
    private readonly IReferenceRepository _repo;
    private readonly IDialogService _dialog;
    private readonly Action<string> _restartAfterImport;
    private readonly Action<string> _restartAfterClear;

    public SystemParametersViewModel(IAppState appState, IReferenceRepository repo, IDialogService dialog,
        Action<string>? restartAfterImport = null, Action<string>? restartAfterClear = null)
    {
        AppState = appState;
        _repo = repo;
        _dialog = dialog;
        if (UserSettings.Current.ForceCostCalculation)
        {
            _repo.SetFieldHidden(OperationAction.OwnerTable, LabourField.FieldName, false);
            _repo.SetFieldHidden(PriceCatalog.OwnerTable, PriceCatalog.Price, false);
        }
        AppState.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Services.AppState.UseSystemTime) && !AppState.UseSystemTime)
                _dialog.ShowMessage("Устанавливать произвольный текущий момент не рекомендуется. Это может привести к конфликтам дат в Системе.");
            if (e.PropertyName == nameof(Services.AppState.ForceCostCalculation) && UserSettings.Current.ForceCostCalculation)
            {
                _repo.SetFieldHidden(OperationAction.OwnerTable, LabourField.FieldName, false);
                _repo.SetFieldHidden(PriceCatalog.OwnerTable, PriceCatalog.Price, false);
            }
        };
        _restartAfterImport = restartAfterImport ?? (message =>
        {
            if (System.Windows.Application.Current is App app)
                app.Restart(importMessage: message);
            else
                _dialog.ShowMessage(message);
        });

        _restartAfterClear = restartAfterClear ?? (message =>
        {
            if (System.Windows.Application.Current is App app)
                app.Restart(databaseCleared: true, importMessage: message);
            else
                _dialog.ShowMessage(message);
        });

        _mainCurrency = UserSettings.Current.MainCurrency ?? string.Empty;
        DatabaseSections = CreateDatabaseSections();
    }

    /// <summary>
    /// ОСНОВНУЮ ВАЛЮТУ ПЕРЕИМЕНОВАЛИ В СЛОВАРЕ (решение пользователя, 06.10.2026): база уже переименована
    /// (RenameCurrency), параметр и поле «Основная валюта» идут следом – без вопросов о пересчёте: это то же название.
    /// </summary>
    public void AdoptRenamedMainCurrency(string name)
    {
        UserSettings.Current.MainCurrency = name;
        UserSettings.Current.Save();
        _mainCurrency = name;
        OnPropertyChanged(nameof(MainCurrency));
        OnOpened();
    }

    /// <summary>
    /// Вход на страницу. Здесь — и только здесь — читается словарь валют: модель живёт от
    /// старта программы (её тянет за собой левое меню), а каждое обращение к базе стоит около
    /// трети секунды — запускать их при старте ради списка, который могут и не открыть,
    /// расточительно.
    ///
    /// ЗАОДНО ПОДТЯГИВАЕМ ОСНОВНУЮ ВАЛЮТУ В СЛОВАРЬ. Дописывает её обычно сам ввод (см.
    /// <see cref="OnMainCurrencyChanged"/>), но есть два случая, когда ввода не будет:
    /// значение осталось от прежних версий (тогда словаря ещё не заполняли) либо базу
    /// очистили — очистка сносит словари полей вместе с допсправочниками, а параметр
    /// остаётся. Без этой строчки валюта пропала бы из списков навсегда: править её незачем,
    /// значит и обработчик не сработает.
    ///
    /// Пишем ТОЛЬКО когда значения в словаре и правда нет: лишняя запись — лишние обращения
    /// к базе на каждый вход.
    /// </summary>
    public void OnOpened()
    {
        // Пустая основная валюта – «Рубли» (06.10.2026): поле только выбирает из словаря, стёртое вернуть нечем.
        if (UserSettings.Current.EnsureMainCurrency())
        {
            _mainCurrency = UserSettings.Current.MainCurrency;
            OnPropertyChanged(nameof(MainCurrency));
        }

        var list = LoadCurrencies();
        var main = TextNorm.Normalize(UserSettings.Current.MainCurrency);
        if (main.Length > 0
            && !list.Any(c => string.Equals(c, main, StringComparison.CurrentCultureIgnoreCase)))
        {
            try
            {
                _repo.AddCurrencyToDictionary(main);
                list = LoadCurrencies();
            }
            catch
            {
                // словарь недоступен — значение всё равно сохранено в параметрах
            }
        }

        // Список тот же – поле не трогаем (окно запоминается, 09.10.2026: смена списка перестраивала бы поле выбора).
        if (_currencies is not null && _currencies.SequenceEqual(list, StringComparer.CurrentCulture))
        {
            return;
        }

        _currencies = list;
        OnPropertyChanged(nameof(Currencies));
    }

    /// <summary>
    /// Основная валюта — запоминаемая строка в параметрах. Выбирается из словаря поля «Валюта»
    /// (<see cref="Currencies"/>) ИЛИ вписывается вручную: на пустой базе объектов ещё нет, и
    /// выбирать не из чего — потому ручной ввод и нужен.
    ///
    /// Вписанное значение ДОПИСЫВАЕТСЯ В СЛОВАРЬ поля «Валюта». Иначе оно оставалось бы только
    /// здесь: в отчёте («Валюта отчёта») и в подсказках допсправочника его не было бы, а
    /// «объект в основной валюте» Система узнаёт по совпадению строк — и «руб.» против «Рубль»
    /// расходились бы молча.
    /// </summary>
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private string _mainCurrency = string.Empty;

    /// <summary>
    /// ЭЛЕМЕНТ СПИСКА, ПОКАЗАННЫЙ В ПОЛЕ «ОСНОВНАЯ ВАЛЮТА» (решение пользователя, 07.10.2026: поле – в «Параметрах системы»,
    /// только выбор из словаря). Поле показывает выбранный элемент, а не текст, – поэтому отдаём элемент словаря, равный
    /// основной валюте (без учёта регистра); выбор пользователя приходит в <see cref="MainCurrency"/> из разметки.
    /// </summary>
    public string? MainCurrencyItem => Currencies.FirstOrDefault(c => string.Equals(
        TextNorm.Normalize(c), TextNorm.Normalize(MainCurrency), StringComparison.CurrentCultureIgnoreCase));

    /// <summary>Сменились основная валюта или словарь – и показанный элемент.</summary>
    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(MainCurrency) or nameof(Currencies))
        {
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(MainCurrencyItem)));
        }
    }

    partial void OnMainCurrencyChanged(string value)
    {
        // ЗАПИСЫВАЕМ НОРМАЛИЗОВАННОЕ значение — то же самое, что уйдёт в словарь (обрезка
        // краёв, схлопывание пробелов, заглавная первая буква). Иначе параметр и словарь
        // разошлись бы двумя написаниями одной валюты, а по совпадению строк Система и узнаёт
        // «объект в основной валюте». Показываем в поле его же — пусть видно, что записано.
        var v = TextNorm.Normalize(value);
        var old = (UserSettings.Current.MainCurrency ?? string.Empty).Trim();

        // ВАЛЮТА ДЕЙСТВИТЕЛЬНО МЕНЯЕТСЯ — а в базе лежат цены, записанные в прежней. Прежде
        // чем принять смену, разбираемся с ними (см. TryChangeMainCurrency); не разобрались —
        // возвращаем прежнее значение и не трогаем ничего.
        if (!string.Equals(v, old, StringComparison.CurrentCultureIgnoreCase)
            && !TryChangeMainCurrency(old, v))
        {
            // Через ПОЛЕ, а не через свойство: присваивание свойству снова позвало бы этот же
            // обработчик — и разговор пошёл бы по второму кругу.
            _mainCurrency = old;
            OnPropertyChanged(nameof(MainCurrency));

            // И ЕЩЁ РАЗ — ОТЛОЖЕННО. Мы сейчас внутри того самого прохода, которым связывание
            // забирает текст из поля в модель; уведомление, поданное посреди него, WPF может и
            // не услышать — тогда в поле осталась бы отвергнутая валюта, а в параметрах прежняя,
            // и пользователь читал бы с экрана неправду. Повтор фоновым приоритетом безобиден:
            // если первое уведомление сработало, второе ничего не меняет.
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(
                new Action(() => OnPropertyChanged(nameof(MainCurrency))),
                System.Windows.Threading.DispatcherPriority.Background);
            return;
        }

        UserSettings.Current.MainCurrency = v;
        UserSettings.Current.Save();

        if (!string.Equals(v, value ?? string.Empty, StringComparison.Ordinal))
        {
            _mainCurrency = v;
            OnPropertyChanged(nameof(MainCurrency));
        }

        if (v.Length == 0)
        {
            return;
        }

        // Значение уже в списке — в словарь писать нечего, а обращения к базе не бесплатны
        // (около трети секунды каждое, а запись их делает несколько).
        if (Currencies.Any(c => string.Equals(c, v, StringComparison.CurrentCultureIgnoreCase)))
        {
            return;
        }

        try
        {
            _repo.AddCurrencyToDictionary(v);
            _currencies = LoadCurrencies();
            OnPropertyChanged(nameof(Currencies));
        }
        catch
        {
            // словарь недоступен — значение всё равно сохранено в параметрах
        }
    }

    /// <summary>
    /// СМЕНА ОСНОВНОЙ ВАЛЮТЫ — САМАЯ ОПАСНАЯ НАСТРОЙКА В СИСТЕМЕ, и вот почему.
    ///
    /// Все цены в базе — и действующие в «Справочнике объектов», и вся история в «Архиве
    /// цен» — записаны В ОСНОВНОЙ ВАЛЮТЕ. Число «90» значит «90 рублей» ровно потому, что
    /// основная валюта — рубль. Смените её на доллар, не тронув цены, — и те же числа станут
    /// значить «90 долларов»: вся оценка имущества вырастет в разы, причём МОЛЧА, без единой
    /// записи в журнале. Именно поэтому смена валюты здесь не «настройка», а решение о
    /// пересчёте базы.
    ///
    /// Порядок такой:
    ///  • пересчитывать НЕЧЕГО (прежней валюты не было, новую стирают или в базе нет ни одной
    ///    цены) — молча разрешаем: на пустой базе основную валюту как раз и задают впервые;
    ///  • иначе нужен КУРС — цена единицы НОВОЙ основной валюты, выраженная в СТАРОЙ. Она уже
    ///    есть в базе: это цена денежного объекта новой валюты (доллар стои́т 90 рублей —
    ///    вот и курс). Своего окна для ввода не заводим: число, взятое из головы, разошлось бы
    ///    с записанной ценой того же доллара, и Система стала бы противоречить сама себе;
    ///  • курса нет или он НЕОДНОЗНАЧЕН (у объектов одной валюты разные цены) — ПЕРЕСЧЁТА
    ///    НЕТ: говорим, чего не хватает, и спрашиваем «Изменить основную валюту?» (решение пользователя,
    ///    06.10.2026; прежде смена запрещалась) – «Да» меняет валюту без пересчёта цен. Пересчёт по
    ///    выдуманному курсу испортил бы все цены разом;
    ///  • курс есть — спрашиваем и пересчитываем ОБЕ таблицы одной транзакцией. Отказ —
    ///    валюта остаётся прежней: менять её, зная, что цены после этого лгут, Система не
    ///    вправе.
    ///
    /// Возвращает true, если смену можно принять.
    /// </summary>
    private bool TryChangeMainCurrency(string oldCurrency, string newCurrency)
    {
        // Первая установка, очистка значения — пересчитывать нечего. Очистка не искажает
        // цены: числа остаются те же, просто Система перестаёт называть их валюту.
        if (oldCurrency.Length == 0 || newCurrency.Length == 0)
        {
            return true;
        }

        bool hasPrices;
        try
        {
            hasPrices = _repo.HasAnyPrice();
        }
        catch
        {
            hasPrices = false;
        }

        if (!hasPrices)
        {
            return true;   // цен нет вовсе — портить нечего
        }

        // КУРС: цена денежного объекта новой валюты (в старой основной — других цен в базе и
        // не бывает). Объектов одной валюты может быть несколько, поэтому собираем все цены и
        // требуем, чтобы ненулевая цена была ОДНА: иначе непонятно, какая из них курс.
        List<(string Name, decimal Price)> priced;
        try
        {
            var prices = _repo.GetCatalogPrices();
            priced = _repo.GetPriceStandards()
                .Where(st => string.Equals(st.Currency, newCurrency, StringComparison.CurrentCultureIgnoreCase))
                .Select(st => (st.Name, Price: prices.TryGetValue(st.Name, out var p) ? p : null))
                .Where(x => x.Price is > 0m)
                .Select(x => (x.Name, Price: x.Price!.Value))
                .ToList();
        }
        catch
        {
            _dialog.ShowError(
                "Не удалось прочитать цены – смена основной валюты отменена. "
                + "Проверьте, доступна ли база.");
            return false;
        }

        // НОВОЕ НАЗВАНИЕ, КОТОРОГО В БАЗЕ НЕТ, — ЭТО, СКОРЕЕ ВСЕГО, ПЕРЕИМЕНОВАНИЕ (правило
        // пользователя). Курса у него взяться неоткуда, и прежде такая правка просто
        // запрещалась — даже когда пользователь всего лишь исправлял опечатку. Теперь
        // спрашиваем: переименовать валюту в базе? Да — правим текст всюду, где он лежит
        // (значение «Валюта» у денежных объектов и строка в словаре поля), и цены НЕ трогаем:
        // они записаны в основной валюте, а её название к числам отношения не имеет.
        if (priced.Count == 0 && !Currencies.Any(
                c => string.Equals(c, newCurrency, StringComparison.CurrentCultureIgnoreCase)))
        {
            if (_dialog.Confirm(
                    $"Валюты «{newCurrency}» в базе нет. Переименовать «{oldCurrency}» "
                    + $"в «{newCurrency}»? Цены при этом не меняются: они записаны в основной "
                    + "валюте, а её название к числам отношения не имеет."))
            {
                try
                {
                    _repo.RenameCurrency(oldCurrency, newCurrency);
                    _currencies = LoadCurrencies();
                    OnPropertyChanged(nameof(Currencies));
                    return true;
                }
                catch (Exception ex)
                {
                    _dialog.ShowError($"Не удалось переименовать валюту. {ex.Message}");
                    return false;
                }
            }

            return false;   // переименовывать отказался — и сменить валюту нельзя (нет курса)
        }

        // ПЕРЕСЧИТАТЬ НЕЛЬЗЯ – РЕШАЕТ ПОЛЬЗОВАТЕЛЬ (решение пользователя, 06.10.2026; прежде смена запрещалась сообщением
        // с одной кнопкой): вопрос «Изменить основную валюту?», «Да» – валюта меняется БЕЗ пересчёта (прежние числа цен
        // читаются в новой валюте – это сказано в тексте), «Нет» – остаётся прежней.
        if (priced.Count == 0)
        {
            return _dialog.Confirm(
                $"Курс «{newCurrency}» неизвестен: все цены в базе записаны в «{oldCurrency}», и, чтобы выразить их в "
                + $"«{newCurrency}», нужна цена денежного объекта этой валюты (сколько «{oldCurrency}» за единицу). "
                + $"Без курса цены не пересчитаются – прежние числа будут считаться в «{newCurrency}». "
                + $"Чтобы пересчитать, ответьте «Нет», заведите денежный объект с валютой «{newCurrency}», задайте ему "
                + "цену и повторите. Изменить основную валюту?");
        }

        var rates = priced.Select(x => x.Price).Distinct().ToList();
        if (rates.Count > 1)
        {
            return _dialog.Confirm(
                $"Курс «{newCurrency}» неоднозначен: у денежных объектов этой валюты разные цены – "
                + string.Join(", ", priced.Select(x => $"«{x.Name}» – {x.Price:0.####}"))
                + $". Без единственного курса цены не пересчитаются – прежние числа будут считаться в «{newCurrency}». "
                + "Чтобы пересчитать, ответьте «Нет», оставьте цену только у одного из этих объектов или сделайте цены "
                + "равными и повторите. Изменить основную валюту?");
        }

        var rate = rates[0];

        if (!_dialog.Confirm(
                $"Для смены валюты необходимо пересчитать «{oldCurrency}» в «{newCurrency}» "
                + "в «Свойствах объектов», «Архиве цен» (в том числе цены часа своих и работников) и суммы «Выполненной работы» и «Амортизации». Пересчитать? "
                + "«Нет» – основная валюта останется прежней."))
        {
            return false;
        }

        try
        {
            _repo.RescalePrices(rate);
        }
        catch (Exception ex)
        {
            _dialog.ShowError(
                "Пересчитать цены не удалось – основная валюта осталась прежней, "
                + $"цены не изменились. {ex.Message}");
            return false;
        }

        _dialog.ShowMessage(
            $"Цены пересчитаны из «{oldCurrency}» в «{newCurrency}» по курсу {rate:0.####} – "
            + "в «Свойствах объектов», в «Архиве цен» и суммы «Выполненной работы» и «Амортизации». Курсы прошлых лет в базе не хранятся, "
            + "поэтому вся история пересчитана по одному, сегодняшнему соотношению.");
        return true;
    }

    /// <summary>
    /// Словарь валют для выпадающего списка «Основной валюты»: ОБЪЕДИНЕНИЕ словаря поля
    /// «Валюта» и значений, уже проставленных объектам (см. <c>GetCurrencyDictionary</c>).
    /// Как быстрый ввод свойств фаз/операций: список подсказок, ввод вручную не ограничен
    /// списком. Читается ЛЕНИВО — при первом показе страницы, а не при старте программы.
    /// </summary>
    public IReadOnlyList<string> Currencies => _currencies ??= LoadCurrencies();

    private IReadOnlyList<string>? _currencies;

    private IReadOnlyList<string> LoadCurrencies()
    {
        try
        {
            return _repo.GetCurrencyDictionary();
        }
        catch
        {
            // словаря ещё нет / нет доступа — просто пустой список (ввод вручную).
            return System.Array.Empty<string>();
        }
    }

    public override string Title => "Параметры системы";

    public override string HeaderText => "Параметры системы";

    /// <summary>Общее состояние приложения (к нему привязан чекбокс).</summary>
    public IAppState AppState { get; }

    /// <summary>
    /// Уровни для выпадающего списка «Строить дерево до уровня»: от 1 до 50.
    /// Список вместо поля ввода — чтобы не принимать заведомо неверные значения.
    /// </summary>
    /// <summary>Методы выбытия множественных объектов — для выпадающего списка (см. Lots).</summary>
    public IReadOnlyList<string> WriteOffMethods { get; } = new[] { AL.Data.Lots.Fifo, AL.Data.Lots.Lifo };

    public IReadOnlyList<int> TreeDepths { get; } = Enumerable
        .Range(UserSettings.MinTreeDepth, UserSettings.MaxTreeDepth - UserSettings.MinTreeDepth + 1)
        .ToList();

    /// <summary>
    /// Папка проекта (рядом с AL.sln) — куда окно сохранения смотрит по умолчанию.
    /// null — программа запущена не из проекта.
    /// </summary>
    public string? ProjectFolder => _repo.ProjectFolder;

    /// <summary>Начальная папка импорта — рядом с рабочей базой, в том числе в готовой версии.</summary>
    public string DatabaseFolder => System.IO.Path.GetDirectoryName(_repo.ResolvedDbPath)!;

    /// <summary>
    /// Выгрузить рабочую базу в выбранный пользователем файл. Рабочая база лежит в
    /// собственной папке программы; выгрузка — способ и просто забрать
    /// её копию, и положить поверх исходной базы проекта (base.accdb рядом с AL.sln), с
    /// которой программа начинает на чистом месте: очистить базу — выгрузить поверх
    /// base.accdb — получить эталон с актуальной схемой и без данных.
    ///
    /// Сам выбор файла делает окно сохранения (оно живёт в разметке окна, как и выгрузка
    /// таблиц) — сюда приходит уже готовый путь.
    /// </summary>
    public void ExportDatabaseTo(string path)
    {
        var selected = DatabaseSections.Where(row => row.Export).Select(row => row.Key).ToHashSet();
        if (selected.Count == 0)
        {
            _dialog.ShowMessage("Выберите разделы для экспорта.");
            return;
        }

        try
        {
            // КУРСОР ОЖИДАНИЯ: копируется вся база целиком — на заполненной это секунды.
            // Часы снимаются ДО сообщения, иначе повисли бы над модальным окном.
            string saved;
            using (AL.Services.UiBusy.Scope())
            {
                saved = _repo.ExportDatabase(path, CaptureExportSections(selected), selected.Contains(Objects));
            }

            _dialog.ShowMessage("База выгружена в файл:\n" + saved);

            // Зелёная вспышка на кнопке — ПОСЛЕ сообщения: модальное окно закрыло бы её собой.
            AL.Views.UiFlash.Ok();
        }
        catch (Exception ex)
        {
            _dialog.ShowError("Не удалось выгрузить базу.\n" + ex.Message);
        }
    }

    /// <summary>
    /// ИМПОРТИРОВАТЬ БАЗУ ИЗ ФАЙЛА (решение пользователя, 19.09.2026): прежняя база
    /// переименовывается и остаётся в папке рабочей базы, выбранный файл встаёт на её место, и
    /// программа перезапускается – окна и кэши помнят прежнюю базу. Файл выбирает окно открытия
    /// (в разметке), сюда приходит готовый путь.
    /// </summary>
    public void ImportDatabaseFrom(string path)
    {
        var selected = DatabaseSections.Where(row => row.Import).Select(row => row.Key).ToHashSet();
        if (selected.Count == 0)
        {
            _dialog.ShowMessage("Выберите разделы для импорта.");
            return;
        }

        if (!_dialog.Confirm(
                "Импортировать выбранные разделы из файла «" + System.IO.Path.GetFileName(path) + "»? "
                    + "Резервная копия рабочей базы будет сохранена в той же папке, а программа перезапущена.",
                "Импорт базы"))
        {
            return;
        }

        // После подтверждения часы держатся до применения всех разделов и перезапуска.
        using var importBusy = AL.Services.UiBusy.Scope();
        string backup;
        Action<string>? applySections = null;
        try
        {
            backup = _repo.ImportDatabase(path, selected.Contains(Objects),
                data => applySections = PrepareImportSections(selected, data));
        }
        catch (Exception ex)
        {
            _dialog.ShowError("Не удалось импортировать базу.\n" + ex.Message);
            return;
        }

        AL.Services.DebugLog.Write($"база импортирована из «{path}», прежняя сохранена как «{backup}»");

        try
        {
            applySections!(backup);
        }
        catch (Exception ex)
        {
            _dialog.ShowError("Не удалось применить все выбранные разделы.\n" + ex.Message
                + "\n\nРезервная копия базы:\n" + backup + "\n\nПрограмма будет перезапущена.");
            (System.Windows.Application.Current as App)?.Restart();
            return;
        }

        _restartAfterImport($"База импортирована из файла: {path}. "
            + $"Прежняя база сохранена в папке: {System.IO.Path.GetDirectoryName(backup)}.");
    }

    public static void ForgetUserReportsOnClear()
    {
        var settings = UserSettings.Current;
        if (settings.ClearDeletesBalanceReports)
            ClearSection(Balance);
        if (settings.ClearDeletesTraceReports)
            ClearSection(Trace);
        if (settings.ClearDeletesForms)
            ClearSection(Forms);
        if (settings.ClearDeletesPictures)
            ClearSection(Pictures);
        else
            DefaultPictures.Restore(DefaultPictures.FindFolder());
    }

    private static void ClearSection(string section)
    {
        var settings = UserSettings.Current;
        switch (section)
        {
            case Balance:
                settings.SavedReports.Clear();
                settings.LastReportSetup = null;
                break;
            case Trace:
                TraceReportStore.DeleteAll();
                break;
            case Forms:
                FormStore.DeleteAll();
                break;
            case Pictures:
                ObjectPictures.DeleteAll();
                settings.PicturesDeclined.Clear();
                DefaultPictures.Restore(DefaultPictures.FindFolder());
                break;
            case SystemParameters:
                SystemSection.Capture(new UserSettings()).Apply(settings);
                break;
            case Defaults:
                UserSettings.ForgetDataBoundDefaults();
                OperationDefaults.RestoreUserComments();
                break;
        }
    }

    /// <summary>
    /// «ВОССТАНОВИТЬ ОТЧЕТЫ ПО УМОЛЧАНИЮ» (решение пользователя, 21.10.2026): отчёты, поставляемые с программой, – в исходный вид
    /// (тот же файл, что заводит их при первом запуске); прочие отчёты пользователя не трогаются.
    /// </summary>
    [RelayCommand]
    private void RestoreDefaultReports()
    {
        if (!_dialog.Confirm("Вернуть отчеты по умолчанию в исходный вид? Их изменения будут потеряны, прочие отчеты не изменятся.",
                "Отчеты по умолчанию"))
        {
            return;
        }

        var restored = AL.Services.DefaultReports.Restore(AL.Services.DefaultReports.FindFile());
        _dialog.ShowMessage(restored < 0
            ? "Файл отчетов по умолчанию не найден."
            : AL.Services.Lang.F("Отчеты по умолчанию восстановлены: {0}.", restored));
    }

    [RelayCommand]
    private void ClearDatabase()
    {
        var selected = DatabaseSections.Where(row => row.CanClear && row.Clear).ToList();
        if (selected.Count == 0)
        {
            _dialog.ShowMessage("Выберите разделы для очистки.");
            return;
        }

        if (!_dialog.Confirm("Очистить выбранные разделы? Действие необратимо, программа после очистки будет перезагружена.", "Очистка базы"))
            return;

        try
        {
            using (UiBusy.Scope())
            {
                if (selected.Any(row => row.Key == Objects))
                    ClearObjects();
                foreach (var row in selected)
                    ClearSection(row.Key);
                if (!UserSettings.Current.Save())
                    throw new System.IO.IOException("Не удалось сохранить настройки очищенных разделов.");
            }

            _restartAfterClear("База очищена.");
        }
        catch (Exception ex)
        {
            _dialog.ShowError("Не удалось очистить базу.\n" + ex.Message);
        }
    }

    private void ClearObjects()
    {
        _repo.ClearAllData();
        Operators.CurrentId = null;
        Operators.CurrentLogin = string.Empty;
        UserSettings.Current.LastOperatorLogin = string.Empty;

        try { _repo.EnsureSelfSubjectObject(); }
        catch (Exception ex) { DebugLog.Write($"«Я сам» объектом не заведён: {ex.Message}"); }

        DbGuard.ClearJournal(_repo.ResolvedDbPath);
        _repo.AddCurrencyToDictionary(UserSettings.Current.MainCurrency);
        _currencies = null;
        OnPropertyChanged(nameof(Currencies));

        AppState.LastCounterpartyId = null;
        AppState.LastCounterpartyName = string.Empty;
        if (_repo.GetSelfSubject() is { } self)
        {
            AppState.CurrentSubjectId = self.Id;
            if (self.Name.Length > 0)
                AppState.CurrentSubjectName = self.Name;
        }

        DataEvents.RaiseDatabaseCleared();
    }
}
