using AL.Data;
using AL.Services;
using AL.Views;

namespace AL.ViewModels;

/// <summary>
/// НАПОМИНАНИЕ О РАСЧЁТНОЙ ВАЛЮТЕ. Денежный объект (номинал есть, количества и массы нет) без
/// заданной валюты Система от вещи не отличает: ни стоимость в основной валюте посчитать, ни
/// правила «деньги за вещь» применить. Поэтому, как только появился НОВЫЙ денежный объект,
/// у названия которого валюта не задана, сразу открываем окно, где её задают (без вопроса —
/// решение пользователя, 23.09.2026).
///
/// ПОЧЕМУ ОТДЕЛЬНО, А НЕ В КАЖДОЙ ОПЕРАЦИИ. Денежный объект создаёт не одна операция:
/// «Добавить», «Разрезать», «Разделить», «Изменить», обмен, актуализация плана… Раскладывать
/// одно и то же напоминание по дюжине окон значило бы забыть его в тринадцатом. Здесь оно одно
/// и опирается не на операцию, а на САМУ БАЗУ: читаем названия денежных объектов без валюты и
/// смотрим, не появилось ли среди них такого, о котором мы ещё не говорили.
///
/// ВЕДЁМ ЗА РУКУ, А НЕ ОТПРАВЛЯЕМ ИСКАТЬ. Открывается не сама таблица, а ОКНО ПРАВКИ записи
/// «Справочника объектов» с курсором на «Валюте» (с 05.10.2026 – столбец самого справочника,
/// прежде – окно допсправочника «Названия»). Записал валюту, и если она НЕ основная, а цены
/// нет — следом то же окно с курсором на «Цене»: у
/// неосновной валюты без цены в основной стоимость не посчитать. Отказался записывать —
/// цепочка обрывается, и пользователь возвращается туда, откуда пришёл: в окно операции,
/// которой денежный объект создан.
///
/// СЧЁТ ИДЁТ ПО НАЗВАНИЯМ, а не по объектам: валюта в Системе — свойство названия. Добавив
/// второй объект того же названия, пользователь ничего нового не создал, и спрашивать не о чем.
/// Напоминаем про название ОДИН РАЗ ЗА СЕАНС — и когда окно закрыли «Назад», и когда валюту
/// так и не задали: напоминание рекомендательное, а повторять его при каждой следующей операции
/// было бы навязчиво (валюту всегда можно задать из самого справочника).
/// </summary>
public static class MoneyObjectNotice
{
    private const string CurrencyField = PriceCatalog.Currency;

    private static IReferenceRepository? _repo;
    private static IDialogService? _dialog;
    private static IShellHost? _shell;
    private static ObjectsRefViewModel? _objects;

    /// <summary>
    /// Названия, о которых говорить не надо: те, что были в базе на момент запуска (не новость),
    /// и те, о которых уже спросили в этом сеансе (второй раз не спрашиваем).
    /// </summary>
    private static readonly HashSet<string> Asked = new(StringComparer.CurrentCultureIgnoreCase);

    /// <summary>То же для напоминания о ЦЕНЕ неосновной валюты (06.10.2026): названия, о цене которых говорить не надо.</summary>
    private static readonly HashSet<string> AskedPrice = new(StringComparer.CurrentCultureIgnoreCase);

    /// <summary>Исходный набор снят — напоминание в работе.</summary>
    private static bool _armed;

    /// <summary>Наибольший ID объектов на последней проверке (дешёвый признак «не прибавилось»).</summary>
    private static int _lastMax = -1;

    /// <summary>
    /// ПОКОЛЕНИЕ ВАЛЮТ: растёт всякий раз, когда валюта где-то записана. По нему экраны понимают,
    /// что их набор валютных названий устарел (тип объекта — «денежный» — считается по нему).
    /// Экраны живут весь сеанс, и без такого признака кэш висел бы до закрытия программы.
    /// </summary>
    public static int CurrencyGeneration { get; private set; }

    /// <summary>Валюта записана мимо напоминания (окно обязательной цены, NewNamePriceNotice.Request, 09.10.2026).</summary>
    public static void CurrencyWritten() => CurrencyGeneration++;

    /// <summary>Цена и валюта уже были предложены в форме успешно записанного действия.</summary>
    internal static void HandledInAction(IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            Asked.Add(name);
            AskedPrice.Add(name);
        }
        CurrencyWritten();
    }

    /// <summary>
    /// Завести напоминание при запуске: запомнить службы и снять ИСХОДНЫЙ НАБОР. Всё, что в базе
    /// уже есть, — не новость: об этих названиях не напоминаем, иначе первая же операция сеанса
    /// вывалила бы вопрос про денежные объекты, накопленные за прошлые сеансы.
    ///
    /// ПОЧЕМУ НЕ ОДИН «РУБЕЖ ПО ID». Сначала так и было: помнили наибольший ID объектов и
    /// смотрели, что появилось за ним. Достаточно одной осечки чтения — и напоминание замолкало
    /// НАВСЕГДА И МОЛЧА (именно так оно себя и повело при проверке: сработало один раз и больше
    /// никогда, даже после перезапуска). Теперь ID — только дешёвый быстрый выход, а решает
    /// НАБОР НАЗВАНИЙ: он читается заново каждый раз, и «новое» — это «чего в наборе ещё нет».
    ///
    /// НЕ ПРОЧИТАЛОСЬ (база занята, файл недоступен) — напоминание не выключаем насовсем:
    /// попробуем снять набор на следующей же проверке. Неудачу записываем в журнал: молчаливое
    /// исчезновение напоминания мы уже проходили, и разбирать его было не по чему.
    /// </summary>
    public static void Init(IReferenceRepository repo, IDialogService dialog, IShellHost shell,
        ObjectsRefViewModel objects)
    {
        _repo = repo;
        _dialog = dialog;
        _shell = shell;
        _objects = objects;
        _armed = false;
        Asked.Clear();

        Arm(repo);
    }

    /// <summary>Снять исходный набор названий (и рубеж). false — не прочиталось.</summary>
    private static bool Arm(IReferenceRepository repo)
    {
        try
        {
            // Оба набора одним запросом (07.10.2026).
            var (withoutCurrency, withoutPrice) = repo.MoneyNotices(UserSettings.Current.MainCurrency);
            Asked.Clear();
            foreach (var name in withoutCurrency)
            {
                Asked.Add(name);
            }

            AskedPrice.Clear();
            foreach (var name in withoutPrice)
            {
                AskedPrice.Add(name);
            }

            _lastMax = repo.MaxObjectId();
            _armed = true;
            return true;
        }
        catch (Exception ex)
        {
            DebugLog.Write($"MoneyObjectNotice: не удалось снять исходный набор — {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Проверить после операции. Ничего нового — молчим (обычный случай: один запрос к базе).
    ///
    /// Возвращает true, если валюта (или цена) БЫЛА ЗАПИСАНА: вызывающему надо перечитать свой
    /// список — объект только что стал денежным, а тип строки считается по набору валютных
    /// названий, снятому при построении списка.
    /// </summary>
    public static bool Check()
    {
        if (_repo is not { } repo || _dialog is not { } dialog || _shell is not { } shell
            || _objects is not { } objects)
        {
            return false;
        }

        // Исходный набор при запуске снять не удалось — снимаем сейчас. Всё, что в базе есть на
        // этот момент, считаем не новостью: спрашивать про давние объекты незачем.
        if (!_armed)
        {
            Arm(repo);
            return false;
        }

        var written = false;
        try
        {
            // ДЕШЁВЫЙ БЫСТРЫЙ ВЫХОД: объектов в базе не прибавилось — и новых денежных быть не
            // может. Неудача чтения (−1) быстрым выходом НЕ считается: лучше лишний раз
            // прочитать список, чем молча замолчать.
            var max = repo.MaxObjectId();
            if (max >= 0 && max == _lastMax)
            {
                return false;
            }

            _lastMax = max;

            // Новое — то, чего в наборе ещё нет. Набор читается заново каждый раз, поэтому
            // «пропустить» появление объекта нельзя: даже если проверку почему-то не позвали
            // сразу после операции, она сработает при следующей.
            //
            // ОБА НАБОРА ОДНИМ ЗАПРОСОМ (07.10.2026): набор «без цены» прежде читался после окон валюты, но окно валюты
            // меняет только своё название, а оно уже в AskedPrice – итог тот же.
            var (withoutCurrency, withoutPrice) = repo.MoneyNotices(UserSettings.Current.MainCurrency);
            var fresh = new List<string>();
            foreach (var name in withoutCurrency)
            {
                if (Asked.Add(name))
                {
                    fresh.Add(name);
                }
            }

            // БЕЗ ВОПРОСА — СРАЗУ ОКНО ВАЛЮТЫ (решение пользователя, 23.09.2026; тест 83,
            // MoneyNoticeNoQuestionTests). Прежде спрашивали «Перейти в допсправочник Валюта?»;
            // отказ теперь — «Назад» в самом окне.
            //
            // Названий может оказаться несколько (одна операция способна создать два денежных
            // объекта). Ведём по очереди; отказались записывать — дальше не тащим.
            foreach (var name in fresh)
            {
                AskedPrice.Add(name); // о цене этого названия спросит окно валюты, второй раз не спрашиваем
                if (!SetCurrency(repo, dialog, shell, objects, name))
                {
                    return written;
                }

                written = true;
                CurrencyGeneration++;   // набор валютных названий у экранов устарел
            }

            // ЦЕНА НЕОСНОВНОЙ ВАЛЮТЫ – И ТОГДА, КОГДА ВАЛЮТА УЖЕ ЗАПИСАНА (ошибка пользователя, 06.10.2026): в новом
            // интерфейсе «Добавить» пишет валюту названия сам (выбрана вместе с единицей), окна валюты нет – и цены
            // (курса) никто не спрашивал. Новое название неосновной валюты без цены – окно цены, как после окна валюты.
            foreach (var name in withoutPrice)
            {
                if (AskedPrice.Add(name) && !SetPrice(dialog, shell, objects, name))
                {
                    return written;
                }
            }
        }
        catch (Exception ex)
        {
            // Напоминание — дело необязательное: оно не должно рушить только что выполненную
            // операцию (её вызывающий код нередко обёрнут своим «не удалось…»). Но и молчать
            // в никуда больше не будем: пишем в журнал.
            DebugLog.Write($"MoneyObjectNotice: проверка не удалась — {ex.Message}");
        }

        return written;
    }

    /// <summary>
    /// Окно ПРАВКИ записи «Справочника объектов» с курсором на «Валюте»: «Валюта» – столбец самого
    /// справочника (решение пользователя, 05.10.2026; прежде – окно записи допсправочника
    /// «Названия»). Возвращает false, если пользователь записывать отказался — цепочку дальше не
    /// ведём.
    /// </summary>
    private static bool SetCurrency(IReferenceRepository repo, IDialogService dialog, IShellHost shell,
        ObjectsRefViewModel objects, string name)
    {
        var savedSearch = objects.SearchText;
        objects.SearchText = string.Empty;
        objects.Load();

        // ВЫДЕЛЕНИЕ СНАЧАЛА СБРАСЫВАЕМ. `SelectByUnique`, не найдя записи, выделение НЕ трогает,
        // а `Load()` в режиме формы сам встаёт на первую строку — и «не нашли» превратилось бы
        // в «нашли чужую запись».
        objects.SelectedRow = null;
        objects.SelectByUnique(name);
        if (objects.SelectedRow is not { } row || !Matches(row, objects.UniqueColumn, name))
        {
            objects.SearchText = savedSearch;
            return false;   // записи почему-то нет — задать валюту негде
        }

        var fields = objects.BuildFields(row);
        var currencyField = Field(fields, CurrencyField);
        if (currencyField is null)
        {
            objects.SearchText = savedSearch;
            dialog.ShowMessage($"В «Свойствах объектов» нет поля «{CurrencyField}» – задать валюту негде.");
            return false;
        }

        // Для основной валюты курс равен единице. Подставляем его сразу при выборе;
        // если пользователь уже ввёл цену, сохраняем его значение.
        if (Field(fields, PriceCatalog.Price) is { } mainPrice)
        {
            var mainDefault = false;
            var settingDefault = false;
            mainPrice.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(FieldEntry.Value) && !settingDefault) mainDefault = false;
            };
            void ApplyMainCurrencyDefault()
            {
                var mainCurrency = TextNorm.Normalize(UserSettings.Current.MainCurrency);
                var isMain = string.Equals(TextNorm.Normalize(currencyField.Value), mainCurrency, StringComparison.CurrentCultureIgnoreCase);
                if (isMain && TextNorm.Normalize(mainPrice.Value).Length == 0)
                {
                    settingDefault = true;
                    mainPrice.Value = "1.00";
                    settingDefault = false;
                    mainDefault = true;
                }
                else if (!isMain && mainDefault && TextNorm.Normalize(mainPrice.Value) == "1.00")
                {
                    settingDefault = true;
                    mainPrice.Value = string.Empty;
                    settingDefault = false;
                    mainDefault = false;
                }
            }
            currencyField.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(FieldEntry.Value)) ApplyMainCurrencyDefault();
            };
            ApplyMainCurrencyDefault();
        }

        var panel = new TabbedAddPanel(
            shell,
            dialog,
            $"Валюта объекта «{name}»",
            new List<ObjectTab> { new(fields, row, "Запись № 1") },
            () => objects.BuildFields(null),
            objects.UniqueColumn,
            operationFields: null,
            commit: (data, _) => objects.SaveRecord(data[0].Source, data[0].Fields),
            singleRecord: true,
            fieldColumnHeader: "Свойства",
            okText: "Сохранить",
            hideTabs: true,
            allowRecordAddRemove: false,
            helpTopic: "Редактирование таблиц справочников",
            confirmDiscard: true,
            focusField: currencyField);

        var ok = shell.ShowModal(panel) == true;
        objects.SearchText = savedSearch;
        if (!ok)
        {
            return false;   // записывать отказались — возвращаемся в окно операции
        }

        // Валюта ОСНОВНАЯ — цена в основной валюте не нужна (она и есть единица измерения).
        // Сравниваем НОРМАЛИЗОВАННО, как всюду в Системе: «Рос.  рубль» и «Рос. рубль» — одно и
        // то же, и в базу уходит нормализованный вид (см. ConvertFieldValue).
        var currency = TextNorm.Normalize(currencyField.Value);
        ObjectPictures.AdoptCurrency(name, currency);
        var main = TextNorm.Normalize(UserSettings.Current.MainCurrency);
        if (currency.Length == 0
            || string.Equals(currency, main, StringComparison.CurrentCultureIgnoreCase))
        {
            return true;
        }

        // Цену могли вписать в том же окне – тогда второй раз не спрашиваем.
        var price = Field(fields, PriceCatalog.Price);
        if (price is not null && TextNorm.Normalize(price.Value).Length > 0)
        {
            return true;
        }

        return SetPrice(dialog, shell, objects, name);
    }

    /// <summary>
    /// Окно ПРАВКИ записи «Справочника объектов» с курсором на «Цене»: у неосновной валюты
    /// без цены в основной стоимость не посчитать. Возвращает false, если записывать отказались.
    /// </summary>
    private static bool SetPrice(IDialogService dialog, IShellHost shell,
        ObjectsRefViewModel objects, string name)
    {
        // Справочник один на всю программу: снимаем отбор прошлого захода, иначе нужной записи
        // в таблице может просто не оказаться (тот же приём, что у перехода «посмотреть цену»).
        // Строку поиска ВОЗВРАЩАЕМ: экран под нами живой (это, как правило, «Добавить»), и
        // стирать пользователю набранный отбор мы не вправе.
        var savedSearch = objects.SearchText;
        objects.SearchText = string.Empty;
        objects.Load();

        // Тот же приём, что и с допсправочником: сперва сбросить выделение, иначе «не нашли»
        // обернулось бы правкой чужой записи (см. SetCurrency).
        objects.SelectedRow = null;
        objects.SelectByUnique(name);

        if (objects.SelectedRow is not { } row || !Matches(row, objects.UniqueColumn, name))
        {
            objects.SearchText = savedSearch;
            return true;   // записи почему-то нет — цену задать негде, но и мешать незачем
        }

        var fields = objects.BuildFields(row);
        if (fields.Count == 0)
        {
            return true;
        }

        var priceField = Field(fields, PriceCatalog.Price);

        var panel = new TabbedAddPanel(
            shell,
            dialog,
            $"Цена объекта «{name}» в основной валюте",
            new List<ObjectTab> { new(fields, row, "Запись № 1") },
            () => objects.BuildFields(null),
            objects.UniqueColumn,
            operationFields: null,
            commit: (data, _) => objects.SaveRecord(data[0].Source, data[0].Fields),
            singleRecord: true,
            fieldColumnHeader: "Свойства",
            okText: "Сохранить",
            hideTabs: true,
            allowRecordAddRemove: false,
            helpTopic: "Редактирование таблиц справочников",
            confirmDiscard: true,
            focusField: priceField);

        var ok = shell.ShowModal(panel) == true;
        objects.SearchText = savedSearch;
        return ok;
    }

    private static FieldEntry? Field(IEnumerable<FieldEntry> fields, string name)
        => fields.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Строка — ИМЕННО ТА, что искали (её ключ равен названию). Проверяем отдельно: методы
    /// выбора по ключу, не найдя записи, оставляют прежнее выделение, а править чужую запись
    /// нам нельзя ни в коем случае.
    /// </summary>
    private static bool Matches(System.Data.DataRowView? row, string keyColumn, string name)
    {
        if (row is null || !row.Row.Table.Columns.Contains(keyColumn) || row[keyColumn] is null or DBNull)
        {
            return false;
        }

        return string.Equals((row[keyColumn].ToString() ?? string.Empty).Trim(), name.Trim(),
            StringComparison.CurrentCultureIgnoreCase);
    }
}
