using System;
using System.Data.OleDb;

namespace AL.Data;

/// <summary>
/// «ИЗМЕНИТЬ» МЕНЯЕТ ВЕЛИЧИНУ НЕ ПЕРЕЗАПИСЬЮ, А УДАЛЕНИЕМ И ДОБАВЛЕНИЕМ (решение пользователя,
/// 11.09.2026). Количество, масса и номинал говорят, СКОЛЬКО вещи, а не какая она: меньше —
/// излишек отделяется (партии по методу выбытия) и удаляется, затем меняются свойства; больше —
/// сперва меняются свойства, затем недостающее добавляется с новыми свойствами и авто-соединяется
/// с изменённым в один объект. Всё в блоке «Изменить», и «Отменить» снимает цепочку разом.
/// Рабочее время сохраняется: излишек уходит и добавка приходит без труда.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>Разница величины в ОДНОМ измерителе (0 — количество, 1 — масса, 2 — номинал): станет минус было.</summary>
    private readonly record struct AmountChange(int Measure, int Qty, double Mass, decimal Sum)
    {
        public int Sign => Measure switch { 0 => Math.Sign(Qty), 1 => Math.Sign(Mass), _ => Math.Sign(Sum) };
    }

    /// <summary>
    /// Изменение величины — или null, если сравнивать нечего: сменился формат (штучный ↔ весовой,
    /// это уже другая вещь) либо объект отрицательный (плановое выбытие правится иначе).
    /// </summary>
    private static AmountChange? AmountChangeOf(int? oldQty, double? oldMass, decimal? oldSum,
        int? newQty, double? newMass, decimal? newSum)
    {
        if ((oldQty ?? 0) < 0 || (oldMass ?? 0d) < 0d || (oldSum ?? 0m) < 0m
            || (newQty ?? 0) < 0 || (newMass ?? 0d) < 0d || (newSum ?? 0m) < 0m)
        {
            return null;
        }

        var measure = AmountMeasureOf(oldQty, oldMass, oldSum);
        if (measure is null || measure != AmountMeasureOf(newQty, newMass, newSum))
        {
            return null;
        }

        return measure switch
        {
            0 => new AmountChange(0, (newQty ?? 0) - (oldQty ?? 0), 0d, 0m),
            // В единицах хранимой точности: 4 знака массы, 2 знака номинала.
            1 => new AmountChange(1, 0, (MassUnits(newMass) - MassUnits(oldMass)) / 10000d, 0m),
            _ => new AmountChange(2, 0, 0d,
                decimal.Round(newSum ?? 0m, 2, MidpointRounding.AwayFromZero)
                - decimal.Round(oldSum ?? 0m, 2, MidpointRounding.AwayFromZero))
        };
    }

    /// <summary>Измеритель — как у партий (см. MeasureAndValue): масса, номинал, иначе количество.</summary>
    private static int? AmountMeasureOf(int? qty, double? mass, decimal? sum)
        => MassUnits(mass) > 0 ? 1 : (sum ?? 0m) > 0m ? 2 : (qty ?? 0) > 0 ? 0 : null;

    /// <summary>
    /// ИЗЛИШЕК УДАЛЯЕТСЯ: объект делится служебным «Разделить»/«Разрезать» на излишек и остаток
    /// (партии излишка — по методу выбытия), излишек уходит служебным «Удалить». Остаток получает
    /// всё рабочее время объекта. Возвращает номер остатка — дальше изменяется он.
    /// </summary>
    private int AutoRemoveExcess(OleDbConnection conn, OleDbTransaction tx, int blockId, int objectId,
        int subj, int objRef, bool composite, bool complex, bool planned, DateTime created, int? contra,
        bool piece, double work, (int? Qty, double? Mass, decimal? Sum) excess,
        (int? Qty, double? Mass, decimal? Sum) rest, DateTime at)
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
        InsertTx(conn, tx, TblRecords,
            ("Фаза", OleDbType.Integer, splitExpense), ("Объект", OleDbType.Integer, objectId));
        SetDeparted(conn, tx, TblObjects, objectId, at);

        var splitIncome = InsertTx(conn, tx, TblPhase,
            ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, false));

        int Half((int? Qty, double? Mass, decimal? Sum) amount, double halfWork)
        {
            var id = InsertTx(conn, tx, TblObjects,
                ("Субъект", OleDbType.Integer, subj),
                ("Объект", OleDbType.Integer, objRef),
                ("Дата создания", OleDbType.DBTimeStamp, created),
                ("Количество", OleDbType.Integer, amount.Qty),
                ("Масса", OleDbType.Double, RoundMass(amount.Mass)),
                ("Сумма", OleDbType.Currency, amount.Sum),
                (WorkTimeRule.Column, OleDbType.Double, halfWork),
                ("Составной", OleDbType.Boolean, composite),
                ("Сложный", OleDbType.Boolean, complex),
                ("Плановый", OleDbType.Boolean, planned),
                ("Контрагент", OleDbType.Integer, contra));
            InsertTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, id));
            return id;
        }

        var excessId = Half(excess, 0d);
        var restId = Half(rest, WorkTimeRule.Round(work) ?? 0d);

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
        InsertTx(conn, tx, TblRecords,
            ("Фаза", OleDbType.Integer, deleteExpense), ("Объект", OleDbType.Integer, excessId));
        SetDeparted(conn, tx, TblObjects, excessId, at);

        return restId;
    }

    /// <summary>
    /// НЕДОСТАЮЩЕЕ ДОБАВЛЯЕТСЯ: служебное «Добавить» заводит объект со свойствами изменённого
    /// (<paramref name="sampleId"/>: название, срок, контрагент, структура, разряд) и величиной
    /// <paramref name="missing"/>, без труда. С изменённым его соединяет ОБЩЕЕ авто-соединение:
    /// свойства у них совпадают, у обязательств — и контрагент, и срок (решение пользователя,
    /// 11.09.2026). Образец может уже выбыть (соединился с тёзкой) — свойства читаются всё равно.
    /// Возвращает номер добавки.
    /// </summary>
    private int AutoAddMissing(OleDbConnection conn, OleDbTransaction tx, int blockId, int sampleId,
        (int? Qty, double? Mass, decimal? Sum) missing, DateTime at)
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

        var addedId = InsertTx(conn, tx, TblObjects,
            ("Субъект", OleDbType.Integer, subj),
            ("Объект", OleDbType.Integer, objRef),
            // У ПЛАНОВОГО «Дата создания» — СРОК: добавка получает срок изменённого.
            ("Дата создания", OleDbType.DBTimeStamp, created),
            ("Количество", OleDbType.Integer, missing.Qty),
            ("Масса", OleDbType.Double, RoundMass(missing.Mass)),
            ("Сумма", OleDbType.Currency, missing.Sum),
            (WorkTimeRule.Column, OleDbType.Double, 0d),
            ("Составной", OleDbType.Boolean, composite),
            ("Сложный", OleDbType.Boolean, complex),
            ("Плановый", OleDbType.Boolean, planned),
            ("Контрагент", OleDbType.Integer, contra));
        InsertTx(conn, tx, TblRecords,
            ("Фаза", OleDbType.Integer, addIncome), ("Объект", OleDbType.Integer, addedId));

        return addedId;
    }
}
