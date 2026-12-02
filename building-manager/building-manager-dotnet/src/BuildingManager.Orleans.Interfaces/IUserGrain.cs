using System.ComponentModel.DataAnnotations;
using BuildingManager.Core.Enums;
using BuildingManager.Core.Rules;
using Orleans;

namespace BuildingManager.Orleans.Interfaces;

public interface IUserGrain : IGrainWithStringKey
{
    Task RegisterAsync(RegisterUserRequest request);

    Task<bool> ValidatePasswordAsync(string password);

    Task<UserAccount> GetProfileAsync();

    Task ChangePasswordAsync(string currentPassword, string newPassword);

    Task GrantBuildingAccessAsync(string buildingId, BuildingRole role);
    Task RevokeBuildingAccessAsync(string buildingId);
    Task<bool> HasBuildingAccessAsync(string buildingId);
    Task<BuildingRole> GetBuildingRoleAsync(string buildingId);
    Task<List<BuildingMembership>> GetMembershipsAsync();
    Task<List<string>> GetAccessibleBuildingIdsAsync();

    Task<string?> CreatePasswordResetTokenAsync();

    Task<bool> ResetPasswordAsync(string resetToken, string newPassword);

    Task RegisterSessionAsync(string sessionId);
    Task UnregisterSessionAsync(string sessionId);
    Task TerminateAllSessionsAsync();

    Task<ManagerCredentialsInfo> GetManagerCredentialsAsync();
    Task<ManagerCredentialsInfo> UpdateManagerCredentialsAsync(ManagerCredentialsRequest request);
}

[GenerateSerializer]
public record RegisterUserRequest
{
    [Id(0)] public string Email { get; init; } = string.Empty;
    [Id(1)] public string DisplayName { get; init; } = string.Empty;
    [Id(2)] public UserRole Role { get; init; } = UserRole.Owner;
    [Id(3)] public string Password { get; init; } = string.Empty;
}

[GenerateSerializer]
public record UserAccount
{
    [Id(0)] public Guid UserId { get; init; }
    [Id(1)] public string Email { get; init; } = string.Empty;
    [Id(2)] public string DisplayName { get; init; } = string.Empty;
    [Id(3)] public UserRole Role { get; init; }
    [Id(4)] public DateTime CreatedAt { get; init; }
    [Id(5)] public DateTime? LastLoginAt { get; init; }
}

[GenerateSerializer]
public record BuildingMembership
{
    [Id(0)] public string BuildingId { get; init; } = string.Empty;
    [Id(1)] public BuildingRole Role { get; init; }
}

[GenerateSerializer]
public record AuthResponse
{
    [Id(0)] public string Token { get; init; } = string.Empty;
    [Id(1)] public DateTime ExpiresAtUtc { get; init; }
    [Id(2)] public Guid UserId { get; init; }
    [Id(3)] public string Email { get; init; } = string.Empty;
    [Id(4)] public string DisplayName { get; init; } = string.Empty;
    [Id(5)] public UserRole Role { get; init; }
    [Id(6)] public string RefreshToken { get; init; } = string.Empty;
}

[GenerateSerializer]
public record ManagerCredentialsInfo
{
    [Id(0)] public string? LicenseNumber { get; init; }
    [Id(1)] public string? IssuingAuthority { get; init; }
    [Id(2)] public DateTime? LicenseIssuedAtUtc { get; init; }
    [Id(3)] public DateTime? LicenseExpiresAtUtc { get; init; }
    [Id(4)] public string? InsurancePolicyNumber { get; init; }
    [Id(5)] public string? InsuranceProvider { get; init; }
    [Id(6)] public decimal? InsuranceCoverageEur { get; init; }
    [Id(7)] public DateTime? InsuranceValidFromUtc { get; init; }
    [Id(8)] public DateTime? InsuranceValidToUtc { get; init; }
    [Id(9)] public DateTime? AnnualProofSubmittedAtUtc { get; init; }
    [Id(10)] public ManagerComplianceStatus ComplianceStatus { get; init; }
    [Id(11)] public List<string> ComplianceIssues { get; init; } = new();
    [Id(12)] public DateTime? UpdatedAtUtc { get; init; }
}

[GenerateSerializer]
public record ManagerCredentialsRequest
{
    [Id(0)][MaxLength(100)]
    public string? LicenseNumber { get; init; }
    [Id(1)][MaxLength(200)]
    public string? IssuingAuthority { get; init; }
    [Id(2)] public DateTime? LicenseIssuedAtUtc { get; init; }
    [Id(3)] public DateTime? LicenseExpiresAtUtc { get; init; }
    [Id(4)][MaxLength(100)]
    public string? InsurancePolicyNumber { get; init; }
    [Id(5)][MaxLength(200)]
    public string? InsuranceProvider { get; init; }
    [Id(6)][Range(0, 100_000_000)]
    public decimal? InsuranceCoverageEur { get; init; }
    [Id(7)] public DateTime? InsuranceValidFromUtc { get; init; }
    [Id(8)] public DateTime? InsuranceValidToUtc { get; init; }
    [Id(9)] public DateTime? AnnualProofSubmittedAtUtc { get; init; }
}
