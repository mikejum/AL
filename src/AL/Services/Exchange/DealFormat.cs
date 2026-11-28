using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AL.Services.Exchange;

/// <summary>
/// ЧТЕНИЕ И ЗАПИСЬ ИЗВЕЩЕНИЯ (см. <see cref="DealDocument"/>): постоянные формата, имя
/// файла и работа с диском. Расширение то же, что у прежних пакетов, — файл узнаётся по
/// признаку формата внутри.
/// </summary>
public static class DealFormat
{
    /// <summary>Признак формата в файле — по нему извещение отличают от чужого файла. С 12.10.2026 – «AL-извещение»:
    /// документы прежнего документооборота сделок («AL-документ») не принимаются.</summary>
    public const string Marker = "AL-извещение";

    // ВЕРСИЯ 2 (этап 3 «новых измерителей», 27.09.2026): у объекта могут стоять «объём», «длина»,
    // «площадь». Документы версии 1 читаются как есть – отсутствующее поле значит «пусто».
    // ВЕРСИЯ 3 (абстрактный формат, 04.10.2026): у объекта – «фт» эталона отправителя. Прежняя программа
    // приняла бы абстрактный за штучный – поэтому версия поднята, и она попросит обновиться.
    // ВЕРСИЯ 4 (12.10.2026): извещение вместо документа сделки – без тем, видов, действий, списков «предлагаю/хочу взамен».
    public const int Version = 4;

    public const string Extension = ".alx";

    // Отступы — чтобы файл читался глазами; кириллица НЕ ЭКРАНИРУЕТСЯ (иначе «Груша»
    // превратилась бы в «Гр…», и весь смысл читаемого формата пропал бы).
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// ИМЯ ФАЙЛА — по-русски и говорящее: дата и время, вид документа, вторая сторона и номер.
    /// Номер в имени нужен затем, чтобы два документа одной минуты не затирали друг друга.
    /// </summary>
    public static string FileNameFor(DealDocument doc)
    {
        var other = doc.Receiver.Length > 0 ? doc.Receiver : doc.Sender;
        var name = $"AL-{doc.Created:yyyy-MM-dd_HH-mm}-Извещение-{other}-№{doc.Number}{Extension}";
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
    public static DealDocument? Load(string path) => Load(path, out _);

    /// <summary>
    /// Прочитать документ из файла; <paramref name="error"/> — понятная причина отказа, если она
    /// известна (документ более новой версии), иначе null.
    /// </summary>
    public static DealDocument? Load(string path, out string? error)
    {
        error = null;
        try
        {
            return Parse(File.ReadAllText(path), out error);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// ОТКАЗ ДОКУМЕНТУ БОЛЕЕ НОВОЙ ВЕРСИИ (этап 6 «новых измерителей», 02.10.2026): прежде версия
    /// не проверялась, и документ с неизвестными этой программе полями (новым измерителем, например)
    /// читался молча без них – сделка исполнилась бы не с теми величинами.
    /// </summary>
    public static string NewerVersionMessage(int version)
        => Lang.F("Документ записан более новой версией программы (формат {0}) – обновите программу.", version);

    /// <summary>Разобрать документ из текста (null — это не документ сделки либо он испорчен).</summary>
    public static DealDocument? Parse(string? text) => Parse(text, out _);

    /// <summary>
    /// Разобрать документ из текста; <paramref name="error"/> — понятная причина отказа (документ
    /// более новой версии), иначе null.
    /// </summary>
    public static DealDocument? Parse(string? text, out string? error)
    {
        error = null;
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

            if (doc.Version > Version)
            {
                error = NewerVersionMessage(doc.Version);
                return null;
            }

            return doc;
        }
        catch
        {
            return null;
        }
    }
}
