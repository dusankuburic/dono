using BuildingManager.Api.Authorization;
using BuildingManager.Core.Enums;
using BuildingManager.Orleans.Interfaces;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Orleans;
using System.Security.Claims;
using Xunit;

namespace BuildingManager.Tests.Api;

public class BuildingAccessHandlerTests : IClassFixture<Orleans.ClusterFixture>
{
    private readonly Orleans.ClusterFixture _fixture;

    public BuildingAccessHandlerTests(Orleans.ClusterFixture fixture)
    {
        _fixture = fixture;
    }

    private IGrainFactory GrainFactory => _fixture.Cluster.GrainFactory;

    private static ClaimsPrincipal Principal(params (string Type, string Value)[] claims)
    {
        var identity = new ClaimsIdentity(claims.Select(c => new Claim(c.Type, c.Value)), "test");
        return new ClaimsPrincipal(identity);
    }

    private static HttpContext HttpContextWithBuilding(string? buildingId)
    {
        var httpContext = new DefaultHttpContext();
        if (buildingId is not null)
        {
            httpContext.Request.RouteValues["buildingId"] = buildingId;
        }

        return httpContext;
    }

    private async Task<bool> Evaluate(ClaimsPrincipal user, HttpContext resource)
    {
        var handler = new BuildingAccessHandler(GrainFactory);
        var requirement = new BuildingAccessRequirement();
        var context = new AuthorizationHandlerContext(new[] { requirement }, user, resource);
        await handler.HandleAsync(context);
        return context.HasSucceeded;
    }

    private async Task<IUserGrain> RegisteredUser(string email)
    {
        var grain = GrainFactory.GetGrain<IUserGrain>(email);
        await grain.RegisterAsync(new RegisterUserRequest
        {
            Email = email,
            DisplayName = "Test User",
            Role = UserRole.Owner,
            Password = "S3curePass!"
        });
        return grain;
    }

    [Fact]
    public async Task User_With_Granted_Access_Passes()
    {
        var email = $"access-{Guid.NewGuid():N}@example.com";
        var user = await RegisteredUser(email);
        await user.GrantBuildingAccessAsync("bldg-1", BuildingRole.Owner);

        var result = await Evaluate(
            Principal(("email", email), ("role", "Owner")),
            HttpContextWithBuilding("bldg-1"));

        result.Should().BeTrue();
    }

    [Fact]
    public async Task User_Without_Access_Is_Denied()
    {
        var email = $"no-access-{Guid.NewGuid():N}@example.com";
        await RegisteredUser(email);

        var result = await Evaluate(
            Principal(("email", email), ("role", "Owner")),
            HttpContextWithBuilding("bldg-42"));

        result.Should().BeFalse();
    }

    [Fact]
    public async Task Admin_Bypasses_Access_Check()
    {
        var email = $"admin-{Guid.NewGuid():N}@example.com";

        var result = await Evaluate(
            Principal(("email", email), ("role", "Admin")),
            HttpContextWithBuilding("any-building"));

        result.Should().BeTrue();
    }

    [Fact]
    public async Task CompanyAdmin_Bypasses_Access_Check()
    {
        var result = await Evaluate(
            Principal(("email", "boss@example.com"), ("role", "CompanyAdmin")),
            HttpContextWithBuilding("any-building"));

        result.Should().BeTrue();
    }

    [Fact]
    public async Task Revoked_Access_Is_Denied()
    {
        var email = $"revoke-{Guid.NewGuid():N}@example.com";
        var user = await RegisteredUser(email);
        await user.GrantBuildingAccessAsync("bldg-1", BuildingRole.Manager);
        await user.RevokeBuildingAccessAsync("bldg-1");

        var result = await Evaluate(
            Principal(("email", email), ("role", "Manager")),
            HttpContextWithBuilding("bldg-1"));

        result.Should().BeFalse();
    }

    private async Task<bool> EvaluateManage(ClaimsPrincipal user, HttpContext resource)
    {
        var handler = new ManageBuildingHandler(GrainFactory);
        var requirement = new ManageBuildingRequirement();
        var context = new AuthorizationHandlerContext(new[] { requirement }, user, resource);
        await handler.HandleAsync(context);
        return context.HasSucceeded;
    }

    [Fact]
    public async Task Manager_Rights_Come_From_The_Building_Membership_Not_The_Account_Role()
    {
        var email = $"roles-{Guid.NewGuid():N}@example.com";
        var user = await RegisteredUser(email);
        await user.GrantBuildingAccessAsync("bldg-1", BuildingRole.Owner);
        await user.GrantBuildingAccessAsync("bldg-2", BuildingRole.Manager);

        (await EvaluateManage(
            Principal(("email", email), ("role", "Manager")),
            HttpContextWithBuilding("bldg-1"))).Should().BeFalse("an owner membership never grants manager rights");
        (await EvaluateManage(
            Principal(("email", email), ("role", "Owner")),
            HttpContextWithBuilding("bldg-2"))).Should().BeTrue("a manager membership does, whatever the account role");
        (await EvaluateManage(
            Principal(("email", email), ("role", "Manager")),
            HttpContextWithBuilding("bldg-3"))).Should().BeFalse("no membership, no rights");
    }

    [Fact]
    public async Task Substitute_Managers_Can_Manage_And_Managers_Cannot_Manage_Without_A_Route()
    {
        var email = $"sub-{Guid.NewGuid():N}@example.com";
        var user = await RegisteredUser(email);
        await user.GrantBuildingAccessAsync("bldg-1", BuildingRole.SubstituteManager);

        (await EvaluateManage(
            Principal(("email", email), ("role", "Owner")),
            HttpContextWithBuilding("bldg-1"))).Should().BeTrue();
        (await EvaluateManage(
            Principal(("email", email), ("role", "Manager")),
            HttpContextWithBuilding(null))).Should().BeFalse();
    }

    [Fact]
    public async Task Admins_Manage_Any_Building()
    {
        (await EvaluateManage(
            Principal(("email", "boss@example.com"), ("role", "CompanyAdmin")),
            HttpContextWithBuilding("any-building"))).Should().BeTrue();
        (await EvaluateManage(
            Principal(("email", "root@example.com"), ("role", "Admin")),
            HttpContextWithBuilding("any-building"))).Should().BeTrue();
    }

    [Fact]
    public async Task Requests_Without_BuildingId_In_Route_Pass()
    {
        var email = $"list-{Guid.NewGuid():N}@example.com";
        await RegisteredUser(email);

        var result = await Evaluate(
            Principal(("email", email), ("role", "Owner")),
            HttpContextWithBuilding(buildingId: null));

        result.Should().BeTrue();
    }

    [Fact]
    public async Task Principal_Without_Email_Claim_Is_Denied()
    {
        var result = await Evaluate(
            Principal(("role", "Owner")),
            HttpContextWithBuilding("bldg-1"));

        result.Should().BeFalse();
    }
}
