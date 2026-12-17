using CodexMonitor.App.Tray;
using System.Windows.Media;
using Xunit;

namespace CodexMonitor.Tests;

public sealed class TrayIconRendererTests
{
    [Theory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(32)]
    public Task RendersOwnedHandlesAtDifferentTraySizes(int size) => InSta(() =>
    {
        using var first = TrayIconRenderer.Render(new(TrayLimit.Short, "100", TrayColor.Green, false, ""), size);
        using var second = TrayIconRenderer.Render(new(TrayLimit.Weekly, "0", TrayColor.Red, true, ""), size);
        Assert.False(first.IsInvalid);
        Assert.False(second.IsInvalid);
        Assert.NotEqual(first.DangerousGetHandle(), second.DangerousGetHandle());
    });

    [Theory]
    [InlineData(16, "95")]
    [InlineData(16, "100")]
    [InlineData(20, "95")]
    [InlineData(20, "100")]
    [InlineData(24, "95")]
    [InlineData(24, "100")]
    [InlineData(32, "95")]
    [InlineData(32, "100")]
    public Task FillsTheSquareAndCentersNumbersWithInsets(int size, string number) => InSta(() =>
    {
        var image = TrayIconRenderer.RenderBitmap(new(TrayLimit.Short, number, TrayColor.Green, false, ""),
            size, TrayIconPalette.Default);
        var pixels = new byte[size * size * 4];
        image.CopyPixels(pixels, size * 4, 0);
        Assert.All(Enumerable.Range(0, size * size), index => Assert.Equal(255, pixels[index * 4 + 3]));
        var green = TrayIconPalette.Default.Green.Background;
        foreach (var corner in new[] { 0, size - 1, (size - 1) * size, size * size - 1 })
            Assert.Equal(new[] { green.B, green.G, green.R }, pixels[(corner * 4)..(corner * 4 + 3)]);

        var inset = size / 8;
        var ink = (from y in Enumerable.Range(0, size - inset)
                   from x in Enumerable.Range(0, size)
                   where pixels[(y * size + x) * 4 + 2] < green.R - 10
                   select (X: x, Y: y)).ToArray();
        var left = ink.Min(pixel => pixel.X);
        var right = ink.Max(pixel => pixel.X);
        var top = ink.Min(pixel => pixel.Y);
        var bottom = ink.Max(pixel => pixel.Y);

        Assert.InRange(left, inset, size / 4);
        Assert.InRange(right, size * 3 / 4 - 1, size - 1 - inset);
        Assert.InRange(top, inset, size / 3);
        Assert.InRange(bottom, size * 2 / 3 - 1, size - 1 - inset);
        Assert.InRange(Math.Abs(left + right - (size - 1)), 0, 1);
        Assert.InRange(Math.Abs(top + bottom - (size - 1)), 0, 1);
    });

    [Fact]
    public Task AcceptsASeparatePaletteWithoutChangingTheDefault() => InSta(() =>
    {
        var palette = TrayIconPalette.Default with { Green = new(Colors.Navy, Colors.White) };
        var image = TrayIconRenderer.RenderBitmap(new(TrayLimit.Weekly, "99", TrayColor.Green, false, ""), 16, palette);
        var pixel = new byte[4];
        image.CopyPixels(new System.Windows.Int32Rect(0, 0, 1, 1), pixel, 4, 0);
        Assert.Equal(new byte[] { 128, 0, 0, 255 }, pixel);
        Assert.Equal(Color.FromRgb(0x8B, 0xDB, 0xA4), TrayIconPalette.Default.Green.Background);
    });

    private static async Task InSta(Action check)
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                check();
                result.SetResult();
            }
            catch (Exception error)
            {
                result.SetException(error);
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await result.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
