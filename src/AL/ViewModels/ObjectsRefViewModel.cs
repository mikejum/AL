using System.Data;
using AL.Data;
using AL.Services;
using Microsoft.Extensions.Options;

namespace AL.ViewModels;

/// <summary>
/// Справочник объектов (поле «Название» уникально).
///
/// Здесь же живёт служебное поле «Цена» (см. <see cref="PriceCatalog"/>): цена задаётся прямо
/// при добавлении объекта, проверяется как денежное значение, а КАЖДОЕ заданное значение
/// пишется в журнал «Архив цен» с текущим моментом. Архив открывается кнопкой этого окна.
/// </summary>
public sealed partial class ObjectsRefViewModel : ReferenceTableViewModel
{
    // ==================== Отборы по Фт, Сч, Вщ (решение пользователя, 30.09.2026) ====================
    //
    // Те же пункты и значки, что в списках объектов (CurrentObjectsViewModel): пусто – не отбирать.
    // Отбирают по свойствам НАЗВАНИЯ (служебные столбцы «__Тип», «__Сч», «__Вщ»); названия, свойства
    // которых ещё не известны (−1), попадают только под «Все» (и под «Кроме денежных»).

    // Пункты – по перечню измерителей, как в списках объектов: прежде список был зашит на три
    // формата и не знал объёмного, протяжённого, плоского (замечено пользователем, 02.10.2026).
    public IReadOnlyList<CurrentObjectsViewModel.ObjectTypeChoice> ObjectTypeChoices { get; } =
        new[] { new CurrentObjectsViewModel.ObjectTypeChoice(null, "Все") }
            .Concat(Measures.All.Select(m => new CurrentObjectsViewModel.ObjectTypeChoice(m.Code,
                ObjectTraitFields.TextOf(ObjectTraitFields.KindFormat, m.Format))))
            .Append(new CurrentObjectsViewModel.ObjectTypeChoice(AL.Data.Measures.AbstractCode, ObjectTraitFields.TextOf(ObjectTraitFields.KindFormat, AL.Data.ObjectTraits.AbstractFormat)))   // абстрактный (04.10.2026)
            .Append(new CurrentObjectsViewModel.ObjectTypeChoice(AL.Data.Measures.SubjectCode, ObjectTraitFields.TextOf(ObjectTraitFields.KindFormat, AL.Data.ObjectTraits.SubjectFormat)))   // субъектный (05.10.2026)
            .Concat(CurrentObjectsViewModel.ExceptChoices())
            .ToList();

    public IReadOnlyList<CurrentObjectsViewModel.IconChoice> CompositeChoices { get; } = new List<CurrentObjectsViewModel.IconChoice>
    {
        new(null, "Все", 0), new(false, "Элементарный", 0), new(true, "Составной", 0)
    };

    public IReadOnlyList<CurrentObjectsViewModel.IconChoice> ComplexChoices { get; } = new List<CurrentObjectsViewModel.IconChoice>
    {
        new(null, "Все", 1), new(false, "Простой", 1), new(true, "Сложный", 1)
    };

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private int? _filterObjectType;

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private bool? _filterComposite;

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private bool? _filterComplex;

    public IReadOnlyList<CurrentObjectsViewModel.ArticleChoice> ArticleChoices { get; } =
        new[] { new CurrentObjectsViewModel.ArticleChoice(null, "Все") }
            .Concat(ObjectArticle.FilterOrder.Select(c => new CurrentObjectsViewModel.ArticleChoice(c, ObjectArticle.WordOf(c)))).ToList();

    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private int? _filterArticle;

    partial void OnFilterArticleChanged(int? value) => ApplyFilter();

    partial void OnFilterObjectTypeChanged(int? value)
    {
        if (PriceView && value != Measures.ExceptSubjectCode)
        {
            FilterObjectType = Measures.ExceptSubjectCode;
            return;
        }
        ApplyFilter();
    }

    partial void OnFilterCompositeChanged(bool? value) => ApplyFilter();

    partial void OnFilterComplexChanged(bool? value) => ApplyFilter();

    /// <summary>
    /// СБРОС ВСЕХ ФИЛЬТРОВ – как на панелях списков объектов (ReportViewModelBase.ResetFilters):
    /// отборы Фт/Сч/Вщ/Сб и строка поиска.
    /// </summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void ResetFilters()
    {
        SearchText = string.Empty;
        FilterObjectType = PriceView ? Measures.ExceptSubjectCode : null;
        FilterComposite = null;
        FilterComplex = null;
        FilterArticle = null;
    }

    /// <summary>Отборы доступны (всегда: пользователь их и выбирает – рамка у заданного жёлтая).</summary>
    public bool TraitFiltersEnabled => true;
    public bool ObjectTypeFilterEnabled => !PriceView;

    public override bool ShowTraitTools => true;

    protected override string TraitFilter
    {
        get
        {
            var parts = new List<string>();
            if (FilterObjectType is { } t)
            {
                // «Кроме …» – по тому, что код исключает (09.10.2026: сочетания из правил действий).
                parts.Add(Measures.Excludes(t) is { } ex
                    ? string.Join(" AND ", new[]
                        {
                            ex.Money ? $"[{TraitType}] <> {Measures.Sum.Code}" : null,
                            ex.Abstract ? $"[{TraitType}] <> {Measures.AbstractCode}" : null,
                            ex.Subject ? $"[{TraitType}] <> {Measures.SubjectCode}" : null
                        }.Where(p => p is not null))
                    : $"[{TraitType}] = {t}");
            }

            if (FilterComposite is { } c)
            {
                parts.Add($"[{TraitComposite}] = {(c ? 1 : 0)}");
            }

            if (FilterComplex is { } x)
            {
                parts.Add($"[{TraitComplex}] = {(x ? 1 : 0)}");
            }

            if (FilterArticle is { } article)
            {
                parts.Add(article == ObjectArticle.LabourOrConsumptionSubjects
                    ? $"[{TraitArticle}] IN ({ObjectArticle.LabourSubjects}, {ObjectArticle.ConsumptionSubjects})"
                    : $"[{TraitArticle}] = {article}");
            }

            return string.Join(" AND ", parts);
        }
    }

    // ==================== Переоценка (решение пользователя, 30.09.2026) ====================

    /// <summary>Процент переоценки: плюс – дороже, минус – дешевле.</summary>
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty]
    private string _revaluePercent = string.Empty;

    /// <summary>ОКНО ЕДИНИЦ ИЗМЕРЕНИЯ (05.10.2026: пункт меню «Настройка → 6. Единицы измерения», page – режим страницы).</summary>
    public AL.Views.MeasureUnitsPanel CreateMeasureUnitsPanel(bool page)
        => new(Repository, Shell, Dialog, page: page);

    /// <summary>Итог переоценки – окну: куда поставить курсор после отказа.</summary>
    public enum RevalueOutcome { Done, Cancelled, BadPercent, NoSelection }

    /// <summary>
    /// ПЕРЕОЦЕНИТЬ ВЫДЕЛЕННЫЕ: вопрос «Переоценить выделенные объекты?», затем цена каждого
    /// выделенного названия × (1 + процент/100) и запись в «Архив цен» (как при правке цены руками).
    /// Названия без цены пропускаются – цена неизвестна.
    /// </summary>
    public RevalueOutcome Revalue(IReadOnlyList<DataRowView> rows)
    {
        var text = (RevaluePercent ?? string.Empty).Trim().Replace('.', ',');
        if (text.Length == 0
            || !decimal.TryParse(text, System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.GetCultureInfo("ru-RU"), out var percent))
        {
            Dialog.ShowMessage("Укажите процент переоценки числом (например, 10 или -5).");
            return RevalueOutcome.BadPercent;
        }

        if (percent == 0m)
        {
            Dialog.ShowMessage("Процент переоценки равен нулю – цены не изменятся.");
            return RevalueOutcome.BadPercent;
        }

        if (percent <= -100m)
        {
            Dialog.ShowMessage("Уменьшить цену можно меньше чем на 100 %: иначе она станет нулевой или отрицательной.");
            return RevalueOutcome.BadPercent;
        }

        var ids = rows
            .Where(r => r.Row.Table.Columns.Contains("ID") && r["ID"] is not (null or DBNull))
            .Select(r => Convert.ToInt32(r["ID"]))
            .ToList();
        if (ids.Count == 0)
        {
            Dialog.ShowMessage("Выделите объекты, которые нужно переоценить.");
            return RevalueOutcome.NoSelection;
        }

        if (!Dialog.Confirm("Переоценить выделенные объекты?", "Переоценка"))
        {
            return RevalueOutcome.Cancelled;
        }

        try
        {
            var done = Repository.RevaluePrices(ids, 1m + percent / 100m);
            if (done == 0)
            {
                Dialog.ShowMessage("У выделенных объектов цена не задана – переоценивать нечего.");
                return RevalueOutcome.NoSelection;
            }

            Load();
            AL.Views.UiFlash.Ok();
            return RevalueOutcome.Done;
        }
        catch (Exception ex)
        {
            Dialog.ShowError($"Не удалось переоценить. {ex.Message}");
            return RevalueOutcome.Cancelled;
        }
    }
    /// <summary>
    /// Что записать в журнал после успешного сохранения (название и новая цена). СПИСОК, а не
    /// одна запись: добавление по ярлыкам заводит несколько объектов за одно сохранение, и
    /// цена каждого должна попасть в журнал.
    /// </summary>
    private readonly List<(string Name, decimal? Price, FactorValues Factors)> _pendingPrices = new();

    public ObjectsRefViewModel(
        IOptions<DatabaseOptions> options,
        IReferenceRepository repository,
        IDialogService dialog,
        IShellHost shell)
        : this("Объекты", options, repository, dialog, shell)
    {
    }

    private ObjectsRefViewModel(string title, IOptions<DatabaseOptions> options, IReferenceRepository repository,
        IDialogService dialog, IShellHost shell)
        : base(title, options.Value.Tables["Objects"], repository, dialog, shell)
    {
        _options = options;
        // Картинки названий (иконки окна выбора «Добавить», 07.10.2026): сменились – значки картинки перечитывают доступность.
        _picturesListener = () => OnPropertyChanged(nameof(SelectedHasPicture));
        ObjectPictures.Listen(_picturesListener);
    }

    private readonly IOptions<DatabaseOptions> _options;

    // ==================== Картинки названий – окно выбора «Добавить», режим «Иконки» (07.10.2026) ====================

    private readonly Action _picturesListener;

    /// <summary>Название выделенной записи – им зовётся файл картинки.</summary>
    public string? SelectedObjectName
    {
        get
        {
            try
            {
                return SelectedRow is { } row && row.Row.Table.Columns.Contains(UniqueColumn)
                    ? (row[UniqueColumn] as string)?.Trim()
                    : null;
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>Есть ли картинка у выделенного названия (значки «Копировать» и «Очистить иконку»).</summary>
    public bool SelectedHasPicture => ObjectPictures.Exists(SelectedObjectName);

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(SelectedRow))
        {
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(SelectedHasPicture)));
        }
    }

    // ==================== «Цены и коэффициенты» (решения пользователя, 06.10.2026) ====================
    //
    // Служебные поля, связанные с измерителями, – «Валюта», «Цена», коэффициенты – вынесены из «Свойств объектов» в
    // отдельную таблицу того же справочника (кнопка «Дерево» в «Единицах измерения»). Строки – названия «Свойств
    // объектов»: только правятся, ни добавить, ни удалить; «Название» заперто. Значки «Фт/Сч/Вщ» и их отборы остаются
    // в «Свойствах объектов» (правятся при добавлении записи), переоценка и «Архив цен» – здесь.

    /// <summary>Таблица «Цены и коэффициенты» (иначе – «Свойства объектов»).</summary>
    public bool PriceView { get; private init; }

    /// <summary>Вторая модель того же справочника – «Цены и коэффициенты».</summary>
    public ObjectsRefViewModel CreatePriceView()
        => new("Цены и коэффициенты", _options, Repository, Dialog, Shell)
            { PriceView = true, FilterObjectType = Measures.ExceptSubjectCode };

    /// <summary>
    /// «Свойства объектов» не показывают валюту, цену и коэффициенты; «Цены и коэффициенты» – только их и название.
    /// </summary>
    public override bool IsHiddenColumn(string? name)
        => base.IsHiddenColumn(name)
           || (PriceView
               ? !(PriceCatalog.IsHiddenInOperations(name) || IsOwnColumn(name))
               : PriceCatalog.IsHiddenInOperations(name));

    private bool IsOwnColumn(string? name)
        => string.Equals(name, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase)
           || string.Equals(name, Table.IdColumn, StringComparison.OrdinalIgnoreCase);

    public override bool CanAddRecords => !PriceView && base.CanAddRecords;

    public override bool CanDeleteRecords => !PriceView && base.CanDeleteRecords;

    public override bool ShowRevalue => PriceView;

    public override bool StretchSearch => PriceView;

    private IReadOnlyList<PairFactorsViewModel>? _pairTabs;

    /// <summary>
    /// ЯРЛЫКИ ПАР «Коэффициентов» (решение пользователя, 13.10.2026): эта таблица – «Основные» (М↔П, М↔О, М↔Д), за ней – пары с
    /// количеством. У «Свойств объектов» ярлыков нет.
    /// </summary>
    public override IReadOnlyList<PairFactorsViewModel>? PairTabs
        => !PriceView ? null
            : _pairTabs ??= Factors.Pairs.Select(k => new PairFactorsViewModel(Repository, Dialog, Shell, k, archive: false)).ToList();

    /// <summary>«Название» в «Цене и коэффициентах» берётся из «Свойств объектов» – здесь не правится.</summary>
    protected override bool IsColumnReadOnly(string column, bool inserting)
        => (PriceView && string.Equals(column, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase))
           || base.IsColumnReadOnly(column, inserting);

    /// <summary>Заголовок корневого справочника в общей схеме нумерации.</summary>
    public override string HeaderText => PriceView ? "Цены и коэффициенты" : "1. Свойства объектов";

    /// <summary>Кнопка «Архив цен» – у цены, то есть в «Цене и коэффициентах» (решение пользователя, 06.10.2026).
    /// Само открытие — общее, в базовом классе (им пользуется и словарь валют).</summary>
    public override bool ShowPriceArchiveButton => PriceView;

    /// <summary>
    /// ОТКРЫТЬ «КОЭФФИЦИЕНТЫ» (решение пользователя, 28.10.2026: из меню убраны) – кнопка справа внизу таблицы «Свойства объектов»;
    /// ставит MainViewModel.
    /// </summary>
    public Action? OpenFactors { get; set; }

    /// <summary>Кнопка «Коэффициенты» – у таблицы самих «Свойств объектов» (не у «Коэффициентов»).</summary>
    public bool ShowFactorsButton => !PriceView && OpenFactors is not null;

    // ==================== Свойства названия: Тип, Сч, Вщ ====================
    //
    // По правилу единства одноимённых объектов свойства принадлежат НАЗВАНИЮ, а не отдельной
    // куче: «Ящик» всюду в Системе либо составной, либо нет. Значит, их место и здесь, где
    // название заводится, — а не только в таблицах объектов. Столбцы служебные («__…»): в базе
    // их нет, они вычисляются ПО ВСЕМ объектам названия — и живым, и выбывшим — при каждом
    // чтении справочника: свойства принадлежат названию, а не текущему остатку.
    //
    // ЗНАЧЕНИЯ: измеритель — 0 штучный, 1 весовой, 2 денежный; «Сч»/«Вщ» — 0 нет, 1 да;
    // −1 ВЕЗДЕ — НЕ ОПРЕДЕЛЕНО: название в справочнике есть, а объектов под ним не заводили,
    // и определять свойства не по чему. В таком случае во всех трёх столбцах стои́т ЗНАК
    // ВОПРОСА (прежний кружок из точек за ненадобностью убран).

    /// <summary>Служебный столбец «Тип» (измеритель названия).</summary>
    public const string TraitType = "__Тип";

    /// <summary>Служебный столбец «Сч» («Составной» названия).</summary>
    public const string TraitComposite = "__Сч";

    /// <summary>Служебный столбец «Вщ» («Сложный» названия).</summary>
    public const string TraitComplex = "__Вщ";

    /// <summary>Служебный столбец «Ст» – статья названия (столбец «Статья» справочника; решение пользователя, 17.10.2026).</summary>
    public const string TraitArticle = "__Ст";

    /// <summary>
    /// Служебный признак: свойства взяты у ЖИВОГО объекта (1) или у выбывшего (0). НЕ
    /// ПОКАЗЫВАЕТСЯ.
    ///
    /// ⚠️ ОТБОРУ «Добавить» БОЛЬШЕ НЕ СЛУЖИТ (замечено пользователем). Прежде «живых нет»
    /// приравнивалось к «свойства не определены», и название полностью разобранного составного
    /// снова показывалось в выборе — со значком составного, под отбором «элементарный и
    /// простой». Отбор выглядел неработающим, и справедливо: окно обязано показывать то, что
    /// обещает. Признак оставлен: он говорит, у живого ли объекта взяты свойства, и это может
    /// пригодиться показу.
    /// </summary>
    public const string TraitLive = "__Жив";

    /// <summary>
    /// СТОЛБЦЫ ЦЕНЫ И КОЭФФИЦИЕНТОВ — ПЕРЕД ЧТЕНИЕМ. У баз, начатых до их появления, столбцов
    /// нет вовсе, и справочник молча показывал бы справочник без служебных полей (программа
    /// при запуске базу не правит — см. App.OnStartup). Спрашиваем один раз за сеанс.
    /// </summary>
    protected override void OnBeforeLoad() => Repository.EnsureFactorColumns();

    /// <summary>Дописать служебные столбцы свойств и заполнить их по объектам названия.</summary>
    protected override void OnDataLoaded(DataTable data)
    {
        foreach (var name in new[] { TraitType, TraitComposite, TraitComplex, TraitLive, TraitArticle })
        {
            if (!data.Columns.Contains(name))
            {
                data.Columns.Add(name, typeof(int));
            }
        }

        var traits = Repository.GetCatalogObjectTraits();
        var articles = Repository.GetNameArticles();
        var idColumn = Table.IdColumn;
        if (!data.Columns.Contains(idColumn))
        {
            return;
        }

        foreach (DataRow row in data.Rows)
        {
            var id = row[idColumn] is null or DBNull ? 0 : Convert.ToInt32(row[idColumn]);

            // Под этим названием объектов не заводили вовсе — свойства НЕ ОПРЕДЕЛЕНЫ (−1).
            var measure = -1;
            var composite = -1;
            var complex = -1;
            var live = 0;
            if (id > 0 && traits.TryGetValue(id, out var t))
            {
                measure = t.Measure;
                composite = t.Composite;
                complex = t.Complex;
                live = t.Live ? 1 : 0;
            }

            row[TraitType] = measure;
            row[TraitComposite] = composite;
            row[TraitComplex] = complex;
            row[TraitLive] = live;
            row[TraitArticle] = id > 0 && articles.TryGetValue(id, out var article) ? article : AL.Data.ObjectArticle.Stocks;
        }

        // Столбцы заполнены программно — иначе таблица считалась бы изменённой и
        // «Сохранить» ушло бы в базу с пустой правкой.
        data.AcceptChanges();
    }

    /// <summary>
    /// «УДАЛИТЬ» ЗАПИСЬ, ЗА КОТОРОЙ ОСТАЛИСЬ ОДНИ ОТМЕНЁННЫЕ ОБЪЕКТЫ (решение пользователя,
    /// 11.09.2026). Отмена объект не стирает, а снимает, и запись справочника остаётся занятой —
    /// удалить её нельзя, а свойства (формат, составность, вещественность) закреплены за
    /// названием навсегда. Опечатка при первой записи («весовой» вместо «штучный»), замеченная и
    /// отменённая, иначе заперла бы название. Запись не удаляем (на неё ссылается история
    /// отменённой операции), а сбрасываем её свойства — для пользователя это то же «удалить и
    /// завести заново».
    /// </summary>
    protected override bool CanReleaseUsedRecord(DataRow row, object id)
        => Repository.ResetObjectTraitsIfOnlyUndone(Convert.ToInt32(id), checkOnly: true);

    protected override string? ReleaseUsedRecord(DataRow row, object id)
    {
        if (!Repository.ResetObjectTraitsIfOnlyUndone(Convert.ToInt32(id)))
        {
            return null;
        }

        var name = row[Table.UniqueColumn]?.ToString() ?? string.Empty;
        return Lang.F("«{0}»: объекты с этим названием создавались только отменёнными операциями. "
            + "Запись оставлена в справочнике (на неё ссылается история), а свойства названия "
            + "сброшены – его можно использовать заново с любыми свойствами.", name);
    }

    // ==================== Правка свойств названия (решение пользователя, 11.09.2026) ====================
    //
    // Свойства названия (Фт, Сч, Вщ) задаёт пользователь, пока они не известны: в форме записи —
    // выпадающим словарём значков (запись сразу, как правка значения), в окне добавления и правки
    // записи — по «Сохранить». В списке — только значки (замечание пользователя). Известное значение
    // заперто: правится только «не известен».

    private bool _traitsEditable = true;

    /// <summary>
    /// Правятся ли свойства названия в показанном окне. Модель одна на всю программу: в самом
    /// справочнике — да, в окне выбора «Добавить» — нет (признак ставит окно).
    /// </summary>
    public bool TraitsEditable
    {
        get => _traitsEditable;
        set
        {
            if (_traitsEditable != value)
            {
                _traitsEditable = value;
                OnPropertyChanged();
                RefreshCurrentFields();
            }
        }
    }

    /// <summary>Свойства названия по служебным столбцам строки (−1 — не известен).</summary>
    private static ObjectTraitValues EtalonOf(DataRow? row)
    {
        try
        {
            if (row is null || !row.Table.Columns.Contains(TraitType))
            {
                return default;
            }

            static int Read(DataRow r, string c) => r[c] is null or DBNull ? -1 : Convert.ToInt32(r[c]);

            var measure = Read(row, TraitType);
            var composite = Read(row, TraitComposite);
            var complex = Read(row, TraitComplex);
            return new ObjectTraitValues(
                measure < 0 ? ObjectTraits.Unknown : measure + 1,
                composite < 0 ? ObjectTraits.Unknown : composite + 1,
                complex < 0 ? ObjectTraits.Unknown : complex + 1);
        }
        catch
        {
            return default;   // строка удалена или отсоединена — свойств не показываем
        }
    }

    /// <summary>Свойства названия — первыми строками формы и окна записи.</summary>
    protected override IEnumerable<FieldEntry> LeadingFields(DataRow? row, bool recordWindow)
    {
        // «Цены и коэффициенты»: в форме и окне записи – значки только для вида, как в таблице (решение пользователя,
        // 07.10.2026): правятся они в «Свойствах объектов».
        var traits = new ObjectTraitFields();
        traits.SetEtalon(EtalonOf(row));
        traits.Editable = !PriceView && (recordWindow || (TraitsEditable && CanEditRecords));

        // В ФОРМЕ ТЕКУЩЕЙ ЗАПИСИ выбор записывается сразу — как правка любого значения формы. Отложенно:
        // запись пересобирает форму, а выпадающий словарь в этот миг ещё заканчивает выбор.
        if (!recordWindow && row is not null && traits.Editable
            && row[Table.IdColumn] is not (null or DBNull))
        {
            var id = Convert.ToInt32(row[Table.IdColumn]);
            foreach (var f in traits.All)
            {
                f.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName != nameof(FieldEntry.IconValue) || traits.Values.Equals(traits.Etalon))
                    {
                        return;
                    }

                    var chosen = traits.Values;
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(
                        new Action(() => WriteTraits(id, chosen)),
                        System.Windows.Threading.DispatcherPriority.Background);
                };
            }
        }

        // «Ст» – только в самих «Свойствах объектов»: не в «Коэффициентах» и не в окне выбора «Добавить» (17.10.2026).
        return PriceView || (!recordWindow && !TraitsEditable)
            ? (IEnumerable<FieldEntry>)traits.All
            : traits.All.Append(ArticleFieldOf(row, recordWindow, traits));
    }

    /// <summary>
    /// СТРОКА «Ст» – СТАТЬЯ НАЗВАНИЯ (решение пользователя, 17.10.2026: статья – свойство названия, правится здесь, а не в «Изменить»).
    /// Словарь значков: «Орудия труда», «Орудия потребления», «Товары», «Предметы труда», «Предметы потребления», «Запасы» (22.10.2026). Заперта у «Коэффициентов», в окне выбора «Добавить», у
    /// неизменных статей и у названий субъектного, абстрактного и денежного формата (их статью задаёт формат). В форме выбор пишется сразу, в окне
    /// записи – по «Сохранить» (OnRecordSaved).
    /// </summary>
    private FieldEntry ArticleFieldOf(DataRow? row, bool recordWindow, ObjectTraitFields traits)
    {
        var code = ObjectArticle.Stocks;
        try
        {
            if (row is not null && row.Table.Columns.Contains(TraitArticle) && row[TraitArticle] is not (null or DBNull))
            {
                code = Convert.ToInt32(row[TraitArticle]);
            }
        }
        catch
        {
            // строка удалена или отсоединена – «Запасы»
        }

        var format = traits.Etalon.Format;
        var locked = PriceView || !(recordWindow || (TraitsEditable && CanEditRecords)) || ObjectArticle.IsLocked(code)
                     || ObjectTraits.IsSubject(format) || format == ObjectTraits.AbstractFormat || format == AL.Data.Measures.Sum.Format;
        var field = new FieldEntry
        {
            Name = ObjectArticle.ShortName, IconKind = ObjectTraitFields.KindArticle, IconValue = code, IsReadOnly = locked,
            TraitChoices = locked ? null : ObjectTraitFields.ArticleChoices
        };

        if (!recordWindow && !locked && row is not null && row[Table.IdColumn] is not (null or DBNull))
        {
            var id = Convert.ToInt32(row[Table.IdColumn]);
            field.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(FieldEntry.IconValue) && field.IconValue is int chosen && chosen != code)
                {
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(
                        new Action(() => WriteArticle(id, chosen)),
                        System.Windows.Threading.DispatcherPriority.Background);
                }
            };
        }

        return field;
    }

    /// <summary>Записать статью названия и показать её в строке списка.</summary>
    private void WriteArticle(int id, int code)
    {
        try
        {
            Repository.SetNameArticle(id, code);
        }
        catch (Exception ex)
        {
            DebugLog.Exception("запись статьи названия", ex);
            Dialog.ShowMessage(ex.Message);
            return;
        }

        if (Data is { } data && data.Columns.Contains(TraitArticle) && data.Columns.Contains(Table.IdColumn))
        {
            foreach (DataRow r in data.Rows)
            {
                if (r.RowState is not (DataRowState.Deleted or DataRowState.Detached)
                    && r[Table.IdColumn] is not (null or DBNull) && Convert.ToInt32(r[Table.IdColumn]) == id)
                {
                    var was = r.RowState;
                    r[TraitArticle] = code;
                    if (was == DataRowState.Unchanged)
                    {
                        r.AcceptChanges();   // служебный столбец – не правка записи
                    }
                }
            }
        }
    }

    /// <summary>
    /// ОКНО ЗАПИСИ: ВЫБРАННЫЙ ФОРМАТ ЗАПИРАЕТ НЕПРИМЕНИМЫЕ КОЭФФИЦИЕНТЫ – сразу, крестиком (этап 4
    /// «новых измерителей»). Без этого вписанное в чужую пару значение молча стиралось бы при
    /// сохранении (DropMeaninglessFactor). Формат снова «не известен» – поля открываются пустыми.
    /// </summary>
    protected override void OnFieldsBuilt(IReadOnlyList<FieldEntry> fields, DataRow? row)
    {
        if (ObjectTraitFields.Of(fields) is not { } traits)
        {
            return;
        }

        var factors = fields.Where(f => PriceCatalog.IsFactor(f.Name)).ToList();

        void Apply()
        {
            var own = Measures.ByFormat(traits.Values.Format);
            var isAbstract = ObjectTraits.IsQuantityLike(traits.Values.Format);   // и субъектный (05.10.2026)
            foreach (var field in factors)
            {
                var impossible = Factors.ByColumn(field.Name) is { } factor && (isAbstract || !Factors.Applicable(factor, own));
                if (impossible == field.IsReadOnly)
                {
                    continue;
                }

                field.IsReadOnly = impossible;
                field.Value = impossible ? FactorRule.Cross : string.Empty;
            }
        }

        traits.Format.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FieldEntry.IconValue))
            {
                Apply();
            }
        };
    }

    /// <summary>Окно записи сохранено — дописать выбранные свойства названия.</summary>
    protected override void OnRecordSaved(string name, IReadOnlyList<FieldEntry> fields)
    {
        // «Цены и коэффициенты»: значки только для вида – писать нечего.
        if (PriceView)
        {
            return;
        }

        // СТАТЬЯ НАЗВАНИЯ (17.10.2026): выбранная в окне записи – после свойств, ниже (по ключу записи).
        var article = fields.FirstOrDefault(f => f.IconKind == ObjectTraitFields.KindArticle && !f.IsReadOnly);
        var traits = ObjectTraitFields.Of(fields);
        DebugLog.Write($"справочник: свойства названия «{name}» при сохранении – "
            + (traits is null ? "полей нет" : traits.Values.ToString()));
        var recordId = Repository.FindId(Table.TableName, Table.UniqueColumn, TextNorm.Normalize(name)) is { } found ? Convert.ToInt32(found) : 0;
        if (traits is not null && !traits.Values.IsEmpty && recordId > 0)
        {
            WriteTraits(recordId, traits.Values);
        }

        // Формат, выбранный в том же окне, – субъектный или абстрактный: статью задаёт он, выбор не пишется.
        var fixedByFormat = traits is not null && (ObjectTraits.IsSubject(traits.Values.Format) || traits.Values.Format == ObjectTraits.AbstractFormat);
        if (article?.IconValue is int code && recordId > 0 && !fixedByFormat)
        {
            WriteArticle(recordId, code);
        }
    }

    /// <summary>Записать выбранные свойства (только неизвестные) и показать их в строке названия.</summary>
    private void WriteTraits(int id, ObjectTraitValues chosen)
    {
        try
        {
            Repository.SetObjectTraitsIfUnknown(id, chosen);

            // ФОРМАТ ТОЛЬКО ЧТО МОГ ОПРЕДЕЛИТЬСЯ – неприменимые к нему коэффициенты стираются тем же
            // порядком, что при появлении первого объекта (правка записи и строка «Архива цен»).
            Repository.DropMeaninglessFactor(id);
        }
        catch (Exception ex)
        {
            DebugLog.Exception("запись свойств названия", ex);
            Dialog.ShowMessage(ex.Message);
        }

        UpdateTraitColumns(id);
    }

    /// <summary>Служебные столбцы свойств у строки названия — заново из эталона.</summary>
    private void UpdateTraitColumns(int id)
    {
        if (Data is not { } data || !data.Columns.Contains(TraitType) || !data.Columns.Contains(Table.IdColumn))
        {
            return;
        }

        ObjectTraitValues etalon;
        try
        {
            etalon = Repository.GetObjectTraits(id);
        }
        catch
        {
            return;
        }

        foreach (DataRow row in data.Rows)
        {
            if (row.RowState is DataRowState.Deleted or DataRowState.Detached
                || row[Table.IdColumn] is null or DBNull || Convert.ToInt32(row[Table.IdColumn]) != id)
            {
                continue;
            }

            // У валюты свойства от метки допсправочника (см. OnDataLoaded): эталон их лишь уточняет.
            if (etalon.Format != ObjectTraits.Unknown)
            {
                row[TraitType] = etalon.Format - 1;
            }

            if (etalon.Structure != ObjectTraits.Unknown)
            {
                row[TraitComposite] = etalon.Structure == 2 ? 1 : 0;
            }

            if (etalon.Matter != ObjectTraits.Unknown)
            {
                row[TraitComplex] = etalon.Matter == 2 ? 1 : 0;
            }

            // КОЭФФИЦИЕНТЫ – ЗАНОВО ИЗ БАЗЫ: с определением формата неприменимые стёрты
            // (DropMeaninglessFactor), а строка таблицы помнила бы прежние значения под крестиками.
            try
            {
                var name = row[Table.UniqueColumn]?.ToString()?.Trim();
                if (name is { Length: > 0 } && Repository.FactorsOfName(name) is { } stored)
                {
                    foreach (var f in Factors.All.Where(f => data.Columns.Contains(f.Column)))
                    {
                        row[f.Column] = stored[f] is { } x ? x : DBNull.Value;
                    }
                }
            }
            catch (Exception ex)
            {
                DebugLog.Exception("чтение коэффициентов названия", ex);
            }

            // Служебные столбцы в базу не уходят: без этого таблица считалась бы несохранённой.
            if (row.RowState == DataRowState.Modified)
            {
                row.AcceptChanges();
            }

            break;
        }

        // СПИСОК ПЕРЕРИСОВЫВАЕМ: значки привязаны к столбцам строки по имени, и о правке
        // служебного столбца таблица сама может не узнать — остался бы знак вопроса.
        if (View is not null)
        {
            System.Windows.Data.CollectionViewSource.GetDefaultView(View)?.Refresh();
        }

        RefreshCurrentFields();
    }

    /// <summary>Цена — денежное значение, коэффициенты — положительные множители.</summary>
    protected override string? ValidateFieldValueCore(string column, string text)
        => PriceRule.Validate(column, text) ?? FactorRule.Validate(column, text);

    /// <summary>Цены и коэффициенты пишутся числами (денежный и дробные столбцы), а не текстом.</summary>
    protected override object ConvertFieldValue(string column, string? text)
    {
        if (string.Equals(column, PriceCatalog.Price, StringComparison.OrdinalIgnoreCase))
        {
            return PriceRule.ToValue(text);
        }

        if (PriceCatalog.IsFactor(column))
        {
            return FactorRule.ToValue(text);
        }

        // Крестик невозможного свойства (объект-субъект) – значения нет, пишется пустым.
        if (text?.Trim() == FactorRule.Cross && IsUserPropertyColumn(column))
        {
            return DBNull.Value;
        }

        return base.ConvertFieldValue(column, text);
    }

    /// <summary>
    /// КОЭФФИЦИЕНТ, БЕССМЫСЛЕННЫЙ ДЛЯ ЭТОГО ОБЪЕКТА, НЕДОСТУПЕН (решение пользователя). Значение
    /// считается от собственного измерителя названия (см. Factor), поэтому применимы только пары
    /// со своим измерителем: у ШТУЧНОГО — «К↔М», «К↔П», «К↔О», «К↔Д», у ВЕСОВОГО — «К↔М», «М↔П»,
    /// «М↔О», «М↔Д», у объёмного — «М↔О» и «К↔О»; у ДЕНЕЖНОГО — ни одного (этап 4 «новых
    /// измерителей»: деньги не переводятся ни во что).
    ///
    /// Измеритель названия Система знает по эталону — «Фт» справочника (служебный столбец «__Тип»).
    /// Объектов под названием ещё не заводили (или запись только заводится) — измеритель НЕ
    /// ОПРЕДЕЛЁН, и доступны все поля: запрещать, не зная за что, нельзя.
    /// </summary>
    protected override bool IsCellReadOnly(string column, DataRow? row, bool inserting)
    {
        if (CurrencyLocked(row, column) || UserPropertyImpossible(row, column))
        {
            return true;
        }

        // НАЗВАНИЕ СУБЪЕКТНОГО ОБЪЕКТА – ИМЯ СУБЪЕКТА (решение пользователя, 05.10.2026): меняется только в
        // «Свойствах субъектов».
        if (!inserting && row is not null && string.Equals(column, Table.UniqueColumn, StringComparison.OrdinalIgnoreCase)
            && row.Table.Columns.Contains(TraitType) && row[TraitType] is int code && code == Measures.SubjectCode)
        {
            return true;
        }

        if (!PriceCatalog.IsFactor(column) || row is null || !row.Table.Columns.Contains(TraitType))
        {
            return base.IsCellReadOnly(column, row, inserting);
        }

        return FactorImpossible(row, column);
    }

    /// <summary>
    /// Коэффициент невозможен для этой записи (см. выше): пара без своего измерителя, у денежного –
    /// любая; у не определённого возможны все. Таблица показывает на месте невозможного
    /// крестик (решение пользователя, 25.09.2026; см. ReferenceTableView).
    /// </summary>
    public static bool FactorImpossible(DataRow? row, string? column)
    {
        if (row is null || !PriceCatalog.IsFactor(column) || !row.Table.Columns.Contains(TraitType))
        {
            return false;
        }

        return FactorImpossible(row[TraitType] is null or DBNull ? -1 : Convert.ToInt32(row[TraitType]), column);
    }

    /// <summary>
    /// «ВАЛЮТА» – ТОЛЬКО У ДЕНЕЖНЫХ (решение пользователя, 07.10.2026): у названия, чей формат по эталону («Фт») не
    /// денежный, поле заперто – и у не определённого тоже (валюта задаётся денежному названию).
    /// </summary>
    public static bool CurrencyLocked(DataRow? row, string? column)
    {
        if (row is null || !string.Equals(column, PriceCatalog.Currency, StringComparison.OrdinalIgnoreCase)
            || !row.Table.Columns.Contains(TraitType))
        {
            return false;
        }

        var measure = row[TraitType] is null or DBNull ? -1 : Convert.ToInt32(row[TraitType]);
        return measure != Measures.Sum.Code;
    }

    /// <summary>
    /// ПОЛЬЗОВАТЕЛЬСКОЕ СВОЙСТВО – столбец справочника объектов, заведённый пользователем: не «Название», не служебные
    /// («Цена», «Валюта», коэффициенты, «Фт», «Сч», «Вщ», «Субъект», «__…»).
    /// </summary>
    public static bool IsUserPropertyColumn(string? column)
        => !string.IsNullOrEmpty(column)
           && !string.Equals(column, "Название", StringComparison.OrdinalIgnoreCase)
           && !column.StartsWith("__", StringComparison.Ordinal)
           && !PriceCatalog.IsHiddenInOperations(column)
           && !ObjectTraits.IsHiddenColumn(column);

    /// <summary>
    /// У ОБЪЕКТА-СУБЪЕКТА ПОЛЬЗОВАТЕЛЬСКИХ СВОЙСТВ НЕТ (решение пользователя, 09.10.2026): поле заперто, на месте значения –
    /// крестик, как невозможные значения в отчётах. Признак – формат названия по эталону (служебный «__Тип»).
    /// </summary>
    public static bool UserPropertyImpossible(DataRow? row, string? column)
        => row is not null && IsUserPropertyColumn(column) && row.Table.Columns.Contains(TraitType)
           && row[TraitType] is not (null or DBNull) && Convert.ToInt32(row[TraitType]) == Measures.SubjectCode;

    /// <summary>Значения в ячейке нет и быть не может – крестик (коэффициент или пользовательское свойство).</summary>
    public static bool CellImpossible(DataRow? row, string? column)
        => FactorImpossible(row, column) || UserPropertyImpossible(row, column);

    /// <summary>То же по коду измерителя названия (см. Measure.Code; −1 – не определён, не запрещаем).</summary>
    public static bool FactorImpossible(int measure, string? column)
        => Factors.ByColumn(column) is { } factor
           // У абстрактного (код 6) коэффициентов нет – в другие форматы он не переводится (04.10.2026).
           && (measure is Measures.AbstractCode or Measures.SubjectCode
               || Measures.ByCodeOrNull(measure) is { } own && !Factors.Applicable(factor, own));

    /// <summary>
    /// Цену задали или изменили — запомним, чтобы после успешной записи занести её в журнал.
    /// Пишем КАЖДОЕ заданное значение (в журнале лежит и действующая цена тоже), но только при
    /// изменении: сохранение записи, где цену не трогали, историю не пополняет.
    /// </summary>
    protected override void OnBeforeRowSave(DataRow row, bool inserting)
    {
        // Правка одной записи: список пуст. Добавление по ярлыкам: строки идут одна за другой,
        // и накопленное сбрасывается уже после записи (в OnAfterRowSave).
        if (!inserting)
        {
            _pendingPrices.Clear();
        }

        if (!row.Table.Columns.Contains(PriceCatalog.Price))
        {
            return; // столбца ещё нет (миграция не прошла) — тогда и писать нечего
        }

        double? Factor(string column, DataRowVersion version)
            => row.Table.Columns.Contains(column) ? FactorRule.ToDouble(row[column, version]) : null;

        var now = PriceRule.ToDecimal(row[PriceCatalog.Price, DataRowVersion.Current]);
        FactorValues FactorsAt(DataRowVersion version)
            => Factors.All.Aggregate(FactorValues.Empty, (acc, f) => acc.With(f, Factor(f.Column, version)));

        var nowFactors = FactorsAt(DataRowVersion.Current);

        // При ДОБАВЛЕНИИ объекта ни цена, ни коэффициенты могут быть не заданы — записывать в
        // журнал нечего. При ПРАВКЕ пустое значение означает «стёрли», и это тоже событие: без
        // записи в журнал отчёт продолжал бы считать по прежнему (см. LoadPriceContext).
        if (inserting && now is null && nowFactors.IsEmpty)
        {
            return;
        }

        if (!inserting)
        {
            if (row.RowState != DataRowState.Modified || !row.HasVersion(DataRowVersion.Original))
            {
                return;
            }

            // ⚠️ ИСТОРИЯ У ЦЕНЫ И КОЭФФИЦИЕНТОВ ОБЩАЯ (решение пользователя): строка журнала хранит
            // их все, а пишется при изменении ЛЮБОГО. Поэтому и сравниваем все: правка одного
            // коэффициента — такое же событие, как правка цены.
            var was = PriceRule.ToDecimal(row[PriceCatalog.Price, DataRowVersion.Original]);
            if (was == now && FactorsAt(DataRowVersion.Original).SameAs(nowFactors))
            {
                return; // правили не их — история не пополняется
            }
        }

        var nameObj = row[Table.UniqueColumn, DataRowVersion.Current];
        var name = nameObj is null or DBNull ? string.Empty : nameObj.ToString() ?? string.Empty;
        _pendingPrices.Add((name.Trim(), now, nowFactors));
    }

    /// <summary>Удаляется название – его коэффициенты пар уходят с ним (13.10.2026): ссылаться им больше не на что.</summary>
    protected override void OnRowDeleting(DataRow row, object id)
    {
        base.OnRowDeleting(row, id);
        if (id is not (null or DBNull))
        {
            Repository.DeletePairFactorsOfName(Convert.ToInt32(id));
        }
    }

    /// <summary>Запись не состоялась — отложенные цены забываем, в журнал они не попадут.</summary>
    protected override void OnRowSaveFailed() => _pendingPrices.Clear();

    /// <summary>Запись прошла — заносим цену в журнал (момент ставит репозиторий, текущий).</summary>
    protected override void OnAfterRowSave(bool inserting)
    {
        if (_pendingPrices.Count == 0)
        {
            return;
        }

        var pending = _pendingPrices.ToList();
        _pendingPrices.Clear();

        foreach (var p in pending)
        {
            if (p.Name.Length == 0)
            {
                continue;
            }

            try
            {
                Repository.ArchivePrice(p.Name, p.Price, p.Factors, moment: null);
            }
            catch (Exception ex)
            {
                Dialog.ShowError($"Записано, но занести в архив не удалось. {ex.Message}");
                return; // остальные не пробуем: причина у них будет та же
            }
        }
    }
}
