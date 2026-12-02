using System.Net.Http;
using BuildingManager.Orleans.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace BuildingManager.Blazor.Services;

public interface IReportService
{
    Task<DownloadedDocument> GetAssemblyNoticePdfAsync(string buildingId, Guid assemblyId);
    Task<DownloadedDocument> GetAssemblyMinutesPdfAsync(string buildingId, Guid assemblyId);
    Task<DownloadedDocument> GetFeeStatusPdfAsync(string buildingId, int year, int month);
    Task<DownloadedDocument> GetFeeStatusExcelAsync(string buildingId, int year, int month);
    Task<DownloadedDocument> GetRegistrationApplicationPdfAsync(string buildingId);
}

public class ReportService : IReportService
{
    private readonly HttpClient _httpClient;

    public ReportService([FromKeyedServices("ApiHttpClient")] HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public Task<DownloadedDocument> GetAssemblyNoticePdfAsync(string buildingId, Guid assemblyId) =>
        DownloadAsync($"/api/buildings/{Uri.EscapeDataString(buildingId)}/assemblies/{assemblyId}/notice/pdf",
            "Could not download the notice.", "notice.pdf");

    public Task<DownloadedDocument> GetAssemblyMinutesPdfAsync(string buildingId, Guid assemblyId) =>
        DownloadAsync($"/api/buildings/{Uri.EscapeDataString(buildingId)}/assemblies/{assemblyId}/minutes/pdf",
            "Could not download the minutes.", "minutes.pdf");

    public Task<DownloadedDocument> GetFeeStatusPdfAsync(string buildingId, int year, int month) =>
        DownloadAsync($"/api/buildings/{Uri.EscapeDataString(buildingId)}/finance/status/pdf?year={year}&month={month}",
            "Could not download the fee status.", "fee-status");

    public Task<DownloadedDocument> GetFeeStatusExcelAsync(string buildingId, int year, int month) =>
        DownloadAsync($"/api/buildings/{Uri.EscapeDataString(buildingId)}/finance/status/xlsx?year={year}&month={month}",
            "Could not download the fee status.", "fee-status.xlsx");

    public Task<DownloadedDocument> GetRegistrationApplicationPdfAsync(string buildingId) =>
        DownloadAsync($"/api/buildings/{Uri.EscapeDataString(buildingId)}/registration/pdf",
            "Could not download the registration application.", "sz-registration.pdf");

    private async Task<DownloadedDocument> DownloadAsync(string url, string fallbackMessage, string fallbackName)
    {
        var response = await _httpClient.GetAsync(url);
        await ApiErrors.EnsureSuccessAsync(response, fallbackMessage);
        return await DownloadedDocument.FromAsync(response, fallbackName);
    }
}
