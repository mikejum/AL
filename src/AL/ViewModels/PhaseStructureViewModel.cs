using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>
/// ПЕРВЫЙ ЭКРАН «Справочника фаз» — дерево структуры на двух вкладках «Приход» и «Расход».
///
/// У фаз две стороны с РАЗНЫМИ полями (приход — <c>Расходы=false</c>, расход —
/// <c>Расходы=true</c>), поэтому одно дерево обеих сторон не годится: при добавлении поля
/// было бы неясно, на какую сторону оно попадёт. Вместо этого — два обычных дерева
/// (<see cref="ReferenceNavViewModel"/>) с привязкой к своей стороне (<see
/// cref="ReferenceNavViewModel.PhaseSide"/>), каждое на своей вкладке.
/// </summary>
public sealed partial class PhaseStructureViewModel : NavItemViewModel
{
    public PhaseStructureViewModel(ReferenceNavViewModel income, ReferenceNavViewModel expense)
    {
        Income = income;
        Expense = expense;
        // Порядок вкладок: 0 — «Расход», 1 — «Приход». По умолчанию открыт «Приход» (индекс 1),
        // и активная сторона ему СООТВЕТСТВУЕТ. Держим их в паре, чтобы кнопки не писали в чужую
        // сторону (см. ActiveTabIndex).
        _activeTabIndex = 1;
        _activeSide = income;
        WatchSides();
    }

    /// <summary>
    /// Активная вкладка (её дерево). Общие кнопки над вкладками (создать ветку, правка,
    /// удаление, глаз, вверх/вниз, «Перейти», «Сохранить») действуют на неё. Значение ведётся
    /// СТРОГО от выбранной вкладки (<see cref="ActiveTabIndex"/>) — раньше синхронизация шла через
    /// событие представления и на старте могла разойтись (кнопки писали в «Расход», хотя открыт
    /// «Приход»).
    /// </summary>
    [ObservableProperty]
    private ReferenceNavViewModel _activeSide;

    /// <summary>
    /// Индекс выбранной вкладки (0 — «Расход», 1 — «Приход»), двусторонне связан с TabControl.
    /// Единственный источник правды о том, какая сторона активна: при смене сразу переставляет
    /// <see cref="ActiveSide"/>, поэтому общие кнопки всегда действуют на ВИДИМУЮ вкладку.
    /// </summary>
    [ObservableProperty]
    private int _activeTabIndex;

    partial void OnActiveTabIndexChanged(int value)
        => ActiveSide = value == 0 ? Expense : Income;

    // Приход и расход названы на ЯРЛЫКАХ вкладок — повторять их в заголовке незачем.
    public override string Title => "Справочник фаз";

    public override string HeaderText => "Связанные таблицы: Фазы";

    /// <summary>Вкладка «Приход» (Расходы=false).</summary>
    public ReferenceNavViewModel Income { get; }

    /// <summary>Вкладка «Расход» (Расходы=true).</summary>
    public ReferenceNavViewModel Expense { get; }

    /// <summary>Перечитать оба дерева из базы (при открытии страницы).</summary>
    public void Load()
    {
        Income.Load();
        Expense.Load();
    }

    /// <summary>
    /// ⚠️ «СОХРАНИТЬ» ПИШЕТ ОБЕ СТОРОНЫ РАЗОМ (решение пользователя). Кнопка одна, стои́т над
    /// вкладками — и человек справедливо ждёт, что она сохраняет ВСЁ, что он правил. Прежде она
    /// писала только видимую сторону, и правки соседней тихо оставались несохранёнными: чтобы
    /// записать их, надо было догадаться перейти на вкладку и нажать ту же кнопку второй раз.
    /// </summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    public void SaveBoth()
    {
        // Порядок — как вкладки: сначала расход, потом приход. Каждая сторона сама решает,
        // есть ли что писать (Save при чистом дереве ничего не делает).
        if (Expense.CanSave)
        {
            Expense.SaveCommand.Execute(null);
        }

        if (Income.CanSave)
        {
            Income.SaveCommand.Execute(null);
        }

        OnPropertyChanged(nameof(CanSaveBoth));
    }

    /// <summary>
    /// Есть ли что сохранять ХОТЬ НА ОДНОЙ стороне. Кнопка притухает, только когда чисты обе:
    /// иначе правки соседней вкладки выглядели бы записанными.
    /// </summary>
    public bool CanSaveBoth => Income.CanSave || Expense.CanSave;

    /// <summary>
    /// Обе стороны следят за собой сами, но кнопка ОДНА, и её доступность складывается из двух.
    /// Поэтому пересчитываем её на каждое изменение любой из сторон.
    /// </summary>
    private void WatchSides()
    {
        void Changed(object? _, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(ReferenceNavViewModel.CanSave) or nameof(ReferenceNavViewModel.Dirty))
            {
                OnPropertyChanged(nameof(CanSaveBoth));
            }
        }

        Income.PropertyChanged += Changed;
        Expense.PropertyChanged += Changed;
    }

    /// <summary>
    /// Уход со страницы фаз: спросить о сохранении, если несохранённые правки есть у любой из
    /// сторон (каждое дерево спрашивает про себя — как и одиночные деревья справочников).
    /// </summary>
    public void PromptSaveIfDirty()
    {
        Income.PromptSaveIfDirty();
        Expense.PromptSaveIfDirty();
    }
}
