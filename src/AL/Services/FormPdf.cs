using System.Globalization;
using PdfSharp.Drawing;
using PdfSharp.Drawing.Layout;
using PdfSharp.Pdf;

namespace AL.Services;

/// <summary>
/// ВЫГРУЗКА ФОРМЫ В PDF – СНИМКОМ (решения пользователя, 14.10.2026; этап 2): одна страница A4, элементы – как на листе (положение,
/// размер, шрифт, начертание, выравнивание, цвет). Библиотека – PDFsharp-WPF 6.2.2 (MIT; версия закреплена: новые – AGPL), шрифты –
/// системные, встраиваются в файл (кириллица – Unicode). Точка листа – 1/96 дюйма, точка PDF – 1/72: множитель 0,75.
/// </summary>
public static class FormPdf
{
    private const double Scale = 72.0 / 96.0;

    /// <summary>Поле текста в блоке листа (TextBlock Padding=2) – чтобы строки легли там же, где на экране.</summary>
    private const double Padding = 2;

    /// <param name="resolve">Пересчёт ссылок (этап 3): таблица значений ссылки; null – ссылки не выгружаются.</param>
    /// <param name="chart">Диаграмма (23.10.2026): картинка PNG по элементу; null – диаграммы не выгружаются.</param>
    public static void Export(string name, IEnumerable<FormElement> elements, string path,
        Func<FormElement, (LinkGrid Grid, string? Problem)>? resolve = null, Func<FormElement, byte[]?>? chart = null)
    {
        using var document = new PdfDocument();
        document.Info.Title = name;
        document.Info.Creator = "AL";
        var page = document.AddPage();
        page.Width = XUnit.FromPoint(FormSheet.Width * Scale);
        page.Height = XUnit.FromPoint(FormSheet.Height * Scale);

        using (var gfx = XGraphics.FromPdfPage(page))
        {
            foreach (var e in elements)
            {
                // ДИАГРАММА (23.10.2026): картинкой в рамке блока.
                if (e.IsChart)
                {
                    if (chart?.Invoke(e) is { Length: > 0 } png)
                    {
                        using var stream = new System.IO.MemoryStream(png);
                        using var image = XImage.FromStream(stream);
                        gfx.DrawImage(image, e.X * Scale, e.Y * Scale, e.Width * Scale, e.Height * Scale);
                    }

                    continue;
                }

                // ССЫЛКА (этап 3): ячейка – текстом блока, строка и столбец – таблицей; значения – свежие.
                if (e.IsLink)
                {
                    if (resolve is null)
                    {
                        continue;
                    }

                    var table = resolve(e).Grid;
                    if (e.Kind == FormElement.CellKind)
                    {
                        var cell = e.Copy();
                        cell.Text = table.At(0, 0);
                        Draw(gfx, cell);
                    }
                    else
                    {
                        DrawTable(gfx, e, table);
                    }

                    continue;
                }

                if (e.Kind != FormElement.TextKind || string.IsNullOrEmpty(e.Text))
                {
                    continue;
                }

                Draw(gfx, e);
            }
        }

        document.Save(path);
    }

    private static void Draw(XGraphics gfx, FormElement e)
    {
        var style = XFontStyleEx.Regular;
        if (e.Bold)
        {
            style |= XFontStyleEx.Bold;
        }

        if (e.Italic)
        {
            style |= XFontStyleEx.Italic;
        }

        if (e.Underline)
        {
            style |= XFontStyleEx.Underline;
        }

        var size = (e.FontSize > 0 ? e.FontSize : 14) * Scale;
        var family = string.IsNullOrWhiteSpace(e.FontFamily) ? FormSheet.DefaultFont : e.FontFamily;
        XFont font;
        try
        {
            font = new XFont(family, size, style, new XPdfFontOptions(PdfFontEncoding.Unicode));
        }
        catch
        {
            font = new XFont(FormSheet.DefaultFont, size, style, new XPdfFontOptions(PdfFontEncoding.Unicode));
        }

        var formatter = new XTextFormatter(gfx)
        {
            Alignment = e.Align switch
            {
                "Center" => XParagraphAlignment.Center,
                "Right" => XParagraphAlignment.Right,
                _ => XParagraphAlignment.Left
            }
        };
        var rect = new XRect((e.X + Padding) * Scale, (e.Y + Padding) * Scale,
            Math.Max(1, e.Width - 2 * Padding) * Scale, Math.Max(1, e.Height - 2 * Padding) * Scale);
        formatter.DrawString(e.Text.Replace("\r\n", "\n"), font, new XSolidBrush(ColorOf(e.Color)), rect, XStringFormats.TopLeft);
    }

    /// <summary>
    /// Таблица ссылки – в рамке блока (15.10.2026): столбцы – долями блока (поровну, если не растягивали), строки одной высоты (по шрифту, в пределах блока); клетки с
    /// объединением строк и столбцов; шапка – полужирным по центру, подпись строки – слева, числа – справа; тонкие серые линии.
    /// </summary>
    private static void DrawTable(XGraphics gfx, FormElement e, LinkGrid table)
    {
        if (table.Rows == 0 || table.Cols == 0)
        {
            return;
        }

        var size = (e.FontSize > 0 ? e.FontSize : 12) * Scale;
        var family = string.IsNullOrWhiteSpace(e.FontFamily) ? FormSheet.DefaultFont : e.FontFamily;
        var options = new XPdfFontOptions(PdfFontEncoding.Unicode);
        var regular = Font(family, size, XFontStyleEx.Regular, options);
        var bold = Font(family, size, XFontStyleEx.Bold, options);
        var brush = new XSolidBrush(ColorOf(e.Color));
        var pen = new XPen(XColor.FromArgb(0xC0, 0xC0, 0xC0), 0.5);
        var headerFill = new XSolidBrush(XColor.FromArgb(0xF0, 0xF0, 0xF0));
        var left = e.X * Scale;
        var top = e.Y * Scale;
        // ШИРИНЫ СТОЛБЦОВ – доли блока, как на листе (23.10.2026); нет либо не то число – поровну.
        var weights = e.ColumnWidths is { } w && w.Count == table.Cols && w.All(v => v > 0 && double.IsFinite(v))
            ? w : Enumerable.Repeat(1d, table.Cols).ToList();
        var total = weights.Sum();
        var edges = new double[table.Cols + 1];
        for (var k = 0; k < table.Cols; k++)
        {
            edges[k + 1] = edges[k] + e.Width * Scale * weights[k] / total;
        }

        var rowHeight = Math.Max(size * 1.6, Math.Min(e.Height * Scale / table.Rows, size * 3));
        var bottom = (e.Y + e.Height) * Scale + 0.5;
        foreach (var c in table.Cells)
        {
            var rect = new XRect(left + edges[c.Col], top + c.Row * rowHeight,
                edges[Math.Min(table.Cols, c.Col + c.ColSpan)] - edges[c.Col], rowHeight * c.RowSpan);
            if (rect.Bottom > bottom)
            {
                continue;
            }

            if (c.IsHeader)
            {
                gfx.DrawRectangle(pen, headerFill, rect);
            }
            else
            {
                gfx.DrawRectangle(pen, rect);
            }

            if (c.Text.Length == 0)
            {
                continue;
            }

            var formatter = new XTextFormatter(gfx)
            {
                Alignment = c.IsHeader ? XParagraphAlignment.Center : c.IsLabel ? XParagraphAlignment.Left : XParagraphAlignment.Right
            };
            var inner = new XRect(rect.X + 3, rect.Y + (rect.Height - size * 1.2) / 2, Math.Max(1, rect.Width - 6), size * 1.3);
            formatter.DrawString(c.Text, c.IsHeader ? bold : regular, brush, inner, XStringFormats.TopLeft);
        }
    }

    private static XFont Font(string family, double size, XFontStyleEx style, XPdfFontOptions options)
    {
        try
        {
            return new XFont(family, size, style, options);
        }
        catch
        {
            return new XFont(FormSheet.DefaultFont, size, style, options);
        }
    }

    private static XColor ColorOf(string? code)
    {
        var hex = (code ?? string.Empty).TrimStart('#');
        return hex.Length == 6 && int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)
            ? XColor.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF)
            : XColors.Black;
    }
}
