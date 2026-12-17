using CodexMonitor.App.Tray;
using Xunit;

namespace CodexMonitor.Tests;

public sealed class TrayIconRendererTests
{
    [Theory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(32)]
    public async Task RendersOwnedHandlesAtDifferentTraySizes(int size)
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                using var first = TrayIconRenderer.Render(new(TrayLimit.Short, "100", TrayColor.Green, false, ""), size);
                using var second = TrayIconRenderer.Render(new(TrayLimit.Weekly, "0", TrayColor.Red, true, ""), size);
                Assert.False(first.IsInvalid);
                Assert.False(second.IsInvalid);
                Assert.NotEqual(first.DangerousGetHandle(), second.DangerousGetHandle());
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
