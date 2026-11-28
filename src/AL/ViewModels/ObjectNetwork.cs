using AL.Data;

namespace AL.ViewModels;

/// <summary>Отрезок линии связи в столбце сети (координаты внутри строки, в пикселях).</summary>
public sealed record NetSegment(double X1, double Y1, double X2, double Y2);

/// <summary>
/// СЕТЬ ОБЪЕКТА — четвёртый вид «Истории объекта» (решение пользователя, 06.09.2026). Объекты в
/// Системе соединяются и разделяются, образуя сеть, а дерево показывает её с повторами: один и
/// тот же объект встречается в дереве столько раз, сколькими путями к нему пришли. Сеть
/// показывает КАЖДЫЙ ОБЪЕКТ ОДИН РАЗ.
///
/// ЕДИНООБРАЗИЕ С ДЕРЕВОМ (решение пользователя): сеть строится ПО ЯРЛЫКАМ, для каждого своя —
/// «Предки» из дерева назад, «Потомки» из дерева вперёд; корень (выбранный объект) — верхней
/// строкой в обоих, как в дереве. Столбцы те же. Отличается только столбец иерархии: вместо
/// ветвей — ДОРОЖКИ, по которым связи идут от строки к строке, как в журнале ветвей систем
/// хранения версий: у предков — от объекта вниз к тому, из чего он получен; у потомков — от
/// объекта вниз к тому, во что он вошёл.
///
/// Раскладка дорожек: строки перебираются сверху вниз; каждая дорожка «ждёт» объект, к которому
/// ведёт связь сверху. Встретив свою строку, дорожка заканчивается в её узле (несколько дорожек,
/// ждавших один объект, сходятся в нём), а из узла вниз уходят дорожки к следующим — первая
/// занимает место узла (если её объект ещё никто не ждёт), прочие подсаживаются к дорожке, уже
/// ждущей тот же объект, либо встают на свободное место. Кончившаяся дорожка оставляет пустое
/// место: соседние не сдвигаются, и наклонной бывает только настоящая связь.
/// </summary>
public static class ObjectNetwork
{
    /// <summary>Шаг дорожек — ВДВОЕ шире шага уровней дерева (решение пользователя: сеть пошире).</summary>
    private const double Step = ObjectHistoryNode.Step * 2;

    /// <summary>Середина дорожки — на ней стоят вертикали и кружки узлов.</summary>
    private const double Half = Step / 2;

    /// <summary>Высота строки (MinHeight шаблона строки) и её перелом — как у дерева (13-й пиксель).</summary>
    private const double RowHeight = 26;
    private const double Mid = 13;

    /// <summary>
    /// Построить строки сети одного ярлыка из его дерева: каждый объект — одна строка, корень
    /// сверху. <paramref name="forward"/> — дерево потомков (иначе предков).
    /// </summary>
    public static List<ObjectHistoryNode> Build(ObjectHistoryItem tree, bool forward)
    {
        var items = new Dictionary<int, ObjectHistoryItem>();
        var edges = new HashSet<(int Older, int Newer)>();
        Collect(tree, items, edges, olderIsChild: !forward);

        // СЕТЬ «ТРАССИРОВКИ» – В ПОРЯДКЕ ХРОНОЛОГИИ (решение пользователя, 22.10.2026): связи обхода (трудовые, «во все стороны») не всегда
        // идут от нового к старому, поэтому старше в паре – кто раньше появился (при равенстве – меньший ключ); строки встают по времени.
        if (tree.ShowWork is not null)
        {
            var byTime = new HashSet<(int Older, int Newer)>();
            foreach (var (a, b) in edges)
            {
                var ta = items.TryGetValue(a, out var ia) ? ia.EditDate : DateTime.MinValue;
                var tb = items.TryGetValue(b, out var ib) ? ib.EditDate : DateTime.MinValue;
                byTime.Add(ta < tb || ta == tb && a < b ? (a, b) : (b, a));
            }

            edges = byTime;
        }

        var nodes = items.ToDictionary(p => p.Key, p => NodeOf(p.Value));
        foreach (var node in nodes.Values)
        {
            node.IsNetworkRow = true;
            node.IsForward = forward;
        }

        foreach (var (older, newer) in edges)
        {
            if (older == newer || !nodes.TryGetValue(older, out var o) || !nodes.TryGetValue(newer, out var n))
            {
                continue;
            }

            n.NetParents.Add(o);
            o.NetChildren.Add(n);
        }

        // Куда идут дорожки ВНИЗ: у предков — к родителям (старым), у потомков — к детям (новым).
        Func<ObjectHistoryNode, List<ObjectHistoryNode>> next = forward ? n => n.NetChildren : n => n.NetParents;
        Func<ObjectHistoryNode, List<ObjectHistoryNode>> prev = forward ? n => n.NetParents : n => n.NetChildren;

        var order = Order(nodes.Values, next, prev, forward);
        LayoutLanes(order, next, forward);
        return order;
    }

    private static void Collect(ObjectHistoryItem item, Dictionary<int, ObjectHistoryItem> items,
        HashSet<(int, int)> edges, bool olderIsChild)
    {
        // Первое вхождение объекта — его сведения (в повторах они одни и те же).
        items.TryAdd(item.ObjectId, item);

        foreach (var child in item.Children)
        {
            edges.Add(olderIsChild ? (child.ObjectId, item.ObjectId) : (item.ObjectId, child.ObjectId));
            Collect(child, items, edges, olderIsChild);
        }
    }

    /// <summary>Узел строки — те же сведения, что у узла дерева (см. ObjectHistoryTreeViewModel.ToNode).</summary>
    private static ObjectHistoryNode NodeOf(ObjectHistoryItem item)
        => new(
            item.ObjectId, item.Name, item.EditDate, item.OperationNumber,
            item.Composite, item.Complex,
            ComplectRow.PlannedCode(item.Planned, item.Obligation, item.EditDate),
            item.Subject, item.IsChange,
            item.Quantity, item.Mass, item.Sum, item.IsAuto, item.Creation,
            item.Obligation, item.Departed, item.Truncated, item.WorkTime)
        {
            // Все измерители (этап 6 «новых измерителей», 02.10.2026).
            Values = item.Amounts,
            // ПОЛЯ ТРУДА И ПОДСВЕТКА «ТРАССИРОВКИ» – как у узла дерева (ошибка пользователя, 19.10.2026: в сети Ов и Пв были пусты –
            // узел сети их не перенимал).
            IsFind = item.IsFind,
            Impossible = item.Impossible,
            ShowWork = item.ShowWork,
            ShowSpent = item.ShowSpent,
            ShowConsumed = item.ShowConsumed,
            ShowMissingMeasures = item.ShowMissingMeasures,
            Spent = item.Spent,
            Consumed = item.Consumed,
        };

    /// <summary>
    /// ПОРЯДОК СТРОК: корень сверху, всякий объект НИЖЕ тех, от кого к нему идёт связь — иначе
    /// дорожка пошла бы снизу вверх. Среди готовых к выкладке первым идёт ближайший по времени к
    /// уже выложенным: у предков — самый поздний, у потомков — самый ранний.
    /// </summary>
    private static List<ObjectHistoryNode> Order(IEnumerable<ObjectHistoryNode> nodes,
        Func<ObjectHistoryNode, List<ObjectHistoryNode>> next,
        Func<ObjectHistoryNode, List<ObjectHistoryNode>> prev, bool forward)
    {
        var all = nodes.ToList();
        var pending = all.ToDictionary(n => n, n => prev(n).Count);
        var ready = new List<ObjectHistoryNode>(all.Where(n => prev(n).Count == 0));
        var result = new List<ObjectHistoryNode>(all.Count);

        while (ready.Count > 0)
        {
            var pick = forward
                ? ready.OrderBy(n => n.EditDate).ThenBy(n => n.Id).First()
                : ready.OrderByDescending(n => n.EditDate).ThenByDescending(n => n.Id).First();
            ready.Remove(pick);
            result.Add(pick);

            foreach (var n in next(pick))
            {
                if (--pending[n] == 0)
                {
                    ready.Add(n);
                }
            }
        }

        // Круг в данных (быть не должно: время идёт в одну сторону) — остаток кладём по времени.
        if (result.Count < all.Count)
        {
            var placed = new HashSet<ObjectHistoryNode>(result);
            var rest = all.Where(n => !placed.Contains(n));
            result.AddRange(forward
                ? rest.OrderBy(n => n.EditDate).ThenBy(n => n.Id)
                : rest.OrderByDescending(n => n.EditDate).ThenByDescending(n => n.Id));
        }

        return result;
    }

    /// <summary>Разложить дорожки и отрезки линий по строкам (см. описание класса).</summary>
    private static void LayoutLanes(List<ObjectHistoryNode> rows,
        Func<ObjectHistoryNode, List<ObjectHistoryNode>> next, bool forward)
    {
        var lanes = new List<int?>();     // какие объекты ждут дорожки (null — место свободно)
        var widest = 1;

        foreach (var node in rows)
        {
            var above = new List<int?>(lanes);
            var laneIndex = above.IndexOf(node.Id);
            var arrived = laneIndex >= 0;    // дорожка к узлу шла сверху
            if (!arrived)
            {
                laneIndex = FreeSlot(above);
                above[laneIndex] = node.Id;
            }

            // СЛЕДУЮЩИЕ — В ПОРЯДКЕ ВРЕМЕНИ, ближайший первым: он наследует дорожку узла,
            // если его ещё никто не ждёт; иначе узел подсаживается к ждущей дорожке.
            var following = forward
                ? next(node).OrderBy(p => p.EditDate).ThenBy(p => p.Id).ToList()
                : next(node).OrderByDescending(p => p.EditDate).ThenByDescending(p => p.Id).ToList();

            var below = new List<int?>(above);
            for (var j = 0; j < below.Count; j++)
            {
                if (below[j] == node.Id)
                {
                    below[j] = null; // дорожки, ждавшие этот объект, в нём кончаются
                }
            }

            // СВЯЗЬ ИДЁТ ОТ УЗЛА К УЗЛУ (замечание пользователя): у каждой связи СВОЯ дорожка
            // до самой строки цели, где все дорожки к ней сходятся в кружке. Подсаживание к
            // чужой дорожке, уже ждущей ту же цель, давало линию, упирающуюся в другую линию, а
            // не в узел. Первая цель наследует место узла, прочие — свободные места.
            var ownLaneTaken = false;
            var placedAt = new Dictionary<int, int>();   // цель → место её дорожки от этого узла
            foreach (var target in following)
            {
                if (placedAt.ContainsKey(target.Id))
                {
                    continue;
                }

                if (!ownLaneTaken)
                {
                    below[laneIndex] = target.Id;
                    placedAt[target.Id] = laneIndex;
                    ownLaneTaken = true;
                }
                else
                {
                    var slot = FreeSlot(below);
                    below[slot] = target.Id;
                    placedAt[target.Id] = slot;
                }
            }

            var xNode = X(laneIndex);
            node.NetLines.Clear();

            for (var j = 0; j < above.Count; j++)
            {
                var xj = X(j);
                if (above[j] == node.Id)
                {
                    // Дорожка сверху приходит в узел (в том числе сходящиеся с соседних мест).
                    if (j != laneIndex || arrived)
                    {
                        node.NetLines.Add(new NetSegment(xj, 0, xNode, Mid));
                    }

                    continue;
                }

                // Чужая дорожка проходит насквозь, на том же месте.
                if (above[j] is not null)
                {
                    node.NetLines.Add(new NetSegment(xj, 0, xj, RowHeight));
                }
            }

            // Отрезки к целям — по СВОИМ дорожкам этого узла (та же цель может ждаться и на
            // чужой дорожке — к ней не ведём, см. выше).
            foreach (var k in placedAt.Values)
            {
                node.NetLines.Add(new NetSegment(xNode, Mid, X(k), RowHeight));
            }

            // Кружок узла 13×13 (как значок раскрытия дерева) — центром на дорожке и переломе.
            node.NetNodeMargin = new System.Windows.Thickness(xNode - 6.5, Mid - 6.5, 0, 0);
            widest = Math.Max(widest, Math.Max(above.Count, below.Count));

            // Хвост из пустых мест обрезаем: ширина считается по занятым.
            while (below.Count > 0 && below[^1] is null)
            {
                below.RemoveAt(below.Count - 1);
            }

            lanes = below;
        }

        // НАЗВАНИЯ — ОДНИМ СТОЛБЦОМ, правее самой широкой дорожки: иначе они прыгали бы от
        // строки к строке вслед за числом дорожек.
        var indent = widest * Step;
        foreach (var node in rows)
        {
            node.NetIndent = indent;
        }
    }

    /// <summary>Первое свободное место среди дорожек; нет — новое справа.</summary>
    private static int FreeSlot(List<int?> lanes)
    {
        var slot = lanes.IndexOf(null);
        if (slot >= 0)
        {
            return slot;
        }

        lanes.Add(null);
        return lanes.Count - 1;
    }

    /// <summary>Середина дорожки с полупиксельным сдвигом: линия в один пиксель без сглаживания ложится
    /// ровно в столбец пикселей, как прямоугольники дерева (иначе она размазалась бы на два).</summary>
    private static double X(int lane) => lane * Step + Half + 0.5;
}
