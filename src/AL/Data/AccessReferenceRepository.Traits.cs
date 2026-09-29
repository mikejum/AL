using System;
using System.Collections.Generic;
using System.Data.OleDb;
using System.Linq;

namespace AL.Data;

/// <summary>
/// СВОЙСТВА НАЗВАНИЯ В ЭТАЛОНЕ: Фт, Сч, Вщ в «Справочнике объектов» (см. <see cref="ObjectTraits"/>).
/// Здесь: заведение столбцов, чтение, запись при первом воплощении названия, сверка при записи
/// объекта и сброс свойств у названия, оставшегося за одними отменёнными объектами.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>Столбцы свойств проверены в этом сеансе (проверка — раз за запуск).</summary>
    private bool _traitColumnsChecked;

    /// <summary>
    /// ЗАВЕСТИ СТОЛБЦЫ Фт/Сч/Вщ, ЕСЛИ ИХ НЕТ. Схема живёт в эталоне базы, но рабочие базы,
    /// начатые раньше, этих столбцов не имеют, а без них не работает запись ни одного объекта —
    /// поэтому проверка стоит при первом же открытии соединения (как у таблицы партий).
    /// Пометка ставится ДО проверки: заведение само открывает соединение, и повторный вход сюда
    /// не зацикливается.
    /// </summary>
    private void EnsureObjectTraitColumns()
    {
        if (_traitColumnsChecked)
        {
            return;
        }

        _traitColumnsChecked = true;
        try
        {
            List<string> existing;
            using (var conn = new OleDbConnection(ConnectionString))
            {
                conn.Open();
                existing = ColumnNamesOf(conn, ObjectTraits.Table).ToList();
            }

            if (existing.Count == 0)
            {
                // Справочника нет (база ещё не создана) — проверим при следующем обращении.
                _traitColumnsChecked = false;
                return;
            }

            // ПЕРЕИМЕНОВАНИЕ «Фр» → «Фт» (решение пользователя, 12.09.2026): в старых базах столбец
            // зовётся по-прежнему. Access переименовать столбец запросом не умеет — заводим новый,
            // переносим значения, старый убираем.
            var oldFormat = existing.FirstOrDefault(c => string.Equals(c, "Фр", StringComparison.OrdinalIgnoreCase));
            if (oldFormat != null
                && !existing.Any(c => string.Equals(c, ObjectTraits.Format, StringComparison.OrdinalIgnoreCase)))
            {
                ExecuteDdl($"ALTER TABLE {Q(ObjectTraits.Table)} ADD COLUMN {Q(ObjectTraits.Format)} INTEGER");
                ExecuteDdl($"UPDATE {Q(ObjectTraits.Table)} SET {Q(ObjectTraits.Format)} = {Q(oldFormat)}");
                ExecuteDdl($"ALTER TABLE {Q(ObjectTraits.Table)} DROP COLUMN {Q(oldFormat)}");
                existing.Remove(oldFormat);
                existing.Add(ObjectTraits.Format);
            }

            foreach (var column in ObjectTraits.Columns)
            {
                if (existing.Any(c => string.Equals(c, column, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                try
                {
                    ExecuteDdl($"ALTER TABLE {Q(ObjectTraits.Table)} ADD COLUMN {Q(column)} INTEGER DEFAULT 0");
                }
                catch
                {
                    // Провайдер не принял значение по умолчанию — заводим без него: пустое
                    // значение читается как «не известен» (0).
                    ExecuteDdl($"ALTER TABLE {Q(ObjectTraits.Table)} ADD COLUMN {Q(column)} INTEGER");
                }
            }
        }
        catch
        {
            _traitColumnsChecked = false; // не вышло — попробуем при следующем обращении
        }
    }

    /// <summary>Свойства названия из эталона. Пусто или столбцов нет — «не известен» (0).</summary>
    private static ObjectTraitValues ReadTraits(OleDbConnection conn, OleDbTransaction? tx, int objRef)
    {
        if (objRef <= 0)
        {
            return default;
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
                return new ObjectTraitValues(TraitValue(r[0]), TraitValue(r[1]), TraitValue(r[2]));
            }
        }
        catch
        {
            // столбцов нет — свойства не известны
        }

        return default;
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

        using var cmd = new OleDbCommand(
            $"UPDATE {Q(ObjectTraits.Table)} SET {string.Join(", ", set.Select(s => Q(s.Column) + " = ?"))} WHERE [ID] = ?",
            conn, tx);
        foreach (var s in set)
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = s.Value;
        }

        cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
        cmd.ExecuteNonQuery();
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
        if (etalon.Format != ObjectTraits.Unknown && incoming.Format != ObjectTraits.Unknown
            && etalon.Format != incoming.Format)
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

    /// <summary>
    /// СОСТАВНОЙ ОБЪЕКТ ПРИ ИЗЪЯТИИ ЧАСТИ НЕ РЕЖЕТСЯ (решение пользователя, 11.09.2026).
    ///
    /// Законно одно: изъять часть ПО КОЛИЧЕСТВУ у кучи одинаковых составных объектов — это деление
    /// кучи, каждая штука остаётся собой, и обе половины сохраняют составность. Всё прочее
    /// (часть массы или номинала, штука из одной) — авто-разрезание, а разрезание составного теряет
    /// структуру: остаток под прежним названием стал бы элементарным. Окна запирают у составного
    /// массу и номинал на «Было»; здесь — страховка для всякого пути в обход окна.
    ///
    /// Деление по количеству узнаётся так: штук больше одной, взято от одной до всех без одной, а
    /// масса и номинал взяты в той же доле (у одинаковых штук иначе и быть не может).
    /// </summary>
    private static void ForbidPartialComposite(OleDbConnection conn, OleDbTransaction tx, int objRef, bool composite,
        int? qty, int? takenQty, double? mass, double? takenMass, decimal? sum, decimal? takenSum)
    {
        if (!composite)
        {
            return;
        }

        var whole = qty ?? 0;
        var part = takenQty ?? 0;
        var byCount = whole > 1 && part >= 1 && part < whole
            // Масса хранится с четырьмя знаками: расхождение в пределах округления — та же доля.
            && (mass is not > 0d || Math.Abs((takenMass ?? mass.Value) - mass.Value * part / whole) <= 0.0001 + 1e-9)
            && (sum is not > 0m || Math.Abs((takenSum ?? sum.Value) - sum.Value * part / whole) <= 0.01m);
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
    public bool ResetObjectTraitsIfOnlyUndone(int objRef)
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

        using (var cmd = new OleDbCommand(
            $"UPDATE {Q(ObjectTraits.Table)} SET {Q(ObjectTraits.Format)} = 0, "
                + $"{Q(ObjectTraits.Structure)} = 0, {Q(ObjectTraits.Matter)} = 0 WHERE [ID] = ?", conn))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objRef;
            cmd.ExecuteNonQuery();
        }

        return true;
    }
}
