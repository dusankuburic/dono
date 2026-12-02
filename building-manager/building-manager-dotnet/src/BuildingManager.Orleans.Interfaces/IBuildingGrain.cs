using BuildingManager.Core.Enums;
using System.ComponentModel.DataAnnotations;

namespace BuildingManager.Orleans.Interfaces;

public interface IBuildingGrain : IGrainWithStringKey
{
    Task<BuildingSummary> GetSummaryAsync();
    Task InitializeAsync(BuildingInfo info);
    Task<BuildingInfo> GetInfoAsync();
    Task UpdateInfoAsync(BuildingInfo info);

    Task<UnitInfo> GetUnitAsync(string number);
    Task<IEnumerable<UnitInfo>> GetAllUnitsAsync();
    Task AddOrUpdateUnitAsync(UnitInfo unit);
    Task RemoveUnitAsync(string number);

    Task<IEnumerable<ResidentInfo>> GetResidentsAsync(bool includeInactive = false);
    Task AddResidentAsync(ResidentInfo resident);
    Task UpdateResidentAsync(ResidentInfo resident);
    Task RemoveResidentAsync(Guid residentId);

    Task<IEnumerable<KeyInfo>> GetAllKeysAsync();
    Task<KeyInfo> CheckoutKeyAsync(Guid keyId, KeyCheckoutRequest checkout);
    Task<KeyInfo> CheckinKeyAsync(Guid keyId, string? condition, string? notes);
    Task<IEnumerable<KeyInfo>> GetOverdueKeysAsync();
    Task AddKeyAsync(KeyInfo key);
    Task<KeyInfo> SetKeyStatusAsync(Guid keyId, KeyStatus status, string? note);
    Task<List<KeyCheckoutRecord>> GetKeyHistoryAsync(Guid keyId);

    Task<IEnumerable<WorkOrderInfo>> GetWorkOrdersAsync(WorkOrderStatus? status = null);
    Task<WorkOrderInfo> CreateWorkOrderAsync(CreateWorkOrderRequest request);
    Task<WorkOrderInfo> UpdateWorkOrderStatusAsync(Guid workOrderId, WorkOrderStatus status, string? notes,
        string? authorName = null);
    Task<WorkOrderInfo> UpdateWorkOrderDetailsAsync(Guid workOrderId, UpdateWorkOrderDetailsRequest request,
        string? authorName = null);

    Task<AnnouncementInfo> CreateAnnouncementAsync(AnnouncementInfo announcement);
    Task<IEnumerable<AnnouncementInfo>> GetAnnouncementsAsync(int limit = 20);
    Task<IEnumerable<AnnouncementInfo>> GetAnnouncementHistoryAsync();
    Task SetAnnouncementPinnedAsync(Guid announcementId, bool pinned);
    Task ArchiveAnnouncementAsync(Guid announcementId);
    Task<List<AnnouncementInfo>> PublishDueAnnouncementsAsync();

    Task<IEnumerable<DocumentInfo>> GetDocumentsAsync();
    Task<DocumentInfo> GetDocumentAsync(Guid documentId);
    Task AddDocumentAsync(DocumentInfo document);
    Task<DocumentInfo> RemoveDocumentAsync(Guid documentId);

    Task<List<DeadlineInfo>> GetDeadlinesAsync();
    Task AddDeadlineAsync(DeadlineInfo deadline);
    Task CompleteDeadlineAsync(Guid deadlineId, DateTime completedAtUtc);
    Task<DeadlineInfo> RemoveDeadlineAsync(Guid deadlineId);

    Task<FinancialSummary> GetFinancialSummaryAsync(DateTime? from = null, DateTime? to = null);
    Task RecordPaymentAsync(PaymentInfo payment);
    Task RecordExpenseAsync(ExpenseInfo expense);
    Task<MonthPaymentStatus> GetPaymentStatusAsync(int year, int month);
    Task<MonthLedger> GetFinanceLedgerAsync(int year, int month);
    Task<List<PaymentInfo>> GetUnitPaymentHistoryAsync(string unitNumber, int months = 12);
    Task SetFeeStructureAsync(FeeStructureInfo fee);
    Task<List<FeeStructureInfo>> GetFeeStructuresAsync();

    Task<CommunityRegistrationInfo> GetRegistrationAsync();
    Task<CommunityRegistrationInfo> UpdateRegistrationAsync(CommunityRegistrationRequest request);

    Task<List<ServiceProviderInfo>> GetServiceProvidersAsync(bool includeInactive = false);
    Task<ServiceProviderInfo> AddServiceProviderAsync(ServiceProviderRequest request);
    Task<ServiceProviderInfo> UpdateServiceProviderAsync(Guid providerId, ServiceProviderRequest request);
    Task RemoveServiceProviderAsync(Guid providerId);

    Task<List<ReservationInfo>> GetReservationsAsync(DateTime? fromUtc = null);
    Task<ReservationInfo> CreateReservationAsync(CreateReservationRequest request, string requestedByEmail,
        string? requestedByName, string? unitNumber, bool autoApprove = false);
    Task<ReservationInfo> DecideReservationAsync(Guid reservationId, bool approve, string? note, string? decidedByName);
    Task<ReservationInfo> CancelReservationAsync(Guid reservationId, string callerEmail, bool canManage);
}

[GenerateSerializer]
public record BuildingSummary
{
    [Id(0)] public string Id { get; init; } = string.Empty;
    [Id(1)] public string Name { get; init; } = string.Empty;
    [Id(2)] public string Street { get; init; } = string.Empty;
    [Id(3)] public string StreetNumber { get; init; } = string.Empty;
    [Id(4)] public string City { get; init; } = string.Empty;
    [Id(5)] public int UnitCount { get; init; }
    [Id(6)] public int ResidentCount { get; init; }
    [Id(7)] public int KeysCheckedOut { get; init; }
    [Id(8)] public int OpenWorkOrders { get; init; }
}

[GenerateSerializer]
public record BuildingInfo
{
    [Id(0)] public string Name { get; init; } = string.Empty;
    [Id(1)] public string Street { get; init; } = string.Empty;
    [Id(2)] public string StreetNumber { get; init; } = string.Empty;
    [Id(3)] public string City { get; init; } = string.Empty;
    [Id(4)] public string? PostalCode { get; init; }
    [Id(5)] public int? YearBuilt { get; init; }
    [Id(6)] public int TotalFloors { get; init; }
    [Id(7)] public bool HasElevator { get; init; }
    [Id(8)] public bool HasParking { get; init; }
    [Id(9)] public decimal TotalAreaM2 { get; init; }
}

[GenerateSerializer]
public record UnitInfo
{
    [Id(0)] public Guid Id { get; init; }
    [Id(1)] public string Number { get; init; } = string.Empty;
    [Id(2)] public int Floor { get; init; }
    [Id(3)] public string? Entrance { get; init; }
    [Id(4)] public decimal AreaM2 { get; init; }
    [Id(5)] public decimal OwnershipShare { get; init; }
    [Id(6)] public UnitType Type { get; init; }
    [Id(7)] public UnitStatus Status { get; init; }
}

[GenerateSerializer]
public record ResidentInfo
{
    [Id(0)] public Guid Id { get; init; }
    [Id(1)] public string FirstName { get; init; } = string.Empty;
    [Id(2)] public string LastName { get; init; } = string.Empty;
    [Id(3)] public string? Phone { get; init; }
    [Id(4)] public string? Email { get; init; }
    [Id(5)] public ResidentRole Role { get; init; }
    [Id(6)] public string? UnitNumber { get; init; }
    [Id(7)] public decimal? OwnershipShare { get; init; }
    [Id(8)] public string? SecondaryPhone { get; init; }
    [Id(9)] public string? EmergencyContactName { get; init; }
    [Id(10)] public string? EmergencyContactPhone { get; init; }
    [Id(11)] public bool IsActive { get; init; } = true;
    [Id(12)] public DateTime? MovedOutAt { get; init; }
}

[GenerateSerializer]
public record KeyInfo
{
    [Id(0)] public Guid Id { get; init; }
    [Id(1)] public KeyType Type { get; init; }
    [Id(2)] public string? UnitNumber { get; init; }
    [Id(3)] public string Identifier { get; init; } = string.Empty;
    [Id(4)] public KeyStatus Status { get; init; }
    [Id(5)] public string? Description { get; init; }
    [Id(6)] public KeyCheckoutInfo? CurrentCheckout { get; init; }
    [Id(7)] public string? StatusNote { get; init; }
}

[GenerateSerializer]
public record KeyCheckoutRecord
{
    [Id(0)] public string RecipientName { get; init; } = string.Empty;
    [Id(1)] public string? RecipientPhone { get; init; }
    [Id(2)] public RecipientType RecipientType { get; init; }
    [Id(3)] public string Purpose { get; init; } = string.Empty;
    [Id(4)] public DateTime CheckedOutAt { get; init; }
    [Id(5)] public DateTime ExpectedReturn { get; init; }
    [Id(6)] public DateTime? ReturnedAt { get; init; }
    [Id(7)] public string? ReturnCondition { get; init; }
    [Id(8)] public string? ReturnNotes { get; init; }
    [Id(9)] public string? RecipientIdNumber { get; init; }
}

[GenerateSerializer]
public record KeyCheckoutInfo
{
    [Id(0)] public string RecipientName { get; init; } = string.Empty;
    [Id(1)] public string? RecipientPhone { get; init; }
    [Id(2)] public RecipientType RecipientType { get; init; }
    [Id(3)] public string Purpose { get; init; } = string.Empty;
    [Id(4)] public DateTime CheckedOutAt { get; init; }
    [Id(5)] public DateTime ExpectedReturn { get; init; }
    [Id(6)] public string? RecipientIdNumber { get; init; }
}

[GenerateSerializer]
public record KeyCheckoutRequest
{
    [Id(0)][Required, MaxLength(200)]
    public string RecipientName { get; init; } = string.Empty;
    [Id(1)] public string? RecipientPhone { get; init; }
    [Id(2)] public Guid? RecipientResidentId { get; init; }
    [Id(3)] public RecipientType RecipientType { get; init; }
    [Id(4)][Required, MaxLength(500)]
    public string Purpose { get; init; } = string.Empty;
    [Id(5)] public DateTime ExpectedReturn { get; init; }
    [Id(6)][MaxLength(50)]
    public string? RecipientIdNumber { get; init; }
}

[GenerateSerializer]
public record WorkOrderInfo
{
    [Id(0)] public Guid Id { get; init; }
    [Id(1)] public string ReferenceNumber { get; init; } = string.Empty;
    [Id(2)] public string Title { get; init; } = string.Empty;
    [Id(3)] public string Description { get; init; } = string.Empty;
    [Id(4)] public WorkOrderCategory Category { get; init; }
    [Id(5)] public Priority Priority { get; init; }
    [Id(6)] public WorkOrderStatus Status { get; init; }
    [Id(7)] public string? UnitNumber { get; init; }
    [Id(8)] public Guid ReportedByResidentId { get; init; }
    [Id(9)] public bool IsEmergency { get; init; }
    [Id(10)] public DateTime CreatedAt { get; init; }
    [Id(11)] public string? ReportedByName { get; init; }
    [Id(12)] public List<WorkOrderNoteInfo> Notes { get; init; } = new();
    [Id(13)] public DateTime? CompletedAt { get; init; }
    [Id(14)] public DateTime? EmergencyDeadline { get; init; }
    [Id(15)] public string? AssignedToName { get; init; }
    [Id(16)] public decimal? EstimatedCost { get; init; }
    [Id(17)] public decimal? ActualCost { get; init; }
}

[GenerateSerializer]
public record UpdateWorkOrderDetailsRequest
{
    [Id(0)][MaxLength(200)]
    public string? AssignedToName { get; init; }
    [Id(1)][Range(0, 100_000_000)]
    public decimal? EstimatedCost { get; init; }
    [Id(2)][Range(0, 100_000_000)]
    public decimal? ActualCost { get; init; }
    [Id(3)] public bool EscalateToEmergency { get; init; }
    [Id(4)][MaxLength(1000)]
    public string? Notes { get; init; }
}

[GenerateSerializer]
public record WorkOrderNoteInfo
{
    [Id(0)] public DateTime At { get; init; }
    [Id(1)] public string? AuthorName { get; init; }
    [Id(2)] public WorkOrderStatus? Status { get; init; }
    [Id(3)] public string? Text { get; init; }
}

[GenerateSerializer]
public record CreateWorkOrderRequest
{
    public const int MinimumDescriptionLength = 10;

    [Id(0)][Required, MaxLength(200)]
    public string Title { get; init; } = string.Empty;
    [Id(1)][Required, MinLength(MinimumDescriptionLength), MaxLength(2000)]
    public string Description { get; init; } = string.Empty;
    [Id(2)] public WorkOrderCategory Category { get; init; }
    [Id(3)] public Priority Priority { get; init; }
    [Id(4)][MaxLength(20)]
    public string? UnitNumber { get; init; }
    [Id(5)] public Guid ReportedByResidentId { get; init; }
    [Id(6)] public bool IsEmergency { get; init; }
    [Id(7)] public string? ReportedByName { get; init; }
}

[GenerateSerializer]
public record AnnouncementInfo
{
    [Id(0)] public Guid Id { get; init; }
    [Id(1)] public string Title { get; init; } = string.Empty;
    [Id(2)] public string Content { get; init; } = string.Empty;
    [Id(3)] public AnnouncementType Type { get; init; }
    [Id(4)] public DateTime CreatedAt { get; init; }
    [Id(5)] public DateTime? ScheduledFor { get; init; }
    [Id(6)] public DateTime? SentAt { get; init; }
    [Id(7)] public Guid CreatedBy { get; init; }
    [Id(8)] public bool IsPinned { get; init; }
    [Id(9)] public DateTime? ExpiresAt { get; init; }
    [Id(10)] public string? CreatedByName { get; init; }
}

public static class BuildingDocumentLimits
{
    public const long MaxDocumentSizeBytes = 25L * 1024 * 1024;
    public const long BuildingQuotaBytes = 1024L * 1024 * 1024;
}

[GenerateSerializer]
public record DocumentInfo
{
    [Id(0)] public Guid Id { get; init; }
    [Id(1)][MaxLength(200)]
    public string FileName { get; init; } = string.Empty;
    [Id(2)] public string ContentType { get; init; } = string.Empty;
    [Id(3)] public long SizeBytes { get; init; }
    [Id(4)] public DocumentFolder Folder { get; init; }
    [Id(5)] public DocumentAccessLevel AccessLevel { get; init; }
    [Id(6)][MaxLength(500)]
    public string? Description { get; init; }
    [Id(7)] public Guid UploadedBy { get; init; }
    [Id(8)] public string? UploadedByName { get; init; }
    [Id(9)] public DateTime UploadedAt { get; init; }
}

[GenerateSerializer]
public record DeadlineInfo
{
    [Id(0)] public Guid Id { get; init; }
    [Id(1)][MaxLength(200)]
    public string Title { get; init; } = string.Empty;
    [Id(2)][MaxLength(2000)]
    public string? Description { get; init; }
    [Id(3)][MaxLength(200)]
    public string? LegalBasis { get; init; }
    [Id(4)] public DateTime DueAtUtc { get; init; }
    [Id(5)] public bool IsCustom { get; init; }
    [Id(6)] public DateTime? CompletedAtUtc { get; init; }
    [Id(7)] public Guid CreatedBy { get; init; }
    [Id(8)] public string? CreatedByName { get; init; }
    [Id(9)] public DateTime CreatedAt { get; init; }
}

[GenerateSerializer]
public record FinancialSummary
{
    [Id(0)] public decimal TotalIncome { get; init; }
    [Id(1)] public decimal TotalExpenses { get; init; }
    [Id(2)] public decimal Balance { get; init; }
    [Id(3)] public decimal CollectionRate { get; init; }
    [Id(4)] public decimal OutstandingReceivables { get; init; }
}

[GenerateSerializer]
public record FeeStructureInfo
{
    [Id(0)][Required, MaxLength(100)]
    public string Name { get; init; } = string.Empty;
    [Id(1)] public decimal AmountPerM2 { get; init; }
    [Id(2)] public decimal? FixedAmount { get; init; }
    [Id(3)] public DateTime EffectiveFrom { get; init; }
}

[GenerateSerializer]
public record PaymentInfo
{
    [Id(0)] public Guid Id { get; init; }
    [Id(1)] public string UnitNumber { get; init; } = string.Empty;
    [Id(2)] public decimal Amount { get; init; }
    [Id(3)] public DateTime PaymentDate { get; init; }
    [Id(4)] public int? Month { get; init; }
    [Id(5)] public int? Year { get; init; }
    [Id(6)] public string? Reference { get; init; }
    [Id(7)] public PaymentMethod? Method { get; init; }
    [Id(8)] public string? Notes { get; init; }
}

public enum PaymentStanding
{
        NoFee = 0,
    Paid = 1,
    OneMonthBehind = 2,
    TwoOrMoreMonthsBehind = 3
}

[GenerateSerializer]
public record MonthPaymentStatus
{
    [Id(0)] public int Year { get; init; }
    [Id(1)] public int Month { get; init; }
        [Id(2)] public string? FeeName { get; init; }
    [Id(3)] public List<UnitPaymentStatus> Units { get; init; } = new();
}

[GenerateSerializer]
public record UnitPaymentStatus
{
    [Id(0)] public string UnitNumber { get; init; } = string.Empty;
    [Id(1)] public decimal AreaM2 { get; init; }
        [Id(2)] public decimal Expected { get; init; }
        [Id(3)] public decimal Paid { get; init; }
    [Id(4)] public PaymentStanding Standing { get; init; }
}

[GenerateSerializer]
public record PaymentReminderResult
{
    [Id(0)] public int UnitsReminded { get; init; }
    [Id(1)] public int RecipientsNotified { get; init; }
}

[GenerateSerializer]
public record ExpenseInfo
{
    [Id(0)] public Guid Id { get; init; }
    [Id(1)] public decimal Amount { get; init; }
    [Id(2)] public DateTime ExpenseDate { get; init; }
    [Id(3)] public ExpenseCategory Category { get; init; }
    [Id(4)] public string Description { get; init; } = string.Empty;
    [Id(5)] public string? Vendor { get; init; }
}

[GenerateSerializer]
public record CommunityRegistrationInfo
{
    [Id(0)] public CommunityRegistrationStatus Status { get; init; }
    [Id(1)] public string LegalName { get; init; } = string.Empty;
    [Id(2)] public string? ManagerName { get; init; }
    [Id(3)] public string? ManagerIdNumber { get; init; }
    [Id(4)] public DateTime? FirstAssemblyDateUtc { get; init; }
    [Id(5)] public DateTime? DeadlineAtUtc { get; init; }
    [Id(6)] public string? AssemblyDecisionNumber { get; init; }
    [Id(7)] public DateTime? SubmittedAtUtc { get; init; }
    [Id(8)] public DateTime? RegisteredAtUtc { get; init; }
    [Id(9)] public string? RegistrationNumber { get; init; }
    [Id(10)] public string? TaxId { get; init; }
    [Id(11)] public string? BankAccount { get; init; }
    [Id(12)] public string? RejectionReason { get; init; }
    [Id(13)] public string? Notes { get; init; }
    [Id(14)] public DateTime? UpdatedAtUtc { get; init; }
}

[GenerateSerializer]
public record CommunityRegistrationRequest
{
    [Id(0)] public CommunityRegistrationStatus Status { get; init; }
    [Id(1)][MaxLength(200)]
    public string? LegalName { get; init; }
    [Id(2)][MaxLength(200)]
    public string? ManagerName { get; init; }
    [Id(3)][MaxLength(50)]
    public string? ManagerIdNumber { get; init; }
    [Id(4)] public DateTime? FirstAssemblyDateUtc { get; init; }
    [Id(5)][MaxLength(100)]
    public string? AssemblyDecisionNumber { get; init; }
    [Id(6)] public DateTime? SubmittedAtUtc { get; init; }
    [Id(7)] public DateTime? RegisteredAtUtc { get; init; }
    [Id(8)][MaxLength(50)]
    public string? RegistrationNumber { get; init; }
    [Id(9)][MaxLength(50)]
    public string? TaxId { get; init; }
    [Id(10)][MaxLength(60)]
    public string? BankAccount { get; init; }
    [Id(11)][MaxLength(1000)]
    public string? RejectionReason { get; init; }
    [Id(12)][MaxLength(2000)]
    public string? Notes { get; init; }
}

[GenerateSerializer]
public record ServiceProviderInfo
{
    [Id(0)] public Guid Id { get; init; }
    [Id(1)] public string Name { get; init; } = string.Empty;
    [Id(2)] public string? ContactPerson { get; init; }
    [Id(3)] public List<WorkOrderCategory> Categories { get; init; } = new();
    [Id(4)] public string? Phone { get; init; }
    [Id(5)] public string? Email { get; init; }
    [Id(6)] public string? Address { get; init; }
    [Id(7)] public string? TaxId { get; init; }
    [Id(8)] public bool HasInsurance { get; init; }
    [Id(9)] public DateTime? InsuranceExpiresAtUtc { get; init; }
    [Id(10)] public int? Rating { get; init; }
    [Id(11)] public ServiceProviderFlag Flag { get; init; }
    [Id(12)] public string? Notes { get; init; }
    [Id(13)] public bool IsActive { get; init; } = true;
    [Id(14)] public int WorkOrderCount { get; init; }
    [Id(15)] public decimal TotalWorkOrderSpend { get; init; }
}

[GenerateSerializer]
public record ServiceProviderRequest
{
    [Id(0)][Required, MaxLength(200)]
    public string Name { get; init; } = string.Empty;
    [Id(1)][MaxLength(150)]
    public string? ContactPerson { get; init; }
    [Id(2)] public List<WorkOrderCategory> Categories { get; init; } = new();
    [Id(3)][Phone, MaxLength(30)]
    public string? Phone { get; init; }
    [Id(4)][EmailAddress, MaxLength(200)]
    public string? Email { get; init; }
    [Id(5)][MaxLength(300)]
    public string? Address { get; init; }
    [Id(6)][MaxLength(50)]
    public string? TaxId { get; init; }
    [Id(7)] public bool HasInsurance { get; init; }
    [Id(8)] public DateTime? InsuranceExpiresAtUtc { get; init; }
    [Id(9)][Range(1, 5)]
    public int? Rating { get; init; }
    [Id(10)] public ServiceProviderFlag Flag { get; init; }
    [Id(11)][MaxLength(2000)]
    public string? Notes { get; init; }
}

[GenerateSerializer]
public record ReservationInfo
{
    [Id(0)] public Guid Id { get; init; }
    [Id(1)] public string AreaName { get; init; } = string.Empty;
    [Id(2)] public DateTime StartUtc { get; init; }
    [Id(3)] public DateTime EndUtc { get; init; }
    [Id(4)] public string Purpose { get; init; } = string.Empty;
    [Id(5)] public int? ExpectedGuests { get; init; }
    [Id(6)] public string? ContactPhone { get; init; }
    [Id(7)] public string? RequestedByEmail { get; init; }
    [Id(8)] public string? RequestedByName { get; init; }
    [Id(9)] public string? UnitNumber { get; init; }
    [Id(10)] public ReservationStatus Status { get; init; }
    [Id(11)] public string? DecisionNote { get; init; }
    [Id(12)] public string? DecidedByName { get; init; }
    [Id(13)] public DateTime? DecidedAtUtc { get; init; }
    [Id(14)] public DateTime CreatedAtUtc { get; init; }
}

[GenerateSerializer]
public record CreateReservationRequest
{
    [Id(0)][Required, MaxLength(120)]
    public string AreaName { get; init; } = string.Empty;
    [Id(1)] public DateTime StartUtc { get; init; }
    [Id(2)] public DateTime EndUtc { get; init; }
    [Id(3)][Required, MaxLength(500)]
    public string Purpose { get; init; } = string.Empty;
    [Id(4)][Range(1, 200)]
    public int? ExpectedGuests { get; init; }
    [Id(5)][Phone, MaxLength(30)]
    public string? ContactPhone { get; init; }
}
