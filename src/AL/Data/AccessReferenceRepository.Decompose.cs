using System;
using System.Collections.Generic;
using System.Data;
using System.Data.OleDb;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using AL.Services;

namespace AL.Data;

/// <summary>
/// РАЗЛОЖЕНИЕ, РАСПЛАВЛЕНИЕ И СПЛАВЛЕНИЕ.
///
/// Часть общего класса доступа к базе: файл AccessReferenceRepository.cs разросся до
/// пятнадцати тысяч строк, и разбирать в нём что-либо стало нельзя. Деление ПО СМЫСЛУ,
/// а не по размеру: в одной части — одно дело.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    /// <summary>
    /// «Разложить» (Номер операции 8): сложный объект раскладывается на **вещества** —
    /// простые элементарные объекты, из которых он состоит.
    ///
    /// Смысл на примере: есть 10 брусков сплава. Пользователь берёт 2 (остальные 8 не
    /// трогаются) и извлекает из них часть веществ; каждое извлечённое вещество получает
    /// количество 1.
    ///
    /// ПОРЯДОК ЗАПИСИ. Всё — одним блоком:
    /// 1) если берётся часть — служебное разрезание (3) на взятое и остаток;
    /// 2) взятое раскладывается на ВСЕ вещества из состава, а не только на выбранные:
    ///    это и есть операция 8, её приход — все вещества;
    /// 3) НЕВЫБРАННЫЕ вещества тут же сплавляются обратно в такой же объект (служебное
    ///    сплавление, 6). Это нужно, чтобы у восстановленного объекта был известен
    ///    вещественный состав: его могут разложить снова. Если невыбранное вещество
    ///    одно — соединять нечего, оно и есть остаток;
    /// 4) выбранные вещества остаются новыми объектами; каждому — обычное авто-соединение
    ///    с одинаковыми объектами субъекта.
    ///
    /// Почему раскладываем на ВСЕ, а не только на выбранные: иначе у восстановленного
    /// объекта не было бы истории, из чего он состоит, и вещественность на нём
    /// обрывалась бы.
    ///
    /// Вещественность, дойдя до этой операции, дальше не идёт: состав уже установлен и
    /// записан в её приход (см. <c>GetMaterialComposition</c>).
    /// </summary>
    public void DecomposeObject(object sourceId, IReadOnlyList<DecomposePartInput> substances,
        MergePartInput? taken, string? restName, DateTime registrationDate, DateTime operationTime,
        string? comment,
        IReadOnlyList<PhaseValueData> expensePhaseValues,
        IReadOnlyList<PhaseValueData> incomePhaseValues, IReadOnlyList<PhaseValueData> operationValues,
        double? restMass = null, double addedWork = 0d)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";
        const string TblPhaseValues = "Значения фазы";
        const string TblOperationValues = "Значения операции";

        if (substances is null || substances.Count == 0)
        {
            throw new InvalidOperationException("Не указаны вещества для разложения.");
        }

        if (substances.All(v => !v.Chosen))
        {
            throw new InvalidOperationException("Не выбрано ни одного вещества.");
        }

        var oid = Convert.ToInt32(sourceId);
        var regDate = registrationDate.AddTicks(-(registrationDate.Ticks % TimeSpan.TicksPerSecond));
        var opTime = operationTime.AddTicks(-(operationTime.Ticks % TimeSpan.TicksPerSecond));
        var isPlanned = opTime > regDate;
        var step = "старт";

        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();
        try
        {
            step = "чтение объекта";
            int subj, objRef;
            int? srcQty;
            double? srcMass;
            decimal? srcSum;
            bool planned;
            bool srcComposite, srcComplex;

            using (var cmd = new OleDbCommand(
                $"SELECT [Субъект], [Объект], [Количество], [Масса], [Сумма], [Плановый], [Дата выбытия], "
                    // Составность и вещественность — по эталону названия (снятие чтений из «Объектов»).
                    + $"{ObjectTraits.CompositeOfObjectSql()}, {ObjectTraits.ComplexOfObjectSql()} " +
                $"FROM {Q(TblObjects)} WHERE [ID] = ?", conn, tx))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = oid;
                using var r = cmd.ExecuteReader();
                if (!r.Read())
                {
                    throw new InvalidOperationException("Объект не найден.");
                }

                if (r["Дата выбытия"] is not (null or DBNull))
                {
                    throw new InvalidOperationException("Объект выбыл: операция невозможна.");
                }

                subj = r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]);
                objRef = r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]);
                srcQty = ToIntOrNull(r["Количество"]);
                srcMass = ToDoubleOrNull(r["Масса"]);
                srcSum = ToDecimalOrNull(r["Сумма"]);
                planned = r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]);
                srcComposite = r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]);
                srcComplex = r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]);
            }

            // ОТКАЗА ПО КУЧЕ БОЛЬШЕ НЕТ (решение пользователя, 10.09.2026): раскладывать
            // множественный объект можно. Какая штука берётся, когда берут часть, решает метод
            // выбытия — партии переходят к взятому по ФИФО/ЛИФО (см. TakeLots ниже).

            step = "блок";
            var blockId = InsertTx(conn, tx, "Операционные блоки",
                ("Дата регистрации", OleDbType.DBTimeStamp, regDate),
                ("Действие", OleDbType.Integer, 8)); // «Разложить» (было 6)

            var kind = planned || isPlanned;

            // (1) Берётся часть — служебное разрезание на взятое и остаток. Остаток
            // остаётся жить как прежде и в окне операции не показывается: он не тронут,
            // как и при удалении части.
            var workId = oid;
            if (taken is not null && !taken.WholeObject)
            {
                step = "разрезание";

                // Взятое ограничиваем целым, остаток — нулём снизу: тот же приём, что в пяти
                // остальных операциях взятия части (соединение, удаление, обмен, правка,
                // актуализация). Здесь его не было, и рассогласованные числа ушли бы в базу
                // как есть — вплоть до отрицательного остатка.
                var takenQty = Math.Max(0, Math.Min(srcQty ?? 0, taken.TakenQty ?? 0));
                var takenMass = Math.Max(0d, Math.Min(srcMass ?? 0d, taken.TakenMass ?? 0d));
                var takenSum = Math.Max(0m, Math.Min(srcSum ?? 0m, taken.TakenSum ?? 0m));

                var restQty = Math.Max(0, (srcQty ?? 0) - takenQty);
                var restPartMass = Math.Max(0d, (srcMass ?? 0d) - takenMass);
                var restSum = Math.Max(0m, (srcSum ?? 0m) - takenSum);

                // Количество — только у штучного (по формату эталона; решение пользователя,
                // 26.09.2026): у весового и денежного его нет, обе половины пишутся без него. У
                // штучного при делении по массе обе половины получают не меньше единицы — иначе
                // остаток вышел бы «нуль штук массой 4», без своего измерителя.
                if (!IsPieceFormatTx(conn, tx, objRef, srcQty, srcMass, srcSum))
                {
                    takenQty = 0;
                    restQty = 0;
                }
                else if ((srcQty ?? 0) > 0
                    && (restQty > 0 || restPartMass > 1e-9 || restSum > 0m))
                {
                    takenQty = Math.Max(1, takenQty);
                    restQty = Math.Max(1, restQty);
                }

                // Составной при изъятии части не режется (см. ForbidPartialComposite).
                ForbidPartialComposite(conn, tx, objRef, srcComposite, srcQty, takenQty, srcMass, takenMass, srcSum, takenSum);

                // Труд делится вместе с объектом (правило «б»): в разложение уходит доля
                // взятой части, нетронутому остатку достаётся своя.
                var decWork = SplitWork(ReadWorkTime(conn, tx, oid), new[]
                {
                    (double)takenQty + takenMass + (double)takenSum,
                    (double)restQty + restPartMass + (double)restSum
                });

                var splitNum = SplitOpNumber(IsPieceObjectTx(conn, tx, oid));
                var splitOpId = InsertTx(conn, tx, TblOperations,
                    ("Блок", OleDbType.Integer, blockId),
                    ("Номер операции", OleDbType.Integer, splitNum),
                    ("Создание", OleDbType.Integer, 1),
                    ("Плановая", OleDbType.Boolean, kind),
                    ("Комментарий", OleDbType.LongVarWChar,
                        OperationDefaults.ForService(splitNum, "Взятие части", SplitOpFallback(splitNum))));

                var splitExpense = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, true));
                InsertTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, splitExpense), ("Объект", OleDbType.Integer, oid));
                SetDeparted(conn, tx, TblObjects, oid, opTime);

                var splitIncome = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, splitOpId), ("Расход", OleDbType.Boolean, false));

                // ОБЕ ПОЛОВИНЫ — ТОГО ЖЕ УСТРОЙСТВА, ЧТО И ЦЕЛОЕ. Разрезание здесь служебное:
                // пользователь его не заказывал, он лишь взял часть. Прежде обеим половинам
                // писалось «Составной = нет», и НЕТРОНУТЫЙ ОСТАТОК составного объекта молча
                // становился элементарным — вопреки соседнему комментарию («остаток остаётся
                // жить как прежде»): он пропадал из «Комплектности», его больше не брала
                // «Разобрать», а следующее авто-соединение с одноимённым составным объектом
                // срывалось на несовпадении структуры.
                workId = InsertTx(conn, tx, TblObjects,
                    ("Субъект", OleDbType.Integer, subj),
                    ("Объект", OleDbType.Integer, objRef),
                    ("Дата создания", OleDbType.DBTimeStamp, opTime),
                    ("Количество", OleDbType.Integer, takenQty),
                    ("Масса", OleDbType.Double, RoundMass(takenMass)),
                    ("Сумма", OleDbType.Currency, takenSum),
                    (WorkTimeRule.Column, OleDbType.Double, decWork[0]),
                    ("Составной", OleDbType.Boolean, srcComposite),
                    ("Сложный", OleDbType.Boolean, srcComplex),
                    ("Плановый", OleDbType.Boolean, kind));
                InsertTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, workId));

                var restId = InsertTx(conn, tx, TblObjects,
                    ("Субъект", OleDbType.Integer, subj),
                    ("Объект", OleDbType.Integer, objRef),
                    ("Дата создания", OleDbType.DBTimeStamp, opTime),
                    ("Количество", OleDbType.Integer, restQty),
                    ("Масса", OleDbType.Double, RoundMass(restPartMass)),
                    ("Сумма", OleDbType.Currency, restSum),
                    (WorkTimeRule.Column, OleDbType.Double, decWork[1]),
                    ("Составной", OleDbType.Boolean, srcComposite),
                    ("Сложный", OleDbType.Boolean, srcComplex),
                    ("Плановый", OleDbType.Boolean, kind));
                InsertTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, restId));

                // Партии кучи: взятые — под разлагаемую часть, прочие — под остаток (см. Lots).
                TakeLots(conn, tx, oid, workId, restId, opTime);
            }

            // (2) Само разложение: расход — взятое, приход — ВСЕ вещества.
            step = "операция";
            var opId = InsertTx(conn, tx, TblOperations,
                ("Блок", OleDbType.Integer, blockId),
                ("Номер операции", OleDbType.Integer, 8), // «Разложить» (было 6)
                ("Создание", OleDbType.Integer, 0),
                ("Плановая", OleDbType.Boolean, kind),
                ("Комментарий", OleDbType.LongVarWChar,
                    UserComment(comment)));

            step = "фаза-расход";
            var expensePhaseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, true));
            InsertTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, expensePhaseId), ("Объект", OleDbType.Integer, workId));
            SetDeparted(conn, tx, TblObjects, workId, opTime);
            WritePhaseValues(conn, tx, TblPhaseValues, expensePhaseId, expensePhaseValues);

            step = "фаза-приход";
            var incomePhaseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));

            var chosen = new List<(int Id, int Ref, int Qty, double Mass, decimal Sum)>();
            var rest = new List<(int Id, int Ref, int Qty, double Mass, decimal Sum)>();
            var restCount = substances.Count(x => !x.Chosen);

            // РАБОЧЕЕ ВРЕМЯ ДЕЛИТСЯ МЕЖДУ ВЕЩЕСТВАМИ (правило «ж»): ПРОПОРЦИОНАЛЬНО ТРУДУ
            // САМИХ ВЕЩЕСТВ — тому, что записан у объектов состава, — а ЕСЛИ УСТАНОВИТЬ ЕГО
            // НЕЛЬЗЯ (труда нет ни у одного), ПРОПОРЦИОНАЛЬНО ЧИСЛОВЫМ ПОКАЗАТЕЛЯМ, которые
            // задал пользователь. Труд сплава разложить точнее не по чему: сам сплав —
            // единая вещь, и в каком из веществ сколько труда, база не знает.
            var subWeights = new double[substances.Count];
            var anySubWork = false;
            for (var wi = 0; wi < substances.Count; wi++)
            {
                var sid = substances[wi].SourceId;
                subWeights[wi] = sid is int sv && sv > 0 ? ReadWorkTime(conn, tx, sv) : 0d;
                anySubWork |= subWeights[wi] > 0d;
            }

            // ЗАПАСНОЙ ВЕС — ПОШТУЧНО, а не на всю операцию. «Невозможность установить» бывает
            // у ОТДЕЛЬНОГО вещества: если оно слеплено из нескольких одинаковых листов состава,
            // источник неоднозначен (SourceId пуст), и труда у него нет. Считай мы «есть хоть
            // у кого-то — значит у всех есть», такое вещество осталось бы вовсе без труда,
            // сколько бы его ни извлекли.
            for (var wi = 0; wi < substances.Count; wi++)
            {
                if (anySubWork && subWeights[wi] > 0d)
                {
                    continue;
                }

                var sv = substances[wi];
                subWeights[wi] = (sv.Mass ?? 0d) + (double)(sv.Sum ?? 0m) + sv.Quantity;
            }

            var substanceWork = SplitWork(ReadWorkTime(conn, tx, workId), subWeights);

            // ТРУД, ВЛОЖЕННЫЙ В САМОМ РАЗЛОЖЕНИИ (строка «Работа выполнена»), ДОСТАЁТСЯ ИЗВЛЕКАЕМЫМ
            // ВЕЩЕСТВАМ, а не остатку: работали над тем, что извлекали (решение пользователя).
            // Делится между ними по тем же весам, что и труд сплава.
            if (WorkTimeRule.Units(addedWork) != 0L)
            {
                var chosenWeights = new double[substances.Count];
                var anyChosen = false;
                for (var wi = 0; wi < substances.Count; wi++)
                {
                    chosenWeights[wi] = substances[wi].Chosen ? subWeights[wi] : 0d;
                    anyChosen |= substances[wi].Chosen;
                }

                // ДЕЛИМ ТОЛЬКО МЕЖДУ ВЫБРАННЫМИ — и делим ИХ ОТДЕЛЬНЫМ СПИСКОМ, а не общим с
                // нулевыми весами: остаток от округления достаётся ПОСЛЕДНЕЙ доле (так устроен
                // WorkTimeRule.Split, чтобы доли сходились в целое), и попади в список
                // невыбранное вещество последним — эта сотая ушла бы в остаток.
                if (anyChosen)
                {
                    var picked = new List<int>();
                    for (var wi = 0; wi < substances.Count; wi++)
                    {
                        if (substances[wi].Chosen)
                        {
                            picked.Add(wi);
                        }
                    }

                    var pickedWeights = new double[picked.Count];
                    var sumChosen = 0d;
                    for (var pi = 0; pi < picked.Count; pi++)
                    {
                        pickedWeights[pi] = chosenWeights[picked[pi]];
                        sumChosen += pickedWeights[pi];
                    }

                    // У выбранных веса могли выйти нулевыми (ни труда, ни чисел) — тогда поровну.
                    if (sumChosen <= 0d)
                    {
                        for (var pi = 0; pi < pickedWeights.Length; pi++)
                        {
                            pickedWeights[pi] = 1d;
                        }
                    }

                    var addedSub = SplitWork(addedWork, pickedWeights);
                    for (var pi = 0; pi < picked.Count; pi++)
                    {
                        var wi = picked[pi];
                        substanceWork[wi] = WorkTimeRule.Round(substanceWork[wi] + addedSub[pi]) ?? 0d;
                    }
                }
            }

            for (var vi = 0; vi < substances.Count; vi++)
            {
                var v = substances[vi];
                // Название вещества пользователь может изменить — тогда запись
                // справочника берётся по новому имени (или заводится).
                var vRef = string.IsNullOrWhiteSpace(v.Name)
                    ? v.ObjectRef
                    : EnsureCatalogRef(conn, tx, v.Name.Trim());

                // ВСЕ ОБЪЕКТЫ НА ВЫХОДЕ «РАЗЛОЖИТЬ» — ВЕСОВЫЕ (правило пользователя).
                //
                // Разложение есть расплав: вещь, вышедшая из сплава, — уже не та вещь, что в
                // него вошла, и прежнего названия носить не может (правило единства свойств
                // одноимённых объектов). Болты, сколько бы их ни было, извлекаются НЕ болтами,
                // а куском металла — и учитывается он массой.
                //
                // Прежде штучное вещество выходило штучным и уносило с собой количество ИЗ
                // СОСТАВА, а количество в составе недостоверно: доля его при разрезании из базы
                // не выводится, и на кусок в три килограмма показывались все сорок болтов
                // десятикилограммового сплава. Теперь это число в базу не попадает вовсе —
                // массу извлечённого вещества задаёт пользователь (см. окно операции).
                //
                // ВЫХОД ОПЕРАЦИИ — это извлечённые вещества И ОСТАТОК. Невыбранные вещества,
                // когда их больше одного, выходом не являются: их тут же поглощает обратный
                // сплав, и живут они одно мгновение. Им числа состава оставляем — иначе в базе
                // появились бы строки вовсе без измерителя (ни количества, ни массы).
                var vQty = v.Chosen || restCount == 1
                    ? 0
                    : (v.Mass ?? 0d) > 0d
                        ? 0
                        : v.Quantity > 0 ? v.Quantity : ((v.Sum ?? 0m) > 0m ? 0 : 1);

                // «Наследует» — ссылка на объект-лист состава, из которого вещество извлечено
                // ОДНОЗНАЧНО (единственный источник). Если вещество схлопнуто из нескольких
                // одинаковых листов, SourceId пуст — наследование не пишем (происхождение
                // неоднозначно), как договорено для «Разобрать».
                var vid = InsertTx(conn, tx, TblObjects,
                    ("Субъект", OleDbType.Integer, subj),
                    ("Объект", OleDbType.Integer, vRef),
                    ("Дата создания", OleDbType.DBTimeStamp, opTime),
                    ("Количество", OleDbType.Integer, vQty),
                    ("Масса", OleDbType.Double, RoundMass(v.Mass)),
                    ("Сумма", OleDbType.Currency, v.Sum),
                    (WorkTimeRule.Column, OleDbType.Double, substanceWork[vi]),
                    ("Составной", OleDbType.Boolean, false),
                    ("Сложный", OleDbType.Boolean, false),
                    ("Наследует", OleDbType.Integer, v.SourceId),
                    ("Плановый", OleDbType.Boolean, kind));
                InsertTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, incomePhaseId), ("Объект", OleDbType.Integer, vid));

                var item = (vid, vRef, vQty, v.Mass ?? 0d, v.Sum ?? 0m);
                if (v.Chosen) { chosen.Add(item); } else { rest.Add(item); }
            }

            WritePhaseValues(conn, tx, TblPhaseValues, incomePhaseId, incomePhaseValues);
            WriteOperationValues(conn, tx, TblOperationValues, opId, operationValues);

            // (3) Невыбранные вещества соединяются обратно в такой же объект — чтобы у
            // него был известен вещественный состав. Одно вещество соединять не с чем:
            // оно и есть остаток.
            if (rest.Count > 1)
            {
                step = "обратный сплав";
                // При разложении на вещества остаток невыбранных веществ СПЛАВЛЯЕТСЯ (операция 6),
                // а не собирается: результат — сложный элементарный объект (Составной=нет,
                // Сложный=да, см. ниже). При разборке иначе — там остаток именно собирается
                // (операция 2, «сборка уровня»). Поэтому здесь операция 6 (сплавить).
                var mergeOpId = InsertTx(conn, tx, TblOperations,
                    ("Блок", OleDbType.Integer, blockId),
                    ("Номер операции", OleDbType.Integer, 6),
                    ("Создание", OleDbType.Integer, 1),
                    ("Плановая", OleDbType.Boolean, kind),
                    ("Комментарий", OleDbType.LongVarWChar,
                        OperationDefaults.ForService(6, "Остаток сплавлен заново", "[Остаток сплавлен заново]")));

                var mergeExpense = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, mergeOpId), ("Расход", OleDbType.Boolean, true));
                foreach (var v in rest)
                {
                    InsertTx(conn, tx, TblRecords,
                        ("Фаза", OleDbType.Integer, mergeExpense), ("Объект", OleDbType.Integer, v.Id));
                    SetDeparted(conn, tx, TblObjects, v.Id, opTime);
                }

                var mergeIncome = InsertTx(conn, tx, TblPhase,
                    ("Операция", OleDbType.Integer, mergeOpId), ("Расход", OleDbType.Boolean, false));

                // Название собранного обратно объекта: при взятии части прежнее имя
                // запрещено — иначе авто-соединение слило бы его с нетронутым остатком,
                // у которого другой вещественный состав.
                //
                // ПУСТОЕ НАЗВАНИЕ — ТА ЖЕ ОШИБКА, ЧТО И ПРЕЖНЕЕ. Прежде пустое молча
                // подставляло исходное (objRef), и запрет обходился сам собой: в базе
                // оставались два живых объекта одного названия с разным составом. Окно
                // сравнивает введённое название с исходным, но пустого не ловит, поэтому
                // отказ ставим здесь — в единственном месте, мимо которого не пройти.
                if (taken is not null && !taken.WholeObject && string.IsNullOrWhiteSpace(restName))
                {
                    // Тип — как у прочих отказов «тёзка с другим устройством»: он доходит до
                    // пользователя без служебной приписки «(шаг: …)».
                    throw new AutoMergeStructureException(
                        "Остаток должен получить НОВОЕ название: прежнее осталось у нетронутой "
                            + "части объекта, а состав у остатка уже другой. Укажите название остатка.");
                }

                var restRef = string.IsNullOrWhiteSpace(restName)
                    ? objRef
                    : EnsureCatalogRef(conn, tx, restName!.Trim());

                // Остаток-сплав — ВЕСОВОЙ сложный элементарный: количество 0 (иначе было бы два
                // числовых поля). Масса — заданная пользователем (в неё входят и попавшие в
                // остаток штучные вещества, добавляющие массу); если не задана — сумма масс
                // оставшихся весовых веществ.
                // Остаток сплавляется — а сплавление труд СУММИРУЕТ (правило «д»): доли
                // невыбранных веществ снова сходятся в одну вещь.
                var restoredWork = 0d;
                foreach (var v in rest)
                {
                    restoredWork += ReadWorkTime(conn, tx, v.Id);
                }

                var restoredId = InsertTx(conn, tx, TblObjects,
                    ("Субъект", OleDbType.Integer, subj),
                    ("Объект", OleDbType.Integer, restRef),
                    ("Дата создания", OleDbType.DBTimeStamp, opTime),
                    ("Количество", OleDbType.Integer, 0),
                    (WorkTimeRule.Column, OleDbType.Double, WorkTimeRule.Round(restoredWork) ?? 0d),
                    ("Масса", OleDbType.Double, RoundMass(restMass ?? rest.Sum(v => v.Mass))),
                    ("Сумма", OleDbType.Currency, rest.Sum(v => v.Sum)),
                    ("Составной", OleDbType.Boolean, false),
                    ("Сложный", OleDbType.Boolean, true),
                    ("Плановый", OleDbType.Boolean, kind));
                InsertTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, mergeIncome), ("Объект", OleDbType.Integer, restoredId));
            }

            // (4) Выбранные вещества — обычное авто-соединение с одинаковыми объектами.
            step = "авто-соединение";
            foreach (var v in chosen)
            {
                MergeIdentical(conn, tx, subj, blockId, regDate, v.Id, v.Ref, opTime,
                    v.Qty, v.Mass, v.Sum, isFuture: kind);
            }

            // ОСТАТОК ИЗ ОДНОГО ВЕЩЕСТВА — САМО ЭТО ВЕЩЕСТВО (решение пользователя, 11.09.2026): он
            // простой, носит своё название и, как всякий новый объект, авто-соединяется с
            // одноимённым: из «Воды» извлекли водород — остался «Кислород», и если «Кислород» в базе
            // уже есть, они сливаются. Прежде такой остаток оставался отдельной кучей рядом с тёзкой.
            if (rest.Count == 1)
            {
                var sole = rest[0];
                MergeIdentical(conn, tx, subj, blockId, regDate, sole.Id, sole.Ref, opTime,
                    sole.Qty, sole.Mass, sole.Sum, isFuture: kind);
            }

            // Кто ушёл в операцию целиком — тот больше не резерв: вторую половину
            // освобождаем здесь же (решение пользователя, 12.09.2026, п. 11 ТЗ).
            ReleaseLostReservesOfBlock(conn, tx, blockId, opTime);

            // Новые объекты операции ищут двойников для резерва (решение пользователя, 17.09.2026).
            AutoReserveOfBlock(conn, tx, blockId);

            tx.Commit();
        }
        catch (Exception ex)
        {
            try { tx.Rollback(); } catch { }
            if (ex is AutoMergeStructureException) throw new AutoMergeStructureException(ex.Message);
            throw new InvalidOperationException($"Не удалось разложить объект на вещества (шаг: {step}).\n{ex.Message}", ex);
        }
    }

    /// <summary>
    /// «Расплавить» (Номер операции 7): составной объект (1 шт.) превращается в ОДИН
    /// сложный элементарный (Составной=нет, Сложный=да). Масса и количество сохраняются,
    /// сумму можно поправить. Внутренняя вложенность теряется — это обратное к сборке.
    /// В конце — обычное авто-соединение с одноимёнными.
    /// </summary>
    public void RemeltObject(int sourceId, string resultName, decimal? resultSum,
        DateTime registrationDate, DateTime operationTime, string? comment,
        IReadOnlyList<PhaseValueData> expensePhaseValues,
        IReadOnlyList<PhaseValueData> incomePhaseValues,
        IReadOnlyList<PhaseValueData> operationValues, IReadOnlyCollection<string>? createdNames = null,
        double? resultMass = null, double addedWork = 0d, int? resultQty = null)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";
        const string TblPhaseValues = "Значения фазы";
        const string TblOperationValues = "Значения операции";

        var regDate = registrationDate.AddTicks(-(registrationDate.Ticks % TimeSpan.TicksPerSecond));
        var opTime = operationTime.AddTicks(-(operationTime.Ticks % TimeSpan.TicksPerSecond));
        var isPlanned = opTime > regDate;
        var step = "старт";

        // ШТУЧНЫЙ РЕЗУЛЬТАТ — ПО ВЫБОРУ ПОЛЬЗОВАТЕЛЯ (решение пользователя, 06.09.2026): окно
        // передаёт количество, и тогда числом служит оно, а массы у результата нет. Прежде
        // результат плавления был всегда весовым.
        var byCount = resultQty is > 0;

        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();
        try
        {
            step = "чтение объекта";
            int subj;
            bool composite;
            using (var cmd = new OleDbCommand(
                $"SELECT [Субъект], [Дата выбытия], {ObjectTraits.CompositeOfObjectSql()}, [Плановый] FROM {Q(TblObjects)} WHERE [ID] = ?", conn, tx))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = sourceId;
                using var r = cmd.ExecuteReader();
                if (!r.Read())
                {
                    throw new InvalidOperationException("Объект не найден.");
                }

                if (r["Дата выбытия"] is not (null or DBNull))
                {
                    throw new InvalidOperationException("Объект выбыл: операция невозможна.");
                }

                subj = r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]);
                composite = r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]);

                // РАЗРЯД НАСЛЕДУЕТСЯ: операция над ПЛАНОВЫМ объектом сама плановая, и всё, что
                // она порождает, — тоже плановое. Прежде разряд выводился только из дат
                // (операция позже регистрации), и разрезанный «текущим моментом» плановый объект
                // давал ФАКТИЧЕСКИЕ части — объекты, которых в действительности нет.
                isPlanned = isPlanned
                    || (r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]));
            }

            if (!composite)
            {
                throw new InvalidOperationException(
                    "Объект элементарный – расплавлять нечего. Вы можете использовать "
                        + "операцию «Изменить».");
            }

            step = "числа объекта";
            var (srcRef, srcQty, srcMass, srcSum) = ReadObjectNumbers(conn, tx, sourceId);

            // МАССУ МОГ ЗАДАТЬ ПОЛЬЗОВАТЕЛЬ. Расплавленный объект — ВЕСОВОЙ: количество у него
            // ноль, и числом служит масса. У составного объекта массы может не быть вовсе
            // («Собрать» даёт штуку без массы) — и тогда результат выходил бы либо вообще без
            // числового значения, либо (если у него есть номинал) ДЕНЕЖНЫМ, чего расплавление
            // делать не вправе. Поэтому массу требуем всегда, а окно её спрашивает.
            // Сравниваем в хранимых долях (0,0001): масса пишется округлённой, и число
            // мельче доли легло бы в базу нулём (см. тот же приём в MeltUnits).
            var newMass = byCount ? 0d : (resultMass ?? srcMass);
            if (!byCount && MassUnits(newMass) == 0L)
            {
                throw new InvalidOperationException(
                    "Расплавленный объект – весовой, а массы у него не будет. "
                        + "Задайте массу результата либо количество.");
            }

            var newQty = byCount ? resultQty!.Value : 0;

            // Название результата заводится ДО прочих записей: с него начинается ЦЕНА, а она
            // пишется первой. У расплавленного объекта ЦЕНА ИСХОДНОГО: расплавление лишает
            // объект структуры, но не вещества — новую цену определит только пользователь.
            step = "справочник";
            var name = string.IsNullOrWhiteSpace(resultName) ? "объект" : resultName.Trim();
            var newRef = EnsureCatalogRef(conn, tx, name, out var newNameCreated);

            // Блок — прежде цены: строка «Архива цен» ссылается на него (решение пользователя, 13.09.2026).
            step = "блок";
            var blockId = InsertTx(conn, tx, "Операционные блоки",
                ("Дата регистрации", OleDbType.DBTimeStamp, regDate),
                ("Действие", OleDbType.Integer, 7)); // «Расплавить»

            step = "цена";
            if (ReadPriceInfo(conn, tx, new List<int> { srcRef, newRef }) is { } priceInfo)
            {
                WriteOperationPrices(conn, tx, priceInfo,
                    new[] { (srcRef, srcQty, srcMass, srcSum) },
                    new[]
                    {
                        (newRef, IsNewCatalogName(name, newNameCreated, createdNames),
                            newQty, newMass, resultSum ?? srcSum)
                    },
                    inheritPrice: true, regDate, blockId);
            }

            step = "операция";
            var opId = InsertTx(conn, tx, TblOperations,
                ("Блок", OleDbType.Integer, blockId),
                ("Номер операции", OleDbType.Integer, 7),
                ("Создание", OleDbType.Integer, 0),
                ("Плановая", OleDbType.Boolean, isPlanned),
                ("Комментарий", OleDbType.LongVarWChar,
                    UserComment(comment)));

            step = "фаза-расход";
            var expensePhaseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, true));
            InsertTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, expensePhaseId), ("Объект", OleDbType.Integer, sourceId));
            SetDeparted(conn, tx, TblObjects, sourceId, opTime);
            // РАСПЛАВЛЕНИЕ: партии источника выбывают — состав расплава однороден (см. Lots).
            DepartLots(conn, tx, sourceId, opTime);
            WritePhaseValues(conn, tx, TblPhaseValues, expensePhaseId, expensePhaseValues);

            step = "новый объект";
            var newId = InsertTx(conn, tx, TblObjects,
                ("Субъект", OleDbType.Integer, subj),
                ("Объект", OleDbType.Integer, newRef),
                ("Дата создания", OleDbType.DBTimeStamp, opTime),
                // РАБОЧЕЕ ВРЕМЯ ПРИ РАСПЛАВЛЕНИИ НЕ МЕНЯЕТСЯ (правило «е»): вещь одна и та
                // же, из неё ничего не ушло и в неё ничего не добавилось — расплавили лишь
                // её устройство. Прибавляется только труд, вложенный в самой этой операции
                // (строка «Работа выполнена»): выход один, и вся прибавка идёт ему.
                (WorkTimeRule.Column, OleDbType.Double,
                    WorkTimeRule.Round(ReadWorkTime(conn, tx, sourceId) + addedWork) ?? 0d),
                // Измеритель — по выбору окна: штучный (количество, массы нет) либо весовой
                // (количество 0, число — масса).
                ("Количество", OleDbType.Integer, newQty),
                ("Масса", OleDbType.Double, RoundMass(newMass)),
                ("Сумма", OleDbType.Currency, resultSum ?? srcSum),
                ("Составной", OleDbType.Boolean, false), // элементарный
                ("Сложный", OleDbType.Boolean, true),    // сложный
                ("Плановый", OleDbType.Boolean, isPlanned));


            step = "фаза-приход";
            var incomePhaseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));
            InsertTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, incomePhaseId), ("Объект", OleDbType.Integer, newId));
            WritePhaseValues(conn, tx, TblPhaseValues, incomePhaseId, incomePhaseValues);
            WriteOperationValues(conn, tx, TblOperationValues, opId, operationValues);

            // Склейка с одноимёнными — и у планового объекта (решение пользователя, 11.09.2026).
            step = "авто-соединение";
            var (objRef2, qty2, mass2, sum2) = ReadObjectNumbers(conn, tx, newId);
            MergeIdentical(conn, tx, subj, blockId, regDate, newId, objRef2, opTime,
                qty2, mass2, sum2, isFuture: isPlanned);

            // Кто ушёл в операцию целиком — тот больше не резерв: вторую половину
            // освобождаем здесь же (решение пользователя, 12.09.2026, п. 11 ТЗ).
            ReleaseLostReservesOfBlock(conn, tx, blockId, opTime);

            // Новые объекты операции ищут двойников для резерва (решение пользователя, 17.09.2026).
            AutoReserveOfBlock(conn, tx, blockId);

            tx.Commit();
        }
        catch (Exception ex)
        {
            try { tx.Rollback(); } catch { }
            if (ex is AutoMergeStructureException) throw new AutoMergeStructureException(ex.Message);
            throw new InvalidOperationException($"Не удалось расплавить объект (шаг: {step}).\n{ex.Message}", ex);
        }
    }

    /// <summary>
    /// «Сплавить» для ОДНОГО объекта количеством больше 1 (Номер операции 6): единицы
    /// сплавляются в ОДИН элементарный объект. «Сложный» сохраняется (сложный → сложный,
    /// простой → простой), «Составной» = нет. Название обязано отличаться от прежнего.
    /// В конце — авто-соединение с одноимёнными.
    ///
    /// ЧЕМ МЕРЯЕТСЯ РЕЗУЛЬТАТ. ВСЕГДА МАССОЙ: количество 0, числом служит масса — сплав есть
    /// вещество, и это одинаково верно для сложного исходного и для простого. Массу задаёт
    /// пользователь (<paramref name="resultMass"/>): исходный объект здесь всегда штучный
    /// (условие операции — количество больше 1), а у штучного массы не бывает.
    ///
    /// Сумма — как у исходного (её можно поправить).
    /// </summary>
    public void MeltUnits(int sourceId, string resultName, decimal? resultSum,
        DateTime registrationDate, DateTime operationTime, string? comment,
        IReadOnlyList<PhaseValueData> expensePhaseValues,
        IReadOnlyList<PhaseValueData> incomePhaseValues,
        IReadOnlyList<PhaseValueData> operationValues, IReadOnlyCollection<string>? createdNames = null,
        double addedWork = 0d, double? resultMass = null, int? resultQty = null)
    {
        const string TblObjects = "Объекты";
        const string TblOperations = "Операции";
        const string TblPhase = "Фаза";
        const string TblRecords = "Группы";
        const string TblPhaseValues = "Значения фазы";
        const string TblOperationValues = "Значения операции";

        var regDate = registrationDate.AddTicks(-(registrationDate.Ticks % TimeSpan.TicksPerSecond));
        var opTime = operationTime.AddTicks(-(operationTime.Ticks % TimeSpan.TicksPerSecond));
        var isPlanned = opTime > regDate;
        var step = "старт";

        // ШТУЧНЫЙ РЕЗУЛЬТАТ — ПО ВЫБОРУ ПОЛЬЗОВАТЕЛЯ (решение пользователя, 06.09.2026): окно
        // передаёт количество, и тогда числом служит оно, а массы у результата нет. Прежде
        // результат плавления был всегда весовым.
        var byCount = resultQty is > 0;

        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();
        try
        {
            step = "чтение объекта";
            int subj, qty;
            bool complex;
            using (var cmd = new OleDbCommand(
                $"SELECT [Субъект], [Дата выбытия], [Количество], {ObjectTraits.ComplexOfObjectSql()}, [Плановый] FROM {Q(TblObjects)} WHERE [ID] = ?", conn, tx))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = sourceId;
                using var r = cmd.ExecuteReader();
                if (!r.Read())
                {
                    throw new InvalidOperationException("Объект не найден.");
                }

                if (r["Дата выбытия"] is not (null or DBNull))
                {
                    throw new InvalidOperationException("Объект выбыл: операция невозможна.");
                }

                subj = r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]);
                qty = r["Количество"] is null or DBNull ? 1 : Convert.ToInt32(r["Количество"]);
                complex = r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]);

                // РАЗРЯД НАСЛЕДУЕТСЯ: операция над ПЛАНОВЫМ объектом сама плановая, и всё, что
                // она порождает, — тоже плановое. Прежде разряд выводился только из дат
                // (операция позже регистрации), и разрезанный «текущим моментом» плановый объект
                // давал ФАКТИЧЕСКИЕ части — объекты, которых в действительности нет.
                isPlanned = isPlanned
                    || (r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]));
            }

            if (qty <= 1)
            {
                throw new InvalidOperationException(
                    "Сплавить объект одного названия возможно, если его количество "
                        + "больше 1.");
            }

            step = "числа объекта";
            var (srcRef, _, srcMass, srcSum) = ReadObjectNumbers(conn, tx, sourceId);

            // МАССУ РЕЗУЛЬТАТА ЗАДАЁТ ПОЛЬЗОВАТЕЛЬ. Сплав — вещество, и меряется он массой:
            // количество результату пишется 0, и СЛОЖНОМУ, и ПРОСТОМУ (решение пользователя;
            // простота при этом сохраняется — меняется измеритель, а не природа вещи).
            // Операция требует количества больше 1, то есть исходный объект ШТУЧНЫЙ, а у
            // штучного массы не бывает вовсе — без заданной массы результат вышел бы вообще
            // без числового значения (ни штучный, ни весовой, ни денежный), причём молча.
            // Поэтому массу требуем, а окно её спрашивает — тем же порядком, что и «Расплавить».
            // СРАВНИВАЕМ В ХРАНИМЫХ ДОЛЯХ (0,0001), а не с нулём: пишется-то масса
            // округлённой (RoundMass), и число мельче доли легло бы в базу нулём — объект
            // прошёл бы проверку и всё равно остался без числового значения.
            var newMass = byCount ? 0d : (resultMass ?? srcMass);
            if (!byCount && MassUnits(newMass) == 0L)
            {
                throw new InvalidOperationException(
                    "Сплавленный объект – весовой, а массы у него не будет. "
                        + "Задайте массу результата либо количество.");
            }

            var newQty = byCount ? resultQty!.Value : 0;

            // Название результата заводится ДО прочих записей: с него начинается ЦЕНА, а она
            // пишется первой. Сплавленный объект стоит столько, сколько стоили все его единицы
            // по отдельности; учитывается же он по массе — оттого цена и выходит средняя.
            step = "справочник";
            var name = string.IsNullOrWhiteSpace(resultName) ? "объект" : resultName.Trim();
            var newRef = EnsureCatalogRef(conn, tx, name, out var newNameCreated);

            // Блок — прежде цены: строка «Архива цен» ссылается на него (решение пользователя, 13.09.2026).
            step = "блок";
            var blockId = InsertTx(conn, tx, "Операционные блоки",
                ("Дата регистрации", OleDbType.DBTimeStamp, regDate),
                ("Действие", OleDbType.Integer, 6)); // «Сплавить»

            step = "цена";
            if (ReadPriceInfo(conn, tx, new List<int> { srcRef, newRef }) is { } priceInfo)
            {
                WriteOperationPrices(conn, tx, priceInfo,
                    new[] { (srcRef, qty, srcMass, srcSum) },
                    new[]
                    {
                        (newRef, IsNewCatalogName(name, newNameCreated, createdNames),
                            newQty, newMass, resultSum ?? srcSum)
                    },
                    inheritPrice: false, regDate, blockId);
            }

            step = "операция";
            var opId = InsertTx(conn, tx, TblOperations,
                ("Блок", OleDbType.Integer, blockId),
                ("Номер операции", OleDbType.Integer, 6),
                ("Создание", OleDbType.Integer, 0),
                ("Плановая", OleDbType.Boolean, isPlanned),
                ("Комментарий", OleDbType.LongVarWChar,
                    UserComment(comment)));

            step = "фаза-расход";
            var expensePhaseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, true));
            InsertTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, expensePhaseId), ("Объект", OleDbType.Integer, sourceId));
            SetDeparted(conn, tx, TblObjects, sourceId, opTime);
            // РАСПЛАВЛЕНИЕ: партии источника выбывают — состав расплава однороден (см. Lots).
            DepartLots(conn, tx, sourceId, opTime);
            WritePhaseValues(conn, tx, TblPhaseValues, expensePhaseId, expensePhaseValues);

            step = "новый объект";
            var newId = InsertTx(conn, tx, TblObjects,
                ("Субъект", OleDbType.Integer, subj),
                ("Объект", OleDbType.Integer, newRef),
                ("Дата создания", OleDbType.DBTimeStamp, opTime),
                // Измеритель — по выбору окна: штучный (количество, массы нет) либо весовой
                // (количество 0, число — масса). Тип «сложный/простой» переходит от исходного
                // без изменений (см. ниже): плавление меняет измеритель, а не природу вещи.
                ("Количество", OleDbType.Integer, newQty),
                // Масса — заданная пользователем либо исходная (см. проверку выше).
                ("Масса", OleDbType.Double, RoundMass(newMass)),
                ("Сумма", OleDbType.Currency, resultSum ?? srcSum),
                // Сплавляются ЕДИНИЦЫ ОДНОЙ КУЧИ: вещь остаётся той же, весь её труд переходит
                // в сплав (правило «д» — суммирование, здесь слагаемое одно). Плюс труд,
                // вложенный в самой этой операции (строка «Работа выполнена»): выход один.
                (WorkTimeRule.Column, OleDbType.Double,
                    WorkTimeRule.Round(ReadWorkTime(conn, tx, sourceId) + addedWork) ?? 0d),
                ("Составной", OleDbType.Boolean, false),   // элементарный
                ("Сложный", OleDbType.Boolean, complex),   // сложный/простой — как у исходного
                ("Плановый", OleDbType.Boolean, isPlanned));


            step = "фаза-приход";
            var incomePhaseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));
            InsertTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, incomePhaseId), ("Объект", OleDbType.Integer, newId));
            WritePhaseValues(conn, tx, TblPhaseValues, incomePhaseId, incomePhaseValues);
            WriteOperationValues(conn, tx, TblOperationValues, opId, operationValues);

            // Склейка с одноимёнными — и у планового объекта (решение пользователя, 11.09.2026).
            step = "авто-соединение";
            var (objRef2, qty2, mass2, sum2) = ReadObjectNumbers(conn, tx, newId);
            MergeIdentical(conn, tx, subj, blockId, regDate, newId, objRef2, opTime,
                qty2, mass2, sum2, isFuture: isPlanned);

            // Кто ушёл в операцию целиком — тот больше не резерв: вторую половину
            // освобождаем здесь же (решение пользователя, 12.09.2026, п. 11 ТЗ).
            ReleaseLostReservesOfBlock(conn, tx, blockId, opTime);

            // Новые объекты операции ищут двойников для резерва (решение пользователя, 17.09.2026).
            AutoReserveOfBlock(conn, tx, blockId);

            tx.Commit();
        }
        catch (Exception ex)
        {
            try { tx.Rollback(); } catch { }
            if (ex is AutoMergeStructureException) throw new AutoMergeStructureException(ex.Message);
            throw new InvalidOperationException($"Не удалось сплавить объект (шаг: {step}).\n{ex.Message}", ex);
        }
    }
}
