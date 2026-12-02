namespace BuildingManager.Orleans.Interfaces;

public interface INotificationEmailSender
{
    Task SendNotificationAsync(string toEmail, NotificationInfo notification);
}
