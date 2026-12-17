using System;
using System.Windows.Interop;
using CodexMonitor.Core.RateLimits;

namespace CodexMonitor.App.Tray;

internal sealed class TrayController : IDisposable
{
    private const uint ShortId = 1, WeeklyId = 2;
    private const uint OpenCommand = 1, RefreshCommand = 2, UsageCommand = 3, ExitCommand = 4;
    private const int SmallIconWidth = 49; // SM_CXSMICON
    private const int DefaultIconSize = 16;
    private readonly HwndSource source;
    private readonly int taskbarCreated = TrayNative.RegisterWindowMessage("TaskbarCreated");
    private readonly Action toggle;
    private readonly Action open;
    private readonly Action refresh;
    private readonly Action usage;
    private readonly Action exit;
    private RateLimitState state = new();
    private bool canRefresh = true;
    private bool menuOpen;
    private bool disposed;

    public TrayController(Action toggle, Action open, Action refresh, Action usage, Action exit)
    {
        this.toggle = toggle;
        this.open = open;
        this.refresh = refresh;
        this.usage = usage;
        this.exit = exit;

        source = new HwndSource(new HwndSourceParameters("Codex Monitor Tray")
        {
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP, hidden top-level window for shell broadcasts
            ExtendedWindowStyle = 0x80 // WS_EX_TOOLWINDOW
        });
        source.AddHook(WindowMessage);
        Publish();
    }

    public void Update(RateLimitState next)
    {
        canRefresh = next.Status != ConnectionStatus.Loading;
        var changed = !ReferenceEquals(state.Snapshot, next.Snapshot) || state.Freshness != next.Freshness;
        state = next;
        if (changed)
            Publish();
    }

    private void Publish()
    {
        if (disposed)
            return;
        var dpi = TrayNative.GetDpiForWindow(TrayNative.FindWindow("Shell_TrayWnd", null));
        var size = TrayNative.GetSystemMetricsForDpi(SmallIconWidth, dpi == 0 ? 96u : dpi);
        if (size <= 0)
            size = DefaultIconSize;
        var timeZone = TimeZoneInfo.Local;
        Publish(ShortId, TrayPresentation.Create(TrayLimit.Short, state, timeZone), size);
        Publish(WeeklyId, TrayPresentation.Create(TrayLimit.Weekly, state, timeZone), size);
    }

    private void Publish(uint id, TrayBadge badge, int size)
    {
        using var icon = TrayIconRenderer.Render(badge, size);
        if (icon.IsInvalid)
            return;
        var data = new TrayNative.IconData(source.Handle, id)
        {
            Flags = TrayNative.IconFields,
            CallbackMessage = TrayNative.Callback,
            Icon = icon.DangerousGetHandle(),
            Tip = badge.Tooltip.Length <= TrayPresentation.MaximumTooltipLength
                ? badge.Tooltip : badge.Tooltip[..TrayPresentation.MaximumTooltipLength]
        };
        // The Shell copies the icon during the call, so each HICON can be freed when publication returns.
        if (!TrayNative.NotifyIcon(TrayNative.Modify, ref data) && TrayNative.NotifyIcon(TrayNative.Add, ref data))
        {
            data.Version = TrayNative.Version4;
            TrayNative.NotifyIcon(TrayNative.SetVersion, ref data);
        }
    }

    private nint WindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == taskbarCreated || message == TrayNative.DpiChanged)
            source.Dispatcher.InvokeAsync(Publish);
        if (message != TrayNative.Callback || disposed)
            return 0;

        var notification = unchecked((uint)lParam);
        var id = notification >> 16;
        if (id is not (ShortId or WeeklyId))
            return 0;
        var action = (int)(notification & 0xFFFF);
        if (action is TrayNative.LeftButtonUp or TrayNative.KeySelect)
            source.Dispatcher.InvokeAsync(toggle);
        else if (action == TrayNative.ContextMenu)
        {
            var x = unchecked((short)(long)wParam);
            var y = unchecked((short)((long)wParam >> 16));
            source.Dispatcher.InvokeAsync(() => ShowMenu(id, x, y));
        }
        handled = true;
        return 0;
    }

    private void ShowMenu(uint id, int x, int y)
    {
        if (disposed || menuOpen)
            return;
        var menu = TrayNative.CreatePopupMenu();
        if (menu == 0)
            return;

        menuOpen = true;
        uint command;
        try
        {
            if (!TrayNative.AppendMenu(menu, 0, OpenCommand, "Открыть Codex Monitor")
                || !TrayNative.AppendMenu(menu, canRefresh ? 0u : TrayNative.MenuDisabled, RefreshCommand, "Обновить данные")
                || !TrayNative.AppendMenu(menu, 0, UsageCommand, "Открыть страницу лимитов Codex")
                || !TrayNative.AppendMenu(menu, 0, ExitCommand, "Выход"))
                return;
            if (x == -1 && y == -1 && TrayNative.GetCursorPos(out var cursor))
                (x, y) = (cursor.X, cursor.Y);

            TrayNative.SetForegroundWindow(source.Handle);
            command = TrayNative.TrackPopupMenuEx(menu, TrayNative.TrackReturnCommand | TrayNative.TrackRightButton,
                x, y, source.Handle, 0);
            TrayNative.PostMessage(source.Handle, 0, 0, 0);
        }
        finally
        {
            TrayNative.DestroyMenu(menu);
            menuOpen = false;
        }
        switch (command)
        {
            case OpenCommand: open(); break;
            case RefreshCommand when canRefresh: refresh(); break;
            case UsageCommand: usage(); break;
            case ExitCommand: exit(); break;
            case 0:
                var data = new TrayNative.IconData(source.Handle, id);
                TrayNative.NotifyIcon(TrayNative.SetFocus, ref data);
                break;
        }
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        var data = new TrayNative.IconData(source.Handle, ShortId);
        TrayNative.NotifyIcon(TrayNative.Delete, ref data);
        data.Id = WeeklyId;
        TrayNative.NotifyIcon(TrayNative.Delete, ref data);
        source.RemoveHook(WindowMessage);
        source.Dispose();
    }
}
