using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using CodexMonitor.App.ViewModels;
using CodexMonitor.Core.RateLimits;
using CodexMonitor.Infrastructure.Codex;

namespace CodexMonitor.App;

public partial class MainWindow : Window
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly MainWindowViewModel viewModel;
    private Task? refresh;
    private bool closing;

    public MainWindow()
    {
        InitializeComponent();
        var path = Environment.GetEnvironmentVariable("CODEX_MONITOR_CODEX_PATH");
        viewModel = new MainWindowViewModel(new RateLimitRefresh(new CodexAppServerSource(path)));
        DataContext = viewModel;
        Loaded += OnFirstLoad;
    }

    private async void OnFirstLoad(object sender, RoutedEventArgs e)
    {
        Loaded -= OnFirstLoad;
        await RefreshAsync();
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async Task RefreshAsync()
    {
        if (closing || refresh is { IsCompleted: false })
            return;
        refresh = viewModel.RefreshAsync(lifetime.Token);
        try
        {
            await refresh;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || refresh is not { IsCompleted: false } pending)
            return;

        e.Cancel = true;
        if (closing)
            return;
        closing = true;
        await lifetime.CancelAsync();
        try
        {
            await pending;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
        }
        await Dispatcher.InvokeAsync(Close);
    }

    protected override void OnClosed(EventArgs e)
    {
        lifetime.Dispose();
        base.OnClosed(e);
    }
}
