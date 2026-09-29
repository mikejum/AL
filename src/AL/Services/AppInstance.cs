using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace AL.Services;

/// <summary>
/// КАКУЮ БАЗУ ОТКРЫЛА ЭТА КОПИЯ ПРОГРАММЫ.
///
/// Обычно база одна и вопроса нет. Но AL — программа СЕТЕВАЯ: у каждого своя база, и переписку
/// между двумя базами надо как-то проверять. Второй машины может не быть, а две копии на одной
/// решают дело — при условии, что каждая живёт своей жизнью:
///   • СВОЯ БАЗА — задаётся ключом запуска <c>--base «путь»</c>;
///   • СВОИ НАСТРОЙКИ — иначе копии делили бы текущего субъекта, папки и порт, то есть мешали
///     бы друг другу ровно в том, что и проверяется;
///   • СВОЯ ЗАЩЁЛКА ОДНОГО ЭКЗЕМПЛЯРА — запрет второй копии остаётся, но только НА ТОЙ ЖЕ БАЗЕ:
///     две программы над одним файлом Access — верный способ его испортить.
///
/// Всё различие сводится к КОРОТКОЙ МЕТКЕ пути к базе (см. <see cref="Tag"/>): она входит в имя
/// файла настроек, в имя защёлки и в путь папок корреспонденции.
/// </summary>
public static class AppInstance
{
    /// <summary>Ключ запуска, которым задают другую базу.</summary>
    public const string Switch = "--base";

    /// <summary>
    /// Путь к базе, названный при запуске (пусто — обычная база). Ставится один раз, в самом
    /// начале работы: от него зависят и настройки, и защёлка.
    /// </summary>
    public static string BasePath { get; private set; } = string.Empty;

    /// <summary>Работаем на базе, названной при запуске, а не на обычной.</summary>
    public static bool IsAlternate => BasePath.Length > 0;

    /// <summary>
    /// База — СВОЯ У ПРОГРАММЫ, лежит рядом с ней (в настройках путь вида <c>.\base.accdb</c>).
    /// Так живёт готовая версия с exe: у каждой скопированной папки программы своя база, свои
    /// настройки и своя защёлка, а папки корреспонденции — прямо рядом, без подпапки по имени базы.
    /// </summary>
    public static bool IsProgramBase { get; private set; }

    /// <summary>Отметка пути «рядом с программой» в настройках базы.</summary>
    private static bool IsProgramRelative(string path)
        => path.StartsWith(@".\", StringComparison.Ordinal) || path.StartsWith("./", StringComparison.Ordinal);

    /// <summary>
    /// СВЕРИТЬ БАЗУ, НАЗВАННУЮ ПРИ ЗАПУСКЕ, С НАСТРОЙКОЙ. Зовётся один раз, как только прочитан
    /// appsettings.json (см. App.ConfigureServices), до первого обращения к настройкам и защёлке.
    ///
    /// 1. Обычная база, названная явно (<c>--base</c> с её полным путём), — всё та же обычная база:
    ///    настройки, журнал и защёлка у неё прежние. Иначе два экземпляра сели бы на один файл
    ///    Access, а ради запрета этого защёлка и заведена (решение пользователя, 13.09.2026).
    /// 2. Путь в настройках вида <c>.\base.accdb</c> — база рядом с программой: она и есть «своя»
    ///    (см. <see cref="IsProgramBase"/>). Ключ запуска сильнее настройки: если базу назвали, она.
    /// </summary>
    public static void Settle(string? configuredPath)
    {
        var configured = (configuredPath ?? string.Empty).Trim();
        if (configured.Length == 0)
        {
            return;
        }

        string usual;
        var programBase = false;
        try
        {
            if (Path.IsPathRooted(configured))
            {
                usual = Path.GetFullPath(configured);
            }
            else if (IsProgramRelative(configured))
            {
                usual = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, configured[2..]));
                programBase = true;
            }
            else
            {
                usual = Path.GetFullPath(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AL", configured));
            }
        }
        catch (Exception)
        {
            return; // настройка неразборчива — скажет о ней репозиторий, когда откроет базу
        }

        if (IsAlternate)
        {
            if (string.Equals(BasePath, usual, StringComparison.OrdinalIgnoreCase))
            {
                if (programBase)
                {
                    IsProgramBase = true; // названа своя база программы — она и есть
                }
                else
                {
                    BasePath = string.Empty; // названа обычная база — значит, обычная
                }
            }

            return;
        }

        if (programBase)
        {
            BasePath = usual;
            IsProgramBase = true;
        }
    }

    /// <summary>
    /// Разобрать ключи запуска. Принимается и <c>--base «путь»</c>, и просто путь к файлу
    /// .accdb: перетащить базу на значок программы — самый короткий способ её открыть.
    /// </summary>
    public static void Parse(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            var a = (args[i] ?? string.Empty).Trim();

            if (string.Equals(a, Switch, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                Use(args[i + 1]);
                return;
            }

            if (a.StartsWith(Switch + "=", StringComparison.OrdinalIgnoreCase))
            {
                Use(a[(Switch.Length + 1)..]);
                return;
            }

            if (a.EndsWith(".accdb", StringComparison.OrdinalIgnoreCase))
            {
                Use(a);
                return;
            }
        }
    }

    private static void Use(string? path)
    {
        var p = (path ?? string.Empty).Trim().Trim('"');
        if (p.Length == 0)
        {
            return;
        }

        try
        {
            BasePath = Path.GetFullPath(p);
        }
        catch (Exception)
        {
            // Путь неразборчив — работаем на обычной базе; сказать об этом некому и нечем:
            // разметки ещё нет, а падать из-за ключа запуска нельзя.
        }
    }

    /// <summary>
    /// КОРОТКАЯ МЕТКА базы — восемь знаков от свёртки её пути. Пусто для обычной базы, чтобы у
    /// неё всё осталось на прежних местах: имена файлов и папок не должны меняться оттого, что
    /// у программы появилась возможность открыть другую базу.
    ///
    /// Свёртка, а не сам путь: путь длинен, содержит разделители и двоеточие — в имя файла он
    /// не годится, а метка годится и различает базы надёжно.
    /// </summary>
    public static string Tag
    {
        get
        {
            if (!IsAlternate)
            {
                return string.Empty;
            }

            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(BasePath.ToLowerInvariant()));
            return Convert.ToHexString(bytes.Take(4).ToArray());
        }
    }

    /// <summary>Имя базы без пути и расширения — им подписывают папки, чтобы было видно, чья это почта.</summary>
    public static string BaseName
        => IsAlternate ? Path.GetFileNameWithoutExtension(BasePath) : string.Empty;
}
