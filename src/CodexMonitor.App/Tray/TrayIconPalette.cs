using System.Windows.Media;

namespace CodexMonitor.App.Tray;

internal readonly record struct TrayIconColors(Color Background, Color Foreground);

internal sealed record TrayIconPalette(
    TrayIconColors Green, TrayIconColors Yellow, TrayIconColors Orange,
    TrayIconColors Red, TrayIconColors Unavailable)
{
    public static TrayIconPalette Default { get; } = new(
        new(Color.FromRgb(0x8B, 0xDB, 0xA4), Colors.Black),
        new(Color.FromRgb(0xFF, 0xE3, 0x77), Colors.Black),
        new(Color.FromRgb(0xFF, 0xAE, 0x68), Colors.Black),
        new(Color.FromRgb(0xB6, 0x22, 0x3C), Colors.White),
        new(Color.FromRgb(0x60, 0x69, 0x75), Colors.White));

    public TrayIconColors For(TrayColor color) => color switch
    {
        TrayColor.Green => Green,
        TrayColor.Yellow => Yellow,
        TrayColor.Orange => Orange,
        TrayColor.Red => Red,
        _ => Unavailable
    };
}
