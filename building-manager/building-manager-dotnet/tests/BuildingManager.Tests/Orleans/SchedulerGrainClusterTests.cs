using BuildingManager.Core.Enums;
using BuildingManager.Orleans.Grains;
using BuildingManager.Orleans.Interfaces;
using FluentAssertions;
using Orleans;
using Xunit;

namespace BuildingManager.Tests.Orleans;

public class SchedulerGrainClusterTests : IClassFixture<ClusterFixture>
{
    private readonly ClusterFixture _fixture;

    public SchedulerGrainClusterTests(ClusterFixture fixture)
    {
        _fixture = fixture;
    }

    private IGrainFactory GrainFactory => _fixture.Cluster.GrainFactory;

    private ISchedulerGrain Scheduler() =>
        GrainFactory.GetGrain<ISchedulerGrain>($"test-{Guid.NewGuid():N}");

        private async Task<(string BuildingId, IBuildingGrain Building, string ManagerEmail, string OwnerEmail)> SetupAsync()
    {
        var buildingId = $"swept-{Guid.NewGuid():N}";
        var building = GrainFactory.GetGrain<IBuildingGrain>(buildingId);
        await building.InitializeAsync(new BuildingInfo
        {
            Name = "Swept Building", Street = "Futoska", StreetNumber = "41",
            City = "Novi Sad", TotalFloors = 2, TotalAreaM2 = 200
        });

        var managerEmail = $"manager-{Guid.NewGuid():N}@test.local";
        var ownerEmail = $"owner-{Guid.NewGuid():N}@test.local";
        foreach (var (email, accountRole, buildingRole) in new[]
                 {
                     (managerEmail, UserRole.Manager, BuildingRole.Manager),
                     (ownerEmail, UserRole.Owner, BuildingRole.Owner)
                 })
        {
            var user = GrainFactory.GetGrain<IUserGrain>(email);
            await user.RegisterAsync(new RegisterUserRequest
            {
                Email = email, DisplayName = email, Role = accountRole, Password = "S3curePass!"
            });
            await user.GrantBuildingAccessAsync(buildingId, buildingRole);
        }

        return (buildingId, building, managerEmail, ownerEmail);
    }

    private INotificationGrain Notifications(string email) => GrainFactory.GetGrain<INotificationGrain>(email);

    [Fact]
    public async Task Due_Scheduled_Announcements_Are_Published_And_Members_Notified_Once()
    {
        var (_, building, managerEmail, ownerEmail) = await SetupAsync();
        await building.CreateAnnouncementAsync(new AnnouncementInfo
        {
            Id = Guid.NewGuid(),
            Title = "Water off tomorrow",
            Content = "The water is off between 9 and 12.",
            Type = AnnouncementType.General,
            ScheduledFor = DateTime.UtcNow.AddSeconds(2),
            CreatedBy = Guid.NewGuid()
        });

        var scheduler = Scheduler();
        await scheduler.RunSweepAsync();
        (await Notifications(managerEmail).GetRecentAsync()).Should().BeEmpty();

        await Task.Delay(2500);
        await scheduler.RunSweepAsync();

        var title = "Announcement: Water off tomorrow";
        (await Notifications(managerEmail).GetRecentAsync()).Select(n => n.Title).Should().Contain(title);
        (await Notifications(ownerEmail).GetRecentAsync()).Select(n => n.Title).Should().Contain(title);
        (await building.GetAnnouncementsAsync()).Single().SentAt.Should().NotBeNull();

        await scheduler.RunSweepAsync();
        (await Notifications(managerEmail).GetRecentAsync()).Count(n => n.Title == title).Should().Be(1);
    }

    [Fact]
    public async Task Overdue_Keys_Digest_Reaches_Managers_Only_And_Once_Per_Day()
    {
        var (_, building, managerEmail, ownerEmail) = await SetupAsync();
        var keyId = Guid.NewGuid();
        await building.AddKeyAsync(new KeyInfo { Id = keyId, Type = KeyType.Unit, Identifier = "K-9", Status = KeyStatus.Available });
        await building.CheckoutKeyAsync(keyId, new KeyCheckoutRequest
        {
            RecipientName = "Petar Petrovic",
            RecipientType = RecipientType.Resident,
            Purpose = "Viewing",

            ExpectedReturn = DateTime.UtcNow.AddSeconds(2)
        });
        await Task.Delay(2500);

        var scheduler = Scheduler();
        await scheduler.RunSweepAsync();

        var manager = await Notifications(managerEmail).GetRecentAsync();
        manager.Should().Contain(n => n.Title == "1 key is overdue for return");
        (await Notifications(ownerEmail).GetRecentAsync()).Should().BeEmpty("owners do not get the managers' digest");

        await scheduler.RunSweepAsync();
        (await Notifications(managerEmail).GetRecentAsync())
            .Count(n => n.Title == "1 key is overdue for return").Should().Be(1);
    }

    [Fact]
    public async Task Emergencies_Within_48_Hours_Are_Not_Flagged()
    {
        var (_, building, managerEmail, _) = await SetupAsync();
        await building.CreateWorkOrderAsync(new CreateWorkOrderRequest
        {
            Title = "Flooded basement",
            Description = "Water everywhere",
            Category = WorkOrderCategory.Plumbing,
            Priority = Priority.Emergency,
            ReportedByResidentId = Guid.NewGuid(),
            IsEmergency = true
        });

        var scheduler = Scheduler();
        await scheduler.RunSweepAsync();

        (await Notifications(managerEmail).GetRecentAsync())
            .Should().NotContain(n => n.Title == "Emergency past the 48-hour deadline");
    }

    [Fact]
    public async Task Assembly_Reminder_Is_Sent_Once_Per_Stage()
    {
        var (buildingId, _, managerEmail, ownerEmail) = await SetupAsync();
        var assemblyId = Guid.NewGuid();
        await GrainFactory.GetGrain<IAssemblyGrain>($"{buildingId}|{assemblyId}").ScheduleAsync(new ScheduleAssemblyRequest
        {
            Date = DateTime.UtcNow.AddHours(36),
            Location = "Entrance hall",
            AllowShortNotice = true,
            Agenda = new List<AgendaItemDraft> { new() { Title = "Repairs" } }
        });
        await GrainFactory.GetGrain<IAssemblyGrain>($"{buildingId}|{assemblyId}").MarkNoticeSentAsync(true);

        var scheduler = Scheduler();
        await scheduler.RunSweepAsync();

        var title = "Reminder: owners' assembly";
        (await Notifications(managerEmail).GetRecentAsync()).Count(n => n.Title == title).Should().Be(1);
        (await Notifications(ownerEmail).GetRecentAsync()).Count(n => n.Title == title).Should().Be(1);

        await scheduler.RunSweepAsync();
        (await Notifications(managerEmail).GetRecentAsync()).Count(n => n.Title == title).Should().Be(1);
    }

    [Fact]
    public async Task Day_Of_Assembly_Reminder_Sends_Starting_Soon_Notification()
    {
        var (buildingId, _, managerEmail, ownerEmail) = await SetupAsync();
        var assemblyId = Guid.NewGuid();
        await GrainFactory.GetGrain<IAssemblyGrain>($"{buildingId}|{assemblyId}").ScheduleAsync(new ScheduleAssemblyRequest
        {
            Date = DateTime.UtcNow.AddMinutes(90),
            Location = "Courtyard",
            AllowShortNotice = true,
            Agenda = new List<AgendaItemDraft> { new() { Title = "Budget" } }
        });
        await GrainFactory.GetGrain<IAssemblyGrain>($"{buildingId}|{assemblyId}").MarkNoticeSentAsync(true);

        var scheduler = Scheduler();
        await scheduler.RunSweepAsync();

        (await Notifications(managerEmail).GetRecentAsync())
            .Should().ContainSingle(n => n.Title == "Owners' assembly starting soon");
        (await Notifications(ownerEmail).GetRecentAsync())
            .Should().ContainSingle(n => n.Title == "Owners' assembly starting soon");
    }

    [Fact]
    public void Emergency_Escalation_Advances_Through_12h_24h_40h_And_48h_Stages()
    {
        var created = new DateTime(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc);
        var deadline = created.AddHours(48);

        SchedulerGrain.EmergencyEscalationStage(created, deadline, created.AddHours(6)).Should().Be(0);
        SchedulerGrain.EmergencyEscalationStage(created, deadline, created.AddHours(12)).Should().Be(1);
        SchedulerGrain.EmergencyEscalationStage(created, deadline, created.AddHours(24)).Should().Be(2);
        SchedulerGrain.EmergencyEscalationStage(created, deadline, created.AddHours(40)).Should().Be(3);
        SchedulerGrain.EmergencyEscalationStage(created, deadline, created.AddHours(48)).Should().Be(4);
    }

    [Fact]
    public void Overdue_Key_Stages_Escalate_At_0h_24h_And_72h()
    {
        SchedulerGrain.OverdueKeyReminderStage(TimeSpan.FromMinutes(-5)).Should().Be(0);
        SchedulerGrain.OverdueKeyReminderStage(TimeSpan.FromMinutes(1)).Should().Be(1);
        SchedulerGrain.OverdueKeyReminderStage(TimeSpan.FromHours(24)).Should().Be(2);
        SchedulerGrain.OverdueKeyReminderStage(TimeSpan.FromHours(72)).Should().Be(3);
    }

    [Fact]
    public async Task Expiring_Manager_License_Sends_Credential_Reminder_Once_Per_Stage()
    {
        var (_, _, managerEmail, _) = await SetupAsync();
        var user = GrainFactory.GetGrain<IUserGrain>(managerEmail);
        var creds = await user.UpdateManagerCredentialsAsync(new ManagerCredentialsRequest
        {
            LicenseNumber = "LIC-2026-01",
            LicenseIssuedAtUtc = DateTime.UtcNow.AddYears(-10).AddDays(20),
            LicenseExpiresAtUtc = DateTime.UtcNow.AddDays(20),
            InsurancePolicyNumber = "POL-1",
            InsuranceCoverageEur = 12_000m,
            InsuranceValidFromUtc = DateTime.UtcNow.AddMonths(-6),
            InsuranceValidToUtc = DateTime.UtcNow.AddYears(3),
            AnnualProofSubmittedAtUtc = DateTime.UtcNow
        });
        creds.ComplianceStatus.Should().Be(BuildingManager.Core.Rules.ManagerComplianceStatus.Warning);

        var scheduler = Scheduler();
        await scheduler.RunSweepAsync();

        var first = await Notifications(managerEmail).GetRecentAsync();
        first.Count(n => n.Title.StartsWith("Professional manager license expires")).Should().Be(1);

        await scheduler.RunSweepAsync();
        var second = await Notifications(managerEmail).GetRecentAsync();
        second.Count(n => n.Title.StartsWith("Professional manager license expires")).Should().Be(1);
    }
}
