using BuildingManager.Core.Enums;

namespace BuildingManager.Core.Rules;

public static class NotificationPreferenceRules
{
    public static bool IsEmergency(string title, NotificationType type) =>
        title.Contains("emergency", StringComparison.OrdinalIgnoreCase)
        || title.Contains("overdue", StringComparison.OrdinalIgnoreCase);

    public static bool IsWithinQuietHours(
        bool quietHoursEnabled, int startHour, int endHour, int utcOffsetMinutes, DateTime utcNow)
    {
        if (!quietHoursEnabled || startHour == endHour)
            return false;

        var localHour = utcNow.AddMinutes(utcOffsetMinutes).Hour;
        if (startHour < endHour)
            return localHour >= startHour && localHour < endHour;

        return localHour >= startHour || localHour < endHour;
    }

    public static bool ShouldSendEmail(
        bool emailEnabled,
        bool categoryEnabled,
        bool quietHoursEnabled,
        int quietStartHour,
        int quietEndHour,
        int utcOffsetMinutes,
        bool isEmergency,
        DateTime utcNow)
    {
        if (isEmergency)
            return emailEnabled;

        if (!emailEnabled || !categoryEnabled)
            return false;

        return !IsWithinQuietHours(quietHoursEnabled, quietStartHour, quietEndHour, utcOffsetMinutes, utcNow);
    }
}
