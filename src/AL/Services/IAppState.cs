using System;
using System.ComponentModel;

namespace AL.Services;

/// <summary>
/// Общее состояние приложения, доступное разным экранам.
/// Сейчас хранит текущего субъекта (отображается внизу левой панели).
/// </summary>
public interface IAppState : INotifyPropertyChanged
{
    /// <summary>Имя текущего выбранного субъекта.</summary>
    string CurrentSubjectName { get; set; }

    /// <summary>ID текущего выбранного субъекта (если известен).</summary>
    int? CurrentSubjectId { get; set; }

    /// <summary>ID контрагента, выбранного в обмене последним (в пределах сеанса).</summary>
    int? LastCounterpartyId { get; set; }

    /// <summary>Имя контрагента, выбранного в обмене последним (в пределах сеанса).</summary>
    string LastCounterpartyName { get; set; }

    /// <summary>
    /// При вычислении отчётов учитывать будущие (требующие актуализации) объекты.
    /// По умолчанию выключено: отчёты (кроме «Будущие объекты») показывают только
    /// текущие объекты (Будущий = False).
    /// </summary>
    bool IncludeFutureInReports { get; set; }

    /// <summary>Показывать служебные (авто-) записи. По умолчанию — нет. Хранится между сеансами.</summary>
    bool ShowServiceRecords { get; set; }

    /// <summary>
    /// Высчитывать цену автоматически, когда это возможно (по умолчанию да). Выключено —
    /// Система цен не назначает, все цены вписывает пользователь. Хранится между сеансами.
    /// </summary>
    bool AutoPrice { get; set; }

    bool SyncWithCounterparties { get; set; }

    bool AutoLoadMail { get; set; }

    string WriteOffMethod { get; set; }

    /// <summary>Состав множественного объекта: по куче целиком (false) либо по одной штуке (true).</summary>
    bool CompositionForSingleUnit { get; set; }

    /// <summary>
    /// Создавать свойства, указанные в накладных контрагентов (по умолчанию нет). Выключено —
    /// при приёме записываются только те свойства, которые в Системе уже есть. Хранится между
    /// сеансами.
    /// </summary>
    bool CreatePacketFields { get; set; }

    /// <summary>
    /// Присланный объект, свойства которого расходятся с нашими: false — записать за ним НАШИ
    /// свойства (по умолчанию), true — принять под другим, свободным названием.
    /// Хранится между сеансами.
    /// </summary>
    bool RenameConflictingObjects { get; set; }

    /// <summary>
    /// Показывать в таблицах поле «Рабочее время» (по умолчанию нет). Хранится между
    /// сеансами. Заодно решает, доступна ли правка рабочего времени в «Изменить».
    /// </summary>
    bool ShowWorkTime { get; set; }

    /// <summary>Показывать значок элементарных объектов (Составной = нет) в столбцах. По умолчанию — да.</summary>
    bool ShowElementaryIcon { get; set; }

    /// <summary>Показывать значок простых объектов (Сложный = нет) в столбцах. По умолчанию — да.</summary>
    bool ShowSimpleIcon { get; set; }

    /// <summary>Показывать значок неплановых объектов и операций (Плановый = нет) в столбцах. По умолчанию — да.</summary>
    bool ShowNonPlannedIcon { get; set; }

    /// <summary>Показывать значок операций пользователя (Создание = 0) в столбцах. По умолчанию — да.</summary>
    bool ShowUserTypeIcon { get; set; }

    /// <summary>
    /// До какого уровня строить деревья («История объекта», «Вложенность»).
    /// Пределы — <see cref="UserSettings.MinTreeDepth"/>…<see cref="UserSettings.MaxTreeDepth"/>,
    /// по умолчанию <see cref="UserSettings.DefaultTreeDepth"/>. Хранится между сеансами.
    /// </summary>
    int TreeDepth { get; set; }

    /// <summary>
    /// Брать текущую дату-время с часов компьютера (по умолчанию да). Иначе за
    /// «сейчас» принимается <see cref="CustomNow"/>.
    /// </summary>
    bool UseSystemTime { get; set; }

    /// <summary>Обратная сторона <see cref="UseSystemTime"/> — для второго переключателя.</summary>
    bool UseCustomTime { get; set; }

    /// <summary>Произвольная дата-время, принимаемая за «сейчас».</summary>
    DateTime CustomNow { get; set; }

    /// <summary>Та же произвольная дата-время строкой, в виде «дд-мм-гггг чч:мм».</summary>
    string CustomNowText { get; set; }
}
