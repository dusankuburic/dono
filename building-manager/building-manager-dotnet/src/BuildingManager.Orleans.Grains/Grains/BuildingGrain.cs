using BuildingManager.Core.Enums;
using BuildingManager.Core.Time;
using BuildingManager.Orleans.Grains.State;
using BuildingManager.Orleans.Interfaces;
using Microsoft.Extensions.Logging;
using Orleans;
using Orleans.Runtime;

namespace BuildingManager.Orleans.Grains;

public class BuildingGrain : Grain, IBuildingGrain
{
    private readonly IPersistentState<BuildingAggregateState> _state;
    private readonly ILogger<BuildingGrain> _logger;

    public BuildingGrain(
        [PersistentState("building", "buildingStorage")]
        IPersistentState<BuildingAggregateState> state,
        ILogger<BuildingGrain> logger)
    {
        _state = state;
        _logger = logger;
    }

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await MigrateLegacyFinanceAsync();
        await base.OnActivateAsync(cancellationToken);
    }

    private async Task MigrateLegacyFinanceAsync()
    {
        if (_state.State.Payments.Count == 0 && _state.State.Expenses.Count == 0)
        {
            return;
        }

        try
        {
            foreach (var payment in _state.State.Payments.Values)
            {
                if (payment.Amount <= 0)
                {
                    _logger.LogWarning("Skipping legacy payment {PaymentId} with non-positive amount {Amount}",
                        payment.Id, payment.Amount);
                    continue;
                }

                await RecordPaymentAsync(new PaymentInfo
                {
                    Id = payment.Id,
                    UnitNumber = payment.UnitNumber,
                    Amount = payment.Amount,
                    PaymentDate = payment.PaymentDate,
                    Month = payment.Month,
                    Year = payment.Year,
                    Reference = payment.Reference
                });
            }

            foreach (var expense in _state.State.Expenses.Values)
            {
                if (expense.Amount <= 0)
                {
                    _logger.LogWarning("Skipping legacy expense {ExpenseId} with non-positive amount {Amount}",
                        expense.Id, expense.Amount);
                    continue;
                }

                await RecordExpenseAsync(new ExpenseInfo
                {
                    Id = expense.Id,
                    Amount = expense.Amount,
                    ExpenseDate = expense.ExpenseDate,
                    Category = expense.Category,
                    Description = expense.Description,
                    Vendor = expense.Vendor
                });
            }

            _logger.LogInformation("Migrated {Payments} payments and {Expenses} expenses of building {BuildingId} to finance grains",
                _state.State.Payments.Count, _state.State.Expenses.Count, this.GetPrimaryKeyString());

            _state.State.Payments.Clear();
            _state.State.Expenses.Clear();
            await _state.WriteStateAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Migrating legacy finance data of building {BuildingId} failed; will retry on next activation",
                this.GetPrimaryKeyString());
        }
    }

    public Task<BuildingSummary> GetSummaryAsync()
    {
        if (string.IsNullOrEmpty(_state.State.Name))
            throw new KeyNotFoundException($"Building '{this.GetPrimaryKeyString()}' not found");

        return Task.FromResult(new BuildingSummary
        {
            Id = this.GetPrimaryKeyString(),
            Name = _state.State.Name,
            Street = _state.State.Street,
            StreetNumber = _state.State.StreetNumber,
            City = _state.State.City,
            UnitCount = _state.State.Units.Count,
            ResidentCount = _state.State.Residents.Values.Count(r => r.IsActive),
            KeysCheckedOut = _state.State.Keys.Values.Count(k => k.Status == KeyStatus.CheckedOut),
            OpenWorkOrders = _state.State.WorkOrders.Values.Count(w =>
                w.Status != WorkOrderStatus.Completed && w.Status != WorkOrderStatus.Cancelled)
        });
    }

    public async Task InitializeAsync(BuildingInfo info)
    {
        if (!string.IsNullOrEmpty(_state.State.Name))
            throw new InvalidOperationException(
                $"Building '{this.GetPrimaryKeyString()}' is already initialized; use UpdateInfoAsync to change its details.");

        if (string.IsNullOrWhiteSpace(info.Name))
            throw new ArgumentException("Building name is required", nameof(info));

        _state.State.Id = this.GetPrimaryKeyString();
        _state.State.Name = info.Name;
        _state.State.Street = info.Street;
        _state.State.StreetNumber = info.StreetNumber;
        _state.State.City = info.City;
        _state.State.PostalCode = info.PostalCode;
        _state.State.YearBuilt = info.YearBuilt;
        _state.State.TotalFloors = info.TotalFloors;
        _state.State.HasElevator = info.HasElevator;
        _state.State.HasParking = info.HasParking;
        _state.State.TotalAreaM2 = info.TotalAreaM2;
        _state.State.CreatedAt = DateTime.UtcNow;
        _state.State.UpdatedAt = DateTime.UtcNow;

        await _state.WriteStateAsync();

        var registry = GrainFactory.GetGrain<IBuildingRegistryGrain>("global");
        await registry.RegisterAsync(_state.State.Id, info.Name);
    }

    public Task<BuildingInfo> GetInfoAsync()
    {
        EnsureInitialized();
        return Task.FromResult(new BuildingInfo
        {
            Name = _state.State.Name,
            Street = _state.State.Street,
            StreetNumber = _state.State.StreetNumber,
            City = _state.State.City,
            PostalCode = _state.State.PostalCode,
            YearBuilt = _state.State.YearBuilt,
            TotalFloors = _state.State.TotalFloors,
            HasElevator = _state.State.HasElevator,
            HasParking = _state.State.HasParking,
            TotalAreaM2 = _state.State.TotalAreaM2
        });
    }

    public async Task UpdateInfoAsync(BuildingInfo info)
    {
        EnsureInitialized();
        if (string.IsNullOrWhiteSpace(info.Name))
            throw new ArgumentException("Building name is required", nameof(info));

        var renamed = _state.State.Name != info.Name.Trim();
        _state.State.Name = info.Name.Trim();
        _state.State.Street = info.Street;
        _state.State.StreetNumber = info.StreetNumber;
        _state.State.City = info.City;
        _state.State.PostalCode = info.PostalCode;
        _state.State.YearBuilt = info.YearBuilt;
        _state.State.TotalFloors = info.TotalFloors;
        _state.State.HasElevator = info.HasElevator;
        _state.State.HasParking = info.HasParking;
        _state.State.TotalAreaM2 = info.TotalAreaM2;
        _state.State.UpdatedAt = DateTime.UtcNow;

        await _state.WriteStateAsync();

        if (renamed)
        {
            await GrainFactory.GetGrain<IBuildingRegistryGrain>("global").RegisterAsync(_state.State.Id, _state.State.Name);
        }
    }

    private void EnsureInitialized()
    {
        if (string.IsNullOrEmpty(_state.State.Name))
            throw new KeyNotFoundException($"Building '{this.GetPrimaryKeyString()}' not found");
    }

    public Task<UnitInfo> GetUnitAsync(string number)
    {
        EnsureInitialized();
        if (_state.State.Units.TryGetValue(number, out var unit))
        {
            return Task.FromResult(MapUnit(unit));
        }
        throw new KeyNotFoundException($"Unit {number} not found");
    }

    public Task<IEnumerable<UnitInfo>> GetAllUnitsAsync()
    {
        EnsureInitialized();
        var units = _state.State.Units.Values
            .OrderBy(u => u.Number.Length).ThenBy(u => u.Number)
            .Select(MapUnit)
            .ToArray();
        return Task.FromResult<IEnumerable<UnitInfo>>(units);
    }

    private static UnitInfo MapUnit(UnitState u) => new()
    {
        Id = u.Id,
        Number = u.Number,
        Floor = u.Floor,
        Entrance = u.Entrance,
        AreaM2 = u.AreaM2,
        OwnershipShare = u.OwnershipShare,
        Type = u.Type,
        Status = u.Status
    };

    public async Task AddOrUpdateUnitAsync(UnitInfo unit)
    {
        EnsureInitialized();
        var number = unit.Number?.Trim();
        if (string.IsNullOrEmpty(number))
            throw new ArgumentException("A unit needs a number.", nameof(unit));
        if (unit.AreaM2 < 0)
            throw new ArgumentException("The area cannot be negative.", nameof(unit));
        if (unit.OwnershipShare is < 0 or > 100)
            throw new ArgumentException("The ownership share must be between 0 and 100%.", nameof(unit));
        if (!Enum.IsDefined(unit.Type))
            throw new ArgumentException("Unknown unit type.", nameof(unit));
        if (!Enum.IsDefined(unit.Status))
            throw new ArgumentException("Unknown unit status.", nameof(unit));

        _state.State.Units.TryGetValue(number, out var existing);
        if (existing is null &&
            _state.State.Units.Values.Any(u => string.Equals(u.Number, number, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException(
                $"Unit '{number}' already exists; unit numbers are matched case-insensitively.");
        }

        var otherShares = _state.State.Units.Values
            .Where(u => u.Number != number)
            .Sum(u => u.OwnershipShare);
        if (otherShares + unit.OwnershipShare > 100m)
            throw new ArgumentException(
                $"The units' ownership shares would add up to {otherShares + unit.OwnershipShare:0.####}%; they cannot exceed 100%.",
                nameof(unit));

        _state.State.Units[number] = new UnitState
        {
            Id = existing?.Id ?? (unit.Id == Guid.Empty ? Guid.NewGuid() : unit.Id),
            Number = number,
            Floor = unit.Floor,
            Entrance = string.IsNullOrWhiteSpace(unit.Entrance) ? null : unit.Entrance.Trim(),
            AreaM2 = unit.AreaM2,
            OwnershipShare = unit.OwnershipShare,
            Type = unit.Type,
            Status = unit.Status
        };
        _state.State.UpdatedAt = DateTime.UtcNow;
        await _state.WriteStateAsync();
    }

    public async Task RemoveUnitAsync(string number)
    {
        EnsureInitialized();
        if (!_state.State.Units.ContainsKey(number))
            throw new KeyNotFoundException($"Unit {number} not found");

        var residents = _state.State.Residents.Values.Count(r => r.IsActive && r.UnitNumber == number);
        if (residents > 0)
            throw new InvalidOperationException(
                $"Unit {number} still has {residents} resident(s) registered. Move them out first.");

        _state.State.Units.Remove(number);
        _state.State.UpdatedAt = DateTime.UtcNow;
        await _state.WriteStateAsync();
    }

    public Task<IEnumerable<ResidentInfo>> GetResidentsAsync(bool includeInactive = false)
    {
        EnsureInitialized();
        var residents = _state.State.Residents.Values
            .Where(r => includeInactive || r.IsActive)
            .Select(r => new ResidentInfo
            {
                Id = r.Id,
                FirstName = r.FirstName,
                LastName = r.LastName,
                Phone = r.Phone,
                SecondaryPhone = r.SecondaryPhone,
                Email = r.Email,
                Role = r.Role,
                UnitNumber = r.UnitNumber,
                OwnershipShare = r.OwnershipShare,
                EmergencyContactName = r.EmergencyContactName,
                EmergencyContactPhone = r.EmergencyContactPhone,
                IsActive = r.IsActive,
                MovedOutAt = r.MovedOutAt
            }).ToArray();
        return Task.FromResult<IEnumerable<ResidentInfo>>(residents);
    }

    public async Task AddResidentAsync(ResidentInfo resident)
    {
        EnsureInitialized();
        var id = resident.Id == Guid.Empty ? Guid.NewGuid() : resident.Id;
        if (_state.State.Residents.TryGetValue(id, out var existing) && existing.IsActive)
            throw new InvalidOperationException($"Resident {id} already exists.");

        var state = new ResidentState { Id = id, IsActive = true };
        ApplyResident(state, resident);
        _state.State.Residents[id] = state;
        _state.State.UpdatedAt = DateTime.UtcNow;
        await _state.WriteStateAsync();
    }

    public async Task UpdateResidentAsync(ResidentInfo resident)
    {
        EnsureInitialized();
        if (!_state.State.Residents.TryGetValue(resident.Id, out var state) || !state.IsActive)
            throw new KeyNotFoundException($"Resident {resident.Id} not found");

        ApplyResident(state, resident);
        _state.State.UpdatedAt = DateTime.UtcNow;
        await _state.WriteStateAsync();
    }

    private void ApplyResident(ResidentState state, ResidentInfo resident)
    {
        if (string.IsNullOrWhiteSpace(resident.FirstName) || string.IsNullOrWhiteSpace(resident.LastName))
            throw new ArgumentException("A resident needs a first and last name.", nameof(resident));
        if (!Enum.IsDefined(resident.Role))
            throw new ArgumentException("Unknown resident role.", nameof(resident));
        if (resident.OwnershipShare is < 0 or > 100)
            throw new ArgumentException("The ownership share must be between 0 and 100%.", nameof(resident));

        var unitNumber = string.IsNullOrWhiteSpace(resident.UnitNumber) ? null : resident.UnitNumber.Trim();
        if (unitNumber is not null && !_state.State.Units.ContainsKey(unitNumber))
            throw new ArgumentException($"Unit {unitNumber} does not exist in this building.", nameof(resident));

        var share = resident.Role is ResidentRole.Owner or ResidentRole.CoOwner ? resident.OwnershipShare : null;
        if (share is { } owned && unitNumber is not null)
        {
            var coOwners = _state.State.Residents.Values
                .Where(r => r.IsActive && r.Id != state.Id && r.UnitNumber == unitNumber &&
                            r.Role is ResidentRole.Owner or ResidentRole.CoOwner)
                .Sum(r => r.OwnershipShare ?? 0m);
            if (coOwners + owned > 100m)
                throw new ArgumentException(
                    $"The owners of unit {unitNumber} would hold {coOwners + owned:0.####}% of it; the shares within a unit cannot exceed 100%.",
                    nameof(resident));
        }

        state.FirstName = resident.FirstName.Trim();
        state.LastName = resident.LastName.Trim();
        state.Phone = string.IsNullOrWhiteSpace(resident.Phone) ? null : resident.Phone.Trim();
        state.SecondaryPhone = string.IsNullOrWhiteSpace(resident.SecondaryPhone) ? null : resident.SecondaryPhone.Trim();
        state.Email = string.IsNullOrWhiteSpace(resident.Email) ? null : resident.Email.Trim();
        state.EmergencyContactName = string.IsNullOrWhiteSpace(resident.EmergencyContactName) ? null : resident.EmergencyContactName.Trim();
        state.EmergencyContactPhone = string.IsNullOrWhiteSpace(resident.EmergencyContactPhone) ? null : resident.EmergencyContactPhone.Trim();
        state.Role = resident.Role;
        state.UnitNumber = unitNumber;
        state.OwnershipShare = share;
    }

    public async Task RemoveResidentAsync(Guid residentId)
    {
        EnsureInitialized();
        if (!_state.State.Residents.TryGetValue(residentId, out var resident))
            throw new KeyNotFoundException($"Resident {residentId} not found");

        if (resident.IsActive)
        {
            var now = DateTime.UtcNow;
            resident.IsActive = false;
            resident.MovedOutAt = now;
            _state.State.UpdatedAt = now;
            await _state.WriteStateAsync();
        }
    }

    public Task<IEnumerable<KeyInfo>> GetAllKeysAsync()
    {
        EnsureInitialized();
        var keys = _state.State.Keys.Values.Select(MapKeyToInfo).ToArray();
        return Task.FromResult<IEnumerable<KeyInfo>>(keys);
    }

    public async Task<KeyInfo> CheckoutKeyAsync(Guid keyId, KeyCheckoutRequest request)
    {
        EnsureInitialized();
        if (!_state.State.Keys.TryGetValue(keyId, out var key))
            throw new KeyNotFoundException($"Key {keyId} not found");

        if (key.Status != KeyStatus.Available)
            throw new InvalidOperationException($"Key {keyId} is not available");

        if (string.IsNullOrWhiteSpace(request.RecipientName))
            throw new ArgumentException("Recipient name is required", nameof(request));

        if (!Enum.IsDefined(request.RecipientType))
            throw new ArgumentException("Unknown recipient type.", nameof(request));

        var expectedReturn = UtcDateTime.Normalize(request.ExpectedReturn);
        if (expectedReturn <= DateTime.UtcNow)
            throw new ArgumentException("Expected return date must be in the future", nameof(request));

        key.Status = KeyStatus.CheckedOut;
        key.StatusNote = null;
        key.CurrentCheckout = new KeyCheckoutState
        {
            TransactionId = Guid.NewGuid(),
            RecipientName = request.RecipientName.Trim(),
            RecipientPhone = string.IsNullOrWhiteSpace(request.RecipientPhone) ? null : request.RecipientPhone.Trim(),
            RecipientIdNumber = string.IsNullOrWhiteSpace(request.RecipientIdNumber) ? null : request.RecipientIdNumber.Trim(),
            RecipientResidentId = request.RecipientResidentId,
            RecipientType = request.RecipientType,
            Purpose = request.Purpose?.Trim() ?? string.Empty,
            CheckedOutAt = DateTime.UtcNow,
            ExpectedReturn = expectedReturn
        };

        _state.State.UpdatedAt = DateTime.UtcNow;
        await _state.WriteStateAsync();

        return MapKeyToInfo(key);
    }

    public async Task<KeyInfo> CheckinKeyAsync(Guid keyId, string? condition, string? notes)
    {
        EnsureInitialized();
        if (!_state.State.Keys.TryGetValue(keyId, out var key))
            throw new KeyNotFoundException($"Key {keyId} not found");

        if (key.Status != KeyStatus.CheckedOut)
            throw new InvalidOperationException($"Key {keyId} is not checked out");

        condition = string.IsNullOrWhiteSpace(condition) ? null : condition.Trim();
        notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();

        if (key.CurrentCheckout is { } checkout)
        {
            checkout.ReturnedAt = DateTime.UtcNow;
            checkout.ReturnCondition = condition;
            checkout.ReturnNotes = notes;
            key.CheckoutHistory.Add(checkout);
            key.CurrentCheckout = null;
        }

        key.Status = condition?.ToLowerInvariant() switch
        {
            "lost" => KeyStatus.Lost,
            "damaged" => KeyStatus.Damaged,
            _ => KeyStatus.Available
        };
        key.StatusNote = key.Status == KeyStatus.Available ? null : notes;

        _state.State.UpdatedAt = DateTime.UtcNow;
        await _state.WriteStateAsync();

        return MapKeyToInfo(key);
    }

    public async Task<KeyInfo> SetKeyStatusAsync(Guid keyId, KeyStatus status, string? note)
    {
        EnsureInitialized();
        if (!_state.State.Keys.TryGetValue(keyId, out var key))
            throw new KeyNotFoundException($"Key {keyId} not found");

        if (status == KeyStatus.CheckedOut || !Enum.IsDefined(status))
            throw new ArgumentException("Use check-out to hand a key out.", nameof(status));

        if (key.Status == KeyStatus.CheckedOut)
            throw new InvalidOperationException(
                "This key is checked out. Check it in first (record it as lost or damaged there if needed).");

        key.Status = status;
        key.StatusNote = status == KeyStatus.Available || string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        _state.State.UpdatedAt = DateTime.UtcNow;
        await _state.WriteStateAsync();

        return MapKeyToInfo(key);
    }

    public Task<List<KeyCheckoutRecord>> GetKeyHistoryAsync(Guid keyId)
    {
        EnsureInitialized();
        if (!_state.State.Keys.TryGetValue(keyId, out var key))
            throw new KeyNotFoundException($"Key {keyId} not found");

        var records = key.CheckoutHistory
            .Concat(key.CurrentCheckout is null ? Enumerable.Empty<KeyCheckoutState>() : new[] { key.CurrentCheckout })
            .OrderByDescending(c => c.CheckedOutAt)
            .Select(c => new KeyCheckoutRecord
            {
                RecipientName = c.RecipientName,
                RecipientPhone = c.RecipientPhone,
                RecipientIdNumber = c.RecipientIdNumber,
                RecipientType = c.RecipientType,
                Purpose = c.Purpose,
                CheckedOutAt = c.CheckedOutAt,
                ExpectedReturn = c.ExpectedReturn,
                ReturnedAt = c.ReturnedAt,
                ReturnCondition = c.ReturnCondition,
                ReturnNotes = c.ReturnNotes
            })
            .ToList();
        return Task.FromResult(records);
    }

    public Task<IEnumerable<KeyInfo>> GetOverdueKeysAsync()
    {
        EnsureInitialized();
        var now = DateTime.UtcNow;
        var overdue = _state.State.Keys.Values
            .Where(k => k.Status == KeyStatus.CheckedOut &&
                       k.CurrentCheckout != null &&
                       k.CurrentCheckout.ExpectedReturn < now)
            .Select(MapKeyToInfo)
            .ToArray();
        return Task.FromResult<IEnumerable<KeyInfo>>(overdue);
    }

    public async Task AddKeyAsync(KeyInfo key)
    {
        EnsureInitialized();
        if (!Enum.IsDefined(key.Type))
            throw new ArgumentException("Unknown key type.", nameof(key));

        var identifier = key.Identifier?.Trim();
        if (string.IsNullOrEmpty(identifier))
            throw new ArgumentException("A key needs an identifier (the label on its tag).", nameof(key));
        if (_state.State.Keys.Values.Any(k => k.Id != key.Id &&
                string.Equals(k.Identifier, identifier, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"There is already a key labelled '{identifier}'.");

        var unitNumber = string.IsNullOrWhiteSpace(key.UnitNumber) ? null : key.UnitNumber.Trim();
        if (unitNumber is not null && !_state.State.Units.ContainsKey(unitNumber))
            throw new ArgumentException($"Unit {unitNumber} does not exist in this building.", nameof(key));

        var state = new KeyState
        {
            Id = key.Id == Guid.Empty ? Guid.NewGuid() : key.Id,
            Type = key.Type,
            UnitNumber = unitNumber,
            Identifier = identifier,
            Status = key.Status == KeyStatus.CheckedOut || !Enum.IsDefined(key.Status) ? KeyStatus.Available : key.Status,
            Description = string.IsNullOrWhiteSpace(key.Description) ? null : key.Description.Trim()
        };

        _state.State.Keys[state.Id] = state;
        _state.State.UpdatedAt = DateTime.UtcNow;
        await _state.WriteStateAsync();
    }

    public Task<IEnumerable<WorkOrderInfo>> GetWorkOrdersAsync(WorkOrderStatus? status = null)
    {
        EnsureInitialized();
        var workOrders = _state.State.WorkOrders.Values
            .Where(w => status == null || w.Status == status)
            .OrderByDescending(w => w.CreatedAt)
            .Select(MapWorkOrderToInfo)
            .ToArray();
        return Task.FromResult<IEnumerable<WorkOrderInfo>>(workOrders);
    }

    public async Task<WorkOrderInfo> CreateWorkOrderAsync(CreateWorkOrderRequest request)
    {
        EnsureInitialized();
        if (string.IsNullOrWhiteSpace(request.Title))
            throw new ArgumentException("Describe the problem in a short title.", nameof(request));
        if (string.IsNullOrWhiteSpace(request.Description) ||
            request.Description.Trim().Length < CreateWorkOrderRequest.MinimumDescriptionLength)
            throw new ArgumentException(
                $"Describe the problem in at least {CreateWorkOrderRequest.MinimumDescriptionLength} characters.", nameof(request));
        if (!Enum.IsDefined(request.Category))
            throw new ArgumentException("Unknown category.", nameof(request));
        if (!Enum.IsDefined(request.Priority))
            throw new ArgumentException("Unknown priority.", nameof(request));

        var unitNumber = string.IsNullOrWhiteSpace(request.UnitNumber) ? null : request.UnitNumber.Trim();
        if (unitNumber is not null && !_state.State.Units.ContainsKey(unitNumber))
            throw new ArgumentException($"Unit {unitNumber} does not exist in this building.", nameof(request));

        var now = DateTime.UtcNow;
        if (_state.State.WorkOrderYear != now.Year)
        {
            _state.State.WorkOrderYear = now.Year;
            _state.State.WorkOrderSequence = 0;
        }
        _state.State.WorkOrderSequence++;

        var isEmergency = request.IsEmergency || request.Priority == Priority.Emergency;
        var workOrder = new WorkOrderState
        {
            Id = Guid.NewGuid(),
            ReferenceNumber = $"WO-{now.Year}-{_state.State.WorkOrderSequence:D4}",
            Title = request.Title.Trim(),
            Description = request.Description?.Trim() ?? string.Empty,
            Category = request.Category,
            Priority = isEmergency ? Priority.Emergency : request.Priority,
            Status = WorkOrderStatus.New,
            UnitNumber = unitNumber,
            ReportedByResidentId = request.ReportedByResidentId,
            ReportedByName = request.ReportedByName,
            IsEmergency = isEmergency,
            EmergencyDeadline = isEmergency ? now.AddHours(48) : null,
            CreatedAt = now
        };

        _state.State.WorkOrders[workOrder.Id] = workOrder;
        _state.State.UpdatedAt = now;
        await _state.WriteStateAsync();

        return MapWorkOrderToInfo(workOrder);
    }

    public async Task<WorkOrderInfo> UpdateWorkOrderStatusAsync(
        Guid workOrderId, WorkOrderStatus status, string? notes, string? authorName = null)
    {
        EnsureInitialized();
        if (!_state.State.WorkOrders.TryGetValue(workOrderId, out var workOrder))
            throw new KeyNotFoundException($"Work order {workOrderId} not found");

        if (!Enum.IsDefined(status))
            throw new ArgumentException("Unknown work order status.", nameof(status));

        if (workOrder.Status is WorkOrderStatus.Completed or WorkOrderStatus.Cancelled)
            throw new InvalidOperationException(
                $"Work order {workOrder.ReferenceNumber} is already {workOrder.Status} and can no longer be changed");

        var text = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        var statusChanged = workOrder.Status != status;
        if (!statusChanged && text is null)
            return MapWorkOrderToInfo(workOrder);

        var now = DateTime.UtcNow;
        workOrder.Status = status;
        if (status == WorkOrderStatus.Completed)
            workOrder.CompletedAt = now;

        workOrder.Notes.Add(new WorkOrderNoteState
        {
            At = now,
            AuthorName = authorName,
            Status = statusChanged ? status : null,
            Text = text
        });

        _state.State.UpdatedAt = now;
        await _state.WriteStateAsync();

        return MapWorkOrderToInfo(workOrder);
    }

    public async Task<WorkOrderInfo> UpdateWorkOrderDetailsAsync(
        Guid workOrderId, UpdateWorkOrderDetailsRequest request, string? authorName = null)
    {
        EnsureInitialized();
        if (!_state.State.WorkOrders.TryGetValue(workOrderId, out var workOrder))
            throw new KeyNotFoundException($"Work order {workOrderId} not found");

        if (workOrder.Status is WorkOrderStatus.Completed or WorkOrderStatus.Cancelled)
            throw new InvalidOperationException(
                $"Work order {workOrder.ReferenceNumber} is already {workOrder.Status} and can no longer be changed");

        if (request.EstimatedCost is < 0)
            throw new ArgumentException("Estimated cost cannot be negative.", nameof(request));
        if (request.ActualCost is < 0)
            throw new ArgumentException("Actual cost cannot be negative.", nameof(request));

        var now = DateTime.UtcNow;
        var changes = new List<string>();

        var assigned = string.IsNullOrWhiteSpace(request.AssignedToName) ? null : request.AssignedToName.Trim();
        if (!string.Equals(workOrder.AssignedToName, assigned, StringComparison.Ordinal))
        {
            workOrder.AssignedToName = assigned;
            changes.Add(assigned is null ? "Unassigned" : $"Assigned to {assigned}");
        }

        if (workOrder.EstimatedCost != request.EstimatedCost)
        {
            workOrder.EstimatedCost = request.EstimatedCost;
            if (request.EstimatedCost is { } est)
                changes.Add($"Estimated cost: {est:N2} RSD");
        }

        if (workOrder.ActualCost != request.ActualCost)
        {
            workOrder.ActualCost = request.ActualCost;
            if (request.ActualCost is { } act)
                changes.Add($"Actual cost: {act:N2} RSD");
        }

        if (request.EscalateToEmergency && !workOrder.IsEmergency)
        {
            workOrder.IsEmergency = true;
            workOrder.Priority = Priority.Emergency;
            workOrder.EmergencyDeadline = now.AddHours(48);
            changes.Add("Escalated to emergency (48-hour deadline started)");
        }

        var noteText = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        if (changes.Count == 0 && noteText is null)
            return MapWorkOrderToInfo(workOrder);

        var combined = noteText is null
            ? string.Join("; ", changes)
            : changes.Count == 0 ? noteText : $"{string.Join("; ", changes)}. {noteText}";

        workOrder.Notes.Add(new WorkOrderNoteState
        {
            At = now,
            AuthorName = authorName,
            Text = combined
        });

        _state.State.UpdatedAt = now;
        await _state.WriteStateAsync();

        return MapWorkOrderToInfo(workOrder);
    }

    public async Task<AnnouncementInfo> CreateAnnouncementAsync(AnnouncementInfo announcement)
    {
        EnsureInitialized();
        if (string.IsNullOrWhiteSpace(announcement.Title))
            throw new ArgumentException("An announcement needs a title.", nameof(announcement));
        if (string.IsNullOrWhiteSpace(announcement.Content))
            throw new ArgumentException("An announcement needs a message.", nameof(announcement));
        if (!Enum.IsDefined(announcement.Type))
            throw new ArgumentException("Unknown announcement type.", nameof(announcement));

        var now = DateTime.UtcNow;

        var scheduledFor = announcement.ScheduledFor is { } requestedStart
            ? UtcDateTime.Normalize(requestedStart)
            : (DateTime?)null;
        if (scheduledFor is { } start && start < now.AddMinutes(-1))
            throw new ArgumentException("The scheduled time is in the past.", nameof(announcement));
        var publishedAt = scheduledFor is { } at && at > now ? at : now;
        var expiresAt = announcement.ExpiresAt is { } requestedExpiry
            ? UtcDateTime.Normalize(requestedExpiry)
            : (DateTime?)null;
        if (expiresAt is { } expiry && expiry <= publishedAt)
            throw new ArgumentException("The announcement must expire after it is published.", nameof(announcement));

        var staleKeys = _state.State.Announcements
            .Where(kv => kv.Value.CreatedAt < now.AddYears(-1) && !kv.Value.IsPinned)
            .Select(kv => kv.Key)
            .ToList();
        foreach (var key in staleKeys)
        {
            _state.State.Announcements.Remove(key);
        }

        var state = new AnnouncementState
        {
            Id = announcement.Id,
            Title = announcement.Title.Trim(),
            Content = announcement.Content.Trim(),
            Type = announcement.Type,
            CreatedAt = announcement.CreatedAt == default ? now : announcement.CreatedAt,
            ScheduledFor = scheduledFor,
            SentAt = scheduledFor is null || scheduledFor <= now ? now : null,
            CreatedBy = announcement.CreatedBy,
            CreatedByName = announcement.CreatedByName,
            IsPinned = announcement.IsPinned,
            ExpiresAt = expiresAt
        };

        _state.State.Announcements[state.Id] = state;
        _state.State.UpdatedAt = now;
        await _state.WriteStateAsync();
        return MapAnnouncement(state);
    }

    public Task<IEnumerable<AnnouncementInfo>> GetAnnouncementsAsync(int limit = 20)
    {
        EnsureInitialized();
        var now = DateTime.UtcNow;
        var announcements = _state.State.Announcements.Values
            .Where(a => (a.ExpiresAt == null || a.ExpiresAt > now) &&
                       (a.ScheduledFor == null || a.ScheduledFor <= now))
            .OrderByDescending(a => a.IsPinned)
            .ThenByDescending(a => a.ScheduledFor ?? a.CreatedAt)
            .Take(limit)
            .Select(MapAnnouncement)
            .ToArray();
        return Task.FromResult<IEnumerable<AnnouncementInfo>>(announcements);
    }

    public Task<IEnumerable<AnnouncementInfo>> GetAnnouncementHistoryAsync()
    {
        EnsureInitialized();
        var announcements = _state.State.Announcements.Values
            .OrderByDescending(a => a.ScheduledFor ?? a.CreatedAt)
            .Select(MapAnnouncement)
            .ToArray();
        return Task.FromResult<IEnumerable<AnnouncementInfo>>(announcements);
    }

    public async Task SetAnnouncementPinnedAsync(Guid announcementId, bool pinned)
    {
        EnsureInitialized();
        var announcement = FindAnnouncement(announcementId);
        if (announcement.IsPinned == pinned)
            return;

        announcement.IsPinned = pinned;
        _state.State.UpdatedAt = DateTime.UtcNow;
        await _state.WriteStateAsync();
    }

    public async Task ArchiveAnnouncementAsync(Guid announcementId)
    {
        EnsureInitialized();
        var announcement = FindAnnouncement(announcementId);
        var now = DateTime.UtcNow;
        if (announcement.ExpiresAt is { } expiresAt && expiresAt <= now)
            return;

        announcement.ExpiresAt = now;
        announcement.IsPinned = false;
        _state.State.UpdatedAt = now;
        await _state.WriteStateAsync();
    }

    public async Task<List<AnnouncementInfo>> PublishDueAnnouncementsAsync()
    {
        EnsureInitialized();
        var now = DateTime.UtcNow;
        var due = _state.State.Announcements.Values
            .Where(a => a.ScheduledFor is { } scheduledFor && scheduledFor <= now && a.SentAt is null)
            .OrderBy(a => a.ScheduledFor)
            .ToList();
        if (due.Count == 0)
            return new List<AnnouncementInfo>();

        foreach (var announcement in due)
            announcement.SentAt = now;
        _state.State.UpdatedAt = now;
        await _state.WriteStateAsync();

        return due
            .Where(a => a.ExpiresAt is not { } expiresAt || expiresAt > now)
            .Select(MapAnnouncement)
            .ToList();
    }

    private AnnouncementState FindAnnouncement(Guid announcementId) =>
        _state.State.Announcements.TryGetValue(announcementId, out var announcement)
            ? announcement
            : throw new KeyNotFoundException($"Announcement '{announcementId}' not found");

    public Task<IEnumerable<DocumentInfo>> GetDocumentsAsync()
    {
        EnsureInitialized();
        var documents = _state.State.Documents.Values
            .OrderByDescending(d => d.UploadedAt)
            .Select(MapDocument)
            .ToArray();
        return Task.FromResult<IEnumerable<DocumentInfo>>(documents);
    }

    public Task<DocumentInfo> GetDocumentAsync(Guid documentId)
    {
        EnsureInitialized();
        return Task.FromResult(MapDocument(FindDocument(documentId)));
    }

    public async Task AddDocumentAsync(DocumentInfo document)
    {
        EnsureInitialized();
        if (string.IsNullOrWhiteSpace(document.FileName))
            throw new ArgumentException("The document needs a file name.", nameof(document));
        if (document.FileName.Trim().Length > 200)
            throw new ArgumentException("The file name is too long (200 characters at most).", nameof(document));
        if (string.IsNullOrWhiteSpace(document.ContentType))
            throw new ArgumentException("The document needs a content type.", nameof(document));
        if (document.Description?.Length > 500)
            throw new ArgumentException("The description is too long (500 characters at most).", nameof(document));
        if (!Enum.IsDefined(document.Folder) || !Enum.IsDefined(document.AccessLevel))
            throw new ArgumentException("Unknown document folder or access level.", nameof(document));
        if (document.SizeBytes <= 0)
            throw new ArgumentException("The document is empty.", nameof(document));
        if (document.SizeBytes > BuildingDocumentLimits.MaxDocumentSizeBytes)
            throw new ArgumentException($"A document may be at most {BuildingDocumentLimits.MaxDocumentSizeBytes / (1024 * 1024)} MB.", nameof(document));

        var used = _state.State.Documents.Values.Sum(d => d.SizeBytes);
        if (used + document.SizeBytes > BuildingDocumentLimits.BuildingQuotaBytes)
            throw new InvalidOperationException(
                $"The building's document storage is full ({BuildingDocumentLimits.BuildingQuotaBytes / (1024L * 1024 * 1024)} GB); delete some documents first.");

        _state.State.Documents[document.Id] = new DocumentState
        {
            Id = document.Id,
            FileName = document.FileName.Trim(),
            ContentType = document.ContentType.Trim(),
            SizeBytes = document.SizeBytes,
            Folder = document.Folder,
            AccessLevel = document.AccessLevel,
            Description = string.IsNullOrWhiteSpace(document.Description) ? null : document.Description.Trim(),
            UploadedBy = document.UploadedBy,
            UploadedByName = document.UploadedByName,
            UploadedAt = document.UploadedAt == default ? DateTime.UtcNow : document.UploadedAt
        };
        _state.State.UpdatedAt = DateTime.UtcNow;
        await _state.WriteStateAsync();
    }

    public async Task<DocumentInfo> RemoveDocumentAsync(Guid documentId)
    {
        EnsureInitialized();
        var document = FindDocument(documentId);
        _state.State.Documents.Remove(documentId);
        _state.State.UpdatedAt = DateTime.UtcNow;
        await _state.WriteStateAsync();
        return MapDocument(document);
    }

    private DocumentState FindDocument(Guid documentId) =>
        _state.State.Documents.TryGetValue(documentId, out var document)
            ? document
            : throw new KeyNotFoundException($"Document '{documentId}' not found");

    public Task<List<DeadlineInfo>> GetDeadlinesAsync()
    {
        EnsureInitialized();
        var now = DateTime.UtcNow;
        var deadlines = _state.State.Deadlines.Values
            .OrderBy(d => d.CompletedAt is null ? 0 : 1)
            .ThenBy(d => d.CompletedAt is null ? d.DueAt : DateTime.MaxValue)
            .ThenByDescending(d => d.CompletedAt)
            .Select(MapDeadline)
            .ToList();
        return Task.FromResult(deadlines);
    }

    public async Task AddDeadlineAsync(DeadlineInfo deadline)
    {
        EnsureInitialized();
        if (string.IsNullOrWhiteSpace(deadline.Title))
            throw new ArgumentException("The deadline needs a title.", nameof(deadline));
        if (deadline.DueAtUtc < new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc))
            throw new ArgumentException("The deadline needs a valid due date.", nameof(deadline));

        var id = deadline.Id == Guid.Empty ? Guid.NewGuid() : deadline.Id;
        _state.State.Deadlines[id] = new DeadlineState
        {
            Id = id,
            Title = deadline.Title.Trim(),
            Description = string.IsNullOrWhiteSpace(deadline.Description) ? null : deadline.Description.Trim(),
            LegalBasis = string.IsNullOrWhiteSpace(deadline.LegalBasis) ? null : deadline.LegalBasis.Trim(),
            DueAt = UtcDateTime.Normalize(deadline.DueAtUtc),
            IsCustom = deadline.IsCustom,
            CreatedBy = deadline.CreatedBy,
            CreatedByName = deadline.CreatedByName,
            CreatedAt = deadline.CreatedAt == default ? DateTime.UtcNow : deadline.CreatedAt
        };
        _state.State.UpdatedAt = DateTime.UtcNow;
        await _state.WriteStateAsync();
    }

    public async Task CompleteDeadlineAsync(Guid deadlineId, DateTime completedAtUtc)
    {
        EnsureInitialized();
        var deadline = FindDeadline(deadlineId);
        if (deadline.CompletedAt is not null)
            return;

        deadline.CompletedAt = completedAtUtc == default ? DateTime.UtcNow : completedAtUtc;
        _state.State.UpdatedAt = DateTime.UtcNow;
        await _state.WriteStateAsync();
    }

    public async Task<DeadlineInfo> RemoveDeadlineAsync(Guid deadlineId)
    {
        EnsureInitialized();
        var deadline = FindDeadline(deadlineId);
        _state.State.Deadlines.Remove(deadlineId);
        _state.State.UpdatedAt = DateTime.UtcNow;
        await _state.WriteStateAsync();
        return MapDeadline(deadline);
    }

    private DeadlineState FindDeadline(Guid deadlineId) =>
        _state.State.Deadlines.TryGetValue(deadlineId, out var deadline)
            ? deadline
            : throw new KeyNotFoundException($"Deadline '{deadlineId}' not found");

    private static DeadlineInfo MapDeadline(DeadlineState d) => new()
    {
        Id = d.Id,
        Title = d.Title,
        Description = d.Description,
        LegalBasis = d.LegalBasis,
        DueAtUtc = d.DueAt,
        IsCustom = d.IsCustom,
        CompletedAtUtc = d.CompletedAt,
        CreatedBy = d.CreatedBy,
        CreatedByName = d.CreatedByName,
        CreatedAt = d.CreatedAt
    };

    private static DocumentInfo MapDocument(DocumentState d) => new()
    {
        Id = d.Id,
        FileName = d.FileName,
        ContentType = d.ContentType,
        SizeBytes = d.SizeBytes,
        Folder = d.Folder,
        AccessLevel = d.AccessLevel,
        Description = d.Description,
        UploadedBy = d.UploadedBy,
        UploadedByName = d.UploadedByName,
        UploadedAt = d.UploadedAt
    };

    private static AnnouncementInfo MapAnnouncement(AnnouncementState a) => new()
    {
        Id = a.Id,
        Title = a.Title,
        Content = a.Content,
        Type = a.Type,
        CreatedAt = a.CreatedAt,
        ScheduledFor = a.ScheduledFor,
        SentAt = a.SentAt,
        CreatedBy = a.CreatedBy,
        CreatedByName = a.CreatedByName,
        IsPinned = a.IsPinned,
        ExpiresAt = a.ExpiresAt
    };

    public Task<FinancialSummary> GetFinancialSummaryAsync(DateTime? from = null, DateTime? to = null)
    {
        EnsureInitialized();
        return SummarizeFinanceAsync(from, to);
    }

    private async Task<FinancialSummary> SummarizeFinanceAsync(DateTime? from, DateTime? to)
    {
        var now = DateTime.UtcNow;
        var currentMonth = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var startDate = from is { } requestedStart ? UtcDateTime.Normalize(requestedStart) : currentMonth.AddMonths(-11);
        var endDate = to is { } requestedEnd ? UtcDateTime.Normalize(requestedEnd) : now;

        var months = EnumerateMonths(startDate, endDate).ToList();
        if (months.Count == 0 || months.Count > MaxSummaryMonths)
            throw new ArgumentException($"Choose a period of at least one and at most {MaxSummaryMonths} months.", nameof(from));

        decimal totalIncome = 0, totalExpenses = 0, expectedDues = 0, collectedDues = 0;
        MonthlyTotals? currentMonthTotals = null;

        foreach (var month in months)
        {
            var totals = await GetFinanceGrain(month).GetMonthlyTotalsAsync();
            totalIncome += totals.TotalIncome;
            totalExpenses += totals.TotalExpenses;

            var fee = FeeInForce(month);
            foreach (var unit in _state.State.Units.Values)
            {
                var expected = ExpectedFee(unit, fee);
                expectedDues += expected;
                totals.PaidAmountsByUnit.TryGetValue(unit.Number, out var paid);
                collectedDues += Math.Min(expected, paid);
            }

            if (month == currentMonth)
            {
                currentMonthTotals = totals;
            }
        }

        currentMonthTotals ??= await GetFinanceGrain(currentMonth).GetMonthlyTotalsAsync();

        return new FinancialSummary
        {
            TotalIncome = totalIncome,
            TotalExpenses = totalExpenses,
            Balance = totalIncome - totalExpenses,
            CollectionRate = expectedDues > 0 ? Math.Clamp(collectedDues / expectedDues * 100, 0, 100) : 0,
            OutstandingReceivables = CalculateOutstandingReceivables(currentMonthTotals)
        };
    }

    private decimal CalculateOutstandingReceivables(MonthlyTotals currentMonth)
    {
        var now = DateTime.UtcNow;
        var fee = FeeInForce(new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc));

        decimal outstanding = 0;
        foreach (var unit in _state.State.Units.Values)
        {
            currentMonth.PaidAmountsByUnit.TryGetValue(unit.Number, out var paid);
            outstanding += Math.Max(0, ExpectedFee(unit, fee) - paid);
        }

        return outstanding;
    }

    private FeeStructureState? FeeInForce(DateTime monthStart)
    {
        var monthEnd = monthStart.AddMonths(1);
        return _state.State.FeeStructures
            .Where(f => f.EffectiveFrom < monthEnd)
            .OrderByDescending(f => f.EffectiveFrom)
            .FirstOrDefault();
    }

    private static decimal ExpectedFee(UnitState unit, FeeStructureState? fee) =>
        fee is null ? 0m : (fee.FixedAmount ?? 0m) + fee.AmountPerM2 * unit.AreaM2;

    private static DateTime MonthStart(int year, int month)
    {
        if (month is < 1 or > 12 || year is < 2000 or > 2200)
            throw new ArgumentException($"'{year}-{month}' is not a valid month.", nameof(month));
        return new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc);
    }

    public async Task<MonthPaymentStatus> GetPaymentStatusAsync(int year, int month)
    {
        EnsureInitialized();
        var period = MonthStart(year, month);
        var previous = period.AddMonths(-1);
        var paidThisMonth = (await GetFinanceGrain(period).GetMonthlyTotalsAsync()).PaidAmountsByUnit;
        var paidLastMonth = (await GetFinanceGrain(previous).GetMonthlyTotalsAsync()).PaidAmountsByUnit;
        var fee = FeeInForce(period);
        var previousFee = FeeInForce(previous);

        var units = _state.State.Units.Values
            .OrderBy(u => u.Number.Length).ThenBy(u => u.Number)
            .Select(unit =>
            {
                var expected = ExpectedFee(unit, fee);
                paidThisMonth.TryGetValue(unit.Number, out var paid);
                paidLastMonth.TryGetValue(unit.Number, out var paidBefore);

                var standing = expected <= 0 ? PaymentStanding.NoFee
                    : paid >= expected ? PaymentStanding.Paid
                    : paidBefore >= ExpectedFee(unit, previousFee) ? PaymentStanding.OneMonthBehind
                    : PaymentStanding.TwoOrMoreMonthsBehind;

                return new UnitPaymentStatus
                {
                    UnitNumber = unit.Number,
                    AreaM2 = unit.AreaM2,
                    Expected = expected,
                    Paid = paid,
                    Standing = standing
                };
            })
            .ToList();

        return new MonthPaymentStatus { Year = year, Month = month, FeeName = fee?.Name, Units = units };
    }

    public Task<MonthLedger> GetFinanceLedgerAsync(int year, int month)
    {
        EnsureInitialized();
        return GetFinanceGrain(MonthStart(year, month)).GetLedgerAsync();
    }

    public async Task<List<PaymentInfo>> GetUnitPaymentHistoryAsync(string unitNumber, int months = 12)
    {
        EnsureInitialized();
        months = Math.Clamp(months, 1, 60);
        var now = DateTime.UtcNow;
        var month = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);

        var payments = new List<PaymentInfo>();
        for (var i = 0; i < months; i++, month = month.AddMonths(-1))
        {
            var ledger = await GetFinanceGrain(month).GetLedgerAsync();
            payments.AddRange(ledger.Payments.Where(p => p.UnitNumber == unitNumber));
        }

        return payments.OrderByDescending(p => p.PaymentDate).ToList();
    }

    public async Task RecordPaymentAsync(PaymentInfo payment)
    {
        EnsureInitialized();

        await GetFinanceGrain(payment.PaymentDate).RecordPaymentAsync(payment);

        var billingPeriod = FinanceGrain.BillingPeriodOf(payment);
        if (billingPeriod != new DateTime(payment.PaymentDate.Year, payment.PaymentDate.Month, 1))
        {
            await GetFinanceGrain(billingPeriod).RecordPeriodPaymentAsync(payment);
        }
    }

    public Task RecordExpenseAsync(ExpenseInfo expense)
    {
        EnsureInitialized();
        return GetFinanceGrain(expense.ExpenseDate).RecordExpenseAsync(expense);
    }

    private IFinanceGrain GetFinanceGrain(DateTime date) =>
        GrainFactory.GetGrain<IFinanceGrain>($"{this.GetPrimaryKeyString()}|{date:yyyy-MM}");

    private const int MaxSummaryMonths = 120;

    private static IEnumerable<DateTime> EnumerateMonths(DateTime start, DateTime end)
    {
        var current = new DateTime(start.Year, start.Month, 1);
        var last = new DateTime(end.Year, end.Month, 1);
        var guard = 0;
        while (current <= last && guard++ < 1200)
        {
            yield return current;
            current = current.AddMonths(1);
        }
    }

    public async Task SetFeeStructureAsync(FeeStructureInfo fee)
    {
        EnsureInitialized();
        if (string.IsNullOrWhiteSpace(fee.Name))
            throw new ArgumentException("Fee name is required", nameof(fee));

        if (fee.AmountPerM2 < 0)
            throw new ArgumentException("Amount per m² cannot be negative", nameof(fee));

        if (fee.FixedAmount < 0)
            throw new ArgumentException("Fixed amount cannot be negative", nameof(fee));

        var now = DateTime.UtcNow;
        var effectiveFrom = fee.EffectiveFrom == default
            ? now
            : DateTime.SpecifyKind(fee.EffectiveFrom, DateTimeKind.Utc);
        if (effectiveFrom.Year < 2000)
            throw new ArgumentException("The fee's start date is not valid.", nameof(fee));

        _state.State.FeeStructures.RemoveAll(f => f.EffectiveFrom == effectiveFrom);
        _state.State.FeeStructures.Add(new FeeStructureState
        {
            Name = fee.Name.Trim(),
            AmountPerM2 = fee.AmountPerM2,
            FixedAmount = fee.FixedAmount,
            EffectiveFrom = effectiveFrom
        });

        var current = _state.State.FeeStructures
            .Where(f => f.EffectiveFrom <= now)
            .OrderByDescending(f => f.EffectiveFrom)
            .FirstOrDefault();
        foreach (var existing in _state.State.FeeStructures)
        {
            existing.IsActive = ReferenceEquals(existing, current);
        }

        _state.State.UpdatedAt = now;
        await _state.WriteStateAsync();
    }

    public Task<List<FeeStructureInfo>> GetFeeStructuresAsync()
    {
        EnsureInitialized();
        var fees = _state.State.FeeStructures
            .OrderByDescending(f => f.EffectiveFrom)
            .Select(f => new FeeStructureInfo
            {
                Name = f.Name,
                AmountPerM2 = f.AmountPerM2,
                FixedAmount = f.FixedAmount,
                EffectiveFrom = f.EffectiveFrom
            })
            .ToList();
        return Task.FromResult(fees);
    }

    public Task<CommunityRegistrationInfo> GetRegistrationAsync()
    {
        EnsureInitialized();
        var reg = _state.State.Registration;
        if (reg is null)
        {
            return Task.FromResult(new CommunityRegistrationInfo
            {
                Status = CommunityRegistrationStatus.NotStarted,
                LegalName = DefaultCommunityName()
            });
        }

        return Task.FromResult(MapRegistrationToInfo(reg));
    }

    public async Task<CommunityRegistrationInfo> UpdateRegistrationAsync(CommunityRegistrationRequest request)
    {
        EnsureInitialized();
        if (!Enum.IsDefined(request.Status))
            throw new ArgumentException("Unknown registration status.", nameof(request));

        if (request.Status == CommunityRegistrationStatus.Rejected && string.IsNullOrWhiteSpace(request.RejectionReason))
            throw new ArgumentException("Enter the reason why registration was rejected.", nameof(request));

        if (request.Status == CommunityRegistrationStatus.Registered && string.IsNullOrWhiteSpace(request.RegistrationNumber))
            throw new ArgumentException("Enter the registration number (MB) to mark the community registered.", nameof(request));

        var now = DateTime.UtcNow;
        DateTime? assemblyDate = request.FirstAssemblyDateUtc is { } ad ? UtcDateTime.Normalize(ad) : null;
        DateTime? submittedAt = request.SubmittedAtUtc is { } sub ? UtcDateTime.Normalize(sub)
            : request.Status == CommunityRegistrationStatus.Submitted ? _state.State.Registration?.SubmittedAtUtc ?? now : null;
        DateTime? registeredAt = request.RegisteredAtUtc is { } regAt ? UtcDateTime.Normalize(regAt)
            : request.Status == CommunityRegistrationStatus.Registered ? _state.State.Registration?.RegisteredAtUtc ?? now : null;

        var state = new CommunityRegistrationState
        {
            Status = request.Status,
            LegalName = string.IsNullOrWhiteSpace(request.LegalName) ? DefaultCommunityName() : request.LegalName.Trim(),
            ManagerName = string.IsNullOrWhiteSpace(request.ManagerName) ? null : request.ManagerName.Trim(),
            ManagerIdNumber = string.IsNullOrWhiteSpace(request.ManagerIdNumber) ? null : request.ManagerIdNumber.Trim(),
            FirstAssemblyDateUtc = assemblyDate,
            AssemblyDecisionNumber = string.IsNullOrWhiteSpace(request.AssemblyDecisionNumber) ? null : request.AssemblyDecisionNumber.Trim(),
            SubmittedAtUtc = submittedAt,
            RegisteredAtUtc = registeredAt,
            RegistrationNumber = string.IsNullOrWhiteSpace(request.RegistrationNumber) ? null : request.RegistrationNumber.Trim(),
            TaxId = string.IsNullOrWhiteSpace(request.TaxId) ? null : request.TaxId.Trim(),
            BankAccount = string.IsNullOrWhiteSpace(request.BankAccount) ? null : request.BankAccount.Trim(),
            RejectionReason = request.Status == CommunityRegistrationStatus.Rejected
                ? request.RejectionReason?.Trim()
                : null,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            UpdatedAtUtc = now
        };

        _state.State.Registration = state;
        _state.State.UpdatedAt = now;
        await _state.WriteStateAsync();

        return MapRegistrationToInfo(state);
    }

    private string DefaultCommunityName() =>
        $"SZ {_state.State.Street} {_state.State.StreetNumber}".Trim();

    private CommunityRegistrationInfo MapRegistrationToInfo(CommunityRegistrationState reg) => new()
    {
        Status = reg.Status,
        LegalName = string.IsNullOrWhiteSpace(reg.LegalName) ? DefaultCommunityName() : reg.LegalName,
        ManagerName = reg.ManagerName,
        ManagerIdNumber = reg.ManagerIdNumber,
        FirstAssemblyDateUtc = reg.FirstAssemblyDateUtc,
        DeadlineAtUtc = reg.FirstAssemblyDateUtc?.AddDays(15),
        AssemblyDecisionNumber = reg.AssemblyDecisionNumber,
        SubmittedAtUtc = reg.SubmittedAtUtc,
        RegisteredAtUtc = reg.RegisteredAtUtc,
        RegistrationNumber = reg.RegistrationNumber,
        TaxId = reg.TaxId,
        BankAccount = reg.BankAccount,
        RejectionReason = reg.RejectionReason,
        Notes = reg.Notes,
        UpdatedAtUtc = reg.UpdatedAtUtc
    };

    public Task<List<ServiceProviderInfo>> GetServiceProvidersAsync(bool includeInactive = false)
    {
        EnsureInitialized();
        var list = _state.State.ServiceProviders.Values
            .Where(p => includeInactive || p.IsActive)
            .OrderByDescending(p => p.IsActive)
            .ThenByDescending(p => p.Flag == ServiceProviderFlag.Preferred)
            .ThenBy(p => p.Flag == ServiceProviderFlag.Avoid)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(MapProviderToInfo)
            .ToList();
        return Task.FromResult(list);
    }

    public async Task<ServiceProviderInfo> AddServiceProviderAsync(ServiceProviderRequest request)
    {
        EnsureInitialized();
        var state = new ServiceProviderState
        {
            Id = Guid.NewGuid(),
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        ApplyServiceProvider(state, request);
        _state.State.ServiceProviders[state.Id] = state;
        _state.State.UpdatedAt = DateTime.UtcNow;
        await _state.WriteStateAsync();
        return MapProviderToInfo(state);
    }

    public async Task<ServiceProviderInfo> UpdateServiceProviderAsync(Guid providerId, ServiceProviderRequest request)
    {
        EnsureInitialized();
        if (!_state.State.ServiceProviders.TryGetValue(providerId, out var state) || !state.IsActive)
            throw new KeyNotFoundException($"Service provider {providerId} not found");

        ApplyServiceProvider(state, request);
        _state.State.UpdatedAt = DateTime.UtcNow;
        await _state.WriteStateAsync();
        return MapProviderToInfo(state);
    }

    public async Task RemoveServiceProviderAsync(Guid providerId)
    {
        EnsureInitialized();
        if (!_state.State.ServiceProviders.TryGetValue(providerId, out var state))
            throw new KeyNotFoundException($"Service provider {providerId} not found");

        if (state.IsActive)
        {
            state.IsActive = false;
            _state.State.UpdatedAt = DateTime.UtcNow;
            await _state.WriteStateAsync();
        }
    }

    private void ApplyServiceProvider(ServiceProviderState state, ServiceProviderRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            throw new ArgumentException("Provider name is required.", nameof(request));
        if (request.Rating is < 1 or > 5)
            throw new ArgumentException("Rating must be between 1 and 5.", nameof(request));
        if (!Enum.IsDefined(request.Flag))
            throw new ArgumentException("Unknown provider flag.", nameof(request));

        var categories = (request.Categories ?? new List<WorkOrderCategory>()).Distinct().ToList();
        if (categories.Any(c => !Enum.IsDefined(c)))
            throw new ArgumentException("Unknown service category.", nameof(request));

        var name = request.Name.Trim();
        if (_state.State.ServiceProviders.Values.Any(p =>
                p.IsActive && p.Id != state.Id && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException($"A service provider named '{name}' already exists.");

        state.Name = name;
        state.ContactPerson = string.IsNullOrWhiteSpace(request.ContactPerson) ? null : request.ContactPerson.Trim();
        state.Categories = categories;
        state.Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim();
        state.Email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim();
        state.Address = string.IsNullOrWhiteSpace(request.Address) ? null : request.Address.Trim();
        state.TaxId = string.IsNullOrWhiteSpace(request.TaxId) ? null : request.TaxId.Trim();
        state.HasInsurance = request.HasInsurance;
        state.InsuranceExpiresAtUtc = request.HasInsurance && request.InsuranceExpiresAtUtc is { } exp
            ? UtcDateTime.Normalize(exp)
            : null;
        state.Rating = request.Rating;
        state.Flag = request.Flag;
        state.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
    }

    private ServiceProviderInfo MapProviderToInfo(ServiceProviderState p)
    {
        var matchingOrders = _state.State.WorkOrders.Values
            .Where(w => !string.IsNullOrWhiteSpace(w.AssignedToName) &&
                        string.Equals(w.AssignedToName.Trim(), p.Name, StringComparison.OrdinalIgnoreCase))
            .ToList();

        return new ServiceProviderInfo
        {
            Id = p.Id,
            Name = p.Name,
            ContactPerson = p.ContactPerson,
            Categories = p.Categories.ToList(),
            Phone = p.Phone,
            Email = p.Email,
            Address = p.Address,
            TaxId = p.TaxId,
            HasInsurance = p.HasInsurance,
            InsuranceExpiresAtUtc = p.InsuranceExpiresAtUtc,
            Rating = p.Rating,
            Flag = p.Flag,
            Notes = p.Notes,
            IsActive = p.IsActive,
            WorkOrderCount = matchingOrders.Count,
            TotalWorkOrderSpend = matchingOrders.Sum(w => w.ActualCost ?? 0m)
        };
    }

    public Task<List<ReservationInfo>> GetReservationsAsync(DateTime? fromUtc = null)
    {
        EnsureInitialized();
        var cutoff = fromUtc is { } f ? UtcDateTime.Normalize(f) : (DateTime?)null;
        var list = _state.State.Reservations.Values
            .Where(r => cutoff is null || r.EndUtc >= cutoff.Value)
            .OrderBy(r => r.StartUtc)
            .Select(MapReservationToInfo)
            .ToList();
        return Task.FromResult(list);
    }

    public async Task<ReservationInfo> CreateReservationAsync(
        CreateReservationRequest request,
        string requestedByEmail,
        string? requestedByName,
        string? unitNumber,
        bool autoApprove = false)
    {
        EnsureInitialized();
        if (string.IsNullOrWhiteSpace(request.AreaName))
            throw new ArgumentException("Choose a common area to reserve.", nameof(request));
        if (string.IsNullOrWhiteSpace(request.Purpose))
            throw new ArgumentException("Enter the purpose of the reservation.", nameof(request));

        var now = DateTime.UtcNow;
        var start = UtcDateTime.Normalize(request.StartUtc);
        var end = UtcDateTime.Normalize(request.EndUtc);

        if (start < now.AddMinutes(-5))
            throw new ArgumentException("Reservation start time must be in the future.", nameof(request));
        if (end <= start)
            throw new ArgumentException("Reservation end time must be after the start time.", nameof(request));
        if (end - start > TimeSpan.FromHours(24))
            throw new ArgumentException("A reservation cannot exceed 24 hours.", nameof(request));
        if (request.ExpectedGuests is < 1 or > 200)
            throw new ArgumentException("Expected guests must be between 1 and 200.", nameof(request));

        var area = request.AreaName.Trim();
        var conflict = _state.State.Reservations.Values.Any(r =>
            r.Status is ReservationStatus.Pending or ReservationStatus.Approved
            && string.Equals(r.AreaName, area, StringComparison.OrdinalIgnoreCase)
            && r.StartUtc < end && r.EndUtc > start);
        if (conflict)
            throw new InvalidOperationException($"{area} is already reserved during that time slot.");

        var state = new CommonAreaReservationState
        {
            Id = Guid.NewGuid(),
            AreaName = area,
            StartUtc = start,
            EndUtc = end,
            Purpose = request.Purpose.Trim(),
            ExpectedGuests = request.ExpectedGuests,
            ContactPhone = string.IsNullOrWhiteSpace(request.ContactPhone) ? null : request.ContactPhone.Trim(),
            RequestedByEmail = requestedByEmail.Trim().ToLowerInvariant(),
            RequestedByName = string.IsNullOrWhiteSpace(requestedByName) ? null : requestedByName.Trim(),
            UnitNumber = string.IsNullOrWhiteSpace(unitNumber) ? null : unitNumber.Trim(),
            Status = autoApprove ? ReservationStatus.Approved : ReservationStatus.Pending,
            DecidedByName = autoApprove ? requestedByName : null,
            DecidedAtUtc = autoApprove ? now : null,
            CreatedAtUtc = now
        };

        _state.State.Reservations[state.Id] = state;
        _state.State.UpdatedAt = now;
        await _state.WriteStateAsync();
        return MapReservationToInfo(state);
    }

    public async Task<ReservationInfo> DecideReservationAsync(
        Guid reservationId, bool approve, string? note, string? decidedByName)
    {
        EnsureInitialized();
        if (!_state.State.Reservations.TryGetValue(reservationId, out var state))
            throw new KeyNotFoundException($"Reservation {reservationId} not found");

        if (state.Status != ReservationStatus.Pending)
            throw new InvalidOperationException($"Reservation is already {state.Status}.");

        var now = DateTime.UtcNow;
        state.Status = approve ? ReservationStatus.Approved : ReservationStatus.Declined;
        state.DecisionNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        state.DecidedByName = string.IsNullOrWhiteSpace(decidedByName) ? null : decidedByName.Trim();
        state.DecidedAtUtc = now;
        _state.State.UpdatedAt = now;
        await _state.WriteStateAsync();
        return MapReservationToInfo(state);
    }

    public async Task<ReservationInfo> CancelReservationAsync(Guid reservationId, string callerEmail, bool canManage)
    {
        EnsureInitialized();
        if (!_state.State.Reservations.TryGetValue(reservationId, out var state))
            throw new KeyNotFoundException($"Reservation {reservationId} not found");

        var isOwner = string.Equals(state.RequestedByEmail, callerEmail.Trim(), StringComparison.OrdinalIgnoreCase);
        if (!canManage && !isOwner)
            throw new InvalidOperationException("You can only cancel your own reservations.");

        if (state.Status is ReservationStatus.Cancelled or ReservationStatus.Declined)
            return MapReservationToInfo(state);

        state.Status = ReservationStatus.Cancelled;
        _state.State.UpdatedAt = DateTime.UtcNow;
        await _state.WriteStateAsync();
        return MapReservationToInfo(state);
    }

    private static ReservationInfo MapReservationToInfo(CommonAreaReservationState r) => new()
    {
        Id = r.Id,
        AreaName = r.AreaName,
        StartUtc = r.StartUtc,
        EndUtc = r.EndUtc,
        Purpose = r.Purpose,
        ExpectedGuests = r.ExpectedGuests,
        ContactPhone = r.ContactPhone,
        RequestedByEmail = r.RequestedByEmail,
        RequestedByName = r.RequestedByName,
        UnitNumber = r.UnitNumber,
        Status = r.Status,
        DecisionNote = r.DecisionNote,
        DecidedByName = r.DecidedByName,
        DecidedAtUtc = r.DecidedAtUtc,
        CreatedAtUtc = r.CreatedAtUtc
    };

    private static KeyInfo MapKeyToInfo(KeyState k) => new()
    {
        Id = k.Id,
        Type = k.Type,
        UnitNumber = k.UnitNumber,
        Identifier = k.Identifier,
        Status = k.Status,
        Description = k.Description,
        StatusNote = k.StatusNote,
        CurrentCheckout = k.CurrentCheckout != null ? new KeyCheckoutInfo
        {
            RecipientName = k.CurrentCheckout.RecipientName,
            RecipientPhone = k.CurrentCheckout.RecipientPhone,
            RecipientIdNumber = k.CurrentCheckout.RecipientIdNumber,
            RecipientType = k.CurrentCheckout.RecipientType,
            Purpose = k.CurrentCheckout.Purpose,
            CheckedOutAt = k.CurrentCheckout.CheckedOutAt,
            ExpectedReturn = k.CurrentCheckout.ExpectedReturn
        } : null
    };

    private static WorkOrderInfo MapWorkOrderToInfo(WorkOrderState w) => new()
    {
        Id = w.Id,
        ReferenceNumber = w.ReferenceNumber,
        Title = w.Title,
        Description = w.Description,
        Category = w.Category,
        Priority = w.Priority,
        Status = w.Status,
        UnitNumber = w.UnitNumber,
        ReportedByResidentId = w.ReportedByResidentId,
        ReportedByName = w.ReportedByName,
        IsEmergency = w.IsEmergency,
        CreatedAt = w.CreatedAt,
        CompletedAt = w.CompletedAt,
        EmergencyDeadline = w.EmergencyDeadline,
        AssignedToName = w.AssignedToName,
        EstimatedCost = w.EstimatedCost,
        ActualCost = w.ActualCost,
        Notes = w.Notes.Select(n => new WorkOrderNoteInfo
        {
            At = n.At,
            AuthorName = n.AuthorName,
            Status = n.Status,
            Text = n.Text
        }).ToList()
    };
}

[GenerateSerializer]
public class BuildingAggregateState
{
    [Id(0)] public string Id { get; set; } = string.Empty;
    [Id(1)] public string Name { get; set; } = string.Empty;
    [Id(2)] public string Street { get; set; } = string.Empty;
    [Id(3)] public string StreetNumber { get; set; } = string.Empty;
    [Id(4)] public string City { get; set; } = string.Empty;
    [Id(5)] public string? PostalCode { get; set; }
    [Id(6)] public int? YearBuilt { get; set; }
    [Id(7)] public int TotalFloors { get; set; }
    [Id(8)] public bool HasElevator { get; set; }
    [Id(9)] public bool HasParking { get; set; }
    [Id(10)] public decimal TotalAreaM2 { get; set; }
    [Id(11)] public DateTime CreatedAt { get; set; }
    [Id(12)] public DateTime UpdatedAt { get; set; }

    [Id(13)] public Dictionary<string, UnitState> Units { get; set; } = new();
    [Id(14)] public Dictionary<Guid, ResidentState> Residents { get; set; } = new();
    [Id(15)] public Dictionary<Guid, KeyState> Keys { get; set; } = new();
    [Id(16)] public Dictionary<Guid, WorkOrderState> WorkOrders { get; set; } = new();
    [Id(17)] public Dictionary<Guid, AnnouncementState> Announcements { get; set; } = new();

    [Id(18)] public Dictionary<Guid, PaymentState> Payments { get; set; } = new();
    [Id(19)] public Dictionary<Guid, ExpenseState> Expenses { get; set; } = new();
    [Id(20)] public List<FeeStructureState> FeeStructures { get; set; } = new();

    [Id(21)] public Dictionary<Guid, DocumentState> Documents { get; set; } = new();
    [Id(22)] public Dictionary<Guid, DeadlineState> Deadlines { get; set; } = new();
    [Id(23)] public CommunityRegistrationState? Registration { get; set; }
    [Id(24)] public Dictionary<Guid, ServiceProviderState> ServiceProviders { get; set; } = new();
    [Id(25)] public Dictionary<Guid, CommonAreaReservationState> Reservations { get; set; } = new();

    [Id(30)] public int WorkOrderYear { get; set; }
    [Id(31)] public int WorkOrderSequence { get; set; }
}
