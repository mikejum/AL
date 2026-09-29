using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace AL.Services;

/// <summary>
/// ЖУРНАЛ СОБЫТИЙ для разбора неполадок. Пишет в <c>AL.log</c> — РЯДОМ С ИСПОЛНЯЕМЫМ ФАЙЛОМ и в
/// <c>%LOCALAPPDATA%\AL</c>. Два места нарочно: программа может стоять в папке, куда писать
/// нельзя, и тогда останется второе.
///
/// ЧИСТИТСЯ ПРИ КАЖДОМ ЗАПУСКЕ (<see cref="Reset"/>). Журнал нужен, чтобы после сбоя прислать
/// ОДИН файл, описывающий ровно этот сеанс; накопленный за месяц он бесполезен — в нём не найти,
/// что именно происходило перед сбоем.
///
/// ЧТО ПИШЕТСЯ. Не всё подряд, а след действий: запуск и остановка, переходы по меню, открытие и
/// закрытие встроенных окон, все сообщения и вопросы пользователю (в них видны отказы Системы) и
/// ЛЮБОЕ необработанное исключение — с полным стеком и цепочкой внутренних. Этого следа хватает,
/// чтобы понять, что нажимал пользователь и на чём Система сорвалась.
///
/// ЗАПИСЬ НЕ ДОЛЖНА МЕШАТЬ РАБОТЕ: любая ошибка записи глушится молча.
/// </summary>
public static class DebugLog
{
    /// <summary>
    /// У КАЖДОЙ БАЗЫ СВОЙ ЖУРНАЛ. Копии, запущенные на разных базах, работают одновременно, и
    /// один файл они писали бы вперемешку — разобрать такой журнал нельзя, а он для разбора и
    /// заведён. У обычной базы имя прежнее: «AL.log» (см. AppInstance).
    /// </summary>
    private static string FileName
        => AppInstance.IsAlternate ? $"AL-{AppInstance.Tag}.log" : "AL.log";

    /// <summary>
    /// UTF-8 С МЕТКОЙ (BOM). Метка нужна: файл пользователь пересылает и открывает чем
    /// придётся, а «Блокнот» и почтовые просмотрщики без метки читают русский текст как
    /// набор знаков. Метка ставится при СОЗДАНИИ файла (в Reset) — дописывание её не
    /// повторяет.
    /// </summary>
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: true);

    /// <summary>
    /// Куда пишем. Список НЕ окончателен: <see cref="Reset"/> вычёркивает из него места,
    /// куда записать не вышло (папка только для чтения, нет прав). Оставлять их нельзя по
    /// двум причинам: каждая последующая запись напрасно бросала бы исключение, а
    /// <see cref="Locations"/> назвал бы пользователю файл, которого нет, — и тот искал бы
    /// несуществующее вместо того, чтобы прислать настоящий журнал.
    /// </summary>
    private static string[] Paths = BuildPaths();

    /// <summary>
    /// Собрать список мест записи. ОТДЕЛЬНЫМ МЕТОДОМ И ПОД ОХРАНОЙ: это статическое поле,
    /// и брось оно исключение (папка не определена, недопустимые знаки в пути) — .NET
    /// свалит TypeInitializationException при ПЕРВОМ ЖЕ обращении к журналу, то есть в
    /// самом начале запуска. Журнал не должен ронять программу даже собой.
    /// </summary>
    private static string[] BuildPaths()
    {
        var list = new List<string>(2);

        foreach (var dir in new[] { Root(), LocalAppData() })
        {
            try
            {
                if (string.IsNullOrEmpty(dir))
                {
                    continue;
                }

                var path = Path.Combine(dir, FileName);

                // ПАПКУ СОЗДАЁМ ЗДЕСЬ, при первом же обращении к журналу, а не в Reset:
                // перехват сбоев ставится в конструкторе App, ДО Reset, и на первом в жизни
                // запуске папки %LOCALAPPDATA%\AL ещё нет — запись такого сбоя пропала бы.
                // Один раз за работу программы (BuildPaths зовётся из статического поля).
                Directory.CreateDirectory(dir);

                // Оба места могут совпасть (программу поставили в %LOCALAPPDATA%\AL) — тогда
                // каждая строка писалась бы в один файл дважды.
                if (!list.Contains(path, StringComparer.OrdinalIgnoreCase))
                {
                    list.Add(path);
                }
            }
            catch
            {
                // это место записи недоступно — останется второе
            }
        }

        return list.ToArray();

        static string? Root()
        {
            try
            {
                return AppContext.BaseDirectory;
            }
            catch
            {
                return null;
            }
        }

        static string? LocalAppData()
        {
            try
            {
                var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return string.IsNullOrEmpty(appData) ? null : Path.Combine(appData, "AL");
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>Где лежат журналы — для сообщения пользователю.</summary>
    public static string Locations => string.Join(Environment.NewLine, Paths);

    /// <summary>
    /// Очистить журнал и поставить заголовок сеанса. Зовётся ОДИН РАЗ за запуск — сразу
    /// после проверки единственности экземпляра (раньше нельзя: второй запуск, который
    /// тут же и завершится, стёр бы журнал работающего сеанса). Заодно вычёркивает из
    /// <see cref="Paths"/> места, куда записать не удалось.
    /// </summary>
    public static void Reset(string? databasePath)
    {
        string head;
        try
        {
            head = new StringBuilder()
                .AppendLine($"=== AL, начало сеанса {DateTime.Now:dd-MM-yyyy HH:mm:ss} ===")
                .AppendLine($"Программа: {AppContext.BaseDirectory}")
                .AppendLine($"База: {databasePath ?? "(не определена)"}")
                .AppendLine($"Система: {Environment.OSVersion}, .NET {Environment.Version}")
                .AppendLine()
                .ToString();
        }
        catch
        {
            // Сведения о среде не собрались — журнал всё равно нужен, хотя бы пустой.
            head = "=== AL, начало сеанса ===" + Environment.NewLine + Environment.NewLine;
        }

        var alive = new List<string>(Paths.Length);

        foreach (var path in Paths)
        {
            try
            {
                // Папку создаёт BuildPaths; здесь повтор на случай, если её успели убрать
                // между запуском и этой минутой. В Write того же делать НЕЛЬЗЯ: он зовётся
                // сотни раз, и обращение к диску на каждой строке — плата ни за что.
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                File.WriteAllText(path, head, Utf8);
                alive.Add(path); // сюда пишется — оставляем
            }
            catch
            {
                // Журнал не должен мешать работе.
            }
        }

        // Если не вышло НИГДЕ, список не трогаем: пусть Write продолжает пытаться (место
        // могло быть занято на миг), а имена в сообщении о сбое хотя бы подскажут, где
        // журнал полагалось искать.
        if (alive.Count > 0)
        {
            Paths = alive.ToArray();
        }
    }

    public static void Write(string what)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff}  {what}{Environment.NewLine}";

        foreach (var path in Paths)
        {
            try
            {
                File.AppendAllText(path, line, Utf8);
            }
            catch
            {
                // Запись событий не должна мешать работе.
            }
        }
    }

    /// <summary>
    /// Записать исключение ЦЕЛИКОМ: тип, сообщение, стек и всю цепочку внутренних. Без стека
    /// сбой неразличим — сообщение «Ссылка на объект не указывает на экземпляр» встречается в
    /// сотне мест.
    /// </summary>
    public static void Exception(string where, Exception? ex)
    {
        var text = new StringBuilder();
        text.AppendLine($"!!! СБОЙ [{where}]");

        var level = 0;
        for (var cur = ex; cur is not null; cur = cur.InnerException, level++)
        {
            var pad = new string(' ', level * 2);
            text.AppendLine($"{pad}{cur.GetType().FullName}: {cur.Message}");
            if (!string.IsNullOrWhiteSpace(cur.StackTrace))
            {
                text.AppendLine(cur.StackTrace);
            }
        }

        Write(text.ToString().TrimEnd());
    }
}
