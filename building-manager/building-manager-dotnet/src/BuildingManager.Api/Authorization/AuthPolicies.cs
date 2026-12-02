using BuildingManager.Core.Enums;
using BuildingManager.Orleans.Interfaces;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;

namespace BuildingManager.Api.Authorization;

public static class AuthPolicies
{
    public const string ManagerRole = "ManagerRole";
    public const string ManageOnly = "ManageOnly";
    public const string BuildingAccess = "BuildingAccess";

    public static readonly string[] ManageRoles = { "Manager", "SubstituteManager", "Admin", "CompanyAdmin" };

    public static bool IsAdmin(ClaimsPrincipal user) => AccountRole(user) is "Admin" or "CompanyAdmin";

    public static string? AccountRole(ClaimsPrincipal user) => user.FindFirst("role")?.Value;

    public static bool Manages(BuildingRole role) => role is BuildingRole.Manager or BuildingRole.SubstituteManager;

    public static void AddPolicies(AuthorizationOptions options)
    {
        options.AddPolicy(ManagerRole, policy => policy.RequireRole(ManageRoles));
        options.AddPolicy(ManageOnly, policy => policy
            .RequireAuthenticatedUser()
            .AddRequirements(new ManageBuildingRequirement()));
        options.AddPolicy(BuildingAccess, policy => policy
            .RequireAuthenticatedUser()
            .AddRequirements(new BuildingAccessRequirement()));
    }
}

public class ManageBuildingRequirement : IAuthorizationRequirement
{
}

public class BuildingAccessRequirement : IAuthorizationRequirement
{
}

public class BuildingAccessHandler : AuthorizationHandler<BuildingAccessRequirement, HttpContext>
{
    private readonly IGrainFactory _grainFactory;

    public BuildingAccessHandler(IGrainFactory grainFactory)
    {
        _grainFactory = grainFactory;
    }

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        BuildingAccessRequirement requirement,
        HttpContext httpContext)
    {
        if (AuthPolicies.IsAdmin(context.User))
        {
            context.Succeed(requirement);
            return;
        }

        var buildingId = httpContext.Request.RouteValues["buildingId"] as string;
        if (string.IsNullOrEmpty(buildingId))
        {
            context.Succeed(requirement);
            return;
        }

        var email = context.User.FindFirst("email")?.Value;
        if (string.IsNullOrEmpty(email))
        {
            return;
        }

        var userGrain = _grainFactory.GetGrain<IUserGrain>(email);
        if (await userGrain.HasBuildingAccessAsync(buildingId))
        {
            context.Succeed(requirement);
        }
    }
}

public class ManageBuildingHandler : AuthorizationHandler<ManageBuildingRequirement, HttpContext>
{
    private readonly IGrainFactory _grainFactory;

    public ManageBuildingHandler(IGrainFactory grainFactory)
    {
        _grainFactory = grainFactory;
    }

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        ManageBuildingRequirement requirement,
        HttpContext httpContext)
    {
        if (AuthPolicies.IsAdmin(context.User))
        {
            context.Succeed(requirement);
            return;
        }

        var buildingId = httpContext.Request.RouteValues["buildingId"] as string;
        var email = context.User.FindFirst("email")?.Value;
        if (string.IsNullOrEmpty(buildingId) || string.IsNullOrEmpty(email))
        {
            return;
        }

        var role = await _grainFactory.GetGrain<IUserGrain>(email).GetBuildingRoleAsync(buildingId);
        if (AuthPolicies.Manages(role))
        {
            context.Succeed(requirement);
        }
    }
}

public interface IBuildingAccess
{
    string? Email { get; }
    bool IsAdmin { get; }
    bool IsTenantAccount { get; }

    Task<BuildingRole> RoleAsync(string buildingId);
    Task<bool> CanManageAsync(string buildingId);

    Task<bool> IsOwnerAsync(string buildingId);
    Task<HashSet<string>> OwnedUnitsAsync(string buildingId);
}

public class BuildingAccessService : IBuildingAccess
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IGrainFactory _grainFactory;
    private readonly Dictionary<string, BuildingRole> _roles = new();
    private HashSet<string>? _ownedUnits;
    private string? _ownedUnitsBuilding;

    public BuildingAccessService(IHttpContextAccessor httpContextAccessor, IGrainFactory grainFactory)
    {
        _httpContextAccessor = httpContextAccessor;
        _grainFactory = grainFactory;
    }

    private ClaimsPrincipal User => _httpContextAccessor.HttpContext?.User ?? new ClaimsPrincipal();

    public string? Email => User.FindFirst("email")?.Value?.Trim().ToLowerInvariant();

    public bool IsAdmin => AuthPolicies.IsAdmin(User);

    public bool IsTenantAccount => AuthPolicies.AccountRole(User) == nameof(UserRole.Tenant);

    public async Task<BuildingRole> RoleAsync(string buildingId)
    {
        if (IsAdmin)
        {
            return BuildingRole.Manager;
        }

        if (_roles.TryGetValue(buildingId, out var cached))
        {
            return cached;
        }

        var role = Email is { } email
            ? await _grainFactory.GetGrain<IUserGrain>(email).GetBuildingRoleAsync(buildingId)
            : BuildingRole.None;
        _roles[buildingId] = role;
        return role;
    }

    public async Task<bool> CanManageAsync(string buildingId) =>
        AuthPolicies.Manages(await RoleAsync(buildingId));

    public async Task<bool> IsOwnerAsync(string buildingId) =>
        (await OwnedUnitsAsync(buildingId)).Count > 0;

    public async Task<HashSet<string>> OwnedUnitsAsync(string buildingId)
    {
        if (_ownedUnits is not null && _ownedUnitsBuilding == buildingId)
        {
            return _ownedUnits;
        }

        var units = new HashSet<string>();
        if (Email is { } email)
        {
            var residents = await _grainFactory.GetGrain<IBuildingGrain>(buildingId).GetResidentsAsync();
            units.UnionWith(residents
                .Where(r => r.UnitNumber is not null
                            && r.Role is ResidentRole.Owner or ResidentRole.CoOwner
                            && string.Equals(r.Email?.Trim(), email, StringComparison.OrdinalIgnoreCase))
                .Select(r => r.UnitNumber!));
        }

        _ownedUnits = units;
        _ownedUnitsBuilding = buildingId;
        return units;
    }
}
