using BuildingManager.Core.Enums;
using BuildingManager.Orleans.Interfaces;
using FluentAssertions;
using Orleans;
using Xunit;

namespace BuildingManager.Tests.Orleans;

/// <summary>
/// Legal deadlines (UC-012) on the building grain: ordering, completion and
/// validation. Overdue is computed, never stored.
/// </summary>
public class DeadlineClusterTests : IClassFixture<ClusterFixture>
{
    private readonly ClusterFixture _fixture;

    public DeadlineClusterTests(ClusterFixture fixture)
    {
        _fixture = fixture;
    }

    private async Task<IBuildingGrain> Building()
    {
        var grain = _fixture.Cluster.GrainFactory.GetGrain<IBuildingGrain>($"deadlines-{Guid.NewGuid():N}");
        await grain.InitializeAsync(new BuildingInfo
        {
            Name = "Deadline Building", Street = "Temerinska", StreetNumber = "92",
            City = "Novi Sad", TotalFloors = 2, TotalAreaM2 = 180
        });
        return grain;
    }

    private static DeadlineInfo Deadline(string title, DateTime due, bool custom = true) => new()
    {
        Id = Guid.NewGuid(),
        Title = title,
        DueAtUtc = due,
        IsCustom = custom,
        CreatedBy = Guid.NewGuid(),
        CreatedByName = "Marija Manager"
    };

    [Fact]
    public async Task Deadlines_List_Open_Soonest_Due_First_Then_Completed()
    {
        var grain = await Building();
        var later = Deadline("Registration update", DateTime.UtcNow.AddDays(20));
        var sooner = Deadline("First assembly", DateTime.UtcNow.AddDays(10), custom: false);
        var done = Deadline("Tenant data", DateTime.UtcNow.AddDays(-5));
        await grain.AddDeadlineAsync(later);
        await grain.AddDeadlineAsync(sooner);
        await grain.AddDeadlineAsync(done);
        await grain.CompleteDeadlineAsync(done.Id, DateTime.UtcNow);

        var deadlines = await grain.GetDeadlinesAsync();
        deadlines.Select(d => d.Id).Should().Equal(sooner.Id, later.Id, done.Id);
        deadlines[0].IsCustom.Should().BeFalse();
        deadlines[2].CompletedAtUtc.Should().NotBeNull();
    }

    [Fact]
    public async Task Completing_Twice_Or_Removing_Works()
    {
        var grain = await Building();
        var deadline = Deadline("Insurance renewal", DateTime.UtcNow.AddMonths(6));
        await grain.AddDeadlineAsync(deadline);

        var firstAt = DateTime.UtcNow.AddDays(-1);
        await grain.CompleteDeadlineAsync(deadline.Id, firstAt);
        await grain.CompleteDeadlineAsync(deadline.Id, DateTime.UtcNow);
        (await grain.GetDeadlinesAsync()).Single().CompletedAtUtc.Should().Be(firstAt,
            "completing an already-completed deadline does not move the completion date");

        (await grain.RemoveDeadlineAsync(deadline.Id)).Id.Should().Be(deadline.Id);
        (await grain.GetDeadlinesAsync()).Should().BeEmpty();
        var missing = () => grain.RemoveDeadlineAsync(deadline.Id);
        await missing.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task Invalid_Deadlines_Are_Rejected()
    {
        var grain = await Building();

        var noTitle = () => grain.AddDeadlineAsync(Deadline(" ", DateTime.UtcNow.AddDays(5)));
        var noDue = () => grain.AddDeadlineAsync(Deadline("First assembly", DateTime.MinValue));

        await noTitle.Should().ThrowAsync<ArgumentException>();
        await noDue.Should().ThrowAsync<ArgumentException>();
        (await grain.GetDeadlinesAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Scheduler_Reminds_Managers_Once_Per_Stage()
    {
        var grain = await Building();
        var buildingId = grain.GetPrimaryKeyString();
        var managerEmail = $"manager-{Guid.NewGuid():N}@test.local";
        var user = _fixture.Cluster.GrainFactory.GetGrain<IUserGrain>(managerEmail);
        await user.RegisterAsync(new RegisterUserRequest
        {
            Email = managerEmail, DisplayName = managerEmail, Role = UserRole.Manager, Password = "S3curePass!"
        });
        await user.GrantBuildingAccessAsync(buildingId, BuildingRole.Manager);

        var soon = Deadline("Maintenance program", DateTime.UtcNow.AddDays(2), custom: false);
        var far = Deadline("Insurance renewal", DateTime.UtcNow.AddMonths(6));
        await grain.AddDeadlineAsync(soon);
        await grain.AddDeadlineAsync(far);

        var scheduler = _fixture.Cluster.GrainFactory.GetGrain<ISchedulerGrain>($"test-{Guid.NewGuid():N}");
        await scheduler.RunSweepAsync();

        var notifications = await _fixture.Cluster.GrainFactory.GetGrain<INotificationGrain>(managerEmail).GetRecentAsync();
        notifications.Count(n => n.Title.StartsWith("Deadline due")).Should().Be(1,
            "the 2-day deadline enters the 3-day reminder stage once");
        notifications.Should().NotContain(n => n.Title.Contains(far.Title),
            "nothing is sent for deadlines more than 7 days out");

        await scheduler.RunSweepAsync();
        var again = await _fixture.Cluster.GrainFactory.GetGrain<INotificationGrain>(managerEmail).GetRecentAsync();
        again.Count(n => n.Title.StartsWith("Deadline due")).Should().Be(1, "no repeat within the same stage");

        // Completing stops reminders even once overdue.
        await grain.CompleteDeadlineAsync(soon.Id, DateTime.UtcNow);
        await scheduler.RunSweepAsync();
        var third = await _fixture.Cluster.GrainFactory.GetGrain<INotificationGrain>(managerEmail).GetRecentAsync();
        third.Count(n => n.Title.Contains(soon.Title)).Should().Be(1);
    }
}
