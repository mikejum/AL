using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace AL.Services.Exchange;

/// <summary>
/// ДОКУМЕНТ СДЕЛКИ — единица переписки синхронизируемых сторон (решение пользователя,
/// 07.09.2026; см. «Протокол обмена документами.md»). Четыре вида: Предложено, Одобрено,
/// Отклонено, Выполнено. Документы одной сделки связаны КОДОМ ТЕМЫ; ответ ссылается на
/// документ контрагента по его номеру и отправителю — глобальных кодов у документов нет
/// (решение пользователя: нечитаемы, хватает одной темы).
///
/// Предстоящая сделка объектами не регистрируется: всё, о чём договариваются, лежит здесь —
/// два списка, «Предлагаю» и «Хочу взамен», у каждого свой момент операции (один на список;
/// иная дата согласуется следующим документом). Направление выводится из списков:
/// у передачи заполнен один («Предлагаю» — передаю сам, «Хочу взамен» — прошу передать мне),
/// у обмена оба, у одалживания «Хочу взамен» — та же вещь с моментом возврата.
/// </summary>
public sealed class DealDocument
{
    [JsonPropertyName("формат")]
    public string Format { get; set; } = DealFormat.Marker;

    [JsonPropertyName("версия")]
    public int Version { get; set; } = DealFormat.Version;

    /// <summary>Код темы — глобальный, порождается с первым документом сделки и дальше копируется.</summary>
    [JsonPropertyName("тема")]
    public Guid Theme { get; set; }

    /// <summary>Номер документа в журнале отправителя.</summary>
    [JsonPropertyName("номер")]
    public int Number { get; set; }

    [JsonPropertyName("создан")]
    public DateTime Created { get; set; }

    /// <summary>На какой документ контрагента это ответ (пусто — первый документ темы).</summary>
    [JsonPropertyName("ответНа")]
    public DealReply? ReplyTo { get; set; }

    /// <summary>Передача, Обмен, Одалживание (см. <see cref="DealAction"/>).</summary>
    [JsonPropertyName("действие")]
    public string Action { get; set; } = DealAction.Transfer;

    /// <summary>Предложено, Одобрено, Отклонено, Выполнено (см. <see cref="DealKind"/>).</summary>
    [JsonPropertyName("документ")]
    public string Kind { get; set; } = DealKind.Offer;

    [JsonPropertyName("отправитель")]
    public string Sender { get; set; } = string.Empty;

    [JsonPropertyName("получатель")]
    public string Receiver { get; set; } = string.Empty;

    /// <summary>Что отправитель ПРЕДЛОЖЕНИЯ даёт (у ответов — списки в том же смысле, что в предложении).</summary>
    [JsonPropertyName("предлагаю")]
    public DealSide Give { get; set; } = new();

    /// <summary>Что отправитель ПРЕДЛОЖЕНИЯ просит взамен.</summary>
    [JsonPropertyName("хочуВзамен")]
    public DealSide Want { get; set; } = new();

    [JsonPropertyName("программа")]
    public string Program { get; set; } = string.Empty;

    /// <summary>
    /// КТО ПРЕДЛОЖИЛ. Списки «Предлагаю»/«Хочу взамен» во всех документах темы записаны от
    /// лица АВТОРА ПРЕДЛОЖЕНИЯ: одобряя, контрагент правит их, но не переворачивает. Поэтому
    /// у документа хранится, кто в теме предлагающий; сторона, читающая документ, по нему
    /// понимает, какой список «мой».
    /// </summary>
    [JsonPropertyName("предложил")]
    public string Proposer { get; set; } = string.Empty;

    /// <summary>
    /// КТО ОДАЛЖИВАЕТ (только у действия «Одалживание»): чей список — вещь на срок, а чей —
    /// возврат, по одним спискам не видно («Попросить в долг» предлагает берущий).
    /// </summary>
    /// У передачи и обмена поле не пишется вовсе (решение пользователя): пустая строка в
    /// файле только смущала. Пустое значение хранится как null и в файл не попадает.
    [JsonPropertyName("одалживает")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Lender
    {
        get => _lender;
        set => _lender = string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private string? _lender;
}

/// <summary>
/// Ссылка на документ, на который отвечаем: его номер в журнале отправителя. ОТПРАВИТЕЛЯ ТУТ
/// НЕТ (решение пользователя): он всегда совпадает с получателем ответа, и поле было лишним.
/// </summary>
public sealed class DealReply
{
    [JsonPropertyName("номер")]
    public int Number { get; set; }
}

/// <summary>Одна сторона сделки: момент операции и объекты.</summary>
public sealed class DealSide
{
    /// <summary>Момент операции — один на список (решение пользователя).</summary>
    [JsonPropertyName("момент")]
    public DateTime? Moment { get; set; }

    [JsonPropertyName("объекты")]
    public List<DealItem> Items { get; set; } = new();
}

/// <summary>Объект в документе: название, число (ровно одно), признаки и свойства справочника.</summary>
public sealed class DealItem
{
    [JsonPropertyName("название")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("количество")]
    public int? Quantity { get; set; }

    [JsonPropertyName("масса")]
    public double? Mass { get; set; }

    [JsonPropertyName("сумма")]
    public decimal? Sum { get; set; }

    [JsonPropertyName("составной")]
    public bool Composite { get; set; }

    [JsonPropertyName("сложный")]
    public bool Complex { get; set; }

    /// <summary>
    /// СВОЙСТВА НАЗВАНИЯ У ОТПРАВИТЕЛЯ – «Сч» и «Вщ» его эталона (0 – не известен; так же и в
    /// документах прежних версий, где их не было). По ним получатель сверяет присланное со своим
    /// эталоном (см. IncomingRules); «Фт» задаёт заполненное число.
    /// </summary>
    [JsonPropertyName("сч")]
    public int Structure { get; set; }

    [JsonPropertyName("вщ")]
    public int Matter { get; set; }

    /// <summary>Свойства объекта из справочника: имя поля → значение.</summary>
    [JsonPropertyName("свойства")]
    public List<PacketField> Fields { get; set; } = new();
}

/// <summary>
/// Свойство объекта в документе — ПО ИМЕНИ, а не по номеру: поля справочника нумеруются в
/// каждой базе отдельно, и номер отправителя у получателя означал бы другое поле. Нет такого
/// имени — получатель заводит поле сам (см. DealFlow.Execute).
/// </summary>
public sealed class PacketField
{
    [JsonPropertyName("поле")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("значение")]
    public string Value { get; set; } = string.Empty;
}

/// <summary>Виды документов сделки — словами, как их видит пользователь.</summary>
public static class DealKind
{
    // «Предложено», а не «Предложение» (решение пользователя, 09.09.2026): виды названы
    // одинаково — причастиями. Старое слово в присланных файлах читается (см. DealFormat.Parse).
    public const string Offer = "Предложено";

    /// <summary>Прежнее название вида «Предложено» — в файлах, выписанных до 09.09.2026.</summary>
    public const string OfferOld = "Предложение";
    public const string Approved = "Одобрено";
    public const string Rejected = "Отклонено";
    public const string Done = "Выполнено";

    /// <summary>Документ ждёт ответа второй стороны (иначе — к сведению).</summary>
    public static bool ExpectsReply(string? kind) => kind is Offer or Approved;

    /// <summary>
    /// ЖДЁТ ЛИ ДОКУМЕНТ ОТВЕТА (решение пользователя, 07.09.2026): «Предложено» — всегда;
    /// «Одобрено» — только у обмена. У передачи и одалживания одобрение и есть исполнение:
    /// контрагент записывает свою половину при одобрении, субъект — при загрузке «Одобрено»,
    /// и «Выполнено» им не нужно. Документооборот был затянут.
    /// </summary>
    public static bool ExpectsReply(DealDocument doc)
        => doc.Kind == Offer || (doc.Kind == Approved && doc.Action == DealAction.Exchange);

    /// <summary>Документ, по которому у себя ИСПОЛНЯЮТ сделку: «Выполнено» либо «Одобрено» не-обмена.</summary>
    public static bool Executes(DealDocument doc)
        => doc.Kind == Done || (doc.Kind == Approved && doc.Action != DealAction.Exchange);
}

/// <summary>Действия сделки.</summary>
public static class DealAction
{
    public const string Transfer = "Передача";
    public const string Exchange = "Обмен";
    public const string Lending = "Одалживание";
}

/// <summary>Статусы документа в архиве (решение пользователя).</summary>
public static class DealStatus
{
    /// <summary>Наш документ, ждём ответа контрагента.</summary>
    public const string Waiting = "Ждёт ответа";

    /// <summary>Документ контрагента, ждёт нашего решения.</summary>
    public const string Pending = "Рассматривается";

    /// <summary>Действий не требует.</summary>
    public const string Closed = "Закрыт";

    /// <summary>Наш документ, ответа не ждёт.</summary>
    public const string Info = "К сведению";

    /// <summary>
    /// Полученное «Выполнено» исполнить не удалось: своих объектов нет в наличии. Тема
    /// требует ручного разбора (решение пользователя).
    /// </summary>
    public const string Failed = "Не исполнен";
}
