using BuildingManager.Core.Enums;
using BuildingManager.Orleans.Interfaces;
using Orleans;

namespace BuildingManager.Api.Services;

public interface INotificationDispatcher
{
    Task NotifyBuildingMembersAsync(string buildingId, NotificationType type,
        string title, string? body, string? link, string? actorEmail);

    Task NotifyBuildingManagersAsync(string buildingId, NotificationType type,
        string title, string? body, string? link, string? actorEmail);

    Task NotifyEmailAsync(string email, NotificationType type,
        string title, string? body, string? link, string buildingId = "", string? actorEmail = null);
}

public class NotificationDispatcher : INotificationDispatcher
{
    private readonly IGrainFactory _grainFactory;
    private readonly INotificationEmailSender? _emailSender;

    public NotificationDispatcher(IGrainFactory grainFactory, INotificationEmailSender? emailSender = null)
    {
        _grainFactory = grainFactory;
        _emailSender = emailSender;
    }

    public async Task NotifyBuildingMembersAsync(string buildingId, NotificationType type,
        string title, string? body, string? link, string? actorEmail)
    {
        foreach (var email in await _grainFactory.GetGrain<IBuildingAccessGrain>(buildingId).GetMemberEmailsAsync())
        {
            await AddAsync(email, buildingId, type, title, body, link, actorEmail);
        }
    }

    public async Task NotifyBuildingManagersAsync(string buildingId, NotificationType type,
        string title, string? body, string? link, string? actorEmail)
    {
        foreach (var email in await _grainFactory.GetGrain<IBuildingAccessGrain>(buildingId).GetMemberEmailsAsync())
        {
            try
            {
                var role = await _grainFactory.GetGrain<IUserGrain>(email.Trim().ToLowerInvariant())
                    .GetBuildingRoleAsync(buildingId);
                if (role is BuildingRole.Manager or BuildingRole.SubstituteManager)
                {
                    await AddAsync(email, buildingId, type, title, body, link, actorEmail);
                }
            }
            catch (KeyNotFoundException)
            {

            }
        }
    }

    public Task NotifyEmailAsync(string email, NotificationType type,
        string title, string? body, string? link, string buildingId = "", string? actorEmail = null) =>
        AddAsync(email, buildingId, type, title, body, link, actorEmail);

    private async Task AddAsync(string email, string buildingId, NotificationType type,
        string title, string? body, string? link, string? actorEmail)
    {
        var normalized = email.Trim().ToLowerInvariant();
        if (normalized.Length == 0 || string.Equals(normalized, actorEmail?.Trim().ToLowerInvariant()))
            return;

        var info = new NotificationInfo
        {
            Id = Guid.NewGuid(),
            Type = type,
            BuildingId = buildingId,
            Title = title,
            Body = body,
            Link = link,
            CreatedAt = DateTime.UtcNow
        };
        await _grainFactory.GetGrain<INotificationGrain>(normalized).AddAsync(info);
        if (_emailSender is not null)
        {
            await _emailSender.SendNotificationAsync(normalized, info);
        }
    }
}
