using System;
using System.ComponentModel;
using System.Text.RegularExpressions;

namespace AL.Services;

/// <summary>
/// ЯЗЫК ИНТЕРФЕЙСА. Переключается на ходу, без перезапуска программы.
///
/// КЛЮЧ ПЕРЕВОДА — САМ РУССКИЙ ТЕКСТ. Словарь (<see cref="LangEn"/>) отображает русскую
/// надпись в английскую; русский язык словаря не имеет вовсе — он и есть исходный текст.
/// Сделано так нарочно: программа писалась по-русски, и всякий иной способ (номерные ключи,
/// ресурсные файлы) потребовал бы придумать и расставить полторы тысячи имён, а в коде и
/// разметке вместо читаемой надписи стояло бы «Str_147». Здесь же исходный текст остаётся на
/// виду, а перевод — отдельной таблицей: не нашлось перевода — показывается русское, и это
/// худшее, что может случиться.
///
/// ЧЕГО ЭТО НЕ КАСАЕТСЯ (решение пользователя):
/// • содержимого БАЗЫ — названий объектов и субъектов, полей справочников, значений: они
///   принадлежат пользователю, и переводить их программа не вправе;
/// • комментариев в коде;
/// • ПОМОЩИ — её пользователь ведёт сам.
/// </summary>
public sealed class Lang : INotifyPropertyChanged
{
    /// <summary>Единственный экземпляр — источник привязок в разметке (см. LocExtension).</summary>
    public static Lang Current { get; } = new();

    private static string _code = "ru";

    private Lang()
    {
    }

    /// <summary>Текущий язык: «ru» или «en».</summary>
    public static string Code => _code;

    /// <summary>Английский ли сейчас язык (короткая проверка для кода).</summary>
    public static bool IsEnglish => _code == "en";

    /// <summary>
    /// То же самое, но СВОЙСТВОМ ЭКЗЕМПЛЯРА: на него опираются привязки разметки. Смена
    /// языка поднимает по нему уведомление, и все надписи пересчитываются сами.
    /// </summary>
    public string CodeNow => _code;

    /// <summary>Язык сменился — тем, кто держит надписи в своих свойствах (пункты меню).</summary>
    public static event Action? Changed;

    /// <summary>Прочитать язык из настроек при запуске.</summary>
    public static void Init()
    {
        var saved = (UserSettings.Current.Language ?? "ru").Trim().ToLowerInvariant();
        _code = saved == "en" ? "en" : "ru";
    }

    /// <summary>Сменить язык и запомнить его между сеансами.</summary>
    public static void Set(string? code)
    {
        var next = (code ?? "ru").Trim().ToLowerInvariant() == "en" ? "en" : "ru";
        if (next == _code)
        {
            return;
        }

        _code = next;
        UserSettings.Current.Language = next;
        UserSettings.Current.Save();

        Current.OnPropertyChanged(nameof(CodeNow));
        Changed?.Invoke();
    }

    /// <summary>
    /// ПЕРЕВЕСТИ НАДПИСЬ. Русский язык — вернуть как есть; перевода нет — тоже как есть
    /// (лучше показать русское, чем пустое место или ключ).
    /// </summary>
    public static string T(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || _code == "ru")
        {
            return text ?? string.Empty;
        }

        var key = text.Trim();
        if (LangEn.Map.TryGetValue(key, out var translated))
        {
            return Restore(text, key, translated);
        }

        // НОМЕР ПУНКТА ОТДЕЛЯЕТСЯ ОТ НАДПИСИ. Пункты меню и заголовки окон подписаны
        // «4. Операции», «16. Исправить», «I. Операции с объектами» — номер к языку
        // отношения не имеет, а вот держать в словаре каждую надпись дважды (с номером и
        // без) пришлось бы. Отрезаем номер, переводим остаток, возвращаем номер на место.
        var m = Numbered.Match(key);
        if (m.Success && LangEn.Map.TryGetValue(m.Groups[2].Value, out var tail))
        {
            return Restore(text, key, m.Groups[1].Value + tail);
        }

        // СТОРОНА ФАЗЫ ОТДЕЛЯЕТСЯ ОТ ИМЕНИ ПОЛЯ. Свойства фаз подписаны «Доходы (по приходу)»:
        // имя поля — пользовательское (переводу не подлежит), а пометка стороны — наша. Держать
        // в словаре все имена полей с обеими пометками нельзя: полей у пользователя сколько
        // угодно. Отрезаем пометку, переводим её одну и возвращаем на место.
        var side = Sided.Match(key);
        if (side.Success && LangEn.Map.TryGetValue(side.Groups[2].Value, out var mark))
        {
            var head = side.Groups[1].Value;
            return Restore(text, key, (LangEn.Map.TryGetValue(head, out var hd) ? hd : head) + " " + mark);
        }

        return text;
    }

    /// <summary>
    /// Перевод с подстановкой значений: шаблон переводится ЦЕЛИКОМ (с местами подстановки
    /// «{0}»), и лишь потом в него подставляются значения. Иначе в словаре пришлось бы
    /// хранить готовые фразы с уже вставленными числами и именами.
    /// </summary>
    public static string F(string template, params object?[] args)
        => string.Format(T(template), args);

    /// <summary>
    /// ПЕРЕВЕСТИ ИМЯ ПОЛЯ. Отличается от <see cref="T"/> тем, что берёт перевод ТОЛЬКО у
    /// встроенных полей Системы (см. <see cref="LangEn.Fields"/>): имя, заведённое
    /// пользователем, принадлежит ему и переводу не подлежит, даже если такое слово в словаре
    /// случайно есть («Тип», «Масса», «Словарь»).
    ///
    /// Пометка стороны фазы при этом переводится и у пользовательского поля: «Доходы
    /// (по приходу)» → «Доходы (by income)». Имя — его, пометка — наша.
    /// </summary>
    public static string Field(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || _code == "ru")
        {
            return name ?? string.Empty;
        }

        var key = name.Trim();
        if (LangEn.Fields.Contains(key))
        {
            return T(name);
        }

        var side = Sided.Match(key);
        if (side.Success && LangEn.Map.TryGetValue(side.Groups[2].Value, out var mark))
        {
            var head = side.Groups[1].Value;
            var headText = LangEn.Fields.Contains(head) && LangEn.Map.TryGetValue(head, out var hd) ? hd : head;
            return Restore(name, key, headText + " " + mark);
        }

        return name;
    }

    /// <summary>
    /// ОБРАТНЫЙ ПЕРЕВОД: показанная надпись → русский подлинник.
    ///
    /// ЗАЧЕМ ОН НУЖЕН. Надпись в программе бывает не только надписью, но и ПРИМЕТОЙ: код
    /// узнаёт столбец таблицы по его заголовку («Название», «К», «Рв»), и по этой примете
    /// открывает правку ячейки, прячет столбец контрагента, ставит столбцы свойств за
    /// «Названием». Переведи мы заголовок — и все эти сравнения перестали бы совпадать, а
    /// таблицы в английском сеансе молча перестали бы редактироваться.
    ///
    /// Поэтому код читает заголовок ЧЕРЕЗ ЭТУ ФУНКЦИЮ: она возвращает русский подлинник, и
    /// сравнения остаются такими, как были написаны, — по-русски.
    ///
    /// Разным русским надписям может отвечать один английский перевод («Первая», «Первое»,
    /// «Первый» → «First»); обратно берётся ПЕРВАЯ по порядку словаря. Для примет это
    /// безразлично: там участвуют названия столбцов, а они различны.
    /// </summary>
    public static string? Ru(string? shown)
    {
        if (shown is null)
        {
            return shown;
        }

        // НА ЯЗЫК НЕ СМОТРИМ. Обратный словарь состоит из АНГЛИЙСКИХ надписей, и русская
        // строка проходит через него нетронутой. Смотреть на текущий язык было бы неверно:
        // заголовки, поставленные из кода при построении таблицы, остаются на том языке,
        // который стоял в тот миг, — переключив язык обратно, мы получили бы английский
        // заголовок при русском языке, и примета опять не сошлась бы.
        return Reverse.TryGetValue(shown.Trim(), out var ru) ? ru : shown;
    }

    /// <summary>Английская надпись → русский подлинник (строится один раз из словаря).</summary>
    private static readonly Dictionary<string, string> Reverse = BuildReverse();

    private static Dictionary<string, string> BuildReverse()
    {
        var map = new Dictionary<string, string>(LangEn.Map.Count);
        foreach (var pair in LangEn.Map)
        {
            // Первый по порядку выигрывает: словарь читается сверху вниз, и наверху стоят
            // более общие надписи.
            if (!map.ContainsKey(pair.Value))
            {
                map[pair.Value] = pair.Key;
            }
        }

        return map;
    }

    /// <summary>Номер пункта в начале надписи: «4. …», «16. …», «I. …», «II. …».</summary>
    private static readonly Regex Numbered = new(@"^((?:\d+|[IVX]+)\.\s*)(.+)$", RegexOptions.Compiled);

    /// <summary>Пометка стороны фазы в конце надписи: «Доходы (по приходу)».</summary>
    private static readonly Regex Sided = new(@"^(.+?)\s+(\(по (?:приходу|расходу)\))$", RegexOptions.Compiled);

    /// <summary>Вернуть пробелы, которые были вокруг надписи до обрезки (в разметке они значат отступ).</summary>
    private static string Restore(string original, string key, string translated)
    {
        if (original.Length == key.Length)
        {
            return translated;
        }

        var start = original.IndexOf(key, StringComparison.Ordinal);
        return start < 0
            ? translated
            : original[..start] + translated + original[(start + key.Length)..];
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged(string name)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
