using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using AL.Services;

namespace AL.ViewModels;

/// <summary>
/// Строка ярлыка «Было» окна соединения: исходный объект и берущаяся от него часть
/// (количество/масса/сумма — правятся). Значения хранятся в <see cref="FieldEntry"/>,
/// поэтому одинаково работают и в таблице (столбцы), и в форме («Поле/Значение»).
/// Проверка выполняется при ЛЮБОМ изменении значения (Enter, клик, переход): некорректный
/// ввод (больше исходного, отрицательное, нечисловое, дробное количество, значение в
/// отсутствующей свойстве) откатывается к прежнему значению с сообщением. При первой
/// корректной правке остальные показатели меняются пропорционально (количество — с
/// округлением). Если числа не менять — объект берётся целиком (точные исходные значения).
/// </summary>
public sealed class MergePartRowViewModel : IFieldRow, INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private bool _showNegativeSign;
    private bool _natQtyRO, _natMassRO, _natSumRO; // «родная» блокировка полей (для восстановления)

    /// <summary>Показываются ли числа со знаком минуса (плановое удаление → плановое выбытие).</summary>
    public bool ShowNegativeSign => _showNegativeSign;

    // Что было до перехода к плановому выбытию — возвращается, когда момент снова текущий.
    private string _savedQty = string.Empty, _savedMass = string.Empty, _savedSum = string.Empty, _savedName = string.Empty;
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
                _savedQty = _lastQty;
                _savedMass = _lastMass;
                _savedSum = _lastSum;
                _savedName = NameField.Value;
                _savedUserEdited = _userEdited;
                _savedFirstEdit = _firstEditDone;
                _firstEditDone = false; // первая правка величины выбытия снова идёт в пропорции

                _lastQty = ApplySign(_lastQty, true);
                _lastMass = ApplySign(_lastMass, true);
                _lastSum = ApplySign(_lastSum, true);
            }
            else
            {
                _lastQty = _savedQty;
                _lastMass = _savedMass;
                _lastSum = _savedSum;
                _userEdited = _savedUserEdited;
                _firstEditDone = _savedFirstEdit;
                NameField.Value = _savedName;
            }

            QtyField.Value = _lastQty;
            MassField.Value = _lastMass;
            SumField.Value = _lastSum;
        }
        finally
        {
            _adjusting = false;
        }

        if (negative)
        {
            _natQtyRO = QtyField.IsReadOnly;
            _natMassRO = MassField.IsReadOnly;
            _natSumRO = SumField.IsReadOnly;
            QtyField.IsReadOnly = IsEmptyOrig(Field.Qty);
            MassField.IsReadOnly = IsEmptyOrig(Field.Mass) || _cutForbidden;
            SumField.IsReadOnly = IsEmptyOrig(Field.Sum) || _cutForbidden;
            NameField.IsReadOnly = false;
        }
        else
        {
            QtyField.IsReadOnly = _natQtyRO;
            MassField.IsReadOnly = _natMassRO;
            SumField.IsReadOnly = _natSumRO;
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
        "Количество" or "К" => QtyField,
        "Масса" or "М" => MassField,
        "Номинал" or "Н" => SumField,
        AL.Data.WorkTimeRule.Column or AL.Data.WorkTimeRule.Short => WorkField,
        "Контрагент" => CounterpartyField,
        _ => null
    };

    private const string MoneyFormat = "0.00";

    private readonly Action? _onChanged;                             // пересчёт сумм «Стало»
    private readonly Action<FieldEntry, Action, string>? _onInvalid; // (поле, откат, сообщение) при неверном вводе
    private bool _adjusting;                              // защита от повторного входа при программной правке
    private bool _firstEditDone;                          // первая правка уже была (дальше — без пропорций)
    private bool _cutForbidden;                           // составной: при изъятии части не режется (см. ForbidCutIfComposite)
    private bool _userEdited;                             // пользователь менял числа (иначе объект берётся целиком)

    private string _lastQty;                             // последнее корректное значение (для отката)
    private string _lastMass;
    private string _lastSum;

    private readonly bool _allowNameEdit;

    public MergePartRowViewModel(int objectId, string name,
        int? origQty, double? origMass, decimal? origSum, Action? onChanged,
        Action<FieldEntry, Action, string>? onInvalid = null,
        bool allowNameEdit = false, bool allowPartFromSingle = false,
        double? workTime = null, bool withCounterparty = false, bool workByMeasure = false,
        bool showWork = true,
        bool lockNumbers = false,
        System.Collections.Generic.IReadOnlyCollection<string>? currencyNames = null,
        bool withPlanned = false)
    {
        _currencyNames = currencyNames;
        ObjectId = objectId;
        Name = name;
        OrigQty = origQty;
        OrigMass = origMass;
        OrigSum = origSum;
        _onChanged = onChanged;
        _onInvalid = onInvalid;
        _allowNameEdit = allowNameEdit;

        // ОТРИЦАТЕЛЬНЫЙ плановый объект (плановое выбытие): определяющее тип поле хранит
        // величину со знаком минус. Тогда правка поля — это «сколько выбытия ОТМЕНИТЬ»
        // (тоже минусом, |часть| ≤ |целое|), а не «сколько взять». Проверка и «взятая
        // часть» для такой строки идут по особым правилам (см. ValidateNegative/CancelMagnitude).
        NegativeMode = (origQty ?? 0) < 0 || (origMass ?? 0d) < 0d || (origSum ?? 0m) < 0m;

        _lastQty = FormatInt(origQty);
        _lastMass = FormatDouble(origMass);
        _lastSum = FormatMoney(origSum);

        // Объект в ЕДИНСТВЕННОМ экземпляре (Количество = 1) обычно берётся только целиком:
        // долей от одной штуки не бывает, поэтому числовые поля недоступны для правки.
        // Исключение — «Передать»/«Обменять» (allowPartFromSingle): часть отделяется по
        // МАССЕ (и сумме), как в «Разрезать»; количество при этом остаётся единицей.
        var wholeByQty = origQty == 1;
        var lockCount = wholeByQty || lockNumbers;            // количество = 1 править нельзя всегда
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
        QtyField = new FieldEntry { Name = "Количество", Value = _lastQty, IsReadOnly = lockCount || origQty is null or 0 };
        MassField = new FieldEntry { Name = "Масса", Value = _lastMass, IsReadOnly = lockAmounts || origMass is null || origMass.Value == 0d };
        SumField = new FieldEntry { Name = "Номинал", Value = _lastSum, IsReadOnly = lockAmounts || origSum is null || origSum.Value == 0m };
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
                    Name = AL.Data.ObjectReserve.ShortName, IconKind = "Reserve", IconValue = false, IsReadOnly = true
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
            Name = AL.Data.WorkTimeRule.Column,
            Value = showWork ? AL.Data.WorkTimeRule.EditText(workTime) : string.Empty,
            IsReadOnly = true
        };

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
        FormFields.Add(QtyField);
        FormFields.Add(MassField);
        FormFields.Add(SumField);
        if (showWork && workTime is not null)
        {
            FormFields.Add(WorkField);
        }

        // «Контрагент» — только там, где он правится (см. SplitPartRowViewModel): у
        // фактического объекта поле пустое и запертое, и строка формы только мешала.
        if (withCounterparty)
        {
            FormFields.Add(CounterpartyField);
        }
        QtyField.PropertyChanged += OnFieldChanged;
        MassField.PropertyChanged += OnFieldChanged;
        SumField.PropertyChanged += OnFieldChanged;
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
    ///   «Разложить»: вес части есть количество + масса + номинал. Так делит их код записи;
    /// • ПО ИЗМЕРИТЕЛЮ (workByMeasure) — «Изменить»: доля берётся по ОДНОМУ показателю в
    ///   порядке старшинства (количество → масса → номинал), как считает <c>ModifyObjects</c>.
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
    /// (<see cref="AL.Data.WorkTimeRule.Split"/>): общий код на окно и на хранилище, чтобы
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

            // Плановое выбытие труда не делит: фактический объект остаётся нетронутым.
            if (IsWhole || PlannedMode)
            {
                return work;
            }

            if (_workByMeasure)
            {
                // Доля по СТАРШЕМУ показателю — тот же порядок, что у WorkMeasure в хранилище.
                var share = MeasureShare();
                return AL.Data.WorkTimeRule.Round(work * share) ?? 0d;
            }

            var takenQty = TakenQty;
            var remQty = OrigQty is null ? null : (int?)((OrigQty ?? 0) - (TakenQty ?? 0));
            var remMass = OrigMass is null ? null : (double?)((OrigMass ?? 0d) - (TakenMass ?? 0d));
            var remSum = OrigSum is null ? null : (decimal?)((OrigSum ?? 0m) - (TakenSum ?? 0m));

            // У ШТУЧНОГО ОБЪЕКТА КОЛИЧЕСТВО НЕ МЕНЬШЕ ЕДИНИЦЫ. Разрезая штучный «с массой»
            // (составной) по массе, база выдаёт и части, и остатку по одной штуке. Не повтори мы
            // этого, вес остатка вышел бы нулевым там, где база считает его единицей, — и показанная
            // доля разошлась бы с записанной. У весового и денежного количества нет (с 26.09.2026),
            // и условие ниже для них не срабатывает.
            var hasRemainder = (remQty ?? 0) > 0 || (remMass ?? 0d) > 1e-9 || (remSum ?? 0m) > 0m;
            if (hasRemainder && OrigQty is > 0)
            {
                takenQty = Math.Max(1, takenQty ?? 0);
                remQty = Math.Max(1, remQty ?? 0);
            }

            var takenWeight = AL.Data.WorkTimeRule.Weight(takenQty, TakenMass, TakenSum);
            var remWeight = AL.Data.WorkTimeRule.Weight(remQty, remMass, remSum);

            return AL.Data.WorkTimeRule.Split(work, new[] { takenWeight, remWeight })[0];
        }
    }

    /// <summary>
    /// Доля взятого по ИЗМЕРИТЕЛЮ: количество → масса → номинал, первый непустой.
    ///
    /// СЧИТАЕТСЯ ОТ ПАРЫ «ЧАСТЬ + ОСТАТОК», а не от исходного числа, и ПОСЛЕ того же подъёма
    /// количества до единицы, что делает хранилище у штучного. Разница не умозрительная: у
    /// составного «5 штук, масса 10» при правке одной массы остаток по количеству выходит нулевым,
    /// база поднимает его до единицы и делит 5/6, а деление на исходные 5/5 обещало бы весь труд.
    /// </summary>
    private double MeasureShare()
    {
        var tQty = TakenQty;
        var rQty = OrigQty is null ? null : (int?)((OrigQty ?? 0) - (TakenQty ?? 0));
        var tMass = TakenMass;
        var rMass = OrigMass is null ? null : (double?)((OrigMass ?? 0d) - (TakenMass ?? 0d));
        var tSum = TakenSum;
        var rSum = OrigSum is null ? null : (decimal?)((OrigSum ?? 0m) - (TakenSum ?? 0m));

        var hasRemainder = (rQty ?? 0) > 0 || (rMass ?? 0d) > 1e-9 || (rSum ?? 0m) > 0m;
        if (hasRemainder && OrigQty is > 0)
        {
            tQty = Math.Max(1, tQty ?? 0);
            rQty = Math.Max(1, rQty ?? 0);
        }

        var qtyTotal = (tQty ?? 0) + (rQty ?? 0);
        if (qtyTotal != 0)
        {
            return (double)(tQty ?? 0) / qtyTotal;
        }

        var massTotal = (tMass ?? 0d) + (rMass ?? 0d);
        if (massTotal != 0d)
        {
            return (tMass ?? 0d) / massTotal;
        }

        var sumTotal = (double)((tSum ?? 0m) + (rSum ?? 0m));
        return sumTotal == 0d ? 1d : (double)(tSum ?? 0m) / sumTotal;
    }

    /// <summary>
    /// ПОКАЗ РАБОЧЕГО ВРЕМЕНИ ПЕРЕКЛЮЧИЛИ, ПОКА ОКНО ОТКРЫТО (Shift+Ctrl+W). Строка «Рв»
    /// появляется в форме и исчезает из неё; вместе с нею появляется и пропадает само
    /// значение <see cref="OrigWork"/> — то есть окно ведёт себя РОВНО так, как если бы его
    /// открыли при нынешнем состоянии галочки. Прочие значения строки не трогаются.
    /// </summary>
    public void ShowWorkRow(bool show)
    {
        var at = FormFields.IndexOf(WorkField);
        if (show == (at >= 0))
        {
            return;
        }

        if (!show)
        {
            FormFields.RemoveAt(at);
            OrigWork = null;
            WorkField.Value = string.Empty;
            return;
        }

        OrigWork = _sourceWork ?? 0d;
        RefreshWork();

        var afterSum = FormFields.IndexOf(SumField);
        FormFields.Insert(afterSum < 0 ? FormFields.Count : afterSum + 1, WorkField);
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

        WorkField.Value = AL.Data.WorkTimeRule.EditText(TakenWork);
    }

    public int ObjectId { get; }
    public string Name { get; }
    public int? OrigQty { get; }
    public double? OrigMass { get; }
    public decimal? OrigSum { get; }

    /// <summary>
    /// Строка — ОТРИЦАТЕЛЬНЫЙ плановый объект (плановое выбытие): определяющее тип поле
    /// показано со знаком минус, и «часть» означает, сколько выбытия отменить (см.
    /// <see cref="CancelMagnitude"/>). Проверяется по <see cref="ValidateNegative"/>.
    /// </summary>
    public bool NegativeMode { get; }

    /// <summary>
    /// Отменяемая величина планового выбытия (МОДУЛЬ определяющего поля): при частичной
    /// отмене — введённая пользователем, по умолчанию (не правили) — полная величина.
    /// Для обычной (не отрицательной) строки — 0.
    /// </summary>
    public decimal CancelMagnitude
    {
        get
        {
            if (!NegativeMode)
            {
                return 0m;
            }

            var fld = (OrigQty ?? 0) < 0 ? QtyField : (OrigMass ?? 0d) < 0d ? MassField : SumField;
            if (!TryParse(fld.Value, out var v))
            {
                return 0m;
            }

            var origMag = (OrigQty ?? 0) < 0 ? Math.Abs((double)OrigQty!.Value)
                : (OrigMass ?? 0d) < 0d ? Math.Abs(OrigMass!.Value)
                : Math.Abs((double)OrigSum!.Value);

            // До хранимой точности — иначе гасимая доля и остаток обязательства округлятся
            // порознь и разойдутся с исходной величиной (см. TakenMass).
            var digits = (OrigQty ?? 0) < 0 ? 0 : (OrigMass ?? 0d) < 0d ? 4 : 2;
            return decimal.Round((decimal)Math.Min(Math.Abs(v), origMag), digits,
                MidpointRounding.AwayFromZero);
        }
    }

    /// <summary>
    /// Тип объекта для значка столбца «Тип»: 0 — штучный (есть количество),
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
    public int ObjectType
    {
        get
        {
            if (ObjectNumericRule.IsCurrencyName(_currencyNames, Name))
            {
                return 2;
            }

            var quantity = Math.Abs(OrigQty ?? 0);
            var mass = Math.Abs(OrigMass ?? 0d);
            var nominal = Math.Abs(OrigSum ?? 0m);
            return quantity > 0 ? 0 : (mass > 0d ? 1 : (nominal > 0m ? 2 : 0));
        }
    }

    // Поля-значения (правятся). В таблице — по столбцу на каждое; в форме — все строками.
    /// <summary>«Контрагент» исходного объекта — для показа в «Было» (правки здесь нет).</summary>
    public FieldEntry CounterpartyField { get; } = new() { Name = "Контрагент", IsReadOnly = true };

    public FieldEntry NameField { get; }

    /// <summary>Названия из допсправочника валют — их передаёт окно (один запрос на окно).
    /// null — окно о валютах не спрашивало.</summary>
    private readonly System.Collections.Generic.IReadOnlyCollection<string>? _currencyNames;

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

    /// <summary>
    /// СОСТАВНОЙ ОБЪЕКТ ПРИ ИЗЪЯТИИ ЧАСТИ НЕ РЕЖЕТСЯ (решение пользователя, 11.09.2026).
    ///
    /// У кучи одинаковых составных объектов часть изымается ПО КОЛИЧЕСТВУ — это деление кучи,
    /// каждая штука остаётся собой. А часть массы или номинала (и любая часть единственной штуки)
    /// — это авто-разрезание, которое у составного теряет структуру. Поэтому у составного:
    /// • «Масса» и «Номинал» заперты насовсем — они следуют за количеством в той же доле
    ///   (пересчитываются при КАЖДОЙ правке количества, а не только при первой);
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

        MassField.IsReadOnly = true;
        SumField.IsReadOnly = true;
        _natMassRO = true;
        _natSumRO = true;

        if (OrigQty is not > 1)
        {
            QtyField.IsReadOnly = true;
            _natQtyRO = true;
        }
    }
    public FieldEntry QtyField { get; }
    public FieldEntry MassField { get; }
    public FieldEntry SumField { get; }

    /// <summary>Значок «Пл» (разряд) для формы — присутствует только при withPlanned.</summary>
    public FieldEntry? PlannedField { get; }

    /// <summary>
    /// Разряд объекта для значка «Пл»: 0 — фактический, 1/2 — ОБЯЗАТЕЛЬСТВО в срок/просроченное,
    /// 3/4 — плановый без контрагента в срок/просроченный. Те же коды, что во всех списках
    /// (см. <c>ComplectRow.PlannedCode</c>). Значение ставит окно; по умолчанию фактический.
    ///
    /// Присваивание тянет за собой и строку формы: столбец таблицы читает это свойство прямо,
    /// а форме нужен FieldEntry — держать их порознь значило бы однажды забыть про один из двух.
    /// </summary>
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
        { Name = AL.Data.WorkTimeRule.Column, IsReadOnly = true };

    /// <summary>
    /// Строки формы «Поле/Значение»: четыре значка объекта (Тип, Сч, Вщ и — по просьбе окна —
    /// Пл), затем Название, [свойства справочника], Количество, Масса, Номинал и «Рв».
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

    /// <summary>Значение свойства по имени столбца — для привязки столбцов таблицы «Было».</summary>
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

    private enum Field { Qty, Mass, Sum }

    private void OnFieldChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FieldEntry.Value))
        {
            return;
        }

        if (ReferenceEquals(sender, QtyField))
        {
            OnEdited(Field.Qty);
        }
        else if (ReferenceEquals(sender, MassField))
        {
            OnEdited(Field.Mass);
        }
        else if (ReferenceEquals(sender, SumField))
        {
            OnEdited(Field.Sum);
        }
    }

    private void OnEdited(Field f)
    {
        if (_adjusting)
        {
            return;
        }

        var text = Fld(f).Value;
        var error = Validate(f, text);
        if (error is not null)
        {
            // Некорректно: откат к прежнему значению и сообщение — откладываются родителем
            // (чтобы не менять источник прямо во время фиксации правки ячейки).
            _onInvalid?.Invoke(Fld(f), () => RevertField(f), error);
            return;
        }

        if (PlannedMode)
        {
            OnPlannedEdited(f, text);
            return;
        }

        SetLast(f, text);
        _userEdited = true;

        // Пропорциональный пересчёт остальных показателей — только при первой правке.
        // У составного — при КАЖДОЙ правке количества: масса и номинал заперты и обязаны идти в доле.
        if ((!_firstEditDone || (_cutForbidden && f == Field.Qty)) && !IsEmptyOrig(f) && TryParse(text, out var v) && v > 0)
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
    /// исходного: выбытие вправе превышать наличие. У составного масса и номинал следуют за
    /// количеством при каждой правке.
    /// </summary>
    private void OnPlannedEdited(Field f, string text)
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

        if ((!_firstEditDone || (_cutForbidden && f == Field.Qty)) && !IsEmptyOrig(f)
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

    private void ScalePlanned(Field edited, double ratio)
    {
        _adjusting = true;
        try
        {
            if (edited != Field.Qty && OrigQty is > 0)
            {
                var q = (int)Math.Round(OrigQty.Value * ratio, MidpointRounding.AwayFromZero);
                _lastQty = "-" + FormatInt(Math.Max(1, q));
                QtyField.Value = _lastQty;
            }

            if (edited != Field.Mass && OrigMass is > 0)
            {
                var mass = Math.Max(0.0001, Math.Round(OrigMass.Value * ratio, 4, MidpointRounding.AwayFromZero));
                _lastMass = "-" + FormatDouble(mass);
                MassField.Value = _lastMass;
            }

            if (edited != Field.Sum && OrigSum is > 0)
            {
                var sum = Math.Max(0.01m, Math.Round((decimal)((double)OrigSum.Value * ratio), 2,
                    MidpointRounding.AwayFromZero));
                _lastSum = "-" + FormatMoney(sum);
                SumField.Value = _lastSum;
            }
        }
        finally
        {
            _adjusting = false;
        }
    }

    private void RevertField(Field f)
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

    private void ScaleOthers(Field edited, double ratio)
    {
        _adjusting = true;
        try
        {
            if (edited != Field.Qty && OrigQty is > 0)
            {
                // Количество целочисленно и строго больше нуля: при малой доле
                // округление вниз дало бы 0, а нулевого количества не бывает.
                var q = (int)Math.Round(OrigQty.Value * ratio, MidpointRounding.AwayFromZero);
                _lastQty = FormatInt(Clamp(Math.Max(1, q), OrigQty.Value));
                QtyField.Value = _lastQty;
            }

            if (edited != Field.Mass && OrigMass is > 0)
            {
                var mass = Math.Round(Clamp(OrigMass.Value * ratio, OrigMass.Value), 4,
                    MidpointRounding.AwayFromZero);

                // Масса хранится с четырьмя знаками: у совсем малых величин доля части
                // округляется до нуля, и поделить её, не нарушив правил, нельзя.
                if (mass <= 0)
                {
                    _onInvalid?.Invoke(MassField, () => { },
                        "Объект обладает слишком маленькой массой для разрезания, " +
                        "поэтому ей присваивается значение 0.");
                }

                _lastMass = FormatDouble(mass);
                MassField.Value = _lastMass;
            }

            if (edited != Field.Sum && OrigSum is > 0)
            {
                var sum = Math.Round((decimal)Clamp((double)OrigSum.Value * ratio, (double)OrigSum.Value), 2,
                    MidpointRounding.AwayFromZero);
                if (sum <= 0m)
                {
                    sum = Math.Min(0.01m, OrigSum.Value); // сумма строго больше нуля
                }

                _lastSum = FormatMoney(sum);
                SumField.Value = _lastSum;
            }
        }
        finally
        {
            _adjusting = false;
        }
    }

    /// <summary>Проверить значение поля. Возвращает сообщение об ошибке или null.</summary>
    private string? Validate(Field f, string? text)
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
            return f == Field.Qty
                ? "«Количество» должно быть заполнено – оно не может быть нулевым."
                : null;
        }

        if (!TryParse(t, out var v))
        {
            // Текст сообщения о формате — общий для всех окон (тест пользователя № 17, 14.09.2026).
            return ObjectNumericRule.FormatMessage(Label(f));
        }

        if (v < 0)
        {
            return $"«{Label(f)}» не может быть отрицательным.";
        }

        if (v > OrigOf(f) + 1e-9)
        {
            return $"«{Label(f)}» не может быть больше исходного значения ({FormatOrig(f)}) – часть не больше целого.";
        }

        if (f == Field.Qty && Math.Abs(v - Math.Round(v)) > 1e-9)
        {
            return "«Количество» должно быть целым числом.";
        }

        // Форматы: количество строго больше нуля и целочисленно; сумма и масса —
        // от нуля (пустая ячейка означает ноль).
        if (f == Field.Qty && v <= 0)
        {
            return "«Количество» должно быть больше нуля.";
        }

        return null;
    }

    /// <summary>
    /// Проверка поля отрицательного планового объекта (плановое выбытие). Определяющее тип
    /// поле показано минусом и означает, сколько выбытия отменить: значение должно быть
    /// отрицательным (или пустым — «отменить всё»), по модулю не больше исходного; количество
    /// целочисленно. Прочие поля (не определяющие тип) остаются пустыми.
    /// </summary>
    private string? ValidateNegative(Field f, string t)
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

        if (v > 0)
        {
            return $"«{Label(f)}» планового выбытия отрицательна: укажите значение со знаком минус.";
        }

        if (Math.Abs(v) > Math.Abs(orig) + 1e-9)
        {
            return $"«{Label(f)}» по модулю не может быть больше исходного значения ({FormatOrig(f)}).";
        }

        if (f == Field.Qty && Math.Abs(v - Math.Round(v)) > 1e-9)
        {
            return "«Количество» должно быть целым числом.";
        }

        if (f == Field.Qty && v == 0)
        {
            return "«Количество» должно быть отличным от нуля.";
        }

        return null;
    }

    /// <summary>
    /// Проверка величины планового выбытия фактического объекта (см. <see cref="SetSignedDisplay"/>):
    /// число по модулю, без потолка исходного; определяющее тип поле не пусто и не ноль,
    /// количество целое.
    /// </summary>
    private string? ValidatePlanned(Field f, string t)
    {
        if (IsEmptyOrig(f))
        {
            return IsBlankOrZero(t)
                ? null
                : $"У объекта нет свойства «{Label(f)}» – её нельзя задавать.";
        }

        var defining = ObjectType switch { 0 => Field.Qty, 1 => Field.Mass, _ => Field.Sum };
        if (string.IsNullOrWhiteSpace(t))
        {
            return f == Field.Qty || f == defining
                ? $"«{Label(f)}» планового выбытия должно быть заполнено."
                : null;
        }

        if (!TryParse(t, out var v))
        {
            return ObjectNumericRule.FormatMessage(Label(f));
        }

        if (f == Field.Qty && Math.Abs(v - Math.Round(v)) > 1e-9)
        {
            return "«Количество» должно быть целым числом.";
        }

        if ((f == Field.Qty || f == defining) && v == 0)
        {
            return $"«{Label(f)}» планового выбытия должно быть отличным от нуля.";
        }

        if (f == Field.Mass && v != 0 && Math.Round(Math.Abs(v), 4) == 0)
        {
            return "«Масса» меньше наименьшей хранимой доли (0,0001).";
        }

        return null;
    }

    /// <summary>
    /// Проверить текущие значения всех числовых полей строки (для «ОК» и перехода на «Стало»).
    /// Возвращает сообщение об ошибке или null, если всё допустимо.
    /// </summary>
    public string? ValidateCurrent()
        => Validate(Field.Qty, QtyField.Value)
           ?? Validate(Field.Mass, MassField.Value)
           ?? Validate(Field.Sum, SumField.Value);

    /// <summary>Взятое количество (null — у объекта нет количества).</summary>
    public int? TakenQty => OrigQty is null
        ? null
        : (TryParse(QtyField.Value, out var v) ? Clamp((int)Math.Round(Unsigned(v), MidpointRounding.AwayFromZero), Ceiling(OrigQty.Value)) : 0);

    // Потолок «взятого»: у части — исходное, у планового выбытия его нет (см. SetSignedDisplay).
    private int Ceiling(int orig) => PlannedMode ? int.MaxValue : orig;
    private double Ceiling(double orig) => PlannedMode ? double.MaxValue : orig;

    /// <summary>
    /// ПЛАНОВОЕ УДАЛЕНИЕ ПОКАЗАНО МИНУСОМ (см. SetSignedDisplay) — знак показа, а не величина: взятая
    /// часть считается по МОДУЛЮ. Иначе при будущей дате «−3» обрезалось до нуля, и окно требовало
    /// «хотя бы один показатель больше нуля» вместо того, чтобы записать плановое выбытие
    /// (замечено пользователем, 11.09.2026).
    /// </summary>
    private double Unsigned(double v) => _showNegativeSign && !NegativeMode ? Math.Abs(v) : v;

    /// <summary>
    /// Взятая масса (null — у объекта нет массы). ОКРУГЛЯЕТСЯ ДО ХРАНИМОЙ ТОЧНОСТИ (4 знака,
    /// как <c>RoundMass</c> в репозитории). Иначе часть и остаток округлялись бы ПОРОЗНЬ и уже
    /// не сходились с целым: от массы 1,0000 «взять 0,00005» давало часть 0,0001 и остаток
    /// 1,0000 — 0,0001 из воздуха. Округление здесь, в одном месте, закрывает все шесть окон,
    /// которые этой строкой пользуются.
    /// </summary>
    public double? TakenMass => OrigMass is null
        ? null
        : (TryParse(MassField.Value, out var v)
            ? Math.Round(Clamp(Unsigned(v), Ceiling(OrigMass.Value)), 4, MidpointRounding.AwayFromZero)
            : 0d);

    /// <summary>Взятая сумма (null — у объекта нет суммы). Округляется до копейки — по той же причине.</summary>
    public decimal? TakenSum => OrigSum is null
        ? null
        : (TryParse(SumField.Value, out var v)
            ? decimal.Round((decimal)Clamp(Unsigned(v), Ceiling((double)OrigSum.Value)), 2, MidpointRounding.AwayFromZero)
            : 0m);

    /// <summary>Правится ли название (передача/обмен).</summary>
    public bool NameEditable => _allowNameEdit;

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
    public bool IsWhole =>
        !_userEdited ||
        (SameInt(TakenQty, OrigQty) && SameDouble(TakenMass, OrigMass) && SameDecimal(TakenSum, OrigSum));

    /// <summary>Есть ли что брать (хотя бы один показатель больше нуля).</summary>
    public bool HasAnyPositive =>
        (TakenQty ?? 0) > 0 || (TakenMass ?? 0d) > 1e-9 || (TakenSum ?? 0m) > 0m;

    /// <summary>Значение считается «нет значения»: пусто или числовой ноль.</summary>
    private static bool IsBlankOrZero(string? s)
        => string.IsNullOrWhiteSpace(s) || (TryParse(s, out var v) && v == 0);

    private bool IsEmptyOrig(Field f) => f switch
    {
        Field.Qty => OrigQty is null or 0,
        Field.Mass => OrigMass is null || OrigMass.Value == 0d,
        _ => OrigSum is null || OrigSum.Value == 0m,
    };

    private FieldEntry Fld(Field f) => f switch
    {
        Field.Qty => QtyField,
        Field.Mass => MassField,
        _ => SumField,
    };

    private string Last(Field f) => f switch
    {
        Field.Qty => _lastQty,
        Field.Mass => _lastMass,
        _ => _lastSum,
    };

    private void SetLast(Field f, string v)
    {
        switch (f)
        {
            case Field.Qty: _lastQty = v; break;
            case Field.Mass: _lastMass = v; break;
            default: _lastSum = v; break;
        }
    }

    private double OrigOf(Field f) => f switch
    {
        Field.Qty => OrigQty ?? 0,
        Field.Mass => OrigMass ?? 0d,
        _ => (double)(OrigSum ?? 0m),
    };

    private string FormatOrig(Field f) => f switch
    {
        Field.Qty => FormatInt(OrigQty),
        Field.Mass => FormatDouble(OrigMass),
        _ => FormatMoney(OrigSum),
    };

    private static string Label(Field f) => f switch
    {
        Field.Qty => "Количество",
        Field.Mass => "Масса",
        _ => "Номинал",
    };

    private static double Clamp(double v, double max) => v < 0 ? 0 : (v > max ? max : v);
    private static int Clamp(int v, int max) => v < 0 ? 0 : (v > max ? max : v);

    private static bool SameInt(int? a, int? b) => (a ?? 0) == (b ?? 0);
    private static bool SameDouble(double? a, double? b) => Math.Abs((a ?? 0d) - (b ?? 0d)) < 1e-9;
    private static bool SameDecimal(decimal? a, decimal? b) => (a ?? 0m) == (b ?? 0m);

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
            _lastQty = FormatInt(source.TakenQty);
            _lastMass = FormatDouble(source.TakenMass);
            _lastSum = FormatMoney(source.TakenSum);

            QtyField.Value = _lastQty;
            MassField.Value = _lastMass;
            SumField.Value = _lastSum;
        }
        finally
        {
            _adjusting = false;
        }

        RefreshWork();
    }

    private static string FormatInt(int? v)
        => v is null || v.Value == 0 ? string.Empty : v.Value.ToString(CultureInfo.CurrentCulture);

    private static string FormatDouble(double? v)
        => v is null || v.Value == 0 ? string.Empty : Math.Round(v.Value, 4).ToString(CultureInfo.CurrentCulture);

    private static string FormatMoney(decimal? v)
        => v is null || v.Value == 0 ? string.Empty : v.Value.ToString(MoneyFormat, CultureInfo.CurrentCulture);
}
