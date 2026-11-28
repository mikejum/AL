using CommunityToolkit.Mvvm.ComponentModel;

namespace AL.ViewModels;

/// <summary>
/// Узел дерева навигации (левое меню). Может иметь дочерние ветви
/// (например, «Настройка» → «Субъекты», «Объекты»).
/// </summary>
public abstract partial class NavItemViewModel : ObservableObject
{
    /// <summary>Название пункта (общее): заголовок правой панели, ключи настроек и пр.</summary>
    public abstract string Title { get; }

    /// <summary>
    /// Явная подпись подпункта в левом меню — например, с номером «N. …» (нумерация задаётся
    /// при сборке раздела). Если задана, вытесняет <see cref="Title"/>. У пунктов, что
    /// переопределяют <see cref="MenuTitle"/> напрямую (операции — там номер уже в тексте),
    /// не действует.
    /// </summary>
    public string? MenuTitleOverride { get; set; }

    /// <summary>
    /// Подпись пункта именно в левом меню. По умолчанию совпадает с <see cref="Title"/> (или с
    /// <see cref="MenuTitleOverride"/>, если он задан); переопределяется там, где в меню нужен
    /// свой текст, не затрагивая заголовок окна, ключи настроек и прочие места с <see cref="Title"/>.
    /// </summary>
    public virtual string MenuTitle => MenuTitleOverride ?? Title;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MenuToolTip))]
    private string? _menuShortcut;

    public string? MenuToolTip
    {
        get
        {
            var reason = IsDimmed && !string.IsNullOrWhiteSpace(DimmedTip)
                ? AL.Services.Lang.T(DimmedTip) : null;
            return string.IsNullOrEmpty(MenuShortcut) ? reason
                : string.IsNullOrEmpty(reason) ? MenuShortcut : MenuShortcut + "\n" + reason;
        }
    }

    /// <summary>Подпись пункта в правом меню строк объектов (по умолчанию – как в левом меню).</summary>
    /// <remarks>
    /// В окне выбора – С НОМЕРОМ ИЗ ЕГО СПИСКА (09.10.2026: с объединением «Действий» и «Отчётов» номера сдвинулись, а подписи окон
    /// несут прежний номер в тексте – «7. Изменить (Пл.+)»): номер – первого пункта окна, текст – прежний без номера.
    /// </remarks>
    public virtual string DropMenuTitle => Host?.NumberedTitle(this, MenuTitle) ?? MenuTitle;

    /// <summary>Заголовок в правой панели (по умолчанию совпадает с названием пункта).</summary>
    public virtual string HeaderText => Title;

    /// <summary>Тема помощи для кнопки «?» правой панели (по умолчанию — название пункта).
    /// Переопределяется там, где справка зависит от состояния (напр. страница «Остатков-оборотов»).</summary>
    public virtual string HelpTopic => Title;

    /// <summary>
    /// Цвет РАЗДЕЛА для подсветки в левом меню (цветная полоска у левого края): жёлтый — «Работа
    /// с объектами», зелёный — «Отчёты», красный — «Настройка». Задаётся при сборке раздела и
    /// назначается заголовку раздела и всем его подпунктам. Null — без подсветки.
    /// </summary>
    public System.Windows.Media.Brush? SectionBrush { get; set; }

    /// <summary>Глубина пункта в меню: 0 — заголовок раздела, 1 — подпункт. Влияет на отступ строки
    /// (<see cref="MenuRowMargin"/>): полоска раздела остаётся у самого края, а отступ подпунктов
    /// задаётся внутри строки, чтобы полоска шла сплошной линией сверху вниз.</summary>
    public int MenuDepth { get; set; }

    /// <summary>Отступ строки меню по глубине (подпункты — с бо́льшим левым отступом).</summary>
    public System.Windows.Thickness MenuRowMargin => new(MenuDepth == 0 ? 6 : 24, 1, 6, 1);

    /// <summary>Дочерние пункты (ветви). Пусто — лист дерева.</summary>
    public virtual IReadOnlyList<NavItemViewModel> Children => System.Array.Empty<NavItemViewModel>();

    /// <summary>
    /// ПЕРЕЧИТАТЬ НАДПИСИ ПОСЛЕ СМЕНЫ ЯЗЫКА. Подписи пунктов приходят из кода (свойства
    /// <see cref="MenuTitle"/>, <see cref="HeaderText"/>), а переводит их привязка; чтобы
    /// привязка пересчиталась, ей нужно уведомление — само по себе свойство не «менялось».
    /// </summary>
    public virtual void RefreshTexts()
    {
        OnPropertyChanged(nameof(MenuTitle));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(HeaderText));
        OnPropertyChanged(nameof(MenuToolTip));
    }

    /// <summary>Пункт выбран.</summary>
    [ObservableProperty]
    private bool _isSelected;

    /// <summary>Ветвь раскрыта.</summary>
    [ObservableProperty]
    private bool _isExpanded;

    /// <summary>
    /// ПУНКТ ПРИТУШЕН – пока недоступен (решение пользователя, 26.09.2026): на пустой базе работать
    /// можно только с «Добавить», «Удалить» и «Настройкой»; прочие пункты оживают с первым объектом,
    /// «Актуализировать» и «Плановые объекты» – с первым плановым. Ставит MainViewModel.RefreshAvailability.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MenuToolTip))]
    private bool _isDimmed;

    /// <summary>Подсказка притушенного пункта: когда он станет доступен.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MenuToolTip))]
    private string? _dimmedTip;

    /// <summary>
    /// ОКНО ВЫБОРА, В КОТОРОМ ЖИВЁТ ЭТО ПЕРВОЕ ОКНО ДЕЙСТВИЯ («2. Выбрать объект», «3. Выбрать операцию»;
    /// решение пользователя, 07.10.2026). Пункта меню у такого окна нет: в меню подсвечивается окно выбора.
    /// </summary>
    public ActionHostViewModel? Host { get; internal set; }

    /// <summary>
    /// ПУНКТ МЕНЮ, ПОД КОТОРЫМ ЖИВЁТ ЭТО ОКНО (решение пользователя, 12.10.2026): своего пункта у окна нет, в меню
    /// подсвечивается этот. Так настройка «Остатков и оборотов» – второе окно пункта, первое – «Отчёты пользователя».
    /// </summary>
    public NavItemViewModel? MenuOwner { get; set; }

    /// <summary>
    /// Ключ памяти вида (ширины столбцов, таблица/форма/иконки). У окон одного окна выбора – общий (решение
    /// пользователя, 07.10.2026); у прочих – <see cref="Title"/>, как прежде.
    /// </summary>
    public string SettingsKey => Host?.Title ?? Title;

    /// <summary>
    /// ОКНО ЗАПОМИНАЕТСЯ (решение пользователя, 08.10.2026, этап 1): правая панель строит его разметку один раз и при
    /// уходе не уничтожает, а снимает с экрана (см. Views/PageCache). Окна выбора «Действий» и «Отчётов» и «Умолчания».
    /// </summary>
    public bool KeepsView { get; set; }

    /// <summary>
    /// В шапке окна – флажок «по запросу» и «Показать» (решение пользователя, 09.10.2026; см. ReportViewModelBase.LoadOnDemandMode):
    /// списки объектов и операций окон выбора «Действий» и «Отчётов».
    /// </summary>
    public bool SupportsOnDemand { get; set; }

    /// <summary>Разметка запомненного окна уже построена (ставит PageCache; для замера перехода – NavTiming).</summary>
    public bool ViewBuilt { get; internal set; }

    /// <summary>
    /// ПОДГОТОВИТЬ ДАННЫЕ ПЕРЕД ПОСТРОЕНИЕМ ОКНА ЗАРАНЕЕ (PageCache.Prebuild, 09.10.2026): окно, чьи строки дорого строить, а данные
    /// дёшево читать, наполняется здесь – и таблица строит строки в простое после запуска, а не при первом заходе. По умолчанию –
    /// ничего (списки читаются при показе). Окно не на экране: сообщений не показывать.
    /// </summary>
    public virtual void PrepareForPrebuild()
    {
    }

    /// <summary>
    /// ОКНО ОСТАЁТСЯ НА ЭКРАНЕ (PageCache, 09.10.2026): при уходе прячется, а не снимается – возврат без повторного подключения и
    /// раскладки. Loaded/Unloaded при уходе и возврате у него не приходят: признак – окнам, которым они не нужны («Умолчания»).
    /// </summary>
    public bool StaysAttached { get; set; }

    /// <summary>
    /// ОСТАЮЩЕЕСЯ ОКНО СТАВИТСЯ НА ЭКРАН (СПРЯТАННЫМ) УЖЕ ПРИ ЗАПУСКЕ (PageCache.Prebuild, 09.10.2026) – тогда и первый заход без
    /// подключения. Только окнам, чьё появление (Loaded) ничего не читает: окна выбора по Loaded читают список – им нет.
    /// </summary>
    public bool PrebuildAttached { get; set; }

    /// <summary>Скрытый пункт выделенным не бывает: выделение – у его окна выбора (см. MainViewModel.Navigate).</summary>
    partial void OnIsSelectedChanged(bool value)
    {
        if (value && (Host is not null || MenuOwner is not null))
        {
            IsSelected = false;
        }
    }
}
