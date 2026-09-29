using System;

namespace AL.Services;

/// <summary>
/// Часы приложения — то, что программа считает «сейчас».
///
/// По умолчанию идут по системным часам компьютера. В «Параметрах системы» их можно
/// перевести на произвольную дату-время: тогда от неё считается всё, что берёт
/// текущий момент — время операций по умолчанию, момент отбора текущих объектов и
/// операций, признак просроченного планового объекта, отметки времени в базе.
///
/// Заведены статически, как <see cref="UserSettings"/>: «сейчас» нужно и там, где
/// общего состояния приложения под рукой нет (например, в репозитории). Сохранённый
/// выбор читается сам при первом обращении, поэтому часы не зависят от того, в каком
/// порядке создаются экраны и <see cref="AppState"/>.
/// </summary>
public static class AppClock
{
    /// <summary>Формат даты-времени, принятый в окнах операций.</summary>
    public const string Format = "dd-MM-yyyy HH:mm";

    /// <summary>
    /// ДАЛЁКИЙ МОМЕНТ — 01-01-3000. Единая «бесконечность» для фильтров, которые должны
    /// показывать ВСЁ: список всех операций, списки объектов в операциях (там нужны и плановые
    /// с будущими сроками), верхняя граница периода во «Всех объектах». Значение одно на всю
    /// Систему, чтобы в разных окнах не стояли разные «3000-е».
    /// </summary>
    public static readonly DateTime FarFuture = new(3000, 1, 1);

    private static readonly object Gate = new();
    private static bool _loaded;
    private static bool _useSystemTime = true;
    private static DateTime _custom = DateTime.Now;

    private static void EnsureLoaded()
    {
        lock (Gate)
        {
            if (_loaded)
            {
                return;
            }

            _loaded = true;
            _useSystemTime = UserSettings.Current.UseSystemTime;
            _custom = UserSettings.Current.CustomNow ?? DateTime.Now;
        }
    }

    /// <summary>Идти по системным часам компьютера (по умолчанию — да).</summary>
    public static bool UseSystemTime
    {
        get
        {
            EnsureLoaded();
            return _useSystemTime;
        }

        set
        {
            EnsureLoaded();
            _useSystemTime = value;
        }
    }

    /// <summary>Произвольная дата-время — используется, когда системные часы отключены.</summary>
    public static DateTime Custom
    {
        get
        {
            EnsureLoaded();
            return _custom;
        }

        set
        {
            EnsureLoaded();
            _custom = value;
        }
    }

    /// <summary>Текущий момент по правилам, заданным в параметрах системы.</summary>
    public static DateTime Now => UseSystemTime ? DateTime.Now : Custom;
}
