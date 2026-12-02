using System.ComponentModel.DataAnnotations;
using BuildingManager.Core.Enums;
using Orleans;

namespace BuildingManager.Orleans.Interfaces;

public interface INotificationGrain : IGrainWithStringKey
{
        Task AddAsync(NotificationInfo notification);

        Task<List<NotificationInfo>> GetRecentAsync(int limit = 30);

    Task<int> GetUnreadCountAsync();

        Task MarkReadAsync(Guid notificationId);

    Task MarkAllReadAsync();

    Task<NotificationPreferences> GetPreferencesAsync();

    Task<NotificationPreferences> SetPreferencesAsync(NotificationPreferences preferences);
}

[GenerateSerializer]
public record NotificationInfo
{
    [Id(0)] public Guid Id { get; init; }
    [Id(1)] public NotificationType Type { get; init; }
        [Id(2)] public string BuildingId { get; init; } = string.Empty;
    [Id(3)][MaxLength(200)]
    public string Title { get; init; } = string.Empty;
    [Id(4)] public string? Body { get; init; }
        [Id(5)] public string? Link { get; init; }
    [Id(6)] public DateTime CreatedAt { get; init; }
    [Id(7)] public bool IsRead { get; init; }
}

[GenerateSerializer]
public record NotificationPreferences
{
    [Id(0)] public bool EmailEnabled { get; init; } = true;
    [Id(1)] public bool WorkOrders { get; init; } = true;
    [Id(2)] public bool Announcements { get; init; } = true;
    [Id(3)] public bool Assemblies { get; init; } = true;
    [Id(4)] public bool Payments { get; init; } = true;
    [Id(5)] public bool System { get; init; } = true;
    [Id(6)] public bool QuietHoursEnabled { get; init; }
    [Id(7)][Range(0, 23)]
    public int QuietStartHour { get; init; } = 22;
    [Id(8)][Range(0, 23)]
    public int QuietEndHour { get; init; } = 7;
    [Id(9)][Range(-720, 840)]
    public int UtcOffsetMinutes { get; init; } = 60;

    public bool IsCategoryEnabled(NotificationType type) => type switch
    {
        NotificationType.WorkOrder => WorkOrders,
        NotificationType.Announcement => Announcements,
        NotificationType.Assembly => Assemblies,
        NotificationType.Payment => Payments,
        NotificationType.System => System,
        _ => true
    };
}
