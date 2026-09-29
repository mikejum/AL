using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace AL.Views;

/// <summary>
/// ПОДСВЕТКА ЗАБЛОКИРОВАННОГО ОТБОРА. На вход — «отбор доступен пользователю»: false означает,
/// что значение навязано операцией. Такой отбор и подсвечиваем — РОЗОВОЙ рамкой вокруг значка:
/// пользователю важно видеть, ПО ЧЕМУ отобран список и почему он не может это изменить.
///
/// РОЗОВАЯ, А НЕ ЖЁЛТАЯ (решение пользователя): жёлтая досталась отбору, который пользователь
/// задал САМ и может снять, — цвета теперь различают «я так отобрал» и «так велела операция».
/// Отбор без критерия рамки не получает вовсе (см. FilterMarkConverter).
/// </summary>
public sealed class LockHighlightConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool enabled && !enabled ? FilterMarkConverter.Locked : Brushes.Transparent;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}
