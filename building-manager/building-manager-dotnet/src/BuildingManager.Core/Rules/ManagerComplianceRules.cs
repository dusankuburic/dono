namespace BuildingManager.Core.Rules;

public enum ManagerComplianceStatus
{
    Incomplete = 0,
    Compliant = 1,
    Warning = 2,
    NonCompliant = 3
}

public static class ManagerComplianceRules
{
    public const decimal MinimumInsuranceCoverageEur = 10_000m;
    public const int MinimumInsuranceYears = 3;
    public const int LicenseValidityYears = 10;

    public const int Stage90Days = 1;
    public const int Stage60Days = 2;
    public const int Stage30Days = 3;
    public const int StageExpired = 4;

    public static int ExpiryStage(DateTime? expiresAtUtc, DateTime nowUtc)
    {
        if (expiresAtUtc is not { } exp)
            return 0;

        var remaining = exp - nowUtc;
        if (remaining <= TimeSpan.Zero)
            return StageExpired;
        if (remaining <= TimeSpan.FromDays(30))
            return Stage30Days;
        if (remaining <= TimeSpan.FromDays(60))
            return Stage60Days;
        if (remaining <= TimeSpan.FromDays(90))
            return Stage90Days;
        return 0;
    }

    public static (ManagerComplianceStatus Status, List<string> Issues) Evaluate(
        string? licenseNumber,
        DateTime? licenseExpiresAtUtc,
        string? insurancePolicyNumber,
        decimal? insuranceCoverageEur,
        DateTime? insuranceValidFromUtc,
        DateTime? insuranceValidToUtc,
        DateTime? annualProofSubmittedAtUtc,
        DateTime nowUtc)
    {
        var issues = new List<string>();
        var nonCompliant = false;
        var warning = false;

        var hasLicense = !string.IsNullOrWhiteSpace(licenseNumber) || licenseExpiresAtUtc is not null;
        var hasInsurance = !string.IsNullOrWhiteSpace(insurancePolicyNumber) || insuranceCoverageEur is not null || insuranceValidToUtc is not null;

        if (!hasLicense && !hasInsurance)
        {
            return (ManagerComplianceStatus.Incomplete, issues);
        }

        if (string.IsNullOrWhiteSpace(licenseNumber))
        {
            issues.Add("Professional manager license number is missing.");
            warning = true;
        }

        var licenseStage = ExpiryStage(licenseExpiresAtUtc, nowUtc);
        if (licenseStage == StageExpired)
        {
            issues.Add("Professional manager license has expired.");
            nonCompliant = true;
        }
        else if (licenseStage > 0)
        {
            var days = Math.Max(0, (licenseExpiresAtUtc!.Value.Date - nowUtc.Date).Days);
            issues.Add($"Professional manager license expires in {days} day(s).");
            warning = true;
        }

        if (string.IsNullOrWhiteSpace(insurancePolicyNumber))
        {
            issues.Add("Professional liability insurance policy number is missing.");
            warning = true;
        }

        if (insuranceCoverageEur is null || insuranceCoverageEur < MinimumInsuranceCoverageEur)
        {
            issues.Add($"Liability insurance coverage must be at least {MinimumInsuranceCoverageEur:N0} EUR.");
            nonCompliant = true;
        }

        if (insuranceValidFromUtc is { } from && insuranceValidToUtc is { } to && to < from.AddYears(MinimumInsuranceYears))
        {
            issues.Add($"Liability insurance policy duration must be at least {MinimumInsuranceYears} years.");
            warning = true;
        }

        var insuranceStage = ExpiryStage(insuranceValidToUtc, nowUtc);
        if (insuranceStage == StageExpired)
        {
            issues.Add("Professional liability insurance has expired.");
            nonCompliant = true;
        }
        else if (insuranceStage > 0)
        {
            var days = Math.Max(0, (insuranceValidToUtc!.Value.Date - nowUtc.Date).Days);
            issues.Add($"Professional liability insurance expires in {days} day(s).");
            warning = true;
        }

        if (hasInsurance && (annualProofSubmittedAtUtc is null || annualProofSubmittedAtUtc.Value < nowUtc.AddYears(-1)))
        {
            issues.Add("Annual insurance proof submission is due or not recorded.");
            warning = true;
        }

        var status = nonCompliant ? ManagerComplianceStatus.NonCompliant
            : warning ? ManagerComplianceStatus.Warning
            : ManagerComplianceStatus.Compliant;
        return (status, issues);
    }
}
