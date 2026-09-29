using System;
using System.Collections.Generic;
using System.Linq;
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

    public SystemParametersViewModel(IAppState appState, IReferenceRepository repo, IDialogService dialog)
    {
        AppState = appState;
        _repo = repo;
        _dialog = dialog;

        _mainCurrency = UserSettings.Current.MainCurrency ?? string.Empty;
    }


    /// <summary>
    /// НЕСУЩЕСТВУЮЩУЮ ПАПКУ НЕ ПРИНИМАЕМ И НЕ ЗАВОДИМ. Опечатку в пути программа молча
    /// превратила бы в новую папку где-нибудь в стороне, и файлы искались бы потом долго.
    /// Возврат через ПОЛЕ, а не через свойство: присваивание свойству позвало бы обработчик
    /// по второму кругу (тот же приём, что у цены рабочего времени).
    /// </summary>
    private bool AcceptFolder(string? value, out string text)
    {
        text = (value ?? string.Empty).Trim();
        if (Services.DownloadFolder.IsValid(text))
        {
            return true;
        }

        _dialog.ShowMessage($"Папки «{text}» не существует. Укажите существующую папку.");
        return false;
    }

    // «ЦЕНА РАБОЧЕГО ВРЕМЕНИ ЗА ЕДИНИЦУ» ПЕРЕЕХАЛА в первое окно «Остатков и оборотов» (решение
    // пользователя, 16.09.2026): см. BalanceReportSetupViewModel.WorkTimePrice. Хранится там же
    // (UserSettings.WorkTimePrice), очистка базы по-прежнему её сбрасывает.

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
    ///  • курса нет или он НЕОДНОЗНАЧЕН (у объектов одной валюты разные цены) — СМЕНУ
    ///    ЗАПРЕЩАЕМ и говорим, чего не хватает. Пересчёт по выдуманному курсу испортил бы все
    ///    цены разом, а вернуть их было бы уже нечем;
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
                    _dialog.ShowError($"Не удалось переименовать валюту.\n{ex.Message}");
                    return false;
                }
            }

            return false;   // переименовывать отказался — и сменить валюту нельзя (нет курса)
        }

        if (priced.Count == 0)
        {
            _dialog.ShowMessage(
                $"Сменить основную валюту на «{newCurrency}» нельзя: неизвестен курс. "
                + $"Все цены в базе записаны в «{oldCurrency}», и, чтобы выразить их в "
                + $"«{newCurrency}», нужна цена денежного объекта этой валюты. "
                + $"Заведите денежный объект с валютой «{newCurrency}», задайте ему цену "
                + $"(сколько «{oldCurrency}» за единицу) и повторите.");
            return false;
        }

        var rates = priced.Select(x => x.Price).Distinct().ToList();
        if (rates.Count > 1)
        {
            _dialog.ShowMessage(
                $"Сменить основную валюту на «{newCurrency}» нельзя: курс неоднозначен. "
                + $"У денежных объектов этой валюты разные цены – "
                + string.Join(", ", priced.Select(x => $"«{x.Name}» – {x.Price:0.####}"))
                + ". Оставьте цену только у одного из них или сделайте цены равными: "
                + "курс пересчёта должен быть единственным.");
            return false;
        }

        var rate = rates[0];
        if (!_dialog.Confirm(
                $"Для смены валюты необходимо пересчитать «{oldCurrency}» в «{newCurrency}» "
                + "в Справочнике объектов и Архиве цен. Пересчитать? "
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
            + "и в справочнике объектов, и в архиве цен. Курсы прошлых лет в базе не хранятся, "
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
    /// null — программа запущена не из проекта, тогда предложим «Загрузки».
    /// </summary>
    public string? ProjectFolder => _repo.ProjectFolder;

    /// <summary>
    /// Выгрузить рабочую базу в выбранный пользователем файл. Рабочая база лежит в
    /// %LOCALAPPDATA%\AL и пересборкой не затрагивается; выгрузка — способ и просто забрать
    /// её копию, и положить поверх исходной базы проекта (base.accdb рядом с AL.sln), с
    /// которой программа начинает на чистом месте: очистить базу — выгрузить поверх
    /// base.accdb — получить эталон с актуальной схемой и без данных.
    ///
    /// Сам выбор файла делает окно сохранения (оно живёт в разметке окна, как и выгрузка
    /// таблиц) — сюда приходит уже готовый путь.
    /// </summary>
    public void ExportDatabaseTo(string path)
    {
        try
        {
            // КУРСОР ОЖИДАНИЯ: копируется вся база целиком — на заполненной это секунды.
            // Часы снимаются ДО сообщения, иначе повисли бы над модальным окном.
            string saved;
            using (AL.Services.UiBusy.Scope())
            {
                saved = _repo.ExportDatabase(path);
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
        if (!_dialog.Confirm(
                "Заменить рабочую базу базой из файла «" + System.IO.Path.GetFileName(path) + "»? "
                    + "Прежняя база будет переименована и сохранена в той же папке. "
                    + "Программа будет перезапущена.",
                "Импорт базы"))
        {
            return;
        }

        string backup;
        try
        {
            using (AL.Services.UiBusy.Scope())
            {
                backup = _repo.ImportDatabase(path);
            }
        }
        catch (Exception ex)
        {
            _dialog.ShowError("Не удалось импортировать базу.\n" + ex.Message);
            return;
        }

        AL.Services.DebugLog.Write($"база импортирована из «{path}», прежняя сохранена как «{backup}»");

        _dialog.ShowMessage("База импортирована из файла:\n" + path
            + "\n\nПрежняя база сохранена как:\n" + backup
            + "\n\nПрограмма будет перезапущена.");

        (System.Windows.Application.Current as App)?.Restart();
    }

    /// <summary>Вернуть параметры этой страницы к значениям новой базы (см. ClearDatabase).</summary>
    private void ResetSystemParameters()
    {
        var d = new UserSettings();
        AppState.IncludeFutureInReports = d.IncludeFutureInReports;
        AppState.ShowServiceRecords = d.ShowServiceRecords;
        AppState.AutoPrice = d.AutoPrice;
        // Коэффициенты перевода (19.09.2026) – в IAppState не вынесены, как и резерв.
        if (AppState is AL.Services.AppState state)
        {
            state.AutoFactors = d.AutoFactors;
            state.UseFactors = d.UseFactors;
            state.FactorAtPeriodEnd = d.FactorAtPeriodEnd;
        }
        AppState.ShowWorkTime = d.ShowWorkTime;
        AppState.ShowElementaryIcon = d.ShowElementaryIcon;
        AppState.ShowSimpleIcon = d.ShowSimpleIcon;
        AppState.ShowNonPlannedIcon = d.ShowNonPlannedIcon;
        AppState.ShowUserTypeIcon = d.ShowUserTypeIcon;
        AppState.TreeDepth = d.TreeDepth;
        AppState.UseSystemTime = d.UseSystemTime;
        AppState.RenameConflictingObjects = d.RenameConflictingObjects;
        AppState.CreatePacketFields = d.CreatePacketFields;
        AppState.SyncWithCounterparties = d.SyncWithCounterparties;
        AppState.AutoLoadMail = d.AutoLoadMail;
        AppState.WriteOffMethod = d.WriteOffMethod;

        UserSettings.Current.WorkTimePrice = d.WorkTimePrice;

        UserSettings.Current.MainCurrency = d.MainCurrency;
        _mainCurrency = d.MainCurrency ?? string.Empty;
        OnPropertyChanged(nameof(MainCurrency));
    }

    /// <summary>
    /// Очистить все пользовательские данные (объекты, операции, справочник объектов),
    /// оставив только самого пользователя — первую запись справочника субъектов; ей
    /// возвращается начальное имя «Я сам». Действие необратимо; спрашивает подтверждение.
    /// </summary>
    [RelayCommand]
    private void ClearDatabase()
    {
        if (!_dialog.Confirm(
                "Удалить все данные и настройки? Останется только субъект «Я сам» (это вы, под "
                    + "начальным именем) и служебные поля. Действие необратимо.",
                "Очистка базы"))
        {
            return;
        }

        try
        {
            // КУРСОР ОЖИДАНИЯ: чистятся все таблицы данных разом, и на заполненной базе это
            // самая долгая операция во всей программе.
            using (AL.Services.UiBusy.Scope())
            {
                _repo.ClearAllData();
            }

            // МЕНЮ – В НАЧАЛЬНОЕ ПОЛОЖЕНИЕ: пункты, кроме «Добавить», «Удалить» и «Настройки», снова
            // притушены до первого объекта (решение пользователя, 26.09.2026).
            AL.Services.DataEvents.RaiseDatabaseCleared();

            // Часть пользовательских настроек привязана к данным: сохранённые отчёты и
            // настройка «Остатков-оборотов» ссылаются на субъекты и объекты по ID,
            // которых после очистки уже нет. Их сбрасываем, иначе останутся битые
            // ссылки. Собственно предпочтения (размеры окна, ширины столбцов, режимы
            // формы, глубина дерева, галочки, произвольное время) не трогаем — они от
            // данных не зависят.
            //
            // УМОЛЧАНИЯ: свойства фаз и операций при очистке исчезают, а с ними теряют
            // смысл и умолчания по ним. Остаются пользовательские по «Комментарию» — это
            // свойство есть у любой операции. СЛУЖЕБНЫЕ ВОЗВРАЩАЮТСЯ К ПЕРВОНАЧАЛЬНЫМ:
            // их правка пользователя очистку не переживает (см. ForgetDataBoundDefaults) —
            // очищенная база должна выглядеть как только что заведённая.
            UserSettings.Current.SavedReports.Clear();
            UserSettings.Current.LastReportSetup = null;
            UserSettings.ForgetDataBoundDefaults();

            // А ЗАТЕМ — ЗАВОДСКИЕ УМОЛЧАНИЯ «КОММЕНТАРИЯ» ЗАНОВО. Очистка стирает тексты
            // вместе с данными (они могли ссылаться на то, чего больше нет), но комментарий
            // есть у КАЖДОЙ операции, и без него всякая запись выходила безымянной, пока
            // пользователь не проставит семнадцать строк вручную.
            OperationDefaults.RestoreUserComments();

            // ПАРАМЕТРЫ СИСТЕМЫ — К ЗАВОДСКИМ (решение пользователя, 08.09.2026): очищенная база
            // должна выглядеть как только что заведённая, а не помнить чужие галочки. Ставим
            // через состояние программы — так обновляются и окно, и сохранённые настройки.
            ResetSystemParameters();
            UserSettings.Current.Save();

            // ОСНОВНАЯ ВАЛЮТА — СНОВА В СЛОВАРЕ «ВАЛЮТЫ» (решение пользователя, Помощь: после
            // очистки остаётся «значение «рубли» в словаре допсправочника Валюта»). Очистка снесла
            // словари полей, а параметр вернулся к «Рубли» — без этой записи валюта пропала бы из
            // списков до первого захода на эту страницу (см. OnOpened).
            _repo.AddCurrencyToDictionary(UserSettings.Current.MainCurrency);
            _currencies = null;
            OnPropertyChanged(nameof(Currencies));

            // ЗАПОМНЕННЫЙ КОНТРАГЕНТ УДАЛЁН ВМЕСТЕ С ДАННЫМИ: окна «Передать/Получить», «Обменять»
            // и «Одолжить» подставляют его сами и пошли бы к несуществующему субъекту (найдено
            // пользователем: удалённый считался «своим», и обмен требовал выбрать его объекты).
            AppState.LastCounterpartyId = null;
            AppState.LastCounterpartyName = string.Empty;

            // ТЕКУЩИЙ СУБЪЕКТ мог быть контрагентом — его очистка удалила, и указывать на него
            // дальше нельзя: окна отбирали бы объекты несуществующего субъекта, а записи ушли бы
            // с несуществующей ссылкой. Возвращаемся к самому пользователю (первой записи).
            if (_repo.GetSelfSubject() is { } self)
            {
                AppState.CurrentSubjectId = self.Id;
                if (self.Name.Length > 0)
                {
                    AppState.CurrentSubjectName = self.Name;
                }
            }

            _dialog.ShowMessage("База очищена.");

            // Зелёная вспышка на кнопке — ПОСЛЕ сообщения: модальное окно закрыло бы её собой.
            AL.Views.UiFlash.Ok();
        }
        catch (Exception ex)
        {
            _dialog.ShowError("Не удалось очистить базу.\n" + ex.Message);
        }
    }
}
