using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AL.Services;

namespace AL.Views;

/// <summary>
/// Окно «Картинка объекта: …» – картинка в круглую иконку (решения пользователя, 06.10.2026): масштаб и фокус.
/// Показывается встроенным окном (<see cref="IShellHost.ShowModal"/>); «Сохранить» – <see cref="Result"/>.
/// </summary>
public partial class PictureCropPanel : UserControl
{
    /// <summary>Сторона поля кадрирования и поперечник круга (как в разметке).</summary>
    public const double View = 400, Circle = 320;

    /// <summary>Наименьший масштаб – доля от «вся картинка в круге».</summary>
    public const double MinZoom = 0.25;

    private readonly BitmapSource _source;
    private readonly IShellHost? _shell;
    private readonly double _w, _h;
    private double _scale, _x, _y;
    private Point? _dragFrom;
    private bool _syncing;

    /// <summary>Фон картинки (по её краю, ObjectPictures.BackgroundOf); null – прозрачный.</summary>
    public Color? PictureBackground { get; }

    /// <summary>Готовая иконка (квадрат <see cref="ObjectPictures.Size"/>) после «Сохранить».</summary>
    public BitmapSource? Result { get; private set; }

    public PictureCropPanel(BitmapSource source, string objectName, IShellHost? shell)
    {
        InitializeComponent();
        _source = source;
        _shell = shell;
        // Размер – в ТОЧКАХ картинки: у JPEG с 72 точками на дюйм собственный размер WPF был бы иным.
        _w = source.PixelWidth;
        _h = source.PixelHeight;
        Picture.Source = source;
        // ФОН КРУГА – КАК У КАРТИНКИ (решение пользователя, 06.10.2026): не покрытое картинкой заливается им и в поле
        // кадрирования, и в иконке. Прозрачный фон в поле показан белым – как список иконок под ним.
        PictureBackground = ObjectPictures.BackgroundOf(source);
        Viewport.Background = new SolidColorBrush(PictureBackground ?? Colors.White);
        Picture.Width = _w;
        Picture.Height = _h;
        Header.Text = Lang.T("Картинка объекта") + ": " + objectName;
        // Подсказка – кодом: запятые в тексте расширение разметки {views:Loc …} читает как разделители.
        HintText.Text = Lang.T("Колёсико мыши или ползунок – масштаб, перетаскивание мышью – что окажется в круге. В иконку попадёт то, что внутри круга.");

        // Ползунок – во сколько раз крупнее «заполняет круг»: от четверти «вся картинка в круге» до восьмикратного.
        // ПОСЛЕ «ВПИСАТЬ» УМЕНЬШАТЬ ЕЩЁ МОЖНО (решение пользователя, 06.10.2026): у квадратной картинки «вписать» и
        // «вся в круге» совпадали, и ползунок стоял в крайнем левом положении. Вокруг уменьшенной – фон картинки.
        // Пределы ставятся при запрете обратной связи: смена предела двигает ползунок, а масштаба ещё нет.
        _syncing = true;
        ZoomSlider.Maximum = 8;
        ZoomSlider.Minimum = MinZoom * Math.Min(_w, _h) / Math.Max(_w, _h);
        _syncing = false;
        Fit();
    }

    /// <summary>Положение и наименьшее значение ползунка масштаба (для проверок).</summary>
    public (double Value, double Minimum) Zoom => (ZoomSlider.Value, ZoomSlider.Minimum);

    /// <summary>Масштаб, при котором картинка заполняет круг.</summary>
    private double CoverScale => Circle / Math.Max(1, Math.Min(_w, _h));

    /// <summary>Картинка заполняет круг, по центру.</summary>
    public void Fit()
    {
        _scale = CoverScale;
        _x = (View - _w * _scale) / 2;
        _y = (View - _h * _scale) / 2;
        Apply();
    }

    /// <summary>Сдвиг и масштаб (для проверок): картинка в координатах поля кадрирования.</summary>
    public void Place(double scale, double x, double y)
    {
        _scale = scale;
        _x = x;
        _y = y;
        Apply();
    }

    private void Apply()
    {
        Canvas.SetLeft(Picture, _x);
        Canvas.SetTop(Picture, _y);
        Picture.RenderTransform = new ScaleTransform(_scale, _scale);
        _syncing = true;
        try
        {
            ZoomSlider.Value = _scale / CoverScale;
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>Изменить масштаб, не сдвигая точку <paramref name="at"/> поля.</summary>
    private void ZoomTo(double scale, Point at)
    {
        scale = Math.Clamp(scale, ZoomSlider.Minimum * CoverScale, ZoomSlider.Maximum * CoverScale);
        _x = at.X - (at.X - _x) * scale / _scale;
        _y = at.Y - (at.Y - _y) * scale / _scale;
        _scale = scale;
        Apply();
    }

    /// <summary>Иконка: квадрат вокруг круга, <see cref="ObjectPictures.Size"/> точек; вне картинки – прозрачно.</summary>
    public BitmapSource Render()
    {
        var size = ObjectPictures.Size;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(size / Circle, size / Circle));
            dc.PushTransform(new TranslateTransform(-(View - Circle) / 2, -(View - Circle) / 2));
            if (PictureBackground is { } fill)
            {
                dc.DrawRectangle(new SolidColorBrush(fill), null, new Rect(0, 0, View, View));
            }

            dc.DrawImage(_source, new Rect(_x, _y, _w * _scale, _h * _scale));
        }

        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => Focus();

    private void OnViewportDown(object sender, MouseButtonEventArgs e)
    {
        _dragFrom = e.GetPosition(Viewport);
        Viewport.CaptureMouse();
        e.Handled = true;
    }

    private void OnViewportMove(object sender, MouseEventArgs e)
    {
        if (_dragFrom is not { } from || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var now = e.GetPosition(Viewport);
        _x += now.X - from.X;
        _y += now.Y - from.Y;
        _dragFrom = now;
        Apply();
    }

    private void OnViewportUp(object sender, MouseButtonEventArgs e)
    {
        _dragFrom = null;
        Viewport.ReleaseMouseCapture();
    }

    private void OnViewportWheel(object sender, MouseWheelEventArgs e)
    {
        ZoomTo(_scale * (e.Delta > 0 ? 1.1 : 1 / 1.1), e.GetPosition(Viewport));
        e.Handled = true;
    }

    private void OnZoomSlider(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_syncing && _w > 0 && _scale > 0)
        {
            ZoomTo(e.NewValue * CoverScale, new Point(View / 2, View / 2));
        }
    }

    private void OnFit(object sender, RoutedEventArgs e) => Fit();

    private void OnSave(object sender, RoutedEventArgs e) => Accept();

    /// <summary>«Сохранить»: иконка готова, окно закрывается с «да».</summary>
    public void Accept()
    {
        Result = Render();
        _shell?.CloseModal(true);
    }

    private void OnBack(object sender, RoutedEventArgs e) => _shell?.CloseModal(false);

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            _shell?.CloseModal(false);
        }
    }
}
