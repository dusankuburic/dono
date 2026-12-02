using BuildingManager.Core.Enums;
using BuildingManager.Core.Rules;
using FluentAssertions;
using Xunit;

namespace BuildingManager.Tests.Domain;

public class NotificationPreferenceRulesTests
{
    [Fact]
    public void Overnight_Quiet_Hours_Mute_Non_Emergency_Emails_And_Allow_Emergencies()
    {
        var lateNightUtc = new DateTime(2026, 6, 1, 22, 30, 0, DateTimeKind.Utc);
        var middayUtc = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

        NotificationPreferenceRules.IsWithinQuietHours(true, 22, 7, 60, lateNightUtc).Should().BeTrue();
        NotificationPreferenceRules.IsWithinQuietHours(true, 22, 7, 60, middayUtc).Should().BeFalse();

        NotificationPreferenceRules.ShouldSendEmail(
            emailEnabled: true, categoryEnabled: true, quietHoursEnabled: true,
            quietStartHour: 22, quietEndHour: 7, utcOffsetMinutes: 60,
            isEmergency: false, utcNow: lateNightUtc).Should().BeFalse();

        NotificationPreferenceRules.ShouldSendEmail(
            emailEnabled: true, categoryEnabled: false, quietHoursEnabled: true,
            quietStartHour: 22, quietEndHour: 7, utcOffsetMinutes: 60,
            isEmergency: true, utcNow: lateNightUtc).Should().BeTrue();
    }

    [Fact]
    public void Daytime_Quiet_Hours_And_Emergency_Detection_Work()
    {
        var afternoonUtc = new DateTime(2026, 6, 1, 13, 0, 0, DateTimeKind.Utc);
        NotificationPreferenceRules.IsWithinQuietHours(true, 13, 16, 60, afternoonUtc).Should().BeTrue();
        NotificationPreferenceRules.IsEmergency("Emergency work order WO-2026-0001", NotificationType.WorkOrder).Should().BeTrue();
        NotificationPreferenceRules.IsEmergency("Deadline OVERDUE: Registration", NotificationType.System).Should().BeTrue();
        NotificationPreferenceRules.IsEmergency("Water off tomorrow", NotificationType.Announcement).Should().BeFalse();
    }
}
