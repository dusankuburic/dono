using System.Net.Http;
using System.Net.Http.Json;
using BuildingManager.Core.Enums;
using BuildingManager.Orleans.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace BuildingManager.Blazor.Services;

public class BuildingService : IBuildingService
{
    private static readonly TimeSpan ListCacheLifetime = TimeSpan.FromSeconds(30);

    private readonly HttpClient _httpClient;
    private readonly SemaphoreSlim _listLock = new(1, 1);

    private List<BuildingSummary>? _buildings;
    private DateTime _buildingsFetchedAt;

    public event Action? BuildingsChanged;

    public BuildingService([FromKeyedServices("ApiHttpClient")] HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    private static string Building(string buildingId) => $"/api/buildings/{Uri.EscapeDataString(buildingId)}";

    public async Task<List<BuildingSummary>> GetBuildingsAsync()
    {
        if (_buildings is not null && DateTime.UtcNow - _buildingsFetchedAt < ListCacheLifetime)
            return _buildings;

        await _listLock.WaitAsync();
        try
        {
            if (_buildings is not null && DateTime.UtcNow - _buildingsFetchedAt < ListCacheLifetime)
                return _buildings;

            var response = await _httpClient.GetAsync("/api/buildings");
            await ApiErrors.EnsureSuccessAsync(response, "Could not load the buildings.");
            _buildings = await response.Content.ReadFromJsonAsync<List<BuildingSummary>>()
                ?? throw new InvalidOperationException("The API returned an empty building list response.");
            _buildingsFetchedAt = DateTime.UtcNow;
            return _buildings;
        }
        finally
        {
            _listLock.Release();
        }
    }

    public void ForgetBuildings()
    {
        _buildings = null;
        BuildingsChanged?.Invoke();
    }

    public async Task<BuildingSummary?> GetBuildingAsync(string buildingId)
    {
        var response = await _httpClient.GetAsync(Building(buildingId));
        await ApiErrors.EnsureSuccessAsync(response, "Could not load the building.");
        return await response.Content.ReadFromJsonAsync<BuildingSummary>();
    }

    public async Task InitializeBuildingAsync(string buildingId, BuildingInfoRequest info)
    {
        var response = await _httpClient.PostAsJsonAsync($"{Building(buildingId)}/initialize", info);
        await ApiErrors.EnsureSuccessAsync(response, "Could not create the building.");
        ForgetBuildings();
    }

    public async Task<BuildingInfo> GetBuildingInfoAsync(string buildingId)
    {
        var response = await _httpClient.GetAsync($"{Building(buildingId)}/info");
        await ApiErrors.EnsureSuccessAsync(response, "Could not load the building's details.");
        return await response.Content.ReadFromJsonAsync<BuildingInfo>()
            ?? throw new InvalidOperationException("The API returned empty building details.");
    }

    public async Task UpdateBuildingAsync(string buildingId, BuildingInfoRequest info)
    {
        var response = await _httpClient.PutAsJsonAsync(Building(buildingId), info);
        await ApiErrors.EnsureSuccessAsync(response, "Could not save the building's details.");
        ForgetBuildings();
    }

    public async Task<IEnumerable<UnitInfo>> GetUnitsAsync(string buildingId)
    {
        var response = await _httpClient.GetAsync($"{Building(buildingId)}/units");
        await ApiErrors.EnsureSuccessAsync(response, "Could not load the units.");
        return await response.Content.ReadFromJsonAsync<IEnumerable<UnitInfo>>() ?? Enumerable.Empty<UnitInfo>();
    }

    public async Task AddUnitAsync(string buildingId, UnitInfoRequest unit)
    {
        var response = await _httpClient.PostAsJsonAsync($"{Building(buildingId)}/units", unit);
        await ApiErrors.EnsureSuccessAsync(response, "Could not save the unit.");
    }

    public async Task RemoveUnitAsync(string buildingId, string unitNumber)
    {
        var response = await _httpClient.DeleteAsync($"{Building(buildingId)}/units/{Uri.EscapeDataString(unitNumber)}");
        await ApiErrors.EnsureSuccessAsync(response, "Could not remove the unit.");
    }

    public async Task<IEnumerable<ResidentInfo>> GetResidentsAsync(string buildingId, bool includeInactive = false)
    {
        var url = includeInactive ? $"{Building(buildingId)}/residents?includeInactive=true" : $"{Building(buildingId)}/residents";
        var response = await _httpClient.GetAsync(url);
        await ApiErrors.EnsureSuccessAsync(response, "Could not load the residents.");
        return await response.Content.ReadFromJsonAsync<IEnumerable<ResidentInfo>>() ?? Enumerable.Empty<ResidentInfo>();
    }

    public async Task AddResidentAsync(string buildingId, ResidentInfoRequest resident)
    {
        var response = await _httpClient.PostAsJsonAsync($"{Building(buildingId)}/residents", resident);
        await ApiErrors.EnsureSuccessAsync(response, "Could not add the resident.");
    }

    public async Task UpdateResidentAsync(string buildingId, Guid residentId, ResidentInfoRequest resident)
    {
        var response = await _httpClient.PutAsJsonAsync($"{Building(buildingId)}/residents/{residentId}", resident);
        await ApiErrors.EnsureSuccessAsync(response, "Could not save the resident.");
    }

    public async Task MoveOutResidentAsync(string buildingId, Guid residentId)
    {
        var response = await _httpClient.DeleteAsync($"{Building(buildingId)}/residents/{residentId}");
        await ApiErrors.EnsureSuccessAsync(response, "Could not move the resident out.");
    }

    public async Task<IEnumerable<KeyInfo>> GetKeysAsync(string buildingId)
    {
        var response = await _httpClient.GetAsync($"{Building(buildingId)}/keys");
        await ApiErrors.EnsureSuccessAsync(response, "Could not load the keys.");
        return await response.Content.ReadFromJsonAsync<IEnumerable<KeyInfo>>() ?? Enumerable.Empty<KeyInfo>();
    }

    public async Task AddKeyAsync(string buildingId, KeyInfoRequest key)
    {
        var response = await _httpClient.PostAsJsonAsync($"{Building(buildingId)}/keys", key);
        await ApiErrors.EnsureSuccessAsync(response, "Could not add the key.");
    }

    public async Task CheckoutKeyAsync(string buildingId, Guid keyId, KeyCheckoutRequest checkout)
    {
        var response = await _httpClient.PostAsJsonAsync($"{Building(buildingId)}/keys/{keyId}/checkout", checkout);
        await ApiErrors.EnsureSuccessAsync(response, "Could not check the key out.");
    }

    public async Task CheckinKeyAsync(string buildingId, Guid keyId, string? condition, string? notes)
    {
        var response = await _httpClient.PostAsJsonAsync($"{Building(buildingId)}/keys/{keyId}/checkin",
            new { Condition = condition, Notes = notes });
        await ApiErrors.EnsureSuccessAsync(response, "Could not check the key in.");
    }

    public async Task SetKeyStatusAsync(string buildingId, Guid keyId, KeyStatus status, string? note)
    {
        var response = await _httpClient.PutAsJsonAsync($"{Building(buildingId)}/keys/{keyId}/status",
            new { Status = status, Note = note });
        await ApiErrors.EnsureSuccessAsync(response, "Could not change the key's status.");
    }

    public async Task<List<KeyCheckoutRecord>> GetKeyHistoryAsync(string buildingId, Guid keyId)
    {
        var response = await _httpClient.GetAsync($"{Building(buildingId)}/keys/{keyId}/history");
        await ApiErrors.EnsureSuccessAsync(response, "Could not load the key's history.");
        return await response.Content.ReadFromJsonAsync<List<KeyCheckoutRecord>>() ?? new List<KeyCheckoutRecord>();
    }

    public async Task<IEnumerable<WorkOrderInfo>> GetWorkOrdersAsync(string buildingId, WorkOrderStatus? status = null)
    {
        var url = $"{Building(buildingId)}/workorders";
        if (status.HasValue)
        {
            url += $"?status={(int)status.Value}";
        }
        var response = await _httpClient.GetAsync(url);
        await ApiErrors.EnsureSuccessAsync(response, "Could not load the work orders.");
        return await response.Content.ReadFromJsonAsync<IEnumerable<WorkOrderInfo>>() ?? Enumerable.Empty<WorkOrderInfo>();
    }

    public async Task<WorkOrderInfo> CreateWorkOrderAsync(string buildingId, CreateWorkOrderRequest request)
    {
        var response = await _httpClient.PostAsJsonAsync($"{Building(buildingId)}/workorders", request);
        await ApiErrors.EnsureSuccessAsync(response, "Could not report the problem.");
        return await response.Content.ReadFromJsonAsync<WorkOrderInfo>()
            ?? throw new InvalidOperationException("The API returned an empty work order response.");
    }

    public async Task<WorkOrderInfo> UpdateWorkOrderStatusAsync(string buildingId, Guid workOrderId, WorkOrderStatus status, string? notes)
    {
        var response = await _httpClient.PatchAsJsonAsync($"{Building(buildingId)}/workorders/{workOrderId}/status",
            new { Status = status, Notes = notes });
        await ApiErrors.EnsureSuccessAsync(response, "Could not update the work order.");
        return await response.Content.ReadFromJsonAsync<WorkOrderInfo>()
            ?? throw new InvalidOperationException("The API returned an empty work order response.");
    }

    public async Task<WorkOrderInfo> UpdateWorkOrderDetailsAsync(string buildingId, Guid workOrderId, UpdateWorkOrderDetailsRequest request)
    {
        var response = await _httpClient.PatchAsJsonAsync($"{Building(buildingId)}/workorders/{workOrderId}", request);
        await ApiErrors.EnsureSuccessAsync(response, "Could not update the work order details.");
        return await response.Content.ReadFromJsonAsync<WorkOrderInfo>()
            ?? throw new InvalidOperationException("The API returned an empty work order response.");
    }

    public async Task<FinancialSummary> GetFinancialSummaryAsync(string buildingId)
    {
        var response = await _httpClient.GetAsync($"{Building(buildingId)}/finance/summary");
        await ApiErrors.EnsureSuccessAsync(response, "Could not load the financial summary.");
        return await response.Content.ReadFromJsonAsync<FinancialSummary>()
            ?? throw new InvalidOperationException("The API returned an empty financial summary response.");
    }

    public async Task SetFeeStructureAsync(string buildingId, string name, decimal amountPerM2, decimal? fixedAmount, DateTime? effectiveFrom = null)
    {
        var response = await _httpClient.PostAsJsonAsync($"{Building(buildingId)}/finance/fee-structure",
            new
            {
                Name = name,
                AmountPerM2 = amountPerM2,
                FixedAmount = fixedAmount,
                EffectiveFrom = effectiveFrom?.ToString("yyyy-MM-dd")
            });
        await ApiErrors.EnsureSuccessAsync(response, "Could not save the fee.");
    }

    public async Task<List<FeeStructureInfo>> GetFeeStructuresAsync(string buildingId)
    {
        var response = await _httpClient.GetAsync($"{Building(buildingId)}/finance/fee-structures");
        await ApiErrors.EnsureSuccessAsync(response, "Could not load the fee structures.");
        return await response.Content.ReadFromJsonAsync<List<FeeStructureInfo>>() ?? new List<FeeStructureInfo>();
    }

    public async Task<List<BuildingMember>> GetMembersAsync(string buildingId)
    {
        var response = await _httpClient.GetAsync($"{Building(buildingId)}/access");
        await ApiErrors.EnsureSuccessAsync(response, "Could not load the access list.");
        return await response.Content.ReadFromJsonAsync<List<BuildingMember>>() ?? new List<BuildingMember>();
    }

    public async Task GrantAccessAsync(string buildingId, string email, UserRole role)
    {
        var response = await _httpClient.PutAsync(
            $"{Building(buildingId)}/access/{Uri.EscapeDataString(email)}?role={role}", content: null);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            throw new InvalidOperationException($"There is no account registered with {email}.");
        }
        await ApiErrors.EnsureSuccessAsync(response, "Could not grant access.");
    }

    public async Task RevokeAccessAsync(string buildingId, string email)
    {
        var response = await _httpClient.DeleteAsync(
            $"{Building(buildingId)}/access/{Uri.EscapeDataString(email)}");
        await ApiErrors.EnsureSuccessAsync(response, "Could not revoke access.");
    }

    public async Task<CommunityRegistrationInfo> GetRegistrationAsync(string buildingId)
    {
        var response = await _httpClient.GetAsync($"{Building(buildingId)}/registration");
        await ApiErrors.EnsureSuccessAsync(response, "Could not load community registration.");
        return await response.Content.ReadFromJsonAsync<CommunityRegistrationInfo>()
            ?? new CommunityRegistrationInfo();
    }

    public async Task<CommunityRegistrationInfo> UpdateRegistrationAsync(string buildingId, CommunityRegistrationRequest request)
    {
        var response = await _httpClient.PutAsJsonAsync($"{Building(buildingId)}/registration", request);
        await ApiErrors.EnsureSuccessAsync(response, "Could not save community registration.");
        return await response.Content.ReadFromJsonAsync<CommunityRegistrationInfo>()
            ?? new CommunityRegistrationInfo();
    }

    public async Task<List<ServiceProviderInfo>> GetServiceProvidersAsync(string buildingId, bool includeInactive = false)
    {
        var url = includeInactive ? $"{Building(buildingId)}/providers?includeInactive=true" : $"{Building(buildingId)}/providers";
        var response = await _httpClient.GetAsync(url);
        await ApiErrors.EnsureSuccessAsync(response, "Could not load service providers.");
        return await response.Content.ReadFromJsonAsync<List<ServiceProviderInfo>>() ?? new List<ServiceProviderInfo>();
    }

    public async Task<ServiceProviderInfo> AddServiceProviderAsync(string buildingId, ServiceProviderRequest request)
    {
        var response = await _httpClient.PostAsJsonAsync($"{Building(buildingId)}/providers", request);
        await ApiErrors.EnsureSuccessAsync(response, "Could not add the service provider.");
        return await response.Content.ReadFromJsonAsync<ServiceProviderInfo>()
            ?? throw new InvalidOperationException("The API returned an empty service provider response.");
    }

    public async Task<ServiceProviderInfo> UpdateServiceProviderAsync(string buildingId, Guid providerId, ServiceProviderRequest request)
    {
        var response = await _httpClient.PutAsJsonAsync($"{Building(buildingId)}/providers/{providerId}", request);
        await ApiErrors.EnsureSuccessAsync(response, "Could not save the service provider.");
        return await response.Content.ReadFromJsonAsync<ServiceProviderInfo>()
            ?? throw new InvalidOperationException("The API returned an empty service provider response.");
    }

    public async Task RemoveServiceProviderAsync(string buildingId, Guid providerId)
    {
        var response = await _httpClient.DeleteAsync($"{Building(buildingId)}/providers/{providerId}");
        await ApiErrors.EnsureSuccessAsync(response, "Could not remove the service provider.");
    }

    public async Task<List<ReservationInfo>> GetReservationsAsync(string buildingId, DateTime? fromUtc = null)
    {
        var url = fromUtc is { } f
            ? $"{Building(buildingId)}/reservations?from={Uri.EscapeDataString(f.ToString("O"))}"
            : $"{Building(buildingId)}/reservations";
        var response = await _httpClient.GetAsync(url);
        await ApiErrors.EnsureSuccessAsync(response, "Could not load reservations.");
        return await response.Content.ReadFromJsonAsync<List<ReservationInfo>>() ?? new List<ReservationInfo>();
    }

    public async Task<ReservationInfo> CreateReservationAsync(string buildingId, CreateReservationRequest request)
    {
        var response = await _httpClient.PostAsJsonAsync($"{Building(buildingId)}/reservations", request);
        await ApiErrors.EnsureSuccessAsync(response, "Could not create the reservation.");
        return await response.Content.ReadFromJsonAsync<ReservationInfo>()
            ?? throw new InvalidOperationException("The API returned an empty reservation response.");
    }

    public async Task<ReservationInfo> ApproveReservationAsync(string buildingId, Guid reservationId, string? note = null)
    {
        var response = await _httpClient.PostAsJsonAsync($"{Building(buildingId)}/reservations/{reservationId}/approve", new { Note = note });
        await ApiErrors.EnsureSuccessAsync(response, "Could not approve the reservation.");
        return await response.Content.ReadFromJsonAsync<ReservationInfo>()
            ?? throw new InvalidOperationException("The API returned an empty reservation response.");
    }

    public async Task<ReservationInfo> DeclineReservationAsync(string buildingId, Guid reservationId, string? note = null)
    {
        var response = await _httpClient.PostAsJsonAsync($"{Building(buildingId)}/reservations/{reservationId}/decline", new { Note = note });
        await ApiErrors.EnsureSuccessAsync(response, "Could not decline the reservation.");
        return await response.Content.ReadFromJsonAsync<ReservationInfo>()
            ?? throw new InvalidOperationException("The API returned an empty reservation response.");
    }

    public async Task<ReservationInfo> CancelReservationAsync(string buildingId, Guid reservationId)
    {
        var response = await _httpClient.DeleteAsync($"{Building(buildingId)}/reservations/{reservationId}");
        await ApiErrors.EnsureSuccessAsync(response, "Could not cancel the reservation.");
        return await response.Content.ReadFromJsonAsync<ReservationInfo>()
            ?? throw new InvalidOperationException("The API returned an empty reservation response.");
    }
}
