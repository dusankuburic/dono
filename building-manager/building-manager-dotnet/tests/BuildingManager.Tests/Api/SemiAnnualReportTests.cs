using System.Text;
using BuildingManager.Api.Reports;
using BuildingManager.Core.Enums;
using BuildingManager.Orleans.Interfaces;
using FluentAssertions;
using Xunit;

namespace BuildingManager.Tests.Api;

public class SemiAnnualReportTests
{
    [Fact]
    public void Generates_Valid_Semi_Annual_Report_Pdf_With_All_Sections()
    {
        var generator = new SemiAnnualReportGenerator();
        var data = new SemiAnnualReportData
        {
            BuildingId = "b-1",
            BuildingName = "SZ Bulevar 10",
            Address = "Bulevar oslobodjenja 10, Novi Sad",
            Year = 2026,
            Half = 1,
            PeriodStartUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            PeriodEndUtc = new DateTime(2026, 6, 30, 23, 59, 59, DateTimeKind.Utc),
            GeneratedAtUtc = new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc),
            TotalIncome = 120_000m,
            TotalExpenses = 85_000m,
            Balance = 35_000m,
            CollectionRate = 92.5m,
            OutstandingReceivables = 9_000m,
            ExpensesByCategory = new List<ExpenseCategoryTotal>
            {
                new() { Category = ExpenseCategory.Cleaning, Amount = 45_000m, Count = 6 },
                new() { Category = ExpenseCategory.Elevator, Amount = 40_000m, Count = 2 }
            },
            WorkOrdersOpened = 3,
            WorkOrdersCompleted = 2,
            WorkOrdersOpen = 1,
            EmergencyCount = 1,
            EmergenciesResolvedWithin48Hours = 1,
            EmergenciesBreached48Hours = 0,
            TotalMaintenanceCost = 22_000m,
            WorkOrders = new List<SemiAnnualWorkOrderItem>
            {
                new()
                {
                    ReferenceNumber = "WO-2026-0001",
                    Title = "Burst basement pipe",
                    Category = WorkOrderCategory.Plumbing,
                    Status = WorkOrderStatus.Completed,
                    IsEmergency = true,
                    MetEmergencyDeadline = true,
                    AssignedToName = "Vodovod Servis",
                    ActualCost = 22_000m,
                    CreatedAt = new DateTime(2026, 3, 10, 8, 0, 0, DateTimeKind.Utc),
                    CompletedAt = new DateTime(2026, 3, 11, 14, 0, 0, DateTimeKind.Utc)
                }
            },
            AssembliesHeld = 1,
            AssembliesWithQuorum = 1,
            DecisionsAdopted = 2,
            Assemblies = new List<SemiAnnualAssemblyItem>
            {
                new()
                {
                    Id = Guid.NewGuid(),
                    Date = new DateTime(2026, 4, 15, 18, 0, 0, DateTimeKind.Utc),
                    Location = "Lobby",
                    SessionType = SessionType.First,
                    Status = AssemblyStatus.Completed,
                    QuorumAchieved = true,
                    DecisionsPassed = 2,
                    DecisionsFailed = 0
                }
            },
            DeadlinesCompleted = 2,
            DeadlinesOpen = 1,
            DeadlinesOverdue = 0
        };

        var pdf = generator.GeneratePdf(data, "Stable collection throughout H1.", "Plan facade inspection in H2.", "Marija Manager");

        pdf.Length.Should().BeGreaterThan(1500);
        Encoding.ASCII.GetString(pdf, 0, 5).Should().Be("%PDF-");
    }
}
