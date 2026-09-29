using System;
using System.Collections.Generic;
using System.Linq;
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
/// ВЕДЁМ ЗА РУКУ, А НЕ ОТПРАВЛЯЕМ ИСКАТЬ. Открывается не сама таблица допсправочника
/// (записи о новом объекте там ещё нет — её и надо завести), а её ОКНО ДОБАВЛЕНИЯ с уже
/// вписанным названием и курсором на «Валюте». Записал валюту, и если она НЕ основная —
/// следом открывается окно правки записи «Справочника объектов» с курсором на «Цене»: у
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
    private const string CatalogObjects = "Справочник объектов";
    private const string OwnerField = "Название";
    private const string CurrencyField = "Валюта";

    private static IReferenceRepository? _repo;
    private static IDialogService? _dialog;
    private static IShellHost? _shell;
    private static ObjectsRefViewModel? _objects;

    /// <summary>
    /// Названия, о которых говорить не надо: те, что были в базе на момент запуска (не новость),
    /// и те, о которых уже спросили в этом сеансе (второй раз не спрашиваем).
    /// </summary>
    private static readonly HashSet<string> Asked = new(StringComparer.CurrentCultureIgnoreCase);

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
            Asked.Clear();
            foreach (var name in repo.MoneyNamesWithoutCurrency())
            {
                Asked.Add(name);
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
            var fresh = new List<string>();
            foreach (var name in repo.MoneyNamesWithoutCurrency())
            {
                if (Asked.Add(name))
                {
                    fresh.Add(name);
                }
            }

            if (fresh.Count == 0)
            {
                return false;
            }

            // БЕЗ ВОПРОСА — СРАЗУ ОКНО ВАЛЮТЫ (решение пользователя, 23.09.2026; тест 83,
            // MoneyNoticeNoQuestionTests). Прежде спрашивали «Перейти в допсправочник Валюта?»;
            // отказ теперь — «Назад» в самом окне.
            //
            // Названий может оказаться несколько (одна операция способна создать два денежных
            // объекта). Ведём по очереди; отказались записывать — дальше не тащим.
            foreach (var name in fresh)
            {
                if (!SetCurrency(repo, dialog, shell, objects, name))
                {
                    return written;
                }

                written = true;
                CurrencyGeneration++;   // набор валютных названий у экранов устарел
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
    /// Окно записи допсправочника «Валюта» с уже вписанным названием и курсором на валюте:
    /// ДОБАВЛЕНИЕ, если записи ещё нет, и ПРАВКА, если она есть (с пустой валютой). Возвращает
    /// false, если пользователь записывать отказался — цепочку дальше не ведём.
    /// </summary>
    private static bool SetCurrency(IReferenceRepository repo, IDialogService dialog, IShellHost shell,
        ObjectsRefViewModel objects, string name)
    {
        if (repo.FindExtraReference(CatalogObjects, OwnerField) is not { } link)
        {
            dialog.ShowMessage(
                "Допсправочник «Валюта» не заведён. Откройте «Настройка → Объекты» и создайте "
                    + "зависимую ветвь «Валюта» у поля «Название».");
            return false;
        }

        var extra = ReferenceTableViewModel.ForExtra($"Допсправочник: {link.Field}",
            new ReferenceTableOptions
            {
                TableName = link.TableName,
                IdColumn = "ID",
                UniqueColumn = link.Field
            },
            repo, dialog, shell, 2, refNumber: link.Id);
        extra.Load();

        // ЗАПИСЬ МОГЛА УЖЕ БЫТЬ — с ПУСТОЙ валютой: такую наш отбор как раз и считает
        // «валюта не задана». Тогда её надо ПРАВИТЬ, а не заводить заново: добавление уткнулось
        // бы в «Значение уже существует», и выйти из окна было бы нечем — название правке не
        // подлежит (см. ниже), а больше менять нечего.
        // ВЫДЕЛЕНИЕ СНАЧАЛА СБРАСЫВАЕМ. `SelectByUnique`, не найдя записи, выделение НЕ трогает,
        // а `Load()` в режиме формы сам встаёт на первую строку — и «не нашли» превратилось бы
        // в «нашли чужую запись», которую мы затем переименовали бы в наше название.
        extra.SelectedRow = null;
        extra.SelectByUnique(name);
        var existing = Matches(extra.SelectedRow, extra.UniqueColumn, name) ? extra.SelectedRow : null;

        var fields = extra.BuildFields(existing);
        if (fields.Count == 0)
        {
            return false;
        }

        // Название вписываем САМИ и правку его запрещаем: запись заводится ДЛЯ ЭТОГО объекта,
        // и переписав название, пользователь завёл бы валюту кому-то другому.
        var nameField = Field(fields, link.Field);
        if (nameField is null)
        {
            return false;
        }

        nameField.Value = name;
        nameField.IsReadOnly = true;

        // СТОЛБЦА «Валюта» В ДОПСПРАВОЧНИКЕ НЕТ — вести пользователя некуда: он записал бы
        // только название, а валюта так и осталась бы незаданной (и напоминание пришло бы снова).
        var currencyField = Field(fields, CurrencyField);
        if (currencyField is null)
        {
            dialog.ShowMessage(
                $"В допсправочнике «{link.Field}» нет столбца «{CurrencyField}» – задать валюту негде. "
                    + "Заведите этот столбец в справочнике объектов (ветвь «Валюта» у поля «Название»).");
            return false;
        }

        var panel = new TabbedAddPanel(
            shell,
            dialog,
            $"Валюта объекта «{name}»",
            new List<ObjectTab> { new(fields, existing, "Запись № 1") },
            () => extra.BuildFields(null),
            extra.UniqueColumn,
            operationFields: null,
            commit: (data, _) => data[0].Source is { } src
                ? extra.SaveRecord(src, data[0].Fields)
                : extra.SaveRecords(data.Select(d => d.Fields).ToList()),
            singleRecord: true,
            fieldColumnHeader: "Свойства",
            okText: "Сохранить",
            hideTabs: true,
            allowRecordAddRemove: false,
            helpTopic: "Редактирование таблиц справочников",
            confirmDiscard: true,
            focusField: currencyField);

        if (shell.ShowModal(panel) != true)
        {
            return false;   // записывать отказались — возвращаемся в окно операции
        }

        // Валюта ОСНОВНАЯ — цена в основной валюте не нужна (она и есть единица измерения).
        // Сравниваем НОРМАЛИЗОВАННО, как всюду в Системе: «Рос.  рубль» и «Рос. рубль» — одно и
        // то же, и в базу уходит нормализованный вид (см. ConvertFieldValue).
        var currency = TextNorm.Normalize(currencyField.Value);
        var main = TextNorm.Normalize(UserSettings.Current.MainCurrency);
        if (currency.Length == 0
            || string.Equals(currency, main, StringComparison.CurrentCultureIgnoreCase))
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
