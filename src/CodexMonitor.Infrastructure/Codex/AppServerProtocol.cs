using System;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CodexMonitor.Core.RateLimits;

namespace CodexMonitor.Infrastructure.Codex;

internal sealed class AppServerProtocol(TextReader output, TextWriter input, TimeSpan timeout, TimeProvider clock)
{
    public async Task<RateLimitSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        await ExchangeAsync(1, "initialize", new { clientInfo = new { name = "codex_monitor", version = "0.2.0" } },
            cancellationToken).ConfigureAwait(false);
        await SendAsync(new { method = "initialized" }, cancellationToken).ConfigureAwait(false);
        var accountResponse = await ExchangeAsync(2, "account/read", new { refreshToken = false },
            cancellationToken).ConfigureAwait(false);
        var account = RateLimitParser.Property(accountResponse, "account");
        if (account.ValueKind is not (JsonValueKind.Null or JsonValueKind.Object))
            throw InvalidResponse();
        if (RateLimitParser.Text(account, "type") != "chatgpt")
            throw Unauthorized();

        var limits = await ExchangeAsync(3, "account/rateLimits/read", null, cancellationToken).ConfigureAwait(false);
        return RateLimitParser.Parse(limits, RateLimitParser.Text(account, "planType"), clock.GetUtcNow());
    }

    private async Task<JsonElement> ExchangeAsync(int id, string method, object? parameters, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        try
        {
            var request = parameters is null ? (object)new { id, method } : new { id, method, @params = parameters };
            await SendAsync(request, deadline.Token).ConfigureAwait(false);
            while (true)
            {
                var line = await output.ReadLineAsync(deadline.Token).ConfigureAwait(false);
                if (line is null)
                    throw new RateLimitException(ConnectionStatus.ConnectionError, "App Server завершил обмен до получения ответа.");
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                using var message = JsonDocument.Parse(line);
                var response = message.RootElement;
                if (response.ValueKind != JsonValueKind.Object)
                    throw InvalidResponse();
                var responseId = RateLimitParser.Property(response, "id");
                if (RateLimitParser.Text(response, "method") is { } serverMethod)
                {
                    if (responseId.ValueKind is JsonValueKind.Number or JsonValueKind.String)
                    {
                        if (serverMethod == "account/chatgptAuthTokens/refresh")
                            throw Unauthorized();
                        await SendAsync(new { id = responseId, error = new { code = -32601, message = "Method not supported" } },
                            deadline.Token).ConfigureAwait(false);
                    }
                    continue;
                }
                if (responseId.ValueKind != JsonValueKind.Number || !responseId.TryGetInt32(out var number) || number != id)
                    continue;
                var error = RateLimitParser.Property(response, "error");
                if (error.ValueKind == JsonValueKind.Object)
                    throw RpcError(error);
                var result = RateLimitParser.Property(response, "result");
                if (result.ValueKind != JsonValueKind.Object)
                    throw InvalidResponse();
                return result.Clone();
            }
        }
        catch (JsonException)
        {
            throw InvalidResponse();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new RateLimitException(ConnectionStatus.TimedOut, "Превышено время ожидания ответа App Server.");
        }
    }

    private async Task SendAsync(object message, CancellationToken cancellationToken)
    {
        await input.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), cancellationToken).ConfigureAwait(false);
        await input.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static RateLimitException RpcError(JsonElement error)
    {
        // Server diagnostics can include account information. Use them only for classification.
        var text = RateLimitParser.Text(error, "message") ?? "";
        var code = RateLimitParser.Property(error, "code");
        if (Regex.IsMatch(text, @"\b401\b|unauthori[sz]ed|authentication required", RegexOptions.IgnoreCase))
            return Unauthorized();
        if (Regex.IsMatch(text, @"timed?\s*out|timeout", RegexOptions.IgnoreCase))
            return new RateLimitException(ConnectionStatus.TimedOut, "Сервис Codex не ответил вовремя.");
        if (code.ValueKind == JsonValueKind.Number && code.TryGetInt32(out var number) && number == -32601)
            return new RateLimitException(ConnectionStatus.InvalidResponse, "Эта версия App Server не поддерживает запрошенный метод.");
        return new RateLimitException(ConnectionStatus.ConnectionError, "App Server не смог получить данные Codex. Повторите запрос.");
    }

    private static RateLimitException InvalidResponse() =>
        new(ConnectionStatus.InvalidResponse, "App Server вернул несовместимый ответ.");

    private static RateLimitException Unauthorized() =>
        new(ConnectionStatus.Unauthorized, "Требуется существующий вход ChatGPT в Codex.");
}
