using System;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AL.Services.Exchange;

/// <summary>
/// ЧТЕНИЕ И ЗАПИСЬ ДОКУМЕНТА СДЕЛКИ (см. <see cref="DealDocument"/>): постоянные формата, имя
/// файла и работа с диском. Расширение то же, что у прежних пакетов, — файл узнаётся по
/// признаку формата внутри.
/// </summary>
public static class DealFormat
{
    /// <summary>Признак формата в файле — по нему документ отличают от чужого файла.</summary>
    public const string Marker = "AL-документ";

    public const int Version = 1;

    public const string Extension = ".alx";

    // Отступы — чтобы файл читался глазами; кириллица НЕ ЭКРАНИРУЕТСЯ (иначе «Груша»
    // превратилась бы в «Гр…», и весь смысл читаемого формата пропал бы).
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>Название программы и версия — для строки «программа» в документе.</summary>
    public static string ProgramName
    {
        get
        {
            var v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            return v is null ? "AL" : $"AL {v.Major}.{v.Minor}.{v.Build}";
        }
    }

    /// <summary>
    /// ИМЯ ФАЙЛА — по-русски и говорящее: дата и время, вид документа, вторая сторона и номер.
    /// Номер в имени нужен затем, чтобы два документа одной минуты не затирали друг друга.
    /// </summary>
    public static string FileNameFor(DealDocument doc)
    {
        var other = doc.Receiver.Length > 0 ? doc.Receiver : doc.Sender;
        var name = $"AL-{doc.Created:yyyy-MM-dd_HH-mm}-{doc.Kind}-{other}-№{doc.Number}{Extension}";
        return Sanitize(name);
    }

    private static string Sanitize(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            sb.Append(Array.IndexOf(bad, ch) >= 0 ? '-' : ch);
        }

        return sb.ToString();
    }

    /// <summary>
    /// Записать документ в папку ИСХОДЯЩЕЙ корреспонденции адресата. Возвращает путь файла.
    /// Существующий файл не затирается: к имени добавляется номер.
    /// </summary>
    public static string Save(DealDocument doc)
    {
        var folder = DownloadFolder.OutgoingFor(doc.Receiver);
        Directory.CreateDirectory(folder);

        var baseName = FileNameFor(doc);
        var path = Path.Combine(folder, baseName);

        var stem = Path.GetFileNameWithoutExtension(baseName);
        for (var n = 2; File.Exists(path) && n < 1000; n++)
        {
            path = Path.Combine(folder, $"{stem} ({n}){Extension}");
        }

        // UTF-8 без BOM — как у прежних пакетов.
        File.WriteAllText(path, ToText(doc), new UTF8Encoding(false));
        return path;
    }

    /// <summary>Текст документа — тот же, что ложится в файл и в архив.</summary>
    public static string ToText(DealDocument doc) => JsonSerializer.Serialize(doc, Json);

    /// <summary>Прочитать документ из файла (null — не наш файл либо испорчен).</summary>
    public static DealDocument? Load(string path)
    {
        try
        {
            return Parse(File.ReadAllText(path));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Разобрать документ из текста (null — это не документ сделки либо он испорчен).</summary>
    public static DealDocument? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            var doc = JsonSerializer.Deserialize<DealDocument>(text, Json);
            if (doc is null || !string.Equals(doc.Format, Marker, StringComparison.Ordinal))
            {
                return null;
            }

            // Файлы, выписанные до переименования вида (см. DealKind.OfferOld), читаются как есть.
            if (string.Equals(doc.Kind, DealKind.OfferOld, StringComparison.Ordinal))
            {
                doc.Kind = DealKind.Offer;
            }

            return doc;
        }
        catch
        {
            return null;
        }
    }
}
