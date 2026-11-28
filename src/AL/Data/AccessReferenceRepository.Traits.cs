using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// СВОЙСТВА НАЗВАНИЯ В ЭТАЛОНЕ: Фт, Сч, Вщ в «Справочнике объектов» (см. <see cref="ObjectTraits"/>).
/// Здесь: заведение столбцов, чтение, запись при первом воплощении названия, сверка при записи
/// объекта и сброс свойств у названия, оставшегося за одними отменёнными объектами.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>Свойства названия из эталона. Пусто или столбцов нет — «не известен» (0).</summary>
    private static ObjectTraitValues ReadTraits(OleDbConnection conn, OleDbTransaction? tx, int objRef)
    {
        if (objRef <= 0)
        {
            return default;
        }

        // В транзакции – из её памяти (ускорение, 07.10.2026; см. TxMemory): за одно действие эталон читался по многу раз.
        if (TryCachedTraits(tx, objRef, out var cached))
        {
            return cached;
        }

        // Вне транзакции – из памяти области чтения (смотровые окна, открытие окон; см. ReadMemo).
        if (tx is null && TryScopeTraits(objRef, out cached))
        {
            return cached;
        }

        try
        {
            using var cmd = new OleDbCommand(
                $"SELECT {Q(ObjectTraits.Format)}, {Q(ObjectTraits.Structure)}, {Q(ObjectTraits.Matter)} "
                    + $"FROM {Q(ObjectTraits.Table)} WHERE [ID] = ?", conn, tx);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
            using var r = cmd.ExecuteReader();
            if (r.Read())
            {
                var values = new ObjectTraitValues(TraitValue(r[0]), TraitValue(r[1]), TraitValue(r[2]));
                RememberTraits(tx, objRef, values);
                if (tx is null)
                {
                    RememberScopeTraits(objRef, values);
                }

                return values;
            }
        }
        catch
        {
            // столбцов нет — свойства не известны
        }

        return default;
    }

    /// <summary>Прочитать эталоны и названия принимаемых объектов после записи плана справочника.</summary>
    private static Dictionary<int, string> PrefetchAddCatalog(OleDbConnection conn, OleDbTransaction tx, IEnumerable<int> refs)
    {
        var catalogNames = new Dictionary<int, string>();
        foreach (var chunk in refs.Where(id => id > 0).Distinct().Chunk(BatchChunk))
        {
            try
            {
                using var cmd = new OleDbCommand(
                    $"SELECT [ID], [Название], {Q(ObjectTraits.Format)}, {Q(ObjectTraits.Structure)}, {Q(ObjectTraits.Matter)} "
                    + $"FROM {Q(ObjectTraits.Table)} WHERE [ID] IN ({string.Join(", ", chunk)})", conn, tx);
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    var id = Convert.ToInt32(reader[0]);
                    catalogNames[id] = reader[1] is DBNull ? string.Empty : reader[1].ToString() ?? string.Empty;
                    RememberTraits(tx, id, new ObjectTraitValues(TraitValue(reader[2]), TraitValue(reader[3]), TraitValue(reader[4])));
                }
            }
            catch (OleDbException)
            {
                // В старой схеме могут отсутствовать поля эталона. Для пропущенных строк остаются обычные чтения.
            }
        }

        return catalogNames;
    }

    private static int TraitValue(object? v) => v is null or DBNull ? ObjectTraits.Unknown : Convert.ToInt32(v);

    /// <summary>
    /// «СОСТАВНОЙ»/«СЛОЖНЫЙ» НАЗВАНИЯ — ПО ЭТАЛОНУ (снятие чтений из «Объектов», решение
    /// пользователя, 11.09.2026) из УЖЕ ПРОЧИТАННОЙ записи «Справочника объектов»: название и поля
    /// справочника читаются тем же запросом, отдельного обращения к базе не нужно. «Не известен»
    /// читается как «нет».
    /// </summary>
    private static (bool Composite, bool Complex) TraitFlagsOfRecord(System.Data.IDataRecord catalogRecord)
        => (ObjectTraits.IsYes(catalogRecord[ObjectTraits.Structure]),
            ObjectTraits.IsYes(catalogRecord[ObjectTraits.Matter]));

    /// <summary>
    /// ЗАПИСАТЬ В ЭТАЛОН ТО, ЧТО СТАЛО ИЗВЕСТНО. Правится только ноль: известное значение не
    /// меняется никогда (сверка перед записью это уже гарантировала).
    /// </summary>
    private static void StampTraits(OleDbConnection conn, OleDbTransaction tx, int objRef,
        ObjectTraitValues etalon, ObjectTraitValues incoming)
    {
        var set = new List<(string Column, int Value)>();
        if (etalon.Format == ObjectTraits.Unknown && incoming.Format != ObjectTraits.Unknown)
        {
            set.Add((ObjectTraits.Format, incoming.Format));
        }

        if (etalon.Structure == ObjectTraits.Unknown && incoming.Structure != ObjectTraits.Unknown)
        {
            set.Add((ObjectTraits.Structure, incoming.Structure));
        }

        if (etalon.Matter == ObjectTraits.Unknown && incoming.Matter != ObjectTraits.Unknown)
        {
            set.Add((ObjectTraits.Matter, incoming.Matter));
        }

        if (set.Count == 0)
        {
            return;
        }

        var versionBefore = ObjectTraits.Version;
        ObjectTraits.Touch();
        using var cmd = new OleDbCommand(
            $"UPDATE {Q(ObjectTraits.Table)} SET {string.Join(", ", set.Select(s => Q(s.Column) + " = ?"))} WHERE [ID] = ?",
            conn, tx);
        foreach (var s in set)
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = s.Value;
        }

        cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
        cmd.ExecuteNonQuery();

        // Память транзакции: у этого названия теперь записанные свойства, остальные не тронуты.
        int Of(string column, int had) => set.FirstOrDefault(s => s.Column == column) is { Column: not null } hit ? hit.Value : had;
        RememberOwnTraitsWrite(tx, versionBefore, objRef, new ObjectTraitValues(
            Of(ObjectTraits.Format, etalon.Format), Of(ObjectTraits.Structure, etalon.Structure), Of(ObjectTraits.Matter, etalon.Matter)));
    }

    /// <summary>
    /// СВЕРИТЬ ЗАПИСЫВАЕМЫЙ ОБЪЕКТ С ЭТАЛОНОМ И ЗАПИСАТЬ В ЭТАЛОН НОВОЕ. Расхождение с известным
    /// значением — отказ: возвращается перечень свойств эталона, которым объект не соответствует
    /// (для сообщения). Совпало — пустой перечень, а неизвестные значения эталона заполнены.
    /// </summary>
    private static List<string> CheckAndStampTraits(OleDbConnection conn, OleDbTransaction tx, int objRef,
        ObjectTraitValues incoming)
    {
        var etalon = ReadTraits(conn, tx, objRef);
        var differs = new List<string>();

        // Формат сличается, только если он известен у обоих: пустая строка (все показатели
        // нули) формата не имеет и законно рождается рядом с любым тёзкой.
        // Абстрактный эталон и штучная по числам запись совместимы: абстрактный хранится в количестве
        // (решение пользователя, 04.10.2026; см. ObjectTraits.FormatMatches).
        if (etalon.Format != ObjectTraits.Unknown && incoming.Format != ObjectTraits.Unknown
            && !ObjectTraits.FormatMatches(etalon.Format, incoming.Format))
        {
            differs.Add(ObjectTraits.FormatWord(etalon.Format));
        }

        if (etalon.Structure != ObjectTraits.Unknown && incoming.Structure != ObjectTraits.Unknown
            && etalon.Structure != incoming.Structure)
        {
            differs.Add(ObjectTraits.StructureWord(etalon.Structure));
        }

        if (etalon.Matter != ObjectTraits.Unknown && incoming.Matter != ObjectTraits.Unknown
            && etalon.Matter != incoming.Matter)
        {
            differs.Add(ObjectTraits.MatterWord(etalon.Matter));
        }

        if (differs.Count == 0)
        {
            StampTraits(conn, tx, objRef, etalon, incoming);
        }

        return differs;
    }

    private static void ForbidPartialComposite(OleDbConnection conn, OleDbTransaction tx, int objRef, bool composite,
        Amounts source, Amounts taken)
    {
        if (!composite)
        {
            return;
        }

        var whole = source.Value(Measures.Qty);
        var part = taken.Value(Measures.Qty);
        var byCount = whole > 1m && part >= 1m && part < whole;
        // Сопутствующие показатели хранятся с ограниченной точностью: расхождение в пределах округления
        // (одной хранимой доли) — та же доля.
        foreach (var m in Measures.All.Where(m => !m.IsPiece))
        {
            var s = source[m];
            if (byCount && s is > 0m)
            {
                byCount = Math.Abs((taken[m] ?? s.Value) - s.Value * part / whole) <= m.Epsilon + 1e-9m;
            }
        }

        if (byCount)
        {
            return;
        }

        var name = ReadCatalogName(conn, tx, objRef).Trim();
        throw new AutoMergeStructureException(
            $"Составной объект «{name}» при изъятии части разрезать нельзя: изъять можно только часть "
                + "по количеству (целые штуки).");
    }

    /// <summary>Свойства названия из эталона (см. <see cref="ObjectTraits"/>).</summary>
    public ObjectTraitValues GetObjectTraits(int objRef)
    {
        using var conn = OpenConnection();
        return ReadTraits(conn, null, objRef);
    }

    /// <summary>
    /// СБРОСИТЬ СВОЙСТВА НАЗВАНИЯ, ЗА КОТОРЫМ ОСТАЛИСЬ ОДНИ ОТМЕНЁННЫЕ ОБЪЕКТЫ (решение
    /// пользователя, 11.09.2026). «Отменить» объект не стирает, а снимает (дата выбытия и
    /// обратная фаза), и запись справочника остаётся «используемой»: удалить её и завести
    /// название заново было бы нельзя — как раз в главном случае, опечатке при первой записи.
    /// Запись не удаляется (на неё ссылается история отменённой операции), а её свойства
    /// обнуляются: для пользователя это то же «удалить и завести заново».
    ///
    /// true — свойства сброшены; false — под названием есть неотменённые объекты либо объектов
    /// нет вовсе (такую запись справочник удаляет обычным порядком).
    /// </summary>
    public bool ResetObjectTraitsIfOnlyUndone(int objRef, bool checkOnly = false)
    {
        if (objRef <= 0)
        {
            return false;
        }

        using var conn = OpenConnection();

        int Count(string extra)
        {
            using var cmd = new OleDbCommand(
                $"SELECT COUNT(*) FROM [Объекты] WHERE [Объект] = ? {extra}", conn);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
            var v = cmd.ExecuteScalar();
            return v is null or DBNull ? 0 : Convert.ToInt32(v);
        }

        if (Count(string.Empty) == 0 || Count($"AND [ID] NOT IN ({UndoneObjectsSql})") > 0)
        {
            return false;
        }

        // Только проверка – перед вопросом «Удалить?» (решение пользователя, 04.10.2026).
        if (checkOnly)
        {
            return true;
        }

        using (var cmd = new OleDbCommand(
            $"UPDATE {Q(ObjectTraits.Table)} SET {Q(ObjectTraits.Format)} = 0, "
                + $"{Q(ObjectTraits.Structure)} = 0, {Q(ObjectTraits.Matter)} = 0 WHERE [ID] = ?", conn))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
            cmd.ExecuteNonQuery();
        }

        ObjectTraits.Touch();

        return true;
    }
}
