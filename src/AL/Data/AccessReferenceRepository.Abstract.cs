using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// АБСТРАКТНЫЙ ФОРМАТ (решение пользователя, 04.10.2026; см. <see cref="ObjectTraits.AbstractFormat"/>):
/// нематериальный актив. Величина – целое количество, формат – только в эталоне названия. Запреты
/// проверяются здесь ОДИН РАЗ на всю операцию – в конце блока, до авто-резервирования (его зовёт
/// всякая операция, кроме «Отменить» и «Исправить»): окна могут промолчать, база – нет.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>
    /// ДЕЙСТВИЯ, В КОТОРЫЕ АБСТРАКТНЫЙ ОБЪЕКТ ВСТУПАЕТ (коды блока) – ПЕРЕЧЕНЬ РАЗРЕШЁННОГО (решение пользователя,
    /// 07.10.2026: у абстрактного действий намного меньше, чем у штучного, – правило записано тем, что можно; новое
    /// действие для него закрыто, пока его сюда не впишут): добавить, разделить, изменить, актуализировать,
    /// передать/получить, обменять, одолжить, удалить, выполнить работу. 0 – блоки без
    /// действия (служебные). «Исправить текст» и «Отменить операцию» сверку не проходят вовсе. Прочие – собрать,
    /// разрезать, разобрать, сплавить, расплавить, разложить, потребить (решение пользователя, 10.10.2026) – запрещены.
    /// </summary>
    private static readonly HashSet<int> AbstractAllowedActions = new() { 0, 1, 4, 9, 10, 11, 12, 13, 14, DoWorkAction, OperationAction.Receive, OperationAction.Borrow };   // + Получить, Взять в долг (12.10.2026)

    /// <summary>
    /// Действия, где абстрактный объект встречается с другими законно: Рв переходит на него и с него
    /// («Выполнить работу» – решение пользователя, 04.10.2026: абстрактный – и предмет,
    /// и орудие труда). «Изменить» (9) проверяет свои правила само – там два названия законны.
    /// </summary>
    private static readonly HashSet<int> AbstractContactActions = new() { 9, DoWorkAction };

    /// <summary>
    /// СВЕРКА БЛОКА: абстрактный объект не вступает в запрещённые действия и в одной операции бывает
    /// только с одноимёнными объектами (обе фазы, все операции блока, и служебные тоже). Нарушение –
    /// отказ <see cref="AutoMergeStructureException"/> (текст доходит до пользователя как написан),
    /// транзакция откатывается вызывающим.
    /// </summary>
    private static void GuardAbstractOfBlock(OleDbConnection conn, OleDbTransaction tx, int blockId)
    {
        if (blockId <= 0)
        {
            return;
        }

        int action;
        using (var cmd = new OleDbCommand("SELECT [Действие] FROM [Операционные блоки] WHERE [ID] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = blockId;
            var v = cmd.ExecuteScalar();
            action = v is null or DBNull ? 0 : Convert.ToInt32(v);
        }

        if (AbstractContactActions.Contains(action))
        {
            return;
        }

        var names = new Dictionary<int, (string Name, bool Abstract)>();
        using (var cmd = new OleDbCommand(
            "SELECT o.[Объект], so.[Название], so.[" + ObjectTraits.Format + "] "
            + "FROM ((([Группы] AS g INNER JOIN [Фаза] AS ph ON g.[Фаза] = ph.[ID]) "
            + "INNER JOIN [Операции] AS op ON ph.[Операция] = op.[ID]) "
            + "INNER JOIN [Объекты] AS o ON g.[Объект] = o.[ID]) "
            + "INNER JOIN [" + ObjectTraits.Table + "] AS so ON o.[Объект] = so.[ID] "
            + "WHERE op.[Блок] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = blockId;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r[0] is null or DBNull)
                {
                    continue;
                }

                var objRef = Convert.ToInt32(r[0]);
                var name = r[1] is null or DBNull ? string.Empty : (r[1].ToString() ?? string.Empty).Trim();
                var isAbstract = r[2] is not (null or DBNull) && ObjectTraits.IsAbstract(Convert.ToInt32(r[2]));
                names[objRef] = (name, isAbstract);
            }
        }

        var abstractOnes = names.Values.Where(n => n.Abstract).ToList();
        if (abstractOnes.Count == 0)
        {
            return;
        }

        var first = abstractOnes[0];

        if (!AbstractAllowedActions.Contains(action))
        {
            throw new AutoMergeStructureException(
                $"Абстрактный объект «{first.Name}» в действии «{OperationAction.NameOf(action)}» не участвует.");
        }

        // «Разделить» (4): части абстрактного под новыми названиями – тоже абстрактные (см. SplitObjectElementary).
        if (names.Count > 1 && !(action == 4 && names.Values.All(n => n.Abstract)))
        {
            throw new AutoMergeStructureException(
                $"Абстрактный объект «{first.Name}» участвует в операции только с одноимёнными объектами.");
        }
    }

    /// <inheritdoc />
    public IReadOnlyCollection<string> GetAbstractNames() => NamesOfFormat(ObjectTraits.AbstractFormat);

    /// <inheritdoc />
    public IReadOnlyCollection<string> GetSubjectNames() => NamesOfFormat(ObjectTraits.SubjectFormat);

    private IReadOnlyCollection<string> NamesOfFormat(int format)
    {
        var names = new List<string>();
        try
        {
            using var conn = OpenConnection();
            using var cmd = new OleDbCommand(
                $"SELECT [Название] FROM [{ObjectTraits.Table}] WHERE [{ObjectTraits.Format}] = {format}", conn);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r[0] is not (null or DBNull) && TextNorm.Normalize(r[0].ToString()) is { Length: > 0 } n)
                {
                    names.Add(n);
                }
            }
        }
        catch
        {
            // не прочиталось – значки абстрактных покажутся штучными, запреты всё равно сверит база
        }

        return names;
    }

    /// <summary>Абстрактное ли название (по эталону).</summary>
    private static bool IsAbstractRef(OleDbConnection conn, OleDbTransaction? tx, int objRef)
        => objRef > 0 && ObjectTraits.IsAbstract(ReadTraits(conn, tx, objRef).Format);

    /// <summary>
    /// «ИЗМЕНИТЬ» И АБСТРАКТНЫЙ ФОРМАТ (решение пользователя, 04.10.2026): абстрактный – только вместе
    /// с одноимёнными; меняется лишь величина и название, причём новое название – несуществующее
    /// (нет в «Свойствах объектов» либо его свойства ещё не известны); формат не меняется ни из
    /// абстрактного, ни в абстрактный. Зовётся до записи – по исходным и желаемым названиям.
    /// </summary>
    /// <returns>Номера пунктов, чьё новое название надо объявить абстрактным до записи.</returns>
    private HashSet<int> CheckAbstractModify(OleDbConnection conn, OleDbTransaction tx,
        IReadOnlyList<(int Index, int SourceRef, string SourceName, string? NewName, int ChosenFormat)> items,
        IReadOnlyCollection<string>? createdNames)
    {
        var stamp = new HashSet<int>();
        var sourceAbstract = items.Select(i => IsAbstractRef(conn, tx, i.SourceRef)).ToList();
        if (sourceAbstract.Any(a => a) && items.Select(i => i.SourceRef).Distinct().Count() > 1)
        {
            var name = items[sourceAbstract.IndexOf(true)].SourceName.Trim();
            throw new AutoMergeStructureException(
                $"Абстрактный объект «{name}» участвует в операции только с одноимёнными объектами.");
        }

        for (var k = 0; k < items.Count; k++)
        {
            var it = items[k];
            var newName = string.IsNullOrWhiteSpace(it.NewName) ? null : TextNorm.Normalize(it.NewName);
            var renamed = newName is not null
                          && !string.Equals(newName, TextNorm.Normalize(it.SourceName), StringComparison.CurrentCultureIgnoreCase);
            var targetRef = renamed ? FindCatalogRefByName(conn, tx, newName!) : null;
            var target = targetRef is int tr ? ReadTraits(conn, tx, tr) : default;

            if (sourceAbstract[k])
            {
                if (!renamed)
                {
                    continue;
                }

                // «Несуществующее» – не заведённое либо заведённое этим же окном, либо без единого свойства.
                var createdNow = createdNames?.Any(c => string.Equals(TextNorm.Normalize(c), newName,
                    StringComparison.CurrentCultureIgnoreCase)) == true;
                if (targetRef is not null && !createdNow && !target.IsEmpty)
                {
                    throw new AutoMergeStructureException(
                        $"Абстрактный объект «{it.SourceName.Trim()}» можно переименовать только в несуществующий объект: "
                        + $"«{newName}» уже есть в «Свойствах объектов».");
                }

                if (it.ChosenFormat != ObjectTraits.Unknown && !ObjectTraits.IsAbstract(it.ChosenFormat)
                    || target.Format != ObjectTraits.Unknown && !ObjectTraits.IsAbstract(target.Format))
                {
                    throw new AutoMergeStructureException(
                        $"Абстрактный объект «{it.SourceName.Trim()}» нельзя перевести в другой формат.");
                }

                stamp.Add(it.Index);
                continue;
            }

            if (ObjectTraits.IsAbstract(it.ChosenFormat) || (renamed && ObjectTraits.IsAbstract(target.Format)))
            {
                throw new AutoMergeStructureException(
                    $"Объект «{it.SourceName.Trim()}» нельзя сделать абстрактным: перевод в абстрактный формат запрещён.");
            }
        }

        return stamp;
    }

    /// <summary>Объявить название абстрактным (элементарным, простым) – только там, где эталон его формата не знает.</summary>
    private static void StampAbstract(OleDbConnection conn, OleDbTransaction tx, int objRef)
    {
        var etalon = ReadTraits(conn, tx, objRef);
        StampTraits(conn, tx, objRef, etalon, new ObjectTraitValues(ObjectTraits.AbstractFormat, 1, 1));
    }
}
