using System.Text.Json.Serialization;
using AL.Data;

namespace AL.Services.Exchange;

/// <summary>
/// ИЗВЕЩЕНИЕ (НАКЛАДНАЯ) – единственный документ обмена с «чужими» (решение пользователя, 12.10.2026; прежде –
/// документооборот сделок «Предложено/Одобрено/Отклонено/Выполнено» с темами и статусами). При включённом «Обмениваться
/// извещениями с «чужими»» всякая фактическая отдача «чужому» («Передать», отданное в «Обменять», «Дать в долг»,
/// актуализация плановой передачи) выписывает извещение в папку исходящих; полученное извещение – основание оформить
/// получение, по желанию. Подтверждений нет, больше контрагенту ничего не сообщается.
///
/// Состав – минимум (решение пользователя): номер, момент, отправитель, получатель, БЛОК ОТПРАВИТЕЛЯ (привязка к
/// операции), момент передачи и объекты.
/// </summary>
public sealed class DealDocument
{
    [JsonPropertyName("формат")]
    public string Format { get; set; } = DealFormat.Marker;

    [JsonPropertyName("версия")]
    public int Version { get; set; } = DealFormat.Version;

    /// <summary>Номер извещения в журнале отправителя (его ключ в «Архиве документов»).</summary>
    [JsonPropertyName("номер")]
    public int Number { get; set; }

    [JsonPropertyName("создан")]
    public DateTime Created { get; set; }

    [JsonPropertyName("отправитель")]
    public string Sender { get; set; } = string.Empty;

    [JsonPropertyName("получатель")]
    public string Receiver { get; set; } = string.Empty;

    /// <summary>Блок операций отправителя, которым объекты переданы (привязка к операции).</summary>
    [JsonPropertyName("блок")]
    public int Block { get; set; }

    /// <summary>Момент передачи.</summary>
    [JsonPropertyName("момент")]
    public DateTime? Moment { get; set; }

    [JsonPropertyName("объекты")]
    public List<DealItem> Items { get; set; } = new();
}

/// <summary>Объект в извещении: название, число (ровно одно), признаки и свойства справочника.</summary>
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

    [JsonPropertyName("объём")]
    public double? Volume { get; set; }

    [JsonPropertyName("длина")]
    public double? Length { get; set; }

    [JsonPropertyName("площадь")]
    public double? Area { get; set; }

    /// <summary>Величины объекта по всем измерителям (пусто – показателя нет).</summary>
    [JsonIgnore]
    public Amounts Amounts
    {
        get
        {
            var a = Amounts.Of(Quantity, Mass, Sum);
            a = a.With(Measures.Volume, Volume is { } v ? (decimal)v : null);
            a = a.With(Measures.Length, Length is { } l ? (decimal)l : null);
            a = a.With(Measures.Area, Area is { } s ? (decimal)s : null);
            return a;
        }
    }

    /// <summary>Записать величину в поле измерителя (null – стереть); прочие поля не трогаются.</summary>
    public void SetAmount(Measure measure, decimal? value)
    {
        switch (measure.Code)
        {
            case 0: Quantity = value is { } q ? decimal.ToInt32(Math.Round(q, 0, MidpointRounding.AwayFromZero)) : null; break;
            case 1: Mass = value is { } m ? (double)m : null; break;
            case 2: Sum = value; break;
            case 3: Volume = value is { } v ? (double)v : null; break;
            case 4: Length = value is { } l ? (double)l : null; break;
            case 5: Area = value is { } s ? (double)s : null; break;
        }
    }

    /// <summary>Записать все величины: по полю на измеритель, пустые – пусто.</summary>
    public void SetAmounts(Amounts amounts)
    {
        foreach (var m in Measures.All)
        {
            SetAmount(m, amounts[m]);
        }
    }

    /// <summary>
    /// СВОЙСТВА НАЗВАНИЯ У ОТПРАВИТЕЛЯ – «Фт», «Сч», «Вщ» его эталона (0 – не известен). По ним получатель сверяет
    /// присланное со своим эталоном (см. IncomingRules).
    /// </summary>
    [JsonPropertyName("фт")]
    public int Format { get; set; }

    [JsonPropertyName("сч")]
    public int Structure { get; set; }

    [JsonPropertyName("вщ")]
    public int Matter { get; set; }

    /// <summary>Свойства объекта из справочника: имя поля → значение.</summary>
    [JsonPropertyName("свойства")]
    public List<PacketField> Fields { get; set; } = new();
}

/// <summary>
/// Свойство объекта в извещении — ПО ИМЕНИ, а не по номеру: поля справочника нумеруются в каждой базе отдельно, и номер
/// отправителя у получателя означал бы другое поле.
/// </summary>
public sealed class PacketField
{
    [JsonPropertyName("поле")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("значение")]
    public string Value { get; set; } = string.Empty;
}
