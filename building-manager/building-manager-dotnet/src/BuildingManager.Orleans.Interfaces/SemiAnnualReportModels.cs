using System.ComponentModel.DataAnnotations;
using BuildingManager.Core.Enums;

namespace BuildingManager.Orleans.Interfaces;

public record SemiAnnualReportData
{
    public string BuildingId { get; init; } = string.Empty;
    public string BuildingName { get; init; } = string.Empty;
    public string Address { get; init; } = string.Empty;
    public int Year { get; init; }
    public int Half { get; init; }
    public DateTime PeriodStartUtc { get; init; }
    public DateTime PeriodEndUtc { get; init; }
    public DateTime GeneratedAtUtc { get; init; }

    public decimal TotalIncome { get; init; }
    public decimal TotalExpenses { get; init; }
    public decimal Balance { get; init; }
    public decimal CollectionRate { get; init; }
    public decimal OutstandingReceivables { get; init; }
    public List<ExpenseCategoryTotal> ExpensesByCategory { get; init; } = new();

    public int WorkOrdersOpened { get; init; }
    public int WorkOrdersCompleted { get; init; }
    public int WorkOrdersOpen { get; init; }
    public int EmergencyCount { get; init; }
    public int EmergenciesResolvedWithin48Hours { get; init; }
    public int EmergenciesBreached48Hours { get; init; }
    public decimal TotalMaintenanceCost { get; init; }
    public List<SemiAnnualWorkOrderItem> WorkOrders { get; init; } = new();

    public int AssembliesHeld { get; init; }
    public int AssembliesWithQuorum { get; init; }
    public int DecisionsAdopted { get; init; }
    public List<SemiAnnualAssemblyItem> Assemblies { get; init; } = new();

    public int DeadlinesCompleted { get; init; }
    public int DeadlinesOpen { get; init; }
    public int DeadlinesOverdue { get; init; }
}

public record ExpenseCategoryTotal
{
    public ExpenseCategory Category { get; init; }
    public decimal Amount { get; init; }
    public int Count { get; init; }
}

public record SemiAnnualWorkOrderItem
{
    public string ReferenceNumber { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public WorkOrderCategory Category { get; init; }
    public WorkOrderStatus Status { get; init; }
    public bool IsEmergency { get; init; }
    public bool? MetEmergencyDeadline { get; init; }
    public string? AssignedToName { get; init; }
    public decimal? ActualCost { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? CompletedAt { get; init; }
}

public record SemiAnnualAssemblyItem
{
    public Guid Id { get; init; }
    public DateTime Date { get; init; }
    public string Location { get; init; } = string.Empty;
    public SessionType SessionType { get; init; }
    public AssemblyStatus Status { get; init; }
    public bool? QuorumAchieved { get; init; }
    public int DecisionsPassed { get; init; }
    public int DecisionsFailed { get; init; }
}

public record SemiAnnualReportRequest
{
    [Range(2000, 2200)]
    public int Year { get; init; }

    [Range(1, 2)]
    public int Half { get; init; } = 1;

    [MaxLength(4000)]
    public string? Commentary { get; init; }

    [MaxLength(4000)]
    public string? Recommendations { get; init; }

    public bool ArchiveToDocuments { get; init; }

    public DocumentAccessLevel AccessLevel { get; init; } = DocumentAccessLevel.AllOwners;
}
