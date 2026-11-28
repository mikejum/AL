using System.Data;
using System.Data.OleDb;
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
        double? restMass = null, double addedWork = 0d, Amounts? restValues = null,
        int? replacesOperationId = null, int? initiatorSubjectId = null)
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
        using var tx = BeginTx(conn);
        try
        {
            if (replacesOperationId is int original)
                UndoLatestOperationTx(conn, tx, original, 8, initiatorSubjectId);

            step = "чтение объекта";
            int subj, objRef;
            // Величины исходного — по всем измерителям (этап 3, 27.09.2026).
            Amounts srcAmounts;
            bool planned;
            bool srcComposite, srcComplex;

            using (var cmd = new OleDbCommand(
                $"SELECT [Субъект], [Объект], {Measures.ColumnsSql()}, [Плановый], [Дата выбытия], "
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
                srcAmounts = Amounts.Read(r);
                planned = r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]);
                srcComposite = r["Составной"] is not (null or DBNull) && Convert.ToBoolean(r["Составной"]);
                srcComplex = r["Сложный"] is not (null or DBNull) && Convert.ToBoolean(r["Сложный"]);
            }

            // ОТКАЗА ПО КУЧЕ БОЛЬШЕ НЕТ (решение пользователя, 10.09.2026): раскладывать
            // множественный объект можно. Какая штука берётся, когда берут часть, решает метод
            // выбытия — партии переходят к взятому по ФИФО/ЛИФО (см. TakeLots ниже).

            // ИЗВЛЕЧЁННОЕ ВЕЩЕСТВО В ДРУГОМ ИЗМЕРИТЕЛЕ – ТОЛЬКО ПРИ ПРЯМОЙ ПАРЕ КОЭФФИЦИЕНТА (решение
            // пользователя, 01.10.2026; страховка): окно выдаёт вещества в измерителе исходного, но
            // объём, длина и площадь между собой не переводятся и при прямом вызове.
            if (MeasureOfObjectTx(conn, tx, objRef, srcAmounts) is { } ownMeasure)
            {
                foreach (var v in substances.Where(x => x.Chosen))
                {
                    var va = v.Amounts;
                    if (Measures.Conserved.FirstOrDefault(m => m.Units(va[m]) != 0L) is { } substanceMeasure
                        && !MeasureConversion.Joins(ownMeasure, srcAmounts, substanceMeasure))
                    {
                        throw new InvalidOperationException(MeasureConversion.PartMessage(
                            v.Name, ReadCatalogName(conn, tx, objRef), ownMeasure, substanceMeasure));
                    }
                }
            }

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
                // Общий расчёт изъятия части (см. PlanWithdrawal); здесь пустых показателей нет — нули:
                // и не заданное в запросе значит «ничего не взято», а не «целиком».
                // Взятое — по всем измерителям запроса (MergePartInput.Taken; этап 3, 27.09.2026).
                var sourceAmounts = srcAmounts.NullsToZero();
                var w = PlanWithdrawal(conn, tx, objRef, sourceAmounts, taken.Taken.NullsToZero());
                var takenAmounts = w.Taken.NullsToZero();
                var restAmounts = w.Remainder.NullsToZero();

                // Составной при изъятии части не режется (см. ForbidPartialComposite).
                ForbidPartialComposite(conn, tx, objRef, srcComposite, sourceAmounts, takenAmounts);

                // Труд делится вместе с объектом (правило «б»): в разложение уходит доля
                // взятой части, нетронутому остатку достаётся своя.
                var decWork = SplitWork(ReadLabor(conn, tx, oid), new[] { takenAmounts.WorkWeight, restAmounts.WorkWeight });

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
                InsertRowTx(conn, tx, TblRecords,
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
                workId = InsertTx(conn, tx, TblObjects, ObjectFields(takenAmounts,
                    ("Субъект", OleDbType.Integer, subj),
                    ("Объект", OleDbType.Integer, objRef),
                    ("Дата создания", OleDbType.DBTimeStamp, opTime),
                    (WorkTimeRule.Column, OleDbType.Double, decWork[0]),
                    ("Составной", OleDbType.Boolean, srcComposite),
                    ("Сложный", OleDbType.Boolean, srcComplex),
                    ("Плановый", OleDbType.Boolean, kind)));
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, splitIncome), ("Объект", OleDbType.Integer, workId));

                var restId = InsertTx(conn, tx, TblObjects, ObjectFields(restAmounts,
                    ("Субъект", OleDbType.Integer, subj),
                    ("Объект", OleDbType.Integer, objRef),
                    ("Дата создания", OleDbType.DBTimeStamp, opTime),
                    (WorkTimeRule.Column, OleDbType.Double, decWork[1]),
                    ("Составной", OleDbType.Boolean, srcComposite),
                    ("Сложный", OleDbType.Boolean, srcComplex),
                    ("Плановый", OleDbType.Boolean, kind)));
                InsertRowTx(conn, tx, TblRecords,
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
            InsertRowTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, expensePhaseId), ("Объект", OleDbType.Integer, workId));
            SetDeparted(conn, tx, TblObjects, workId, opTime);
            WritePhaseValues(conn, tx, TblPhaseValues, expensePhaseId, expensePhaseValues);

            step = "фаза-приход";
            var incomePhaseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));

            // Вещества — с величинами по всем измерителям (этап 3, 27.09.2026).
            var chosen = new List<(int Id, int Ref, Amounts A)>();
            var rest = new List<(int Id, int Ref, Amounts A)>();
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

                // Вес — сумма показателей по всем измерителям (этап 3, 27.09.2026; прежде масса + номинал + количество).
                subWeights[wi] = substances[wi].Amounts.WorkWeight;
            }

            var substanceWork = SplitWork(ReadLabor(conn, tx, workId), subWeights);
            var substanceLabour = new double[substances.Count];   // доли «Работы выполнена» – в Ов субъекта (08.10.2026)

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
                        substanceLabour[wi] = addedSub[pi];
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
                //
                // ВЕЩЕСТВО — В ИЗМЕРИТЕЛЕ ИСХОДНОГО ОБЪЕКТА (решение пользователя, 26.09.2026; этап 3,
                // 27.09.2026): величины берутся из запроса по всем измерителям (DecomposePartInput.Amounts),
                // масса — лишь один из них. Количество — прежним правилом: сохраняющий показатель есть —
                // ноль, иначе количество состава, иначе (номинал есть — ноль) единица.
                var vAmounts = v.Amounts;
                var vQty = v.Chosen || restCount == 1
                    ? 0
                    : Measures.Conserved.Any(m => vAmounts.Value(m) > 0m)
                        ? 0
                        : v.Quantity > 0 ? v.Quantity : (vAmounts.Value(Measures.Sum) > 0m ? 0 : 1);
                vAmounts = vAmounts.With(Measures.Qty, vQty);

                // «Наследует» — ссылка на объект-лист состава, из которого вещество извлечено
                // ОДНОЗНАЧНО (единственный источник). Если вещество схлопнуто из нескольких
                // одинаковых листов, SourceId пуст — наследование не пишем (происхождение
                // неоднозначно), как договорено для «Разобрать».
                var vid = InsertTx(conn, tx, TblObjects, ObjectFields(vAmounts,
                    ("Субъект", OleDbType.Integer, subj),
                    ("Объект", OleDbType.Integer, vRef),
                    ("Дата создания", OleDbType.DBTimeStamp, opTime),
                    (WorkTimeRule.Column, OleDbType.Double, substanceWork[vi]),
                    ("Составной", OleDbType.Boolean, false),
                    ("Сложный", OleDbType.Boolean, false),
                    ("Наследует", OleDbType.Integer, v.SourceId),
                    ("Плановый", OleDbType.Boolean, kind)));
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, incomePhaseId), ("Объект", OleDbType.Integer, vid));
                CreditLabour(tx, subj, vid, substanceLabour[vi]);

                var item = (vid, vRef, vAmounts);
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
                    InsertRowTx(conn, tx, TblRecords,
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
                        "Остаток должен получить новое название: прежнее осталось у нетронутой "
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
                var restoredWork = Labor.Zero;
                foreach (var v in rest)
                {
                    restoredWork += ReadLabor(conn, tx, v.Id);
                }

                // ВЕЛИЧИНЫ ОСТАТКА (этап 3, 27.09.2026): задан restValues — из него по всем измерителям;
                // иначе — суммы оставшихся веществ, масса — заданная (restMass) либо та же сумма.
                var restSum = rest.Aggregate(Amounts.Empty, (acc, v) => acc.Plus(v.A));
                var restoredAmounts = restValues
                    ?? (restMass is null ? restSum : restSum.With(Measures.Mass, (decimal)restMass.Value));
                restoredAmounts = OldTripleToZero(restoredAmounts.With(Measures.Qty, 0m));

                var restoredId = InsertTx(conn, tx, TblObjects, ObjectFields(restoredAmounts,
                    ("Субъект", OleDbType.Integer, subj),
                    ("Объект", OleDbType.Integer, restRef),
                    ("Дата создания", OleDbType.DBTimeStamp, opTime),
                    (WorkTimeRule.Column, OleDbType.Double, restoredWork),
                    ("Составной", OleDbType.Boolean, false),
                    ("Сложный", OleDbType.Boolean, true),
                    ("Плановый", OleDbType.Boolean, kind)));
                InsertRowTx(conn, tx, TblRecords,
                    ("Фаза", OleDbType.Integer, mergeIncome), ("Объект", OleDbType.Integer, restoredId));
            }

            // (4) Выбранные вещества — обычное авто-соединение с одинаковыми объектами. Величины — по всем
            // измерителям (этап 6 «новых измерителей», 02.10.2026): тройка теряла объём, длину и площадь.
            step = "авто-соединение";
            foreach (var v in chosen)
            {
                MergeIdentical(conn, tx, subj, blockId, regDate, v.Id, v.Ref, opTime,
                    v.A.NullsToZero(), isFuture: kind);
            }

            // ОСТАТОК ИЗ ОДНОГО ВЕЩЕСТВА — САМО ЭТО ВЕЩЕСТВО (решение пользователя, 11.09.2026): он
            // простой, носит своё название и, как всякий новый объект, авто-соединяется с
            // одноимённым: из «Воды» извлекли водород — остался «Кислород», и если «Кислород» в базе
            // уже есть, они сливаются. Прежде такой остаток оставался отдельной кучей рядом с тёзкой.
            if (rest.Count == 1)
            {
                var sole = rest[0];
                MergeIdentical(conn, tx, subj, blockId, regDate, sole.Id, sole.Ref, opTime,
                    sole.A.NullsToZero(), isFuture: kind);
            }

            // Кто ушёл в операцию целиком — тот больше не резерв: вторую половину
            // освобождаем здесь же (решение пользователя, 12.09.2026, п. 11 ТЗ).
            ReleaseLostReservesOfBlock(conn, tx, blockId, opTime);

            // Новые объекты операции ищут двойников для резерва (решение пользователя, 17.09.2026).
            AutoReserveOfBlock(conn, tx, blockId);

            CommitTx(conn, tx);
        }
        catch (Exception ex)
        {
            try { tx.Rollback(); } catch { }
            if (ex is AutoMergeStructureException) throw new AutoMergeStructureException(ex.Message);
            throw new InvalidOperationException($"Не удалось разложить объект на вещества (шаг: {step}). {ex.Message}", ex);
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
        double? resultMass = null, double addedWork = 0d, int? resultQty = null, Amounts? resultValues = null,
        int? replacesOperationId = null, int? initiatorSubjectId = null)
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

        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            if (replacesOperationId is int original)
                UndoLatestOperationTx(conn, tx, original, 7, initiatorSubjectId);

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
            // Величины исходного — по всем измерителям (этап 6 «новых измерителей», 02.10.2026): и
            // запрет несовместимого итога, и цена видят объём, длину и площадь. Пустое количество больше
            // не считается единицей: у нештучного его нет, и цена шла бы за «штуку».
            var (srcRef, srcA) = ReadObjectRefAmounts(conn, tx, sourceId);
            var srcMass = srcA.Mass ?? 0d;
            var srcSum = srcA.Value(Measures.Sum);

            // МАССУ МОГ ЗАДАТЬ ПОЛЬЗОВАТЕЛЬ. Расплавленный объект — ВЕСОВОЙ: количество у него
            // ноль, и числом служит масса. У составного объекта массы может не быть вовсе
            // («Собрать» даёт штуку без массы) — и тогда результат выходил бы либо вообще без
            // числового значения, либо (если у него есть номинал) ДЕНЕЖНЫМ, чего расплавление
            // делать не вправе. Поэтому массу требуем всегда, а окно её спрашивает.
            // ШТУЧНЫЙ РЕЗУЛЬТАТ — ПО ВЫБОРУ ПОЛЬЗОВАТЕЛЯ (решение пользователя, 06.09.2026): окно
            // передаёт количество, и тогда числом служит оно, а массы у результата нет.
            // Величины итога по всем измерителям — общим правилом плавки (см. MeltResultAmounts;
            // этап 3, 27.09.2026): измеритель итога — любой сохраняющий величину.
            var resultAmounts = MeltResultAmounts(resultValues, resultQty, resultMass, resultSum,
                srcMass, srcSum, "Расплавленный");
            ForbidMeltMeasure(conn, tx, srcRef, srcA, resultAmounts);
            GuardMeltFactorTx(conn, tx, sourceId, srcRef, srcA, resultAmounts, resultName);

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
                    new[] { (srcRef, srcA.ZerosToNull()) },
                    new[] { (newRef, IsNewCatalogName(name, newNameCreated, createdNames), resultAmounts.ZerosToNull()) },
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
            InsertRowTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, expensePhaseId), ("Объект", OleDbType.Integer, sourceId));
            SetDeparted(conn, tx, TblObjects, sourceId, opTime);
            // РАСПЛАВЛЕНИЕ: партии источника выбывают — состав расплава однороден (см. Lots).
            DepartLots(conn, tx, sourceId, opTime);
            WritePhaseValues(conn, tx, TblPhaseValues, expensePhaseId, expensePhaseValues);

            step = "новый объект";
            // Измеритель — по выбору окна: штучный (количество, сохраняющих показателей нет) либо
            // весовой/объёмный/… (количество 0, число — величина); все измерители — из resultAmounts.
            var newId = InsertTx(conn, tx, TblObjects, ObjectFields(resultAmounts,
                ("Субъект", OleDbType.Integer, subj),
                ("Объект", OleDbType.Integer, newRef),
                ("Дата создания", OleDbType.DBTimeStamp, opTime),
                // РАБОЧЕЕ ВРЕМЯ ПРИ РАСПЛАВЛЕНИИ НЕ МЕНЯЕТСЯ (правило «е»): вещь одна и та
                // же, из неё ничего не ушло и в неё ничего не добавилось — расплавили лишь
                // её устройство. Прибавляется только труд, вложенный в самой этой операции
                // (строка «Работа выполнена»): выход один, и вся прибавка идёт ему.
                (WorkTimeRule.Column, OleDbType.Double,
                    ReadLabor(conn, tx, sourceId)),
                ("Составной", OleDbType.Boolean, false), // элементарный
                ("Сложный", OleDbType.Boolean, true),    // сложный
                ("Плановый", OleDbType.Boolean, isPlanned)));


            step = "фаза-приход";
            var incomePhaseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));
            InsertRowTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, incomePhaseId), ("Объект", OleDbType.Integer, newId));
            CreditLabour(tx, subj, newId, addedWork);   // «Работа выполнена» – в Ов субъекта (08.10.2026)
            WritePhaseValues(conn, tx, TblPhaseValues, incomePhaseId, incomePhaseValues);
            WriteOperationValues(conn, tx, TblOperationValues, opId, operationValues);

            // Склейка с одноимёнными — и у планового объекта (решение пользователя, 11.09.2026).
            step = "авто-соединение";
            // Величины — записанные, по всем измерителям (этап 6 «новых измерителей», 02.10.2026).
            var (objRef2, a2) = ReadObjectRefAmounts(conn, tx, newId);
            MergeIdentical(conn, tx, subj, blockId, regDate, newId, objRef2, opTime,
                a2.NullsToZero(), isFuture: isPlanned);

            // Кто ушёл в операцию целиком — тот больше не резерв: вторую половину
            // освобождаем здесь же (решение пользователя, 12.09.2026, п. 11 ТЗ).
            ReleaseLostReservesOfBlock(conn, tx, blockId, opTime);

            // Новые объекты операции ищут двойников для резерва (решение пользователя, 17.09.2026).
            AutoReserveOfBlock(conn, tx, blockId);

            ApplyStagedFactorsTx(conn, tx);   // коэффициент, вычисленный окном, – в транзакции операции (08.10.2026)
            CommitTx(conn, tx);
        }
        catch (Exception ex)
        {
            try { tx.Rollback(); } catch { }
            if (ex is AutoMergeStructureException) throw new AutoMergeStructureException(ex.Message);
            throw new InvalidOperationException($"Не удалось расплавить объект (шаг: {step}). {ex.Message}", ex);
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
        double addedWork = 0d, double? resultMass = null, int? resultQty = null, Amounts? resultValues = null,
        int? replacesOperationId = null, int? initiatorSubjectId = null)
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

        using var conn = OpenConnection();
        using var tx = BeginTx(conn);
        try
        {
            if (replacesOperationId is int original)
                UndoLatestOperationTx(conn, tx, original, 6, initiatorSubjectId);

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
            // Величины исходного — по всем измерителям (этап 6 «новых измерителей», 02.10.2026); количество –
            // проверенное выше (пусто читалось единицей).
            var (srcRef, srcA) = ReadObjectRefAmounts(conn, tx, sourceId);
            srcA = srcA.With(Measures.Qty, qty);
            var srcMass = srcA.Mass ?? 0d;
            var srcSum = srcA.Value(Measures.Sum);

            // МАССУ РЕЗУЛЬТАТА ЗАДАЁТ ПОЛЬЗОВАТЕЛЬ. Сплав — вещество, и меряется он массой:
            // количество результату пишется 0, и СЛОЖНОМУ, и ПРОСТОМУ (решение пользователя;
            // простота при этом сохраняется — меняется измеритель, а не природа вещи).
            // Операция требует количества больше 1, то есть исходный объект ШТУЧНЫЙ, а у
            // штучного массы не бывает вовсе — без заданной массы результат вышел бы вообще
            // без числового значения (ни штучный, ни весовой, ни денежный), причём молча.
            // Поэтому массу требуем, а окно её спрашивает — тем же порядком, что и «Расплавить».
            // ШТУЧНЫЙ РЕЗУЛЬТАТ — ПО ВЫБОРУ ПОЛЬЗОВАТЕЛЯ (решение пользователя, 06.09.2026): окно
            // передаёт количество, и тогда числом служит оно, а массы у результата нет.
            // Величины итога по всем измерителям — общим правилом плавки (см. MeltResultAmounts;
            // этап 3, 27.09.2026).
            var resultAmounts = MeltResultAmounts(resultValues, resultQty, resultMass, resultSum,
                srcMass, srcSum, "Сплавленный");
            ForbidMeltMeasure(conn, tx, srcRef, srcA, resultAmounts);
            GuardMeltFactorTx(conn, tx, sourceId, srcRef, srcA, resultAmounts, resultName);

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
                    new[] { (srcRef, srcA.ZerosToNull()) },
                    new[] { (newRef, IsNewCatalogName(name, newNameCreated, createdNames), resultAmounts.ZerosToNull()) },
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
            InsertRowTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, expensePhaseId), ("Объект", OleDbType.Integer, sourceId));
            SetDeparted(conn, tx, TblObjects, sourceId, opTime);
            // РАСПЛАВЛЕНИЕ: партии источника выбывают — состав расплава однороден (см. Lots).
            DepartLots(conn, tx, sourceId, opTime);
            WritePhaseValues(conn, tx, TblPhaseValues, expensePhaseId, expensePhaseValues);

            step = "новый объект";
            // Измеритель — по выбору окна: штучный (количество, сохраняющих показателей нет) либо
            // весовой/объёмный/… (количество 0, число — величина; заданная пользователем либо исходная,
            // см. проверку выше); все измерители — из resultAmounts. Тип «сложный/простой» переходит
            // от исходного без изменений (см. ниже): плавление меняет измеритель, а не природу вещи.
            var newId = InsertTx(conn, tx, TblObjects, ObjectFields(resultAmounts,
                ("Субъект", OleDbType.Integer, subj),
                ("Объект", OleDbType.Integer, newRef),
                ("Дата создания", OleDbType.DBTimeStamp, opTime),
                // Сплавляются ЕДИНИЦЫ ОДНОЙ КУЧИ: вещь остаётся той же, весь её труд переходит
                // в сплав (правило «д» — суммирование, здесь слагаемое одно). Плюс труд,
                // вложенный в самой этой операции (строка «Работа выполнена»): выход один.
                (WorkTimeRule.Column, OleDbType.Double,
                    ReadLabor(conn, tx, sourceId)),
                ("Составной", OleDbType.Boolean, false),   // элементарный
                ("Сложный", OleDbType.Boolean, complex),   // сложный/простой — как у исходного
                ("Плановый", OleDbType.Boolean, isPlanned)));


            step = "фаза-приход";
            var incomePhaseId = InsertTx(conn, tx, TblPhase,
                ("Операция", OleDbType.Integer, opId), ("Расход", OleDbType.Boolean, false));
            InsertRowTx(conn, tx, TblRecords,
                ("Фаза", OleDbType.Integer, incomePhaseId), ("Объект", OleDbType.Integer, newId));
            CreditLabour(tx, subj, newId, addedWork);   // «Работа выполнена» – в Ов субъекта (08.10.2026)
            WritePhaseValues(conn, tx, TblPhaseValues, incomePhaseId, incomePhaseValues);
            WriteOperationValues(conn, tx, TblOperationValues, opId, operationValues);

            // Склейка с одноимёнными — и у планового объекта (решение пользователя, 11.09.2026).
            step = "авто-соединение";
            // Величины — записанные, по всем измерителям (этап 6 «новых измерителей», 02.10.2026).
            var (objRef2, a2) = ReadObjectRefAmounts(conn, tx, newId);
            MergeIdentical(conn, tx, subj, blockId, regDate, newId, objRef2, opTime,
                a2.NullsToZero(), isFuture: isPlanned);

            // Кто ушёл в операцию целиком — тот больше не резерв: вторую половину
            // освобождаем здесь же (решение пользователя, 12.09.2026, п. 11 ТЗ).
            ReleaseLostReservesOfBlock(conn, tx, blockId, opTime);

            // Новые объекты операции ищут двойников для резерва (решение пользователя, 17.09.2026).
            AutoReserveOfBlock(conn, tx, blockId);

            ApplyStagedFactorsTx(conn, tx);   // коэффициент, вычисленный окном, – в транзакции операции (08.10.2026)
            CommitTx(conn, tx);
        }
        catch (Exception ex)
        {
            try { tx.Rollback(); } catch { }
            if (ex is AutoMergeStructureException) throw new AutoMergeStructureException(ex.Message);
            throw new InvalidOperationException($"Не удалось сплавить объект (шаг: {step}). {ex.Message}", ex);
        }
    }

    /// <summary>
    /// ВЕЛИЧИНЫ ИТОГА ПЛАВКИ (этап 3, 27.09.2026). Задан <paramref name="resultValues"/> — итог по всем
    /// измерителям из него (номинал не задан — исходный, как и прежде у resultSum); иначе прежним
    /// порядком: штучный итог (resultQty > 0) — количество без массы, весовой — масса заданная либо
    /// исходная, номинал — заданный либо исходный. Нештучный итог обязан нести СОХРАНЯЮЩИЙ показатель
    /// хотя бы в одну хранимую долю (прежде — только массу): сравниваем в долях, а не с нулём, потому
    /// что величина пишется округлённой, и число мельче доли легло бы в базу нулём — объект прошёл бы
    /// проверку и остался без числового значения.
    /// </summary>
    private static Amounts MeltResultAmounts(Amounts? resultValues, int? resultQty, double? resultMass,
        decimal? resultSum, double srcMass, decimal srcSum, string resultWord)
    {
        Amounts result;
        bool byCount;
        if (resultValues is { } given)
        {
            byCount = given.Value(Measures.Qty) > 0m;
            result = given.With(Measures.Sum, given[Measures.Sum] ?? srcSum);
        }
        else
        {
            byCount = resultQty is > 0;
            result = Amounts.Empty
                .With(Measures.Qty, byCount ? resultQty!.Value : 0)
                .With(Measures.Mass, (decimal)(byCount ? 0d : (resultMass ?? srcMass)))
                .With(Measures.Sum, resultSum ?? srcSum);
        }

        if (!byCount && !Measures.Conserved.Any(m => m.Units(result[m]) != 0L))
        {
            throw new InvalidOperationException(resultValues is null
                ? $"{resultWord} объект – весовой, а массы у него не будет. "
                    + "Задайте массу результата либо количество."
                : $"{resultWord} объект – не штучный, а величины (массы, объёма, длины или площади) "
                    + "у него не будет. Задайте величину результата либо количество.");
        }

        return OldTripleToZero(result);
    }

    /// <summary>
    /// НЕСОВМЕСТИМЫЙ ИТОГ ПЛАВКИ (решение пользователя, 01.10.2026; страховка – окно проверяет то же):
    /// объём, длина и площадь между собой не переводятся – итог допустим, если его измеритель у
    /// исходного есть либо у собственного измерителя исходного («Фт» эталона) есть с ним прямая пара.
    /// </summary>
    private static void ForbidMeltMeasure(OleDbConnection conn, OleDbTransaction tx, int srcRef,
        Amounts source, Amounts result)
    {
        if (MeasureConversion.ResultMeasure(result) is { } resultMeasure
            && MeasureOfObjectTx(conn, tx, srcRef, source) is { } own
            && !MeasureConversion.Joins(own, source, resultMeasure))
        {
            throw new InvalidOperationException(
                MeasureConversion.MeltMessage(ReadCatalogName(conn, tx, srcRef), own, resultMeasure));
        }
    }

    /// <summary>
    /// Прежняя тройка (количество, масса, номинал) — числами, а не пустотой: так эти места писали её и
    /// до перечня измерителей, и списки с отборами видят то же самое (этап 3, 27.09.2026). Новые
    /// измерители остаются пустыми, пока не заданы.
    /// </summary>
    private static Amounts OldTripleToZero(Amounts a)
        => a.With(Measures.Qty, a.Value(Measures.Qty))
            .With(Measures.Mass, a.Value(Measures.Mass))
            .With(Measures.Sum, a.Value(Measures.Sum));
}
