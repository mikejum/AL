namespace AL.Services;

/// <summary>
/// ПОРЯДОК СПИСКА – ПОЛЬЗОВАТЕЛЯ (решение пользователя, 23.10.2026; образец – первое окно «4. Трассировка»): «Выше»/«Ниже» и перетаскивание
/// строк первых окон «Остатков и оборотов» и «Форм». Порядок – сам список в настройках; запись настроек – у зовущего.
/// </summary>
public static class UserOrder
{
    /// <summary>Переставить <paramref name="item"/> на <paramref name="delta"/> мест; false – двигать некуда.</summary>
    public static bool Move<T>(List<T>? list, T item, int delta) where T : class
    {
        var from = list?.IndexOf(item) ?? -1;
        var to = from + delta;
        if (list is null || from < 0 || to < 0 || to >= list.Count)
        {
            return false;
        }

        list.RemoveAt(from);
        list.Insert(to, item);
        return true;
    }

    /// <summary>Перетаскивание: <paramref name="item"/> встаёт на место <paramref name="target"/> (вниз – за ним, вверх – перед ним).</summary>
    public static bool MoveTo<T>(List<T>? list, T item, T target) where T : class
    {
        var from = list?.IndexOf(item) ?? -1;
        var to = list?.IndexOf(target) ?? -1;
        if (list is null || from < 0 || to < 0 || from == to)
        {
            return false;
        }

        list.RemoveAt(from);
        list.Insert(to, item);
        return true;
    }

    /// <summary>Заменить элемент с тем же ключом на его месте; нового – в конец (пересохранение не двигает строку).</summary>
    public static void Replace<T>(List<T> list, T item, Func<T, bool> same)
    {
        var at = list.FindIndex(x => same(x));
        list.RemoveAll(x => same(x));
        list.Insert(at >= 0 ? Math.Min(at, list.Count) : list.Count, item);
    }
}
