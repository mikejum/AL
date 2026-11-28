using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace AL.Views;

/// <summary>Исходная GIF-иконка среды: кадры готовятся один раз, скрытая иконка не анимируется.</summary>
public sealed class ZeroObjectIcon : Image
{
    private sealed record Frame(BitmapSource Picture, TimeSpan Delay);
    private static readonly Lazy<IReadOnlyList<Frame>> Frames = new(Decode);
    private readonly DispatcherTimer _timer = new();
    private int _index;

    public ZeroObjectIcon()
    {
        Stretch = Stretch.Uniform;
        _timer.Tick += (_, _) =>
        {
            _index = (_index + 1) % Frames.Value.Count;
            ShowFrame();
        };
        Loaded += (_, _) => { ShowFrame(); if (IsVisible) _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && IsLoaded) { ShowFrame(); _timer.Start(); }
            else _timer.Stop();
        };
    }

    private void ShowFrame()
    {
        var frame = Frames.Value[_index];
        Source = frame.Picture;
        _timer.Interval = frame.Delay;
    }

    private static int Number(BitmapMetadata? metadata, string query, int fallback)
    {
        try { return metadata?.GetQuery(query) is { } value ? Convert.ToInt32(value) : fallback; }
        catch (System.NotSupportedException) { return fallback; }
        catch (System.ArgumentException) { return fallback; }
    }

    private static IReadOnlyList<Frame> Decode()
    {
        var resource = Application.GetResourceStream(new Uri("/AL;component/Assets/zero-object.gif", UriKind.Relative))
            ?? throw new InvalidOperationException("Не найдена иконка нулевого объекта.");
        using var stream = resource.Stream;
        var header = new byte[10];
        stream.ReadExactly(header);
        var width = header[6] | header[7] << 8;
        var height = header[8] | header[9] << 8;
        stream.Position = 0;
        var decoder = new GifBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapSource? background = null;
        var result = new List<Frame>();
        foreach (var frame in decoder.Frames)
        {
            var metadata = frame.Metadata as BitmapMetadata;
            var bounds = new Rect(Number(metadata, "/imgdesc/Left", 0), Number(metadata, "/imgdesc/Top", 0), frame.PixelWidth, frame.PixelHeight);
            var previous = background;
            var composed = Paint(width, height, dc =>
            {
                if (previous is not null) dc.DrawImage(previous, new Rect(0, 0, width, height));
                dc.DrawImage(frame, bounds);
            });
            result.Add(new Frame(ClearOuterBackground(composed), TimeSpan.FromMilliseconds(Math.Max(20, Number(metadata, "/grctlext/Delay", 10) * 10))));
            background = Number(metadata, "/grctlext/Disposal", 0) switch
            {
                2 => Paint(width, height, dc =>
                {
                    dc.DrawImage(composed, new Rect(0, 0, width, height));
                    dc.DrawRectangle(Brushes.White, null, bounds);
                }),
                3 => previous,
                _ => composed
            };
        }
        return result;
    }

    // Убираем только белое поле, связанное с краями кадра: внутренний рисунок сохраняется.
    // Благодаря прозрачности голубой фон выделения виден и под самой GIF.
    private static BitmapSource ClearOuterBackground(BitmapSource source)
    {
        var width = source.PixelWidth;
        var height = source.PixelHeight;
        var pixels = new byte[width * height * 4];
        source.CopyPixels(pixels, width * 4, 0);
        var queue = new Queue<int>();
        void Add(int x, int y)
        {
            if (x < 0 || y < 0 || x >= width || y >= height) return;
            var at = (y * width + x) * 4;
            if (pixels[at + 3] == 0 || pixels[at] < 245 || pixels[at + 1] < 245 || pixels[at + 2] < 245) return;
            pixels[at] = pixels[at + 1] = pixels[at + 2] = pixels[at + 3] = 0;
            queue.Enqueue(y * width + x);
        }
        for (var x = 0; x < width; x++) { Add(x, 0); Add(x, height - 1); }
        for (var y = 0; y < height; y++) { Add(0, y); Add(width - 1, y); }
        while (queue.TryDequeue(out var point))
        {
            var x = point % width;
            var y = point / width;
            Add(x - 1, y); Add(x + 1, y); Add(x, y - 1); Add(x, y + 1);
        }
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private static BitmapSource Paint(int width, int height, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            draw(dc);
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}
