using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using AL.Services;

namespace AL.Views;

/// <summary>
/// Круг плитки «Иконок» (решение пользователя, 06.10.2026): значения – название объекта и номер изменения картинок
/// (<see cref="ObjectPictures.Version"/>: при смене картинок привязка пересчитывается). Параметр «brush» – заливка круга
/// (картинка из pics либо прежний серый), «icon» – видимость значка «Фт» (только без картинки).
/// </summary>
public sealed class ObjectPictureConverter : IMultiValueConverter
{
    private static readonly Brush Plain = Freeze(new SolidColorBrush(Color.FromRgb(0xF2, 0xF2, 0xF2)));

    private static Brush Freeze(Brush b)
    {
        b.Freeze();
        return b;
    }

    /// <summary>
    /// ЗАЛИВКА НАЗВАНИЯ – ИЗ ПАМЯТИ (решение пользователя, 10.10.2026; тест 211): прежде каждая иконка дважды (заливка и значок)
    /// спрашивала диск – есть ли файл и его дата; прокрутка на страницу – 50–185 мс одних обращений к диску. Теперь на название –
    /// одна кисть (null – картинки нет), общая для всех его иконок; память сбрасывается с номером изменения картинок
    /// (<see cref="ObjectPictures.Version"/> растёт при всякой их записи, удалении, переносе). Файл, подменённый в pics мимо
    /// программы, виден после следующего изменения картинок или перезапуска.
    /// </summary>
    private static readonly System.Collections.Generic.Dictionary<string, Brush?> Memo = new(StringComparer.OrdinalIgnoreCase);

    private static int _version = -1;

    private static Brush? BrushOf(string name)
    {
        if (_version != ObjectPictures.Version)
        {
            Memo.Clear();
            _version = ObjectPictures.Version;
        }

        if (!Memo.TryGetValue(name, out var brush))
        {
            var image = name.Length > 0 ? ObjectPictures.Load(name) : null;
            brush = image is null ? null : Freeze(new ImageBrush(image) { Stretch = Stretch.UniformToFill });
            Memo[name] = brush;
        }

        return brush;
    }

    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        var brush = values.Length > 0 && values[0] is string name ? BrushOf(name.Trim()) : null;
        if (parameter as string == "icon")
        {
            return brush is null ? Visibility.Visible : Visibility.Collapsed;
        }

        return brush ?? Plain;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// НОМЕР ИЗМЕНЕНИЯ КАРТИНОК ДЛЯ ПРИВЯЗОК ИКОНОК (решение пользователя, 10.10.2026; тест 211): один на программу. Прежде иконка
/// брала его у модели окна через поиск предка (DataContext.PictureVersion списка) – четыре такие привязки на иконку, и при
/// всякой смене модели (смена действия в окне выбора) все они пересчитывались у каждой видимой иконки. Статический источник
/// смены модели не замечает и извещает только о смене картинок.
/// </summary>
public sealed class PictureVersionSource : System.ComponentModel.INotifyPropertyChanged
{
    public static PictureVersionSource Instance { get; } = new();

    private PictureVersionSource()
    {
        ObjectPictures.Changed += () => PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Version)));
    }

    public int Version => ObjectPictures.Version;

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
}
