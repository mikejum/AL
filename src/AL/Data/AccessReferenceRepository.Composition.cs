
namespace AL.Data;

/// <summary>
/// ДЕРЕВО СОСТАВА ПО КЛАССИФИКАТОРУ СВЯЗЕЙ (решение пользователя, 12.10.2026: «Составные части» – второй потребитель
/// классификатора после «Разобрать»). Отчёт «Составные части» и окно выбора частей «Разобрать» получают дерево прежнего вида
/// (<see cref="ObjectHistoryItem"/>), но строит его не свой разбор фаз, а связи <see cref="ObjectLinksOf"/>:
///   • СБОРКА – настоящее поколение: части объекта – её источники (тратит глубину);
///   • ПРОДОЛЖЕНИЕ, ДОЛЯ, ПРЕЖНЕЕ «Я», ШТУКА КУЧИ (единственный предок) – тот же объект: уровня не образуют, части берутся у
///     предка – в доле w (у половины кучи столов – половина ножек); исключение – составной «из одной части» («Изменить»
///     объявил элементарный составным): предок и есть его единственная часть;
///   • КУЧА ИЗ НЕСКОЛЬКИХ ШТУК (авто-соединение): части кучи – части её штук; штука без состава (болты) – сама часть;
///   • КУСОК СОСТАВНОГО – состав утерян (строка вопросов); плавка, извлечение, исполнение плана, граница – частей нет
///     (у составного – строка вопросов: состав не установить).
/// Прежний структурный обход (BuildHistoryCore со stopAt) этим заменён; «История» (без stopAt) – прежняя.
/// </summary>
public sealed partial class AccessReferenceRepository
{
    private ObjectHistoryItem? BuildCompositionTree(OleDbConnection conn, int rootId, int maxDepth)
    {
        var path = new HashSet<int>();
        var budget = 5000;
        var unlimited = maxDepth <= 0;

        // Части объекта: дети, обрыв глубиной, потерянный предок, утерянный состав.
        (List<ObjectHistoryItem> Children, bool Truncated, bool Lost, bool StructureLost) Parts(int id, bool composite, int depthLeft, ObjectLinks? known = null)
        {
            var none = (new List<ObjectHistoryItem>(), false, false, false);
            var links = known ?? ObjectLinksOf(conn, id);
            if (links.Links.Count == 0)
            {
                return none;
            }

            var kinds = links.Links.Select(l => l.Kind).Distinct().ToList();

            // Сборка – поколение.
            if (kinds.Count == 1 && kinds[0] == LinkKind.Assembly)
            {
                if (!unlimited && depthLeft <= 0)
                {
                    return (new List<ObjectHistoryItem>(), true, false, false);
                }

                var children = new List<ObjectHistoryItem>();
                var lost = false;
                var truncated = false;
                foreach (var link in links.Links)
                {
                    var child = Node(link.ParentId, depthLeft - 1);
                    if (child is null)
                    {
                        lost = true;
                        continue;
                    }

                    truncated |= child.Truncated;
                    if (children.All(c => c.ObjectId != child.ObjectId))
                    {
                        children.Add(child);
                    }
                }

                return (children, truncated, lost, false);
            }

            // Тот же объект (единственный предок): части – у предка, в доле.
            if (links.Links.Count == 1 && kinds[0] is LinkKind.Continuation or LinkKind.Share or LinkKind.PreviousSelf
                    or LinkKind.HeapTerm)
            {
                var link = links.Links[0];
                if (ReadHistoryObject(conn, link.ParentId) is not { } parent || !path.Add(link.ParentId))
                {
                    return (new List<ObjectHistoryItem>(), false, true, false);
                }

                try
                {
                    // СОСТАВНОЙ ИЗ ОДНОЙ ЧАСТИ (решение пользователя, 11.09.2026): прежний объект и есть его часть.
                    if (link.Kind == LinkKind.Continuation && composite && !parent.Composite)
                    {
                        path.Remove(link.ParentId);
                        var canDescend = unlimited || depthLeft > 0;
                        var single = canDescend ? Node(link.ParentId, depthLeft - 1) : null;
                        return single is null
                            ? (new List<ObjectHistoryItem>(), !canDescend, canDescend, false)
                            : (new List<ObjectHistoryItem> { single }, single.Truncated, false, false);
                    }

                    var sub = Parts(link.ParentId, parent.Composite, depthLeft);
                    var scaled = link.Weight is double w && Math.Abs(w - 1d) > 1e-9
                        ? sub.Children.Select(c => Scaled(c, w)).ToList()
                        : sub.Children;
                    return (scaled, sub.Truncated, sub.Lost, sub.StructureLost);
                }
                finally
                {
                    path.Remove(link.ParentId);
                }
            }

            // Куча из нескольких штук: части кучи – части её штук; штука без состава – сама часть.
            if (kinds.Count == 1 && kinds[0] == LinkKind.HeapTerm)
            {
                var children = new List<ObjectHistoryItem>();
                var truncated = false;
                var lost = false;
                var structureLost = false;
                foreach (var link in links.Links)
                {
                    var term = Node(link.ParentId, depthLeft);
                    if (term is null)
                    {
                        lost = true;
                        continue;
                    }

                    truncated |= term.Truncated;
                    lost |= term.PartsUnknown;
                    var items = (IEnumerable<ObjectHistoryItem>)(term.Children.Count > 0 ? term.Children : new[] { term });

                    // ДОЛЯ ШТУКИ КУЧИ – по партиям (12.10.2026; прежде каждая штука целиком): из слагаемого в 2 штуки взята 1 –
                    // его части в половине.
                    if (link.Weight is double w && Math.Abs(w - 1d) > 1e-9)
                    {
                        items = items.Select(c => Scaled(c, w)).ToList();
                    }

                    foreach (var item in items)
                    {
                        if (children.All(c => c.ObjectId != item.ObjectId))
                        {
                            children.Add(item);
                        }
                    }
                }

                return (children, truncated, lost, structureLost);
            }

            // Кусок составного – состав утерян (решение пользователя, 18.09.2026).
            if (kinds.Contains(LinkKind.CompositePiece))
            {
                return (new List<ObjectHistoryItem>(), false, false, true);
            }

            // Плавка, извлечение, исполнение плана – частей нет; не узнанная связь – предок потерян.
            return (new List<ObjectHistoryItem>(), false, kinds.Contains(LinkKind.Unknown), false);
        }

        ObjectHistoryItem? Node(int id, int depthLeft)
        {
            AL.Services.ReportBuild.Check();
            if (--budget < 0 || !path.Add(id))
            {
                return null;
            }

            try
            {
                if (ReadHistoryObject(conn, id) is not { } info)
                {
                    return null;
                }

                var links = ObjectLinksOf(conn, id);
                var (children, truncated, lost, structureLost) = Parts(id, info.Composite, depthLeft, links);

                // Показываемый номер – сторона смотрящего (как в «Истории»): полученное – «Получение».
                var shownNumber = links.OperationNumber;
                if (AL.Services.OperationVerbs.IsTransfer(shownNumber) && !(info.Planned && info.Values.AnyNegative))
                {
                    shownNumber = AL.Services.OperationVerbs.Mirror(shownNumber);
                }

                var creation = links.ServiceOperation ? 1 : 0;
                return new ObjectHistoryItem(id, info.Name, info.EditDate, shownNumber,
                    info.Composite, info.Complex, info.Planned, info.Subject, false, info.Quantity, info.Mass, info.Sum,
                    links.ServiceOperation, creation, children, info.Obligation, info.Departed,
                    truncated, info.Work, info.Reserved,
                    PartsUnknown: structureLost || lost || (info.Composite && children.Count == 0 && (unlimited || depthLeft > 0) && !truncated),
                    Values: info.Values);
            }
            finally
            {
                path.Remove(id);
            }
        }

        return Node(rootId, maxDepth);
    }
}
