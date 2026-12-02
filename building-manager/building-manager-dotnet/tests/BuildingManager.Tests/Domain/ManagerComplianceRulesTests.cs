using BuildingManager.Core.Rules;
using FluentAssertions;
using Xunit;

namespace BuildingManager.Tests.Domain;

public class ManagerComplianceRulesTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Fully_Valid_License_And_Insurance_Is_Compliant()
    {
        var (status, issues) = ManagerComplianceRules.Evaluate(
            licenseNumber: "LIC-2025-100",
            licenseExpiresAtUtc: Now.AddYears(8),
            insurancePolicyNumber: "POL-999",
            insuranceCoverageEur: 15_000m,
            insuranceValidFromUtc: Now.AddMonths(-6),
            insuranceValidToUtc: Now.AddYears(3),
            annualProofSubmittedAtUtc: Now.AddMonths(-2),
            nowUtc: Now);

        status.Should().Be(ManagerComplianceStatus.Compliant);
        issues.Should().BeEmpty();
    }

    [Fact]
    public void Coverage_Below_10000_Eur_Or_Expired_Credential_Is_NonCompliant()
    {
        var (lowCovStatus, lowCovIssues) = ManagerComplianceRules.Evaluate(
            "LIC-1", Now.AddYears(5), "POL-1", 5_000m, Now.AddMonths(-1), Now.AddYears(3), Now, Now);
        lowCovStatus.Should().Be(ManagerComplianceStatus.NonCompliant);
        lowCovIssues.Should().Contain(i => i.Contains("10,000 EUR"));

        var (expiredStatus, expiredIssues) = ManagerComplianceRules.Evaluate(
            "LIC-1", Now.AddDays(-1), "POL-1", 10_000m, Now.AddYears(-1), Now.AddYears(3), Now, Now);
        expiredStatus.Should().Be(ManagerComplianceStatus.NonCompliant);
        expiredIssues.Should().Contain(i => i.Contains("license has expired"));
    }

    [Fact]
    public void Short_Insurance_Duration_And_Expiring_Soon_Trigger_Warnings()
    {
        var (status, issues) = ManagerComplianceRules.Evaluate(
            "LIC-1", Now.AddDays(25), "POL-1", 10_000m, Now.AddMonths(-1), Now.AddYears(1), Now, Now);

        status.Should().Be(ManagerComplianceStatus.Warning);
        issues.Should().Contain(i => i.Contains("at least 3 years"));
        issues.Should().Contain(i => i.Contains("license expires in"));
    }

    [Fact]
    public void Expiry_Stages_Match_90_60_30_Day_And_Expired_Thresholds()
    {
        ManagerComplianceRules.ExpiryStage(Now.AddDays(120), Now).Should().Be(0);
        ManagerComplianceRules.ExpiryStage(Now.AddDays(85), Now).Should().Be(ManagerComplianceRules.Stage90Days);
        ManagerComplianceRules.ExpiryStage(Now.AddDays(50), Now).Should().Be(ManagerComplianceRules.Stage60Days);
        ManagerComplianceRules.ExpiryStage(Now.AddDays(15), Now).Should().Be(ManagerComplianceRules.Stage30Days);
        ManagerComplianceRules.ExpiryStage(Now.AddDays(-1), Now).Should().Be(ManagerComplianceRules.StageExpired);
    }
}
