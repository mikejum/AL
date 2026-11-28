using System.Collections.ObjectModel;
using System.Globalization;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// «Операции → Разобрать», второе окно: та же вложенность объекта в трёх режимах
/// (таблица, форма, дерево), но снизу добавлено окошко выбора — в него складываются
/// составные части, подлежащие изъятию.
///
/// Ограничение отбора: нельзя взять вместе часть и то, во что она входит. Изъятие
/// внешней части уносит с собой и внутреннюю, поэтому такая пара бессмысленна.
/// Сам разбираемый объект тоже не отбирается: из себя его не изымают.
/// </summary>
public sealed partial class DisassemblePartsViewModel : ComplectViewModel, IDivideWindow
{
    public DisassemblePartsViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, int objectId)
        : base(repo, appState, dialog, shell, objectId)
    {
        // ПРИТУХАНИЕ КНОПОК ОКОШКА ВЫБОРА (замечено пользователем, 11.09.2026): доступность
        // пересчитывается при любом изменении того, от чего она зависит.
        Chosen.CollectionChanged += (_, _) => NotifyChosenButtons();
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(Selected) or nameof(SelectedTreeNode) or nameof(IsTreeMode))
            {
                NotifyChosenButtons();
            }
        };
    }

    /// <summary>Разборка выбранного объекта целиком, включая все штуки кучи.</summary>
    protected override bool? SingleUnit => false;

    /// <summary>«В выбор»: есть помеченные, ещё не выбранные, либо под курсором невыбранная часть.</summary>
    private bool CanAddToChosen()
    {
        if (MarkedIds.Count > 0)
        {
            return MarkedIds.Any(id => Chosen.All(c => c.Id != id));
        }

        var item = Candidate();
        return item is not null
               && (Root is null || item.ObjectId != Root.ObjectId)
               && Chosen.All(c => c.Id != item.ObjectId);
    }

    /// <summary>«Убрать»: в окошке выбора что-то выделено.</summary>
    private bool CanRemoveFromChosen() => SelectedChosen.Count > 0 || ChosenSelected is not null;

    /// <summary>«Очистить»: окошко выбора не пусто.</summary>
    private bool CanClearChosen() => Chosen.Count > 0;

    /// <summary>Доступность кнопки «в выбор» — для разметки (кнопка работает щелчком, не командой).</summary>
    public bool CanAddNow => CanAddToChosen();

    /// <summary>Пересчитать доступность кнопок окошка выбора (зовёт и вид — после пометок и выделения).</summary>
    public void NotifyChosenButtons()
    {
        AddToChosenCommand.NotifyCanExecuteChanged();
        RemoveFromChosenCommand.NotifyCanExecuteChanged();
        ClearChosenCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanAddNow));
    }

    partial void OnChosenSelectedChanged(ComplectRow? value) => NotifyChosenButtons();

    /// <summary>Окно отбирает части, а не просто показывает вложенность.</summary>
    public override bool IsPicker => true;

    /// <summary>2-е окно «Разобрать/Вынуть» — своя глава (та же, что у 3-го окна).</summary>
    public override string HelpTopic => "Разобрать/Вынуть";

    protected override string HeaderPrefix => "2. Вынуть из составного объекта части";

    /// <summary>Заголовок самодостаточен — название объекта не дописываем.</summary>
    protected override bool ShowRootNameInHeader => false;

    /// <summary>Вынимать можно только настоящие части — строки вопросов здесь нет.</summary>
    protected override bool ShowsUnknownParts => false;

    /// <summary>Вынимать можно только части: под элементарной частью ветвей нет (тест 171).</summary>
    protected override bool PrunesUnderElementary => true;

    /// <summary>Отобранные к изъятию части — нижнее окошко выбора.</summary>
    public ObservableCollection<ComplectRow> Chosen { get; } = new();

    /// <summary>Строка под курсором в окошке выбора.</summary>
    [ObservableProperty]
    private ComplectRow? _chosenSelected;

    /// <summary>Выделенные строки окошка выбора (множественный выбор) — держит вид.</summary>
    public List<ComplectRow> SelectedChosen { get; } = new();

    public string ChosenCountText => Chosen.Count.ToString(CultureInfo.CurrentCulture);

    /// <summary>Объект под выделенным узлом дерева — для перетаскивания из дерева.</summary>
    public ObjectHistoryItem? TreeCandidate()
        => SelectedTreeNode is null ? null : FindItem(SelectedTreeNode.Id);

    /// <summary>Объект по номеру узла (для множественного отбора из дерева).</summary>
    public ObjectHistoryItem? ItemById(int objectId) => FindItem(objectId);

    /// <summary>Номера узлов, помеченных Ctrl+щелчком в дереве (держит вид).</summary>
    public System.Collections.Generic.List<int> MarkedIds { get; } = new();

    /// <summary>
    /// Объект под курсором: в дереве — выделенный узел, иначе — строка таблицы.
    /// Узел дерева хранит только номер, сам объект берётся из загруженной иерархии.
    /// </summary>
    private ObjectHistoryItem? Candidate()
    {
        if (IsTreeMode)
        {
            return SelectedTreeNode is null ? null : FindItem(SelectedTreeNode.Id);
        }

        return Selected?.Item;
    }

    /// <summary>Положить в окошко выбора: все помеченные (Ctrl+щелчок) части, а если
    /// пометок нет — то, что под курсором.</summary>
    [RelayCommand(CanExecute = nameof(CanAddToChosen))]
    private void AddToChosen()
    {
        if (MarkedIds.Count > 0)
        {
            foreach (var id in MarkedIds.ToList())
            {
                var marked = FindItem(id);
                if (marked is not null)
                {
                    TryAdd(marked);
                }
            }

            return;
        }

        var item = Candidate();
        if (item is null)
        {
            Dialog.ShowMessage("Выберите составную часть.");
            return;
        }

        TryAdd(item);
    }

    /// <summary>
    /// Положить объект в окошко выбора со всеми проверками. Отдельным методом,
    /// потому что объект приходит и от кнопки, и перетаскиванием мышью.
    /// </summary>
    public bool TryAdd(ObjectHistoryItem item)
    {
        if (Root is not null && item.ObjectId == Root.ObjectId)
        {
            Dialog.ShowMessage("Объект сам из себя не изымается.");
            return false;
        }

        foreach (var chosen in Chosen)
        {
            if (chosen.Id == item.ObjectId)
            {
                Dialog.ShowMessage($"«{item.Name}» уже отобран.");
                return false;
            }

            if (IsWithin(item, chosen.Item))
            {
                Dialog.ShowMessage(
                    $"«{item.Name}» входит в состав «{chosen.Name}». Вместе их выбрать "
                        + $"нельзя.");
                return false;
            }

            if (IsWithin(chosen.Item, item))
            {
                Dialog.ShowMessage(
                    $"«{chosen.Name}» входит в состав «{item.Name}». Вместе их выбрать "
                        + $"нельзя.");
                return false;
            }
        }

        Chosen.Add(RowOf(item));
        OnPropertyChanged(nameof(ChosenCountText));
        return true;
    }

    /// <summary>
    /// Путь к части с данным ID: индексы ветвей от корня (пусто — сам корень).
    /// Порядок ветвей совпадает с порядком составных частей в базе, поэтому индексы
    /// годятся для репозитория.
    ///
    /// УЗЛЫ-ИЗМЕНЕНИЯ ПРОЗРАЧНЫ. В дереве у объекта, прошедшего «Изменить»/«Актуализировать»,
    /// появляется ребёнок — ОН ЖЕ САМ до правки (<c>IsChange</c>). Это не составная часть, а
    /// та же вещь на шаг назад по истории, и уровня состава она не образует: в дереве её и
    /// рисуют на отступе родителя. Значит, индекса пути она занимать не должна.
    ///
    /// Пока занимала — получалась описанная пользователем беда: «Яблоко» и «Грушу» изменили,
    /// собрали в «Набор», а при разборке выбор «Яблока» на НИЖНЕМ уровне давал путь [0,0]
    /// вместо [0]. Дальше по этому пути репозиторий искал состав у самого «Яблока» (у
    /// которого его нет), а окно, не сумев определить единственный остаток, показывало в
    /// «Стало» название целого — «Набор» вместо «Груши».
    /// </summary>
    /// <summary>Совпадают ли пути (поэлементно).</summary>
    private static bool PathEquals(IReadOnlyList<int> a, IReadOnlyList<int> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (var i = 0; i < a.Count; i++)
        {
            if (a[i] != b[i])
            {
                return false;
            }
        }

        return true;
    }

    internal static bool FindPath(ObjectHistoryItem node, int targetId, List<int> path)
    {
        for (var i = 0; i < node.Children.Count; i++)
        {
            var child = node.Children[i];

            // Тот же объект до правки: индекс не тратим — путь к нему равен пути к родителю.
            if (child.IsChange)
            {
                if (child.ObjectId == targetId || FindPath(child, targetId, path))
                {
                    return true;
                }

                continue;
            }

            path.Add(i);
            if (child.ObjectId == targetId || FindPath(child, targetId, path))
            {
                return true;
            }

            path.RemoveAt(path.Count - 1);
        }

        return false;
    }

    /// <summary>Убрать из окошка выбора все выделенные строки (или строку под курсором).</summary>
    [RelayCommand(CanExecute = nameof(CanRemoveFromChosen))]
    private void RemoveFromChosen()
    {
        var rows = SelectedChosen.Count > 0
            ? SelectedChosen.ToList()
            : (ChosenSelected is null ? new List<ComplectRow>() : new List<ComplectRow> { ChosenSelected });

        if (rows.Count == 0)
        {
            Dialog.ShowMessage("Выберите строку в окне выбора.");
            return;
        }

        foreach (var row in rows)
        {
            Remove(row);
        }
    }

    /// <summary>Очистить окошко выбора целиком (все части сразу).</summary>
    [RelayCommand(CanExecute = nameof(CanClearChosen))]
    private void ClearChosen()
    {
        if (Chosen.Count == 0)
        {
            return;
        }

        Chosen.Clear();
        SelectedChosen.Clear();
        ChosenSelected = null;
        OnPropertyChanged(nameof(ChosenCountText));
    }

    /// <summary>Убрать конкретную строку — кнопкой или вытаскиванием мышью.</summary>
    public void Remove(ComplectRow row)
    {
        Chosen.Remove(row);

        if (ReferenceEquals(ChosenSelected, row))
        {
            ChosenSelected = null;
        }

        OnPropertyChanged(nameof(ChosenCountText));
    }

    /// <summary>
    /// Разбираемый объект и все его прежние состояния – цепочка «продолжений» классификатора связей («Изменить», учёт
    /// труда, передача между своими, остаток актуализации; 12.10.2026 – прежде по узлам-изменениям «Истории»).
    /// </summary>
    private HashSet<int> SameObjectIds(int objectId)
    {
        var ids = new HashSet<int> { objectId };
        try
        {
            var stack = new Stack<int>();
            stack.Push(objectId);
            while (stack.Count > 0 && ids.Count < 1000)
            {
                foreach (var link in Repo.GetObjectLinks(stack.Pop()).Links.Where(l => l.Kind == LinkKind.Continuation))
                {
                    if (ids.Add(link.ParentId))
                    {
                        stack.Push(link.ParentId);
                    }
                }
            }
        }
        catch (System.Exception ex)
        {
            DebugLog.Write($"прежние состояния объекта {objectId} не прочитаны: {ex.Message}");
        }

        return ids;
    }

    /// <summary>Переключатель операций «Разделить» новой кнопки (null – окно открыто прежним путём).</summary>
    public DivideSwitch? Switch { get; init; }

    /// <summary>Кнопка-список «Разделить» видна.</summary>
    public bool HasSwitch => Switch is not null;

    public void ChooseDivide(DivideKind kind)
    {
        if (Switch?.Choose(kind) == true)
        {
            Shell.CloseModal(false);
        }
    }

    /// <summary>Кнопка «Выбрать»: перейти к окну «Было»/«Стало».</summary>
    [RelayCommand]
    private void Pick()
    {
        // «РАЗДЕЛИТЬ» НОВОЙ КНОПКИ (27.10.2026): выбрано «Разрезать» – не своё действие, а переход в окно разрезания.
        if (Switch?.LeaveOnPick() == true)
        {
            Shell.CloseModal(false);
            return;
        }

        if (Chosen.Count == 0)
        {
            Dialog.ShowMessage("Переместите в окно выбора части, подлежащие изъятию.");
            return;
        }

        if (Root is null)
        {
            return;
        }

        // ИЗ САМОГО СЕБЯ НЕ ВЫНИМАЮТ (тест пользователя № 21, 14.09.2026): объект до «Изменить»
        // или передачи — это разбираемый объект, а не его часть. В дереве состава такого узла нет
        // (узел-изменение уровня не образует), но отобрать его всё же можно было бы — запрет здесь,
        // до третьего окна.
        var self = SameObjectIds(Root.ObjectId);
        if (Chosen.Any(r => self.Contains(r.Id)))
        {
            Dialog.ShowMessage("Вы пытаетесь вынуть объект из самого себя. Это невозможно: вынимайте составные части.");
            return;
        }

        // Каждой изымаемой части — её путь в дереве вложенности (индексы ветвей от
        // корня). Путь однозначен: одинаковые части лежат на разных уровнях.
        var picked = new List<(ComplectRow Row, IReadOnlyList<int> Path)>();
        foreach (var row in Chosen)
        {
            var path = new List<int>();
            if (!FindPath(Root, row.Id, path))
            {
                Dialog.ShowMessage($"Не удалось определить положение части «{row.Name}» в объекте.");
                return;
            }

            // РАЗНЫЕ ЧАСТИ — РАЗНЫЕ ПУТИ. Узлы-изменения прозрачны (см. FindPath), и два
            // разных узла в дереве могут дать один и тот же путь: так бывает у объекта,
            // прошедшего актуализацию несколько раз, — все его прежние состояния лежат
            // рядом. Изъять «их обоих» нельзя: в составе это ОДНА часть, и репозиторий
            // изъял бы её один раз, молча потеряв вторую строку выбора.
            if (picked.Any(p => PathEquals(p.Path, path)))
            {
                Dialog.ShowMessage(
                    $"«{row.Name}» – тот же объект, что уже отобран, только на другом шаге "
                    + "его истории. В составе это одна часть: выберите её один раз.");
                return;
            }

            picked.Add((row, path));
        }

        // ЧАСЫ — СРАЗУ ПОСЛЕ «ДАЛЬШЕ» (просьба пользователя, 14.09.2026): третье окно читает
        // базу (справочник, свойства фаз) и появляется не мгновенно, а указатель молчал.
        UiBusy.UntilRendered();
        // Область чтения (07.10.2026): окно при открытии спрашивает одни и те же поля и названия – раз.
        DisassembleOperationViewModel operation;
        using (Repo.ReadMemo())
        {
            operation = new DisassembleOperationViewModel(Repo, Dialog, Shell, Root, picked);
            if (!operation.Load())
            {
                return;
            }
        }

        if (Shell.ShowModal(operation) == true)
        {
            // Разборка записана — отбор использован.
            Chosen.Clear();
            OnPropertyChanged(nameof(ChosenCountText));
            Shell.CloseModal(true);
        }
    }
}
