using BuildingManager.Api.Authorization;
using BuildingManager.Api.Reports;
using BuildingManager.Core.Enums;
using BuildingManager.Infrastructure.Storage;
using BuildingManager.Orleans.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Orleans;

namespace BuildingManager.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.BuildingAccess)]
[Route("api/buildings/{buildingId}/reports")]
public class ReportsController : ControllerBase
{
    private readonly IGrainFactory _grainFactory;
    private readonly IBuildingAccess _access;
    private readonly SemiAnnualReportGenerator _generator;
    private readonly IBuildingDocumentStorage _storage;

    public ReportsController(
        IGrainFactory grainFactory,
        IBuildingAccess access,
        SemiAnnualReportGenerator generator,
        IBuildingDocumentStorage storage)
    {
        _grainFactory = grainFactory;
        _access = access;
        _generator = generator;
        _storage = storage;
    }

    [HttpGet("semi-annual")]
    public async Task<ActionResult<SemiAnnualReportData>> GetSemiAnnual(
        string buildingId, [FromQuery] int? year, [FromQuery] int? half)
    {
        if (!await _access.CanManageAsync(buildingId) && !await _access.IsOwnerAsync(buildingId))
            return Problem(detail: "Semi-annual reports are visible to managers and owners.", statusCode: StatusCodes.Status403Forbidden);

        var (resolvedYear, resolvedHalf) = ResolvePeriod(year, half);
        return Ok(await BuildReportDataAsync(buildingId, resolvedYear, resolvedHalf));
    }

    [HttpPost("semi-annual/pdf")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    public async Task<IActionResult> GenerateSemiAnnualPdf(
        string buildingId, [FromBody] SemiAnnualReportRequest request)
    {
        var (resolvedYear, resolvedHalf) = ResolvePeriod(request.Year, request.Half);
        var data = await BuildReportDataAsync(buildingId, resolvedYear, resolvedHalf);
        var preparedBy = User.FindFirst("name")?.Value is { Length: > 0 } name
            ? name
            : User.FindFirst("email")?.Value;

        var pdf = _generator.GeneratePdf(data, request.Commentary, request.Recommendations, preparedBy);
        var fileName = $"semi-annual-report-{resolvedYear}-H{resolvedHalf}.pdf";

        if (request.ArchiveToDocuments)
        {
            var documentId = Guid.NewGuid();
            await using var stream = new MemoryStream(pdf);
            await _storage.UploadAsync(buildingId, documentId, "application/pdf", stream);
            try
            {
                await _grainFactory.GetGrain<IBuildingGrain>(buildingId).AddDocumentAsync(new DocumentInfo
                {
                    Id = documentId,
                    FileName = fileName,
                    ContentType = "application/pdf",
                    SizeBytes = pdf.LongLength,
                    Folder = DocumentFolder.FinancialReports,
                    AccessLevel = request.AccessLevel,
                    Description = $"Semi-annual report H{resolvedHalf} {resolvedYear}",
                    UploadedBy = Guid.TryParse(User.FindFirst("sub")?.Value, out var uid) ? uid : Guid.Empty,
                    UploadedByName = preparedBy,
                    UploadedAt = DateTime.UtcNow
                });
            }
            catch
            {
                await _storage.DeleteAsync(buildingId, documentId);
                throw;
            }
        }

        return File(pdf, "application/pdf", fileName);
    }

    private static (int Year, int Half) ResolvePeriod(int? year, int? half)
    {
        var now = DateTime.UtcNow;
        var y = year is >= 2000 and <= 2200 ? year.Value : now.Year;
        var h = half is 1 or 2 ? half.Value : (now.Month <= 6 ? 1 : 2);
        return (y, h);
    }

    private async Task<SemiAnnualReportData> BuildReportDataAsync(string buildingId, int year, int half)
    {
        var startMonth = half == 1 ? 1 : 7;
        var endMonth = half == 1 ? 6 : 12;
        var periodStart = new DateTime(year, startMonth, 1, 0, 0, 0, DateTimeKind.Utc);
        var periodEnd = new DateTime(year, endMonth, DateTime.DaysInMonth(year, endMonth), 23, 59, 59, DateTimeKind.Utc);
        var now = DateTime.UtcNow;

        var building = _grainFactory.GetGrain<IBuildingGrain>(buildingId);
        var info = await building.GetInfoAsync();
        var finance = await building.GetFinancialSummaryAsync(periodStart, periodEnd);

        var expenses = new List<ExpenseInfo>();
        for (var m = startMonth; m <= endMonth; m++)
        {
            var ledger = await building.GetFinanceLedgerAsync(year, m);
            expenses.AddRange(ledger.Expenses);
        }

        var expensesByCategory = expenses
            .GroupBy(e => e.Category)
            .Select(g => new ExpenseCategoryTotal
            {
                Category = g.Key,
                Amount = g.Sum(x => x.Amount),
                Count = g.Count()
            })
            .OrderByDescending(x => x.Amount)
            .ToList();

        var allWorkOrders = (await building.GetWorkOrdersAsync()).ToList();
        var periodOrders = allWorkOrders
            .Where(w => w.CreatedAt >= periodStart && w.CreatedAt <= periodEnd)
            .OrderByDescending(w => w.CreatedAt)
            .ToList();

        var emergencies = periodOrders.Where(w => w.IsEmergency).ToList();
        var metEmergency = 0;
        var breachedEmergency = 0;
        var workOrderItems = new List<SemiAnnualWorkOrderItem>();

        foreach (var w in periodOrders)
        {
            bool? met = null;
            if (w.IsEmergency)
            {
                var deadline = w.EmergencyDeadline ?? w.CreatedAt.AddHours(48);
                if (w.Status == WorkOrderStatus.Completed && w.CompletedAt is { } completed)
                {
                    met = completed <= deadline;
                    if (met.Value) metEmergency++; else breachedEmergency++;
                }
                else if (w.Status != WorkOrderStatus.Cancelled && now > deadline)
                {
                    met = false;
                    breachedEmergency++;
                }
            }

            workOrderItems.Add(new SemiAnnualWorkOrderItem
            {
                ReferenceNumber = w.ReferenceNumber,
                Title = w.Title,
                Category = w.Category,
                Status = w.Status,
                IsEmergency = w.IsEmergency,
                MetEmergencyDeadline = met,
                AssignedToName = w.AssignedToName,
                ActualCost = w.ActualCost,
                CreatedAt = w.CreatedAt,
                CompletedAt = w.CompletedAt
            });
        }

        var assemblyIds = await _grainFactory.GetGrain<IAssemblyRegistryGrain>(buildingId).GetAssemblyIdsAsync();
        var periodAssemblies = new List<SemiAnnualAssemblyItem>();
        foreach (var id in assemblyIds)
        {
            try
            {
                var a = await _grainFactory.GetGrain<IAssemblyGrain>($"{buildingId}|{id}").GetAsync();
                if (a.Date >= periodStart && a.Date <= periodEnd && a.Status != AssemblyStatus.Cancelled)
                {
                    periodAssemblies.Add(new SemiAnnualAssemblyItem
                    {
                        Id = a.Id,
                        Date = a.Date,
                        Location = a.Location,
                        SessionType = a.SessionType,
                        Status = a.Status,
                        QuorumAchieved = a.QuorumAchieved,
                        DecisionsPassed = a.Agenda.Count(i => i.Result == VoteResult.Passed),
                        DecisionsFailed = a.Agenda.Count(i => i.Result == VoteResult.Failed)
                    });
                }
            }
            catch (KeyNotFoundException)
            {

            }
        }
        periodAssemblies = periodAssemblies.OrderByDescending(a => a.Date).ToList();

        var deadlines = await building.GetDeadlinesAsync();
        var deadlinesCompleted = deadlines.Count(d => d.CompletedAtUtc is { } c && c >= periodStart && c <= periodEnd);
        var openDeadlines = deadlines.Where(d => d.CompletedAtUtc is null).ToList();
        var deadlinesOverdue = openDeadlines.Count(d => d.DueAtUtc < now);

        return new SemiAnnualReportData
        {
            BuildingId = buildingId,
            BuildingName = info.Name,
            Address = $"{info.Street} {info.StreetNumber}, {info.City}".Trim(),
            Year = year,
            Half = half,
            PeriodStartUtc = periodStart,
            PeriodEndUtc = periodEnd,
            GeneratedAtUtc = now,
            TotalIncome = finance.TotalIncome,
            TotalExpenses = finance.TotalExpenses,
            Balance = finance.Balance,
            CollectionRate = finance.CollectionRate,
            OutstandingReceivables = finance.OutstandingReceivables,
            ExpensesByCategory = expensesByCategory,
            WorkOrdersOpened = periodOrders.Count,
            WorkOrdersCompleted = periodOrders.Count(w => w.Status == WorkOrderStatus.Completed),
            WorkOrdersOpen = periodOrders.Count(w => w.Status is not (WorkOrderStatus.Completed or WorkOrderStatus.Cancelled)),
            EmergencyCount = emergencies.Count,
            EmergenciesResolvedWithin48Hours = metEmergency,
            EmergenciesBreached48Hours = breachedEmergency,
            TotalMaintenanceCost = periodOrders.Sum(w => w.ActualCost ?? 0m),
            WorkOrders = workOrderItems,
            AssembliesHeld = periodAssemblies.Count,
            AssembliesWithQuorum = periodAssemblies.Count(a => a.QuorumAchieved == true),
            DecisionsAdopted = periodAssemblies.Sum(a => a.DecisionsPassed),
            Assemblies = periodAssemblies,
            DeadlinesCompleted = deadlinesCompleted,
            DeadlinesOpen = openDeadlines.Count,
            DeadlinesOverdue = deadlinesOverdue
        };
    }
}
