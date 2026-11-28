namespace AL.Data;

/// <summary>
/// ТАБЛИЦА «ПОЛЬЗОВАТЕЛЬСКИЕ ИЗМЕРИТЕЛИ» (решения пользователя, 09.10.2026): величина пользовательского числового поля
/// («Калории» и т. п.) У КАЖДОГО ОБЪЕКТА. Строка – пара «объект × поле». Число переходит по операциям, как масса:
/// делится в той же доле, складывается при сборке и соединении, переходит при передаче. У нового объекта без источника
/// (добавлен, получен от «чужого») – значение поля у его названия × собственная величина объекта; объекту без строки
/// (заведён до 09.10.2026) – то же правило при чтении.
/// ПОЛЕ – КЛЮЧ «таблица.столбец» допсправочника («Доп справочник 7.Калории»): точка в имени поля запрещена, имя таблицы
/// техническое и не меняется; переименование и удаление столбца правят строки (см. RenameColumn/DropColumn).
/// </summary>
public static class UserMeasureLog
{
    public const string Table = "Пользовательские измерители";
    public const string Id = "ID";
    public const string Object = "Объект";
    public const string Field = "Поле";
    public const string Number = "Число";

    /// <summary>Ключ поля: «таблица допсправочника.столбец».</summary>
    public static string KeyOf(string table, string column) => table + "." + column;

    /// <summary>Таблица и столбец по ключу (null – не ключ).</summary>
    public static (string Table, string Column)? Split(string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }

        var dot = key.IndexOf('.');
        return dot <= 0 || dot >= key.Length - 1 ? null : (key[..dot], key[(dot + 1)..]);
    }
}
