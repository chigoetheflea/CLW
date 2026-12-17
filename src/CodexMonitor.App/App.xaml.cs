using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using CodexMonitor.App.Tray;
using CodexMonitor.App.ViewModels;
using CodexMonitor.Core.RateLimits;
using CodexMonitor.Infrastructure.Codex;

namespace CodexMonitor.App;

public partial class App : System.Windows.Application
{
    private const string UsageUrl = "https://chatgpt.com/codex/settings/usage";
    private readonly CancellationTokenSource lifetime = new();
    private MainWindow? window;
    private MainWindowViewModel? viewModel;
    private TrayController? tray;
    private Task? refresh;
    private bool exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var path = Environment.GetEnvironmentVariable("CODEX_MONITOR_CODEX_PATH");
        viewModel = new MainWindowViewModel(new RateLimitRefresh(new CodexAppServerSource(path)));
        window = new MainWindow(viewModel, RequestRefresh);
        MainWindow = window;
        tray = new TrayController(ToggleWindow, OpenWindow, RequestRefresh, OpenUsage, ExitApplication);
        viewModel.StateChanged += tray.Update;
        window.Show();
        RequestRefresh();
    }

    private void ToggleWindow()
    {
        if (window is null || exiting)
            return;
        if (window.IsVisible && window.WindowState != WindowState.Minimized)
            window.Hide();
        else
            OpenWindow();
    }

    private void OpenWindow()
    {
        if (window is null || exiting)
            return;
        window.Show();
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        window.Topmost = true;
        window.Activate();
        window.Topmost = false;
        window.Focus();
    }

    private async void RequestRefresh()
    {
        if (viewModel is null || exiting || refresh is { IsCompleted: false })
            return;
        refresh = viewModel.RefreshAsync(lifetime.Token);
        try
        {
            await refresh;
        }
        catch (OperationCanceledException) when (exiting)
        {
        }
    }

    private void OpenUsage()
    {
        try
        {
            using var browser = Process.Start(new ProcessStartInfo(UsageUrl) { UseShellExecute = true });
        }
        catch (Win32Exception)
        {
            OpenWindow();
            MessageBox.Show(window!, "Не удалось открыть страницу лимитов в браузере.", "Codex Monitor",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void ExitApplication()
    {
        if (exiting)
            return;
        exiting = true;
        ReleaseTray();
        await lifetime.CancelAsync();
        try
        {
            if (refresh is not null)
                await refresh;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
        if (window is not null)
            window.AllowClose = true;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        ReleaseTray();
        lifetime.Dispose();
        base.OnExit(e);
    }

    private void ReleaseTray()
    {
        if (tray is null)
            return;
        if (viewModel is not null)
            viewModel.StateChanged -= tray.Update;
        tray.Dispose();
        tray = null;
    }
}
