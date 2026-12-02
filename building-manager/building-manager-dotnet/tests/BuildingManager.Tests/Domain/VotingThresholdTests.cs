using BuildingManager.Core.Enums;
using BuildingManager.Core.Rules;
using FluentAssertions;
using Xunit;

namespace BuildingManager.Tests.Domain;

public class VotingThresholdTests
{
    [Theory]
    [InlineData(100, 51, true)]
    [InlineData(100, 50, false)]
    [InlineData(75, 38, true)]
    [InlineData(75, 37, false)]
    [InlineData(0, 0, false)]
    public void Simple_Majority_Needs_More_Than_Half_Of_The_Present_Votes(decimal present, decimal votesFor, bool expected)
    {
        AssemblyRules.IsPassed(VotingType.Simple, votesFor, present).Should().Be(expected);
    }

    [Theory]
    [InlineData(100, 66.6667, true)]
    [InlineData(100, 66.6666, false)]
    [InlineData(90, 60, true)]
    [InlineData(90, 59.9999, false)]
    public void Two_Thirds_Are_Measured_Against_The_Present_Votes(decimal present, decimal votesFor, bool expected)
    {
        AssemblyRules.IsPassed(VotingType.TwoThirds, votesFor, present).Should().Be(expected);
    }

    [Theory]
    [InlineData(100, 100, true)]
    [InlineData(100, 99.9999, false)]
    [InlineData(0, 0, false)]
    public void Unanimous_Needs_Every_Present_Vote(decimal present, decimal votesFor, bool expected)
    {
        AssemblyRules.IsPassed(VotingType.Unanimous, votesFor, present).Should().Be(expected);
    }

    [Fact]
    public void Votes_Not_Cast_Count_Against_The_Decision()
    {
        AssemblyRules.IsPassed(VotingType.Simple, votesFor: 40, votesAgainst: 0, votesAbstain: 0).Should().BeTrue("cast votes only");
        AssemblyRules.IsPassed(VotingType.Simple, votesFor: 40, presentVotes: 100).Should().BeFalse("the other 60 present shares did not vote");
    }

    [Theory]
    [InlineData(VotingType.Simple, 100, 50.0001)]
    [InlineData(VotingType.TwoThirds, 100, 66.6667)]
    [InlineData(VotingType.Unanimous, 100, 100)]
    public void VotesNeeded_Matches_The_Smallest_Passing_Total(VotingType type, decimal present, decimal needed)
    {
        AssemblyRules.VotesNeeded(type, present).Should().Be(needed);
        AssemblyRules.IsPassed(type, needed, present).Should().BeTrue();
        AssemblyRules.IsPassed(type, needed - AssemblyRules.SharePrecision, present).Should().BeFalse();
    }
}
