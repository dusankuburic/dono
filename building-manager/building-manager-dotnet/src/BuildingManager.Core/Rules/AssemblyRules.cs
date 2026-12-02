using BuildingManager.Core.Enums;

namespace BuildingManager.Core.Rules;

public static class AssemblyRules
{
    public const decimal SharePrecision = 0.0001m;

    public const int UnavailableAfterConsecutiveAbsences = 3;

    public static readonly TimeSpan MinimumNotice = TimeSpan.FromDays(3);

    public static readonly TimeSpan EarliestStartBeforeAnnounced = TimeSpan.FromHours(1);

    public static bool IsQuorumAchieved(SessionType sessionType, decimal presentVotes, decimal eligibleVotes) =>
        eligibleVotes > 0 && sessionType switch
        {
            SessionType.First => presentVotes * 100 >= eligibleVotes * 51m,
            SessionType.Repeated => presentVotes * 3 >= eligibleVotes,
            _ => false
        };

    public static decimal QuorumPercentage(decimal presentVotes, decimal eligibleVotes) =>
        eligibleVotes > 0 ? presentVotes / eligibleVotes * 100 : 0;

    public static bool IsPassed(VotingType votingType, decimal votesFor, decimal votesAgainst, decimal votesAbstain) =>
        IsPassed(votingType, votesFor, votesFor + votesAgainst + votesAbstain);

    public static bool IsPassed(VotingType votingType, decimal votesFor, decimal presentVotes)
    {
        if (presentVotes <= 0)
            return false;

        return votingType switch
        {
            VotingType.Unanimous => votesFor == presentVotes,
            VotingType.TwoThirds => votesFor * 3 >= presentVotes * 2,
            VotingType.Simple => votesFor * 2 > presentVotes,
            _ => false
        };
    }

    public static decimal VotesNeeded(VotingType votingType, decimal presentVotes)
    {
        if (presentVotes <= 0)
            return 0;

        return votingType switch
        {
            VotingType.Unanimous => presentVotes,
            VotingType.TwoThirds => Math.Ceiling(presentVotes * 2 / 3 / SharePrecision) * SharePrecision,
            VotingType.Simple => Math.Floor(presentVotes / 2 / SharePrecision) * SharePrecision + SharePrecision,
            _ => 0
        };
    }

    public static (int ConsecutiveAbsences, DateTime? LastAttendedAt) ConsecutiveAbsences(
        string unitNumber,
        IEnumerable<(DateTime Date, IReadOnlyCollection<string> EligibleUnits, IReadOnlyCollection<string> AttendedUnits)> completedAssemblies)
    {
        var missed = 0;
        var counting = true;
        DateTime? lastAttended = null;

        foreach (var assembly in completedAssemblies.OrderByDescending(a => a.Date))
        {
            var eligible = assembly.EligibleUnits.Any(u => string.Equals(u, unitNumber, StringComparison.OrdinalIgnoreCase));
            if (!eligible)
                continue;

            var attended = assembly.AttendedUnits.Any(u => string.Equals(u, unitNumber, StringComparison.OrdinalIgnoreCase));
            if (attended)
            {
                lastAttended ??= assembly.Date;
                counting = false;
                break;
            }

            if (counting)
                missed++;
        }

        return (missed, lastAttended);
    }
}
