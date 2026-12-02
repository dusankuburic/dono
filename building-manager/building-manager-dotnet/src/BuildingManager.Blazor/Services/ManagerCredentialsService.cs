using System.Net.Http;
using System.Net.Http.Json;
using BuildingManager.Orleans.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace BuildingManager.Blazor.Services;

public interface IManagerCredentialsService
{
    Task<ManagerCredentialsInfo> GetAsync();
    Task<ManagerCredentialsInfo> UpdateAsync(ManagerCredentialsRequest request);
}

public class ManagerCredentialsService : IManagerCredentialsService
{
    private readonly HttpClient _httpClient;

    public ManagerCredentialsService([FromKeyedServices("ApiHttpClient")] HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<ManagerCredentialsInfo> GetAsync()
    {
        var response = await _httpClient.GetAsync("/api/auth/credentials");
        await ApiErrors.EnsureSuccessAsync(response, "Could not load your professional credentials.");
        return await response.Content.ReadFromJsonAsync<ManagerCredentialsInfo>()
            ?? new ManagerCredentialsInfo();
    }

    public async Task<ManagerCredentialsInfo> UpdateAsync(ManagerCredentialsRequest request)
    {
        var response = await _httpClient.PutAsJsonAsync("/api/auth/credentials", request);
        await ApiErrors.EnsureSuccessAsync(response, "Could not save your professional credentials.");
        return await response.Content.ReadFromJsonAsync<ManagerCredentialsInfo>()
            ?? new ManagerCredentialsInfo();
    }
}
