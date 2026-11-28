using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// «ИЗМЕНИТЬ» МЕНЯЕТ ВЕЛИЧИНУ НЕ ПЕРЕЗАПИСЬЮ, А УДАЛЕНИЕМ И ДОБАВЛЕНИЕМ (решение пользователя,
/// 11.09.2026). Количество, масса и номинал говорят, СКОЛЬКО вещи, а не какая она: меньше —
/// излишек отделяется (партии по методу выбытия) и удаляется, затем меняются свойства; больше —
/// сперва меняются свойства, затем недостающее добавляется с новыми свойствами и авто-соединяется
/// с изменённым в один объект. Всё в блоке «Изменить», и «Отменить» снимает цепочку разом.
/// ТОЛЬКО ПРИ ПРЕЖНЕМ НАЗВАНИИ (решение пользователя, 22.10.2026): с новым названием изменение величины – превращение (два стула →
/// один «Мебельный набор»), без удаления и добавления – см. ModifyObjects.
/// ТРУДОВОЕ ВРЕМЯ (решение пользователя, 10.10.2026): излишек уносит свою долю Труд (по величине – некомпенсируемое
/// выбытие вместе с ним), добавка приходит без труда (увеличение величины Труд не прибавляет).
///
/// ЭТАП 3 «НОВЫХ ИЗМЕРИТЕЛЕЙ» (27.09.2026): разница считается в ЛЮБОМ измерителе перечня
/// (<see cref="Measures.All"/>), излишек, остаток и недостающее ходят величинами
/// <see cref="Amounts"/>; прежние тройки (количество, масса, номинал) оставлены тонкими обёртками —
/// главный файл переводится отдельно.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>
    /// РАЗНИЦА ВЕЛИЧИНЫ В ОДНОМ ИЗМЕРИТЕЛЕ: станет минус было. <see cref="Unit"/> — сам измеритель,
    /// <see cref="Diff"/> — разница в его единицах (в хранимой точности).
    ///
    /// <see cref="Measure"/> и <see cref="MeasureCode"/> — КОД измерителя (0 количество, 1 масса,
    /// 2 номинал, дальше по перечню): главный файл сравнивает <c>c.Measure == 0/1/2</c> и читает
    /// <see cref="Qty"/>/<see cref="Mass"/>/<see cref="Sum"/> — разница в соответствующем
    /// измерителе либо 0 (этап 3, 27.09.2026; главный файл правится параллельно, поэтому прежние
    /// имена и типы сохранены, а типизированный измеритель назван <see cref="Unit"/>).
    /// </summary>
    private readonly record struct AmountChange(Measure Unit, decimal Diff)
    {
        /// <summary>Код измерителя (прежнее поле; то же, что <see cref="MeasureCode"/>).</summary>
        public int Measure => Unit.Code;

        /// <summary>Разница в массе — либо 0, если измеритель другой.</summary>
        public double Mass => Unit == Measures.Mass ? (double)Diff : 0d;

        /// <summary>Разница в номинале — либо 0, если измеритель другой.</summary>
        public decimal Sum => Unit == Measures.Sum ? Diff : 0m;

        public int Sign => Math.Sign(Diff);
    }

    /// <summary>То же по величинам всех измерителей (этап 3, 27.09.2026).</summary>
    private static AmountChange? AmountChangeOf(Amounts old, Amounts now)
    {
        if (old.AnyNegative || now.AnyNegative)
        {
            return null;
        }

        var measure = AmountMeasureOf(old);
        if (measure is null || measure != AmountMeasureOf(now))
        {
            return null;
        }

        // В единицах хранимой точности: целые штуки, 4 знака массы, 2 знака номинала.
        var diff = (measure.Units(now[measure]) - measure.Units(old[measure])) * measure.Epsilon;
        return new AmountChange(measure, diff);
    }

    /// <summary>Измеритель — как у партий (см. MeasureAndValue): нештучные по порядку, иначе количество; пусто — null.</summary>
    private static Measure? AmountMeasureOf(Amounts a)
        => Measures.All.FirstOrDefault(m => !m.IsPiece && m.Units(a[m]) > 0)
           ?? (a.Value(Measures.Qty) > 0m ? Measures.Qty : null);

    /// <summary>
    /// ИЗЛИШЕК УДАЛЯЕТСЯ: объект делится служебным «Разделить»/«Разрезать» на излишек и остаток
    /// (партии излишка — по методу выбытия), излишек уходит служебным «Удалить». Труд делится между ними по величине
    /// (решение пользователя, 10.10.2026; прежде остаток получал всё): доля излишка выбывает с ним. Возвращает номер
    /// остатка и его Труд — дальше изменяется он.
    /// Величины половин — по всем измерителям (этап 3, 27.09.2026).
    /// </summary>
    private (int Id, Labor Work) AutoRemoveExcess(OleDbConnection conn, OleDbTransaction tx, int blockId, int objectId,
        int subj, int objRef, bool composite, bool complex, bool planned, DateTime created, int? contra,
        bool piece, Labor work, Amounts excess, Amounts rest, DateTime at)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";

        var splitNum = SplitOpNumber(piece);
        var splitOpId = InsertTx(conn, tx, TblOperations,
            ("Блок", OleDbType.Integer, blockId),
            ("Номер операции", OleDbType.Integer, splitNum),
            ("Создание", OleDbType.Integer, 1),
            ("Плановая", OleDbType.Boolean, planned),
            ("Комментарий", OleDbType.LongVarWChar,
                AL.Services.OperationDefaults.ForService(splitNum, "Разделение при изъятии", SplitOpFallback(splitNum))));

        var splitExpense = InsertTx(conn, tx, TblPhase,
            ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, true));
        InsertRowTx(conn, tx, TblRecords,
            ("Фаза", OleDbType.Integer, splitExpense), ("Объект", OleDbType.Integer, objectId));
        SetDeparted(conn, tx, TblObjects, objectId, at);

        var splitIncome = InsertTx(conn, tx, TblPhase,
            ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, false));

        int Half(Amounts amount, Labor halfWork)
        {
            var id = InsertTx(conn, tx, TblObjects, ObjectFields(amount,
                ("Субъект", OleDbType.Integer, subj),
                ("Объект", OleDbType.Integer, objRef),
                ("Дата создания", OleDbType.DBTimeStamp, created),
                (WorkTimeRule.Column, OleDbType.Double, halfWork),
                ("Составной", OleDbType.Boolean, composite),
                ("Сложный", OleDbType.Boolean, complex),
                ("Плановый", OleDbType.Boolean, planned),
                ("Контрагент", OleDbType.Integer, contra)));
            InsertRowTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, id));
            return id;
        }

        var shares = SplitWork(work, new[] { excess.WorkWeight, rest.WorkWeight });
        var excessId = Half(excess, shares[0]);
        var restId = Half(rest, shares[1]);

        // Излишек берёт партии по методу выбытия (ФИФО/ЛИФО), остаток — прочие.
        TakeLots(conn, tx, objectId, excessId, restId, at);

        var deleteOpId = InsertTx(conn, tx, TblOperations,
            ("Блок", OleDbType.Integer, blockId),
            ("Номер операции", OleDbType.Integer, 14),
            ("Создание", OleDbType.Integer, 1),
            ("Плановая", OleDbType.Boolean, planned),
            ("Комментарий", OleDbType.LongVarWChar,
                AL.Services.OperationDefaults.ForService(14, "Авто-удаление при изменении", "[Излишек удалён]")));
        var deleteExpense = InsertTx(conn, tx, TblPhase,
            ("Операция", OleDbType.Integer, deleteOpId), ("Расход", OleDbType.Boolean, true));
        InsertRowTx(conn, tx, TblRecords,
            ("Фаза", OleDbType.Integer, deleteExpense), ("Объект", OleDbType.Integer, excessId));
        SetDeparted(conn, tx, TblObjects, excessId, at);

        return (restId, shares[1]);
    }

    /// <summary>
    /// НЕДОСТАЮЩЕЕ ДОБАВЛЯЕТСЯ: служебное «Добавить» заводит объект со свойствами изменённого
    /// (<paramref name="sampleId"/>: название, срок, контрагент, структура, разряд) и величиной
    /// <paramref name="missing"/> (по всем измерителям), без труда. С изменённым его соединяет ОБЩЕЕ
    /// авто-соединение: свойства у них совпадают, у обязательств — и контрагент, и срок (решение
    /// пользователя, 11.09.2026). Образец может уже выбыть (соединился с тёзкой) — свойства читаются
    /// всё равно. Возвращает номер добавки.
    /// </summary>
    private int AutoAddMissing(OleDbConnection conn, OleDbTransaction tx, int blockId, int sampleId,
        Amounts missing, DateTime at)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";

        int subj, objRef;
        int? contra;
        bool composite, complex, planned;
        DateTime created;
        using (var cmd = new OleDbCommand(
            $"SELECT [Субъект], [Объект], [Дата создания], {ObjectTraits.CompositeOfObjectSql()}, " +
            $"{ObjectTraits.ComplexOfObjectSql()}, [Плановый], [Контрагент] " +
            $"FROM {Q(TblObjects)} WHERE [ID] = ?", conn, tx))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = sampleId;
            using var r = cmd.ExecuteReader();
            if (!r.Read())
            {
                throw new InvalidOperationException("Изменённый объект не найден.");
            }

            subj = r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]);
            objRef = r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]);
            created = r["Дата создания"] is null or DBNull ? at : Convert.ToDateTime(r["Дата создания"]);
            composite = r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]);
            complex = r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]);
            planned = r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]);
            contra = ToIntOrNull(r["Контрагент"]);
        }

        var addOpId = InsertTx(conn, tx, TblOperations,
            ("Блок", OleDbType.Integer, blockId),
            ("Номер операции", OleDbType.Integer, 1),
            ("Создание", OleDbType.Integer, 1),
            ("Плановая", OleDbType.Boolean, planned),
            ("Комментарий", OleDbType.LongVarWChar,
                AL.Services.OperationDefaults.ForService(1, "Авто-добавление при изменении", "[Недостающее добавлено]")));
        var addIncome = InsertTx(conn, tx, TblPhase,
            ("Операция", OleDbType.Integer, addOpId), ("Расход", OleDbType.Boolean, false));

        var addedId = InsertTx(conn, tx, TblObjects, ObjectFields(missing,
            ("Субъект", OleDbType.Integer, subj),
            ("Объект", OleDbType.Integer, objRef),
            // У ПЛАНОВОГО «Дата создания» — СРОК: добавка получает срок изменённого.
            ("Дата создания", OleDbType.DBTimeStamp, created),
            (WorkTimeRule.Column, OleDbType.Double, 0d),
            ("Составной", OleDbType.Boolean, composite),
            ("Сложный", OleDbType.Boolean, complex),
            ("Плановый", OleDbType.Boolean, planned),
            ("Контрагент", OleDbType.Integer, contra)));
        InsertRowTx(conn, tx, TblRecords,
            ("Фаза", OleDbType.Integer, addIncome), ("Объект", OleDbType.Integer, addedId));

        return addedId;
    }
}
