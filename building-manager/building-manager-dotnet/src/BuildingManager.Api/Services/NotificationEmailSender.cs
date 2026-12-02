using BuildingManager.Core.Rules;
using BuildingManager.Orleans.Interfaces;
using Orleans;

namespace BuildingManager.Api.Services;

public class NotificationEmailSender : INotificationEmailSender
{
    private readonly IEmailSender _emailSender;
    private readonly IConfiguration _configuration;
    private readonly ILogger<NotificationEmailSender> _logger;
    private readonly IGrainFactory? _grainFactory;

    public NotificationEmailSender(
        IEmailSender emailSender,
        IConfiguration configuration,
        ILogger<NotificationEmailSender> logger,
        IGrainFactory? grainFactory = null)
    {
        _emailSender = emailSender;
        _configuration = configuration;
        _logger = logger;
        _grainFactory = grainFactory;
    }

    public async Task SendNotificationAsync(string toEmail, NotificationInfo notification)
    {
        if (!_configuration.GetValue("Notifications:SendEmails", false))
            return;

        if (string.IsNullOrWhiteSpace(toEmail))
            return;

        if (_grainFactory is not null)
        {
            try
            {
                var prefs = await _grainFactory.GetGrain<INotificationGrain>(toEmail.Trim().ToLowerInvariant())
                    .GetPreferencesAsync();
                var isEmergency = NotificationPreferenceRules.IsEmergency(notification.Title, notification.Type);
                if (!NotificationPreferenceRules.ShouldSendEmail(
                        prefs.EmailEnabled,
                        prefs.IsCategoryEnabled(notification.Type),
                        prefs.QuietHoursEnabled,
                        prefs.QuietStartHour,
                        prefs.QuietEndHour,
                        prefs.UtcOffsetMinutes,
                        isEmergency,
                        DateTime.UtcNow))
                {
                    return;
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not read notification preferences for {Email}", toEmail);
            }
        }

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
