namespace AL.Data;

/// <summary>
/// АРХИВ ИЗВЕЩЕНИЙ — таблица «Архив документов» (решение пользователя, 07.09.2026; с 12.10.2026 – только извещения,
/// без тем, видов, действий и статусов). Одно извещение — одна строка; наше и полученное различаются признаком
/// «Получен». Номер НАШЕГО извещения — его ID; у полученного номер отправителя лежит в «№ у отправителя». «Блок» –
/// привязка к операции: у нашего – блок передачи, у полученного – блок оформленного по нему получения (пусто – не
/// оформлено). Текст хранится целиком: файл после загрузки удаляется.
/// </summary>
public static class DealArchive
{
    public const string Table = "Архив документов";
    public const string Id = "ID";
    public const string SenderNumber = "№ у отправителя";
    public const string Created = "Момент создания";
    /// <summary>Блок операций извещения (у полученного пусто, пока получение не оформлено).</summary>
    public const string Block = "Блок";
    public const string Sender = "Отправитель";
    public const string Receiver = "Получатель";
    public const string Received = "Получен";
    public const string Text = "Текст";

}

/// <summary>Строка архива извещений.</summary>
public sealed record DealRecord(
    int Id,
    int SenderNumber,
    System.DateTime Created,
    int? Block,
    string Sender,
    string Receiver,
    bool Received,
    string Text)
{
    /// <summary>Номер извещения, как его называют в переписке: у нашего — ID, у полученного — номер отправителя.</summary>
    public int Number => Received ? SenderNumber : Id;
}
