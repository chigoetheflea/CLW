using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CodexMonitor.App.Tray;

internal static class TrayIconRenderer
{
    private const int Canvas = 16;
    private static readonly Typeface Digits = new(new FontFamily("Segoe UI"), FontStyles.Normal,
        FontWeights.Bold, FontStretches.Normal);

    public static TrayNative.IconHandle Render(TrayBadge badge, int size)
    {
        var visual = new DrawingVisual();
        using (var draw = visual.RenderOpen())
        {
            draw.PushTransform(new ScaleTransform(size / (double)Canvas, size / (double)Canvas));
            var (background, foreground) = badge.Color switch
            {
                TrayColor.Green => (0x8BDBA4u, Brushes.Black),
                TrayColor.Yellow => (0xFFE377u, Brushes.Black),
                TrayColor.Orange => (0xFFAE68u, Brushes.Black),
                TrayColor.Red => (0xB6223Cu, Brushes.White),
                _ => (0x606975u, Brushes.White)
            };
            var fill = new SolidColorBrush(Color.FromRgb((byte)(background >> 16), (byte)(background >> 8), (byte)background));
            var radius = badge.Limit == TrayLimit.Short ? 2 : 5;
            draw.DrawRoundedRectangle(fill, null, new Rect(0.5, 0.5, 15, 15), radius, radius);

            var text = new FormattedText(badge.Number, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                Digits, 14, foreground, size / (double)Canvas);
            var glyphs = text.BuildGeometry(new Point());
            var bounds = glyphs.Bounds;
            var scale = Math.Min(1, Math.Min(13 / bounds.Width, 9.5 / bounds.Height));
            draw.PushTransform(new ScaleTransform(scale, scale));
            draw.PushTransform(new TranslateTransform(8 / scale - bounds.X - bounds.Width / 2,
                6.7 / scale - bounds.Y - bounds.Height / 2));
            draw.DrawGeometry(foreground, null, glyphs);
            draw.Pop();
            draw.Pop();

            if (badge.Limit == TrayLimit.Short)
                draw.DrawRectangle(foreground, null, new Rect(5, 13, 6, 1));
            else
            {
                draw.DrawRectangle(foreground, null, new Rect(4, 13, 3, 1));
                draw.DrawRectangle(foreground, null, new Rect(9, 13, 3, 1));
            }
            if (badge.Stale)
            {
                draw.DrawRectangle(Brushes.Black, null, new Rect(11.5, 0, 4.5, 4.5));
                draw.DrawRectangle(Brushes.White, null, new Rect(13, 1, 2, 2));
            }
        }

        var image = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        var resource = BitmapResource(image, size);
        return TrayNative.CreateIconFromResourceEx(resource, (uint)resource.Length, true, 0x00030000, size, size, 0);
    }

    private static byte[] BitmapResource(BitmapSource image, int size)
    {
        var stride = size * 4;
        var maskStride = (size + 31) / 32 * 4;
        var pixels = new byte[size * stride];
        image.CopyPixels(pixels, stride, 0);

        // A 32-bit icon resource contains a bottom-up color bitmap followed by a 1-bit AND mask.
        using var buffer = new MemoryStream(40 + pixels.Length + size * maskStride);
        using var writer = new BinaryWriter(buffer);
        writer.Write(40);
        writer.Write(size);
        writer.Write(size * 2);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(0);
        writer.Write(pixels.Length + size * maskStride);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);
        writer.Write(0);
        for (var row = size - 1; row >= 0; row--)
            writer.Write(pixels, row * stride, stride);
        var mask = new byte[maskStride];
        for (var row = size - 1; row >= 0; row--)
        {
            Array.Clear(mask);
            for (var x = 0; x < size; x++)
            {
                if (pixels[row * stride + x * 4 + 3] == 0)
                    mask[x / 8] |= (byte)(0x80 >> (x % 8));
            }
            writer.Write(mask);
        }
        return buffer.ToArray();
    }
}
