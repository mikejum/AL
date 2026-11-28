using AL.Services;

namespace AL.Tests;

/// <summary>
/// ПОКАЗ «ОБЪЁМА», «ДЛИНЫ», «ПЛОЩАДИ» НА ВРЕМЯ ТЕСТА (этап 5 «новых измерителей», 02.10.2026): по
/// умолчанию поля скрыты, и окна, где у участников таких величин нет (ввод по названию, итог
/// плавки, выбор формата), их не показывают. Тесты новых измерителей включают показ сами и
/// возвращают прежнее при уходе. Классы с ним – в коллекции «Настройки программы».
/// </summary>
public sealed class MeasuresShown : IDisposable
{
    private readonly bool _volume = UserSettings.Current.ShowVolume;
    private readonly bool _length = UserSettings.Current.ShowLength;
    private readonly bool _area = UserSettings.Current.ShowArea;

    public MeasuresShown(bool show = true)
    {
        UserSettings.Current.ShowVolume = show;
        UserSettings.Current.ShowLength = show;
        UserSettings.Current.ShowArea = show;
    }

    public void Dispose()
    {
        UserSettings.Current.ShowVolume = _volume;
        UserSettings.Current.ShowLength = _length;
        UserSettings.Current.ShowArea = _area;
    }
}
