namespace BuildingManager.Api.Services;

public interface ISmsSender
{
    Task SendAsync(string toPhone, string message);
}

public class DevLoggingSmsSender : ISmsSender
{
    private readonly ILogger<DevLoggingSmsSender> _logger;

    public DevLoggingSmsSender(ILogger<DevLoggingSmsSender> logger)
    {
        _logger = logger;
    }

    public Task SendAsync(string toPhone, string message)
    {
        _logger.LogInformation("DEV SMS to {Phone}: {Message}", toPhone, message);
        return Task.CompletedTask;
    }
}

public class UnconfiguredSmsSender : ISmsSender
{
    private readonly ILogger<UnconfiguredSmsSender> _logger;

    public UnconfiguredSmsSender(ILogger<UnconfiguredSmsSender> logger)
    {
        _logger = logger;
    }

    public Task SendAsync(string toPhone, string message)
    {
        _logger.LogWarning("An SMS was not sent: no SMS sender is configured.");
        return Task.CompletedTask;
    }
}
