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
/// «Вещественный состав» — окно результата: список простых элементарных объектов, из
/// которых в конечном счёте состоит выбранный сложный объект.
///
/// Дерева поиска здесь нет намеренно: оно показывало бы не результат, а путь обхода.
/// Если понадобится — добавится отдельно, обход в репозитории уже есть
/// (<c>GetMaterialComposition</c>).
///
/// Массы пока нет: для неё нужны правила переноса долей на каждом шаге (при плавке и
/// особенно при разрезании), и её стоит добавлять, убедившись, что состав определяется
/// верно.
/// </summary>
public sealed partial class MaterialCompositionViewModel : NavItemViewModel
{
    private readonly IReferenceRepository _repo;
    private readonly IAppState _appState;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;
    private readonly int _objectId;
    private readonly string _objectName;

    /// <remarks>
    /// <paramref name="appState"/> самому окну не нужен — он нужен «Детализации операции»,
    /// которую отсюда открывает кнопка «Показать операцию».
    /// </remarks>
    public MaterialCompositionViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, int objectId, string objectName)
    {
        _repo = repo;
        _appState = appState;
        _dialog = dialog;
        _shell = shell;
        _objectId = objectId;
        _objectName = objectName;

        // РЕЖИМ — ПОСЛЕДНИЙ, С КОТОРОГО ВЫШЛИ (тест пользователя № 33, 15.09.2026).
        _viewMode = Math.Clamp(UserSettings.Current.GetViewMode(ViewModeKey, 0), 0, 2);
    }

    private const string ViewModeKey = "material:view";

    public override string Title => "Вещественный состав";

    public override string HeaderText => "2. " + (string.IsNullOrWhiteSpace(_objectName)
        ? AL.Services.Lang.F("Вещественный состав объекта № {0}", _objectId)
        : AL.Services.Lang.F("Вещественный состав: {0}", _objectName));

    /// <summary>Найденные части: простые элементарные объекты, одинаковые схлопнуты.</summary>
    public ObservableCollection<MaterialPart> Parts { get; } = new();

    /// <summary>
    /// Дерево поиска: тот же обход, но с сохранением ветвления. В нём один и тот же
    /// объект может встретиться в нескольких местах — в списке ниже такие вхождения
    /// сложены.
    /// </summary>
    // ==================== Три режима просмотра ====================
    //
    // Таблица — итог (список частей), форма — то же по одной части, дерево — откуда
    // каждая часть взялась. Прежде дерево было отдельным, ТРЕТЬИМ окном, и это было
    // нелогично: смотрят-то одно и то же, только по-разному. Переключатель стандартный,
    // как в «Истории объекта» и «Составных частях».

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTableMode))]
    [NotifyPropertyChangedFor(nameof(IsFormMode))]
    [NotifyPropertyChangedFor(nameof(IsTreeMode))]
    [NotifyPropertyChangedFor(nameof(ModeText))]
    [NotifyPropertyChangedFor(nameof(PartPosition))]
    [NotifyPropertyChangedFor(nameof(ShowEmptyNote))]
    private int _viewMode;

    public bool IsTableMode => ViewMode == 0;

    public bool IsFormMode => ViewMode == 1;

    public bool IsTreeMode => ViewMode == 2;

    /// <summary>Вида «Сеть» здесь нет: общий переключатель режимов (ModeIcons) спрашивает его у всех.</summary>
    public bool IsNetworkMode => false;

    partial void OnViewModeChanged(int value)
    {
        NotifyNavPart();
        UserSettings.Current.SetViewMode(ViewModeKey, value);
        UserSettings.Current.Save();
    }

    /// <summary>Подсказка кнопки: какой режим показан сейчас.</summary>
    public string ModeText => ViewMode switch
    {
        1 => "Режим просмотра: форма",
        2 => "Режим просмотра: дерево",
        _ => "Режим просмотра: таблица"
    };

    /// <summary>Следующий режим по кругу: таблица → форма → дерево.</summary>
    /// <summary>
    /// ПРИТУХАНИЕ КНОПОК НАВИГАЦИИ: на первой записи недоступны «первая»/«предыдущая», на
    /// последней — «следующая»/«последняя». Правило Системы общее для всех окон (образец —
    /// ReportViewModelBase): кнопка, которой сейчас нечего делать, притухает, а не отвечает
    /// молчанием на нажатие.
    /// </summary>
    private bool CanGoBackPart() => Count() > 0 && IndexOfCurrent() > 0;

    private bool CanGoForwardPart() => Count() > 0 && IndexOfCurrent() < Count() - 1;

    /// <summary>Пересчитать доступность кнопок навигации (после перехода и смены набора).</summary>
    private void NotifyNavPart()
    {
        FirstPartCommand.NotifyCanExecuteChanged();
        PrevPartCommand.NotifyCanExecuteChanged();
        NextPartCommand.NotifyCanExecuteChanged();
        LastPartCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    // С ЗАЖАТОЙ CTRL — В ОБРАТНУЮ СТОРОНУ (решение пользователя): режимов несколько, и до
    // предыдущего иначе шли по кругу.
    private void CycleMode() => ViewMode = (ViewMode + (System.Windows.Input.Keyboard.Modifiers.HasFlag(
        System.Windows.Input.ModifierKeys.Control) ? 3 - 1 : 1)) % 3;

    /// <summary>Узлы дерева поиска — режим «дерево».</summary>
    public ObservableCollection<ObjectHistoryNode> TreeRoots { get; } = new();

    /// <summary>Текущий узел дерева: по нему строится строка пути.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PartPosition))]
    private ObjectHistoryNode? _currentNode;

    partial void OnCurrentNodeChanged(ObjectHistoryNode? value)
    {
        // Синее выделение названия — тем же признаком, что в «Истории»: узел помечается
        // текущим, а цвета фона и текста берутся из него.
        MaterialTreeBuilder.ForEach(TreeRoots, n => n.IsCurrent = false);
        if (value is not null)
        {
            value.IsCurrent = true;
        }

        BuildPath();
        NotifyNavPart();
    }

    /// <summary>
    /// Путь до выбранного узла — щёлкающимися звеньями, как в «Истории объекта»: по нему
    /// можно вернуться к любому узлу выше.
    /// </summary>
    public ObservableCollection<ObjectHistoryNode> PathItems { get; } = new();

    private void BuildPath()
    {
        PathItems.Clear();

        var path = MaterialTreeBuilder.PathTo(TreeRoots, CurrentNode);
        for (var i = 0; i < path.Count; i++)
        {
            // Стрелка разделяет звенья, поэтому у последнего её нет.
            path[i].IsLastPathItem = i == path.Count - 1;
            PathItems.Add(path[i]);
        }
    }

    /// <summary>Переход по звену пути: делает узел текущим и раскрывает путь к нему.</summary>
    [RelayCommand]
    private void GoToNode(ObjectHistoryNode? node)
    {
        if (node is null)
        {
            return;
        }

        node.IsSelectedNode = true;
        CurrentNode = node;
    }

    /// <summary>
    /// Все ветви развёрнуты. Одна кнопка в двух положениях вместо двух кнопок: действие
    /// парное, и держать под него два значка незачем — нажато значит «развёрнуто».
    /// </summary>
    [ObservableProperty]
    private bool _allExpanded = true;

    partial void OnAllExpandedChanged(bool value)
        => MaterialTreeBuilder.ForEach(TreeRoots, n => n.IsExpanded = value);

    // ==================== Навигация по частям ====================
    //
    // Как в предыдущем окне: первая / предыдущая / счётчик / следующая / последняя.
    // Ходит по списку частей — он один и тот же во всех режимах, просто показан
    // по-разному.

    /// <summary>Текущая часть — она же выделена в списке и показана в форме.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PartPosition))]
    [NotifyPropertyChangedFor(nameof(FormFields))]
    private MaterialPart? _currentPart;

    partial void OnCurrentPartChanged(MaterialPart? value) => NotifyNavPart();

    /// <summary>
    /// Листья дерева — найденные вещества. В дереве навигация идёт по НИМ, а не по
    /// списку: в списке одинаковые вещества схлопнуты, а в дереве каждое вхождение своё,
    /// и их больше. Поэтому счётчик при переходе на дерево меняется — так и должно быть.
    /// </summary>
    private List<ObjectHistoryNode> Leaves
    {
        get
        {
            var list = new List<ObjectHistoryNode>();
            MaterialTreeBuilder.ForEach(TreeRoots, n =>
            {
                if (n.IsMaterialPart)
                {
                    list.Add(n);
                }
            });

            return list;
        }
    }

    /// <summary>Счётчик вида «3 / 7»: по листьям в дереве, по списку в таблице и форме.</summary>
    public string PartPosition
    {
        get
        {
            if (IsTreeMode)
            {
                var leaves = Leaves;
                if (leaves.Count == 0)
                {
                    return "0 / 0";
                }

                var i = CurrentNode is null ? -1 : leaves.IndexOf(CurrentNode);

                // Узел не лист — позиции у него нет: показываем прочерк, а не первую
                // позицию, иначе счётчик врал бы.
                return i < 0 ? $"– / {leaves.Count}" : $"{i + 1} / {leaves.Count}";
            }

            if (Parts.Count == 0)
            {
                return "0 / 0";
            }

            var index = CurrentPart is null ? 0 : Parts.IndexOf(CurrentPart);
            return $"{Math.Max(index, 0) + 1} / {Parts.Count}";
        }
    }

    [RelayCommand(CanExecute = nameof(CanGoBackPart))]
    private void FirstPart() => MoveTo(0);

    [RelayCommand(CanExecute = nameof(CanGoBackPart))]
    private void PrevPart() => MoveTo(IndexOfCurrent() - 1);

    [RelayCommand(CanExecute = nameof(CanGoForwardPart))]
    private void NextPart() => MoveTo(IndexOfCurrent() + 1);

    [RelayCommand(CanExecute = nameof(CanGoForwardPart))]
    private void LastPart() => MoveTo(Count() - 1);

    private int Count() => IsTreeMode ? Leaves.Count : Parts.Count;

    private int IndexOfCurrent()
    {
        if (IsTreeMode)
        {
            return CurrentNode is null ? 0 : Math.Max(Leaves.IndexOf(CurrentNode), 0);
        }

        return CurrentPart is null ? 0 : Math.Max(Parts.IndexOf(CurrentPart), 0);
    }

    private void MoveTo(int index)
    {
        if (IsTreeMode)
        {
            var leaves = Leaves;
            if (leaves.Count == 0)
            {
                return;
            }

            var node = leaves[Math.Clamp(index, 0, leaves.Count - 1)];
            node.IsSelectedNode = true;
            CurrentNode = node;
            return;
        }

        if (Parts.Count == 0)
        {
            return;
        }

        CurrentPart = Parts[Math.Clamp(index, 0, Parts.Count - 1)];
    }

    /// <summary>
    /// Свойства текущей части для режима ФОРМЫ — обычный вид «Поле / Значение», как во
    /// всех операциях. Прежде форма показывала ту же таблицу узким набором столбцов, и
    /// это было не формой, а сжатой таблицей.
    /// </summary>
    public List<FieldEntry> FormFields
    {
        get
        {
            if (CurrentPart is not { } part)
            {
                return new List<FieldEntry>();
            }

            var fields = new List<FieldEntry>
            {
                // «Тип» — первым, как и столбец таблицы: значок измерителя был только в
                // таблице, а форма о типе молчала (замечено пользователем).
                new() { Name = "Фт", IconKind = "ObjectType", IconValue = part.ObjectType, IsReadOnly = true },
                new() { Name = "Сч", IconKind = "Composite", IconValue = part.Composite, IsReadOnly = true },
                new() { Name = "Вщ", IconKind = "Complex", IconValue = part.Complex, IsReadOnly = true },
                new() { Name = "Пл", IconKind = "Future", IconValue = part.Planned ? 1 : 0, IsReadOnly = true },
                new() { Name = "Объект", Value = part.Name, IsReadOnly = true }
            };

            // КОЛИЧЕСТВО — ТОЛЬКО КОГДА ЕМУ МОЖНО ВЕРИТЬ. Форма обходила этот запрет: таблица
            // столбец гасила, а форма показывала число всегда — и у весового вещества выводила
            // «Количество: 0», которого в таблице нет.
            if (QuantityKnown && part.QuantityText.Length > 0)
            {
                fields.Add(new FieldEntry
                {
                    Name = "Количество", Value = part.QuantityText, IsReadOnly = true
                });
            }

            // МАССА — ТЕМ ЖЕ ФОРМАТОМ, ЧТО И В ТАБЛИЦЕ. Прежде печаталось сырое число:
            // «0,16665000000000001» вместо «0,1667».
            fields.Add(new FieldEntry { Name = "Масса", Value = part.MassText, IsReadOnly = true });
            return fields;
        }
    }

    /// <summary>
    /// Можно ли доверять количествам. При разделении количество теряется: разрезав
    /// объект, уже не узнать, какая доля каждой вещественной части в какую часть попала.
    /// Тогда столбец с числами не показывается вовсе — лучше не показать, чем солгать.
    /// </summary>
    public bool QuantityKnown { get; private set; } = true;

    public bool QuantityUnknown => !QuantityKnown;

    /// <summary>Показывать ли пояснение вместо пустой таблицы.</summary>
    public bool IsEmpty => Parts.Count == 0;

    /// <summary>
    /// Показывать пояснение «состав определить не удалось». ТОЛЬКО ВНЕ РЕЖИМА ДЕРЕВА: все
    /// четыре элемента лежат в одной строке сетки, и прежде пояснение рисовалось ПОВЕРХ
    /// дерева — а дерево бывает непустым при пустом перечне частей (ни один спуск не дошёл
    /// до простого элементарного объекта).
    /// </summary>
    public bool ShowEmptyNote => IsEmpty && !IsTreeMode;

    public bool HasParts => Parts.Count > 0;

    public bool Load()
    {
        try
        {
            Parts.Clear();
            var result = _repo.GetMaterialComposition(_objectId);

            TreeRoots.Clear();
            if (result.Tree is not null)
            {
                foreach (var node in MaterialTreeBuilder.Build(result.Tree))
                {
                    TreeRoots.Add(node);
                }
            }

            CurrentNode = TreeRoots.FirstOrDefault();

            foreach (var part in result.Parts)
            {
                Parts.Add(part);
            }

            // СОСТАВ ИЗВЕСТЕН НЕ ПОЛНОСТЬЮ — СТРОКА ИЗ ВОПРОСОВ (решение пользователя, 17.09.2026):
            // ветвь оборвалась, не дойдя до веществ (сложный объект просто добавлен, связь сорвана
            // отменой, кончилась глубина обхода). Молчание читалось бы как «больше ничего нет».
            if (!result.Complete)
            {
                Parts.Add(new MaterialPart(0, "?", 0, null, Unknown: true));
            }

            QuantityKnown = result.QuantityKnown;
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось определить вещественный состав объекта.\n{ex.Message}");
            return false;
        }

        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(ShowEmptyNote));
        OnPropertyChanged(nameof(HasParts));
        CurrentPart = Parts.FirstOrDefault();
        OnPropertyChanged(nameof(PartPosition));
        OnPropertyChanged(nameof(QuantityKnown));
        OnPropertyChanged(nameof(QuantityUnknown));

        return true;
    }

    /// <summary>
    /// «Показать операцию»: детализация той операции, которой создан выбранный объект.
    /// В дереве это узел, в таблице и форме — вещество списка. У ВЕЩЕСТВА СПИСКА ИСТОЧНИК
    /// МОЖЕТ БЫТЬ НЕ ОДИН: одинаковые вещества в списке сложены, и тогда сказать, какой
    /// операцией «оно» создано, нельзя — <c>SourceId</c> в этом случае пуст, и мы честно
    /// отправляем человека в дерево, где каждое вхождение своё.
    /// </summary>
    [RelayCommand]
    private void ShowOperation()
    {
        if (!IsTreeMode && CurrentPart is { SourceId: null })
        {
            _dialog.ShowMessage(
                "Это вещество попало в объект из нескольких источников – "
                + "одной операции у него нет. Посмотрите его в режиме дерева: "
                + "там каждое вхождение показано отдельно.");
            return;
        }

        OperationDetailOpener.ShowForObject(_repo, _appState, _dialog, _shell,
            IsTreeMode ? CurrentNode?.Id : CurrentPart?.SourceId);
    }

    [RelayCommand]
    private void Back() => _shell.CloseModal(true);
}
