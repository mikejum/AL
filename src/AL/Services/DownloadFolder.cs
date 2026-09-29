using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AL.Services;

/// <summary>
/// ПАПКИ КОРРЕСПОНДЕНЦИИ — куда программа кладёт выгружаемые пакеты обмена и откуда предлагает
/// брать присланные.
///
/// ПАПОК ДВЕ, ВХОДЯЩАЯ И ИСХОДЯЩАЯ (решение пользователя): в одной куче свои и чужие файлы
/// путаются, а при обмене их набирается много — на каждую передачу и на каждый ответ по файлу.
///
/// ПАПКИ ЗАДАЮТСЯ В ОКНЕ «КОРРЕСПОНДЕНЦИЯ» — там же, где лежат письма (решение пользователя).
/// Не заданы — своё место в корне программы, у каждого своего субъекта отдельно.
///
/// ДОСТАВКА — НЕ ДЕЛО ПРОГРАММЫ УЧЁТА. Она кладёт документ в исходящую папку и берёт присланное
/// из входящей; как файлы попадут к контрагенту — почтой, облаком, флешкой — решает человек.
/// </summary>
public static class DownloadFolder
{
    /// <summary>
    /// ИМЯ ТЕКУЩЕГО СУБЪЕКТА — его подставляет оболочка при смене субъекта. Пусто — субъект
    /// ещё не выбран, и корреспонденция ложится в общую папку.
    ///
    /// Свойством, а не обращением к состоянию программы: папки нужны и там, где о состоянии
    /// знать неоткуда (выгрузка пакета), а тянуть туда всю оболочку ради одного имени незачем.
    /// </summary>
    public static string CurrentSubject { get; set; } = string.Empty;

    /// <summary>
    /// КОРРЕСПОНДЕНЦИЯ ЛЕЖИТ В КОРНЕ ПРОГРАММЫ (решение пользователя): её удобно и посмотреть,
    /// и удалить, и она не теряется среди «Загрузок».
    ///
    /// У КАЖДОГО СВОЕГО СУБЪЕКТА — СВОЯ ПАПКА, иначе выйдет работа из чужого профиля: письма
    /// одного субъекта попадались бы на глаза другому, а принимать чужое нельзя.
    /// </summary>
    public static string Root
    {
        get
        {
            var root = Path.Combine(AppContext.BaseDirectory, "Корреспонденция");

            // ДРУГАЯ БАЗА — ДРУГАЯ ПАПКА, подписанная её именем. Обе копии программы лежат в
            // одном каталоге, и субъекты у них могут зваться одинаково: без этого разделения
            // письма двух баз попали бы в одну папку — то есть ровно то, чего быть не должно.
            // СВОЯ БАЗА ПРОГРАММЫ (готовая версия с exe) подпапки не получает: папка программы и
            // так её собственная, и делить корреспонденцию там не с кем.
            if (AppInstance.IsAlternate && !AppInstance.IsProgramBase)
            {
                root = Path.Combine(root, Safe(AppInstance.BaseName));
            }

            var subject = CurrentSubject.Trim();
            return subject.Length == 0 ? root : Path.Combine(root, Safe(subject));
        }
    }

    /// <summary>
    /// ИНДИВИДУАЛЬНЫЕ ПАПКИ КОНТРАГЕНТОВ — их знает справочник субъектов, а не эта служба.
    /// Ставится при запуске (см. App.OnStartup): папки нужны и там, где о базе знать неоткуда
    /// (выгрузка пакета), а тянуть сюда весь репозиторий ради трёх строк незачем.
    /// </summary>
    public interface IIndividualFolders
    {
        /// <summary>Папка входящих ЭТОГО контрагента (пусто — общая).</summary>
        string? IncomingOf(string counterpartyName);

        /// <summary>Папка исходящих ЭТОМУ контрагенту (пусто — общая).</summary>
        string? OutgoingOf(string counterpartyName);

        /// <summary>Все заданные индивидуальные папки: входящие и исходящие по отдельности.</summary>
        IReadOnlyList<string> All(bool incoming);
    }

    /// <summary>Кто знает индивидуальные папки (null — их не спрашивают: только общие).</summary>
    public static IIndividualFolders? Individual { get; set; }

    /// <summary>
    /// Папка исходящих ДЛЯ ЭТОГО адресата: его собственная, если задана и существует, иначе
    /// общая. Несуществующую не подставляем — диск мог отвалиться, флешку могли вынуть.
    /// </summary>
    public static string OutgoingFor(string? counterpartyName)
        => Own(counterpartyName, incoming: false) ?? Outgoing;

    /// <summary>Папка входящих ОТ ЭТОГО контрагента: его собственная либо общая.</summary>
    public static string IncomingFor(string? counterpartyName)
        => Own(counterpartyName, incoming: true) ?? Incoming;

    /// <summary>
    /// ГДЕ ИСКАТЬ КОРРЕСПОНДЕНЦИЮ: общая папка И ВСЕ индивидуальные (решение пользователя).
    /// Письмо контрагента с индивидуальной папкой в общую не попадёт, и, ограничься Система
    /// общей, оно бы просто не нашлось.
    /// </summary>
    public static IReadOnlyList<string> AllFolders(bool incoming)
    {
        var list = new List<string>();

        void Add(string? path)
        {
            var p = (path ?? string.Empty).Trim();
            if (p.Length == 0 || !Directory.Exists(p))
            {
                return;
            }

            if (!list.Any(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase)))
            {
                list.Add(p);
            }
        }

        Add(incoming ? Incoming : Outgoing);

        if (Individual is { } rules)
        {
            try
            {
                foreach (var p in rules.All(incoming))
                {
                    Add(p);
                }
            }
            catch (Exception ex)
            {
                DebugLog.Exception("индивидуальные папки корреспонденции", ex);
            }
        }

        return list;
    }

    /// <summary>Собственная папка контрагента (null — не задана, не существует или спросить не у кого).</summary>
    private static string? Own(string? counterpartyName, bool incoming)
    {
        var name = (counterpartyName ?? string.Empty).Trim();
        if (name.Length == 0 || Individual is not { } rules)
        {
            return null;
        }

        try
        {
            var path = (incoming ? rules.IncomingOf(name) : rules.OutgoingOf(name) ?? string.Empty)?.Trim();
            return !string.IsNullOrEmpty(path) && Directory.Exists(path) ? path : null;
        }
        catch (Exception ex)
        {
            DebugLog.Exception("папка контрагента", ex);
            return null;
        }
    }

    /// <summary>Обычное место «Загрузок» — запасной вариант прежних настроек.</summary>
    public static string Default
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    /// <summary>
    /// Папка ИСХОДЯЩЕЙ корреспонденции: туда программа кладёт наши накладные и ответы.
    /// </summary>
    public static string Outgoing => Pick("Исходящие");

    /// <summary>
    /// Папка ВХОДЯЩЕЙ корреспонденции: с неё начинается окно выбора файла при загрузке.
    /// </summary>
    public static string Incoming => Pick("Входящие");

    /// <summary>Имя папки без знаков, запрещённых в именах файлов Windows.</summary>
    private static string Safe(string name)
    {
        foreach (var ch in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(ch, '_');
        }

        return name;

    }
    /// <summary>
    /// ПАПКА ЗАДАННОГО ВИДА: названная пользователем — либо своя, в корне программы.
    ///
    /// Задают её в окне «Корреспонденция», рядом со списком писем, — там, где ею и пользуются
    /// (решение пользователя). Прежде она стояла в «Параметрах системы», далеко от дела, и её
    /// путали с папкой контрагента.
    ///
    /// НЕСУЩЕСТВУЮЩУЮ ЗАДАННУЮ ПАПКУ НЕ ПОДСТАВЛЯЕМ: диск мог отвалиться, флешку могли вынуть —
    /// тогда лучше своя, чем отказ выгрузить документ. Свою СОЗДАЁМ: место наше собственное,
    /// ошибиться в нём человек не мог.
    /// </summary>
    private static string Pick(string kind)
    {
        var chosen = (kind == "Входящие"
            ? UserSettings.Current.IncomingFolder
            : UserSettings.Current.OutgoingFolder ?? string.Empty).Trim();

        if (chosen.Length > 0 && Directory.Exists(chosen))
        {
            return chosen;
        }

        var mine = Path.Combine(Root, kind);
        try
        {
            Directory.CreateDirectory(mine);
            return mine;
        }
        catch (Exception ex)
        {
            // Программа в папке только для чтения (Program Files без прав) — отступаем в
            // «Загрузки»: выгрузке нужно куда-то писать.
            DebugLog.Exception($"создание папки корреспонденции «{mine}»", ex);
            return Default;
        }
    }



    /// <summary>
    /// Годится ли путь. Пусто — годится: это «брать обычное место». Проверяем именно
    /// СУЩЕСТВОВАНИЕ: несуществующую папку программа не создаёт — пользователь мог ошибиться
    /// в имени, и тихо заведённая папка-опечатка нашлась бы не скоро.
    /// </summary>
    public static bool IsValid(string? path)
    {
        var p = (path ?? string.Empty).Trim();
        return p.Length == 0 || Directory.Exists(p);
    }
}
