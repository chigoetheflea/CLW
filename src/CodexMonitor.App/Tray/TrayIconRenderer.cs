using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CodexMonitor.App.Tray;

internal static class TrayIconRenderer
{
    private const double ReferenceSize = 16;
    private const double ReferenceInset = 2;
    private static readonly Typeface Digits = new(new FontFamily("Segoe UI"), FontStyles.Normal,
        FontWeights.Medium, FontStretches.Normal);

    public static TrayNative.IconHandle Render(TrayBadge badge, int size, TrayIconPalette? palette = null)
    {
        var image = RenderBitmap(badge, size, palette ?? TrayIconPalette.Default);
        var resource = BitmapResource(image, size);
        return TrayNative.CreateIconFromResourceEx(resource, (uint)resource.Length, true, 0x00030000, size, size, 0);
    }

    internal static BitmapSource RenderBitmap(TrayBadge badge, int size, TrayIconPalette palette)
    {
        var colors = palette.For(badge.Color);
        var background = new SolidColorBrush(colors.Background);
        var foreground = new SolidColorBrush(colors.Foreground);
        var pixelScale = size / ReferenceSize;
        var inset = pixelScale * ReferenceInset;
        var numberSize = size - 2 * inset;
        var visual = new DrawingVisual();
        using (var draw = visual.RenderOpen())
        {
            draw.DrawRectangle(background, null, new Rect(0, 0, size, size));

            var text = new FormattedText(badge.Number, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                Digits, size, foreground, 1);
            var glyphs = text.BuildGeometry(new Point());
            var bounds = glyphs.Bounds;
            var scale = numberSize / Math.Max(bounds.Width, bounds.Height);
            var x = (size - bounds.Width * scale) / 2 - bounds.Left * scale;
            var y = (size - bounds.Height * scale) / 2 - bounds.Top * scale;
            draw.PushTransform(new MatrixTransform(scale, 0, 0, scale, x, y));
            draw.DrawGeometry(foreground, null, glyphs);
            draw.Pop();

            var stroke = Math.Max(1, Math.Round(pixelScale));
            var markY = size - Math.Floor(inset);
            if (badge.Limit == TrayLimit.Short)
                draw.DrawRectangle(foreground, null, new Rect(5 * pixelScale, markY, 6 * pixelScale, stroke));
            else
            {
                draw.DrawRectangle(foreground, null, new Rect(4 * pixelScale, markY, 3 * pixelScale, stroke));
                draw.DrawRectangle(foreground, null, new Rect(9 * pixelScale, markY, 3 * pixelScale, stroke));
            }
            if (badge.Stale)
            {
                var marker = Math.Floor(inset);
                draw.DrawRectangle(foreground, null, new Rect(size - marker, 0, marker, marker));
            }
        }

        var image = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        return image;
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
