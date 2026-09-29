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
/// ИСТОРИЯ ОБЪЕКТА, ВЛОЖЕННОСТЬ И ВЕЩЕСТВЕННЫЙ СОСТАВ.
///
/// Часть общего класса доступа к базе: файл AccessReferenceRepository.cs разросся до
/// пятнадцати тысяч строк, и разбирать в нём что-либо стало нельзя. Деление ПО СМЫСЛУ,
/// а не по размеру: в одной части — одно дело.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    public IReadOnlyList<int> GetSurvivingDescendants(int objectId)
    {
        const string TblObjects = "Объекты";

        // Предохранитель от зацикливания на битых данных: обход и так ограничен
        // множеством посещённых, но глубину лучше иметь конечную.
        const int MaxSteps = 10000;

        var result = new List<int>();
        using var conn = OpenConnection();

        var visited = new HashSet<int>();

        // Вместе с объектом несём МНОЖИТЕЛЬ — какая доля исходной массы досталась этой
        // ветви. null означает «долю посчитать не удалось» (где-то по пути не заполнена
        // масса): такие части покажутся с вопросительным знаком, но соседние ветви, где
        // масса известна, посчитаются как обычно.
        var queue = new Queue<int>();
        queue.Enqueue(objectId);
        visited.Add(objectId);

        var steps = 0;
        while (queue.Count > 0 && steps++ < MaxSteps)
        {
            var id = queue.Dequeue();

            bool present;
            int objRef;
            using (var cmd = new OleDbCommand(
                $"SELECT [Дата выбытия], [Объект] FROM {Q(TblObjects)} WHERE [ID] = ?", conn))
            {
                cmd.Parameters.Add("?", OleDbType.Integer).Value = id;
                using var r = cmd.ExecuteReader();
                if (!r.Read())
                {
                    continue;
                }

                present = r["Дата выбытия"] is null or DBNull;
                objRef = r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]);
            }

            // В наличии — дальше идти некуда: объект ещё не израсходован, это лист.
            if (present)
            {
                if (!result.Contains(id))
                {
                    result.Add(id);
                }

                continue;
            }

            // Объект выбыл — значит, его израсходовала какая-то операция; её приход
            // и есть его потомки.
            var link = FindPhaseOperation(conn, id, expense: true);
            if (link.OperationId == 0)
            {
                continue;
            }

            foreach (var child in RelatedByOperation(conn, id, objRef, link.OperationId, link.Number, forward: true))
            {
                if (child != id && visited.Add(child))
                {
                    queue.Enqueue(child);
                }
            }
        }

        return result;
    }

    public DateTime? GetLatestArrival(IReadOnlyList<int> objectIds)
    {
        const string TblObjects = "Объекты";

        if (objectIds is null || objectIds.Count == 0)
        {
            return null;
        }

        var idList = string.Join(",", objectIds);
        using var conn = OpenConnection();
        using var cmd = new OleDbCommand(
            $"SELECT MAX([Дата создания]) FROM {Q(TblObjects)} WHERE [ID] IN ({idList})", conn);
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? null : Convert.ToDateTime(v);
    }

    public ObjectHistoryItem? GetObjectHistory(int objectId, bool forward, int maxDepth = 12,
        IReadOnlyCollection<int>? stopAt = null)
    {
        using var conn = OpenConnection();

        // СЧЁТ УЗЛОВ — ПРЕДОХРАНИТЕЛЬ. Глубина больше не тратится на сквозные шаги (они
        // уровня не образуют), и одной глубиной обход теперь не ограничен: длинная цепочка
        // передач или широкая история могут дать очень много узлов, а каждый узел — это
        // обращения к базе. Ветвление при этом ограничено набором ТЕКУЩЕЙ ветви, так что
        // зацикливания нет; предохранитель нужен от размера, а не от петли.
        var budget = new[] { 5000 };

        // ВЛОЖЕННОСТЬ МНОЖЕСТВЕННОГО ОБЪЕКТА — ПО ПАРАМЕТРУ СИСТЕМЫ (решение пользователя,
        // 10.09.2026): по куче целиком либо по одной штуке, выбранной методом выбытия. Штуку
        // называют партии (см. SingleUnitOf). «История объекта» (stopAt не задан) этого не
        // касается — там показываются события как есть.
        //
        // У ОДНОРОДНОЙ КУЧИ (партий нет, все штуки одинаковы) остаётся сама куча: части в
        // штуке — доля целого, а долями составных частей не бывает.
        var startId = stopAt is not null && !forward
                      && AL.Services.UserSettings.Current.CompositionForSingleUnit
            ? SingleUnitOf(conn, null, objectId).Id
            : objectId;

        var tree = BuildHistory(conn, startId, forward, maxDepth, new HashSet<int>(), isChange: false,
            stopAt, budget);

        // ШТУКА — ПОД НАЗВАНИЕМ КУЧИ (тест пользователя № 25, 14.09.2026). Исток штуки может носить
        // прежнее название (куча «Объект 5» сложена из переименованных «1-2» и «3-4»), и окно
        // называлось «Составные части: Объект 1-2», хотя смотрят объект 5. Смотрят штуку объекта 5 —
        // она «Объект 5», 1 шт.; номер узла (по нему ищутся части) остаётся штукиным.
        return tree is not null && startId != objectId && ReadHistoryObject(conn, objectId) is { } heap
            ? tree with { Name = heap.Name, Quantity = 1 }
            : tree;
    }

    private ObjectHistoryItem? BuildHistory(OleDbConnection conn, int objectId, bool forward,
        int depthLeft, HashSet<int> path, bool isChange, IReadOnlyCollection<int>? stopAt,
        int[] budget)
    {
        if (budget[0] <= 0)
        {
            return null;
        }

        budget[0]--;

        // НАБОР ТЕКУЩЕЙ ВЕТВИ, А НЕ ВСЕГО ОБХОДА. Общий набор молча вырезал вторую ветвь
        // «ромба»: слиток разрезан на две части, части сплавлены обратно — у первой части
        // предок нарисован, у второй предков «нет вовсе». Ровно так же устроен обход
        // вещественного состава, и там это объяснено теми же словами.
        if (!path.Add(objectId))
        {
            return null;
        }

        try
        {
            return BuildHistoryCore(conn, objectId, forward, depthLeft, path, isChange, stopAt, budget);
        }
        finally
        {
            path.Remove(objectId);
        }
    }

    private ObjectHistoryItem? BuildHistoryCore(OleDbConnection conn, int objectId, bool forward,
        int depthLeft, HashSet<int> path, bool isChange, IReadOnlyCollection<int>? stopAt,
        int[] budget)
    {
        var info = ReadHistoryObject(conn, objectId);
        if (info is null)
        {
            return null;
        }

        var (name, editDate, objRef, composite, complex, planned, subject, qty, mass, sum,
            obligation, departed, work, reserved) = info.Value;

        // Номер операции показывается тот, которой объект получен.
        var created = FindPhaseOperation(conn, objectId, expense: false);
        var children = new List<ObjectHistoryItem>();

        // Вложенность (stopAt задан, идём к предкам): часть, воссозданная РАЗБОРКОЙ, несёт
        // «Наследует» — ссылку на своё прежнее «я», у которого есть исходное соединение.
        // Вещественный состав берём по нему, а не обрываем ветвь. Наследование пишется только
        // разборкой и разложением: в остальных случаях предок берётся по связке
        // «объект – фаза – операция».
        // История (stopAt == null) «Наследует» не смотрит — там «отец» законный предок.
        var inherits = stopAt is not null && !forward ? ReadInherits(conn, objectId) : null;

        // «РАЗДЕЛИТЬ ПО КОЛИЧЕСТВУ» СОСТАВ СОХРАНЯЕТ — и устанавливается это по связке
        // «объект – фаза – операция», без записи наследования (см. SplitKeepsComposition).
        // Условие ТО ЖЕ, при котором читается «Наследует» (stopAt задан, идём к предкам):
        // в «Истории объекта» наследование не читается вовсе, и там нельзя отличить
        // отделённую сборку от части, воссозданной разборкой, — уровень бы пропал.
        var splitKept = inherits is null && stopAt is not null && !forward
            && SplitKeepsComposition(created.Number, created.Creation, composite);

        // ПОСЛАБЛЕНИЕ ПО «НАСЛЕДУЕТ» — ТОЛЬКО ДЛЯ РАЗБОРКИ. Наследование пишется в ДВУХ
        // случаях: разборка объекта (часть наследует своё прежнее «я») и разложение на
        // вещества (вещество наследует элементарный объект, из которого извлечено). Первое
        // — тот же объект, и по ссылке лежит его законный состав. ВТОРОЕ — другой объект:
        // идти по этой ссылке значит выдать за состав вещества происхождение совсем другой
        // вещи, да ещё, при обмене, из учёта другого субъекта. Прежде послабление давалось
        // по самому факту наличия ссылки, и обрыв на «Разложить» не срабатывал никогда.
        var inheritExempt = inherits is not null && created.Number is 3 or 4;

        // СОСТАВ КУЧИ ПО ПАРТИЯМ (см. Lots, решение пользователя 08.09.2026): известно, из
        // каких именно объектов сложено количество, — структура в куче не потеряна, а
        // отделённая часть знает своё происхождение. Только в структурном обходе: история
        // показывает события как есть.
        var lotOrigins = stopAt is not null && !forward
            ? LotOriginsOf(conn, objectId)
            : new List<(int Origin, bool Partial)>();
        var lotsKnown = lotOrigins.Count > 0;

        // ПРАВИЛА «СТРУКТУРА ПОТЕРЯНА В КУЧЕ» БОЛЬШЕ НЕТ (решение пользователя, 10.09.2026):
        // куча ничего не теряет — происхождение штук помнят партии, а какая штука уйдёт
        // первой, говорит метод выбытия. Настоящая потеря одна — разрезание составного
        // объекта, и её даёт обрыв ветви на операции из stopAt.
        var truncated = false;

        // Ветвь может обрываться на определённых операциях (см. stopAt). Часть, воссозданную
        // разборкой, не обрываем — её состав лежит по ссылке; отделённую сборку тоже — её
        // состав выше по цепочке; часть с известными партиями — тоже.
        //
        // СТРУКТУРА ПОТЕРЯНА (решение пользователя, 18.09.2026): объект получен разрезанием,
        // плавкой, расплавкой или разложением СОСТАВНОГО — ветвь обрывается и при известных
        // партиях. Партии говорят, от чего кусок отрезан, но кусок — часть объектов, а не целые:
        // половина разрезанного гаража показывала под собой весь гараж с машинами. Что внутри
        // куска, не выводится — отчёт покажет строку вопросов.
        var structureLost = !inheritExempt && stopAt is not null && !forward
            && created.Number is 3 or 6 or 7 or 8 && stopAt.Contains(created.Number)
            && RelatedByOperation(conn, objectId, objRef, created.OperationId, created.Number, forward: false)
                .Any(id => id != objectId && ReadHistoryObject(conn, id)?.Composite == true);

        var stopped = structureLost || (!inheritExempt && !splitKept && !lotsKnown
            && stopAt is not null && created.Number > 0 && stopAt.Contains(created.Number));

        // ПРЕДОК ПОТЕРЯН ПО ДОРОГЕ: обход его не отдал (кончился счёт узлов, ветвь замкнулась,
        // строки объекта нет) — части известны не все.
        var lost = false;

        // ⚠️ ПРЕЖНЕЕ «Я» — ЭТО ТОТ ЖЕ ОБЪЕКТ, И СОСТАВ У НЕГО ТОТ ЖЕ. Спускаемся в него как в
        // узел-изменение: уровня он не образует, а его состав определяется теми же правилами,
        // какими определяется состав любого объекта, — и через сколько бы разборок он ни
        // прошёл, разбираться в этом будет тот же обход.
        //
        // ⚠️ ПРЕЖДЕ ЗДЕСЬ БРАЛАСЬ ОПЕРАЦИЯ, СОЗДАВШАЯ ПРЕЖНЕЕ «Я», И ЭТО БЫЛА ГРУБАЯ ОШИБКА
        // (замечено пользователем). Расчёт был на то, что прежнее «я» родилось СБОРКОЙ, и
        // тогда её вход и есть состав. Но родиться оно могло и РАЗБОРКОЙ — тогда на входе
        // стои́т объект, ИЗ КОТОРОГО часть вынули, и Система выдавала его за содержимое части:
        // в «Объекте 3», однажды вынутом из «Объекта 3-4», показывался «Объект 3-4», а в нём —
        // «Объект 4», давно вынутый и живущий отдельно. Ошибка накапливалась с каждой новой
        // разборкой: цепочка «Наследует» длинная, а смотрели на один шаг назад.
        if (depthLeft > 0 && !stopped && !forward && inherits is int origId)
        {
            var previous = BuildHistory(conn, origId, forward, depthLeft, path, isChange: true,
                stopAt, budget);
            lost |= previous is null;
            if (previous is not null)
            {
                // Обрезанную ветвь прежнего «я» не теряем (то же при схлопывании узла-изменения ниже).
                truncated |= previous.Truncated;
                lost |= previous.PartsUnknown;

                foreach (var part in previous.Children)
                {
                    if (children.All(c => c.ObjectId != part.ObjectId))
                    {
                        children.Add(part);
                    }
                }
            }
        }
        else if (depthLeft > 0 && !stopped && !forward && lotsKnown && created.Number == 4)
        {
            // ДЕЛЕНИЕ КУЧИ УРОВНЯ НЕ ОБРАЗУЕТ (ошибка, найденная пользователем 14.09.2026).
            // «Разделить по количеству» (и авто-разделение при изъятии части) отделяет ТЕ ЖЕ
            // штуки: исток по партиям — это прежняя куча, а не часть отделённого объекта. Прежде
            // исток шёл настоящим поколением, и стол, отделённый от кучи в два стола, показывался
            // составленным из «Стола» 2 шт.; разборка такого пути не находила соединения. Теперь
            // исток — узел-изменение: глубины не тратит, строки не даёт, отдаёт наверх своих детей.
            foreach (var (origin, _) in lotOrigins)
            {
                var unit = BuildHistory(conn, origin, forward, depthLeft, path, isChange: true, stopAt, budget);
                if (unit is null)
                {
                    lost = true;
                    continue;
                }

                truncated |= unit.Truncated;
                lost |= unit.PartsUnknown;

                // ЧАСТИ — В ДОЛЕ ОТДЕЛЁННЫХ ШТУК (решение пользователя, 18.09.2026): у стола,
                // отделённого от кучи в два стола, половина ножек кучи, а не все восемь.
                var share = LotShareOf(conn, objectId, origin);
                foreach (var grand in unit.Children)
                {
                    if (children.All(c => c.ObjectId != grand.ObjectId))
                    {
                        children.Add(share is double s ? Scaled(grand, s) : grand);
                    }
                }
            }
        }
        else if (depthLeft > 0 && !stopped && !forward && lotsKnown)
        {
            // СПУСК ПО ПАРТИЯМ: детьми кучи (или отделённой части) становятся её истоки —
            // те самые объекты, что сложили количество, каждый настоящим поколением.
            foreach (var (origin, _) in lotOrigins)
            {
                // ШТУКА КУЧИ СО СВОИМ СОСТАВОМ УРОВНЯ НЕ ОБРАЗУЕТ (тест пользователя № 25, 14.09.2026).
                // Куча из двух «Объектов 5», собранных из 1+2 и 3+4, показывалась «5 → 1-2 → 1, 2;
                // 3-4 → 3, 4»: штуки шли поколением, да ещё под прежними названиями. Части кучи — части
                // её штук: под кучей сразу 1, 2, 3, 4. Штука без состава (болты, сложенные в кучу)
                // остаётся узлом, как прежде. Только для авто-соединения куч (20): у разрезания и
                // деления исток — целое, от которого отделена часть, а не штука кучи.
                var unitIsLevel = created.Number != 20;
                var child = BuildHistory(conn, origin, forward, unitIsLevel ? depthLeft - 1 : depthLeft, path,
                    isChange: false, stopAt, budget);
                if (child is null)
                {
                    lost = true;
                    continue;
                }

                if (!unitIsLevel && child.Children.Count > 0)
                {
                    truncated |= child.Truncated;
                    lost |= child.PartsUnknown;
                    foreach (var grand in child.Children)
                    {
                        if (children.All(c => c.ObjectId != grand.ObjectId))
                        {
                            children.Add(grand);
                        }
                    }

                    continue;
                }

                if (children.All(c => c.ObjectId != child.ObjectId))
                {
                    children.Add(child);
                }
            }
        }
        else if (depthLeft > 0 && !stopped)
        {
            // Куда смотреть за связями: назад — в расход создавшей операции, вперёд —
            // в приход операции, которая объект израсходовала.
            var link = forward
                ? FindPhaseOperation(conn, objectId, expense: true)
                : created;

            if (link.OperationId != 0)
            {
                var related = RelatedByOperation(conn, objectId, objRef, link.OperationId, link.Number, forward);

                // ТОТ ЖЕ ОБЪЕКТ, А НЕ ЕГО ЧАСТЬ — узел-изменение (в дереве он не образует уровня).
                // Список ОДИН на всю Систему (см. PassThroughOperations): им же идёт вверх поиск
                // соединения при разборке. Прежде здесь стояли только «Изменить» и
                // «Актуализировать», и после ПЕРЕДАЧИ составного объекта дерево показывало лишний
                // уровень («объект у прежнего хозяина»), а разборка тот же уровень пропускала —
                // пути частей разъезжались, и изымалась не та часть.
                var childIsChange = PassThroughOperations.Contains(link.Number) || splitKept;

                foreach (var id in related)
                {
                    if (id == objectId)
                    {
                        continue;
                    }

                    // ГЛУБИНУ ТРАТИМ ТОЛЬКО НА НАСТОЯЩИЕ ПОКОЛЕНИЯ. Узел-изменение — тот же
                    // объект на шаг назад, уровня он не образует; прежде он съедал уровень
                    // наравне с поколением, и объект, двенадцать раз переданный между
                    // субъектами, исчерпывал глубину, не показав ни одного предка.
                    var child = BuildHistory(conn, id, forward,
                        childIsChange ? depthLeft : depthLeft - 1, path, childIsChange, stopAt, budget);
                    if (child is null)
                    {
                        lost = true;
                        continue;
                    }

                    // ВЛОЖЕННОСТЬ И ВЕЩЕСТВЕННОСТЬ СКВОЗНЫХ ОПЕРАЦИЙ НЕ ЗАМЕЧАЮТ (правило
                    // пользователя): «для Истории передача — этап существования объекта, она
                    // должна присутствовать; для вложенности и вещественности передача —
                    // ничто, её нужно опускать». Поэтому в структурном обходе (stopAt задан)
                    // узел-изменение не даёт строки, а отдаёт наверх своих детей. Прежде он
                    // строкой был, и составной объект после передачи показывался составной
                    // частью САМОГО СЕБЯ.
                    // СОСТАВНОЙ ИЗ ОДНОЙ ЧАСТИ (решение пользователя, 11.09.2026): «Изменить» может
                    // объявить элементарный объект составным под новым названием — тогда прежний
                    // объект и есть его единственная часть, и схлопывать его нельзя.
                    var singlePart = composite && !child.Composite;

                    if (stopAt is not null && childIsChange && !singlePart)
                    {
                        // ПРИЗНАК УЗЛА-ИЗМЕНЕНИЯ НЕ ТЕРЯЕМ: он сам мог оказаться обрезанной ветвью,
                        // и, схлопнув его, мы схлопнули бы и объяснение.
                        truncated |= child.Truncated;
                        lost |= child.PartsUnknown;

                        // ДЕЛЕНИЕ КУЧИ — ЧАСТИ В ДОЛЕ ОТДЕЛЁННЫХ ШТУК (решение пользователя,
                        // 18.09.2026): источник — вся куча, у отделённого — её доля.
                        double? share = splitKept && (child.Quantity ?? 0) > 0 && (qty ?? 0) > 0
                                        && qty != child.Quantity
                            ? Math.Abs((double)qty!.Value / child.Quantity!.Value)
                            : null;

                        foreach (var grand in child.Children)
                        {
                            if (children.All(c => c.ObjectId != grand.ObjectId))
                            {
                                children.Add(share is double s ? Scaled(grand, s) : grand);
                            }
                        }

                        continue;
                    }

                    if (children.All(c => c.ObjectId != child.ObjectId))
                    {
                        children.Add(child);
                    }
                }
            }
        }

        // ⚠️ СТОРОНА СМОТРЯЩЕГО — ТО ЖЕ ПРАВИЛО, ЧТО В СПИСКЕ ОПЕРАЦИЙ. Передача-получение в
        // базе записана ОДНОЙ операцией (номер 11), а имён у неё два. Здесь операция найдена по
        // ПРИХОДНОЙ фазе — значит, вещь к нам пришла, и читаться запись должна «Получение».
        // Исключение одно: отрицательный плановый объект в приходе есть ОБЯЗАТЕЛЬСТВО отдать,
        // то есть будущая передача, — его имя остаётся «Передача».
        //
        // Правится только ПОКАЗЫВАЕМЫЙ номер: created.Number ниже участвует в разборе связей
        // (наследование, обрезка ветви), и подменять его там нельзя.
        var shownNumber = created.Number;
        if (AL.Services.OperationVerbs.IsTransfer(shownNumber)
            && !(planned && ((qty ?? 0) < 0 || (mass ?? 0d) < 0 || (sum ?? 0m) < 0)))
        {
            shownNumber = AL.Services.OperationVerbs.Mirror(shownNumber);
        }

        return new ObjectHistoryItem(objectId, name, editDate, shownNumber,
            composite, complex, planned, subject, isChange, qty, mass, sum,
            created.Creation == 1, created.Creation, children, obligation,
            departed,
            // ВЕТВЬ ОБРЕЗАНА ГЛУБИНОЙ (либо счётом узлов) — не то же, что «предков больше
            // нет». Прежде отличить было нечем, и обрезанный объект выглядел возникшим сам
            // по себе.
            // «Добавить» (1) исключено: у добавленного объекта предков нет по определению
            // (у операции только приход), и на границе глубины он иначе объявлялся бы
            // обрезанным — ровно там, где отличать и надо.
            truncated || (depthLeft <= 0 && !stopped && created.Number is > 0 and not 1),
            work,
            reserved,
            PartsUnknown: stopAt is not null && !forward
                && (structureLost || lost || (composite && children.Count == 0 && depthLeft > 0 && !truncated)));
    }

    /// <summary>
    /// Поддерево в доле <paramref name="share"/> — части отделённой доли кучи (см. деление кучи
    /// составных выше). Количество штучных частей — целое: у одинаковых штук кучи оно делится нацело.
    /// </summary>
    private static ObjectHistoryItem Scaled(ObjectHistoryItem item, double share)
        => item with
        {
            Quantity = item.Quantity is int q ? (int)Math.Round(q * share, MidpointRounding.AwayFromZero) : null,
            Mass = item.Mass is double m ? Math.Round(m * share, 4, MidpointRounding.AwayFromZero) : null,
            Sum = item.Sum is decimal s ? Math.Round(s * (decimal)share, 2, MidpointRounding.AwayFromZero) : null,
            WorkTime = item.WorkTime is double w ? w * share : null,
            Children = item.Children.Select(c => Scaled(c, share)).ToList()
        };

    /// <summary>Данные объекта для строки истории.</summary>
    /// <summary>
    /// Строка объекта для дерева истории/вложенности. ОДНИМ ЗАПРОСОМ, с названиями обоих
    /// справочников: прежде их дочитывали двумя отдельными запросами при ОТКРЫТОМ читателе, и
    /// на дерево в двести узлов это давало четыреста лишних обращений к базе (по трети секунды
    /// каждое). Соединения ЛЕВЫЕ: осиротевшая ссылка справочника не должна уносить весь узел —
    /// прежде такой объект вовсе исчезал из дерева, вместе со своим поддеревом.
    /// </summary>
    private static (string Name, DateTime EditDate, int ObjRef, bool Composite, bool Complex,
        bool Planned, string Subject, int? Quantity, double? Mass, decimal? Sum, bool Obligation,
        DateTime? Departed, double? Work, bool Reserved)?
        ReadHistoryObject(OleDbConnection conn, int objectId)
    {
        using var cmd = new OleDbCommand(
            // Составность и вещественность — по эталону названия (снятие чтений из «Объектов»).
            $"SELECT o.[Дата создания], o.[Объект], so.[{ObjectTraits.Structure}] AS TrS, " +
            $"so.[{ObjectTraits.Matter}] AS TrM, o.[Плановый], " +
            "o.[Субъект], o.[Количество], o.[Масса], o.[Сумма], o.[Контрагент], o.[Дата выбытия], " +
            $"o.[{ObjectReserve.Column}] AS Rsv, " +
            $"o.[{WorkTimeRule.Column}] AS Wk, " +
            "so.[Название] AS ObjName, ss.[Имя] AS SubjName " +
            "FROM (([Объекты] AS o " +
            "LEFT JOIN [Справочник объектов] AS so ON o.[Объект] = so.[ID]) " +
            "LEFT JOIN [Справочник субъектов] AS ss ON o.[Субъект] = ss.[ID]) " +
            "WHERE o.[ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;

        using var r = cmd.ExecuteReader();
        if (!r.Read())
        {
            return null;
        }

        var objRef = r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]);

        var result = (
            Name: r["ObjName"] is null or DBNull ? string.Empty : r["ObjName"].ToString() ?? string.Empty,
            EditDate: r["Дата создания"] is DateTime d ? d : DateTime.MinValue,
            ObjRef: objRef,
            Composite: ObjectTraits.IsYes(r["TrS"]),
            Complex: ObjectTraits.IsYes(r["TrM"]),
            Planned: r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]),
            Subject: r["SubjName"] is null or DBNull ? string.Empty : r["SubjName"].ToString() ?? string.Empty,
            Quantity: r["Количество"] is null or DBNull ? (int?)null : Convert.ToInt32(r["Количество"]),
            Mass: r["Масса"] is null or DBNull ? (double?)null : Convert.ToDouble(r["Масса"]),
            Sum: r["Сумма"] is null or DBNull ? (decimal?)null : Convert.ToDecimal(r["Сумма"]),
            // ОБЯЗАТЕЛЬСТВО — плановый объект С КОНТРАГЕНТОМ.
            Obligation: r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"])
                && r["Контрагент"] is not (null or DBNull) && Convert.ToInt32(r["Контрагент"]) != 0,
            // ВЫБЫТИЕ. Живой объект — тот, у кого оно пусто; по дереву это было не видно ничем,
            // и на пункт операции летели объекты, которых давно нет.
            Departed: r["Дата выбытия"] is DateTime dep ? dep : (DateTime?)null,
            // РАБОЧЕЕ ВРЕМЯ — для столбца «Рв» в деревьях и таблицах истории/вложенности.
            Work: r["Wk"] is null or DBNull ? (double?)null : Convert.ToDouble(r["Wk"]),
            // РЕЗЕРВ — для столбца «Рз» там же (решение пользователя, 12.09.2026).
            Reserved: ObjectReserve.IsReserved(r["Rsv"]));

        return result;
    }

    /// <summary>Название записи справочника по ID (пусто, если нет).</summary>
    private static string ReadCatalogName(OleDbConnection conn, string table, int id)
    {
        if (id == 0)
        {
            return string.Empty;
        }

        var column = table == "Справочник субъектов" ? "Имя" : "Название";
        using var cmd = new OleDbCommand($"SELECT [{column}] FROM [{table}] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = id;

        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? string.Empty : v.ToString() ?? string.Empty;
    }

    /// <summary>Субъект объекта — для сопоставления при актуализации (см. RelatedByOperation).</summary>
    private static int ReadSubjectOf(OleDbConnection conn, int objectId)
    {
        using var cmd = new OleDbCommand("SELECT [Субъект] FROM [Объекты] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;

        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? 0 : Convert.ToInt32(v);
    }

    private static int ReadObjectRef(OleDbConnection conn, int objectId)
    {
        using var cmd = new OleDbCommand("SELECT [Объект] FROM [Объекты] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;

        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? 0 : Convert.ToInt32(v);
    }

    /// <summary>Плановый ли объект (для сопоставления преемственности: факт↔факт, план↔план).</summary>
    private static bool ReadPlanned(OleDbConnection conn, int objectId)
    {
        using var cmd = new OleDbCommand("SELECT [Плановый] FROM [Объекты] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;

        var v = cmd.ExecuteScalar();
        return v is not (null or DBNull) && Convert.ToBoolean(v);
    }

    /// <summary>То же внутри транзакции (видит и только что записанное). Ошибка — «не плановый».</summary>
    private static bool ReadPlannedTx(OleDbConnection conn, OleDbTransaction? tx, int objectId)
    {
        try
        {
            using var cmd = new OleDbCommand("SELECT [Плановый] FROM [Объекты] WHERE [ID] = ?", conn, tx);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
            var v = cmd.ExecuteScalar();
            return v is not (null or DBNull) && Convert.ToBoolean(v);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Ссылка справочника объекта («Объект»); 0 — не прочиталось.</summary>
    private static int ReadCatalogRef(OleDbConnection conn, OleDbTransaction? tx, int objectId)
    {
        try
        {
            using var cmd = new OleDbCommand("SELECT [Объект] FROM [Объекты] WHERE [ID] = ?", conn, tx);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
            var v = cmd.ExecuteScalar();
            return v is null or DBNull ? 0 : Convert.ToInt32(v);
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>«Наследует» объекта внутри транзакции (видит и только что записанное).</summary>
    private static int? ReadInheritsTx(OleDbConnection conn, OleDbTransaction? tx, int objectId)
    {
        try
        {
            using var cmd = new OleDbCommand("SELECT [Наследует] FROM [Объекты] WHERE [ID] = ?", conn, tx);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
            var v = cmd.ExecuteScalar();
            if (v is null or DBNull)
            {
                return null;
            }

            var id = Convert.ToInt32(v);
            return id > 0 ? id : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>«Наследует» объекта (ссылка на его прежнее «я») либо null, если пусто.</summary>
    private static int? ReadInherits(OleDbConnection conn, int objectId)
    {
        try
        {
            using var cmd = new OleDbCommand("SELECT [Наследует] FROM [Объекты] WHERE [ID] = ?", conn);
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
            var v = cmd.ExecuteScalar();
            if (v is null or DBNull)
            {
                return null;
            }

            var id = Convert.ToInt32(v);
            return id > 0 ? id : null;
        }
        catch
        {
            return null; // столбца ещё нет (старая база) — как будто не наследует
        }
    }

    private static (int OperationId, int Number, int Creation) FindPhaseOperation(OleDbConnection conn,
        int objectId, bool expense)
    {
        var opId = 0;
        using (var cmd = new OleDbCommand(
            // ПРИХОД — ПЕРВЫЙ, РАСХОД — ПОСЛЕДНИЙ. Приходная фаза у объекта одна (сортировка
            // по возрастанию берёт исходную создающую операцию, а не приход от «Отменить»).
            // А расходных фаз может быть НЕСКОЛЬКО: «Отменить» оживляет объект сырым UPDATE,
            // и его расходуют заново. Прежде брался самый ранний расход — дерево «Потомки»
            // показывало ОТМЕНЁННОЕ будущее, а настоящих потомков не показывало вовсе.
            "SELECT ph.[Операция] AS Op FROM [Фаза] AS ph " +
            "INNER JOIN [Группы] AS gr ON gr.[Фаза] = ph.[ID] " +
            "WHERE gr.[Объект] = ? AND ph.[Расход] = ? " +
            (expense ? "ORDER BY ph.[ID] DESC" : "ORDER BY ph.[ID]"), conn))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
            cmd.Parameters.Add("?", OleDbType.Boolean).Value = expense;

            using var r = cmd.ExecuteReader();
            if (r.Read())
            {
                opId = Convert.ToInt32(r["Op"]);
            }
        }

        if (opId == 0)
        {
            return (0, 0, 0);
        }

        using (var cmd = new OleDbCommand(
            "SELECT [Номер операции], [Создание] FROM [Операции] WHERE [ID] = ?", conn))
        {
            cmd.Parameters.Add("?", OleDbType.Integer).Value = opId;
            using var r = cmd.ExecuteReader();
            if (r.Read())
            {
                var number = r["Номер операции"] is null or DBNull ? 0 : Convert.ToInt32(r["Номер операции"]);
                var creation = r["Создание"] is null or DBNull ? 0 : Convert.ToInt32(r["Создание"]);
                return (opId, number, creation);
            }

            return (opId, 0, 0);
        }
    }

    /// <summary>
    /// ВЕЩЕСТВЕННЫЙ СОСТАВ сложного объекта: из каких **простых элементарных** объектов
    /// он в конечном счёте состоит.
    ///
    /// Вещественность образуется плавкой: сплавили железо и медь — получили сплав железа
    /// и меди. Что происходило с медью и железом раньше, значения не имеет, поэтому
    /// поиск идёт ВНИЗ и останавливается на первом простом элементарном объекте — он и
    /// есть вещественная часть.
    ///
    /// Правило спуска одно на все случаи: объект, который сам не простой элементарный,
    /// заменяется тем, из чего он получен, — расходом создавшей его операции. Этим
    /// одинаково разбираются плавка, соединение и авто-соединение, составной объект,
    /// разрезание, изменение, актуализация и обмен (при обмене поиск сам уходит в учёт
    /// другого субъекта — расход обменной операции лежит там).
    ///
    /// ОПИРАТЬСЯ НА «Сложный» У СОСТАВНОГО ОБЪЕКТА НЕЛЬЗЯ: у него этот признак означает
    /// лишь «внутри есть хотя бы один сложный». Поэтому условие остановки — «не сложный
    /// И не составной», а не одно из двух.
    ///
    /// СТРОИТСЯ ДЕРЕВО, а список получается схлопыванием его листьев — это один поиск в
    /// двух видах, а не два разных. В дереве медь может встретиться в нескольких местах,
    /// в списке она одна: там сложены количества и массы.
    ///
    /// КОЛИЧЕСТВО теряется на разделении (разрезать, разобрать, разложить): доля
    /// исходного количества, доставшаяся ветви, из базы не выводится. Встретив такую
    /// операцию, помечаем ответ и не показываем количество вовсе — лучше молчать, чем
    /// показать неверное.
    ///
    /// МАССА считается множителем по пути: источник ОДИН — наш объект есть его доля,
    /// множитель умножается на отношение масс; источников НЕСКОЛЬКО — масса частей равна
    /// массе целого, множитель не меняется. Ноль — законное значение; вопрос (null)
    /// остаётся только там, где массу не удалось установить вовсе.
    /// </summary>
    public MaterialComposition GetMaterialComposition(int objectId)
    {
        using var conn = OpenConnection();

        // СОСТАВ КУЧИ ЦЕЛИКОМ ИЛИ ОДНОЙ ЕЁ ШТУКИ — по параметру системы (решение пользователя,
        // 10.09.2026). Штуку называет метод выбытия (см. SingleUnitOf); у однородной кучи
        // выбирать нечего — штука есть её доля, и количества частей в ней уже не целые.
        var start = AL.Services.UserSettings.Current.CompositionForSingleUnit
            ? SingleUnitOf(conn, null, objectId)
            : (Id: objectId, Share: (double?)1.0, CountsKnown: true);

        var result = Compose(conn, new[] { (start.Id, start.Share) }, start.CountsKnown);

        // Штука — под названием кучи (см. GetObjectHistory): исток мог носить прежнее название.
        return result.Tree is { } tree && start.Id != objectId && ReadHistoryObject(conn, objectId) is { } heap
            ? result with { Tree = tree with { Name = heap.Name } }
            : result;
    }

    /// <summary>
    /// ВЕЩЕСТВЕННЫЙ СОСТАВ ВЗЯТЫХ ШТУК — тех, что уйдут из кучи по методу выбытия
    /// (просьба 10.09.2026). Нужен операциям: раскладывают не «долю кучи», а конкретные штуки,
    /// и вещество у них своё. <paramref name="units"/> — сколько штук берут; целая куча (либо
    /// не куча вовсе) считается как обычно.
    ///
    /// Партий нет — куча однородна, и взятое есть её доля (числа частей тогда не целые).
    /// Дерево в ответе — по первой из взятых штук: списку веществ оно не нужно, а окну
    /// разложения дерево и не показывается.
    /// </summary>
    public MaterialComposition GetMaterialCompositionOfUnits(int objectId, int units)
    {
        using var conn = OpenConnection();

        var qty = Math.Abs(QuantityOf(conn, null, objectId));
        if (units <= 0 || qty <= 1 || units >= qty)
        {
            return Compose(conn, new[] { (objectId, (double?)1.0) }, countsKnown: true);
        }

        var lots = InWriteOffOrder(LotsOf(conn, null, objectId, out _))
            .Where(l => l.Origin > 0 && l.Origin != objectId)
            .ToList();

        if (lots.Count == 0)
        {
            // Однородная куча: штуки одинаковы, взятое — доля целого по массе.
            return Compose(conn, new[] { (objectId, (double?)((double)units / qty)) }, countsKnown: false);
        }

        var roots = new List<(int Id, double? Share)>();
        var countsKnown = true;
        var need = units;
        foreach (var lot in lots)
        {
            if (need <= 0)
            {
                break;
            }

            var lotUnits = Math.Max(1, (int)Math.Round((double)lot.Value, MidpointRounding.AwayFromZero));
            var take = Math.Min(need, lotUnits);
            need -= take;

            // Доля ИСТОКА: сколько его штук уходит к нам. Исток сам был кучей — берём его долю,
            // и целыми числами части в ней уже не выражаются.
            var originQty = Math.Abs(QuantityOf(conn, null, lot.Origin));
            if (originQty > 1)
            {
                countsKnown = false;
                roots.Add((lot.Origin, take / (double)originQty));
            }
            else
            {
                roots.Add((lot.Origin, 1.0));
            }
        }

        return Compose(conn, roots, countsKnown);
    }

    /// <summary>
    /// Общий обход вещественности: спуск от каждого корня со своим множителем массы, листья
    /// складываются в один перечень. Корней несколько, когда состав считается по нескольким
    /// взятым штукам (см. GetMaterialCompositionOfUnits).
    /// </summary>
    private MaterialComposition Compose(OleDbConnection conn,
        IReadOnlyList<(int Id, double? Share)> roots, bool countsKnown)
    {
        const int MaxDepth = 40;

        var quantityKnown = countsKnown;
        // СОСТАВ ИЗВЕСТЕН ПОЛНОСТЬЮ (решение пользователя, 17.09.2026): false, если ветвь
        // сложного объекта оборвалась, не дойдя до веществ, — объект просто добавлен, связь
        // сорвана отменой либо кончилась глубина обхода.
        var complete = true;
        var leaves = new Dictionary<int, MaterialPart>();   // ключ — запись справочника

        // Путь нужен для защиты от зацикливания: помним объекты ТЕКУЩЕЙ ветви, а не все
        // посещённые. Один и тот же объект законно встречается в разных ветвях, и общий
        // набор посещённых обрезал бы дерево.
        var path = new HashSet<int>();

        // КОЭФФИЦИЕНТЫ ПЕРЕВОДА ДЛЯ ШТУЧНЫХ ВЕЩЕСТВ (решение пользователя, 17.09.2026, тест 65):
        // современные – на текущий момент, исторические – на момент сплавления; выбор – тот же, что
        // «Считать коэффициенты перевода» в «Параметрах системы» (прежде – в настройке отчёта,
        // перенесено 19.09.2026). Считаются всегда. Кэш – по моменту.
        var factorsAtEnd = AL.Services.UserSettings.Current.FactorAtPeriodEnd;
        var factorCache = new Dictionary<DateTime, Dictionary<int, (double? ToMass, double? ToQty)>>();
        double? ToMassAt(int objRef, DateTime moment)
        {
            var at = factorsAtEnd ? moment : AL.Services.AppClock.Now;
            if (!factorCache.TryGetValue(at, out var map))
            {
                factorCache[at] = map = LoadFactorContext(conn, at);
            }

            return map.TryGetValue(objRef, out var f) && f.ToMass is double m && m > 0d ? m : null;
        }

        // effectiveMass – масса узла, переведённая из количества (штучный источник сплава, см. ниже);
        // null – собственная масса объекта.
        MaterialNode? Descend(int id, double? k, int depthLeft, double? effectiveMass = null)
        {
            if (depthLeft <= 0 || !path.Add(id))
            {
                // Дальше не пошли: кончилась глубина обхода либо ветвь замкнулась. Состав
                // неполон — окно скажет об этом строкой-вопросом (решение пользователя, 17.09.2026).
                complete = false;
                return null;
            }

            try
            {
                var info = ReadMaterialObject(conn, id);
                if (info is null)
                {
                    return null;
                }

                var (objRef, name, composite, complex, planned, qty, storedMass, created, subjId, obligation) = info.Value;
                var mass = effectiveMass ?? storedMass;

                // Операция, которой объект появился, — для столбцов «№» и «Тип». Нужна и
                // листу: у него дальше не спускаемся, но показать её всё равно надо.
                var origin = FindPhaseOperation(conn, id, expense: false);
                var subject = subjId == 0 ? string.Empty : ReadCatalogName(conn, "Справочник субъектов", subjId);
                // Нулевая собственная масса даёт НОЛЬ независимо от множителя: ноль,
                // умноженный на что угодно, — ноль, даже если долю установить не удалось.
                var own = double.IsNaN(mass) ? null : Math.Abs(mass) < 1e-9
                    ? 0d
                    : k is double kk ? kk * mass : (double?)null;

                // Простой элементарный — лист: он и есть вещественная часть.
                if (!complex && !composite)
                {
                    if (leaves.TryGetValue(objRef, out var had))
                    {
                        leaves[objRef] = had with
                        {
                            Quantity = had.Quantity + qty,
                            // Одна неизвестная масса делает неизвестной и сумму.
                            Mass = had.Mass is double a && own is double b ? a + b : null,
                            // Второй источник того же вещества → происхождение неоднозначно.
                            SourceId = null
                        };
                    }
                    else
                    {
                        leaves[objRef] = new MaterialPart(objRef, name, qty, own,
                            composite, complex, planned, SourceId: id);
                    }

                    return new MaterialNode(id, name, false, false, planned, own, qty,
                        created, origin.Number, origin.Creation, subject,
                        Array.Empty<MaterialNode>(), obligation);
                }

                // СОСТАВ КУЧИ ПО ПАРТИЯМ (см. Lots): истоки известны — вещественность не потеряна,
                // спускаемся в них. Из истока взята часть — количества по нему неполны.
                var lotOrigins = LotOriginsOf(conn, id);
                if (lotOrigins.Any(o => o.Partial))
                {
                    quantityKnown = false;
                }

                // ПРАВИЛА «СТРУКТУРА ПОТЕРЯНА В КУЧЕ» БОЛЬШЕ НЕТ (решение пользователя,
                // 10.09.2026). Куча не теряет ничего: сложена она из разных объектов — их
                // происхождение помнят партии (см. Lots), а какая штука уйдёт первой, говорит
                // метод выбытия (ФИФО/ЛИФО); получена целиком одной операцией — все штуки в
                // ней одинаковы. Единственная настоящая потеря — разрезание СОСТАВНОГО объекта
                // (какая часть куда попала, из базы не выводится), и она разбирается своими
                // правилами ниже.

                // Операцию уже прочитали выше (origin) — второй раз не спрашиваем.
                if (origin.OperationId == 0)
                {
                    // Происхождения нет (добавление) — дальше идти некуда. У СЛОЖНОГО или
                    // СОСТАВНОГО объекта это и значит «вещества неизвестны»: их никто не называл.
                    complete = false;
                    return new MaterialNode(id, name, composite, complex, planned, own, qty,
                        created, origin.Number, origin.Creation, subject,
                        Array.Empty<MaterialNode>(), obligation);
                }

                // ОТМЕНА СВЯЗЕЙ НЕ ДАЁТ (см. SeveringOperations): её приходная фаза содержит
                // все восстановленные объекты блока, и спуск по ней ушёл бы к чужим вещам.
                //
                // Актуализация (10) сюда не входит: её разбирает ветка 10 в RelatedByOperation,
                // оставляя единственную законную связь — тот же объект того же разряда у того
                // же субъекта. Прежде спуск шёл во ВЕСЬ расход актуализации, где одной кучей
                // лежат ±планы и факты обеих сторон, — и отрицательные плановые массы
                // вычитались из настоящих, а вещество могло вовсе исчезнуть из списка.
                if (SeveringOperations.Contains(origin.Number))
                {
                    complete = false;   // связь сорвана отменой — что ниже, не знаем
                    return new MaterialNode(id, name, composite, complex, planned, own, qty,
                        created, origin.Number, origin.Creation, subject,
                        Array.Empty<MaterialNode>(), obligation);
                }

                // Разделение теряет количество: доли частей по кускам не проследить.
                // Разрезание(3), РАЗДЕЛЕНИЕ(4), Разборка(5), Разложение(8). Четвёрки здесь
                // прежде не было, и после деления кучи каждая половина уверенно показывала
                // ПОЛНОЕ количество вещества исходной кучи — десять болтов и в куче из трёх,
                // и в куче из семи.
                if (lotOrigins.Count == 0 && origin.Number is 3 or 4 or 5 or 8)
                {
                    quantityKnown = false;
                }

                // РАЗЛОЖЕНИЕ (8, было 6) — конец поиска по этой ветви, и это не обрыв, а ответ.
                // Раскладывая объект, мы уже установили его вещества и записали их в
                // приход этой самой операции. Идти дальше означало бы разбирать, из чего
                // состоял разложенный объект, — но он на вещества и разложен, состав
                // взят из операции. Соседи по приходу (другие вещества и остаток) — не
                // наши потомки: они поделили вещественность с нами.
                if (origin.Number == 8) // «Разложить» (было 6)
                {
                    // Считаем объект ЛИСТОМ, а не просто обрываем ветвь: иначе он молча
                    // пропал бы из списка — обрыв убирает узел, но ничего не добавляет.
                    if (leaves.TryGetValue(objRef, out var was))
                    {
                        leaves[objRef] = was with
                        {
                            Quantity = was.Quantity + qty,
                            Mass = was.Mass is double x && own is double y ? x + y : null,
                            // Второй источник того же вещества → происхождение неоднозначно.
                            SourceId = null
                        };
                    }
                    else
                    {
                        leaves[objRef] = new MaterialPart(objRef, name, qty, own,
                            composite, complex, planned, SourceId: id);
                    }

                    return new MaterialNode(id, name, composite, complex, planned, own, qty,
                        created, origin.Number, origin.Creation, subject,
                        Array.Empty<MaterialNode>(), obligation);
                }

                // ТОЛЬКО СВОИ ИСТОЧНИКИ, А НЕ ВСЯ РАСХОДНАЯ ФАЗА. Одна операция законно
                // обрабатывает несколько объектов сразу («Изменить», передача, обмен пишут
                // ОДНУ расходную фазу на весь список), и прежде в состав объекта попадали
                // вещества ЧУЖИХ объектов той же операции: переименовали одним «Изменить»
                // бронзу и латунь — и в бронзе появлялся цинк из латуни, а «Разложить» его
                // материализовал. RelatedByOperation сопоставление уже умеет.
                // ⚠️ ЧАСТЬ, ВОССОЗДАННАЯ РАЗБОРКОЙ, — ЭТО ТОТ ЖЕ ОБЪЕКТ, и вещество у него
                // своё, прежнее (замечено пользователем). Такая часть несёт «Наследует» —
                // ссылку на своё прежнее «я», а операция, её породившая, есть служебное
                // разрезание: на её РАСХОДЕ стои́т объект, ИЗ КОТОРОГО часть вынули. Спускаясь
                // туда, Система выдавала за состав «Тубы 3-4» вещество всей «Тубы 1-2-3-4-5»,
                // от которой её когда-то отделили. Спускаемся в прежнее «я»: множитель и всё
                // прочее считаются дальше обычным путём, как для единственного источника.
                //
                // Разложению (8) это не грозит: оно объявлено листом выше — там вещество уже
                // установлено самой операцией, и ссылка ведёт к ДРУГОЙ вещи.
                var inherited = ReadInherits(conn, id);
                var sources = lotOrigins.Count > 0
                    ? lotOrigins.Select(o => o.Origin).ToList()
                    : inherited is int previousSelf
                        ? new List<int> { previousSelf }
                        : RelatedByOperation(conn, id, objRef, origin.OperationId,
                            origin.Number, forward: false);

                // Источников не нашлось вовсе (объект получен от чужого, связь не выводится):
                // вещества сложного объекта остаются неизвестными.
                if (sources.Count == 0)
                {
                    complete = false;
                }

                // Множитель для потомков.
                var next = k;

                // СКВОЗНЫЕ ОПЕРАЦИИ ДЛЯ ВЕЩЕСТВЕННОСТИ — НИЧТО (правило пользователя:
                // «для вложенности и вещественности передача — ничто, её нужно опускать»).
                // Тот же объект в новой строке: доля не меняется. Прежде множитель считался
                // по отношению масс и здесь — и объект, переведённый «Изменить»-ом на штучный
                // учёт (масса опустела), обнулял массы всего состава ниже.
                if (!PassThroughOperations.Contains(origin.Number) && sources.Count == 1)
                {
                    // Доля = величина нашего объекта ÷ величина источника В МЕРЕ ИСТОЧНИКА (см.
                    // ShareInSource; решение пользователя, 17.09.2026). Прежде — только по массам,
                    // и половина штучной кучи без массы теряла массы всех веществ. Разборка (5) —
                    // по массам, как прежде: деталь не доля сборки по количеству.
                    if (origin.Number == 5)
                    {
                        var whole = ReadMass(conn, sources[0]);
                        next = k is not double kv
                            ? null
                            : whole > 1e-9 ? kv * mass / whole : null;   // массы у сборки нет – доля неизвестна
                    }
                    else
                    {
                        next = k is double kv && ShareInSource(conn, id, sources[0], origin.Number is 3 or 4) is double share
                            ? kv * share
                            : null;
                    }
                }

                // НЕСКОЛЬКО ИСТОЧНИКОВ — МАССА УЗЛА ДЕЛИТСЯ МЕЖДУ НИМИ ПРОПОРЦИОНАЛЬНО (решение
                // пользователя, 17.09.2026, тест 65). Вес источника — его масса, у штучного —
                // количество × коэффициент «К→М». Коэффициента нет хотя бы у одного — доли не
                // определяются («?»). Прежде каждому источнику доставалась его собственная масса
                // целиком, а штучный без массы давал ноль. Узел без массы делить нечем — как прежде.
                var childMass = new double?[sources.Count];
                if (!PassThroughOperations.Contains(origin.Number) && sources.Count > 1 && Math.Abs(mass) > 1e-9)
                {
                    var weights = new double?[sources.Count];
                    for (var i = 0; i < sources.Count; i++)
                    {
                        if (ReadMaterialObject(conn, sources[i]) is not { } src)
                        {
                            continue;
                        }

                        weights[i] = Math.Abs(src.Mass) > 1e-9
                            ? Math.Abs(src.Mass)
                            : src.Qty == 0
                                ? 0d
                                : ToMassAt(src.ObjRef, created) is double toMass ? Math.Abs(src.Qty) * toMass : null;
                        if (Math.Abs(src.Mass) <= 1e-9)
                        {
                            childMass[i] = weights[i] ?? double.NaN;   // NaN — доля не определена
                        }
                    }

                    var total = weights.All(w => w is not null) ? weights.Sum(w => w!.Value) : (double?)null;
                    next = k is double kn && total is double t && t > 1e-9 ? kn * mass / t : null;
                }

                var children = new List<MaterialNode>();
                for (var i = 0; i < sources.Count; i++)
                {
                    var child = Descend(sources[i], next, depthLeft - 1, childMass[i]);
                    if (child is not null)
                    {
                        children.Add(child);
                    }
                }

                return new MaterialNode(id, name, composite, complex, planned, own, qty,
                        created, origin.Number, origin.Creation, subject, children, obligation);
            }
            finally
            {
                path.Remove(id);
            }
        }

        // ПЕРВЫЙ КОРЕНЬ ДАЁТ ДЕРЕВО, прочие только пополняют перечень листьев: дерево — вид
        // одного объекта, а взятых штук бывает несколько.
        MaterialNode? root = null;
        foreach (var (id, share) in roots)
        {
            var node = Descend(id, share, MaxDepth);
            root ??= node;
        }

        // МАССЫ ЧАСТЕЙ — В ТОТ ЖЕ ФОРМАТ, ЧТО И В БАЗЕ (четыре знака). Прежде состав не
        // округлялся вовсе, а запись при «Разложить» округляла каждое вещество отдельно —
        // и части переставали сходиться с целым: 0,16665 + 0,16665 давало в базе 0,3334
        // при исходных 0,3333.
        var parts = leaves.Values
            .Select(p => p.Mass is double m ? p with { Mass = RoundMass(m) } : p)
            .OrderBy(p => p.Name)
            .ToList();

        return new MaterialComposition(root, parts, quantityKnown, complete);
    }

    /// <summary>
    /// ПОСТАВЩИКИ ОБЪЕКТА (решение пользователя, 10.09.2026): от кого объект получен.
    ///
    /// Обход тот же, что у вещественного состава, — вниз по предкам, — но ищет он не вещества,
    /// а СМЕНУ ХОЗЯИНА. Поставщик записывается в двух случаях:
    ///   • объект образован ОТ ОБЯЗАТЕЛЬСТВА (актуализация обещанного): поставщик — контрагент
    ///     обязательства;
    ///   • объект получен от ДРУГОГО СУБЪЕКТА (передача, обмен, одалживание, купля): поставщик —
    ///     тот субъект.
    /// Найдя поставщика, ветвь обрывается: дальше начинается ЕГО история, а нас спрашивали, от
    /// кого вещь пришла к нам.
    ///
    /// КОЛИЧЕСТВО И МАССА ПОСТАВЛЕННОГО умножаются на долю по пути (решение пользователя,
    /// 17.09.2026): источник один — доля объекта в нём по мере источника (весовой — по массе,
    /// штучный — по количеству); несколько — доля не меняется. Количество бывает дробным. На
    /// разборке и разложении количество объявляется ненадёжным, доля там — по массам.
    /// Своего производства объект (никогда ни от кого не приходил) даёт пустой ответ.
    /// </summary>
    public ObjectSuppliers GetObjectSuppliers(int objectId)
    {
        const int MaxDepth = 40;

        var quantityKnown = true;
        var found = new List<SupplierRow>();

        // Служебное поле «Отправители» приходной фазы (см. DealParty): в нём и записано, от кого
        // вещь пришла. Спрашиваем один раз на весь обход.
        var senderFieldId = GetDealPartyFieldIds().Senders;

        using var conn = OpenConnection();
        var path = new HashSet<int>();

        void Remember(string name, double? qty, double? mass, bool byObligation)
        {
            var who = (name ?? string.Empty).Trim();
            if (who.Length == 0)
            {
                return;
            }

            // Один поставщик — одна строка: встретился дважды (двумя ветвями), числа
            // складываются. Неизвестная масса делает неизвестной и сумму.
            var at = found.FindIndex(s => string.Equals(s.Name, who, StringComparison.CurrentCulture)
                                          && s.ByObligation == byObligation);
            if (at >= 0)
            {
                var had = found[at];
                found[at] = had with
                {
                    // Одно неизвестное слагаемое делает неизвестной и сумму — и у количества тоже.
                    Quantity = had.Quantity is double hq && qty is double nq ? hq + nq : null,
                    Mass = had.Mass is double a && mass is double b ? a + b : null
                };
                return;
            }

            found.Add(new SupplierRow(who, qty, mass, byObligation));
        }

        void Descend(int id, double? k, int depthLeft)
        {
            if (depthLeft <= 0 || !path.Add(id))
            {
                return;
            }

            try
            {
                var info = ReadMaterialObject(conn, id);
                if (info is null)
                {
                    return;
                }

                var (_, _, _, _, _, qty, mass, _, subjId, obligation) = info.Value;

                // Нулевая собственная масса даёт НОЛЬ независимо от множителя (то же правило,
                // что в вещественности).
                var own = Math.Abs(mass) < 1e-9
                    ? 0d
                    : k is double kk ? kk * mass : (double?)null;

                // Количество — в той же доле, что и масса, и может выйти дробным (решение
                // пользователя, 17.09.2026): от 4 поставленных штук в половине кучи — 2.
                var ownQty = k is double kq ? kq * qty : (double?)null;   // доля неизвестна — и количество тоже

                // (а) САМ ОБЪЕКТ — ОБЯЗАТЕЛЬСТВО: поставщик его контрагент, дальше идти незачем.
                //
                // ТОЛЬКО ПОЛОЖИТЕЛЬНОЕ: обещано ПОЛУЧИТЬ — вещь придёт от контрагента, он и
                // поставщик. У отрицательного (обещано отдать) контрагент, наоборот, получатель,
                // и поставщика у такого объекта нет вовсе.
                if (obligation)
                {
                    if (ReadSignedValue(conn, id) > 0m
                        && ReadCounterpartyId(conn, id) is int promised && promised > 0)
                    {
                        Remember(ReadCatalogName(conn, "Справочник субъектов", promised), ownQty, own, true);
                    }

                    return;
                }

                var origin = FindPhaseOperation(conn, id, expense: false);
                if (origin.OperationId == 0 || SeveringOperations.Contains(origin.Number))
                {
                    return;
                }

                // (б) ОТПРАВИТЕЛЬ ЗАПИСАН В САМОЙ ПРИХОДНОЙ ФАЗЕ (см. DealParty): служебное поле
                // «Отправители» хранит ключ субъекта, от которого вещь пришла. Это главный
                // источник ответа: у сделки с ЧУЖИМ контрагентом его объекта в нашей базе нет
                // вовсе (переписка идёт документами), и по предкам поставщика не найти —
                // прежде такой объект оставался без поставщика.
                if (senderFieldId > 0
                    && ReadPhaseValue(conn, ReadIncomePhase(conn, id), senderFieldId) is { } senderKey
                    && int.TryParse(senderKey.Trim(), out var senderId) && senderId > 0)
                {
                    Remember(ReadCatalogName(conn, "Справочник субъектов", senderId), ownQty, own, false);
                    return;
                }

                // (а) ОБЪЕКТ ОБРАЗОВАН АКТУАЛИЗАЦИЕЙ ОБЕЩАННОГО. Связь «план → факт» обычный
                // разбор не даёт (см. RelatedByOperation, ветка 10: она оставляет объект того же
                // разряда), поэтому обязательство ищется прямо в расходе операции.
                if (origin.Number == 10)
                {
                    var fromObligation = false;
                    foreach (var src in PhaseObjects(conn, origin.OperationId, expense: true))
                    {
                        if (ReadMaterialObject(conn, src) is { } si && si.Obligation
                            && ReadSignedValue(conn, src) > 0m
                            && ReadCounterpartyId(conn, src) is int contra && contra > 0)
                        {
                            Remember(ReadCatalogName(conn, "Справочник субъектов", contra), ownQty, own, true);
                            fromObligation = true;
                        }
                    }

                    if (fromObligation)
                    {
                        return;
                    }
                }

                // Разборка и разложение теряют количество: деталь или вещество — не доля целого,
                // и сколько поставленных штук в них ушло, не проследить. Разрезание и разделение
                // — доля того же объекта, количество идёт в долю (решение пользователя, 17.09.2026).
                var severing = origin.Number is 5 or 8;
                if (severing)
                {
                    quantityKnown = false;
                }

                var lotOrigins = LotOriginsOf(conn, id);
                var inherited = ReadInherits(conn, id);
                var sources = lotOrigins.Count > 0
                    ? lotOrigins.Select(o => o.Origin).ToList()
                    : inherited is int previousSelf
                        ? new List<int> { previousSelf }
                        : RelatedByOperation(conn, id, info.Value.ObjRef, origin.OperationId,
                            origin.Number, forward: false);

                // Множитель для потомков. Источник один — доля объекта в источнике ПО МЕРЕ
                // ИСТОЧНИКА (решение пользователя, 17.09.2026): весовой делится по массе, штучный
                // — по количеству, денежный — по номиналу. Прежде доля считалась только по массе,
                // и часть штучной кучи без массы давала поставщику нулевую массу. Меры источника у
                // объекта нет (весь источник сменил формат) — объект и есть весь источник.
                // Разборка и разложение — прежним расчётом по массам, как в вещественности.
                var next = k;
                if (!PassThroughOperations.Contains(origin.Number) && sources.Count == 1)
                {
                    if (severing)
                    {
                        // Массы у источника нет — доля НЕИЗВЕСТНА, а не равна нулю (решение
                        // пользователя, 17.09.2026): ноль читался бы как «от поставщика ничего».
                        var whole = ReadMass(conn, sources[0]);
                        next = k is double kv && whole > 1e-9 ? kv * mass / whole : null;
                    }
                    else
                    {
                        next = k is double kv && ShareInSource(conn, id, sources[0], origin.Number is 3 or 4) is double share
                            ? kv * share
                            : null;
                    }
                }

                foreach (var source in sources)
                {
                    // (б) ИСТОЧНИК ПРИНАДЛЕЖИТ ДРУГОМУ СУБЪЕКТУ — он и поставщик: объект пришёл
                    // от него передачей, обменом, одалживанием либо куплей.
                    if (ReadMaterialObject(conn, source) is { } src && src.SubjectId != 0
                        && subjId != 0 && src.SubjectId != subjId)
                    {
                        Remember(ReadCatalogName(conn, "Справочник субъектов", src.SubjectId), ownQty, own, false);
                        continue;
                    }

                    Descend(source, next, depthLeft - 1);
                }
            }
            finally
            {
                path.Remove(id);
            }
        }

        Descend(objectId, 1.0, MaxDepth);

        var rows = found
            .Select(s => s.Mass is double m ? s with { Mass = RoundMass(m) } : s)
            .OrderBy(s => s.Name, StringComparer.CurrentCulture)
            .ToList();

        return new ObjectSuppliers(rows, quantityKnown);
    }

    /// <summary>
    /// ДОЛЯ ОБЪЕКТА В ЕДИНСТВЕННОМ ИСТОЧНИКЕ — ПО МЕРЕ ИСТОЧНИКА (решение пользователя, 17.09.2026):
    /// весовой делится по массе, штучный — по количеству, денежный — по номиналу. Мера — по ЭТАЛОНУ
    /// названия («Фт»), а не по числам: у штучного сплава бывает и масса (сумма масс частей), и по
    /// числам он сошёл бы за весовой. Формат не известен — по числам. Прежде доля считалась только
    /// по массам, и у штучной кучи без массы выходила нулевой. Меры источника у объекта нет (весь
    /// источник сменил формат, не деление) — объект и есть весь источник; у части при разрезании
    /// или разделении (<paramref name="division"/>) — доля НЕИЗВЕСТНА (null). Общая для «Поставщиков объекта» и
    /// «Вещественного состава».
    /// </summary>
    private static double? ShareInSource(OleDbConnection conn, int objectId, int sourceId, bool division)
    {
        var src = ReadAmounts(conn, sourceId);
        var format = ReadTraits(conn, null, ReadMaterialObject(conn, sourceId)?.ObjRef ?? 0).Format;
        if (format is < 1 or > 3)
        {
            format = src.Mass > 1e-9 ? 2 : src.Sum > 0m ? 3 : 1;
        }

        var self = ReadAmounts(conn, objectId);
        var (whole, part) = format switch
        {
            2 => ((decimal)src.Mass, (decimal)self.Mass),
            3 => (src.Sum, self.Sum),
            _ => (src.Qty, self.Qty)
        };

        // ДОЛЯ НЕИЗВЕСТНА, А НЕ РАВНА НУЛЮ (решение пользователя, 17.09.2026): у источника нет
        // меры (делить не от чего) либо у части нет меры источника (от весового отрезали штучную
        // часть). Ноль читался бы как «вещества нет».
        return whole <= 0m ? null
            : part > 0m ? (double)(part / whole)
            : division ? null : 1d;
    }

    /// <summary>Числа объекта по модулю (пусто — ноль): доля по мере формата.</summary>
    private static (decimal Qty, double Mass, decimal Sum) ReadAmounts(OleDbConnection conn, int objectId)
    {
        using var cmd = new OleDbCommand(
            "SELECT [Количество], [Масса], [Сумма] FROM [Объекты] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        using var r = cmd.ExecuteReader();
        if (!r.Read())
        {
            return (0m, 0d, 0m);
        }

        return (
            r["Количество"] is null or DBNull ? 0m : Math.Abs(Convert.ToDecimal(r["Количество"])),
            r["Масса"] is null or DBNull ? 0d : Math.Abs(Convert.ToDouble(r["Масса"])),
            r["Сумма"] is null or DBNull ? 0m : Math.Abs(Convert.ToDecimal(r["Сумма"])));
    }

    /// <summary>
    /// Величина объекта СО ЗНАКОМ — своим измерителем: количество, иначе масса, иначе номинал.
    /// По знаку различаются обещание получить и обещание отдать.
    /// </summary>
    private static decimal ReadSignedValue(OleDbConnection conn, int objectId)
    {
        using var cmd = new OleDbCommand(
            "SELECT [Количество], [Масса], [Сумма] FROM [Объекты] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        using var r = cmd.ExecuteReader();
        if (!r.Read())
        {
            return 0m;
        }

        var qty = r["Количество"] is null or DBNull ? 0m : Convert.ToDecimal(r["Количество"]);
        var mass = r["Масса"] is null or DBNull ? 0m : Convert.ToDecimal(r["Масса"]);
        var sum = r["Сумма"] is null or DBNull ? 0m : Convert.ToDecimal(r["Сумма"]);
        return qty != 0m ? qty : mass != 0m ? mass : sum;
    }

    /// <summary>Приходная фаза объекта (0 — её нет): по ней читаются стороны сделки.</summary>
    private static int ReadIncomePhase(OleDbConnection conn, int objectId)
    {
        using var cmd = new OleDbCommand(
            "SELECT TOP 1 ph.[ID] FROM [Фаза] AS ph INNER JOIN [Группы] AS gr ON gr.[Фаза] = ph.[ID] " +
            "WHERE gr.[Объект] = ? AND ph.[Расход] = False ORDER BY ph.[ID]", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? 0 : Convert.ToInt32(v);
    }

    /// <summary>Значение служебного поля фазы (пусто — не записано).</summary>
    private static string? ReadPhaseValue(OleDbConnection conn, int phaseId, int fieldId)
    {
        if (phaseId <= 0 || fieldId <= 0)
        {
            return null;
        }

        using var cmd = new OleDbCommand(
            "SELECT TOP 1 [Значение] FROM [Значения фазы] WHERE [Фаза] = ? AND [Поле] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = phaseId;
        cmd.Parameters.Add("?", OleDbType.Integer).Value = fieldId;
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? null : v.ToString();
    }

    /// <summary>Контрагент объекта (0 — не задан).</summary>
    private static int ReadCounterpartyId(OleDbConnection conn, int objectId)
    {
        using var cmd = new OleDbCommand("SELECT [Контрагент] FROM [Объекты] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        var v = cmd.ExecuteScalar();
        return v is null or DBNull ? 0 : Convert.ToInt32(v);
    }

    /// <summary>Свойства объекта, нужные обходу вещественного состава.</summary>
    private static (int ObjRef, string Name, bool Composite, bool Complex, bool Planned,
        int Qty, double Mass, DateTime Created, int SubjectId, bool Obligation)?
        ReadMaterialObject(OleDbConnection conn, int objectId)
    {
        using var cmd = new OleDbCommand(
            // Составность и вещественность — по эталону названия (снятие чтений из «Объектов»).
            $"SELECT o.[Объект], so.[{ObjectTraits.Structure}] AS TrS, so.[{ObjectTraits.Matter}] AS TrM, " +
            "o.[Плановый], o.[Количество], o.[Масса], " +
            "o.[Дата создания], o.[Субъект], o.[Контрагент], so.[Название] " +
            // ЛЕВОЕ соединение: осиротевшая ссылка справочника прежде уносила весь узел, а
            // с ним и всё его поддерево веществ — молча, без единого признака.
            "FROM [Объекты] AS o LEFT JOIN [Справочник объектов] AS so ON o.[Объект] = so.[ID] " +
            "WHERE o.[ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;

        using var r = cmd.ExecuteReader();
        if (!r.Read())
        {
            return null;
        }

        return (
            r["Объект"] is null or DBNull ? 0 : Convert.ToInt32(r["Объект"]),
            r["Название"]?.ToString() ?? string.Empty,
            ObjectTraits.IsYes(r["TrS"]),
            ObjectTraits.IsYes(r["TrM"]),
            r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"]),
            r["Количество"] is null or DBNull ? 0 : Convert.ToInt32(r["Количество"]),
            // НЕЗАПОЛНЕННАЯ масса читается как НОЛЬ, а не как «неизвестно». В базе пустое
            // числовое поле и ноль — одно и то же по смыслу: массы у объекта нет.
            // Иначе такой объект давал вопросительный знак вместо законного нуля, да ещё
            // и заражал им всю ветвь ниже.
            r["Масса"] is null or DBNull ? 0d : Convert.ToDouble(r["Масса"]),
            r["Дата создания"] is null or DBNull ? default : Convert.ToDateTime(r["Дата создания"]),
            r["Субъект"] is null or DBNull ? 0 : Convert.ToInt32(r["Субъект"]),
            // ОБЯЗАТЕЛЬСТВО — плановый объект С КОНТРАГЕНТОМ: у него свой значок.
            r["Плановый"] is not (null or DBNull) && Convert.ToBoolean(r["Плановый"])
                && r["Контрагент"] is not (null or DBNull) && Convert.ToInt32(r["Контрагент"]) != 0);
    }

    /// <summary>Масса объекта или null, если не заполнена. Нужна для долей при спуске.</summary>
    private static double ReadMass(OleDbConnection conn, int objectId)
    {
        using var cmd = new OleDbCommand("SELECT [Масса] FROM [Объекты] WHERE [ID] = ?", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = objectId;
        var v = cmd.ExecuteScalar();

        // Незаполненное поле — это ноль, а не «неизвестно»: см. ReadMaterialObject.
        return v is null or DBNull ? 0d : Convert.ToDouble(v);
    }

    /// <summary>Объекты фазы операции (в порядке записи, без дублей).</summary>
    private static List<int> PhaseObjects(OleDbConnection conn, int operationId, bool expense)
    {
        var list = new List<int>();
        using var cmd = new OleDbCommand(
            "SELECT gr.[Объект] AS Obj FROM [Фаза] AS ph " +
            "INNER JOIN [Группы] AS gr ON gr.[Фаза] = ph.[ID] " +
            "WHERE ph.[Операция] = ? AND ph.[Расход] = ? ORDER BY gr.[ID]", conn);
        cmd.Parameters.Add("?", OleDbType.Integer).Value = operationId;
        cmd.Parameters.Add("?", OleDbType.Boolean).Value = expense;

        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (r["Obj"] is null or DBNull)
            {
                continue;
            }

            // ДУБЛИ ОТСЕКАЕМ: строка «Группы» могла задвоиться, а по этому списку идут и
            // позиционные сопоставления (i-й отданный ↔ i-й полученный), и проверка «источник
            // один» в вещественном составе. Задвоение сдвигало бы то и другое.
            var id = Convert.ToInt32(r["Obj"]);
            if (!list.Contains(id))
            {
                list.Add(id);
            }
        }

        return list;
    }

    /// <summary>
    /// Объекты, связанные с данным по ту сторону операции: вперёд (<paramref name="forward"/>
    /// = true) — что из него получилось, назад — из чего он получился.
    ///
    /// Общий для «Истории объекта», «Вложенности» и обхода потомков планового объекта,
    /// поэтому правила сопоставления заданы здесь один раз:
    /// — «Передать»/«Обменять» (11/12): в фазах лежат объекты обеих сторон, пары явно не
    ///   записаны — сопоставляем по записи справочника, иначе притянутся чужие;
    /// — «Отменить» (17): СВЯЗИ НЕТ ВООБЩЕ (см. SeveringOperations);
    /// — «Актуализировать» (10): остаётся ОДНА связь — тот же объект того же разряда у того же
    ///   субъекта (остаток плана, остаток факта). План с фактом не связывается никогда;
    /// — «Изменить» (9) правит объект (может менять и название), поэтому строго построчно.
    /// </summary>
    private static List<int> RelatedByOperation(OleDbConnection conn, int objectId, int objRef,
        int operationId, int operationNumber, bool forward)
    {
        // СВЯЗИ НЕТ ВОВСЕ (см. SeveringOperations): отмена объектов друг в друга не
        // превращает. Проверка стои́т ПЕРВОЙ — читать фазы незачем.
        if (SeveringOperations.Contains(operationNumber))
        {
            return new List<int>();
        }

        var related = PhaseObjects(conn, operationId, expense: !forward);

        // АКТУАЛИЗАЦИЯ (10). Правило пользователя: ни один плановый объект не имеет ничего
        // общего ни с одним фактическим. В одной операции актуализации лежат ШЕСТЬ строк
        // ОДНОГО названия — ±планы и факты ОБЕИХ сторон, — и прежний отбор (название + разряд)
        // вытаскивал чужой объект: вперёд от плана получателя дерево показывало остаток
        // обязательства ОТДАЮЩЕГО, назад от факта получателя — фактический объект отдающего.
        //
        // Оставляем единственную законную связь: ТОТ ЖЕ объект, ТОГО ЖЕ разряда, У ТОГО ЖЕ
        // СУБЪЕКТА — остаток плана при частичной актуализации и остаток факта у отдающего.
        // Всё остальное — другая сущность либо чужое имущество.
        if (operationNumber is 10)
        {
            var subject = ReadSubjectOf(conn, objectId);
            var planned = ReadPlanned(conn, objectId);
            return related
                .Where(id => ReadObjectRef(conn, id) == objRef
                    && ReadPlanned(conn, id) == planned
                    && ReadSubjectOf(conn, id) == subject)
                .ToList();
        }

        // Сделки (передача, обмен, купля, продажа, долг в обе стороны), возврат и
        // резервирование: все они пишут расход и приход одним циклом по одному набору.
        if (AL.Services.OperationVerbs.IsDeal(operationNumber) || operationNumber is 21 or 23 or 24)
        {
            // ПОСТРОЧНО, КОГДА СПИСКИ СХОДЯТСЯ. Передача пишет расход и приход одним циклом по
            // одному набору, поэтому i-му отданному отвечает i-й полученный — это самое точное
            // соответствие. Оно нужно и когда объект ПЕРЕИМЕНОВАЛИ (передача и обмен это
            // позволяют: по названию пары тогда не найти), и когда одной операцией ушли ДВА
            // одноимённых объекта, а переименовали только один: отбор по названию дал бы
            // чужого. Длины разошлись (обмен: отдали одно, получили другое число объектов) —
            // остаётся прежний отбор по названию справочника.
            var own = PhaseObjects(conn, operationId, expense: forward);
            var position = own.IndexOf(objectId);
            if (own.Count == related.Count && position >= 0)
            {
                related = new List<int> { related[position] };
            }
            else
            {
                var same = related.Where(id => ReadObjectRef(conn, id) == objRef).ToList();
                related = same.Count > 0 ? same : new List<int>();
            }
        }

        // «Изменить» (9) и «Рабочее время» (15) — ПОСТРОЧНО. Обе пишут ОДНУ расходную и ОДНУ
        // приходную фазу на весь список объектов, и без этой ветки каждый источник связался бы
        // с КАЖДЫМ результатом: в состав одного изделия попали бы вещества другого.
        if (operationNumber is 9 or 15)
        {
            var own = PhaseObjects(conn, operationId, expense: forward);
            var position = own.IndexOf(objectId);

            related = position >= 0 && position < related.Count
                ? new List<int> { related[position] }
                : new List<int>();
        }

        // «РАЗОБРАТЬ» (5) — ПОСТРОЧНО, КОГДА СПИСКИ СХОДЯТСЯ. Заключительная операция разборки
        // пишет ВСЕ изъятые части одним расходом и их же, воссозданные, одним приходом — тем же
        // циклом по одному набору, i-й ↔ i-й. Без этой ветки каждая изъятая часть считалась
        // источником каждой: «Дуб 4» выходил собранным из «Дуба 2», хотя они в базе порознь
        // (замечено пользователем). Служебный шаг «разборка уровня» (тоже 5) пишет один расход
        // и несколько приходов — там списки не сходятся, и все части законно идут от узла.
        if (operationNumber is 5)
        {
            var own = PhaseObjects(conn, operationId, expense: forward);
            var position = own.IndexOf(objectId);
            if (own.Count == related.Count && position >= 0)
            {
                related = new List<int> { related[position] };
            }
        }

        return related;
    }
}
