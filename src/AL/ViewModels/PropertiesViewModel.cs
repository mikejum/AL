using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// «НАСТРОЙКА → 1. СВОЙСТВА» – ОДНО ДЕРЕВО ВМЕСТО ЧЕТЫРЁХ ОКОН (решение пользователя, 07.10.2026; прежде «Свойства объектов»,
/// «Свойства субъектов», «Свойства фаз» на двух вкладках, «Свойства операций»). Корень «Свойства», под ним разделы
/// «Объекты», «Субъекты», «Фаза (по приходу)», «Фаза (по расходу)», «Операции» – КОРНИ ПРЕЖНИХ ДЕРЕВЬЕВ
/// (<see cref="ReferenceNavViewModel"/>), под каждым – своя иерархия. Таблицы открываются, как прежде.
///
/// Как устроено: окно дерева одно (<see cref="ReferenceNavViewModel"/> раздела, чья ветвь выбрана, – <see cref="Active"/>);
/// его дерево показывает общий список <see cref="TreeRoots"/>, панели (словарь, синонимы) и верхний ряд значков – модели
/// активного раздела, поэтому значки притухают по выбранной ветви. Корень «Свойства» ничьим не является: на нём всё
/// притушено. Корни разделов правке недоступны, как и корни прежних деревьев. «Сохранить» пишет все разделы.
/// В отчётах деревья прежние.
/// </summary>
public sealed partial class PropertiesViewModel : NavItemViewModel
{
    private readonly ReferenceNavViewModel[] _sections;
    private readonly ObjectHistoryNode _top;
    private int _suspend;

    public PropertiesViewModel(params (ReferenceNavViewModel Nav, string Caption)[] sections)
        : this("Свойства", sections)
    {
    }

    /// <summary>Общее дерево с корнем <paramref name="topCaption"/> (в отчёте – и «Отношения с...», 07.10.2026).</summary>
    public PropertiesViewModel(string topCaption, params (ReferenceNavViewModel Nav, string Caption)[] sections)
    {
        _sections = sections.Select(s => s.Nav).ToArray();
        _top = new ObjectHistoryNode(0, topCaption, default, 0, false, false, plannedStatus: 0)
        {
            NavKind = 0,
            NavNumber = "1",
            IsExpanded = true
        };

        foreach (var (nav, caption) in sections)
        {
            nav.Combined = this;
            nav.RootCaption = caption;
            if (!nav.ForReport)
            {
                nav.OpensAsPage = true;   // в отчёте «Перейти» нет
            }

            // Раздел перестраивает своё дерево после каждой правки (новые узлы) – общее дерево собирается заново.
            nav.Roots.CollectionChanged += (_, _) => Rebuild();
        }

        _active = _sections[0];
    }

    public override string Title => "Свойства";

    public override string HeaderText => "Свойства";

    /// <summary>Помощь – глава «Справочники»: она и описывает общее дерево.</summary>
    public override string HelpTopic => "Справочники";

    /// <summary>
    /// ОТКРЫТЬ «УМОЛЧАНИЯ» (решение пользователя, 28.10.2026): кнопка справа внизу дерева «Настройка → 1. Свойства»; ставит
    /// MainViewModel. У деревьев отчётов не задано – кнопки нет.
    /// </summary>
    public Action? OpenDefaults { get; set; }

    /// <summary>Разделы в порядке дерева.</summary>
    public IReadOnlyList<ReferenceNavViewModel> Sections => _sections;

    /// <summary>Общее дерево окна: один корень «Свойства».</summary>
    public ObservableCollection<ObjectHistoryNode> TreeRoots { get; } = new();

    /// <summary>Раздел, чья ветвь выбрана: его модель – DataContext окна дерева.</summary>
    [ObservableProperty]
    private ReferenceNavViewModel _active;

    /// <summary>Выбран корень «Свойства» (ничей): значки притушены, словаря нет.</summary>
    public bool TopSelected { get; private set; }

    /// <summary>Выбранная ветвь общего дерева.</summary>
    public ObjectHistoryNode? SelectedNode => TopSelected ? _top : Active.Selected;

    /// <summary>Перечитать все разделы из базы (при открытии страницы); выбор активного раздела сохраняется.</summary>
    public void Load()
    {
        var changed = false;
        _suspend++;
        // ОДНА ОБЛАСТЬ ЧТЕНИЯ НА ПЯТЬ РАЗДЕЛОВ (09.10.2026): реестры доп. справочников, порядка и скрытых полей – раз, а не пять.
        using var scope = _sections[0].ReadScope();
        try
        {
            foreach (var nav in _sections)
            {
                nav.Load();
                changed |= nav.LastLoadChanged;
            }
        }
        finally
        {
            _suspend--;
        }

        // СТРУКТУРА ВСЕХ РАЗДЕЛОВ ТА ЖЕ – ОБЩЕЕ ДЕРЕВО НЕ ПЕРЕСОБИРАЕМ (09.10.2026, окно запоминается): пересборка заново строила
        // все строки дерева на экране.
        if (!changed && _top.Children.Count > 0)
        {
            return;
        }

        Rebuild();
    }

    /// <summary>Окно строится заранее (PageCache.Prebuild, 09.10.2026) – дерево читается тогда же.</summary>
    public override void PrepareForPrebuild()
    {
        if (_top.Children.Count == 0)
        {
            Load();
        }
    }

    /// <summary>
    /// Выбрана ветвь общего дерева (щелчок, стрелки): раздел-владелец становится активным, у прочих выбор снимается
    /// (иначе их подсветка оставалась бы в дереве второй).
    /// </summary>
    public void Select(ObjectHistoryNode node)
    {
        if (ReferenceEquals(node, _top))
        {
            TopSelected = true;
            _top.IsSelectedNode = true;
            foreach (var nav in _sections)
            {
                ClearSelection(nav);
            }

            OnPropertyChanged(nameof(TopSelected));
            OnPropertyChanged(nameof(SelectedNode));
            return;
        }

        var owner = _sections.FirstOrDefault(n => n.OwnsNode(node));
        if (owner is null)
        {
            return;
        }

        TopSelected = false;
        _top.IsSelectedNode = false;
        foreach (var nav in _sections.Where(n => !ReferenceEquals(n, owner)))
        {
            ClearSelection(nav);
        }

        Active = owner;
        node.IsSelectedNode = true;
        owner.Selected = node;
        OnPropertyChanged(nameof(TopSelected));
        OnPropertyChanged(nameof(SelectedNode));
    }

    /// <summary>Показать раздел (значок «дерево» из его таблицы): страница «Свойства», выбран корень раздела.</summary>
    public void Reveal(ReferenceNavViewModel nav)
    {
        RevealRequested?.Invoke();
        if (nav.Roots.FirstOrDefault() is { } root)
        {
            Select(root);
        }
    }

    /// <summary>Просьба показать страницу «Свойства» (её ведёт главное окно).</summary>
    public event Action? RevealRequested;

    private static void ClearSelection(ReferenceNavViewModel nav)
    {
        if (nav.Selected is { } selected)
        {
            selected.IsSelectedNode = false;
            nav.Selected = null;
        }
    }

    /// <summary>
    /// Собрать общее дерево заново: корень «Свойства» и корни разделов под ним. Выделение – только у активного раздела
    /// (или у корня «Свойства»): дерево на экране выделяет строку по признаку узла, и чужой выделенный узел перехватил
    /// бы активный раздел.
    /// </summary>
    private void Rebuild()
    {
        if (_suspend > 0)
        {
            return;
        }

        var roots = _sections.Where(n => !_nested.ContainsKey(n)).Select(n => n.Roots.FirstOrDefault()).ToList();
        if (_nested.Keys.Any(n => n.Roots.FirstOrDefault() is null))
        {
            return;
        }
        if (roots.Any(r => r is null))
        {
            return; // раздел как раз перестраивается – соберём, когда корень появится
        }

        foreach (var nav in _sections.Where(n => TopSelected || !ReferenceEquals(n, Active)))
        {
            ClearSelection(nav);
        }

        _top.Children.Clear();
        foreach (var root in roots)
        {
            _top.Children.Add(root!);
        }

        // ВЛОЖЕННЫЕ РАЗДЕЛЫ (19.10.2026): корень раздела – веткой хозяина сразу за полем <after> (нет такого – последним).
        foreach (var (nav, (host, after)) in _nested)
        {
            var nestedRoot = nav.Roots.First();
            if (host.Roots.FirstOrDefault() is not { } hostRoot)
            {
                continue;
            }

            RemoveEverywhere(hostRoot, nestedRoot);
            var i = hostRoot.Children.FindIndex(c => string.Equals(c.Name, after, StringComparison.Ordinal));
            hostRoot.Children.Insert(i < 0 ? hostRoot.Children.Count : i + 1, nestedRoot);
        }

        // Геометрия строк (уровни, линии связи) – заново по всему дереву: у разделов корень теперь на втором уровне.
        var all = new List<ObjectHistoryNode>();
        Collect(_top, all);
        foreach (var n in all)
        {
            n.Guides.Clear();
            n.NavSection = roots.Contains(n);
        }

        HistoryTree.LayoutTree(new[] { _top });

        TreeRoots.Clear();
        TreeRoots.Add(_top);
        _top.IsSelectedNode = TopSelected;
    }

    private static void RemoveEverywhere(ObjectHistoryNode parent, ObjectHistoryNode node)
    {
        parent.Children.Remove(node);
        foreach (var child in parent.Children)
        {
            RemoveEverywhere(child, node);
        }
    }

    /// <summary>
    /// ВЛОЖИТЬ РАЗДЕЛ В ДРУГОЙ (решение пользователя, 19.10.2026: «Контрагенты» – в «Объектах» под «Статьёй баланса»): корень раздела
    /// <paramref name="nav"/> показывается веткой корня раздела <paramref name="host"/> сразу за полем <paramref name="after"/>.
    /// Категория поля – по-прежнему по разделу (его модели), выбор и словарь – его.
    /// </summary>
    public void Nest(ReferenceNavViewModel nav, ReferenceNavViewModel host, string after)
    {
        _nested[nav] = (host, after);
        Rebuild();
    }

    private readonly Dictionary<ReferenceNavViewModel, (ReferenceNavViewModel Host, string After)> _nested = new();

    private static void Collect(ObjectHistoryNode node, List<ObjectHistoryNode> into)
    {
        into.Add(node);
        foreach (var child in node.Children)
        {
            Collect(child, into);
        }
    }

    // ==================== Сохранение ====================

    /// <summary>«Сохранить» – все разделы с несохранёнными правками разом.</summary>
    [RelayCommand]
    public void SaveAll()
    {
        var active = Active;
        var selected = active.Selected;
        _suspend++;
        try
        {
            foreach (var nav in _sections.Where(n => n.CanSave))
            {
                nav.SaveCommand.Execute(null);
            }
        }
        finally
        {
            _suspend--;
        }

        Rebuild();

        // Сохранение перечитывает разделы – выбор остаётся у активного (раздел сам вернул его по пути имён).
        if (!TopSelected && active.Selected is { } again)
        {
            Select(again);
        }
        else if (!TopSelected && selected is null && active.Roots.FirstOrDefault() is { } root)
        {
            Select(root);
        }

        OnSectionSaveStateChanged();
    }

    /// <summary>Есть что сохранить хоть в одном разделе.</summary>
    public bool CanSaveAll => _sections.Any(n => n.CanSave);

    /// <summary>У раздела сменилось «есть что сохранить» – кнопка окна общая.</summary>
    public void OnSectionSaveStateChanged()
    {
        OnPropertyChanged(nameof(CanSaveAll));
        foreach (var nav in _sections)
        {
            nav.NotifySaveShown();
        }
    }

    /// <summary>Уход со страницы: о несохранённом спрашивает каждый раздел про себя.</summary>
    public void PromptSaveIfDirty()
    {
        // ПРАВОК НЕТ – НИЧЕГО НЕ ДЕЛАЕМ (09.10.2026): прежде общее дерево пересобиралось при всяком уходе со страницы, а с
        // запомненным окном это ~170 мс перестройки строк дерева на каждом переходе.
        if (!_sections.Any(n => n.HasPendingChanges))
        {
            return;
        }

        _suspend++;
        try
        {
            foreach (var nav in _sections)
            {
                nav.PromptSaveIfDirty();
            }
        }
        finally
        {
            _suspend--;
        }

        Rebuild();
    }
}
