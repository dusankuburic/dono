using BuildingManager.Core.Enums;
using BuildingManager.Orleans.Grains;
using BuildingManager.Orleans.Interfaces;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Storage;
using Orleans.TestingHost;
using Xunit;

namespace BuildingManager.Tests.Orleans;

public class UserGrainClusterTests : IClassFixture<ClusterFixture>
{
    private readonly ClusterFixture _fixture;

    public UserGrainClusterTests(ClusterFixture fixture)
    {
        _fixture = fixture;
    }

    private IGrainFactory GrainFactory => _fixture.Cluster.GrainFactory;

    private IUserGrain GetUserGrain() =>
        GrainFactory.GetGrain<IUserGrain>($"user-{Guid.NewGuid():N}@example.com");

    private static RegisterUserRequest RegisterRequest(string password = "S3curePass!") => new()
    {
        Email = "ignored-by-grain-key",
        DisplayName = "Petar Petrovic",
        Role = UserRole.Manager,
        Password = password
    };

    [Fact]
    public async Task Register_Then_Validate_Password()
    {
        var grain = GetUserGrain();
        await grain.RegisterAsync(RegisterRequest());

        (await grain.ValidatePasswordAsync("S3curePass!")).Should().BeTrue();
        (await grain.ValidatePasswordAsync("wrong")).Should().BeFalse();
    }

    [Fact]
    public async Task Duplicate_Registration_Is_Rejected()
    {
        var grain = GetUserGrain();
        await grain.RegisterAsync(RegisterRequest());

        var act = () => grain.RegisterAsync(RegisterRequest());

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task Unknown_Account_Validation_Returns_False_Like_A_Wrong_Password()
    {
        var grain = GetUserGrain();

        (await grain.ValidatePasswordAsync("S3curePass!")).Should().BeFalse();
    }

    [Fact]
    public async Task Profile_Of_Unregistered_Account_Throws()
    {
        var grain = GetUserGrain();

        var act = () => grain.GetProfileAsync();

        await act.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task Registered_Profile_Has_No_Password_Material()
    {
        var grain = GetUserGrain();
        await grain.RegisterAsync(RegisterRequest());

        var profile = await grain.GetProfileAsync();

        profile.UserId.Should().NotBe(Guid.Empty);
        profile.DisplayName.Should().Be("Petar Petrovic");
        profile.Role.Should().Be(UserRole.Manager);
        profile.LastLoginAt.Should().BeNull("only successful logins update it");

        await grain.ValidatePasswordAsync("S3curePass!");
        (await grain.GetProfileAsync()).LastLoginAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Registration_Validates_Password_Length()
    {
        var grain = GetUserGrain();

        var act = () => grain.RegisterAsync(RegisterRequest("short"));

        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task ChangePassword_Requires_Correct_Current_Password()
    {
        var grain = GetUserGrain();
        await grain.RegisterAsync(RegisterRequest());

        var wrongCurrent = () => grain.ChangePasswordAsync("nope", "NewS3curePass!");
        await wrongCurrent.Should().ThrowAsync<InvalidOperationException>();

        await grain.ChangePasswordAsync("S3curePass!", "NewS3curePass!");
        (await grain.ValidatePasswordAsync("NewS3curePass!")).Should().BeTrue();
        (await grain.ValidatePasswordAsync("S3curePass!")).Should().BeFalse();
    }

    [Fact]
    public async Task Building_Access_Grant_And_Revoke_Roundtrip()
    {
        var grain = GetUserGrain();
        await grain.RegisterAsync(RegisterRequest());

        (await grain.HasBuildingAccessAsync("bldg-1")).Should().BeFalse();

        await grain.GrantBuildingAccessAsync("bldg-1", BuildingRole.Owner);
        await grain.GrantBuildingAccessAsync("bldg-2", BuildingRole.Tenant);
        await grain.GrantBuildingAccessAsync("bldg-1", BuildingRole.Owner);

        (await grain.HasBuildingAccessAsync("bldg-1")).Should().BeTrue();
        (await grain.GetAccessibleBuildingIdsAsync()).Should().BeEquivalentTo(new[] { "bldg-1", "bldg-2" });

        await grain.RevokeBuildingAccessAsync("bldg-1");

        (await grain.HasBuildingAccessAsync("bldg-1")).Should().BeFalse();
        (await grain.GetAccessibleBuildingIdsAsync()).Should().BeEquivalentTo(new[] { "bldg-2" });
    }

    [Fact]
    public async Task Building_Roles_Are_Stored_Per_Building_And_Follow_Regrants()
    {
        var grain = GetUserGrain();
        await grain.RegisterAsync(RegisterRequest());

        (await grain.GetBuildingRoleAsync("bldg-1")).Should().Be(BuildingRole.None);

        await grain.GrantBuildingAccessAsync("bldg-1", BuildingRole.Manager);
        await grain.GrantBuildingAccessAsync("bldg-2", BuildingRole.Tenant);

        (await grain.GetBuildingRoleAsync("bldg-1")).Should().Be(BuildingRole.Manager);
        (await grain.GetBuildingRoleAsync("bldg-2")).Should().Be(BuildingRole.Tenant);
        (await grain.GetMembershipsAsync()).Should().BeEquivalentTo(new[]
        {
            new BuildingMembership { BuildingId = "bldg-1", Role = BuildingRole.Manager },
            new BuildingMembership { BuildingId = "bldg-2", Role = BuildingRole.Tenant }
        });

        await grain.GrantBuildingAccessAsync("bldg-1", BuildingRole.Owner);
        (await grain.GetBuildingRoleAsync("bldg-1")).Should().Be(BuildingRole.Owner, "a regrant replaces the role");

        await grain.RevokeBuildingAccessAsync("bldg-1");
        (await grain.GetBuildingRoleAsync("bldg-1")).Should().Be(BuildingRole.None);

        var unknownRole = () => grain.GrantBuildingAccessAsync("bldg-3", BuildingRole.None);
        await unknownRole.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task Memberships_Without_A_Stored_Role_Fall_Back_To_The_Account_Role()
    {
        var grain = GetUserGrain();
        var legacy = new UserAccountState
        {
            UserId = Guid.NewGuid(),
            Email = grain.GetPrimaryKeyString(),
            DisplayName = "Legacy Manager",
            Role = UserRole.Manager,
            PasswordHash = "hash",
            CreatedAt = DateTime.UtcNow,
            AccessibleBuildingIds = new List<string> { "legacy-1" }
        };
        var storage = ((InProcessSiloHandle)_fixture.Cluster.Primary).SiloHost.Services
            .GetRequiredKeyedService<IGrainStorage>("buildingStorage");
        await storage.WriteStateAsync("user", grain.GetGrainId(), new GrainState<UserAccountState>(legacy));

        (await grain.GetBuildingRoleAsync("legacy-1")).Should().Be(BuildingRole.Manager,
            "memberships created before roles existed keep working for manager accounts");
        (await grain.GetMembershipsAsync()).Should().ContainSingle(m => m.BuildingId == "legacy-1" && m.Role == BuildingRole.Manager);
    }

    [Fact]
    public async Task Grant_Access_To_Unregistered_Account_Throws()
    {
        var grain = GetUserGrain();

        var act = () => grain.GrantBuildingAccessAsync("bldg-1", BuildingRole.Owner);

        await act.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task Unregistered_Account_Has_No_Access()
    {
        var grain = GetUserGrain();

        (await grain.HasBuildingAccessAsync("bldg-1")).Should().BeFalse();
        (await grain.GetAccessibleBuildingIdsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Grant_And_Revoke_Keep_The_Building_Member_Index_In_Sync()
    {

        var buildingId = $"bldg-{Guid.NewGuid():N}";
        var alice = GetUserGrain();
        var bob = GetUserGrain();
        await alice.RegisterAsync(RegisterRequest());
        await bob.RegisterAsync(RegisterRequest());
        var index = GrainFactory.GetGrain<IBuildingAccessGrain>(buildingId);

        await alice.GrantBuildingAccessAsync(buildingId, BuildingRole.Manager);
        await bob.GrantBuildingAccessAsync(buildingId, BuildingRole.Owner);
        await alice.GrantBuildingAccessAsync(buildingId, BuildingRole.SubstituteManager);

        (await index.GetMemberEmailsAsync()).Should().BeEquivalentTo(
            alice.GetPrimaryKeyString(), bob.GetPrimaryKeyString());

        await alice.RevokeBuildingAccessAsync(buildingId);

        (await index.GetMemberEmailsAsync()).Should().BeEquivalentTo(bob.GetPrimaryKeyString());
    }

    [Fact]
    public async Task Failed_Grant_To_Unregistered_Account_Does_Not_Touch_The_Index()
    {
        var buildingId = $"bldg-{Guid.NewGuid():N}";

        var act = () => GetUserGrain().GrantBuildingAccessAsync(buildingId, BuildingRole.Owner);

        await act.Should().ThrowAsync<KeyNotFoundException>();
        (await GrainFactory.GetGrain<IBuildingAccessGrain>(buildingId).GetMemberEmailsAsync()).Should().BeEmpty();
    }
}

public class UserSessionGrainClusterTests : IClassFixture<ClusterFixture>
{
    private readonly ClusterFixture _fixture;

    public UserSessionGrainClusterTests(ClusterFixture fixture)
    {
        _fixture = fixture;
    }

    private IGrainFactory GrainFactory => _fixture.Cluster.GrainFactory;

    private static UserSession Session(DateTime? expiresAt = null) => new()
    {
        UserId = Guid.NewGuid().ToString(),
        Email = "user@example.com",
        Role = UserRole.Owner,
        AccessibleBuildingIds = new List<string>(),
        CreatedAt = DateTime.UtcNow,
        LastActivityAt = DateTime.UtcNow,
        ExpiresAt = expiresAt ?? DateTime.UtcNow.AddHours(1)
    };

    [Fact]
    public async Task Started_Session_Is_Valid()
    {
        var grain = GrainFactory.GetGrain<IUserSessionGrain>(Guid.NewGuid().ToString("N"));
        await grain.StartSessionAsync(Session());

        (await grain.ValidateSessionAsync()).Should().BeTrue();
        (await grain.GetSessionAsync()).Email.Should().Be("user@example.com");
    }

    [Fact]
    public async Task Unstarted_Session_Is_Invalid()
    {
        var grain = GrainFactory.GetGrain<IUserSessionGrain>(Guid.NewGuid().ToString("N"));

        (await grain.ValidateSessionAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task Terminated_Session_Is_Invalid()
    {
        var grain = GrainFactory.GetGrain<IUserSessionGrain>(Guid.NewGuid().ToString("N"));
        await grain.StartSessionAsync(Session());

        await grain.TerminateAsync();

        (await grain.ValidateSessionAsync()).Should().BeFalse("logout must revoke the token");
    }

    [Fact]
    public async Task Expired_Session_Is_Invalid()
    {
        var grain = GrainFactory.GetGrain<IUserSessionGrain>(Guid.NewGuid().ToString("N"));
        await grain.StartSessionAsync(Session(expiresAt: DateTime.UtcNow.AddMinutes(-1)));

        (await grain.ValidateSessionAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task Building_Access_Tracks_Add_And_Remove()
    {
        var grain = GrainFactory.GetGrain<IUserSessionGrain>(Guid.NewGuid().ToString("N"));
        await grain.StartSessionAsync(Session());

        await grain.AddBuildingAccessAsync("bldg-a");
        await grain.AddBuildingAccessAsync("bldg-b");
        await grain.AddBuildingAccessAsync("bldg-a");

        var access = (await grain.GetAccessibleBuildingsAsync()).ToList();
        access.Should().BeEquivalentTo(new[] { "bldg-a", "bldg-b" });

        await grain.RemoveBuildingAccessAsync("bldg-a");
        (await grain.GetAccessibleBuildingsAsync()).Should().BeEquivalentTo(new[] { "bldg-b" });
    }
}
