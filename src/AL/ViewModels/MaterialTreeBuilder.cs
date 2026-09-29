using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// Перевод дерева вещественного состава в узлы «Истории объекта».
///
/// ЗАЧЕМ ЧУЖОЙ УЗЕЛ. Вид дерева в «Истории» держится не на разметке, а на геометрии
/// строки: сквозные вертикали, отступ ветви, отрезки связей, квадратик раскрытия. Это
/// выверенный код (перелом линии на 13-м пикселе и прочие тонкости), и второй копии быть
/// не должно — иначе при первой правке два дерева разойдутся.
///
/// Поэтому вещественность строится на том же <see cref="ObjectHistoryNode"/>: время,
/// номер операции и субъект не заполняются, а показывает их своя строка — с нужными
/// столбцами (Сч, Вщ, иерархия, количество).
/// </summary>
public static class MaterialTreeBuilder
{
    public static List<ObjectHistoryNode> Build(MaterialNode root)
    {
        var node = ToNode(root);
        var roots = new List<ObjectHistoryNode> { node };

        // Геометрия — та же, что у «Истории».
        ObjectHistoryTreeViewModel.LayoutTree(roots);
        return roots;
    }

    /// <summary>
    /// Путь до узла — цепочкой узлов, а не строкой: по звеньям можно щёлкать, как в
    /// «Истории объекта».
    /// </summary>
    public static List<ObjectHistoryNode> PathTo(IEnumerable<ObjectHistoryNode> roots,
        ObjectHistoryNode? target)
    {
        if (target is null)
        {
            return new List<ObjectHistoryNode>();
        }

        foreach (var root in roots)
        {
            var path = new List<ObjectHistoryNode>();
            if (FindPath(root, target, path))
            {
                return path;
            }
        }

        return new List<ObjectHistoryNode> { target };
    }

    private static bool FindPath(ObjectHistoryNode node, ObjectHistoryNode target,
        List<ObjectHistoryNode> path)
    {
        path.Add(node);
        if (ReferenceEquals(node, target))
        {
            return true;
        }

        foreach (var child in node.Children)
        {
            if (FindPath(child, target, path))
            {
                return true;
            }
        }

        path.RemoveAt(path.Count - 1);
        return false;
    }

    /// <summary>Пройти по всем узлам — для «развернуть/свернуть всё».</summary>
    public static void ForEach(IEnumerable<ObjectHistoryNode> nodes, Action<ObjectHistoryNode> what)
    {
        foreach (var node in nodes)
        {
            what(node);
            ForEach(node.Children, what);
        }
    }

    private static ObjectHistoryNode ToNode(MaterialNode source)
    {
        var node = new ObjectHistoryNode(
            source.ObjectId, source.Name, source.Created, source.OperationNumber,
            source.Composite, source.Complex,
            // Значок «Пл» — ОДНИМ расчётом на всю Систему: 0 факт; 1/2 обязательство в
            // срок/просроченное; 3/4 плановый без контрагента в срок/просроченный. Прежде
            // просрочка здесь не выставлялась, и просроченное обязательство было серым.
            plannedStatus: ComplectRow.PlannedCode(source.Planned, source.Obligation, source.Created),
            subject: source.Subject,
            quantity: source.Quantity,
            mass: source.Mass,
            creation: source.Creation,
            obligation: source.Obligation)
        {
            // Лист дерева — простой элементарный объект, то есть найденная вещественная
            // часть. Такие строки подсвечиваются: они и есть ответ, остальное — путь.
            IsMaterialPart = source.Children.Count == 0 && !source.Composite && !source.Complex
        };

        foreach (var child in source.Children)
        {
            node.Children.Add(ToNode(child));
        }

        // Ветви раскрыты сразу: дерево поиска смотрят целиком, иначе теряется смысл
        // «откуда взялась эта часть».
        node.IsExpanded = true;
        return node;
    }
}
