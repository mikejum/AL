using System.ComponentModel;
using System.Globalization;
using AL.Data;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// Строка ярлыка «Было» окна соединения: исходный объект и берущаяся от него часть
/// (числовые показатели — правятся). Значения хранятся в <see cref="FieldEntry"/>,
/// поэтому одинаково работают и в таблице (столбцы), и в форме («Поле/Значение»).
/// Проверка выполняется при ЛЮБОМ изменении значения (Enter, клик, переход): некорректный
/// ввод (больше исходного, отрицательное, нечисловое, дробное количество, значение в
/// отсутствующей свойстве) передаётся обработчику окна и остаётся для исправления. При первой
/// корректной правке остальные показатели меняются пропорционально (количество — с
/// округлением). Если числа не менять — объект берётся целиком (точные исходные значения).
///
/// ПОКАЗАТЕЛИ — ПО ПЕРЕЧНЮ ИЗМЕРИТЕЛЕЙ (этап 1 «новых измерителей», 26.09.2026): поле, последнее
/// верное значение, «родная» блокировка и сохранённое значение — по одному на измеритель
/// (<see cref="Measures.All"/>); прежние <see cref="QtyField"/>/<see cref="MassField"/>/
/// <see cref="SumField"/> и тройка «взятого» остались свойствами для окон.
/// </summary>
public sealed partial class MergePartRowViewModel : IFieldRow, IMeasureRow, INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private bool _showNegativeSign;
    private readonly bool[] _natRO = new bool[Measures.Count]; // «родная» блокировка полей (для восстановления)

    /// <summary>Показываются ли числа со знаком минуса (плановое удаление → плановое выбытие).</summary>
    public bool ShowNegativeSign => _showNegativeSign;

    // Что было до перехода к плановому выбытию — возвращается, когда момент снова текущий.
    private readonly string[] _saved = Enumerable.Repeat(string.Empty, Measures.Count).ToArray();
    private string _savedName = string.Empty;
    private bool _savedUserEdited, _savedFirstEdit;

    /// <summary>
    /// Показать числа со знаком МИНУС (плановое удаление: время операции больше регистрации →
    /// будет создан отрицательный плановый объект). Работает и в таблице, и в форме.
    ///
    /// ОТРИЦАТЕЛЬНЫЙ ОБЪЕКТ — НОВЫЙ, И ОПИСЫВАЕТ ЕГО ПОЛЬЗОВАТЕЛЬ (решение пользователя,
    /// 18.09.2026): по величине он не обязан равняться положительному (и даже может быть больше —
    /// выбытие замышляют впрок), а название может быть другим. Поэтому в плановом показе числа,
    /// которые у объекта есть, ОТКРЫТЫ (и у единственной штуки тоже), открыто и название; у
    /// составного масса и номинал по-прежнему следуют за количеством. Возврат к текущему моменту
    /// восстанавливает всё, что было до перехода: значения, знак, блокировку, название.
    /// </summary>
    public void SetSignedDisplay(bool negative)
    {
        if (_showNegativeSign == negative)
        {
            return;
        }

        _showNegativeSign = negative;

        _adjusting = true;
        try
        {
            if (negative)
            {
                foreach (var m in Measures.All)
                {
                    _saved[m.Code] = _last[m.Code];
                }

                _savedName = NameField.Value;
                _savedUserEdited = _userEdited;
                _savedFirstEdit = _firstEditDone;
                _firstEditDone = false; // первая правка величины выбытия снова идёт в пропорции

                foreach (var m in Measures.All)
                {
                    _last[m.Code] = ApplySign(_last[m.Code], true);
                }
            }
            else
            {
                foreach (var m in Measures.All)
                {
                    _last[m.Code] = _saved[m.Code];
                }

                _userEdited = _savedUserEdited;
                _firstEditDone = _savedFirstEdit;
                NameField.Value = _savedName;
            }

            foreach (var m in Measures.All)
            {
                Fld(m).Value = _last[m.Code];
            }
        }
        finally
        {
            _adjusting = false;
        }

        if (negative)
        {
            foreach (var m in Measures.All)
            {
                _natRO[m.Code] = Fld(m).IsReadOnly;
                Fld(m).IsReadOnly = IsEmptyOrig(m) || (!m.IsPiece && _cutForbidden);
            }

            NameField.IsReadOnly = false;
        }
        else
        {
            foreach (var m in Measures.All)
            {
                Fld(m).IsReadOnly = _natRO[m.Code];
            }

            NameField.IsReadOnly = !_allowNameEdit;
        }

        RefreshWork();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowNegativeSign)));
    }

    /// <summary>Плановое выбытие фактического объекта: числа — величина нового отрицательного
    /// объекта, а не часть исходного (см. <see cref="SetSignedDisplay"/>).</summary>
    private bool PlannedMode => _showNegativeSign && !NegativeMode;

    private static string ApplySign(string? value, bool negative)
    {
        var t = (value ?? string.Empty).Trim();
        if (t.Length == 0)
        {
            return value ?? string.Empty;
        }

        var isNeg = t.StartsWith("-", StringComparison.Ordinal);
        if (negative && !isNeg)
        {
            return "-" + t;
        }

        if (!negative && isNeg)
        {
            return t.TrimStart('-').Trim();
        }

        return value ?? string.Empty;
    }

    /// <summary>
    /// Поле за ячейкой столбца — общий признак редактируемости (см. <see cref="IFieldRow"/>).
    /// Раньше это же сопоставление было размазано по обработчикам `BeginningEdit`
    /// в каждом окне.
    /// </summary>
    public FieldEntry? FieldForColumn(string? columnHeader) => columnHeader switch
    {
        // «Объект» — заголовок столбца названия в «Удалить».
        "Название" or "Объект" => NameField,
        WorkTimeRule.Column or WorkTimeRule.Short => WorkField,
        Labor.ConsumedShort => ConsumedField,
        Labor.SpentShort => SpentField,
        "Контрагент" => CounterpartyField,
        // Новый интерфейс величин (05.10.2026): «Число» – посредник поля своего измерителя.
        "Число" => UnitNumberField,
        "Ед." or "Единица измерения" or "Ед. измерения" => UnitField, // список единиц – в рамке, как прочие правимые (06.10.2026)
        _ => Measures.ByShortOrField(columnHeader) is { } m ? Fld(m) : null
    };

    private const string MoneyFormat = "0.00";

    private readonly Action? _onChanged;                             // пересчёт сумм «Стало»
    private readonly Action<FieldEntry, Action, string>? _onInvalid; // (поле, откат, сообщение) при неверном вводе
    private bool _adjusting;                              // защита от повторного входа при программной правке
    private bool _firstEditDone;                          // первая правка уже была (дальше — без пропорций)
    private bool _cutForbidden;                           // составной: при изъятии части не режется (см. ForbidCutIfComposite)
    private bool _userEdited;                             // пользователь менял числа (иначе объект берётся целиком)

    private readonly string[] _last = new string[Measures.Count];   // последнее корректное значение (для отката)
    private readonly FieldEntry[] _fields = new FieldEntry[Measures.Count];

    private readonly bool _allowNameEdit;
    private readonly bool _lockNumbers;

    public MergePartRowViewModel(int objectId, string name,
        int? origQty, double? origMass, decimal? origSum, Action? onChanged,
        Action<FieldEntry, Action, string>? onInvalid = null,
        bool allowNameEdit = false, bool allowPartFromSingle = false,
        double? workTime = null, bool withCounterparty = true, bool workByMeasure = false,
        bool showWork = true,
        bool lockNumbers = false,
        IReadOnlyCollection<string>? currencyNames = null,
        bool withPlanned = false, IReferenceRepository? repository = null)
        : this(objectId, name, Amounts.Of(origQty, origMass, origSum), onChanged, onInvalid, allowNameEdit,
            allowPartFromSingle, workTime, withCounterparty, workByMeasure, showWork, lockNumbers, currencyNames,
            withPlanned, repository)
    {
    }

    public MergePartRowViewModel(int objectId, string name,
        Amounts orig, Action? onChanged,
        Action<FieldEntry, Action, string>? onInvalid = null,
        bool allowNameEdit = false, bool allowPartFromSingle = false,
        double? workTime = null, bool withCounterparty = true, bool workByMeasure = false,
        bool showWork = true,
        bool lockNumbers = false,
        IReadOnlyCollection<string>? currencyNames = null,
        bool withPlanned = false, IReferenceRepository? repository = null)
    {
        ConsumedField.IsHidden = repository?.IsFieldHidden(SubjectLink.ObjectsTable, Labor.ConsumedShort) == true;
        SpentField.IsHidden = repository?.IsFieldHidden(SubjectLink.ObjectsTable, Labor.SpentShort) == true;
        _currencyNames = currencyNames;
        ObjectId = objectId;
        Name = name;
        Orig = orig;
        _onChanged = onChanged;
        _onInvalid = onInvalid;
        _allowNameEdit = allowNameEdit;
        _lockNumbers = lockNumbers;

        // ОТРИЦАТЕЛЬНЫЙ плановый объект (плановое выбытие): определяющее тип поле хранит
        // величину со знаком минус. Тогда правка поля — это «сколько выбытия ОТМЕНИТЬ»
        // (тоже минусом, |часть| ≤ |целое|), а не «сколько взять». Проверка и «взятая
        // часть» для такой строки идут по особым правилам (см. ValidateNegative/CancelMagnitude).
        NegativeMode = orig.AnyNegative;

        foreach (var m in Measures.All)
        {
            _last[m.Code] = Format(m, orig[m]);
        }

        // Объект в ЕДИНСТВЕННОМ экземпляре (Количество = 1) обычно берётся только целиком:
        // долей от одной штуки не бывает, поэтому числовые поля недоступны для правки.
        // Исключение — «Передать»/«Обменять» (allowPartFromSingle): часть отделяется по
        // МАССЕ (и сумме), как в «Разрезать»; количество при этом остаётся единицей.
        var wholeByQty = orig.Qty == 1;
        var lockCount = wholeByQty || lockNumbers;
        var lockAmounts = (wholeByQty && !allowPartFromSingle) || lockNumbers;

        // lockNumbers — «числа этой стороны не правятся ВООБЩЕ». Нужен «Одолжить»: сторона
        // «Станет» там означает ВОЗВРАТ тех же объектов, и сколько вернётся, задаётся не тут,
        // а на стороне «Было» — там отделяют часть. Правка чисел возврата означала бы, что
        // вернётся не то, что одолжено (замечено пользователем).

        // Отсутствующую у объекта свойство (исходное пусто/ноль) редактировать нельзя —
        // «часть» от неё взять невозможно. Такие числовые поля делаем только для просмотра.
        // Ярлык поля — «Название», единообразно с «Стало». Название правится, если разрешено
        // (передача/обмен): под новым именем объект уходит контрагенту.
        NameField = new FieldEntry { Name = "Название", Value = name, IsReadOnly = !allowNameEdit };
        foreach (var m in Measures.All)
        {
            _fields[m.Code] = new FieldEntry
            {
                Name = m.Field,
                Value = _last[m.Code],
                IsReadOnly = (m.IsPiece ? lockCount : lockAmounts) || IsEmptyOrig(m)
            };
        }

        // ПОЧЕМУ НЕ ПРАВИТСЯ (просьба пользователя, 05.10.2026) – подсказка запертой ячейки.
        if (wholeByQty && !lockNumbers)
        {
            foreach (var m in Measures.All.Where(m => m.IsPiece || lockAmounts))
            {
                _fields[m.Code].LockTip = SingleTip;
            }
        }

        // «Сч» (Составной) и «Вщ» (Сложный) — только просмотр, значками. Стоят перед
        // названием, как во всех списках объектов.
        CompositeField = new FieldEntry { Name = "Сч", IconKind = "Composite", IconValue = false, IsReadOnly = true };
        ComplexField = new FieldEntry { Name = "Вщ", IconKind = "Complex", IconValue = false, IsReadOnly = true };

        // «Пл» (разряд: фактический / плановый / обязательство / просроченное) — четвёртым,
        // как во всех списках Системы, и ТОЛЬКО ПО ПРОСЬБЕ ОКНА (withPlanned): ставить его всем
        // нельзя — разряд знает не всякое окно, а незаполненный значок рисуется ПУСТЫМ, и
        // плановый объект выглядел бы фактическим (то же правило у SplitPartRowViewModel).
        if (withPlanned)
        {
            PlannedField = new FieldEntry { Name = "Пл", IconKind = "Future", IconValue = 0, IsReadOnly = true };

            // «Рз» — там же, где «Пл» (решение пользователя, 12.09.2026): в ФОРМЕ должно быть
            // то же, что в таблице, иначе окна расходятся (замечено пользователем). Резервирование
            // выключено в «Параметрах системы» – строки нет (17.09.2026).
            if (CurrentObjectsViewModel.ReserveEnabled)
            {
                ReserveField = new FieldEntry
                {
                    Name = ObjectReserve.ShortName, IconKind = "Reserve", IconValue = false, IsReadOnly = true
                };
            }
        }

        // «ТИП» (штучный/весовой/денежный) — первым, как и столбец таблицы. В таблице значок
        // был всегда, а форма о типе молчала (замечено пользователем).
        //
        // ЗНАЧЕНИЕ ПОСТОЯННО, и слежения не заведено: тип считается по ИСХОДНЫМ числам объекта
        // и по его названию, а у этой строки не меняется ни то, ни другое — числа тут задают
        // ВЗЯТУЮ ЧАСТЬ, а название не правится ни в одном окне (allowNameEdit=false везде).
        TypeField = new FieldEntry { Name = "Фт", IconKind = "ObjectType", IconValue = ObjectType, IsReadOnly = true };

        // РАБОЧЕЕ ВРЕМЯ — ТОЛЬКО ПРОСМОТР и только там, где о нём просили (showWork).
        // Правит его «Изменить» и своя операция; здесь оно СЧИТАЕТСЯ.
        //
        // ЗНАЧЕНИЕ ЗАПОМИНАЕМ ВСЕГДА, а показываем по просьбе окна: галочку показа рабочего
        // времени переключают и посреди операции (Shift+Ctrl+W), и тогда строку надо чем-то
        // наполнить. Пустое OrigWork по-прежнему означает «окно о труде не говорит».
        _sourceWork = workTime;
        OrigWork = showWork ? workTime : null;
        _workByMeasure = workByMeasure;
        WorkField = new FieldEntry
        {
            Name = WorkTimeRule.Column,
            Value = showWork ? WorkTimeRule.EditText(workTime) : string.Empty,
            IsReadOnly = true
        };
        _sourceLabor = workTime is double sw ? Labor.Of(sw) : Labor.Zero;
        if (showWork)
        {
            ConsumedField.Value = WorkTimeRule.EditText(_sourceLabor.Consumed);
            SpentField.Value = WorkTimeRule.EditText(_sourceLabor.Spent);
        }

        // «Контрагент» — последним: в «Было» он только для просмотра (см. CounterpartyField).
        FormFields = new System.Collections.ObjectModel.ObservableCollection<FieldEntry>
            { TypeField, CompositeField, ComplexField };
        if (PlannedField is not null)
        {
            FormFields.Add(PlannedField);
        }

        if (ReserveField is not null)
        {
            FormFields.Add(ReserveField);
        }

        FormFields.Add(NameField);
        foreach (var m in Measures.All)
        {
            FormFields.Add(Fld(m));
        }

        // ТРУД – РАСЧЁТНЫЙ (решение пользователя, 16.10.2026): в форме вместо него Пв и Ов.
        if (showWork && workTime is not null)
        {
            FormFields.Add(ConsumedField);
            FormFields.Add(SpentField);
        }

        // «Контрагент» — только там, где он правится (см. SplitPartRowViewModel): у
        // фактического объекта поле пустое и запертое, и строка формы только мешала.
        if (withCounterparty)
        {
            FormFields.Add(CounterpartyField);
        }

        // О, Д, П – по правилу показа (см. MeasureDisplay); окно, подключив строку к своим
        // измерителям (ShownMeasures.Attach), приводит форму к набору всех участников.
        ApplyShownMeasures(m => MeasureDisplay.IsShown(m, new[] { orig }));

        foreach (var m in Measures.All)
        {
            Fld(m).PropertyChanged += OnFieldChanged;
        }
    }

    /// <summary>
    /// Рабочее время объекта ЦЕЛИКОМ; от него считается доля взятой части. ПУСТО ОЗНАЧАЕТ
    /// «окно о труде не говорит»: тогда труд не показывается и в расчёты окна не входит
    /// (см. <see cref="TakenWork"/>). Значение появляется и снова исчезает вместе со строкой —
    /// см. <see cref="ShowWorkRow"/>.
    /// </summary>
    public double? OrigWork { get; private set; }

    /// <summary>Рабочее время исходного объекта, как оно записано в базе, — независимо от
    /// того, показывает его окно сейчас или нет (см. <see cref="ShowWorkRow"/>).</summary>
    private readonly double? _sourceWork;

    /// <summary>
    /// ПО КАКОМУ ПРАВИЛУ ДЕЛИТЬ ТРУД. Правил в Системе два, и они не совпадают:
    ///
    /// • ПО СУММЕ ПОКАЗАТЕЛЕЙ (по умолчанию) — «Собрать/Сплавить», «Удалить», «Передать»,
    ///   «Разложить»: вес части есть сумма всех показателей. Так делит их код записи;
    /// • ПО ИЗМЕРИТЕЛЮ (workByMeasure) — «Изменить»: доля берётся по ОДНОМУ показателю в
    ///   порядке старшинства (порядок перечня измерителей), как считает <c>ModifyObjects</c>.
    ///
    /// Держать одно правило на оба случая нельзя: у объекта с количеством 5 и массой 10,
    /// у которого берут «5 штук и 4 массы», первое даёт 9/15, второе — 5/5. Показать не то
    /// правило значило бы пообещать число, которого база не запишет.
    /// </summary>
    private readonly bool _workByMeasure;

    /// <summary>
    /// СКОЛЬКО ТРУДА УЙДЁТ СО ВЗЯТОЙ ЧАСТЬЮ.
    ///
    /// Взяли объект целиком — весь его труд. Взяли часть — труд делится вместе с вещью
    /// (правило «б») ровно тем же расчётом, каким пишет база
    /// (<see cref="WorkTimeRule.Split"/>): общий код на окно и на хранилище, чтобы
    /// показанное и записанное не могли разойтись.
    ///
    /// ЗАЧЕМ ПОКАЗЫВАТЬ. Пользователь видит в «Было» строку с полным трудом объекта и берёт
    /// от него треть — а труд в столбце не шелохнулся. Выходило, будто в соединение уйдёт
    /// весь труд целого объекта; на деле уходила треть. Столбец должен показывать то, что
    /// произойдёт, а не то, что было.
    /// </summary>
    public double? TakenWork
    {
        get
        {
            if (OrigWork is not { } work)
            {
                return null;
            }

            return TakenShareOf(work);
        }
    }

    /// <summary>Доля величины, уходящая со взятой частью (Рв, Ов – одним расчётом, как в базе).</summary>
    private double TakenShareOf(double work)
    {
        {
            // Плановое выбытие труда не делит: фактический объект остаётся нетронутым.
            if (IsWhole || PlannedMode)
            {
                return work;
            }

            if (_workByMeasure)
            {
                // Доля по СТАРШЕМУ показателю — тот же порядок, что у WorkMeasure в хранилище.
                var share = MeasureShare();
                return WorkTimeRule.Round(work * share) ?? 0d;
            }

            var (taken, rem) = TakenAndRemainder();
            return WorkTimeRule.Split(work, new[] { WorkTimeRule.Weight(taken), WorkTimeRule.Weight(rem) })[0];
        }
    }

    /// <summary>
    /// Взятое и остаток — как их запишет база. У ШТУЧНОГО ОБЪЕКТА КОЛИЧЕСТВО НЕ МЕНЬШЕ ЕДИНИЦЫ:
    /// разрезая штучный «с массой» (составной) по массе, база выдаёт и части, и остатку по одной
    /// штуке. Не повтори мы этого, вес остатка вышел бы нулевым там, где база считает его единицей,
    /// — и показанная доля разошлась бы с записанной. У нештучного количества нет (с 26.09.2026),
    /// и условие для них не срабатывает.
    /// </summary>
    private (Amounts Taken, Amounts Remainder) TakenAndRemainder()
    {
        var taken = Taken;
        var rem = Orig.Minus(taken);
        if (rem.AnyPositive && Orig.Value(Measures.Qty) > 0m)
        {
            taken = taken.With(Measures.Qty, Math.Max(1m, taken.Value(Measures.Qty)));
            rem = rem.With(Measures.Qty, Math.Max(1m, rem.Value(Measures.Qty)));
        }

        return (taken, rem);
    }

    /// <summary>
    /// Доля взятого по ИЗМЕРИТЕЛЮ: первый непустой в порядке перечня (количество → масса → номинал).
    ///
    /// СЧИТАЕТСЯ ОТ ПАРЫ «ЧАСТЬ + ОСТАТОК», а не от исходного числа, и ПОСЛЕ того же подъёма
    /// количества до единицы, что делает хранилище у штучного. Разница не умозрительная: у
    /// составного «5 штук, масса 10» при правке одной массы остаток по количеству выходит нулевым,
    /// база поднимает его до единицы и делит 5/6, а деление на исходные 5/5 обещало бы весь труд.
    /// </summary>
    private double MeasureShare()
    {
        var (taken, rem) = TakenAndRemainder();
        foreach (var m in Measures.All)
        {
            var total = taken.Value(m) + rem.Value(m);
            if (total != 0m)
            {
                return (double)(taken.Value(m) / total);
            }
        }

        return 1d;
    }

    /// <summary>
    /// ПОКАЗ РАБОЧЕГО ВРЕМЕНИ ПЕРЕКЛЮЧИЛИ, ПОКА ОКНО ОТКРЫТО (Shift+Ctrl+W). Строка «Рв»
    /// появляется в форме и исчезает из неё; вместе с нею появляется и пропадает само
    /// значение <see cref="OrigWork"/> — то есть окно ведёт себя РОВНО так, как если бы его
    /// открыли при нынешнем состоянии галочки. Прочие значения строки не трогаются.
    /// </summary>
    public void ShowWorkRow(bool show)
    {
        ShowWorkRowCore(show);
    }

    private void ShowWorkRowCore(bool show)
    {
        var at = FormFields.IndexOf(ConsumedField);
        if (show == (at >= 0))
        {
            return;
        }

        if (!show)
        {
            FormFields.Remove(ConsumedField);
            FormFields.Remove(SpentField);
            OrigWork = null;
            WorkField.Value = ConsumedField.Value = SpentField.Value = string.Empty;
            return;
        }

        OrigWork = _sourceWork ?? 0d;
        RefreshWork();

        // После последнего числового поля.
        var afterLast = ShownMeasures.LastMeasureIndex(FormFields, Fld);
        var insertAt = afterLast < 0 ? FormFields.Count : afterLast + 1;
        FormFields.Insert(insertAt, ConsumedField);
        FormFields.Insert(insertAt + 1, SpentField);
    }

    /// <summary>
    /// Пересчитать показанное рабочее время под текущую взятую часть. Зовётся вместе с
    /// пересчётом «Стало» — на каждое изменение чисел строки.
    /// </summary>
    public void RefreshWork()
    {
        if (OrigWork is null)
        {
            return;
        }

        WorkField.Value = WorkTimeRule.EditText(TakenWork);
        ConsumedField.Value = WorkTimeRule.EditText(TakenShareOf(_sourceLabor.Consumed));
        SpentField.Value = WorkTimeRule.EditText(TakenShareOf(_sourceLabor.Spent));
    }

    private Labor _sourceLabor;

    /// <summary>Пв и Ов взятой части (окно о труде не говорит – ноль).</summary>
    public Labor TakenLabor => OrigWork is null ? Labor.Zero : new(TakenShareOf(_sourceLabor.Consumed), TakenShareOf(_sourceLabor.Spent));

    /// <summary>
    /// НАКОПИТЕЛИ ТРУДА ОБЪЕКТА (Пв, Ов; решение пользователя, 16.10.2026): строка показывает их долю во взятой части вместо Труда.
    /// Не задано – из Труда как воздействие.
    /// </summary>
    public Labor SourceLabor
    {
        get => _sourceLabor;
        set
        {
            _sourceLabor = value;
            RefreshWork();
        }
    }

    /// <summary>«Потребленное время» (Пв) взятой части – просмотр.</summary>
    public FieldEntry ConsumedField { get; } = new() { Name = Labor.ConsumedShort, IsReadOnly = true };

    /// <summary>«Отработанное время» (Ов) взятой части – просмотр.</summary>
    public FieldEntry SpentField { get; } = new() { Name = Labor.SpentShort, IsReadOnly = true };

    public int ObjectId { get; }
    public string Name { get; }

    /// <summary>Исходные величины объекта по всем измерителям (пусто — показателя нет).</summary>
    public Amounts Orig { get; }

    public int? OrigQty => Orig.Qty;

    /// <summary>
    /// Строка — ОТРИЦАТЕЛЬНЫЙ плановый объект (плановое выбытие): определяющее тип поле
    /// показано со знаком минус, и «часть» означает, сколько выбытия отменить (см.
    /// <see cref="CancelMagnitude"/>). Проверяется по <see cref="ValidateNegative"/>.
    /// </summary>
    public bool NegativeMode { get; }
    public bool Actualizing { get; set; }
    public Action<FieldEntry>? ValidNumber { get; set; }

    /// <summary>Определяющий измеритель отрицательной строки — первый показатель меньше нуля (в порядке перечня).</summary>
    private Measure? NegativeMeasure => Measures.All.FirstOrDefault(m => Orig.Value(m) < 0m);

    /// <summary>
    /// Отменяемая величина планового выбытия (МОДУЛЬ определяющего поля): при частичной
    /// отмене — введённая пользователем, по умолчанию (не правили) — полная величина.
    /// Для обычной (не отрицательной) строки — 0.
    /// </summary>
    public decimal CancelMagnitude
    {
        get
        {
            if (!NegativeMode || NegativeMeasure is not { } m)
            {
                return 0m;
            }

            if (!TryParse(Fld(m).Value, out var v))
            {
                return 0m;
            }

            var origMag = Math.Abs(Orig.Value(m));

            // До хранимой точности — иначе гасимая доля и остаток обязательства округлятся
            // порознь и разойдутся с исходной величиной (см. TakenMass).
            return m.Round(Math.Min((decimal)Math.Abs(v), origMag));
        }
    }

    /// <summary>
    /// Тип объекта для значка столбца «Тип» — код измерителя: 0 — штучный (есть количество),
    /// 1 — весовой (есть масса), 2 — денежный (есть номинал). Берётся из типизированных
    /// исходных значений (пусто/null — ноль).
    ///
    /// ПО ВЕЛИЧИНЕ, А НЕ ПО ЗНАКУ: у ОТРИЦАТЕЛЬНОГО объекта (планового выбытия, обязательства)
    /// определяющее поле хранится с минусом, и проверка «&gt; 0» не находила ни одного
    /// заполненного — денежное обязательство показывалось штучным. Тем же исправлены
    /// SplitPartRowViewModel.ObjectType и отбор в CurrentObjectsViewModel.
    ///
    /// ВАЛЮТА ПЕРЕКРЫВАЕТ ЧИСЛА: название из допсправочника валют само означает «денежный»
    /// (так же считают списки объектов и справочник объектов).
    /// </summary>
    public int ObjectType => AL.Services.AbstractNames.TypeCode(ObjectMeasure.Code, Name);

    /// <summary>Измеритель объекта (см. <see cref="ObjectType"/>); пустая строка — количество.</summary>
    public Measure ObjectMeasure
        => ObjectNumericRule.IsCurrencyName(_currencyNames, Name)
            ? Measures.Sum
            : Orig.Abs().FirstNonZero() ?? Measures.Qty;

    // Поля-значения (правятся). В таблице — по столбцу на каждое; в форме — все строками.
    /// <summary>«Контрагент» исходного объекта — для показа в «Было» (правки здесь нет).</summary>
    public FieldEntry CounterpartyField { get; } = new() { Name = "Контрагент", IsReadOnly = true, IsObjectLevel = true };

    public FieldEntry NameField { get; }

    /// <summary>Названия из допсправочника валют — их передаёт окно (один запрос на окно).
    /// null — окно о валютах не спрашивало.</summary>
    private readonly IReadOnlyCollection<string>? _currencyNames;

    /// <summary>Значок «Тип» (штучный/весовой/денежный) для режима «Форма» — только просмотр.</summary>
    public FieldEntry TypeField { get; }

    /// <summary>Значок «Сч» (Составной) — только просмотр.</summary>
    public FieldEntry CompositeField { get; }

    /// <summary>Значок «Вщ» (Сложный) — только просмотр.</summary>
    public FieldEntry ComplexField { get; }

    /// <summary>Составной ли объект (для значка «Сч» в таблице).</summary>
    public bool Composite { get; private set; }

    /// <summary>Сложный ли объект (для значка «Вщ» в таблице).</summary>
    public bool Complex { get; private set; }

    /// <summary>Задать признаки вложенности и вещественного состава.</summary>
    public void SetFlags(bool composite, bool complex)
    {
        Composite = composite;
        Complex = complex;
        CompositeField.IconValue = composite;
        ComplexField.IconValue = complex;
    }

    /// <summary>Подсказки запертых величин (просьба пользователя, 05.10.2026).</summary>
    public const string SingleTip =
        "Объект в одном экземпляре берётся только целиком. Часть можно получить через «Разрезать».";

    public const string CompositeSingleTip =
        "Составной объект в одном экземпляре берётся только целиком. Часть можно получить через «Разрезать» или «Разобрать».";

    public const string CompositeHeapTip =
        "У составного объекта часть берётся только целыми штуками – масса и прочие величины уходят в той же доле.";

    /// <summary>
    /// СОСТАВНОЙ ОБЪЕКТ ПРИ ИЗЪЯТИИ ЧАСТИ НЕ РЕЖЕТСЯ (решение пользователя, 11.09.2026).
    ///
    /// У кучи одинаковых составных объектов часть изымается ПО КОЛИЧЕСТВУ — это деление кучи,
    /// каждая штука остаётся собой. А часть массы или номинала (и любая часть единственной штуки)
    /// — это авто-разрезание, которое у составного теряет структуру. Поэтому у составного:
    /// • сопутствующие показатели («Масса», «Номинал» …) заперты насовсем — они следуют за
    ///   количеством в той же доле (пересчитываются при КАЖДОЙ правке количества, а не только при первой);
    /// • «Количество» правится, только если штук больше одной.
    /// Запертое остаётся запертым и после снятия знака «минус» (запомненное «родное» состояние
    /// тоже «только чтение»).
    ///
    /// ОТДЕЛЬНЫЙ ВЫЗОВ, А НЕ ЧАСТЬ <see cref="SetFlags"/>: та же строка служит и результатом
    /// («Станет» в «Изменить»), и там величины составного обязаны оставаться правимыми. Зовут
    /// его только окна, строящие строки «Было». Признаки к этому времени уже заданы.
    /// </summary>
    public void ForbidCutIfComposite()
    {
        if (!Composite)
        {
            return;
        }

        _cutForbidden = true;

        foreach (var m in Measures.All.Where(m => !m.IsPiece))
        {
            Fld(m).IsReadOnly = true;
            _natRO[m.Code] = true;
            Fld(m).LockTip = OrigQty is > 1 ? CompositeHeapTip : CompositeSingleTip;
        }

        if (OrigQty is not > 1)
        {
            QtyField.IsReadOnly = true;
            _natRO[Measures.Qty.Code] = true;
            QtyField.LockTip = CompositeSingleTip;
        }
    }

    public FieldEntry QtyField => Fld(Measures.Qty);
    public FieldEntry MassField => Fld(Measures.Mass);
    public FieldEntry SumField => Fld(Measures.Sum);
    // Новые измерители (этап 3, 27.09.2026) — те же поля перечня, для привязок разметки.
    public FieldEntry VolumeField => Fld(Measures.Volume);
    public FieldEntry LengthField => Fld(Measures.Length);
    public FieldEntry AreaField => Fld(Measures.Area);

    /// <summary>Поле показателя по измерителю.</summary>
    public FieldEntry FieldOf(Measure m) => Fld(m);

    /// <summary>Строки формы – по показываемым измерителям окна (см. ShownMeasures).</summary>
    public void ApplyShownMeasures(Func<Measure, bool> shown) => ShownMeasures.Sync(FormFields, Fld, shown);

    /// <summary>Значок «Пл» (разряд) для формы — присутствует только при withPlanned.</summary>
    public FieldEntry? PlannedField { get; }

    /// <summary>
    /// ЗАРЕЗЕРВИРОВАН ЛИ ОБЪЕКТ (решение пользователя, 12.09.2026): по нему в таблице окна
    /// рисуется значок «Рз» — звёздочка. Значение ставит окно из сведений об объекте
    /// (<c>MergeObjectInfo.Reserved</c>); у строк-результатов, которых ещё нет в базе, — «нет».
    ///
    /// УВЕДОМЛЯЕТ ОБ ИЗМЕНЕНИИ: окно правит признак на ходу — выбрали будущий момент операции,
    /// и объект БУДЕТ отложен (плановая передача, плановое удаление), значок обязан сказать
    /// об этом сразу (замечено пользователем).
    /// </summary>
    public bool Reserved
    {
        get => _reserved;
        set
        {
            if (_reserved != value)
            {
                _reserved = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Reserved)));
            }

            // Строка формы и столбец таблицы показывают ОДНО И ТО ЖЕ: держать их порознь
            // значило бы однажды забыть про один из двух (то же правило у «Пл»).
            if (ReserveField is not null)
            {
                ReserveField.IconValue = value;
            }
        }
    }

    /// <summary>Значок «Рз» для формы — присутствует там же, где «Пл» (по просьбе окна).</summary>
    public FieldEntry? ReserveField { get; }

    private bool _reserved;

    /// <summary>
    /// Резерв, каким он ЗАПИСАН В БАЗЕ. Показанный признак окно меняет по моменту операции, а
    /// этот остаётся исходным: по нему признак возвращается, когда момент снова стал текущим.
    /// </summary>
    public bool ReservedInBase { get; set; }

    /// <summary>
    /// Разряд объекта для значка «Пл»: 0 — фактический, 1/2 — ОБЯЗАТЕЛЬСТВО в срок/просроченное,
    /// 3/4 — плановый без контрагента в срок/просроченный. Те же коды, что во всех списках
    /// (см. <c>ComplectRow.PlannedCode</c>). Значение ставит окно; по умолчанию фактический.
    ///
    /// Присваивание тянет за собой и строку формы: столбец таблицы читает это свойство прямо,
    /// а форме нужен FieldEntry — держать их порознь значило бы однажды забыть про один из двух.
    /// </summary>
    public int PlannedStatus
    {
        get => _plannedStatus;
        set
        {
            _plannedStatus = value;
            if (PlannedField is not null)
            {
                PlannedField.IconValue = value;
            }
        }
    }

    private int _plannedStatus;

    /// <summary>Рабочее время исходного объекта — только просмотр (см. конструктор).</summary>
    public FieldEntry WorkField { get; } = new()
        { Name = WorkTimeRule.Column, IsReadOnly = true };

    /// <summary>
    /// Строки формы «Поле/Значение»: четыре значка объекта (Тип, Сч, Вщ и — по просьбе окна —
    /// Пл), затем Название, [свойства справочника], числовые показатели по перечню измерителей и «Рв».
    ///
    /// НАБЛЮДАЕМЫЙ СПИСОК: строка «Рв» появляется и исчезает, пока окно открыто (галочка показа
    /// рабочего времени, Shift+Ctrl+W).
    /// </summary>
    public System.Collections.ObjectModel.ObservableCollection<FieldEntry> FormFields { get; }

    /// <summary>
    /// Пользовательские свойства объекта из справочника (только просмотр). Показываются
    /// в форме отдельными строками и в таблице отдельными столбцами (привязка по индексатору).
    /// </summary>
    public IReadOnlyList<FieldEntry> CatalogProps { get; private set; } = new List<FieldEntry>();

    /// <summary>
    /// Задать свойства объекта из справочника: они вставляются в форму после «Названия»
    /// (перед числами) и становятся доступны столбцам таблицы через индексатор.
    /// </summary>
    public void SetCatalogProps(IReadOnlyList<FieldEntry> props)
    {
        CatalogProps = props;
        var insertAt = FormFields.IndexOf(NameField) + 1;
        for (var i = 0; i < props.Count; i++)
        {
            FormFields.Insert(insertAt + i, props[i]);
        }
    }

    /// <summary>
    /// Значение свойства по имени столбца — для привязки столбцов таблицы «Было» («[Город]», MergeOperationView).
    /// ⚠️ Ссылок из кода нет – только пути привязок (не удалять).
    /// </summary>
    public string? this[string column]
    {
        get
        {
            foreach (var p in CatalogProps)
            {
                if (string.Equals(p.Name, column, StringComparison.OrdinalIgnoreCase))
                {
                    return p.Value;
                }
            }

            return null;
        }
    }

    private void OnFieldChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FieldEntry.Value))
        {
            return;
        }

        foreach (var m in Measures.All)
        {
            if (ReferenceEquals(sender, Fld(m)))
            {
                OnEdited(m);
                return;
            }
        }
    }

    private void OnEdited(Measure f)
    {
        if (_adjusting)
        {
            return;
        }

        var text = Fld(f).Value;
        var error = Validate(f, text);
        if (error is not null)
        {
            // Некорректно: родитель указывает на поле после фиксации правки ячейки.
            _onInvalid?.Invoke(Fld(f), () => RevertField(f), error);
            return;
        }

        ValidNumber?.Invoke(Fld(f));
        if (PlannedMode)
        {
            OnPlannedEdited(f, text);
            return;
        }

        SetLast(f, text);
        _userEdited = true;

        // Пропорциональный пересчёт остальных показателей — только при первой правке.
        // У составного — при КАЖДОЙ правке количества: сопутствующие показатели заперты и обязаны идти в доле.
        if ((!_firstEditDone || (_cutForbidden && f.IsPiece)) && !IsEmptyOrig(f) && TryParse(text, out var v) && v > 0)
        {
            var orig = OrigOf(f);
            if (orig > 0)
            {
                _firstEditDone = true;
                ScaleOthers(f, v / orig);
            }
        }

        // РАБОЧЕЕ ВРЕМЯ СЛЕДУЕТ ЗА ВЗЯТОЙ ЧАСТЬЮ — пересчитываем ЗДЕСЬ, а не у родителя:
        // строкой пользуется полдюжины окон, и правило должно быть одно на всех.
        RefreshWork();

        _onChanged?.Invoke();
    }

    /// <summary>
    /// Правка величины планового выбытия: вписанное показывается минусом (минус можно и не
    /// набирать), первая правка ведёт остальные показатели в той же доле — без потолка
    /// исходного: выбытие вправе превышать наличие. У составного сопутствующие показатели следуют за
    /// количеством при каждой правке.
    /// </summary>
    private void OnPlannedEdited(Measure f, string text)
    {
        var signed = ApplySign(text, true);
        _adjusting = true;
        try
        {
            Fld(f).Value = signed;
        }
        finally
        {
            _adjusting = false;
        }

        SetLast(f, signed);
        _userEdited = true;

        if ((!_firstEditDone || (_cutForbidden && f.IsPiece)) && !IsEmptyOrig(f)
            && TryParse(signed, out var v) && v != 0)
        {
            var orig = OrigOf(f);
            if (orig > 0)
            {
                _firstEditDone = true;
                ScalePlanned(f, Math.Abs(v) / orig);
            }
        }

        RefreshWork();
        _onChanged?.Invoke();
    }

    private void ScalePlanned(Measure edited, double ratio)
    {
        _adjusting = true;
        try
        {
            foreach (var m in Measures.All)
            {
                if (m == edited || Orig.Value(m) <= 0m)
                {
                    continue;
                }

                // Целое (количество) — не меньше единицы; дробное — не меньше хранимой доли.
                var scaled = m.Round(Orig.Value(m) * (decimal)ratio);
                var value = Math.Max(m.Epsilon, scaled);
                _last[m.Code] = "-" + Format(m, value);
                Fld(m).Value = _last[m.Code];
            }
        }
        finally
        {
            _adjusting = false;
        }
    }

    private void RevertField(Measure f)
    {
        _adjusting = true;
        try
        {
            Fld(f).Value = Last(f);
        }
        finally
        {
            _adjusting = false;
        }
    }

    private void ScaleOthers(Measure edited, double ratio)
    {
        _adjusting = true;
        try
        {
            foreach (var m in Measures.All)
            {
                if (m == edited || Orig.Value(m) <= 0m)
                {
                    continue;
                }

                var orig = Orig.Value(m);
                decimal value;
                if (m.IsInteger)
                {
                    // Количество целочисленно и строго больше нуля: при малой доле
                    // округление вниз дало бы 0, а нулевого количества не бывает.
                    var q = m.Round(orig * (decimal)ratio);
                    value = Clamp(Math.Max(1m, q), orig);
                }
                else if (m.IsMoney)
                {
                    value = m.Round(Clamp(orig * (decimal)ratio, orig));
                    if (value <= 0m)
                    {
                        value = Math.Min(m.Epsilon, orig); // сумма строго больше нуля
                    }
                }
                else
                {
                    value = m.Round(Clamp(orig * (decimal)ratio, orig));

                    // Масса хранится с четырьмя знаками: у совсем малых величин доля части
                    // округляется до нуля, и поделить её, не нарушив правил, нельзя.
                    if (value <= 0m)
                    {
                        _onInvalid?.Invoke(Fld(m), () => { }, TooSmallMessage(m));
                    }
                }

                _last[m.Code] = Format(m, value);
                Fld(m).Value = _last[m.Code];
            }
        }
        finally
        {
            _adjusting = false;
        }
    }

    /// <summary>Сообщение о ничтожной величине: у массы — прежний текст, у прочих — с именем показателя.</summary>
    private static string TooSmallMessage(Measure m)
        => m == Measures.Mass
            ? "Объект обладает слишком маленькой массой для разрезания, поэтому ей присваивается значение 0."
            : $"Объект обладает слишком маленькой величиной «{m.Field}» для разрезания, поэтому ей присваивается значение 0.";

    /// <summary>Проверить значение поля. Возвращает сообщение об ошибке или null.</summary>
    private string? Validate(Measure f, string? text)
    {
        var t = (text ?? string.Empty).Trim();

        // Отрицательный плановый объект: своя проверка (значение отрицательное, |v| ≤ |orig|).
        if (NegativeMode)
        {
            return ValidateNegative(f, t);
        }

        if (PlannedMode)
        {
            return ValidatePlanned(f, t);
        }

        // Свойства, которой у объекта нет (исходное пусто/ноль): пусто и 0 допустимы,
        // ненулевое — нельзя.
        if (IsEmptyOrig(f))
        {
            return IsBlankOrZero(t)
                ? null
                : $"У объекта нет свойства «{Label(f)}» – её нельзя задавать.";
        }

        if (string.IsNullOrWhiteSpace(t))
        {
            // Количество обязательно: части с нулевым количеством не бывает.
            // Сумма может остаться пустой — это ноль; масса тоже (правило «>= 0»).
            return f.IsPiece
                ? NumericField.NotZeroMessage
                : null;
        }

        if (!TryParse(t, out var v))
        {
            // Текст сообщения о формате — общий для всех окон (тест пользователя № 17, 14.09.2026).
            return ObjectNumericRule.FormatMessage(Label(f));
        }

        if (v < 0)
        {
            return OperationInputFeedback.Positive;
        }

        if (v > OrigOf(f) + 1e-9)
        {
            return OperationInputFeedback.ExceedsOriginal;
        }

        if (f.IsInteger && Math.Abs(v - Math.Round(v)) > 1e-9)
        {
            return NumericField.IntegerMessage;
        }

        // Форматы: количество строго больше нуля и целочисленно; сумма и масса —
        // от нуля (пустая ячейка означает ноль).
        if (f.IsPiece && v <= 0)
        {
            return NumericField.GreaterThanZeroMessage;
        }

        return null;
    }

    /// <summary>
    /// Проверка поля отрицательного планового объекта (плановое выбытие). Определяющее тип
    /// поле показано минусом и означает, сколько выбытия отменить: значение должно быть
    /// отрицательным (или пустым — «отменить всё»), по модулю не больше исходного; количество
    /// целочисленно. Прочие поля (не определяющие тип) остаются пустыми.
    /// </summary>
    private string? ValidateNegative(Measure f, string t)
    {
        var orig = OrigOf(f); // < 0 у определяющего тип поля, иначе 0

        // Не определяющее тип поле: у объекта его нет — оставляем пустым/нулём.
        if (orig >= 0)
        {
            return IsBlankOrZero(t)
                ? null
                : $"У объекта нет свойства «{Label(f)}» – её нельзя задавать.";
        }

        // Пусто — величину поля не трогаем: считаем «отменить всё» (по умолчанию так и есть).
        if (string.IsNullOrWhiteSpace(t))
        {
            return null;
        }

        if (!TryParse(t, out var v))
        {
            // Текст сообщения о формате — общий для всех окон (тест пользователя № 17, 14.09.2026).
            return ObjectNumericRule.FormatMessage(Label(f));
        }

        if (v > 0 || (Actualizing && v == 0))
        {
            return OperationInputFeedback.Negative;
        }

        if (Math.Abs(v) > Math.Abs(orig) + 1e-9)
        {
            return OperationInputFeedback.ExceedsOriginal;
        }

        if (f.IsInteger && Math.Abs(v - Math.Round(v)) > 1e-9)
        {
            return NumericField.IntegerMessage;
        }

        if (f.IsPiece && v == 0)
        {
            return NumericField.NotZeroMessage;
        }

        return null;
    }

    /// <summary>
    /// Проверка величины планового выбытия фактического объекта (см. <see cref="SetSignedDisplay"/>):
    /// число по модулю, без потолка исходного; определяющее тип поле не пусто и не ноль,
    /// количество целое.
    /// </summary>
    private string? ValidatePlanned(Measure f, string t)
    {
        if (IsEmptyOrig(f))
        {
            return IsBlankOrZero(t)
                ? null
                : $"У объекта нет свойства «{Label(f)}» – её нельзя задавать.";
        }

        var defining = ObjectMeasure;
        if (string.IsNullOrWhiteSpace(t))
        {
            return f.IsPiece || f == defining
                ? NumericField.EmptyMessage
                : null;
        }

        if (!TryParse(t, out var v))
        {
            return ObjectNumericRule.FormatMessage(Label(f));
        }

        if (v >= 0)
        {
            return OperationInputFeedback.Negative;
        }

        if (f.IsInteger && Math.Abs(v - Math.Round(v)) > 1e-9)
        {
            return NumericField.IntegerMessage;
        }

        if (!f.IsInteger && !f.IsMoney && v != 0 && f.Round((decimal)Math.Abs(v)) == 0m)
        {
            return NumericField.RoundingMessage;
        }

        return null;
    }

    /// <summary>
    /// Проверить текущие значения всех числовых полей строки (для «ОК» и перехода на «Стало»).
    /// Возвращает сообщение об ошибке или null, если всё допустимо.
    /// </summary>
    public string? ValidateCurrent()
    {
        foreach (var m in Measures.All)
        {
            if (Validate(m, Fld(m).Value) is { } error)
            {
                return error;
            }
        }

        return null;
    }

    /// <summary>
    /// ВЗЯТАЯ ЧАСТЬ по всем измерителям (null — у объекта нет показателя). ОКРУГЛЯЕТСЯ ДО ХРАНИМОЙ
    /// ТОЧНОСТИ (как база). Иначе часть и остаток округлялись бы ПОРОЗНЬ и уже не сходились с
    /// целым: от массы 1,0000 «взять 0,00005» давало часть 0,0001 и остаток 1,0000 — 0,0001 из
    /// воздуха. Округление здесь, в одном месте, закрывает все окна, которые этой строкой пользуются.
    /// </summary>
    public Amounts Taken
    {
        get
        {
            var a = Amounts.Empty;
            foreach (var m in Measures.All)
            {
                a = a.With(m, TakenOf(m));
            }

            return a;
        }
    }

    /// <summary>Взятое по измерителю (null — у объекта нет показателя).</summary>
    public decimal? TakenOf(Measure m)
    {
        if (Orig[m] is not { } orig)
        {
            return null;
        }

        if (!TryParse(Fld(m).Value, out var v))
        {
            return 0m;
        }

        var clamped = Clamp(Unsigned(v), Ceiling((double)orig));
        return m.Round((decimal)clamped);
    }

    /// <summary>Взятое количество (null — у объекта нет количества).</summary>
    public int? TakenQty => Taken.Qty;

    // Потолок «взятого»: у части — исходное, у планового выбытия его нет (см. SetSignedDisplay).
    private double Ceiling(double orig) => PlannedMode ? double.MaxValue : orig;

    /// <summary>
    /// ПЛАНОВОЕ УДАЛЕНИЕ ПОКАЗАНО МИНУСОМ (см. SetSignedDisplay) — знак показа, а не величина: взятая
    /// часть считается по МОДУЛЮ. Иначе при будущей дате «−3» обрезалось до нуля, и окно требовало
    /// «хотя бы один показатель больше нуля» вместо того, чтобы записать плановое выбытие
    /// (замечено пользователем, 11.09.2026).
    /// </summary>
    private double Unsigned(double v) => _showNegativeSign && !NegativeMode ? Math.Abs(v) : v;

    /// <summary>Взятая сумма (null — у объекта нет суммы); см. <see cref="Taken"/>.</summary>
    public decimal? TakenSum => Taken.Sum;

    /// <summary>
    /// Новое название объекта, если пользователь его изменил (передача/обмен). null —
    /// название оставлено прежним: объект уходит под своим именем.
    /// </summary>
    public string? NewName
    {
        get
        {
            // Плановое выбытие в «Удалить» тоже вправе назвать объект иначе (см. SetSignedDisplay).
            if (!_allowNameEdit && !PlannedMode)
            {
                return null;
            }

            var edited = (NameField.Value ?? string.Empty).Trim();
            return edited.Length == 0 || string.Equals(edited, Name.Trim(), StringComparison.Ordinal)
                ? null
                : edited;
        }
    }

    /// <summary>
    /// Проверка названия для «ОК»: если правка разрешена, пустым его оставлять нельзя.
    /// Возвращает сообщение об ошибке или null.
    /// </summary>
    public string? ValidateName()
        => (_allowNameEdit || PlannedMode) && (NameField.Value ?? string.Empty).Trim().Length == 0
            ? "Название не может быть пустым."
            : null;

    /// <summary>
    /// Объект берётся целиком: пользователь не менял числа (тогда используются точные
    /// исходные значения — суммы частей в точности равны исходным) либо изменённые
    /// значения совпали с исходными.
    /// </summary>
    public bool IsWhole
    {
        get
        {
            if (!_userEdited)
            {
                return true;
            }

            var taken = Taken;
            return Measures.All.All(m => Math.Abs(taken.Value(m) - Orig.Value(m)) < 0.000000001m);
        }
    }

    /// <summary>Есть ли правимое число (с него окно действия начинает ввод – ярлык «Было»; запрос пользователя, 08.10.2026).</summary>
    public bool HasEditableNumber => Measures.All.Any(m => !Fld(m).IsReadOnly);

    /// <summary>Есть ли что брать (хотя бы один показатель больше нуля).</summary>
    public bool HasAnyPositive => Taken.AnyPositive;

    /// <summary>Значение считается «нет значения»: пусто или числовой ноль.</summary>
    private static bool IsBlankOrZero(string? s)
        => string.IsNullOrWhiteSpace(s) || (TryParse(s, out var v) && v == 0);

    private bool IsEmptyOrig(Measure f) => Orig.Value(f) == 0m;

    private FieldEntry Fld(Measure f) => _fields[f.Code];

    private string Last(Measure f) => _last[f.Code];

    private void SetLast(Measure f, string v) => _last[f.Code] = v;

    private double OrigOf(Measure f) => (double)Orig.Value(f);


    private static string Label(Measure f) => f.Field;

    private static double Clamp(double v, double max) => v < 0 ? 0 : (v > max ? max : v);
    private static decimal Clamp(decimal v, decimal max) => v < 0m ? 0m : (v > max ? max : v);

    private static bool TryParse(string? s, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(s))
        {
            return false;
        }

        s = s.Trim().Replace(',', '.');
        return double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>
    /// ПОКАЗАТЬ ТУ ЖЕ ЧАСТЬ, ЧТО ВЗЯТА НА ДРУГОЙ СТОРОНЕ — для запертой строки «Станет» в
    /// «Одолжить»: сколько одолжено, столько и вернётся, и цифры обязаны совпадать.
    ///
    /// Прежде «Станет» показывал ИСХОДНУЮ величину: отделив 0,3 кг из 0,5, пользователь видел
    /// в возврате прежние 0,5 (замечено пользователем). В базу при этом шло верное, но верить
    /// глазам было нельзя, а это хуже прямой ошибки.
    ///
    /// ПРАВКОЙ ЭТО НЕ СЧИТАЕТСЯ: строка запертая, человек её не трогал, — поэтому признак
    /// «правил пользователь» не поднимается, и объект по-прежнему берётся целиком.
    /// </summary>
    public void ShowSamePartAs(MergePartRowViewModel source)
    {
        _adjusting = true;
        try
        {
            var taken = source.Taken;
            foreach (var m in Measures.All)
            {
                _last[m.Code] = Format(m, taken[m]);
                Fld(m).Value = _last[m.Code];
            }
        }
        finally
        {
            _adjusting = false;
        }

        RefreshWork();
    }

    /// <summary>
    /// Показ величины по измерителю: пусто/ноль — пустая строка; целое — как есть; денежное —
    /// два знака («0.00»); прочее — до хранимой точности без хвостовых нулей.
    /// </summary>
    public static string Format(Measure m, decimal? v)
    {
        if (v is null || v.Value == 0m)
        {
            return string.Empty;
        }

        if (m.IsInteger)
        {
            return decimal.ToInt32(m.Round(v.Value)).ToString(CultureInfo.CurrentCulture);
        }

        return m.IsMoney
            ? v.Value.ToString(MoneyFormat, CultureInfo.CurrentCulture)
            : Math.Round((double)v.Value, m.Decimals).ToString(CultureInfo.CurrentCulture);
    }
}
