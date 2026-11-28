using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>
/// «ТРАССИРОВКА» – ДЕРЕВО СВОЙСТВ «ОСТАТКОВ И ОБОРОТОВ» (решение пользователя, 11.10.2026: «начинаем с дерева; некоторые
/// пункты подходят, некоторые нет, не исключено, что придётся вставлять новые»). Ярлыки и разделы – копия
/// BalanceReportSetupViewModel.BuildTrees ЦЕЛИКОМ, КРОМЕ «ПЕРИОДОВ» (решение пользователя, 11.10.2026): «Свойства» (объекты,
/// субъекты, фазы, операции), «Отношения» (с разделами связанных субъектов), «Коэффициенты», «Служебные»; поле – выбранная ветвь,
/// значения условия – выбранные в её словаре. Свой ярлык «Трассировка» – свойства пути, которых в справочниках нет (обсуждаются).
/// </summary>
public sealed partial class TraceSetupViewModel
{
    private const string SubjectTable = "Справочник субъектов";
    private const string ObjectTable = "Справочник объектов";

    /// <summary>Разделы «Отношений» трудового воздействия – те же, что в «Остатках и оборотах» (14.10.2026).</summary>
    private const string ToolsTab = "Орудия (труд)";   // прежде «Орудия (Ов)» (решение пользователя, 19.10.2026)

    private const string TargetsTab = "Предметы (труд)";

    /// <summary>Раздел «Отношений» – операция, по которой узел выбыл (решение пользователя, 26.10.2026; только в «Трассировке»: в «Остатках и оборотах»
    /// у строки выбытия «Операции» и так дают операцию выбытия).</summary>
    internal const string DepartureOpsTab = "Операции (расход)";

    /// <summary>Подпись раздела по его дереву (раздел общего дерева либо ярлык) – раздел поля.</summary>
    private readonly Dictionary<ReferenceNavViewModel, string> _sectionCaptions = new();

    private readonly List<ReferenceNavViewModel> _plainTrees = new();

    private readonly List<PropertiesViewModel> _combined = new();

    /// <summary>Ярлыки левой панели: деревья (<see cref="ReportTreeTab"/>) и свой ярлык «Трассировка».</summary>
    public ObservableCollection<object> LeftTabs { get; } = new();

    /// <summary>Ярлык на экране.</summary>
    [ObservableProperty]
    private object? _shownLeft;

    private void BuildTrees()
    {
        ReferenceNavViewModel Tree(string ownerTable, bool? phaseSide = null, ObjectFieldsScope scope = ObjectFieldsScope.All,
            bool keyAsRoot = false)
            => new(_repo, _dialog, _shell, "", ownerTable, () => this)
            {
                PhaseSide = phaseSide,
                KeyAsRoot = keyAsRoot,
                ObjectScope = scope,
                ForReport = true,
            };

        ReportTreeTab Combine(string header, params (ReferenceNavViewModel Nav, string Caption)[] sections)
        {
            foreach (var (nav, caption) in sections)
            {
                _sectionCaptions[nav] = caption;
            }

            var combined = new PropertiesViewModel(header, sections);
            _combined.Add(combined);
            return new ReportTreeTab(header, combined);
        }

        ReportTreeTab Plain(string header, ReferenceNavViewModel nav)
        {
            _sectionCaptions[nav] = header;
            _plainTrees.Add(nav);
            return new ReportTreeTab(header, nav);
        }

        var consumers = Tree(SubjectTable, keyAsRoot: true);
        consumers.WithoutOtherSide = true;
        var counterparties = Tree(SubjectTable, keyAsRoot: true);
        counterparties.WithoutOwnSide = true;   // свой контрагентом не бывает (12.10.2026)

        // «[Выбранный объект]» в словаре «Названия» объектов (решение пользователя, 18.10.2026).
        var objects = Tree(ObjectTable, scope: ObjectFieldsScope.Regular);
        objects.WithSelectedObject = true;
        var actions = Tree("Поля операции");
        actions.FixedFields = new[] { new FixedBranch(AL.Data.OperationAction.Field, AL.Data.OperationAction.Values) };
        LeftTabs.Add(Combine("Свойства",
            (objects, "Объекты"),
            (Tree(SubjectTable), "Субъекты"),
            (Tree("Поля фазы", phaseSide: false), "Фаза (приход)"),
            (Tree("Поля фазы", phaseSide: true), "Фаза (расход)"),
            (Tree("Поля операции"), "Операции"),
            (actions, "Блоки"),
            (counterparties, "Контрагенты")));
        // «Контрагенты» – в «Объектах» под «Статьёй баланса», как в «Остатках и оборотах» (решение пользователя, 19.10.2026).
        _combined[^1].Nest(counterparties, objects, AL.Data.Operators.CounterpartyTreeAnchor);
        // «Связанные (поле)» – по разделу на ссылочное поле «Свойств» (SubjectLink), как в «Остатках и оборотах».
        IReadOnlyList<string> linkFields;
        try
        {
            linkFields = _repo.GetObjectLinkFields().ToList();
        }
        catch
        {
            linkFields = Array.Empty<string>();
        }

        // «ОРУДИЯ (Ов)» И «ПРЕДМЕТЫ (Пв)» – как в «Остатках и оборотах» (14.10.2026): орудие – объект («Название», без ветвей), предмет – свой,
        // работник либо вещь (без «Чужих»). Значение у узла – по операции, которой он создан (трудовое воздействие).
        var tools = Tree(ObjectTable, keyAsRoot: true);
        tools.KeyOnly = true;
        tools.LaborSides = true;   // ветви «Свои», «Работники», «Вещи» (решение пользователя, 18.10.2026)
        tools.WithSelectedObject = true;
        // Предмет – тоже объект без ветвей (14.10.2026, вторые), как в «Остатках и оборотах».
        var targets = Tree(ObjectTable, keyAsRoot: true);
        targets.KeyOnly = true;
        targets.LaborSides = true;   // ветви «Свои», «Работники», «Вещи» (решение пользователя, 18.10.2026)
        targets.WithSelectedObject = true;
        var senders = Tree(SubjectTable, keyAsRoot: true);
        var receivers = Tree(SubjectTable, keyAsRoot: true);
        senders.WithSelectedSubject = receivers.WithSelectedSubject = consumers.WithSelectedSubject = true;
        var linked = linkFields.Select(f => (Nav: Tree(SubjectTable, keyAsRoot: true), Caption: $"Связанные ({f}**)")).ToList();
        // Операция расхода объекта; в «Остатках и оборотах» её уже даёт обычная ветвь у строки расхода.
        var departureOps = Tree("Поля операции");
        LeftTabs.Add(Combine("Отношения", new[]
            {
                (senders, "Отправители (приход)"),
                (receivers, "Получатели (расход)"),
                (consumers, "Потребители (расход)"),
            }.Concat(linked).Append((tools, ToolsTab)).Append((targets, TargetsTab))
            .Append((departureOps, DepartureOpsTab)).ToArray()));
        departureOps.RootTip = AL.Services.Lang.T("Свойства операции, по которой объект выбыл (расходная фаза). У невыбывшего объекта значения пусты.");

        // Подсказки разделов – кто этот субъект (как в «Остатках и оборотах»).
        counterparties.RootTip = AL.Services.Lang.T("Субъект по обязательству (остатки)");
        senders.RootTip = AL.Services.Lang.T("Субъект, от которого получено (обороты)");
        receivers.RootTip = AL.Services.Lang.T("Субъект, которому передано (обороты)");
        consumers.RootTip = AL.Services.Lang.T("Субъект, который потребил (обороты)");
        foreach (var (nav, caption) in linked)
        {
            nav.RootTip = AL.Services.Lang.T("Субъект, связанный с объектом ссылкой") + " «" + caption["Связанные (".Length..^3] + "»";
        }

        tools.RootTip = AL.Services.Lang.T("Орудие, которым обработан объект (акт «Начислить труд»)");
        targets.RootTip = AL.Services.Lang.T("Предмет, обработанный объектом (акт «Начислить труд»)");
        LeftTabs.Add(Plain("Коэффициенты", Tree(ObjectTable, scope: ObjectFieldsScope.Prices)));

        LeftTabs.Add(Plain("Служебные", Tree(ObjectTable, scope: ObjectFieldsScope.Traits)));

        // ВКЛАДКА «ПУТЬ» (свои свойства обхода: «Начало ветви», «Источник», «Тип связи») СНЯТА (решение пользователя, 14.10.2026).

        // «ПЕРИОДЫ» НЕ КОПИРУЮТСЯ (решение пользователя, 11.10.2026).
        ShownLeft = LeftTabs[0];
    }

    private bool _treesLoaded;

    /// <summary>
    /// ДЕРЕВЬЯ – НЕ ПРИ ОТКРЫТИИ, А В ПРОСТОЕ ПОСЛЕ НЕГО (решение пользователя, 15.10.2026: окно открывалось 1,2–1,5 с, из них деревья
    /// ~0,3): нужны они только окну «Что ищем»; не успели – читаются при переходе на него.
    /// </summary>
    public void EnsureTrees()
    {
        if (!_treesLoaded)
        {
            LoadTrees();
        }
    }

    /// <summary>Деревья читаются из базы при открытии окна (структура справочников могла измениться).</summary>
    public void LoadTrees()
    {
        _treesLoaded = true;
        try
        {
            // ОДНОЙ ОБЛАСТЬЮ ЧТЕНИЯ (15.10.2026): прежде каждый раздел открывал свои соединения – 30 соединений на открытие окна.
            using var memo = _repo.ReadMemo();
            foreach (var nav in _plainTrees)
            {
                nav.Load();
            }

            foreach (var c in _combined)
            {
                c.Load();
            }
        }
        catch (Exception ex)
        {
            _dialog.ShowError(AL.Services.Lang.T("Не удалось прочитать свойства:") + "\n" + ex.Message);
        }
    }
}

