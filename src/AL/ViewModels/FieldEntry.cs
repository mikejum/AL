using System.Globalization;
using System;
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

    public string Name { get; set; } = string.Empty;

    /// <summary>Значение поля (уведомляет об изменении — для связанных правил, напр. блокировки).</summary>
    public string Value
    {
        get => _value;
        set
        {
            // АВТОЗАМЕНА СИНОНИМОВ (решение пользователя): вписанный синоним значения этого поля
            // тут же становится основным значением — и в форме, и в таблице, и у значений,
            // пришедших из образца. Поля без синонимов (даты, числа) проходят как есть.
            value = AL.Services.SynonymBook.Resolve(Name, value);

            if (_value != value)
            {
                _value = value;
                // Правка снимает пометку ошибки: пользователь исправляет значение.
                Invalid = false;
                OnPropertyChanged();
            }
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
        or ObjectTraitFields.KindReserve;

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
    public System.Collections.Generic.IReadOnlyList<string>? Suggestions { get; set; }

    /// <summary>Показывать редактор со словарём (выпадающий список + подстановка при наборе).</summary>
    public bool HasQuickInput => Suggestions is not null;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
