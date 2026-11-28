using System.Runtime.InteropServices;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AL.Services;

namespace AL.Views;

/// <summary>Готовая картинка объекта в системном курсоре: движение не требует кадров WPF.</summary>
internal sealed class ObjectDragFeedback
{
    private static readonly Pen Outline = FrozenPen(Brushes.Gray, 1.5);
    private static readonly Pen Allowed = FrozenPen(Brushes.ForestGreen, 2);
    private static readonly Pen Forbidden = FrozenPen(Brushes.Firebrick, 2);

    private readonly FrameworkElement _root;
    private readonly Brush _front;
    private readonly ImageSource? _formatIcon;
    private readonly bool _small;
    private readonly bool _blankWithControl;
    private readonly int _behind;
    private readonly DrawingVisual _preview = new();
    private bool _allowed;
    private bool _blank;
    private readonly Cursor[] _cursors = new Cursor[4];

    private ObjectDragFeedback(FrameworkElement root, Brush front, int count, bool small, ImageSource? formatIcon,
        bool blankWithControl)
    {
        _root = root;
        _front = front;
        _formatIcon = formatIcon;
        _small = small;
        _blankWithControl = blankWithControl;
        _blank = blankWithControl && (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        _behind = Math.Clamp(count - 1, 0, 2);
        var dpi = VisualTreeHelper.GetDpi(root).PixelsPerDip;
        for (var i = 0; i < (_blankWithControl ? 4 : 2); i++)
        {
            _allowed = (i & 1) != 0;
            _blank = (i & 2) != 0;
            DrawPreview();
            _cursors[i] = CreateCursor(dpi);
        }
        _allowed = false;
        _blank = blankWithControl && (Keyboard.Modifiers & ModifierKeys.Control) != 0;
    }

    public static void Run(DependencyObject source, DataObject data, DragDropEffects effects,
        string? name, int? format, int count, bool small, bool blankWithControl)
    {
        if (count == 0 || Window.GetWindow(source)?.Content is not FrameworkElement root)
        {
            DragDrop.DoDragDrop(source, data, effects);
            return;
        }

        var image = ObjectPictures.Load(name);
        Brush front = image is null ? Brushes.WhiteSmoke : new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        var formatIcon = image is null && format is int code ? RenderFormatIcon(root, code) : null;
        var feedback = new ObjectDragFeedback(root, front, count, small, formatIcon, blankWithControl);
        DragDrop.AddGiveFeedbackHandler(source, feedback.OnFeedback);
        DragDrop.AddQueryContinueDragHandler(source, feedback.OnQueryContinueDrag);
        try
        {
            DragDrop.DoDragDrop(source, data, effects);
        }
        finally
        {
            DragDrop.RemoveQueryContinueDragHandler(source, feedback.OnQueryContinueDrag);
            DragDrop.RemoveGiveFeedbackHandler(source, feedback.OnFeedback);
            Mouse.UpdateCursor();
            foreach (var cursor in feedback._cursors) cursor?.Dispose();
        }
    }

    private static ImageSource? RenderFormatIcon(FrameworkElement root, int code)
    {
        if (root.TryFindResource(FormattableString.Invariant($"ObjectTypeIcon.{code}")) is not DataTemplate template
            || template.LoadContent() is not FrameworkElement glyph)
        {
            return null;
        }

        glyph.DataContext = new ObjectTypeHolder(code);
        var bounds = new Rect(0, 0, 16, 16);
        glyph.Measure(bounds.Size);
        glyph.Arrange(bounds);
        glyph.UpdateLayout();
        var bitmap = new RenderTargetBitmap(32, 32, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(glyph);
        bitmap.Freeze();
        return bitmap;
    }

    private void OnFeedback(object sender, GiveFeedbackEventArgs e)
    {
        if (PresentationSource.FromVisual(_root) is null || !GetCursorPos(out var cursor))
        {
            return;
        }

        var point = _root.PointFromScreen(new Point(cursor.X, cursor.Y));
        if (!new Rect(_root.RenderSize).Contains(point))
        {
            return;
        }

        _allowed = (e.Effects & (DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link)) != 0;
        e.UseDefaultCursors = false;
        e.Handled = true;
        Mouse.SetCursor(_cursors[(_blank ? 2 : 0) | (_allowed ? 1 : 0)]);
    }

    private void OnQueryContinueDrag(object sender, QueryContinueDragEventArgs e)
    {
        var blank = _blankWithControl && (e.KeyStates & DragDropKeyStates.ControlKey) != 0;
        if (_blank != blank)
        {
            _blank = blank;
        }
    }

    private void DrawPreview()
    {
        using var dc = _preview.RenderOpen();
        var center = new Point();
        var radius = _small ? 11d : 30d;
        dc.PushOpacity(RowIconLookConverter.DepartedIconOpacity);
        for (var i = _blank ? 0 : _behind; i > 0; i--)
        {
            var offset = i * (_small ? 1.5 : 3);
            dc.DrawEllipse(Brushes.Gainsboro, Outline, new Point(center.X + offset, center.Y + offset), radius, radius);
        }

        dc.DrawEllipse(Brushes.WhiteSmoke, null, center, radius, radius);
        dc.DrawEllipse(_blank ? Brushes.WhiteSmoke : _front, Outline, center, radius, radius);
        if (!_blank && _formatIcon is not null)
        {
            var size = _small ? 13d : 30d;
            dc.DrawImage(_formatIcon, new Rect(center.X - size / 2, center.Y - size / 2, size, size));
        }
        dc.Pop();
        if (_small)
        {
            dc.PushTransform(new ScaleTransform(0.45, 0.45, center.X, center.Y));
        }
        dc.DrawEllipse(Brushes.White, null, center, 9, 9);
        if (_allowed)
        {
            dc.DrawLine(Allowed, new Point(center.X - 4, center.Y), new Point(center.X + 4, center.Y));
            dc.DrawLine(Allowed, new Point(center.X, center.Y - 4), new Point(center.X, center.Y + 4));
        }
        else
        {
            dc.DrawEllipse(null, Forbidden, center, 5.5, 5.5);
            dc.DrawLine(Forbidden, new Point(center.X - 3.8, center.Y - 3.8),
                new Point(center.X + 3.8, center.Y + 3.8));
        }
        if (_small)
        {
            dc.Pop();
        }
    }

    private Cursor CreateCursor(double dpi)
    {
        var radius = _small ? 11d : 30d;
        var origin = radius + 2;
        var size = origin * 2 + (_small ? 3 : 6);
        var scale = Math.Min(dpi, 256 / size);
        var pixels = (int)Math.Ceiling(size * scale);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(origin, origin));
            dc.DrawDrawing(_preview.Drawing);
        }
        var bitmap = new RenderTargetBitmap(pixels, pixels, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return CursorFromBitmap(bitmap, (int)Math.Round(origin * scale), (int)Math.Round(origin * scale));
    }

    // CUR с 32-битным DIB и AND-маской: прозрачность и размер задаются при начале переноса.
    private static Cursor CursorFromBitmap(BitmapSource bitmap, int hotX, int hotY)
    {
        var image = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        var width = image.PixelWidth;
        var height = image.PixelHeight;
        var stride = width * 4;
        var pixels = new byte[stride * height];
        image.CopyPixels(pixels, stride, 0);
        var maskStride = ((width + 31) / 32) * 4;
        var imageSize = 40 + pixels.Length + maskStride * height;
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write((ushort)0); writer.Write((ushort)2); writer.Write((ushort)1);
            writer.Write((byte)(width == 256 ? 0 : width));
            writer.Write((byte)(height == 256 ? 0 : height));
            writer.Write((ushort)0); writer.Write((ushort)hotX); writer.Write((ushort)hotY);
            writer.Write(imageSize); writer.Write(22);
            writer.Write(40); writer.Write(width); writer.Write(height * 2);
            writer.Write((ushort)1); writer.Write((ushort)32);
            writer.Write(0); writer.Write(pixels.Length);
            writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(0);
            for (var y = height - 1; y >= 0; y--) writer.Write(pixels, y * stride, stride);
            var mask = new byte[maskStride];
            for (var y = height - 1; y >= 0; y--)
            {
                Array.Clear(mask);
                for (var x = 0; x < width; x++)
                    if (pixels[y * stride + x * 4 + 3] == 0) mask[x / 8] |= (byte)(0x80 >> (x % 8));
                writer.Write(mask);
            }
        }
        stream.Position = 0;
        return new Cursor(stream);
    }

    private static Pen FrozenPen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness);
        pen.Freeze();
        return pen;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenPoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out ScreenPoint point);
}
