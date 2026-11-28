using System.Data.OleDb;

namespace AL.Data;

public sealed partial class AccessReferenceRepository
{
    /// <summary>
    /// БЛОКИ ПОСТУПЛЕНИЯ – «Добавить» (1) и сделки (11, 12, 13; «Получить» 23, «Взять в долг» 24): Пв, начисленное в них, предмета
    /// труда не делает (решение пользователя, 10.10.2026; с 16.10.2026 – правило поля «Статья», см. ObjectArticle).
    /// </summary>
    private static readonly HashSet<int> ArrivalBlocks = new() { 1, 11, 12, 13, OperationAction.Receive, OperationAction.Borrow };
}
