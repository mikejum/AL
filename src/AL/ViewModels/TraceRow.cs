using System.Globalization;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>
/// СТРОКА ИТОГА «ТРАССИРОВКИ» (решение пользователя, 11.10.2026: механизм свой, интерфейс заимствуется). Образец – строка
/// «Составных частей» (ComplectRow): значки «Фт», «Сч», «Вщ», «Пл», «Поступил», «Выбыл», «№», «Число» и «Ед.» – те же
/// свойства и те же правила показа (скопированы, не связаны: прежние отчёты будут удалены). Своё – отступ и раскрытие ветви
/// (дерево пути), доля корня, путь от корня, пометка находки и ветви без находки.
/// </summary>
public sealed partial class TraceRow : ObservableObject
{
    public TraceRow(TraceNode node, int depth, IReadOnlyList<TraceNode>? finds = null, bool labor = false)
    {
        Labor = labor;
        Node = node;
        Depth = depth;
        Finds = finds ?? new[] { node };
    }

    public TraceNode Node { get; }

    /// <summary>Режим «Труд» (16.10.2026): «доля» находки – часы корня в ней, числа – собственные величины объекта.</summary>
    public bool Labor { get; }

    /// <summary>Находки строки – детализация (у строки дерева – сам узел, у строки списка – все одноимённые).</summary>
    public IReadOnlyList<TraceNode> Finds { get; }

    public int Depth { get; }

    public bool HasChildren => Node.Children.Count > 0;

    [ObservableProperty]
    private bool _isExpanded = true;

    /// <summary>Значок раскрытия ветви (у листа – пусто).</summary>
    public string Toggle => !HasChildren ? string.Empty : IsExpanded ? "▾" : "▸";

    partial void OnIsExpandedChanged(bool value) => OnPropertyChanged(nameof(Toggle));

    public System.Windows.Thickness Indent => new(Depth * 18, 0, 0, 0);

    public string Name => Node.Name;

    public string Subject => Node.Subject;

    public bool Composite => Node.Composite;

    public bool Complex => Node.Complex;

    /// <summary>Код «Пл» – правило строки «Составных частей» (ComplectRow.PlannedCode).</summary>
    public int PlannedStatus => !Node.Planned ? 0
        : Node.Created < AppClock.Now ? (Node.Obligation ? 2 : 4) : (Node.Obligation ? 1 : 3);

    public int ObjectType => AbstractNames.TypeCode(Values.FirstNonZero()?.Code ?? 0, Node.Name);

    public string TimeText => Node.Created == DateTime.MinValue ? string.Empty
        : Node.Created.ToString("dd-MM-yyyy HH:mm", CultureInfo.CurrentCulture);

    public string DepartedText => Node.Departed is DateTime d ? d.ToString("dd-MM-yyyy HH:mm", CultureInfo.CurrentCulture) : string.Empty;

    public int OperationNumber => TraceSetupViewModel.ShownOperation(Node.Operation);

    public string OperationText => Node.Operation > 0 ? OperationNumber.ToString(CultureInfo.CurrentCulture) : string.Empty;

    /// <summary>Величины строки в доле корня (у строки списка – сумма находок); доля неизвестна – собственные.</summary>
    public Amounts Values => Finds.Aggregate(Amounts.Empty, (a, f) => Add(a, !Labor && f.Share is double k ? f.Own.Scale((decimal)k) : f.Own));

    private bool Unknown => !Labor && Finds.Any(f => f.Share is null);

    public string NumberText => UnitShow.Number(Node.Name, Values, Unknown);

    public string UnitText => UnitShow.Unit(Node.Name, Values, Unknown);

    /// <summary>Находка – полужирным; ветвь без находки – серым, с причиной.</summary>
    public bool IsFind => Node.IsFind;

    /// <summary>Подпись ветви без находки – без причины (решение пользователя, 14.10.2026).</summary>
    public const string NotFoundText = "[Определить невозможно]";   // прежде «[Без условия]», «[Не найдено]» (решения пользователя, 17.10.2026)

    public bool IsNotFound => Node.NotFound is not null;

    public string Note => Node.NotFound is not null ? TraceRow.NotFoundText : Node.IsFind ? "находка" : string.Empty;

    public string Path => Node.Path;

    /// <summary>Числа строки по столбцам окна «Данные» (подпись столбца – текст; 18.10.2026).</summary>
    public Dictionary<string, string> Data { get; } = new();

    private static Amounts Add(Amounts a, Amounts b)
    {
        foreach (var m in Measures.All)
        {
            if (b[m] is decimal v)
            {
                a = a.With(m, (a[m] ?? 0m) + v);
            }
        }

        return a;
    }
}
