using System.ComponentModel.DataAnnotations;
using System.Globalization;
using BuildingManager.Api.Authorization;
using BuildingManager.Api.Reports;
using BuildingManager.Api.Services;
using BuildingManager.Core.Enums;
using BuildingManager.Core.Time;
using BuildingManager.Orleans.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Orleans;

namespace BuildingManager.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/[controller]")]
public class BuildingsController : ControllerBase
{
    private readonly IGrainFactory _grainFactory;
    private readonly INotificationDispatcher _notifications;
    private readonly FinanceReportGenerator _financeReports;
    private readonly CommunityRegistrationReportGenerator _registrationReports;
    private readonly IBuildingAccess _access;

    public BuildingsController(IGrainFactory grainFactory, INotificationDispatcher notifications,
        FinanceReportGenerator financeReports, CommunityRegistrationReportGenerator registrationReports,
        IBuildingAccess access)
    {
        _grainFactory = grainFactory;
        _notifications = notifications;
        _financeReports = financeReports;
        _registrationReports = registrationReports;
        _access = access;
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<BuildingSummary>>> GetAllBuildings()
    {
        var registry = _grainFactory.GetGrain<IBuildingRegistryGrain>("global");
        var entries = await registry.GetAllAsync();

        var role = User.FindFirst("role")?.Value;
        if (role is not ("Admin" or "CompanyAdmin"))
        {
            var email = User.FindFirst("email")?.Value;
            if (string.IsNullOrEmpty(email))
            {
                return Ok(Array.Empty<BuildingSummary>());
            }

            var userGrain = _grainFactory.GetGrain<IUserGrain>(email);
            var accessible = (await userGrain.GetAccessibleBuildingIdsAsync()).ToHashSet();
            entries = entries.Where(e => accessible.Contains(e.Id)).ToList();
        }

        var summaries = new List<BuildingSummary>();
        foreach (var entry in entries)
        {
            try
            {
                var grain = _grainFactory.GetGrain<IBuildingGrain>(entry.Id);
                summaries.Add(await grain.GetSummaryAsync());
            }
            catch (KeyNotFoundException)
            {

            }
        }

        return Ok(summaries);
    }

    [HttpGet("{buildingId}")]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<BuildingSummary>> GetBuilding(string buildingId)
    {
        var grain = _grainFactory.GetGrain<IBuildingGrain>(buildingId);
        var summary = await grain.GetSummaryAsync();
        return Ok(summary);
    }

    [HttpPost("{buildingId}/initialize")]
    [Authorize(Policy = AuthPolicies.ManagerRole)]
    public async Task<ActionResult> InitializeBuilding(string buildingId, [FromBody] BuildingInfoRequest request)
    {
        var grain = _grainFactory.GetGrain<IBuildingGrain>(buildingId);
        var info = new BuildingInfo
        {
            Name = request.Name,
            Street = request.Street,
            StreetNumber = request.StreetNumber,
            City = request.City,
            PostalCode = request.PostalCode,
            YearBuilt = request.YearBuilt,
            TotalFloors = request.TotalFloors,
            HasElevator = request.HasElevator,
            HasParking = request.HasParking,
            TotalAreaM2 = request.TotalAreaM2 ?? 0
        };
        await grain.InitializeAsync(info);

        if (_access.Email is { } email)
        {
            await _grainFactory.GetGrain<IUserGrain>(email).GrantBuildingAccessAsync(buildingId, BuildingRole.Manager);
        }

        return StatusCode(StatusCodes.Status201Created);
    }

    [HttpGet("{buildingId}/info")]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<BuildingInfo>> GetBuildingInfo(string buildingId) =>
        Ok(await _grainFactory.GetGrain<IBuildingGrain>(buildingId).GetInfoAsync());

    [HttpPut("{buildingId}")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<IActionResult> UpdateBuilding(string buildingId, [FromBody] BuildingInfoRequest request)
    {
        await _grainFactory.GetGrain<IBuildingGrain>(buildingId).UpdateInfoAsync(new BuildingInfo
        {
            Name = request.Name,
            Street = request.Street,
            StreetNumber = request.StreetNumber,
            City = request.City,
            PostalCode = request.PostalCode,
            YearBuilt = request.YearBuilt,
            TotalFloors = request.TotalFloors,
            HasElevator = request.HasElevator,
            HasParking = request.HasParking,
            TotalAreaM2 = request.TotalAreaM2 ?? 0
        });
        return Ok();
    }

    [HttpGet("{buildingId}/units")]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<IEnumerable<UnitInfo>>> GetUnits(string buildingId)
    {
        var grain = _grainFactory.GetGrain<IBuildingGrain>(buildingId);
        var units = await grain.GetAllUnitsAsync();
        return Ok(units);
    }

    [HttpPost("{buildingId}/units")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult> AddUnit(string buildingId, [FromBody] UnitInfoRequest request)
    {
        var grain = _grainFactory.GetGrain<IBuildingGrain>(buildingId);
        var unit = new UnitInfo
        {
            Number = request.Number.Trim(),
            Floor = request.Floor,
            Type = request.Type,
            Status = request.Status,
            AreaM2 = request.AreaM2,
            OwnershipShare = request.OwnershipShare,
            Entrance = request.Entrance
        };
        await grain.AddOrUpdateUnitAsync(unit);
        return StatusCode(StatusCodes.Status201Created);
    }

    [HttpDelete("{buildingId}/units/{unitNumber}")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<IActionResult> RemoveUnit(string buildingId, string unitNumber)
    {
        await _grainFactory.GetGrain<IBuildingGrain>(buildingId).RemoveUnitAsync(unitNumber.Trim());
        return Ok();
    }

    [HttpGet("{buildingId}/residents")]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<IEnumerable<ResidentInfo>>> GetResidents(string buildingId, [FromQuery] bool includeInactive = false)
    {
        var canManage = await _access.CanManageAsync(buildingId);
        var residents = (await _grainFactory.GetGrain<IBuildingGrain>(buildingId)
            .GetResidentsAsync(canManage && includeInactive)).ToList();
        if (canManage)
            return Ok(residents);

        var email = _access.Email;
        var seesOwners = await _access.IsOwnerAsync(buildingId);
        return Ok(residents.Select(resident =>
        {
            if (IsOwn(resident, email))
                return resident;
            if (seesOwners && resident.Role is ResidentRole.Owner or ResidentRole.CoOwner)
                return resident with { EmergencyContactName = null, EmergencyContactPhone = null };
            return resident with
            {
                Phone = null,
                SecondaryPhone = null,
                Email = null,
                EmergencyContactName = null,
                EmergencyContactPhone = null
            };
        }));
    }

    private static bool IsOwn(ResidentInfo resident, string? email) =>
        email is not null && string.Equals(resident.Email?.Trim(), email, StringComparison.OrdinalIgnoreCase);

    [HttpPost("{buildingId}/residents")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult> AddResident(string buildingId, [FromBody] ResidentInfoRequest request)
    {
        var grain = _grainFactory.GetGrain<IBuildingGrain>(buildingId);
        var resident = ToResident(Guid.NewGuid(), request);
        await grain.AddResidentAsync(resident);
        await LinkAccountAsync(buildingId, resident);
        return StatusCode(StatusCodes.Status201Created, resident);
    }

    [HttpPut("{buildingId}/residents/{residentId:guid}")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<IActionResult> UpdateResident(string buildingId, Guid residentId, [FromBody] ResidentInfoRequest request)
    {
        var resident = ToResident(residentId, request);
        await _grainFactory.GetGrain<IBuildingGrain>(buildingId).UpdateResidentAsync(resident);
        await LinkAccountAsync(buildingId, resident);
        return Ok();
    }

    private async Task LinkAccountAsync(string buildingId, ResidentInfo resident)
    {
        if (string.IsNullOrWhiteSpace(resident.Email))
            return;

        var user = _grainFactory.GetGrain<IUserGrain>(resident.Email.Trim().ToLowerInvariant());
        try
        {
            await user.GetProfileAsync();
        }
        catch (KeyNotFoundException)
        {
            return;
        }

        if (AuthPolicies.Manages(await user.GetBuildingRoleAsync(buildingId)))
            return;

        var role = resident.Role switch
        {
            ResidentRole.Owner or ResidentRole.CoOwner => BuildingRole.Owner,
            _ => BuildingRole.Tenant
        };
        if (await user.GetBuildingRoleAsync(buildingId) != role)
        {
            await user.GrantBuildingAccessAsync(buildingId, role);
        }
    }

    [HttpDelete("{buildingId}/residents/{residentId:guid}")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<IActionResult> RemoveResident(string buildingId, Guid residentId)
    {
        await _grainFactory.GetGrain<IBuildingGrain>(buildingId).RemoveResidentAsync(residentId);
        return Ok();
    }

    private static ResidentInfo ToResident(Guid id, ResidentInfoRequest request) => new()
    {
        Id = id,
        UnitNumber = request.UnitNumber,
        FirstName = request.FirstName,
        LastName = request.LastName,
        Email = request.Email,
        Phone = request.Phone,
        SecondaryPhone = request.SecondaryPhone,
        EmergencyContactName = request.EmergencyContactName,
        EmergencyContactPhone = request.EmergencyContactPhone,
        Role = request.Role,
        OwnershipShare = request.OwnershipShare
    };

    [HttpGet("{buildingId}/keys")]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<IEnumerable<KeyInfo>>> GetKeys(string buildingId)
    {
        var grain = _grainFactory.GetGrain<IBuildingGrain>(buildingId);
        var keys = await grain.GetAllKeysAsync();
        return Ok(keys);
    }

    [HttpGet("{buildingId}/keys/overdue")]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<IEnumerable<KeyInfo>>> GetOverdueKeys(string buildingId) =>
        Ok(await _grainFactory.GetGrain<IBuildingGrain>(buildingId).GetOverdueKeysAsync());

    [HttpPost("{buildingId}/keys")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult> AddKey(string buildingId, [FromBody] KeyInfoRequest request)
    {
        var grain = _grainFactory.GetGrain<IBuildingGrain>(buildingId);
        var key = new KeyInfo
        {
            Id = Guid.NewGuid(),
            Type = request.KeyType,
            UnitNumber = request.UnitNumber,
            Description = request.Description,
            Identifier = string.IsNullOrWhiteSpace(request.Identifier) ? Guid.NewGuid().ToString()[..8] : request.Identifier,
            Status = KeyStatus.Available
        };
        await grain.AddKeyAsync(key);
        return StatusCode(StatusCodes.Status201Created);
    }

    [HttpPut("{buildingId}/keys/{keyId:guid}/status")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<KeyInfo>> SetKeyStatus(string buildingId, Guid keyId, [FromBody] KeyStatusRequest request) =>
        Ok(await _grainFactory.GetGrain<IBuildingGrain>(buildingId).SetKeyStatusAsync(keyId, request.Status, request.Note));

    [HttpGet("{buildingId}/keys/{keyId:guid}/history")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<List<KeyCheckoutRecord>>> GetKeyHistory(string buildingId, Guid keyId) =>
        Ok(await _grainFactory.GetGrain<IBuildingGrain>(buildingId).GetKeyHistoryAsync(keyId));

    [HttpPost("{buildingId}/keys/{keyId}/checkout")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<KeyInfo>> CheckoutKey(string buildingId, Guid keyId, [FromBody] KeyCheckoutRequest request)
    {
        var grain = _grainFactory.GetGrain<IBuildingGrain>(buildingId);
        var result = await grain.CheckoutKeyAsync(keyId, request);
        return Ok(result);
    }

    [HttpPost("{buildingId}/keys/{keyId}/checkin")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<KeyInfo>> CheckinKey(string buildingId, Guid keyId, [FromBody] KeyCheckinRequest request)
    {
        var grain = _grainFactory.GetGrain<IBuildingGrain>(buildingId);
        var result = await grain.CheckinKeyAsync(keyId, request.Condition, request.Notes);
        return Ok(result);
    }

    [HttpGet("{buildingId}/workorders")]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<IEnumerable<WorkOrderInfo>>> GetWorkOrders(string buildingId, [FromQuery] WorkOrderStatus? status)
    {
        var grain = _grainFactory.GetGrain<IBuildingGrain>(buildingId);
        var workOrders = await grain.GetWorkOrdersAsync(status);
        return Ok(workOrders);
    }

    [HttpPost("{buildingId}/workorders")]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<WorkOrderInfo>> CreateWorkOrder(string buildingId, [FromBody] CreateWorkOrderRequest request)
    {
        var grain = _grainFactory.GetGrain<IBuildingGrain>(buildingId);
        var residents = await grain.GetResidentsAsync();

        var canManage = await _access.CanManageAsync(buildingId);

        ResidentInfo? reporter;
        string? reporterName;
        if (request.ReportedByResidentId != Guid.Empty && canManage)
        {
            reporter = residents.FirstOrDefault(r => r.Id == request.ReportedByResidentId)
                ?? throw new ArgumentException("The selected resident is not registered in this building.");
            reporterName = $"{reporter.FirstName} {reporter.LastName}";
        }
        else
        {
            var email = User.FindFirst("email")?.Value;
            reporter = string.IsNullOrEmpty(email) ? null : residents
                .FirstOrDefault(r => string.Equals(r.Email?.Trim(), email, StringComparison.OrdinalIgnoreCase));
            if (reporter is null && !canManage)
            {
                throw new ArgumentException(
                    "No resident of this building is registered with your account email; ask the manager to record you first.");
            }

            reporterName = UserDisplayName();
        }

        var result = await grain.CreateWorkOrderAsync(request with
        {
            ReportedByResidentId = reporter?.Id ?? Guid.Empty,
            ReportedByName = reporterName
        });

        var prefix = result.IsEmergency ? "Emergency work order" : "New work order";
        await _notifications.NotifyBuildingManagersAsync(buildingId, NotificationType.WorkOrder,
            $"{prefix} {result.ReferenceNumber}: {result.Title}",
            string.IsNullOrWhiteSpace(result.UnitNumber) ? result.Description : $"Unit {result.UnitNumber} — {result.Description}",
            "/workorders", User.FindFirst("email")?.Value);

        return StatusCode(StatusCodes.Status201Created, result);
    }

    [HttpPatch("{buildingId}/workorders/{workOrderId}/status")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<WorkOrderInfo>> UpdateWorkOrderStatus(
        string buildingId,
        Guid workOrderId,
        [FromBody] UpdateWorkOrderStatusRequest request)
    {
        var grain = _grainFactory.GetGrain<IBuildingGrain>(buildingId);
        var before = (await grain.GetWorkOrdersAsync()).FirstOrDefault(w => w.Id == workOrderId)
            ?? throw new KeyNotFoundException($"Work order '{workOrderId}' not found");
        var result = await grain.UpdateWorkOrderStatusAsync(workOrderId, request.Status, request.Notes, UserDisplayName());

        if (before.Status != result.Status)
        {
            var reporter = (await grain.GetResidentsAsync())
                .FirstOrDefault(r => r.Id == result.ReportedByResidentId);
            if (reporter?.Email is { Length: > 0 } email)
            {
                await _notifications.NotifyEmailAsync(email, NotificationType.WorkOrder,
                    $"Work order {result.ReferenceNumber}: {result.Status}",
                    string.IsNullOrWhiteSpace(request.Notes) ? result.Title : request.Notes.Trim(),
                    "/workorders", buildingId, User.FindFirst("email")?.Value);
            }
        }

        return Ok(result);
    }

    [HttpPatch("{buildingId}/workorders/{workOrderId:guid}")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<WorkOrderInfo>> UpdateWorkOrderDetails(
        string buildingId,
        Guid workOrderId,
        [FromBody] UpdateWorkOrderDetailsRequest request)
    {
        var grain = _grainFactory.GetGrain<IBuildingGrain>(buildingId);
        var before = (await grain.GetWorkOrdersAsync()).FirstOrDefault(w => w.Id == workOrderId)
            ?? throw new KeyNotFoundException($"Work order '{workOrderId}' not found");
        var result = await grain.UpdateWorkOrderDetailsAsync(workOrderId, request, UserDisplayName());

        if (!before.IsEmergency && result.IsEmergency)
        {
            await _notifications.NotifyBuildingManagersAsync(buildingId, NotificationType.WorkOrder,
                $"Escalated to emergency: {result.ReferenceNumber} — {result.Title}",
                "48-hour intervention deadline has started.",
                "/workorders", User.FindFirst("email")?.Value);
        }

        return Ok(result);
    }

    private string? UserDisplayName() =>
        User.FindFirst("name")?.Value is { Length: > 0 } name ? name : User.FindFirst("email")?.Value;

    [HttpGet("{buildingId}/announcements")]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<IEnumerable<AnnouncementInfo>>> GetAnnouncements(string buildingId)
    {
        var grain = _grainFactory.GetGrain<IBuildingGrain>(buildingId);
        var announcements = await grain.GetAnnouncementsAsync();
        return Ok(announcements);
    }

    [HttpPost("{buildingId}/announcements")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<AnnouncementInfo>> CreateAnnouncement(string buildingId, [FromBody] CreateAnnouncementRequest request)
    {
        var grain = _grainFactory.GetGrain<IBuildingGrain>(buildingId);
        var announcement = new AnnouncementInfo
        {
            Id = Guid.NewGuid(),
            Title = request.Title,
            Content = request.Content,
            Type = request.Type,
            CreatedAt = DateTime.UtcNow,
            ScheduledFor = request.ScheduledFor,
            ExpiresAt = request.ExpiresAt,
            IsPinned = request.IsPinned,

            CreatedBy = Guid.TryParse(User.FindFirst("sub")?.Value, out var userId) ? userId : Guid.Empty,
            CreatedByName = User.FindFirst("name")?.Value
        };
        var stored = await grain.CreateAnnouncementAsync(announcement);

        if (stored.SentAt is not null)
        {
            await _notifications.NotifyBuildingMembersAsync(buildingId, NotificationType.Announcement,
                $"Announcement: {request.Title.Trim()}", Preview(request.Content), "/announcements",
                User.FindFirst("email")?.Value);
        }

        return StatusCode(StatusCodes.Status201Created, stored);
    }

    private static string? Preview(string content)
    {
        var trimmed = content.Trim();
        return trimmed.Length <= 150 ? trimmed : trimmed[..147] + "…";
    }

    [HttpGet("{buildingId}/announcements/history")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<IEnumerable<AnnouncementInfo>>> GetAnnouncementHistory(string buildingId) =>
    Ok(await _grainFactory.GetGrain<IBuildingGrain>(buildingId).GetAnnouncementHistoryAsync());

    [HttpPut("{buildingId}/announcements/{announcementId:guid}/pin")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<IActionResult> SetAnnouncementPinned(string buildingId, Guid announcementId, [FromBody] PinRequest request)
    {
        await _grainFactory.GetGrain<IBuildingGrain>(buildingId).SetAnnouncementPinnedAsync(announcementId, request.Pinned);
        return Ok();
    }

    [HttpPost("{buildingId}/announcements/{announcementId:guid}/archive")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<IActionResult> ArchiveAnnouncement(string buildingId, Guid announcementId)
    {
        await _grainFactory.GetGrain<IBuildingGrain>(buildingId).ArchiveAnnouncementAsync(announcementId);
        return Ok();
    }

    [HttpGet("{buildingId}/finance/summary")]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<FinancialSummary>> GetFinancialSummary(string buildingId,
        [FromQuery] DateTime? from, [FromQuery] DateTime? to)
    {
        if (await CallerOwnerUnitsAsync(buildingId) is { Count: 0 })
            return Forbidden("Building finances are visible to managers and owners.");

        var grain = _grainFactory.GetGrain<IBuildingGrain>(buildingId);
        var summary = await grain.GetFinancialSummaryAsync(from, to);
        return Ok(summary);
    }

    [HttpPost("{buildingId}/finance/payments")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult> RecordPayment(string buildingId, [FromBody] PaymentInfoRequest request)
    {
        var grain = _grainFactory.GetGrain<IBuildingGrain>(buildingId);
        var unitNumber = request.UnitNumber.Trim();
        await grain.GetUnitAsync(unitNumber);

        if (request.Month.HasValue != request.Year.HasValue)
            throw new ArgumentException("Give both the month and the year of the payment, or neither.", nameof(request));

        var payment = new PaymentInfo
        {
            Id = IdOrNew(request.Id),
            UnitNumber = unitNumber,
            Amount = request.Amount,
            PaymentDate = EntryDate(request.PaymentDate, "payment"),
            Month = request.Month,
            Year = request.Year,
            Reference = request.Reference,
            Method = request.Method,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim()
        };
        await grain.RecordPaymentAsync(payment);
        return StatusCode(StatusCodes.Status201Created);
    }

    [HttpGet("{buildingId}/finance/status")]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<MonthPaymentStatus>> GetPaymentStatus(string buildingId, [FromQuery] int? year, [FromQuery] int? month)
    {
        if (await CallerOwnerUnitsAsync(buildingId) is { Count: 0 })
            return Forbidden("Building finances are visible to managers and owners.");
        return Ok(await PaymentStatusForCallerAsync(buildingId, year, month));
    }

    [HttpGet("{buildingId}/finance/status/pdf")]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<IActionResult> GetPaymentStatusPdf(string buildingId, [FromQuery] int? year, [FromQuery] int? month)
    {
        if (await CallerOwnerUnitsAsync(buildingId) is { Count: 0 })
            return Forbidden("Building finances are visible to managers and owners.");
        var (status, building) = await StatusAndBuildingAsync(buildingId, year, month);
        return File(_financeReports.FeeStatusPdf(building, status), "application/pdf",
            $"fee-status-{status.Year}-{status.Month:D2}.pdf");
    }

    [HttpGet("{buildingId}/finance/status/xlsx")]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<IActionResult> GetPaymentStatusExcel(string buildingId, [FromQuery] int? year, [FromQuery] int? month)
    {
        if (await CallerOwnerUnitsAsync(buildingId) is { Count: 0 })
            return Forbidden("Building finances are visible to managers and owners.");
        var (status, building) = await StatusAndBuildingAsync(buildingId, year, month);
        return File(_financeReports.FeeStatusExcel(building, status),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"fee-status-{status.Year}-{status.Month:D2}.xlsx");
    }

    [HttpPost("{buildingId}/finance/reminders")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<PaymentReminderResult>> SendPaymentReminders(
        string buildingId, [FromQuery] int? year, [FromQuery] int? month)
    {
        var now = DateTime.UtcNow;
        var y = year ?? now.Year;
        var m = month ?? now.Month;
        var grain = _grainFactory.GetGrain<IBuildingGrain>(buildingId);
        var status = await grain.GetPaymentStatusAsync(y, m);
        var unpaidUnits = status.Units
            .Where(u => u.Expected > 0 && u.Paid < u.Expected)
            .ToList();

        var residents = (await grain.GetResidentsAsync()).ToList();
        var unitsReminded = 0;
        var recipientsNotified = 0;
        var actor = User.FindFirst("email")?.Value;
        var monthLabel = $"{y:D4}-{m:D2}";

        foreach (var unit in unpaidUnits)
        {
            var ownerEmails = residents
                .Where(r => r.Role is ResidentRole.Owner or ResidentRole.CoOwner
                            && string.Equals(r.UnitNumber, unit.UnitNumber, StringComparison.OrdinalIgnoreCase)
                            && !string.IsNullOrWhiteSpace(r.Email))
                .Select(r => r.Email!.Trim().ToLowerInvariant())
                .Distinct()
                .ToList();

            if (ownerEmails.Count == 0)
                continue;

            var remaining = unit.Expected - unit.Paid;
            var body = $"Remaining balance: {remaining.ToString("N2", CultureInfo.InvariantCulture)} RSD " +
                       $"(paid {unit.Paid.ToString("N2", CultureInfo.InvariantCulture)} of {unit.Expected.ToString("N2", CultureInfo.InvariantCulture)} RSD).";
            unitsReminded++;
            foreach (var email in ownerEmails)
            {
                await _notifications.NotifyEmailAsync(email, NotificationType.Payment,
                    $"Fee reminder for unit {unit.UnitNumber} ({monthLabel})",
                    body, "/finance", buildingId, actor);
                recipientsNotified++;
            }
        }

        return Ok(new PaymentReminderResult
        {
            UnitsReminded = unitsReminded,
            RecipientsNotified = recipientsNotified
        });
    }

    private async Task<MonthPaymentStatus> PaymentStatusForCallerAsync(string buildingId, int? year, int? month)
    {
        var now = DateTime.UtcNow;
        var status = await _grainFactory.GetGrain<IBuildingGrain>(buildingId)
            .GetPaymentStatusAsync(year ?? now.Year, month ?? now.Month);

        if (await CallerOwnerUnitsAsync(buildingId) is not { } ownUnits)
            return status;

        return status with { Units = status.Units.Where(u => ownUnits.Contains(u.UnitNumber)).ToList() };
    }

    private async Task<(MonthPaymentStatus Status, BuildingSummary Building)> StatusAndBuildingAsync(
        string buildingId, int? year, int? month)
    {
        var grain = _grainFactory.GetGrain<IBuildingGrain>(buildingId);
        return (await PaymentStatusForCallerAsync(buildingId, year, month), await grain.GetSummaryAsync());
    }

    [HttpGet("{buildingId}/finance/ledger")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<MonthLedger>> GetLedger(string buildingId, [FromQuery] int? year, [FromQuery] int? month)
    {
        var now = DateTime.UtcNow;
        return Ok(await _grainFactory.GetGrain<IBuildingGrain>(buildingId)
            .GetFinanceLedgerAsync(year ?? now.Year, month ?? now.Month));
    }

    [HttpGet("{buildingId}/finance/payments")]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<IEnumerable<PaymentInfo>>> GetUnitPayments(string buildingId,
        [FromQuery, Required] string unit, [FromQuery, Range(1, 120)] int? months)
    {
        unit = unit.Trim();
        if (await CallerOwnerUnitsAsync(buildingId) is { } ownUnits && !ownUnits.Contains(unit))
            return Forbidden("Payment history is visible to managers and the unit's owners.");

        var history = await _grainFactory.GetGrain<IBuildingGrain>(buildingId)
            .GetUnitPaymentHistoryAsync(unit, months ?? 12);
        return Ok(history);
    }

    [HttpPost("{buildingId}/finance/expenses")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult> RecordExpense(string buildingId, [FromBody] ExpenseInfoRequest request)
    {
        var grain = _grainFactory.GetGrain<IBuildingGrain>(buildingId);
        var expense = new ExpenseInfo
        {
            Id = IdOrNew(request.Id),
            Category = request.Category,
            Amount = request.Amount,
            Description = request.Description ?? string.Empty,
            ExpenseDate = EntryDate(request.ExpenseDate, "expense"),
            Vendor = request.Vendor
        };
        await grain.RecordExpenseAsync(expense);
        return StatusCode(StatusCodes.Status201Created);
    }

    [HttpPost("{buildingId}/finance/fee-structure")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult> SetFeeStructure(string buildingId, [FromBody] FeeStructureRequest request)
    {
        var now = DateTime.UtcNow;
        var effectiveFrom = now;
        if (request.EffectiveFrom is { } requested)
        {
            effectiveFrom = DateTime.SpecifyKind(UtcDateTime.Normalize(requested).Date, DateTimeKind.Utc);
            if (effectiveFrom < now.Date)
                throw new ArgumentException("A fee cannot be backdated; it can start today or later.");
            if (effectiveFrom == now.Date)
                effectiveFrom = now;
        }

        var grain = _grainFactory.GetGrain<IBuildingGrain>(buildingId);
        var fee = new FeeStructureInfo
        {
            Name = request.Name,
            AmountPerM2 = request.AmountPerM2,
            FixedAmount = request.FixedAmount,
            EffectiveFrom = effectiveFrom
        };
        await grain.SetFeeStructureAsync(fee);
        return StatusCode(StatusCodes.Status201Created);
    }

    [HttpGet("{buildingId}/finance/fee-structures")]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<List<FeeStructureInfo>>> GetFeeStructures(string buildingId)
    {
        if (await CallerOwnerUnitsAsync(buildingId) is { Count: 0 })
            return Forbidden("Fee structures are visible to managers and owners.");

        return Ok(await _grainFactory.GetGrain<IBuildingGrain>(buildingId).GetFeeStructuresAsync());
    }

    [HttpGet("{buildingId}/registration")]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<CommunityRegistrationInfo>> GetRegistration(string buildingId) =>
        Ok(await _grainFactory.GetGrain<IBuildingGrain>(buildingId).GetRegistrationAsync());

    [HttpPut("{buildingId}/registration")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<CommunityRegistrationInfo>> UpdateRegistration(
        string buildingId, [FromBody] CommunityRegistrationRequest request) =>
        Ok(await _grainFactory.GetGrain<IBuildingGrain>(buildingId).UpdateRegistrationAsync(request));

    [HttpGet("{buildingId}/registration/pdf")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<IActionResult> GetRegistrationApplicationPdf(string buildingId)
    {
        var grain = _grainFactory.GetGrain<IBuildingGrain>(buildingId);
        var summary = await grain.GetSummaryAsync();
        var info = await grain.GetInfoAsync();
        var registration = await grain.GetRegistrationAsync();
        var pdf = _registrationReports.ApplicationPdf(summary, info, registration);
        return File(pdf, "application/pdf", $"sz-registration-{buildingId}.pdf");
    }

    [HttpGet("{buildingId}/providers")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<List<ServiceProviderInfo>>> GetServiceProviders(
        string buildingId, [FromQuery] bool includeInactive = false) =>
        Ok(await _grainFactory.GetGrain<IBuildingGrain>(buildingId).GetServiceProvidersAsync(includeInactive));

    [HttpPost("{buildingId}/providers")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<ServiceProviderInfo>> AddServiceProvider(
        string buildingId, [FromBody] ServiceProviderRequest request)
    {
        var created = await _grainFactory.GetGrain<IBuildingGrain>(buildingId).AddServiceProviderAsync(request);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpPut("{buildingId}/providers/{providerId:guid}")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<ServiceProviderInfo>> UpdateServiceProvider(
        string buildingId, Guid providerId, [FromBody] ServiceProviderRequest request) =>
        Ok(await _grainFactory.GetGrain<IBuildingGrain>(buildingId).UpdateServiceProviderAsync(providerId, request));

    [HttpDelete("{buildingId}/providers/{providerId:guid}")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<IActionResult> RemoveServiceProvider(string buildingId, Guid providerId)
    {
        await _grainFactory.GetGrain<IBuildingGrain>(buildingId).RemoveServiceProviderAsync(providerId);
        return Ok();
    }

    [HttpGet("{buildingId}/reservations")]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<List<ReservationInfo>>> GetReservations(
        string buildingId, [FromQuery] DateTime? from = null)
    {
        var canManage = await _access.CanManageAsync(buildingId);
        var email = _access.Email;
        var list = await _grainFactory.GetGrain<IBuildingGrain>(buildingId).GetReservationsAsync(from);
        if (canManage)
            return Ok(list);

        return Ok(list.Select(r =>
            string.Equals(r.RequestedByEmail, email, StringComparison.OrdinalIgnoreCase)
                ? r
                : r with { RequestedByEmail = null, ContactPhone = null }).ToList());
    }

    [HttpPost("{buildingId}/reservations")]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<ReservationInfo>> CreateReservation(
        string buildingId, [FromBody] CreateReservationRequest request)
    {
        var email = _access.Email;
        if (string.IsNullOrWhiteSpace(email))
            return Unauthorized();

        var grain = _grainFactory.GetGrain<IBuildingGrain>(buildingId);
        var canManage = await _access.CanManageAsync(buildingId);
        var resident = (await grain.GetResidentsAsync())
            .FirstOrDefault(r => string.Equals(r.Email?.Trim(), email, StringComparison.OrdinalIgnoreCase));

        var created = await grain.CreateReservationAsync(
            request, email, UserDisplayName(), resident?.UnitNumber, autoApprove: canManage);

        if (created.Status == ReservationStatus.Pending)
        {
            await _notifications.NotifyBuildingManagersAsync(buildingId, NotificationType.System,
                $"Reservation request: {created.AreaName}",
                $"{created.RequestedByName ?? email} requested {created.StartUtc.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)}–{created.EndUtc.ToString("HH:mm", CultureInfo.InvariantCulture)} UTC ({created.Purpose})",
                "/reservations", email);
        }

        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpPost("{buildingId}/reservations/{reservationId:guid}/approve")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<ReservationInfo>> ApproveReservation(
        string buildingId, Guid reservationId, [FromBody] ReservationDecisionRequest? request)
    {
        var updated = await _grainFactory.GetGrain<IBuildingGrain>(buildingId)
            .DecideReservationAsync(reservationId, approve: true, request?.Note, UserDisplayName());

        if (!string.IsNullOrWhiteSpace(updated.RequestedByEmail))
        {
            await _notifications.NotifyEmailAsync(updated.RequestedByEmail, NotificationType.System,
                $"Reservation approved: {updated.AreaName}",
                $"{updated.StartUtc.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)} UTC" +
                (string.IsNullOrWhiteSpace(updated.DecisionNote) ? "" : $" — {updated.DecisionNote}"),
                "/reservations", buildingId, _access.Email);
        }

        return Ok(updated);
    }

    [HttpPost("{buildingId}/reservations/{reservationId:guid}/decline")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<ReservationInfo>> DeclineReservation(
        string buildingId, Guid reservationId, [FromBody] ReservationDecisionRequest? request)
    {
        var updated = await _grainFactory.GetGrain<IBuildingGrain>(buildingId)
            .DecideReservationAsync(reservationId, approve: false, request?.Note, UserDisplayName());

        if (!string.IsNullOrWhiteSpace(updated.RequestedByEmail))
        {
            await _notifications.NotifyEmailAsync(updated.RequestedByEmail, NotificationType.System,
                $"Reservation declined: {updated.AreaName}",
                string.IsNullOrWhiteSpace(updated.DecisionNote) ? "Declined by manager." : updated.DecisionNote,
                "/reservations", buildingId, _access.Email);
        }

        return Ok(updated);
    }

    [HttpDelete("{buildingId}/reservations/{reservationId:guid}")]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<ReservationInfo>> CancelReservation(string buildingId, Guid reservationId)
    {
        var email = _access.Email;
        if (string.IsNullOrWhiteSpace(email))
            return Unauthorized();

        var canManage = await _access.CanManageAsync(buildingId);
        return Ok(await _grainFactory.GetGrain<IBuildingGrain>(buildingId)
            .CancelReservationAsync(reservationId, email, canManage));
    }

    [HttpGet("{buildingId}/role")]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<CallerBuildingRole>> GetCallerRole(string buildingId)
    {
        var role = await _access.RoleAsync(buildingId);
        return Ok(new CallerBuildingRole
        {
            Role = _access.IsAdmin ? "Admin" : role.ToString(),
            CanManage = AuthPolicies.Manages(role)
        });
    }

    [HttpGet("{buildingId}/access")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<ActionResult<IEnumerable<BuildingMember>>> GetAccess(string buildingId)
    {
        var emails = await _grainFactory.GetGrain<IBuildingAccessGrain>(buildingId).GetMemberEmailsAsync();

        var members = new List<BuildingMember>();
        foreach (var email in emails)
        {
            try
            {
                var user = _grainFactory.GetGrain<IUserGrain>(email);
                var profile = await user.GetProfileAsync();
                members.Add(new BuildingMember
                {
                    Email = profile.Email,
                    DisplayName = profile.DisplayName,
                    Role = await user.GetBuildingRoleAsync(buildingId)
                });
            }
            catch (KeyNotFoundException)
            {

            }
        }

        return Ok(members);
    }

    [HttpPut("{buildingId}/access/{email}")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<IActionResult> GrantAccess(string buildingId, string email, [FromQuery] UserRole? role = null)
    {
        await _grainFactory.GetGrain<IBuildingGrain>(buildingId).GetSummaryAsync();

        var buildingRole = role switch
        {
            null or UserRole.Owner => BuildingRole.Owner,
            UserRole.Tenant => BuildingRole.Tenant,
            UserRole.Manager => BuildingRole.Manager,
            UserRole.SubstituteManager => BuildingRole.SubstituteManager,
            _ => throw new ArgumentException("Only owner, tenant, manager and substitute manager roles can be granted per building.", nameof(role))
        };

        var normalizedEmail = email.Trim().ToLowerInvariant();
        await _grainFactory.GetGrain<IUserGrain>(normalizedEmail).GrantBuildingAccessAsync(buildingId, buildingRole);
        return Ok();
    }

    private static Guid IdOrNew(Guid? clientId) =>
    clientId is { } id && id != Guid.Empty ? id : Guid.NewGuid();

    private static DateTime EntryDate(DateTime? requested, string what)
    {
        var now = DateTime.UtcNow;
        if (requested is not { } date)
            return now;

        var utc = date.Kind == DateTimeKind.Local ? date.ToUniversalTime() : DateTime.SpecifyKind(date, DateTimeKind.Utc);
        if (utc > now.AddDays(1))
            throw new ArgumentException($"The {what} date cannot be in the future.");
        if (utc.Year < 2000)
            throw new ArgumentException($"The {what} date is not valid.");
        return utc;
    }

    private async Task<HashSet<string>?> CallerOwnerUnitsAsync(string buildingId) =>
        await _access.CanManageAsync(buildingId) ? null : await _access.OwnedUnitsAsync(buildingId);

    [HttpDelete("{buildingId}/access/{email}")]
    [Authorize(Policy = AuthPolicies.ManageOnly)]
    [Authorize(Policy = AuthPolicies.BuildingAccess)]
    public async Task<IActionResult> RevokeAccess(string buildingId, string email)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();
        if (string.Equals(normalizedEmail, _access.Email, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("You cannot revoke your own access to a building you are managing.");
        }

        var target = _grainFactory.GetGrain<IUserGrain>(normalizedEmail);
        var removingManager = AuthPolicies.Manages(await target.GetBuildingRoleAsync(buildingId));
        if (removingManager && !_access.IsAdmin)
        {
            var otherManagers = 0;
            foreach (var member in await _grainFactory.GetGrain<IBuildingAccessGrain>(buildingId).GetMemberEmailsAsync())
            {
                if (string.Equals(member, normalizedEmail, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (AuthPolicies.Manages(await _grainFactory.GetGrain<IUserGrain>(member).GetBuildingRoleAsync(buildingId)))
                    otherManagers++;
            }

            if (otherManagers == 0)
                throw new InvalidOperationException("A building needs at least one manager; appoint a successor first.");
        }

        await target.RevokeBuildingAccessAsync(buildingId);
        return Ok();
    }

    private ObjectResult Forbidden(string detail) =>
        Problem(detail: detail, statusCode: StatusCodes.Status403Forbidden);
}

public record CallerBuildingRole
{
    public string Role { get; init; } = string.Empty;
    public bool CanManage { get; init; }
}

public record BuildingInfoRequest
{
    [Required, MaxLength(200)]
    public string Name { get; init; } = "";

    [Required, MaxLength(200)]
    public string Street { get; init; } = "";

    [Required, MaxLength(20)]
    public string StreetNumber { get; init; } = "";

    [Required, MaxLength(100)]
    public string City { get; init; } = "";

    [MaxLength(20)]
    public string? PostalCode { get; init; }

    [Range(1700, 2100)]
    public int? YearBuilt { get; init; }

    [Range(1, 200)]
    public int TotalFloors { get; init; }

    public bool HasElevator { get; init; }
    public bool HasParking { get; init; }

    [Range(0, 1_000_000)]
    public decimal? TotalAreaM2 { get; init; }
}

public record UnitInfoRequest
{
    [Required, MaxLength(20)]
    public string Number { get; init; } = "";

    [Range(-10, 200)]
    public int Floor { get; init; }

    public UnitType Type { get; init; }
    public UnitStatus Status { get; init; }

    [Range(0.01, 100_000)]
    public decimal AreaM2 { get; init; }

    [Range(0.0001, 100)]
    public decimal OwnershipShare { get; init; }

    [MaxLength(10)]
    public string? Entrance { get; init; }
}

public record ResidentInfoRequest
{
    [MaxLength(20)]
    public string? UnitNumber { get; init; }

    [Required, MaxLength(100)]
    public string FirstName { get; init; } = "";

    [Required, MaxLength(100)]
    public string LastName { get; init; } = "";

    [EmailAddress, MaxLength(200)]
    public string? Email { get; init; }

    [Phone, MaxLength(30)]
    public string? Phone { get; init; }

    [Phone, MaxLength(30)]
    public string? SecondaryPhone { get; init; }

    [MaxLength(150)]
    public string? EmergencyContactName { get; init; }

    [Phone, MaxLength(30)]
    public string? EmergencyContactPhone { get; init; }

    public ResidentRole Role { get; init; }

    [Range(0, 100)]
    public decimal? OwnershipShare { get; init; }
}

public record KeyInfoRequest
{
    public KeyType KeyType { get; init; }

    [MaxLength(500)]
    public string? Description { get; init; }

    [MaxLength(100)]
    public string? Identifier { get; init; }

    [MaxLength(20)]
    public string? UnitNumber { get; init; }
}

public record KeyStatusRequest
{
    public KeyStatus Status { get; init; }

    [MaxLength(500)]
    public string? Note { get; init; }
}

public record KeyCheckinRequest
{
    [MaxLength(100)]
    public string? Condition { get; init; }

    [MaxLength(500)]
    public string? Notes { get; init; }
}

public record UpdateWorkOrderStatusRequest
{
    public WorkOrderStatus Status { get; init; }

    [MaxLength(1000)]
    public string? Notes { get; init; }
}

public record CreateAnnouncementRequest
{
    [Required, MaxLength(200)]
    public string Title { get; init; } = "";

    [Required, MaxLength(5000)]
    public string Content { get; init; } = "";

    public AnnouncementType Type { get; init; } = AnnouncementType.General;

    public DateTime? ScheduledFor { get; init; }

    public DateTime? ExpiresAt { get; init; }

    public bool IsPinned { get; init; }
}

public record PinRequest
{
    public bool Pinned { get; init; }
}

public record ReservationDecisionRequest
{
    [MaxLength(500)]
    public string? Note { get; init; }
}

public record PaymentInfoRequest
{
    public Guid? Id { get; init; }

    [Required, MaxLength(20)]
    public string UnitNumber { get; init; } = "";

    [Range(0.01, 100_000_000)]
    public decimal Amount { get; init; }

    [Range(1, 12)]
    public int? Month { get; init; }

    [Range(2000, 2200)]
    public int? Year { get; init; }

    [MaxLength(100)]
    public string? Reference { get; init; }

    public DateTime? PaymentDate { get; init; }

    public PaymentMethod? Method { get; init; }

    [MaxLength(500)]
    public string? Notes { get; init; }
}

public record ExpenseInfoRequest
{
    public Guid? Id { get; init; }

    public ExpenseCategory Category { get; init; }

    [Range(0.01, 100_000_000)]
    public decimal Amount { get; init; }

    [Required, MaxLength(500)]
    public string? Description { get; init; }

    [MaxLength(200)]
    public string? Vendor { get; init; }

    public DateTime? ExpenseDate { get; init; }
}

public record FeeStructureRequest
{
    [Required, MaxLength(100)]
    public string Name { get; init; } = "";

    [Range(0, 1000)]
    public decimal AmountPerM2 { get; init; }

    [Range(0, 1_000_000)]
    public decimal? FixedAmount { get; init; }

    public DateTime? EffectiveFrom { get; init; }
}
