using BuildingManager.Api.Services;
using BuildingManager.Core.Enums;
using BuildingManager.Orleans.Interfaces;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BuildingManager.Tests.Api;

public class NotificationEmailSenderTests
{
    private sealed class RecordingEmailSender : IEmailSender
    {
        public List<(string To, string Subject, string Body)> Sent { get; } = new();
        public bool ThrowOnSend { get; set; }

        public Task SendAsync(string toEmail, string subject, string plainBody, string? htmlBody = null)
        {
            if (ThrowOnSend)
                throw new InvalidOperationException("SMTP down");
            Sent.Add((toEmail, subject, plainBody));
            return Task.CompletedTask;
        }

        public Task SendPasswordResetEmailAsync(string email, string resetToken) => Task.CompletedTask;
    }

    private static NotificationInfo Sample() => new()
    {
        Id = Guid.NewGuid(),
        Type = NotificationType.WorkOrder,
        BuildingId = "b-1",
        Title = "Emergency work order WO-001",
        Body = "Pipe burst in basement",
        CreatedAt = DateTime.UtcNow
    };

    [Fact]
    public async Task Does_Not_Send_When_Opt_In_Flag_Is_Off()
    {
        var email = new RecordingEmailSender();
        var config = new ConfigurationBuilder().Build();
        var sender = new NotificationEmailSender(email, config, NullLogger<NotificationEmailSender>.Instance);

        await sender.SendNotificationAsync("owner@example.com", Sample());

        email.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task Sends_Email_When_Opt_In_Flag_Is_Enabled()
    {
        var email = new RecordingEmailSender();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Notifications:SendEmails"] = "true" })
            .Build();
        var sender = new NotificationEmailSender(email, config, NullLogger<NotificationEmailSender>.Instance);

        await sender.SendNotificationAsync("owner@example.com", Sample());

        email.Sent.Should().ContainSingle();
        email.Sent[0].To.Should().Be("owner@example.com");
        email.Sent[0].Subject.Should().Be("Emergency work order WO-001");
        email.Sent[0].Body.Should().Contain("Pipe burst in basement");
    }

    [Fact]
    public async Task Swallows_Delivery_Failure_Without_Throwing()
    {
        var email = new RecordingEmailSender { ThrowOnSend = true };
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Notifications:SendEmails"] = "true" })
            .Build();
        var sender = new NotificationEmailSender(email, config, NullLogger<NotificationEmailSender>.Instance);

        var act = () => sender.SendNotificationAsync("owner@example.com", Sample());

        await act.Should().NotThrowAsync();
    }
}
