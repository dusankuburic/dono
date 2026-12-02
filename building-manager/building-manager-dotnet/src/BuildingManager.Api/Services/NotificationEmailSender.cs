using BuildingManager.Orleans.Interfaces;

namespace BuildingManager.Api.Services;

public class NotificationEmailSender : INotificationEmailSender
{
    private readonly IEmailSender _emailSender;
    private readonly IConfiguration _configuration;
    private readonly ILogger<NotificationEmailSender> _logger;

    public NotificationEmailSender(
        IEmailSender emailSender,
        IConfiguration configuration,
        ILogger<NotificationEmailSender> logger)
    {
        _emailSender = emailSender;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task SendNotificationAsync(string toEmail, NotificationInfo notification)
    {
        if (!_configuration.GetValue("Notifications:SendEmails", false))
            return;

        if (string.IsNullOrWhiteSpace(toEmail))
            return;

        var body = string.IsNullOrWhiteSpace(notification.Body)
            ? notification.Title
            : $"{notification.Title}\n\n{notification.Body}";

        try
        {
            await _emailSender.SendAsync(toEmail, notification.Title, body);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not send notification email '{Title}' to {Email}", notification.Title, toEmail);
        }
    }
}
