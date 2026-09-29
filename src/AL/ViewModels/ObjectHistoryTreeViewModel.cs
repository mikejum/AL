using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using AL.Data;
using AL.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AL.ViewModels;

/// <summary>
/// Звено строки пути под заголовком: название и номер уровня. Одно на оба окна —
/// в «Комплектности» это уровень вложенности, в «Истории объекта» — объект, через
/// который проходили кнопкой «Перейти».
/// </summary>
public sealed class PathItem
{
    public PathItem(string name, int level, bool isLast, ObjectHistoryNode? node = null)
    {
        Name = name;
        Level = level;
        IsLast = isLast;
        Node = node;
    }

    public string Name { get; }

    /// <summary>Номер уровня: 0 — исходный объект.</summary>
    public int Level { get; }

    /// <summary>Последнее звено — текущее положение, разделитель после него не нужен.</summary>
    public bool IsLast { get; }

    /// <summary>
    /// Узел дерева, если звено показывает положение внутри показанной иерархии
    /// (хвост пути). Пусто — звено означает уровень, на который нужно перейти.
    /// </summary>
    public ObjectHistoryNode? Node { get; }
}

/// <summary>
/// Узел истории — один объект.
///
/// История разнесена по двум ярлыкам. «Предки» — из чего объект собран, «Потомки» —
/// во что он превратился. Оба дерева обычные: узел и его <see cref="Children"/>,
/// поэтому и линии связи в них рисуются одинаково.
/// </summary>
public sealed partial class ObjectHistoryNode : ObservableObject
{
    public ObjectHistoryNode(int id, string name, DateTime editDate, int operationNumber,
        bool composite, bool complex, int plannedStatus, string subject = "", bool isChange = false,
        int? quantity = null, double? mass = null, decimal? sum = null, bool isAuto = false,
        int creation = 0, bool obligation = false, DateTime? departed = null, bool truncated = false,
        double? workTime = null, bool reserved = false)
    {
        Reserved = reserved;
        WorkTime = workTime;
        Obligation = obligation;
        Departed = departed;
        Truncated = truncated;
        Id = id;
        Name = name;
        EditDate = editDate;
        OperationNumber = operationNumber;
        Composite = composite;
        Complex = complex;
        PlannedStatus = plannedStatus;
        Subject = subject;
        IsChange = isChange;
        Quantity = quantity;
        Mass = mass;
        Sum = sum;
        IsAuto = isAuto;
        Creation = creation;
    }

    public int Id { get; }

    public string Name { get; }

    public DateTime EditDate { get; }

    public int OperationNumber { get; }

    /// <summary>Объект создан служебной (авто-) операцией: соединение/склейка или разделение.</summary>
    public bool IsAuto { get; }

    /// <summary>Как создан объект: 0 — пользователем, 1 — автоматически, 2 — контрагентом.
    /// Используется для значка в столбце «Тип» (как в «Текущих операциях»).</summary>
    public int Creation { get; }

    /// <summary>Тип операции (для столбца «Тип» в истории).</summary>
    public string OperationTypeText => OperationNumber switch
    {
        1 => "Добавление",
        2 => "Сбор",
        3 => "Разрезание",
        4 => "Разделение",
        5 => "Разборка",
        6 => "Плавка",
        7 => "Расплавка",
        8 => "Разложение",
        9 => "Изменение",
        10 => "Актуализация",
        // ⚠️ ПЕРЕДАЧА И ПОЛУЧЕНИЕ — ОДНА ОПЕРАЦИЯ, ДВА ИМЕНИ. В базе у обеих записан номер 11;
        // какое из имён показать, решает СТОРОНА смотрящего, и номер сюда приходит уже
        // подставленный (см. AccessReferenceRepository.History). Номеров «Взять в долг»,
        // «Купля», «Продажа», «Возврат» как ОПЕРАЦИЙ больше нет: это либо действия человека,
        // либо взгляд одной из сторон на одну и ту же передачу.
        11 => "Передача",
        22 => "Получение",
        14 => "Удаление",
        15 => "Рабочее время",
        16 => "Исправление",
        17 => "Отмена",
        20 => "Автосоединение", // служебная: авто-соединение одинаковых объектов
        _ => string.Empty
    };

    public bool Composite { get; }

    public bool Complex { get; }

    /// <summary>
    /// Значок «Пл»: 0 — фактический; 1/2 — ОБЯЗАТЕЛЬСТВО в срок/просроченное; 3/4 — плановый
    /// БЕЗ контрагента в срок/просроченный. Те же коды, что в списках объектов.
    /// </summary>
    public int PlannedStatus { get; }

    /// <summary>
    /// ЗАРЕЗЕРВИРОВАН ЛИ ОБЪЕКТ (решение пользователя, 12.09.2026): по нему в дереве рисуется
    /// значок «Рз» — там же, где «Пл» (см. ObjectReserve).
    /// </summary>
    public bool Reserved { get; }

    /// <summary>
    /// ОБЯЗАТЕЛЬСТВО — плановый объект с контрагентом. Нужен перетаскиванию: операции,
    /// запрещающие обязательства, спрашивают именно его. Прежде узел его не нёс вовсе, и
    /// обязательство утекало из дерева истории в «Разобрать» и «Разрезать» мимо запрета.
    /// </summary>
    public bool Obligation { get; }

    /// <summary>Дата выбытия (пусто — объект жив). По дереву это надо видеть.</summary>
    public DateTime? Departed { get; }

    /// <summary>Объект выбыл: операции с ним невозможны.</summary>
    public bool IsDeparted => Departed is not null;

    /// <summary>Дата выбытия для столбца.</summary>
    public string DepartedText => IsUnknownRow ? "?" : Departed is DateTime d
        ? d.ToString("dd-MM-yyyy HH:mm", System.Globalization.CultureInfo.CurrentCulture)
        : string.Empty;

    /// <summary>Ветвь обрезана глубиной — не то же, что «предков больше нет».</summary>
    public bool Truncated { get; }

    /// <summary>Субъект, у которого числился объект.</summary>
    public string Subject { get; }

    /// <summary>Тот же объект до правки (операция «Изменить»): связь идёт от значка к значку.</summary>
    public bool IsChange { get; }

    /// <summary>Количество: в дереве не показывается, нужно режимам «Таблица» и «Форма».</summary>
    public int? Quantity { get; }

    public double? Mass { get; }

    public decimal? Sum { get; }

    /// <summary>
    /// Тип объекта для значка столбца «Тип»: 0 — штучный (есть количество),
    /// 1 — весовой (есть масса), 2 — денежный (есть номинал).
    /// </summary>
    public int ObjectType
    {
        get
        {
            var quantity = Quantity ?? 0;
            var mass = Mass ?? 0d;
            var nominal = Sum ?? 0m;

            // ПО НЕНУЛЕВОМУ ПОЛЮ, а не «> 0»: у планового удаления величина отрицательная,
            // но тип объекта тот же. Ровно так считают и списки объектов.
            return quantity != 0 ? 0 : (mass != 0d ? 1 : (nominal != 0m ? 2 : 0));
        }
    }

    /// <summary>Ветвь: предки узла либо, в половине потомков, его потомки.</summary>
    public List<ObjectHistoryNode> Children { get; } = new();

    /// <summary>Узел из дерева потомков (ярлык «Потомки») — влияет только на подсветку родства.</summary>
    public bool IsForward { get; set; }

    /// <summary>Объект, в который этот вошёл (для подсветки родства).</summary>
    public ObjectHistoryNode? Consumer { get; set; }

    /// <summary>Уровень вложенности (0 — выбранный объект).</summary>
    public int Depth { get; set; }

    /// <summary>Последний среди соседей — вертикаль от него дальше не продолжается.</summary>
    public bool IsLastChild { get; set; } = true;

    /// <summary>Шаг уровня — он же ширина значка раскрытия. Целый, чтобы линии были ровно в пиксель.</summary>
    public const double Step = 16;

    /// <summary>Половина шага: на ней стоят вертикали столбца.</summary>
    public const double Half = 8;

    /// <summary>
    /// СТРОКА ВОПРОСОВ «Составных частей» (решение пользователя, 18.09.2026): не объект, а признание,
    /// что состав узла не установить. Во всех столбцах — вопрос.
    /// </summary>
    public bool IsUnknownRow { get; init; }

    public string TimeText => IsUnknownRow ? "?" : EditDate.ToString("dd-MM-yyyy HH:mm", CultureInfo.CurrentCulture);

    public string OperationText => IsUnknownRow ? "?" : OperationNumber > 0
        ? OperationNumber.ToString(CultureInfo.CurrentCulture)
        : string.Empty;

    /// <summary>Количество (пусто, если у объекта его нет).</summary>
    public string QuantityText => IsUnknownRow ? "?" : FormatNum(Quantity);

    /// <summary>Масса — не более четырёх знаков после запятой.</summary>
    public string MassText => IsUnknownRow ? "?" : FormatMass(Mass);

    /// <summary>Сумма — денежный формат.</summary>
    public string SumText => IsUnknownRow ? "?" : FormatMoney(Sum);

    /// <summary>Рабочее время объекта (столбец «Рв»).</summary>
    public double? WorkTime { get; }

    /// <summary>Рабочее время — два знака после запятой.</summary>
    public string WorkText => IsUnknownRow ? "?" : AL.Data.WorkTimeRule.Text(WorkTime);

    private static string FormatNum(int? value)
        => value is null or 0 ? string.Empty : value.Value.ToString(CultureInfo.CurrentCulture);

    private static string FormatMass(double? value)
        => value is null || value.Value == 0 ? string.Empty
            : Math.Round(value.Value, 4, MidpointRounding.AwayFromZero)
                .ToString("0.####", CultureInfo.CurrentCulture);

    private static string FormatMoney(decimal? value)
        => value is null || value.Value == 0 ? string.Empty
            : value.Value.ToString("N2", CultureInfo.CurrentCulture);

    private List<FieldEntry>? _formFields;

    /// <summary>
    /// Те же поля построчно — для режима «Форма». Набор и порядок совпадают с
    /// «Вложенностью»: окна должны выглядеть одинаково.
    /// </summary>
    public List<FieldEntry> FormFields => _formFields ??= BuildFormFields();

    /// <summary>
    /// Собрать строки формы. Отдельным методом, а не одним списком: строка «Рабочее время»
    /// появляется не всегда — она живёт по той же галочке «Показывать в таблицах поле
    /// Рабочего времени», что и одноимённый столбец таблицы и дерева. Прежде поле «Рв» было
    /// в таблице, но ни в форме, ни в дереве его не было вовсе — три режима одного окна
    /// показывали разное (замечено пользователем).
    /// </summary>
    private List<FieldEntry> BuildFormFields()
    {
        var fields = new List<FieldEntry>
    {
        // «Тип» — значок ИЗМЕРИТЕЛЯ (штучный/весовой/денежный), первым, как и столбец таблицы.
        // Со строкой «Тип операции» ниже они не спорят: та подписана полностью именно поэтому.
        new() { Name = "Фт", IconKind = "ObjectType", IconValue = ObjectType, IsReadOnly = true },
        new() { Name = "Сч", IconKind = "Composite", IconValue = Composite, IsReadOnly = true },
        new() { Name = "Вщ", IconKind = "Complex", IconValue = Complex, IsReadOnly = true },
        new() { Name = "Пл", IconKind = "Future", IconValue = PlannedStatus, IsReadOnly = true },
        // «Рз» — там же, где «Пл» (решение пользователя, 12.09.2026).
        new()
        {
            Name = AL.Data.ObjectReserve.ShortName, IconKind = "Reserve",
            IconValue = Reserved, IsReadOnly = true
        },
        new() { Name = "Объект", Value = Name, IsReadOnly = true },
        new() { Name = "Поступил", Value = TimeText, IsReadOnly = true },
        new() { Name = "Выбыл", Value = DepartedText, IsReadOnly = true },
        new() { Name = "№ операции", Value = OperationText, IsReadOnly = true },
        // «ТИП ОПЕРАЦИИ», а не «Тип»: в таблице и в дереве столбец «Тип» — это значок
        // измерителя (штучный/весовой/денежный), и одно слово означало в одном окне разное.
        new() { Name = "Тип операции", Value = OperationTypeText, IsReadOnly = true },
        new()
        {
            Name = "Кем",
            // Три значения, как и в столбце «Кем» таблицы: 0 — пользователь, 1 — автоматически,
            // 2 — контрагент. Прежде форма знала два, и объект контрагента подписывался
            // «пользователем» — форма и таблица противоречили друг другу на одной строке.
            Value = Creation switch { 1 => "автоматически", 2 => "контрагентом", _ => "пользователем" },
            IsReadOnly = true
        },
        new() { Name = "Количество", Value = QuantityText, IsReadOnly = true },
        new() { Name = "Масса", Value = MassText, IsReadOnly = true },
        new() { Name = "Номинал", Value = SumText, IsReadOnly = true },
    };

        // Резервирование выключено в «Параметрах системы» – строки «Рз» нет (17.09.2026).
        if (!CurrentObjectsViewModel.ReserveEnabled)
        {
            fields.RemoveAll(f => f.IconKind == "Reserve");
        }

        // МЕСТО СТРОКИ — то же, что у столбца: между «Номиналом» и «Субъектом». Форма и
        // дерево должны читаться одинаково, иначе одно окно в двух режимах перечисляет
        // одни и те же числа в разном порядке.
        if (UserSettings.Current.ShowWorkTime)
        {
            fields.Add(new FieldEntry
            {
                // Имя поля в модели полное; ПОКАЗЫВАЕТСЯ «Рв» с подсказкой, как в таблице
                // (LocField, решение пользователя, 29.09.2026).
                Name = "Рабочее время",
                Value = WorkText,
                IsReadOnly = true
            });
        }

        fields.Add(new FieldEntry { Name = "Субъект", Value = Subject, IsReadOnly = true });
        return fields;
    }

    /// <summary>
    /// ЗАБЫТЬ СОБРАННЫЕ СТРОКИ ФОРМЫ. Строка «Рабочее время» появляется в них по галочке
    /// показа, а собираются они однажды и запоминаются; галочку же переключают и при
    /// открытом окне (Ctrl+Shift+W). Пересобирать узлы ради этого незачем — довольно
    /// забыть готовое, и следующее обращение сложит форму заново.
    /// </summary>
    internal void ForgetFormFields() => _formFields = null;

    /// <summary>Отступ ветви; табличные столбцы при этом не смещаются.</summary>
    /// <summary>
    /// Отступ ветви: в дереве — по уровню, в сети — за самой широкой дорожкой (см. ObjectNetwork).
    /// В сети «столбцы связи» шаблона пустуют (линий у строки нет, ветвей нет), поэтому отступ
    /// сети уменьшен на них — иначе между дорожками и названием зиял бы разрыв.
    /// </summary>
    public System.Windows.Thickness BranchIndent => IsNetworkRow
        ? new(Math.Max(0, NetIndent - Step), 0, 0, 0)
        : new(Depth * Step, 0, 0, 0);

    // ===== Сеть (четвёртый вид «Истории объекта», см. ObjectNetwork) =====

    /// <summary>Строка сети: связи рисуются дорожками (NetLines), а не ветвями.</summary>
    public bool IsNetworkRow { get; set; }

    /// <summary>Отрезки дорожек внутри строки (координаты в пикселях строки).</summary>
    public List<NetSegment> NetLines { get; } = new();

    /// <summary>Положение кружка узла на его дорожке (кружок 8×8).</summary>
    public System.Windows.Thickness NetNodeMargin { get; set; }

    /// <summary>Отступ названия за дорожками — один на все строки сети.</summary>
    public double NetIndent { get; set; }

    /// <summary>Из чего объект получен (в сети — ближайшие предки; для подсветки родства).</summary>
    public List<ObjectHistoryNode> NetParents { get; } = new();

    /// <summary>Во что объект вошёл (в сети — ближайшие потомки).</summary>
    public List<ObjectHistoryNode> NetChildren { get; } = new();

    /// <summary>Ветвь раскрыта (хранится в узле, а не в контейнере дерева).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SquareDown))]
    [NotifyPropertyChangedFor(nameof(LineDown))]
    private bool _isExpanded = true;

    /// <summary>Есть ли что раскрывать — от этого зависит значок.</summary>
    public bool HasBranches => Children.Count > 0;

    /// <summary>
    /// Найденная вещественная часть (только в дереве «Вещественного состава»): простой
    /// элементарный объект, на котором поиск остановился. Такие строки подсвечиваются —
    /// они и есть ответ, остальные узлы лишь путь к нему. В «Истории объекта» всегда
    /// false: там такого понятия нет.
    /// </summary>
    public bool IsMaterialPart { get; init; }

    /// <summary>
    /// Последнее звено в строке пути. Нужно, чтобы у него не рисовалась стрелка: она
    /// разделяет звенья, а не завершает строку (в «Истории объекта» так же).
    /// </summary>
    [ObservableProperty]
    private bool _isLastPathItem;

    /// <summary>
    /// Вид ветви в ДЕРЕВЕ НАВИГАЦИИ по справочникам: 0 — справочник, 1 — свойство,
    /// 2 — свойство с дополнительным справочником. В остальных деревьях не используется.
    ///
    /// Геометрия строки (линии, отступы, квадратики) у всех деревьев одна, поэтому и узел
    /// один: заводить третий тип со своей копией геометрии нельзя.
    /// </summary>
    public int NavKind { get; init; }

    /// <summary>Дерево структуры: строка — НЕ корень (свойство/связанное поле). Для значка типа.</summary>
    public bool NavIsField => NavKind != 0;

    /// <summary>Куда ведёт ветвь (для дерева навигации). Null — переход не предусмотрен.</summary>
    public object? NavTarget { get; init; }

    /// <summary>
    /// Номер окна из общей схемы нумерации — показывается отдельным столбцом дерева
    /// навигации: корневой справочник = «1», допсправочник = его номер в реестре.
    /// </summary>
    public string NavNumber { get; init; } = string.Empty;

    /// <summary>Дерево структуры: поле скрыто (перечёркнутый глаз в столбце «Вид»).</summary>
    public bool NavHidden { get; set; }

    /// <summary>Дерево структуры: рисовать открытый глаз (видимое поле; у корня-таблицы — нет).</summary>
    public bool NavShowOpenEye { get; set; }

    /// <summary>Дерево структуры: строка в режиме ввода имени (показывается поле ввода).</summary>
    [ObservableProperty]
    private bool _isEditing;

    /// <summary>Дерево структуры: правимое имя поля (в режиме ввода).</summary>
    [ObservableProperty]
    private string _editingName = string.Empty;

    /// <summary>Подпись вида ветви — правый столбец дерева навигации.</summary>
    public string NavKindText => NavKind switch
    {
        0 => "Справочник",
        2 => "Дополнительный справочник",
        _ => "Свойство"
    };

    /// <summary>
    /// Подсветка НАЙДЕННОГО ВЕЩЕСТВА — на весь столбец иерархии, бледно-жёлтым. Так
    /// видно ответ целиком, а не одно название.
    /// </summary>
    public System.Windows.Media.Brush MaterialPartBrush => IsMaterialPart
        ? MaterialPartFill
        : System.Windows.Media.Brushes.Transparent;

    private static readonly System.Windows.Media.Brush MaterialPartFill = Freeze("#FFF6C8");

    /// <summary>
    /// Сквозные вертикали: связи соседних уровней, проходящие через эту строку насквозь.
    /// </summary>
    public List<System.Windows.Thickness> Guides { get; } = new();

    // ===== Линии связи =====
    //
    // Связь всегда идёт от значка родителя к столбцу потомка. В половине потомков всё
    // то же самое, только верх и низ поменяны местами — там дерево растёт вверх.

    /// <summary>
    /// Приходящая связь от родителя: только у составных частей. Изменение — тот же
    /// объект, а не часть, и связывается отдельно (см. <see cref="ChangeUp"/>).
    /// </summary>
    // В СЕТИ ЛИНИЙ ДЕРЕВА НЕТ: связи там рисуют дорожки (NetLines), а ветвей, поперечин и
    // хвостиков быть не должно (остатки дерева замечены пользователем на строках «изменения»).
    private bool HasParentLink => !IsNetworkRow && Depth > 0 && !IsChange;

    private bool HasSiblingTrunk => !IsNetworkRow && !IsLastChild && !IsChange;


    /// <summary>Вертикаль столбца сверху до перелома — приход связи от родителя.</summary>
    public bool LineUp => HasParentLink;

    /// <summary>Вертикаль столбца от перелома вниз — продолжение к следующим соседям.</summary>
    public bool LineDown => HasSiblingTrunk;

    /// <summary>Поперечина от вертикали столбца к своему значку.</summary>
    public bool LineAcross => HasParentLink;

    /// <summary>
    /// Вертикаль вниз от значка — к своим ветвям. У свёрнутого узла не рисуется.
    /// Годится и для составных частей, и для изменения: у объекта одна создавшая
    /// операция, поэтому вместе они не встречаются и линии не спорят.
    /// </summary>
    public bool SquareDown => IsExpanded && Children.Count > 0;

    /// <summary>
    /// Вертикаль сверху к своему значку — приход связи по изменению. Изменение стоит
    /// на уровне родителя, поэтому линия идёт от центра его значка прямо вниз.
    /// </summary>
    public bool ChangeUp => IsChange && !IsNetworkRow;

    /// <summary>
    /// Хвостик от конца связи к названию объекта.
    ///
    /// Связь — и поперечина составной части, и вертикаль изменения — доводится до
    /// центра значка раскрытия. У объекта без ветвей значка нет, и линия обрывалась
    /// на полпути, не доходя до названия: у нижних строк дерева казалось, что
    /// горизонтальной линии нет вовсе. Хвостик достаёт от центра значка до ячейки
    /// названия и ставится только там, где значка нет, а связь есть.
    /// </summary>
    public bool TailAcross => !IsNetworkRow && !HasBranches && (HasParentLink || IsChange);

    // ===== Подсветка родства =====

    /// <summary>0 — обычная строка, 1 — предок текущей, 2 — потомок текущей.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowBrush))]
    private int _relation;

    /// <summary>Фон строки в столбце иерархии: предки бледно-зелёные, потомки бледно-розовые.</summary>
    public System.Windows.Media.Brush RowBrush => Relation switch
    {
        1 => GreenBrush,
        2 => PinkBrush,
        _ => System.Windows.Media.Brushes.Transparent
    };

    /// <summary>Текущая (выделенная) строка — ячейка названия выделяется как в таблицах.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameBackground))]
    [NotifyPropertyChangedFor(nameof(NameForeground))]
    private bool _isCurrent;

    /// <summary>Фон ячейки названия: и текущая, и помеченные Ctrl+щелчком строки — синие,
    /// как обычное множественное выделение в таблицах.</summary>
    public System.Windows.Media.Brush NameBackground =>
        IsCurrent || IsMarked ? SelectedBrush : System.Windows.Media.Brushes.Transparent;

    /// <summary>Цвет названия: на синем фоне — белый.</summary>
    public System.Windows.Media.Brush NameForeground =>
        IsCurrent || IsMarked ? System.Windows.Media.Brushes.White : System.Windows.Media.Brushes.Black;

    private static readonly System.Windows.Media.Brush SelectedBrush = Freeze("#0078D7");
    private static readonly System.Windows.Media.Brush GreenBrush = Freeze("#E6F4E6");
    private static readonly System.Windows.Media.Brush PinkBrush = Freeze("#FBE9EF");

    private static System.Windows.Media.Brush Freeze(string color)
    {
        var brush = new System.Windows.Media.SolidColorBrush(
            (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// Строка выделена в дереве. Связано с <c>TreeViewItem.IsSelected</c> в обе
    /// стороны, поэтому выделение можно задать из view-модели — например, щелчком
    /// по звену строки пути.
    /// </summary>
    [ObservableProperty]
    private bool _isSelectedNode;

    /// <summary>
    /// Узел помечен для МНОЖЕСТВЕННОГО отбора (Ctrl+щелчок в дереве «Разобрать»): такие
    /// узлы можно перетащить в окошко выбора все разом. Обычное выделение (одна строка)
    /// живёт отдельно — через <see cref="IsSelectedNode"/>/<see cref="IsCurrent"/>.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameBackground))]
    [NotifyPropertyChangedFor(nameof(NameForeground))]
    private bool _isMarked;

    /// <summary>
    /// Цепочка от корня дерева до узла, сам корень не включается: у корня
    /// <see cref="Consumer"/> пуст, остальным его проставляет разбор дерева.
    /// </summary>
    public static List<ObjectHistoryNode> ChainFromRoot(ObjectHistoryNode? node)
    {
        var chain = new List<ObjectHistoryNode>();

        var current = node;
        var guard = 0;
        while (current is { Consumer: not null } && guard++ < 64)
        {
            chain.Add(current);
            current = current.Consumer;
        }

        chain.Reverse();
        return chain;
    }

    /// <summary>
    /// Подсветить родство относительно выбранной строки: предки — то, из чего объект
    /// получен, потомки — то, во что он вошёл. Общая для истории и вложенности:
    /// разметка строки у них одна, значит и правила подсветки одни.
    /// </summary>
    public static void ApplyHighlight(IEnumerable<ObjectHistoryNode> rows, ObjectHistoryNode? current)
    {
        foreach (var node in rows)
        {
            node.Relation = 0;
            node.IsCurrent = false;
        }

        if (current is null)
        {
            return;
        }

        current.IsCurrent = true;

        // В СЕТИ РОДСТВО — ПО СВЯЗЯМ, НО ТОЛЬКО БЛИЖАЙШЕЕ (решение пользователя): родители —
        // то, из чего объект получен, дети — во что вошёл; как в дереве, а не насквозь.
        if (current.IsNetworkRow)
        {
            foreach (var parent in current.NetParents)
            {
                parent.Relation = 1;
            }

            foreach (var child in current.NetChildren)
            {
                child.Relation = 2;
            }

            return;
        }

        foreach (var child in current.Children)
        {
            child.Relation = current.IsForward ? 2 : 1;
        }

        if (current.Consumer is not null)
        {
            current.Consumer.Relation = current.IsForward ? 1 : 2;
        }
    }

    // ===== Субъект =====

    /// <summary>Субъект пишется в каждой строке — так проще и читается однозначно.</summary>
    public string SubjectText => Subject;
}

/// <summary>
/// Одна половина истории — ярлык «Предки» либо «Потомки». Держит своё дерево, свой
/// плоский список строк (для режимов «Таблица» и «Форма»), свою текущую строку и
/// навигацию по ней. Режим просмотра общий на окно, поэтому берётся у владельца.
/// </summary>
public sealed partial class HistorySideViewModel : ObservableObject
{
    private readonly ObjectHistoryTreeViewModel _owner;

    public HistorySideViewModel(ObjectHistoryTreeViewModel owner, bool forward)
    {
        _owner = owner;
        Forward = forward;
    }

    /// <summary>true — ярлык «Потомки».</summary>
    public bool Forward { get; }

    /// <summary>Корень ярлыка — одна запись, дальше ветви.</summary>
    public ObservableCollection<ObjectHistoryNode> Roots { get; } = new();

    /// <summary>То же дерево, развёрнутое в плоский список, — для таблицы и формы.</summary>
    public ObservableCollection<ObjectHistoryNode> Rows { get; } = new();

    /// <summary>
    /// СЕТЬ ярлыка — те же объекты, каждый один раз, связи дорожками (см. ObjectNetwork).
    /// Узлы свои (не из дерева): в дереве объект может стоять несколько раз, в сети — один.
    /// </summary>
    public ObservableCollection<ObjectHistoryNode> NetRows { get; } = new();

    /// <summary>Строки, по которым ходят навигация и подсветка в ТЕКУЩЕМ виде: сеть или прочие.</summary>
    private IList<ObjectHistoryNode> Current => _owner.IsNetworkMode ? NetRows : Rows;

    private static readonly List<FieldEntry> NoFields = new();

    /// <summary>
    /// ПОКАЗ «Рв» ПЕРЕКЛЮЧИЛИ — собрать строки формы заново. Данных это не касается, поэтому
    /// историю из базы не перечитываем: перечитывание сбросило бы раскрытые ветви и текущую
    /// строку, а на удалённом объекте ещё и показало бы окно «Объект не найден».
    /// </summary>
    internal void RefreshWorkTimeRow()
    {
        foreach (var node in Rows)
        {
            node.ForgetFormFields();
        }

        foreach (var node in NetRows)
        {
            node.ForgetFormFields();
        }

        OnPropertyChanged(nameof(FormFields));
    }

    /// <summary>Текущая строка: она же выделяется в дереве и правит подсветку родства.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormFields))]
    private ObjectHistoryNode? _selected;

    partial void OnSelectedChanged(ObjectHistoryNode? value)
    {
        var found = value is null ? -1 : Current.IndexOf(value);
        if (found >= 0)
        {
            _index = found;
        }

        ObjectHistoryNode.ApplyHighlight(Current, value);
        OnPropertyChanged(nameof(Position));

        // Хвост строки пути показывает, где текущий объект в иерархии.
        _owner.OnSideSelectionChanged(this);
    }

    /// <summary>
    /// Сделать узел текущим и выделить его в дереве: щелчок по звену пути должен
    /// двигать не только подсветку, но и само выделение.
    /// </summary>
    internal void SelectNode(ObjectHistoryNode node)
    {
        Selected = node;
        node.IsSelectedNode = true;
    }

    /// <summary>Поля текущей строки для режима «Форма».</summary>
    public List<FieldEntry> FormFields => Selected?.FormFields ?? NoFields;

    private int _index;

    public string Position => Current.Count == 0 ? "0 / 0" : $"{_index + 1} / {Current.Count}";

    public bool IsTableMode => _owner.IsTableMode;

    public bool IsFormMode => _owner.IsFormMode;

    public bool IsTreeMode => _owner.IsTreeMode;

    /// <summary>Вид «Сеть» (см. NetRows).</summary>
    public bool IsNetworkMode => _owner.IsNetworkMode;

    /// <summary>
    /// Режим переключили на окне — сообщить об этом ярлыку. ТЕКУЩАЯ СТРОКА ПЕРЕХОДИТ ВМЕСТЕ С
    /// ВИДОМ: у сети узлы свои, поэтому выбранный объект ищется в строках нового вида по номеру
    /// (в дереве он мог стоять несколько раз — берём первое вхождение).
    /// </summary>
    internal void RaiseModeChanged()
    {
        OnPropertyChanged(nameof(IsTableMode));
        OnPropertyChanged(nameof(IsFormMode));
        OnPropertyChanged(nameof(IsTreeMode));
        OnPropertyChanged(nameof(IsNetworkMode));

        var id = Selected?.Id;
        var rows = Current;
        var at = id is { } wanted ? rows.ToList().FindIndex(r => r.Id == wanted) : -1;
        _index = Math.Max(0, at);
        Selected = rows.Count > 0 ? rows[_index] : null;
        if (Selected is not null && !IsNetworkMode)
        {
            Selected.IsSelectedNode = true;
        }

        OnPropertyChanged(nameof(Position));
    }

    /// <summary>Заполнить ярлык построенным деревом, его плоским списком и сетью.</summary>
    internal void Fill(List<ObjectHistoryNode> roots, List<ObjectHistoryNode> rows,
        List<ObjectHistoryNode>? netRows = null)
    {
        Roots.Clear();
        Rows.Clear();
        NetRows.Clear();

        foreach (var r in roots)
        {
            Roots.Add(r);
        }

        foreach (var row in rows)
        {
            Rows.Add(row);
        }

        foreach (var row in netRows ?? new List<ObjectHistoryNode>())
        {
            NetRows.Add(row);
        }

        // Текущая строка — первая (корень) в том виде, что показан.
        _index = 0;
        Selected = Current.Count > 0 ? Current[0] : null;

        if (roots.Count > 0)
        {
            roots[0].IsSelectedNode = true;
        }

        OnPropertyChanged(nameof(Position));
    }

    [RelayCommand]
    private void First() => MoveTo(0);

    [RelayCommand]
    private void Prev() => MoveTo(_index - 1);

    [RelayCommand]
    private void Next() => MoveTo(_index + 1);

    [RelayCommand]
    private void Last() => MoveTo(Rows.Count - 1);

    private void MoveTo(int index)
    {
        var rows = Current;
        if (rows.Count == 0)
        {
            return;
        }

        _index = Math.Clamp(index, 0, rows.Count - 1);
        Selected = rows[_index];
        OnPropertyChanged(nameof(Position));
    }
}

/// <summary>
/// Встроенное окно «История объекта». Ярлык «Предки» — из чего объект собран, ярлык
/// «Потомки» — во что он превратился. Три режима просмотра (таблица, форма, дерево)
/// и строка пути под заголовком — как в «Комплектности».
///
/// Данные читаются из базы: связи берутся из фаз операций (см.
/// <see cref="IReferenceRepository.GetObjectHistory"/>).
/// </summary>
public sealed partial class ObjectHistoryTreeViewModel : ObservableObject
{
    private readonly IReferenceRepository _repo;
    private readonly IAppState _appState;
    private readonly IDialogService _dialog;
    private readonly IShellHost _shell;

    private int _objectId;
    private string _objectName;

    /// <summary>
    /// Пройденный путь: объекты, через которые переходили кнопкой «Перейти». Первое
    /// звено — тот объект, с которого историю открыли.
    /// </summary>
    private readonly List<(int Id, string Name)> _trail = new();

    /// <remarks>
    /// <paramref name="appState"/> самому окну не нужен — он нужен «Детализации операции»,
    /// которую отсюда открывает кнопка «Показать операцию».
    /// </remarks>
    public ObjectHistoryTreeViewModel(IReferenceRepository repo, IAppState appState, IDialogService dialog,
        IShellHost shell, int objectId, string objectName)
    {
        _repo = repo;
        _appState = appState;
        _dialog = dialog;
        _shell = shell;
        _objectId = objectId;
        _objectName = objectName;

        Ancestors = new HistorySideViewModel(this, forward: false);
        Descendants = new HistorySideViewModel(this, forward: true);

        _trail.Add((objectId, objectName));
    }

    public IShellHost Shell => _shell;

    /// <summary>Заголовок пересчитывается при переходе к другому объекту.</summary>
    public string HeaderText => "2. " + (string.IsNullOrWhiteSpace(_objectName)
        ? AL.Services.Lang.F("История объекта № {0}", _objectId)
        : AL.Services.Lang.F("История объекта: {0}", _objectName))
        // ВЕТВЬ ОБРЕЗАНА ГЛУБИНОЙ — не то же, что «предков больше нет». Прежде отличить было
        // нечем, и обрезанный объект выглядел возникшим сам по себе. Глубина задаётся в
        // «Настройка → Параметры системы».
        + (_truncated ? " " + AL.Services.Lang.T("(показано не полностью)") : string.Empty);

    /// <summary>Где-то в показанных деревьях ветвь обрезана глубиной.</summary>
    private bool _truncated;

    // ОДНОЙ СТРОКОЙ, А НЕ ТРЕМЯ СЛАГАЕМЫМИ: перевод ищется по надписи целиком, и склеенная
    // из кусков фраза не нашлась бы в словаре ни одним из них.
    public string Hint =>
        "«Предки» – из чего объект собран, «Потомки» – во что он превратился. "
        + "Связь на том же уровне – тот же объект до изменения. "
        + "Кнопка «Сделать текущим» делает выбранный объект текущим и перестраивает деревья.";

    /// <summary>Ярлык «Предки»: корень — выбранный объект, ниже то, из чего он собран.</summary>
    public HistorySideViewModel Ancestors { get; }

    /// <summary>Ярлык «Потомки»: корень — он же, ниже то, во что он превратился.</summary>
    public HistorySideViewModel Descendants { get; }

    /// <summary>Открытый ярлык: 0 — «Предки», 1 — «Потомки».</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveSide))]
    private int _activeTab;

    /// <summary>Ярлык, к которому относятся навигация и кнопка «Перейти».</summary>
    public HistorySideViewModel ActiveSide => ActiveTab == 1 ? Descendants : Ancestors;

    /// <summary>
    /// ДОСТУПНА ЛИ КНОПКА «СДЕЛАТЬ ТЕКУЩИМ»: строка выбрана И это НЕ тот объект, чья история
    /// открыта. Прежде кнопка была яркой всегда и на текущем объекте отвечала сообщением «Этот
    /// объект уже текущий» – о запрете человек узнавал только нажав. Сообщение оставлено: тот же
    /// переход делают Enter на строке и двойной щелчок, а они кнопки не спрашивают.
    ///
    /// Пересчитывается вместе со строкой пути (см. UpdatePath): её перестраивает каждая смена
    /// выбранной строки, ярлыка и самого текущего объекта – ровно то, от чего зависит и эта
    /// кнопка.
    /// </summary>
    public bool CanMakeCurrent => ActiveSide.Selected is { } node && node.Id != _objectId;

    /// <summary>Строка пути под заголовком — как в «Комплектности».</summary>
    public ObservableCollection<PathItem> PathItems { get; } = new();

    // ===== Режим просмотра =====

    /// <summary>
    /// Режим просмотра: 0 — таблица, 1 — форма, 2 — дерево, 3 — сеть. Кнопка переключает их
    /// по кругу, а какой сейчас — видно по её значку. ЗАПОМИНАЕТСЯ МЕЖДУ СЕАНСАМИ в общем
    /// порядке (решение пользователя, 07.09.2026): открывается тем видом, что оставили в
    /// прошлый раз; на новой машине — деревом.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTableMode))]
    [NotifyPropertyChangedFor(nameof(IsFormMode))]
    [NotifyPropertyChangedFor(nameof(IsTreeMode))]
    [NotifyPropertyChangedFor(nameof(IsNetworkMode))]
    [NotifyPropertyChangedFor(nameof(ShowsTreeHeader))]
    [NotifyPropertyChangedFor(nameof(HierarchyHeader))]
    [NotifyPropertyChangedFor(nameof(ActiveSide))]
    [NotifyPropertyChangedFor(nameof(ModeText))]
    // ⚠️ ТОЛЬКО «СЕТЬ» (решение пользователя, 29.09.2026): таблица, форма и дерево скрыты вместе с
    // переключателем режимов, код оставлен. Прежде – запомненный режим:
    // UserSettings.Current.GetViewMode(ViewModeKey, 2).
    private int _viewMode = 3;

    /// <summary>Ключ запоминания режима просмотра между сеансами.</summary>
    private const string ViewModeKey = "history:view";

    public bool IsTableMode => ViewMode == 0;

    public bool IsFormMode => ViewMode == 1;

    public bool IsTreeMode => ViewMode == 2;

    /// <summary>Вид «Сеть»: те же ярлыки, объекты по одному разу, связи дорожками (см. ObjectNetwork).</summary>
    public bool IsNetworkMode => ViewMode == 3;

    /// <summary>Своя шапка столбцов нужна дереву и сети: у таблицы и формы шапка своя.</summary>
    public bool ShowsTreeHeader => IsTreeMode || IsNetworkMode;

    /// <summary>Заголовок столбца связей: «Иерархия объекта» у дерева, «Сеть объекта» у сети.</summary>
    public string HierarchyHeader => IsNetworkMode ? "Сеть объекта" : "Иерархия объекта";

    /// <summary>Подсказка кнопки: какой режим показан сейчас.</summary>
    public string ModeText => ViewMode switch
    {
        1 => "Режим просмотра: форма",
        2 => "Режим просмотра: дерево",
        3 => "Режим просмотра: сеть",
        _ => "Режим просмотра: таблица"
    };

    partial void OnViewModeChanged(int value)
    {
        UserSettings.Current.SetViewMode(ViewModeKey, value);
        UserSettings.Current.Save();

        Ancestors.RaiseModeChanged();
        Descendants.RaiseModeChanged();

        // Строка пути и кнопка «Сделать текущим» смотрят на текущую строку ДЕЙСТВУЮЩЕГО вида:
        // у сети узлы свои.
        UpdatePath();
    }

    /// <summary>
    /// Все ветви развёрнуты — одна кнопка в двух положениях (см. «Вещественный состав»).
    /// </summary>
    [ObservableProperty]
    private bool _allExpanded = true;

    partial void OnAllExpandedChanged(bool value) => ForAllNodes(n => n.IsExpanded = value);

    private void ForAllNodes(Action<ObjectHistoryNode> what)
    {
        Walk(Ancestors.Roots, what);
        Walk(Descendants.Roots, what);

        static void Walk(IEnumerable<ObjectHistoryNode> nodes, Action<ObjectHistoryNode> what)
        {
            foreach (var node in nodes)
            {
                what(node);
                Walk(node.Children, what);
            }
        }
    }

    /// <summary>Следующий режим по кругу: таблица → форма → дерево → сеть.</summary>
    [RelayCommand]
    // С ЗАЖАТОЙ CTRL — В ОБРАТНУЮ СТОРОНУ (решение пользователя): режимов несколько, и до
    // предыдущего иначе шли по кругу.
    private void CycleMode() => ViewMode = (ViewMode + (System.Windows.Input.Keyboard.Modifiers.HasFlag(
        System.Windows.Input.ModifierKeys.Control) ? 4 - 1 : 1)) % 4;

    /// <summary>
    /// Прочитать историю. Возвращает false, если прочитать не удалось: вызывающий тогда не
    /// открывает окно, а «Перейти» откатывает заголовок и путь. Прежде отказ оставлял на
    /// экране ЧУЖОЕ дерево под новым заголовком — и следующий переход шёл уже от чужой строки.
    /// </summary>
    public bool Load()
    {
        ObjectHistoryItem? back;
        ObjectHistoryItem? forward;
        var depth = UserSettings.ClampTreeDepth(UserSettings.Current.TreeDepth);
        try
        {
            back = _repo.GetObjectHistory(_objectId, forward: false, depth);
            forward = _repo.GetObjectHistory(_objectId, forward: true, depth);
        }
        catch (Exception ex)
        {
            _dialog.ShowError($"Не удалось прочитать историю объекта.\n{ex.Message}");
            return false;
        }

        if (back is null)
        {
            _dialog.ShowMessage("Объект не найден.");
            return false;
        }

        _objectName = back.Name;
        _truncated = AnyItem(back, i => i.Truncated)
            || (forward is not null && AnyItem(forward, i => i.Truncated));
        OnPropertyChanged(nameof(HeaderText));

        // Сеть ярлыка — из того же дерева, каждый объект один раз (см. ObjectNetwork).
        var ancestors = BuildTree(back, forward: false, out var ancestorRows);
        Ancestors.Fill(ancestors, ancestorRows, ObjectNetwork.Build(back, forward: false));

        if (forward is not null)
        {
            var descendants = BuildTree(forward, forward: true, out var descendantRows);
            Descendants.Fill(descendants, descendantRows, ObjectNetwork.Build(forward, forward: true));
        }
        else
        {
            Descendants.Fill(new List<ObjectHistoryNode>(), new List<ObjectHistoryNode>());
        }

        UpdatePath();
        return true;
    }

    /// <summary>
    /// ПОКАЗ «Рв» ПЕРЕКЛЮЧИЛИ, ПОКА ОКНО ОТКРЫТО. Столбец таблицы следит за настройкой
    /// привязкой, столбец дерева — шириной (её ставит окно), а строки формы собраны и
    /// запомнены: их и просим сложить заново. Из базы ничего не перечитываем — данные те же.
    /// </summary>
    public void RefreshWorkTimeRow()
    {
        Ancestors.RefreshWorkTimeRow();
        Descendants.RefreshWorkTimeRow();
    }

    /// <summary>Есть ли в дереве узел с заданным признаком.</summary>
    private static bool AnyItem(ObjectHistoryItem node, Func<ObjectHistoryItem, bool> what)
        => what(node) || node.Children.Any(c => AnyItem(c, what));

    /// <summary>
    /// Перестроить строку пути: сначала объекты, через которые переходили, затем
    /// хвост — где текущая строка находится внутри показанной иерархии. Хвост и
    /// делает путь живым: он меняется при каждой смене текущего объекта.
    /// </summary>
    private void UpdatePath()
    {
        if (_trail.Count > 0)
        {
            // Название читается вместе с историей, поэтому уточняется здесь.
            _trail[^1] = (_objectId, _objectName);
        }

        var chain = ObjectHistoryNode.ChainFromRoot(ActiveSide.Selected);

        PathItems.Clear();
        for (var i = 0; i < _trail.Count; i++)
        {
            var isLast = i == _trail.Count - 1 && chain.Count == 0;
            PathItems.Add(new PathItem(_trail[i].Name, i, isLast));
        }

        for (var i = 0; i < chain.Count; i++)
        {
            PathItems.Add(new PathItem(chain[i].Name, -1, i == chain.Count - 1, chain[i]));
        }

        OnPropertyChanged(nameof(CanMakeCurrent));
    }

    /// <summary>Текущая строка ярлыка сменилась — перестроить хвост пути.</summary>
    internal void OnSideSelectionChanged(HistorySideViewModel side)
    {
        if (ReferenceEquals(side, ActiveSide))
        {
            UpdatePath();
        }
    }

    partial void OnActiveTabChanged(int value) => UpdatePath();

    /// <summary>
    /// Щелчок по звену строки пути: звено-объект делает своим текущую строку,
    /// звено-переход возвращает к тому объекту, с которого шли дальше.
    /// </summary>
    public void GoToPath(PathItem? item)
    {
        if (item is null)
        {
            return;
        }

        if (item.Node is not null)
        {
            ActiveSide.SelectNode(item.Node);
            return;
        }

        GoToLevel(item.Level);
    }

    /// <summary>Перейти к звену пути (0 — объект, с которого историю открыли).</summary>
    public void GoToLevel(int level)
    {
        if (level < 0 || level >= _trail.Count || level == _trail.Count - 1)
        {
            return;
        }

        // ОТКАТ ПРИ НЕУДАЧЕ: не удалось прочитать — остаёмся там, где были. Прежде заголовок
        // и путь менялись до чтения, и после отказа на экране висело чужое дерево.
        var wasId = _objectId;
        var wasName = _objectName;
        var wasTrail = new List<(int Id, string Name)>(_trail);

        _trail.RemoveRange(level + 1, _trail.Count - level - 1);
        _objectId = _trail[level].Id;
        _objectName = _trail[level].Name;
        if (!Load())
        {
            _objectId = wasId;
            _objectName = wasName;
            _trail.Clear();
            _trail.AddRange(wasTrail);
            OnPropertyChanged(nameof(HeaderText));
            UpdatePath();
        }
    }

    /// <summary>Перейти к выбранному объекту: он становится текущим, деревья строятся заново.</summary>
    public bool GoTo(ObjectHistoryNode? node)
    {
        if (node is null)
        {
            _dialog.ShowMessage("Выберите объект.");
            return false;
        }

        if (node.Id == _objectId)
        {
            _dialog.ShowMessage("Этот объект уже текущий.");
            return false;
        }

        var wasId = _objectId;
        var wasName = _objectName;

        _trail.Add((node.Id, node.Name));
        _objectId = node.Id;
        _objectName = node.Name;

        // Не прочиталось — откатываемся целиком (см. GoToLevel).
        if (!Load())
        {
            _trail.RemoveAt(_trail.Count - 1);
            _objectId = wasId;
            _objectName = wasName;
            OnPropertyChanged(nameof(HeaderText));
            UpdatePath();
            return false;
        }

        return true;
    }

    /// <summary>
    /// Построить дерево из данных репозитория: узлы, уровни, сквозные линии и отметки
    /// смены субъекта. Используется и историей объекта, и вложенностью.
    /// Служебные (авто-) узлы показываются ВСЕГДА: настройка «Показывать служебные
    /// операции» относится только к таблицам. Скрывать их в дереве нельзя — при
    /// выброшенных узлах иерархия отображается неверно, а верно её не построить.
    /// </summary>
    public static List<ObjectHistoryNode> BuildTree(ObjectHistoryItem item, bool forward,
        out List<ObjectHistoryNode> rows)
    {
        var roots = new List<ObjectHistoryNode> { ToNode(item) };

        rows = new List<ObjectHistoryNode>();
        foreach (var r in roots)
        {
            Prepare(r, 0, forward);
            Flatten(r, rows);
        }

        AddGuides(rows);
        return roots;
    }

    /// <summary>Перевести данные репозитория в узлы дерева.</summary>
    private static ObjectHistoryNode ToNode(ObjectHistoryItem item)
    {
        var node = new ObjectHistoryNode(
            item.ObjectId, item.Name, item.EditDate, item.OperationNumber,
            item.Composite, item.Complex,
            // ЗНАЧОК «Пл» СЧИТАЕТСЯ ОДНИМ РАСЧЁТОМ НА ВСЮ СИСТЕМУ. Прежде здесь стояло
            // «плановый → 1», то есть всякий плановый объект — даже собственный замысел без
            // контрагента — рисовался значком ОБЯЗАТЕЛЬСТВА, а просрочка не показывалась
            // никогда: код 2 не выставлялся ни разу.
            ComplectRow.PlannedCode(item.Planned, item.Obligation, item.EditDate),
            item.Subject, item.IsChange,
            item.Quantity, item.Mass, item.Sum, item.IsAuto, item.Creation,
            item.Obligation, item.Departed, item.Truncated, item.WorkTime, item.Reserved)
        {
            IsUnknownRow = item.IsUnknownRow
        };

        foreach (var child in item.Children)
        {
            node.Children.Add(ToNode(child));
        }

        return node;
    }

    /// <summary>
    /// Разметить дерево: уровни, соседство, сквозные вертикали. Вынесено наружу, потому
    /// что этим же пользуется дерево вещественного состава: рисование строки (линии,
    /// квадратики, отступы) выверено здесь, и второй копии быть не должно.
    /// </summary>
    public static void LayoutTree(IEnumerable<ObjectHistoryNode> roots, bool forward = false)
    {
        var flat = new List<ObjectHistoryNode>();
        foreach (var root in roots)
        {
            Prepare(root, 0, forward);
            Flatten(root, flat);
        }

        AddGuides(flat);
    }

    /// <summary>Уровни, соседство и признак ярлыка.</summary>
    private static void Prepare(ObjectHistoryNode node, int depth, bool forward)
    {
        node.Depth = depth;
        node.IsForward = forward;

        for (var i = 0; i < node.Children.Count; i++)
        {
            var child = node.Children[i];
            child.IsLastChild = i == node.Children.Count - 1;
            child.Consumer = node;

            // Изменение — тот же объект, остаётся на уровне родителя.
            Prepare(child, child.IsChange ? depth : depth + 1, forward);
        }
    }

    private static void Flatten(ObjectHistoryNode node, List<ObjectHistoryNode> into)
    {
        into.Add(node);
        foreach (var child in node.Children)
        {
            Flatten(child, into);
        }
    }

    /// <summary>
    /// Сквозные вертикали: связь родителя с потомком может перекрываться строками,
    /// вклинившимися между ними, — по ним линию нужно провести насквозь.
    /// </summary>
    private static void AddGuides(List<ObjectHistoryNode> flat)
    {
        var rowOf = new Dictionary<ObjectHistoryNode, int>();
        for (var i = 0; i < flat.Count; i++)
        {
            rowOf[flat[i]] = i;
        }

        foreach (var node in flat)
        {
            if (!rowOf.TryGetValue(node, out var pi))
            {
                continue;
            }

            foreach (var child in node.Children)
            {
                if (!rowOf.TryGetValue(child, out var ci))
                {
                    continue;
                }

                // Изменение связывается по значку родителя, часть — по своему столбцу.
                var x = child.IsChange
                    ? child.Depth * ObjectHistoryNode.Step + ObjectHistoryNode.Step + ObjectHistoryNode.Half
                    : child.Depth * ObjectHistoryNode.Step + ObjectHistoryNode.Half;

                for (var r = pi + 1; r < ci; r++)
                {
                    // Промежуточная строка ТОГО ЖЕ уровня — это сосед по тому же стволу: она
                    // сама рисует свою вертикаль (LineUp+LineDown) на этом же x. Направляющая
                    // легла бы поверх, двумя прямоугольниками в разных контейнерах разметки на
                    // одном x, и ствол выглядел бы толще горизонталей. Пропускаем — линию уже
                    // рисует сама строка. Направляющая нужна лишь там, где строка ГЛУБЖE
                    // (проходит сквозь чужой подствол).
                    if (!child.IsChange && !flat[r].IsChange && flat[r].Depth == child.Depth)
                    {
                        continue;
                    }

                    flat[r].Guides.Add(new System.Windows.Thickness(x, 0, 0, 0));
                }
            }
        }
    }

    /// <summary>
    /// «Показать операцию»: детализация той операции, которой создан ВЫБРАННЫЙ узел
    /// открытого ярлыка (строка одна на все три режима — таблицу, форму и дерево).
    /// </summary>
    [RelayCommand]
    private void ShowOperation()
        => OperationDetailOpener.ShowForObject(_repo, _appState, _dialog, _shell,
            ActiveSide.Selected?.Id);

    [RelayCommand]
    private void Back() => _shell.CloseModal(true);
}
