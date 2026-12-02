using System.Net.Http;
using System.Net.Http.Json;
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
    Task<SemiAnnualReportData> GetSemiAnnualReportAsync(string buildingId, int year, int half);
    Task<DownloadedDocument> GenerateSemiAnnualReportPdfAsync(string buildingId, SemiAnnualReportRequest request);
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

    public async Task<SemiAnnualReportData> GetSemiAnnualReportAsync(string buildingId, int year, int half)
    {
        var response = await _httpClient.GetAsync(
            $"/api/buildings/{Uri.EscapeDataString(buildingId)}/reports/semi-annual?year={year}&half={half}");
        await ApiErrors.EnsureSuccessAsync(response, "Could not load the semi-annual report.");
        return await response.Content.ReadFromJsonAsync<SemiAnnualReportData>()
            ?? throw new InvalidOperationException("The API returned an empty report.");
    }

    public async Task<DownloadedDocument> GenerateSemiAnnualReportPdfAsync(string buildingId, SemiAnnualReportRequest request)
    {
        var response = await _httpClient.PostAsJsonAsync(
            $"/api/buildings/{Uri.EscapeDataString(buildingId)}/reports/semi-annual/pdf", request);
        await ApiErrors.EnsureSuccessAsync(response, "Could not generate the semi-annual report PDF.");
        return await DownloadedDocument.FromAsync(response, $"semi-annual-report-{request.Year}-H{request.Half}.pdf");
    }

    private async Task<DownloadedDocument> DownloadAsync(string url, string fallbackMessage, string fallbackName)
    {
        var response = await _httpClient.GetAsync(url);
        await ApiErrors.EnsureSuccessAsync(response, fallbackMessage);
        return await DownloadedDocument.FromAsync(response, fallbackName);
    }
}
