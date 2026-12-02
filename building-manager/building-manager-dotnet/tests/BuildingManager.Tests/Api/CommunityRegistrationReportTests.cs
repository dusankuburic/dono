using System.Text;
using BuildingManager.Api.Reports;
using BuildingManager.Core.Enums;
using BuildingManager.Orleans.Interfaces;
using FluentAssertions;
using Xunit;

namespace BuildingManager.Tests.Api;

public class CommunityRegistrationReportTests
{
    [Fact]
    public void Generates_Valid_Registration_Application_Pdf()
    {
        var generator = new CommunityRegistrationReportGenerator();
        var summary = new BuildingSummary
        {
            Id = "b-1",
            Name = "SZ Bulevar 10",
            Street = "Bulevar oslobodjenja",
            StreetNumber = "10",
            City = "Novi Sad",
            UnitCount = 12
        };
        var info = new BuildingInfo
        {
            Name = "SZ Bulevar 10",
            Street = "Bulevar oslobodjenja",
            StreetNumber = "10",
            City = "Novi Sad",
            PostalCode = "21000",
            TotalFloors = 4,
            TotalAreaM2 = 840m
        };
        var reg = new CommunityRegistrationInfo
        {
            Status = CommunityRegistrationStatus.DecisionAdopted,
            LegalName = "SZ Bulevar oslobodjenja 10",
            ManagerName = "Marija Manager",
            ManagerIdNumber = "LIC-001",
            FirstAssemblyDateUtc = new DateTime(2026, 4, 1, 12, 0, 0, DateTimeKind.Utc),
            DeadlineAtUtc = new DateTime(2026, 4, 16, 12, 0, 0, DateTimeKind.Utc),
            AssemblyDecisionNumber = "01/2026"
        };

        var bytes = generator.ApplicationPdf(summary, info, reg);

        bytes.Length.Should().BeGreaterThan(1000);
        Encoding.ASCII.GetString(bytes, 0, 5).Should().Be("%PDF-");
    }
}
