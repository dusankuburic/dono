using BuildingManager.Core.Enums;
using BuildingManager.Orleans.Interfaces;
using FluentAssertions;
using Orleans;
using Xunit;

namespace BuildingManager.Tests.Orleans;

public class BuildingGrainClusterTests : IClassFixture<ClusterFixture>
{
    private readonly ClusterFixture _fixture;

    public BuildingGrainClusterTests(ClusterFixture fixture)
    {
        _fixture = fixture;
    }

    private IGrainFactory GrainFactory => _fixture.Cluster.GrainFactory;

    private IBuildingGrain GetBuildingGrain() =>
        GrainFactory.GetGrain<IBuildingGrain>($"test-{Guid.NewGuid():N}");

    private static BuildingInfo BuildingInfo(string name = "Test Building") => new()
    {
        Name = name,
        Street = "Nemanjina",
        StreetNumber = "4",
        City = "Beograd",
        TotalFloors = 5,
        TotalAreaM2 = 1200
    };

    private static UnitInfo UnitInfo(string number, decimal areaM2, decimal share) => new()
    {
        Id = Guid.NewGuid(),
        Number = number,
        Floor = 1,
        AreaM2 = areaM2,
        OwnershipShare = share,
        Type = UnitType.Apartment,
        Status = UnitStatus.Vacant
    };

    [Fact]
    public async Task Initialize_Building_Registers_In_Registry_And_Returns_Summary()
    {
        var grain = GetBuildingGrain();
        var key = grain.GetPrimaryKeyString();

        await grain.InitializeAsync(BuildingInfo("Registry Test"));

        var registry = GrainFactory.GetGrain<IBuildingRegistryGrain>("global");
        var all = await registry.GetAllAsync();
        all.Should().Contain(e => e.Id == key && e.Name == "Registry Test");

        var summary = await grain.GetSummaryAsync();
        summary.Id.Should().Be(key);
        summary.Name.Should().Be("Registry Test");
    }

    [Fact]
    public async Task GetSummary_Of_Uninitialized_Building_Throws_KeyNotFound()
    {
        var grain = GetBuildingGrain();

        var act = () => grain.GetSummaryAsync();

        await act.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task ReInitialize_Is_Rejected()
    {
        var grain = GetBuildingGrain();
        await grain.InitializeAsync(BuildingInfo());

        var act = () => grain.InitializeAsync(BuildingInfo("Second attempt"));

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task List_Endpoints_Return_Materialized_Collections()
    {

        var grain = GetBuildingGrain();
        await grain.InitializeAsync(BuildingInfo());
        await grain.AddOrUpdateUnitAsync(UnitInfo("1", 50m, 5m));
        await grain.AddOrUpdateUnitAsync(UnitInfo("2", 60m, 6m));

        var units = await grain.GetAllUnitsAsync();
        units.Should().HaveCount(2);

        var residents = await grain.GetResidentsAsync();
        residents.Should().BeEmpty();

        var keys = await grain.GetAllKeysAsync();
        keys.Should().BeEmpty();
    }

    [Fact]
    public async Task Key_Checkout_Checkin_Roundtrip()
    {
        var grain = GetBuildingGrain();
        await grain.InitializeAsync(BuildingInfo());
        var keyId = Guid.NewGuid();
        await grain.AddKeyAsync(new KeyInfo
        {
            Id = keyId,
            Type = KeyType.EntranceMain,
            Identifier = "K-001",
            Status = KeyStatus.Available
        });

        var checkedOut = await grain.CheckoutKeyAsync(keyId, new KeyCheckoutRequest
        {
            RecipientName = "Petar Petrovic",
            RecipientType = RecipientType.Resident,
            Purpose = "Viewing",
            ExpectedReturn = DateTime.UtcNow.AddDays(1)
        });
        checkedOut.Status.Should().Be(KeyStatus.CheckedOut);
        checkedOut.CurrentCheckout.Should().NotBeNull();

        var doubleCheckout = () => grain.CheckoutKeyAsync(keyId, new KeyCheckoutRequest
        {
            RecipientName = "Other",
            RecipientType = RecipientType.Viewer,
            Purpose = "X",
            ExpectedReturn = DateTime.UtcNow.AddDays(1)
        });
        await doubleCheckout.Should().ThrowAsync<InvalidOperationException>();

        var checkedIn = await grain.CheckinKeyAsync(keyId, "Good", "On time");
        checkedIn.Status.Should().Be(KeyStatus.Available);
        checkedIn.CurrentCheckout.Should().BeNull();
    }

    [Fact]
    public async Task Key_Checkout_Rejects_Past_Expected_Return()
    {
        var grain = GetBuildingGrain();
        await grain.InitializeAsync(BuildingInfo());
        var keyId = Guid.NewGuid();
        await grain.AddKeyAsync(new KeyInfo { Id = keyId, Type = KeyType.Unit, Identifier = "K-2", Status = KeyStatus.Available });

        var act = () => grain.CheckoutKeyAsync(keyId, new KeyCheckoutRequest
        {
            RecipientName = "Ana",
            RecipientType = RecipientType.Resident,
            Purpose = "X",
            ExpectedReturn = DateTime.UtcNow.AddDays(-1)
        });

        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task WorkOrder_Status_Cannot_Be_Changed_After_Completion()
    {
        var grain = GetBuildingGrain();
        await grain.InitializeAsync(BuildingInfo());

        var created = await grain.CreateWorkOrderAsync(new CreateWorkOrderRequest
        {
            Title = "Leak",
            Description = "Water dripping under the sink",
            Category = WorkOrderCategory.Plumbing,
            Priority = Priority.High,
            ReportedByResidentId = Guid.NewGuid()
        });

        var completed = await grain.UpdateWorkOrderStatusAsync(created.Id, WorkOrderStatus.Completed, "done");
        completed.Status.Should().Be(WorkOrderStatus.Completed);

        var act = () => grain.UpdateWorkOrderStatusAsync(created.Id, WorkOrderStatus.InProgress, "reopen");
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task WorkOrder_Description_Must_Have_At_Least_Ten_Characters()
    {
        var grain = GetBuildingGrain();
        await grain.InitializeAsync(BuildingInfo());

        var blank = () => grain.CreateWorkOrderAsync(new CreateWorkOrderRequest
        {
            Title = "Leak",
            Category = WorkOrderCategory.Plumbing,
            Priority = Priority.High
        });
        var tooShort = () => grain.CreateWorkOrderAsync(new CreateWorkOrderRequest
        {
            Title = "Leak",
            Description = "Bathroom",
            Category = WorkOrderCategory.Plumbing,
            Priority = Priority.High
        });

        await blank.Should().ThrowAsync<ArgumentException>().WithMessage("*10 characters*");
        await tooShort.Should().ThrowAsync<ArgumentException>().WithMessage("*10 characters*");

        var created = await grain.CreateWorkOrderAsync(new CreateWorkOrderRequest
        {
            Title = "Leak",
            Description = "  Water in the bathroom ",
            Category = WorkOrderCategory.Plumbing,
            Priority = Priority.High
        });
        created.Description.Should().Be("Water in the bathroom");
    }

    [Fact]
    public async Task Unit_Ownership_Shares_Cannot_Add_Up_To_More_Than_100_Percent()
    {
        var grain = GetBuildingGrain();
        await grain.InitializeAsync(BuildingInfo());
        await grain.AddOrUpdateUnitAsync(UnitInfo("1", 50m, 60m));
        await grain.AddOrUpdateUnitAsync(UnitInfo("2", 50m, 39.99m));

        var newUnitOver = () => grain.AddOrUpdateUnitAsync(UnitInfo("3", 50m, 0.02m));
        var existingUnitOver = () => grain.AddOrUpdateUnitAsync(UnitInfo("2", 50m, 40.01m));

        await newUnitOver.Should().ThrowAsync<ArgumentException>().WithMessage("*100.01%*");
        await existingUnitOver.Should().ThrowAsync<ArgumentException>().WithMessage("*100.01%*");
        (await grain.GetAllUnitsAsync()).Should().HaveCount(2, "a rejected change is not stored");
        (await grain.GetAllUnitsAsync()).Single(u => u.Number == "2").OwnershipShare.Should().Be(39.99m);

        await grain.AddOrUpdateUnitAsync(UnitInfo("3", 50m, 0.01m));
        (await grain.GetAllUnitsAsync()).Sum(u => u.OwnershipShare).Should().Be(100m);
    }

    [Fact]
    public async Task Owner_Shares_Within_A_Unit_Cannot_Exceed_100_Percent()
    {
        var grain = GetBuildingGrain();
        await grain.InitializeAsync(BuildingInfo());
        await grain.AddOrUpdateUnitAsync(UnitInfo("1", 50m, 60m));
        var first = new ResidentInfo
        {
            Id = Guid.NewGuid(), FirstName = "Ana", LastName = "Anic", Role = ResidentRole.Owner,
            UnitNumber = "1", OwnershipShare = 70m
        };
        await grain.AddResidentAsync(first);

        var coOwnerOver = new ResidentInfo
        {
            Id = Guid.NewGuid(), FirstName = "Marko", LastName = "Markovic", Role = ResidentRole.CoOwner,
            UnitNumber = "1", OwnershipShare = 30.01m
        };
        var addCoOwner = () => grain.AddResidentAsync(coOwnerOver);

        await addCoOwner.Should().ThrowAsync<ArgumentException>().WithMessage("*unit 1*");

        await grain.AddResidentAsync(coOwnerOver with { OwnershipShare = 30m });
        var raiseFirst = () => grain.UpdateResidentAsync(first with { OwnershipShare = 70.01m });
        await raiseFirst.Should().ThrowAsync<ArgumentException>().WithMessage("*unit 1*");

        await grain.AddResidentAsync(new ResidentInfo
        {
            Id = Guid.NewGuid(), FirstName = "Pero", LastName = "Peric", Role = ResidentRole.Tenant,
            UnitNumber = "1", OwnershipShare = 50m
        });

        var residents = await grain.GetResidentsAsync();
        residents.Should().HaveCount(3);
        residents.Single(r => r.Role == ResidentRole.Tenant).OwnershipShare.Should().BeNull("only owners hold a share");
    }

    [Fact]
    public async Task Uninitialized_Buildings_Reject_Everything_But_Creation()
    {
        var grain = GetBuildingGrain();

        var addUnit = () => grain.AddOrUpdateUnitAsync(UnitInfo("1", 50m, 100m));
        var addKey = () => grain.AddKeyAsync(new KeyInfo { Type = KeyType.Unit, Identifier = "K", Status = KeyStatus.Available });
        var addDeadline = () => grain.AddDeadlineAsync(new DeadlineInfo { Title = "T", DueAtUtc = DateTime.UtcNow.AddDays(1) });
        var units = () => grain.GetAllUnitsAsync();

        await addUnit.Should().ThrowAsync<KeyNotFoundException>();
        await addKey.Should().ThrowAsync<KeyNotFoundException>();
        await addDeadline.Should().ThrowAsync<KeyNotFoundException>();
        await units.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task Unit_Numbers_Are_Unique_Ignoring_Case()
    {
        var grain = GetBuildingGrain();
        await grain.InitializeAsync(BuildingInfo());
        await grain.AddOrUpdateUnitAsync(UnitInfo("1A", 50m, 100m));

        var sameNumberOtherCase = () => grain.AddOrUpdateUnitAsync(UnitInfo("1a", 50m, 0m));

        await sameNumberOtherCase.Should().ThrowAsync<InvalidOperationException>().WithMessage("*case-insensitively*");
        (await grain.GetAllUnitsAsync()).Should().ContainSingle(u => u.Number == "1A");
    }

    [Fact]
    public async Task Immediate_Announcements_Are_Marked_Sent_So_The_Scheduler_Does_Not_Repeat_Them()
    {
        var grain = GetBuildingGrain();
        await grain.InitializeAsync(BuildingInfo());
        var now = DateTime.UtcNow;

        var immediate = await grain.CreateAnnouncementAsync(new AnnouncementInfo
        {
            Id = Guid.NewGuid(), Title = "Now", Content = "Sent right away", Type = AnnouncementType.General
        });
        var justDue = await grain.CreateAnnouncementAsync(new AnnouncementInfo
        {
            Id = Guid.NewGuid(), Title = "Just due", Content = "Scheduled half a minute ago",
            Type = AnnouncementType.General, ScheduledFor = now.AddSeconds(-30)
        });
        var scheduled = await grain.CreateAnnouncementAsync(new AnnouncementInfo
        {
            Id = Guid.NewGuid(), Title = "Later", Content = "Scheduled for tomorrow",
            Type = AnnouncementType.General, ScheduledFor = now.AddDays(1)
        });

        immediate.SentAt.Should().NotBeNull();
        justDue.SentAt.Should().NotBeNull();
        scheduled.SentAt.Should().BeNull();

        (await grain.PublishDueAnnouncementsAsync()).Should().BeEmpty("nothing is waiting to be published");
    }

    [Fact]
    public async Task FinancialSummary_Covers_Twelve_Months_And_Measures_Collection_Against_Dues()
    {
        var grain = GetBuildingGrain();
        await grain.InitializeAsync(BuildingInfo());
        var now = DateTime.UtcNow;

        await grain.AddOrUpdateUnitAsync(UnitInfo("1", 100m, 60m));
        await grain.AddOrUpdateUnitAsync(UnitInfo("2", 50m, 40m));
        await grain.SetFeeStructureAsync(new FeeStructureInfo
        {
            Name = "Standard", AmountPerM2 = 10m, FixedAmount = 200m, EffectiveFrom = now
        });
        await grain.RecordPaymentAsync(new PaymentInfo
        {
            Id = Guid.NewGuid(), UnitNumber = "1", Amount = 1200m, PaymentDate = now
        });
        await grain.RecordExpenseAsync(new ExpenseInfo
        {
            Id = Guid.NewGuid(), Amount = 500m, ExpenseDate = now.AddMonths(-13),
            Category = ExpenseCategory.Cleaning, Description = "Old cleaning bill"
        });

        var summary = await grain.GetFinancialSummaryAsync();

        summary.TotalIncome.Should().Be(1200m);
        summary.TotalExpenses.Should().Be(0m, "a bill from 13 months ago is outside the last 12 months");
        summary.CollectionRate.Should().BeApproximately(1200m / 1900m * 100, 0.01m);

        var firstOfMonth = new DateTime(now.Year, now.Month, 1);
        var twoMonths = await grain.GetFinancialSummaryAsync(firstOfMonth.AddMonths(-1), firstOfMonth);
        twoMonths.TotalIncome.Should().Be(1200m);

        var inverted = () => grain.GetFinancialSummaryAsync(now, now.AddMonths(-1));
        await inverted.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task FinancialSummary_Tracks_Income_Expenses_And_Balance()
    {
        var grain = GetBuildingGrain();
        await grain.InitializeAsync(BuildingInfo());
        var now = DateTime.UtcNow;

        await grain.RecordPaymentAsync(new PaymentInfo
        {
            Id = Guid.NewGuid(),
            UnitNumber = "1",
            Amount = 3000,
            PaymentDate = now,
            Month = now.Month,
            Year = now.Year
        });
        await grain.RecordExpenseAsync(new ExpenseInfo
        {
            Id = Guid.NewGuid(),
            Amount = 1500,
            ExpenseDate = now,
            Category = ExpenseCategory.Cleaning,
            Description = "Cleaning service"
        });

        var summary = await grain.GetFinancialSummaryAsync();

        summary.TotalIncome.Should().Be(3000);
        summary.TotalExpenses.Should().Be(1500);
        summary.Balance.Should().Be(1500);
    }

    [Fact]
    public async Task OutstandingReceivables_Reflects_Fee_Structure_And_Payments()
    {
        var grain = GetBuildingGrain();
        await grain.InitializeAsync(BuildingInfo());
        var now = DateTime.UtcNow;

        (await grain.GetFinancialSummaryAsync()).OutstandingReceivables.Should().Be(0);

        await grain.AddOrUpdateUnitAsync(UnitInfo("1", 100m, 10m));
        await grain.AddOrUpdateUnitAsync(UnitInfo("2", 50m, 5m));
        await grain.SetFeeStructureAsync(new FeeStructureInfo
        {
            Name = "Standard",
            AmountPerM2 = 10m,
            FixedAmount = 200m,
            EffectiveFrom = now
        });

        var beforePayment = await grain.GetFinancialSummaryAsync();
        beforePayment.OutstandingReceivables.Should().Be(1900m);

        await grain.RecordPaymentAsync(new PaymentInfo
        {
            Id = Guid.NewGuid(),
            UnitNumber = "1",
            Amount = 1200m,
            PaymentDate = now,
            Month = now.Month,
            Year = now.Year
        });

        var afterPayment = await grain.GetFinancialSummaryAsync();
        afterPayment.OutstandingReceivables.Should().Be(700m);
    }

    [Fact]
    public async Task OutstandingReceivables_Count_Payments_By_Billing_Month_Not_Received_Date()
    {
        var grain = GetBuildingGrain();
        await grain.InitializeAsync(BuildingInfo());
        var now = DateTime.UtcNow;
        var lastMonth = now.AddMonths(-1);

        await grain.AddOrUpdateUnitAsync(UnitInfo("1", 100m, 10m));
        await grain.SetFeeStructureAsync(new FeeStructureInfo
        {
            Name = "Standard",
            AmountPerM2 = 10m,
            FixedAmount = 200m,
            EffectiveFrom = now
        });

        await grain.RecordPaymentAsync(new PaymentInfo
        {
            Id = Guid.NewGuid(), UnitNumber = "1", Amount = 1200m,
            PaymentDate = now, Month = lastMonth.Month, Year = lastMonth.Year
        });
        (await grain.GetFinancialSummaryAsync()).OutstandingReceivables.Should().Be(1200m);

        var advance = new PaymentInfo
        {
            Id = Guid.NewGuid(), UnitNumber = "1", Amount = 1200m,
            PaymentDate = lastMonth, Month = now.Month, Year = now.Year
        };
        await grain.RecordPaymentAsync(advance);

        var summary = await grain.GetFinancialSummaryAsync();
        summary.OutstandingReceivables.Should().Be(0m);

        summary.TotalIncome.Should().Be(2400m);

        await grain.RecordPaymentAsync(advance);
        (await grain.GetFinancialSummaryAsync()).TotalIncome.Should().Be(2400m);
    }

    [Fact]
    public async Task WorkOrder_Details_Can_Be_Assigned_Costed_And_Escalated()
    {
        var grain = GetBuildingGrain();
        await grain.InitializeAsync(BuildingInfo());

        var wo = await grain.CreateWorkOrderAsync(new CreateWorkOrderRequest
        {
            Title = "Leaking roof pipe",
            Description = "Water dripping down the hallway ceiling near apartment 4.",
            Category = WorkOrderCategory.Plumbing,
            Priority = Priority.Normal
        });
        wo.IsEmergency.Should().BeFalse();
        wo.EmergencyDeadline.Should().BeNull();

        var updated = await grain.UpdateWorkOrderDetailsAsync(wo.Id, new UpdateWorkOrderDetailsRequest
        {
            AssignedToName = "Vodovod Servis",
            EstimatedCost = 15000m,
            ActualCost = 14200m,
            EscalateToEmergency = true
        }, "Marija");

        updated.AssignedToName.Should().Be("Vodovod Servis");
        updated.EstimatedCost.Should().Be(15000m);
        updated.ActualCost.Should().Be(14200m);
        updated.IsEmergency.Should().BeTrue();
        updated.Priority.Should().Be(Priority.Emergency);
        updated.EmergencyDeadline.Should().NotBeNull();
        updated.Notes.Should().ContainSingle(n => n.AuthorName == "Marija" && n.Text!.Contains("Escalated to emergency"));

        var negCost = () => grain.UpdateWorkOrderDetailsAsync(wo.Id, new UpdateWorkOrderDetailsRequest { EstimatedCost = -1m });
        await negCost.Should().ThrowAsync<ArgumentException>();

        await grain.UpdateWorkOrderStatusAsync(wo.Id, WorkOrderStatus.Completed, "Done");
        var closedEdit = () => grain.UpdateWorkOrderDetailsAsync(wo.Id, new UpdateWorkOrderDetailsRequest { AssignedToName = "Other" });
        await closedEdit.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task Residents_Store_Secondary_Phone_Emergency_Contact_And_Move_Out_History()
    {
        var grain = GetBuildingGrain();
        await grain.InitializeAsync(BuildingInfo());
        await grain.AddOrUpdateUnitAsync(UnitInfo("1", 50m, 100m));

        var id = Guid.NewGuid();
        await grain.AddResidentAsync(new ResidentInfo
        {
            Id = id,
            FirstName = "Ana",
            LastName = "Ilic",
            UnitNumber = "1",
            Role = ResidentRole.Owner,
            Phone = "+38160111222",
            SecondaryPhone = "+38111222333",
            EmergencyContactName = "Marko Ilic",
            EmergencyContactPhone = "+38164111222"
        });

        var active = (await grain.GetResidentsAsync()).Single();
        active.SecondaryPhone.Should().Be("+38111222333");
        active.EmergencyContactName.Should().Be("Marko Ilic");
        active.EmergencyContactPhone.Should().Be("+38164111222");
        active.IsActive.Should().BeTrue();
        active.MovedOutAt.Should().BeNull();

        await grain.RemoveResidentAsync(id);
        (await grain.GetResidentsAsync()).Should().BeEmpty();

        var withHistory = (await grain.GetResidentsAsync(includeInactive: true)).Single();
        withHistory.IsActive.Should().BeFalse();
        withHistory.MovedOutAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Key_Checkout_Preserves_Recipient_Id_Number()
    {
        var grain = GetBuildingGrain();
        await grain.InitializeAsync(BuildingInfo());
        var keyId = Guid.NewGuid();
        await grain.AddKeyAsync(new KeyInfo { Id = keyId, Identifier = "K-ID1", Type = KeyType.EntranceMain });

        var checkedOut = await grain.CheckoutKeyAsync(keyId, new KeyCheckoutRequest
        {
            RecipientName = "Majstor Petar",
            RecipientType = RecipientType.Contractor,
            RecipientIdNumber = "004512345",
            Purpose = "Elevator repair",
            ExpectedReturn = DateTime.UtcNow.AddHours(4)
        });

        checkedOut.CurrentCheckout!.RecipientIdNumber.Should().Be("004512345");
        var history = await grain.GetKeyHistoryAsync(keyId);
        history.Single().RecipientIdNumber.Should().Be("004512345");
    }

    [Fact]
    public async Task Community_Registration_Auto_Names_Tracks_15_Day_Deadline_And_Validates_Milestones()
    {
        var grain = GetBuildingGrain();
        await grain.InitializeAsync(BuildingInfo());

        var initial = await grain.GetRegistrationAsync();
        initial.Status.Should().Be(CommunityRegistrationStatus.NotStarted);
        initial.LegalName.Should().Be("SZ Nemanjina 4");
        initial.DeadlineAtUtc.Should().BeNull();

        var assemblyDate = new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);
        var adopted = await grain.UpdateRegistrationAsync(new CommunityRegistrationRequest
        {
            Status = CommunityRegistrationStatus.DecisionAdopted,
            ManagerName = "Marija Manager",
            FirstAssemblyDateUtc = assemblyDate,
            AssemblyDecisionNumber = "01/2026"
        });
        adopted.LegalName.Should().Be("SZ Nemanjina 4");
        adopted.DeadlineAtUtc.Should().Be(assemblyDate.AddDays(15));

        var missingMb = () => grain.UpdateRegistrationAsync(new CommunityRegistrationRequest
        {
            Status = CommunityRegistrationStatus.Registered
        });
        await missingMb.Should().ThrowAsync<ArgumentException>();

        var missingReason = () => grain.UpdateRegistrationAsync(new CommunityRegistrationRequest
        {
            Status = CommunityRegistrationStatus.Rejected
        });
        await missingReason.Should().ThrowAsync<ArgumentException>();

        var registered = await grain.UpdateRegistrationAsync(new CommunityRegistrationRequest
        {
            Status = CommunityRegistrationStatus.Registered,
            FirstAssemblyDateUtc = assemblyDate,
            RegistrationNumber = "17543210",
            TaxId = "109876543",
            BankAccount = "160-0000000123456-78"
        });
        registered.Status.Should().Be(CommunityRegistrationStatus.Registered);
        registered.RegistrationNumber.Should().Be("17543210");
        registered.TaxId.Should().Be("109876543");
        registered.RegisteredAtUtc.Should().NotBeNull();
    }

    [Fact]
    public async Task Service_Providers_Track_WorkOrder_History_Rating_Flags_And_Deactivation()
    {
        var grain = GetBuildingGrain();
        await grain.InitializeAsync(BuildingInfo());

        var added = await grain.AddServiceProviderAsync(new ServiceProviderRequest
        {
            Name = "Vodovod Servis",
            ContactPerson = "Pera",
            Categories = new List<WorkOrderCategory> { WorkOrderCategory.Plumbing, WorkOrderCategory.Heating },
            Phone = "+38160111999",
            HasInsurance = true,
            InsuranceExpiresAtUtc = DateTime.UtcNow.AddYears(1),
            Rating = 5,
            Flag = ServiceProviderFlag.Preferred
        });
        added.WorkOrderCount.Should().Be(0);

        var dup = () => grain.AddServiceProviderAsync(new ServiceProviderRequest { Name = "vodovod servis" });
        await dup.Should().ThrowAsync<InvalidOperationException>();

        var badRating = () => grain.AddServiceProviderAsync(new ServiceProviderRequest { Name = "Bad", Rating = 6 });
        await badRating.Should().ThrowAsync<ArgumentException>();

        var wo = await grain.CreateWorkOrderAsync(new CreateWorkOrderRequest
        {
            Title = "Fix main valve",
            Description = "Main basement valve is dripping and needs replacement.",
            Category = WorkOrderCategory.Plumbing,
            Priority = Priority.High
        });
        await grain.UpdateWorkOrderDetailsAsync(wo.Id, new UpdateWorkOrderDetailsRequest
        {
            AssignedToName = "Vodovod Servis",
            ActualCost = 12500m
        });

        var listed = (await grain.GetServiceProvidersAsync()).Single();
        listed.WorkOrderCount.Should().Be(1);
        listed.TotalWorkOrderSpend.Should().Be(12500m);

        await grain.RemoveServiceProviderAsync(added.Id);
        (await grain.GetServiceProvidersAsync()).Should().BeEmpty();
        (await grain.GetServiceProvidersAsync(includeInactive: true)).Single().IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task Common_Area_Reservations_Detect_Conflicts_Support_Approval_And_Free_Declined_Slots()
    {
        var grain = GetBuildingGrain();
        await grain.InitializeAsync(BuildingInfo());

        var start = DateTime.UtcNow.AddDays(2);
        var end = start.AddHours(3);

        var first = await grain.CreateReservationAsync(new CreateReservationRequest
        {
            AreaName = "Common room",
            StartUtc = start,
            EndUtc = end,
            Purpose = "Birthday gathering",
            ExpectedGuests = 15
        }, "ana@test.local", "Ana", "1", autoApprove: false);
        first.Status.Should().Be(ReservationStatus.Pending);

        var overlap = () => grain.CreateReservationAsync(new CreateReservationRequest
        {
            AreaName = "common room",
            StartUtc = start.AddHours(1),
            EndUtc = end.AddHours(1),
            Purpose = "Meeting"
        }, "petar@test.local", "Petar", "2", autoApprove: false);
        await overlap.Should().ThrowAsync<InvalidOperationException>();

        var strangerCancel = () => grain.CancelReservationAsync(first.Id, "petar@test.local", canManage: false);
        await strangerCancel.Should().ThrowAsync<InvalidOperationException>();

        var declined = await grain.DecideReservationAsync(first.Id, approve: false, "Maintenance scheduled", "Marija");
        declined.Status.Should().Be(ReservationStatus.Declined);

        var rebooked = await grain.CreateReservationAsync(new CreateReservationRequest
        {
            AreaName = "Common room",
            StartUtc = start.AddHours(1),
            EndUtc = end.AddHours(1),
            Purpose = "Meeting"
        }, "marija@test.local", "Marija", null, autoApprove: true);
        rebooked.Status.Should().Be(ReservationStatus.Approved);
    }

    [Fact]
    public async Task FeeStructure_Validation()
    {
        var grain = GetBuildingGrain();
        await grain.InitializeAsync(BuildingInfo());

        var emptyName = () => grain.SetFeeStructureAsync(new FeeStructureInfo
        {
            Name = "  ",
            AmountPerM2 = 10m,
            EffectiveFrom = DateTime.UtcNow
        });
        await emptyName.Should().ThrowAsync<ArgumentException>();

        var negativeAmount = () => grain.SetFeeStructureAsync(new FeeStructureInfo
        {
            Name = "Bad",
            AmountPerM2 = -1m,
            EffectiveFrom = DateTime.UtcNow
        });
        await negativeAmount.Should().ThrowAsync<ArgumentException>();
    }
}
