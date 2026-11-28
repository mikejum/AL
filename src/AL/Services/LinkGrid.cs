
namespace AL.Services;

/// <summary>Клетка таблицы ссылки формы: место, объединение (строк, столбцов), текст; шапка – по центру, подпись строки – слева.</summary>
public sealed record LinkGridCell(int Row, int Col, string Text, int RowSpan = 1, int ColSpan = 1, bool IsHeader = false,
    bool IsLabel = false);

/// <summary>
/// ТАБЛИЦА ССЫЛКИ НА ЛИСТЕ И В PDF (решение пользователя, 15.10.2026): шапка – ярусами, как в отчётах (вынесенное свойство, «Остаток»,
/// поле, единица), одинаковые соседние подписи яруса объединены; клетки с объединением строк и столбцов. Ячейка – одна клетка.
/// </summary>
public sealed class LinkGrid
{
    public List<LinkGridCell> Cells { get; } = new();

    public int Rows { get; private set; }

    public int Cols { get; private set; }

    /// <summary>Ярусов шапки (0 – шапки нет: ячейка, блок).</summary>
    public int HeaderRows { get; set; }

    public void Add(LinkGridCell cell)
    {
        Cells.Add(cell);
        Rows = Math.Max(Rows, cell.Row + cell.RowSpan);
        Cols = Math.Max(Cols, cell.Col + cell.ColSpan);
    }

    /// <summary>Текст клетки, начинающейся в (строка, столбец); нет – пусто.</summary>
    public string At(int row, int col) => Cells.FirstOrDefault(c => c.Row == row && c.Col == col)?.Text ?? string.Empty;

    /// <summary>Строки под шапкой – текстами (для проверок и выгрузки).</summary>
    public List<List<string>> Body
        => Enumerable.Range(HeaderRows, Math.Max(0, Rows - HeaderRows))
            .Select(r => Enumerable.Range(0, Cols).Select(c => At(r, c)).ToList()).ToList();

    /// <summary>Ярусы шапки – текстами (объединённая клетка – в первом своём столбце).</summary>
    public List<List<string>> Header
        => Enumerable.Range(0, HeaderRows).Select(r => Enumerable.Range(0, Cols).Select(c => At(r, c)).ToList()).ToList();

    public static LinkGrid Single(string text)
    {
        var grid = new LinkGrid();
        grid.Add(new LinkGridCell(0, 0, text));
        return grid;
    }
}
