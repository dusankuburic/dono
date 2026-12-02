using BuildingManager.Core.Rules;
using FluentAssertions;
using Xunit;

namespace BuildingManager.Tests.Domain;

public class UnavailableOwnersTests
{
    [Fact]
    public void Counts_Consecutive_Absences_Since_Last_Attendance()
    {
        var d1 = new DateTime(2025, 1, 10, 18, 0, 0, DateTimeKind.Utc);
        var d2 = new DateTime(2025, 4, 10, 18, 0, 0, DateTimeKind.Utc);
        var d3 = new DateTime(2025, 7, 10, 18, 0, 0, DateTimeKind.Utc);
        var d4 = new DateTime(2025, 10, 10, 18, 0, 0, DateTimeKind.Utc);

        var assemblies = new (DateTime, IReadOnlyCollection<string>, IReadOnlyCollection<string>)[]
        {
            (d1, new[] { "1", "2", "3" }, new[] { "1", "2" }),
            (d2, new[] { "1", "2", "3" }, new[] { "1" }),
            (d3, new[] { "1", "2", "3" }, new[] { "1" }),
            (d4, new[] { "1", "2", "3", "4" }, new[] { "1" })
        };

        var u1 = AssemblyRules.ConsecutiveAbsences("1", assemblies);
        u1.ConsecutiveAbsences.Should().Be(0);
        u1.LastAttendedAt.Should().Be(d4);

        var u2 = AssemblyRules.ConsecutiveAbsences("2", assemblies);
        u2.ConsecutiveAbsences.Should().Be(3);
        u2.LastAttendedAt.Should().Be(d1);
        (u2.ConsecutiveAbsences >= AssemblyRules.UnavailableAfterConsecutiveAbsences).Should().BeTrue();

        var u3 = AssemblyRules.ConsecutiveAbsences("3", assemblies);
        u3.ConsecutiveAbsences.Should().Be(4);
        u3.LastAttendedAt.Should().BeNull();

        var u4 = AssemblyRules.ConsecutiveAbsences("4", assemblies);
        u4.ConsecutiveAbsences.Should().Be(1, "unit 4 was only eligible for the most recent assembly");
        u4.LastAttendedAt.Should().BeNull();
    }
}
