using System;
using System.ComponentModel;
using System.Windows;
using CodexMonitor.App.ViewModels;

namespace CodexMonitor.App;

public partial class MainWindow : Window
{
    private readonly Action refresh;

    internal MainWindow(MainWindowViewModel viewModel, Action refresh)
    {
        InitializeComponent();
        DataContext = viewModel;
        this.refresh = refresh;
    }

    internal bool AllowClose { get; set; }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => refresh();

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (AllowClose || e.Cancel)
            return;
        e.Cancel = true;
        Hide();
    }
}
