using AL.Data;

namespace AL.Services;

/// <summary>
/// НАЗВАНИЯ АБСТРАКТНОГО ФОРМАТА (решение пользователя, 04.10.2026) – для значка «Фт» и запретов окон.
/// Абстрактный хранится в количестве, и по числам его не отличить от штучного: окнам нужен эталон
/// названия. Набор читается одним запросом и перечитывается, когда эталон изменился
/// (<see cref="ObjectTraits.Version"/>). Не заведён (тесты без программы) – набор пуст: значки
/// покажутся штучными, а запреты всё равно сверит база.
/// </summary>
public static class AbstractNames
{
    private static IReferenceRepository? _repo;
    private static int _version = int.MinValue;
    private static HashSet<string> _names = new(StringComparer.CurrentCultureIgnoreCase);

    // Субъектные названия (05.10.2026) – тем же порядком: по числам их тоже не отличить от штучных.
    private static HashSet<string> _subjects = new(StringComparer.CurrentCultureIgnoreCase);
    private static readonly object Gate = new();

    /// <summary>Подключить к базе (App.OnStartup, рядом с MoneyObjectNotice).</summary>
    public static void Init(IReferenceRepository repo)
    {
        lock (Gate)
        {
            _repo = repo;
            _version = int.MinValue;
        }
    }

    /// <summary>Все абстрактные названия (нормализованные).</summary>
    public static IReadOnlyCollection<string> All
    {
        get
        {
            lock (Gate)
            {
                Refresh();
                return _names;
            }
        }
    }

    /// <summary>Абстрактное ли название.</summary>
    public static bool Contains(string? name)
    {
        var n = TextNorm.Normalize(name ?? string.Empty);
        if (n.Length == 0)
        {
            return false;
        }

        lock (Gate)
        {
            Refresh();
            return _names.Contains(n);
        }
    }

    /// <summary>Субъектное ли название (люди: свои и работники; 05.10.2026).</summary>
    public static bool IsSubject(string? name)
    {
        var n = TextNorm.Normalize(name ?? string.Empty);
        if (n.Length == 0)
        {
            return false;
        }

        lock (Gate)
        {
            Refresh();
            return _subjects.Contains(n);
        }
    }

    /// <summary>Код значка «Фт»: штучный (0) с абстрактным названием – 6, с субъектным – 7, прочие – как есть.</summary>
    public static int TypeCode(int code, string? name)
        => code != Measures.Qty.Code ? code
            : Contains(name) ? Measures.AbstractCode
            : IsSubject(name) ? Measures.SubjectCode
            : code;

    private static void Refresh()
    {
        if (_repo is null || _version == ObjectTraits.Version)
        {
            return;
        }

        _version = ObjectTraits.Version;
        _names = new HashSet<string>(_repo.GetAbstractNames(), StringComparer.CurrentCultureIgnoreCase);
        _subjects = new HashSet<string>(_repo.GetSubjectNames(), StringComparer.CurrentCultureIgnoreCase);
    }
}
