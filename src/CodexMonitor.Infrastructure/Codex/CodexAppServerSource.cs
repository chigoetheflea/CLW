using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CodexMonitor.Core.RateLimits;

namespace CodexMonitor.Infrastructure.Codex;

public sealed class CodexAppServerSource(string? executablePath = null, TimeSpan? requestTimeout = null) : IRateLimitSource
{
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(2);
    private readonly TimeSpan timeout = requestTimeout ?? TimeSpan.FromSeconds(20);

    public async Task<RateLimitSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var process = StartProcess();
        try
        {
            process.BeginErrorReadLine();
            var protocol = new AppServerProtocol(process.StandardOutput, process.StandardInput, timeout, TimeProvider.System);
            return await protocol.ReadAsync(lifetime.Token).WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new RateLimitException(ConnectionStatus.TimedOut, "Превышено время ожидания данных Codex.");
        }
        catch (IOException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw ConnectionError();
        }
        finally
        {
            await lifetime.CancelAsync().ConfigureAwait(false);
            await StopProcessAsync(process).ConfigureAwait(false);
        }
    }

    private Process StartProcess()
    {
        var executable = ResolveExecutable();
        var utf8 = new UTF8Encoding(false);
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = utf8,
            StandardOutputEncoding = utf8,
            StandardErrorEncoding = utf8
        };
        info.ArgumentList.Add("app-server");
        try
        {
            return Process.Start(info) ?? throw ConnectionError();
        }
        catch (Win32Exception error) when (error.NativeErrorCode is 2 or 3)
        {
            throw MissingExecutable();
        }
        catch (Win32Exception)
        {
            throw ConnectionError();
        }
    }

    private string ResolveExecutable()
    {
        if (!string.IsNullOrWhiteSpace(executablePath))
        {
            if (Path.IsPathFullyQualified(executablePath) && File.Exists(executablePath))
                return executablePath;
            throw MissingExecutable();
        }

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var npm = Path.Combine(appData, "npm", "node_modules", "@openai", "codex", "node_modules",
            "@openai", "codex-win32-x64", "vendor", "x86_64-pc-windows-msvc", "bin", "codex.exe");
        if (appData.Length > 0 && File.Exists(npm))
            return npm;

        foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var directory = entry.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(directory))
                continue;
            var candidate = Path.Combine(directory, "codex.exe");
            if (File.Exists(candidate))
                return candidate;
        }

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var desktop = Path.Combine(local, "OpenAI", "Codex", "bin");
        if (local.Length > 0 && Directory.Exists(desktop))
        {
            try
            {
                var candidate = new DirectoryInfo(desktop).EnumerateDirectories()
                    .OrderByDescending(directory => directory.LastWriteTimeUtc)
                    .Select(directory => Path.Combine(directory.FullName, "codex.exe"))
                    .FirstOrDefault(File.Exists);
                if (candidate is not null)
                    return candidate;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                throw MissingExecutable();
            }
        }
        throw MissingExecutable();
    }

    private static async Task StopProcessAsync(Process process)
    {
        try
        {
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // The peer may already have closed its side of the pipe.
        }
        catch (InvalidOperationException)
        {
            // A cancelled write can still be unwinding.
        }

        try
        {
            if (await WaitForExitAsync(process).ConfigureAwait(false))
                return;
            process.Kill(entireProcessTree: true);
            if (await WaitForExitAsync(process).ConfigureAwait(false))
                return;
        }
        catch (InvalidOperationException) when (process.HasExited)
        {
            return;
        }
        catch (Win32Exception) when (process.HasExited)
        {
            return;
        }
        catch (Win32Exception)
        {
            throw ShutdownError();
        }
        throw ShutdownError();
    }

    private static async Task<bool> WaitForExitAsync(Process process)
    {
        using var deadline = new CancellationTokenSource(ShutdownTimeout);
        try
        {
            await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private static RateLimitException MissingExecutable() =>
        new(ConnectionStatus.CodexNotFound, "Исполняемый файл Codex не найден. Проверьте путь к codex.exe.");

    private static RateLimitException ConnectionError() =>
        new(ConnectionStatus.ConnectionError, "Не удалось обменяться данными с Codex App Server.");

    private static RateLimitException ShutdownError() =>
        new(ConnectionStatus.ConnectionError, "Не удалось подтвердить завершение запущенного App Server.");
}
