using System.Collections.Generic;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;

using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// «Настройка → Фазы». Редактирует таблицу «Поля фазы»: названия свойств фаз,
/// отдельно для прихода (ярлык «По приходу», Расходы=false) и расхода (ярлык
/// «По расходу», Расходы=true). Кнопки редактирования — над ярлыками, действуют на
/// активный ярлык. Оформление — как в справочниках, но без столбцов и навигации.
/// </summary>
public sealed partial class PhaseFieldsViewModel : NavItemViewModel, IExportableView
{
    private readonly IShellHost _shell;

    public PhaseFieldsViewModel(IReferenceRepository repo, IDialogService dialog, IShellHost shell)
    {
        _shell = shell;
        Income = new PhaseFieldSideViewModel(repo, dialog, shell, isExpense: false, header: "По приходу");
        Expense = new PhaseFieldSideViewModel(repo, dialog, shell, isExpense: true, header: "По расходу");

        // Тема помощи окон правки — та же, что у страницы: берём её у себя, а не строкой в
        // представлении, иначе связь с родительским окном держалась бы на совпадении текста.
        Income.HelpTopic = HelpTopic;
        Expense.HelpTopic = HelpTopic;
        // Сначала «По расходу», затем «По приходу». Активным по умолчанию — «По приходу».
        Sides = new[] { Expense, Income };
        _activeSide = Income;
    }

    public override string Title => "Фазы (приход/расход)";

    /// <summary>
    /// Показана встроенным окном (из дерева связанных таблиц), а не страницей меню:
    /// тогда окно само задаёт отступы, заголовок и «Назад».
    /// </summary>
    [ObservableProperty]
    private bool _isOverlay;

    [RelayCommand]
    private void Back() => _shell.CloseModal(true);

    /// <summary>
    /// Дерево связанных таблиц (иерархия свойств фаз). Открывается иконкой из окна.
    /// Присваивание РАЗДАЁТСЯ ОБЕИМ СТОРОНАМ: окна, открытые со стороны (допсправочник
    /// свойства), должны получить тот же значок возврата в иерархию.
    /// </summary>
    public ReferenceNavViewModel? Tree
    {
        get => _tree;
        set
        {
            _tree = value;
            Income.Tree = value;
            Expense.Tree = value;
        }
    }

    private ReferenceNavViewModel? _tree;

    /// <summary>Есть ли дерево — для показа иконки перехода к нему.</summary>
    public bool HasTree => Tree is not null;

    /// <summary>Открыть дерево связанных таблиц встроенным окном (с «Назад»).</summary>
    public void OpenTree()
    {
        if (Tree is null)
        {
            return;
        }

        Tree.ShowFromTable();
    }

    public override string HeaderText => SingleSide is null
        ? "Редактировать свойства фаз"
        : AL.Services.Lang.F("Свойства фаз – {0}", AL.Services.Lang.T(SingleSide.SideLabel));

    /// <summary>
    /// Одна сторона без ярлыков (когда таблицу открывают из ДЕРЕВА одной стороны): вкладки не
    /// нужны, сторона указывается в заголовке. <c>null</c> — обычный режим с двумя ярлыками.
    /// </summary>
    [ObservableProperty]
    private PhaseFieldSideViewModel? _singleSide;

    /// <summary>Показывать две вкладки (обычный режим).</summary>
    public bool IsBothSides => SingleSide is null;

    /// <summary>Показывать одну сторону без вкладок.</summary>
    public bool IsSingleSide => SingleSide is not null;

    partial void OnSingleSideChanged(PhaseFieldSideViewModel? value)
    {
        OnPropertyChanged(nameof(IsBothSides));
        OnPropertyChanged(nameof(IsSingleSide));
        OnPropertyChanged(nameof(HeaderText));
    }

    /// <summary>Открыть таблицу ОДНОЙ стороны (из дерева прихода/расхода): без ярлыков, сторона в заголовке.</summary>
    public void ShowSingleSide(bool isExpense)
    {
        EnsureLoaded();
        var side = isExpense ? Expense : Income;
        side.Load(); // свежий список полей (могли только что править структуру в дереве)
        SingleSide = side;
        ActiveSide = side; // кнопки над списком действуют на эту сторону
    }

    /// <summary>Вернуть обычный режим с двумя ярлыками (приход/расход).</summary>
    public void ShowBothSides()
    {
        SingleSide = null;
        ActiveSide = Income;
    }

    public string ExportTitle => "Поля фазы";

    /// <summary>Сохранить таблицу активного ярлыка (приход/расход) в Access и Excel.</summary>
    public void ExportCurrent(string accessPath, string excelPath)
        => ActiveSide?.ExportCurrent(accessPath, excelPath);

    public PhaseFieldSideViewModel Income { get; }

    public PhaseFieldSideViewModel Expense { get; }

    /// <summary>Стороны для двух ярлыков TabControl.</summary>
    public IReadOnlyList<PhaseFieldSideViewModel> Sides { get; }

    /// <summary>Активный ярлык (на него действуют общие кнопки над ярлыками).</summary>
    [ObservableProperty]
    private PhaseFieldSideViewModel? _activeSide;

    /// <summary>
    /// ⚠️ ДОСТУПНОСТЬ ЗНАЧКОВ — СВОЙСТВАМИ ОКНА, А НЕ ЦЕПОЧКОЙ «ActiveSide.HasSelection».
    ///
    /// Привязка через точку ломается молча: не окажись стороны на месте в миг построения
    /// разметки — и привязка не сложится вовсе, а `IsEnabled` останется своим значением по
    /// умолчанию, то есть ИСТИНОЙ. Значки при пустом выборе оставались яркими (замечено
    /// пользователем на «Свойствах»). Своё свойство при отсутствии стороны честно отвечает
    /// «нет» — и значки тушатся.
    /// </summary>
    public bool HasSelection => ActiveSide?.HasSelection == true;

    /// <summary>Есть куда двигать выбранное свойство вверх (см. <see cref="HasSelection"/>).</summary>
    public bool CanMoveUp => ActiveSide?.CanMoveUp == true;

    /// <summary>Есть куда двигать выбранное свойство вниз (см. <see cref="HasSelection"/>).</summary>
    public bool CanMoveDown => ActiveSide?.CanMoveDown == true;

    partial void OnActiveSideChanging(PhaseFieldSideViewModel? value)
    {
        if (_activeSide is not null)
        {
            _activeSide.PropertyChanged -= OnSideStateChanged;
        }
    }

    partial void OnActiveSideChanged(PhaseFieldSideViewModel? value)
    {
        if (value is not null)
        {
            value.PropertyChanged += OnSideStateChanged;
        }

        NotifyButtons();
    }

    private void OnSideStateChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PhaseFieldSideViewModel.HasSelection)
            or nameof(PhaseFieldSideViewModel.CanMoveUp)
            or nameof(PhaseFieldSideViewModel.CanMoveDown))
        {
            NotifyButtons();
        }
    }

    private void NotifyButtons()
    {
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(CanMoveUp));
        OnPropertyChanged(nameof(CanMoveDown));
    }

    public bool IsLoaded { get; private set; }

    public void EnsureLoaded()
    {
        if (IsLoaded)
        {
            return;
        }

        Income.Load();
        Expense.Load();
        IsLoaded = true;
    }
}
