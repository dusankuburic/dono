using System.Net.Http;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace BuildingManager.Blazor.Services;

public interface IBuildingAccessService
{
    Task<bool> IsAdminAsync();

    Task<bool> CanCreateBuildingsAsync();

    Task<bool> CanManageAsync(string buildingId);
}

public class BuildingAccessService : IBuildingAccessService
{
    private readonly HttpClient _httpClient;
    private readonly Task<AuthenticationState> _authState;
    private readonly Dictionary<string, bool> _canManage = new();

    public BuildingAccessService([FromKeyedServices("ApiHttpClient")] HttpClient httpClient,
        AuthenticationStateProvider authStateProvider)
    {
        _httpClient = httpClient;
        _authState = authStateProvider.GetAuthenticationStateAsync();
    }

    public async Task<bool> IsAdminAsync()
    {
        var user = (await _authState).User;
        return user.IsInRole("Admin") || user.IsInRole("CompanyAdmin");
    }

    public async Task<bool> CanCreateBuildingsAsync() =>
        UserRoles.CanManage((await _authState).User) || await IsAdminAsync();

    public async Task<bool> CanManageAsync(string buildingId)
    {
        if (await IsAdminAsync())
        {
            return true;
        }

        if (_canManage.TryGetValue(buildingId, out var cached))
        {
            return cached;
        }

        var response = await _httpClient.GetAsync($"/api/buildings/{Uri.EscapeDataString(buildingId)}/role");
        await ApiErrors.EnsureSuccessAsync(response, "Could not load your role for this building.");
        var role = await response.Content.ReadFromJsonAsync<CallerBuildingRole>()
                   ?? throw new InvalidOperationException("Could not load your role for this building.");
        _canManage[buildingId] = role.CanManage;
        return role.CanManage;
    }

    private sealed record CallerBuildingRole(string Role, bool CanManage);
}
