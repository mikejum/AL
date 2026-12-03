using System.Globalization;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace AL.ViewModels;

/// <summary>
/// Одна строка в модальном редакторе записи: имя поля и его значение.
/// («Таблица на бок»: слева — название поля, справа — значение.)
/// </summary>
public sealed class FieldEntry : INotifyPropertyChanged
{
    private string _value = string.Empty;
    private bool _isReadOnly;

    // Скрытая строка сохраняет значение: оно по-прежнему участвует в записи операции.
    public bool IsHidden { get; set; }

    private string _name = string.Empty;
    public string Name
    {
        get => _name;
        set { if (_name == value) return; _name = value; OnPropertyChanged(); }
    }

    public bool IsLabour { get; init; }

    internal Func<int, string, bool>? SelectLabourTool { get; set; }

    public bool CanSelectLabourTool => SelectLabourTool is not null;

    internal sealed record LabourToolState(string Name, int? Id = null, IReadOnlyList<WorkTool>? Tools = null);

    internal LabourToolState? LabourToolSelection { get; private set; }

    internal Func<LabourToolState, bool>? RestoreWorkTools { get; set; }

    public string LabourToolName => LabourToolSelection?.Name ?? string.Empty;

    internal void SetLabourTool(LabourToolState selection)
    {
        if (LabourToolSelection == selection)
            return;

        LabourToolSelection = selection;
        OnPropertyChanged(nameof(LabourToolName));
    }

    internal void RestoreLabourTool(LabourToolState? selection)
    {
        if (selection is not null && selection != LabourToolSelection
            && (RestoreWorkTools is null || RestoreWorkTools(selection)))
            SetLabourTool(selection);
    }

    /// <summary>Значение поля (уведомляет об изменении — для связанных правил, напр. блокировки).</summary>
    public string Value
    {
        get => _value;
        set
        {
            if (IsCounterpartyChoice)
                value = ObjectCounterpartyField.ReadName(value);
            // АВТОЗАМЕНА СИНОНИМОВ (решение пользователя): вписанный синоним значения этого поля
            // тут же становится основным значением — и в форме, и в таблице, и у значений,
            // пришедших из образца. Поля без синонимов (даты, числа) проходят как есть.
            value = AL.Services.SynonymBook.Resolve(Name, value);

            if (_value != value)
            {
                _value = value;
                if (!_settingTimeValue) _timeDisplayValue = null;
                // Правка снимает пометку ошибки: пользователь исправляет значение.
                Invalid = false;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TimeValue));
                if (IsUnitNumber)
                    OnPropertyChanged(nameof(DisplayValue));
            }
        }
    }

    public bool IsUnitNumber { get; init; }

    public bool IsCounterpartyChoice { get; init; }

    public bool IsSubjectChoice => IsCounterpartyChoice || IsLinkChoice
        || (IsObjectLevel && Name is "Контрагент" or "Контрагенты");

    /// <summary>Округление только для интерфейса. Выход из редактора без правки сохраняет исходное число.</summary>
    public string DisplayValue
    {
        get
        {
            if (!IsUnitNumber)
                return Value;

            var culture = CultureInfo.CurrentCulture;
            var text = Value.Replace(" ", string.Empty).Replace("\u00a0", string.Empty).Replace("\u202f", string.Empty);
            const NumberStyles style = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
            return decimal.TryParse(text, style, culture, out var number)
                || decimal.TryParse(text.Replace(',', '.'), style, CultureInfo.InvariantCulture, out number)
                ? number.ToString("0.####", culture)
                : Value;
        }
        set
        {
            if (value != DisplayValue)
                Value = value;
        }
    }

    private bool _invalid;

    /// <summary>
    /// Поле помечено как ОШИБОЧНОЕ при проверке записи. Общий механизм (<c>EditFlow.FocusInvalid</c>)
    /// по этой пометке возвращает курсор на ошибочное значение и выделяет его. Пометка снимается,
    /// как только пользователь меняет значение (см. сеттер <see cref="Value"/>).
    /// </summary>
    public bool Invalid
    {
        get => _invalid;
        set
        {
            if (_invalid != value)
            {
                _invalid = value;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Обязательное поле (уникальное «Имя»/«Название»).</summary>
    public bool IsRequired { get; set; }

    /// <summary>Числовое поле (текст запрещён).</summary>
    public bool IsNumeric { get; set; }

    /// <summary>
    /// Поле самого объекта, а не названия («Место хранения», 11.10.2026): по известному названию его не запирают и не стирают.
    /// </summary>
    public bool IsObjectLevel { get; set; }

    /// <summary>Целочисленное поле (дробные значения запрещены).</summary>
    public bool IsInteger { get; set; }

    /// <summary>Денежное поле (не более двух знаков после запятой).</summary>
    public bool IsCurrency { get; set; }

    /// <summary>Поле только для просмотра (может переключаться, напр. при смене названия при соединении).</summary>
    /// <summary>
    /// Поле хранит дату-время «дд-мм-гггг чч:мм». Тогда рядом со значением показывается
    /// кнопка календаря: дату удобнее выбрать, а время дописать руками.
    /// </summary>
    public bool IsDate { get; init; }

    internal Func<bool>? AllowsFutureMoment { get; init; }

    private bool _isFutureMoment;
    /// <summary>Разрешённый момент операции позже момента регистрации: мягкая подсветка строки.</summary>
    public bool IsFutureMoment
    {
        get => _isFutureMoment;
        internal set
        {
            if (_isFutureMoment == value) return;
            _isFutureMoment = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Дата из значения — для календаря. При записи меняется ТОЛЬКО дата, время
    /// сохраняется: его пользователь правит сам.
    /// </summary>
    public DateTime? DateValue
    {
        // ЧИТАЕТСЯ БЕЗ ЗАПИСИ В ЖУРНАЛ, и это важно: getter зовётся привязкой — при
        // каждой перерисовке, на каждое обновление поля, десятки раз в секунду. Запись
        // отсюда забивала бы журнал так, что найти в нём след сбоя стало бы нельзя.
        get => ParseDate(Value);
        set
        {
            if (value is not DateTime d)
            {
                return; // привязка толкнула пустоту — не событие, писать в журнал нечего
            }

            // А вот ВЫБОР даты — действие пользователя, и в след действий он входит.
            AL.Services.DebugLog.Write($"дата выбрана: поле «{Name}» – {d:dd-MM-yyyy}");

            // Время задаётся ПО ВЫБРАННОЙ ДАТЕ, а прежнее не сохраняется: выбрали
            // сегодня — текущее время, выбрали другой день — нули. Прежнее время тянуть
            // некуда: у прошедшего дня «то же время, что сейчас» ничего не значит.
            var now = AL.Services.AppClock.Now;
            TimeSpan? time = d.Date == now.Date ? now.TimeOfDay : TimeSpan.Zero;

            Value = d.Date.Add(time.Value).ToString("dd-MM-yyyy HH:mm", CultureInfo.CurrentCulture);

            // Значение и дата — два взгляда на одно поле: сообщаем и о второй.
            OnPropertyChanged(nameof(DateValue));
        }
    }

    private static DateTime? ParseDate(string? text)
        => DateTime.TryParseExact((text ?? string.Empty).Trim(), "dd-MM-yyyy HH:mm",
            CultureInfo.CurrentCulture, DateTimeStyles.None, out var exact)
            ? exact
            : DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.None, out var any)
                ? any
                : null;

    public bool IsReadOnly
    {
        get => _isReadOnly;
        set
        {
            if (_isReadOnly != value)
            {
                _isReadOnly = value;
                OnPropertyChanged();
                AnyReadOnlyChanged?.Invoke();
            }
        }
    }

    /// <summary>
    /// Доступность КАКОГО-ЛИБО поля изменилась — сигнал общему механизму ввода перерисовать
    /// обводку (EditFlow): рамка ячейки зависит и от соседей, а поле может стоять в другой
    /// таблице, чем та, где шла правка (момент операции внизу открывает числа вверху).
    /// </summary>
    public static event Action? AnyReadOnlyChanged;

    /// <summary>Выделять значение цветом (например, синим — редактируемое «Название» при соединении).</summary>
    public bool Highlight { get; set; }

    /// <summary>
    /// Тип значка для режима «Форма»: null/пусто — обычный текст; иначе имя значка
    /// («Composite», «Complex», «Creation», «Future»). Значение-состояние — в <see cref="IconValue"/>.
    /// </summary>
    public string? IconKind { get; set; }

    private object? _iconValue;

    /// <summary>
    /// Состояние для значка режима «Форма» (bool или int), по нему выбирается вариант значка.
    ///
    /// УВЕДОМЛЯЕТ ОБ ИЗМЕНЕНИИ: значок «Тип» пересчитывается по числам строки, а числа правятся
    /// при открытой форме («Разрезать», «Разложить», «Изменить» — там измеритель выбирается на
    /// ходу). Без уведомления форма показывала бы тип, каким он был в момент показа строки.
    /// </summary>
    public object? IconValue
    {
        get => _iconValue;
        set
        {
            // У СВОЙСТВА НАЗВАНИЯ пустоты не бывает: «не известен» — это 0. Пустоту сюда толкает
            // выпадающий словарь, когда пункта с текущим значением в нём нет, — такую запись не
            // принимаем, иначе выбранное значение пропало бы молча.
            if (value is null && IsTrait)
            {
                return;
            }

            if (!Equals(_iconValue, value))
            {
                _iconValue = value;
                OnPropertyChanged();
                if (IsTrait)
                {
                    OnPropertyChanged(nameof(TraitCurrent));
                }
            }
        }
    }

    /// <summary>
    /// СВОЙСТВО НАЗВАНИЯ — Фт, Сч или Вщ (решение пользователя, 11.09.2026): у нового названия
    /// значение выбирается из выпадающего словаря со значками, у существующего заперто (см.
    /// <see cref="ObjectTraitFields"/>). Значение — код эталона в <see cref="IconValue"/>.
    /// </summary>
    public bool IsTrait => IconKind is ObjectTraitFields.KindFormat or ObjectTraitFields.KindStructure
        or ObjectTraitFields.KindMatter
        // «Рз» — не свойство названия, но показывается и правится тем же словарём значков
        // (решение пользователя, 12.09.2026).
        or ObjectTraitFields.KindReserve
        // «Ст» – статья объекта, тем же словарём значков (16.10.2026).
        or ObjectTraitFields.KindArticle;

    private System.Collections.Generic.IReadOnlyList<TraitChoice>? _traitChoices;

    /// <summary>Пункты выпадающего словаря свойства названия (у прочих полей — null).</summary>
    public System.Collections.Generic.IReadOnlyList<TraitChoice>? TraitChoices
    {
        get => _traitChoices;
        set
        {
            if (!ReferenceEquals(_traitChoices, value))
            {
                _traitChoices = value;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Текущее значение свойства названия — для значка запертого поля.</summary>
    public TraitChoice? TraitCurrent => IsTrait
        ? TraitOf(IconValue is null ? 0 : Convert.ToInt32(IconValue, CultureInfo.InvariantCulture))
        : null;

    private TraitChoice TraitOf(int value) => new(value, ObjectTraitFields.TextOf(IconKind!, value), IconKind!);

    /// <summary>
    /// ID исходного поля («Поля фазы» или «Поля операции»), если строка соответствует
    /// пользовательской свойстве. Используется при сохранении значений (например,
    /// в окне «Актуализировать»). null — строка не является свойствой (дата, комментарий, поле объекта).
    /// </summary>
    public int? SourceFieldId { get; set; }

    /// <summary>
    /// Группа поля для сохранения значений в окне «Актуализировать»: "phase" —
    /// свойство фазы, "operation" — свойство операции, иначе — служебное
    /// (дата, комментарий).
    /// </summary>
    public string? FieldGroup { get; set; }

    /// <summary>
    /// Словарь значений поля для быстрого ввода (подстановка при наборе + выбор из списка).
    /// Задаётся у полей операций и фаз (кроме «Комментария»); <c>null</c> — быстрый ввод не нужен
    /// (даты, числа, комментарий, поля-объекты). Пустой список допустим (значений ещё нет, но
    /// ввод/автопополнение словаря работает — новое значение попадёт в словарь при сохранении).
    /// </summary>
    private System.Collections.Generic.IReadOnlyList<string>? _suggestions;
    public System.Collections.Generic.IReadOnlyList<string>? Suggestions
    {
        get => _suggestions;
        set
        {
            if (ReferenceEquals(_suggestions, value)) return;
            _suggestions = value;
            if (value is AL.Data.SubjectChoiceSuggestions)
            {
                IconKind = LinkChoiceKind;
                if (!value.Contains(Value, StringComparer.CurrentCultureIgnoreCase)) Value = string.Empty;
            }
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasQuickInput));
        }
    }

    /// <summary>Показывать редактор со словарём (выпадающий список + подстановка при наборе).</summary>
    public bool HasQuickInput => Suggestions is not null;

    private System.Collections.Generic.IReadOnlyList<UnitChoice>? _unitItems;
    private UnitChoice? _selectedUnit;

    /// <summary>
    /// ПОЛЕ «ЕДИНИЦА ИЗМЕРЕНИЯ» (решение пользователя, 05.10.2026): рядом с полем «Число» – иерархический список
    /// формат / [валюта] / единица; недоступные пункты притушены. null – поле не такое.
    /// </summary>
    public System.Collections.Generic.IReadOnlyList<UnitChoice>? UnitItems
    {
        get => _unitItems;
        set
        {
            _unitItems = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Поле выбора единицы измерения (правится списком прямо в ячейке, механизм ввода его обходит).</summary>
    public bool IsUnitPicker => IconKind == UnitPicker.Kind;

    /// <summary>
    /// ССЫЛКА НА СУБЪЕКТА (решение пользователя, 10.10.2026): субъект только ВЫБИРАЕТСЯ из списка (поиск – набором букв), вписать
    /// нового нельзя; первый пункт – «(без связи)». Список – <see cref="Suggestions"/>, шаблон «FormIcon_LinkChoice».
    /// </summary>
    public const string LinkChoiceKind = "LinkChoice";

    public bool IsLinkChoice => IconKind == LinkChoiceKind;

    /// <summary>Поле правится выпадающим списком в ячейке (свойство названия, единица, ссылка на субъекта): механизм ввода его обходит.</summary>
    public bool IsChooser => IsTrait || IsUnitPicker || IsLinkChoice;

    /// <summary>В ячейке поля – комбобокс: число со списком единиц, словарь (быстрый ввод) либо выбор прямо в ячейке (FieldTable: ширина
    /// по умолчанию ×1,5 – решение пользователя, 15.10.2026).</summary>
    public bool HasComboBox => HasTimeUnits || HasQuickInput || IsChooser;

    /// <summary>
    /// СПИСОК – ОСТАНОВКА ОБХОДА КЛАВИШАМИ (EditFlow): курсор встаёт на него, Space/F4/Alt+↓ раскрывают, стрелки листают. Единый механизм для
    /// единицы измерения и ссылки на субъекта (решение пользователя, 15.10.2026; прежде – только единицы). Словари «Фт», «Сч», «Вщ», «Рз» – мышью.
    /// </summary>
    public bool IsKeyChooser => IsUnitPicker || IsLinkChoice;

    /// <summary>
    /// ПОЛЕ «ЕД.» ФОРМЫ СПИСКА ОБЪЕКТОВ (решение пользователя, 05.10.2026): пункты выпадающего списка (подписи единиц и
    /// разделители) и что делать с выбранной – пересчитать «Число» (IconKind «UnitView»).
    /// </summary>
    public System.Collections.Generic.IReadOnlyList<string>? ViewItems { get; set; }

    public Action<string>? ViewChosen { get; set; }

    /// <summary>Валюта названия записи (у номинала доступны только её единицы); null – не известна.</summary>
    public string? UnitCurrency { get; set; }

    /// <summary>Формат названия записи (доступны только его единицы); null – не известен.</summary>
    public AL.Data.Measure? UnitMeasure { get; set; }

    /// <summary>Перечитать единицы с ограничениями этого поля после правки справочника.</summary>
    public Func<System.Collections.Generic.IReadOnlyList<UnitChoice>>? RebuildUnitItems { get; set; }

    /// <summary>Выбранная единица (её формат, валюта и соотношение к основной).</summary>
    public UnitChoice? SelectedUnit
    {
        get => _selectedUnit;
        set
        {
            if (ReferenceEquals(_selectedUnit, value)) return;
            _selectedUnit = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(UnitTip));
        }
    }

    /// <summary>Подсказка ячейки: выбранная единица (null – подсказки нет).</summary>
    public string? UnitTip => _selectedUnit is null ? null : AL.Services.Lang.T("Единица измерения") + ": " + _selectedUnit.Path;

    private string? _lockTip;

    /// <summary>
    /// ПОЧЕМУ ПОЛЕ НЕ ПРАВИТСЯ (просьба пользователя, 05.10.2026: «из некоторых объектов нельзя изъять часть – странная
    /// ошибка»): подсказка запертой ячейки (EditFlow) – объект в одном экземпляре, составной. null – без подсказки.
    /// </summary>
    public string? LockTip
    {
        get => _lockTip;
        set
        {
            if (_lockTip != value)
            {
                _lockTip = value;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Сколько основных единиц в одной выбранной единице (1 – основная или единица не выбрана).</summary>
    public double UnitRatio => _selectedUnit?.Unit?.Ratio ?? 1d;

    private AL.Data.MeasureUnit? _timeUnit;
    private string? _timeDisplayValue;
    private bool _settingTimeValue;

    /// <summary>Пв/Ов хранят Value в часах; TimeValue служит для ввода в выбранной единице.</summary>
    public bool TimeValueInHours { get; init; }

    public string TimeValue
    {
        get
        {
            if (!TimeValueInHours || _timeUnit is null || _timeUnit.Ratio == 1d) return Value;
            if (_timeDisplayValue is not null) return _timeDisplayValue;
            return AL.Data.WorkTimeRule.Validate(Value) is null && AL.Data.WorkTimeRule.TryParse(Value, out var hours)
                ? AL.Data.WorkTimeRule.EditText(hours / _timeUnit.Ratio) : Value;
        }
        set
        {
            if (!TimeValueInHours) { Value = value; return; }
            _timeDisplayValue = value;
            _settingTimeValue = true;
            try
            {
                Value = !string.IsNullOrWhiteSpace(value) && AL.Data.WorkTimeRule.Validate(value) is null
                    && AL.Data.WorkTimeRule.TryParse(value, out var number)
                    ? AL.Data.WorkTimeRule.EditText(AL.Data.WorkTimeRule.Round(number * (_timeUnit?.Ratio ?? 1d)))
                    : value;
            }
            finally { _settingTimeValue = false; }
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// ЕДИНИЦЫ ВРЕМЕНИ У СТРОКИ «РАБОТА ВЫПОЛНЕНА» (решение пользователя, 09.10.2026): список в конце строки нижней таблицы окон
    /// действий; число вписывается в выбранной единице, в запись идёт в часах (см. LabourField). null – у поля списка нет.
    /// </summary>
    private System.Collections.Generic.IReadOnlyList<AL.Data.MeasureUnit>? _timeUnits;
    public System.Collections.Generic.IReadOnlyList<AL.Data.MeasureUnit>? TimeUnits
    {
        get => _timeUnits;
        set { _timeUnits = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasTimeUnits)); }
    }
    public string UnitDisplayPath { get; set; } = "Name";

    /// <summary>Поле с единицами времени в конце строки.</summary>
    public bool HasTimeUnits => TimeUnits is not null;

    /// <summary>Выбранная единица времени.</summary>
    public AL.Data.MeasureUnit? TimeUnit
    {
        get => _timeUnit;
        set
        {
            // Пустоту толкает список, когда пункта нет (перестройка шаблона) – не принимаем.
            if (value is null || Equals(_timeUnit, value))
            {
                return;
            }

            _timeUnit = value;
            _timeDisplayValue = null;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TimeValue));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
