using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AL.Data;
using AL.Services;
using AL.ViewModels;

namespace AL.Views;

/// <summary>
/// Окно «Единицы измерения» (решения пользователя, 04.10.2026): открывается значком над корневой таблицей
/// «Свойств объектов». Ярлыки – измерители (у номинала – ещё ярлыки валют), таблица – единицы с
/// соотношением к основной. Основная единица используется по умолчанию. Данные – таблица «Единицы измерения».
/// </summary>
public partial class MeasureUnitsPanel : UserControl
{
    private const string NameField = "Единица измерения";
    private const string RatioField = "Соотношение";
    private const string CurrencyField = "Валюта";

    private readonly IReferenceRepository _repo;
    private readonly IShellHost _shell;
    private readonly IDialogService _dialog;
    private IReadOnlyList<MeasureUnit> _units = Array.Empty<MeasureUnit>();
    private bool _filling;
    private readonly bool _rememberTab;

    /// <summary>Строка таблицы.</summary>
    public sealed record UnitRow(MeasureUnit Unit, bool IsAvailable = true)
    {
        // Значения показываются строчными (решение пользователя, 06.10.2026); в базе – как записаны.
        public string Name => Low(Unit.Name);
        public double Ratio => Unit.Ratio;
        public string RatioText => MeasureUnits.FormatRatio(Unit.Ratio);
        public bool IsBase => Unit.IsBase;

        /// <summary>Код значка «Фт» (шаблон ObjectTypeIcon) – код измерителя единицы.</summary>
        public int ObjectType => Unit.Measure.Code;
    }

    /// <param name="pick">РЕЖИМ ВЫБОРА (из «Добавить», пункт «???», решение пользователя, 05.10.2026): кнопка «Выбрать»
    /// и двойной щелчок отдают выделенную единицу (<see cref="Chosen"/>).</param>
    /// <param name="startMeasure">Открыть на этом формате (у известного названия).</param>
    /// <param name="startCurrency">Открыть на этой валюте (у денежного названия с известной валютой).</param>
    /// <param name="page">Режим страницы меню (без своего заголовка, «?» и «Назад»).</param>
    public MeasureUnitsPanel(IReferenceRepository repo, IShellHost shell, IDialogService dialog,
        bool pick = false, Measure? startMeasure = null, string? startCurrency = null, bool page = false,
        Func<IReadOnlySet<int>>? availableUnits = null, int? selectedUnitId = null)
    {
        InitializeComponent();
        _rememberTab = page && !pick;
        _availableUnits = availableUnits;

        // РЕЖИМ СТРАНИЦЫ (пункт меню «Настройка → Единицы измерения», решение пользователя, 05.10.2026): заголовок,
        // «?» и отступы даёт главное окно; «Назад» нет – это не встроенное окно.
        if (page)
        {
            Root.Margin = new Thickness(0);
            Header.Visibility = Visibility.Collapsed;
            HelpIcon.Visibility = Visibility.Collapsed;
            BackIcon.Visibility = Visibility.Collapsed;
            BackButton.Visibility = Visibility.Collapsed;
        }

        _repo = repo;
        _shell = shell;
        _dialog = dialog;
        _pick = pick;
        PickButton.Visibility = pick ? Visibility.Visible : Visibility.Collapsed;

        // ФОКУС НА ЯРЛЫКЕ ВАЛЮТЫ – «Удалить» удаляет ВАЛЮТУ (решение пользователя, 07.10.2026); на строке – единицу.
        CurrencyTabs.GotKeyboardFocus += (_, _) => { _currencyTabFocused = true; RefreshIcons(); };
        UnitsGrid.GotKeyboardFocus += (_, _) => { _currencyTabFocused = false; RefreshIcons(); };
        MeasureTabs.GotKeyboardFocus += (_, _) => { _currencyTabFocused = false; RefreshIcons(); };
        CurrencyTabs.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Delete && CurrencyTabActive)
            {
                e.Handled = true;
                DeleteCurrency();
            }
        };

        _filling = true;
        // «Время» (решение пользователя, 09.10.2026) – последним; при выборе единицы для объекта («???») его нет.
        foreach (var m in pick ? Measures.All : Measures.WithTime)
        {
            MeasureTabs.Items.Add(new TabItem { Header = Lang.T(m.Field), Tag = m });
        }

        RefreshUserTabs();

        var restoredMeasure = _rememberTab && startMeasure is null
            ? MeasureTabs.Items.OfType<TabItem>().FirstOrDefault(t =>
                t.Tag is Measure m && m.Column == UserSettings.Current.MeasureUnitsTab)
            : null;
        MeasureTabs.SelectedItem = MeasureTabs.Items.OfType<TabItem>().FirstOrDefault(t => t.Tag == startMeasure)
                                   ?? restoredMeasure
                                   ?? MeasureTabs.Items[0];
        _filling = false;
        _keepCurrency = startCurrency ?? (_rememberTab ? UserSettings.Current.MeasureUnitsCurrencyTab : null);
        Reload(selectedUnitId);
    }

    private readonly Func<IReadOnlySet<int>>? _availableUnits;
    private readonly bool _pick;


    /// <summary>Валюта, на которой открыть ярлыки после перечитывания (вместо открытой).</summary>
    private string? _keepCurrency;

    /// <summary>Единица, выбранная в режиме выбора (null – вышли без выбора).</summary>
    public MeasureUnit? Chosen { get; private set; }

    /// <summary>Открытый измеритель.</summary>
    private Measure CurrentMeasure => (MeasureTabs.SelectedItem as TabItem)?.Tag as Measure ?? Measures.Qty;

    /// <summary>Открытая валюта (только на «Номинале»; иначе пусто).</summary>
    private string CurrentCurrency => CurrentMeasure.IsMoney
        ? (CurrencyTabs.SelectedItem as TabItem)?.Tag as string ?? string.Empty
        : CurrentMeasure.IsUser ? CurrentMeasure.Column : string.Empty;   // у пользовательского – ключ поля (09.10.2026)

    private static IReadOnlyList<Measure> UserMeasuresOf(IReferenceRepository repo)
    {
        try
        {
            return repo.GetUserMeasures();
        }
        catch
        {
            return Array.Empty<Measure>();
        }
    }

    /// <summary>Числовые поля могли добавить, переименовать или удалить после создания сохранённого окна.</summary>
    private void RefreshUserTabs()
    {
        // У объекта пользовательские поля собственным измерителем не бывают.
        if (_pick)
        {
            return;
        }

        var measures = UserMeasuresOf(_repo);
        var tabs = MeasureTabs.Items.OfType<TabItem>().Where(t => t.Tag is Measure { IsUser: true }).ToList();
        var selected = MeasureTabs.SelectedItem;
        foreach (var tab in tabs.Where(t => !measures.Contains((Measure)t.Tag)))
        {
            MeasureTabs.Items.Remove(tab);
        }

        foreach (var m in measures)
        {
            if (!tabs.Any(t => t.Tag == m))
            {
                MeasureTabs.Items.Add(new TabItem { Header = m.Field, Tag = m });
            }
        }

        MeasureTabs.SelectedItem = selected is not null && MeasureTabs.Items.Contains(selected)
            ? selected : MeasureTabs.Items[0];
    }

    private List<MeasureUnit> UnitsOfTab()
        => _units.Where(u => u.Measure == CurrentMeasure && Same(u.Currency, CurrentCurrency))
            .OrderByDescending(u => u.IsBase).ThenByDescending(u => u.Ratio).ToList();

    private MeasureUnit? BaseOfTab() => UnitsOfTab().FirstOrDefault(u => u.IsBase);

    /// <summary>
    /// ЗАХОД НА СТРАНИЦУ (окно одно на всё время работы, 09.10.2026): перечитать единицы, оставив открытыми ярлык, валюту и
    /// выделенную строку; обновить ярлыки пользовательских числовых полей.
    /// </summary>
    public void Refresh() => Reload((UnitsGrid.SelectedItem as UnitRow)?.Unit.Id);

    /// <summary>Перечитать единицы и показать открытый ярлык; selectId – выделить эту строку.</summary>
    private void Reload(int? selectId)
    {
        try
        {
            _units = _repo.GetMeasureUnits();
        }
        catch (Exception ex)
        {
            _dialog.ShowError("Не удалось прочитать единицы измерения: " + ex.Message);
            _units = Array.Empty<MeasureUnit>();
        }

        // Ярлыки валют – по валютам, у которых есть единицы (основная валюта – первой).
        _filling = true;
        RefreshUserTabs();
        var keep = _keepCurrency ?? CurrentCurrency;
        _keepCurrency = null;
        var main = (UserSettings.Current.MainCurrency ?? string.Empty).Trim();
        var currencies = _units.Where(u => u.Measure.IsMoney && u.Currency.Length > 0)
            .Select(u => u.Currency).Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderBy(c => Same(c, main) ? 0 : 1).ThenBy(c => c, StringComparer.CurrentCultureIgnoreCase).ToList();
        CurrencyTabs.Items.Clear();
        foreach (var c in currencies)
        {
            var tab = new TabItem
            {
                Header = Low(c),
                Tag = c,
                // ОСНОВНАЯ ВАЛЮТА – МАЛИНОВЫМ, как основной ярлык мест хранения (решение пользователя, 11.10.2026; прежде – зелёная
                // обводка); заголовок остаётся строкой.
                HeaderTemplate = Same(c, main) ? MainCurrencyHeader.Value : null
            };
            AttachCurrencyMenu(tab, c);
            CurrencyTabs.Items.Add(tab);
        }

        CurrencyTabs.SelectedItem = CurrencyTabs.Items.OfType<TabItem>().FirstOrDefault(t => Same(t.Tag as string, keep))
                                    ?? CurrencyTabs.Items.OfType<TabItem>().FirstOrDefault();
        _filling = false;
        ShowTab(selectId);
    }

    /// <summary>Заголовок ярлыка основной валюты: малиновый текст (как заголовки столбцов и основной ярлык мест хранения).</summary>
    private static readonly Lazy<DataTemplate> MainCurrencyHeader = new(() =>
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding());
        text.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0xC7, 0x15, 0x85)));
        return new DataTemplate { VisualTree = text };
    });

    private void ShowTab(int? selectId)
    {
        CurrencyTabs.Visibility = CurrentMeasure.IsMoney ? Visibility.Visible : Visibility.Collapsed;
        var available = _availableUnits?.Invoke();
        var rows = UnitsOfTab().Select(u => new UnitRow(u, available is null || available.Contains(u.Id))).ToList();
        UnitsGrid.ItemsSource = rows;
        UnitsGrid.SelectedItem = rows.FirstOrDefault(r => r.Unit.Id == selectId) ?? rows.FirstOrDefault();

        var baseName = Low(BaseOfTab()?.Name ?? Lang.T(CurrentMeasure.Field));
        RatioColumn.Header = Lang.T("Соотношение");
        UnitsGrid.ToolTip = string.Format(Lang.T("Соотношение – сколько единиц «{0}» в одной единице"), baseName);
        RefreshIcons();
    }

    /// <summary>Показ строчными (в базе – как записано).</summary>
    private static string Low(string? s) => (s ?? string.Empty).ToLower(System.Globalization.CultureInfo.CurrentCulture);

    /// <summary>Выделили строку – основную единицу удалить нельзя: значок притушен (решение пользователя, 06.10.2026).</summary>
    private void OnRowSelected(object sender, SelectionChangedEventArgs e)
    {
        e.Handled = true; // выбор строки не всплывает к ярлыкам
        RefreshIcons();
    }

    /// <summary>Последним фокус получал ярлык валюты (а не таблица единиц).</summary>
    private bool _currencyTabFocused;

    /// <summary>«Удалить» относится к валюте: «Номинал», фокус был на её ярлыке.</summary>
    public bool CurrencyTabActive => _currencyTabFocused && CurrentMeasure.IsMoney && CurrentCurrency.Length > 0;

    private static bool IsMainCurrency(string currency) => Same(currency, (UserSettings.Current.MainCurrency ?? string.Empty).Trim());

    private bool CanDeleteCurrency(string currency)
    {
        if (currency.Length == 0 || IsMainCurrency(currency)) return false;
        try { return _repo.GetCurrencyNames(currency).WithObjects.Count == 0; }
        catch { return false; } // Если ограничения прочитать не удалось, удаление не предлагаем.
    }

    private void AttachCurrencyMenu(TabItem tab, string currency)
    {
        var menu = new ContextMenu();
        if (TryFindResource("PlainContextMenu") is Style menuStyle) menu.Style = menuStyle;
        var delete = new MenuItem { Header = Lang.T("Удалить"), IsEnabled = false };
        if (TryFindResource("PlainMenuItem") is Style itemStyle) delete.Style = itemStyle;
        menu.Items.Add(delete);
        menu.Opened += (_, _) =>
        {
            // Правый щелчок относится к своему ярлыку, даже если раньше выбрана другая валюта.
            CurrencyTabs.SelectedItem = tab;
            _currencyTabFocused = true;
            RefreshIcons();
            delete.IsEnabled = DeleteButton.IsEnabled;
        };
        delete.Click += (_, _) => DeleteCurrency(currency);
        tab.ContextMenu = menu;
    }

    private void RefreshIcons()
    {
        PickButton.IsEnabled = UnitsGrid.SelectedItem is UnitRow { IsAvailable: true };
        if (CurrencyTabActive)
        {
            var main = IsMainCurrency(CurrentCurrency);
            DeleteButton.IsEnabled = CanDeleteCurrency(CurrentCurrency);
            DeleteButton.ToolTip = Lang.T(main ? "Основную валюту удалить нельзя" : "Удалить валюту");
            EditButton.IsEnabled = UnitsGrid.SelectedItem is UnitRow;
            return;
        }

        // ПРИТУШЕНЫ, ГДЕ КОМАНДА НЕВЫПОЛНИМА (стандарт, решение пользователя, 13.10.2026): без выделенной единицы – «Изменить» и
        // «Удалить», у основной – «Удалить».
        var selected = UnitsGrid.SelectedItem is UnitRow;
        var isBase = UnitsGrid.SelectedItem is UnitRow { IsBase: true };
        EditButton.IsEnabled = selected;
        DeleteButton.IsEnabled = selected && !isBase;
        DeleteButton.ToolTip = Lang.T(isBase ? "Основную единицу удалить нельзя" : "Удалить запись");
    }

    private void OnTabChanged(object sender, SelectionChangedEventArgs e)
    {
        // Ярлыки – полоски без содержимого; выбор не всплывает к родителям (у них свои ярлыки).
        e.Handled = true;
        if (_filling || !ReferenceEquals(e.OriginalSource, sender))
        {
            return;
        }

        ShowTab(null);
        if (_rememberTab)
        {
            UserSettings.Current.MeasureUnitsTab = CurrentMeasure.Column;
            if (CurrentMeasure.IsMoney)
            {
                UserSettings.Current.MeasureUnitsCurrencyTab = CurrentCurrency;
            }
            UserSettings.Current.Save();
        }
    }

    /// <summary>
    /// ЗАГОЛОВОК ОКНА ЗАПИСИ – С ИЗМЕРИТЕЛЕМ («Добавить единицу измерения: Масса»; решение пользователя, 10.10.2026): окно
    /// закрывает ярлыки, и без него не видно, к какому измерителю единица. Переведено частями – окно переводит заголовок ещё раз
    /// (готовая строка остаётся как есть).
    /// </summary>
    public static string WithMeasure(string caption, Measure measure)
        => Lang.T(caption) + ": " + Lang.T(measure.Field);

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        var measure = CurrentMeasure;
        var currency = CurrentCurrency;

        int? added = null;
        string? addedCurrency = null;
        List<FieldEntry> Fields() => NewUnitFields(measure, currency);

        var panel = new TabbedAddPanel(_shell, _dialog, WithMeasure("Добавить единицу измерения", measure),
            new List<ObjectTab> { new(Fields(), null, "Запись № 1") }, Fields, NameField, operationFields: null,
            commit: (data, _) =>
            {
                try
                {
                    if (measure.IsMoney)
                    {
                        return AddMoneyUnit(data[0].Fields, out added, out addedCurrency);
                    }

                    if (!Read(data[0].Fields, null, out var name, out var ratio))
                    {
                        return false;
                    }

                    added = _repo.AddMeasureUnit(measure, currency, name, ratio);
                    return true;
                }
                catch (InvalidOperationException ex)
                {
                    _dialog.ShowMessage(ex.Message);
                    return false;
                }
            },
            singleRecord: true, fieldColumnHeader: "Свойства", okText: "Сохранить",
            helpTopic: "Единицы измерения", confirmDiscard: true);
        _shell.ShowModal(panel);
        _keepCurrency = addedCurrency;
        Reload(added);
    }

    private void OnAddCurrency(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (!CurrentMeasure.IsMoney) return;
        int? added = null;
        string? addedCurrency = null;
        List<FieldEntry> Fields() => new() { new() { Name = CurrencyField, IsRequired = true } };
        var panel = new TabbedAddPanel(_shell, _dialog, "Добавить валюту",
            new List<ObjectTab> { new(Fields(), null, "Запись № 1") }, Fields, CurrencyField, operationFields: null,
            commit: (data, _) =>
            {
                var field = data[0].Fields.Single();
                var currency = TextNorm.Normalize(field.Value);
                try
                {
                    _units = _repo.GetMeasureUnits();
                    if (Currencies().Any(c => Same(c, currency)))
                    {
                        field.Invalid = true;
                        _dialog.ShowMessage(Lang.F("Валюта «{0}» уже есть.", currency));
                        return false;
                    }

                    var fields = new List<FieldEntry>
                    {
                        new() { Name = CurrencyField, Value = currency },
                        new() { Name = NameField, Value = currency },
                        new() { Name = RatioField, Value = "1" }
                    };
                    var saved = AddMoneyUnit(fields, out added, out addedCurrency);
                    if (!saved) field.Invalid = true;
                    return saved;
                }
                catch (InvalidOperationException ex)
                {
                    field.Invalid = true;
                    _dialog.ShowMessage(ex.Message);
                    return false;
                }
            },
            singleRecord: true, fieldColumnHeader: "Свойства", valueColumnHeader: "Значение", okText: "Сохранить",
            helpTopic: "Единицы измерения", confirmDiscard: true);
        _shell.ShowModal(panel);
        _keepCurrency = addedCurrency;
        Reload(added);
        if (addedCurrency is not null && _rememberTab)
        {
            UserSettings.Current.MeasureUnitsCurrencyTab = addedCurrency;
            UserSettings.Current.Save();
        }
    }

    /// <summary>
    /// Поля записи новой единицы. У НОМИНАЛА – ПОЛЕ «ВАЛЮТА» (решение пользователя, 05.10.2026): валюта может быть и новой –
    /// она заводится в словаре валют прямо отсюда. НОВАЯ ВАЛЮТА – ЕДИНИЦА ЭТО САМА ВАЛЮТА (решение пользователя, 06.10.2026:
    /// «доллар» при валюте «доллары» заводил вторую единицу с соотношением 1): набрали в «Валюте» новое значение –
    /// «Единица измерения» = валюта, «Соотношение» = 1, оба поля заперты; известная валюта – поля снова открыты.
    /// </summary>
    public List<FieldEntry> NewUnitFields(Measure measure, string currency) // открыт для теста 160 «ы»
    {
        var list = new List<FieldEntry>();
        var nameField = new FieldEntry { Name = NameField, Value = string.Empty, IsRequired = true };
        var ratioField = new FieldEntry { Name = RatioField, Value = string.Empty, IsRequired = true };   // не IsNumeric: можно и дробью «1/60» (09.10.2026), разбирает TryParseRatio
        if (measure.IsMoney)
        {
            var currencyField = new FieldEntry { Name = CurrencyField, Value = currency, IsRequired = true, Suggestions = Currencies() };
            var auto = false; // поля заполнены окном (новая валюта), а не пользователем
            void Apply()
            {
                var cur = (currencyField.Value ?? string.Empty).Trim();
                var isNew = cur.Length > 0 && !Currencies().Any(c => Same(c, cur));
                if (isNew)
                {
                    nameField.Value = cur;
                    ratioField.Value = "1";
                    nameField.IsReadOnly = ratioField.IsReadOnly = true;
                    auto = true;
                }
                else if (auto)
                {
                    nameField.Value = ratioField.Value = string.Empty;
                    nameField.IsReadOnly = ratioField.IsReadOnly = false;
                    auto = false;
                }
            }

            currencyField.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(FieldEntry.Value))
                {
                    Apply();
                }
            };
            list.Add(currencyField);
            Apply();
        }

        list.Add(nameField);
        list.Add(ratioField);
        return list;
    }

    /// <summary>Валюты: те, у которых есть единицы (словарь валют и основная валюта).</summary>
    private List<string> Currencies()
        => _units.Where(u => u.Measure.IsMoney && u.Currency.Length > 0).Select(u => u.Currency)
            .Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>
    /// Единица номинала: валюта известна – единица к ней; новая – валюта заводится в словаре валют (её основная единица –
    /// она сама), затем единица. Единица, названная как валюта, – это её основная (соотношение 1).
    /// </summary>
    public bool AddMoneyUnit(IReadOnlyList<FieldEntry> fields, out int? added, out string? addedCurrency) // открыт для теста 160 «м»
    {
        added = null;
        addedCurrency = null;
        var currencyField = fields.First(f => f.Name == CurrencyField);
        var nameField = fields.First(f => f.Name == NameField);
        var ratioField = fields.First(f => f.Name == RatioField);
        bool Fail(FieldEntry f, string message)
        {
            f.Invalid = true;
            _dialog.ShowMessage(message);
            return false;
        }

        var cur = TextNorm.Normalize(currencyField.Value);
        if (cur.Length == 0)
        {
            return Fail(currencyField, "Укажите валюту.");
        }

        var name = (nameField.Value ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            return Fail(nameField, "Укажите название единицы измерения.");
        }

        if (name.Length > MeasureUnits.NameLength)
        {
            return Fail(nameField, $"Название единицы измерения длиннее {MeasureUnits.NameLength} знаков.");
        }

        if (!MeasureUnits.TryParseRatio(ratioField.Value, out var ratio))
        {
            return Fail(ratioField, "Соотношение должно быть числом или дробью (например, 1/60).");
        }

        if (MeasureUnits.RatioError(Measures.Sum, ratio, cur) is { } err)
        {
            return Fail(ratioField, err);
        }

        var known = Currencies().FirstOrDefault(c => Same(c, cur));
        var isBase = Same(name, cur);
        if (isBase && ratio != 1d)
        {
            return Fail(ratioField, "Основная единица валюты – сама валюта, её соотношение – 1.");
        }

        if (isBase && known is not null)
        {
            return Fail(nameField, $"Единица «{name}» уже есть.");
        }

        if (known is null)
        {
            _repo.AddFieldDictionaryValue(CurrencyField, cur);
            _units = _repo.GetMeasureUnits(); // основная единица новой валюты заводится сама
        }

        addedCurrency = known ?? cur;
        added = isBase
            ? _units.FirstOrDefault(u => u.Measure.IsMoney && u.IsBase && Same(u.Currency, cur))?.Id
            : _repo.AddMeasureUnit(Measures.Sum, known ?? cur, name, ratio);
        return true;
    }

    /// <summary>Режим выбора: выделенная единица – в запись «Добавить».</summary>
    private void OnPick(object sender, RoutedEventArgs e)
    {
        if (UnitsGrid.SelectedItem is not UnitRow { IsAvailable: true } row)
        {
            _dialog.ShowMessage("Выберите единицу измерения.");
            return;
        }

        Chosen = row.Unit;
        _shell.CloseModal(true);
    }

    /// <summary>Двойной щелчок: в режиме выбора – выбрать, иначе – изменить.</summary>
    private void OnRowDoubleClick(object sender, RoutedEventArgs e)
    {
        if (_pick)
        {
            OnPick(sender, e);
        }
        else
        {
            OnEdit(sender, e);
        }
    }

    private void OnEdit(object sender, RoutedEventArgs e)
    {
        if (UnitsGrid.SelectedItem is not UnitRow row)
        {
            _dialog.ShowMessage("Выберите единицу измерения.");
            return;
        }

        var unit = row.Unit;
        if (unit.IsBase && unit.Measure.IsMoney)
        {
            _dialog.ShowMessage("Основная единица валюты называется по самой валюте и не изменяется.");
            return;
        }

        List<FieldEntry> Fields() => new()
        {
            new FieldEntry { Name = NameField, Value = unit.Name, IsRequired = true },
            // Соотношение основной – всегда 1 (решение пользователя): заперто.
            new FieldEntry { Name = RatioField, Value = MeasureUnits.FormatRatio(unit.Ratio), IsRequired = true,
                IsReadOnly = unit.IsBase },
        };

        var panel = new TabbedAddPanel(_shell, _dialog, WithMeasure("Изменить единицу измерения", unit.Measure),
            new List<ObjectTab> { new(Fields(), null, "Запись № 1") }, Fields, NameField, operationFields: null,
            commit: (data, _) =>
            {
                if (!Read(data[0].Fields, unit, out var name, out var ratio))
                {
                    return false;
                }

                try
                {
                    _repo.UpdateMeasureUnit(unit.Id, name, ratio);
                    return true;
                }
                catch (InvalidOperationException ex)
                {
                    _dialog.ShowMessage(ex.Message);
                    return false;
                }
            },
            singleRecord: true, fieldColumnHeader: "Свойства", okText: "Сохранить",
            helpTopic: "Единицы измерения", confirmDiscard: true);
        _shell.ShowModal(panel);
        Reload(unit.Id);
    }

    /// <summary>
    /// УДАЛИТЬ ВАЛЮТУ ЯРЛЫКА (решение пользователя, 07.10.2026): только неосновную и только если с ней в базе не записано ни
    /// одного объекта. Названия без объектов теряют валюту, единицы уходят вместе с ней.
    /// </summary>
    public void DeleteCurrency() => DeleteCurrency(CurrentCurrency);

    private void DeleteCurrency(string currency)
    {
        if (currency.Length == 0)
        {
            return;
        }

        if (IsMainCurrency(currency))
        {
            _dialog.ShowMessage("Основную валюту удалить нельзя.");
            return;
        }

        IReadOnlyList<string> withObjects, withoutObjects;
        try
        {
            (withObjects, withoutObjects) = _repo.GetCurrencyNames(currency);
        }
        catch (Exception ex)
        {
            _dialog.ShowError("Не удалось прочитать названия с этой валютой: " + ex.Message);
            return;
        }

        if (withObjects.Count > 0)
        {
            _dialog.ShowMessage(Lang.F("Валюту «{0}» удалить нельзя: с ней в базе записаны объекты ({1}).",
                Low(currency), string.Join(", ", withObjects.Select(n => $"«{n}»"))));
            return;
        }

        var question = Lang.F("Удалить валюту «{0}» вместе с её единицами измерения?", Low(currency));
        if (withoutObjects.Count > 0)
        {
            question = Lang.F("У названий {0} (объектов с ними в базе нет) валюта будет снята.",
                string.Join(", ", withoutObjects.Select(n => $"«{n}»"))) + " " + question;
        }

        if (!_dialog.Confirm(question))
        {
            return;
        }

        try
        {
            _repo.DeleteCurrency(currency);
        }
        catch (InvalidOperationException ex)
        {
            _dialog.ShowMessage(ex.Message);
        }

        _currencyTabFocused = false;
        Reload(null);
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        if (CurrencyTabActive)
        {
            DeleteCurrency();
            return;
        }

        if (UnitsGrid.SelectedItem is not UnitRow row)
        {
            _dialog.ShowMessage("Выберите единицу измерения.");
            return;
        }

        if (row.IsBase)
        {
            _dialog.ShowMessage("Основную единицу удалить нельзя: в ней величины показываются в таблицах и записываются в базу.");
            return;
        }

        if (!_dialog.Confirm($"Удалить единицу «{row.Name}»?"))
        {
            return;
        }

        try
        {
            _repo.DeleteMeasureUnit(row.Unit.Id);
        }
        catch (InvalidOperationException ex)
        {
            _dialog.ShowMessage(ex.Message);
        }

        Reload(null);
    }

    private void OnBack(object sender, RoutedEventArgs e) => _shell.CloseModal(false);

    /// <summary>
    /// Проверка записи окна: название (непустое, не длиннее поля, без повтора на ярлыке) и соотношение
    /// (число, которое база сохранит). Ошибка – сообщение, курсор на поле.
    /// </summary>
    private bool Read(IReadOnlyList<FieldEntry> fields, MeasureUnit? editing, out string name, out double ratio)
    {
        var nameField = fields.First(f => f.Name == NameField);
        var ratioField = fields.First(f => f.Name == RatioField);
        name = (nameField.Value ?? string.Empty).Trim();
        ratio = 1d;

        void Fail(FieldEntry f, string message)
        {
            f.Invalid = true;
            _dialog.ShowMessage(message);
        }

        if (name.Length == 0)
        {
            Fail(nameField, "Укажите название единицы измерения.");
            return false;
        }

        if (name.Length > MeasureUnits.NameLength)
        {
            Fail(nameField, $"Название единицы измерения длиннее {MeasureUnits.NameLength} знаков.");
            return false;
        }

        var n = name;
        if (UnitsOfTab().Any(u => u.Id != editing?.Id && Same(u.Name, n)))
        {
            Fail(nameField, $"Единица «{name}» уже есть.");
            return false;
        }

        if (editing is { IsBase: true })
        {
            return true;
        }

        if (!MeasureUnits.TryParseRatio(ratioField.Value, out ratio))
        {
            Fail(ratioField, "Соотношение должно быть числом или дробью (например, 1/60).");
            return false;
        }

        var baseName = BaseOfTab()?.Name ?? CurrentMeasure.Field;
        if (MeasureUnits.RatioError(CurrentMeasure, ratio, baseName) is { } err)
        {
            Fail(ratioField, err);
            return false;
        }

        return true;
    }

    private static bool Same(string? a, string? b)
        => string.Equals((a ?? string.Empty).Trim(), (b ?? string.Empty).Trim(), StringComparison.CurrentCultureIgnoreCase);
}
