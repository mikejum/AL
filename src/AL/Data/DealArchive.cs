namespace AL.Data;

/// <summary>
/// АРХИВ ДОКУМЕНТОВ СДЕЛОК — таблица «Архив документов» (решение пользователя, 07.09.2026).
/// Один документ — одна строка; наш и полученный различаются признаком «Получен». Номер
/// НАШЕГО документа — это его ID (ключ журнала); у полученного свой номер отправителя лежит
/// в «№ у отправителя», а ID — только наш ключ. Текст хранится целиком: файл после загрузки
/// удаляется, и увидеть присланное больше негде.
/// </summary>
public static class DealArchive
{
    public const string Table = "Архив документов";
    public const string Id = "ID";
    public const string Theme = "Код темы";
    public const string SenderNumber = "№ у отправителя";
    public const string Created = "Момент создания";
    public const string ReplyNumber = "Ответ на №";
    /// <summary>Блок операций, записанных по документу (пусто — записей у нас нет).</summary>
    public const string Block = "Блок";
    public const string Sender = "Отправитель";
    public const string Receiver = "Получатель";
    public const string Action = "Действие";
    public const string Kind = "Документ";
    public const string Received = "Получен";
    public const string Status = "Статус";
    public const string Text = "Текст";
}

/// <summary>Строка архива документов сделок.</summary>
public sealed record DealRecord(
    int Id,
    System.Guid Theme,
    int SenderNumber,
    System.DateTime Created,
    int? ReplyNumber,
    int? Block,
    string Sender,
    string Receiver,
    string Action,
    string Kind,
    bool Received,
    string Status,
    string Text)
{
    /// <summary>Номер документа, как его называют в переписке: у нашего — ID, у полученного — номер отправителя.</summary>
    public int Number => Received ? SenderNumber : Id;
}
