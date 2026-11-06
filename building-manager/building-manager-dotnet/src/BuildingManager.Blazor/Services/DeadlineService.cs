using System.Net.Http;
using System.Net.Http.Json;
using BuildingManager.Orleans.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace BuildingManager.Blazor.Services;

/// <summary>Legal deadlines. Failures throw InvalidOperationException with the API's message.</summary>
public interface IDeadlineService
{
    Task<List<DeadlineInfo>> GetAsync(string buildingId);
    Task<DeadlineInfo> AddAsync(string buildingId, string title, string? description, string? legalBasis, DateTime dueAtUtc, bool isCustom);
    Task CompleteAsync(string buildingId, Guid deadlineId);
    Task RemoveAsync(string buildingId, Guid deadlineId);
}

public class DeadlineService : IDeadlineService
{
    private readonly HttpClient _httpClient;

    public DeadlineService([FromKeyedServices("ApiHttpClient")] HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    private static string Base(string buildingId) => $"/api/buildings/{Uri.EscapeDataString(buildingId)}/deadlines";

    public async Task<List<DeadlineInfo>> GetAsync(string buildingId)
    {
        var response = await _httpClient.GetAsync(Base(buildingId));
        await ApiErrors.EnsureSuccessAsync(response, "Could not load the deadlines.");
        return await response.Content.ReadFromJsonAsync<List<DeadlineInfo>>() ?? new();
    }

    public async Task<DeadlineInfo> AddAsync(string buildingId, string title, string? description,
        string? legalBasis, DateTime dueAtUtc, bool isCustom)
    {
        var response = await _httpClient.PostAsJsonAsync(Base(buildingId), new
        {
            Title = title,
            Description = description,
            LegalBasis = legalBasis,
            DueAtUtc = dueAtUtc,
            IsCustom = isCustom
        });
        await ApiErrors.EnsureSuccessAsync(response, "Could not add the deadline.");
        return await response.Content.ReadFromJsonAsync<DeadlineInfo>()
            ?? throw new InvalidOperationException("Could not add the deadline.");
    }

    public async Task CompleteAsync(string buildingId, Guid deadlineId)
    {
        var response = await _httpClient.PostAsync($"{Base(buildingId)}/{deadlineId}/complete", null);
        await ApiErrors.EnsureSuccessAsync(response, "Could not complete the deadline.");
    }

    public async Task RemoveAsync(string buildingId, Guid deadlineId)
    {
        var response = await _httpClient.DeleteAsync($"{Base(buildingId)}/{deadlineId}");
        await ApiErrors.EnsureSuccessAsync(response, "Could not delete the deadline.");
    }
}

/// <summary>
/// The statutory deadlines from the Law on Housing (UC-012), offered as
/// templates that pre-fill the form; managers confirm or adjust the due date.
/// </summary>
public record DeadlineTemplate(string Title, string LegalBasis, int DaysFromNow, int? Month, int? Day)
{
    public DateTime SuggestedDue(DateTime today)
    {
        if (Month is { } month && Day is { } day)
        {
            var thisYear = new DateTime(today.Year, month, day, 23, 59, 0, DateTimeKind.Utc);
            return thisYear >= today ? thisYear : thisYear.AddYears(1);
        }

        return today.AddDays(DaysFromNow);
    }
}

public static class DeadlineTemplates
{
    public static readonly List<DeadlineTemplate> Statutory = new()
    {
        new("Maintenance program for the year", "Law on Housing — annual maintenance program", 0, 2, 28),
        new("Semi-annual report to owners", "Law on Housing — semi-annual reporting", 0, 6, 30),
        new("Annual insurance renewal", "Law on Housing — building insurance", 365, null, null),
        new("First assembly of owners", "Law on Housing — 60 days from legal-entity status", 60, null, null),
        new("Community registration with the local government", "Law on Housing — 15 days from the first assembly", 15, null, null),
        new("Registration update after a change", "Law on Housing — 15 days from the change", 15, null, null),
        new("Tenant data submission", "Law on Housing — 30 days from the lease", 30, null, null),
        new("Appeal against compulsory management", "Law on Housing — 8 days", 8, null, null)
    };
}
