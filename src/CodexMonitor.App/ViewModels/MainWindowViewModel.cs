using System;
using System.ComponentModel;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CodexMonitor.Core.RateLimits;

namespace CodexMonitor.App.ViewModels;

public sealed class MainWindowViewModel(RateLimitRefresh refresh) : INotifyPropertyChanged
{
    private RateLimitState state = new();

    public event PropertyChangedEventHandler? PropertyChanged;
    internal event Action<RateLimitState>? StateChanged;
    public bool CanRefresh => state.Status != ConnectionStatus.Loading;
    public string Error => state.Error ?? "";
    public string Report { get; private set; } = FormatReport(null);

    public string Status
    {
        get
        {
            var status = state.Status switch
            {
                ConnectionStatus.Loading => "Получение данных…",
                ConnectionStatus.Ready => "Данные получены",
                ConnectionStatus.Unauthorized => "Требуется вход в Codex",
                ConnectionStatus.CodexNotFound => "Codex не найден",
                ConnectionStatus.ConnectionError => "Ошибка соединения",
                ConnectionStatus.TimedOut => "Превышено время ожидания",
                ConnectionStatus.InvalidResponse => "Несовместимый ответ",
                _ => "Подключение не установлено"
            };
            return state.Freshness == DataFreshness.Stale ? $"{status} · данные устарели" : status;
        }
    }

    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        Update(state with { Status = ConnectionStatus.Loading, Error = null });
        try
        {
            Update(await Task.Run(() => refresh.RefreshAsync(cancellationToken), cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Update(refresh.State);
            throw;
        }
    }

    private void Update(RateLimitState next)
    {
        if (!ReferenceEquals(next.Snapshot, state.Snapshot))
        {
            Report = FormatReport(next.Snapshot);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Report)));
        }
        state = next;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Error)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanRefresh)));
        StateChanged?.Invoke(state);
    }

    private static string FormatReport(RateLimitSnapshot? snapshot)
    {
        if (snapshot is null)
            return "Снимок лимитов пока недоступен.";

        var text = new StringBuilder();
        text.AppendLine($"Подписка — {snapshot.PlanType ?? "недоступно"}");
        text.AppendLine($"Последнее успешное обновление — {LocalTime(snapshot.RetrievedAtUtc)}");
        if (snapshot.AvailableResetCredits is { } resets)
            text.AppendLine($"Доступные сбросы — {resets}");

        foreach (var group in snapshot.Groups)
        {
            text.AppendLine();
            var heading = group.Name ?? group.Id ?? "Группа без идентификатора";
            if (group.Name is not null && group.Id is not null && group.Name != group.Id)
                heading += $" ({group.Id})";
            text.AppendLine(heading);
            if (group.Windows.Count == 0)
                text.AppendLine("Окна лимитов недоступны.");
            foreach (var window in group.Windows)
            {
                var name = window.DurationMinutes switch
                {
                    300 => "5 часов",
                    10080 => "7 дней",
                    int minutes => $"{minutes} мин",
                    _ => $"{window.Slot}, длительность недоступна"
                };
                text.AppendLine($"{name} · использовано {Percent(window.UsedPercent)} · осталось {Percent(window.RemainingPercent)}");
                text.AppendLine($"Сброс — {LocalTime(window.ResetsAtUtc)}");
            }
            if (group.Credits is { } credits)
                text.AppendLine($"Кредиты — {(credits.Unlimited == true ? "без ограничения" : credits.Balance ?? "недоступно")}");
            if (group.SpendLimit is { } spend)
            {
                text.AppendLine($"Расходы — {spend.Used ?? "недоступно"} / {spend.Limit ?? "недоступно"} {spend.Unit}".TrimEnd());
                if (spend.RemainingPercent is { } remaining && spend.Limit != "unlimited")
                    text.AppendLine($"Остаток бюджета — {Percent(remaining)}");
            }
        }
        return text.ToString();
    }

    private static string Percent(decimal? value) => value is { } number ? $"{number:0.##}%" : "недоступно";

    private static string LocalTime(DateTimeOffset? utc) =>
        utc is { } timestamp ? timestamp.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss zzz") : "недоступно";
}
